using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace FunGlobalSDK.IAP.Editor
{
    /// <summary>
    /// Kiểm tra trước khi build: cảnh báo nếu APPSFLYER_CONNECTOR_SANDBOX đang bật khi build AAB/APK release.
    /// </summary>
    public class FGIAPBuildPreprocessor : IPreprocessBuildWithReport
    {
        public int callbackOrder => 0;

        public void OnPreprocessBuild(BuildReport report)
        {
#if APPSFLYER_CONNECTOR_SANDBOX
            bool isAndroid = report.summary.platform == BuildTarget.Android;
            bool isAab = EditorUserBuildSettings.buildAppBundle;

            bool isIos = report.summary.platform == BuildTarget.iOS;

            // Android: cảnh báo khi build AAB (release lên Play Store)
            // iOS: cảnh báo khi build IPA (release lên App Store / TestFlight)
            bool shouldWarn = (isAndroid && isAab) || isIos;

            if (shouldWarn)
            {
                string buildType = isIos ? "iOS" : "AAB";
                string message =
                    $"[FG IAP] ⚠️ CẢNH BÁO BUILD {buildType}: Symbol 'APPSFLYER_CONNECTOR_SANDBOX' đang được bật!\n" +
                    "AppsFlyer Connector đang chạy ở chế độ SANDBOX — các giao dịch IAP sẽ KHÔNG được ghi nhận trên dashboard production.\n" +
                    "Hãy tắt symbol này trước khi build bản release chính thức.\n" +
                    "Vào: FGSDK → bỏ tick 'APPSFLYER_CONNECTOR_SANDBOX'";

                Debug.LogWarning(message);

                // Hiện dialog xác nhận — cho phép dev chủ động hủy build nếu muốn
                bool continueAnyway = EditorUtility.DisplayDialog(
                    $"⚠️ Cảnh báo Build {buildType} — SANDBOX đang bật",
                    "Symbol 'APPSFLYER_CONNECTOR_SANDBOX' đang được bật!\n\n" +
                    "AppsFlyer Connector đang ở chế độ SANDBOX.\n" +
                    "Các giao dịch IAP sẽ KHÔNG được ghi nhận trên dashboard production.\n\n" +
                    "Bạn có muốn tiếp tục build không?\n"+
                    "Hãy tắt symbol này trước khi build bản release chính thức.\n" +
                     "Vào: FGSDK → bỏ tick 'APPSFLYER_CONNECTOR_SANDBOX'",
                    "Tiếp tục build",
                    "Hủy build"
                );

                if (!continueAnyway)
                {
                    throw new BuildFailedException(
                        "[FG IAP] Build bị hủy bởi APPSFLYER_CONNECTOR_SANDBOX đang bật.");
                }
            }
#endif
        }
    }
}

