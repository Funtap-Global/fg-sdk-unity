using System;
using FunGlobalSDK.Public.Common;
using FunGlobalSDK.Utils;
using UnityEngine;

namespace FunGlobalSDK.Ads.Native
{
    /// <summary>
    /// 9 callback của <c>com.funtap.fgnative.FGNativeAdListener</c> (AAR <c>0.2.0-dev</c>), đã đưa
    /// về main thread Unity. Router là subscriber duy nhất.
    /// </summary>
    public static class FGNativeCallbacks
    {
        /// <summary>
        /// (placementId, adUnitId, fromCache) — có ad trong cache. Luôn tới SAU state=Ready.
        ///
        /// <para><c>fromCache = false</c> = một request ad THẬT vừa về. <c>true</c> = <c>load()</c>
        /// gọi lúc đã Ready, lib không bắn request nào — <b>đếm <c>ad_request</c> thì bỏ qua</b>.
        /// </para>
        /// </summary>
        public static Action<string, string, bool> AdLoaded;

        /// <summary>(placementId, adUnitId, error) — đường thoát của MỌI nhánh fail, cả load lẫn show.</summary>
        public static Action<string, string, FGNativeAdError> AdFailed;

        /// <summary>Ad đã cắm vào window. Event của LIB, không phải impression của AdMob.</summary>
        public static Action<string> AdShown;

        /// <summary>Impression THẬT của AdMob. Đếm impression bằng cái này.</summary>
        public static Action<string> AdImpression;

        public static Action<string> AdClicked;

        /// <summary>Ad rời window: X / back / auto-close / video hết / Hide / Destroy. Ad đó đã destroy.</summary>
        public static Action<string> AdClosed;

        public static Action<string, FGNativeAdRevenue> AdRevenue;

        /// <summary>Luôn tới TRƯỚC AdLoaded/AdFailed tương ứng.</summary>
        public static Action<string, FGNativeAdState> PlacementState;

        /// <summary>
        /// (placementId, expanded, source) — banner collapsible vừa thu/mở.
        /// <c>source</c> = <c>"user"</c> (bấm chevron) | <c>"api"</c> (do <c>SetExpanded</c>).
        ///
        /// <para><b>KHÔNG</b> bắn cho trạng thái ban đầu lúc Show (biết từ <c>expandOnActive</c>
        /// mình gửi xuống) và <b>không</b> bắn cho no-op.</para>
        /// </summary>
        public static Action<string, bool, string> AdExpandedChanged;
    }

    /// <summary>
    /// Gọi thẳng 12 static method của bridge Kotlin <c>com.funtap.fgnative.FGNativeAds</c>.
    /// Mirror 1:1, KHÔNG thêm retry / TTL / waterfall / timer nào ở đây — chính sách nằm ở
    /// <see cref="FGNativeAdsRouter"/>.
    ///
    /// <para><b>Thứ tự gọi bắt buộc:</b> <c>SetLogLevel?</c> → <c>Initialize</c> → subscribe
    /// <see cref="FGNativeCallbacks"/> → <c>Load</c> → chờ Ready → <c>Show</c> → <c>Hide</c>/tự đóng
    /// → <c>Destroy</c>. Sai thứ tự bị chặn tường minh (mã -1), không silent no-op.</para>
    ///
    /// <para><b>Mọi method là no-op an toàn khi không phải build Android</b> — không cần bọc
    /// <c>#if</c> ở phía router.</para>
    /// </summary>
    internal static class FGNativeJni
    {
        private const string JavaClass = "com.funtap.fgnative.FGNativeAds";
        private const string VersionClass = "com.funtap.fgnative.FGNativeVersion";

#if UNITY_ANDROID && !UNITY_EDITOR
        private static AndroidJavaClass _bridge;

        /// <summary>
        /// Giữ strong reference tới proxy. Thả ra là GC dọn mất, native còn giữ weak/global ref rồi
        /// gọi vào một object đã chết ⇒ callback biến mất không dấu vết.
        /// </summary>
        private static FGNativeListenerProxy _proxy;

        private static AndroidJavaClass Bridge
        {
            get
            {
                if (_bridge == null) _bridge = new AndroidJavaClass(JavaClass);
                return _bridge;
            }
        }
#endif

        /// <summary><c>false</c> ở Editor và mọi platform khác Android.</summary>
        public static bool IsSupported
        {
            get
            {
#if UNITY_ANDROID && !UNITY_EDITOR
                return true;
#else
                return false;
#endif
            }
        }

        /// <summary>Version của AAR đang nằm trong build. Log lúc init — đây là cách duy nhất biết AAR nào đang chạy.</summary>
        public static string NativeVersion
        {
            get
            {
#if UNITY_ANDROID && !UNITY_EDITOR
                try
                {
                    using (var v = new AndroidJavaClass(VersionClass))
                        return v.CallStatic<string>("get");
                }
                catch (Exception e)
                {
                    return "không đọc được (" + e.Message + ")";
                }
#else
                return "n/a (không phải Android build)";
#endif
            }
        }

        /// <summary>
        /// Parse config + <c>MobileAds.initialize</c>. PHẢI gọi từ main thread.
        ///
        /// <para>Cài listener TRƯỚC khi initialize — cố ý lệch với thứ tự trong contract: config sai
        /// thì native phát <c>-5</c> NGAY TRONG lời gọi initialize, cài listener sau là mất đúng cái
        /// callback cho biết vì sao config sai.</para>
        /// </summary>
        /// <returns><c>false</c> = config không hợp lệ; field nào sai tới qua <c>AdFailed</c> với placementId RỖNG.</returns>
        public static bool Initialize(string configJson)
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            try
            {
                EnsureListener();
                using (var player = new AndroidJavaClass("com.unity3d.player.UnityPlayer"))
                using (var activity = player.GetStatic<AndroidJavaObject>("currentActivity"))
                {
                    if (activity == null)
                    {
                        FGLogHelper.Error("[Native] UnityPlayer.currentActivity == null — Initialize gọi quá sớm.");
                        return false;
                    }
                    return Bridge.CallStatic<bool>("initialize", activity, configJson);
                }
            }
            catch (Exception e)
            {
                FGLogHelper.Error($"[Native] Initialize ném exception: {e.Message}");
                return false;
            }
#else
            FGLogHelper.Log("[Native] Initialize bỏ qua (không phải Android build): " + configJson);
            return false;
#endif
        }

        /// <summary><c>"debug"</c> | <c>"staging"</c> | <c>"release"</c>. Gọi được TRƯỚC Initialize.</summary>
        public static void SetLogLevel(string level)
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            Call("setLogLevel", level);
#endif
        }

        public static void Load(string placementId)
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            Call("load", placementId);
#endif
        }

        public static void LoadAll()
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            Call("loadAll");
#endif
        }

        /// <summary>Query thuần — KHÔNG phát callback nào.</summary>
        public static bool IsReady(string placementId)
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            try
            {
                return Bridge.CallStatic<bool>("isReady", placementId);
            }
            catch (Exception e)
            {
                FGLogHelper.Error($"[Native] isReady('{placementId}') ném exception: {e.Message}");
                return false;
            }
#else
            return false;
#endif
        }

        public static void Show(string placementId, string specJson)
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            Call("show", placementId, specJson);
#endif
        }

        /// <summary>
        /// Thu/mở banner collapsible đang show. Không hợp điều kiện thì native LOG WARNING rồi bỏ
        /// qua — không phát callback nào, nên đừng chờ kết quả ở đây.
        /// </summary>
        public static void SetExpanded(string placementId, bool expanded)
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            Call("setExpanded", placementId, expanded);
#endif
        }

        public static void Hide(string placementId)
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            Call("hide", placementId);
#endif
        }

        /// <summary>Reset về Idle, VẪN CÒN trong registry.</summary>
        public static void Destroy(string placementId)
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            Call("destroy", placementId);
#endif
        }

        /// <summary>Xoá registry ⇒ phải Initialize lại.</summary>
        public static void DestroyAll()
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            Call("destroyAll");
#endif
        }

        public static void OpenAdInspector()
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            Call("openAdInspector");
#endif
        }

        /// <summary>
        /// Bỏ listener. Nên gọi lúc tắt game: giữ proxy trỏ vào object đã chết thì mỗi callback sau
        /// đó là một exception bị native swallow — log đầy mà không ai hiểu vì sao.
        /// </summary>
        public static void ClearListener()
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            try
            {
                Bridge.CallStatic("setListener", (object)null);
            }
            catch (Exception e)
            {
                FGLogHelper.Error($"[Native] clearListener ném exception: {e.Message}");
            }
            _proxy = null;
#endif
        }

#if UNITY_ANDROID && !UNITY_EDITOR
        private static void EnsureListener()
        {
            if (_proxy != null) return;
            _proxy = new FGNativeListenerProxy();
            Bridge.CallStatic("setListener", _proxy);
        }

        /// <summary>
        /// Bọc mọi lời gọi JNI: exception ở biên JNI mà lọt ra là chết luôn frame đó. Log rồi đi
        /// tiếp — ad không hiện còn hơn game đứng.
        /// </summary>
        private static void Call(string method, params object[] args)
        {
            try
            {
                Bridge.CallStatic(method, args);
            }
            catch (Exception e)
            {
                FGLogHelper.Error($"[Native] {method}({string.Join(", ", args)}) ném exception: {e.Message}");
            }
        }
#endif
    }

#if UNITY_ANDROID
    /// <summary>
    /// Cầu nối <c>com.funtap.fgnative.FGNativeAdListener</c> → <see cref="FGNativeCallbacks"/>.
    ///
    /// <para><b>Vì sao override <c>Invoke</c> thay vì khai 8 method C# trùng tên Java:</b> cách mặc
    /// định của <c>AndroidJavaProxy</c> là tìm method bằng reflection THEO TÊN. Nó chạy, nhưng mọi
    /// sai lệch đều IM LẶNG: đặt tên PascalCase kiểu C#, sai số lượng param, hoặc để method không
    /// <c>public</c> — tất cả cho ra cùng một triệu chứng "callback không tới", không exception nào.
    /// Bắt <c>methodName</c> tường minh ở đây thì tên lệch rơi vào nhánh <c>default</c> và ĐƯỢC LOG —
    /// chính là thứ cần thấy khi AAR mới hơn tầng C# này.</para>
    ///
    /// <para><b>Mọi callback đi qua hàng đợi main thread.</b> Callback vào từ thread Java đang gọi;
    /// chạm Unity API ở đó là <c>UnityException</c>, mà exception ném ra từ trong proxy bị native
    /// swallow (nó bọc try/catch để không chết theo code C#) ⇒ triệu chứng cuối cùng vẫn là
    /// "callback không tới".</para>
    /// </summary>
    internal sealed class FGNativeListenerProxy : AndroidJavaProxy
    {
        internal FGNativeListenerProxy() : base("com.funtap.fgnative.FGNativeAdListener")
        {
        }

        public override AndroidJavaObject Invoke(string methodName, AndroidJavaObject[] javaArgs)
        {
            switch (methodName)
            {
                case "onAdLoaded":
                {
                    var pos = Str(javaArgs, 0);
                    var unit = Str(javaArgs, 1);
                    // Tham số thứ 3 có từ AAR 0.2.0-dev. AAR cũ hơn thì Bool() trả false ⇒ coi như
                    // request thật ⇒ đếm dư, và đếm dư thì nhìn thấy được trên biểu đồ. Ngược lại
                    // (mặc định true) là đếm thiếu — im lặng, không ai phát hiện.
                    var fromCache = Bool(javaArgs, 2);
                    Post(() => FGNativeCallbacks.AdLoaded?.Invoke(pos, unit, fromCache));
                    return null;
                }

                case "onAdFailed":
                {
                    var pos = Str(javaArgs, 0);
                    var unit = Str(javaArgs, 1);
                    var err = FGNativeAdError.Parse(Str(javaArgs, 2));
                    Post(() => FGNativeCallbacks.AdFailed?.Invoke(pos, unit, err));
                    return null;
                }

                case "onAdShown":
                {
                    var pos = Str(javaArgs, 0);
                    Post(() => FGNativeCallbacks.AdShown?.Invoke(pos));
                    return null;
                }

                case "onAdImpression":
                {
                    var pos = Str(javaArgs, 0);
                    Post(() => FGNativeCallbacks.AdImpression?.Invoke(pos));
                    return null;
                }

                case "onAdClicked":
                {
                    var pos = Str(javaArgs, 0);
                    Post(() => FGNativeCallbacks.AdClicked?.Invoke(pos));
                    return null;
                }

                case "onAdClosed":
                {
                    var pos = Str(javaArgs, 0);
                    Post(() => FGNativeCallbacks.AdClosed?.Invoke(pos));
                    return null;
                }

                case "onAdRevenue":
                {
                    var pos = Str(javaArgs, 0);
                    var rev = FGNativeAdRevenue.Parse(Str(javaArgs, 1));
                    Post(() => FGNativeCallbacks.AdRevenue?.Invoke(pos, rev));
                    return null;
                }

                case "onPlacementState":
                {
                    var pos = Str(javaArgs, 0);
                    var state = FGNativeStateParser.Parse(Str(javaArgs, 1));
                    Post(() => FGNativeCallbacks.PlacementState?.Invoke(pos, state));
                    return null;
                }

                case "onAdExpandedChanged":
                {
                    var pos = Str(javaArgs, 0);
                    var expanded = Bool(javaArgs, 1);
                    var source = Str(javaArgs, 2);
                    Post(() => FGNativeCallbacks.AdExpandedChanged?.Invoke(pos, expanded, source));
                    return null;
                }

                default:
                    // equals/hashCode/toString do base xử lý — Java gọi những cái đó trên proxy là
                    // chuyện thường. Tên lạ ngoài 9 method + 3 method của Object nghĩa là AAR mới
                    // hơn tầng C# này.
                    if (methodName != "equals" && methodName != "hashCode" && methodName != "toString")
                    {
                        FGLogHelper.Error(
                            $"[Native] AAR gọi method '{methodName}' mà SDK không biết — " +
                            "AAR mới hơn bridge trong SDK, cập nhật Ads/Native/.");
                    }
                    return base.Invoke(methodName, javaArgs);
            }
        }

        /// <summary>
        /// Parse xong RỒI mới xếp hàng. Đọc <c>AndroidJavaObject</c> phải làm ngay trên thread Java
        /// đang gọi — giữ jobject lại tới frame sau là local ref đã bị JNI thu hồi.
        /// </summary>
        private static void Post(Action action) => FGMainThreadDispatcher.Post(action);

        /// <summary>
        /// Đọc tham số <c>java.lang.String</c>. Native không gửi null, nhưng thiếu check thì một
        /// null làm chết cả callback stack thay vì chỉ mất một chuỗi.
        /// </summary>
        private static string Str(AndroidJavaObject[] args, int index)
        {
            if (args == null || index >= args.Length) return string.Empty;
            var a = args[index];
            if (a == null) return string.Empty;
            // toString() trên jobject của java.lang.String trả về chính nó — đường chuyển
            // jstring → System.String được Unity hỗ trợ chính thức.
            return a.Call<string>("toString") ?? string.Empty;
        }

        /// <summary>
        /// Đọc tham số <c>boolean</c>. Kotlin <c>Boolean</c> không nullable đi qua JNI thành
        /// <c>java.lang.Boolean</c> đã box, nên phải gọi <c>booleanValue()</c>.
        ///
        /// <para>Thiếu tham số (AAR cũ hơn bridge này) ⇒ <c>false</c>, không ném: một callback
        /// thiếu tham số không được làm chết cả callback stack.</para>
        /// </summary>
        private static bool Bool(AndroidJavaObject[] args, int index)
        {
            if (args == null || index >= args.Length) return false;
            var a = args[index];
            if (a == null) return false;
            try
            {
                return a.Call<bool>("booleanValue");
            }
            catch (Exception e)
            {
                FGLogHelper.Error($"[Native] không đọc được tham số boolean thứ {index}: {e.Message}");
                return false;
            }
        }
    }
#endif
}
