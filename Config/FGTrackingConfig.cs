using System;

namespace FunGlobalSDK.Config
{
    // FGAppsflyerConfig / FGFacebookConfig / FGPrivacyConfig đã chuyển sang FGMainConfig.cs cùng
    // với schema mới — field đổi sang camelCase cho khớp phần còn lại của config.

    [Serializable]
    public class FGGoogleSignInConfig
    {
        public string web_client_id;
    }

    [Serializable]
    public class FGRemoteConfigSetting
    {
        public long minimum_fetch_interval_milliseconds;
    }
}
