using System;
using System.Collections.Generic;
using FunGlobalSDK.Config;
using Newtonsoft.Json;
using UnityEngine;
using FunGlobalSDK.Utils;

namespace FunGlobalSDK.Public.Common
{
    public static class FGEvent
    {
        public static class Deeplink
        {
            public static Func<(string action, int value)?> OnRequestDeepLink;
            public static Action<string, int> OnDeferredDeepLinkReceived;
        }

        public static class Ads
        {
            public static Action RemoveAds;
            public static Action OnInitAds;

            // ─── Load ────────────────────────────────────────────────────────
            // Inter và appOpen nhận tham số GROUP: AdMob giữ kho riêng theo TỪNG ad unit id, SDK chỉ
            // tự nạp group đầu lúc init, và Show không tự kích hoạt load ⇒ không gọi Load trước thì
            // group 2 trở đi vĩnh viễn không có hàng. Rewarded / banner / mrec một unit nên không có
            // gì để chọn. MAX bỏ qua tham số group ở mọi format.

            public static Action<string> LoadInterstitial;
            public static Action<string> LoadAppOpen;
            public static Action LoadRewarded;
            public static Action LoadBanner;

            // ─── Show ────────────────────────────────────────────────────────
            // Inter và appOpen nhận CẢ HAI: (placement, playMode, level, group, params, callback).
            //   · placement — nhãn tracking, tự do, không định tuyến gì
            //   · group     — khoá chọn ad unit AdMob; "" = group đầu
            // Gộp hai thứ vào một tham số thì đổi nhãn báo cáo là đổi luôn ad unit — sửa một chuỗi ở
            // chỗ tracking mà ad nhảy sang unit khác, không có gì báo.
            // Rewarded/banner/mrec một unit nên chỉ có placement.

            public static Action<string, string, double, string, Dictionary<string, object>, Action> ShowInterstitial;

            /// <summary>Tham số cuối: <c>onFailed(reason)</c> — bắn khi KHÔNG cấp thưởng.</summary>
            public static Action<string, string, double, Action, Dictionary<string, object>, Action<string>>
                ShowRewarded;

            public static Func<bool> IsRewardedReady;
            public static Func<string, bool> IsInterstitialReady;
            public static Func<string, bool> IsAppOpenReady;

            public static Action<string, string, double, Dictionary<string, object>> ShowBanner;

            public static Action HideBanner;

            public static Action<string, string, double, string, Dictionary<string, object>> ShowAppOpen;

            public static Action ResetAOAction;

            // ─── MREC ────────────────────────────────────────────────────────
            public static Action<string, string, double, Dictionary<string, object>> ShowMRec;                 // vị trí mặc định (Centered)
            public static Action<string, string, double, Vector2, Dictionary<string, object>> ShowMRecAt;      // theo điểm screen
            public static Action<string, string, double, int, Dictionary<string, object>> ShowMRecPreset;      // theo AdViewPosition (int)
            public static Action<Vector2> UpdateMRecPosition;        // di chuyển theo điểm screen (follow)
            public static Action<int> UpdateMRecPositionPreset;      // di chuyển theo AdViewPosition (int)
            public static Action HideMRec;
            public static Action DestroyMRec;
            public static Action LoadMRec;
            public static Func<bool> IsMRecReady;

            // ─── Native advance ──────────────────────────────────────────────
            // Tách hẳn khỏi ShowInterstitial/ShowBanner: native full màn KHÔNG phải backfill của
            // inter — nó là format riêng mà game chủ động chọn. Gộp vào thì lời gọi
            // ShowInterstitial() không còn nói được nó sẽ vẽ ra cái gì.

            /// <summary>
            /// Native đã initialize xong và dùng được. False khi: không khai 'native' trong
            /// providers, chưa cài package (thiếu AAR), không phải build Android, hoặc config native
            /// bị native trả về không hợp lệ.
            /// </summary>
            public static Func<bool> IsNativeAdsAvailable;

            // Tham số đầu của mọi hàm native là GROUP — tên khai trong
            // admob.native.fullscreen[].group / inline[].group. Nó chọn vị trí + ad unit, y như
            // group của inter/appOpen. Khác inter ở một chỗ: native KHÔNG fallback về group đầu,
            // gõ sai tên là không có gì xảy ra.
            public static Action<string> LoadNativeAd;
            public static Func<string, bool> IsNativeAdReady;

            /// <summary>(group, playMode, level, placement, onClosed)</summary>
            public static Action<string, string, double, string, Action> ShowNativeInter;

            /// <summary>(group, playMode, level, placement)</summary>
            public static Action<string, string, double, string> ShowNativeInline;

            public static Action<string> HideNativeAd;

            /// <summary>(group, expanded) — chỉ banner collapsible.</summary>
            public static Action<string, bool> SetNativeExpanded;

            /// <summary>(group) → đang mở hay không. Theo event của native, không phải bản sao đoán.</summary>
            public static Func<string, bool> IsNativeExpanded;
        }

        public static class RemoteConfig
        {
            public static Action OnRemoteConfigFetched;
            public static Func<string, object, object> OnGetRemoteConfig;
            public static Func<string, int, int> OnGetRemoteConfigInt;
            public static Func<string, bool, bool> OnGetRemoteConfigBool;
            public static Func<string, string, string> OnGetRemoteConfigString;
            public static Func<bool> IsRemoteConfigReady;
            public static int Get(string key, int defaultValue = 0)
            {
                if (OnGetRemoteConfigInt != null)
                {
                    try
                    {
                        return OnGetRemoteConfigInt.Invoke(key, defaultValue);
                    }
                    catch (Exception e)
                    {
                        FGLogHelper.Warning($"[RemoteConfig] Lỗi khi lấy giá trị int cho key: {key}. Error: {e.Message}");
                        return defaultValue;
                    }
                }
                return defaultValue;
            }

            public static bool Get(string key, bool defaultValue = false)
            {
                if (OnGetRemoteConfigBool != null)
                {
                    try
                    {
                        return OnGetRemoteConfigBool.Invoke(key, defaultValue);
                    }
                    catch (Exception e)
                    {
                        FGLogHelper.Warning($"[RemoteConfig] Lỗi khi lấy giá trị int cho key: {key}. Error: {e.Message}");
                        return defaultValue;
                    }
                }
                return defaultValue;
            }
            public static string Get(string key, string defaultValue = null)
            {
                if (OnGetRemoteConfigString != null)
                {
                    try
                    {
                        return OnGetRemoteConfigString.Invoke(key, defaultValue);
                    }
                    catch (Exception e)
                    {
                        FGLogHelper.Warning($"[RemoteConfig] Lỗi khi lấy giá trị int cho key: {key}. Error: {e.Message}");
                        return defaultValue;
                    }
                }
                return defaultValue;
            }
            public static T Get<T>(string key, T defaultValue)
            {
                object value = OnGetRemoteConfig?.Invoke(key, defaultValue);

                if (value == null)
                    return default;
                if (value is T typedValue)
                    return typedValue;

                if (value is string json)
                {
                    try
                    {
                        return JsonConvert.DeserializeObject<T>(json);
                    }
                    catch (Exception e)
                    {
                        FGLogHelper.Warning($"[RemoteConfig] Không thể deserialize JSON sang {typeof(T).Name}. Key: {key}, Error: {e.Message}");
                        return defaultValue;
                    }
                }

                try
                {
                    string jsonStr = JsonConvert.SerializeObject(value);
                    return JsonConvert.DeserializeObject<T>(jsonStr);
                }
                catch (Exception e)
                {
                    FGLogHelper.Warning($"[RemoteConfig] Không thể convert object sang {typeof(T).Name}. Key: {key}, Error: {e.Message}");
                    return defaultValue;
                }
            }


        }

        public static class InitEvent
        {
            public static System.Action OnSDKReady;

            public static bool FirebaseReady;
            public static Action FirebaseInitComplete;
            public static Action AppsFlyerInitComplete;
            public static Action FacebookInitComplete;
            public static Action ApplovinInitComplete;
            public static Action<bool> ConsentInitComplete;

            public static Action<bool> OnInterInitComplete;
            public static Action<bool> OnBannerInitComplete;
            public static Action<bool> OnRewardInitComplete;
            public static Action<bool> OnAppOpenInitComplete;
        }

        public static class Tracking
        {
            public static Action<bool, bool> OnInitTracking;

            /// <summary>
            /// Provider báo đã sẵn sàng. Tham số là DANH TÍNH provider, không phải chỉ một tiếng "xong".
            /// Đếm bằng số làm hai lỗi im lặng: provider fire 2 lần → đủ số sớm; provider không fire →
            /// treo mà không biết thiếu ai. Đánh dấu theo tên xử lý được cả hai.
            /// </summary>
            public static Action<ProviderType> OnProviderReady;

            public static Action OnAllProvidersReady;

            public static Action<string, Dictionary<string, object>> LogEventWithParams;

            public static Action<string, Dictionary<string, object>, ProviderType> LogEventWithProvider;

            public static Action<string, Dictionary<string, object>, List<ProviderType>> LogEventWithProviders;

            public static Action<string> LogEvent;

            public static Action<string, ProviderType> LogEventProvider;

            public static Action<string, List<ProviderType>> LogEventProviders;

            public static Action<Dictionary<string, object>> SetUserProperties;

            public static Action<bool> SetConsent;

            /// <summary>
            /// Event riêng của AppLovin, không có bản tương ứng bên Firebase/AppsFlyer nên không đi
            /// qua LogEvent. Gán bởi FGAppLovinEventService — assembly com.funtap.global.sdk không
            /// tham chiếu ngược được com.funtap.global.sdk.analytic.
            /// </summary>
            public static Action LogShopEnter;

        }

        public static class Network
        {
            public static Action OnNetworkRestored;
            public static Action OnNetworkLost;
        }

        public static class Consent
        {
            public static Action OnConsentSuccess;
            public static Action OnConsentFailed;
        }

        public static class IAP
        {
            public static Action<string, string, string, int, Action<bool, string>> BuyProduct;

            public static Func<string, string> GetProductTitle;
            public static Func<string, string> GetProductPrice;

            public static Action<Action<bool>> RestorePurchase;

            public static Func<string, bool> IsPurchased;
            public static Func<string, int> GetPurchaseCount;
        }


        public enum ProviderType
        {
            Firebase = 0,
            AppsFlyer = 1,
            Facebook = 2,
        }

        [System.Flags]
        public enum FGInitState
        {
            None = 0,
            Analystic = 1 << 0,
            Ads = 1 << 1,
            Consent = 1 << 2
        }
    }

    public static class FGConstValue
    {
        
        public static float ignoreFullScreenAdsTime = 4;
        public const string Firebase = "firebase";
        public const string Facebook = "facebook";
        public const string AppsFlyer = "appsflyer";
        public const string Applovin = "applovin";
        public const string RemoteConfig = "remote_config";
        public const string ProductId = "product_id";
        public const string applovin_max_sdk = "applovin_max_sdk";
        public const string admob_sdk = "admob_sdk";
        public const string Interstitial = "interstitial";
        public const string Reward = "reward";
        public const string Banner = "banner";
        public const string AppOpen = "app_open";
        public const string Mrec = "mrec";
        public const string NativeFullscreen = "native_fullscreen";
        public const string NativeInline = "native_inline";
        public const string AdImpression = "ad_impression";
        public const string AdRevenue = "ad_revenue_sdk";
        public const string AFAdRevenue = "af_ad_revenue";
        public const string AF_Revenue = "af_revenue";
        public const string AF_Currency = "af_currency";
        public const string AF_Quantity = "af_quantity";
        public const string AF_OrderID = "af_order_id";
        public const string AF_Purchase = "af_purchase";

        public const string SdkVersion = "4.1.4";

        /// <summary>
        /// Ad unit id thật sự được dùng cho lần request/display này. Bắt buộc có mặt trong mọi event
        /// ads — không có nó thì việc chia id theo vị trí không đối chiếu được với dashboard AdMob.
        /// </summary>
        public const string AdUnitId = "ad_unit_id";

        /// <summary>
        /// Tầng giá sàn của ad unit vừa phát sinh event — "high" | "medium" | "low" theo tên
        /// khai trong config, hoặc "all" với format không chia tầng. Có mặt ở MỌI event ads
        /// của MAX để báo cáo lọc được theo tầng mà không phải map ngược từ ad unit id.
        /// </summary>
        public const string Floor = "floor";

        public const string InitSDK = "init_sdk";
        public const string AdLoaded = "ad_loaded";
        public const string AdRequest = "ad_request";
        public const string AdDisplay = "ad_display";
        public const string AdCompleted = "ad_completed";
        public const string AdClick = "ad_click";

        /// <summary>Banner native collapsible: user tự bấm chevron thu/mở. Không đếm lượt do SDK gọi.</summary>
        public const string AdExpandChanged = "ad_expand_changed";
        public const string AdFormat = "ad_format";
        public const string AdLoadFailed = "ad_load_fail";
        
        public const string DeviceId = "device_id";
        public const string DeviceName = "device_name";
        
        public const string PackageName = "package_name";
        public const string Platform = "platform";
        public const string Provider = "provider";
        public const string EventParam = "event_param";
        public const string EventTag = "event_tag";
        public const string EventName = "event_name";

        public static readonly string UserDeviceId = SystemInfo.deviceUniqueIdentifier;
        
    }
}