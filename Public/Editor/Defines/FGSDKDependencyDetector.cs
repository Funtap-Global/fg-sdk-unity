using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using UnityEditor;


namespace FunGlobalSDK.Public.Define.Editor
{
    /// <summary>
    /// Describes the installation state of a single SDK dependency relative to its
    /// required version.
    /// </summary>
    public enum FGSDKInstallStatus
    {
        /// <summary>SDK is not detected — show Install button.</summary>
        NotInstalled,

        /// <summary>
        /// SDK is installed and the detected version satisfies the requirement
        /// (or no requirement is defined) — show Remove button only.
        /// </summary>
        Installed,

        /// <summary>
        /// SDK is installed but the detected version is below the required version
        /// — show Update + Remove buttons.
        /// </summary>
        UpdateAvailable,

        /// <summary>
        /// SDK is installed but the detected version is above an exact required version
        /// — show Sync (downgrade) + Remove buttons.
        /// </summary>
        SyncRequired,

        /// <summary>
        /// SDK is installed but the version could not be determined
        /// — show Remove button (same experience as Installed).
        /// </summary>
        InstalledUnknown,
    }

    public static class FGSDKDependencyDetector
    {
        // ─────────────────────────────────────────────────────────────────────
        //  Installation detection
        // ─────────────────────────────────────────────────────────────────────

        public static bool IsInstalled(string dependencyId)
        {
            if (!FGSDKDependencyCatalog.TryGet(dependencyId, out var definition))
                return false;

            return IsInstalled(definition);
        }

        /// <summary>
        /// Detection strategy (folder paths are intentionally excluded — they are only
        /// used for removal, not detection, to avoid false positives from shared folders):
        /// 1. FilePaths veto — if FilePaths are defined and NONE exist on disk the package
        ///    is definitively gone. This prevents stale DLLs cached in
        ///    Library/ScriptAssemblies from causing false-positive type detections after
        ///    the package folder has been deleted.
        /// 2. Type cache / reflection — primary, most accurate after domain reload.
        /// 3. Version marker file — written by the FGSDK installer, unique per package.
        /// 4. Specific file presence — individual DLL/file paths unique to the package.
        /// </summary>
        public static bool IsInstalled(FGSDKDependencyDefinition definition)
        {
            if (definition == null)
                return false;

            // Package UPM: CHỈ hỏi package manager, không đụng type cache.
            //
            // Type-based detection sai về nguyên tắc với UPM: một type có thể do assembly khác cung
            // cấp. Ví dụ thật — entry module `fgsdk_ads` khai TypeNames là FunGlobalSDK.Ads.Main.FGAds,
            // mà type đó luôn tồn tại vì code ads nằm trong package embedded com.funtap.global.sdk.
            // Kết quả: báo "Installed" cho một package chưa bao giờ được cài.
            if (definition.InstallSource == FGSDKInstallSource.UPM &&
                !string.IsNullOrWhiteSpace(definition.UpmPackageName))
                return IsUpmPackagePresent(definition.UpmPackageName);

            // FilePaths veto: if specific file paths are defined for this package, use
            // them as a hard disk check BEFORE the type cache.
            // Unity may keep precompiled DLLs loaded in Library/ScriptAssemblies even
            // after the source assets are deleted, which makes HasAnyKnownType() return
            // true for a deleted package and incorrectly re-adds the define on domain
            // reload. When FilePaths are declared and none exist, the package is gone.
            bool filesDefined = definition.FilePaths != null && definition.FilePaths.Length > 0;
            if (filesDefined && !HasAnyFile(definition.FilePaths))
                return false;

            // Primary: type-based detection — accurate after compilation / domain reload.
            if (HasAnyKnownType(definition.TypeNames))
                return true;

            // Fallback: file-based detection.
            return IsInstalledByFile(definition);
        }

        /// <summary>
        /// File-only detection — skips type cache intentionally.
        /// Use this before a domain reload (e.g. in AssetPostprocessor) when the type
        /// cache is stale and the file system already reflects the current state.
        /// Returns true if any path in <see cref="FGSDKDependencyDefinition.FilePaths"/>
        /// exists on disk; returns false immediately if FilePaths are declared but none exist.
        /// </summary>
        public static bool IsInstalledByFile(FGSDKDependencyDefinition definition)
        {
            if (definition == null)
                return false;

            bool filesDefined = definition.FilePaths != null && definition.FilePaths.Length > 0;
            if (!filesDefined) return false;

            return HasAnyFile(definition.FilePaths);
        }

        public static IReadOnlyList<FGSDKDependencyDefinition> GetInstalled(IEnumerable<FGSDKDependencyDefinition> definitions)
        {
            return definitions.Where(IsInstalled).ToArray();
        }

        public static IReadOnlyList<FGSDKDependencyDefinition> GetMissing(IEnumerable<FGSDKDependencyDefinition> definitions)
        {
            return definitions.Where(x => !IsInstalled(x)).ToArray();
        }

        public static Dictionary<string, bool> GetInstallMap(IEnumerable<FGSDKDependencyDefinition> definitions)
        {
            var result = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
            foreach (var def in definitions)
                result[def.Id] = IsInstalled(def);
            return result;
        }

        /// <summary>
        /// Package UPM có mặt trong project hay không.
        ///
        /// <para><c>PackageInfo.FindForAssetPath</c> là nguồn chính xác nhất — nó thấy cả package
        /// embedded lẫn package kéo từ registry. Nó có thể ném khi bị gọi ngoài main thread, nên có
        /// đường lui đọc thẳng <c>packages-lock.json</c>: file đó chỉ mang tên package sau khi UPM
        /// resolve XONG, nên không dương tính giả như <c>manifest.json</c> — manifest có tên ngay cả
        /// khi resolve thất bại.</para>
        /// </summary>
        private static bool IsUpmPackagePresent(string packageName)
        {
            try
            {
                var info = UnityEditor.PackageManager.PackageInfo.FindForAssetPath($"Packages/{packageName}");
                if (info != null) return true;
            }
            catch
            {
                // rơi xuống đọc file
            }

            try
            {
                const string lockPath = "Packages/packages-lock.json";
                if (!System.IO.File.Exists(lockPath)) return false;
                return System.IO.File.ReadAllText(lockPath).Contains($"\"{packageName}\"");
            }
            catch
            {
                return false;
            }
        }

        // ─────────────────────────────────────────────────────────────────────
        //  Version detection
        // ─────────────────────────────────────────────────────────────────────

        /// <summary>
        /// Tries to determine the currently installed version of the given SDK.
        /// Detection order:
        ///   1. VersionFilePath declared on the definition (reads package.json or plain text).
        ///   2. PackageInfo for UPM packages.
        ///   3. Reflection via VersionMember ("TypeName:MemberName").
        /// Returns null if the version cannot be determined.
        /// </summary>
        public static Version GetInstalledVersion(FGSDKDependencyDefinition def)
        {
            if (def == null) return null;

            // 1. Declared version file (package.json or plain text)
            if (!string.IsNullOrWhiteSpace(def.VersionFilePath))
            {
                var v = ReadVersionFromFile(def.VersionFilePath);
                if (v != null) return v;
            }

            // 3. UPM PackageInfo
            if (def.InstallSource == FGSDKInstallSource.UPM &&
                !string.IsNullOrWhiteSpace(def.UpmPackageId))
            {
                try
                {
                    var info = UnityEditor.PackageManager.PackageInfo.FindForAssetPath($"Packages/{def.UpmPackageName}");
                    if (info != null)
                    {
                        var v = FGSDKVersionParser.Parse(info.version);
                        if (v != null) return v;
                    }
                }
                catch { /* PackageInfo may throw when called outside of main thread */ }
            }

            // 4. Reflection via VersionMember
            if (!string.IsNullOrWhiteSpace(def.VersionMember))
                return ReadVersionFromMember(def.VersionMember);

            return null;
        }

        // ─────────────────────────────────────────────────────────────────────
        //  Install-status computation
        // ─────────────────────────────────────────────────────────────────────

        /// <summary>
        /// Returns the detailed <see cref="FGSDKInstallStatus"/> for a single SDK,
        /// taking the required version constraint into account.
        /// </summary>
        public static FGSDKInstallStatus GetInstallStatus(FGSDKDependencyDefinition def)
        {
            if (!IsInstalled(def)) return FGSDKInstallStatus.NotInstalled;

            // No requirement defined → just know it is installed
            if (string.IsNullOrWhiteSpace(def.RequiredVersion))
                return FGSDKInstallStatus.InstalledUnknown;

            if (!FGSDKVersionRequirement.TryParse(def.RequiredVersion, out var req))
                return FGSDKInstallStatus.InstalledUnknown;

            var current = GetInstalledVersion(def);
            if (current == null)
                return FGSDKInstallStatus.InstalledUnknown;

            if (req.IsSatisfiedBy(current)) return FGSDKInstallStatus.Installed;
            if (req.NeedsUpdate(current))   return FGSDKInstallStatus.UpdateAvailable;
            if (req.NeedsSync(current))     return FGSDKInstallStatus.SyncRequired;

            return FGSDKInstallStatus.Installed;
        }

        public static Dictionary<string, FGSDKInstallStatus> GetInstallStatusMap(
            IEnumerable<FGSDKDependencyDefinition> definitions)
        {
            var result = new Dictionary<string, FGSDKInstallStatus>(StringComparer.OrdinalIgnoreCase);
            foreach (var def in definitions)
                result[def.Id] = GetInstallStatus(def);
            return result;
        }

        // ─────────────────────────────────────────────────────────────────────
        //  Private helpers
        // ─────────────────────────────────────────────────────────────────────

        private static bool HasAnyKnownType(IEnumerable<string> typeNames)
        {
            if (typeNames == null) return false;
            foreach (var typeName in typeNames)
            {
                if (IsTypeLoaded(typeName)) return true;
            }
            return false;
        }

        private static bool IsTypeLoaded(string fullTypeName)
        {
            if (string.IsNullOrWhiteSpace(fullTypeName)) return false;

            if (Type.GetType(fullTypeName, false) != null) return true;

            foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
            {
                try
                {
                    if (assembly.GetType(fullTypeName, false) != null)
                        return true;
                }
                catch { /* ignore broken assemblies */ }
            }
            return false;
        }

        private static bool HasAnyFile(IEnumerable<string> filePaths)
        {
            if (filePaths == null) return false;
            foreach (var filePath in filePaths)
            {
                if (!string.IsNullOrWhiteSpace(filePath) && File.Exists(filePath))
                    return true;
            }
            return false;
        }

        /// <summary>
        /// Reads a version string from a file.  Supports:
        ///   - .json files: finds the first  "version": "x.y.z"  entry.
        ///   - All other files: reads the first non-empty line as a version string.
        /// </summary>
        private static Version ReadVersionFromFile(string filePath)
        {
            if (!File.Exists(filePath)) return null;
            try
            {
                var content = File.ReadAllText(filePath);
                if (filePath.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
                {
                    var m = Regex.Match(content, @"""version""\s*:\s*""([^""]+)""");
                    if (m.Success) return FGSDKVersionParser.Parse(m.Groups[1].Value);
                }
                else
                {
                    foreach (var line in content.Split('\n'))
                    {
                        var v = FGSDKVersionParser.Parse(line.Trim());
                        if (v != null) return v;
                    }
                }
            }
            catch { /* ignore */ }
            return null;
        }

        /// <summary>
        /// Reads a version string via reflection from a "TypeFullName:MemberName" specifier.
        /// The member must be a public static field, property, or constant.
        /// </summary>
        private static Version ReadVersionFromMember(string versionMember)
        {
            if (string.IsNullOrWhiteSpace(versionMember)) return null;
            var idx = versionMember.LastIndexOf(':');
            if (idx < 1 || idx == versionMember.Length - 1) return null;

            var typeName   = versionMember.Substring(0, idx).Trim();
            var memberName = versionMember.Substring(idx + 1).Trim();

            Type type = null;
            foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
            {
                try { type = asm.GetType(typeName, false); if (type != null) break; }
                catch { }
            }
            if (type == null) return null;

            const BindingFlags flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static;
            try
            {
                var field = type.GetField(memberName, flags);
                if (field != null) return FGSDKVersionParser.Parse(field.GetValue(null)?.ToString());

                var prop = type.GetProperty(memberName, flags);
                if (prop != null && prop.CanRead) return FGSDKVersionParser.Parse(prop.GetValue(null)?.ToString());

                // Support parameterless static methods (e.g. "GoogleMobileAds.MobileAds:GetVersion")
                var method = type.GetMethod(memberName, flags, null, Type.EmptyTypes, null);
                if (method != null) return FGSDKVersionParser.Parse(method.Invoke(null, null)?.ToString());
            }
            catch { }
            return null;
        }

#if UNITY_EDITOR
        [MenuItem("FGSDK/Remove All Third-Party SDK Defines", priority = 2000)]
        public static void FixMissingThirdPartySdk()
        {
            FGSDKDefineSymbolSync.RemoveAllDefines(FGSDKDependencyCatalog.All);
        }
#endif
    }
}