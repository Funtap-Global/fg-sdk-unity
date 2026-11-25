using System;
using System.Linq;
using UnityEditor;

namespace FunGlobalSDK.Public.Define.Editor
{
    public sealed class FGSDKDependencyWatcher : AssetPostprocessor
    {
        private const string ManifestPath = "Packages/manifest.json";
        private const string PackagesLockPath = "Packages/packages-lock.json";

        static void OnPostprocessAllAssets(
            string[] importedAssets,
            string[] deletedAssets,
            string[] movedAssets,
            string[] movedFromAssetPaths)
        {
            if (!HasRelevantChange(importedAssets, deletedAssets, movedAssets, movedFromAssetPaths))
                return;

            // File-based sync: OnPostprocessAllAssets fires before domain reload so
            // the type cache is stale. File system already reflects the new state.
            // After domain reload, FGSDKDefineSymbolSync's [InitializeOnLoad] runs
            // QueueSync() which re-syncs using type cache first, then file fallback.
            FGSDKDefineSymbolSync.SyncAllByFile();
        }

        private static bool HasRelevantChange(
            string[] importedAssets,
            string[] deletedAssets,
            string[] movedAssets,
            string[] movedFromAssetPaths)
        {
            return importedAssets.Any(IsRelevantPath)
                || deletedAssets.Any(IsRelevantPath)
                || movedAssets.Any(IsRelevantPath)
                || movedFromAssetPaths.Any(IsRelevantPath);
        }

        private static bool IsRelevantPath(string path)
        {
            return IsWatchedPath(path) || IsUpmDependencyChangePath(path);
        }

        private static bool IsWatchedPath(string path)
        {
            if (string.IsNullOrWhiteSpace(path))
                return false;

            foreach (var watched in FGSDKDependencyCatalog.GetWatchedPaths())
            {
                if (path.Equals(watched, StringComparison.OrdinalIgnoreCase) ||
                    path.StartsWith(watched + "/", StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }

            return false;
        }

        private static bool IsUpmDependencyChangePath(string path)
        {
            if (string.IsNullOrWhiteSpace(path))
                return false;

            if (path.Equals(ManifestPath, StringComparison.OrdinalIgnoreCase) ||
                path.Equals(PackagesLockPath, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            foreach (var dependency in FGSDKDependencyCatalog.All)
            {
                if (dependency.InstallSource != FGSDKInstallSource.UPM ||
                    string.IsNullOrWhiteSpace(dependency.UpmPackageId))
                {
                    continue;
                }

                var packageName = dependency.UpmPackageName;
                if (string.IsNullOrWhiteSpace(packageName))
                    continue;

                var packageRoot = "Packages/" + packageName;
                if (path.Equals(packageRoot, StringComparison.OrdinalIgnoreCase) ||
                    path.StartsWith(packageRoot + "/", StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }

            return false;
        }
    }
}