namespace FunGlobalSDK.Public.Auth
{
    // ─────────────────────────────────────────────────────────────────────────
    // FGBaseAuthServiceManager — Base class giữ AccessToken và tự sync
    //
    // Dựa trên GLBSDKBaseServiceManager (global-sdk):
    //   • ServiceManager  — instance FGAuthServiceManager riêng của mỗi manager con
    //   • AccessToken     — property với setter đặc biệt:
    //                       set AccessToken → BearerToken trong ServiceManager tự cập nhật
    //   • Constructor     — khởi tạo ServiceManager, đọc BaseUrl + AppKey từ GLBSDKConfigObject
    //
    // Cơ chế 2 tầng:
    //   _AccessToken (string, tầng 1)
    //       ↓ setter AccessToken
    //   ServiceManager.BearerToken (string, tầng 2)
    //       ↓ DefaultHeaderParams()
    //   HTTP Header: "Authorization: Bearer {token}"
    // ─────────────────────────────────────────────────────────────────────────
    public class FGBaseAuthServiceManager
    {
        public FGAuthServiceManager ServiceManager;

        private string _AccessToken;
        public string AccessToken
        {
            get => _AccessToken;
            set
            {
                _AccessToken = value;
                ServiceManager.BearerToken = _AccessToken; // ← auto-sync tầng 1 → tầng 2
            }
        }

        public FGBaseAuthServiceManager()
        {
            // FGAuthServiceManager tự đọc BaseUrl và AppKey từ GLBSDKConfigObject
            ServiceManager = new FGAuthServiceManager();
            AccessToken    = "";
        }
    }
}

