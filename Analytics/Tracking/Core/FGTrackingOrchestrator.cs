using System.Collections;
using System.Collections.Generic;
using System.Linq;
using FunGlobalSDK.Analytics.Tracking.Models;
using FunGlobalSDK.Analytics.Tracking.Providers.AppLovin;
using FunGlobalSDK.Analytics.Tracking.Providers.AppsFlyer;
using FunGlobalSDK.Analytics.Tracking.Providers.Base;
using FunGlobalSDK.Analytics.Tracking.Providers.Facebook;
using FunGlobalSDK.Analytics.Tracking.Providers.Firebase;
using FunGlobalSDK.Public.Common;
using FunGlobalSDK.Public.Core;
using FunGlobalSDK.Utils;
using UnityEngine;


namespace FunGlobalSDK.Analytics.Tracking.Core
{
    public class FGTrackingOrchestrator : IFGTrackingService
    {
        /// <summary>
        /// Hết giờ mà chưa đủ provider → coi như tracking ready, flush queue, log ai chưa về.
        /// Timeout ở đây là cơ chế PHỤC HỒI: nó phải mở cổng cho event chảy tiếp, không phải chỉ ghi log.
        /// </summary>
        private const float ProviderTimeoutSeconds = 10f;

        private readonly List<IFGTrackingService> _providers = new();

        /// <summary>Danh tính provider đã đăng ký, song song 1-1 với <see cref="_providers"/>.</summary>
        private readonly List<FGEvent.ProviderType> _providerTypes = new();

        private readonly HashSet<FGEvent.ProviderType> _readyProviders = new();

        private readonly FGEventRouter _eventRouter;
        private readonly FGTrackingQueue _queue;

        private FGTrackingState _state = FGTrackingState.NotInitialized;

        internal FGTrackingOrchestrator()
        {
            _queue = new FGTrackingQueue();
            _eventRouter = new FGEventRouter();

            CreateProviders();
        }

        public void Initialize(bool isConsent, bool isATTAuthorized)
        {
            if (_state != FGTrackingState.NotInitialized)
                return;

            FGEvent.Tracking.OnProviderReady += OnProviderReady;
            _state = FGTrackingState.Initializing;

#if !APPSFLYER_SDK_ENABLE
            FGInitFunnel.Complete(FGInitFunnel.Step.AppsFlyer, FGInitFunnel.Skip);
#endif
            FGAppLovinEventService.Start();

            if (_providers.Count == 0)
            {
                FGLogHelper.Warning("[Tracking] Không có provider nào được biên dịch — ready ngay.");
                OnAllProvidersReady();
                return;
            }

            FGMainThreadDispatcher.EnqueueCoroutine(ProviderTimeoutCoroutine());

            foreach (var provider in _providers)
            {
                provider.Initialize(isConsent, isATTAuthorized);
            }
        }

        private IEnumerator ProviderTimeoutCoroutine()
        {
            yield return new WaitForSecondsRealtime(ProviderTimeoutSeconds);

            if (_state == FGTrackingState.Ready) yield break;

            var missing = _providerTypes.Where(t => !_readyProviders.Contains(t)).ToList();
            FGLogHelper.Warning(
                $"[Tracking] Hết {ProviderTimeoutSeconds}s mà chưa đủ provider — ép ready. " +
                $"Chưa về: {(missing.Count == 0 ? "(không rõ)" : string.Join(", ", missing))}");

            OnAllProvidersReady();
        }

        private void OnProviderReady(FGEvent.ProviderType provider)
        {
            // Guard idempotent ở tầng orchestrator: provider fire 2 lần cũng không đẩy state sớm.
            if (!_readyProviders.Add(provider))
            {
                FGLogHelper.Warning($"[Tracking] {provider} báo ready lần 2 — bỏ qua.");
                return;
            }

            FGLogHelper.Log($"[Tracking] {provider} ready ({_readyProviders.Count}/{_providers.Count}).");

            if (_readyProviders.Count >= _providers.Count)
            {
                OnAllProvidersReady();
            }
        }

        private void OnAllProvidersReady()
        {
            if (_state == FGTrackingState.Ready) return;

            _state = FGTrackingState.Ready;

            _queue.Flush(this);

            FGInitStateMachine.SetReady(FGEvent.FGInitState.Analystic);
            FGEvent.Tracking.OnAllProvidersReady?.Invoke();
        }

        public void LogEvent(FGTrackingEvent trackingEvent)
        {
            if (_state != FGTrackingState.Ready)
            {
                _queue.Enqueue(trackingEvent);
                return;
            }
            //
            // if (!_consentManager.HasConsent)
            //     return;
            
            _eventRouter.RouteEvent(trackingEvent, _providers);

            // Sau router, và KHÔNG đi qua nó: AppLovin phải thấy mọi event bất kể danh sách
            // Providers — ad_revenue_sdk chỉ gửi Firebase nhưng vẫn phải suy ra được ad_view.
            FGAppLovinEventService.Mirror(trackingEvent);
        }


        public void SetConsent(bool consent, bool isATTAuthorized)
        {
            foreach (var provider in _providers)
            {
                provider.SetConsent(consent, isATTAuthorized);
            }
        }

        public void SetUserProperties(Dictionary<string, object> userpropertiesParam)
        {
            if (_state != FGTrackingState.Ready)
            {
                FGSetUserPropertiesEvent et = new FGSetUserPropertiesEvent(userpropertiesParam);
                _queue.Enqueue(et);
                return;
            }
            // if (!_consentManager.HasConsent)
            //     return;

            foreach (var provider in _providers)
            {
                provider.SetUserProperties(userpropertiesParam);
            }
        }

        public void SaveUserId(string userId)
        {
            if (_state != FGTrackingState.Ready)
            {
                return;
            }

            // if (!_consentManager.HasConsent)
            //     return;

            foreach (var provider in _providers)
            {
                provider.SaveUserId(userId);
            }
        }


        private void CreateProviders()
        {
#if FIREBASE_ANALYTIC_ENABLE
            Register(new FGFirebaseTrackingService(), FGEvent.ProviderType.Firebase);
#endif
#if APPSFLYER_SDK_ENABLE
            Register(FGAppsFlyerTrackingService.Instance, FGEvent.ProviderType.AppsFlyer);
#endif
#if FACEBOOK_SDK_ENABLE
            Register(new FGFacebookTrackingService(), FGEvent.ProviderType.Facebook);
#endif
        }

        private void Register(IFGTrackingService service, FGEvent.ProviderType type)
        {
            _providers.Add(service);
            _providerTypes.Add(type);
        }
    }
}