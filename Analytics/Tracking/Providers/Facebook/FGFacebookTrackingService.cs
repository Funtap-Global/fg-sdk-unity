using System.Collections.Generic;
using FunGlobalSDK.Analytics.Tracking.Models;
using FunGlobalSDK.Analytics.Tracking.Providers.Base;
using FunGlobalSDK.Public.Common;
using FunGlobalSDK.Public.Core;
#if FACEBOOK_SDK_ENABLE
using Facebook.Unity;
#endif
using FunGlobalSDK.Utils;

namespace FunGlobalSDK.Analytics.Tracking.Providers.Facebook
{
    internal class FGFacebookTrackingService : IFGTrackingService
    {
        private bool _isInitialized;
        private bool _hasConsent = true;
        private bool _isReady;
        public void Initialize(bool isConsent, bool isATTAuthorized)
        {
#if FACEBOOK_SDK_ENABLE
            FGLogHelper.Log("[Facebook] Initializing...");

            if (!FB.IsInitialized)
            {
                FB.Init(() =>
                {
                    if (FB.IsInitialized)
                    {
                        FB.ActivateApp();
                        _isInitialized = true;
                        FB.Mobile.SetAdvertiserTrackingEnabled(isATTAuthorized);
                        FGLogHelper.Log($"[Facebook] - Initialization successful: Facebook SDK is ready, ATT authorized: {isATTAuthorized}");
                    }
                    else
                    {
                        _isInitialized = false;
                        FGLogHelper.Error("[Facebook] - Initialization failed: Cannot initialize Facebook SDK!");
                        FGInitFunnel.AddIssue("facebook", FGInitFunnel.Fail);
                    }
                    if(!_isReady)
                    {
                        _isReady = true;
                        FGEvent.Tracking.OnProviderReady?.Invoke(FGEvent.ProviderType.Facebook);
                        FGEvent.InitEvent.FacebookInitComplete?.Invoke();
                    }
                    
                }, (isUnityShown) =>
                {
                    // onHideUnity callback — do NOT signal provider ready again
                    if(!_isReady)
                    {
                        _isReady = true;
                        FGEvent.Tracking.OnProviderReady?.Invoke(FGEvent.ProviderType.Facebook);
                        FGEvent.InitEvent.FacebookInitComplete?.Invoke();
                    }
                });
            }
            else
            {
                FB.ActivateApp();
                _isInitialized = true;
                FB.Mobile.SetAdvertiserTrackingEnabled(isATTAuthorized);
                FGLogHelper.Log($"[Facebook] - Already ready: Activate app, ATT authorized: {isATTAuthorized}");
                if(!_isReady)
                {
                    _isReady = true;
                    FGEvent.Tracking.OnProviderReady?.Invoke(FGEvent.ProviderType.Facebook);
                    FGEvent.InitEvent.FacebookInitComplete?.Invoke();
                }
            }

#else
            _isInitialized = false;
            _isReady = true;
            FGEvent.Tracking.OnProviderReady?.Invoke(FGEvent.ProviderType.Facebook);
#endif
        }


        public void SetConsent(bool consent, bool isATTAuthorized)
        {
            _hasConsent = consent;
#if FACEBOOK_SDK_ENABLE
            if (_isInitialized)
            {
                FB.Mobile.SetAdvertiserTrackingEnabled(isATTAuthorized);
                FGLogHelper.Log($"[Facebook] SetConsent — consent: {consent}, ATT: {isATTAuthorized}");
            }
#endif
        }

        public void SetUserProperties(Dictionary<string, object> userpropertiesParam)
        {
#if FACEBOOK_SDK_ENABLE
            if (!_isInitialized || !_hasConsent)
                return;

#endif
        }

        public void SaveUserId(string userId)
        {
        }

        public void LogEvent(FGTrackingEvent trackingEvent)
        {
#if FACEBOOK_SDK_ENABLE
            // if (!_isInitialized || !_hasConsent || trackingEvent == null)
            //     return;
            //
            // if (string.IsNullOrEmpty(trackingEvent.EventName))
            //     return;
            //
            // var parameters = ConvertParameters(trackingEvent.Parameters);
            //
            // if (parameters == null || parameters.Count == 0)
            // {
            //     FB.LogAppEvent(trackingEvent.EventName);
            //     return;
            // }
            //
            //
            // System.Text.StringBuilder sb = new System.Text.StringBuilder();
            // sb.Append($"[Facebook] Event: {trackingEvent.EventName} | Params: ");
            //
            // foreach (var kvp in trackingEvent.Parameters)
            // {
            //     sb.Append($"{kvp.Key}={kvp.Value}, ");
            // }
            //
            // FGLogHelper.TrackingLog(sb.ToString());
#endif
        }


        private Dictionary<string, object> ConvertParameters(Dictionary<string, object> parameters)
        {
            if (parameters == null || parameters.Count == 0)
                return null;

            var fbParams = new Dictionary<string, object>();

            foreach (var kvp in parameters)
            {
                if (string.IsNullOrEmpty(kvp.Key) || kvp.Value == null)
                    continue;

                if (kvp.Value is int ||
                    kvp.Value is float ||
                    kvp.Value is double ||
                    kvp.Value is string ||
                    kvp.Value is long)
                {
                    fbParams[kvp.Key] = kvp.Value;
                }
                else
                {
                    fbParams[kvp.Key] = kvp.Value.ToString();
                }
            }

            return fbParams;
        }
    }
}