using System;
using System.Globalization;
using System.Text;
using UnityEngine;

namespace FunGlobalSDK.Ads.Native
{
    /// <summary>
    /// Bản mô tả contract của AAR <c>com.funtap.fgnative</c>, viết lại BÊN TRONG SDK.
    ///
    /// <para><b>Vì sao không dùng tầng C# đi kèm package:</b> tầng đó giữ luôn chính sách —
    /// timer refresh, <c>Time.timeScale</c>, vòng reload khi quay máy. Ba thứ đó quyết định
    /// "khi nào có một request ad" và "khi nào game dừng", tức chúng sinh ra event mà SDK phải
    /// đếm. Chính sách nằm ở chỗ SDK không đọc được thì mỗi con số lệch trong dashboard đều
    /// phải đi dò ở hai codebase. Ở đây thì mọi lời gọi xuống native đều xuất phát từ một dòng
    /// code trong SDK.</para>
    ///
    /// <para>Ranh giới với native giữ nguyên: native quyết <i>cách vẽ</i> (layout, anchor,
    /// countdown, toàn bộ UI + lifecycle của ad); SDK quyết <i>khi nào có ad để vẽ</i> (retry,
    /// TTL, refresh, reload). AAR không có timer nào ngoài countdown nút X và auto-close.</para>
    /// </summary>
    public enum FGNativeAnchor
    {
        Bottom,
        Top,
        Center,

        /// <summary>Đặt theo <see cref="FGNativeDisplaySpec.Y"/>. Ratio 0..1, gốc bottom-left.</summary>
        Coordinate
    }

    public enum FGNativeHeightMode
    {
        /// <summary>Cao theo nội dung layout. Họ banner.</summary>
        Wrap,

        /// <summary>Cao <c>heightValue</c> × chiều cao màn. Họ MREC.</summary>
        Fraction,

        /// <summary>Full màn. Window ăn focus ⇒ back key đóng được ad.</summary>
        Fill
    }

    public enum FGNativeCloseMode
    {
        /// <summary>Nút X ẩn tới khi hết <c>closeCountdownMs</c>. Không tự đóng.</summary>
        Manual,

        /// <summary>Như Manual + tự đóng ở <c>autoCloseMs</c> (bắt buộc &gt; 0).</summary>
        Auto,

        /// <summary>Nút X hiện ngay.</summary>
        Immediate,

        /// <summary>
        /// KHÔNG có nút X: <c>fg_ad_close</c> + <c>fg_ad_countdown</c> đều ẩn, không gắn click
        /// listener, back key cũng không đóng được ad.
        ///
        /// <para>Ba mode kia đều <b>kết thúc bằng nút X hiện ra</b> — kể cả <c>Manual</c> với
        /// countdown 0, vì countdown 0 thì native finish gần như tức thì. Nên với layout CÓ
        /// <c>fg_ad_close</c> (<c>fg_mrec</c>, <c>fg_bn_expandable</c>) thì đây là cách duy
        /// nhất tắt nút đó.</para>
        ///
        /// <para>KHÔNG miễn luật đường thoát: ad chặn user (fill / pauseGame / dim) mà dùng None và
        /// <c>autoCloseMs = 0</c> thì native trả <c>-2</c>.</para>
        ///
        /// <para>Cần AAR <c>0.6.0-dev</c> trở lên. Gửi xuống bản cũ hơn thì spec parse fail
        /// <c>-3</c> và ad không show.</para>
        /// </summary>
        None
    }

    public enum FGNativeCloseLocked
    {
        Hide,
        Dim
    }

    /// <summary>Wire value viết HOA — xem <see cref="FGNativeStateParser"/>.</summary>
    public enum FGNativeAdState
    {
        Unknown,
        Idle,
        Loading,
        Ready,
        Showing,
        Failed
    }

    /// <summary>
    /// Mã lỗi của lib (âm). Mã DƯƠNG là của AdMob và đi qua nguyên vẹn — đó là chỗ duy nhất
    /// retry/backoff có nghĩa.
    /// </summary>
    public static class FGNativeErrorCode
    {
        public const int NotInitialized = -1;
        public const int LayoutNotFound = -2;
        public const int BadSpec = -3;
        public const int UnknownPlacement = -4;
        public const int ConfigInvalid = -5;
        public const int NoWindow = -6;
        public const int NoAdReady = -7;
        public const int Internal = -8;
    }

    /// <summary>
    /// Nội dung <c>errorJson</c> của <c>onAdFailed</c> — <b>5 khoá</b> từ AAR <c>0.2.0-dev</c>.
    ///
    /// <para><b>Không suy <see cref="Phase"/> từ mã lỗi.</b> Native khai tường minh; một bảng
    /// suy-lại sẽ sai ngay lần đầu lib thêm mã mới, vì mã mới rơi vào nhánh default rồi bị đếm
    /// nhầm vào fill rate. AAR cũ hơn 0.2.0 không có khoá này ⇒ <see cref="Phase"/> rỗng và
    /// <see cref="IsDisplayError"/> trả false — không đoán.</para>
    /// </summary>
    public readonly struct FGNativeAdError
    {
        public readonly int Code;
        public readonly string Message;
        public readonly string Domain;

        /// <summary><c>"load"</c> | <c>"show"</c> | <c>"config"</c>. Rỗng nếu AAR cũ hơn 0.2.0.</summary>
        public readonly string Phase;

        /// <summary><c>"lib"</c> | <c>"admob"</c>. Rỗng nếu AAR cũ, hoặc nếu chính JSON parse hỏng.</summary>
        public readonly string Source;

        public readonly string RawJson;

        public FGNativeAdError(int code, string message, string domain, string rawJson,
            string phase = "", string source = "")
        {
            Code = code;
            Message = message ?? string.Empty;
            Domain = domain ?? string.Empty;
            RawJson = rawJson ?? string.Empty;
            Phase = phase ?? string.Empty;
            Source = source ?? string.Empty;
        }

        /// <summary>
        /// Lỗi của AdMob — chỗ DUY NHẤT retry/backoff có nghĩa.
        ///
        /// <para>Đọc <see cref="Source"/> chứ không so <c>Code &gt; 0</c>: AdMob
        /// <c>ERROR_CODE_INTERNAL_ERROR</c> là <b>0</b>, trùng giá trị mặc định lúc parse hỏng, nên
        /// quy ước "âm = lib, dương = AdMob" không phủ được số 0. Và <see cref="Domain"/> là chuỗi
        /// do GMA quyết, không phải hợp đồng.</para>
        /// </summary>
        public bool IsFromAdMob => Source == "admob";

        /// <summary>Lỗi lúc SHOW, không phải lúc LOAD. Không đếm vào <c>ad_request</c>.</summary>
        public bool IsDisplayError => Phase == "show";

        /// <summary>Lỗi lúc LOAD. Đây là mẫu số của fill rate.</summary>
        public bool IsLoadError => Phase == "load";

        /// <summary>
        /// Lỗi cấu hình: <c>initialize</c>, hoặc <c>hide</c>/<c>destroy</c>/<c>openAdInspector</c>
        /// gọi khi chưa init / placement không khai. Đếm vào <c>ad_request</c> là bóp fill rate
        /// xuống bằng một thứ không liên quan tới ad.
        /// </summary>
        public bool IsConfigError => Phase == "config";

        public override string ToString() =>
            $"[{Code}] {Message} ({Domain}) phase={Phase} source={Source}";

#pragma warning disable 649 // JsonUtility gán bằng reflection — compiler không thấy.
        [Serializable]
        private class Dto
        {
            public int code;
            public string message;
            public string domain;
            public string phase;
            public string source;
        }
#pragma warning restore 649

        public static FGNativeAdError Parse(string json)
        {
            if (string.IsNullOrEmpty(json)) return new FGNativeAdError(0, "errorJson rỗng", "", json);
            try
            {
                var d = JsonUtility.FromJson<Dto>(json);
                if (d == null) return new FGNativeAdError(0, "errorJson không parse được", "", json);
                return new FGNativeAdError(d.code, d.message, d.domain, json, d.phase, d.source);
            }
            catch (Exception e)
            {
                return new FGNativeAdError(0, "errorJson không parse được: " + e.Message, "", json);
            }
        }
    }

    /// <summary>Nội dung <c>revenueJson</c> của <c>onAdRevenue</c> — 5 field, giữ đúng tên của AAR.</summary>
    public readonly struct FGNativeAdRevenue
    {
        public readonly string AdUnit;

        /// <summary>Giá trị theo MICRO đơn vị tiền (AdMob trả kiểu này).</summary>
        public readonly long AdValueMicros;

        public readonly string CurrencyCode;

        /// <summary>0 UNKNOWN · 1 ESTIMATED · 2 PUBLISHER_PROVIDED · 3 PRECISE.</summary>
        public readonly int PrecisionType;

        /// <summary>Adapter thật sự fill. Đây là <c>ad_network</c> đúng, không phải "google_admob" chung chung.</summary>
        public readonly string MediationAdapterName;

        public readonly string RawJson;

        public FGNativeAdRevenue(string adUnit, long adValueMicros, string currencyCode,
            int precisionType, string mediationAdapterName, string rawJson)
        {
            AdUnit = adUnit ?? string.Empty;
            AdValueMicros = adValueMicros;
            CurrencyCode = currencyCode ?? string.Empty;
            PrecisionType = precisionType;
            MediationAdapterName = mediationAdapterName ?? string.Empty;
            RawJson = rawJson ?? string.Empty;
        }

        /// <summary>Chia MỘT chỗ: mỗi nơi tự chia <c>/1000000</c> là chỗ nào đó sẽ chia bằng int và ra 0.</summary>
        public double AdValue => AdValueMicros / 1000000.0;

        public override string ToString() =>
            $"{AdValue:F6} {CurrencyCode} (precision={PrecisionType}, adapter={MediationAdapterName})";

#pragma warning disable 649
        [Serializable]
        private class Dto
        {
            public string adUnit;
            public long adValue;
            public string currencyCode;
            public int precisionType;
            public string mediationAdapterName;
        }
#pragma warning restore 649

        public static FGNativeAdRevenue Parse(string json)
        {
            if (string.IsNullOrEmpty(json)) return new FGNativeAdRevenue("", 0, "", 0, "", json);
            try
            {
                var d = JsonUtility.FromJson<Dto>(json);
                if (d == null) return new FGNativeAdRevenue("", 0, "", 0, "", json);
                return new FGNativeAdRevenue(d.adUnit, d.adValue, d.currencyCode, d.precisionType,
                    d.mediationAdapterName, json);
            }
            catch (Exception)
            {
                return new FGNativeAdRevenue("", 0, "", 0, "", json);
            }
        }
    }

    public static class FGNativeStateParser
    {
        public static FGNativeAdState Parse(string wire)
        {
            switch (wire)
            {
                case "IDLE": return FGNativeAdState.Idle;
                case "LOADING": return FGNativeAdState.Loading;
                case "READY": return FGNativeAdState.Ready;
                case "SHOWING": return FGNativeAdState.Showing;
                case "FAILED": return FGNativeAdState.Failed;
                default: return FGNativeAdState.Unknown;
            }
        }
    }

    /// <summary>
    /// Sinh JSON bằng tay cho 2 payload gửi xuống AAR (<c>configJson</c>, <c>specJson</c>).
    ///
    /// <para><b>Mọi số BẮT BUỘC đi qua InvariantCulture.</b> <c>0.45f.ToString()</c> trên máy đặt
    /// locale Việt/Đức trả <c>"0,45"</c>; <c>org.json</c> bên Android đọc thành <c>0</c> ⇒ native
    /// trả <c>-3 "heightValue phải trong (0,1]"</c>. Bug chỉ tái hiện trên máy user đổi ngôn ngữ,
    /// gần như không tìm ra từ log.</para>
    /// </summary>
    internal static class FGNativeJson
    {
        internal static string Num(float v) => v.ToString("R", CultureInfo.InvariantCulture);

        internal static string Num(long v) => v.ToString(CultureInfo.InvariantCulture);

        internal static string Bool(bool v) => v ? "true" : "false";

        /// <summary>
        /// Bọc string thành JSON literal. Bắt buộc escape: <c>adUnitId</c>/<c>layout</c> do remote
        /// config đưa xuống nên có thể chứa ký tự lạ, và một dấu <c>"</c> lọt vào là hỏng cả JSON.
        /// </summary>
        internal static string Str(string v)
        {
            if (v == null) return "null";
            var sb = new StringBuilder(v.Length + 2);
            sb.Append('"');
            foreach (var c in v)
            {
                switch (c)
                {
                    case '"': sb.Append("\\\""); break;
                    case '\\': sb.Append("\\\\"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    case '\b': sb.Append("\\b"); break;
                    case '\f': sb.Append("\\f"); break;
                    default:
                        if (c < ' ')
                            sb.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                        else sb.Append(c);
                        break;
                }
            }
            sb.Append('"');
            return sb.ToString();
        }

        /// <summary>Wire value của enum = tên viết thường (native <c>lowercase()</c> rồi mới so).</summary>
        internal static string Enum<T>(T value) where T : struct =>
            value.ToString().ToLowerInvariant();
    }

    /// <summary>
    /// Toàn bộ hành vi hiển thị của MỘT lần <c>show</c>. Tên layout chỉ chọn thiết kế; chỗ này mới
    /// quyết hành vi.
    ///
    /// <para><b>Không có <c>Validate()</c> ở đây — cố ý.</b> Validate nằm ở native. Hai bộ luật song
    /// song thì kiểu gì cũng lệch, và bên lệch sẽ là bên C# (native mới là chỗ vẽ). Spec sai ⇒
    /// <c>onAdFailed(-3)</c> với message chỉ rõ field nào, và ad trong cache vẫn lành nên sửa rồi
    /// show lại được ngay.</para>
    /// </summary>
    public sealed class FGNativeDisplaySpec
    {
        /// <summary>Bắt buộc. Tên resource của AAR, vd <c>fg_fs</c>.</summary>
        public string Layout;

        public FGNativeAnchor Anchor = FGNativeAnchor.Bottom;
        public FGNativeHeightMode HeightMode = FGNativeHeightMode.Wrap;

        /// <summary>Chỉ khi <see cref="HeightMode"/> = Fraction. Phải trong (0, 1].</summary>
        public float HeightValue;

        public FGNativeCloseMode CloseMode = FGNativeCloseMode.Manual;

        /// <summary>Tới lúc nút X hiện. 0 = hiện ngay.</summary>
        public long CloseCountdownMs;

        /// <summary>&gt; 0 = tự đóng. <see cref="FGNativeCloseMode.Auto"/> bắt buộc &gt; 0.</summary>
        public long AutoCloseMs;

        public bool CloseOnClick;

        public FGNativeCloseLocked CloseLocked = FGNativeCloseLocked.Hide;

        public string[] Sequence;

        public int SequenceIndex;

        public long AutoNextMs;

        /// <summary>Làm tối phía sau VÀ kéo theo focus ⇒ back key đóng được ad.</summary>
        public bool Dim;

        /// <summary>
        /// Dừng game trong lúc ad hiển thị. Native lo phần touch-modal + back key; phần
        /// <c>Time.timeScale</c>/audio do SDK tự làm — xem <c>FGNativeAdsRouter</c>.
        /// </summary>
        public bool PauseGame;

        /// <summary>Chỉ khi <see cref="Anchor"/> = Coordinate. Ratio 0..1, gốc bottom-left.</summary>
        public float Y;

        /// <summary>
        /// Chỉ <c>fg_bn_expandable</c> dùng được. Layout khác thì native log warning và show bình thường.
        /// </summary>
        public bool Collapsible;

        /// <summary>Trạng thái lúc show xong. Chỉ đọc khi <see cref="Collapsible"/> = true.</summary>
        public bool ExpandOnActive;

        /// <summary>Nút chevron ẩn bao nhiêu ms rồi mới hiện. Chỉ đọc khi <see cref="Collapsible"/> = true.</summary>
        public long CollapseCountdownMs;

        /// <summary>Banner: cao theo nội dung, neo đáy.</summary>
        public static FGNativeDisplaySpec Wrap(string layout) => new FGNativeDisplaySpec
        {
            Layout = layout,
            HeightMode = FGNativeHeightMode.Wrap
        };

        /// <summary>MREC: cao theo tỉ lệ màn.</summary>
        public static FGNativeDisplaySpec Fraction(string layout, float heightValue) => new FGNativeDisplaySpec
        {
            Layout = layout,
            HeightMode = FGNativeHeightMode.Fraction,
            HeightValue = heightValue,
            Anchor = FGNativeAnchor.Center
        };

        /// <summary>Fullscreen: Fill kéo theo focus nên bật Dim luôn cho khớp hành vi interstitial.</summary>
        public static FGNativeDisplaySpec Fill(string layout) => new FGNativeDisplaySpec
        {
            Layout = layout,
            HeightMode = FGNativeHeightMode.Fill,
            Anchor = FGNativeAnchor.Center,
            Dim = true
        };

        /// <summary>
        /// Chỉ ghi field native thật sự đọc. Field lạ native bỏ qua im lặng, nhưng gửi rác thì log
        /// của native khó đọc lúc debug.
        /// </summary>
        public string ToJson()
        {
            var sb = new StringBuilder(256);
            sb.Append('{');
            sb.Append("\"layout\":").Append(FGNativeJson.Str(Layout));
            sb.Append(",\"anchor\":").Append(FGNativeJson.Str(FGNativeJson.Enum(Anchor)));
            sb.Append(",\"heightMode\":").Append(FGNativeJson.Str(FGNativeJson.Enum(HeightMode)));
            sb.Append(",\"heightValue\":").Append(FGNativeJson.Num(HeightValue));
            sb.Append(",\"closeMode\":").Append(FGNativeJson.Str(FGNativeJson.Enum(CloseMode)));
            sb.Append(",\"closeCountdownMs\":").Append(FGNativeJson.Num(CloseCountdownMs));
            sb.Append(",\"autoCloseMs\":").Append(FGNativeJson.Num(AutoCloseMs));
            sb.Append(",\"closeOnClick\":").Append(FGNativeJson.Bool(CloseOnClick));
            sb.Append(",\"closeLocked\":").Append(FGNativeJson.Str(FGNativeJson.Enum(CloseLocked)));
            if (Sequence != null && Sequence.Length > 0)
            {
                sb.Append(",\"sequence\":[");
                for (int i = 0; i < Sequence.Length; i++)
                {
                    if (i > 0) sb.Append(',');
                    sb.Append(FGNativeJson.Str(Sequence[i]));
                }
                sb.Append(']');
                sb.Append(",\"sequenceIndex\":").Append(FGNativeJson.Num((long)SequenceIndex));
                sb.Append(",\"autoNextMs\":").Append(FGNativeJson.Num(AutoNextMs));
            }
            sb.Append(",\"dim\":").Append(FGNativeJson.Bool(Dim));
            sb.Append(",\"collapsible\":").Append(FGNativeJson.Bool(Collapsible));
            sb.Append(",\"expandOnActive\":").Append(FGNativeJson.Bool(ExpandOnActive));
            sb.Append(",\"collapseCountdownMs\":").Append(FGNativeJson.Num(CollapseCountdownMs));
            sb.Append(",\"pauseGame\":").Append(FGNativeJson.Bool(PauseGame));

            // x/y chỉ gửi khi anchor=coordinate: gửi kèm ở anchor khác chỉ làm native log
            // "x/y bị bỏ qua" mỗi lần show, che mất log thật.
            if (Anchor == FGNativeAnchor.Coordinate)
            {
                sb.Append(",\"x\":0");
                sb.Append(",\"y\":").Append(FGNativeJson.Num(Y));
            }

            sb.Append('}');
            return sb.ToString();
        }

        public override string ToString() => ToJson();
    }
}
