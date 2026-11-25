using System;
using System.IO;
using System.Text;
using FunGlobalSDK.Config;
using UnityEditor;
using UnityEngine;
using UnityEngine.Networking;

namespace FunGlobalSDK.Public.Editor
{
    // ── JSON model (internal — only used in this file) ────────────────────────

    [Serializable]
    internal class FGBundleResponse
    {
        public string gameCode;
        public string appKey;
        public string appName;
        public string bundleId;

        /// <summary>
        /// Schema mà **APP** đang khai trên web tool: <c>3</c> = kiểu cũ (1 file, snake_case,
        /// android/ios song sinh) · <c>4</c> = kiểu mới (2 file, camelCase).
        ///
        /// <para>⚠️ KHÁC hẳn <c>configVersion</c> nằm TRONG từng file (luôn là
        /// <see cref="FGConfigValidator.ExpectedVersion"/>, tức version của schema JSON). Trùng tên
        /// là do lịch sử, hai số không liên quan gì nhau.</para>
        ///
        /// <para>Trước đây field này không được khai nên JsonUtility vứt nó đi im lặng, và app còn
        /// để v3 thì SDK chỉ báo được "configVersion = 0, cần 2 — server chưa trả schema mới" —
        /// đổ lỗi sai chỗ, vì server trả đúng cái nó được cấu hình. Đọc số này mới nói được nguyên
        /// nhân thật: chưa ai bật v4 cho app đó.</para>
        ///
        /// <para><c>0</c> = server đời cũ không trả field này.</para>
        /// </summary>
        public int configVersion;

        public FGBundleFiles files;
        public string[] missing;
    }

    [Serializable]
    internal class FGBundleFiles
    {
        public FGBundleMainConfig mainConfig;

        // Config ads tach thanh file rieng nen bundle phai mang them mot muc.
        // Server chua tra muc nay -> null, fetcher bo qua va giu nguyen file dang co
        // (KHONG ghi file rong de xoa mat config that).
        public FGBundleAdsConfig adsConfig;

        public FGBundleGoogleServices googleServices;
        public FGBundleKeystore keystore;
    }

    [Serializable]
    internal class FGBundleMainConfig
    {
        public string filename;
        public FGMainConfig json;
    }

    [Serializable]
    internal class FGBundleAdsConfig
    {
        public string filename;
        public FGAdsConfig json;
    }

    [Serializable]
    internal class FGBundleGoogleServices
    {
        public FGBundleGoogleServiceFile android;
        public FGBundleGoogleServiceFile ios;
    }

    [Serializable]
    internal class FGBundleGoogleServiceFile
    {
        public string filename;
        public string contentBase64;
    }

    [Serializable]
    internal class FGBundleKeystore
    {
        public string filename;
        public string contentBase64;
        public FGBundleKeystoreInfo info;
    }

    [Serializable]
    internal class FGBundleKeystoreInfo
    {
        public string alias;
        public string storePassword;
        public string keyPassword;
        public string passwordRaw;
    }

    // Persisted to Config/keystore_info.json — read by FGKeystoreAutoApply on startup
    [Serializable]
    internal class FGKeystoreState
    {
        public string keystorePath;
        public string alias;
        public string storePassword;
        public string keyPassword;
    }

    // ── Auto-apply keystore on project open ───────────────────────────────────

    [InitializeOnLoad]
    static class FGKeystoreAutoApply
    {
        private static string StatePath =>
            Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Config", "keystore_info.json"));

        static FGKeystoreAutoApply()
        {
            EditorApplication.delayCall += TryApply;
        }

        internal static void TryApply()
        {
            var path = StatePath;
            if (!File.Exists(path)) return;

            FGKeystoreState state;
            try { state = JsonUtility.FromJson<FGKeystoreState>(File.ReadAllText(path)); }
            catch { return; }

            if (state == null || string.IsNullOrEmpty(state.keystorePath)) return;
            if (!File.Exists(state.keystorePath))
            {
                Debug.LogWarning($"[FGSDK] Keystore not found at: {state.keystorePath}");
                return;
            }

            PlayerSettings.Android.useCustomKeystore = true;
            PlayerSettings.Android.keystoreName      = state.keystorePath;
            PlayerSettings.Android.keystorePass      = state.storePassword;
            PlayerSettings.Android.keyaliasName      = state.alias;
            PlayerSettings.Android.keyaliasPass      = state.keyPassword;
            AssetDatabase.SaveAssets();

            Debug.Log($"[FGSDK] Keystore auto-applied: alias={state.alias}");
        }
    }

    // ── Editor window ─────────────────────────────────────────────────────────

    public class FGConfigFetcher : EditorWindow
    {
        private const string PrefKeyApiKey    = "FGSDK.ConfigFetch.ApiKey";
        private const string PrefKeyLastFetch = "FGSDK.ConfigFetch.LastFetch";
        private const string DefaultBaseUrl   = "https://fgtool.funtapglobal.com";
        private const string LocalBaseUrl     = "http://localhost:5173";
        private const int    CooldownSeconds  = 180; // 3 minutes

        private string _apiKey  = "";
        private bool   _useLocal;   // tick = fetch từ localhost:5173 (dev), bỏ qua cooldown

        private bool        _isFetching;
        private string      _statusMessage;
        private MessageType _statusType = MessageType.None;

        private UnityWebRequest _request;

        // Cooldown
        private long _lastFetchTicks;
        private int  _prevRemainingSeconds = -1;
        private bool _countdownRegistered;

        [MenuItem("FGSDK/Fetch Config", priority = 10)]
        public static void Open() => GetWindow<FGConfigFetcher>("FGSDK Config Fetcher");

        private void OnEnable()
        {
            _apiKey        = EditorPrefs.GetString(PrefKeyApiKey,  "");
            _lastFetchTicks = long.TryParse(EditorPrefs.GetString(PrefKeyLastFetch, "0"), out var t) ? t : 0;
            StartCountdownIfNeeded();
        }

        private void OnDisable()
        {
            EditorApplication.update -= PollFetch;
            EditorApplication.update -= TickCountdown;
            _countdownRegistered = false;
            if (_request != null)
            {
                _request.Dispose();
                _request    = null;
                _isFetching = false;
            }
        }

        private void OnGUI()
        {
            EditorGUILayout.Space();
            EditorGUILayout.LabelField("FGSDK Config Fetcher", EditorStyles.boldLabel);
            EditorGUILayout.Space();

            EditorGUI.BeginChangeCheck();
            _apiKey  = EditorGUILayout.PasswordField("API Key", _apiKey);
            if (EditorGUI.EndChangeCheck())
                EditorPrefs.SetString(PrefKeyApiKey, _apiKey);

            _useLocal = EditorGUILayout.Toggle("Test Local", _useLocal);

            EditorGUILayout.Space();

            bool inCooldown = IsInCooldown(out int remainingSecs);
            bool noKey      = string.IsNullOrWhiteSpace(_apiKey);
            // Test Local bỏ qua cooldown để dễ iterate khi dev
            bool blocked    = _isFetching || noKey || (inCooldown && !_useLocal);

            using (new EditorGUI.DisabledScope(blocked))
            {
                string label = _isFetching ? "Fetching..." : (_useLocal ? "Fetch (Local)" : "Fetch");
                if (GUILayout.Button(label, GUILayout.Height(32)))
                    StartFetch(_useLocal ? LocalBaseUrl : DefaultBaseUrl, applyCooldown: !_useLocal);
            }

            if (inCooldown && !_useLocal)
            {
                int m = remainingSecs / 60;
                int s = remainingSecs % 60;
                EditorGUILayout.HelpBox($"Cooldown: {m:D2}:{s:D2}", MessageType.None);
            }

            EditorGUILayout.Space();

            if (!string.IsNullOrEmpty(_statusMessage))
                EditorGUILayout.HelpBox(_statusMessage, _statusType);
        }

        // ── Fetch ─────────────────────────────────────────────────────────────

        private void StartFetch(string baseUrl, bool applyCooldown = true)
        {
            if (_isFetching) return;

            _isFetching    = true;
            _statusMessage = "";
            Repaint();

            // Record timestamp and start cooldown immediately (bỏ qua khi test local)
            if (applyCooldown)
            {
                _lastFetchTicks = DateTime.UtcNow.Ticks;
                EditorPrefs.SetString(PrefKeyLastFetch, _lastFetchTicks.ToString());
                StartCountdownIfNeeded();
            }

            var url = baseUrl.TrimEnd('/') + "/api/sdk/bundle";
            _request = UnityWebRequest.Get(url);
            _request.SetRequestHeader("X-API-Key", _apiKey);
            _request.SendWebRequest();
            EditorApplication.update += PollFetch;
        }

        private void PollFetch()
        {
            if (_request == null) { EditorApplication.update -= PollFetch; return; }
            if (!_request.isDone) return;

            EditorApplication.update -= PollFetch;

            try
            {
                if (_request.result != UnityWebRequest.Result.Success)
                {
                    var body = _request.downloadHandler?.text ?? "";
                    var msg  = ExtractMessage(body);
                    switch (_request.responseCode)
                    {
                        case 401:
                            SetStatus($"401 Unauthorized — {msg}\nLấy key mới ở tab SDK API.", MessageType.Error);
                            break;
                        case 429:
                            SetStatus("429 Rate limit — Đợi vài phút rồi thử lại.", MessageType.Warning);
                            break;
                        default:
                            SetStatus($"HTTP {_request.responseCode}: {(string.IsNullOrEmpty(msg) ? _request.error : msg)}", MessageType.Error);
                            break;
                    }
                    return;
                }

                OnFetchComplete(_request.downloadHandler.text);
            }
            catch (Exception ex)
            {
                SetStatus("Parse error: " + ex.Message, MessageType.Error);
            }
            finally
            {
                _request.Dispose();
                _request    = null;
                _isFetching = false;
                Repaint();
            }
        }

        private void OnFetchComplete(string responseJson)
        {
            var bundle = JsonUtility.FromJson<FGBundleResponse>(responseJson);
            if (bundle?.files == null)
            {
                SetStatus("Server trả về dữ liệu không hợp lệ.", MessageType.Error);
                return;
            }

            var log         = new StringBuilder();
            var resourcesDir = Path.Combine(Application.dataPath, "Resources");
            var configDir    = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Config"));

            log.AppendLine($"Game: {bundle.gameCode} — {bundle.appName}");

            // 1. Main config → Assets/Resources/fg_main_config.json
            if (bundle.files.mainConfig?.json != null &&
                bundle.files.mainConfig.json.configVersion == FGConfigValidator.ExpectedVersion)
            {
                var json    = JsonUtility.ToJson(bundle.files.mainConfig.json, true);
                var path    = Path.Combine(resourcesDir, "fg_main_config.json");
                bool wrote  = WriteTextIfChanged(path, json);
                FGConfigController.InvalidateCache();
                log.AppendLine(wrote
                    ? "✓ fg_main_config.json  →  Assets/Resources/"
                    : "— fg_main_config.json (unchanged)");
            }
            else if (bundle.files.mainConfig?.json != null)
            {
                // Server tra schema cu: JsonUtility parse ra object toan gia tri mac dinh, ghi de
                // se xoa het config that ma khong bao gi.
                log.AppendLine($"⚠ fg_main_config.json bị bỏ qua — configVersion = " +
                               $"{bundle.files.mainConfig.json.configVersion}, cần {FGConfigValidator.ExpectedVersion}.");
                log.AppendLine("  " + SkipReason(bundle.configVersion));
            }

            // 2. Ads config → Assets/Resources/fg_ads_config.json
            //
            // Bo qua khi server chua tra ve, hoac tra ve mot object khong hop le (configVersion sai).
            // Ghi de bang object rong se xoa sach ad unit dang chay — im lang va mat doanh thu.
            var adsJson = bundle.files.adsConfig?.json;
            if (adsJson != null && adsJson.configVersion == FGConfigValidator.ExpectedVersion)
            {
                var json   = JsonUtility.ToJson(adsJson, true);
                var path   = Path.Combine(resourcesDir, "fg_ads_config.json");
                bool wrote = WriteTextIfChanged(path, json);
                FGAdsConfigController.InvalidateCache();
                log.AppendLine(wrote
                    ? "✓ fg_ads_config.json  →  Assets/Resources/"
                    : "— fg_ads_config.json (unchanged)");
            }
            else if (bundle.files.adsConfig != null)
            {
                log.AppendLine($"⚠ fg_ads_config.json bị bỏ qua — configVersion = " +
                               $"{adsJson?.configVersion ?? 0}, cần {FGConfigValidator.ExpectedVersion}.");
                log.AppendLine("  " + SkipReason(bundle.configVersion));
            }
            else if (bundle.configVersion == 3)
            {
                // App v3 thì server CỐ TÌNH trả adsConfig = null (v3 gộp ad unit vào file main).
                // Không phải server thiếu sót, nên đừng để người đọc log đi tìm bug ở đó.
                log.AppendLine("— fg_ads_config.json: app đang ở config v3 nên server không sinh file này.");
                log.AppendLine("  " + SkipReason(bundle.configVersion));
            }
            else
            {
                log.AppendLine("— fg_ads_config.json: server chưa trả về, giữ nguyên file đang có.");
            }

            // 3. google-services.json → Assets/Resources/
            var android = bundle.files.googleServices?.android;
            if (!string.IsNullOrEmpty(android?.contentBase64))
            {
                var data  = Convert.FromBase64String(android.contentBase64);
                var path  = Path.Combine(resourcesDir, android.filename);
                bool wrote = WriteBytesIfChanged(path, data);
                log.AppendLine(wrote
                    ? $"✓ {android.filename}  →  Assets/Resources/"
                    : $"— {android.filename} (unchanged)");
            }

            // 3. GoogleService-Info.plist → Assets/Resources/
            var ios = bundle.files.googleServices?.ios;
            if (!string.IsNullOrEmpty(ios?.contentBase64))
            {
                var data  = Convert.FromBase64String(ios.contentBase64);
                var path  = Path.Combine(resourcesDir, ios.filename);
                bool wrote = WriteBytesIfChanged(path, data);
                log.AppendLine(wrote
                    ? $"✓ {ios.filename}  →  Assets/Resources/"
                    : $"— {ios.filename} (unchanged)");
            }

            // 4. Keystore → <Project>/Config/<filename>
            var ks = bundle.files.keystore;
            if (!string.IsNullOrEmpty(ks?.contentBase64) && !string.IsNullOrEmpty(ks?.filename))
            {
                var data   = Convert.FromBase64String(ks.contentBase64);
                var ksPath = Path.Combine(configDir, ks.filename);
                bool wrote  = WriteBytesIfChanged(ksPath, data);
                log.AppendLine(wrote
                    ? $"✓ {ks.filename}  →  Config/"
                    : $"— {ks.filename} (unchanged)");

                // Save keystore info and auto-apply to Player Settings
                if (ks.info != null)
                {
                    bool infoWrote = SaveKeystoreState(ksPath, ks.info, configDir);
                    FGKeystoreAutoApply.TryApply();
                    log.AppendLine(infoWrote
                        ? $"✓ keystore_info.json  →  Config/  (alias: {ks.info.alias})"
                        : $"— keystore_info.json (unchanged)");
                    log.AppendLine("✓ Keystore applied to Android Player Settings");
                }
            }

            // 5. Missing warning
            if (bundle.missing != null && bundle.missing.Length > 0)
                log.AppendLine("\n⚠ Chưa có trên server: " + string.Join(", ", bundle.missing));

            AssetDatabase.Refresh();
            SetStatus(log.ToString().TrimEnd(), MessageType.Info);
        }

        // ── Keystore state ────────────────────────────────────────────────────

        private static bool SaveKeystoreState(string ksPath, FGBundleKeystoreInfo info, string configDir)
        {
            var state = new FGKeystoreState
            {
                keystorePath  = ksPath,
                alias         = info.alias,
                storePassword = info.storePassword,
                keyPassword   = info.keyPassword,
            };
            var json = JsonUtility.ToJson(state, true);
            return WriteTextIfChanged(Path.Combine(configDir, "keystore_info.json"), json);
        }

        // ── Cooldown ──────────────────────────────────────────────────────────

        private bool IsInCooldown(out int remainingSeconds)
        {
            if (_lastFetchTicks == 0) { remainingSeconds = 0; return false; }
            var elapsed = (DateTime.UtcNow - new DateTime(_lastFetchTicks, DateTimeKind.Utc)).TotalSeconds;
            remainingSeconds = Math.Max(0, CooldownSeconds - (int)elapsed);
            return remainingSeconds > 0;
        }

        private void StartCountdownIfNeeded()
        {
            if (_countdownRegistered || !IsInCooldown(out _)) return;
            _countdownRegistered = true;
            EditorApplication.update += TickCountdown;
        }

        private void TickCountdown()
        {
            if (!IsInCooldown(out int remaining))
            {
                EditorApplication.update -= TickCountdown;
                _countdownRegistered      = false;
                _prevRemainingSeconds     = -1;
                Repaint();
                return;
            }
            if (remaining == _prevRemainingSeconds) return;
            _prevRemainingSeconds = remaining;
            Repaint();
        }

        /// <summary>
        /// Vì sao file bị bỏ qua, nói theo <b>nguyên nhân</b> chứ không theo triệu chứng.
        ///
        /// <para>Triệu chứng luôn là "configVersion không khớp", nhưng nguyên nhân thì tuỳ
        /// <paramref name="appConfigVersion"/> — số ở TẦNG NGOÀI của response, cho biết app đang
        /// khai schema nào trên web tool. Không đọc số đó thì mọi trường hợp đều ra cùng một câu
        /// "server chưa trả schema mới", và người đọc log sẽ đi đào server trong khi server không
        /// sai gì.</para>
        /// </summary>
        private static string SkipReason(int appConfigVersion)
        {
            switch (appConfigVersion)
            {
                case 3:
                    return "Nguyên nhân: app đang để config v3 trên web tool. " +
                           "Vào Game Settings → Main Config → chọn v4.x.x → Save, rồi Fetch lại.";
                case 4:
                    // App đã v4 mà file vẫn sai schema ⇒ lỗi thật sự nằm ở server, không phải cấu hình.
                    return "App đã ở v4 nhưng file trả về vẫn sai schema — đây là lỗi của web tool, báo backend.";
                case 0:
                    return "Server đời cũ không trả 'configVersion' ở tầng ngoài nên không đoán được " +
                           "nguyên nhân. Kiểm tra app đang để v3 hay v4 trên web tool.";
                default:
                    return $"Web tool báo app đang ở config v{appConfigVersion} — SDK này chỉ đọc được v4.";
            }
        }

        // ── File helpers ──────────────────────────────────────────────────────

        // Returns true if the file was written (new or content changed).
        private static bool WriteTextIfChanged(string path, string content)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            if (File.Exists(path) && File.ReadAllText(path, Encoding.UTF8) == content)
                return false;
            File.WriteAllText(path, content, Encoding.UTF8);
            return true;
        }

        // Returns true if the file was written (new or content changed).
        private static bool WriteBytesIfChanged(string path, byte[] data)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            if (File.Exists(path))
            {
                var existing = File.ReadAllBytes(path);
                if (existing.Length == data.Length)
                {
                    bool same = true;
                    for (int i = 0; i < data.Length; i++)
                        if (existing[i] != data[i]) { same = false; break; }
                    if (same) return false;
                }
            }
            File.WriteAllBytes(path, data);
            return true;
        }

        // JsonUtility can't parse {"message":"..."} into a string — simple scan.
        private static string ExtractMessage(string json)
        {
            if (string.IsNullOrEmpty(json)) return "";
            const string key = "\"message\":\"";
            int start = json.IndexOf(key, StringComparison.Ordinal);
            if (start < 0) return json;
            start += key.Length;
            int end = json.IndexOf('"', start);
            return end < 0 ? json : json.Substring(start, end - start);
        }

        private void SetStatus(string message, MessageType type)
        {
            _statusMessage = message;
            _statusType    = type;
        }
    }
}
