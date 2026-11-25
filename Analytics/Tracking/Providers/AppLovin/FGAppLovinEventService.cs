using System.Collections.Generic;
using System.Globalization;
using FunGlobalSDK.Analytics.Tracking.Models;
using FunGlobalSDK.Public.Common;
using FunGlobalSDK.Utils;

namespace FunGlobalSDK.Analytics.Tracking.Providers.AppLovin
{
    /// <summary>
    /// Soi các event tracking đã có rồi dịch sang bộ event dựng sẵn của AppLovin.
    ///
    /// <para><b>Không</b> phải <c>IFGTrackingService</c>: AppLovin chỉ nhận một danh sách event đóng
    /// nên nó không phải nơi đổ event tuỳ ý, và đăng ký làm provider thì nó lọt vào bộ đếm ready,
    /// consent và user properties — ba thứ nó không giữ (MAX tự lo consent qua UMP).</para>
    ///
    /// <para>Cắm ở <c>FGTrackingOrchestrator.LogEvent</c> nên nhìn thấy MỌI event, không phụ thuộc
    /// danh sách <c>Providers</c> của từng event. Đúng ý: <c>ad_revenue_sdk</c> chỉ gửi Firebase
    /// nhưng AppLovin vẫn phải thấy để suy ra <c>ad_view</c>.</para>
    /// </summary>
    internal static class FGAppLovinEventService
    {
        private const string EvRewardedOpportunity = "rewarded_ad_opportunity";
        private const string EvAdView = "ad_view";
        private const string EvAdClick = "ad_click";
        private const string EvLevelStart = "level_start";
        private const string EvLevelComplete = "level_complete";
        private const string EvVirtualResource = "virtual_resource_transaction";
        private const string EvTutorialComplete = "tutorial_complete";
        private const string EvUseProp = "use_prop";
        private const string EvGameShopEnter = "game_shop_enter";
        private const string EvAppOpen = "app_open";

        private const string PValue = "value";
        private const string PResourceType = "resource_type";

        private const string BoosterItemType = "booster";
        private const string TutorialSuccessName = "success";

        /// <summary>Bộ giá trị AppLovin chấp nhận cho <c>resource_type</c>. Ngoài bộ này bị bỏ param.</summary>
        private static readonly HashSet<string> ResourceTypes = new HashSet<string>
        {
            "COINS", "GEMS", "ENERGY", "HEARTS", "XP", "TOKENS", "KEYS", "MATERIALS", "TICKETS", "OTHER"
        };

        private static bool _started;

        internal static void Start()
        {
            if (_started) return;
            _started = true;

            FGPublicEvent.Interstitial.OnInterstitialClickedEvent += OnAdClicked;
            FGPublicEvent.Rewarded.OnRewardedClickedEvent += OnAdClicked;
            FGPublicEvent.Banner.OnBannerClickedEvent += OnAdClicked;
            FGPublicEvent.AppOpen.OnAppOpenClickedEvent += OnAdClicked;
            FGPublicEvent.MRec.OnMRecClickedEvent += OnAdClicked;

            FGEvent.Tracking.LogShopEnter = ShopEnter;

            // app_open phải đợi MAX init xong, không thì TrackEvent bị nuốt. Tracking ready sớm hơn
            // ads ready nên không thể bắn thẳng ở đây.
            FGEvent.InitEvent.ApplovinInitComplete += OnMaxReady;
            if (IsMaxReady()) OnMaxReady();
        }

        internal static void Stop()
        {
            if (!_started) return;
            _started = false;

            FGPublicEvent.Interstitial.OnInterstitialClickedEvent -= OnAdClicked;
            FGPublicEvent.Rewarded.OnRewardedClickedEvent -= OnAdClicked;
            FGPublicEvent.Banner.OnBannerClickedEvent -= OnAdClicked;
            FGPublicEvent.AppOpen.OnAppOpenClickedEvent -= OnAdClicked;
            FGPublicEvent.MRec.OnMRecClickedEvent -= OnAdClicked;
            FGEvent.InitEvent.ApplovinInitComplete -= OnMaxReady;
            FGEvent.Tracking.LogShopEnter = null;
        }

        private static bool _appOpenSent;

        private static void OnMaxReady()
        {
            if (_appOpenSent || !IsMaxReady()) return;
            _appOpenSent = true;
            FGEvent.InitEvent.ApplovinInitComplete -= OnMaxReady;
            Track(EvAppOpen, null);
        }

        private static bool IsMaxReady()
        {
#if APPLOVIN_MAX_ENABLE
            return MaxSdk.IsInitialized();
#else
            return false;
#endif
        }

        /// <summary>Dev tự gọi — không có event FGSDK nào suy ra được "user mở shop".</summary>
        private static void ShopEnter() => Track(EvGameShopEnter, null);

        internal static void Mirror(FGTrackingEvent e)
        {
            if (e == null || string.IsNullOrEmpty(e.EventName)) return;
            var p = e.Parameters;

            switch (e.EventName)
            {
                case "level_start":
                    Track(EvLevelStart, One(PValue, Str(p, "level")));
                    break;

                case "level_end":
                    if (Str(p, "success") == "true")
                        Track(EvLevelComplete, One(PValue, Str(p, "level")));
                    break;

                case "resource_source":
                    TrackResource(p, earn: true);
                    break;

                case "resource_sink":
                    TrackResource(p, earn: false);
                    if (Str(p, "item_type").ToLowerInvariant() == BoosterItemType)
                        Track(EvUseProp, null);
                    break;

                case "tut_action":
                    if (Str(p, "name").ToLowerInvariant() == TutorialSuccessName)
                        Track(EvTutorialComplete, null);
                    break;

                default:
                    if (e.EventName == FGConstValue.AdRevenue)
                    {
                        Track(EvAdView, null);
                        if (Str(p, FGConstValue.AdFormat) == FGConstValue.Reward)
                            Track(EvRewardedOpportunity, null);
                    }
                    else if (e.EventName == FGConstValue.AdClick)
                    {
                        Track(EvAdClick, null);
                    }
                    break;
            }
        }

        private static void TrackResource(Dictionary<string, object> p, bool earn)
        {
            var amount = Str(p, "amount");
            if (string.IsNullOrEmpty(amount)) return;

            // Cùng một event AppLovin cho cả nhận lẫn tiêu, phân biệt bằng DẤU: nhận +5, tiêu -5.
            if (!earn && !amount.StartsWith("-")) amount = "-" + amount;

            Track(EvVirtualResource, new Dictionary<string, string>
            {
                { PValue, amount },
                { PResourceType, ResourceType(Str(p, "name")) }
            });
        }

        /// <summary>
        /// Ngoài 10 giá trị AppLovin công bố thì param bị bỏ — mất luôn cả giao dịch. Rơi về
        /// <c>OTHER</c> giữ được sự kiện, chỉ mất phân loại.
        /// </summary>
        private static string ResourceType(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return "OTHER";
            var up = raw.ToUpperInvariant();
            return ResourceTypes.Contains(up) ? up : "OTHER";
        }

        private static void OnAdClicked(FGAdsInfo _) => Track(EvAdClick, null);

        private static Dictionary<string, string> One(string k, string v) =>
            string.IsNullOrEmpty(v) ? null : new Dictionary<string, string> { { k, v } };

        /// <summary>Ép về chuỗi bất biến culture — máy đặt locale VN thì <c>4.5</c> thành <c>4,5</c>.</summary>
        private static string Str(Dictionary<string, object> p, string key)
        {
            if (p == null || !p.TryGetValue(key, out var v) || v == null) return string.Empty;
            return v is System.IFormattable f
                ? f.ToString(null, CultureInfo.InvariantCulture)
                : v.ToString();
        }

        private static void Track(string name, Dictionary<string, string> data)
        {
#if APPLOVIN_MAX_ENABLE
            if (!MaxSdk.IsInitialized()) return;

            MaxSdk.TrackEvent(name, data);
            FGLogHelper.TrackingLog($"[AppLovin] TrackEvent {name}" +
                                    (data == null ? "" : " | " + string.Join(", ", Join(data))));
#endif
        }

#if APPLOVIN_MAX_ENABLE
        private static IEnumerable<string> Join(Dictionary<string, string> d)
        {
            foreach (var kv in d) yield return kv.Key + "=" + kv.Value;
        }
#endif
    }
}
