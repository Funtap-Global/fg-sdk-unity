using System;
using System.Collections.Generic;
using FunGlobalSDK.Ads.Core;
using FunGlobalSDK.Ads.Native;
using FunGlobalSDK.Public.Common;
using FunGlobalSDK.Public.Core;
using FunGlobalSDK.Utils;
using UnityEngine;

namespace FunGlobalSDK.Ads.Main
{
    public class FGAds
    {
        public static FGAds Instance => FGSingleton<FGAds>.sharedInstance;
        private FGAdsOrchestrator _orchestrator;

        public void Initialize(FGAdsOrchestrator orchestrator)
        {
            _orchestrator = orchestrator;
            AddEvent();
        }

        public void DestroyEvent()
        {
            RemoveEvent();
        }

        private void AddEvent()
        {
            FGEvent.Ads.RemoveAds += RemoveAds;
            FGEvent.Ads.LoadInterstitial += LoadInterstitial;
            FGEvent.Ads.LoadRewarded += LoadRewarded;
            FGEvent.Ads.LoadAppOpen += LoadAppOpen;
            FGEvent.Ads.LoadBanner += LoadBanner;
            FGEvent.Ads.ShowInterstitial += ShowInterstitial;
            FGEvent.Ads.ShowRewarded += ShowRewarded;
            FGEvent.Ads.IsRewardedReady += IsRewardedReady;
            FGEvent.Ads.IsInterstitialReady += IsInterstitialReady;
            FGEvent.Ads.IsAppOpenReady += IsAppOpenReady;
            FGEvent.Ads.ShowBanner += ShowBanner;
            FGEvent.Ads.HideBanner += HideBanner;
            FGEvent.Ads.ShowAppOpen += ShowAppOpen;

            FGEvent.Ads.LoadMRec += LoadMRec;
            FGEvent.Ads.ShowMRec += ShowMRec;
            FGEvent.Ads.ShowMRecAt += ShowMRecAt;
            FGEvent.Ads.ShowMRecPreset += ShowMRecPreset;
            FGEvent.Ads.UpdateMRecPosition += UpdateMRecPosition;
            FGEvent.Ads.UpdateMRecPositionPreset += UpdateMRecPositionPreset;
            FGEvent.Ads.HideMRec += HideMRec;
            FGEvent.Ads.DestroyMRec += DestroyMRec;
            FGEvent.Ads.IsMRecReady += IsMRecReady;

            FGEvent.Ads.IsNativeAdsAvailable += IsNativeAdsAvailable;
            FGEvent.Ads.LoadNativeAd += LoadNativeAd;
            FGEvent.Ads.IsNativeAdReady += IsNativeAdReady;
            FGEvent.Ads.ShowNativeInter += ShowNativeInter;
            FGEvent.Ads.ShowNativeInline += ShowNativeInline;
            FGEvent.Ads.HideNativeAd += HideNativeAd;
            FGEvent.Ads.SetNativeExpanded += SetNativeExpanded;
            FGEvent.Ads.IsNativeExpanded += IsNativeExpanded;
        }

        private void RemoveEvent()
        {
            FGEvent.Ads.RemoveAds -= RemoveAds;
            FGEvent.Ads.LoadInterstitial -= LoadInterstitial;
            FGEvent.Ads.LoadRewarded -= LoadRewarded;
            FGEvent.Ads.LoadAppOpen -= LoadAppOpen;
            FGEvent.Ads.LoadBanner -= LoadBanner;
            FGEvent.Ads.ShowInterstitial -= ShowInterstitial;
            FGEvent.Ads.ShowRewarded -= ShowRewarded;
            FGEvent.Ads.IsRewardedReady -= IsRewardedReady;
            FGEvent.Ads.IsInterstitialReady -= IsInterstitialReady;
            FGEvent.Ads.IsAppOpenReady -= IsAppOpenReady;
            FGEvent.Ads.ShowBanner -= ShowBanner;
            FGEvent.Ads.HideBanner -= HideBanner;
            FGEvent.Ads.ShowAppOpen -= ShowAppOpen;

            FGEvent.Ads.LoadMRec -= LoadMRec;
            FGEvent.Ads.ShowMRec -= ShowMRec;
            FGEvent.Ads.ShowMRecAt -= ShowMRecAt;
            FGEvent.Ads.ShowMRecPreset -= ShowMRecPreset;
            FGEvent.Ads.UpdateMRecPosition -= UpdateMRecPosition;
            FGEvent.Ads.UpdateMRecPositionPreset -= UpdateMRecPositionPreset;
            FGEvent.Ads.HideMRec -= HideMRec;
            FGEvent.Ads.DestroyMRec -= DestroyMRec;
            FGEvent.Ads.IsMRecReady -= IsMRecReady;

            FGEvent.Ads.IsNativeAdsAvailable -= IsNativeAdsAvailable;
            FGEvent.Ads.LoadNativeAd -= LoadNativeAd;
            FGEvent.Ads.IsNativeAdReady -= IsNativeAdReady;
            FGEvent.Ads.ShowNativeInter -= ShowNativeInter;
            FGEvent.Ads.ShowNativeInline -= ShowNativeInline;
            FGEvent.Ads.HideNativeAd -= HideNativeAd;
            FGEvent.Ads.SetNativeExpanded -= SetNativeExpanded;
            FGEvent.Ads.IsNativeExpanded -= IsNativeExpanded;

            // Bỏ listener JNI: giữ proxy trỏ vào object đã chết thì mỗi callback sau đó là một
            // exception bị native swallow — log đầy mà không ai hiểu vì sao.
            FGNativeAdsRouter.Instance.Shutdown();
        }

        public void RemoveAds()
        {
            if (FGInternalData.IsRemoveAds) return;
            FGInternalData.IsRemoveAds = true;
            HideBanner();

            // Native đọc cùng cờ đó ở Load/Show, nhưng cờ chỉ chặn lần SAU. Quả native đang nằm
            // trên màn hình lúc người chơi bấm mua thì phải gỡ tay — không thì họ vừa trả tiền
            // xong vẫn nhìn thấy quảng cáo.
            FGNativeAdsRouter.Instance.HideAll();
        }

        public void ShowInterstitial(string placement, string playMode, double currentLevel, string group = "",
            Dictionary<string, object> parameters = null,
            Action OnInterstitialComplete = null)
        {
            _orchestrator?.ShowInterstitial(placement, playMode, currentLevel, group, parameters,
                OnInterstitialComplete);
        }

        public void ShowRewarded(string placement, string playMode, double currentLevel, Action onRewarded,
            Dictionary<string, object> parameters = null, Action<string> onFailed = null)
        {
            // Orchestrator null = FGAds chưa dựng xong. Không im lặng ở đây: game đang chờ đúng một
            // trong hai callback, nuốt mất là UI treo.
            if (_orchestrator == null)
            {
                onFailed?.Invoke("sdk_not_ready");
                return;
            }

            _orchestrator.ShowRewarded(placement, playMode, currentLevel, onRewarded, parameters, onFailed);
        }

        public bool IsRewardedReady()
        {
            return _orchestrator?.IsRewardedReady() ?? false;
        }

        public bool IsInterstitialReady(string group)
        {
            return _orchestrator?.IsInterstitialReady(group) ?? false;
        }

        public bool IsAppOpenReady(string group)
        {
            return _orchestrator?.IsAppOpenReady(group) ?? false;
        }

        // ─── Load ────────────────────────────────────────────────────────────

        public void LoadInterstitial(string group)
        {
            _orchestrator?.LoadInterstitial(group);
        }

        public void LoadAppOpen(string group)
        {
            _orchestrator?.LoadAppOpen(group);
        }

        public void LoadRewarded()
        {
            _orchestrator?.LoadReward();
        }

        public void LoadBanner()
        {
            _orchestrator?.LoadBanner();
        }

        public void ShowBanner(string placement, string playMode, double currentLevel,
            Dictionary<string, object> parameters = null)
        {
            _orchestrator?.ShowBanner(placement, playMode, currentLevel, parameters);
        }

        public void HideBanner()
        {
            _orchestrator?.HideBanner();
        }

        public void ShowAppOpen(string placement, string playMode, double currentLevel, string group = "",
            Dictionary<string, object> parameters = null)
        {
            _orchestrator?.ShowAppOpen(placement, playMode, currentLevel, group, parameters);
        }

        // ─── MREC ────────────────────────────────────────────────────────────
        public void LoadMRec()
        {
            _orchestrator?.LoadMRec();
        }

        public void ShowMRec(string placement, string playMode, double currentLevel,
            Dictionary<string, object> parameters = null)
        {
            _orchestrator?.ShowMRec(placement, playMode, currentLevel, parameters);
        }

        public void ShowMRecAt(string placement, string playMode, double currentLevel,
            Vector2 screenPos, Dictionary<string, object> parameters = null)
        {
            _orchestrator?.ShowMRecAt(placement, playMode, currentLevel, screenPos, parameters);
        }

        public void ShowMRecPreset(string placement, string playMode, double currentLevel,
            int adPosition, Dictionary<string, object> parameters = null)
        {
            _orchestrator?.ShowMRecPreset(placement, playMode, currentLevel, adPosition, parameters);
        }

        public void UpdateMRecPosition(Vector2 screenPos)
        {
            _orchestrator?.UpdateMRecPosition(screenPos);
        }

        public void UpdateMRecPositionPreset(int adPosition)
        {
            _orchestrator?.UpdateMRecPosition(adPosition);
        }

        public void HideMRec()
        {
            _orchestrator?.HideMRec();
        }

        public void DestroyMRec()
        {
            _orchestrator?.DestroyMRec();
        }

        public bool IsMRecReady()
        {
            return _orchestrator?.IsMRecReady() ?? false;
        }

        // ─── Native advance ──────────────────────────────────────────────────
        //
        // Không đi qua orchestrator: native không tham gia waterfall của inter/banner mà là format
        // riêng, nên nó có router riêng. Xem FGNativeAdsRouter.

        public bool IsNativeAdsAvailable() => FGNativeAdsRouter.Instance.IsAvailable;

        public void LoadNativeAd(string group) => FGNativeAdsRouter.Instance.Load(group);

        public bool IsNativeAdReady(string group) => FGNativeAdsRouter.Instance.IsReady(group);

        public void ShowNativeInter(string group, string playMode, double level, string placement,
            Action onClosed) =>
            FGNativeAdsRouter.Instance.ShowFullscreen(group, playMode, level, placement, onClosed);

        // Banner và MREC dùng chung một đường: loại nào là do LAYOUT trong config quyết, không phải
        // do tên hàm game gọi. Hai hàm khác tên cùng gọi ShowInline() chỉ tạo ảo giác chọn được.
        public void ShowNativeInline(string group, string playMode, double level, string placement) =>
            FGNativeAdsRouter.Instance.ShowInline(group, playMode, level, placement);

        public void HideNativeAd(string group) => FGNativeAdsRouter.Instance.Hide(group);

        public void SetNativeExpanded(string group, bool expanded) =>
            FGNativeAdsRouter.Instance.SetExpanded(group, expanded);

        public bool IsNativeExpanded(string group) => FGNativeAdsRouter.Instance.IsExpanded(group);
    }
}