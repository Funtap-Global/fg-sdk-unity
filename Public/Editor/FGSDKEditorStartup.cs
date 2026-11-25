using UnityEditor;

namespace FunGlobalSDK.Public.Editor
{
    /// <summary>
    /// Chạy mỗi lần Editor khởi động / domain reload. Chỉ còn một việc: cảnh báo xung đột
    /// UnityPackage một lần đầu, không cần mở cửa sổ FGSDK Manager.
    ///
    /// <para>4.0.0 bỏ bước tự cài package theo <c>enabledPackages</c> — xem
    /// <see cref="FGSDKFirstInstall"/> cho lý do. Vì thế chỗ này KHÔNG đọc config nữa: chạm vào
    /// <c>FGConfigController.MainConfig</c> lúc domain reload là ép parse file (và sinh file mặc
    /// định nếu chưa có) ở thời điểm chẳng ai cần tới nó.</para>
    /// </summary>
    [InitializeOnLoad]
    public static class FGSDKEditorStartup
    {
        static FGSDKEditorStartup()
        {
            EditorApplication.delayCall += Run;
        }

        private static void Run()
        {
            FGSDKFirstInstall.ShowConflictWarningIfNeeded();
        }
    }
}
