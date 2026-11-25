using System.IO;
#if UNITY_EDITOR
using UnityEditor;
#endif
using UnityEngine;

namespace FunGlobalSDK.Config
{
    /// <summary>
    /// Nạp <c>Assets/Resources/fg_main_config.json</c>.
    ///
    /// <para>Editor đọc thẳng từ đĩa (thấy ngay khi người dùng sửa file), runtime đọc từ
    /// <c>Resources</c>. Cả hai đường đều qua <see cref="JsonUtility"/> nên phải tự validate:
    /// field thiếu = giá trị mặc định, không báo gì.</para>
    /// </summary>
    public static class FGConfigController
    {
        public const string FileName = "fg_main_config";
        private const string FolderPath = "Assets/Resources/";
        private static string Path => $"{FolderPath}{FileName}.json";

        private static FGMainConfig _cached;
        private static bool _loaded;

        /// <summary>Kết quả validate của lần load gần nhất. null nếu chưa load được file.</summary>
        public static FGConfigValidationResult Validation { get; private set; }

        public static bool HasBlockingIssue => Validation?.HasBlocking ?? false;

        /// <summary>Bỏ cache để lần truy cập sau đọc lại từ đĩa.</summary>
        public static void InvalidateCache()
        {
            _cached = null;
            _loaded = false;
            Validation = null;
        }

        /// <summary>Config đã nạp, hoặc null nếu file không tồn tại / không parse được.</summary>
        public static FGMainConfig MainConfig
        {
            get
            {
                if (_loaded) return _cached;
                _loaded = true;

                var json = ReadJson();
                if (string.IsNullOrEmpty(json)) return null;

                FGMainConfig parsed = null;
                try
                {
                    parsed = JsonUtility.FromJson<FGMainConfig>(json);
                }
                catch (System.Exception e)
                {
                    // JsonUtility ném khi JSON sai cú pháp — dấu phẩy thừa là ca hay gặp nhất.
#if !DISABLE_SDK_DEBUGGER
                    Debug.LogError($"[FGSDK][Config] {FileName}.json không parse được: {e.Message}");
#endif
                    return null;
                }

                Validation = FGConfigValidator.ValidateMain(parsed);
                LogValidation();

                _cached = parsed;
                return _cached;
            }
        }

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
            if (Validation.HasBlocking) Debug.LogError(text);
            else Debug.LogWarning(text);
#endif
        }

#if UNITY_EDITOR
        public static void Save(FGMainConfig config)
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
