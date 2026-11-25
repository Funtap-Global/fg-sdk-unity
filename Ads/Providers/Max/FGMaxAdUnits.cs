using System.Collections.Generic;
using FunGlobalSDK.Config;

namespace FunGlobalSDK.Ads.Providers.Max
{
    /// <summary>
    /// Một tầng giá sàn đã phân giải: tên tầng + ad unit id của nền tảng hiện tại.
    /// Tên đi thẳng vào param <c>floor</c> của mọi event tracking phát ra từ MAX.
    /// </summary>
    internal sealed class FGMaxFloor
    {
        public string Name = FGMaxFloors.All;
        public string Id = "";
    }

    /// <summary>Một ad unit của MAX.</summary>
    internal sealed class FGMaxAdUnit
    {
        /// <summary>
        /// Ad unit "phẳng" của format — cái mà bốn format không chia tầng vẫn dùng.
        ///
        /// <para>Với format CÓ chia tầng thì đây là id của tầng đầu tiên, giữ lại chỉ để log và để
        /// những đường code chưa biết đến tầng vẫn có một giá trị hợp lệ. Đường chạy thật đọc
        /// <see cref="Floors"/>.</para>
        /// </summary>
        public string Id = "";

        public bool Enabled;

        /// <summary>
        /// Các tầng giá sàn, xếp từ CAO xuống THẤP — thứ tự này chính là thứ tự thử load.
        ///
        /// <para><b>Luôn có ít nhất một phần tử khi unit có id</b>, kể cả format không chia tầng:
        /// lúc đó danh sách có đúng một tầng tên <see cref="FGMaxFloors.All"/> mang chính
        /// <see cref="Id"/>. Chuẩn hoá như vậy để provider chỉ có MỘT đường chạy — không phải rẽ
        /// nhánh "có tầng / không tầng" ở mọi chỗ load, show và tracking.</para>
        /// </summary>
        public List<FGMaxFloor> Floors = new List<FGMaxFloor>();

        /// <summary>Số tầng thực sự. 0 khi unit không có id nào hợp lệ.</summary>
        public int FloorCount => Floors?.Count ?? 0;

        /// <summary>
        /// true khi format này thật sự chia tầng (nhiều hơn một tầng). Chỉ dùng cho log — đường
        /// chạy không cần biết, vì danh sách một phần tử chạy y hệt danh sách ba phần tử.
        /// </summary>
        public bool IsTiered => FloorCount > 1;

        /// <summary>Tầng ở vị trí <paramref name="index"/>, hoặc null nếu ngoài khoảng.</summary>
        public FGMaxFloor FloorAt(int index)
        {
            if (Floors == null || index < 0 || index >= Floors.Count) return null;
            return Floors[index];
        }

        /// <summary>
        /// Tên tầng ứng với một ad unit id, hoặc <c>null</c> nếu id không thuộc unit này.
        ///
        /// <para>Trả <c>null</c> chứ không phải <c>"all"</c> để nơi gọi phân biệt được "id của format
        /// khác" với "format này không chia tầng" — chuỗi <c>"all"</c> chỉ được điền ở đúng một chỗ,
        /// sau khi đã hỏi hết mọi unit.</para>
        /// </summary>
        public string FloorNameOf(string adUnitId)
        {
            if (string.IsNullOrEmpty(adUnitId) || Floors == null) return null;

            foreach (var f in Floors)
            {
                if (f != null && f.Id == adUnitId) return f.Name;
            }

            return null;
        }
    }

    /// <summary>
    /// Ad unit của MAX, đã phân giải theo nền tảng — thay cho <c>FGMaxMediationConfig</c> cũ.
    ///
    /// <para>Sống ở assembly ads chứ không ở config: đây là hình dạng riêng của MAX, không phải
    /// schema của file JSON. Orchestrator đọc config rồi đổ vào đây, nên MAX provider không cần biết
    /// file config trông như thế nào.</para>
    ///
    /// <para>Không có <c>IsAutoLoad</c>: nạp sẵn lúc init do orchestrator điều khiển ở một chỗ duy
    /// nhất (<c>behavior.autoLoadOnReady</c>) cho mọi provider. Để mỗi provider tự nạp thì bật/tắt
    /// phải sửa n nơi, và hai bên cùng nạp là request bị nhân đôi.</para>
    /// </summary>
    internal sealed class FGMaxAdUnits
    {
        public string SdkKey = "";

        /// <summary>formats.banner.adaptive — MAX phai biet truoc khi CreateBanner.</summary>
        public bool AdaptiveBanner = true;

        /// <summary>
        /// formats.banner.position — "top" | "bottom". Cung mot gia tri voi AdMob doc, de banner
        /// khong nhay cho khi ad ra tu provider khac.
        /// </summary>
        public string BannerPosition = "bottom";

        public FGMaxAdUnit Interstitial = new FGMaxAdUnit();
        public FGMaxAdUnit Rewarded = new FGMaxAdUnit();
        public FGMaxAdUnit Banner = new FGMaxAdUnit();
        public FGMaxAdUnit AppOpen = new FGMaxAdUnit();
        public FGMaxAdUnit MRec = new FGMaxAdUnit();

        /// <summary>
        /// Tên tầng của một ad unit id bất kỳ, hoặc <see cref="FGMaxFloors.All"/> nếu id không thuộc
        /// format nào có chia tầng.
        ///
        /// <para>Chỉ hỏi hai format có tầng. Ba format còn lại luôn ra <c>"all"</c> nên hỏi chúng chỉ
        /// tốn vòng lặp — và nếu về sau có format thứ ba chia tầng thì thêm đúng một dòng ở đây,
        /// không phải đi sửa từng chỗ gọi tracking.</para>
        /// </summary>
        public string FloorOf(string adUnitId)
        {
            return Interstitial?.FloorNameOf(adUnitId)
                   ?? Rewarded?.FloorNameOf(adUnitId)
                   ?? FGMaxFloors.All;
        }
    }
}
