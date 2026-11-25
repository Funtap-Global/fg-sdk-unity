using System;
using System.Collections.Generic;
using FunGlobalSDK.Ads.Core;
using UnityEngine;

namespace FunGlobalSDK.Ads.Providers.Base
{
    /// <summary>
    /// Hợp đồng của một mạng quảng cáo.
    ///
    /// <para><b>Thay đổi ở 4.0.0:</b> mọi hàm Load/Show/IsReady nhận <c>adUnitId</c> thay vì tự đọc
    /// config. Provider không còn biết đến khái niệm "ad unit của format Interstitial" — nó chỉ biết
    /// cái id được đưa cho. Việc phân giải <c>(format, pos) → adUnitId</c> nằm ở
    /// <see cref="FGAdsOrchestrator"/>, một chỗ duy nhất.</para>
    ///
    /// <para>Lý do: AdMob có nhiều unit cho một format (chia theo vị trí để đọc revenue trên
    /// dashboard), MAX chỉ có một (waterfall chạy bên trong). Nếu provider tự đọc config thì mỗi
    /// provider phải tự hiểu một schema khác nhau, và logic "vị trí nào dùng id nào" bị nhân đôi.</para>
    /// </summary>
    internal interface IFGAdsProvider
    {
        event Action OnInitialized;
        event Action<string> OnInitializationFailed;

        /// <summary>
        /// Banner cua provider nay vua load xong. Provider KHONG duoc tu hien banner —
        /// slot banner la tai nguyen dung chung, chi FGAdsOrchestrator duoc quyet ai chiem.
        /// </summary>
        event Action OnBannerLoaded;

        void Initialize(FGAdsOrchestrator orchestrator);

        // ─── Interstitial ──────────────────────────────────────────────────
        void LoadInterstitial(string adUnitId);

        void ShowInterstitial(string adUnitId, string placement, string playMode, double currentLevel,
            Dictionary<string, object> parameters = null, Action onInterstitialClosed = null);

        bool IsInterstitialReady(string adUnitId);

        // ─── Rewarded ──────────────────────────────────────────────────────
        void LoadRewarded(string adUnitId);

        /// <summary>
        /// Đúng MỘT trong <paramref name="onRewarded"/> / <paramref name="onFailed"/> chạy, một lần.
        /// Reason: <c>sdk_not_ready</c> · <c>not_ready</c> · <c>user_closed</c> · <c>display_failed</c>.
        /// </summary>
        void ShowRewarded(string adUnitId, string placement, string playMode, double currentLevel,
            Action onRewarded, Dictionary<string, object> parameters = null, Action<string> onFailed = null);

        bool IsRewardedReady(string adUnitId);

        // ─── Banner ────────────────────────────────────────────────────────
        void LoadBanner(string adUnitId);

        void ShowBanner(string adUnitId, string placement, string playMode, double currentLevel,
            Dictionary<string, object> parameters = null);

        /// <summary>Co banner da load va san sang hien khong.</summary>
        bool IsBannerReady(string adUnitId);

        void HideBanner(string adUnitId);

        // ─── App Open ──────────────────────────────────────────────────────
        void LoadAppOpen(string adUnitId);

        void ShowAppOpen(string adUnitId, string placement, string playMode, double currentLevel,
            Dictionary<string, object> parameters = null);

        bool IsAppOpenReady(string adUnitId);

        // ─── MRec ──────────────────────────────────────────────────────────
        void LoadMRec(string adUnitId);

        void ShowMRec(string adUnitId, string placement, string playMode, double currentLevel,
            Dictionary<string, object> parameters = null);

        void ShowMRecAt(string adUnitId, string placement, string playMode, double currentLevel,
            Vector2 screenPos, Dictionary<string, object> parameters = null);

        void ShowMRecPreset(string adUnitId, string placement, string playMode, double currentLevel,
            int adPosition, Dictionary<string, object> parameters = null);

        void UpdateMRecPosition(Vector2 screenPos);
        void UpdateMRecPosition(int adPosition);
        void DestroyMRec();
        void HideMRec();
        bool IsMRecReady(string adUnitId);
    }
}
