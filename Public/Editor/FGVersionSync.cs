using System.IO;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEngine;

namespace FunGlobalSDK.Public.Editor
{
    internal class FGVersionSync : AssetPostprocessor
    {
        private const string PackageJsonPath = "Packages/com.funtap.global.sdk/package.json";
        private const string FGEventPath    = "Packages/com.funtap.global.sdk/Public/Common/FGEvent.cs";

        // Sync khi save/import package.json.
        static void OnPostprocessAllAssets(
            string[] importedAssets, string[] deletedAssets,
            string[] movedAssets,    string[] movedFromAssetPaths)
        {
            foreach (var path in importedAssets)
            {
                if (!path.Replace('\\', '/').EndsWith("com.funtap.global.sdk/package.json")) continue;
                SyncVersion();
                break;
            }
        }

        // Sync mỗi lần editor load / domain reload (bắt cả trường hợp đổi version
        // qua git pull / sửa ngoài Unity mà không trigger import). Idempotent: chỉ
        // ghi khi const khác package.json nên bình thường là no-op.
        [InitializeOnLoadMethod]
        private static void OnEditorLoad() => SyncVersion();

        private static void SyncVersion()
        {
            if (!File.Exists(PackageJsonPath)) return;

            var match = Regex.Match(File.ReadAllText(PackageJsonPath), "\"version\"\\s*:\\s*\"([^\"]+)\"");
            if (!match.Success) return;
            string version = match.Groups[1].Value;

            if (!File.Exists(FGEventPath)) return;
            string source  = File.ReadAllText(FGEventPath);
            string updated = Regex.Replace(
                source,
                @"public const string SdkVersion\s*=\s*""[^""]*"";",
                $"public const string SdkVersion = \"{version}\";");

            if (updated == source) return;

            File.WriteAllText(FGEventPath, updated);
            AssetDatabase.ImportAsset(FGEventPath);
            Debug.Log($"[FGVersionSync] SdkVersion synced → {version}");
        }
    }
}
