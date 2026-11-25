using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using FunGlobalSDK.Analytics.Tracking.Models;
using FunGlobalSDK.Analytics.Tracking.Providers.Base;
using FunGlobalSDK.Config;
using FunGlobalSDK.Public.Common;
using FunGlobalSDK.Public.Core;
using FunGlobalSDK.Utils;
using Newtonsoft.Json;
using UnityEngine;


#if APPSFLYER_SDK_ENABLE
using AppsFlyerSDK;
using FunGlobalSDK.Public;
#endif
#if APPSFLYER_SDK_ENABLE && UNITY_ANDROID && FIREBASE_ANALYTIC_ENABLE
using Firebase.Messaging;
#endif

namespace FunGlobalSDK.Analytics.Tracking.Providers.AppsFlyer
{
    internal class FGAppsFlyerTrackingService : FGMonoAutoSingleton<FGAppsFlyerTrackingService>, IFGTrackingService
#if APPSFLYER_SDK_ENABLE
        , AppsFlyerSDK.IAppsFlyerConversionData,
        IAppsFlyerPurchaseValidation, // For purchase validation callbacks  
        IAppsFlyerPurchaseRevenueDataSource,
        IAppsFlyerPurchaseRevenueDataSourceStoreKit2
#endif
    {
        private bool _isInitialized;
        public static string devKey;
        public static string appId;

        /// <summary>
        /// Guard idempotent — AppsFlyer chỉ được tính là "một provider đã về" đúng một lần.
        /// <see cref="Initialize"/> có 2 đường thoát (bật/tắt symbol) và là singleton sống qua scene,
        /// nên fire trùng là chuyện có thật.
        /// </summary>
        private bool _hasSignalledReady;

        private void SignalReady()
        {
            if (_hasSignalledReady) return;
            _hasSignalledReady = true;
            FGEvent.Tracking.OnProviderReady?.Invoke(FGEvent.ProviderType.AppsFlyer);
        }

#if APPSFLYER_SDK_ENABLE
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void AutoInit()
        {
            _ = Instance;
            DontDestroyOnLoad(Instance);
            var cfg = FGConfigController.MainConfig;
            if (cfg?.appsflyer == null)
            {
                FGLogHelper.Error("[AppsFlyer] AutoInit failed: config or appsflyer is null.");
                return;
            }

            devKey = cfg.appsflyer.devKey;
            appId = cfg.appsflyer.iosAppId;
            FGLogHelper.Log("[AppsFlyer] AutoInit with devKey: " + devKey + " and appId: " + appId);
            // ⚠️ Must pass Instance as 3rd param → AppsFlyer will send conversion callbacks to this object
            AppsFlyerSDK.AppsFlyer.initSDK(devKey, appId, Instance);
            AppsFlyerSDK.AppsFlyer.OnDeepLinkReceived -= OnDeepLink;
            AppsFlyerSDK.AppsFlyer.OnDeepLinkReceived += OnDeepLink;
        }

#endif

        public void Initialize(bool isConsent, bool isATTAuthorized)
        {
#if APPSFLYER_SDK_ENABLE
            if (_isInitialized)
                return;

            _isInitialized = true;
#if UNITY_IOS
            AppsFlyerSDK.AppsFlyer.waitForATTUserAuthorizationWithTimeoutInterval(60);
            FGLogHelper.Log($"[AppsFlyer] ATT authorized: {isATTAuthorized}");
#endif
            AppsFlyerPurchaseConnector.init(this, Store.GOOGLE);
#if APPSFLYER_CONNECTOR_SANDBOX
            AppsFlyerPurchaseConnector.setIsSandbox(true);
#endif
            // Configure StoreKit version (iOS only) - SK1 is the default
            AppsFlyerPurchaseConnector.setStoreKitVersion(StoreKitVersion.SK2);

            // Enable automatic logging for subscriptions and in-app purchases
            AppsFlyerPurchaseConnector.setAutoLogPurchaseRevenue(
                AppsFlyerAutoLogPurchaseRevenueOptions.AppsFlyerAutoLogPurchaseRevenueOptionsAutoRenewableSubscriptions,
                AppsFlyerAutoLogPurchaseRevenueOptions.AppsFlyerAutoLogPurchaseRevenueOptionsInAppPurchases
            );

            // Enable purchase validation callbacks
            AppsFlyerPurchaseConnector.setPurchaseRevenueValidationListeners(true);

            // Set data sources for additional parameters (iOS) - SK1
            AppsFlyerPurchaseConnector.setPurchaseRevenueDataSource(this);
            // Set data sources for additional parameters (iOS) - SK2
            AppsFlyerPurchaseConnector.setPurchaseRevenueDataSourceStoreKit2(this);
            AppsFlyerPurchaseConnector.build();
            AppsFlyerPurchaseConnector.startObservingTransactions();

            // CUID phai set TRUOC startSDK: dat sau thi dong install trong AF raw data khong mang
            // Customer User ID, chi cac in-app event ve sau moi co.
            AppsFlyerSDK.AppsFlyer.setCustomerUserId(FGIdentity.UserId);
            AppsFlyerSDK.AppsFlyer.startSDK();
            FGInitFunnel.Started(FGInitFunnel.Step.AppsFlyer);
            FGInitFunnel.StartTimeout(FGInitFunnel.Step.AppsFlyer);
            FGLogHelper.Log($"[AppsFlyer] SDK started with UserId: {FGIdentity.UserId}");
#if UNITY_ANDROID && FIREBASE_ANALYTIC_ENABLE
            // KHÔNG đụng FirebaseMessaging ngay — Firebase provider init song song và
            // có thể chưa CheckAndFixDependencies xong → sẽ ném lỗi "call before
            // CheckAndFixDependencies". Đợi FirebaseInitComplete (chỉ fire khi Firebase
            // đã sẵn sàng) rồi mới subscribe.
            if (FGEvent.InitEvent.FirebaseReady)
                OnFirebaseReadyForFCM();
            else
                FGEvent.InitEvent.FirebaseInitComplete += OnFirebaseReadyForFCM;
#endif
            SignalReady();


#if UNITY_IAP_4
            try
            {
                AppsFlyerPurchaseConnector.init(FGSDK.Instance, Store.GOOGLE);  
                AppsFlyerPurchaseConnector.setAutoLogPurchaseRevenue(
                    AppsFlyerAutoLogPurchaseRevenueOptions.AppsFlyerAutoLogPurchaseRevenueOptionsAutoRenewableSubscriptions,
                    AppsFlyerAutoLogPurchaseRevenueOptions.AppsFlyerAutoLogPurchaseRevenueOptionsInAppPurchases
                );
#if APPSFLYER_CONNECTOR_SANDBOX
            AppsFlyerPurchaseConnector.setIsSandbox(true);
#endif
                AppsFlyerPurchaseConnector.build();
                AppsFlyerPurchaseConnector.startObservingTransactions();
                FGLogHelper.Log("[AppsFlyer] - AppsFlyer Connector initialized successfully");
            }
            catch (Exception e)
            {
                FGLogHelper.Error($"[AppsFlyer] - Failed to initialize AppsFlyer Connector: {e.Message}");
            }
#endif
#else
            SignalReady();
#endif

            FGEvent.InitEvent.AppsFlyerInitComplete?.Invoke();
            FGLogHelper.Log("[AppsFlyer] Initialized");
        }

        public void LogEvent(FGTrackingEvent trackingEvent)
        {
#if APPSFLYER_SDK_ENABLE
            if (!_isInitialized || trackingEvent == null)
            {
                FGLogHelper.Error($"[FG Tracking] LogEvent failed: FGTracking is isInitialized = {_isInitialized} or " +
                                  $"trackingEvent is null = {trackingEvent == null}.");

                return;
            }

            Dictionary<string, string> parameters = null;

            if (trackingEvent.Parameters != null)
            {
                parameters = new Dictionary<string, string>();
                foreach (var kv in trackingEvent.Parameters)
                {
                    parameters[kv.Key] = kv.Value?.ToString() ?? "";
                }
            }

            if (trackingEvent.EventName == FGConstValue.AF_Revenue)
            {
                FGLogHelper.TrackingLog(
                    "[AppsFlyer] AF_Revenue SKIPPED — Connector handles it at native layer (both IAP4/IAP5). Avoid double count.");
                var logRevenue =
                    new AFAdRevenueData("applovinmax", MediationNetwork.ApplovinMax, "USD",
                        (double)trackingEvent.Parameters["af_revenue"]);
                var adsDict = new Dictionary<string, string>();
                adsDict["ad_revenue_ad_unit"] = trackingEvent.Parameters["ad_revenue_ad_unit"].ToString();
                adsDict["ad_revenue_ad_type"] = trackingEvent.Parameters["ad_revenue_ad_type"].ToString();
                AppsFlyerSDK.AppsFlyer.logAdRevenue(logRevenue, adsDict);
            }
            else
            {
                AppsFlyerSDK.AppsFlyer.sendEvent(trackingEvent.EventName, parameters);
            }

            var sb = new System.Text.StringBuilder();
            sb.Append($"[AppsFlyer] Event: {trackingEvent.EventName}");
            if (parameters != null && parameters.Count > 0)
            {
                sb.Append(" | Params: ");
                foreach (var kvp in parameters)
                    sb.Append($"{kvp.Key}={FGUtils.FormatObject(kvp.Value)} | ");
            }
            else
            {
                sb.Append(" | Params: (none)");
            }

            FGLogHelper.TrackingLog(sb.ToString());
#else
            if (trackingEvent == null) return;
            FGLogHelper.TrackingLog($"[AppsFlyer][DISABLED] Event: {trackingEvent?.EventName} (SDK not enabled)");
#endif
        }


        private Dictionary<string, string> CorrectParams(Dictionary<string, object> oldParams)
        {
            if (oldParams == null)
            {
                return new Dictionary<string, string>();
            }

            return oldParams.ToDictionary(
                kv => kv.Key,
                kv => kv.Value switch
                {
                    float f => f.ToString(CultureInfo.InvariantCulture),
                    double d => d.ToString(CultureInfo.InvariantCulture),
                    long l => l.ToString(CultureInfo.InvariantCulture),
                    int i => i.ToString(CultureInfo.InvariantCulture),
                    _ => kv.Value?.ToString() ?? string.Empty
                }
            );
        }

        public void SetConsent(bool consent, bool isATTAuthorized)
        {
#if APPSFLYER_SDK_ENABLE
            // Ads personalization requires both UMP consent AND ATT authorization
            bool canPersonalizeAds = consent && isATTAuthorized;

            var afConsent = new AppsFlyerConsent(
                isUserSubjectToGDPR: true,
                hasConsentForDataUsage: consent,
                hasConsentForAdsPersonalization: canPersonalizeAds,
                hasConsentForAdStorage: consent
            );

            AppsFlyerSDK.AppsFlyer.setConsentData(afConsent);
            FGLogHelper.Log(
                $"[AppsFlyer] SetConsent — DataUsage: {consent}, AdsPersonalization: {canPersonalizeAds}, ATT: {isATTAuthorized}");
#else
            FGLogHelper.Log($"[AppsFlyer - Consent]: {consent}, ATT: {isATTAuthorized}");
#endif
        }

        public void SetUserProperties(Dictionary<string, object> userpropertiesParam)
        {
#if APPSFLYER_SDK_ENABLE
            // if (!_isInitialized)
            // {
            //     FGLogHelper.Warning("[AppsFlyer] SetUserProperties: SDK not initialized yet.");
            //     return;
            // }
            //
            // if (userpropertiesParam == null || userpropertiesParam.Count == 0)
            // {
            //     FGLogHelper.Warning("[AppsFlyer] SetUserProperties: params are null or empty.");
            //     return;
            // }

            // try
            // {
            //     // AppsFlyer.setAdditionalData requires Dictionary<string, string>
            //     var converted = new Dictionary<string, string>();
            //     foreach (var kv in userpropertiesParam)
            //         converted[kv.Key] = kv.Value?.ToString() ?? "";
            //
            //     AppsFlyerSDK.AppsFlyer.setAdditionalData(converted);
            //     FGLogHelper.TrackingLog($"[AppsFlyer] SetUserProperties: {JsonConvert.SerializeObject(converted)}");
            // }
            // catch (Exception e)
            // {
            //     FGLogHelper.Error($"[AppsFlyer] SetUserProperties failed: {e.Message}");
            // }
#endif
        }

        public void SaveUserId(string userId)
        {
#if APPSFLYER_SDK_ENABLE

            if (!_isInitialized)
            {
                FGLogHelper.Error("[AppsFlyer] Not initialized: Cannot save userId!");
                return;
            }

            if (string.IsNullOrEmpty(userId))
            {
                FGLogHelper.Error("[AppsFlyer] - UserId is empty: Cannot save!");
                return;
            }

            try
            {
                AppsFlyerSDK.AppsFlyer.setCustomerUserId(userId);
                FGLogHelper.TrackingLog($"[AppsFlyer] - Saved userId: {userId}");
            }
            catch (Exception e)
            {
                FGLogHelper.Error($"[AppsFlyer] - Failed to save userId: {e.Message}");
            }
#endif
        }

        private static void OnDeepLink(object sender, EventArgs args)
        {
#if APPSFLYER_SDK_ENABLE
            var deepLinkEventArgs = args as DeepLinkEventsArgs;
            if (deepLinkEventArgs == null)
            {
                FGLogHelper.Error($"[AppsFlyer] - Received deep link event with invalid args: {args}");
                return;
            }

            switch (deepLinkEventArgs.status)
            {
                case DeepLinkStatus.FOUND:
                    bool isDeferred = deepLinkEventArgs.isDeferred();
                    if (isDeferred)
                    {
                        Dictionary<string, object> deepLinkParamsDictionary = null;
#if UNITY_IOS && !UNITY_EDITOR
                        if (deepLinkEventArgs.deepLink.ContainsKey("click_event") && deepLinkEventArgs.deepLink["click_event"] != null)
                        {
                            deepLinkParamsDictionary =
 deepLinkEventArgs.deepLink["click_event"] as Dictionary<string, object>;
                        }
#elif UNITY_ANDROID && !UNITY_EDITOR
                        deepLinkParamsDictionary = deepLinkEventArgs.deepLink;
#endif
                        if (deepLinkParamsDictionary != null && deepLinkParamsDictionary.Count > 0)
                        {
                            string deepLinkValue = deepLinkParamsDictionary.ContainsKey("deep_link_value")
                                ? deepLinkParamsDictionary["deep_link_value"]?.ToString() ?? string.Empty
                                : string.Empty;

                            string sub1Str = deepLinkParamsDictionary.ContainsKey("deep_link_sub1")
                                ? deepLinkParamsDictionary["deep_link_sub1"]?.ToString() ?? "0"
                                : "0";
                            int sub1 = 0;
                            FGLogHelper.Log($"DeepLink sub1 value: {sub1Str}");
                            FGEvent.Deeplink.OnDeferredDeepLinkReceived?.Invoke(deepLinkValue, sub1);
                        }
                        else
                        {
                            FGLogHelper.Warning(
                                $"[AppsFlyer] - Deferred deep link params are empty or invalid: {deepLinkEventArgs.deepLink}");
                        }
                    }
                    else
                    {
                        FGLogHelper.Log(
                            $"[AppsFlyer] - Received direct deep link (not deferred), skipping AppsFlyer processing. Deep link data: {JsonConvert.SerializeObject(deepLinkEventArgs.deepLink)}");
                    }

                    break;

                case DeepLinkStatus.NOT_FOUND:
                    FGLogHelper.Log($"[AppsFlyer] - Deep link not found");
                    break;

                default:
                    FGLogHelper.Error($"[AppsFlyer] - Deep link error (status: {deepLinkEventArgs.status})");
                    break;
            }
#endif
        }
#if APPSFLYER_SDK_ENABLE


        private static Dictionary<string, object> ConversionData = new Dictionary<string, object>();

        public void onConversionDataSuccess(string conversionData)
        {
            AppsFlyerSDK.AppsFlyer.AFLog("onConversionDataSuccess", conversionData);
            ConversionData = AppsFlyerSDK.AppsFlyer.CallbackStringToDictionary(conversionData);
            if (ConversionData == null)
            {
                FGLogHelper.Warning("[AppsFlyer] onConversionDataSuccess: parsed data is null");
                FGInitFunnel.Complete(FGInitFunnel.Step.AppsFlyer, FGInitFunnel.Fail);
                return;
            }


            string mediaSource = ConversionData.ContainsKey("media_source")
                ? ConversionData["media_source"]?.ToString()
                : "";
            string campaign = ConversionData.ContainsKey("campaign") ? ConversionData["campaign"]?.ToString() : "";
            string adGroup = ConversionData.ContainsKey("adgroup") ? ConversionData["adgroup"]?.ToString() : "";
            string adSet = ConversionData.ContainsKey("adset") ? ConversionData["adset"]?.ToString() : "";
            string adSetId = ConversionData.ContainsKey("adset_id") ? ConversionData["adset_id"]?.ToString() : "";
            string afStatus = ConversionData.ContainsKey("af_status")
                ? ConversionData["af_status"]?.ToString()
                : "";

            FGLogHelper.Log($"[AppsFlyer] af_status={afStatus} | media_source={mediaSource} | campaign={campaign} | adgroup={adGroup}");

            FGInitFunnel.Complete(FGInitFunnel.Step.AppsFlyer, FGInitFunnel.Success,
                string.IsNullOrEmpty(afStatus)
                    ? null
                    : new Dictionary<string, object> { { "af_status", afStatus } });

            FGAttribution.Resolve(afStatus, ReadBool(ConversionData, "is_first_launch"), mediaSource, campaign);

            var paramUserproperties = new Dictionary<string, object>
            {
                { "media_source", mediaSource },
                { "campaign", campaign },
                { "ad_group", adGroup },
                { "adset_id", adSetId },
                { "ad_set", adSet }
            };
            FGSDK.Instance.SetUserProperties(paramUserproperties);
        }

        private static bool ReadBool(Dictionary<string, object> data, string key)
        {
            if (data == null || !data.ContainsKey(key)) return false;

            var value = data[key];
            if (value is bool b) return b;

            return bool.TryParse(value?.ToString(), out var parsed) && parsed;
        }

        public void onConversionDataFail(string error)
        {
            FGLogHelper.Log("[AppsFlyer] onConversionDataFail : " + error);
            FGInitFunnel.Complete(FGInitFunnel.Step.AppsFlyer, FGInitFunnel.Fail);
        }

        public void onAppOpenAttribution(string attributionData)
        {
            FGLogHelper.Log("[AppsFlyer] onAppOpenAttribution : " + attributionData);
        }

        public void onAppOpenAttributionFailure(string error)
        {
            FGLogHelper.Log("[AppsFlyer] onAppOpenAttributionFailure : " + error);
        }
#endif
        public void didReceivePurchaseRevenueValidationInfo(string validationInfo)
        {
        }

        public void didReceivePurchaseRevenueError(string error)
        {
        }

        /// <summary>
        /// Callback từ IAppsFlyerPurchaseRevenueDataSource (iOS SK1 / Android).
        /// Được AppsFlyer Connector gọi tự động trước khi gửi af_purchase.
        /// Trả về các param bổ sung đính kèm vào event af_purchase trên dashboard.
        /// </summary>
        public Dictionary<string, object> PurchaseRevenueAdditionalParametersForProducts(HashSet<object> products,
            HashSet<object> transactions)
        {
            return null;
        }

        /// <summary>
        /// Callback từ IAppsFlyerPurchaseRevenueDataSourceStoreKit2 (iOS SK2 only).
        /// Tương tự hàm trên nhưng dành riêng cho StoreKit 2.
        /// </summary>
        public Dictionary<string, object> PurchaseRevenueAdditionalParametersStoreKit2ForProducts(
            HashSet<object> products, HashSet<object> transactions)
        {
            return null;
        }

#if APPSFLYER_SDK_ENABLE && UNITY_ANDROID && FIREBASE_ANALYTIC_ENABLE
        private void OnDestroy()
        {
            FGEvent.InitEvent.FirebaseInitComplete -= OnFirebaseReadyForFCM;
            FirebaseMessaging.TokenReceived -= OnFCMTokenReceived;
        }

        // Chạy SAU khi Firebase đã CheckAndFixDependencies xong → an toàn để đụng FirebaseMessaging.
        private void OnFirebaseReadyForFCM()
        {
            FGEvent.InitEvent.FirebaseInitComplete -= OnFirebaseReadyForFCM;
            FirebaseMessaging.TokenReceived += OnFCMTokenReceived;
            FGLogHelper.Log("[AppsFlyer] Subscribed to FCM token for uninstall measurement");
        }

        private static void OnFCMTokenReceived(object sender, TokenReceivedEventArgs e)
        {
            AppsFlyerSDK.AppsFlyer.updateServerUninstallToken(e.Token);
            FGLogHelper.Log($"[AppsFlyer] FCM token updated for uninstall measurement: {e.Token}");
        }
#endif
    }
}