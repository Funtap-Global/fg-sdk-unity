using System;
using System.Collections.Generic;
using FunGlobalSDK.Config;
using FunGlobalSDK.Public.Define.Editor;
using UnityEditor;
using UnityEngine;

namespace FunGlobalSDK.Public.Editor
{
    /// <summary>
    /// Bảng <c>pos → ad unit</c> của config ads v2, kèm kết quả validate.
    ///
    /// <para>Lý do tồn tại: từ v2, <c>placement</c> vừa là param tracking vừa là KHOÁ ĐỊNH TUYẾN.
    /// Gõ sai chính tả trước kia chỉ làm bẩn báo cáo, giờ là mất ads. Con đường rẻ nhất để bắt lỗi
    /// đó là nhìn thấy cả bảng cùng lúc, trước khi build.</para>
    ///
    /// <para>Tab chỉ ĐỌC. Sửa config vẫn là sửa file JSON — thêm một đường ghi nữa thì hai đường
    /// sẽ lệch nhau, và bản trong file mới là bản chạy thật.</para>
    /// </summary>
    public class FGAdsConfigTab
    {
        private Vector2 _scroll;
        private bool _showIssues = true;

        public void OnGUI()
        {
            if (GUILayout.Button("Reload fg_ads_config.json", GUILayout.Height(22)))
            {
                FGAdsConfigController.InvalidateCache();
                FGConfigController.InvalidateCache();
            }

            DrawTestAdsSwitch();

            EditorGUILayout.Space();

            if (!FGAdsConfigController.Exists())
            {
                EditorGUILayout.HelpBox(
                    "Chưa có Assets/Resources/fg_ads_config.json.\n\n" +
                    "SDK đang chạy bằng fg_main_config.json (v1) nâng cấp tại chỗ. " +
                    "Dùng menu FGSDK/Config/Migrate v1 → v2 để chuyển hẳn — đường v1 sẽ bị bỏ ở 3.4.0.",
                    MessageType.Warning);
                return;
            }

            var config = FGAdsConfigController.Config;
            DrawValidation();

            if (config == null)
            {
                EditorGUILayout.HelpBox("Không parse được config — xem lỗi ở trên.", MessageType.Error);
                return;
            }

            _scroll = EditorGUILayout.BeginScrollView(_scroll);

            DrawProviders(config);
            EditorGUILayout.Space();
            DrawMax(config);
            EditorGUILayout.Space();
            DrawAdmobPositions(config, "AdMob — Interstitial", config.Raw.admob?.interstitial);
            DrawAdmobPositions(config, "AdMob — App Open", config.Raw.admob?.appOpen);
            EditorGUILayout.Space();
            DrawNative(config);

            EditorGUILayout.EndScrollView();
        }

        // ─── Ad TEST ───────────────────────────────────────────────────────

        /// <summary>
        /// Công tắc <c>FG_TEST_ADS</c>. Đây là ngoại lệ DUY NHẤT của luật "tab này chỉ đọc": nó
        /// không ghi vào <c>fg_ads_config.json</c> mà ghi vào Player Settings, nên vẫn giữ đúng
        /// nguyên tắc "config JSON có một đường ghi duy nhất là sửa file tay".
        ///
        /// <para>Vẽ ngay dưới nút Reload, TRƯỚC bảng id: bật cờ này là cả bảng bên dưới đổi sang
        /// test id. Đặt cuối tab thì người đọc thấy bảng toàn id lạ trước khi thấy lý do.</para>
        /// </summary>
        private static void DrawTestAdsSwitch()
        {
            var on = FGTestAdsDefine.IsEnabled;

            var color = GUI.backgroundColor;
            if (on) GUI.backgroundColor = new Color(1f, 0.55f, 0.45f);

            if (GUILayout.Button(
                    on ? "■  ĐANG DÙNG AD TEST — bấm để tắt" : "Dùng ad TEST của AdMob",
                    GUILayout.Height(22)))
            {
                FGTestAdsDefine.Toggle();
                // Không InvalidateCache: symbol chỉ có tác dụng sau khi Unity biên dịch lại, mà
                // recompile tự làm mới mọi thứ. Xoá cache ngay bây giờ chỉ nạp lại config bằng
                // đúng code cũ rồi hiện ra số liệu sai một nhịp.
            }

            GUI.backgroundColor = color;

            if (!on) return;

            EditorGUILayout.HelpBox(
                "FG_TEST_ADS đang BẬT cho build target hiện tại.\n\n" +
                "• Mọi ad unit AdMob (inter · rewarded · banner · mrec · appOpen · native) chạy bằng " +
                "test id của Google — bảng bên dưới hiện id test, không phải id thật trong file.\n" +
                "• App id và toàn bộ MAX GIỮ NGUYÊN. MAX đứng trước AdMob trong 'providers' thì " +
                "MAX vẫn thắng waterfall và mày sẽ không thấy ad test — đảo thứ tự providers, hoặc " +
                "tạm bỏ 'max', khi cần soi riêng AdMob.\n" +
                "• Symbol là per-platform: đổi build target là phải bật lại.\n\n" +
                "TẮT trước khi build phát hành. Không có gì tự tắt hộ.",
                MessageType.Warning);
        }

        // ─── Validate ──────────────────────────────────────────────────────

        private void DrawValidation()
        {
            var result = FGAdsConfigController.Validation;
            if (result == null || result.Issues.Count == 0)
            {
                EditorGUILayout.HelpBox("Config hợp lệ.", MessageType.Info);
                return;
            }

            var blocking = result.HasBlocking;
            EditorGUILayout.HelpBox(
                blocking
                    ? $"{result.Issues.Count} vấn đề, trong đó có lỗi CHẶN — ads sẽ không init."
                    : $"{result.WarningCount} cảnh báo.",
                blocking ? MessageType.Error : MessageType.Warning);

            _showIssues = EditorGUILayout.Foldout(_showIssues, "Chi tiết", true);
            if (!_showIssues) return;

            EditorGUI.indentLevel++;
            foreach (var issue in result.Issues)
            {
                var color = GUI.color;
                GUI.color = issue.Level == FGConfigIssueLevel.Blocking
                    ? new Color(1f, 0.45f, 0.4f)
                    : new Color(1f, 0.85f, 0.4f);
                // Message dài và tự xuống dòng, nên cột phải phải là wordWrappedLabel — TwoColumn
                // dùng label thường sẽ cắt cụt câu giải thích, đúng thứ người đọc cần nhất ở đây.
                EditorGUILayout.BeginHorizontal();
                EditorGUILayout.LabelField(new GUIContent($"• {issue.Path}", issue.Path),
                    GUILayout.Width(NameColumnWidth));

                var indent = EditorGUI.indentLevel;
                EditorGUI.indentLevel = 0;
                EditorGUILayout.LabelField(issue.Message, EditorStyles.wordWrappedLabel);
                EditorGUI.indentLevel = indent;

                EditorGUILayout.EndHorizontal();
                GUI.color = color;
            }

            EditorGUI.indentLevel--;
        }

        // ─── Sections ──────────────────────────────────────────────────────

        private static void DrawProviders(FGAdsRuntimeConfig config)
        {
            EditorGUILayout.LabelField("Providers (thứ tự = thứ tự thử)", EditorStyles.boldLabel);
            EditorGUI.indentLevel++;

            TwoColumn("android", Join(config.Raw.providers?.android));
            TwoColumn("ios", Join(config.Raw.providers?.ios));

            var maxOnly = config.Raw.maxOnlyCountries;
            if (maxOnly != null && maxOnly.Length > 0)
                TwoColumn("maxOnlyCountries", Join(maxOnly) + "  → chỉ còn 'max' ở các nước này");

            EditorGUI.indentLevel--;
        }

        private static void DrawMax(FGAdsRuntimeConfig config)
        {
            EditorGUILayout.LabelField("MAX — 1 ad unit / format", EditorStyles.boldLabel);
            EditorGUI.indentLevel++;

            TableHeader(
                new Col("Format", NameColumnWidth),
                new Col("Android", 260f),
                new Col("iOS", 200f),
                new Col("Ghi chú", 0f));

            var m = config.Raw.max;
            int i = 0;
            i = MaxFormatRows(i, "interstitial", m?.interstitial, m?.interstitialFloors,
                config.IsFormatEnabled(FGAdFormat.Interstitial));
            i = MaxFormatRows(i, "rewarded", m?.rewarded, m?.rewardedFloors,
                config.IsFormatEnabled(FGAdFormat.Rewarded));
            Row(i++, "banner", m?.banner, config.IsFormatEnabled(FGAdFormat.Banner));
            Row(i++, "mrec", m?.mrec, config.IsFormatEnabled(FGAdFormat.MRec));
            Row(i, "appOpen", m?.appOpen, config.IsFormatEnabled(FGAdFormat.AppOpen));

            EditorGUI.indentLevel--;
        }

        // ─── Bảng ──────────────────────────────────────────────────────────
        //
        // Vì sao không dùng LabelField(label, value) hai tham số: overload đó lấy bề rộng cột trái
        // từ EditorGUIUtility.labelWidth — mặc định ~150px — và tên nào dài hơn thì TRÀN ĐÈ lên cột
        // giá trị. Tên group do người dùng đặt nên không có trần độ dài; "native_test_banner_collap"
        // là 25 ký tự và đã đè rồi.
        //
        // Cột cố định + kẻ dòng + nền so le: dóng được hàng thì mắt so hai entry cạnh nhau mà không
        // phải đọc từng chữ. Đây là thứ duy nhất bảng này cần làm — nó chỉ để ĐỌC, không sửa.

        private const float NameColumnWidth = 210f;

        private static readonly Color HeaderBg = new Color(1f, 1f, 1f, 0.09f);
        private static readonly Color RowAltBg = new Color(1f, 1f, 1f, 0.035f);
        private static readonly Color GridLine = new Color(0f, 0f, 0f, 0.35f);

        /// <summary>Bề rộng cột. <c>&lt;= 0</c> là co giãn theo phần còn lại của cửa sổ.</summary>
        private struct Col
        {
            public string Title;
            public float Width;

            public Col(string title, float width)
            {
                Title = title;
                Width = width;
            }
        }

        /// <summary>Cột của bảng đang vẽ. Đặt ở <see cref="TableHeader"/>, đọc ở <see cref="TableRow"/>.</summary>
        private static Col[] _cols;

        private static GUILayoutOption[] ColOpts(Col c) =>
            c.Width > 0f
                ? new[] { GUILayout.Width(c.Width) }
                : new[] { GUILayout.ExpandWidth(true) };

        private static void TableHeader(params Col[] cols)
        {
            _cols = cols;

            var rect = EditorGUILayout.BeginHorizontal();
            if (Event.current.type == EventType.Repaint)
            {
                EditorGUI.DrawRect(rect, HeaderBg);
                EditorGUI.DrawRect(new Rect(rect.x, rect.yMax - 1f, rect.width, 1f), GridLine);
            }

            BeginCells();
            foreach (var c in cols)
                EditorGUILayout.LabelField(c.Title, EditorStyles.miniBoldLabel, ColOpts(c));
            EndCells();

            EditorGUILayout.EndHorizontal();
        }

        private static void TableRow(int index, params string[] cells)
        {
            var rect = EditorGUILayout.BeginHorizontal();
            if (Event.current.type == EventType.Repaint && index % 2 == 1)
                EditorGUI.DrawRect(rect, RowAltBg);

            BeginCells();
            for (int i = 0; i < cells.Length && i < _cols.Length; i++)
            {
                var text = cells[i] ?? "";
                // Tooltip giữ nguyên văn: ô bị cắt vì cột hẹp vẫn đọc được bằng cách rê chuột.
                EditorGUILayout.LabelField(new GUIContent(text, text), EditorStyles.miniLabel, ColOpts(_cols[i]));
            }
            EndCells();

            EditorGUILayout.EndHorizontal();
        }

        // indentLevel chỉ áp cho control ĐẦU của một hàng ngang, nên để nguyên là cột 1 thụt còn
        // các cột sau thì không — bảng lệch ngay hàng đầu. Tự chừa lề bằng Space rồi tắt indent.
        private static void BeginCells()
        {
            GUILayout.Space(EditorGUI.indentLevel * 15f);
            _savedIndent = EditorGUI.indentLevel;
            EditorGUI.indentLevel = 0;
        }

        private static void EndCells() => EditorGUI.indentLevel = _savedIndent;

        private static int _savedIndent;

        private static void TwoColumn(string name, string value)
        {
            EditorGUILayout.BeginHorizontal();
            BeginCells();
            EditorGUILayout.LabelField(new GUIContent(name, name), GUILayout.Width(NameColumnWidth));
            EditorGUILayout.LabelField(new GUIContent(value, value));
            EndCells();
            EditorGUILayout.EndHorizontal();
        }

        /// <summary>
        /// Vẽ một format của MAX: hoặc MỘT hàng unit phẳng, hoặc n hàng tầng giá sàn.
        ///
        /// <para>Khai tầng thì unit phẳng KHÔNG được vẽ — lúc chạy nó không được đọc, hiện lên chỉ
        /// làm người mở tab tưởng nó còn tác dụng rồi đi sửa nhầm chỗ.</para>
        /// </summary>
        private static int MaxFormatRows(int index, string label, FGSimpleUnit flat, FGMaxFloorUnit[] floors,
            bool formatEnabled)
        {
            if (floors == null || floors.Length == 0)
            {
                Row(index++, label, flat, formatEnabled);
                return index;
            }

            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            for (int k = 0; k < floors.Length; k++)
            {
                var f = floors[k];
                var name = (f?.floor ?? "").Trim();
                var android = f?.android ?? "";
                var ios = f?.ios ?? "";

                var missing = formatEnabled && string.IsNullOrWhiteSpace(android) && string.IsNullOrWhiteSpace(ios);
                var duplicated = !string.IsNullOrEmpty(name) && !seen.Add(name);

                var color = GUI.color;
                if (!formatEnabled) GUI.color = new Color(0.6f, 0.6f, 0.6f);
                else if (duplicated || missing) GUI.color = new Color(1f, 0.45f, 0.4f);

                var note = !formatEnabled ? "format tắt"
                    : duplicated ? "← trùng tên tầng"
                    : missing ? "← thiếu id, bị bỏ qua"
                    : $"tầng {k + 1}/{floors.Length}";

                var cell = $"{label} · {(string.IsNullOrEmpty(name) ? "(chưa đặt tên)" : name)}";
                TableRow(index++, cell, Show(android), Show(ios), note);

                GUI.color = color;
            }

            return index;
        }


        private static void Row(int index, string label, FGSimpleUnit unit, bool formatEnabled)
        {
            var android = unit?.android ?? "";
            var ios = unit?.ios ?? "";
            var missing = formatEnabled && string.IsNullOrWhiteSpace(android) && string.IsNullOrWhiteSpace(ios);

            var color = GUI.color;
            if (!formatEnabled) GUI.color = new Color(0.6f, 0.6f, 0.6f);
            else if (missing) GUI.color = new Color(1f, 0.45f, 0.4f);

            var note = !formatEnabled ? "format tắt" : missing ? "← thiếu id" : "";
            TableRow(index, label, Show(android), Show(ios), note);

            GUI.color = color;
        }

        private static void DrawAdmobPositions(FGAdsRuntimeConfig config, string title, FGPositionEntry[] entries)
        {
            EditorGUILayout.LabelField(title, EditorStyles.boldLabel);
            EditorGUI.indentLevel++;

            if (entries == null || entries.Length == 0)
            {
                EditorGUILayout.LabelField("(không có entry nào)");
                EditorGUI.indentLevel--;
                return;
            }

            TableHeader(
                new Col("Group", NameColumnWidth),
                new Col("Android", 260f),
                new Col("iOS", 200f),
                new Col("Ghi chú", 0f));

            // Trùng tên = lỗi chặn ở validator; tô ở đây để thấy ngay entry nào đụng entry nào.
            var seen = new HashSet<string>();
            var first = true;
            var index = 0;

            foreach (var e in entries)
            {
                if (e == null) continue;

                var nameMissing = string.IsNullOrWhiteSpace(e.group);
                var duplicated = !nameMissing && !seen.Add(e.group);
                var idMissing = e.enabled && string.IsNullOrWhiteSpace(e.android) && string.IsNullOrWhiteSpace(e.ios);

                var color = GUI.color;
                if (duplicated || idMissing || nameMissing) GUI.color = new Color(1f, 0.45f, 0.4f);
                else if (!e.enabled) GUI.color = new Color(0.6f, 0.6f, 0.6f);

                // Entry đầu là nơi mọi lời gọi sai tên / không truyền tên rơi về — đánh dấu để
                // người sửa config biết entry nào đang gánh phần đó.
                var note = nameMissing ? "← thiếu group"
                    : duplicated ? "← group trùng"
                    : idMissing ? "← thiếu id"
                    : !e.enabled ? "tắt"
                    : first ? "mặc định" : "";

                // Nối thêm chứ không thay: một entry vừa là mặc định vừa tắt tự-nạp-lại là cấu hình
                // đáng ngờ nhất trong đám này — group gánh mọi lời gọi sai tên mà chỉ phục vụ được
                // một lần. Giấu một trong hai nhãn là giấu đúng chỗ cần thấy.
                if (e.enabled && e.autoLoad) note = Append(note, "nạp sẵn");
                if (e.enabled && !e.autoReloadAfterClose) note = Append(note, "không tự nạp lại");

                TableRow(index++, Show(e.group), Show(e.android), Show(e.ios), note);

                GUI.color = color;
                first = false;
            }

            EditorGUI.indentLevel--;
        }

        private static void DrawNative(FGAdsRuntimeConfig config)
        {
            EditorGUILayout.LabelField("Native advance (Android only)", EditorStyles.boldLabel);
            EditorGUI.indentLevel++;

            var native = config.Raw.admob?.native;
            if (native == null)
            {
                EditorGUILayout.LabelField("(không có khối admob.native)");
                EditorGUI.indentLevel--;
                return;
            }

            DrawNativeArray("fullscreen — thay inter/appOpen", native.fullscreen, true);
            DrawNativeArray("inline — thay banner/mrec", native.inline, false);

            EditorGUI.indentLevel--;
        }

        private static void DrawNativeArray(string title, FGNativeEntry[] entries, bool isFullscreen)
        {
            EditorGUILayout.LabelField(title, EditorStyles.miniBoldLabel);
            EditorGUI.indentLevel++;

            if (entries == null || entries.Length == 0)
            {
                EditorGUILayout.LabelField("(không có entry nào)");
                EditorGUI.indentLevel--;
                return;
            }

            TableHeader(
                new Col("Group", NameColumnWidth),
                new Col("Layout", 150f),
                new Col("Hành vi", 300f),
                new Col("Ad unit", 250f),
                new Col("Ghi chú", 0f));

            var index = 0;

            foreach (var e in entries)
            {
                if (e == null) continue;

                // Chỉ kiểm rỗng. Tên layout không đối chiếu với danh sách nào — SDK không giữ danh
                // sách layout của AAR nữa, xem ghi chú đầu FGConfigValidator.
                var layoutOk = !string.IsNullOrWhiteSpace(e.layout);
                var nameOk = !string.IsNullOrWhiteSpace(e.group);
                var idMissing = e.enabled && string.IsNullOrWhiteSpace(e.id);

                var color = GUI.color;
                if (!layoutOk || !nameOk || idMissing) GUI.color = new Color(1f, 0.45f, 0.4f);
                else if (!e.enabled) GUI.color = new Color(0.6f, 0.6f, 0.6f);

                var behavior = isFullscreen
                    ? $"close {e.closeDelaySeconds}s" +
                      (e.reloadAfterClose ? ", nạp lại sau khi đóng" : "")
                    : $"{Show(e.position)}, reload {e.reloadSeconds}s" +
                      (e.UsesHeightFraction ? $", cao {e.heightFraction:0.##} màn" : ", cao theo nội dung") +
                      (e.reloadOnRotate ? ", nạp lại khi quay máy" : "");

                var note = !nameOk ? "← thiếu group"
                    : !layoutOk ? "← thiếu layout"
                    : idMissing ? "← thiếu id"
                    : !e.enabled ? "tắt" : "";

                if (e.enabled && e.autoLoad) note = Append(note, "nạp sẵn");

                TableRow(index++, Show(e.group), Show(e.layout), behavior, Show(e.id), note);

                GUI.color = color;
            }

            EditorGUI.indentLevel--;
        }

        // ─── Helpers ───────────────────────────────────────────────────────

        private static string Join(string[] values) =>
            values == null || values.Length == 0 ? "(rỗng)" : string.Join(", ", values);

        private static string Show(string value) =>
            string.IsNullOrWhiteSpace(value) ? "—" : value;

        /// <summary>Nối nhãn vào ô Ghi chú, tự đặt dấu phân cách khi ô đã có chữ.</summary>
        private static string Append(string note, string extra) =>
            string.IsNullOrEmpty(note) ? extra : note + " · " + extra;
    }
}
