using System.Linq;
using FunGlobalSDK.Public.Define.Editor;
using UnityEditor;
using UnityEngine;

namespace FunGlobalSDK.Public.Editor
{
    /// <summary>
    /// Cảnh báo MỘT LẦN duy nhất cho mỗi project, ngay lần đầu Editor nạp SDK: liệt kê mọi
    /// UnityPackage mà FGSDK quản, để người cài gỡ bản cũ trước khi FGSDK cài bản của nó.
    ///
    /// <para><b>4.0.0 bỏ phần tự cài package theo <c>enabledPackages</c>.</b> Trước đây class này
    /// còn đọc danh sách đó từ <c>fg_main_config.json</c> rồi hiện hộp thoại "Install Required
    /// Packages". Bỏ vì danh sách nằm trên server nhưng thứ nó điều khiển lại là **nội dung project
    /// trên máy** — sửa một dòng trên web tool là mỗi máy dev tự mở hộp thoại cài package, không ai
    /// đối chiếu được với git. Cài package giờ là việc làm tường minh qua
    /// <c>Packages/manifest.json</c> hoặc tab General của cửa sổ FGSDK.</para>
    ///
    /// <para>Cảnh báo xung đột thì GIỮ: nó không đọc config, chỉ đọc
    /// <see cref="FGSDKDependencyCatalog"/> vốn nằm trong package.</para>
    /// </summary>
    public static class FGSDKFirstInstall
    {
        private static string ProjectHash => $"{Application.dataPath.GetHashCode():x8}";

        private static string ConflictWarnedKey => $"FGSDK.ConflictWarned.{ProjectHash}";

        /// <summary>
        /// Hiện cảnh báo một lần. Gọi được ở mọi lần mở window — sau lần đầu là no-op.
        /// Không cần file config nào.
        /// </summary>
        public static void ShowConflictWarningIfNeeded()
        {
            if (EditorPrefs.GetBool(ConflictWarnedKey, false)) return;

            EditorPrefs.SetBool(ConflictWarnedKey, true);

            var managed = FGSDKDependencyCatalog.ThirdParties
                .Where(d => d.InstallSource == FGSDKInstallSource.UnityPackage)
                .ToList();

            if (managed.Count == 0) return;

            var lines = string.Join("\n", managed.Select(d =>
            {
                var folder = !string.IsNullOrWhiteSpace(d.RemoveFolder)
                    ? $"  ({d.RemoveFolder})"
                    : string.Empty;
                return $"  • {d.DisplayName ?? d.Id}{folder}";
            }));

            EditorUtility.DisplayDialog(
                "FGSDK — Before You Install",
                "FGSDK manages the following third-party packages.\n\n" +
                "If any of these already exist in your project, please REMOVE THEM MANUALLY " +
                "before letting FGSDK install the required versions:\n\n" +
                lines,
                "Understood");
        }

        /// <summary>Cho hiện lại cảnh báo xung đột ở project này.</summary>
        public static void Reset()
        {
            EditorPrefs.DeleteKey(ConflictWarnedKey);
        }
    }
}
