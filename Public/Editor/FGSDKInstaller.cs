using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.PackageManager;
using UnityEditor.PackageManager.Requests;
using UnityEngine;
using UnityEngine.Networking;

namespace FunGlobalSDK.Public.Define.Editor
{
    // ─────────────────────────────────────────────────────────────────────────
    //  FGSDKBatchJob — describes one grouped install/remove/reinstall operation
    // ─────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// A batch job groups packages by install source so that:
    ///  • All UnityPackage folders are deleted synchronously in one pass (Remove / Reinstall).
    ///  • UnityPackage assets are then downloaded/imported one at a time (async).
    ///  • UPM packages are added/removed one at a time (async).
    /// This avoids the old multi-phase session-state machine and keeps the flow linear.
    /// </summary>
    internal sealed class FGSDKBatchJob
    {
        public enum JobKind { Install, Remove, Reinstall }

        public JobKind Kind;

        /// <summary>All definitions participating in this job (set before Prepare).</summary>
        public List<FGSDKDependencyDefinition> All = new List<FGSDKDependencyDefinition>();

        /// <summary>UnityPackage defs still awaiting download+import.</summary>
        public Queue<FGSDKDependencyDefinition> UnityPackageQueue = new Queue<FGSDKDependencyDefinition>();

        /// <summary>UPM defs still awaiting Client.Add / Client.Remove.</summary>
        public Queue<FGSDKDependencyDefinition> UpmQueue = new Queue<FGSDKDependencyDefinition>();

        public int Total { get; private set; }
        public int Done  { get; set; }

        public bool IsInstallOrReinstall => Kind == JobKind.Install || Kind == JobKind.Reinstall;

        /// <summary>
        /// Partitions All into the two queues.
        /// When removeNow is true, all UnityPackage folders are deleted synchronously
        /// before any async work starts (used for Remove and Reinstall).
        /// </summary>
        public void Prepare(bool removeNow)
        {
            var unityPkgs = All.Where(d => d.InstallSource == FGSDKInstallSource.UnityPackage).ToList();
            var upmPkgs   = All.Where(d => d.InstallSource == FGSDKInstallSource.UPM).ToList();

            Total = All.Count;

            if (removeNow && unityPkgs.Count > 0)
            {
                // Delete all UnityPackage folders in one synchronous pass, then refresh once.
                foreach (var d in unityPkgs)
                    FGSDKInstaller.RemoveFolders(d, silent: true);

                FGSDKDefineSymbolSync.SyncAllByFile();
                AssetDatabase.Refresh();
            }

            // Enqueue only if we need to do async work for this kind.
            if (IsInstallOrReinstall)
                foreach (var d in unityPkgs) UnityPackageQueue.Enqueue(d);

            foreach (var d in upmPkgs) UpmQueue.Enqueue(d);
        }
    }

    // ─────────────────────────────────────────────────────────────────────────
    //  FGSDKInstaller
    // ─────────────────────────────────────────────────────────────────────────

    public static class FGSDKInstaller
    {
        private const string PackageCacheFolderName = "FGSDK_PackageCache";

        // ── Session keys (domain-reload survival) ─────────────────────────────
        private const string SessionKeyBatchKind       = "FGSDK.Batch.Kind";       // "install" | "remove" | "reinstall"
        private const string SessionKeyBatchUnityPkg   = "FGSDK.Batch.UnityPkg";   // newline-separated pending ids
        private const string SessionKeyBatchUpm        = "FGSDK.Batch.Upm";        // newline-separated pending ids
        private const string SessionKeyBatchTotal      = "FGSDK.Batch.Total";
        private const string SessionKeyBatchDone       = "FGSDK.Batch.Done";

        // ── Kept only for old-session migration (erased on first access) ──────
        private const string SessionKeyPendingIds = "FGSDK.Batch.PendingIds";

        // ── Active job ────────────────────────────────────────────────────────
        private static FGSDKBatchJob _job;

        // ── UPM async state ───────────────────────────────────────────────────
        private static AddRequest    _upmAddRequest;
        private static RemoveRequest _upmRemoveRequest;
        private static string        _upmCurrentName;

        // ── UnityPackage download state ───────────────────────────────────────
        private static UnityWebRequest           _downloadRequest;
        private static string                    _downloadSdkName;
        private static string                    _downloadTempPath;

        public static bool IsBusy =>
            _upmAddRequest    != null ||
            _upmRemoveRequest != null ||
            _downloadRequest  != null;

        // ── Domain-reload restore ─────────────────────────────────────────────
        static FGSDKInstaller()
        {
            EditorUtility.ClearProgressBar();

            // Erase stale keys from the previous session-state schema.
            SessionState.EraseString(SessionKeyPendingIds);

            var pendingUnity = SessionState.GetString(SessionKeyBatchUnityPkg, "");
            var pendingUpm   = SessionState.GetString(SessionKeyBatchUpm,      "");
            if (string.IsNullOrEmpty(pendingUnity) && string.IsNullOrEmpty(pendingUpm)) return;

            var kindStr = SessionState.GetString(SessionKeyBatchKind, "install");
            var kind    = kindStr == "remove"    ? FGSDKBatchJob.JobKind.Remove    :
                          kindStr == "reinstall" ? FGSDKBatchJob.JobKind.Reinstall :
                                                   FGSDKBatchJob.JobKind.Install;

            _job = new FGSDKBatchJob { Kind = kind, Done = SessionState.GetInt(SessionKeyBatchDone, 0) };

            foreach (var id in SplitIds(pendingUnity))
                if (FGSDKDependencyCatalog.TryGet(id, out var d)) _job.UnityPackageQueue.Enqueue(d);

            foreach (var id in SplitIds(pendingUpm))
                if (FGSDKDependencyCatalog.TryGet(id, out var d)) _job.UpmQueue.Enqueue(d);

            if (_job.UnityPackageQueue.Count > 0 || _job.UpmQueue.Count > 0)
                EditorApplication.delayCall += ContinueJobAfterReload;
            else
                ClearJobSession();
        }

        // ─────────────────────────────────────────────────────────────────────
        //  Public API — single package
        // ─────────────────────────────────────────────────────────────────────

        public static void Install(FGSDKDependencyDefinition def)
        {
            if (!AssertNotBusy()) return;
            StartJob(FGSDKBatchJob.JobKind.Install, new[] { def });
        }

        public static void Remove(FGSDKDependencyDefinition def)
        {
            if (!AssertNotBusy()) return;

            if (def.InstallSource == FGSDKInstallSource.UnityPackage)
            {
                var shared = FindSdksWithSharedFolders(def, FGSDKDependencyCatalog.All);
                if (shared.Count > 0)
                {
                    var names = string.Join("\n  \u2022 ", shared.Select(s => s.DisplayName ?? s.Id));
                    if (!EditorUtility.DisplayDialog(
                        "Shared Folder Warning",
                        $"Removing \"{def.DisplayName ?? def.Id}\" will also delete the shared folder " +
                        $"used by the following packages:\n\n  \u2022 {names}\n\n" +
                        "Those packages will be marked as uninstalled. Continue?",
                        "Remove", "Cancel")) return;
                }
            }

            StartJob(FGSDKBatchJob.JobKind.Remove, new[] { def });
        }

        /// <summary>Re-installs to the required version (use when installed version is older).</summary>
        public static void UpdateToLatest(FGSDKDependencyDefinition def,
                                          IEnumerable<FGSDKDependencyDefinition> allDefs)
            => DoReinstall(def, allDefs);

        /// <summary>Re-installs to the required version (use when installed version is newer — downgrade).</summary>
        public static void SyncToRequired(FGSDKDependencyDefinition def,
                                          IEnumerable<FGSDKDependencyDefinition> allDefs)
            => DoReinstall(def, allDefs);

        // ─────────────────────────────────────────────────────────────────────
        //  Public API — specific subset of packages
        // ─────────────────────────────────────────────────────────────────────

        /// <summary>Installs a specified list of packages.</summary>
        public static void Install(IEnumerable<FGSDKDependencyDefinition> defs)
        {
            if (!AssertNotBusy()) return;
            var list = defs.Where(d => d.InstallSource != FGSDKInstallSource.None).ToList();
            if (list.Count == 0) return;
            StartJob(FGSDKBatchJob.JobKind.Install, list);
        }

        /// <summary>Removes a specified list of packages.</summary>
        public static void Remove(IEnumerable<FGSDKDependencyDefinition> defs)
        {
            if (!AssertNotBusy()) return;
            var list = defs.Where(d => d.InstallSource != FGSDKInstallSource.None).ToList();
            if (list.Count == 0) return;
            StartJob(FGSDKBatchJob.JobKind.Remove, list);
        }

        /// <summary>Updates (reinstalls to the required version) a specified list of packages.</summary>
        public static void UpdateToLatest(IEnumerable<FGSDKDependencyDefinition> defs)
        {
            if (!AssertNotBusy()) return;
            var list = defs.Where(d => d.InstallSource != FGSDKInstallSource.None).ToList();
            if (list.Count == 0) return;
            StartJob(FGSDKBatchJob.JobKind.Reinstall, list);
        }

        /// <summary>Syncs (downgrades to the required version) a specified list of packages.</summary>
        public static void SyncToRequired(IEnumerable<FGSDKDependencyDefinition> defs)
        {
            if (!AssertNotBusy()) return;
            var list = defs.Where(d => d.InstallSource != FGSDKInstallSource.None).ToList();
            if (list.Count == 0) return;
            StartJob(FGSDKBatchJob.JobKind.Reinstall, list);
        }

        // ─────────────────────────────────────────────────────────────────────
        //  Public API — batch (all packages at once, grouped by install source)
        // ─────────────────────────────────────────────────────────────────────

        public static void InstallAll(IEnumerable<FGSDKDependencyDefinition> defs,
                                      IReadOnlyDictionary<string, bool> installMap)
        {
            if (!AssertNotBusy()) return;

            var toInstall = defs
                .Where(d => d.InstallSource != FGSDKInstallSource.None)
                .Where(d => installMap == null || !installMap.TryGetValue(d.Id, out var v) || !v)
                .ToList();

            if (toInstall.Count == 0)
            {
                EditorUtility.DisplayDialog("Install All", "All third-party SDKs are already installed.", "OK");
                return;
            }

            StartJob(FGSDKBatchJob.JobKind.Install, toInstall);
        }

        public static void RemoveAll(IEnumerable<FGSDKDependencyDefinition> defs,
                                     IReadOnlyDictionary<string, bool> installMap)
        {
            if (!AssertNotBusy()) return;

            var toRemove = defs
                .Where(d => d.InstallSource != FGSDKInstallSource.None)
                .Where(d => installMap != null && installMap.TryGetValue(d.Id, out var v) && v)
                .ToList();

            if (toRemove.Count == 0)
            {
                EditorUtility.DisplayDialog("Remove All", "No third-party SDKs are currently installed.", "OK");
                return;
            }

            StartJob(FGSDKBatchJob.JobKind.Remove, toRemove);
        }

        public static void UpdateAll(IEnumerable<FGSDKDependencyDefinition> defs,
                                     IReadOnlyDictionary<string, FGSDKInstallStatus> statusMap)
        {
            if (!AssertNotBusy()) return;

            var toUpdate = defs
                .Where(d => d.InstallSource != FGSDKInstallSource.None)
                .Where(d => statusMap != null &&
                            statusMap.TryGetValue(d.Id, out var s) &&
                            s == FGSDKInstallStatus.UpdateAvailable)
                .ToList();

            if (toUpdate.Count == 0)
            {
                EditorUtility.DisplayDialog("Update All", "No SDKs require an update.", "OK");
                return;
            }

            StartJob(FGSDKBatchJob.JobKind.Reinstall, toUpdate);
        }

        public static void SyncAll(IEnumerable<FGSDKDependencyDefinition> defs,
                                   IReadOnlyDictionary<string, FGSDKInstallStatus> statusMap)
        {
            if (!AssertNotBusy()) return;

            var toSync = defs
                .Where(d => d.InstallSource != FGSDKInstallSource.None)
                .Where(d => statusMap != null &&
                            statusMap.TryGetValue(d.Id, out var s) &&
                            s == FGSDKInstallStatus.SyncRequired)
                .ToList();

            if (toSync.Count == 0)
            {
                EditorUtility.DisplayDialog("Sync All", "No SDKs require a sync/downgrade.", "OK");
                return;
            }

            StartJob(FGSDKBatchJob.JobKind.Reinstall, toSync);
        }

        // ─────────────────────────────────────────────────────────────────────
        //  Core job orchestration
        // ─────────────────────────────────────────────────────────────────────

        /// <summary>
        /// Creates and starts a batch job.
        /// Execution order:
        ///   1. (Remove / Reinstall) Remove all UnityPackage folders synchronously in one pass.
        ///   2. Download + import each UnityPackage asset, one at a time.
        ///   3. Add / Remove each UPM package, one at a time.
        /// </summary>
        private static void StartJob(FGSDKBatchJob.JobKind kind,
                                     IEnumerable<FGSDKDependencyDefinition> defs)
        {
            _job = new FGSDKBatchJob { Kind = kind };
            _job.All.AddRange(defs.Where(d => d.InstallSource != FGSDKInstallSource.None));

            if (_job.All.Count == 0) { _job = null; return; }

            bool removeNow = kind == FGSDKBatchJob.JobKind.Remove ||
                             kind == FGSDKBatchJob.JobKind.Reinstall;

            _job.Prepare(removeNow);

            Debug.Log($"[FGSDK] Job {kind}: {_job.Total} total " +
                      $"({_job.UnityPackageQueue.Count} UnityPackage, {_job.UpmQueue.Count} UPM).");

            SaveJobSession();
            ProcessNextJobItem();
        }

        private static void ProcessNextJobItem()
        {
            if (IsBusy) return;

            // ── UnityPackage group ────────────────────────────────────────────
            if (_job.UnityPackageQueue.Count > 0)
            {
                var def = _job.UnityPackageQueue.Dequeue();
                SaveJobSession();
                StartUnityPackageDownload(def);
                // Cache hit or invalid URL: _downloadRequest is null → advance immediately.
                if (_downloadRequest == null)
                    OnJobItemComplete();
                return;
            }

            // ── UPM group ─────────────────────────────────────────────────────
            if (_job.UpmQueue.Count > 0)
            {
                var def = _job.UpmQueue.Dequeue();
                SaveJobSession();
                if (_job.Kind == FGSDKBatchJob.JobKind.Remove)
                    StartUPMRemove(def);
                else
                    StartUPMInstall(def);
                return;
            }

            // ── All done ──────────────────────────────────────────────────────
            int total = _job.Total;
            int done  = _job.Done;
            ClearJobSession();
            _job = null;
            Debug.Log($"[FGSDK] Batch complete: {done}/{total}.");
            EditorUtility.DisplayDialog("Batch Complete", $"Completed {done} / {total} operation(s).", "OK");
        }

        private static void OnJobItemComplete()
        {
            if (_job != null) _job.Done++;
            ProcessNextJobItem();
        }

        // ── Session persistence ───────────────────────────────────────────────

        private static void SaveJobSession()
        {
            if (_job == null) return;
            var kindStr = _job.Kind == FGSDKBatchJob.JobKind.Remove    ? "remove"    :
                          _job.Kind == FGSDKBatchJob.JobKind.Reinstall ? "reinstall" : "install";
            SessionState.SetString(SessionKeyBatchKind,     kindStr);
            SessionState.SetString(SessionKeyBatchUnityPkg, string.Join("\n", _job.UnityPackageQueue.Select(d => d.Id)));
            SessionState.SetString(SessionKeyBatchUpm,      string.Join("\n", _job.UpmQueue.Select(d => d.Id)));
            SessionState.SetInt   (SessionKeyBatchTotal,    _job.Total);
            SessionState.SetInt   (SessionKeyBatchDone,     _job.Done);
        }

        private static void ClearJobSession()
        {
            SessionState.EraseString(SessionKeyBatchKind);
            SessionState.EraseString(SessionKeyBatchUnityPkg);
            SessionState.EraseString(SessionKeyBatchUpm);
            SessionState.EraseInt   (SessionKeyBatchTotal);
            SessionState.EraseInt   (SessionKeyBatchDone);
        }

        private static void ContinueJobAfterReload()
        {
            if (_job == null || (_job.UnityPackageQueue.Count == 0 && _job.UpmQueue.Count == 0))
            {
                ClearJobSession(); return;
            }
            if (IsBusy) { EditorApplication.delayCall += ContinueJobAfterReload; return; }
            ProcessNextJobItem();
        }

        // ─────────────────────────────────────────────────────────────────────
        //  Single-package reinstall
        // ─────────────────────────────────────────────────────────────────────

        private static void DoReinstall(FGSDKDependencyDefinition def,
                                        IEnumerable<FGSDKDependencyDefinition> allDefs)
        {
            if (!AssertNotBusy()) return;

            if (def.InstallSource == FGSDKInstallSource.UnityPackage)
            {
                if (string.IsNullOrWhiteSpace(def.DownloadUrl))
                {
                    EditorUtility.DisplayDialog("Update SDK", "No download URL specified.", "OK");
                    return;
                }

                var shared = FindSdksWithSharedFolders(def, allDefs);
                if (shared.Count > 0)
                {
                    var names = string.Join("\n  \u2022 ", shared.Select(s => s.DisplayName ?? s.Id));
                    if (!EditorUtility.DisplayDialog(
                        "Shared Folder Warning",
                        $"The following SDKs share folder paths with \"{def.DisplayName ?? def.Id}\" " +
                        $"and may also be removed during this update:\n\n  \u2022 {names}\n\n" +
                        "Do you want to continue?",
                        "Continue", "Cancel")) return;
                }
            }

            StartJob(FGSDKBatchJob.JobKind.Reinstall, new[] { def });
        }

        /// <summary>
        /// Cài đúng một version UPM cụ thể — dùng cho dropdown chọn version ở tab General.
        ///
        /// <para>Đi thẳng <c>Client.Add("name@version")</c> chứ không qua hàng đợi job: đây là thao
        /// tác một package, không phải batch, và người dùng đang chờ ngay trước mặt.</para>
        ///
        /// <para>Hạ version cũng dùng đúng đường này — UPM coi <c>Add</c> với version khác là đổi
        /// version, không cần Remove trước.</para>
        /// </summary>
        public static void InstallUpmVersion(FGSDKDependencyDefinition def, string version)
        {
            if (def == null || string.IsNullOrWhiteSpace(def.UpmPackageName))
            {
                Debug.LogWarning("[FGSDK] InstallUpmVersion: thiếu package name.");
                return;
            }

            if (IsBusy)
            {
                Debug.LogWarning("[FGSDK] Đang cài dở việc khác — thử lại sau.");
                return;
            }

            if (def.UpmPackageName.StartsWith(FGSDKDependencyCatalog.FuntapScope, System.StringComparison.Ordinal))
                FGSDKScopedRegistry.EnsureRegistry();

            var id = string.IsNullOrWhiteSpace(version)
                ? def.UpmPackageName
                : $"{def.UpmPackageName}@{version.Trim()}";

            Debug.Log($"[FGSDK] Đang cài {id}...");

            _upmCurrentName = def.DisplayName ?? def.Id;
            _upmAddRequest = Client.Add(id);
            EditorApplication.update += PollUPMInstall;
        }

        // ─────────────────────────────────────────────────────────────────────
        //  UPM install
        // ─────────────────────────────────────────────────────────────────────

        private static void StartUPMInstall(FGSDKDependencyDefinition def)
        {
            if (string.IsNullOrWhiteSpace(def.UpmPackageId))
            {
                Debug.LogWarning($"[FGSDK] \"{def.DisplayName}\" has no UPM package ID — skipping.");
                OnJobItemComplete();
                return;
            }

            // Package của Funtap nằm ở registry riêng. Không khai scopedRegistries trước thì
            // Client.Add fail với "package not found" — thông báo không nhắc gì tới registry nên
            // người dùng sẽ đi tìm sai chỗ.
            if (def.UpmPackageName != null &&
                def.UpmPackageName.StartsWith(FGSDKDependencyCatalog.FuntapScope, System.StringComparison.Ordinal))
                FGSDKScopedRegistry.EnsureRegistry();

            _upmCurrentName = def.DisplayName ?? def.Id;
            _upmAddRequest  = Client.Add(def.UpmPackageIdSafe);
            EditorApplication.update += PollUPMInstall;
        }

        private static void PollUPMInstall()
        {
            if (_upmAddRequest == null) { EditorApplication.update -= PollUPMInstall; EditorUtility.ClearProgressBar(); return; }

            EditorUtility.DisplayProgressBar($"Installing {_upmCurrentName}", "Installing via Unity Package Manager\u2026", 0.5f);
            if (!_upmAddRequest.IsCompleted) return;

            EditorApplication.update -= PollUPMInstall;
            EditorUtility.ClearProgressBar();

            if (_upmAddRequest.Status == StatusCode.Success)
            {
                Debug.Log($"[FGSDK] \"{_upmCurrentName}\" installed via UPM.");
                if (_job == null)
                    EditorUtility.DisplayDialog("FGSDK", $"\"{_upmCurrentName}\" installed!", "OK");
            }
            else
            {
                var msg = _upmAddRequest.Error?.message ?? "Unknown error";
                Debug.LogError($"[FGSDK] Failed to install \"{_upmCurrentName}\": {msg}");
                if (_job == null)
                    EditorUtility.DisplayDialog("Install Failed", $"Failed to install \"{_upmCurrentName}\":\n{msg}", "OK");
            }

            _upmAddRequest  = null;
            _upmCurrentName = null;
            OnJobItemComplete();
        }

        // ─────────────────────────────────────────────────────────────────────
        //  UPM remove
        // ─────────────────────────────────────────────────────────────────────

        private static void StartUPMRemove(FGSDKDependencyDefinition def)
        {
            if (string.IsNullOrWhiteSpace(def.UpmPackageId))
            {
                Debug.LogWarning($"[FGSDK] \"{def.DisplayName}\" has no UPM package ID — skipping.");
                OnJobItemComplete();
                return;
            }

            _upmCurrentName   = def.DisplayName ?? def.Id;
            _upmRemoveRequest = Client.Remove(def.UpmPackageName);
            EditorApplication.update += PollUPMRemove;
        }

        private static void PollUPMRemove()
        {
            if (_upmRemoveRequest == null) { EditorApplication.update -= PollUPMRemove; EditorUtility.ClearProgressBar(); return; }

            EditorUtility.DisplayProgressBar($"Removing {_upmCurrentName}", "Removing via Unity Package Manager\u2026", 0.5f);
            if (!_upmRemoveRequest.IsCompleted) return;

            EditorApplication.update -= PollUPMRemove;
            EditorUtility.ClearProgressBar();

            if (_upmRemoveRequest.Status == StatusCode.Success)
            {
                Debug.Log($"[FGSDK] \"{_upmCurrentName}\" removed via UPM.");
                if (_job == null)
                    EditorUtility.DisplayDialog("FGSDK", $"\"{_upmCurrentName}\" removed!", "OK");
            }
            else
            {
                var msg = _upmRemoveRequest.Error?.message ?? "Unknown error";
                Debug.LogError($"[FGSDK] Failed to remove \"{_upmCurrentName}\": {msg}");
                if (_job == null)
                    EditorUtility.DisplayDialog("Remove Failed", $"Failed to remove \"{_upmCurrentName}\":\n{msg}", "OK");
            }

            _upmRemoveRequest = null;
            _upmCurrentName   = null;
            OnJobItemComplete();
        }

        // ─────────────────────────────────────────────────────────────────────
        //  UnityPackage folder removal (called synchronously by FGSDKBatchJob.Prepare)
        // ─────────────────────────────────────────────────────────────────────

        /// <param name="silent">If true, suppresses the "not found" dialog (used in batch).</param>
        internal static void RemoveFolders(FGSDKDependencyDefinition def, bool silent = false)
        {
            bool removed = false;

            if (!string.IsNullOrWhiteSpace(def.RemoveFolder) && Directory.Exists(def.RemoveFolder))
            {
                FileUtil.DeleteFileOrDirectory(def.RemoveFolder);
                FileUtil.DeleteFileOrDirectory(def.RemoveFolder + ".meta");
                removed = true;
            }

            foreach (var file in def.FilePaths ?? Array.Empty<string>())
            {
                if (!File.Exists(file)) continue;
                FileUtil.DeleteFileOrDirectory(file);
                FileUtil.DeleteFileOrDirectory(file + ".meta");
                removed = true;
            }

            if (removed)
                Debug.Log($"[FGSDK] Removed \"{def.DisplayName}\".");
            else if (!silent)
                EditorUtility.DisplayDialog("Remove SDK", $"No installed files found for \"{def.DisplayName}\".", "OK");
        }

        // ─────────────────────────────────────────────────────────────────────
        //  Package cache helpers
        // ─────────────────────────────────────────────────────────────────────

        internal static int GetCachedPackageCount()
        {
            var dir = GetCacheDirPath();
            if (!Directory.Exists(dir)) return 0;

            try
            {
                return Directory.GetFiles(dir, "*.unitypackage", SearchOption.TopDirectoryOnly).Length;
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[FGSDK] Could not enumerate cached packages in '{dir}': {ex.Message}");
                return 0;
            }
        }

        internal static bool ClearDownloadedPackageCache()
        {
            if (IsBusy)
            {
                EditorUtility.DisplayDialog("Busy", "Cannot clear package cache while another SDK operation is in progress.", "OK");
                return false;
            }

            var dir = GetCacheDirPath();
            if (!Directory.Exists(dir))
                return false;

            try
            {
                FileUtil.DeleteFileOrDirectory(dir);
                FileUtil.DeleteFileOrDirectory(dir + ".meta");
                Debug.Log($"[FGSDK] Cleared package cache at '{dir}'.");
                return true;
            }
            catch (Exception ex)
            {
                Debug.LogError($"[FGSDK] Failed to clear package cache at '{dir}': {ex.Message}");
                EditorUtility.DisplayDialog("Clear Cache Failed", $"Failed to clear package cache:\n{ex.Message}", "OK");
                return false;
            }
        }

        private static string GetCacheDirPath()
        {
            return Path.Combine(Path.GetTempPath(), PackageCacheFolderName);
        }

        private static string EnsureCacheDir()
        {
            var dir = GetCacheDirPath();
            if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
            return dir;
        }

        private static string GetCachedPackagePath(FGSDKDependencyDefinition def)
        {
            var urlHash = ((uint)def.DownloadUrl.GetHashCode()).ToString("X8");
            return Path.Combine(EnsureCacheDir(), $"{def.Id}_{urlHash}.unitypackage");
        }

        // ─────────────────────────────────────────────────────────────────────
        //  UnityPackage download + import
        // ─────────────────────────────────────────────────────────────────────

        private static void StartUnityPackageDownload(FGSDKDependencyDefinition def)
        {
            if (string.IsNullOrWhiteSpace(def.DownloadUrl))
            {
                Debug.LogWarning($"[FGSDK] \"{def.DisplayName}\" has no download URL — skipping.");
                return; // _downloadRequest stays null; caller advances
            }

            if (!Uri.TryCreate(def.DownloadUrl, UriKind.Absolute, out var uri) ||
                (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
            {
                Debug.LogError($"[FGSDK] \"{def.DisplayName}\" has an invalid download URL.");
                return;
            }

            var sdkName   = def.DisplayName ?? def.Id;
            var cachePath = GetCachedPackagePath(def);

            if (File.Exists(cachePath))
            {
                Debug.Log($"[FGSDK] Cache hit for \"{sdkName}\" — importing.");
                EditorUtility.DisplayProgressBar($"Importing {sdkName}", "Importing cached package\u2026", 1f);
                try   { AssetDatabase.ImportPackage(cachePath, false); }
                finally { EditorUtility.ClearProgressBar(); }
                // _downloadRequest stays null → caller calls OnJobItemComplete()
                return;
            }

            _downloadSdkName  = sdkName;
            _downloadTempPath = cachePath;

            try
            {
                _downloadRequest                 = new UnityWebRequest(uri.AbsoluteUri, UnityWebRequest.kHttpVerbGET);
                _downloadRequest.downloadHandler = new DownloadHandlerFile(_downloadTempPath);
                _downloadRequest.SendWebRequest();
                EditorApplication.update += PollDownload;
            }
            catch (Exception ex)
            {
                Debug.LogError($"[FGSDK] Failed to start download for \"{sdkName}\": {ex.Message}");
                TryDeleteTempFile(_downloadTempPath);
                ClearDownloadState();
                // _downloadRequest == null → caller handles advance
            }
        }

        private static void PollDownload()
        {
            if (_downloadRequest == null) { ClearDownloadState(disposeRequest: false); return; }

            try
            {
                float p = Mathf.Clamp01(_downloadRequest.downloadProgress < 0f ? 0f : _downloadRequest.downloadProgress);
                EditorUtility.DisplayProgressBar($"Downloading {_downloadSdkName}", $"Downloading\u2026 {p * 100:F0}%", p);

                if (!_downloadRequest.isDone) return;

                if (_downloadRequest.result != UnityWebRequest.Result.Success)
                {
                    var err = _downloadRequest.error;
                    Debug.LogError($"[FGSDK] Download failed for \"{_downloadSdkName}\": {err}");
                    TryDeleteTempFile(_downloadTempPath);
                    ClearDownloadState();
                    OnJobItemComplete();
                    return;
                }

                var packagePath = _downloadTempPath;
                var sdkName     = _downloadSdkName;
                ClearDownloadState();

                Debug.Log($"[FGSDK] Downloaded \"{sdkName}\" — importing.");
                EditorUtility.DisplayProgressBar($"Importing {sdkName}", "Importing package\u2026", 1f);
                try   { AssetDatabase.ImportPackage(packagePath, false); }
                finally { EditorUtility.ClearProgressBar(); }

                OnJobItemComplete();
            }
            catch (Exception ex)
            {
                Debug.LogError($"[FGSDK] Unexpected error while downloading \"{_downloadSdkName}\": {ex.Message}");
                TryDeleteTempFile(_downloadTempPath);
                ClearDownloadState();
                OnJobItemComplete();
            }
        }

        private static void ClearDownloadState(bool disposeRequest = true)
        {
            EditorApplication.update -= PollDownload;
            EditorUtility.ClearProgressBar();
            if (disposeRequest && _downloadRequest != null) _downloadRequest.Dispose();
            _downloadRequest  = null;
            _downloadSdkName  = null;
            _downloadTempPath = null;
        }

        private static void TryDeleteTempFile(string filePath)
        {
            if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath)) return;
            try   { File.Delete(filePath); }
            catch (Exception ex) { Debug.LogWarning($"[FGSDK] Could not delete temp file '{filePath}': {ex.Message}"); }
        }

        // ─────────────────────────────────────────────────────────────────────
        //  Shared-folder detection
        // ─────────────────────────────────────────────────────────────────────

        private static List<FGSDKDependencyDefinition> FindSdksWithSharedFolders(
            FGSDKDependencyDefinition target,
            IEnumerable<FGSDKDependencyDefinition> allDefs)
        {
            bool targetHasFolder = !string.IsNullOrWhiteSpace(target.RemoveFolder);
            var  targetFiles     = new HashSet<string>(
                (target.FilePaths ?? Array.Empty<string>()).Where(f => !string.IsNullOrWhiteSpace(f)),
                StringComparer.OrdinalIgnoreCase);

            var shared = new List<FGSDKDependencyDefinition>();
            foreach (var other in allDefs)
            {
                if (string.Equals(other.Id, target.Id, StringComparison.OrdinalIgnoreCase)) continue;

                bool sharesFolder = targetHasFolder &&
                    !string.IsNullOrWhiteSpace(other.RemoveFolder) &&
                    string.Equals(other.RemoveFolder, target.RemoveFolder, StringComparison.OrdinalIgnoreCase);

                bool sharesFile = other.FilePaths != null &&
                    other.FilePaths.Any(f => !string.IsNullOrWhiteSpace(f) && targetFiles.Contains(f));

                if (sharesFolder || sharesFile) shared.Add(other);
            }
            return shared;
        }

        // ─────────────────────────────────────────────────────────────────────
        //  Helpers
        // ─────────────────────────────────────────────────────────────────────

        private static bool AssertNotBusy()
        {
            if (!IsBusy && _job == null) return true;
            EditorUtility.DisplayDialog("Busy", "Another SDK operation is already in progress.", "OK");
            return false;
        }

        private static IEnumerable<string> SplitIds(string value) =>
            string.IsNullOrEmpty(value)
                ? Enumerable.Empty<string>()
                : value.Split('\n').Where(s => !string.IsNullOrEmpty(s));
    }
}
