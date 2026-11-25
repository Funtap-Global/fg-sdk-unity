using System;
using System.IO;
using System.Runtime.InteropServices;
using FunGlobalSDK.Utils;
using UnityEngine;

namespace FunGlobalSDK.Public.Common
{
    /// <summary>
    /// user_id dùng chung cho Firebase / AppsFlyer / MAX. UUID v4 chữ thường, SDK tự sinh ở lần
    /// mở app đầu tiên.
    ///
    /// <para>Tuổi thọ khác nhau theo nền tảng, có chủ đích: Android gỡ app là mất (file nằm trong
    /// <c>getNoBackupFilesDir</c> — Android tự loại thư mục này khỏi auto-backup), iOS sống qua
    /// gỡ/cài lại (Keychain).</para>
    /// </summary>
    public static class FGIdentity
    {
        private const string StoreKey = "fg_user_id";

        private static string _userId = "";
        private static bool _initialized;

        public static string UserId => _userId;

        /// <summary>
        /// Giá trị dùng làm định danh TRƯỚC bản này. Gửi kèm làm user property để bên báo cáo nối
        /// được dữ liệu hai bên mốc chuyển đổi.
        /// </summary>
        public static string LegacyDeviceId => SystemInfo.deviceUniqueIdentifier;

        /// <summary>Gọi càng sớm càng tốt — trước consent và trước khi init bất kỳ SDK nào.</summary>
        public static void Initialize()
        {
            if (_initialized) return;
            _initialized = true;

            var stored = Read();
            if (IsUuid(stored))
            {
                _userId = stored;
                FGLogHelper.Log($"[Identity] user_id = {_userId}");
                return;
            }

            _userId = Guid.NewGuid().ToString("D").ToLowerInvariant();
            Write(_userId);
            FGLogHelper.Log($"[Identity] Sinh user_id mới = {_userId}");
        }

        private static bool IsUuid(string value)
        {
            return !string.IsNullOrEmpty(value) && value.Length == 36 && Guid.TryParse(value, out _);
        }

        private static string Read()
        {
            try
            {
#if UNITY_IOS && !UNITY_EDITOR
                var ptr = _fgKeychainLoad(StoreKey);
                return ptr == IntPtr.Zero ? "" : Marshal.PtrToStringAnsi(ptr);
#elif UNITY_ANDROID && !UNITY_EDITOR
                var path = NoBackupFile();
                return File.Exists(path) ? File.ReadAllText(path).Trim() : "";
#else
                return PlayerPrefs.GetString(StoreKey, "");
#endif
            }
            catch (Exception e)
            {
                FGLogHelper.Error($"[Identity] Đọc user_id lỗi: {e.Message}");
                return "";
            }
        }

        private static void Write(string value)
        {
            try
            {
#if UNITY_IOS && !UNITY_EDITOR
                _fgKeychainSave(StoreKey, value);
#elif UNITY_ANDROID && !UNITY_EDITOR
                File.WriteAllText(NoBackupFile(), value);
#else
                PlayerPrefs.SetString(StoreKey, value);
                PlayerPrefs.Save();
#endif
            }
            catch (Exception e)
            {
                FGLogHelper.Error($"[Identity] Lưu user_id lỗi: {e.Message}");
            }
        }

#if UNITY_ANDROID && !UNITY_EDITOR
        private static string NoBackupFile()
        {
            using (var player = new AndroidJavaClass("com.unity3d.player.UnityPlayer"))
            using (var activity = player.GetStatic<AndroidJavaObject>("currentActivity"))
            using (var dir = activity.Call<AndroidJavaObject>("getNoBackupFilesDir"))
            {
                return Path.Combine(dir.Call<string>("getAbsolutePath"), StoreKey);
            }
        }
#endif

#if UNITY_IOS && !UNITY_EDITOR
        [DllImport("__Internal")]
        private static extern IntPtr _fgKeychainLoad(string key);

        [DllImport("__Internal")]
        private static extern void _fgKeychainSave(string key, string value);
#endif
    }
}
