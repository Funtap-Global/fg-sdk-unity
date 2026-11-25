using System;
using System.Diagnostics;
using FunGlobalSDK.Public.Common;
using Debug = UnityEngine.Debug;

namespace FunGlobalSDK.Utils
{
    // Tat sach log bang scripting define symbol DISABLE_SDK_DEBUGGER.
    // [Conditional] tro vao mot symbol khong bao gio duoc define => compiler xoa luon loi goi o
    // caller, nen chuoi noi suy $"..." trong tham so cung khong duoc dung.
    public class FGLogHelper
    {
        private const string NeverDefined = "FG_SDK_LOG_STRIPPED";

#if DISABLE_SDK_DEBUGGER
        [Conditional(NeverDefined)]
#endif
        public static void Log(string message)
        {
#if !DISABLE_SDK_DEBUGGER
            FGMainThreadDispatcher.EnqueueCallback(() =>
            {
                Debug.Log($"GlobalSDK | [FG SDK] [LOG] {message}");
            });
#endif
        }

#if DISABLE_SDK_DEBUGGER
        [Conditional(NeverDefined)]
#endif
        public static void TrackingLog(string message)
        {
#if !DISABLE_SDK_DEBUGGER
            FGMainThreadDispatcher.EnqueueCallback(() =>
            {
                Debug.Log($"GlobalSDK | [FG SDK] [Tracking] {message}");
            });
#endif
        }

#if DISABLE_SDK_DEBUGGER
        [Conditional(NeverDefined)]
#endif
        public static void Warning(string message)
        {
#if !DISABLE_SDK_DEBUGGER
            FGMainThreadDispatcher.EnqueueCallback(() =>
            {
                Debug.Log($"GlobalSDK | [FG SDK] [WARNING] {message}");
            });
#endif
        }

#if DISABLE_SDK_DEBUGGER
        [Conditional(NeverDefined)]
#endif
        public static void Error(string message)
        {
#if !DISABLE_SDK_DEBUGGER
            FGMainThreadDispatcher.EnqueueCallback(() =>
            {
                Debug.LogError($"GlobalSDK | [FG SDK] [ERROR] {message} ");
            });
#endif
        }

#if DISABLE_SDK_DEBUGGER
        [Conditional(NeverDefined)]
#endif
        public static void Exception(Exception ex)
        {
#if !DISABLE_SDK_DEBUGGER
            if (ex == null) return;

            FGMainThreadDispatcher.EnqueueCallback(() =>
            {
                Debug.LogException(ex);
            });
#endif
        }
    }
}
