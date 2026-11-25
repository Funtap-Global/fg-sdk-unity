using FunGlobalSDK.Config;
using UnityEditor;

namespace FunGlobalSDK.Public.Editor
{
    /// <summary>
    /// Theo dõi <c>fg_main_config.json</c> và <c>fg_ads_config.json</c>. File được import hoặc
    /// chuyển vào chỗ thì xoá cache tương ứng để lần đọc kế parse lại từ file.
    /// </summary>
    public class FGSDKConfigWatcher : AssetPostprocessor
    {
        private const string ConfigAssetPath = "Assets/Resources/fg_main_config.json";
        private const string AdsConfigAssetPath = "Assets/Resources/fg_ads_config.json";

        // ReSharper disable once Unity.IncorrectMethodSignature
        static void OnPostprocessAllAssets(
            string[] importedAssets,
            string[] deletedAssets,
            string[] movedAssets,
            string[] movedFromAssetPaths)
        {
            bool configChanged = false;
            bool adsConfigChanged = false;

            foreach (var p in importedAssets)
            {
                if (Match(p, ConfigAssetPath)) configChanged = true;
                if (Match(p, AdsConfigAssetPath)) adsConfigChanged = true;
            }

            foreach (var p in movedAssets)
            {
                if (Match(p, ConfigAssetPath)) configChanged = true;
                if (Match(p, AdsConfigAssetPath)) adsConfigChanged = true;
            }

            // Config ads sửa xong mà cache còn bản cũ thì tab Ads Config hiện dữ liệu cũ và
            // validate ra kết quả không khớp file — đúng loại nhầm lẫn tốn cả buổi.
            if (adsConfigChanged)
                FGAdsConfigController.InvalidateCache();

            // Discard stale cached config; next access will re-parse from file.
            //
            // Chỉ còn đúng việc này. 4.0.0 bỏ bước đọc file rồi tự cài package theo
            // enabledPackages (xem FGSDKFirstInstall) — nên không cần load TextAsset, không cần
            // parse, không cần delayCall ở đây nữa.
            if (configChanged)
                FGConfigController.InvalidateCache();
        }

        private static bool Match(string path, string target) =>
            string.Equals(path, target, System.StringComparison.OrdinalIgnoreCase);
    }
}
