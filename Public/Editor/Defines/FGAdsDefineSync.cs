using FunGlobalSDK.Config;
using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.Build;
using UnityEngine;

namespace FunGlobalSDK.Public.Define.Editor
{
    [InitializeOnLoad]
    public static class FGAdsDefineSync
    {
        private const string AdmobDefine = "ADMOB_SDK_ENABLE";
        private const string ConfigAssetPath = "Assets/Resources/fg_main_config.json";

        static FGAdsDefineSync()
        {
            EditorApplication.delayCall += SyncFromLoadedConfig;
        }

        private static void SyncFromLoadedConfig() => Sync();

        public static void Sync()
        {
            // Chua doc duoc fg_ads_config.json thi KHONG dong gi vao symbol. Truoc day ham nay xoa
            // symbol khi khong tim thay cau hinh, nghia la mot lan doc file that bai la ads AdMob
            // bien mat khoi build ma khong ai biet.
            if (FGAdsConfigController.Raw == null)
            {
                Debug.Log($"[FGSDK] Chua doc duoc fg_ads_config.json — giu nguyen {AdmobDefine}.");
                return;
            }

            if (!NeedsAdmobDefine())
            {
                ApplyDefine(AdmobDefine, false);
                return;
            }

            if (!IsAdmobPluginPresent())
            {
                Debug.LogWarning(
                    $"[FGSDK] fg_ads_config.json khai provider AdMob/Native nhung chua thay plugin " +
                    $"Google Mobile Ads — khong bat {AdmobDefine}. Mo FGSDK Manager de cai, hoac bo " +
                    "AdMob/Native khoi providers.");
                ApplyDefine(AdmobDefine, false);
                return;
            }

            ApplyDefine(AdmobDefine, true);
        }

        // Hoi HAI nguon, chi ket luan "chua cai" khi ca hai cung im: ket luan nham se lam
        // FGAdmobAdsProvider compile rong va ads AdMob chet khong mot dong log.
        private static bool IsAdmobPluginPresent()
        {
            if (FGSDKDependencyDetector.IsInstalled(FGSDKDependencyCatalog.ADMOB_ID)) return true;

            return IsTypeLoaded("GoogleMobileAds.Api.MobileAds")
                   || IsTypeLoaded("GoogleMobileAds.Api.AdValue");
        }

        private static bool IsTypeLoaded(string fullTypeName)
        {
            if (Type.GetType(fullTypeName, false) != null) return true;

            foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
            {
                try
                {
                    if (assembly.GetType(fullTypeName, false) != null) return true;
                }
                catch (Exception)
                {
                }
            }

            return false;
        }

        /// <summary>
        /// <c>ADMOB_SDK_ENABLE</c> cần bật hay không, quyết định bởi danh sách provider trong
        /// <c>fg_ads_config.json</c>.
        ///
        /// <para>Không có config ads thì trả false nhưng KHÔNG xoá symbol — xem
        /// <see cref="Sync"/>. Xoá symbol lúc chưa đọc được config là cách nhanh nhất để
        /// <c>FGAdmobAdsProvider</c> compile rỗng và ads AdMob chết im lặng.</para>
        /// </summary>
        private static bool NeedsAdmobDefine()
        {
            var ads = FGAdsConfigController.Raw;
            if (ads == null) return false;

            return UsesAdmob(ads.providers?.android) || UsesAdmob(ads.providers?.ios);
        }

        /// <summary>
        /// Provider nào cần <c>ADMOB_SDK_ENABLE</c>. <c>native</c> cũng cần: module native chạy trên
        /// play-services-ads, và luồng UMP consent của SDK đi qua chính plugin GoogleMobileAds.
        /// </summary>
        private static bool UsesAdmob(string[] providers)
        {
            if (providers == null) return false;

            foreach (var name in providers)
            {
                var p = FGAdsRuntimeConfig.ParseProvider(name);
                if (p == FGAdProvider.AdMob || p == FGAdProvider.Native) return true;
            }

            return false;
        }

        private static void ApplyDefine(string symbol, bool enable)
        {
            var buildTarget = NamedBuildTarget.FromBuildTargetGroup(
                EditorUserBuildSettings.selectedBuildTargetGroup);

            string raw = PlayerSettings.GetScriptingDefineSymbols(buildTarget);
            var defines = new HashSet<string>(
                raw.Split(';').Select(s => s.Trim()).Where(s => !string.IsNullOrEmpty(s)),
                StringComparer.Ordinal);

            bool changed = enable ? defines.Add(symbol) : defines.Remove(symbol);
            if (!changed) return;

            string result = string.Join(";",
                defines.Where(x => !string.IsNullOrWhiteSpace(x))
                       .Distinct(StringComparer.Ordinal)
                       .OrderBy(x => x, StringComparer.Ordinal));

            PlayerSettings.SetScriptingDefineSymbols(buildTarget, result);
            Debug.Log($"[FGSDK] {symbol} {(enable ? "added" : "removed")} — theo providers trong fg_ads_config.json.");
        }
    }

    public sealed class FGAdsDefineSyncWatcher : AssetPostprocessor
    {
        private const string ConfigAssetPath = "Assets/Resources/fg_ads_config.json";

        static void OnPostprocessAllAssets(
            string[] importedAssets,
            string[] deletedAssets,
            string[] movedAssets,
            string[] movedFromAssetPaths)
        {
            bool configChanged = importedAssets.Any(IsConfig) || movedAssets.Any(IsConfig);
            if (!configChanged) return;

            // Defer until after the import cycle completes
            EditorApplication.delayCall += () =>
            {
                FGAdsConfigController.InvalidateCache();
                FGAdsDefineSync.Sync();
            };
        }

        private static bool IsConfig(string path) =>
            string.Equals(path, ConfigAssetPath, StringComparison.OrdinalIgnoreCase);
    }
}
