using System;

namespace Ads.Providers.Admob
{
    /// <summary>
    /// Những gì AdMob provider cần biết ngoài ad unit id.
    ///
    /// <para>Cố ý KHÔNG chứa ad unit nào: từ 4.0.0 provider nhận id qua tham số ở mỗi lời gọi, vì
    /// một format có thể có nhiều unit và provider không được phép tự quyết dùng cái nào.</para>
    /// </summary>
    internal sealed class FGAdmobProviderOptions
    {
        public string AppId;

        // ─── Retry ──────────────────────────────────────────────────────────
        // Backoff gắn với TỪNG ad unit, không phải từng format. Nếu gắn theo format thì một unit
        // no-fill sẽ kéo backoff của mọi unit cùng format — vị trí đang fill tốt cũng bị chờ theo.
        public int RetryBaseSeconds = 4;
        public int RetryMaxSeconds = 64;
        public int RetryMaxAttempts = 6;

        // ─── Auto reload sau khi ad full màn đóng ───────────────────────────
        // Đây là thứ auto-load DUY NHẤT mà SDK còn làm. Preload lúc init là việc của game.
        //
        // Nhận AD UNIT ID vừa đóng chứ không phải bool: inter/appOpen chia nhiều group, mỗi group tự
        // tắt được tự-nạp-lại (FGPositionEntry.autoReloadAfterClose), nên câu trả lời khác nhau theo
        // từng unit chứ không cố định được lúc init.
        //
        // Hỏi bằng id chứ không bằng group vì provider không biết group: nó chỉ nhận adUnitId +
        // placement (nhãn tracking), mà placement cố tình tách khỏi group ở orchestrator. Id cũng
        // đúng đơn vị hơn — thứ được nạp lại là ad unit.
        //
        // Predicate chỉ trả bool nên options vẫn không CHỨA id nào, đúng doctrine ở trên: provider
        // hỏi về id nó đang cầm, không nhận sẵn id để tự quyết dùng cái nào.
        //
        // Rewarded không chia group; giữ cùng chữ ký để ba khối handler gần-giống-hệt nhau trong
        // provider đọc y như nhau — khác chữ ký là mời gọi lỗi copy-paste.
        public Func<string, bool> AutoReloadInterstitial = _ => true;
        public Func<string, bool> AutoReloadRewarded = _ => true;
        public Func<string, bool> AutoReloadAppOpen = _ => true;

        // ─── Hiển thị ───────────────────────────────────────────────────────
        public bool AdaptiveBanner = true;
        public string BannerPosition = "bottom";
        public string MRecPosition = "center";

        /// <summary>
        /// true khi AdMob chỉ đóng vai backfill sau một provider khác. Backfill KHÔNG được set cờ
        /// <c>FGInitState.Ads</c> — nếu không, provider chính chưa init xong mà SDK đã báo ads ready.
        /// </summary>
        public bool IsBackfill;
    }
}
