using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using FunGlobalSDK.Config;
using FunGlobalSDK.Public;
using FunGlobalSDK.Public.Common;
using FunGlobalSDK.Utils;
using UnityEngine;

namespace FunGlobalSDK.Ads.Native
{
    /// <summary>
    /// Chủ sở hữu DUY NHẤT của native ads: config → placement, mọi lời gọi xuống AAR, mọi chính
    /// sách nạp lại, và toàn bộ tracking.
    ///
    /// <para><b>Không nằm trong waterfall của inter/banner.</b> API đã tách <c>ShowNativeInter()</c>
    /// khỏi <c>ShowInterstitial()</c>, nên native không phải backfill của format nào — nó là format
    /// riêng mà game chủ động gọi. Có mặt trong <c>providers</c> chỉ nghĩa là bật module.</para>
    ///
    /// <para><b>Ranh giới với native:</b> native quyết CÁCH VẼ (layout, countdown, toàn bộ UI +
    /// lifecycle của ad); SDK quyết KHI NÀO có ad để vẽ. AAR không có timer nào ngoài countdown nút
    /// X và auto-close, nên retry, refresh, reload-sau-đóng và reload-khi-quay-máy đều chạy ở đây.
    /// </para>
    ///
    /// <para><b>Vì sao gọi thẳng JNI mà không qua tầng C# của package:</b> tầng đó giữ luôn ba
    /// chính sách trên. Chính sách nằm ngoài SDK nghĩa là có những lời gọi <c>load</c> mà SDK không
    /// phát ra nhưng vẫn phải đếm event trả về — và mỗi con số lệch trong dashboard lại phải đi dò
    /// ở hai codebase. Ở đây mọi request đều xuất phát từ một dòng trong file này.</para>
    /// </summary>
    public sealed class FGNativeAdsRouter
    {
        public static FGNativeAdsRouter Instance => FGSingleton<FGNativeAdsRouter>.sharedInstance;

        private const string Network = "google_admob";

        /// <summary>Chu kỳ tick của refresh timer / dò quay máy / watchdog pause.</summary>
        private const float TickSeconds = 0.5f;

        /// <summary>
        /// Debounce quay máy. Unity báo kích thước mới ngay nhưng animation quay chưa xong, và user
        /// lật qua lật lại thì đây là thứ chặn 3-4 request liên tiếp.
        /// </summary>
        private const float RotateSettleSeconds = 0.4f;

        /// <summary>
        /// Chốt an toàn cho pause: <c>AdClosed</c> không bao giờ tới (native crash, Activity bị kill
        /// giữa lúc show) thì game kẹt ở <c>timeScale = 0</c> — bug chết game.
        /// </summary>
        private const float PauseWatchdogSeconds = 300f;

        // ─── Trạng thái một vị trí ─────────────────────────────────────────

        private sealed class Slot
        {
            public FGNativeEntry Entry;
            public bool IsFullscreen;

            /// <summary>
            /// Tên group trong config — khoá chọn ad unit và khoá gửi xuống AAR. KHÔNG phải nhãn
            /// tracking, xem <see cref="Placement"/>.
            /// </summary>
            public string Pos;

            /// <summary>
            /// Nhãn tracking của lần show gần nhất, đi vào param <c>location</c>. Tách khỏi
            /// <see cref="Pos"/> đúng như inter/appOpen: đổi nhãn báo cáo không được làm ad nhảy
            /// sang vị trí khác.
            ///
            /// <para>Mặc định bằng <see cref="Pos"/>. Trước 4.0.0 native gửi thẳng <c>Pos</c> làm
            /// <c>location</c>, nên một group phục vụ hai màn hình khác nhau thì báo cáo gộp làm
            /// một và không tách ra được.</para>
            /// </summary>
            public string Placement;

            public string LayoutResource;

            public string AdUnitId;

            public Slot Head;

            public List<Slot> Chain;

            /// <summary>Có một request đang bay do CHÍNH file này phát ra.</summary>
            public bool Loading;

            public float LoadStartedAt;
            public int RetryAttempt;
            public bool RetryScheduled;

            public bool Showing;
            public float ShownAt;

            /// <summary>Spec của lần Show gần nhất — cần để show lại sau khi thay ad.</summary>
            public FGNativeDisplaySpec LastSpec;

            /// <summary>Đang trong vòng thay ad do SDK khởi động (refresh / quay máy).</summary>
            public bool Replacing;

            /// <summary>Mốc realtime tới lần refresh kế. <c>0</c> = không có refresh đang chạy.</summary>
            public float RefreshAt;

            /// <summary>Chỉ fullscreen. Luôn được gọi đúng MỘT lần cho mỗi lần Show.</summary>
            public Action OnClosed;

            public bool PausedGame;

            public float PausedAt;

            /// <summary>
            /// Trạng thái thu/mở của banner collapsible. Chỉ ghi từ <c>OnAdExpandedChanged</c> —
            /// đó là nguồn sự thật duy nhất. Đặt ban đầu theo <c>expandOnActive</c> lúc Show vì
            /// native cố tình KHÔNG bắn event cho trạng thái khởi tạo.
            /// </summary>
            public bool Expanded;

            /// <summary>
            /// Đã đếm <c>ad_impression</c> cho QUẢ AD hiện tại chưa.
            ///
            /// <para>Từ AAR <c>0.5.0-dev</c>, <c>hide()</c> KHÔNG destroy ad nữa mà trả nó về cache
            /// ⇒ <c>show()</c> lại là cùng một ad và <c>onAdImpression</c> bắn <b>lần thứ hai</b> cho
            /// <b>một</b> lần request. Đếm theo event thì số impression dư so với dashboard AdMob.
            /// Cờ này reset đúng khi có ad MỚI (<c>AdLoaded</c> với <c>fromCache = false</c>).</para>
            /// <para>Chỉ gửi khi CẢ hai mốc của quả ad đó đã tới — xem
            /// <see cref="FGNativeAdsRouter.ReportImpression"/>.</para>
            /// </summary>
            public bool ImpressionCounted;

            /// <summary>
            /// <c>onAdImpression</c> của quả ad hiện tại đã tới chưa.
            ///
            /// <para>Tách khỏi <see cref="ImpressionCounted"/> vì <c>ad_impression</c> cần value
            /// (doanh thu) mà value chỉ có ở <c>onAdRevenue</c>. Hai callback đó AdMob KHÔNG đảm
            /// bảo thứ tự, nên phải nhớ mốc nào đã tới rồi.</para>
            /// </summary>
            public bool ImpressionSeen;

            /// <summary>Paid event của quả ad hiện tại đã tới chưa.</summary>
            public bool RevenueKnown;

            /// <summary>Chỉ đọc khi <see cref="RevenueKnown"/> — struct nên không có null để dò.</summary>
            public FGNativeAdRevenue Revenue;

            // Tham số tracking của lần show hiện tại — giữ y hệt provider MAX/AdMob.
            public string PlayMode = "";
            public double Level;
        }

        private FGAdsRuntimeConfig _config;
        private bool _initialized;

        /// <summary>
        /// Native dùng được hay không. False thì mọi hàm dưới đây là no-op có log — game không cần
        /// bọc <c>#if</c> hay try/catch ở đâu cả.
        /// </summary>
        public bool IsAvailable => _initialized;

        private readonly Dictionary<string, Slot> _slots = new Dictionary<string, Slot>(StringComparer.Ordinal);

        // ─── Pause game ────────────────────────────────────────────────────

        /// <summary>
        /// Game tự lo pause. Khác null thì SDK KHÔNG chạm <c>Time.timeScale</c>/audio, chỉ gọi hàm
        /// này với <c>true</c>/<c>false</c>. Đường đúng nếu game có pause menu riêng — hai chỗ cùng
        /// ghi <c>timeScale</c> là chỗ nào đó sẽ ghi đè chỗ kia.
        /// </summary>
        public static Action<bool> PauseHandler;

        /// <summary>
        /// Tắt tiếng game trong lúc native fullscreen hiển thị. Mặc định BẬT: native fullscreen
        /// thường là video ad, để nguyên là tiếng ad chồng lên nhạc game.
        /// </summary>
        public static bool MuteAudioWhilePaused = true;

        private readonly HashSet<string> _pauseOwners = new HashSet<string>(StringComparer.Ordinal);
        private float _savedTimeScale = 1f;
        private bool _savedAudioPause;

        // ─── Dò quay máy ───────────────────────────────────────────────────

        private bool _lastLandscape;
        private bool _haveOrientationBaseline;
        private bool _orientationDirty;
        private float _orientationDirtyAt;

        // ─── Init ──────────────────────────────────────────────────────────

        internal void Initialize(FGAdsRuntimeConfig config)
        {
            if (_initialized) return;
            _config = config;

            bool wanted = config != null && config.Providers.Contains(FGAdProvider.Native);
            if (!wanted) return;

            if (config.Raw?.formats?.native != null && !config.Raw.formats.native.enabled)
            {
                FGLogHelper.Log("[Native] formats.native.enabled = false — bỏ qua init.");
                return;
            }

            IndexEntries(config);
            if (_slots.Count == 0)
            {
                FGLogHelper.Warning("[Native] Không có entry native nào đang bật — bỏ qua init.");
                return;
            }

            if (!FGNativeJni.IsSupported)
            {
                FGLogHelper.Warning(
                    "[Native] Chỉ chạy trên build Android thật — mọi lời gọi native sẽ là no-op.");
                return;
            }

            var logLevel = Debug.isDebugBuild ? "debug" : "release";
            FGNativeJni.SetLogLevel(logLevel);

            var json = BuildConfigJson(logLevel);
            var aarVersion = FGNativeJni.NativeVersion;
            FGLogHelper.Log($"[Native] AAR version: {aarVersion} | {_slots.Count} placement.");
            WarnIfAarTooOld(aarVersion);

            Subscribe();

            if (!FGNativeJni.Initialize(json))
            {
                // Không unsubscribe: native phát -5 với placementId RỖNG NGAY TRONG lời gọi trên,
                // và callback đó là thứ duy nhất nói field nào sai.
                FGLogHelper.Error($"[Native] Initialize trả false — config không hợp lệ. Đã gửi: {json}");
                return;
            }

            _initialized = true;
            FGMainThreadDispatcher.EnqueueCoroutine(Tick());

            AutoLoadDeclared();
        }

        /// <summary>
        /// Nạp sẵn ĐÚNG những vị trí khai <c>autoLoad: true</c> trong config.
        ///
        /// <para><c>FGNativeEntry.autoLoad</c> mặc định <b>false</b>, nên không khai gì thì router
        /// vẫn không nạp gì lúc init — giữ nguyên hành vi trước 4.0.0. Lý do giữ mặc định đó: mỗi
        /// <c>pos</c> native là một vị trí VẬT LÝ mà game chủ động chọn hiện hay không, nạp sẵn cả 5
        /// vị trí lúc vào game là 5 request thật tranh băng thông đúng lúc nặng nhất, cho những ad
        /// có thể không bao giờ được show.</para>
        ///
        /// <para>Khai <c>true</c> cho vị trí chắc chắn sẽ hiện (banner màn chính) thì đổi lại lần
        /// <c>Show</c> đầu không trượt vì chưa có hàng.</para>
        /// </summary>
        private void AutoLoadDeclared()
        {
            foreach (var slot in _slots.Values)
            {
                if (slot.Head != null) continue;

                var format = slot.IsFullscreen ? FGAdFormat.NativeFullscreen : FGAdFormat.NativeInline;

                // AutoLoad() đọc cả cờ formats.native.autoLoad lẫn cờ của entry — không kiểm
                // slot.Entry.autoLoad riêng ở đây, một chỗ quyết là đủ.
                if (!_config.AutoLoad(format, slot.Pos)) continue;

                FGLogHelper.Log($"[Native] autoLoad | nạp sẵn '{slot.Pos}'.");
                Load(slot.Pos);
            }
        }

        /// <summary>
        /// Version AAR TỐI THIỂU mà SDK này gọi đúng. Bump khi bắt đầu dùng một khoá/giá trị JSON mới.
        ///
        /// <para><c>0.10.0-dev</c>: nút chevron chỉ hiện khi banner ĐANG MỞ, và
        /// <c>collapseCountdownMs</c> đếm từ lúc mở chứ không phải lúc show. Chạy AAR cũ thì nút mọc
        /// ra ngay ở trạng thái thu gọn và user tự phóng to được — đúng cái config này muốn cấm.</para>
        /// <para><c>0.9.0-dev</c>: <c>fg_bn</c> và trạng thái thu gọn của <c>fg_bn_expandable</c>
        /// dựng lại theo ảnh mẫu — hai layout đó giờ trông y hệt nhau lúc thu gọn, và
        /// <c>fg_bn_expandable</c> chuyển sang bảng màu TỐI. Không phải breaking với SDK này, nhưng
        /// chạy AAR cũ thì banner ra card SÁNG với bố cục cũ — khác hẳn cái config đang mô tả, mà
        /// không có lỗi nào báo.</para>
        /// <para><c>0.8.0-dev</c>: <c>fg_bn_expandable</c> dựng lại — bỏ <c>fg_ad_close</c>. Không
        /// phải breaking với SDK này (đang gửi <c>closeMode: none</c>).</para>
        /// <para><c>0.7.0-dev</c>: layout <c>fg_bn_expandable</c> (đổi tên từ
        /// <c>fg_bn_02_collapsible</c>) — tên cũ trả <c>-2</c> và ad đã bị destroy.</para>
        /// <para><c>0.6.0-dev</c>: <c>closeMode: "none"</c> — inline cần nó để tắt nút X.</para>
        /// </summary>
        private const string MinAarVersion = "0.10.0-dev";

        /// <summary>
        /// AAR cũ hơn <see cref="MinAarVersion"/> thì mọi <c>ShowInline</c> fail <c>-3</c> vì bản cũ
        /// không biết giá trị <c>closeMode: "none"</c> — spec parse fail là ad KHÔNG show.
        ///
        /// <para>Đây là loại lỗi không có gì báo lúc biên dịch: contract đi qua JNI bằng chuỗi JSON.
        /// So version lúc init thì lỗi hiện ra ở chỗ sửa được (đổi package), thay vì hiện thành một
        /// mã <c>-3</c> lúc show mà người đọc log phải tự suy ngược ra là AAR cũ.</para>
        ///
        /// <para>So bằng <see cref="CompareVersion"/> (parse số từng phần), KHÔNG bằng
        /// <c>CompareOrdinal</c>: so chuỗi thì <c>"0.10.0-dev" &lt; "0.9.0-dev"</c> vì <c>'1' &lt; '9'</c>
        /// — SDK sẽ chửi AAR MỚI là quá cũ, đúng chiều ngược lại. Chuỗi chỉ đúng khi mọi số một chữ
        /// số, và bộ này đã vượt mốc đó ở <c>0.10.0-dev</c>.</para>
        /// </summary>
        private static void WarnIfAarTooOld(string version)
        {
            if (string.IsNullOrEmpty(version)) return;
            if (CompareVersion(version, MinAarVersion) >= 0) return;

            FGLogHelper.Error(
                $"[Native] AAR '{version}' CŨ HƠN mức tối thiểu '{MinAarVersion}' — native inline sẽ " +
                "fail ở mọi lần Show: bản cũ không biết closeMode:\"none\" (-3) và không có layout " +
                "fg_bn_expandable (-2, kèm mất một lần load thật). " +
                "Nâng package com.funtap.global.sdk.unity.nativeadvance rồi Force Resolve lại.");
        }

        /// <summary>
        /// So hai version dạng <c>major.minor.patch[-suffix]</c> theo <b>số</b>, trả &lt;0 / 0 / &gt;0.
        ///
        /// <para>Hậu tố sau <c>'-'</c> bị bỏ qua hoàn toàn: <c>-dev</c> ở đây không mang thứ tự
        /// (không có bản "release" nào để nó đứng trước), nên xử nó theo luật pre-release của semver
        /// chỉ tạo ra một so sánh không ai dùng tới.</para>
        ///
        /// <para>Phần không parse được số thì tính là <c>0</c> — mục đích của hàm là một dòng cảnh
        /// báo, không phải cổng chặn. Ném exception vì một chuỗi version lạ sẽ giết luôn init.</para>
        /// </summary>
        private static int CompareVersion(string a, string b)
        {
            var pa = SplitVersion(a);
            var pb = SplitVersion(b);
            for (int i = 0; i < 3; i++)
            {
                if (pa[i] != pb[i]) return pa[i] < pb[i] ? -1 : 1;
            }
            return 0;
        }

        private static int[] SplitVersion(string v)
        {
            var outv = new int[3];
            if (string.IsNullOrEmpty(v)) return outv;

            int dash = v.IndexOf('-');
            if (dash >= 0) v = v.Substring(0, dash);

            var parts = v.Split('.');
            for (int i = 0; i < 3 && i < parts.Length; i++)
            {
                int n;
                if (int.TryParse(parts[i], out n)) outv[i] = n;
            }
            return outv;
        }

        private void IndexEntries(FGAdsRuntimeConfig config)
        {
            foreach (var e in config.NativeEntries(FGAdFormat.NativeFullscreen))
                AddEntry(e, true);

            foreach (var e in config.NativeEntries(FGAdFormat.NativeInline))
                AddEntry(e, false);
        }

        private void AddEntry(FGNativeEntry entry, bool isFullscreen)
        {
            if (entry == null || string.IsNullOrEmpty(entry.id)) return;

            var name = entry.group?.Trim();
            if (string.IsNullOrEmpty(name))
            {
                FGLogHelper.Error($"[Native] entry (layout '{entry.layout}') thiếu 'group' — bỏ qua.");
                return;
            }

            // Tên layout đi THẲNG xuống native, không qua bảng tra nào. Tên sai thì native trả -2
            // kèm đúng tên sai, và chỉ vị trí đó chết — xem ghi chú đầu FGConfigValidator.
            var layout = entry.layout?.Trim();
            if (string.IsNullOrEmpty(layout))
            {
                FGLogHelper.Error($"[Native] entry '{name}' thiếu 'layout' — bỏ qua.");
                return;
            }

            // Trùng tên đã bị validator chặn. Tới được đây thì giữ entry ĐẦU cho khớp với
            // FGAdsRuntimeConfig.IndexNative — hai nơi cùng dữ liệu mà khác luật là bug lệch.
            if (_slots.ContainsKey(name)) return;

            var head = new Slot
            {
                Entry = entry,
                IsFullscreen = isFullscreen,
                Pos = name,
                Placement = name,
                LayoutResource = layout,
                AdUnitId = entry.id
            };
            _slots[name] = head;

            if (entry.nextIds == null || entry.nextIds.Length == 0) return;
            if (!isFullscreen)
            {
                FGLogHelper.Warning($"[Native] '{name}': nextIds chỉ dùng cho native full màn — bỏ qua.");
                return;
            }

            head.Chain = new List<Slot> { head };
            for (int i = 0; i < entry.nextIds.Length; i++)
            {
                var unit = entry.nextIds[i]?.Trim();
                if (string.IsNullOrEmpty(unit)) continue;

                var sub = new Slot
                {
                    Entry = entry,
                    IsFullscreen = true,
                    Pos = name + "#" + (i + 1),
                    Placement = name,
                    LayoutResource = layout,
                    AdUnitId = unit,
                    Head = head
                };
                _slots[sub.Pos] = sub;
                head.Chain.Add(sub);
            }
        }

        /// <summary>
        /// Dựng JSON theo đúng contract của AAR: <c>logLevel</c>, <c>testDeviceIds</c>,
        /// <c>placements[{id, adUnitId}]</c>. Ba key, không hơn — field lạ native bỏ qua im lặng
        /// nhưng làm log native khó đọc lúc debug.
        ///
        /// <para>Dựng bằng tay chứ không qua <c>JsonUtility</c> vì <c>placements</c> là mảng object
        /// lồng và ở đây không có class nào để map.</para>
        /// </summary>
        private string BuildConfigJson(string logLevel)
        {
            var sb = new StringBuilder(256);
            sb.Append("{\"logLevel\":").Append(FGNativeJson.Str(logLevel));

            sb.Append(",\"testDeviceIds\":[");
            var devices = FGConfigController.MainConfig?.testDevices;
            if (devices != null)
                for (int i = 0; i < devices.Length; i++)
                {
                    if (i > 0) sb.Append(',');
                    sb.Append(FGNativeJson.Str(devices[i]));
                }
            sb.Append(']');

            sb.Append(",\"placements\":[");
            bool first = true;
            foreach (var kv in _slots)
            {
                if (!first) sb.Append(',');
                first = false;
                sb.Append("{\"id\":").Append(FGNativeJson.Str(kv.Key))
                  .Append(",\"adUnitId\":").Append(FGNativeJson.Str(kv.Value.AdUnitId)).Append('}');
            }
            sb.Append(']');

            sb.Append('}');
            return sb.ToString();
        }

        private void Subscribe()
        {
            FGNativeCallbacks.AdLoaded += OnAdLoaded;
            FGNativeCallbacks.AdFailed += OnAdFailed;
            FGNativeCallbacks.AdShown += OnAdShown;
            FGNativeCallbacks.AdImpression += OnAdImpression;
            FGNativeCallbacks.AdClicked += OnAdClicked;
            FGNativeCallbacks.AdClosed += OnAdClosed;
            FGNativeCallbacks.AdRevenue += OnAdRevenue;
            FGNativeCallbacks.AdExpandedChanged += OnAdExpandedChanged;
        }

        /// <summary>Gọi lúc tắt game: giữ proxy sau khi scene chết là log đầy exception vô nghĩa.</summary>
        public void Shutdown()
        {
            if (!_initialized) return;
            ForceResumeGame();
            FGNativeJni.ClearListener();

            // Bắt buộc gỡ: Shutdown đặt _initialized = false, nên một lần Initialize sau đó
            // (domain reload trong Editor, hoặc game tự init lại) sẽ Subscribe chồng lên và mọi
            // event bị đếm hai lần.
            Unsubscribe();
            _initialized = false;
        }

        private void Unsubscribe()
        {
            FGNativeCallbacks.AdLoaded -= OnAdLoaded;
            FGNativeCallbacks.AdFailed -= OnAdFailed;
            FGNativeCallbacks.AdShown -= OnAdShown;
            FGNativeCallbacks.AdImpression -= OnAdImpression;
            FGNativeCallbacks.AdClicked -= OnAdClicked;
            FGNativeCallbacks.AdClosed -= OnAdClosed;
            FGNativeCallbacks.AdRevenue -= OnAdRevenue;
            FGNativeCallbacks.AdExpandedChanged -= OnAdExpandedChanged;
        }

        // ─── API ───────────────────────────────────────────────────────────

        /// <summary>
        /// Nạp ad cho một vị trí.
        ///
        /// <para><b>Phải hỏi <c>isReady</c> trước.</b> Gọi <c>load()</c> lúc native đang READY thì
        /// nó không request mới NHƯNG vẫn bắn lại <c>onAdLoaded</c> — không chặn ở đây là event
        /// <c>ad_request</c> bị đếm dư. Và gọi lúc đang LOADING thì native im lặng hoàn toàn: không
        /// request thứ hai, không event nào, nên <c>Loading</c> ở đây là thứ duy nhất biết còn một
        /// request đang bay.</para>
        /// </summary>
        public void Load(string group)
        {
            // Đã mua Remove Ads thì không tiêu request nào nữa. Chặn ở Load phủ luôn autoLoad lúc
            // init và vòng thay ad của inline — cả hai đều đi qua đây.
            if (FGInternalData.IsRemoveAds) return;

            if (!TryGet(group, out var slot)) return;
            if (slot.Chain == null)
            {
                LoadOne(slot);
                return;
            }
            foreach (var m in slot.Chain) LoadOne(m);
        }

        private void LoadOne(Slot slot)
        {
            if (slot.Loading) return;
            if (FGNativeJni.IsReady(slot.Pos)) return;

            slot.Loading = true;
            slot.LoadStartedAt = Time.realtimeSinceStartup;
            FGLogHelper.Log($"[Native] Load | group:{slot.Pos} | unit:{slot.AdUnitId}");
            FGNativeJni.Load(slot.Pos);
        }

        public bool IsReady(string group)
        {
            if (!TryGet(group, out var slot)) return false;
            if (slot.Chain == null) return FGNativeJni.IsReady(group);
            foreach (var m in slot.Chain)
                if (FGNativeJni.IsReady(m.Pos)) return true;
            return false;
        }

        /// <summary>
        /// Native full màn — thay inter/appOpen. <paramref name="onClosed"/> LUÔN được gọi, kể cả
        /// khi chưa có ad: không thì game đứng ở màn chuyển cảnh chờ một callback không bao giờ tới.
        ///
        /// <para><paramref name="group"/> chọn vị trí + ad unit, <paramref name="placement"/> chỉ đi
        /// vào tracking — cùng luật với <c>ShowInterstitial</c>. Bỏ trống placement thì dùng chính
        /// tên group, đúng bằng hành vi trước 4.0.0.</para>
        /// </summary>
        public void ShowFullscreen(string group, string playMode = "", double level = 0,
            string placement = "", Action onClosed = null)
        {
            // Remove Ads phải chặn ở ĐÂY, không phải để game tự nhớ. Native là format duy nhất từng
            // bỏ sót cờ này, nghĩa là khách trả tiền vẫn ăn quảng cáo.
            // Vẫn gọi onClosed: hợp đồng "onClosed LUÔN chạy" không có ngoại lệ nào.
            if (FGInternalData.IsRemoveAds)
            {
                onClosed?.Invoke();
                return;
            }

            if (!TryGet(group, out var slot) || !slot.IsFullscreen || slot.Head != null)
            {
                FGLogHelper.Warning($"[Native] '{group}' không phải native full màn — bỏ qua.");
                onClosed?.Invoke();
                return;
            }

            var chain = slot.Chain ?? new List<Slot> { slot };
            var ready = new List<Slot>();
            foreach (var m in chain)
            {
                m.PlayMode = playMode ?? "";
                m.Level = level;
                m.Placement = ResolvePlacement(group, placement);
                if (FGNativeJni.IsReady(m.Pos)) ready.Add(m);
            }

            if (ready.Count == 0)
            {
                FGLogHelper.Log($"[Native] '{group}' chưa sẵn sàng — nạp và bỏ qua lần show này.");
                LogAdDisplay(slot, false, "not_ready", 0d);
                Load(group);
                onClosed?.Invoke();
                return;
            }

            var entry = slot.Entry;
            var spec = FGNativeDisplaySpec.Fill(slot.LayoutResource);
            // Manual + countdown: nút X ẩn closeDelaySeconds giây rồi hiện, không tự đóng. Đúng
            // hành vi của một interstitial thật.
            spec.CloseMode = FGNativeCloseMode.Manual;
            spec.CloseCountdownMs = Math.Max(0, entry.closeDelaySeconds) * 1000L;
            spec.PauseGame = true;
            spec.CloseOnClick = entry.closeOnClick;
            spec.CloseLocked = entry.dimCloseButton ? FGNativeCloseLocked.Dim : FGNativeCloseLocked.Hide;
            if (slot.Chain != null)
            {
                spec.Sequence = ready.ConvertAll(m => m.Pos).ToArray();
                spec.SequenceIndex = 0;
                spec.AutoNextMs = Math.Max(0, entry.autoNextSeconds) * 1000L;
            }

            slot.OnClosed = onClosed;

            // Chặn AppOpen y như inter/rewarded. Click vào native full màn là mở trình duyệt /
            // CH Play → app xuống nền → lúc quay lại game bắn OnApplicationPause(false) và gọi
            // ShowAppOpen, đè một AppOpen lên chính quả native đang mở. Cờ này để provider bỏ qua;
            // ResetAOAction ở OnAdClosed nhả ra sau 4s.
            FGSDK.openAppAction = FGSDK.OpenAppAction.Ads;

            if (ready.Count < chain.Count) Load(group);

            Show(ready[0], spec);
        }

        /// <summary>
        /// Native inline — thay banner/mrec. Không có nút tắt; tự thay ad theo chu kỳ.
        /// <paramref name="group"/> chọn vị trí, <paramref name="placement"/> chỉ để tracking.
        /// </summary>
        public void ShowInline(string group, string playMode = "", double level = 0,
            string placement = "")
        {
            if (FGInternalData.IsRemoveAds) return;

            if (!TryGet(group, out var slot) || slot.IsFullscreen)
            {
                FGLogHelper.Warning($"[Native] '{group}' không phải native inline — bỏ qua.");
                return;
            }

            slot.PlayMode = playMode ?? "";
            slot.Level = level;
            slot.Placement = ResolvePlacement(group, placement);

            if (!FGNativeJni.IsReady(group))
            {
                FGLogHelper.Log($"[Native] '{group}' chưa sẵn sàng — nạp và bỏ qua lần show này.");
                LogAdDisplay(slot, false, "not_ready", 0d);
                Load(group);
                return;
            }

            Show(slot, BuildInlineSpec(slot));
        }

        private FGNativeDisplaySpec BuildInlineSpec(Slot slot)
        {
            var entry = slot.Entry;

            // heightMode do CONFIG quyết, không suy từ tên layout: khai heightFraction nghĩa là
            // "cao theo tỉ lệ màn" (họ MREC), để trống là "cao theo nội dung" (họ banner).
            var spec = entry.UsesHeightFraction
                ? FGNativeDisplaySpec.Fraction(slot.LayoutResource, entry.heightFraction)
                : FGNativeDisplaySpec.Wrap(slot.LayoutResource);

            spec.Anchor = ParseAnchor(entry.position, entry.UsesHeightFraction
                ? FGNativeAnchor.Center
                : FGNativeAnchor.Bottom);

            // Inline KHÔNG có nút X. Vòng đời của banner/MREC do game quyết bằng Show/Hide, nên một
            // nút X là đường thoát ngoài ý muốn: user bấm là mất ad ở vị trí game đang định giữ, mà
            // SDK thì chỉ biết qua AdClosed sau khi việc đã rồi.
            //
            // Phải gửi closeMode=none TƯỜNG MINH chứ không bỏ trống. Mặc định của native là
            // manual + closeCountdownMs=0, mà countdown 0 thì CountdownCtl finish gần như tức thì ⇒
            // nút X hiện LUÔN với mọi layout có fg_ad_close (fg_mrec, fg_bn_expandable).
            // Chỉ fg_bn là không có view đó nên bỏ trống mới vô hại — ba layout không giống nhau.
            //
            // Và tuyệt đối không hoãn nút X bằng closeCountdownMs lớn — bẫy đã dính một lần:
            // CountdownCtl ghi số giây còn lại vào fg_ad_countdown NGAY TỪ TICK ĐẦU, ceil(4.6e18/1000)
            // ép sang Int bão hoà thành Int.MAX_VALUE ⇒ ad đeo vĩnh viễn nhãn "2147483647". Không
            // mã lỗi, không log, chỉ thấy trên device.
            spec.CloseMode = FGNativeCloseMode.None;

            if (entry.collapsible)
            {
                spec.Collapsible = true;
                spec.ExpandOnActive = entry.expandOnActive;
                spec.CollapseCountdownMs = Math.Max(0, entry.collapseDelaySeconds) * 1000L;
            }

            return spec;
        }

        private void Show(Slot slot, FGNativeDisplaySpec spec)
        {
            slot.LastSpec = spec;
            FGLogHelper.Log($"[Native] Show | pos:{slot.Pos} | spec:{spec}");
            FGNativeJni.Show(slot.Pos, spec.ToJson());
        }

        public void Hide(string group)
        {
            if (!TryGet(group, out var slot)) return;
            slot.RefreshAt = 0f;
            slot.Replacing = false;
            FGNativeJni.Hide(group);
        }

        /// <summary>
        /// Gỡ mọi native đang hiện. Gọi lúc người chơi mua Remove Ads: guard ở Show chỉ chặn lần
        /// SAU, còn quả banner đang nằm trên màn hình thì phải tự gỡ.
        ///
        /// <para>Fullscreen được <c>ReleaseShow</c> tường minh chứ không chờ <c>AdClosed</c> từ
        /// native: gỡ bằng <c>hide()</c> có thể không sinh event nào, mà thiếu nó thì
        /// <c>onClosed</c> không chạy và <c>Time.timeScale</c> kẹt ở 0 — game đứng hình ngay sau
        /// khi trả tiền. Gọi thừa vô hại: <c>ReleaseShow</c> xoá callback trước khi invoke và
        /// <c>ReleasePause</c> tự chặn theo cờ <c>PausedGame</c>.</para>
        /// </summary>
        public void HideAll()
        {
            foreach (var slot in _slots.Values)
            {
                slot.RefreshAt = 0f;
                slot.Replacing = false;
                FGNativeJni.Hide(slot.Pos);

                if (slot.IsFullscreen && slot.Showing) EndShowIfLast(slot);
            }
        }

        /// <summary>
        /// Thu/mở banner collapsible đang hiện. <b>Là ĐẶT trạng thái, không phải toggle.</b>
        ///
        /// <para>Trạng thái này chỉ sống tới lần <c>Show</c> kế tiếp: mỗi lần show dựng lại spec từ
        /// config nên nó quay về <c>expandOnActive</c>. Xem <see cref="IsExpanded"/> để đọc trạng
        /// thái thật — nó đi theo event <c>onAdExpandedChanged</c> của native, đúng cả khi user tự
        /// bấm chevron, nên đừng giữ một bản sao ở phía game.</para>
        /// </summary>
        public void SetExpanded(string group, bool expanded)
        {
            if (!TryGet(group, out var slot)) return;

            // Chỉ hỏi config, không tra tên layout. Layout không hỗ trợ thì native log warning
            // rồi bỏ qua — nó tự biết layout nào có fg_ad_expand_panel, mình thì phải chép lại.
            if (!slot.Entry.collapsible)
            {
                FGLogHelper.Warning($"[Native] '{group}' không khai collapsible trong config — bỏ qua SetExpanded.");
                return;
            }

            FGNativeJni.SetExpanded(group, expanded);
        }

        /// <summary>
        /// Banner collapsible đang mở hay đang thu. Đi theo event <c>onAdExpandedChanged</c> nên
        /// đúng cả khi user tự bấm chevron.
        /// </summary>
        public bool IsExpanded(string group) => TryGet(group, out var slot) && slot.Expanded;

        /// <summary>Ad Inspector của AdMob. Chỉ mở được trên test device.</summary>
        public void OpenAdInspector() => FGNativeJni.OpenAdInspector();

        // ─── Callback từ AAR ───────────────────────────────────────────────

        private void OnAdLoaded(string pos, string adUnitId, bool fromCache)
        {
            if (!TryGet(pos, out var slot)) return;

            slot.Loading = false;

            if (fromCache)
            {
                // load() gọi lúc state đã READY: native không bắn request nào, chỉ phát lại cho lời
                // gọi đó khỏi treo. Đếm vào ad_request là dư — nó không có request thật phía sau.
                FGLogHelper.Log($"[Native] AdLoaded (fromCache) | pos:{pos} — không đếm ad_request.");
            }
            else
            {
                var secs = Time.realtimeSinceStartup - slot.LoadStartedAt;
                LogAdRequest(slot, true, "success", Math.Round(secs, 2), slot.RetryAttempt + 1);
                slot.RetryAttempt = 0;

                // Ad MỚI ⇒ mở lại quyền đếm impression. Chỉ ở nhánh này: fromCache = true nghĩa là
                // vẫn quả ad cũ trong cache, reset ở đó là cho phép đếm nó lần thứ hai.
                slot.ImpressionCounted = false;
                slot.ImpressionSeen = false;
                slot.RevenueKnown = false;

                FGLogHelper.Log($"[Native] AdLoaded | pos:{pos} | unit:{adUnitId} | {secs:F2}s");
            }

            // Vòng thay ad: Load xong thì Show lại bằng ĐÚNG spec của lần Show trước. Cố tình KHÔNG
            // Hide/Destroy trước — native cho show() lúc đang SHOWING và tự đóng ad cũ rồi thay, nên
            // ad trên màn không biến mất trong lúc chờ, và load fail thì ad cũ VẪN CÒN.
            if (slot.Replacing && slot.LastSpec != null)
                Show(slot, slot.LastSpec);
        }

        private void OnAdFailed(string pos, string adUnitId, FGNativeAdError err)
        {
            // placementId rỗng = config sai lúc initialize, không thuộc pos nào.
            if (string.IsNullOrEmpty(pos))
            {
                FGLogHelper.Error($"[Native] Config không hợp lệ | {err}");
                return;
            }

            if (!TryGet(pos, out var slot)) return;

            var reason = Reason(err);
            FGLogHelper.Error($"[Native] Failed | pos:{pos} | unit:{adUnitId} | {err} | reason:{reason}");

            if (err.IsDisplayError)
            {
                // Lỗi lúc SHOW. Ad có thể còn nguyên trong cache (-3, -7) hoặc đã bị huỷ (-2, -6),
                // nhưng phía game thì như nhau: không có gì hiện ra và luồng phải chạy tiếp.
                LogAdDisplay(slot, false, reason, 0d);
                slot.Replacing = false;
                EndShowIfLast(slot);
                return;
            }

            if (err.IsConfigError)
            {
                // hide/destroy/openAdInspector gọi khi chưa init, hoặc placement không khai. Không
                // phải một lần xin ad ⇒ đếm vào ad_request là bóp fill rate bằng thứ không liên quan.
                slot.Loading = false;
                slot.Replacing = false;
                return;
            }

            // Phase rỗng = AAR cũ hơn 0.2.0-dev. Coi như load: đó là nhánh đông nhất, và đếm dư ở
            // ad_request thì nhìn thấy được, còn đếm thiếu thì im lặng.
            if (string.IsNullOrEmpty(err.Phase))
                FGLogHelper.Warning($"[Native] errorJson không có 'phase' — AAR cũ hơn 0.2.0-dev? | pos:{pos}");

            slot.Loading = false;
            slot.Replacing = false;

            var secs = Time.realtimeSinceStartup - slot.LoadStartedAt;
            LogAdRequest(slot, false, reason, Math.Round(secs, 2), slot.RetryAttempt + 1);

            ScheduleRetry(slot, err);
        }

        /// <summary>
        /// Banner collapsible vừa thu/mở. Bắn cho CẢ user bấm chevron lẫn <c>SetExpanded</c> của
        /// SDK, phân biệt bằng <paramref name="source"/> — nên chỗ này là nguồn sự thật duy nhất về
        /// trạng thái, đừng giữ bản sao ở đâu khác.
        ///
        /// <para>Không bắn cho trạng thái ban đầu lúc Show (biết từ <c>expandOnActive</c> trong
        /// config) và không bắn cho no-op.</para>
        /// </summary>
        private void OnAdExpandedChanged(string pos, bool expanded, string source)
        {
            if (!TryGet(pos, out var slot)) return;

            slot.Expanded = expanded;
            FGLogHelper.Log($"[Native] ExpandedChanged | pos:{pos} | expanded:{expanded} | source:{source}");

            // Chỉ đếm lượt user chủ động: tỉ lệ này là con số quyết định có nên dùng
            // fg_bn_expandable thay fg_bn hay không. Lượt "api" là của chính SDK.
            if (source != "user") return;

            var param = BaseParams(slot, Network);
            param["expanded"] = expanded ? "true" : "false";
            FGSDK.Instance?.LogEvent(FGConstValue.AdExpandChanged, param, FGEvent.ProviderType.Firebase);
        }

        private void OnAdShown(string pos)
        {
            if (!TryGet(pos, out var slot)) return;

            slot.Showing = true;
            slot.ShownAt = Time.realtimeSinceStartup;
            slot.Replacing = false;

            LogAdDisplay(slot, true, "success", 0d);
            FGLogHelper.Log($"[Native] Shown | pos:{pos}");

            if (slot.LastSpec != null && slot.LastSpec.PauseGame) AcquirePause(slot.Head ?? slot);

            // Native KHÔNG bắn AdExpandedChanged cho trạng thái ban đầu (nó chưa phải một lần
            // "đổi", và bắn ở đó thì event tới trước cả AdShown). Nên mốc đầu lấy từ spec mình gửi.
            if (slot.LastSpec != null && slot.LastSpec.Collapsible)
                slot.Expanded = slot.LastSpec.ExpandOnActive;

            // Refresh chỉ có nghĩa với inline. Đặt cho fullscreen là thay ad giữa lúc user đang xem.
            if (!slot.IsFullscreen && slot.Entry.reloadSeconds > 0)
                slot.RefreshAt = Time.realtimeSinceStartup + slot.Entry.reloadSeconds;

            EnsureOrientationBaseline();
        }

        private void OnAdImpression(string pos)
        {
            if (!TryGet(pos, out var slot)) return;

            // Impression thứ hai của CÙNG một quả ad. Xảy ra khi game Hide rồi Show lại: từ AAR
            // 0.5.0-dev hide() giữ ad trong cache nên show() lại không tốn request, nhưng native
            // vẫn bind lại view và onAdImpression bắn tiếp. Một request = một impression, nên lần
            // thứ hai trở đi chỉ log để dò, không gửi lên analytics.
            if (slot.ImpressionCounted)
            {
                FGLogHelper.Log(
                    $"[Native] Impression lặp (cùng ad, do Hide→Show) | pos:{pos} — không đếm.");
                return;
            }

            slot.ImpressionSeen = true;

            // Paid event chưa tới thì HOÃN: gửi bây giờ là gửi một ad_impression không có value, và
            // đó đúng là lỗi native_inline/native_fullscreen thiếu doanh thu trên dashboard.
            // OnAdRevenue sẽ gửi khi nó tới.
            if (!slot.RevenueKnown)
            {
                FGLogHelper.Log($"[Native] Impression | pos:{pos} — chờ paid event để lấy value.");
                return;
            }

            ReportImpression(slot);
        }

        /// <summary>
        /// Gửi <c>ad_impression</c> cho quả ad hiện tại. Gọi từ CẢ <c>OnAdImpression</c> lẫn
        /// <c>OnAdRevenue</c> — bên nào tới sau thì bên đó gửi, vì event cần cả hai mốc:
        ///
        /// <list type="bullet">
        /// <item><c>onAdImpression</c> — mốc AdMob tính tiền, tức mốc được đếm. <c>onAdShown</c>
        /// chỉ nghĩa là "đã addView", đếm ở đó là lệch với dashboard.</item>
        /// <item><c>onAdRevenue</c> — <c>value</c> + <c>currency</c>. Thiếu hai param này thì
        /// <c>ad_impression</c> không vào được biểu đồ doanh thu ads của Firebase, và native biến
        /// mất khỏi báo cáo trong khi inter/reward vẫn có.</item>
        /// </list>
        ///
        /// <para>Thứ tự hai callback đó AdMob không đảm bảo, nên không chọn được một chỗ cố định.
        /// Provider MAX/AdMob gửi thẳng từ callback revenue được vì ở đó revenue VÀ impression là
        /// cùng một callback.</para>
        /// </summary>
        private void ReportImpression(Slot slot)
        {
            if (slot.ImpressionCounted) return;
            slot.ImpressionCounted = true;

            var rev = slot.Revenue;
            var currency = string.IsNullOrEmpty(rev.CurrencyCode) ? "USD" : rev.CurrencyCode;

            var param = BaseParams(slot, ResolveNetwork(rev));
            param["value"] = rev.AdValue;
            param["currency"] = currency;
            param["precision_type"] = rev.PrecisionType;

            FGSDK.Instance?.LogEvent(FGConstValue.AdImpression, param, FGEvent.ProviderType.Firebase);

            FGLogHelper.Log($"[Native] Impression | pos:{slot.Pos} | unit:{slot.AdUnitId}" +
                            $" | {rev.AdValue:F10} {currency}");
        }

        /// <summary>Adapter thật sự fill mới là <c>ad_network</c> đúng; rỗng thì lùi về AdMob.</summary>
        private static string ResolveNetwork(FGNativeAdRevenue rev) =>
            string.IsNullOrEmpty(rev.MediationAdapterName) ? Network : rev.MediationAdapterName;

        private void OnAdClicked(string pos)
        {
            if (!TryGet(pos, out var slot)) return;

            FGSDK.Instance?.LogEvent(FGConstValue.AdClick, BaseParams(slot, Network),
                FGEvent.ProviderType.Firebase);

            FGLogHelper.Log($"[Native] Clicked | pos:{pos}");
        }

        private void OnAdClosed(string pos)
        {
            if (!TryGet(pos, out var slot)) return;

            if (slot.Replacing)
            {
                // AdClosed của ad CŨ trong vòng thay ad. Không phải user đóng ⇒ không đếm
                // ad_completed, không nhả pause, không kích reload-sau-đóng.
                FGLogHelper.Log($"[Native] AdClosed (thay ad) | pos:{pos}");
                return;
            }

            var shownSecs = slot.Showing ? Time.realtimeSinceStartup - slot.ShownAt : 0d;
            LogAdCompleted(slot, true, Math.Round(shownSecs, 2));
            FGLogHelper.Log($"[Native] Closed | pos:{pos} | {shownSecs:F2}s");

            // Impression đã tới mà paid event thì không: ad_impression của quả này KHÔNG được gửi.
            // Im lặng ở đây là native tụt impression trên dashboard mà không ai biết vì sao.
            if (slot.ImpressionSeen && !slot.RevenueKnown)
                FGLogHelper.Warning(
                    $"[Native] Paid event không tới | pos:{pos} | unit:{slot.AdUnitId}" +
                    " — ad_impression bị bỏ vì không có value.");

            if (!EndShowIfLast(slot)) return;

            // Ad bị destroy khi đóng (nó ra khỏi cache) → phải Load lại, không tái dùng được.
            var head = slot.Head ?? slot;
            if (head.IsFullscreen && head.Entry.reloadAfterClose) Load(head.Pos);
        }

        private bool EndShowIfLast(Slot slot)
        {
            slot.Showing = false;
            var head = slot.Head ?? slot;
            if (head.Chain != null)
                foreach (var m in head.Chain)
                    if (m.Showing) return false;

            ReleaseShow(head);
            return true;
        }

        private void OnAdRevenue(string pos, FGNativeAdRevenue rev)
        {
            if (!TryGet(pos, out var slot)) return;

            slot.Revenue = rev;
            slot.RevenueKnown = true;

            var network = ResolveNetwork(rev);
            var revenue = rev.AdValue;
            var currency = string.IsNullOrEmpty(rev.CurrencyCode) ? "USD" : rev.CurrencyCode;

            FGLogHelper.Log(
                $"[Native] Revenue | pos:{pos} | unit:{slot.AdUnitId} | {revenue:F10} {currency} | adapter:{network}");

            // Paid event tới SAU onAdImpression là đường thường gặp — ad_impression đang chờ ở đó.
            if (slot.ImpressionSeen) ReportImpression(slot);

            var param = BaseParams(slot, network);
            param["value"] = revenue;
            param["currency"] = currency;
            param["precision_type"] = rev.PrecisionType;

#if APPSFLYER_SDK_ENABLE
            // ROI360. Native ads trước đây KHÔNG gửi cái này — doanh thu native không lên AppsFlyer
            // trong khi Firebase vẫn có, đúng loại lệch chỉ lộ ra khi đối soát hai dashboard.
            var additionalParams = new Dictionary<string, string>
            {
                { "ad_type", slot.IsFullscreen ? FGConstValue.NativeFullscreen : FGConstValue.NativeInline },
                { "ad_unit", slot.AdUnitId },
            };
            var logRevenue = new AppsFlyerSDK.AFAdRevenueData(
                Network, AppsFlyerSDK.MediationNetwork.GoogleAdMob, currency, revenue);
            AppsFlyerSDK.AppsFlyer.logAdRevenue(logRevenue, additionalParams);
            FGLogHelper.TrackingLog(
                $"[Appsflyer] logAdRevenue called for {(slot.IsFullscreen ? FGConstValue.NativeFullscreen : FGConstValue.NativeInline)}" +
                $" | adUnit:{slot.AdUnitId} | network:{network} | revenue:{revenue}");
#endif

            FGSDK.Instance?.LogEvent(FGConstValue.AdRevenue, param, FGEvent.ProviderType.Firebase);
        }

        // ─── Retry ─────────────────────────────────────────────────────────

        /// <summary>
        /// Chỉ retry lỗi CỦA ADMOB. Mã âm là lỗi tích hợp (sai layout, sai spec, gọi trước init) —
        /// thử lại sẽ ra đúng lỗi đó, chỉ tốn request và làm log rối.
        /// </summary>
        private void ScheduleRetry(Slot slot, FGNativeAdError err)
        {
            if (!IsRetryable(err)) return;
            if (slot.RetryScheduled) return;

            var behavior = _config?.Raw?.behavior;
            int maxAttempts = behavior?.retryMaxAttempts ?? 6;
            if (slot.RetryAttempt >= maxAttempts)
            {
                FGLogHelper.Warning($"[Native] '{slot.Pos}' hết {maxAttempts} lần retry — dừng.");
                return;
            }

            int baseSecs = Math.Max(1, behavior?.retryBaseSeconds ?? 4);
            int maxSecs = Math.Max(baseSecs, behavior?.retryMaxSeconds ?? 64);
            // 1 << n tràn ở n = 31; chặn số mũ trước khi dịch bit.
            int shift = Math.Min(slot.RetryAttempt, 16);
            float delay = Math.Min(baseSecs * (1 << shift), maxSecs);

            slot.RetryAttempt++;
            slot.RetryScheduled = true;
            FGLogHelper.Log($"[Native] Retry '{slot.Pos}' sau {delay}s (lần {slot.RetryAttempt}/{maxAttempts}).");
            FGMainThreadDispatcher.EnqueueCoroutine(RetryAfter(slot, delay));
        }

        private IEnumerator RetryAfter(Slot slot, float delay)
        {
            // Realtime: native fullscreen đặt timeScale = 0, WaitForSeconds sẽ đứng suốt lúc ad hiện.
            yield return new WaitForSecondsRealtime(delay);
            slot.RetryScheduled = false;
            Load(slot.Pos);
        }

        /// <summary>
        /// Đọc <c>source</c> chứ không so <c>Code &gt; 0</c>: AdMob <c>ERROR_CODE_INTERNAL_ERROR</c>
        /// là <b>0</b>, trùng giá trị mặc định lúc parse hỏng, nên quy ước "âm = lib, dương = AdMob"
        /// không phủ được số 0. <c>source</c> là hợp đồng; <c>domain</c> là chuỗi GMA quyết.
        /// </summary>
        private static bool IsRetryable(FGNativeAdError err) => err.IsFromAdMob;

        /// <summary>Từ điển reason dùng chung với provider MAX/AdMob — dashboard mới gộp được.</summary>
        private static string Reason(FGNativeAdError err)
        {
            switch (err.Code)
            {
                case FGNativeErrorCode.NotInitialized: return "not_initialized";
                case FGNativeErrorCode.LayoutNotFound: return "layout_not_found";
                case FGNativeErrorCode.BadSpec: return "bad_spec";
                case FGNativeErrorCode.UnknownPlacement: return "unknown_placement";
                case FGNativeErrorCode.ConfigInvalid: return "config";
                case FGNativeErrorCode.NoWindow: return "no_window";
                case FGNativeErrorCode.NoAdReady: return "not_ready";
                case FGNativeErrorCode.Internal: return "lib_internal";

                // Mã dương đi thẳng từ GMA — xem LoadAdError.ERROR_CODE_*.
                // 0 vừa là ERROR_CODE_INTERNAL_ERROR của GMA vừa là giá trị mặc định lúc parse
                // hỏng ⇒ phải hỏi 'source' mới biết là cái nào.
                case 0: return err.IsFromAdMob ? "internal" : "unknown";
                case 1: return "config";
                case 2: return "network";
                case 3: return "no_fill";
                default: return "unknown";
            }
        }

        // ─── Tick: refresh · quay máy · watchdog pause ─────────────────────

        private IEnumerator Tick()
        {
            var wait = new WaitForSecondsRealtime(TickSeconds);
            while (_initialized)
            {
                yield return wait;

                var now = Time.realtimeSinceStartup;
                TickRefresh(now);
                TickOrientation(now);
                TickPauseWatchdog(now);
            }
        }

        private void TickRefresh(float now)
        {
            foreach (var slot in _slots.Values)
            {
                if (!slot.Showing || slot.RefreshAt <= 0f || now < slot.RefreshAt) continue;
                RequestReplace(slot, "refresh");
            }
        }

        /// <summary>
        /// Quay máy KHÔNG sinh callback nào từ native — nó tự tính lại kích thước/vị trí window
        /// nhưng không bắn event. Không poll thì không ai biết.
        ///
        /// <para>Chỉ thay ad cho layout CÓ bản <c>layout-land/</c>: mỗi lần quay tốn một request
        /// thật, và <c>Mrec02</c> dùng chung một bố cục cho cả hai chiều nên reload cho nó là tốn
        /// request mà không được gì.</para>
        /// </summary>
        private void TickOrientation(float now)
        {
            // Kích thước thật, không dùng Screen.orientation: nó trả về orientation được YÊU CẦU và
            // có thể là AutoRotation, không phải chiều màn đang thật sự hiển thị.
            bool landscape = Screen.width > Screen.height;

            if (!_haveOrientationBaseline) return;

            if (landscape != _lastLandscape)
            {
                _lastLandscape = landscape;
                _orientationDirty = true;
                _orientationDirtyAt = now;
                return;
            }

            if (!_orientationDirty || now - _orientationDirtyAt < RotateSettleSeconds) return;
            _orientationDirty = false;

            foreach (var slot in _slots.Values)
            {
                if (!slot.Showing) continue;
                if (!slot.Entry.reloadOnRotate) continue;
                RequestReplace(slot, landscape ? "rotate_landscape" : "rotate_portrait");
            }
        }

        /// <summary>Mốc so chiều màn phải lấy lúc có ad đầu tiên, không phải lúc init: giữa hai thời điểm đó máy có thể đã quay.</summary>
        private void EnsureOrientationBaseline()
        {
            if (_haveOrientationBaseline) return;
            _lastLandscape = Screen.width > Screen.height;
            _haveOrientationBaseline = true;
        }

        private void TickPauseWatchdog(float now)
        {
            if (_pauseOwners.Count == 0) return;

            foreach (var slot in _slots.Values)
            {
                if (!slot.PausedGame || now - slot.PausedAt < PauseWatchdogSeconds) continue;

                FGLogHelper.Error(
                    $"[Native] Watchdog: '{slot.Pos}' pause quá {PauseWatchdogSeconds}s mà không có AdClosed — tự resume.");
                ReleaseShow(slot);
                return;
            }
        }

        /// <summary>
        /// Xin thay ad cho một vị trí đang hiện: <c>Load</c> → <c>AdLoaded</c> → <c>Show</c> lại
        /// bằng đúng spec cũ.
        ///
        /// <para>Hẹn lại mốc refresh NGAY, không đợi <c>AdShown</c>: load lỗi thì cũng đừng bắn lại
        /// request mỗi tick.</para>
        /// </summary>
        private void RequestReplace(Slot slot, string reason)
        {
            if (slot.Replacing || slot.LastSpec == null) return;

            if (slot.RefreshAt > 0f && !slot.IsFullscreen && slot.Entry.reloadSeconds > 0)
                slot.RefreshAt = Time.realtimeSinceStartup + slot.Entry.reloadSeconds;

            FGLogHelper.Log($"[Native] Thay ad '{slot.Pos}' — {reason}.");
            slot.Replacing = true;

            // Đã có ad mới sẵn trong cache thì Show thẳng; Load lúc READY chỉ tổ bắn lại onAdLoaded.
            if (FGNativeJni.IsReady(slot.Pos))
            {
                Show(slot, slot.LastSpec);
                return;
            }

            if (slot.Loading) return; // request đang bay — AdLoaded tới sẽ tự Show vì Replacing = true.
            Load(slot.Pos);
        }

        // ─── Pause game ────────────────────────────────────────────────────

        private void AcquirePause(Slot slot)
        {
            if (slot.PausedGame) return;
            slot.PausedGame = true;
            slot.PausedAt = Time.realtimeSinceStartup;

            if (!_pauseOwners.Add(slot.Pos) || _pauseOwners.Count != 1) return;

            if (PauseHandler != null)
            {
                PauseHandler.Invoke(true);
                return;
            }

            // Lưu giá trị cũ rồi trả lại ĐÚNG giá trị đó — hardcode 1f là phá game đang chạy slow-mo.
            _savedTimeScale = Time.timeScale;
            Time.timeScale = 0f;

            if (MuteAudioWhilePaused && slot.IsFullscreen)
            {
                _savedAudioPause = AudioListener.pause;
                AudioListener.pause = true;
            }
        }

        private void ReleasePause(Slot slot)
        {
            if (!slot.PausedGame) return;
            slot.PausedGame = false;

            if (!_pauseOwners.Remove(slot.Pos) || _pauseOwners.Count != 0) return;

            if (PauseHandler != null)
            {
                PauseHandler.Invoke(false);
                return;
            }

            Time.timeScale = _savedTimeScale;
            if (MuteAudioWhilePaused) AudioListener.pause = _savedAudioPause;
        }

        /// <summary>Nhả vô điều kiện. Gọi khi tắt game nếu muốn chắc chắn không kẹt <c>timeScale = 0</c>.</summary>
        public void ForceResumeGame()
        {
            foreach (var slot in _slots.Values) slot.PausedGame = false;
            if (_pauseOwners.Count == 0) return;
            _pauseOwners.Clear();

            if (PauseHandler != null)
            {
                PauseHandler.Invoke(false);
                return;
            }

            Time.timeScale = _savedTimeScale;
            if (MuteAudioWhilePaused) AudioListener.pause = _savedAudioPause;
        }

        /// <summary>
        /// Dọn trạng thái một lần show: nhả pause, tắt refresh, gọi <c>OnClosed</c> ĐÚNG MỘT LẦN.
        ///
        /// <para>Xoá callback trước khi gọi, không sau: handler của game hay gọi ngay
        /// <c>ShowNativeInter</c> lượt kế trong chính callback đó, và lúc ấy <c>slot.OnClosed</c>
        /// phải là callback MỚI chứ không bị dòng dọn dẹp phía sau xoá mất.</para>
        /// </summary>
        private void ReleaseShow(Slot slot)
        {
            ReleasePause(slot);
            slot.Showing = false;
            slot.RefreshAt = 0f;

            // Nhả cờ chặn AppOpen mà ShowFullscreen đã đặt. Đặt ở ĐÂY chứ không ở OnAdClosed:
            // ReleaseShow là cửa duy nhất của "một lượt fullscreen kết thúc" — user bấm X, lỗi
            // display, hay watchdog cứu pause treo đều đi qua đây. Bỏ sót một nhánh là cờ kẹt ở
            // Ads vĩnh viễn và AppOpen im luôn cả phiên.
            // ResetAOAction còn đợi thêm 4s mới về NONE — khoảng đó nuốt nốt cú resume sinh ra khi
            // user bấm ad, sang trình duyệt rồi quay lại game.
            if (slot.IsFullscreen) FGEvent.Ads.ResetAOAction?.Invoke();

            var cb = slot.OnClosed;
            slot.OnClosed = null;
            cb?.Invoke();
        }

        // ─── Tracking ──────────────────────────────────────────────────────
        //
        // Cùng bộ event và cùng tên param với provider MAX/AdMob — native là một nguồn doanh thu
        // nữa, không phải một hệ thống báo cáo riêng. Lệch tên một param là lệch cả biểu đồ gộp.

        private Dictionary<string, object> BaseParams(Slot slot, string network)
        {
            return new Dictionary<string, object>
            {
                { "play_mode", slot.PlayMode },
                { "level", slot.Level },
                { "ad_platform", FGConstValue.admob_sdk },
                { "ad_network", network },
                { FGConstValue.AdFormat, slot.IsFullscreen ? FGConstValue.NativeFullscreen : FGConstValue.NativeInline },
                { "location", string.IsNullOrEmpty(slot.Placement) ? slot.Pos : slot.Placement },
                { "ad_unit_name", slot.AdUnitId },
                { FGConstValue.AdUnitId, slot.AdUnitId },
            };
        }

        private void LogAdRequest(Slot slot, bool success, string reason, double value, int requestCount)
        {
            var param = BaseParams(slot, Network);
            param["success"] = success ? "true" : "false";
            param["reason"] = reason?.ToLower() ?? "unknown";
            param["value"] = value;
            param["request_count"] = requestCount;
            param["unit_id"] = slot.AdUnitId;

            FGSDK.Instance?.LogEvent(FGConstValue.AdRequest, param, FGEvent.ProviderType.Firebase);
        }

        private void LogAdDisplay(Slot slot, bool success, string reason, double value)
        {
            var param = BaseParams(slot, Network);
            param["success"] = success ? "true" : "false";
            param["reason"] = reason?.ToLower() ?? "unknown";
            param["value"] = value;

            FGSDK.Instance?.LogEvent(FGConstValue.AdDisplay, param, FGEvent.ProviderType.Firebase);
        }

        private void LogAdCompleted(Slot slot, bool success, double value)
        {
            var param = BaseParams(slot, Network);
            param["success"] = success ? "true" : "false";
            param["value"] = value;

            FGSDK.Instance?.LogEvent(FGConstValue.AdCompleted, param, FGEvent.ProviderType.Firebase);
        }

        // ─── Helpers ───────────────────────────────────────────────────────

        /// <summary>
        /// Tra slot theo tên GROUP. Không khớp là <c>false</c> — native KHÔNG fallback về group đầu
        /// như inter/appOpen, vì mỗi group native là một vị trí vật lý trên màn hình.
        ///
        /// <para>Các handler callback bên dưới nhận tham số tên <c>pos</c>: đó là
        /// <c>placementId</c> mà AAR gửi lên, và giá trị của nó chính là tên group. Không phải
        /// <c>placement</c> của tracking — cái đó nằm ở <see cref="Slot.Placement"/>.</para>
        /// </summary>
        /// <summary>Bỏ trống placement thì tracking dùng chính tên group — hành vi trước 4.0.0.</summary>
        private static string ResolvePlacement(string group, string placement) =>
            string.IsNullOrWhiteSpace(placement) ? group : placement;

        private bool TryGet(string group, out Slot slot)
        {
            slot = null;
            if (string.IsNullOrEmpty(group)) return false;
            return _slots.TryGetValue(group, out slot);
        }

        private static FGNativeAnchor ParseAnchor(string name, FGNativeAnchor fallback)
        {
            if (string.IsNullOrEmpty(name)) return fallback;
            switch (name.Trim().ToLowerInvariant())
            {
                case "top": return FGNativeAnchor.Top;
                case "bottom": return FGNativeAnchor.Bottom;
                case "center": return FGNativeAnchor.Center;
                default: return fallback;
            }
        }

    }
}
