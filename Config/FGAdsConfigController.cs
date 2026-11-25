using System.IO;
using UnityEngine;
#if UNITY_EDITOR
using UnityEditor;
#endif

namespace FunGlobalSDK.Config
{
    /// <summary>
    /// Nạp <c>Assets/Resources/fg_ads_config.json</c> và trả về bản đã index hoá.
    ///
    /// <para>Tách khỏi <see cref="FGConfigController"/> để module ads sau này tách package vẫn tự đọc
    /// được config của nó, không phải kéo theo core.</para>
    ///
    /// <para>Kết quả validate được giữ lại (<see cref="Validation"/>) chứ không chỉ log rồi vứt:
    /// editor tab và runtime đều cần đọc lại nó, và log Unity thì trôi mất sau vài giây chơi.</para>
    /// </summary>
    public static class FGAdsConfigController
    {
        public const string FileName = "fg_ads_config";
        private const string FolderPath = "Assets/Resources/";
        private static string Path => $"{FolderPath}{FileName}.json";

        private static FGAdsRuntimeConfig _cached;
        private static bool _loaded;

        /// <summary>Kết quả validate của lần load gần nhất. null nếu chưa load lần nào.</summary>
        public static FGConfigValidationResult Validation { get; private set; }

        /// <summary>
        /// true khi config có lỗi chặn. Tầng ads phải KHÔNG init khi cờ này bật — chạy tiếp với
        /// config sai chỉ đẩy lỗi xuống chỗ khó tìm hơn (no-fill giả, id trống, layout không tồn tại).
        /// </summary>
        public static bool HasBlockingIssue => Validation?.HasBlocking ?? false;

        public static void InvalidateCache()
        {
            _cached = null;
            _loaded = false;
            Validation = null;
        }

        /// <summary>Config đã index hoá, hoặc null nếu file không tồn tại / không parse được.</summary>
        public static FGAdsRuntimeConfig Config
        {
            get
            {
                if (_loaded) return _cached;
                _loaded = true;

                var json = ReadJson();
                if (string.IsNullOrEmpty(json))
                {
                    Validation = null;
                    _cached = null;
                    return null;
                }

                FGAdsConfig raw = null;
                try
                {
                    raw = JsonUtility.FromJson<FGAdsConfig>(json);
                }
                catch (System.Exception e)
                {
                    // JsonUtility ném khi JSON sai cú pháp (dấu phẩy thừa là ca hay gặp nhất).
#if !DISABLE_SDK_DEBUGGER
                    Debug.LogError($"[FGSDK][Config] {FileName}.json không parse được: {e.Message}");
#endif
                }

                Validation = FGConfigValidator.ValidateAds(raw);
                LogValidation();

                _cached = raw == null ? null : new FGAdsRuntimeConfig(raw);
                return _cached;
            }
        }

        /// <summary>Bản thô, cho editor tool và migrate. Không index hoá.</summary>
        public static FGAdsConfig Raw => Config?.Raw;

        public static bool Exists()
        {
#if UNITY_EDITOR
            return File.Exists(Path);
#else
            return Resources.Load<TextAsset>(FileName) != null;
#endif
        }

        private static string ReadJson()
        {
#if UNITY_EDITOR
            return File.Exists(Path) ? File.ReadAllText(Path) : null;
#else
            var asset = Resources.Load<TextAsset>(FileName);
            return asset != null ? asset.text : null;
#endif
        }

        private static void LogValidation()
        {
#if !DISABLE_SDK_DEBUGGER
            if (Validation == null || Validation.Issues.Count == 0) return;

            var text = $"[FGSDK][Config] {FileName}.json:\n{Validation.Format()}";

            if (Validation.HasBlocking)
                Debug.LogError(text + "\n→ Ads sẽ KHÔNG init cho tới khi sửa xong các dòng [Blocking].");
            else
                Debug.LogWarning(text);
#endif
        }

#if UNITY_EDITOR
        public static void Save(FGAdsConfig config)
        {
            if (config == null) return;
            if (!Directory.Exists(FolderPath)) Directory.CreateDirectory(FolderPath);
            File.WriteAllText(Path, JsonUtility.ToJson(config, true));
            AssetDatabase.Refresh();
            InvalidateCache();
        }
#endif
    }
}
