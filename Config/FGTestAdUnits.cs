using UnityEngine;

namespace FunGlobalSDK.Config
{
    /// <summary>
    /// Thay TOÀN BỘ ad unit id của AdMob bằng test id công khai của Google, khi symbol
    /// <c>FG_TEST_ADS</c> bật. Bật/tắt bằng nút "Dùng ad TEST" ở tab Ads của cửa sổ FGSDK.
    ///
    /// <para><b>App id KHÔNG bị đụng tới</b> (user chốt). Nó nằm ở <c>AndroidManifest</c> do plugin
    /// GoogleMobileAds sinh ra, và GMA đọc nó lúc khởi động app — đổi nó nghĩa là app khởi động
    /// bằng một publisher khác, tức test luôn cả những thứ không định test. Test unit id thì đủ:
    /// Google trả ad thật-nhưng-không-tính-tiền cho đúng những unit đó, bất kể app id nào.</para>
    ///
    /// <para><b>MAX KHÔNG bị đụng tới.</b> Test mode của MAX là chuyện riêng của MAX (test device
    /// trong dashboard + Mediation Debugger), không phải đổi ad unit. Đổi id MAX ở đây chỉ làm ad
    /// MAX chết hẳn chứ không thành ad test.</para>
    ///
    /// <para><b>Vì sao là define symbol, không phải field trong JSON:</b> tab Ads của editor
    /// <b>chỉ đọc</b> — luật của repo là config JSON có đúng một đường ghi (sửa file tay). Thêm một
    /// nút ghi ngược vào JSON là hai đường ghi, và bản trong file mới là bản chạy thật. Symbol thì
    /// nằm ở Player Settings, thấy được, và <b>không</b> đi vào file config nên không có chuyện một
    /// lần fetch config từ server vô tình bật test ads trên máy người chơi.</para>
    ///
    /// <para>⚠️ Symbol vẫn <b>đi vào bản build</b> nếu quên tắt. Không có cách nào chống hoàn toàn
    /// bằng code; đối trọng là log cảnh báo ở mỗi lần init và banner đỏ trong editor.</para>
    /// </summary>
    public static class FGTestAdUnits
    {
        // Nguồn: developers.google.com/admob/android/test-ads và .../ios/test-ads.
        // Cố tình VIẾT THẲNG, không lấy từ hằng của GMA plugin: SDK này biên dịch được cả khi
        // ADMOB_SDK_ENABLE tắt, mà lớp config thì không được phụ thuộc vào một plugin tuỳ chọn.
        private const string AndroidBanner = "ca-app-pub-3940256099942544/6300978111";
        private const string AndroidInterstitial = "ca-app-pub-3940256099942544/1033173712";
        private const string AndroidRewarded = "ca-app-pub-3940256099942544/5224354917";
        private const string AndroidAppOpen = "ca-app-pub-3940256099942544/9257395921";
        private const string AndroidNative = "ca-app-pub-3940256099942544/2247696110";

        private const string IosBanner = "ca-app-pub-3940256099942544/2934735716";
        private const string IosInterstitial = "ca-app-pub-3940256099942544/4411468910";
        private const string IosRewarded = "ca-app-pub-3940256099942544/1712485313";
        private const string IosAppOpen = "ca-app-pub-3940256099942544/5575463023";
        private const string IosNative = "ca-app-pub-3940256099942544/3986624511";

        /// <summary>
        /// AdMob không có test unit riêng cho MREC — <b>banner unit phục vụ mọi kích thước banner</b>,
        /// kể cả <c>MEDIUM_RECTANGLE</c>. Khai riêng hằng này để chỗ dùng đọc ra là hiểu, thay vì
        /// thấy `mrec = AndroidBanner` rồi tưởng gõ nhầm.
        /// </summary>
        private const string AndroidMRec = AndroidBanner;
        private const string IosMRec = IosBanner;

        /// <summary>Có đang chạy bằng id test hay không. Đọc được ở runtime để log/hiện lên UI debug.</summary>
        public static bool Enabled =>
#if FG_TEST_ADS
            true;
#else
            false;
#endif

        /// <summary>
        /// Ghi đè id **tại chỗ** lên object config đã deserialize. Gọi ở constructor của
        /// <see cref="FGAdsRuntimeConfig"/>, TRƯỚC khi index — nhờ vậy mọi đường xuống hạ nguồn đều
        /// thấy id test mà không cần biết gì về cờ này:
        /// <see cref="FGAdsRuntimeConfig.Resolve"/> (đường của waterfall inter/reward/banner/appOpen),
        /// <c>NativeEntries</c> → <c>FGNativeAdsRouter</c> → JSON gửi xuống AAR (đường của native),
        /// và cả bảng hiển thị ở tab Ads.
        ///
        /// <para>Sửa tại chỗ chứ không nhân bản config: một bản sao nghĩa là hai object cùng mô tả
        /// một thứ, và chỗ nào lỡ giữ tham chiếu tới bản gốc sẽ chạy id thật trong khi mọi chỗ khác
        /// chạy id test — đúng loại lệch không ai tìm ra. Object này là bản đã parse trong bộ nhớ,
        /// KHÔNG phải file trên đĩa: <c>fg_ads_config.json</c> không bị ghi lại.</para>
        /// </summary>
        public static void Apply(FGAdsConfig raw)
        {
            var admob = raw?.admob;
            if (admob == null) return;

            SetUnit(admob.rewarded, AndroidRewarded, IosRewarded);
            SetUnit(admob.banner, AndroidBanner, IosBanner);
            SetUnit(admob.mrec, AndroidMRec, IosMRec);

            SetEntries(admob.interstitial, AndroidInterstitial, IosInterstitial);
            SetEntries(admob.appOpen, AndroidAppOpen, IosAppOpen);

            // Native chỉ có Android (module native không có bản iOS), nên chỉ một id.
            SetNative(admob.native?.fullscreen, AndroidNative);
            SetNative(admob.native?.inline, AndroidNative);

#if !DISABLE_SDK_DEBUGGER
            Debug.LogWarning(
                "[FGSDK] FG_TEST_ADS ĐANG BẬT — mọi ad unit của AdMob (kể cả native) đã bị thay bằng " +
                "test id của Google. App id giữ nguyên, MAX giữ nguyên. " +
                "TẮT symbol này trước khi build bản phát hành.");
#endif
        }

        // Entry `enabled = false` VẪN bị thay id: cờ đó do tầng ads đọc để quyết có dùng entry hay
        // không, còn ở đây mà bỏ qua thì lúc ai đó bật entry lên để test là nó chạy id THẬT.
        private static void SetUnit(FGSimpleUnit unit, string android, string ios)
        {
            if (unit == null) return;
            if (!string.IsNullOrWhiteSpace(unit.android)) unit.android = android;
            if (!string.IsNullOrWhiteSpace(unit.ios)) unit.ios = ios;
        }

        private static void SetEntries(FGPositionEntry[] entries, string android, string ios)
        {
            if (entries == null) return;
            foreach (var e in entries)
            {
                if (e == null) continue;
                // Chỉ thay chỗ ĐÃ có id. Điền id test vào một nền tảng đang cố tình để trống là tự
                // dựng ra một placement không tồn tại trong config thật — test xong vẫn không biết
                // bản thật có chạy hay không.
                if (!string.IsNullOrWhiteSpace(e.android)) e.android = android;
                if (!string.IsNullOrWhiteSpace(e.ios)) e.ios = ios;
            }
        }

        private static void SetNative(FGNativeEntry[] entries, string android)
        {
            if (entries == null) return;
            foreach (var e in entries)
            {
                if (e == null) continue;
                if (!string.IsNullOrWhiteSpace(e.id)) e.id = android;
            }
        }
    }
}
