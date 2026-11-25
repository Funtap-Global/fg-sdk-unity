using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace FunGlobalSDK.Config
{
    public enum FGConfigIssueLevel
    {
        /// <summary>Cảnh báo: config vẫn dùng được, nhưng có chỗ chắc chắn không như người viết nghĩ.</summary>
        Warning,

        /// <summary>Lỗi chặn: KHÔNG init ads. Chạy tiếp với config sai chỉ đẩy lỗi xuống chỗ khó tìm hơn.</summary>
        Blocking
    }

    public sealed class FGConfigIssue
    {
        public FGConfigIssueLevel Level;
        public string Path;
        public string Message;

        public override string ToString() => $"[{Level}] {Path}: {Message}";
    }

    public sealed class FGConfigValidationResult
    {
        public readonly List<FGConfigIssue> Issues = new List<FGConfigIssue>();

        public bool HasBlocking
        {
            get
            {
                foreach (var i in Issues)
                    if (i.Level == FGConfigIssueLevel.Blocking)
                        return true;
                return false;
            }
        }

        public int WarningCount
        {
            get
            {
                int n = 0;
                foreach (var i in Issues)
                    if (i.Level == FGConfigIssueLevel.Warning)
                        n++;
                return n;
            }
        }

        internal void Add(FGConfigIssueLevel level, string path, string message) =>
            Issues.Add(new FGConfigIssue { Level = level, Path = path, Message = message });

        internal void Block(string path, string message) => Add(FGConfigIssueLevel.Blocking, path, message);
        internal void Warn(string path, string message) => Add(FGConfigIssueLevel.Warning, path, message);

        public string Format()
        {
            if (Issues.Count == 0) return "Config hợp lệ.";
            var sb = new StringBuilder();
            foreach (var i in Issues) sb.AppendLine("  " + i);
            return sb.ToString();
        }
    }

    /// <summary>
    /// Kiểm tra config v2 lúc load. Lý do tồn tại: <c>JsonUtility</c> trả về giá trị mặc định cho
    /// field thiếu và không báo gì, nên toàn bộ các lỗi dưới đây trong v1 đều hỏng im lặng — game
    /// build ra, chạy được, chỉ là không có ads và không ai biết vì sao.
    /// </summary>
    public static class FGConfigValidator
    {
        public const int ExpectedVersion = 2;

        // Cố tình KHÔNG có bảng layout ở đây.
        //
        // Từng có 5 bảng chép lại nội dung AAR: danh sách layout hợp lệ, họ layout (Fill/Fraction/
        // Wrap), layout nào có bản layout-land/, layout nào có nút X, layout nào dùng được
        // collapsible. Bỏ hết, vì ba lý do theo thứ tự sức nặng:
        //
        // 1. Bảng sai thì chặn NHIỀU hơn thứ nó bảo vệ. AAR đổi tên một file XML
        //    (fg_bn_01_expanded → fg_bn, bản 0.3.0-dev) là validator ra [Blocking] và
        //    FGAdsController dừng init — mất CẢ MAX lẫn AdMob vì một vị trí native.
        // 2. Layout do REMOTE CONFIG đưa xuống. Whitelist biên dịch cứng nghĩa là thêm một layout
        //    phải build lại SDK rồi đẩy cho từng game — đúng thứ remote config sinh ra để khỏi làm.
        // 3. Native đã validate rồi, và validate kỹ hơn: tên lạ ⇒ -2 kèm đúng tên sai, spec sai ⇒
        //    -3 kèm đúng tên field. Kiểm hai lần theo hai bảng khác nhau thì bảng ở đây là bảng cũ.
        //
        // Thứ SDK cần biết mà tên layout không nói được thì lấy từ chính config, không đoán:
        //
        //   heightMode  →  fullscreen[] ⇒ Fill; inline[] ⇒ heightFraction > 0 ? Fraction : Wrap
        //   nút X       →  inline không gửi closeMode; mặc định của native đã là "hiện ngay"
        //   quay máy    →  field reloadOnRotate trên từng entry
        //
        // Đổi lại: sai tên layout không còn lộ ra ở Editor. Nó lộ ở runtime bằng
        // "[Native] Failed | pos:... | [-2] ... | reason:layout_not_found", và chỉ vị trí đó chết.

        // ──────────────────────────────────────────────────────────────────

        public static FGConfigValidationResult ValidateAds(FGAdsConfig cfg)
        {
            var r = new FGConfigValidationResult();

            if (cfg == null)
            {
                r.Block("fg_ads_config.json", "Không đọc được file (thiếu, hoặc JSON sai cú pháp).");
                return r;
            }

            if (cfg.configVersion != ExpectedVersion)
            {
                r.Block("configVersion",
                    $"Cần {ExpectedVersion}, đang là {cfg.configVersion}. " +
                    "Thiếu field này nghĩa là file v1 — dùng menu FGSDK/Config/Migrate v1 → v2.");
                return r; // Sai version thì kiểm tiếp là kiểm nhầm schema.
            }

            ValidateProviders(cfg, r);
            ValidateBehavior(cfg, r);
            ValidateMax(cfg, r);
            ValidateAdmob(cfg, r);
            ValidateNative(cfg, r);

            return r;
        }

        private static void ValidateProviders(FGAdsConfig cfg, FGConfigValidationResult r)
        {
            CheckPlatformProviders(cfg, r, "android", cfg.providers?.android);
            CheckPlatformProviders(cfg, r, "ios", cfg.providers?.ios);
        }

        private static void CheckPlatformProviders(FGAdsConfig cfg, FGConfigValidationResult r,
            string platform, string[] names)
        {
            var path = $"providers.{platform}";

            if (names == null || names.Length == 0)
            {
                r.Warn(path, "Rỗng — nền tảng này sẽ không có ads.");
                return;
            }

            var seen = new HashSet<FGAdProvider>();
            foreach (var name in names)
            {
                var p = FGAdsRuntimeConfig.ParseProvider(name);

                if (p == FGAdProvider.Unknown)
                {
                    r.Block(path, $"'{name}' không phải provider hợp lệ (max | admob | native).");
                    continue;
                }

                if (!seen.Add(p))
                    r.Warn(path, $"'{name}' khai 2 lần — lần sau bị bỏ qua.");

                if (p == FGAdProvider.Native && platform == "ios")
                    r.Block(path, "native chỉ có AAR Android — khai ở iOS là lỗi cấu hình.");

                CheckProviderSdkPresent(r, path, p, name);

                // Provider có mặt thì key SDK của nó phải có. Thiếu key = SDK không init nổi,
                // và AdMob/MAX đều báo lỗi rất mơ hồ ở tầng native.
                if (p == FGAdProvider.Max && string.IsNullOrWhiteSpace(cfg.maxSdkKey))
                    r.Block("maxSdkKey", "providers có 'max' nhưng thiếu SDK key.");

                if ((p == FGAdProvider.AdMob || p == FGAdProvider.Native) &&
                    string.IsNullOrWhiteSpace(PlatformValue(cfg.admobAppId, platform)))
                    r.Block($"admobAppId.{platform}", $"providers có '{name}' nhưng thiếu AdMob app id.");
            }

            // Lọc maxOnlyCountries chỉ giữ lại 'max'. Không có max trong danh sách nghĩa là ở những
            // nước đó không còn provider nào.
            if (cfg.maxOnlyCountries != null && cfg.maxOnlyCountries.Length > 0 && !seen.Contains(FGAdProvider.Max))
                r.Warn(path,
                    $"Có maxOnlyCountries ({string.Join(",", cfg.maxOnlyCountries)}) nhưng danh sách provider " +
                    "không có 'max' — ở các nước đó sẽ không còn provider nào.");
        }

        /// <summary>
        /// Provider có trong danh sách nhưng SDK của nó chưa được cài (define symbol tắt).
        ///
        /// <para>Không chặn: provider thiếu SDK sẽ tự báo <c>OnInitializationFailed</c> và orchestrator
        /// chuyển sang provider kế tiếp, nên ads vẫn chạy. Chặn ở đây sẽ giết luôn mấy provider đang
        /// hoạt động — tệ hơn nhiều.</para>
        ///
        /// <para>Nhưng phải nói ra: trước 4.0.0 ca này hoàn toàn im lặng. Và nó kéo theo một hệ quả
        /// không hiển nhiên — MAX là thứ DUY NHẤT cung cấp <c>CountryCode</c>, nên thiếu MAX là
        /// <c>maxOnlyCountries</c> thành code chết.</para>
        /// </summary>
        private static void CheckProviderSdkPresent(FGConfigValidationResult r, string path,
            FGAdProvider provider, string name)
        {
            switch (provider)
            {
                case FGAdProvider.Max:
#if !APPLOVIN_MAX_ENABLE
                    r.Warn(path,
                        $"'{name}' có trong danh sách nhưng APPLOVIN_MAX_ENABLE đang tắt (chưa cài AppLovin MAX). " +
                        "Provider này sẽ init fail và bị bỏ qua. Lưu ý maxOnlyCountries cần MAX để biết " +
                        "country — thiếu MAX là nó không còn tác dụng.");
#endif
                    break;

                case FGAdProvider.AdMob:
#if !ADMOB_SDK_ENABLE
                    r.Warn(path,
                        $"'{name}' có trong danh sách nhưng ADMOB_SDK_ENABLE đang tắt. " +
                        "Provider này sẽ init fail và bị bỏ qua.");
#endif
                    break;

                case FGAdProvider.Native:
#if !ADMOB_SDK_ENABLE
                    r.Warn(path,
                        $"'{name}' cần plugin GoogleMobileAds nhưng ADMOB_SDK_ENABLE đang tắt.");
#endif
                    break;
            }
        }

        private static string PlatformValue(FGPlatformString v, string platform)
        {
            if (v == null) return null;
            return platform == "ios" ? v.ios : v.android;
        }

        private static void ValidateBehavior(FGAdsConfig cfg, FGConfigValidationResult r)
        {
            var b = cfg.behavior;
            if (b == null) return;

            if (b.retryBaseSeconds <= 0)
                r.Warn("behavior.retryBaseSeconds", $"{b.retryBaseSeconds} <= 0 — retry sẽ quay vòng liên tục.");

            if (b.retryMaxSeconds < b.retryBaseSeconds)
                r.Warn("behavior.retryMaxSeconds",
                    $"{b.retryMaxSeconds} nhỏ hơn retryBaseSeconds ({b.retryBaseSeconds}) — backoff bị kẹp ngay từ lần đầu.");

            if (b.retryMaxAttempts <= 0)
                r.Warn("behavior.retryMaxAttempts", $"{b.retryMaxAttempts} <= 0 — load fail một lần là thôi hẳn.");
        }

        private static void ValidateMax(FGAdsConfig cfg, FGConfigValidationResult r)
        {
            if (cfg.max == null) return;

            // Format có khai tầng thì unit phẳng bị bỏ qua có chủ đích — cảnh báo "thiếu ad unit"
            // ở đó là cảnh báo sai, và cảnh báo sai đủ nhiều lần thì người ta thôi đọc validator.
            CheckMaxFormat(r, cfg, FGAdFormat.Interstitial, "max.interstitial",
                cfg.max.interstitial, cfg.max.interstitialFloors);
            CheckMaxFormat(r, cfg, FGAdFormat.Rewarded, "max.rewarded",
                cfg.max.rewarded, cfg.max.rewardedFloors);

            CheckEnabledFormatHasUnit(r, cfg, FGAdFormat.Banner, "max.banner", cfg.max.banner);
            CheckEnabledFormatHasUnit(r, cfg, FGAdFormat.MRec, "max.mrec", cfg.max.mrec);
            CheckEnabledFormatHasUnit(r, cfg, FGAdFormat.AppOpen, "max.appOpen", cfg.max.appOpen);
        }

        private static void CheckMaxFormat(FGConfigValidationResult r, FGAdsConfig cfg, FGAdFormat format,
            string path, FGSimpleUnit flat, FGMaxFloorUnit[] floors)
        {
            if (floors == null || floors.Length == 0)
            {
                CheckEnabledFormatHasUnit(r, cfg, format, path, flat);
                return;
            }

            ValidateMaxFloors(r, cfg, format, path + "Floors", floors);
        }

        /// <summary>
        /// Kiểm tra một mảng tầng giá sàn của MAX.
        ///
        /// <para>Trùng tên tầng là <b>[Blocking]</b> chứ không phải cảnh báo: hai tầng cùng tên thì
        /// param <c>floor</c> của tracking gộp chúng làm một, và báo cáo doanh thu theo tầng — thứ
        /// duy nhất khiến tính năng này tồn tại — trở nên vô nghĩa mà nhìn log runtime không thấy gì
        /// bất thường.</para>
        /// </summary>
        private static void ValidateMaxFloors(FGConfigValidationResult r, FGAdsConfig cfg, FGAdFormat format,
            string path, FGMaxFloorUnit[] floors)
        {
            if (!IsProviderUsed(cfg, FGAdProvider.Max)) return;

            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var usable = 0;

            for (int i = 0; i < floors.Length; i++)
            {
                var f = floors[i];
                var at = $"{path}[{i}]";

                if (f == null)
                {
                    r.Warn(at, "entry rỗng — bỏ qua.");
                    continue;
                }

                var name = (f.floor ?? "").Trim();

                if (string.IsNullOrEmpty(name))
                    r.Warn(at + ".floor",
                        $"thiếu tên tầng — tracking sẽ ghi \"{FGMaxFloors.All}\", lẫn với format không chia tầng.");
                else if (string.Equals(name, FGMaxFloors.All, StringComparison.OrdinalIgnoreCase) && floors.Length > 1)
                    r.Warn(at + ".floor",
                        $"tên \"{FGMaxFloors.All}\" dành riêng cho format KHÔNG chia tầng — đặt tên khác (high/medium/low).");
                else if (!seen.Add(name))
                    r.Block(at + ".floor", $"trùng tên tầng '{name}' — báo cáo theo tầng sẽ gộp nhầm hai tầng làm một.");

                var hasId = !string.IsNullOrWhiteSpace(f.android) || !string.IsNullOrWhiteSpace(f.ios);
                if (!hasId)
                    r.Warn(at, "không có ad unit ở cả hai nền tảng — tầng này bị loại khỏi waterfall.");
                else
                    usable++;
            }

            if (!IsFormatEnabled(cfg, format)) return;

            if (usable == 0)
                r.Warn(path, "khai tầng nhưng không tầng nào có ad unit — format coi như tắt.");
        }

        private static void CheckEnabledFormatHasUnit(FGConfigValidationResult r, FGAdsConfig cfg,
            FGAdFormat format, string path, FGSimpleUnit unit)
        {
            if (!IsProviderUsed(cfg, FGAdProvider.Max)) return;
            if (!IsFormatEnabled(cfg, format)) return;

            if (unit == null || (string.IsNullOrWhiteSpace(unit.android) && string.IsNullOrWhiteSpace(unit.ios)))
                r.Warn(path, "format đang bật nhưng không có ad unit nào — coi như tắt.");
        }

        private static void ValidateAdmob(FGAdsConfig cfg, FGConfigValidationResult r)
        {
            if (cfg.admob == null) return;

            CheckSimpleUnit(r, cfg, FGAdFormat.Rewarded, "admob.rewarded", cfg.admob.rewarded);
            CheckSimpleUnit(r, cfg, FGAdFormat.Banner, "admob.banner", cfg.admob.banner);
            CheckSimpleUnit(r, cfg, FGAdFormat.MRec, "admob.mrec", cfg.admob.mrec);

            CheckPositionGroup(r, cfg, FGAdFormat.Interstitial, "admob.interstitial", cfg.admob.interstitial);
            CheckPositionGroup(r, cfg, FGAdFormat.AppOpen, "admob.appOpen", cfg.admob.appOpen);
        }

        /// <summary>Format AdMob không chia group: chỉ cần có id khi format đang bật.</summary>
        private static void CheckSimpleUnit(FGConfigValidationResult r, FGAdsConfig cfg,
            FGAdFormat format, string path, FGSimpleUnit unit)
        {
            if (!IsProviderUsed(cfg, FGAdProvider.AdMob) || !IsFormatEnabled(cfg, format)) return;

            if (unit == null || (string.IsNullOrWhiteSpace(unit.android) && string.IsNullOrWhiteSpace(unit.ios)))
                r.Warn(path, "format đang bật cho AdMob nhưng không có ad unit — AdMob bỏ qua format này.");
        }

        private static void CheckPositionGroup(FGConfigValidationResult r, FGAdsConfig cfg,
            FGAdFormat format, string path, FGPositionEntry[] entries)
        {
            bool used = IsProviderUsed(cfg, FGAdProvider.AdMob) && IsFormatEnabled(cfg, format);

            if (entries == null || entries.Length == 0)
            {
                if (used) r.Warn(path, "format đang bật cho AdMob nhưng không có entry nào.");
                return;
            }

            // Tên group phải duy nhất. Trùng thì entry nào thắng là chuyện của thứ tự trong file —
            // im lặng và phụ thuộc thứ tự là đúng công thức của bug không tái hiện được.
            var owner = new Dictionary<string, int>(StringComparer.Ordinal);
            var anyEnabled = false;

            for (int i = 0; i < entries.Length; i++)
            {
                var e = entries[i];
                if (e == null)
                {
                    r.Warn($"{path}[{i}]", "entry null.");
                    continue;
                }

                var name = e.group;
                if (string.IsNullOrWhiteSpace(name))
                    // Warn chứ không Block: entry không tên thì không ai gọi tới được, nhưng nó KHÔNG
                    // làm hỏng gì cả — group đầu vẫn gánh mọi lời gọi sai tên. Block ở đây là chặn
                    // init toàn bộ ads (kể cả MAX) vì một entry thừa, đắt hơn nhiều so với lỗi.
                    r.Warn($"{path}[{i}]",
                        "thiếu 'group' — game không gọi tới entry này được (trừ khi nó là entry đầu).");
                else if (owner.TryGetValue(name, out var first))
                    // Trùng thì Block: hai entry cùng khoá, unit nào thắng phụ thuộc thứ tự trong file.
                    // Ad vẫn lên nên không ai thấy — chỉ có báo cáo về sai unit, im lặng và lâu dài.
                    r.Block($"{path}[{i}].group",
                        $"'{name}' đã khai ở entry [{first}] — tên group phải duy nhất.");
                else
                    owner[name] = i;

                if (e.enabled)
                {
                    anyEnabled = true;
                    if (string.IsNullOrWhiteSpace(e.android) && string.IsNullOrWhiteSpace(e.ios))
                        r.Warn($"{path}[{i}]",
                            $"enabled=true nhưng id rỗng (group: {Show(name)}) — coi như tắt group này.");
                }
            }

            // Có mảng nhưng tắt sạch: Resolve trả null ⇒ AdMob bị bỏ qua IM LẶNG ở format này. Nhìn
            // config thì tưởng có cấu hình, nhìn log thì không thấy gì — phải nói ra.
            if (used && !anyEnabled)
                r.Warn(path, "format đang bật cho AdMob nhưng MỌI group đều enabled=false — " +
                             "AdMob sẽ không phục vụ format này.");

            CheckAutoReloadConflicts(r, cfg, format, path, entries);
        }

        /// <summary>
        /// Hai cách <c>autoReloadAfterClose</c> ở tầng entry bị vô hiệu mà không báo gì.
        ///
        /// <para>Cả hai đều thuộc loại "chỉnh trên web tool xong không thấy đổi gì": người chỉnh sẽ
        /// đi tìm bug ở SDK, hoặc tệ hơn là kết luận cờ này hỏng rồi bỏ luôn.</para>
        /// </summary>
        private static void CheckAutoReloadConflicts(FGConfigValidationResult r, FGAdsConfig cfg,
            FGAdFormat format, string path, FGPositionEntry[] entries)
        {
            // 1. Cờ format tắt → mọi cờ entry vô nghĩa (SDK dùng AND, xem FGPositionEntry).
            //    autoReloadAfterClose chỉ có ở format full màn — hàm này chỉ được gọi cho
            //    interstitial/appOpen nên FullscreenOf luôn khác null, vẫn giữ null-check cho chắc.
            var behavior = BehaviorOf(cfg, format);
            var fullscreen = FullscreenOf(cfg, format);
            if (fullscreen != null && !fullscreen.autoReloadAfterClose)
            {
                for (int i = 0; i < entries.Length; i++)
                    if (entries[i] != null && entries[i].enabled && entries[i].autoReloadAfterClose)
                    {
                        r.Warn(path, $"formats.{format} có autoReloadAfterClose=false — cờ này tắt tự " +
                                     "nạp lại cho CẢ format, nên cờ autoReloadAfterClose của từng group " +
                                     "bị bỏ qua.");
                        break;
                    }
            }

            if (behavior != null && !behavior.autoLoad)
            {
                for (int i = 0; i < entries.Length; i++)
                    if (entries[i] != null && entries[i].enabled && entries[i].autoLoad)
                    {
                        r.Warn(path, $"formats.{format} có autoLoad=false — cờ này tắt nạp sẵn cho CẢ " +
                                     "format, nên cờ autoLoad của từng group bị bỏ qua.");
                        break;
                    }
            }

            // 3. Không group nào nạp sẵn: Show đầu tiên nào cũng trượt cho tới khi game tự Load.
            //    Show KHÔNG tự kích hoạt load nên đây là mất lượt thật, không phải chậm một nhịp.
            if (behavior != null && behavior.enabled && behavior.autoLoad)
            {
                bool anyAutoLoad = false;
                foreach (var e in entries)
                    if (e != null && e.enabled && e.autoLoad) { anyAutoLoad = true; break; }

                if (!anyAutoLoad)
                    r.Warn(path, "không group nào khai autoLoad=true — sẽ không có hàng sẵn lúc Show. " +
                                 "Game phải tự gọi Load trước, vì Show không tự kích hoạt load.");
            }

            // 2. Hai group chung một id nhưng khai lệch → SDK OR lại, bên tắt không có tác dụng.
            CheckSharedUnitDisagreement(r, path, entries, e => e.android, "android");
            CheckSharedUnitDisagreement(r, path, entries, e => e.ios, "ios");
        }

        private static void CheckSharedUnitDisagreement(FGConfigValidationResult r, string path,
            FGPositionEntry[] entries, Func<FGPositionEntry, string> idOf, string platform)
        {
            var wants = new Dictionary<string, bool>(StringComparer.Ordinal);
            var reported = new HashSet<string>(StringComparer.Ordinal);

            foreach (var e in entries)
            {
                if (e == null || !e.enabled) continue;

                var id = idOf(e);
                if (string.IsNullOrWhiteSpace(id)) continue;

                if (!wants.TryGetValue(id, out var prev)) { wants[id] = e.autoReloadAfterClose; continue; }
                if (prev == e.autoReloadAfterClose || !reported.Add(id)) continue;

                r.Warn($"{path} ({platform})",
                    $"nhiều group dùng chung ad unit '{id}' nhưng khai autoReloadAfterClose khác nhau — " +
                    "SDK nạp lại theo ad unit nên chỉ cần một group bật là unit vẫn được giữ ấm. " +
                    "Muốn tách thật thì phải tách ad unit id.");
            }
        }

        private static void ValidateNative(FGAdsConfig cfg, FGConfigValidationResult r)
        {
            var native = cfg.admob?.native;
            bool used = IsProviderUsed(cfg, FGAdProvider.Native);

            if (native == null)
            {
                if (used) r.Block("admob.native", "providers có 'native' nhưng thiếu hẳn khối admob.native.");
                return;
            }

            // Tên phải duy nhất TRÊN CẢ HAI mảng: một tên vừa là full màn vừa là inline thì lời gọi
            // Show không quyết được vẽ kiểu nào.
            var owner = new Dictionary<string, string>(StringComparer.Ordinal);

            CheckNativeArray(r, "admob.native.fullscreen", native.fullscreen, true, owner, used);
            CheckNativeArray(r, "admob.native.inline", native.inline, false, owner, used);
        }

        private static void CheckNativeArray(FGConfigValidationResult r, string path, FGNativeEntry[] entries,
            bool isFullscreen, Dictionary<string, string> owner, bool used)
        {
            if (entries == null || entries.Length == 0)
            {
                if (used) r.Warn(path, "không có entry nào.");
                return;
            }

            for (int i = 0; i < entries.Length; i++)
            {
                var e = entries[i];
                var ip = $"{path}[{i}]";

                if (e == null)
                {
                    r.Warn(ip, "entry null.");
                    continue;
                }

                var name = e.group;
                if (string.IsNullOrWhiteSpace(name))
                    // Native không có fallback: không tên là vị trí này chết hẳn (router bỏ qua entry).
                    // Vẫn chỉ Warn — một vị trí native chết không đáng để chặn init cả MAX lẫn AdMob.
                    r.Warn(ip, "thiếu 'group' — tên group là khoá cho mọi API native, entry này bị bỏ qua.");
                else if (owner.TryGetValue(name, out var first))
                    r.Block($"{ip}.group", $"'{name}' đã khai ở {first} — tên group phải duy nhất.");
                else
                    owner[name] = ip;

                // Chỉ kiểm RỖNG, không kiểm tên. Tên layout là hợp đồng giữa config và AAR; SDK
                // đứng giữa và không giữ danh sách nào — xem ghi chú đầu file.
                if (string.IsNullOrWhiteSpace(e.layout))
                    r.Block($"{ip}.layout", "rỗng — mỗi entry phải khai tên layout resource của AAR.");

                if (e.enabled && string.IsNullOrWhiteSpace(e.id))
                    r.Warn(ip, $"enabled=true nhưng id rỗng (group: {Show(name)}) — coi như tắt vị trí này.");

                if (isFullscreen)
                {
                    if (e.closeDelaySeconds < 0)
                        r.Block($"{ip}.closeDelaySeconds", $"{e.closeDelaySeconds} < 0.");
                    if (e.reloadSeconds != 0)
                        r.Warn($"{ip}.reloadSeconds", "native full màn không dùng field này — bị bỏ qua.");
                    if (!string.IsNullOrEmpty(e.position))
                        r.Warn($"{ip}.position", "native full màn không dùng field này — bị bỏ qua.");
                    if (e.collapsible)
                        r.Warn($"{ip}.collapsible", "chỉ dùng cho native inline — bị bỏ qua.");
                }
                else
                {
                    if (e.reloadSeconds < 0)
                        r.Block($"{ip}.reloadSeconds", $"{e.reloadSeconds} < 0.");
                    if (e.enabled && e.reloadSeconds == 0)
                        r.Warn($"{ip}.reloadSeconds", "0 — native inline sẽ không bao giờ tự nạp lại.");
                    if (e.reloadAfterClose)
                        r.Warn($"{ip}.reloadAfterClose", "native inline không có nút tắt — field này bị bỏ qua.");

                    // heightFraction quyết heightMode: có ⇒ Fraction (họ MREC), không ⇒ Wrap (họ
                    // banner). Vì thế nó phải nằm trong (0, 1] — 0 không phải "giá trị sai" mà là
                    // "không dùng fraction", nên không chặn.
                    if (e.heightFraction != 0f && (e.heightFraction < 0f || e.heightFraction > 1f))
                        r.Block($"{ip}.heightFraction", $"{e.heightFraction} ngoài khoảng (0, 1].");

                    // KHÔNG kiểm collapsible theo tên layout: layout không hỗ trợ thì native log
                    // warning rồi show bình thường — không fail, nên chặn ở đây là chặn nhiều hơn
                    // native chặn.
                    if (!e.collapsible && (e.expandOnActive || e.collapseDelaySeconds != 0))
                        r.Warn($"{ip}.collapsible",
                            "false nên 'expandOnActive' và 'collapseDelaySeconds' bị bỏ qua.");

                    if (e.collapseDelaySeconds < 0)
                        r.Block($"{ip}.collapseDelaySeconds", $"{e.collapseDelaySeconds} < 0.");
                }
            }
        }

        // ──────────────────────────────────────────────────────────────────

        public static FGConfigValidationResult ValidateMain(FGMainConfig cfg)
        {
            var r = new FGConfigValidationResult();

            if (cfg == null)
            {
                r.Block("fg_main_config.json", "Không đọc được file (thiếu, hoặc JSON sai cú pháp).");
                return r;
            }

            if (cfg.configVersion != ExpectedVersion)
            {
                r.Block("configVersion",
                    $"Cần {ExpectedVersion}, đang là {cfg.configVersion}. " +
                    "Thiếu field này nghĩa là file v1 — dùng menu FGSDK/Config/Migrate v1 → v2.");
                return r;
            }

            if (cfg.app == null || string.IsNullOrWhiteSpace(cfg.app.gameCode))
                r.Warn("app.gameCode", "rỗng.");

            if (cfg.app != null && string.IsNullOrWhiteSpace(cfg.app.appKey))
                r.Warn("app.appKey", "rỗng — các API cần ký sẽ fail.");

            if (cfg.app?.packageName == null ||
                (string.IsNullOrWhiteSpace(cfg.app.packageName.android) &&
                 string.IsNullOrWhiteSpace(cfg.app.packageName.ios)))
                r.Warn("app.packageName", "cả 2 nền tảng đều rỗng.");

            // Symbol quyết định module có được biên dịch không; key rỗng lúc symbol đang bật là LỖI
            // CẤU HÌNH, không phải "tính năng tắt". Đây chính là lý do bỏ cờ enabled khỏi schema.
#if FACEBOOK_SDK_ENABLE
            if (cfg.facebook == null || string.IsNullOrWhiteSpace(cfg.facebook.appId))
                r.Block("facebook.appId", "FACEBOOK_SDK_ENABLE đang bật nhưng thiếu appId.");
#endif
#if APPSFLYER_SDK_ENABLE
            if (cfg.appsflyer == null || string.IsNullOrWhiteSpace(cfg.appsflyer.devKey))
                r.Block("appsflyer.devKey", "APPSFLYER_SDK_ENABLE đang bật nhưng thiếu devKey.");
#endif

            return r;
        }

        // ──────────────────────────────────────────────────────────────────

        private static bool IsFormatEnabled(FGAdsConfig cfg, FGAdFormat format)
        {
            if (!cfg.enabled) return false;
            var f = cfg.formats;
            if (f == null) return false;

            switch (format)
            {
                case FGAdFormat.Interstitial: return f.interstitial?.enabled ?? false;
                case FGAdFormat.Rewarded: return f.rewarded?.enabled ?? false;
                case FGAdFormat.Banner: return f.banner?.enabled ?? false;
                case FGAdFormat.MRec: return f.mrec?.enabled ?? false;
                case FGAdFormat.AppOpen: return f.appOpen?.enabled ?? false;
                default: return f.native?.enabled ?? false;
            }
        }

        private static FGFormatBehavior BehaviorOf(FGAdsConfig cfg, FGAdFormat format)
        {
            var f = cfg.formats;
            if (f == null) return null;

            switch (format)
            {
                case FGAdFormat.Interstitial: return f.interstitial;
                case FGAdFormat.Rewarded: return f.rewarded;
                case FGAdFormat.Banner: return f.banner;
                case FGAdFormat.MRec: return f.mrec;
                case FGAdFormat.AppOpen: return f.appOpen;
                default: return f.native;
            }
        }

        /// <summary>Chỉ ba format full màn có <c>autoReloadAfterClose</c>; format khác trả null.</summary>
        private static FGFullscreenFormat FullscreenOf(FGAdsConfig cfg, FGAdFormat format)
        {
            var f = cfg.formats;
            if (f == null) return null;

            switch (format)
            {
                case FGAdFormat.Interstitial: return f.interstitial;
                case FGAdFormat.Rewarded: return f.rewarded;
                case FGAdFormat.AppOpen: return f.appOpen;
                default: return null;
            }
        }

        private static bool IsProviderUsed(FGAdsConfig cfg, FGAdProvider provider)
        {
            if (cfg.providers == null) return false;
            return Contains(cfg.providers.android, provider) || Contains(cfg.providers.ios, provider);
        }

        private static bool Contains(string[] names, FGAdProvider provider)
        {
            if (names == null) return false;
            foreach (var n in names)
                if (FGAdsRuntimeConfig.ParseProvider(n) == provider)
                    return true;
            return false;
        }

        private static string Show(string value) =>
            string.IsNullOrWhiteSpace(value) ? "(rỗng)" : value;
    }
}
