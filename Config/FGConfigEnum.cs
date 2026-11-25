namespace FunGlobalSDK.Config
{
    /// <summary>
    /// Định dạng quảng cáo. Giá trị số đã có từ v1 nên giữ nguyên; hai mục native thêm ở cuối.
    ///
    /// <para>Native tách làm HAI mục chứ không phải một: hai loại này không dùng chung field nào
    /// (full màn có nút tắt + reloadAfterClose, inline có position + reloadSeconds), nên gộp một mục
    /// thì mọi chỗ nhận nó đều phải hỏi lại "loại nào" ngay dòng sau.</para>
    /// </summary>
    public enum FGAdFormat
    {
        Interstitial = 0,
        Rewarded = 1,
        Banner = 2,
        AppOpen = 3,
        MRec = 4,

        /// <summary>Native full màn — thay inter / appOpen.</summary>
        NativeFullscreen = 5,

        /// <summary>Native inline — thay banner / mrec.</summary>
        NativeInline = 6
    }
}
