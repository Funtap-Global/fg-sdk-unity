using System;
using System.Collections.Generic;
using UnityEngine;

namespace FunGlobalSDK.Config
{
    /// <summary>
    /// Schema của <c>Assets/Resources/fg_ads_config.json</c> (configVersion = 2).
    ///
    /// <para><b>Ràng buộc nền:</b> <see cref="JsonUtility"/> không đọc được <c>Dictionary</c>, nên mọi
    /// thứ "khoá là dữ liệu" (danh sách vị trí) bắt buộc là mảng có field <c>group</c> bên trong.
    /// Loader index hoá thành <c>Dictionary</c> một lần lúc load — đọc file thì tuyến tính, tra cứu
    /// lúc chạy thì O(1).</para>
    ///
    /// <para><b>Ràng buộc thứ hai:</b> field thiếu = giá trị mặc định, không báo gì. Đây là nguồn bug
    /// im lặng lớn nhất của v1, nên <see cref="FGConfigValidator"/> là bắt buộc chứ không tuỳ chọn.</para>
    /// </summary>
    [Serializable]
    public class FGAdsConfig
    {
        public int configVersion;

        /// <summary>Cổng tắt toàn bộ ads. Khác với việc tắt từng format.</summary>
        public bool enabled = true;

        /// <summary>
        /// Nước mà AdMob bị chặn hoàn toàn (vd RU): mọi request AdMob fill 0%, chỉ tốn timeout.
        /// LỌC mảng <see cref="providers"/> chứ không thay nó — xem <see cref="FGAdsRuntimeConfig"/>.
        /// </summary>
        public string[] maxOnlyCountries;

        public FGProviderList providers = new FGProviderList();

        /// <summary>
        /// SDK key của AppLovin MAX. MỘT chuỗi cho cả app — AppLovin cấp key theo ACCOUNT, không
        /// theo nền tảng, nên tách android/ios chỉ tạo cơ hội cho hai giá trị lệch nhau rồi một
        /// nền tảng init fail.
        ///
        /// <para>Khác <see cref="admobAppId"/>: AdMob app id thì thật sự khác nhau giữa 2 nền tảng
        /// (mỗi app trên AdMob console là một entry riêng), nên field đó vẫn tách.</para>
        /// </summary>
        public string maxSdkKey = "";
        public FGPlatformString admobAppId = new FGPlatformString();

        public FGAdsBehavior behavior = new FGAdsBehavior();
        public FGFormatSet formats = new FGFormatSet();

        public FGMaxUnits max = new FGMaxUnits();
        public FGAdmobUnits admob = new FGAdmobUnits();
    }

    /// <summary>
    /// Danh sách provider có THỨ TỰ, tách theo nền tảng. Thay cho <c>MediationType</c> enum của v1:
    /// enum không biểu diễn được tổ hợp mới (vd admob + native, không max), còn mảng thì biểu diễn
    /// được mọi tổ hợp và làm thứ tự ưu tiên hiện rõ thay vì bị mã hoá trong một cái tên.
    /// </summary>
    [Serializable]
    public class FGProviderList
    {
        public string[] android;
        public string[] ios;
    }

    /// <summary>Một giá trị khác nhau giữa 2 nền tảng. Rỗng = không cấu hình.</summary>
    [Serializable]
    public class FGPlatformString
    {
        public string android;
        public string ios;
    }

    [Serializable]
    public class FGAdsBehavior
    {
        public int retryBaseSeconds = 4;
        public int retryMaxSeconds = 64;
        public int retryMaxAttempts = 6;

        // autoLoadOnReady BỎ ở 4.0.0.
        //
        // Một cờ ở tầng behavior chỉ trả lời được "nạp sẵn hay không" cho CẢ hệ thống, nên luật nạp
        // phải hardcode phần còn lại: mọi format đang bật, và với inter/appOpen thì đúng group ĐẦU.
        // Muốn nạp sẵn group thứ hai, hoặc muốn banner nạp mà inter thì không, đều phải sửa code.
        //
        // Giờ mỗi object ads tự khai autoLoad: FGFormatBehavior.autoLoad cho cả format,
        // FGPositionEntry.autoLoad cho từng group AdMob, FGNativeEntry.autoLoad cho từng vị trí
        // native. Luật nạp đọc thẳng từ config, không còn chỗ nào trong code quyết hộ.
    }

    /// <summary>
    /// Phần hành vi mà MỌI format đều có. Không chứa id — tắt <c>formats.mrec.enabled</c> là tắt
    /// MRec ở cả MAX lẫn AdMob.
    ///
    /// <para><b>Chia thành 4 class thay vì một class dùng chung.</b> Dùng chung thì
    /// <see cref="JsonUtility"/> ghi ĐỦ mọi field cho mọi format, nên file config có
    /// <c>"adaptive": false</c> trong <c>interstitial</c> và <c>"position": ""</c> trong
    /// <c>rewarded</c> — những khoá không ai đọc. Người sửa config không có cách nào biết field nào
    /// thật, field nào là rác của bộ khung; và mỗi lần thêm field cho một format là làm bẩn năm
    /// format còn lại. Kế thừa thì JsonUtility vẫn ghi field lớp cha trước, nên thứ tự trong file
    /// giữ nguyên.</para>
    /// </summary>
    [Serializable]
    public class FGFormatBehavior
    {
        public bool enabled;

        /// <summary>
        /// Nạp sẵn format này ngay khi provider init xong, không đợi game gọi Load.
        ///
        /// <para><b>Công tắc TỔNG của format.</b> Với format không chia group (rewarded / banner /
        /// mrec) thì đây là cờ duy nhất. Với inter / appOpen / native, nó AND với cờ của từng entry
        /// (<see cref="FGPositionEntry.autoLoad"/>, <see cref="FGNativeEntry.autoLoad"/>) — tắt ở
        /// đây là tắt sạch format, không entry nào bật riêng được.</para>
        ///
        /// <para>Mặc định <c>true</c>: thiếu key trong JSON là "không có ý kiến", không phải "tắt".
        /// Default <c>false</c> thì một lần dọn config lỡ tay là lần Show đầu tiên nào cũng trượt vì
        /// chưa có hàng.</para>
        /// </summary>
        public bool autoLoad = true;
    }

    /// <summary>
    /// Format full màn: interstitial / rewarded / appOpen. Riêng ba thằng này có khái niệm "ad
    /// đóng", nên chỉ ba thằng này có <see cref="autoReloadAfterClose"/>.
    /// </summary>
    [Serializable]
    public class FGFullscreenFormat : FGFormatBehavior
    {
        /// <summary>
        /// Tự nạp lại ngay sau khi ad đóng. <b>Chỉ AdMob đọc</b> — MAX nạp lại vô điều kiện sau
        /// <c>OnAdHidden</c> và không đọc cờ nào.
        ///
        /// <para>Mặc định <c>true</c>: thiếu field này nghĩa là "giữ hành vi thường", không phải
        /// "tắt tự nạp lại". Để default <c>false</c> thì một lần dọn config lỡ tay là ad chỉ show
        /// được đúng một lần rồi im — hỏng theo kiểu không ai thấy.</para>
        /// </summary>
        public bool autoReloadAfterClose = true;
    }

    /// <summary>
    /// Banner. Chỉ nó có <see cref="adaptive"/> — MRec kích thước cố định 300×250, ba format full
    /// màn thì chiếm cả màn.
    /// </summary>
    [Serializable]
    public class FGBannerFormat : FGFormatBehavior
    {
        /// <summary>Chiều cao theo bề ngang màn thay vì cố định 320×50. Cả MAX lẫn AdMob đều đọc.</summary>
        public bool adaptive;

        /// <summary>
        /// "top" | "bottom".
        ///
        /// <para>Ở tầng format chứ không phải tầng provider: banner nằm đâu là quyết định về bố cục
        /// game, và MAX với AdMob mà đặt hai chỗ khác nhau thì banner nhảy vị trí mỗi lần đổi
        /// provider — không ai muốn thế, nhưng schema cũ cho phép.</para>
        ///
        /// <para>MRec KHÔNG có field này: vị trí của nó do game đặt lúc chạy bằng
        /// <c>UpdateMRecPosition</c> theo toạ độ của một object trong scene. Banner thì ngược lại —
        /// nó dính mép màn, không neo vào object nào.</para>
        /// </summary>
        public string position;
    }

    [Serializable]
    public class FGFormatSet
    {
        public FGFullscreenFormat interstitial = new FGFullscreenFormat();
        public FGFullscreenFormat rewarded = new FGFullscreenFormat();
        public FGFullscreenFormat appOpen = new FGFullscreenFormat();
        public FGBannerFormat banner = new FGBannerFormat();

        /// <summary>
        /// MRec chỉ có <c>enabled</c> + <c>autoLoad</c>, không có <c>position</c>: game đặt vị trí
        /// lúc chạy bằng <c>UpdateMRecPosition</c> theo toạ độ một object trong scene. MAX cũng chưa
        /// bao giờ đọc field đó — nó hardcode <c>AdViewPosition.Centered</c> lúc CreateMRec.
        /// </summary>
        public FGFormatBehavior mrec = new FGFormatBehavior();

        /// <summary>
        /// Native chỉ dùng <c>enabled</c> + <c>autoLoad</c>. Vị trí và luật nạp lại nằm ở TỪNG entry
        /// (<see cref="FGNativeEntry.position"/>, <see cref="FGNativeEntry.reloadAfterClose"/>) — mỗi
        /// vị trí native là một chỗ khác nhau trên màn, không dùng chung một giá trị cho cả format
        /// được.
        /// </summary>
        public FGFormatBehavior native = new FGFormatBehavior();
    }

    /// <summary>
    /// Một ad unit dùng chung cho cả format — MAX tự chạy waterfall bên trong nên không chia group.
    /// Vị trí banner/mrec không nằm ở đây mà ở <see cref="FGFormatBehavior.position"/>.
    /// </summary>
    [Serializable]
    public class FGSimpleUnit
    {
        public string android;
        public string ios;
    }

    /// <summary>
    /// Tên tầng dùng khi format KHÔNG chia tầng. Nằm ở tầng config vì cả provider lẫn tracking
    /// đều đọc — hai bên hardcode hai chuỗi khác nhau là báo cáo vỡ mà không ai thấy.
    /// </summary>
    public static class FGMaxFloors
    {
        public const string All = "all";
    }

    /// <summary>
    /// Một tầng giá sàn của MAX. Chỉ interstitial / rewarded có — ba format còn lại dùng
    /// <see cref="FGSimpleUnit"/> như cũ.
    ///
    /// <para><b>Vì sao là mảng có tên chứ không phải ba field high/medium/low:</b> tên tầng đi
    /// thẳng vào param <c>floor</c> của tracking, nên nó là DỮ LIỆU chứ không phải tên biến. Mảng
    /// cho phép khai 2 tầng hay 4 tầng mà không sửa code, và <b>thứ tự trong mảng chính là thứ tự
    /// load</b> — đọc file là biết tầng nào thử trước, không phải tra ngược sang code.</para>
    ///
    /// <para>Không khai (hoặc mảng rỗng) thì format chạy nguyên như cũ với một unit duy nhất lấy
    /// từ <see cref="FGMaxUnits.interstitial"/> / <see cref="FGMaxUnits.rewarded"/>, và
    /// <c>floor</c> của tracking là <c>"all"</c>. Config cũ vì thế không phải sửa gì.</para>
    /// </summary>
    [Serializable]
    public class FGMaxFloorUnit
    {
        /// <summary>Tên tầng — vd "high" | "medium" | "low". Đi thẳng vào param tracking.</summary>
        public string floor;

        public string android;
        public string ios;
    }

    [Serializable]
    public class FGMaxUnits
    {
        public FGSimpleUnit interstitial = new FGSimpleUnit();
        public FGSimpleUnit rewarded = new FGSimpleUnit();
        public FGSimpleUnit banner = new FGSimpleUnit();
        public FGSimpleUnit mrec = new FGSimpleUnit();
        public FGSimpleUnit appOpen = new FGSimpleUnit();

        /// <summary>
        /// Các tầng giá sàn của interstitial, xếp từ CAO xuống THẤP. Rỗng = không chia tầng,
        /// dùng <see cref="interstitial"/>. Xem <see cref="FGMaxFloorUnit"/>.
        /// </summary>
        public FGMaxFloorUnit[] interstitialFloors;

        /// <summary>Như <see cref="interstitialFloors"/>, cho rewarded.</summary>
        public FGMaxFloorUnit[] rewardedFloors;
    }

    /// <summary>
    /// Một ad unit, mang MỘT tên group. Game gọi <c>ShowInterstitial("inter_01")</c> —
    /// <c>group</c> là khoá định tuyến duy nhất và cũng là <c>placement</c> gửi lên tracking.
    ///
    /// <para><b>Vì sao một tên chứ không phải mảng vị trí:</b> trước kia <c>pos</c> là mảng
    /// (<c>["gameover", "menu_play"]</c>) nên nhiều vị trí trong game trỏ về một unit. Nhìn lời gọi
    /// <c>ShowInterstitial("gameover")</c> thì không biết nó ăn id nào — phải mở config dò ngược qua
    /// n entry. Một entry một tên thì tên chính là câu trả lời: đổi tên là đổi unit, và
    /// dashboard AdMob đọc thẳng được vì <c>placement</c> trùng tên group.</para>
    ///
    /// <para>Muốn hai chỗ trong game dùng chung một unit thì cả hai truyền cùng một <c>group</c>.
    /// Muốn tách báo cáo thì khai hai entry — dù trỏ cùng một <c>android</c>/<c>ios</c> id.</para>
    ///
    /// <para><b>Chỉ AdMob đọc khối này.</b> MAX cấp một unit cho cả format và tự chạy waterfall bên
    /// trong, nên <c>Resolve</c> bỏ qua group khi provider là MAX — truyền gì cũng ra cùng một unit.
    /// Group sai hoặc không truyền thì AdMob lấy <b>group đầu tiên</b>, không phải bỏ show.</para>
    ///
    /// <para>Luật bắt buộc: <c>group</c> duy nhất trong cùng một format.</para>
    /// </summary>
    [Serializable]
    public class FGPositionEntry
    {
        public string group;
        public bool enabled;
        public string android;
        public string ios;

        /// <summary>
        /// Nạp sẵn group này lúc provider init xong. AND với
        /// <see cref="FGFormatBehavior.autoLoad"/>.
        ///
        /// <para><b>Trước 4.0.0 chỗ này không tồn tại</b> và SDK hardcode "nạp group ĐẦU TIÊN".
        /// Group thứ hai trở đi muốn có hàng thì game phải tự gọi <c>LoadInterstitial("inter_02")</c>
        /// — mà không gọi thì <c>Show</c> trượt im lặng, vì Show không tự kích hoạt load.</para>
        ///
        /// <para>Mặc định <c>true</c>. Nghĩa là config cũ (không có key) giờ nạp sẵn <b>mọi</b> group
        /// đang bật thay vì đúng group đầu — nhiều request hơn lúc vào game. Đó là đánh đổi có chủ
        /// đích: hụt hàng lúc Show tốn doanh thu thật, còn thừa một request thì không. Group hiếm
        /// dùng thì khai <c>false</c>, đừng để SDK đoán hộ.</para>
        /// </summary>
        public bool autoLoad = true;

        /// <summary>
        /// Nạp lại ad unit của RIÊNG group này ngay sau khi ad đóng. Chỉ AdMob đọc — MAX một unit cho
        /// cả format nên không có gì để tách.
        ///
        /// <para><b>AND với <see cref="FGFormatBehavior.autoReloadAfterClose"/>, không đè lên nó.</b>
        /// Cờ format là công tắc tổng, cờ này là quyền từ chối của từng group. Nếu để entry đè format
        /// thì mọi entry cũ — vốn không có key này nên mang giá trị mặc định <c>true</c> — sẽ lật ngược
        /// những config đang cố ý tắt tự nạp ở tầng format. AND giữ nguyên hành vi của mọi file đang
        /// chạy. Đổi lại: format tắt thì không group nào bật riêng được, mà đó cũng đúng ý người tắt
        /// cả format.</para>
        ///
        /// <para>Mặc định <c>true</c> vì lý do giống <see cref="FGFormatBehavior.autoReloadAfterClose"/>:
        /// thiếu key trong JSON là "không có ý kiến", không phải "tắt".</para>
        ///
        /// <para><b>Đơn vị thực thi là ad unit, không phải group.</b> Provider giữ ad theo id và nạp
        /// lại theo id, nên hai group trỏ CHUNG một id thì chỉ cần một bên bật là unit được giữ ấm.
        /// Nghe như thua thiệt cho bên tắt, nhưng đúng ý: tắt cờ này là để khỏi phí request cho unit
        /// ít dùng — mà unit đang được group khác dùng liên tục thì nó không ít dùng. Muốn tách thật
        /// thì tách id.</para>
        /// </summary>
        public bool autoReloadAfterClose = true;
    }

    /// <summary>
    /// Một entry native. Hai loại native dùng chung class nhưng KHÔNG dùng chung field:
    /// <c>fullscreen</c> đọc <see cref="closeDelaySeconds"/> + <see cref="reloadAfterClose"/>,
    /// <c>inline</c> đọc <see cref="position"/> + <see cref="reloadSeconds"/>.
    /// Tách bằng hai mảng ở <see cref="FGNativeUnits"/> chứ không bằng field phân loại — nhìn file là
    /// biết loại nào, không phải đoán qua tên layout.
    /// </summary>
    [Serializable]
    public class FGNativeEntry
    {
        /// <summary>
        /// Tên group của vị trí này — khoá cho mọi API native (<c>LoadNativeAd</c>,
        /// <c>ShowNativeInter</c>, <c>ShowNativeInline</c>, <c>HideNativeAd</c>), khoá gửi xuống AAR
        /// trong <c>placements[].id</c>, và <c>placement</c> của tracking. Duy nhất trên CẢ hai mảng
        /// <c>fullscreen</c> và <c>inline</c> — xem <see cref="FGPositionEntry.group"/>.
        ///
        /// <para>Khác inter/appOpen ở một điểm: native KHÔNG có fallback về group đầu. Gọi sai tên là
        /// không có gì xảy ra, vì mỗi group native là một vị trí vật lý trên màn hình — lỡ vẽ banner
        /// khi game xin full màn thì tệ hơn hẳn việc không vẽ gì.</para>
        /// </summary>
        public string group;

        public bool enabled;

        /// <summary>
        /// Nạp sẵn vị trí này lúc native init xong. AND với <see cref="FGFormatBehavior.autoLoad"/>
        /// của <c>formats.native</c>.
        ///
        /// <para><b>Mặc định <c>false</c> — khác hai họ kia.</b> Trước 4.0.0 native KHÔNG nạp sẵn
        /// gì cả, kể cả khi cờ auto-load toàn cục đang bật, và đó là quyết định đúng: mỗi group
        /// native là một vị trí VẬT LÝ trên màn hình mà game chủ động chọn hiện, không phải một
        /// format mà SDK biết chắc sẽ được gọi. Nạp sẵn cả 5 vị trí lúc init là 5 request thật cho
        /// những chỗ có thể không bao giờ dùng tới.</para>
        ///
        /// <para>Default <c>true</c> ở đây sẽ lặng lẽ bật lại đúng cái đã cố tình tắt cho mọi config
        /// đang chạy. Muốn nạp sẵn thì khai <c>true</c> — cho đúng vị trí chắc chắn sẽ hiện, vd
        /// banner ở màn chính.</para>
        /// </summary>
        public bool autoLoad;

        /// <summary>
        /// Tên resource layout của AAR, vd <c>fg_fs</c>. Đi THẲNG xuống
        /// <c>show()</c> — SDK không giữ danh sách layout nào, tên sai thì native trả <c>-2</c> kèm
        /// đúng tên sai và chỉ vị trí này chết.
        /// </summary>
        public string layout;

        /// <summary>Chỉ dùng cho native đóng được. Giây trước khi nút tắt hiện ra.</summary>
        public int closeDelaySeconds;

        /// <summary>Chỉ dùng cho native full màn.</summary>
        public bool reloadAfterClose;

        public bool closeOnClick;

        public string[] nextIds;

        public int autoNextSeconds;

        public bool dimCloseButton;

        /// <summary>Chỉ dùng cho native inline. "top" | "bottom" | "center".</summary>
        public string position;

        /// <summary>Chỉ dùng cho native inline. Nạp lại sau bao nhiêu giây hiển thị.</summary>
        public int reloadSeconds;

        /// <summary>
        /// Chiều cao theo tỉ lệ màn, trong (0, 1]. Chỉ dùng cho native inline.
        ///
        /// <para><b>Chính field này quyết <c>heightMode</c></b>: có giá trị ⇒ <c>fraction</c> (họ
        /// MREC), để trống ⇒ <c>wrap</c> (họ banner, cao theo nội dung). SDK không tra tên layout để
        /// đoán — config nói thẳng nó muốn ad cao bao nhiêu.</para>
        ///
        /// <para><c>fg_mrec</c> chia 3 khối <c>layout_weight</c> nên cân ở <c>0.35</c> và vẫn đẹp
        /// ở <c>0.45</c>.</para>
        /// </summary>
        public float heightFraction;

        /// <summary>
        /// Nạp ad MỚI khi user quay máy, để native đổi sang bản <c>layout-land/</c>.
        ///
        /// <para>Mặc định <c>false</c> vì mỗi lần quay tốn <b>một request ad thật</b>. Chỉ bật cho
        /// layout thật sự CÓ bản landscape trong AAR và sai chiều đủ xấu để đáng đổi — layout dùng
        /// chung một bố cục cho cả hai chiều thì bật là đốt request mà không được gì.</para>
        ///
        /// <para>Ở config chứ không phải bảng tra trong SDK: đây là quyết định vận hành (đánh đổi
        /// fill rate lấy bố cục), và SDK không có cách nào biết layout nào có bản landscape mà không
        /// chép lại nội dung AAR — chép là để nó cũ.</para>
        /// </summary>
        public bool reloadOnRotate;

        /// <summary>
        /// Chỉ có tác dụng với layout <c>fg_bn_expandable</c>: banner thấp lúc đầu, mở ra thì có thêm
        /// khối media. Layout khác thì native log warning rồi show bình thường.
        ///
        /// <para>⚠️ <b>User KHÔNG tự mở rộng được</b>: lúc thu gọn banner không có nút nào. Mở rộng là
        /// việc của game — <see cref="expandOnActive"/> lúc show, hoặc
        /// <c>FGSDK.SetNativeExpanded(pos, true)</c> lúc chạy. Bật cờ này với
        /// <c>expandOnActive = false</c> rồi không bao giờ gọi SetNativeExpanded thì
        /// banner chạy y như <c>fg_bn</c>: không lỗi, không log, chỉ là nó không bao giờ to lên.</para>
        /// </summary>
        public bool collapsible;

        /// <summary>
        /// Trạng thái lúc show xong: <c>true</c> = mở sẵn (to), <c>false</c> = thu gọn.
        /// Chỉ đọc khi <see cref="collapsible"/> = true.
        /// </summary>
        public bool expandOnActive;

        /// <summary>
        /// Nút THU GỌN ẩn bao nhiêu GIÂY <b>kể từ lúc MỞ</b>, rồi mới hiện. Không hiện số đếm.
        /// Chỉ đọc khi <see cref="collapsible"/> = true.
        ///
        /// <para>⚠️ Mốc là lúc <b>mở</b>, không phải lúc show: mỗi lần mở là một lần đếm mới, thu lại
        /// giữa chừng thì huỷ. Khác <see cref="closeDelaySeconds"/> của nút X — cái đó đếm từ lúc show.</para>
        /// </summary>
        public int collapseDelaySeconds;

        /// <summary>AdMob only — native không có iOS nên chỉ một id.</summary>
        public string id;

        /// <summary>
        /// Entry này muốn ad cao theo tỉ lệ màn (họ MREC) hay cao theo nội dung (họ banner).
        /// Đây là toàn bộ căn cứ để chọn <c>heightMode</c> — không tra tên layout.
        /// </summary>
        public bool UsesHeightFraction => heightFraction > 0f && heightFraction <= 1f;
    }

    [Serializable]
    public class FGNativeUnits
    {
        /// <summary>Thay inter / appOpen. Có nút tắt sau <c>closeDelaySeconds</c>.</summary>
        public FGNativeEntry[] fullscreen;

        /// <summary>Thay banner / mrec. Không có nút tắt, tự nạp lại sau <c>reloadSeconds</c>.</summary>
        public FGNativeEntry[] inline;
    }

    /// <summary>
    /// AdMob. Chỉ <b>inter</b>, <b>appOpen</b> và <b>native</b> chia group; rewarded / banner / mrec
    /// mỗi format một unit.
    ///
    /// <para>Ranh giới này theo <b>cách game gọi</b>, không phải theo sự đối xứng của schema. Inter và
    /// appOpen bắn ở nhiều thời điểm khác giá trị nhau nên tách unit thì báo cáo mới đọc được. Còn
    /// rewarded thì người chơi chủ động bấm xem (một loại lưu lượng), banner và mrec thì nằm sẵn
    /// trên màn — chia group cho chúng chỉ đẻ ra tham số phải truyền mà không có gì để chọn.</para>
    /// </summary>
    [Serializable]
    public class FGAdmobUnits
    {
        public FGSimpleUnit rewarded = new FGSimpleUnit();
        public FGSimpleUnit banner = new FGSimpleUnit();
        public FGSimpleUnit mrec = new FGSimpleUnit();

        /// <summary>Mảng thẳng, không bọc thêm một tầng object — giống <c>native.fullscreen</c>.</summary>
        public FGPositionEntry[] interstitial;
        public FGPositionEntry[] appOpen;

        public FGNativeUnits native = new FGNativeUnits();
    }

    // ──────────────────────────────────────────────────────────────────────────

    public enum FGAdProvider
    {
        Unknown = 0,
        Max = 1,
        AdMob = 2,
        Native = 3
    }

    /// <summary>
    /// Kết quả phân giải <c>(format, pos)</c> → ad unit cụ thể. Đây là thứ tầng ads nhận được;
    /// nó không đọc config nữa.
    /// </summary>
    public sealed class FGResolvedUnit
    {
        public FGAdProvider Provider;
        public FGAdFormat Format;
        public string AdUnitId;

        /// <summary>Group game truyền vào (đã khớp), hoặc group của entry fallback.</summary>
        public string Group;

        /// <summary>true khi group truyền vào không khớp entry nào và đã rơi về entry đầu tiên.</summary>
        public bool IsFallback;

        /// <summary>Chỉ có giá trị với native.</summary>
        public FGNativeEntry NativeEntry;

        public bool IsValid => !string.IsNullOrEmpty(AdUnitId);

        public override string ToString() =>
            $"{Provider}/{Format} group='{Group}' unit='{AdUnitId}'{(IsFallback ? " (fallback)" : "")}";
    }

    /// <summary>
    /// Một tầng giá sàn của MAX đã phân giải theo nền tảng: tên tầng + ad unit id.
    /// Thứ tự trong danh sách trả về giữ nguyên thứ tự khai trong config (cao → thấp).
    /// </summary>
    public sealed class FGMaxResolvedFloor
    {
        public string Floor;
        public string AdUnitId;

        public override string ToString() => $"{Floor}:{AdUnitId}";
    }

    /// <summary>
    /// Bản đã index hoá của <see cref="FGAdsConfig"/>: chọn sẵn giá trị theo nền tảng, đổ mảng
    /// <c>positions</c> vào <c>Dictionary</c>, và lọc <c>providers</c> theo country.
    ///
    /// <para>Tồn tại để tầng ads không phải biết schema JSON: nó chỉ hỏi
    /// <see cref="Resolve"/> và nhận về một ad unit.</para>
    /// </summary>
    public sealed class FGAdsRuntimeConfig
    {
        public FGAdsConfig Raw { get; }

        /// <summary>Thứ tự thử provider của NỀN TẢNG hiện tại, chưa lọc country.</summary>
        public IReadOnlyList<FGAdProvider> Providers => _providers;

        private readonly List<FGAdProvider> _providers = new List<FGAdProvider>();

        // format → (pos → entry). Chỉ inter/appOpen của AdMob và 2 loại native mới chia theo vị trí.
        private readonly Dictionary<FGAdFormat, Dictionary<string, FGPositionEntry>> _admobPositions =
            new Dictionary<FGAdFormat, Dictionary<string, FGPositionEntry>>();

        private readonly Dictionary<FGAdFormat, List<FGPositionEntry>> _admobPositionOrder =
            new Dictionary<FGAdFormat, List<FGPositionEntry>>();

        private readonly Dictionary<FGAdFormat, Dictionary<string, FGNativeEntry>> _nativePositions =
            new Dictionary<FGAdFormat, Dictionary<string, FGNativeEntry>>();

        private readonly Dictionary<FGAdFormat, List<FGNativeEntry>> _nativePositionOrder =
            new Dictionary<FGAdFormat, List<FGNativeEntry>>();

        public FGAdsRuntimeConfig(FGAdsConfig raw)
        {
            Raw = raw ?? new FGAdsConfig();

#if FG_TEST_ADS
            // TRƯỚC mọi Index*: index xong mới thay id thì các dictionary vẫn giữ tham chiếu tới
            // cùng object entry nên vẫn đúng, nhưng đó là đúng nhờ may. Thay ở đây là mọi đường
            // xuống hạ nguồn — kể cả native đi thẳng qua NativeEntries, không qua Resolve — đều
            // chắc chắn thấy id test.
            FGTestAdUnits.Apply(Raw);
#endif

            foreach (var name in PlatformProviderNames(Raw.providers))
            {
                var p = ParseProvider(name);
                if (p != FGAdProvider.Unknown && !_providers.Contains(p))
                    _providers.Add(p);
            }

            IndexAdmob(FGAdFormat.Interstitial, Raw.admob?.interstitial);
            IndexAdmob(FGAdFormat.AppOpen, Raw.admob?.appOpen);
            IndexNative(FGAdFormat.NativeFullscreen, Raw.admob?.native?.fullscreen);
            IndexNative(FGAdFormat.NativeInline, Raw.admob?.native?.inline);
        }

        // ─── Provider ──────────────────────────────────────────────────────

        public static string[] PlatformProviderNames(FGProviderList list)
        {
            if (list == null) return Array.Empty<string>();
#if UNITY_IOS && !UNITY_EDITOR
            return list.ios ?? Array.Empty<string>();
#else
            return list.android ?? Array.Empty<string>();
#endif
        }

        public static FGAdProvider ParseProvider(string name)
        {
            if (string.IsNullOrWhiteSpace(name)) return FGAdProvider.Unknown;
            switch (name.Trim().ToLowerInvariant())
            {
                case "max":
                case "applovin":
                case "applovin_max": return FGAdProvider.Max;
                case "admob":
                case "google_admob": return FGAdProvider.AdMob;
                case "native":
                case "nativeadvance": return FGAdProvider.Native;
                default: return FGAdProvider.Unknown;
            }
        }

        /// <summary>
        /// Thứ tự provider sau khi lọc theo country. <c>maxOnlyCountries</c> LỌC mảng chứ không thay:
        /// ở RU còn đúng <c>[max]</c>. Lọc ra rỗng nghĩa là không có ads — gọi phải tự log.
        /// </summary>
        public List<FGAdProvider> ProvidersFor(string countryCode)
        {
            if (!IsMaxOnlyCountry(countryCode))
                return new List<FGAdProvider>(_providers);

            var filtered = new List<FGAdProvider>();
            foreach (var p in _providers)
                if (p == FGAdProvider.Max)
                    filtered.Add(p);

            return filtered;
        }

        public bool IsMaxOnlyCountry(string countryCode)
        {
            if (string.IsNullOrEmpty(countryCode)) return false;
            var list = Raw.maxOnlyCountries;
            if (list == null) return false;

            foreach (var c in list)
                if (string.Equals(c, countryCode, StringComparison.OrdinalIgnoreCase))
                    return true;

            return false;
        }

        // ─── Format behavior ───────────────────────────────────────────────

        public FGFormatBehavior BehaviorOf(FGAdFormat format)
        {
            var f = Raw.formats ?? new FGFormatSet();
            switch (format)
            {
                case FGAdFormat.Interstitial: return f.interstitial;
                case FGAdFormat.Rewarded: return f.rewarded;
                case FGAdFormat.Banner: return f.banner;
                case FGAdFormat.MRec: return f.mrec;
                case FGAdFormat.AppOpen: return f.appOpen;
                case FGAdFormat.NativeFullscreen:
                case FGAdFormat.NativeInline: return f.native;
                default: return new FGFormatBehavior();
            }
        }

        public bool IsFormatEnabled(FGAdFormat format) => Raw.enabled && (BehaviorOf(format)?.enabled ?? false);

        /// <summary>
        /// Khối full màn của một format, hoặc <c>null</c> nếu format đó không phải full màn.
        /// Chỉ interstitial / rewarded / appOpen có <c>autoReloadAfterClose</c>.
        /// </summary>
        public FGFullscreenFormat FullscreenOf(FGAdFormat format)
        {
            var f = Raw.formats;
            if (f == null) return null;

            switch (format)
            {
                case FGAdFormat.Interstitial: return f.interstitial;
                case FGAdFormat.Rewarded: return f.rewarded;
                case FGAdFormat.AppOpen: return f.appOpen;
                default: return null;
            }
        }

        /// <summary>Banner có bật adaptive không. Format khác không có khái niệm này.</summary>
        public bool AdaptiveBanner => Raw.formats?.banner?.adaptive ?? false;

        /// <summary>
        /// Có nạp sẵn group này lúc provider init xong không — cờ format AND cờ entry.
        ///
        /// <para>Tra theo <b>group</b> chứ không theo ad unit id (khác
        /// <see cref="AutoReloadAfterClose"/>): nơi gọi là orchestrator, nó đang duyệt từng entry
        /// nên có sẵn tên group. Hai group chung một id mà khai lệch thì mỗi group tự quyết —
        /// group tắt đơn giản là không được nạp lượt này.</para>
        ///
        /// <para>Group rỗng / không khớp entry nào (format không chia group: rewarded, banner,
        /// mrec) → chỉ cờ format quyết định.</para>
        /// </summary>
        public bool AutoLoad(FGAdFormat format, string group)
        {
            if (!(BehaviorOf(format)?.autoLoad ?? true)) return false;

            if (format == FGAdFormat.NativeFullscreen || format == FGAdFormat.NativeInline)
            {
                if (string.IsNullOrEmpty(group)) return false;
                if (!_nativePositions.TryGetValue(format, out var nmap)) return false;
                return nmap.TryGetValue(group, out var nentry) && nentry.autoLoad;
            }

            if (string.IsNullOrEmpty(group)) return true;
            if (!_admobPositions.TryGetValue(format, out var map)) return true;

            return !map.TryGetValue(group, out var entry) || entry.autoLoad;
        }

        /// <summary>
        /// Có nạp lại <paramref name="adUnitId"/> không sau khi ad full màn của nó đóng — cờ format
        /// AND cờ entry. Xem <see cref="FGPositionEntry.autoReloadAfterClose"/> cho lý do chọn AND.
        ///
        /// <para>Tra theo <b>ad unit id</b> chứ không theo group, vì provider giữ và nạp ad theo id.
        /// Provider cũng không biết group: nó chỉ nhận <c>adUnitId</c> + <c>placement</c> (nhãn
        /// tracking), và hai thứ đó cố tình tách khỏi group.</para>
        ///
        /// <para>Nhiều entry chung một id thì OR — một bên bật là giữ ấm. Không entry nào khớp (format
        /// không chia group, hoặc id đến từ MAX) → chỉ cờ format quyết định.</para>
        /// </summary>
        public bool AutoReloadAfterClose(FGAdFormat format, string adUnitId)
        {
            if (!(FullscreenOf(format)?.autoReloadAfterClose ?? true)) return false;

            if (string.IsNullOrEmpty(adUnitId)) return true;
            if (!_admobPositionOrder.TryGetValue(format, out var order)) return true;

            bool matched = false;
            foreach (var e in order)
            {
                if (e == null || !string.Equals(Pick(e), adUnitId, StringComparison.Ordinal)) continue;
                if (e.autoReloadAfterClose) return true;
                matched = true;
            }

            return !matched;
        }

        // ─── Resolve ───────────────────────────────────────────────────────

        /// <summary>
        /// Phân giải <c>(provider, format, group)</c> → ad unit. <c>group</c> là tên mà game truyền
        /// vào <c>Show*</c> / <c>Load*</c>.
        ///
        /// <para>Group không khớp entry nào → rơi về entry đầu tiên của format, cờ
        /// <see cref="FGResolvedUnit.IsFallback"/> bật. Từ v2 group vừa là param tracking vừa là khoá
        /// định tuyến, nên gõ sai chính tả trước kia chỉ làm bẩn báo cáo, giờ là mất ads — fallback +
        /// log là cách duy nhất để lỗi đó không thành mất doanh thu im lặng.</para>
        /// </summary>
        public FGResolvedUnit Resolve(FGAdProvider provider, FGAdFormat format, string group)
        {
            var result = new FGResolvedUnit { Provider = provider, Format = format, Group = group };

            if (provider == FGAdProvider.Max)
            {
                result.AdUnitId = Pick(MaxUnitOf(format));
                return result;
            }

            if (provider == FGAdProvider.Native)
            {
                var entry = ResolveNative(format, group, out var nativeFallback);
                result.NativeEntry = entry;
                result.IsFallback = nativeFallback;
                result.AdUnitId = entry?.id;
                if (nativeFallback && entry != null && !string.IsNullOrEmpty(entry.group))
                    result.Group = entry.group;
                return result;
            }

            // AdMob. Ba format không chia group thì trả unit thẳng — tham số group bị bỏ qua như MAX.
            switch (format)
            {
                case FGAdFormat.Rewarded: result.AdUnitId = Pick(Raw.admob?.rewarded); return result;
                case FGAdFormat.Banner: result.AdUnitId = Pick(Raw.admob?.banner); return result;
                case FGAdFormat.MRec: result.AdUnitId = Pick(Raw.admob?.mrec); return result;
            }

            var posEntry = ResolveAdmobPosition(format, group, out var fallback);
            result.IsFallback = fallback;
            if (posEntry != null)
            {
                result.AdUnitId = Pick(posEntry);
                if (fallback && !string.IsNullOrEmpty(posEntry.group))
                    result.Group = posEntry.group;
            }

            return result;
        }

        private FGSimpleUnit MaxUnitOf(FGAdFormat format)
        {
            var m = Raw.max ?? new FGMaxUnits();
            switch (format)
            {
                case FGAdFormat.Interstitial: return m.interstitial;
                case FGAdFormat.Rewarded: return m.rewarded;
                case FGAdFormat.Banner: return m.banner;
                case FGAdFormat.MRec: return m.mrec;
                case FGAdFormat.AppOpen: return m.appOpen;
                default: return null;
            }
        }

        /// <summary>
        /// Các tầng giá sàn của MAX cho <paramref name="format"/>, đã phân giải theo nền tảng và
        /// giữ nguyên thứ tự khai trong config (cao → thấp). Rỗng = format không chia tầng.
        ///
        /// <para>Tầng thiếu id ở nền tảng hiện tại bị LOẠI khỏi danh sách chứ không giữ chỗ rỗng:
        /// giữ lại thì tầng đó luôn fail và ăn mất một nhịp của waterfall. Khai id cho Android mà
        /// bỏ trống iOS là chuyện thường, không phải lỗi.</para>
        /// </summary>
        public List<FGMaxResolvedFloor> MaxFloorsOf(FGAdFormat format)
        {
            var list = new List<FGMaxResolvedFloor>();
            var arr = MaxFloorArrayOf(format);
            if (arr == null) return list;

            foreach (var f in arr)
            {
                if (f == null) continue;
                var id = Pick(f);
                if (string.IsNullOrWhiteSpace(id)) continue;

                list.Add(new FGMaxResolvedFloor
                {
                    Floor = string.IsNullOrWhiteSpace(f.floor) ? FGMaxFloors.All : f.floor.Trim(),
                    AdUnitId = id.Trim()
                });
            }

            return list;
        }

        /// <summary>Chỉ interstitial / rewarded chia tầng; format khác trả null.</summary>
        private FGMaxFloorUnit[] MaxFloorArrayOf(FGAdFormat format)
        {
            var m = Raw.max ?? new FGMaxUnits();
            switch (format)
            {
                case FGAdFormat.Interstitial: return m.interstitialFloors;
                case FGAdFormat.Rewarded: return m.rewardedFloors;
                default: return null;
            }
        }

        /// <summary>
        /// Vị trí màn hình của banner — chung cho mọi provider, xem
        /// <see cref="FGBannerFormat.position"/>. Trả <c>null</c> nếu không khai; nơi gọi tự chọn
        /// mặc định.
        ///
        /// <para><b>Chỉ banner.</b> MRec đặt vị trí lúc chạy bằng <c>UpdateMRecPosition</c> theo
        /// object trong scene, native thì mỗi entry có <c>position</c> riêng.</para>
        /// </summary>
        public string BannerPosition => Raw.formats?.banner?.position;

        /// <summary>
        /// Group ĐẦU TIÊN đang bật của một format AdMob có chia group (inter / appOpen), hoặc null.
        ///
        /// <para>Đây chính là group mà mọi lời gọi sai tên / không truyền tên rơi về, nên nó cũng là
        /// group được nạp sẵn lúc init. Trả về tên thật thay vì để nơi gọi truyền <c>null</c>: có tên
        /// thì log và <c>placement</c> của tracking nói đúng ad unit nào đang được nạp.</para>
        /// </summary>
        public string FirstGroupOf(FGAdFormat format)
        {
            if (_admobPositionOrder.TryGetValue(format, out var order) && order.Count > 0)
                return order[0].group;
            return null;
        }

        private FGPositionEntry ResolveAdmobPosition(FGAdFormat format, string group, out bool fallback)
        {
            fallback = false;
            if (!_admobPositionOrder.TryGetValue(format, out var order) || order.Count == 0)
                return null;

            if (!string.IsNullOrEmpty(group) &&
                _admobPositions.TryGetValue(format, out var map) &&
                map.TryGetValue(group, out var hit))
                return hit;

            fallback = true;
            return order[0];
        }

        private FGNativeEntry ResolveNative(FGAdFormat format, string group, out bool fallback)
        {
            fallback = false;
            if (!_nativePositionOrder.TryGetValue(format, out var order) || order.Count == 0)
                return null;

            if (!string.IsNullOrEmpty(group) &&
                _nativePositions.TryGetValue(format, out var map) &&
                map.TryGetValue(group, out var hit))
                return hit;

            fallback = true;
            return order[0];
        }

        /// <summary>
        /// Mọi group AdMob đang bật của một format, theo thứ tự trong file. Rỗng với format không
        /// chia group. Dùng cho vòng nạp sẵn — nó phải duyệt được TỪNG group để đọc
        /// <see cref="FGPositionEntry.autoLoad"/>, không còn chỉ lấy group đầu.
        /// </summary>
        public IEnumerable<FGPositionEntry> AdmobEntries(FGAdFormat format)
        {
            if (_admobPositionOrder.TryGetValue(format, out var order))
                return order;
            return Array.Empty<FGPositionEntry>();
        }

        /// <summary>Mọi entry native đang bật — dùng để dựng config gửi xuống module native.</summary>
        public IEnumerable<FGNativeEntry> NativeEntries(FGAdFormat format)
        {
            if (_nativePositionOrder.TryGetValue(format, out var order))
                return order;
            return Array.Empty<FGNativeEntry>();
        }

        // ─── Index ─────────────────────────────────────────────────────────

        private void IndexAdmob(FGAdFormat format, FGPositionEntry[] entries)
        {
            var map = new Dictionary<string, FGPositionEntry>(StringComparer.Ordinal);
            var order = new List<FGPositionEntry>();

            if (entries != null)
            {
                foreach (var e in entries)
                {
                    if (e == null || !e.enabled) continue;
                    order.Add(e);
                    if (string.IsNullOrEmpty(e.group)) continue;
                    // Trùng group đã bị validator chặn; ở đây giữ entry ĐẦU để hành vi ổn định.
                    if (!map.ContainsKey(e.group)) map[e.group] = e;
                }
            }

            _admobPositions[format] = map;
            _admobPositionOrder[format] = order;
        }

        private void IndexNative(FGAdFormat format, FGNativeEntry[] entries)
        {
            var map = new Dictionary<string, FGNativeEntry>(StringComparer.Ordinal);
            var order = new List<FGNativeEntry>();

            if (entries != null)
            {
                foreach (var e in entries)
                {
                    if (e == null || !e.enabled) continue;
                    order.Add(e);
                    if (string.IsNullOrEmpty(e.group)) continue;
                    if (!map.ContainsKey(e.group)) map[e.group] = e;
                }
            }

            _nativePositions[format] = map;
            _nativePositionOrder[format] = order;
        }

        // ─── Platform picker ───────────────────────────────────────────────

        public static string Pick(FGPlatformString v)
        {
            if (v == null) return null;
#if UNITY_IOS && !UNITY_EDITOR
            return v.ios;
#else
            return v.android;
#endif
        }

        public static string Pick(FGSimpleUnit v)
        {
            if (v == null) return null;
#if UNITY_IOS && !UNITY_EDITOR
            return v.ios;
#else
            return v.android;
#endif
        }

        public static string Pick(FGPositionEntry v)
        {
            if (v == null) return null;
#if UNITY_IOS && !UNITY_EDITOR
            return v.ios;
#else
            return v.android;
#endif
        }

        public static string Pick(FGMaxFloorUnit v)
        {
            if (v == null) return null;
#if UNITY_IOS && !UNITY_EDITOR
            return v.ios;
#else
            return v.android;
#endif
        }
    }
}
