using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEditor.PackageManager;
using UnityEditor.PackageManager.Requests;
using UnityEngine;

namespace FunGlobalSDK.Public.Define.Editor
{
    /// <summary>
    /// Hỏi registry xem một package UPM có những version nào, và nhớ lại kết quả.
    ///
    /// <para>Phải hỏi mới biết: <c>PackageInfo.FindForAssetPath</c> chỉ nói version ĐANG CÀI, không
    /// nói registry có bản nào mới hơn. Đó là lý do có nút Fetch riêng thay vì tự động — mỗi lần
    /// fetch là một request mạng, chạy ngầm mỗi lần vẽ GUI thì Editor giật.</para>
    ///
    /// <para>Cache theo tên package, sống tới khi domain reload. Bấm Fetch lần nữa là hỏi lại —
    /// cần thiết sau khi ai đó publish bản mới lên registry.</para>
    /// </summary>
    public static class FGSDKUpmVersionCatalog
    {
        private sealed class Entry
        {
            public string[] Versions = Array.Empty<string>();
            public string Latest;
            public string Error;
            public bool Fetched;
        }

        private static readonly Dictionary<string, Entry> Cache =
            new Dictionary<string, Entry>(StringComparer.OrdinalIgnoreCase);

        private static SearchRequest _request;
        private static string _pendingName;

        /// <summary>true khi đang có một request bay — dùng để disable nút Fetch.</summary>
        public static bool IsFetching => _request != null;

        public static string FetchingName => _pendingName;

        public static bool HasVersions(string packageName) =>
            packageName != null && Cache.TryGetValue(packageName, out var e) && e.Fetched && e.Versions.Length > 0;

        public static string[] VersionsOf(string packageName) =>
            packageName != null && Cache.TryGetValue(packageName, out var e) ? e.Versions : Array.Empty<string>();

        public static string LatestOf(string packageName) =>
            packageName != null && Cache.TryGetValue(packageName, out var e) ? e.Latest : null;

        public static string ErrorOf(string packageName) =>
            packageName != null && Cache.TryGetValue(packageName, out var e) ? e.Error : null;

        public static void Forget(string packageName)
        {
            if (packageName != null) Cache.Remove(packageName);
        }

        /// <summary>
        /// Bắt đầu hỏi registry. Một request tại một thời điểm — <c>Client.Search</c> không cho
        /// chạy song song, gọi chồng là request trước bị huỷ im lặng.
        /// </summary>
        public static void Fetch(string packageName, Action onDone = null)
        {
            if (string.IsNullOrWhiteSpace(packageName) || _request != null) return;

            _pendingName = packageName.Trim();
            _request = Client.Search(_pendingName);

            void Poll()
            {
                if (_request == null)
                {
                    EditorApplication.update -= Poll;
                    return;
                }

                if (!_request.IsCompleted) return;

                EditorApplication.update -= Poll;

                var request = _request;
                var name = _pendingName;
                _request = null;
                _pendingName = null;

                var entry = new Entry { Fetched = true };

                if (request.Status == StatusCode.Success && request.Result != null && request.Result.Length > 0)
                {
                    var info = request.Result[0];
                    entry.Versions = info.versions.all ?? Array.Empty<string>();
                    entry.Latest = string.IsNullOrEmpty(info.versions.latestCompatible)
                        ? info.versions.latest
                        : info.versions.latestCompatible;
                }
                else
                {
                    entry.Error = request.Error?.message ?? "Không tìm thấy package trên registry nào.";
                    Debug.LogError($"[FGSDK] Fetch version của '{name}' thất bại: {entry.Error}\n" +
                                   "  Kiểm tra scopedRegistries trong Packages/manifest.json có phủ tên package này không.");
                }

                Cache[name] = entry;
                onDone?.Invoke();
            }

            EditorApplication.update += Poll;
        }
    }
}
