using System;

namespace FunGlobalSDK.Config
{
    /// <summary>
    /// Schema của <c>Assets/Resources/fg_main_config.json</c>.
    ///
    /// <para>Tách khỏi <c>fg_ads_config.json</c> theo MODULE, không theo id-vs-hành vi. Hai file
    /// không chia sẻ khoá nào nên không có chuyện lệch danh sách — khác với kiểu tách "id một file,
    /// hành vi một file" cùng khoá <c>pos</c>, kiểu đó bắt buộc phải viết validator đối chiếu và vẫn
    /// lệch.</para>
    ///
    /// <para>Không còn khối <c>android</c>/<c>ios</c> song sinh: chỉ những field thật sự khác nhau
    /// giữa 2 nền tảng mới tách (<see cref="FGAppConfig.packageName"/>), còn lại khai một lần.</para>
    /// </summary>
    [Serializable]
    public class FGMainConfig
    {
        /// <summary>
        /// Phải là <see cref="FGConfigValidator.ExpectedVersion"/>. Thiếu field này nghĩa là file
        /// theo schema cũ — loader từ chối và nói rõ, thay vì để <c>JsonUtility</c> trả về một object
        /// toàn giá trị mặc định rồi hỏng ở đâu đó xa hơn.
        /// </summary>
        public int configVersion;

        // enabledPackages BỎ ở 4.0.0.
        //
        // Nó là danh sách package cần cài, để trên server nhưng điều khiển NỘI DUNG PROJECT trên
        // máy — sửa một dòng trên web tool là mỗi máy dev tự mở hộp thoại cài package, không ai
        // đối chiếu được với git. Cài package giờ làm tường minh qua Packages/manifest.json hoặc
        // tab General của cửa sổ FGSDK.
        //
        // Server cũ còn gửi key này thì JsonUtility bỏ qua im lặng — không cần đợi web tool sửa
        // theo, và cũng không có gì phải migrate.

        public string[] testDevices;

        public FGAppConfig app = new FGAppConfig();
        public FGPrivacyConfig privacy = new FGPrivacyConfig();
        public FGFacebookConfig facebook = new FGFacebookConfig();
        public FGAppsflyerConfig appsflyer = new FGAppsflyerConfig();
    }

    [Serializable]
    public class FGAppConfig
    {
        public string baseApiDomain;
        public string appKey;
        public string gameCode;
        public FGPlatformString packageName = new FGPlatformString();
    }

    [Serializable]
    public class FGPrivacyConfig
    {
        public string privacyPolicyUrl;
        public string termsOfServiceUrl;
        public string trackingUsageDescription;
    }

    /// <summary>
    /// Không có cờ <c>enabled</c>: define symbol đã quyết định module có được biên dịch hay không.
    /// Thêm cờ nữa là hai nguồn sự thật cho cùng một câu hỏi. Symbol bật mà key rỗng = lỗi cấu hình,
    /// validator báo, không phải "tính năng tắt".
    /// </summary>
    [Serializable]
    public class FGFacebookConfig
    {
        public string appId;
        public string clientToken;
        public string appName;
    }

    [Serializable]
    public class FGAppsflyerConfig
    {
        public string devKey;
        public string iosAppId;
    }
}
