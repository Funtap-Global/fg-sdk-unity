using System;
using System.Collections;
using System.Collections.Generic;
using FunGlobalSDK.Ads.Core;
using FunGlobalSDK.Ads.Providers.Base;
using FunGlobalSDK.Public;
using FunGlobalSDK.Public.Common;
using FunGlobalSDK.Public.Core;
using FunGlobalSDK.Utils;
#if ADMOB_SDK_ENABLE
using GoogleMobileAds.Api;
#endif
using UnityEngine;

namespace Ads.Providers.Admob
{
    /// <summary>
    /// AdMob provider — <b>N instance cho mỗi format</b>, keyed theo ad unit id.
    ///
    /// <para>Trước 4.0.0 mỗi format giữ đúng một ad object, nên toàn bộ retry / trạng thái ready /
    /// callback đều giả định "một ad cho mỗi format". Từ khi inter và appOpen được chia id theo vị
    /// trí, giả định đó sai: hai vị trí load song song sẽ ghi đè lẫn nhau, và một unit no-fill sẽ
    /// kéo backoff của cả format.</para>
    ///
    /// <para>Lời giải: gói toàn bộ trạng thái của một ad object vào <see cref="FullscreenSlot"/> rồi
    /// giữ <c>Dictionary&lt;adUnitId, slot&gt;</c>. Banner và MRec vẫn một view — AdMob chỉ gắn được
    /// một view mỗi loại vào window, và v2 cũng chỉ cho banner/mrec đúng một id.</para>
    /// </summary>
    internal class FGAdmobAdsProvider : IFGAdsProvider
    {
        public event Action OnInitialized;
        public event Action<string> OnInitializationFailed;
        public event Action OnBannerLoaded;

        private const string Network = "google_admob";

        private readonly FGAdmobProviderOptions _options;

        private bool _isInitialized;
        private bool _isInit;
        private FGAdsOrchestrator _orchestrator;

        private bool _showAOAfterAds;

        private string _lastPlayMode;
        private double _lastLevel;

        // ─── Slot ──────────────────────────────────────────────────────────

        /// <summary>
        /// Toàn bộ trạng thái của MỘT ad unit full màn. Mọi field ở đây trước 4.0.0 là biến của cả
        /// class (một bộ cho mỗi format) — đó chính là chỗ hai vị trí đè nhau.
        /// </summary>
        private sealed class FullscreenSlot
        {
            public string AdUnitId;
            public string Format;

            public int RetryCount;
            public int RequestCount;
            public string LastLoadReason;
            public bool IsLoading;

            public DateTime LoadStart;
            public DateTime ShowStart;

            public string LastPlacement = "first";
            public Dictionary<string, object> Params;

            public Action OnClosed;
            public Action OnRewarded;

            // Đi cặp với OnRewarded: đúng một trong hai chạy, một lần.
            public Action<string> OnRewardFailed;

#if ADMOB_SDK_ENABLE
            public InterstitialAd Inter;
            public RewardedAd Rewarded;
            public AppOpenAd AppOpen;
#endif
        }

        private readonly Dictionary<string, FullscreenSlot> _inters = new Dictionary<string, FullscreenSlot>();
        private readonly Dictionary<string, FullscreenSlot> _rewards = new Dictionary<string, FullscreenSlot>();
        private readonly Dictionary<string, FullscreenSlot> _appOpens = new Dictionary<string, FullscreenSlot>();

        // Banner / MRec — một view mỗi loại, kèm id đang gắn với view đó.
        private string _bannerUnitId;
        private string _mrecUnitId;
        private bool _isBannerShowing;
        private bool _isBannerLoaded;
        private bool _mrecAdLoaded;
        private int _bannerRetryCount;
        private int _mrecRetryCount;
        private DateTime _bannerLoadStart;
        private DateTime _mrecLoadStart;
        private string _bannerLastLoadReason;
        private string _mrecLastLoadReason;
        private string _lastBannerPlacement = "first";
        private string _lastMRecPlacement = "first";
        private Dictionary<string, object> _bannerParams;
        private Dictionary<string, object> _mrecParams;

#if ADMOB_SDK_ENABLE
        private BannerView _bannerView;
        private BannerView _mrecView;
#endif

        public FGAdmobAdsProvider(FGAdmobProviderOptions options)
        {
            _options = options ?? new FGAdmobProviderOptions();
        }

        // ─── Slot helpers ──────────────────────────────────────────────────

        private FullscreenSlot GetSlot(Dictionary<string, FullscreenSlot> table, string adUnitId, string format)
        {
            if (string.IsNullOrEmpty(adUnitId)) return null;

            if (!table.TryGetValue(adUnitId, out var slot))
            {
                slot = new FullscreenSlot { AdUnitId = adUnitId, Format = format };
                table[adUnitId] = slot;
            }

            return slot;
        }

        // ─── Retry ─────────────────────────────────────────────────────────

        /// <summary>
        /// Backoff luỹ thừa, kẹp trần ở <c>RetryMaxSeconds</c>. Đếm theo SLOT chứ không theo format.
        /// </summary>
        private void RetryLoad(FullscreenSlot slot, Action loadAction)
        {
            if (slot.RetryCount >= _options.RetryMaxAttempts)
            {
                FGLogHelper.Warning(
                    $"[Ads Admob][{slot.Format}] Hết {_options.RetryMaxAttempts} lần retry cho unit {slot.AdUnitId} — dừng.");
                return;
            }

            var delay = Mathf.Min(
                _options.RetryBaseSeconds * (float)Math.Pow(2, slot.RetryCount),
                _options.RetryMaxSeconds);

            slot.RetryCount++;
            FGLogHelper.Log($"[Ads Admob][{slot.Format}] Retry #{slot.RetryCount} cho {slot.AdUnitId} sau {delay}s...");
            FGMainThreadDispatcher.EnqueueCoroutine(RetryCoroutine(delay, loadAction));
        }

        private void RetryView(ref int retryCount, Action loadAction, string format)
        {
            if (retryCount >= _options.RetryMaxAttempts)
            {
                FGLogHelper.Warning($"[Ads Admob][{format}] Hết {_options.RetryMaxAttempts} lần retry — dừng.");
                return;
            }

            var delay = Mathf.Min(
                _options.RetryBaseSeconds * (float)Math.Pow(2, retryCount),
                _options.RetryMaxSeconds);

            retryCount++;
            FGLogHelper.Log($"[Ads Admob][{format}] Retry sau {delay}s...");
            FGMainThreadDispatcher.EnqueueCoroutine(RetryCoroutine(delay, loadAction));
        }

        private static IEnumerator RetryCoroutine(float delay, Action loadAction)
        {
            yield return new WaitForSecondsRealtime(delay);
            loadAction?.Invoke();
        }

        private static string MapAdMobErrorToReason(int code)
        {
            switch (code)
            {
                case 3: return "no_fill";
                case 2: return "network";
                case 1: return "config";
                default: return "unknown";
            }
        }

        // ─── Tracking ──────────────────────────────────────────────────────

        private void LogAdRequest(string adUnitId, string adFormat, string location, bool success,
            string reason, double value, int requestCount = 0)
        {
            var param = new Dictionary<string, object>
            {
                { "play_mode", _lastPlayMode },
                { "level", _lastLevel },
                { "ad_platform", FGConstValue.admob_sdk },
                { "ad_network", Network },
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

        private void LogAdDisplay(string adUnitId, string adFormat, string location, bool success,
            string reason, double value)
        {
            var param = new Dictionary<string, object>
            {
                { "play_mode", _lastPlayMode },
                { "level", _lastLevel },
                { "ad_platform", FGConstValue.admob_sdk },
                { "ad_network", Network },
                { FGConstValue.AdFormat, adFormat },
                { "location", location },
                { "success", success ? "true" : "false" },
                { "reason", reason?.ToLower() ?? "unknown" },
                { "value", value },
                { FGConstValue.AdUnitId, adUnitId }
            };
            FGSDK.Instance.LogEvent(FGConstValue.AdDisplay, param, FGEvent.ProviderType.Firebase);
        }

        private void LogAdCompleted(string adUnitId, string adFormat, string location, bool success, double value)
        {
            var param = new Dictionary<string, object>
            {
                { "play_mode", _lastPlayMode },
                { "level", _lastLevel },
                { "ad_platform", FGConstValue.admob_sdk },
                { "ad_network", Network },
                { FGConstValue.AdFormat, adFormat },
                { "location", location },
                { "success", success ? "true" : "false" },
                { "value", value },
                { FGConstValue.AdUnitId, adUnitId }
            };
            FGSDK.Instance.LogEvent(FGConstValue.AdCompleted, param, FGEvent.ProviderType.Firebase);
        }

#if ADMOB_SDK_ENABLE
        private void LogRevenue(string adUnitId, string adFormat, AdValue adValue,
            Dictionary<string, object> extraParams, string location, string afEventName, string afAdType)
        {
            double revenue = adValue.Value / 1000000f;

            FGLogHelper.Log($"[Ads Admob][{adFormat}] Revenue Paid | adUnit:{adUnitId} | revenue:{revenue:F10}");

            var param = new Dictionary<string, object>
            {
                { FGConstValue.AdFormat, adFormat },
                { "ad_platform", FGConstValue.admob_sdk },
                { "ad_network", Network },
                { "value", revenue },
                { "currency", adValue.CurrencyCode },
                { "ad_unit_name", adUnitId },
                { FGConstValue.AdUnitId, adUnitId }
            };

            FGSDK.Instance.LogEvent(FGConstValue.AdImpression, param, FGEvent.ProviderType.Firebase);

#if APPSFLYER_SDK_ENABLE
            if (!string.IsNullOrEmpty(afEventName))
                AppsFlyerSDK.AppsFlyer.sendEvent(afEventName, null);

            var additionalParams = new Dictionary<string, string>
            {
                { "ad_type", afAdType },
                { "ad_unit", adUnitId },
            };
            var logRevenue = new AppsFlyerSDK.AFAdRevenueData(
                Network, AppsFlyerSDK.MediationNetwork.GoogleAdMob, adValue.CurrencyCode, revenue);
            AppsFlyerSDK.AppsFlyer.logAdRevenue(logRevenue, additionalParams);
            FGLogHelper.TrackingLog(
                $"[Appsflyer] logAdRevenue called for {adFormat} | adUnit:{adUnitId} | revenue:{revenue}");
#endif

            param["location"] = location;
            if (extraParams != null)
                foreach (var kv in extraParams)
                    param[kv.Key] = kv.Value;

            FGSDK.Instance.LogEvent(FGConstValue.AdRevenue, param, FGEvent.ProviderType.Firebase);
        }
#endif

        // ─── Initialize ────────────────────────────────────────────────────

        public void Initialize(FGAdsOrchestrator orchestrator)
        {
#if ADMOB_SDK_ENABLE
            if (_isInit) return;
            _isInit = true;

            FGLogHelper.Log("[Ads Admob] Initializing...");
            _orchestrator = orchestrator;

            // MobileAds.Initialize callback chạy trên background thread → phải dispatch về main thread
            MobileAds.Initialize(initStatus => FGMainThreadDispatcher.EnqueueCallback(OnSdkInitialized));
#else
            OnInitializationFailed?.Invoke("AdMob SDK not installed.");
#endif
        }

#if ADMOB_SDK_ENABLE
        private void OnSdkInitialized()
        {
            _isInitialized = true;
            FGLogHelper.Log("[Ads Admob] SDK Initialized.");

            if (FGSDK.Instance != null && FGSDK.Instance.IsRemoteConfigReady())
            {
                _showAOAfterAds = FGSDK.Instance.GetRemoteConfigBool("showAOAfterAds", false);
            }

            if (!_options.IsBackfill)
            {
                FGEvent.InitEvent.ApplovinInitComplete?.Invoke();
                FGInitStateMachine.SetReady(FGEvent.FGInitState.Ads);
            }

            OnInitialized?.Invoke();
        }
#endif

        // ─── Interstitial ──────────────────────────────────────────────────

        public void LoadInterstitial(string adUnitId)
        {
#if ADMOB_SDK_ENABLE
            if (FGInternalData.IsRemoveAds) return;
            if (!_isInitialized || string.IsNullOrEmpty(adUnitId)) return;
            if (IsInterstitialReady(adUnitId)) return;

            var slot = GetSlot(_inters, adUnitId, FGConstValue.Interstitial);
            if (slot == null || slot.IsLoading) return;

            slot.IsLoading = true;
            slot.LoadStart = DateTime.UtcNow;
            slot.RequestCount++;

            FGLogHelper.Log($"[AdMob] Loading Interstitial | unit:{adUnitId}...");
            FGPublicEvent.Interstitial.OnInterstitialRequestEvent?.Invoke(adUnitId);

            InterstitialAd.Load(adUnitId, new AdRequest(), (ad, error) =>
            {
                var loadSecs = (DateTime.UtcNow - slot.LoadStart).TotalSeconds;
                FGMainThreadDispatcher.EnqueueCallback(() =>
                {
                    slot.IsLoading = false;

                    if (error != null || ad == null)
                    {
                        slot.LastLoadReason = MapAdMobErrorToReason(error?.GetCode() ?? -1);
                        FGLogHelper.Error(
                            $"[Ads Admob][Interstitial] Load Failed | unit:{adUnitId} | code:{error?.GetCode()} | msg:{error?.GetMessage()}");
                        LogAdRequest(adUnitId, FGConstValue.Interstitial, slot.LastPlacement, false,
                            slot.LastLoadReason, loadSecs, slot.RequestCount);
                        FGEvent.InitEvent.OnInterInitComplete?.Invoke(false);
                        FGPublicEvent.Interstitial.OnInterstitialFailedToLoadEvent?.Invoke(null);
                        RetryLoad(slot, () => LoadInterstitial(adUnitId));
                        return;
                    }

                    slot.Inter?.Destroy();
                    slot.Inter = ad;
                    slot.RetryCount = 0;
                    slot.LastLoadReason = null;
                    RegisterInterstitialEvents(slot);

                    FGLogHelper.Log($"[Ads Admob][Interstitial] Loaded | unit:{adUnitId}");
                    LogAdRequest(adUnitId, FGConstValue.Interstitial, slot.LastPlacement, true, "success",
                        loadSecs, slot.RequestCount);
                    FGEvent.InitEvent.OnInterInitComplete?.Invoke(true);
                    FGPublicEvent.Interstitial.OnInterstitialLoadedEvent?.Invoke(
                        ToFGAdsInfo(adUnitId, FGConstValue.Interstitial, slot.LastPlacement, 0));
                });
            });
#endif
        }

#if ADMOB_SDK_ENABLE
        private void RegisterInterstitialEvents(FullscreenSlot slot)
        {
            var ad = slot.Inter;
            var adUnitId = slot.AdUnitId;

            ad.OnAdPaid += adValue => FGMainThreadDispatcher.EnqueueCallback(() =>
            {
                FGSDK.Instance.RecordFirstInterEcpm(adValue.Value / 1000000f);
                LogRevenue(adUnitId, FGConstValue.Interstitial, adValue, slot.Params, slot.LastPlacement,
                    "af_inters_displayed", FGConstValue.Interstitial);
            });

            ad.OnAdImpressionRecorded += () => FGMainThreadDispatcher.EnqueueCallback(() =>
            {
                var displaySecs = (DateTime.UtcNow - slot.ShowStart).TotalSeconds;
                FGLogHelper.Log($"[Ads Admob][Interstitial] Displayed | unit:{adUnitId}");
                LogAdDisplay(adUnitId, FGConstValue.Interstitial, slot.LastPlacement, true, "success", displaySecs);
                FGPublicEvent.Interstitial.OnInterstitialShownEvent?.Invoke(
                    ToFGAdsInfo(adUnitId, FGConstValue.Interstitial, slot.LastPlacement, 0));
            });

            ad.OnAdClicked += () => FGMainThreadDispatcher.EnqueueCallback(() =>
            {
                FGLogHelper.Log($"[Ads Admob][Interstitial] Clicked | unit:{adUnitId}");
                FGPublicEvent.Interstitial.OnInterstitialClickedEvent?.Invoke(
                    ToFGAdsInfo(adUnitId, FGConstValue.Interstitial, slot.LastPlacement, 0));
            });

            ad.OnAdFullScreenContentClosed += () => FGMainThreadDispatcher.EnqueueCallback(() =>
            {
                var completedSecs = (DateTime.UtcNow - slot.ShowStart).TotalSeconds;
                FGLogHelper.Log($"[Ads Admob][Interstitial] Hidden | unit:{adUnitId}");
                LogAdCompleted(adUnitId, FGConstValue.Interstitial, slot.LastPlacement, true, completedSecs);
                FGEvent.Ads.ResetAOAction?.Invoke();
                FGPublicEvent.Interstitial.OnInterstitialClosedEvent?.Invoke(
                    ToFGAdsInfo(adUnitId, FGConstValue.Interstitial, slot.LastPlacement, 0));

                var cb = slot.OnClosed;
                slot.OnClosed = null;
                slot.Params = null;
                cb?.Invoke();

                if (_options.AutoReloadInterstitial(adUnitId)) LoadInterstitial(adUnitId);
            });

            ad.OnAdFullScreenContentFailed += adError => FGMainThreadDispatcher.EnqueueCallback(() =>
            {
                var displaySecs = (DateTime.UtcNow - slot.ShowStart).TotalSeconds;
                FGLogHelper.Error($"[Ads Admob][Interstitial] Display Failed | unit:{adUnitId} | {adError?.GetMessage()}");
                LogAdDisplay(adUnitId, FGConstValue.Interstitial, slot.LastPlacement, false,
                    MapAdMobErrorToReason(adError?.GetCode() ?? -1), displaySecs);

                // Nhánh fail PHẢI nhả cờ y như nhánh Closed. ShowInterstitial đã đặt
                // openAppAction = Ads trước khi gọi Show; fail-to-display thì không có Closed nào
                // tới nữa, bỏ qua đây là cờ kẹt Ads đến hết phiên và MỌI AppOpen sau đó bị ignore.
                FGEvent.Ads.ResetAOAction?.Invoke();

                FGPublicEvent.Interstitial.OnInterstitialFailedToShowEvent?.Invoke(
                    ToFGAdsInfo(adUnitId, FGConstValue.Interstitial, slot.LastPlacement, 0));

                var cb = slot.OnClosed;
                slot.OnClosed = null;
                slot.Params = null;
                cb?.Invoke();

                if (_options.AutoReloadInterstitial(adUnitId)) LoadInterstitial(adUnitId);
            });
        }
#endif

        public void ShowInterstitial(string adUnitId, string placement, string playMode, double currentLevel,
            Dictionary<string, object> parameters = null, Action onInterstitialClosed = null)
        {
#if ADMOB_SDK_ENABLE
            _lastPlayMode = playMode;
            _lastLevel = currentLevel;

            if (FGInternalData.IsRemoveAds || !_isInitialized)
            {
                onInterstitialClosed?.Invoke();
                return;
            }

            if (!IsInterstitialReady(adUnitId))
            {
                var reason = _inters.TryGetValue(adUnitId ?? "", out var s) ? s.LastLoadReason : null;
                LogAdDisplay(adUnitId, FGConstValue.Interstitial, placement, false, reason ?? "not_ready", 0d);
                onInterstitialClosed?.Invoke();
                return;
            }

            var slot = _inters[adUnitId];
            FGSDK.openAppAction = FGSDK.OpenAppAction.Ads;
            slot.ShowStart = DateTime.UtcNow;
            slot.OnClosed = onInterstitialClosed;
            slot.LastPlacement = placement;
            slot.Params = parameters ?? new Dictionary<string, object>();
            slot.Params["play_mode"] = playMode;
            slot.Params["level"] = currentLevel;
            slot.Inter.Show();
#else
            onInterstitialClosed?.Invoke();
#endif
        }

        public bool IsInterstitialReady(string adUnitId)
        {
#if ADMOB_SDK_ENABLE
            if (FGInternalData.IsRemoveAds || !_isInitialized) return false;
            if (string.IsNullOrEmpty(adUnitId)) return false;
            return _inters.TryGetValue(adUnitId, out var slot) && slot.Inter != null && slot.Inter.CanShowAd();
#else
            return false;
#endif
        }

        // ─── Rewarded ──────────────────────────────────────────────────────

        public void LoadRewarded(string adUnitId)
        {
#if ADMOB_SDK_ENABLE
            if (!_isInitialized || string.IsNullOrEmpty(adUnitId)) return;
            if (IsRewardedReady(adUnitId)) return;

            var slot = GetSlot(_rewards, adUnitId, FGConstValue.Reward);
            if (slot == null || slot.IsLoading) return;

            slot.IsLoading = true;
            slot.LoadStart = DateTime.UtcNow;
            slot.RequestCount++;

            FGLogHelper.Log($"[AdMob] Loading Rewarded | unit:{adUnitId}...");
            FGPublicEvent.Rewarded.OnRewardedRequestEvent?.Invoke(adUnitId);

            RewardedAd.Load(adUnitId, new AdRequest(), (ad, error) =>
            {
                var loadSecs = (DateTime.UtcNow - slot.LoadStart).TotalSeconds;
                FGMainThreadDispatcher.EnqueueCallback(() =>
                {
                    slot.IsLoading = false;

                    if (error != null || ad == null)
                    {
                        slot.LastLoadReason = MapAdMobErrorToReason(error?.GetCode() ?? -1);
                        FGLogHelper.Error(
                            $"[Ads Admob][Rewarded] Load Failed | unit:{adUnitId} | code:{error?.GetCode()} | msg:{error?.GetMessage()}");
                        LogAdRequest(adUnitId, FGConstValue.Reward, slot.LastPlacement, false,
                            slot.LastLoadReason, loadSecs, slot.RequestCount);
                        FGEvent.InitEvent.OnRewardInitComplete?.Invoke(false);
                        FGPublicEvent.Rewarded.OnRewardedFailedToLoadEvent?.Invoke(null);
                        RetryLoad(slot, () => LoadRewarded(adUnitId));
                        return;
                    }

                    slot.Rewarded?.Destroy();
                    slot.Rewarded = ad;
                    slot.RetryCount = 0;
                    slot.LastLoadReason = null;
                    RegisterRewardedEvents(slot);

                    FGLogHelper.Log($"[Ads Admob][Rewarded] Loaded | unit:{adUnitId}");
                    LogAdRequest(adUnitId, FGConstValue.Reward, slot.LastPlacement, true, "success",
                        loadSecs, slot.RequestCount);
                    FGEvent.InitEvent.OnRewardInitComplete?.Invoke(true);
                    FGPublicEvent.Rewarded.OnRewardedLoadedEvent?.Invoke(
                        ToFGAdsInfo(adUnitId, FGConstValue.Reward, slot.LastPlacement, 0));
                });
            });
#endif
        }

#if ADMOB_SDK_ENABLE
        private void RegisterRewardedEvents(FullscreenSlot slot)
        {
            var ad = slot.Rewarded;
            var adUnitId = slot.AdUnitId;

            ad.OnAdPaid += adValue => FGMainThreadDispatcher.EnqueueCallback(() =>
            {
                FGSDK.Instance.RecordFirstRewardEcpm(adValue.Value / 1000000f);
                LogRevenue(adUnitId, FGConstValue.Reward, adValue, slot.Params, slot.LastPlacement,
                    "af_rewarded_displayed", FGConstValue.Reward);
            });

            ad.OnAdImpressionRecorded += () => FGMainThreadDispatcher.EnqueueCallback(() =>
            {
                var displaySecs = (DateTime.UtcNow - slot.ShowStart).TotalSeconds;
                FGLogHelper.Log($"[Ads Admob][Rewarded] Displayed | unit:{adUnitId}");
                LogAdDisplay(adUnitId, FGConstValue.Reward, slot.LastPlacement, true, "success", displaySecs);
                FGPublicEvent.Rewarded.OnRewardedShownEvent?.Invoke(
                    ToFGAdsInfo(adUnitId, FGConstValue.Reward, slot.LastPlacement, 0));
            });

            ad.OnAdClicked += () => FGMainThreadDispatcher.EnqueueCallback(() =>
            {
                FGLogHelper.Log($"[Ads Admob][Rewarded] Clicked | unit:{adUnitId}");
                FGPublicEvent.Rewarded.OnRewardedClickedEvent?.Invoke(
                    ToFGAdsInfo(adUnitId, FGConstValue.Reward, slot.LastPlacement, 0));
            });

            ad.OnAdFullScreenContentClosed += () => FGMainThreadDispatcher.EnqueueCallback(() =>
            {
                var completedSecs = (DateTime.UtcNow - slot.ShowStart).TotalSeconds;

                // OnRewarded chưa null nghĩa là callback thưởng chưa từng chạy → user thoát sớm.
                bool rewardGranted = slot.OnRewarded == null;

                FGLogHelper.Log($"[Ads Admob][Rewarded] Hidden | unit:{adUnitId}");
                LogAdCompleted(adUnitId, FGConstValue.Reward, slot.LastPlacement, rewardGranted, completedSecs);
                FGEvent.Ads.ResetAOAction?.Invoke();
                FGPublicEvent.Rewarded.OnRewardedClosedEvent?.Invoke(
                    ToFGAdsInfo(adUnitId, FGConstValue.Reward, slot.LastPlacement, 0));

                if (!rewardGranted)
                {
                    FGLogHelper.Warning("[Ads Admob][Rewarded] User exited without completing reward");
                    slot.OnRewarded = null;
                    var cb = slot.OnRewardFailed;
                    slot.OnRewardFailed = null;
                    cb?.Invoke("user_closed");
                }

                slot.OnRewardFailed = null;
                slot.Params = null;
                if (_options.AutoReloadRewarded(adUnitId)) LoadRewarded(adUnitId);
            });

            ad.OnAdFullScreenContentFailed += adError => FGMainThreadDispatcher.EnqueueCallback(() =>
            {
                var displaySecs = (DateTime.UtcNow - slot.ShowStart).TotalSeconds;
                FGLogHelper.Error($"[Ads Admob][Rewarded] Display Failed | unit:{adUnitId} | {adError?.GetMessage()}");
                LogAdDisplay(adUnitId, FGConstValue.Reward, slot.LastPlacement, false,
                    MapAdMobErrorToReason(adError?.GetCode() ?? -1), displaySecs);
                FGEvent.Ads.ResetAOAction?.Invoke();   // xem chú thích ở nhánh fail của Interstitial
                FGPublicEvent.Rewarded.OnRewardedFailedToShowEvent?.Invoke(
                    ToFGAdsInfo(adUnitId, FGConstValue.Reward, slot.LastPlacement, 0));

                slot.OnRewarded = null;
                var failCb = slot.OnRewardFailed;
                slot.OnRewardFailed = null;
                failCb?.Invoke("display_failed");

                slot.Params = null;
                if (_options.AutoReloadRewarded(adUnitId)) LoadRewarded(adUnitId);
            });
        }
#endif

        public void ShowRewarded(string adUnitId, string placement, string playMode, double currentLevel,
            Action onRewarded, Dictionary<string, object> parameters = null, Action<string> onFailed = null)
        {
#if ADMOB_SDK_ENABLE
            _lastPlayMode = playMode;
            _lastLevel = currentLevel;

            if (!_isInitialized)
            {
                onFailed?.Invoke("sdk_not_ready");
                return;
            }

            if (!IsRewardedReady(adUnitId))
            {
                FGLogHelper.Warning($"[Ads Admob][Rewarded] Not ready | unit:{adUnitId} placement:{placement} — loading");
                LoadRewarded(adUnitId);
                var reason = _rewards.TryGetValue(adUnitId ?? "", out var s) ? s.LastLoadReason : null;
                LogAdDisplay(adUnitId, FGConstValue.Reward, placement, false, reason ?? "not_ready", 0d);
                onFailed?.Invoke("not_ready");
                return;
            }

            var slot = _rewards[adUnitId];
            FGSDK.openAppAction = FGSDK.OpenAppAction.Ads;
            slot.ShowStart = DateTime.UtcNow;
            slot.OnRewarded = onRewarded;
            slot.OnRewardFailed = onFailed;
            slot.LastPlacement = placement;
            slot.Params = parameters ?? new Dictionary<string, object>();
            slot.Params["play_mode"] = playMode;
            slot.Params["level"] = currentLevel;

            slot.Rewarded.Show(reward => FGMainThreadDispatcher.EnqueueCallback(() =>
            {
                FGLogHelper.Log($"[Ads Admob][Rewarded] Reward Granted | {reward.Amount} {reward.Type}");
                FGPublicEvent.Rewarded.OnRewardedCompletedEvent?.Invoke(
                    ToFGAdsInfo(adUnitId, FGConstValue.Reward, slot.LastPlacement, 0));

                var cb = slot.OnRewarded;
                slot.OnRewarded = null;
                cb?.Invoke();
            }));
#endif
        }

        public bool IsRewardedReady(string adUnitId)
        {
#if ADMOB_SDK_ENABLE
            if (!_isInitialized || string.IsNullOrEmpty(adUnitId)) return false;
            return _rewards.TryGetValue(adUnitId, out var slot) && slot.Rewarded != null && slot.Rewarded.CanShowAd();
#else
            return false;
#endif
        }

        // ─── App Open ──────────────────────────────────────────────────────

        public void LoadAppOpen(string adUnitId)
        {
#if ADMOB_SDK_ENABLE
            if (FGInternalData.IsRemoveAds) return;
            if (!_isInitialized || string.IsNullOrEmpty(adUnitId)) return;
            if (IsAppOpenReady(adUnitId)) return;

            var slot = GetSlot(_appOpens, adUnitId, FGConstValue.AppOpen);
            if (slot == null || slot.IsLoading) return;

            slot.IsLoading = true;
            slot.LoadStart = DateTime.UtcNow;
            slot.RequestCount++;

            FGLogHelper.Log($"[AdMob] Loading AppOpen | unit:{adUnitId}...");
            FGPublicEvent.AppOpen.OnAppOpenRequestEvent?.Invoke(adUnitId);

            AppOpenAd.Load(adUnitId, new AdRequest(), (ad, error) =>
            {
                var loadSecs = (DateTime.UtcNow - slot.LoadStart).TotalSeconds;
                FGMainThreadDispatcher.EnqueueCallback(() =>
                {
                    slot.IsLoading = false;

                    if (error != null || ad == null)
                    {
                        slot.LastLoadReason = MapAdMobErrorToReason(error?.GetCode() ?? -1);
                        FGLogHelper.Error(
                            $"[Ads Admob][AppOpen] Load Failed | unit:{adUnitId} | code:{error?.GetCode()} | msg:{error?.GetMessage()}");
                        LogAdRequest(adUnitId, FGConstValue.AppOpen, slot.LastPlacement, false,
                            slot.LastLoadReason, loadSecs, slot.RequestCount);
                        FGEvent.InitEvent.OnAppOpenInitComplete?.Invoke(false);
                        FGPublicEvent.AppOpen.OnAppOpenFailedToLoadEvent?.Invoke(null);
                        RetryLoad(slot, () => LoadAppOpen(adUnitId));
                        return;
                    }

                    slot.AppOpen?.Destroy();
                    slot.AppOpen = ad;
                    slot.RetryCount = 0;
                    slot.LastLoadReason = null;
                    RegisterAppOpenEvents(slot);

                    FGLogHelper.Log($"[Ads Admob][AppOpen] Loaded | unit:{adUnitId}");
                    LogAdRequest(adUnitId, FGConstValue.AppOpen, slot.LastPlacement, true, "success",
                        loadSecs, slot.RequestCount);
                    FGEvent.InitEvent.OnAppOpenInitComplete?.Invoke(true);
                    FGPublicEvent.AppOpen.OnAppOpenLoadedEvent?.Invoke(
                        ToFGAdsInfo(adUnitId, FGConstValue.AppOpen, slot.LastPlacement, 0));
                });
            });
#endif
        }

#if ADMOB_SDK_ENABLE
        private void RegisterAppOpenEvents(FullscreenSlot slot)
        {
            var ad = slot.AppOpen;
            var adUnitId = slot.AdUnitId;

            ad.OnAdPaid += adValue => FGMainThreadDispatcher.EnqueueCallback(() =>
                LogRevenue(adUnitId, FGConstValue.AppOpen, adValue, slot.Params, slot.LastPlacement,
                    null, "AppOpen"));

            ad.OnAdImpressionRecorded += () => FGMainThreadDispatcher.EnqueueCallback(() =>
            {
                var displaySecs = (DateTime.UtcNow - slot.ShowStart).TotalSeconds;
                FGLogHelper.Log($"[Ads Admob][AppOpen] Displayed | unit:{adUnitId}");
                LogAdDisplay(adUnitId, FGConstValue.AppOpen, slot.LastPlacement, true, "success", displaySecs);
                FGPublicEvent.AppOpen.OnAppOpenShownEvent?.Invoke(
                    ToFGAdsInfo(adUnitId, FGConstValue.AppOpen, slot.LastPlacement, 0));
            });

            ad.OnAdClicked += () => FGMainThreadDispatcher.EnqueueCallback(() =>
            {
                FGLogHelper.Log($"[Ads Admob][AppOpen] Clicked | unit:{adUnitId}");
                FGPublicEvent.AppOpen.OnAppOpenClickedEvent?.Invoke(
                    ToFGAdsInfo(adUnitId, FGConstValue.AppOpen, slot.LastPlacement, 0));
            });

            ad.OnAdFullScreenContentClosed += () => FGMainThreadDispatcher.EnqueueCallback(() =>
            {
                var completedSecs = (DateTime.UtcNow - slot.ShowStart).TotalSeconds;
                FGLogHelper.Log($"[Ads Admob][AppOpen] Hidden | unit:{adUnitId}");
                LogAdCompleted(adUnitId, FGConstValue.AppOpen, slot.LastPlacement, true, completedSecs);
                FGPublicEvent.AppOpen.OnAppOpenClosedEvent?.Invoke(
                    ToFGAdsInfo(adUnitId, FGConstValue.AppOpen, slot.LastPlacement, 0));
                FGEvent.Ads.ResetAOAction?.Invoke();

                if (_options.AutoReloadAppOpen(adUnitId)) LoadAppOpen(adUnitId);
            });

            ad.OnAdFullScreenContentFailed += adError => FGMainThreadDispatcher.EnqueueCallback(() =>
            {
                var displaySecs = (DateTime.UtcNow - slot.ShowStart).TotalSeconds;
                FGLogHelper.Error($"[Ads Admob][AppOpen] Display Failed | unit:{adUnitId} | {adError?.GetMessage()}");
                LogAdDisplay(adUnitId, FGConstValue.AppOpen, slot.LastPlacement, false,
                    MapAdMobErrorToReason(adError?.GetCode() ?? -1), displaySecs);
                FGEvent.Ads.ResetAOAction?.Invoke();   // ShowAppOpenNow đặt cờ, fail thì phải nhả
                FGPublicEvent.AppOpen.OnAppOpenFailedToShowEvent?.Invoke(
                    ToFGAdsInfo(adUnitId, FGConstValue.AppOpen, slot.LastPlacement, 0));

                if (_options.AutoReloadAppOpen(adUnitId)) LoadAppOpen(adUnitId);
            });
        }
#endif

        public void ShowAppOpen(string adUnitId, string placement, string playMode, double currentLevel,
            Dictionary<string, object> parameters = null)
        {
#if ADMOB_SDK_ENABLE
            if (FGInternalData.IsRemoveAds) return;

            _lastPlayMode = playMode;
            _lastLevel = currentLevel;

            if (!_isInitialized) return;

            // Re-entrancy guard PHẢI đứng TRƯỚC check IsAppOpenReady().
            // AppOpen ad là Activity riêng → khi ad đóng sẽ tự sinh thêm 1 OnApplicationPause(false),
            // khiến game gọi ShowAppOpen lần 2. Lúc đó ad vừa bị tiêu thụ (đang reload) nên
            // IsAppOpenReady()=false; nếu để check not-ready chạy trước, nó sẽ log ad_request +
            // ad_display GIẢ → double event lên Firebase.
            if (FGSDK.openAppAction != FGSDK.OpenAppAction.NONE)
            {
                var prevAction = FGSDK.openAppAction;

                if (prevAction == FGSDK.OpenAppAction.Ads && _showAOAfterAds && IsAppOpenReady(adUnitId))
                {
                    ShowAppOpenNow(adUnitId, placement, playMode, currentLevel, parameters);
                    FGLogHelper.Log($"[Ads Admob][AppOpen] Show AO after Ads, placement={placement}");
                    return;
                }

                FGLogHelper.Log($"[Ads Admob][AppOpen] Ignore AppOpen, current action={prevAction}");
                return;
            }

            if (!IsAppOpenReady(adUnitId))
            {
                FGLogHelper.Warning($"[Ads Admob][AppOpen] Not ready | unit:{adUnitId} placement:{placement} — loading");
                LoadAppOpen(adUnitId);
                var reason = _appOpens.TryGetValue(adUnitId ?? "", out var s) ? s.LastLoadReason : null;
                LogAdDisplay(adUnitId, FGConstValue.AppOpen, placement, false, reason ?? "not_ready", 0d);
                return;
            }

            ShowAppOpenNow(adUnitId, placement, playMode, currentLevel, parameters);
#endif
        }

#if ADMOB_SDK_ENABLE
        private void ShowAppOpenNow(string adUnitId, string placement, string playMode, double currentLevel,
            Dictionary<string, object> parameters)
        {
            var slot = _appOpens[adUnitId];
            FGSDK.openAppAction = FGSDK.OpenAppAction.Ads;
            slot.ShowStart = DateTime.UtcNow;
            slot.LastPlacement = placement;
            slot.Params = parameters ?? new Dictionary<string, object>();
            slot.Params["play_mode"] = playMode;
            slot.Params["level"] = currentLevel;
            slot.AppOpen.Show();
        }
#endif

        public bool IsAppOpenReady(string adUnitId)
        {
#if ADMOB_SDK_ENABLE
            if (FGInternalData.IsRemoveAds || !_isInitialized) return false;
            if (string.IsNullOrEmpty(adUnitId)) return false;
            return _appOpens.TryGetValue(adUnitId, out var slot) && slot.AppOpen != null && slot.AppOpen.CanShowAd();
#else
            return false;
#endif
        }

        // ─── Banner ────────────────────────────────────────────────────────

        public void LoadBanner(string adUnitId)
        {
#if ADMOB_SDK_ENABLE
            if (FGInternalData.IsRemoveAds) return;
            if (!_isInitialized || string.IsNullOrEmpty(adUnitId)) return;

            FGLogHelper.Log($"[AdMob] Creating Banner | unit:{adUnitId}...");
            FGPublicEvent.Banner.OnBannerRequestEvent?.Invoke(adUnitId);
            _bannerLoadStart = DateTime.UtcNow;
            _bannerUnitId = adUnitId;

            _bannerView?.Destroy();

            // Adaptive banner: chiều cao theo màn hình thay vì cố định 320x50. Phải hỏi AdMob kích
            // thước TRƯỚC khi dựng view — đổi size sau khi dựng thì không có tác dụng.
            var size = _options.AdaptiveBanner
                ? AdSize.GetCurrentOrientationAnchoredAdaptiveBannerAdSizeWithWidth(AdSize.FullWidth)
                : AdSize.Banner;

            _bannerView = new BannerView(adUnitId, size, ToAdPosition(_options.BannerPosition, AdPosition.Bottom));
            _bannerView.OnBannerAdLoaded += OnBannerAdLoaded;
            _bannerView.OnBannerAdLoadFailed += OnBannerAdLoadFailed;
            _bannerView.OnAdClicked += OnBannerAdClicked;
            _bannerView.OnAdPaid += OnBannerAdRevenuePaid;
            // BannerView cua AdMob TU HIEN ngay khi load xong — khac MAX (CreateBanner an mac dinh).
            // Hide() ngay luc dung view la cach duy nhat de no khong tu nhay len de banner MAX.
            _bannerView.Hide();

            _bannerView.LoadAd(new AdRequest());
#endif
        }

#if ADMOB_SDK_ENABLE
        private static AdPosition ToAdPosition(string name, AdPosition fallback)
        {
            if (string.IsNullOrWhiteSpace(name)) return fallback;
            switch (name.Trim().ToLowerInvariant())
            {
                case "top": return AdPosition.Top;
                case "bottom": return AdPosition.Bottom;
                case "center": return AdPosition.Center;
                case "topleft": return AdPosition.TopLeft;
                case "topright": return AdPosition.TopRight;
                case "bottomleft": return AdPosition.BottomLeft;
                case "bottomright": return AdPosition.BottomRight;
                default: return fallback;
            }
        }

        private void OnBannerAdLoaded()
        {
            var loadSecs = (DateTime.UtcNow - _bannerLoadStart).TotalSeconds;
            FGMainThreadDispatcher.EnqueueCallback(() =>
            {
                _bannerRetryCount = 0;
                _bannerLastLoadReason = null;
                _isBannerLoaded = true;

                FGLogHelper.Log("[Ads Admob][Banner] Loaded");
                LogAdRequest(_bannerUnitId, FGConstValue.Banner, _lastBannerPlacement, true, "success", loadSecs);
                // KHONG tu Show — xem chu thich o IFGAdsProvider.OnBannerLoaded.
                OnBannerLoaded?.Invoke();
                FGEvent.InitEvent.OnBannerInitComplete?.Invoke(true);
                FGPublicEvent.Banner.OnBannerLoadedEvent?.Invoke(
                    ToFGAdsInfo(_bannerUnitId, FGConstValue.Banner, _lastBannerPlacement, 0));
            });
        }

        private void OnBannerAdLoadFailed(LoadAdError error)
        {
            var loadSecs = (DateTime.UtcNow - _bannerLoadStart).TotalSeconds;
            _bannerLastLoadReason = MapAdMobErrorToReason(error?.GetCode() ?? -1);
            var unitId = _bannerUnitId;

            FGMainThreadDispatcher.EnqueueCallback(() =>
            {
                FGLogHelper.Error($"[Ads Admob][Banner] Load Failed | code:{error?.GetCode()} | msg:{error?.GetMessage()}");
                LogAdRequest(unitId, FGConstValue.Banner, _lastBannerPlacement, false, _bannerLastLoadReason, loadSecs);
                FGEvent.InitEvent.OnBannerInitComplete?.Invoke(false);
                FGPublicEvent.Banner.OnBannerFailedToLoadEvent?.Invoke(null);
                _isBannerLoaded = false;
                _isBannerShowing = false;
                RetryView(ref _bannerRetryCount, () => LoadBanner(unitId), "Banner");
            });
        }

        private void OnBannerAdClicked()
        {
            FGMainThreadDispatcher.EnqueueCallback(() =>
            {
                FGLogHelper.Log("[Ads Admob][Banner] Clicked");
                FGPublicEvent.Banner.OnBannerClickedEvent?.Invoke(
                    ToFGAdsInfo(_bannerUnitId, FGConstValue.Banner, _lastBannerPlacement, 0));
            });
        }

        private void OnBannerAdRevenuePaid(AdValue adValue)
        {
            FGMainThreadDispatcher.EnqueueCallback(() =>
            {
                FGPublicEvent.Banner.OnBannerRevenuePaidEvent?.Invoke(
                    ToFGAdsInfo(_bannerUnitId, FGConstValue.Banner, _lastBannerPlacement, adValue.Value / 1000000f));
                LogRevenue(_bannerUnitId, FGConstValue.Banner, adValue, _bannerParams, _lastBannerPlacement,
                    null, FGConstValue.Banner);
            });
        }
#endif

        public void ShowBanner(string adUnitId, string placement, string playMode, double currentLevel,
            Dictionary<string, object> parameters = null)
        {
#if ADMOB_SDK_ENABLE
            if (FGInternalData.IsRemoveAds) return;

            _lastPlayMode = playMode;
            _lastLevel = currentLevel;

            if (!_isInitialized || _isBannerShowing || !_isBannerLoaded) return;

            _isBannerShowing = true;
            _lastBannerPlacement = placement;
            _bannerParams = parameters ?? new Dictionary<string, object>();
            _bannerParams["play_mode"] = playMode;
            _bannerParams["level"] = currentLevel;

            FGLogHelper.Log("[AdMob] Showing Banner Ad...");
            FGPublicEvent.Banner.OnBannerShownEvent?.Invoke(null);
            _bannerView?.Show();
#endif
        }

        public bool IsBannerReady(string adUnitId)
        {
#if ADMOB_SDK_ENABLE
            if (FGInternalData.IsRemoveAds) return false;
            return _isInitialized && _isBannerLoaded && _bannerView != null;
#else
            return false;
#endif
        }

        public void HideBanner(string adUnitId)
        {
#if ADMOB_SDK_ENABLE
            if (!_isInitialized) return;

            // Xem chu thich o ban MAX — an vo dieu kien.
            if (_isBannerShowing)
            {
                _isBannerShowing = false;
                FGPublicEvent.Banner.OnBannerHiddenEvent?.Invoke(null);
            }

            _bannerView?.Hide();
#endif
        }

        // ─── MRec ──────────────────────────────────────────────────────────

        public void LoadMRec(string adUnitId)
        {
#if ADMOB_SDK_ENABLE
            if (FGInternalData.IsRemoveAds) return;
            if (!_isInitialized || string.IsNullOrEmpty(adUnitId)) return;
            if (IsMRecReady(adUnitId)) return;

            FGLogHelper.Log($"[AdMob] Loading MRec | unit:{adUnitId}...");
            FGPublicEvent.MRec.OnMRecRequestEvent?.Invoke(adUnitId);
            _mrecLoadStart = DateTime.UtcNow;
            _mrecUnitId = adUnitId;

            _mrecView?.Destroy();
            _mrecView = new BannerView(adUnitId, AdSize.MediumRectangle,
                ToAdPosition(_options.MRecPosition, AdPosition.Center));
            _mrecView.OnBannerAdLoaded += OnMRecAdLoaded;
            _mrecView.OnBannerAdLoadFailed += OnMRecAdLoadFailed;
            _mrecView.OnAdClicked += OnMRecAdClicked;
            _mrecView.OnAdPaid += OnMRecAdRevenuePaid;
            _mrecView.LoadAd(new AdRequest());

            // BannerView mặc định tự hiển thị khi load → ẩn ngay để KHÔNG tự show / đếm impression
            // trước khi game gọi ShowMRec.
            _mrecView.Hide();
#endif
        }

#if ADMOB_SDK_ENABLE
        private void OnMRecAdLoaded()
        {
            var loadSecs = (DateTime.UtcNow - _mrecLoadStart).TotalSeconds;
            FGMainThreadDispatcher.EnqueueCallback(() =>
            {
                _mrecRetryCount = 0;
                _mrecLastLoadReason = null;
                _mrecAdLoaded = true;
                FGLogHelper.Log("[Ads Admob][MRec] Loaded");
                LogAdRequest(_mrecUnitId, FGConstValue.Mrec, _lastMRecPlacement, true, "success", loadSecs);
                FGPublicEvent.MRec.OnMRecLoadedEvent?.Invoke(
                    ToFGAdsInfo(_mrecUnitId, FGConstValue.Mrec, _lastMRecPlacement, 0));
            });
        }

        private void OnMRecAdLoadFailed(LoadAdError error)
        {
            var loadSecs = (DateTime.UtcNow - _mrecLoadStart).TotalSeconds;
            _mrecLastLoadReason = MapAdMobErrorToReason(error?.GetCode() ?? -1);
            var unitId = _mrecUnitId;

            FGMainThreadDispatcher.EnqueueCallback(() =>
            {
                FGLogHelper.Error($"[Ads Admob][MRec] Load Failed | code:{error?.GetCode()} | msg:{error?.GetMessage()}");
                LogAdRequest(unitId, FGConstValue.Mrec, _lastMRecPlacement, false, _mrecLastLoadReason, loadSecs);
                FGPublicEvent.MRec.OnMRecFailedToLoadEvent?.Invoke(null);
                _mrecAdLoaded = false;
                RetryView(ref _mrecRetryCount, () => LoadMRec(unitId), "MRec");
            });
        }

        private void OnMRecAdClicked()
        {
            FGMainThreadDispatcher.EnqueueCallback(() =>
            {
                FGLogHelper.Log("[Ads Admob][MRec] Clicked");
                FGPublicEvent.MRec.OnMRecClickedEvent?.Invoke(
                    ToFGAdsInfo(_mrecUnitId, FGConstValue.Mrec, _lastMRecPlacement, 0));
            });
        }

        private void OnMRecAdRevenuePaid(AdValue adValue)
        {
            FGMainThreadDispatcher.EnqueueCallback(() =>
            {
                FGPublicEvent.MRec.OnMRecRevenuePaidEvent?.Invoke(
                    ToFGAdsInfo(_mrecUnitId, FGConstValue.Mrec, _lastMRecPlacement, adValue.Value / 1000000f));
                LogRevenue(_mrecUnitId, FGConstValue.Mrec, adValue, _mrecParams, _lastMRecPlacement,
                    null, FGConstValue.Mrec);
            });
        }

        /// <summary>Guard + set tracking params chung cho mọi nhánh Show. Trả false nếu chưa sẵn sàng.</summary>
        private bool PrepareShowMRec(string adUnitId, string placement, string playMode, double currentLevel,
            Dictionary<string, object> parameters)
        {
            if (FGInternalData.IsRemoveAds) return false;

            _lastPlayMode = playMode;
            _lastLevel = currentLevel;

            if (!_isInitialized) return false;
            if (!IsMRecReady(adUnitId))
            {
                LoadMRec(adUnitId);
                return false;
            }

            _lastMRecPlacement = placement;
            _mrecParams = parameters ?? new Dictionary<string, object>();
            _mrecParams["play_mode"] = playMode;
            _mrecParams["level"] = currentLevel;

            FGPublicEvent.MRec.OnMRecShownEvent?.Invoke(null);
            return true;
        }
#endif

        public void ShowMRec(string adUnitId, string placement, string playMode, double currentLevel,
            Dictionary<string, object> parameters = null)
        {
#if ADMOB_SDK_ENABLE
            if (!PrepareShowMRec(adUnitId, placement, playMode, currentLevel, parameters)) return;
            _mrecView?.Show();
#endif
        }

        public void ShowMRecAt(string adUnitId, string placement, string playMode, double currentLevel,
            Vector2 screenPos, Dictionary<string, object> parameters = null)
        {
#if ADMOB_SDK_ENABLE
            if (!PrepareShowMRec(adUnitId, placement, playMode, currentLevel, parameters)) return;

            var pos = FGUtils.ScreenToMRecPosAdmob(screenPos);
            _mrecView.SetPosition((int)pos.x, (int)pos.y);
            _mrecView.Show();
#endif
        }

        public void ShowMRecPreset(string adUnitId, string placement, string playMode, double currentLevel,
            int adPosition, Dictionary<string, object> parameters = null)
        {
#if ADMOB_SDK_ENABLE
            if (!PrepareShowMRec(adUnitId, placement, playMode, currentLevel, parameters)) return;

            _mrecView.SetPosition((AdPosition)adPosition);
            _mrecView.Show();
#endif
        }

        public void UpdateMRecPosition(Vector2 screenPos)
        {
#if ADMOB_SDK_ENABLE
            if (_mrecView == null || !_mrecAdLoaded) return;
            var pos = FGUtils.ScreenToMRecPosAdmob(screenPos);
            _mrecView.SetPosition((int)pos.x, (int)pos.y);
#endif
        }

        public void UpdateMRecPosition(int adPosition)
        {
#if ADMOB_SDK_ENABLE
            if (_mrecView == null || !_mrecAdLoaded) return;
            _mrecView.SetPosition((AdPosition)adPosition);
#endif
        }

        public void DestroyMRec()
        {
#if ADMOB_SDK_ENABLE
            if (_mrecView == null) return;
            FGLogHelper.Log("[AdMob] Destroying MRec Ad...");
            _mrecView.Destroy();
            _mrecView = null;
            _mrecAdLoaded = false;
#endif
        }

        public void HideMRec()
        {
#if ADMOB_SDK_ENABLE
            if (!_isInitialized) return;
            FGLogHelper.Log("[AdMob] Hiding MRec Ad...");
            FGPublicEvent.MRec.OnMRecHiddenEvent?.Invoke(null);
            _mrecView?.Hide();
#endif
        }

        public bool IsMRecReady(string adUnitId)
        {
#if ADMOB_SDK_ENABLE
            if (FGInternalData.IsRemoveAds || !_isInitialized) return false;
            if (string.IsNullOrEmpty(adUnitId)) return false;

            // View đang gắn với id khác thì ad hiện có không phục vụ được id đang hỏi.
            return _mrecAdLoaded && string.Equals(_mrecUnitId, adUnitId, StringComparison.Ordinal);
#else
            return false;
#endif
        }

        private static FGAdsInfo ToFGAdsInfo(string adUnitId, string adFormat, string location, double revenue)
        {
            return new FGAdsInfo(adUnitId, adFormat, Network, null, location, null, revenue, null, 0, null);
        }
    }
}
