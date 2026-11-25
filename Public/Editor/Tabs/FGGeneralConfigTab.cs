using System;
using System.Collections.Generic;
using System.Linq;
using FunGlobalSDK.Config;
using FunGlobalSDK.Public.Define.Editor;
using UnityEditor;
using UnityEngine;

namespace FunGlobalSDK.Public.Editor
{
    internal class FGGeneralConfigTab
    {
        private Vector2 _scrollPos;

        // Full install-status map (includes version comparison).
        private Dictionary<string, FGSDKInstallStatus> _statusMap;
        // Legacy bool map (used by InstallAll / RemoveAll).
        private Dictionary<string, bool> _installMap;

        private double _lastRefreshTime = -99;
        private const double RefreshInterval = 3.0;

        // Colours
        private static readonly Color ColInstalled    = new Color(0.40f, 0.85f, 0.40f);
        private static readonly Color ColNotInstalled = new Color(0.85f, 0.85f, 0.35f);
        private static readonly Color ColUpdateNeeded = new Color(0.95f, 0.65f, 0.20f);
        private static readonly Color ColSyncNeeded   = new Color(0.60f, 0.70f, 0.95f);
        private static readonly Color ColInstallBtn   = new Color(0.50f, 0.90f, 0.50f);
        private static readonly Color ColRemoveBtn    = new Color(0.95f, 0.45f, 0.45f);
        private static readonly Color ColUpdateBtn    = new Color(0.95f, 0.70f, 0.20f);
        private static readonly Color ColSyncBtn      = new Color(0.55f, 0.75f, 0.95f);

        /// <summary>
        /// Không nhận <c>FGMainConfig</c> nữa: từ 4.0.0 tab này không đọc gì từ config. Nó báo cáo
        /// trạng thái cài đặt của project, mà nguồn sự thật của việc đó là chính project.
        /// </summary>
        internal void OnGUI()
        {
            RefreshIfNeeded();

            _scrollPos = EditorGUILayout.BeginScrollView(_scrollPos);

            EditorGUILayout.Space();

            // ── Module của FGSDK ─────────────────────────────────────────────
            // Trước 4.0.0 tab này chỉ vẽ ThirdParties, nên mọi entry Kind = Module thêm vào catalog
            // đều không hiện ở đâu cả — thêm bao nhiêu cũng như không.
            //
            var modules = FGSDKDependencyCatalog.Modules;
            if (modules != null && modules.Count > 0)
            {
                DrawSection("FGSDK Modules", modules, showHeaderButtons: false);
                EditorGUILayout.Space();
            }

            // ── Third-Party SDKs ─────────────────────────────────────────────
            // Hiện TOÀN BỘ catalog. 4.0.0 bỏ enabledPackages nên không còn bộ lọc theo config —
            // và đó là hướng đúng: tab này báo cáo "cái gì đã cài trong project", một sự thật nằm
            // trên máy. Lọc nó bằng một mảng trên server thì SDK đã cài mà không có tên trong mảng
            // sẽ biến mất khỏi danh sách, trong khi nó vẫn đang được biên dịch vào build.
            DrawSection("Third-Party SDKs", FGSDKDependencyCatalog.ThirdParties, showHeaderButtons: true);

            EditorGUILayout.EndScrollView();
        }

        // ─────────────────────────────────────────────────────────────────────

        private void DrawSection(string title,
                                 IEnumerable<FGSDKDependencyDefinition> entries,
                                 bool showHeaderButtons)
        {
            EditorGUILayout.BeginVertical(EditorStyles.helpBox);

            // ── Header row: title (left) + action buttons (right) ────────────
            EditorGUILayout.BeginHorizontal();
            EditorGUILayout.LabelField(title, EditorStyles.boldLabel);
            GUILayout.FlexibleSpace();

            if (showHeaderButtons)
            {
                // Pre-compute availability for each batch button.
                // Folder check is deliberately avoided here (Install uses type/file detection).
                FGSDKInstallStatus GetSt(string id) =>
                    _statusMap != null && _statusMap.TryGetValue(id, out var st)
                        ? st
                        : FGSDKInstallStatus.NotInstalled;

                bool busy            = FGSDKInstaller.IsBusy;
                bool anyNotInstalled = entries.Any(e => GetSt(e.Id) == FGSDKInstallStatus.NotInstalled);
                bool anyUpdateNeeded = entries.Any(e => GetSt(e.Id) == FGSDKInstallStatus.UpdateAvailable);
                bool anySyncNeeded   = entries.Any(e => GetSt(e.Id) == FGSDKInstallStatus.SyncRequired);
                bool anyInstalled    = entries.Any(e => GetSt(e.Id) != FGSDKInstallStatus.NotInstalled);
                int cachedPackages   = FGSDKInstaller.GetCachedPackageCount();

                var prev = GUI.color;               

                GUI.color = ColUpdateBtn;
                using (new EditorGUI.DisabledGroupScope(busy || !anyUpdateNeeded))
                {
                    if (GUILayout.Button("Update All", GUILayout.Width(90), GUILayout.Height(20)))
                    {
                        if (EditorUtility.DisplayDialog(
                                "Update All",
                                "Re-install all SDKs whose installed version is below the required version?",
                                "Update All", "Cancel"))
                        {
                            FGSDKInstaller.UpdateAll(entries, _statusMap);
                        }
                    }
                }

                GUI.color = ColSyncBtn;
                using (new EditorGUI.DisabledGroupScope(busy || !anySyncNeeded))
                {
                    if (GUILayout.Button("Sync All", GUILayout.Width(80), GUILayout.Height(20)))
                    {
                        if (EditorUtility.DisplayDialog(
                                "Sync All",
                                "Downgrade all SDKs whose installed version is above the required version?",
                                "Sync All", "Cancel"))
                        {
                            FGSDKInstaller.SyncAll(entries, _statusMap);
                        }
                    }
                }

                GUI.color = ColInstallBtn;
                using (new EditorGUI.DisabledGroupScope(busy || !anyNotInstalled))
                {
                    if (GUILayout.Button("Install All", GUILayout.Width(90), GUILayout.Height(20)))
                    {
                        if (EditorUtility.DisplayDialog(
                                "Install All",
                                "Install all not-yet-installed third-party SDKs?",
                                "Install All", "Cancel"))
                        {
                            FGSDKInstaller.InstallAll(entries, _installMap);
                        }
                    }
                }

                GUI.color = ColRemoveBtn;
                using (new EditorGUI.DisabledGroupScope(busy || !anyInstalled))
                {
                    if (GUILayout.Button("Remove All", GUILayout.Width(90), GUILayout.Height(20)))
                    {
                        if (EditorUtility.DisplayDialog(
                                "Remove All",
                                "Remove all installed third-party SDKs from the project?",
                                "Remove All", "Cancel"))
                        {
                            FGSDKInstaller.RemoveAll(entries, _installMap);
                            Refresh();
                        }
                    }
                }

                GUI.color = prev;

                using (new EditorGUI.DisabledGroupScope(busy || cachedPackages == 0))
                {
                    if (GUILayout.Button($"Clear Cache ({cachedPackages})", GUILayout.Width(110), GUILayout.Height(20)))
                    {
                        if (EditorUtility.DisplayDialog(
                                "Clear Download Cache",
                                $"Delete {cachedPackages} cached downloaded package(s) from the FGSDK temp cache?",
                                "Clear Cache", "Cancel"))
                        {
                            FGSDKInstaller.ClearDownloadedPackageCache();
                        }
                    }
                }

                // Refresh is always enabled — never depends on busy or install state.
                // if (GUILayout.Button("Refresh", GUILayout.Width(70), GUILayout.Height(20)))
                //     Refresh();
            }

            EditorGUILayout.EndHorizontal();
            EditorGUILayout.Space();

            foreach (var def in entries)
            {
                DrawSdkRow(def);
                EditorGUILayout.Space(2);
            }

            EditorGUILayout.EndVertical();
        }

        private void DrawSdkRow(FGSDKDependencyDefinition def)
        {
            var status = _statusMap != null && _statusMap.TryGetValue(def.Id, out var s)
                ? s
                : FGSDKInstallStatus.NotInstalled;

            bool installed = status != FGSDKInstallStatus.NotInstalled;

            EditorGUILayout.BeginVertical("box");

            // Row 1 ── name | status badge | source badge | version info | action buttons ──
            EditorGUILayout.BeginHorizontal();

            EditorGUILayout.LabelField(
                def.DisplayName ?? def.Id,
                EditorStyles.boldLabel,
                GUILayout.Width(150));

            // Status badge
            var prev = GUI.color;
            GUI.color = StatusBadgeColor(status);
            GUILayout.Label(StatusBadgeText(status), EditorStyles.miniLabel, GUILayout.Width(118));
            GUI.color = prev;

            // Source badge
            GUI.color = SourceBadgeColor(def.InstallSource);
            GUILayout.Label(SourceBadge(def.InstallSource), EditorStyles.miniLabel, GUILayout.Width(46));
            GUI.color = prev;

            // Version đang cài — hiện KHÔNG phụ thuộc RequiredVersion.
            // Trước đây cả khối version nằm trong `if (RequiredVersion != null)`, nên package không
            // khai required (đúng cho module đang ở dải 0.0.x) thì không bao giờ thấy mình đang
            // chạy bản nào — mà đó lại là thứ cần biết nhất lúc test.
            if (installed)
            {
                var currentVersion = FGSDKDependencyDetector.GetInstalledVersion(def);
                GUI.color = VersionBadgeColor(status);
                GUILayout.Label(
                    currentVersion != null ? $"current: {currentVersion}" : "current: ?",
                    EditorStyles.miniLabel, GUILayout.Width(120));
                GUI.color = prev;
            }

            if (!string.IsNullOrWhiteSpace(def.RequiredVersion))
            {
                GUI.color = new Color(0.75f, 0.75f, 1.00f);
                GUILayout.Label($"required: {def.RequiredVersion}", EditorStyles.miniLabel, GUILayout.Width(120));
                GUI.color = prev;
            }

            GUILayout.FlexibleSpace();

            // Action buttons
            using (new EditorGUI.DisabledGroupScope(FGSDKInstaller.IsBusy))
            {
                DrawActionButtons(def, status);
            }

            EditorGUILayout.EndHorizontal();

            // Row 2 ── chọn version (chỉ package UPM)
            if (def.InstallSource == FGSDKInstallSource.UPM &&
                !string.IsNullOrWhiteSpace(def.UpmPackageName))
                DrawUpmVersionRow(def);

            // Row 3 ── description (optional)
            if (!string.IsNullOrWhiteSpace(def.Description))
            {
                EditorGUI.indentLevel++;
                EditorGUILayout.LabelField(def.Description, EditorStyles.miniLabel);
                EditorGUI.indentLevel--;
            }

            EditorGUILayout.EndVertical();
        }

        /// <summary>Version đang được chọn trong dropdown, theo từng package.</summary>
        private readonly Dictionary<string, int> _versionPick = new Dictionary<string, int>();

        /// <summary>
        /// Fetch danh sách version từ registry + dropdown chọn bản cụ thể.
        ///
        /// <para>Fetch là thao tác TAY chứ không tự chạy: mỗi lần là một request mạng, mà OnGUI
        /// chạy nhiều lần mỗi giây — tự động sẽ làm Editor giật và spam registry.</para>
        /// </summary>
        private void DrawUpmVersionRow(FGSDKDependencyDefinition def)
        {
            var name = def.UpmPackageName;

            EditorGUILayout.BeginHorizontal();
            GUILayout.Space(4);

            bool fetchingThis = FGSDKUpmVersionCatalog.IsFetching &&
                                string.Equals(FGSDKUpmVersionCatalog.FetchingName, name, StringComparison.OrdinalIgnoreCase);

            using (new EditorGUI.DisabledGroupScope(FGSDKUpmVersionCatalog.IsFetching || FGSDKInstaller.IsBusy))
            {
                if (GUILayout.Button(fetchingThis ? "Fetching…" : "Fetch versions",
                        EditorStyles.miniButton, GUILayout.Width(100)))
                {
                    // Quên cache trước khi hỏi lại — không thì publish bản mới lên registry xong
                    // bấm Fetch vẫn ra danh sách cũ.
                    FGSDKUpmVersionCatalog.Forget(name);
                    FGSDKUpmVersionCatalog.Fetch(name, () =>
                    {
                        _versionPick.Remove(name);
                        Refresh();
                    });
                }
            }

            var versions = FGSDKUpmVersionCatalog.VersionsOf(name);

            if (versions.Length == 0)
            {
                var err = FGSDKUpmVersionCatalog.ErrorOf(name);
                var prevColor = GUI.color;
                GUI.color = err != null ? new Color(0.95f, 0.5f, 0.45f) : new Color(0.7f, 0.7f, 0.7f);
                GUILayout.Label(err ?? "chưa fetch", EditorStyles.miniLabel);
                GUI.color = prevColor;

                EditorGUILayout.EndHorizontal();
                return;
            }

            // Registry trả version cũ → mới. Đảo lại để bản mới nhất nằm đầu dropdown, vì đó là bản
            // người ta chọn 9/10 lần.
            var display = new string[versions.Length];
            for (int i = 0; i < versions.Length; i++)
            {
                var v = versions[versions.Length - 1 - i];
                display[i] = string.Equals(v, FGSDKUpmVersionCatalog.LatestOf(name), StringComparison.Ordinal)
                    ? $"{v}  (latest)"
                    : v;
            }

            if (!_versionPick.TryGetValue(name, out var pick) || pick >= display.Length)
                pick = 0;

            pick = EditorGUILayout.Popup(pick, display, GUILayout.Width(160));
            _versionPick[name] = pick;

            var selected = versions[versions.Length - 1 - pick];
            var current = FGSDKDependencyDetector.GetInstalledVersion(def);
            bool sameAsInstalled = current != null &&
                                   string.Equals(current.ToString(), selected, StringComparison.Ordinal);

            using (new EditorGUI.DisabledGroupScope(FGSDKInstaller.IsBusy || sameAsInstalled))
            {
                var prevColor = GUI.color;
                GUI.color = ColInstallBtn;

                if (GUILayout.Button(sameAsInstalled ? "Đang dùng" : $"Install {selected}",
                        EditorStyles.miniButton, GUILayout.Width(120)))
                {
                    FGSDKInstaller.InstallUpmVersion(def, selected);
                    Refresh();
                }

                GUI.color = prevColor;
            }

            GUILayout.FlexibleSpace();
            EditorGUILayout.EndHorizontal();
        }

        private void DrawActionButtons(FGSDKDependencyDefinition def, FGSDKInstallStatus status)
        {
            var prev = GUI.color;

            switch (status)
            {
                case FGSDKInstallStatus.NotInstalled:
                    GUI.color = ColInstallBtn;
                    if (GUILayout.Button("Install", GUILayout.Width(72), GUILayout.Height(20)))
                        FGSDKInstaller.Install(def);
                    break;

                case FGSDKInstallStatus.UpdateAvailable:
                    GUI.color = ColUpdateBtn;
                    if (GUILayout.Button("Update", GUILayout.Width(72), GUILayout.Height(20)))
                    {
                        if (EditorUtility.DisplayDialog(
                                "Update SDK",
                                $"Upgrade \"{def.DisplayName ?? def.Id}\" to the required version ({def.RequiredVersion})?",
                                "Update", "Cancel"))
                        {
                            FGSDKInstaller.UpdateToLatest(def, FGSDKDependencyCatalog.All);
                            Refresh();
                        }
                    }
                    GUI.color = ColRemoveBtn;
                    if (GUILayout.Button("Remove", GUILayout.Width(72), GUILayout.Height(20)))
                    {
                        if (EditorUtility.DisplayDialog(
                                "Remove SDK",
                                $"Remove \"{def.DisplayName ?? def.Id}\" from the project?",
                                "Remove", "Cancel"))
                        {
                            FGSDKInstaller.Remove(def);
                            Refresh();
                        }
                    }
                    break;

                case FGSDKInstallStatus.SyncRequired:
                    GUI.color = ColSyncBtn;
                    if (GUILayout.Button("Sync", GUILayout.Width(72), GUILayout.Height(20)))
                    {
                        if (EditorUtility.DisplayDialog(
                                "Sync SDK",
                                $"Downgrade \"{def.DisplayName ?? def.Id}\" to the required version ({def.RequiredVersion})?",
                                "Sync", "Cancel"))
                        {
                            FGSDKInstaller.SyncToRequired(def, FGSDKDependencyCatalog.All);
                            Refresh();
                        }
                    }
                    GUI.color = ColRemoveBtn;
                    if (GUILayout.Button("Remove", GUILayout.Width(72), GUILayout.Height(20)))
                    {
                        if (EditorUtility.DisplayDialog(
                                "Remove SDK",
                                $"Remove \"{def.DisplayName ?? def.Id}\" from the project?",
                                "Remove", "Cancel"))
                        {
                            FGSDKInstaller.Remove(def);
                            Refresh();
                        }
                    }
                    break;

                case FGSDKInstallStatus.Installed:
                case FGSDKInstallStatus.InstalledUnknown:
                default:
                    // Version matches (or unknown) — only show Remove
                    GUI.color = ColRemoveBtn;
                    if (GUILayout.Button("Remove", GUILayout.Width(72), GUILayout.Height(20)))
                    {
                        if (EditorUtility.DisplayDialog(
                                "Remove SDK",
                                $"Remove \"{def.DisplayName ?? def.Id}\" from the project?",
                                "Remove", "Cancel"))
                        {
                            FGSDKInstaller.Remove(def);
                            Refresh();
                        }
                    }
                    break;
            }

            GUI.color = prev;
        }

        // ─────────────────────────────────────────────────────────────────────
        //  Badge helpers
        // ─────────────────────────────────────────────────────────────────────

        private static Color StatusBadgeColor(FGSDKInstallStatus status)
        {
            switch (status)
            {
                case FGSDKInstallStatus.NotInstalled:   return new Color(0.85f, 0.85f, 0.35f);
                case FGSDKInstallStatus.UpdateAvailable: return new Color(0.95f, 0.65f, 0.20f);
                case FGSDKInstallStatus.SyncRequired:   return new Color(0.55f, 0.75f, 0.95f);
                default:                                return new Color(0.40f, 0.85f, 0.40f);
            }
        }

        private static string StatusBadgeText(FGSDKInstallStatus status)
        {
            switch (status)
            {
                case FGSDKInstallStatus.NotInstalled:    return "○ Not Installed";
                case FGSDKInstallStatus.Installed:       return "● Installed";
                case FGSDKInstallStatus.InstalledUnknown: return "● Installed";
                case FGSDKInstallStatus.UpdateAvailable: return "▲ Update Available";
                case FGSDKInstallStatus.SyncRequired:    return "▼ Sync Required";
                default:                                 return "● Installed";
            }
        }

        private static string SourceBadge(FGSDKInstallSource source)
        {
            switch (source)
            {
                case FGSDKInstallSource.UPM:          return "[UPM]";
                case FGSDKInstallSource.UnityPackage: return "[PKG]";
                default:                              return "[ — ]";
            }
        }

        private static Color SourceBadgeColor(FGSDKInstallSource source)
        {
            switch (source)
            {
                case FGSDKInstallSource.UPM:          return new Color(0.40f, 0.80f, 1.00f);
                case FGSDKInstallSource.UnityPackage: return new Color(1.00f, 0.75f, 0.35f);
                default:                              return new Color(0.65f, 0.65f, 0.65f);
            }
        }

        private static Color VersionBadgeColor(FGSDKInstallStatus status)
        {
            switch (status)
            {
                case FGSDKInstallStatus.Installed:        return new Color(0.40f, 0.85f, 0.40f);
                case FGSDKInstallStatus.UpdateAvailable:  return new Color(0.95f, 0.65f, 0.20f);
                case FGSDKInstallStatus.SyncRequired:     return new Color(0.55f, 0.75f, 0.95f);
                default:                                  return new Color(0.75f, 0.75f, 0.75f);
            }
        }

        // ─────────────────────────────────────────────────────────────────────
        //  Refresh
        // ─────────────────────────────────────────────────────────────────────

        private void RefreshIfNeeded()
        {
            if (_statusMap == null ||
                EditorApplication.timeSinceStartup - _lastRefreshTime > RefreshInterval)
                Refresh();
        }

        private void Refresh()
        {
            _statusMap       = FGSDKDependencyDetector.GetInstallStatusMap(FGSDKDependencyCatalog.All);
            _installMap      = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
            foreach (var kv in _statusMap)
                _installMap[kv.Key] = kv.Value != FGSDKInstallStatus.NotInstalled;
            _lastRefreshTime = EditorApplication.timeSinceStartup;
        }
    }
}


