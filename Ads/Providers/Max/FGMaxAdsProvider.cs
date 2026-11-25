using System;
using System.Collections;
using System.Collections.Generic;
using FunGlobalSDK.Ads.Core;
using FunGlobalSDK.Ads.Providers.Base;
using FunGlobalSDK.Config;
using FunGlobalSDK.Public.Common;
using FunGlobalSDK.Public.Core;
using FunGlobalSDK.Public.Consent;
using FunGlobalSDK.Utils;
using UnityEngine;
using FunGlobalSDK.Public;

#if APPLOVIN_MAX_ENABLE
#endif

namespace FunGlobalSDK.Ads.Providers.Max
{
    internal class FGMaxAdsProvider : IFGAdsProvider
    {
        public event Action OnInitialized;
        public event Action OnInterstitialComplete;
        public event Action<string> OnInitializationFailed;
        public event Action OnRewardComplete;
        public event Action<string> OnRewardFailed;
        public event Action OnBannerLoaded;

        private string lastInterPlacement = "first";
        private string lastRewardPlacement = "first";
        private string lastAOPlacement = "first";
        private string lastBNPlacement = "first";
        private string lastMRECPlacement = "first";
        private bool _isInitialized;

        // Country code do AppLovin geo-detect (IP/carrier), set ngay trong OnSdkInitialized.
        // Bất biến sau init → an toàn đọc live. Dùng để route AppOpen theo nước (vd RU dùng MAX).
        public string CountryCode { get; private set; }

        private bool mrecAdLoaded;
        private bool _mrecCreated; // MAX MRec phải CreateMRec 1 lần trước khi Show; sau đó tự refresh
        private FGAdsOrchestrator orchestrator;
        private FGMaxAdUnits adsConfig;

        private Dictionary<string, object> interstitialParams;
        private Dictionary<string, object> rewardedParams;
        private Dictionary<string, object> AOParams;
        private Dictionary<string, object> BNParams;
        private Dictionary<string, object> MRECParams;

        private bool _isInit;
        private bool _isBannerShowing;
        private bool _isBannerLoaded;
        private bool _isBannerCreated; // CreateBanner chỉ được gọi 1 lần duy nhất
        private bool showAOAfterAds;

        // ─── Retry config ──────────────────────────────────────────────────
        private const int MaxRetryAttempts = 8; // tối đa 5 lần retry
        private const float BaseRetryDelay = 2f; // lần đầu chờ 2s, sau đó 4s, 8s, 16s, 32s

        private int _interRetryCount;
        private int _rewardRetryCount;
        private int _bannerRetryCount;
        private int _appOpenRetryCount;
        private int _mrecRetryCount;

        // ─── Waterfall theo tầng giá sàn (chỉ Interstitial + Rewarded) ─────
        // Tầng đang thử nạp. Fail thì +1 xuống tầng dưới NGAY; rơi hết tầng thì hẹn giờ retry,
        // mà điểm vào retry là LoadInterstitial/LoadRewarded — hai hàm đó đặt lại index về 0.
        // Nhờ vậy mọi lần bắt đầu lại đều từ tầng cao nhất: sau khi ad đóng, sau khi retry, và
        // lúc auto-load đầu tiên — cùng một đường, không có nhánh riêng nào để lệch.
        private int _interFloorIndex;
        private int _rewardFloorIndex;

        private int _interRequestCount;
        private int _rewardRequestCount;
        private int _appOpenRequestCount;

        private string _lastPlayMode;
        private double _lastLevel;
        private DateTime _interLoadStart;
        private DateTime _rewardLoadStart;
        private DateTime _bannerLoadStart;
        private DateTime _appOpenLoadStart;
        private DateTime _mrecLoadStart;

        private DateTime _interShowStart;
        private DateTime _rewardShowStart;
        private DateTime _appOpenShowStart;
        private DateTime _bannerShowStart;
        private DateTime _mrecShowStart;

        private string _interLastLoadReason;
        private string _rewardLastLoadReason;
        private string _bannerLastLoadReason;
        private string _appOpenLastLoadReason;
        private string _mrecLastLoadReason;

        private bool _rewardGranted;

        // Callback trượt thưởng của lời gọi ShowRewarded hiện tại. Đi cặp với OnRewardComplete:
        // cái nào chạy thì cả hai cùng bị xoá, đảm bảo đúng một callback bắn một lần.
        private Action<string> _onRewardFailedCb;

        // Xoá TRƯỚC khi gọi: callback của game có thể gọi lại ShowRewarded ngay trong thân nó.
        private static void Fire(ref Action<string> cb, string reason)
        {
            var c = cb;
            cb = null;
            c?.Invoke(reason);
        }

        public FGMaxAdsProvider(FGMaxAdUnits config)
        {
            adsConfig = config;
        }
        /// <summary>
        /// Retry load ad sau delay = BaseRetryDelay * 2^retryCount (exponential backoff).
        /// retryCount được reset về 0 khi load thành công.
        /// </summary>
        private void RetryLoadAd(int retryCount, Action loadAction, string adFormat)
        {
            if (retryCount >= MaxRetryAttempts)
            {
#if APPLOVIN_MAX_ENABLE
                FGLogHelper.Warning($"[Ads MAX][{adFormat}] Max retry ({MaxRetryAttempts}) reached. Stop retrying.");
#endif
                return;
            }

            float delay = BaseRetryDelay * (float)Math.Pow(2, retryCount); // 2, 4, 8, 16, 32
#if APPLOVIN_MAX_ENABLE
            FGLogHelper.Log($"[Ads MAX][{adFormat}] Retry #{retryCount + 1} in {delay}s...");
#endif
            FGMainThreadDispatcher.EnqueueCoroutine(RetryCoroutine(delay, loadAction));
        }

        private static IEnumerator RetryCoroutine(float delay, Action loadAction)
        {
            yield return new WaitForSecondsRealtime(delay);
            loadAction?.Invoke();
        }

        /// <summary>
        /// Tên tầng của một ad unit id, để gắn vào mọi event tracking. Format không chia tầng —
        /// và mọi id lạ — ra <c>"all"</c>, nên param này luôn có giá trị, không bao giờ rỗng.
        /// </summary>
        private string FloorOf(string adUnitId) => adsConfig?.FloorOf(adUnitId) ?? FGMaxFloors.All;

        private void LogAdRequest(string adUnitId, string adFormat, string adNetwork, string location, bool success, string reason, double value, int requestCount = 0)
        {
            var param = new Dictionary<string, object>
            {
                { "play_mode", _lastPlayMode },
                { "level", _lastLevel },
                { "ad_platform", FGConstValue.applovin_max_sdk },
                { FGConstValue.Floor, FloorOf(adUnitId) },
                { "ad_network", adNetwork },
                { FGConstValue.AdFormat, adFormat },
                { "location", location },
                { "success", success ? "true" : "false" },
                { "reason", reason?.ToLower() ?? "unknown" },
                { "value", value },
                { "request_count", requestCount },
                { "unit_id", adUnitId },
                { FGConstValue.AdUnitId, adUnitId },
            };
            FGSDK.Instance.LogEvent(FGConstValue.AdRequest, param, FGEvent.ProviderType.Firebase);
        }

        private void LogAdDisplay(string adUnitId, string adFormat, string adNetwork, string location, bool success, string reason, double value)
        {
            var param = new Dictionary<string, object>
            {
                { "play_mode", _lastPlayMode },
                { "level", _lastLevel },
                { "ad_platform", FGConstValue.applovin_max_sdk },
                { FGConstValue.Floor, FloorOf(adUnitId) },
                { "ad_network", adNetwork },
                { FGConstValue.AdFormat, adFormat },
                { "location", location },
                { "success", success ? "true" : "false" },
                { "reason", reason?.ToLower() ?? "unknown" },
                { "value", value },
                { FGConstValue.AdUnitId, adUnitId }
            };
            FGSDK.Instance.LogEvent(FGConstValue.AdDisplay, param, FGEvent.ProviderType.Firebase);
        }

        private void LogAdCompleted(string adUnitId, string adFormat, string adNetwork, string location, bool success, double value)
        {
            var param = new Dictionary<string, object>
            {
                { "play_mode", _lastPlayMode },
                { "level", _lastLevel },
                { "ad_platform", FGConstValue.applovin_max_sdk },
                { FGConstValue.Floor, FloorOf(adUnitId) },
                { "ad_network", adNetwork },
                { FGConstValue.AdFormat, adFormat },
                { "location", location },
                { "success", success ? "true" : "false" },
                { "value", value },
                { FGConstValue.AdUnitId, adUnitId }
            };
            FGSDK.Instance.LogEvent(FGConstValue.AdCompleted, param, FGEvent.ProviderType.Firebase);
        }

        public void Initialize(FGAdsOrchestrator orchestrator)
        {
#if APPLOVIN_MAX_ENABLE
            if (_isInit) return;
            _isInit = true;
            FGLogHelper.Log("[Ads MAX] Initializing...");
            MaxSdkCallbacks.OnSdkInitializedEvent += OnSdkInitialized;
            FGEvent.InitEvent.OnSDKReady += AutoLoadAd;

            // GDPR/CCPA: phải set consent vào MAX TRƯỚC InitializeSdk().
            // Nếu thiếu bước này, ở vùng EEA/GDPR MAX coi như chưa có quyền và
            // KHÔNG chia sẻ impression-level ad revenue cho attribution partner
            // (AppsFlyer) → AF không nhận được revenue.
            // https://support.applovin.com/en/max/unity/overview/privacy
#if DISABLE_SDK_DEBUGGER
            DisableMaxLogging();
#endif
            ApplyPrivacyConsent();

            // Phai goi TRUOC InitializeSdk, neu khong User-Level Ad Revenue khong gan duoc
            // impression vao user nao.
            MaxSdk.SetUserId(FGIdentity.UserId);

            this.orchestrator = orchestrator;
            MaxSdk.InitializeSdk();
#else
            OnInitializationFailed?.Invoke("MAX SDK not installed.");
#endif
        }

#if APPLOVIN_MAX_ENABLE
        // Forward trạng thái consent (đã lấy từ Google UMP ở bước FGConsentManager)
        // sang MAX. Phải gọi TRƯỚC MaxSdk.InitializeSdk().
        // - hasUserConsent = true khi user đã đồng ý (Obtained) hoặc vùng không yêu cầu (NotRequired)
        // - doNotSell = false: không opt-out CCPA (mặc định cho phép data flow)
        private void ApplyPrivacyConsent()
        {
            try
            {
                bool hasConsent = FGConsentManager.Instance.HasConsentForAds();
                MaxSdk.SetHasUserConsent(hasConsent);
                MaxSdk.SetDoNotSell(false);
                FGLogHelper.Log(
                    $"[Ads MAX] Privacy consent applied before init — hasUserConsent={hasConsent}, doNotSell=false");
            }
            catch (Exception e)
            {
                FGLogHelper.Error($"[Ads MAX] Failed to apply privacy consent: {e.Message}");
            }
        }

#if DISABLE_SDK_DEBUGGER
        // Phai goi TRUOC MaxSdk.InitializeSdk() - cum log on nhat cua MAX la luc init.
        // SetExtraParameter("disable_all_logs") di qua HandleExtraParameter nen bat co
        // MaxSdk.DisableAllLogs (tang C#, chan MaxSdkLogger) roi forward xuong native.
        // Property do la internal + private set nen khong set truc tiep duoc.
        private void DisableMaxLogging()
        {
            try
            {
                MaxSdk.SetExtraParameter("disable_all_logs", "true");
                MaxSdk.SetVerboseLogging(false);
                MaxSdk.SetCreativeDebuggerEnabled(false);
            }
            catch (Exception)
            {
                // Log ra day thi tu pha dung thu vua duoc yeu cau tat.
            }
        }
#endif

        private void OnSdkInitialized(MaxSdkBase.SdkConfiguration config)
        {
            _isInitialized = true;
            CountryCode = config.CountryCode;

            FGLogHelper.Log($"[Ads MAX] SDK Initialized. Country: {CountryCode}");
            if (FGSDK.Instance.IsRemoteConfigReady())
            {
                showAOAfterAds = FGSDK.Instance.GetRemoteConfigBool("showAOAfterAds", false);
            }

            FGEvent.InitEvent.ApplovinInitComplete?.Invoke();
            RegisterCallbacks();
            OnInitialized?.Invoke();
            FGInitStateMachine.SetReady(FGEvent.FGInitState.Ads);
            
            FGInitStateMachine.SetReady(FGEvent.FGInitState.Ads);
        }
#endif

        private void AutoLoadAd()
        {
            if (!FGInternetChecker.Instance.IsConnected) return;

            if (false)
                LoadRewarded();
            if (FGInternalData.IsRemoveAds) return;

            if (false)
                LoadBanner();

            if (false)
                LoadInterstitial();

            if (false)
                LoadAppOpen();

            if (false)
                LoadMRec();
        }


        private void RegisterCallbacks()
        {
#if APPLOVIN_MAX_ENABLE
            RegisterRewardedCallbacks();
            if (FGInternalData.IsRemoveAds) return;
            RegisterInterstitialCallbacks();
            RegisterBannerCallbacks();
            RegisterAppOpenCallbacks();
            RegisterMRecCallbacks();
#endif
        }
#if APPLOVIN_MAX_ENABLE
        private void RegisterInterstitialCallbacks()
        {
            if (FGInternalData.IsRemoveAds) return;
            FGLogHelper.Log("[Ads MAX] Registering Interstitial callbacks");
            MaxSdkCallbacks.Interstitial.OnAdLoadedEvent += OnInterstitialLoadedEvent;
            MaxSdkCallbacks.Interstitial.OnAdLoadFailedEvent += OnInterstitialLoadFailedEvent;
            MaxSdkCallbacks.Interstitial.OnAdDisplayedEvent += OnInterstitialDisplayedEvent;
            MaxSdkCallbacks.Interstitial.OnAdClickedEvent += OnInterstitialClickedEvent;
            MaxSdkCallbacks.Interstitial.OnAdHiddenEvent += OnInterstitialHiddenEvent;
            MaxSdkCallbacks.Interstitial.OnAdDisplayFailedEvent += OnInterstitialAdFailedToDisplayEvent;
            MaxSdkCallbacks.Interstitial.OnAdRevenuePaidEvent += OnInterstitialAdRevenuePaidEvent;
        }

        private void RegisterRewardedCallbacks()
        {
            FGLogHelper.Log("[Ads MAX] Registering Rewarded callbacks");
            MaxSdkCallbacks.Rewarded.OnAdLoadedEvent += OnRewardedAdLoadedEvent;
            MaxSdkCallbacks.Rewarded.OnAdLoadFailedEvent += OnRewardedAdLoadFailedEvent;
            MaxSdkCallbacks.Rewarded.OnAdDisplayedEvent += OnRewardedAdDisplayedEvent;
            MaxSdkCallbacks.Rewarded.OnAdClickedEvent += OnRewardedAdClickedEvent;
            MaxSdkCallbacks.Rewarded.OnAdRevenuePaidEvent += OnRewardedAdRevenuePaidEvent;
            MaxSdkCallbacks.Rewarded.OnAdHiddenEvent += OnRewardedAdHiddenEvent;
            MaxSdkCallbacks.Rewarded.OnAdDisplayFailedEvent += OnRewardedAdFailedToDisplayEvent;
            MaxSdkCallbacks.Rewarded.OnAdReceivedRewardEvent += OnRewardedAdReceivedRewardEvent;
        }

        private void RegisterBannerCallbacks()
        {
            if (FGInternalData.IsRemoveAds) return;
            FGLogHelper.Log("[Ads MAX] Registering Banner callbacks");
            MaxSdkCallbacks.Banner.OnAdLoadedEvent += OnBannerAdLoadedEvent;
            MaxSdkCallbacks.Banner.OnAdLoadFailedEvent += OnBannerAdLoadFailedEvent;
            MaxSdkCallbacks.Banner.OnAdClickedEvent += OnBannerAdClickedEvent;
            MaxSdkCallbacks.Banner.OnAdRevenuePaidEvent += OnBannerAdRevenuePaidEvent;
        }

        private void RegisterAppOpenCallbacks()
        {
            if (FGInternalData.IsRemoveAds) return;
            FGLogHelper.Log("[Ads MAX] Registering AppOpen callbacks");
            MaxSdkCallbacks.AppOpen.OnAdLoadedEvent += OnAppOpenLoadedEvent;
            MaxSdkCallbacks.AppOpen.OnAdLoadFailedEvent += OnAppOpenLoadFailedEvent;
            MaxSdkCallbacks.AppOpen.OnAdDisplayedEvent += OnAppOpenDisplayedEvent;
            MaxSdkCallbacks.AppOpen.OnAdClickedEvent += OnAppOpenClickedEvent;
            MaxSdkCallbacks.AppOpen.OnAdHiddenEvent += OnAppOpenHiddenEvent;
            MaxSdkCallbacks.AppOpen.OnAdDisplayFailedEvent += OnAppOpenAdFailedToDisplayEvent;
            MaxSdkCallbacks.AppOpen.OnAdRevenuePaidEvent += OnAppOpenAdRevenuePaidEvent;
        }

        private void RegisterMRecCallbacks()
        {
            if (FGInternalData.IsRemoveAds) return;
            FGLogHelper.Log("[Ads MAX] Registering MRec callbacks");
            MaxSdkCallbacks.MRec.OnAdLoadedEvent += OnMRecAdLoadedEvent;
            MaxSdkCallbacks.MRec.OnAdLoadFailedEvent += OnMRecAdLoadFailedEvent;
            MaxSdkCallbacks.MRec.OnAdClickedEvent += OnMRecAdClickedEvent;
            MaxSdkCallbacks.MRec.OnAdRevenuePaidEvent += OnMRecAdRevenuePaidEvent;
        }


        private static string ClassifyAdError(MaxSdkBase.ErrorInfo errorInfo)
        {
            if (errorInfo == null) return "unknown";
            switch (errorInfo.Code)
            {
                case MaxSdkBase.ErrorCode.NoFill:
                    return "no_fill";
                case MaxSdkBase.ErrorCode.NetworkTimeout:
                    return "timeout";
                case MaxSdkBase.ErrorCode.NetworkError:
                case MaxSdkBase.ErrorCode.NoNetwork:
                    return "network";
                case MaxSdkBase.ErrorCode.InvalidAdUnitId:
#if UNITY_IOS || UNITY_IPHONE
                case MaxSdkBase.ErrorCode.FullscreenAdInvalidViewController:
#endif
                    return "config";
                default:
                    return "unknown";
            }
        }

        private static string ClassifyDisplayError(MaxSdkBase.ErrorInfo errorInfo)
        {
            if (errorInfo == null) return "unknown";
            switch (errorInfo.Code)
            {
                case MaxSdkBase.ErrorCode.FullscreenAdNotReady:
                    return "not_ready";
                case MaxSdkBase.ErrorCode.FullscreenAdAlreadyShowing:
                    return "already_used";
                case MaxSdkBase.ErrorCode.AdDisplayFailed:
                    return "render_error";
                case MaxSdkBase.ErrorCode.NetworkError:
                case MaxSdkBase.ErrorCode.NetworkTimeout:
                case MaxSdkBase.ErrorCode.NoNetwork:
                    return "network";
#if UNITY_IOS || UNITY_IPHONE
                case MaxSdkBase.ErrorCode.FullscreenAdInvalidViewController:
#endif
#if UNITY_ANDROID
                case MaxSdkBase.ErrorCode.DontKeepActivitiesEnabled:
#endif
                case MaxSdkBase.ErrorCode.FullscreenAdLoadWhileShowing:
                    return "invalid_state";
                default:
                    return "unknown";
            }
        }

        #region Interstitial

        private void OnInterstitialLoadedEvent(string adUnitId, MaxSdkBase.AdInfo adInfo)
        {
            FGMainThreadDispatcher.EnqueueCallback(() =>
            {
                _interRetryCount = 0;
                _interLastLoadReason = null;
                var loadSecs = (DateTime.UtcNow - _interLoadStart).TotalSeconds;
                FGLogHelper.Log($"[Ads MAX][Interstitial] Loaded | adUnit:{adUnitId} | network:{adInfo?.NetworkName}");
                LogAdRequest(adUnitId, FGConstValue.Interstitial, adInfo?.NetworkName ?? "unknown", lastInterPlacement, true, "success", loadSecs, _interRequestCount);
                FGEvent.InitEvent.OnInterInitComplete?.Invoke(true);
                
                FGPublicEvent.Interstitial.OnInterstitialLoadedEvent?.Invoke(ToFGAdsInfo(adInfo, lastInterPlacement));
            });
        }

        private void OnInterstitialLoadFailedEvent(string adUnitId, MaxSdkBase.ErrorInfo errorInfo)
        {
            FGMainThreadDispatcher.EnqueueCallback(() =>
            {
                _interLastLoadReason = ClassifyAdError(errorInfo);
                var loadSecs = (DateTime.UtcNow - _interLoadStart).TotalSeconds;
                FGLogHelper.Error(
                    $"[Ads MAX][Interstitial] Load Failed | adUnit:{adUnitId} | code:{errorInfo?.Code} | msg:{errorInfo?.Message}");
                LogAdRequest(adUnitId, FGConstValue.Interstitial, "unknown", lastInterPlacement, false, _interLastLoadReason, loadSecs, _interRequestCount);
                FGEvent.InitEvent.OnInterInitComplete?.Invoke(false);
                FGPublicEvent.Interstitial.OnInterstitialFailedToLoadEvent?.Invoke(null);

                // Fail ở tầng trên thì xuống tầng dưới NGAY, không chờ: cả waterfall phải chạy
                // hết trong một nhịp, có hàng sớm chừng nào tốt chừng ấy. Chỉ khi rơi hết tầng mới
                // bắt đầu đếm giờ backoff — và nhịp retry đó quay lại từ tầng cao nhất.
                if (_interFloorIndex + 1 < adsConfig.Interstitial.FloorCount)
                {
                    _interFloorIndex++;
                    LoadInterstitialFloor();
                    return;
                }

                RetryLoadAd(_interRetryCount, LoadInterstitial, "Interstitial");
                _interRetryCount++;
            });
        }

        private void OnInterstitialDisplayedEvent(string adUnitId, MaxSdkBase.AdInfo adInfo)
        {
            FGMainThreadDispatcher.EnqueueCallback(() =>
            {
                var displaySecs = (DateTime.UtcNow - _interShowStart).TotalSeconds;
                FGLogHelper.Log(
                    $"[Ads MAX][Interstitial] Displayed | adUnit:{adUnitId} | network:{adInfo?.NetworkName}");
                LogAdDisplay(adUnitId, FGConstValue.Interstitial, adInfo?.NetworkName ?? "unknown", lastInterPlacement, true, "success", displaySecs);
                FGPublicEvent.Interstitial.OnInterstitialShownEvent?.Invoke(ToFGAdsInfo(adInfo, lastInterPlacement));
            });
        }

        private void OnInterstitialClickedEvent(string adUnitId, MaxSdkBase.AdInfo adInfo)
        {
            FGMainThreadDispatcher.EnqueueCallback(() =>
            {
                FGLogHelper.Log(
                    $"[Ads MAX][Interstitial] Clicked | adUnit:{adUnitId} | network:{adInfo?.NetworkName}");
                FGPublicEvent.Interstitial.OnInterstitialClickedEvent?.Invoke(ToFGAdsInfo(adInfo, lastInterPlacement));
            });
        }

        private void OnInterstitialHiddenEvent(string adUnitId, MaxSdkBase.AdInfo adInfo)
        {
            FGMainThreadDispatcher.EnqueueCallback(() =>
            {
                var completedSecs = (DateTime.UtcNow - _interShowStart).TotalSeconds;
                FGLogHelper.Log($"[Ads MAX][Interstitial] Hidden | adUnit:{adUnitId}");
                LogAdCompleted(adUnitId, FGConstValue.Interstitial, adInfo?.NetworkName ?? "unknown", lastInterPlacement, true, completedSecs);
                FGEvent.Ads.ResetAOAction?.Invoke();
                FGPublicEvent.Interstitial.OnInterstitialClosedEvent?.Invoke(ToFGAdsInfo(adInfo, lastInterPlacement));
                OnInterstitialComplete?.Invoke();
                OnInterstitialComplete = null;
                interstitialParams = null;
                LoadInterstitial();
            });
        }

        private void OnInterstitialAdFailedToDisplayEvent(string adUnitId, MaxSdkBase.ErrorInfo errorInfo,
            MaxSdkBase.AdInfo adInfo)
        {
            FGMainThreadDispatcher.EnqueueCallback(() =>
            {
                var displaySecs = (DateTime.UtcNow - _interShowStart).TotalSeconds;
                FGLogHelper.Error(
                    $"[Ads MAX][Interstitial] Display Failed | adUnit:{adUnitId} | code:{errorInfo?.Code} | msg:{errorInfo?.Message}");
                LogAdDisplay(adUnitId, FGConstValue.Interstitial, adInfo?.NetworkName ?? "unknown", lastInterPlacement, false, ClassifyDisplayError(errorInfo), displaySecs);
                // Nhánh fail PHẢI nhả cờ y như nhánh Hidden. ShowInterstitial đã đặt
                // openAppAction = Ads trước khi gọi Show; fail-to-display thì không có Hidden nào
                // tới nữa, bỏ qua đây là cờ kẹt Ads đến hết phiên và MỌI AppOpen sau đó bị ignore.
                FGEvent.Ads.ResetAOAction?.Invoke();

                FGPublicEvent.Interstitial.OnInterstitialFailedToShowEvent?.Invoke(ToFGAdsInfo(adInfo,
                    lastInterPlacement));

                OnInterstitialComplete?.Invoke();
                OnInterstitialComplete = null;
                interstitialParams = null;
                lastInterPlacement = null;

                LoadInterstitial();
            });
        }

        private void OnInterstitialAdRevenuePaidEvent(string adUnitId, MaxSdkBase.AdInfo adInfo)
        {
            FGMainThreadDispatcher.EnqueueCallback(() =>
            {
                var network = adInfo?.NetworkName ?? "unknown";
                // QA: log rõ raw value để phân biệt "event không fire" vs "revenue quá nhỏ"
                // Nếu thấy log này mà dashboard không có → event fired nhưng value quá nhỏ
                // Nếu không thấy log này → event chưa được fire
                FGLogHelper.Log(
                    $"[Ads MAX][Interstitial] Revenue Paid | adUnit:{adUnitId} | network:{network}" +
                    $" | revenue(raw):{adInfo?.Revenue:F10} | revenue(rounded):{adInfo.Revenue}");

                FGSDK.Instance.RecordFirstInterEcpm(adInfo.Revenue);

                Dictionary<string, object> param = new Dictionary<string, object>
                {
                    { FGConstValue.AdFormat, FGConstValue.Interstitial },
                    { "ad_platform", FGConstValue.applovin_max_sdk },
                    { FGConstValue.Floor, FloorOf(adUnitId) },
                    { "ad_network", network },
                    { "value", adInfo.Revenue },
                    { "currency", "USD" },
                    { "ad_unit_name", adUnitId }
                };


                FGSDK.Instance.LogEvent(FGConstValue.AdImpression, param, FGEvent.ProviderType.Firebase);

#if APPSFLYER_SDK_ENABLE
                AppsFlyerSDK.AppsFlyer.sendEvent("af_inters_displayed", null);
                Dictionary<string, string> additionalParams = new Dictionary<string, string>
                {
                    { "ad_type", FGConstValue.Interstitial },
                    { "ad_unit", adUnitId },
                };
                var logRevenue =
                    new AppsFlyerSDK.AFAdRevenueData(adInfo.NetworkName, AppsFlyerSDK.MediationNetwork.ApplovinMax,
                        "USD",
                        adInfo.Revenue);
                AppsFlyerSDK.AppsFlyer.logAdRevenue(logRevenue, additionalParams);
                FGLogHelper.TrackingLog(
                    $"[Appsflyer] logAdRevenue called for {FGConstValue.Interstitial} | adUnit:{adUnitId} | network:{network} | revenue:{adInfo.Revenue}");

              
#endif
                param["location"] = lastInterPlacement;

                if (interstitialParams != null)
                {
                    foreach (var kv in interstitialParams)
                    {
                        param[kv.Key] = kv.Value;
                    }
                }

                FGSDK.Instance.LogEvent(FGConstValue.AdRevenue, param, FGEvent.ProviderType.Firebase);
            });
        }

        #endregion

        #region Reward

        private void OnRewardedAdLoadedEvent(string adUnitId, MaxSdkBase.AdInfo adInfo)
        {
            FGMainThreadDispatcher.EnqueueCallback(() =>
            {
                _rewardRetryCount = 0;
                _rewardLastLoadReason = null;
                var loadSecs = (DateTime.UtcNow - _rewardLoadStart).TotalSeconds;
                FGLogHelper.Log($"[Ads MAX][Rewarded] Loaded | adUnit:{adUnitId} | network:{adInfo?.NetworkName}");
                LogAdRequest(adUnitId, FGConstValue.Reward, adInfo?.NetworkName ?? "unknown", lastRewardPlacement, true, "success", loadSecs, _rewardRequestCount);
                FGEvent.InitEvent.OnRewardInitComplete?.Invoke(true);
                FGPublicEvent.Rewarded.OnRewardedLoadedEvent?.Invoke(ToFGAdsInfo(adInfo, lastRewardPlacement));
            });
        }

        private void OnRewardedAdLoadFailedEvent(string adUnitId, MaxSdkBase.ErrorInfo errorInfo)
        {
            FGMainThreadDispatcher.EnqueueCallback(() =>
            {
                _rewardLastLoadReason = ClassifyAdError(errorInfo);
                var loadSecs = (DateTime.UtcNow - _rewardLoadStart).TotalSeconds;
                FGLogHelper.Error(
                    $"[Ads MAX][Rewarded] Load Failed | adUnit:{adUnitId} | code:{errorInfo?.Code} | msg:{errorInfo?.Message}");
                LogAdRequest(adUnitId, FGConstValue.Reward, "unknown", lastRewardPlacement, false, _rewardLastLoadReason, loadSecs, _rewardRequestCount);
                FGEvent.InitEvent.OnRewardInitComplete?.Invoke(false);
                FGPublicEvent.Rewarded.OnRewardedFailedToLoadEvent?.Invoke(null);
                // Xem chú thích ở nhánh fail của Interstitial — cùng một luật.
                if (_rewardFloorIndex + 1 < adsConfig.Rewarded.FloorCount)
                {
                    _rewardFloorIndex++;
                    LoadRewardedFloor();
                    return;
                }

                RetryLoadAd(_rewardRetryCount, LoadRewarded, "Rewarded");
                _rewardRetryCount++;
                
            });
        }

        private void OnRewardedAdDisplayedEvent(string adUnitId, MaxSdkBase.AdInfo adInfo)
        {
            FGMainThreadDispatcher.EnqueueCallback(() =>
            {
                var displaySecs = (DateTime.UtcNow - _rewardShowStart).TotalSeconds;
                FGLogHelper.Log($"[Ads MAX][Rewarded] Displayed | adUnit:{adUnitId} | network:{adInfo?.NetworkName}");
                LogAdDisplay(adUnitId, FGConstValue.Reward, adInfo?.NetworkName ?? "unknown", lastRewardPlacement, true, "success", displaySecs);
                FGPublicEvent.Rewarded.OnRewardedShownEvent?.Invoke(ToFGAdsInfo(adInfo, lastRewardPlacement));
            });
        }

        private void OnRewardedAdClickedEvent(string adUnitId, MaxSdkBase.AdInfo adInfo)
        {
            FGMainThreadDispatcher.EnqueueCallback(() =>
            {
                FGLogHelper.Log($"[Ads MAX][Rewarded] Clicked | adUnit:{adUnitId} | network:{adInfo?.NetworkName}");
                FGPublicEvent.Rewarded.OnRewardedClickedEvent?.Invoke(ToFGAdsInfo(adInfo, lastRewardPlacement));
            });
        }

        private void OnRewardedAdRevenuePaidEvent(string adUnitId, MaxSdkBase.AdInfo adInfo)
        {
            FGMainThreadDispatcher.EnqueueCallback(() =>
            {
                var network = adInfo?.NetworkName ?? "unknown";
                FGLogHelper.Log(
                    $"[Ads MAX][Rewarded] Revenue Paid | adUnit:{adUnitId} | network:{network}" +
                    $" | revenue(raw):{adInfo?.Revenue:F10} | revenue(rounded):{adInfo.Revenue}");

                FGSDK.Instance.RecordFirstRewardEcpm(adInfo.Revenue);

                Dictionary<string, object> param = new Dictionary<string, object>
                {
                    { FGConstValue.AdFormat, FGConstValue.Reward },
                    { "ad_platform", FGConstValue.applovin_max_sdk },
                    { FGConstValue.Floor, FloorOf(adUnitId) },
                    { "ad_network", network },
                    { "value", adInfo.Revenue },
                    { "currency", "USD" }
                };
                FGSDK.Instance.LogEvent(FGConstValue.AdImpression, param, FGEvent.ProviderType.Firebase);
#if APPSFLYER_SDK_ENABLE
                AppsFlyerSDK.AppsFlyer.sendEvent("af_rewarded_displayed", null);
                Dictionary<string, string> additionalParams = new Dictionary<string, string>
                {
                    { "ad_type", FGConstValue.Reward },
                    { "ad_unit", adUnitId },
                };
                var logRevenue =
                    new AppsFlyerSDK.AFAdRevenueData(adInfo.NetworkName, AppsFlyerSDK.MediationNetwork.ApplovinMax,
                        "USD",
                        adInfo.Revenue);
                AppsFlyerSDK.AppsFlyer.logAdRevenue(logRevenue, additionalParams);
                FGLogHelper.TrackingLog(
                    $"[Appsflyer] logAdRevenue called for {FGConstValue.Reward} | adUnit:{adUnitId} | network:{network} | revenue:{adInfo.Revenue}");
              
#endif

                param["location"] = lastRewardPlacement;
                if (rewardedParams != null)
                {
                    foreach (var kv in rewardedParams)
                    {
                        param[kv.Key] = kv.Value;
                    }
                }


                FGSDK.Instance.LogEvent(FGConstValue.AdRevenue, param, FGEvent.ProviderType.Firebase);
            });
        }

        private void OnRewardedAdHiddenEvent(string adUnitId, MaxSdkBase.AdInfo adInfo)
        {
            FGMainThreadDispatcher.EnqueueCallback(() =>
            {
                var completedSecs = (DateTime.UtcNow - _rewardShowStart).TotalSeconds;
                FGLogHelper.Log($"[Ads MAX][Rewarded] Hidden | {adUnitId}");
                LogAdCompleted(adUnitId, FGConstValue.Reward, adInfo?.NetworkName ?? "unknown", lastRewardPlacement, _rewardGranted, completedSecs);
                FGPublicEvent.Rewarded.OnRewardedClosedEvent?.Invoke(ToFGAdsInfo(adInfo, lastRewardPlacement));
                FGEvent.Ads.ResetAOAction?.Invoke();
                if (OnRewardComplete != null)
                {
                    FGLogHelper.Warning(
                        $"[Ads MAX][Rewarded] User exited without completing reward | adUnit:{adUnitId}");
                    OnRewardFailed?.Invoke("User closed ad before reward");
                    OnRewardComplete = null;
                    Fire(ref _onRewardFailedCb, "user_closed");
                }

                _onRewardFailedCb = null;
                _rewardGranted = false;
                rewardedParams = null;
                lastRewardPlacement = null;
                LoadRewarded();
            });
        }

        private void OnRewardedAdFailedToDisplayEvent(string adUnitId, MaxSdkBase.ErrorInfo errorInfo,
            MaxSdkBase.AdInfo adInfo)
        {
            FGMainThreadDispatcher.EnqueueCallback(() =>
            {
                var displaySecs = (DateTime.UtcNow - _rewardShowStart).TotalSeconds;
                FGLogHelper.Error(
                    $"[Ads MAX][Rewarded] Display Failed | adUnit:{adUnitId} | code:{errorInfo?.Code} | msg:{errorInfo?.Message}");
                LogAdDisplay(adUnitId, FGConstValue.Reward, adInfo?.NetworkName ?? "unknown", lastRewardPlacement, false, ClassifyDisplayError(errorInfo), displaySecs);
                FGEvent.Ads.ResetAOAction?.Invoke();   // xem chú thích ở nhánh fail của Interstitial
                FGPublicEvent.Rewarded.OnRewardedFailedToShowEvent?.Invoke(ToFGAdsInfo(adInfo, lastRewardPlacement));

                OnRewardFailed?.Invoke($"Display failed: {errorInfo?.Message}");
                OnRewardComplete = null;
                Fire(ref _onRewardFailedCb, "display_failed");
                rewardedParams = null;
                lastRewardPlacement = null;

                LoadRewarded();
            });
        }

        private void OnRewardedAdReceivedRewardEvent(string adUnitId, MaxSdkBase.Reward reward,
            MaxSdkBase.AdInfo adInfo)
        {
            FGMainThreadDispatcher.EnqueueCallback(() =>
            {
                _rewardGranted = true;
                FGLogHelper.Log(
                    $"[Ads MAX][Rewarded] Reward Granted | adUnit:{adUnitId} | reward:{reward.Amount} {reward.Label}");
                FGPublicEvent.Rewarded.OnRewardedCompletedEvent?.Invoke(ToFGAdsInfo(adInfo, lastRewardPlacement));
                OnRewardComplete?.Invoke();
                OnRewardComplete = null;
            });
        }

        #endregion

        #region Banner

        private void OnBannerAdLoadedEvent(string adUnitId, MaxSdkBase.AdInfo adInfo)
        {
            FGMainThreadDispatcher.EnqueueCallback(() =>
            {
                _bannerRetryCount = 0;
                _bannerLastLoadReason = null;
                var loadSecs = (DateTime.UtcNow - _bannerLoadStart).TotalSeconds;
                FGLogHelper.Log($"[Ads MAX][Banner] Loaded | adUnit:{adUnitId} | network:{adInfo?.NetworkName}");
                LogAdRequest(adUnitId, FGConstValue.Banner, adInfo?.NetworkName ?? "unknown", lastBNPlacement, true, "success", loadSecs);
                _isBannerLoaded = true;
                // KHONG tu goi MaxSdk.ShowBanner o day: slot banner la tai nguyen dung chung,
                // chi orchestrator duoc quyet provider nao chiem.
                OnBannerLoaded?.Invoke();
                FGEvent.InitEvent.OnBannerInitComplete?.Invoke(true);
                FGPublicEvent.Banner.OnBannerLoadedEvent?.Invoke(ToFGAdsInfo(adInfo, lastBNPlacement));
            });
        }

        private void OnBannerAdLoadFailedEvent(string adUnitId, MaxSdkBase.ErrorInfo errorInfo)
        {
            FGMainThreadDispatcher.EnqueueCallback(() =>
            {
                _bannerLastLoadReason = ClassifyAdError(errorInfo);
                var loadSecs = (DateTime.UtcNow - _bannerLoadStart).TotalSeconds;
                FGLogHelper.Error(
                    $"[Ads MAX][Banner] Load Failed | adUnit:{adUnitId} | code:{errorInfo?.Code} | msg:{errorInfo?.Message}");
                LogAdRequest(adUnitId, FGConstValue.Banner, "unknown", lastBNPlacement, false, _bannerLastLoadReason, loadSecs);
                FGEvent.InitEvent.OnBannerInitComplete?.Invoke(false);
                FGPublicEvent.Banner.OnBannerFailedToLoadEvent?.Invoke(null);

                _isBannerLoaded = false;
                _isBannerShowing = false;

                RetryLoadAd(_bannerRetryCount, LoadBanner, "Banner");
                _bannerRetryCount++;
                
            });
        }

        private void OnBannerAdClickedEvent(string adUnitId, MaxSdkBase.AdInfo adInfo)
        {
            FGMainThreadDispatcher.EnqueueCallback(() =>
            {
                FGLogHelper.Log($"[Ads MAX][Banner] Clicked | adUnit:{adUnitId} | network:{adInfo?.NetworkName}");
                FGPublicEvent.Banner.OnBannerClickedEvent?.Invoke(ToFGAdsInfo(adInfo, lastBNPlacement));
            });
        }

        private void OnBannerAdRevenuePaidEvent(string adUnitId, MaxSdkBase.AdInfo adInfo)
        {
            FGMainThreadDispatcher.EnqueueCallback(() =>
            {
                var network = adInfo?.NetworkName ?? "unknown";
                FGLogHelper.Log(
                    $"[Ads MAX][Banner] Revenue Paid | adUnit:{adUnitId} | network:{network}" +
                    $" | revenue(raw):{adInfo?.Revenue:F10} | revenue(rounded):{adInfo.Revenue}");
                FGPublicEvent.Banner.OnBannerRevenuePaidEvent?.Invoke(ToFGAdsInfo(adInfo, lastBNPlacement));

                Dictionary<string, object> param = new Dictionary<string, object>
                {
                    { FGConstValue.AdFormat, FGConstValue.Banner },
                    { "ad_platform", FGConstValue.applovin_max_sdk },
                    { FGConstValue.Floor, FloorOf(adUnitId) },
                    { "ad_network", network },
                    { "value", adInfo.Revenue },
                    { "currency", "USD" }
                };

                FGSDK.Instance.LogEvent(FGConstValue.AdImpression, param, FGEvent.ProviderType.Firebase);

#if APPSFLYER_SDK_ENABLE
                Dictionary<string, string> additionalParams = new Dictionary<string, string>
                {
                    { "ad_type", FGConstValue.Banner },
                    { "ad_unit", adUnitId },
                };
                var logRevenue =
                    new AppsFlyerSDK.AFAdRevenueData(adInfo.NetworkName, AppsFlyerSDK.MediationNetwork.ApplovinMax,
                        "USD", adInfo.Revenue);
                AppsFlyerSDK.AppsFlyer.logAdRevenue(logRevenue, additionalParams);
                FGLogHelper.TrackingLog(
                    $"[Appsflyer] logAdRevenue called for {FGConstValue.Banner} | adUnit:{adUnitId} | network:{network} | revenue:{adInfo.Revenue}");
             
#endif

                param["location"] = lastBNPlacement;
                if (BNParams != null)
                    foreach (var kv in BNParams)
                        param[kv.Key] = kv.Value;

                FGSDK.Instance.LogEvent(FGConstValue.AdRevenue, param, FGEvent.ProviderType.Firebase);
            });
        }

        #endregion

        #region App Open

        private void OnAppOpenLoadedEvent(string adUnitId, MaxSdkBase.AdInfo adInfo)
        {
            FGMainThreadDispatcher.EnqueueCallback(() =>
            {
                _appOpenRetryCount = 0;
                _appOpenLastLoadReason = null;
                var loadSecs = (DateTime.UtcNow - _appOpenLoadStart).TotalSeconds;
                FGLogHelper.Log($"[Ads MAX][AppOpen] Loaded | adUnit:{adUnitId} | network:{adInfo?.NetworkName}");
                LogAdRequest(adUnitId, FGConstValue.AppOpen, adInfo?.NetworkName ?? "unknown", lastAOPlacement, true, "success", loadSecs, _appOpenRequestCount);
                FGEvent.InitEvent.OnAppOpenInitComplete?.Invoke(true);
                FGPublicEvent.AppOpen.OnAppOpenLoadedEvent?.Invoke(ToFGAdsInfo(adInfo, lastAOPlacement));
            });
        }

        private void OnAppOpenLoadFailedEvent(string adUnitId, MaxSdkBase.ErrorInfo errorInfo)
        {
            FGMainThreadDispatcher.EnqueueCallback(() =>
            {
                _appOpenLastLoadReason = ClassifyAdError(errorInfo);
                var loadSecs = (DateTime.UtcNow - _appOpenLoadStart).TotalSeconds;
                FGLogHelper.Error(
                    $"[Ads MAX][AppOpen] Load Failed | adUnit:{adUnitId} | code:{errorInfo?.Code} | msg:{errorInfo?.Message}");
                LogAdRequest(adUnitId, FGConstValue.AppOpen, "unknown", lastAOPlacement, false, _appOpenLastLoadReason, loadSecs, _appOpenRequestCount);
                FGEvent.InitEvent.OnAppOpenInitComplete?.Invoke(false);
                FGPublicEvent.AppOpen.OnAppOpenFailedToLoadEvent?.Invoke(null);

                RetryLoadAd(_appOpenRetryCount, LoadAppOpen, "AppOpen");
                _appOpenRetryCount++;
               
            });
        }

        private void OnAppOpenDisplayedEvent(string adUnitId, MaxSdkBase.AdInfo adInfo)
        {
            FGMainThreadDispatcher.EnqueueCallback(() =>
            {
                var displaySecs = (DateTime.UtcNow - _appOpenShowStart).TotalSeconds;
                FGLogHelper.Log($"[Ads MAX][AppOpen] Displayed | adUnit:{adUnitId} | network:{adInfo?.NetworkName}");
                LogAdDisplay(adUnitId, FGConstValue.AppOpen, adInfo?.NetworkName ?? "unknown", lastAOPlacement, true, "success", displaySecs);
                FGPublicEvent.AppOpen.OnAppOpenShownEvent?.Invoke(ToFGAdsInfo(adInfo, lastAOPlacement));
            });
        }

        private void OnAppOpenClickedEvent(string adUnitId, MaxSdkBase.AdInfo adInfo)
        {
            FGMainThreadDispatcher.EnqueueCallback(() =>
            {
                FGLogHelper.Log($"[Ads MAX][AppOpen] Clicked | adUnit:{adUnitId} | network:{adInfo?.NetworkName}");
                FGPublicEvent.AppOpen.OnAppOpenClickedEvent?.Invoke(ToFGAdsInfo(adInfo, lastAOPlacement));
            });
        }

        private void OnAppOpenHiddenEvent(string adUnitId, MaxSdkBase.AdInfo adInfo)
        {
            FGMainThreadDispatcher.EnqueueCallback(() =>
            {
                var completedSecs = (DateTime.UtcNow - _appOpenShowStart).TotalSeconds;
                FGLogHelper.Log($"[Ads MAX][AppOpen] Hidden | adUnit:{adUnitId}");
                LogAdCompleted(adUnitId, FGConstValue.AppOpen, adInfo?.NetworkName ?? "unknown", lastAOPlacement, true, completedSecs);
                FGPublicEvent.AppOpen.OnAppOpenClosedEvent?.Invoke(ToFGAdsInfo(adInfo, lastAOPlacement));
                FGEvent.Ads.ResetAOAction?.Invoke();
                LoadAppOpen();
            });
        }

        private void OnAppOpenAdFailedToDisplayEvent(string adUnitId, MaxSdkBase.ErrorInfo errorInfo,
            MaxSdkBase.AdInfo adInfo)
        {
            FGMainThreadDispatcher.EnqueueCallback(() =>
            {
                var displaySecs = (DateTime.UtcNow - _appOpenShowStart).TotalSeconds;
                FGLogHelper.Error(
                    $"[Ads MAX][AppOpen] Display Failed | adUnit:{adUnitId} | code:{errorInfo?.Code} | msg:{errorInfo?.Message}");
                LogAdDisplay(adUnitId, FGConstValue.AppOpen, adInfo?.NetworkName ?? "unknown", lastAOPlacement, false, ClassifyDisplayError(errorInfo), displaySecs);
                FGEvent.Ads.ResetAOAction?.Invoke();   // ShowAppOpen đặt cờ = AO, fail thì phải nhả
                FGPublicEvent.AppOpen.OnAppOpenFailedToShowEvent?.Invoke(ToFGAdsInfo(adInfo, lastAOPlacement));

                LoadAppOpen();
            });
        }

        private void OnAppOpenAdRevenuePaidEvent(string adUnitId, MaxSdkBase.AdInfo adInfo)
        {
            FGMainThreadDispatcher.EnqueueCallback(() =>
            {
                var network = adInfo?.NetworkName ?? "unknown";
                FGLogHelper.Log(
                    $"[Ads MAX][AppOpen] Revenue Paid | adUnit:{adUnitId} | network:{network}" +
                    $" | revenue(raw):{adInfo?.Revenue:F10} | revenue(rounded):{adInfo.Revenue}");

                Dictionary<string, object> param = new Dictionary<string, object>
                {
                    { FGConstValue.AdFormat, FGConstValue.AppOpen },
                    { "ad_platform", FGConstValue.applovin_max_sdk },
                    { FGConstValue.Floor, FloorOf(adUnitId) },
                    { "ad_network", network },
                    { "value", adInfo.Revenue },
                    { "currency", "USD" }
                };


                FGSDK.Instance.LogEvent(FGConstValue.AdImpression, param, FGEvent.ProviderType.Firebase);
#if APPSFLYER_SDK_ENABLE
                Dictionary<string, string> additionalParams = new Dictionary<string, string>
                {
                    { "ad_type", "AppOpen" },
                    { "ad_unit", adUnitId },
                };
                var logRevenue =
                    new AppsFlyerSDK.AFAdRevenueData(adInfo.NetworkName, AppsFlyerSDK.MediationNetwork.ApplovinMax,
                        "USD",
                        adInfo.Revenue);
                AppsFlyerSDK.AppsFlyer.logAdRevenue(logRevenue, additionalParams);
                FGLogHelper.TrackingLog(
                    $"[Appsflyer] logAdRevenue called for {FGConstValue.AppOpen} | adUnit:{adUnitId} | network:{network} | revenue:{adInfo.Revenue}");
                
#endif
                param["location"] = lastAOPlacement;

                if (AOParams != null)
                {
                    foreach (var kv in AOParams)
                    {
                        param[kv.Key] = kv.Value;
                    }
                }

                FGSDK.Instance.LogEvent(FGConstValue.AdRevenue, param, FGEvent.ProviderType.Firebase);
            });
        }

        #endregion

        #region MREC

        private void OnMRecAdLoadedEvent(string adUnitId, MaxSdkBase.AdInfo adInfo)
        {
            FGMainThreadDispatcher.EnqueueCallback(() =>
            {
                _mrecRetryCount = 0;
                _mrecLastLoadReason = null;
                var loadSecs = (DateTime.UtcNow - _mrecLoadStart).TotalSeconds;
                FGLogHelper.Log($"[Ads MAX][MRec] Loaded | adUnit:{adUnitId} | network:{adInfo?.NetworkName}");
                LogAdRequest(adUnitId, FGConstValue.Mrec, adInfo?.NetworkName ?? "unknown", lastMRECPlacement, true, "success", loadSecs);
                mrecAdLoaded = true;
                FGPublicEvent.MRec.OnMRecLoadedEvent?.Invoke(ToFGAdsInfo(adInfo, lastMRECPlacement));
            });
        }

        private void OnMRecAdLoadFailedEvent(string adUnitId, MaxSdkBase.ErrorInfo errorInfo)
        {
            FGMainThreadDispatcher.EnqueueCallback(() =>
            {
                _mrecLastLoadReason = ClassifyAdError(errorInfo);
                var loadSecs = (DateTime.UtcNow - _mrecLoadStart).TotalSeconds;
                FGLogHelper.Error(
                    $"[Ads MAX][MRec] Load Failed | adUnit:{adUnitId} | code:{errorInfo?.Code} | msg:{errorInfo?.Message}");
                LogAdRequest(adUnitId, FGConstValue.Mrec, "unknown", lastMRECPlacement, false, _mrecLastLoadReason, loadSecs);
                FGPublicEvent.MRec.OnMRecFailedToLoadEvent?.Invoke(null);

                mrecAdLoaded = false;
                RetryLoadAd(_mrecRetryCount, LoadMRec, "MRec");
                _mrecRetryCount++;
               
            });
        }

        private void OnMRecAdClickedEvent(string adUnitId, MaxSdkBase.AdInfo adInfo)
        {
            FGMainThreadDispatcher.EnqueueCallback(() =>
            {
                FGLogHelper.Log($"[Ads MAX][MRec] Clicked | adUnit:{adUnitId} | network:{adInfo?.NetworkName}");
                FGPublicEvent.MRec.OnMRecClickedEvent?.Invoke(ToFGAdsInfo(adInfo, lastMRECPlacement));
            });
        }

        private void OnMRecAdRevenuePaidEvent(string adUnitId, MaxSdkBase.AdInfo adInfo)
        {
            FGMainThreadDispatcher.EnqueueCallback(() =>
            {
                var network = adInfo?.NetworkName ?? "unknown";
                FGLogHelper.Log(
                    $"[Ads MAX][MRec] Revenue Paid | adUnit:{adUnitId} | network:{network} | revenue:{adInfo.Revenue}");
                FGPublicEvent.MRec.OnMRecRevenuePaidEvent?.Invoke(ToFGAdsInfo(adInfo, lastMRECPlacement));

                Dictionary<string, object> param = new Dictionary<string, object>
                {
                    { FGConstValue.AdFormat, FGConstValue.Mrec },
                    { "ad_platform", FGConstValue.applovin_max_sdk },
                    { FGConstValue.Floor, FloorOf(adUnitId) },
                    { "ad_network", network },
                    { "value", adInfo.Revenue },
                    { "currency", "USD" }
                };
                FGSDK.Instance.LogEvent(FGConstValue.AdImpression, param, FGEvent.ProviderType.Firebase);

#if APPSFLYER_SDK_ENABLE
                Dictionary<string, string> additionalParams = new Dictionary<string, string>
                {
                    { "ad_type", FGConstValue.Mrec },
                    { "ad_unit", adUnitId },
                };
                var logRevenue =
                    new AppsFlyerSDK.AFAdRevenueData(adInfo.NetworkName, AppsFlyerSDK.MediationNetwork.ApplovinMax,
                        "USD",
                        adInfo.Revenue);
                AppsFlyerSDK.AppsFlyer.logAdRevenue(logRevenue, additionalParams);
                FGLogHelper.TrackingLog(
                    $"[Appsflyer] logAdRevenue called for {FGConstValue.Mrec} | adUnit:{adUnitId} | network:{network} | revenue:{adInfo.Revenue}");
#endif
                param["location"] = lastMRECPlacement;
                if (MRECParams != null)
                    foreach (var kv in MRECParams)
                        param[kv.Key] = kv.Value;

                FGSDK.Instance.LogEvent(FGConstValue.AdRevenue, param, FGEvent.ProviderType.Firebase);
            });
        }

        #endregion

#endif
       

        public void LoadInterstitial()
        {
#if APPLOVIN_MAX_ENABLE
            if (FGInternalData.IsRemoveAds) return;
            if (!_isInitialized || !adsConfig.Interstitial.Enabled) return;
            if (IsInterstitialReady()) return;

            // Điểm vào DUY NHẤT của waterfall — auto-load lúc init, nạp lại sau khi ad đóng, và
            // retry sau khi rơi hết tầng đều đi qua đây, nên cả ba luôn bắt đầu từ tầng cao nhất.
            _interFloorIndex = 0;
            LoadInterstitialFloor();
#endif
        }

#if APPLOVIN_MAX_ENABLE
        /// <summary>
        /// Nạp đúng tầng đang đứng. Tầng thiếu id thì bước qua ngay tại chỗ thay vì gửi một request
        /// rỗng rồi chờ MAX trả lỗi — nhanh hơn trọn một nhịp mạng và không bơm no-fill giả vào báo
        /// cáo cho một tầng mà mày còn chưa khai id.
        /// </summary>
        private void LoadInterstitialFloor()
        {
            var unit = adsConfig.Interstitial;

            while (_interFloorIndex < unit.FloorCount)
            {
                var floor = unit.FloorAt(_interFloorIndex);
                if (floor != null && !string.IsNullOrEmpty(floor.Id))
                {
                    _interRequestCount++;
                    FGLogHelper.Log(
                        $"[MAX] Loading Interstitial | floor:{floor.Name} ({_interFloorIndex + 1}/{unit.FloorCount}) | id:{floor.Id}");
                    FGPublicEvent.Interstitial.OnInterstitialRequestEvent?.Invoke(floor.Id);
                    _interLoadStart = DateTime.UtcNow;
                    MaxSdk.LoadInterstitial(floor.Id);
                    return;
                }

                _interFloorIndex++;
            }

            FGLogHelper.Warning("[Ads MAX][Interstitial] Không tầng nào còn id hợp lệ để nạp.");
        }

        /// <summary>
        /// Tầng CAO NHẤT đang có hàng, hoặc null nếu không tầng nào sẵn sàng.
        ///
        /// <para>Duyệt từ đầu danh sách nên khi có hơn một tầng cùng có ad — tầng thấp còn hàng cũ
        /// chưa dùng tới, tầng cao vừa nạp xong — tầng cao được chọn. Show tầng cao ăn tiền hơn, và
        /// đó cũng đúng thứ tự mà người khai config mong đợi.</para>
        /// </summary>
        private FGMaxFloor ReadyInterstitialFloor()
        {
            var unit = adsConfig?.Interstitial;
            if (unit?.Floors == null) return null;

            foreach (var floor in unit.Floors)
            {
                if (floor != null && !string.IsNullOrEmpty(floor.Id) && MaxSdk.IsInterstitialReady(floor.Id))
                    return floor;
            }

            return null;
        }
#endif

        public void ShowInterstitial(string placement, string playMode, double currentLevel,
            Dictionary<string, object> parameters = null,
            Action onInterstitialClosed = null)
        {
#if APPLOVIN_MAX_ENABLE
            _lastPlayMode = playMode;
            _lastLevel = currentLevel;

            if (FGInternalData.IsRemoveAds)
            {
                onInterstitialClosed?.Invoke();
                return;
            }

            if (!_isInitialized)
            {
                onInterstitialClosed?.Invoke();
                return;
            }
            var readyFloor = ReadyInterstitialFloor();
            if (readyFloor == null)
            {
                FGLogHelper.Warning($"[Ads MAX][Interstitial] Not ready | placement:{placement}");
                if (_interRetryCount >= MaxRetryAttempts)
                {
                    _interRetryCount = 0;
                    LoadInterstitial();
                }
                onInterstitialClosed?.Invoke();
                return;
            }
            FGSDK.openAppAction = FGSDK.OpenAppAction.Ads;
            _interShowStart = DateTime.UtcNow;
            OnInterstitialComplete = onInterstitialClosed;
            lastInterPlacement = placement;
            interstitialParams = parameters;
            if (interstitialParams == null) interstitialParams = new Dictionary<string, object>();
            interstitialParams["play_mode"] = playMode;
            interstitialParams["level"] = currentLevel;
            FGLogHelper.Log($"[Ads MAX][Interstitial] Show | floor:{readyFloor.Name} | id:{readyFloor.Id} | placement:{placement}");
            MaxSdk.ShowInterstitial(readyFloor.Id);
#endif
        }

        public bool IsInterstitialReady()
        {
#if APPLOVIN_MAX_ENABLE
            if (FGInternalData.IsRemoveAds) return false;
            if (!_isInitialized) return false;

            return ReadyInterstitialFloor() != null;
#else
            return false;
#endif
        }

        public void LoadRewarded()
        {
#if APPLOVIN_MAX_ENABLE
            if (!_isInitialized || !adsConfig.Rewarded.Enabled) return;
            if (IsRewardedReady()) return;

            // Xem chú thích ở LoadInterstitial — cùng một luật.
            _rewardFloorIndex = 0;
            LoadRewardedFloor();
#endif
        }

#if APPLOVIN_MAX_ENABLE
        /// <summary>Bản Rewarded của <see cref="LoadInterstitialFloor"/>.</summary>
        private void LoadRewardedFloor()
        {
            var unit = adsConfig.Rewarded;

            while (_rewardFloorIndex < unit.FloorCount)
            {
                var floor = unit.FloorAt(_rewardFloorIndex);
                if (floor != null && !string.IsNullOrEmpty(floor.Id))
                {
                    _rewardRequestCount++;
                    FGLogHelper.Log(
                        $"[MAX] Loading Rewarded | floor:{floor.Name} ({_rewardFloorIndex + 1}/{unit.FloorCount}) | id:{floor.Id}");
                    FGPublicEvent.Rewarded.OnRewardedRequestEvent?.Invoke(floor.Id);
                    _rewardLoadStart = DateTime.UtcNow;
                    MaxSdk.LoadRewardedAd(floor.Id);
                    return;
                }

                _rewardFloorIndex++;
            }

            FGLogHelper.Warning("[Ads MAX][Rewarded] Không tầng nào còn id hợp lệ để nạp.");
        }

        /// <summary>Bản Rewarded của <see cref="ReadyInterstitialFloor"/>.</summary>
        private FGMaxFloor ReadyRewardedFloor()
        {
            var unit = adsConfig?.Rewarded;
            if (unit?.Floors == null) return null;

            foreach (var floor in unit.Floors)
            {
                if (floor != null && !string.IsNullOrEmpty(floor.Id) && MaxSdk.IsRewardedAdReady(floor.Id))
                    return floor;
            }

            return null;
        }
#endif

        public void ShowRewarded(string placement, string playMode, double currentLevel, Action onRewarded,
            Dictionary<string, object> parameters = null, Action<string> onFailed = null)
        {
#if APPLOVIN_MAX_ENABLE
            _lastPlayMode = playMode;
            _lastLevel = currentLevel;

            if (!_isInitialized)
            {
                onFailed?.Invoke("sdk_not_ready");
                return;
            }
            var readyFloor = ReadyRewardedFloor();
            if (readyFloor == null)
            {
                FGLogHelper.Warning($"[Ads MAX][Rewarded] Not ready | placement:{placement}");
                if (_rewardRetryCount >= MaxRetryAttempts)
                {
                    _rewardRetryCount = 0;
                    LoadRewarded();
                }
                OnRewardFailed?.Invoke("Ad not ready");
                onFailed?.Invoke("not_ready");
                return;
            }
            FGSDK.openAppAction = FGSDK.OpenAppAction.Ads;
            _rewardShowStart = DateTime.UtcNow;
            OnRewardComplete = onRewarded;
            _onRewardFailedCb = onFailed;
            rewardedParams = parameters;
            lastRewardPlacement = placement;
            if (rewardedParams == null) rewardedParams = new Dictionary<string, object>();
            rewardedParams["play_mode"] = playMode;
            rewardedParams["level"] = currentLevel;
            FGLogHelper.Log($"[Ads MAX][Rewarded] Show | floor:{readyFloor.Name} | id:{readyFloor.Id} | placement:{placement}");
            MaxSdk.ShowRewardedAd(readyFloor.Id);
#endif
        }

        public bool IsRewardedReady()
        {
#if APPLOVIN_MAX_ENABLE
            if (!_isInitialized) return false;

            return ReadyRewardedFloor() != null;
#else
            return false;
#endif
        }

        public void ShowBanner(string placement, string playMode, double currentLevel,
            Dictionary<string, object> parameters = null)
        {
#if APPLOVIN_MAX_ENABLE
            if (FGInternalData.IsRemoveAds) return;

            _lastPlayMode = playMode;
            _lastLevel = currentLevel;

            if (!_isInitialized || _isBannerShowing) return;
            if (!_isBannerLoaded) return;

            _isBannerShowing = true;
            lastBNPlacement = placement;
            BNParams = parameters;

            if (BNParams == null) BNParams = new Dictionary<string, object>();
            BNParams["play_mode"] = playMode;
            BNParams["level"] = currentLevel;

            var bannerId = adsConfig.Banner.Id;
            FGLogHelper.Log($"[MAX] Showing Banner Ad... | id: {bannerId}");
            FGPublicEvent.Banner.OnBannerShownEvent?.Invoke(null);
            MaxSdk.ShowBanner(bannerId);
#endif
        }

        public bool IsBannerReady()
        {
#if APPLOVIN_MAX_ENABLE
            if (FGInternalData.IsRemoveAds) return false;
            return _isInitialized && _isBannerLoaded && !string.IsNullOrEmpty(adsConfig.Banner.Id);
#else
            return false;
#endif
        }

        public void HideBanner()
        {
#if APPLOVIN_MAX_ENABLE
            if (!_isInitialized || !_isBannerCreated) return;

            // An VO DIEU KIEN chu khong som return theo _isBannerShowing: orchestrator goi ham nay
            // tren MOI provider de giu bat bien "toi da mot banner", nen no phai an that du co noi
            // bo noi gi. Co chi dung de quyet co ban event OnBannerHidden hay khong.
            if (_isBannerShowing)
            {
                _isBannerShowing = false;
                FGPublicEvent.Banner.OnBannerHiddenEvent?.Invoke(null);
            }

            MaxSdk.HideBanner(adsConfig.Banner.Id);
#endif
        }

        public void LoadBanner()
        {
#if APPLOVIN_MAX_ENABLE
            if (FGInternalData.IsRemoveAds) return;
            if (!_isInitialized || !adsConfig.Banner.Enabled) return;

            var bannerId = adsConfig.Banner.Id;

            FGLogHelper.Log($"[MAX] Creating Banner Ad ID : {bannerId}...");
            FGPublicEvent.Banner.OnBannerRequestEvent?.Invoke(adsConfig.Banner.Id);
            _bannerLoadStart = DateTime.UtcNow;
            MaxSdk.CreateBanner(bannerId, ToMaxBannerPosition(adsConfig.BannerPosition));
            bool adaptiveBanner = adsConfig.AdaptiveBanner;
            MaxSdk.SetBannerExtraParameter(bannerId, "adaptive_banner", adaptiveBanner ? "true" : "false");
            FGLogHelper.Log($"[MAX] SetBannerExtraParameter adaptive_banner = {adaptiveBanner} | banner:{bannerId}");
            _isBannerCreated = true;
#endif
        }

#if APPLOVIN_MAX_ENABLE
        /// <summary>
        /// "top"/"bottom" cua config sang enum cua MAX. Gia tri la nhap tay trong JSON nen khong tin
        /// duoc: khong khop thi ve BottomCenter — banner sai cho van con hon banner khong hien.
        /// </summary>
        private static MaxSdkBase.BannerPosition ToMaxBannerPosition(string position)
        {
            switch (position?.Trim().ToLowerInvariant())
            {
                case "top": return MaxSdkBase.BannerPosition.TopCenter;
                case "bottom": return MaxSdkBase.BannerPosition.BottomCenter;
                default:
                    if (!string.IsNullOrWhiteSpace(position))
                        FGLogHelper.Warning(
                            $"[MAX] formats.banner.position = '{position}' khong hop le (chi 'top'/'bottom') — dung bottom.");
                    return MaxSdkBase.BannerPosition.BottomCenter;
            }
        }
#endif

        public void LoadAppOpen()
        {
#if APPLOVIN_MAX_ENABLE
            if (FGInternalData.IsRemoveAds) return;
            if (!_isInitialized || !adsConfig.AppOpen.Enabled) return;
            if (IsAppOpenReady()) return;

            _appOpenRequestCount++;
            FGLogHelper.Log($"[MAX] Loading AppOpen Ad ID : {adsConfig.AppOpen.Id}...");
            FGPublicEvent.AppOpen.OnAppOpenRequestEvent?.Invoke(adsConfig.AppOpen.Id);
            _appOpenLoadStart = DateTime.UtcNow;
            MaxSdk.LoadAppOpenAd(adsConfig.AppOpen.Id);
#endif
        }

        public void ShowAppOpen(string placement, string playMode, double currentLevel,
            Dictionary<string, object> parameters = null)
        {
#if APPLOVIN_MAX_ENABLE
            if (FGInternalData.IsRemoveAds) return;

            _lastPlayMode = playMode;
            _lastLevel = currentLevel;

            if (!_isInitialized) return;

            if (FGSDK.openAppAction != FGSDK.OpenAppAction.NONE)
            {
                var prevAction = FGSDK.openAppAction; 

                if (prevAction == FGSDK.OpenAppAction.Ads && showAOAfterAds)
                {
                    FGSDK.openAppAction = FGSDK.OpenAppAction.AO;
                    _appOpenShowStart = DateTime.UtcNow;
                    lastAOPlacement = placement;
                    AOParams = parameters ?? new Dictionary<string, object>();
                    AOParams["play_mode"] = playMode;
                    AOParams["level"] = currentLevel;
                    MaxSdk.ShowAppOpenAd(adsConfig.AppOpen.Id);

                    FGLogHelper.Log($"[Ads MAX][AppOpen] Show AO after Ads, placement={placement}");
                    return;
                }

                FGLogHelper.Log($"[Ads MAX][AppOpen] Ignore AppOpen, current action={prevAction}");
                return;
            }
            
            if (!IsAppOpenReady())
            {
                FGLogHelper.Warning($"[Ads MAX][AppOpen] Not ready | placement:{placement}");
                if (_appOpenRetryCount >= MaxRetryAttempts)
                {
                    _appOpenRetryCount = 0;
                    LoadAppOpen();
                }
                return;
            }

            
            
            FGSDK.openAppAction = FGSDK.OpenAppAction.AO;
            _appOpenShowStart = DateTime.UtcNow;
            lastAOPlacement = placement;
            AOParams = parameters;
            if (AOParams == null) AOParams = new Dictionary<string, object>();
            AOParams["play_mode"] = playMode;
            AOParams["level"] = currentLevel;
            MaxSdk.ShowAppOpenAd(adsConfig.AppOpen.Id);
#endif
        }

        
        public bool IsAppOpenReady()
        {
#if APPLOVIN_MAX_ENABLE
            if (FGInternalData.IsRemoveAds) return false;
            if (!_isInitialized) return false;

            var id = adsConfig.AppOpen.Id;
            return !string.IsNullOrEmpty(id) && MaxSdk.IsAppOpenAdReady(id);
#else
            return false;
#endif
        }

        public void LoadMRec()
        {
#if APPLOVIN_MAX_ENABLE
            if (FGInternalData.IsRemoveAds) return;
            if (!_isInitialized || !adsConfig.MRec.Enabled) return;

            var id = adsConfig.MRec.Id;
            if (string.IsNullOrEmpty(id)) return;

            // MAX: CreateMRec là bước tạo + bắt đầu load. Chỉ tạo 1 lần.
            //
            // KHÔNG gọi Hide/StopAutoRefresh sau khi tạo — làm giống hệt banner (LoadBanner chỉ
            // CreateBanner rồi thôi). Đo trên máy thật cho thấy banner tạo-rồi-để-đấy KHÔNG sinh
            // impression nào suốt 2 phút 44 tới khi game gọi Show, trong khi MRec có đủ bộ
            // Hide + StopAutoRefresh lại đếm impression ngay lúc load. Nghi chính hai lệnh đó là
            // thứ kích MAX gắn view và render.
            if (_mrecCreated) return;

            FGLogHelper.Log($"[MAX] Creating MRec Ad ID : {id}...");
            FGPublicEvent.MRec.OnMRecRequestEvent?.Invoke(id);
            _mrecLoadStart = DateTime.UtcNow;
            MaxSdk.CreateMRec(id, MaxSdkBase.AdViewPosition.Centered);
            _mrecCreated = true;
#endif
        }

        public void ShowMRec(string placement, string playMode, double currentLevel,
            Dictionary<string, object> parameters = null)
        {
#if APPLOVIN_MAX_ENABLE
            if (!PrepareShowMRec(placement, playMode, currentLevel, parameters)) return;
            MaxSdk.ShowMRec(adsConfig.MRec.Id);
#endif
        }

        public void ShowMRecAt(string placement, string playMode, double currentLevel,
            Vector2 screenPos, Dictionary<string, object> parameters = null)
        {
#if APPLOVIN_MAX_ENABLE
            if (!PrepareShowMRec(placement, playMode, currentLevel, parameters)) return;

            var id = adsConfig.MRec.Id;
            var pos = FGUtils.ScreenToMRecPosMax(screenPos);
            MaxSdk.UpdateMRecPosition(id, pos.x, pos.y);
            MaxSdk.ShowMRec(id);
#endif
        }

        public void ShowMRecPreset(string placement, string playMode, double currentLevel,
            int adPosition, Dictionary<string, object> parameters = null)
        {
#if APPLOVIN_MAX_ENABLE
            if (!PrepareShowMRec(placement, playMode, currentLevel, parameters)) return;

            var id = adsConfig.MRec.Id;
            MaxSdk.UpdateMRecPosition(id, (MaxSdkBase.AdViewPosition)adPosition);
            MaxSdk.ShowMRec(id);
#endif
        }

#if APPLOVIN_MAX_ENABLE
        // Guard + set tracking params chung cho mọi nhánh Show. Trả false nếu chưa sẵn sàng.
        private bool PrepareShowMRec(string placement, string playMode, double currentLevel,
            Dictionary<string, object> parameters)
        {
            if (FGInternalData.IsRemoveAds) return false;

            _lastPlayMode = playMode;
            _lastLevel = currentLevel;

            if (!_isInitialized) return false;
            if (!IsMRecReady())
            {
                LoadMRec();
                return false;
            }

            lastMRECPlacement = placement;
            MRECParams = parameters ?? new Dictionary<string, object>();
            MRECParams["play_mode"] = playMode;
            MRECParams["level"] = currentLevel;

            // Không StartMRecAutoRefresh nữa: LoadMRec không còn Stop thì ở đây không có gì để bật
            // lại. Banner cũng không đụng tới auto-refresh ở bất kỳ đâu — MAX tự lo.
            FGPublicEvent.MRec.OnMRecShownEvent?.Invoke(null);
            return true;
        }
#endif

        public void UpdateMRecPosition(Vector2 screenPos)
        {
#if APPLOVIN_MAX_ENABLE
            if (!_isInitialized || !IsMRecReady()) return;
            var pos = FGUtils.ScreenToMRecPosMax(screenPos);
            MaxSdk.UpdateMRecPosition(adsConfig.MRec.Id, pos.x, pos.y);
#endif
        }

        public void UpdateMRecPosition(int adPosition)
        {
#if APPLOVIN_MAX_ENABLE
            if (!_isInitialized || !IsMRecReady()) return;
            MaxSdk.UpdateMRecPosition(adsConfig.MRec.Id, (MaxSdkBase.AdViewPosition)adPosition);
#endif
        }

        public void DestroyMRec()
        {
#if APPLOVIN_MAX_ENABLE
            if (!_mrecCreated) return;
            FGLogHelper.Log($"[MAX] Destroying MRec Ad...");
            MaxSdk.DestroyMRec(adsConfig.MRec.Id);
            _mrecCreated = false;
            mrecAdLoaded = false;
#endif
        }

        public void HideMRec()
        {
#if APPLOVIN_MAX_ENABLE
            if (!_isInitialized) return;

            FGLogHelper.Log($"[MAX] Hiding MRec Ad...");
            FGPublicEvent.MRec.OnMRecHiddenEvent?.Invoke(null);
            // Chỉ Hide, không đụng auto-refresh — đúng bằng HideBanner.
            MaxSdk.HideMRec(adsConfig.MRec.Id);
#endif
        }

        public bool IsMRecReady()
        {
#if APPLOVIN_MAX_ENABLE
            if (FGInternalData.IsRemoveAds) return false;
            if (!_isInitialized) return false;
            return !string.IsNullOrEmpty(adsConfig.MRec.Id) && mrecAdLoaded;
#else
            return false;
#endif
        }

#if APPLOVIN_MAX_ENABLE
        private static FGAdsInfo ToFGAdsInfo(MaxSdkBase.AdInfo adInfo, string location)
        {
            if (adInfo == null) return null;
            return new FGAdsInfo(adInfo.AdUnitIdentifier, adInfo.AdFormat, adInfo.NetworkName, adInfo.NetworkPlacement,
                location,
                adInfo.CreativeIdentifier, adInfo.Revenue, adInfo.RevenuePrecision, adInfo.LatencyMillis,
                adInfo.DspName);
        }
#endif

        // ─── Định tuyến theo ad unit (IFGAdsProvider, v2) ────────────────────
        //
        // MAX chạy waterfall BÊN TRONG một ad unit, nên mỗi format chỉ có đúng một id và không có gì
        // để định tuyến: id orchestrator đưa xuống luôn bằng id trong config. Vì vậy mọi hàm ở đây
        // chỉ chuyển tiếp về bản không tham số ở trên — cố tình không đụng vào 1400 dòng logic đã
        // chạy ổn định chỉ để đổi chỗ lấy id.
        //
        // Ngoại lệ duy nhất là các hàm MRec dùng chung (UpdateMRecPosition/DestroyMRec/HideMRec):
        // chúng không nhận id ngay từ hợp đồng vì MAX chỉ dựng được một MRec view tại một thời điểm.

        void IFGAdsProvider.LoadInterstitial(string adUnitId) => LoadInterstitial();

        void IFGAdsProvider.ShowInterstitial(string adUnitId, string placement, string playMode,
            double currentLevel, Dictionary<string, object> parameters, Action onInterstitialClosed) =>
            ShowInterstitial(placement, playMode, currentLevel, parameters, onInterstitialClosed);

        bool IFGAdsProvider.IsInterstitialReady(string adUnitId) => IsInterstitialReady();

        void IFGAdsProvider.LoadRewarded(string adUnitId) => LoadRewarded();

        void IFGAdsProvider.ShowRewarded(string adUnitId, string placement, string playMode,
            double currentLevel, Action onRewarded, Dictionary<string, object> parameters,
            Action<string> onFailed) =>
            ShowRewarded(placement, playMode, currentLevel, onRewarded, parameters, onFailed);

        bool IFGAdsProvider.IsRewardedReady(string adUnitId) => IsRewardedReady();

        void IFGAdsProvider.LoadBanner(string adUnitId) => LoadBanner();

        void IFGAdsProvider.ShowBanner(string adUnitId, string placement, string playMode,
            double currentLevel, Dictionary<string, object> parameters) =>
            ShowBanner(placement, playMode, currentLevel, parameters);

        void IFGAdsProvider.HideBanner(string adUnitId) => HideBanner();

        bool IFGAdsProvider.IsBannerReady(string adUnitId) => IsBannerReady();

        void IFGAdsProvider.LoadAppOpen(string adUnitId) => LoadAppOpen();

        void IFGAdsProvider.ShowAppOpen(string adUnitId, string placement, string playMode,
            double currentLevel, Dictionary<string, object> parameters) =>
            ShowAppOpen(placement, playMode, currentLevel, parameters);

        bool IFGAdsProvider.IsAppOpenReady(string adUnitId) => IsAppOpenReady();

        void IFGAdsProvider.LoadMRec(string adUnitId) => LoadMRec();

        void IFGAdsProvider.ShowMRec(string adUnitId, string placement, string playMode,
            double currentLevel, Dictionary<string, object> parameters) =>
            ShowMRec(placement, playMode, currentLevel, parameters);

        void IFGAdsProvider.ShowMRecAt(string adUnitId, string placement, string playMode,
            double currentLevel, Vector2 screenPos, Dictionary<string, object> parameters) =>
            ShowMRecAt(placement, playMode, currentLevel, screenPos, parameters);

        void IFGAdsProvider.ShowMRecPreset(string adUnitId, string placement, string playMode,
            double currentLevel, int adPosition, Dictionary<string, object> parameters) =>
            ShowMRecPreset(placement, playMode, currentLevel, adPosition, parameters);

        bool IFGAdsProvider.IsMRecReady(string adUnitId) => IsMRecReady();
    }
}