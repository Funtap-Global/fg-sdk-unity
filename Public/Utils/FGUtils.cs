using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using UnityEngine;

namespace FunGlobalSDK.Utils
{
    public static class FGUtils
    {
        public static Dictionary<string, string> ToStringDictionary(this Dictionary<string, object> dict)
        {
            return dict.ToDictionary(k => k.Key, v => v.Value?.ToString() ?? string.Empty);
        }
       public static string FormatObject(object value)
        {
            if (value == null) return "";

            return value switch
            {
                float f   => f.ToString(CultureInfo.InvariantCulture),
                double d  => d.ToString(CultureInfo.InvariantCulture),
                decimal m => m.ToString(CultureInfo.InvariantCulture),
                int i     => i.ToString(CultureInfo.InvariantCulture),
                long l    => l.ToString(CultureInfo.InvariantCulture),
                bool b    => b ? "true" : "false",
                _         => value.ToString()
            };
        }
       
        // ─── MREC positioning helpers ────────────────────────────────────────
        // MREC chuẩn 300x250 (dp). Nửa kích thước dùng để canh tâm ad vào điểm.
        private const float MRecHalfWidthDp  = 150f;
        private const float MRecHalfHeightDp = 125f;

        /// <summary>Mật độ điểm ảnh màn hình (dp scale). Android lấy từ DisplayMetrics, iOS/Editor fallback theo dpi.</summary>
        public static float GetScreenDensity()
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            try
            {
                using (var unityPlayer = new AndroidJavaClass("com.unity3d.player.UnityPlayer"))
                using (var activity = unityPlayer.GetStatic<AndroidJavaObject>("currentActivity"))
                using (var metrics = new AndroidJavaObject("android.util.DisplayMetrics"))
                {
                    var windowManager = activity.Call<AndroidJavaObject>("getWindowManager");
                    var display = windowManager.Call<AndroidJavaObject>("getDefaultDisplay");
                    display.Call("getMetrics", metrics);
                    return metrics.Get<float>("density");
                }
            }
            catch (System.Exception e)
            {
                FGLogHelper.Warning($"[MREC] GetScreenDensity failed: {e.Message}");
                return Screen.dpi > 0 ? Screen.dpi / 160f : 1f;
            }
#else
            // iOS / Editor: xấp xỉ theo dpi (160dpi = density 1).
            return Screen.dpi > 0 ? Screen.dpi / 160f : 1f;
#endif
        }

        /// <summary>Kích thước MREC (pixel) = 300x250 dp * density. Dùng cho game chừa chỗ layout.</summary>
        public static Vector2 GetMRecSize()
        {
            float density = GetScreenDensity();
            return new Vector2(300f * density, 250f * density);
        }

        /// <summary>
        /// Quy đổi điểm screen (pixel, gốc dưới-trái) → toạ độ MREC cho AppLovin MAX.
        /// Tính theo dp, có trừ safe-area (tham chiếu SDK MAX).
        /// </summary>
        public static Vector2 ScreenToMRecPosMax(Vector2 screenPos)
        {
            float density = GetScreenDensity();
            Rect safeArea = Screen.safeArea;

            float x1 = screenPos.x - safeArea.x;
            float topOffset = Screen.height - safeArea.height - safeArea.y;
            float y1 = Screen.height - screenPos.y - topOffset;

            return new Vector2(x1 / density - MRecHalfWidthDp, y1 / density - MRecHalfHeightDp);
        }

        /// <summary>
        /// Quy đổi điểm screen (pixel, gốc dưới-trái) → toạ độ MREC cho AdMob.
        /// Tính theo dp, KHÔNG trừ safe-area (tham chiếu SDK AdMob).
        /// </summary>
        public static Vector2 ScreenToMRecPosAdmob(Vector2 screenPos)
        {
            float density = GetScreenDensity();

            float x1 = screenPos.x;
            float y1 = Screen.height - screenPos.y;

            return new Vector2(x1 / density - MRecHalfWidthDp, y1 / density - MRecHalfHeightDp);
        }

        public static string GetDeviceId()
        {
#if UNITY_ANDROID && !UNITY_EDITOR
        try
        {
            using (var unityPlayer = new AndroidJavaClass("com.unity3d.player.UnityPlayer"))
            {
                AndroidJavaObject activity = unityPlayer.GetStatic<AndroidJavaObject>("currentActivity");
                AndroidJavaObject contentResolver = activity.Call<AndroidJavaObject>("getContentResolver");

                AndroidJavaClass secure = new AndroidJavaClass("android.provider.Settings$Secure");
                string androidId = secure.CallStatic<string>("getString", contentResolver, "android_id");

                using (var md5 = System.Security.Cryptography.MD5.Create())
                {
                    byte[] bytes = System.Text.Encoding.ASCII.GetBytes(androidId);
                    byte[] hash = md5.ComputeHash(bytes);
					System.Text.StringBuilder sb = new System.Text.StringBuilder();
                    foreach (var b in hash)
                        sb.Append(b.ToString("X2"));
                    return sb.ToString();
                }
            }
        }
        catch (System.Exception e)
        {
            FGLogHelper.Error($"[AdMob] Failed to get device ID: {e.Message}");
            return "UNKNOWN";
        }
#else
            return SystemInfo.deviceUniqueIdentifier.ToLower();
#endif
        }
    }
}