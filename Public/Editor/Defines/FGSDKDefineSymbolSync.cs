using FunGlobalSDK.Public.Editor;
using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.Build;

namespace FunGlobalSDK.Public.Define.Editor
{
    [InitializeOnLoad]
    public static class FGSDKDefineSymbolSync
    {
        private const string UNITY_IAP_4 = "UNITY_IAP_4";
        private const string UNITY_IAP_5 = "UNITY_IAP_5";
        private const string UNITY_IAP_PACKAGE_PATH = "Packages/com.unity.purchasing";
        private const string FG_SDK = "FG_SDK";

        private static bool _syncQueued;

        static FGSDKDefineSymbolSync()
        {
            QueueSync();
        }

        public static void QueueSync()
        {
            if (_syncQueued)
                return;

            _syncQueued = true;
            EditorApplication.delayCall += RunQueuedSync;
        }

        private static void RunQueuedSync()
        {
            EditorApplication.delayCall -= RunQueuedSync;
            _syncQueued = false;

            SyncAll();
        }

        public static void SyncAll()
        {
            Sync(FGSDKDependencyCatalog.ThirdParties);
        }

        /// <summary>
        /// Same as <see cref="Sync"/> but uses file-based detection only (no type cache).
        /// Call this from <see cref="UnityEditor.AssetPostprocessor.OnPostprocessAllAssets"/>
        /// which fires before the domain reload — type cache is still stale at that point.
        /// </summary>
        public static void SyncAllByFile()
        {
            SyncByFile(FGSDKDependencyCatalog.ThirdParties);
        }

        public static void SyncByFile(IEnumerable<FGSDKDependencyDefinition> definitions)
        {
            var buildTarget = NamedBuildTarget.FromBuildTargetGroup(
                EditorUserBuildSettings.selectedBuildTargetGroup);

            var currentDefines = GetCurrentDefines(buildTarget);
            var newDefines = new HashSet<string>(currentDefines, StringComparer.Ordinal);

            foreach (var def in definitions)
            {
                if (string.IsNullOrWhiteSpace(def.DefineSymbol))
                    continue;

                // Skip definitions without FilePaths — file-based detection cannot
                // determine their state, so leave the existing define untouched.
                // This prevents flip-flopping with SyncAll() (type-cache) for UPM
                // packages like Unity IAP that have no FilePaths defined.
                bool hasFilePaths = def.FilePaths != null && def.FilePaths.Length > 0;
                if (!hasFilePaths)
                    continue;

                bool installed = FGSDKDependencyDetector.IsInstalledByFile(def);

                if (installed)
                    newDefines.Add(def.DefineSymbol);
                else
                    newDefines.Remove(def.DefineSymbol);
            }

            ApplyUnityIapVersionDefines(newDefines);
            newDefines.Add(FG_SDK);

            if (currentDefines.SetEquals(newDefines))
                return;

            string defineString = string.Join(";",
                newDefines
                    .Where(x => !string.IsNullOrWhiteSpace(x))
                    .Distinct(StringComparer.Ordinal)
                    .OrderBy(x => x, StringComparer.Ordinal));

            PlayerSettings.SetScriptingDefineSymbols(buildTarget, defineString);
        }

        public static void Sync(IEnumerable<FGSDKDependencyDefinition> definitions)
        {
            var buildTarget = NamedBuildTarget.FromBuildTargetGroup(
                EditorUserBuildSettings.selectedBuildTargetGroup);

            var currentDefines = GetCurrentDefines(buildTarget);
            var newDefines = new HashSet<string>(currentDefines, StringComparer.Ordinal);

            foreach (var def in definitions)
            {
                if (string.IsNullOrWhiteSpace(def.DefineSymbol))
                    continue;

                bool installed = FGSDKDependencyDetector.IsInstalled(def);

                if (installed)
                    newDefines.Add(def.DefineSymbol);
                else
                    newDefines.Remove(def.DefineSymbol);
            }

            ApplyUnityIapVersionDefines(newDefines);
            newDefines.Add(FG_SDK);

            if (currentDefines.SetEquals(newDefines))
                return;

            string defineString = string.Join(";",
                newDefines
                    .Where(x => !string.IsNullOrWhiteSpace(x))
                    .Distinct(StringComparer.Ordinal)
                    .OrderBy(x => x, StringComparer.Ordinal));

            PlayerSettings.SetScriptingDefineSymbols(buildTarget, defineString);
        }

        private static HashSet<string> GetCurrentDefines(NamedBuildTarget buildTarget)
        {
            string defines = PlayerSettings.GetScriptingDefineSymbols(buildTarget);

            return new HashSet<string>(
                defines.Split(';')
                    .Select(x => x.Trim())
                    .Where(x => !string.IsNullOrEmpty(x)),
                StringComparer.Ordinal);
        }

        public static void RemoveAllDefines(IEnumerable<FGSDKDependencyDefinition> definitions)
        {
            var buildTarget = NamedBuildTarget.FromBuildTargetGroup(
                EditorUserBuildSettings.selectedBuildTargetGroup);
            var currentDefines = GetCurrentDefines(buildTarget);
            var newDefines = new HashSet<string>(currentDefines, StringComparer.Ordinal);
            foreach (var def in definitions)
            {
                if (string.IsNullOrWhiteSpace(def.DefineSymbol))
                    continue;
                newDefines.Remove(def.DefineSymbol);
            }

            // These symbols are managed dynamically from com.unity.purchasing version.
            newDefines.Remove(UNITY_IAP_4);
            newDefines.Remove(UNITY_IAP_5);
            newDefines.Remove(FG_SDK);

            string defineString = string.Join(";",
                newDefines
                    .Where(x => !string.IsNullOrWhiteSpace(x))
                    .Distinct(StringComparer.Ordinal)
                    .OrderBy(x => x, StringComparer.Ordinal));
            PlayerSettings.SetScriptingDefineSymbols(buildTarget, defineString);
        }

        private static void ApplyUnityIapVersionDefines(HashSet<string> defines)
        {
            defines.Remove(UNITY_IAP_4);
            defines.Remove(UNITY_IAP_5);

            var packageInfo = UnityEditor.PackageManager.PackageInfo.FindForAssetPath(UNITY_IAP_PACKAGE_PATH);
            if (packageInfo == null)
                return;

            int major = GetMajorVersion(packageInfo.version);
            if (major == 4)
                defines.Add(UNITY_IAP_4);
            else if (major == 5)
                defines.Add(UNITY_IAP_5);
        }

        private static int GetMajorVersion(string version)
        {
            if (string.IsNullOrWhiteSpace(version))
                return -1;

            int major = 0;
            int i = 0;
            while (i < version.Length && char.IsDigit(version[i]))
            {
                major = (major * 10) + (version[i] - '0');
                i++;
            }

            return i > 0 ? major : -1;
        }
    }
}