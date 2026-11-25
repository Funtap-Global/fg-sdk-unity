using System;
using System.Collections.Generic;
using FunGlobalSDK.Analytics.Tracking.Models;
using FunGlobalSDK.Analytics.Tracking.Providers.Base;
using FunGlobalSDK.Public;
using FunGlobalSDK.Public.Consent;
#if FIREBASE_ANALYTIC_ENABLE
using Firebase;
using Firebase.Analytics;
using Firebase.Extensions;
#endif
using FunGlobalSDK.Public.Common;
using FunGlobalSDK.Public.Core;
using FunGlobalSDK.Utils;

namespace FunGlobalSDK.Analytics.Tracking.Providers.Firebase
{
    internal class FGFirebaseTrackingService : IFGTrackingService
    {
        private bool _isInitialized;

        private bool _isATTAuthorized;

        /// <summary>
        /// Guard idempotent — Firebase chỉ được tính là "một provider đã về" đúng một lần.
        /// Fire 2 lần làm orchestrator đủ số sớm và init ads khi tracking chưa xong.
        /// </summary>
        private bool _hasSignalledReady;

        private void SignalReady()
        {
            if (_hasSignalledReady) return;
            _hasSignalledReady = true;
            FGEvent.Tracking.OnProviderReady?.Invoke(FGEvent.ProviderType.Firebase);
        }

        private static bool _appStarted;
        private static bool _appReady;
        private static bool _appDone;
        private static Action _onAppDone;

        public static void Prepare()
        {
#if FIREBASE_ANALYTIC_ENABLE
            if (_appStarted)
                return;
            _appStarted = true;
            FGInitFunnel.Started(FGInitFunnel.Step.Firebase);

            FirebaseApp.CheckAndFixDependenciesAsync().ContinueWithOnMainThread(task =>
            {
                // Task có thể fault/cancel — đọc thẳng task.Result lúc đó ném AggregateException
                // ngay trong continuation, nuốt luôn lời gọi SignalReady() ở cuối → treo cả dây.
                if (task.IsFaulted || task.IsCanceled)
                {
                    FGLogHelper.Error(
                        $"[Firebase] CheckAndFixDependencies {(task.IsCanceled ? "bị huỷ" : "lỗi")}: " +
                        $"{task.Exception?.Flatten().Message} — skip mọi Firebase call.");
                }
                else if (task.Result == DependencyStatus.Available)
                {
                    _appReady = true;
                    FGLogHelper.Log("[Firebase] Ready");

                    // Khong hoi to: event da log truoc day (first_open) se khong mang user_id.
                    // Ten user property la fg_user_id chu khong phai user_id — Firebase giu rieng
                    // ten do, set vao la bi tu choi im lang.
                    FirebaseAnalytics.SetUserId(FGIdentity.UserId);
                    FirebaseAnalytics.SetUserProperty("fg_user_id", FGIdentity.UserId);
                    FirebaseAnalytics.SetUserProperty("legacy_device_id", FGIdentity.LegacyDeviceId);

                    FGInitFunnel.AttachSink(LogFunnelEvent);
                    FGInitFunnel.Complete(FGInitFunnel.Step.Firebase);

                    // CHỈ fire khi Firebase thực sự sẵn sàng. Đây là tín hiệu cho các
                    // provider khác (AppsFlyer FCM, RemoteConfig) bắt đầu gọi Firebase
                    // function — tránh lỗi "call before CheckAndFixDependencies".
                    FGEvent.InitEvent.FirebaseReady = true;
                    FGEvent.InitEvent.FirebaseInitComplete?.Invoke();
                }
                else
                {
                    // KHÔNG gọi bất kỳ Firebase function nào khi dependency chưa sẵn sàng.
                    FGLogHelper.Error($"[Firebase] Init Failed: {task.Result} — skip mọi Firebase call.");
                }

                _appDone = true;
                var onDone = _onAppDone;
                _onAppDone = null;
                onDone?.Invoke();
            });
#endif
        }

        public void Initialize(bool isConsent, bool isATTAuthorized)
        {
            if (_isInitialized)
                return;
            _isATTAuthorized = isATTAuthorized;
            FGLogHelper.Log($"[Firebase] Initialize Start — ATT authorized: {isATTAuthorized}");
#if FIREBASE_ANALYTIC_ENABLE
            Prepare();
            if (_appDone) ApplyConsent(isConsent);
            else _onAppDone += () => ApplyConsent(isConsent);
#else
            SignalReady();
#endif
        }

#if FIREBASE_ANALYTIC_ENABLE
        private void ApplyConsent(bool isConsent)
        {
            if (_appReady)
            {
                _isInitialized = true;
                SetConsent(isConsent, _isATTAuthorized);

                FGEvent.Network.OnNetworkRestored += OnNetworkRestored;
                FGEvent.Network.OnNetworkLost += OnNetworkLost;
                SetNetworkUserProperty(FGInternetChecker.Instance.IsConnected ? "online" : "offline");
            }

            // Luôn báo provider ready để init SDK không bị treo, kể cả khi Firebase fail.
            SignalReady();
        }

        private static void LogFunnelEvent(string eventName, Dictionary<string, object> parameters)
        {
            FGLogHelper.TrackingLog($"[Firebase] Event: {eventName} | Params: {string.Join(", ", parameters)}");
            FirebaseAnalytics.LogEvent(eventName, ConvertParameters(parameters));
        }
#endif

        public void LogEvent(FGTrackingEvent trackingEvent)
        {
            if (!_isInitialized || trackingEvent == null)
                return;

            if (string.IsNullOrEmpty(trackingEvent.EventName))
                return;

            if (trackingEvent.Parameters == null || trackingEvent.Parameters.Count == 0)
            {
                FGLogHelper.TrackingLog($"[Firebase] Event: {trackingEvent.EventName}");
#if FIREBASE_ANALYTIC_ENABLE
                FirebaseAnalytics.LogEvent(trackingEvent.EventName);
#endif
                return;
            }
#if FIREBASE_ANALYTIC_ENABLE
            var firebaseParams = ConvertParameters(trackingEvent.Parameters);
#endif

            System.Text.StringBuilder sb = new System.Text.StringBuilder();
            sb.Append($"[Firebase] Event: {trackingEvent.EventName} | Params: ");

            foreach (var kvp in trackingEvent.Parameters)
            {
                sb.Append($"{kvp.Key}={kvp.Value}, ");
            }

            FGLogHelper.TrackingLog(sb.ToString());
#if FIREBASE_ANALYTIC_ENABLE
            if (firebaseParams == null || firebaseParams.Length == 0)
            {
                FirebaseAnalytics.LogEvent(trackingEvent.EventName);
            }
            else
            {
                FirebaseAnalytics.LogEvent(trackingEvent.EventName, firebaseParams);
            }
#endif
        }


        public void SetConsent(bool isConsent, bool isATTAuthorized)
        {
            _isATTAuthorized = isATTAuthorized;
            try
            {
#if FIREBASE_ANALYTIC_ENABLE
                // Synchronize with Google UMP + ATT
                bool hasConsent = FGConsentManager.Instance.CanRequestAds();
                bool hasConsentForAds = FGConsentManager.Instance.HasConsentForAds();

                // On iOS, ad-related consent requires both UMP consent AND ATT authorization
                bool canCollectAdData = hasConsent && _isATTAuthorized;
                bool canPersonalizeAds = hasConsentForAds && _isATTAuthorized;

                var consentSettings = new Dictionary<ConsentType, ConsentStatus>
                {
                    { ConsentType.AdUserData, canCollectAdData ? ConsentStatus.Granted : ConsentStatus.Denied },
                    { ConsentType.AdPersonalization, canPersonalizeAds ? ConsentStatus.Granted : ConsentStatus.Denied },
                    { ConsentType.AdStorage, canCollectAdData ? ConsentStatus.Granted : ConsentStatus.Denied },
                    { ConsentType.AnalyticsStorage, isConsent ? ConsentStatus.Granted : ConsentStatus.Denied }
                };

                FirebaseAnalytics.SetConsent(consentSettings);
                FGLogHelper.Log($"[Firebase] SetConsent — AdData: {canCollectAdData}, AdPersonalization: {canPersonalizeAds}, Analytics: {isConsent}, ATT: {_isATTAuthorized}");
#else
                FGLogHelper.Log(
                    $"[Firebase] - SetConsent: AnalyticsConsent={(isConsent ? "Granted" : "Denied")}, ATT={_isATTAuthorized} (fallback)");
#endif
            }
            catch (Exception e)
            {
                FGLogHelper.Error($"[Firebase] - SetConsent failed: {e.Message}");
            }
        }

        public void SetUserProperties(Dictionary<string, object> userpropertiesParam)
        {
            if (!_isInitialized)
                return;
#if FIREBASE_ANALYTIC_ENABLE
            if (userpropertiesParam == null || userpropertiesParam.Count == 0)
            {
                FGLogHelper.Warning("[Firebase] - User properties are null or empty: Cannot save!");
                return;
            }

            foreach (var param in userpropertiesParam)
            {
                string key = param.Key;
                string value = param.Value?.ToString() ?? "";
                if (key.Length > 24)
                {
                    key = key.Substring(0, 24);
                    FGLogHelper.Warning($"[Firebase] User property key exceeds 24 characters. Trimmed to: {key}");
                }

                if (value.Length > 36)
                {
                    value = value.Substring(0, 36);
                    FGLogHelper.Warning($"[Firebase] User property value exceeds 36 characters. Trimmed to: {value}");
                }

                FGLogHelper.TrackingLog($"[Firebase] SetUserProperty: {key} = {value}");
                FirebaseAnalytics.SetUserProperty(key, value);
            }
#endif
        }

        public void SaveUserId(string userId)
        {
        }

        private void OnNetworkRestored() => SetNetworkUserProperty("online");
        private void OnNetworkLost()     => SetNetworkUserProperty("offline");

        private void SetNetworkUserProperty(string status)
        {
            SetUserProperties(new Dictionary<string, object> { { "connection", status } });
        }
#if FIREBASE_ANALYTIC_ENABLE
        private static Parameter[] ConvertParameters(Dictionary<string, object> parameters)
        {
            if (parameters == null || parameters.Count == 0)
                return Array.Empty<Parameter>();

            var list = new List<Parameter>();

            foreach (var kvp in parameters)
            {
                if (kvp.Value is string s)
                    list.Add(new Parameter(kvp.Key, s));
                else if (kvp.Value is int i)
                    list.Add(new Parameter(kvp.Key, i));
                else if (kvp.Value is long l)
                    list.Add(new Parameter(kvp.Key, l));
                else if (kvp.Value is double d)
                    list.Add(new Parameter(kvp.Key, d));
                else if (kvp.Value is float f)
                    list.Add(new Parameter(kvp.Key, f));
                else if (kvp.Value != null)
                    list.Add(new Parameter(kvp.Key, kvp.Value.ToString()));
            }

            return list.ToArray();
        }
#endif
    }
}