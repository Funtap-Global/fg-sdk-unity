using System;
using System.Collections;
using System.Collections.Generic;
using FunGlobalSDK.Ads.Providers.Base;
using FunGlobalSDK.Ads.Providers.Max;
using FunGlobalSDK.Config;
using FunGlobalSDK.Public;
using FunGlobalSDK.Public.Common;
using FunGlobalSDK.Public.Core;
using FunGlobalSDK.Utils;
using UnityEngine;

namespace FunGlobalSDK.Ads.Core
{
    /// <summary>
    /// Điều phối nhiều provider theo DANH SÁCH CÓ THỨ TỰ trong config, và là chỗ duy nhất phân giải
    /// <c>(format, placement) → ad unit</c>.
    ///
    /// <para>Thay cho <c>FGCustomAdsProvider</c> của v1: cái đó gắn cứng đúng 2 provider (MAX primary
    /// + AdMob backfill) và mọi nhánh đều là <c>if (primaryProvider == Max)</c>. Thêm provider thứ ba
    /// là phải viết lại cả file. Ở đây thứ tự nằm trong config, thêm provider chỉ là thêm phần tử.</para>
    /// </summary>
    public class FGAdsOrchestrator
    {
        /// <summary>
        /// Không provider nào init xong trong ngần này giây → coi như ads ready để SDK chạy tiếp.
        /// Cơ chế PHỤC HỒI, không phải báo cáo: nó phải mở cờ để <c>OnSDKReady</c> bắn được.
        /// </summary>
        private const float InitTimeoutSeconds = 10f;

        private sealed class ProviderEntry
        {
            public FGAdProvider Kind;
            public IFGAdsProvider Impl;
            public bool Initialized;
        }

        private readonly List<ProviderEntry> _providers = new List<ProviderEntry>();
        private readonly FGAdsRuntimeConfig _config;
        private readonly FGMaxAdsProvider _maxProvider; // giữ riêng vì chỉ nó biết CountryCode

        private FGAdsState _state = FGAdsState.NotInitialized;
        private readonly FGAdsQueue _queue = new FGAdsQueue();

        // ─── Banner slot ───────────────────────────────────────────────────
        //
        // Banner là tài nguyên DUY NHẤT trên màn hình: hai provider cùng hiện là chúng đè lên nhau.
        // Trước đây mỗi provider tự quyết trong callback load của nó (`if (_isBannerAutoShow)
        // Show()`), nên khi remote config bật auto-show thì MAX và AdMob mỗi thằng tự hiện một cái.
        // Quyền quyết định giờ nằm đúng một chỗ: ở đây.
        //
        // Bất biến: tại mọi thời điểm, TỐI ĐA một provider đang hiện banner — và provider đó là
        // _bannerOwner. Mọi đường dẫn tới việc hiện banner đều phải đi qua ShowBannerFor().

        private ProviderEntry _bannerOwner;
        private bool _bannerWanted;

        // Game gọi HideBanner() là ý muốn TƯỜNG MINH, phải thắng auto-show. Không có cờ này thì
        // ẩn xong, MAX auto-refresh bắn lại OnBannerLoaded, auto-show lại thấy true và banner
        // tự bật lên lại — game không có cách nào giữ nó tắt.
        private bool _bannerSuppressed;

        private bool _autoShowResolved;
        private bool _bannerAutoShow;

        private string _bannerPlacement = "auto_show";
        private string _bannerPlayMode;
        private double _bannerLevel;
        private Dictionary<string, object> _bannerParams;

        internal FGAdsOrchestrator(FGAdsRuntimeConfig config, IEnumerable<KeyValuePair<FGAdProvider, IFGAdsProvider>> providers)
        {
            _config = config;

            foreach (var kv in providers)
            {
                if (kv.Value == null) continue;
                _providers.Add(new ProviderEntry { Kind = kv.Key, Impl = kv.Value });
                if (kv.Value is FGMaxAdsProvider max) _maxProvider = max;
            }
        }

        /// <summary>Country do MAX geo-detect. Rỗng khi không có MAX hoặc MAX chưa init xong.</summary>
        private string CountryCode => _maxProvider?.CountryCode;

        // ─── Init ──────────────────────────────────────────────────────────

        internal void Initialize()
        {
            if (_state != FGAdsState.NotInitialized) return;
            _state = FGAdsState.Initializing;

            if (_providers.Count == 0)
            {
                FGLogHelper.Error("[Ads] Không có provider nào — kiểm tra 'providers' trong fg_ads_config.json.");
                _state = FGAdsState.Disabled;
                FGInitFunnel.CompleteAds(FGInitFunnel.Disabled, "none");
                FGInitStateMachine.SetReady(FGEvent.FGInitState.Ads);
                return;
            }

            FGLogHelper.Log($"[Ads] Initializing {_providers.Count} provider: " +
                            string.Join(" → ", _providers.ConvertAll(p => p.Kind.ToString())));

            FGMainThreadDispatcher.EnqueueCoroutine(InitTimeoutCoroutine());

            foreach (var entry in _providers)
            {
                var captured = entry;
                captured.Impl.OnInitialized += () => OnProviderInitialized(captured);
                captured.Impl.OnInitializationFailed += err => OnProviderInitFailed(captured, err);
                captured.Impl.OnBannerLoaded += () => OnProviderBannerLoaded(captured);
                captured.Impl.Initialize(this);
            }
        }

        private IEnumerator InitTimeoutCoroutine()
        {
            yield return new WaitForSecondsRealtime(InitTimeoutSeconds);

            if (_state == FGAdsState.Ready || _state == FGAdsState.Disabled) yield break;

            var pending = new List<string>();
            foreach (var p in _providers)
                if (!p.Initialized)
                    pending.Add(p.Kind.ToString());

            FGLogHelper.Warning(
                $"[Ads] Hết {InitTimeoutSeconds}s mà chưa provider nào init xong — ép ready. " +
                $"Chưa về: {string.Join(", ", pending)}");

            FGInitFunnel.CompleteAds(FGInitFunnel.Timeout, "none");
            FGInitStateMachine.SetReady(FGEvent.FGInitState.Ads);
        }

        private void OnProviderInitialized(ProviderEntry entry)
        {
            entry.Initialized = true;
            FGLogHelper.Log($"[Ads] {entry.Kind} ready.");

            // Provider ĐẦU TIÊN sẵn sàng là đủ để MỞ CỔNG nhận request — các provider sau chỉ là
            // backfill, chờ đủ cả danh sách nghĩa là một mạng chậm kéo tụt toàn bộ.
            if (_state != FGAdsState.Ready)
            {
                _state = FGAdsState.Ready;
                _queue.Flush();
                FGInitFunnel.CompleteAds(FGInitFunnel.Success, entry.Kind.ToString().ToLowerInvariant());
                FGInitStateMachine.SetReady(FGEvent.FGInitState.Ads);
                FGEvent.Network.OnNetworkRestored += OnNetworkRestored;
                // Auto-show đọc được từ remote config; remote có thể fetch xong SAU khi banner đã load,
                // lúc đó không còn sự kiện load nào để kích hoạt nữa — phải tự đánh giá lại.
                FGEvent.RemoteConfig.OnRemoteConfigFetched += OnRemoteConfigFetchedForBanner;
            }

            // Nhưng NẠP SẴN thì phải theo TỪNG provider, đúng lúc provider đó xong.
            //
            // Trước đây chỗ này `return` sớm khi state đã Ready, nên auto-load chạy đúng MỘT lần —
            // lúc provider đầu tiên xong. MAX là primary nên nó luôn về trước, và vòng lặp nạp lúc
            // ấy có gọi xuống AdMob thì AdMob cũng vứt đi: `LoadInterstitial` của nó mở đầu bằng
            // `if (!_isInitialized) return;`. Kết quả là AdMob KHÔNG BAO GIỜ được nạp sẵn — im lặng,
            // không log, và chỉ lộ ra khi MAX trượt mà backfill cũng không có hàng.
            AutoLoadFor(entry);
        }

        /// <summary>
        /// Nạp sẵn cho <b>một</b> provider vừa init xong, theo đúng cờ <c>autoLoad</c> khai trong
        /// config — không còn luật cứng nào trong code.
        ///
        /// <para><b>Vì sao theo từng provider chứ không một lượt:</b> mỗi provider chỉ nhận được
        /// lệnh load sau khi CHÍNH NÓ init xong — cả MAX lẫn AdMob đều bỏ qua lời gọi lúc chưa
        /// <c>_isInitialized</c>, và bỏ qua trong im lặng. Gọi một lượt lúc provider đầu về là mọi
        /// provider chậm hơn mất luôn phần nạp sẵn của mình.</para>
        ///
        /// <para><b>4.0.0 bỏ <c>behavior.autoLoadOnReady</c> và bỏ luật "chỉ group đầu".</b> Inter và
        /// appOpen giờ duyệt TỪNG group, group nào khai <c>autoLoad</c> thì nạp. Trước đây group thứ
        /// hai trở đi không bao giờ được nạp sẵn, mà <c>Show</c> lại không tự kích hoạt load ⇒ quên
        /// gọi <c>LoadInterstitial("inter_02")</c> là trượt im lặng mọi lần.</para>
        ///
        /// <para>MAX một unit cho cả format nên duyệt n group của nó là gọi n lần vào cùng một ad
        /// unit — chặn ở <see cref="LoadGroupsFor"/>.</para>
        /// </summary>
        /// <param name="afterNetworkRestored">
        /// <c>true</c> khi đây là lượt nạp bù sau khi mạng có lại, chứ không phải lượt nạp sẵn lúc
        /// provider vừa init. Hai lượt khác nhau ở chỗ AdMob bỏ interstitial và MRec — xem lý do
        /// trong thân hàm.
        /// </param>
        private void AutoLoadFor(ProviderEntry entry, bool afterNetworkRestored = false)
        {
            if (_config == null) return;
            if (!FGInternetChecker.Instance.IsConnected) return;

            // Lọc country: ở nước max-only thì AdMob không được nạp, đỡ n request fill 0%.
            // Lúc AdMob về thì MAX đã init xong nên CountryCode đã có — đúng thứ tự cần.
            if (!ActiveProviders().Contains(entry))
            {
                FGLogHelper.Log($"[Ads] Bỏ nạp sẵn {entry.Kind} — bị lọc theo country '{CountryCode}'.");
                return;
            }

            FGLogHelper.Log($"[Ads] autoLoad | {entry.Kind} — nạp sẵn theo cờ autoLoad trong config" +
                            (afterNetworkRestored ? " (mạng vừa có lại)." : "."));

            LoadFormatFor(entry, FGAdFormat.Rewarded, null);

            if (FGInternalData.IsRemoveAds) return;

            // AdMob KHÔNG nạp lại interstitial và MRec khi mạng có lại — hai format này ở AdMob tốn
            // tiền theo cách mà rewarded/banner/appOpen không tốn:
            //
            //   · Interstitial — group kiểu Inter_Splash chỉ show một lần mỗi phiên và khai
            //     autoReloadAfterClose=false. Nhánh đóng ad tôn trọng cờ đó, còn đường này thì
            //     không: nó chỉ hỏi autoLoad. Show xong mà mạng chớp một cái là xin thêm một quả
            //     cho lần show không bao giờ đến. Người chơi đổi 4G↔WiFi vài lần là vài request rác.
            //
            //   · MRec — LoadMRec dựng BannerView rồi LoadAd ngay, ad về là TÍNH IMPRESSION bất kể
            //     view đang ẩn hay chưa ai gọi Show. Mỗi lần mạng về là một impression rỗng, kéo
            //     tụt show rate lẫn eCPM của chính ad unit đó.
            //
            // MAX không dính cả hai: nó chỉ tính tiền lúc ad thật sự hiển thị. Nên chặn theo
            // entry.Kind chứ không chặn cả lượt — chặn cả lượt là MAX mất phần nạp bù chính đáng.
            bool skipAdmobCostly = afterNetworkRestored && entry.Kind == FGAdProvider.AdMob;

            if (!skipAdmobCostly) LoadGroupsFor(entry, FGAdFormat.Interstitial);

            LoadGroupsFor(entry, FGAdFormat.AppOpen);
            LoadFormatFor(entry, FGAdFormat.Banner, null);

            if (!skipAdmobCostly) LoadFormatFor(entry, FGAdFormat.MRec, null);
        }

        /// <summary>
        /// Nạp sẵn từng group của một format có chia group. Chỉ AdMob có nhiều group thật; MAX phân
        /// giải group nào cũng ra một ad unit nên phải khử trùng lặp theo <c>AdUnitId</c>, nếu không
        /// mỗi group là một lời gọi Load vào đúng một unit.
        /// </summary>
        private void LoadGroupsFor(ProviderEntry entry, FGAdFormat format)
        {
            if (!IsFormatEnabled(format)) return;

            var groups = _config.AdmobEntries(format);
            var loaded = new HashSet<string>(StringComparer.Ordinal);
            bool any = false;

            foreach (var g in groups)
            {
                if (g == null) continue;
                any = true;

                if (!LoadFormatFor(entry, format, g.group, loaded)) continue;
            }

            // Format không khai group nào (hoặc provider là MAX với config chỉ có max): vẫn phải nạp
            // unit của format đó. Truyền group rỗng ⇒ AutoLoad chỉ đọc cờ format.
            if (!any) LoadFormatFor(entry, format, null);
        }

        /// <summary>Nạp một format cho đúng một provider. Không resolve được thì bỏ qua im lặng — format
        /// không khai id cho provider đó là chuyện bình thường, không phải lỗi.</summary>
        private bool LoadFormatFor(ProviderEntry entry, FGAdFormat format, string group,
            HashSet<string> loaded = null)
        {
            if (!IsFormatEnabled(format)) return false;

            // Resolve TRƯỚC khi hỏi autoLoad: không có id thì cờ autoLoad khai gì cũng vô nghĩa, và
            // hỏi ngược lại chỉ sinh log về group không tồn tại.
            var unit = ResolveFor(entry, format, group);
            if (unit == null) return false;

            if (loaded != null && !loaded.Add(unit.AdUnitId)) return false;

            if (!_config.AutoLoad(format, group)) return false;

            switch (format)
            {
                case FGAdFormat.Interstitial: entry.Impl.LoadInterstitial(unit.AdUnitId); break;
                case FGAdFormat.Rewarded: entry.Impl.LoadRewarded(unit.AdUnitId); break;
                case FGAdFormat.Banner: entry.Impl.LoadBanner(unit.AdUnitId); break;
                case FGAdFormat.AppOpen: entry.Impl.LoadAppOpen(unit.AdUnitId); break;
                case FGAdFormat.MRec: entry.Impl.LoadMRec(unit.AdUnitId); break;
            }

            return true;
        }

        /// <summary>Group rỗng trong log đọc ra "(group đầu)" chứ không phải một khoảng trắng vô nghĩa.</summary>
        private static string Show(string group) =>
            string.IsNullOrEmpty(group) ? "(group đầu)" : group;

        private void OnProviderInitFailed(ProviderEntry entry, string error)
        {
            FGLogHelper.Error($"[Ads] {entry.Kind} init failed: {error}");
            entry.Initialized = false;

            // Một provider chết KHÔNG được kéo theo cả tầng ads — đó chính là kiểu hỏng mà mảng
            // providers sinh ra để tránh. Chỉ khi tất cả cùng chết mới tắt hẳn.
            foreach (var p in _providers)
                if (p.Initialized)
                    return;

            bool anyPending = false;
            foreach (var p in _providers)
                if (!p.Initialized)
                    anyPending = true;

            if (!anyPending)
            {
                _state = FGAdsState.Disabled;
                FGInitFunnel.CompleteAds(FGInitFunnel.Fail, "none");
                FGInitStateMachine.SetReady(FGEvent.FGInitState.Ads);
            }
        }

        private void OnNetworkRestored()
        {
            if (_state != FGAdsState.Ready) return;

            // Cùng chính sách với lúc init: đi qua AutoLoadFor nên tôn trọng đúng cờ autoLoad trong
            // config. Trước đây chỗ này hardcode "chỉ group đầu" tách rời khỏi luật nạp lúc init —
            // hai chỗ cùng quyết một việc thì kiểu gì cũng có lúc lệch nhau.
            foreach (var entry in ActiveProviders())
                if (entry.Initialized)
                    AutoLoadFor(entry, afterNetworkRestored: true);
        }

        // ─── Routing ───────────────────────────────────────────────────────

        /// <summary>Thứ tự thử của lần gọi này, đã lọc theo country.</summary>
        private List<ProviderEntry> ActiveProviders()
        {
            var allowed = _config?.ProvidersFor(CountryCode);
            var result = new List<ProviderEntry>();

            if (allowed == null)
            {
                result.AddRange(_providers);
                return result;
            }

            // Duyệt theo THỨ TỰ TRONG CONFIG, không theo thứ tự khởi tạo.
            foreach (var kind in allowed)
                foreach (var p in _providers)
                    if (p.Kind == kind)
                        result.Add(p);

            if (result.Count == 0)
                FGLogHelper.Warning($"[Ads] Không còn provider nào sau khi lọc country '{CountryCode}'.");

            return result;
        }

        /// <summary>
        /// Thứ tự provider cho một lần Show **có khái niệm group** (interstitial / appOpen).
        ///
        /// <para>Group khớp đúng một entry AdMob ⇒ **AdMob lên đầu**. Group rỗng hoặc gõ sai ⇒ giữ
        /// nguyên thứ tự trong config (MAX trước). Nói cách khác: truyền group là **cố ý gọi một ad
        /// unit AdMob cụ thể**, còn không truyền là "cho tao cái nào cũng được" ⇒ mediation lo.</para>
        ///
        /// <para>Vì sao đổi <b>thứ tự</b> chứ không khoá cứng vào AdMob: quả AdMob của group đó có thể
        /// chưa fill. Khoá cứng thì lần show ấy **không có ad nào** dù MAX đang sẵn sàng — đổi một
        /// nhãn báo cáo lấy một lần mất doanh thu. Đổi thứ tự thì AdMob được ưu tiên tuyệt đối khi nó
        /// có hàng, và MAX vẫn là lưới đỡ khi không.</para>
        ///
        /// <para>Gõ sai group cố tình **không** cho rơi vào AdMob group-đầu: rơi vào thì ad vẫn lên,
        /// không ai phát hiện, chỉ có báo cáo về sai unit. Đi đường MAX thì hành vi giống hệt lúc
        /// không truyền group — đúng cái người gọi ngầm hiểu khi họ gõ nhầm.</para>
        /// </summary>
        private List<ProviderEntry> ProvidersForGroup(FGAdFormat format, string group)
        {
            var order = ActiveProviders();
            if (_config == null || string.IsNullOrEmpty(group)) return order;

            int idx = order.FindIndex(p => p.Kind == FGAdProvider.AdMob);
            // idx == 0: đã đứng đầu rồi. idx < 0: country này không có AdMob.
            if (idx <= 0) return order;

            // Gọi thẳng _config.Resolve, KHÔNG qua ResolveFor: ResolveFor log warning cho nhánh
            // fallback, mà ở đây fallback là câu trả lời hợp lệ ("group không khớp") chứ không phải
            // sự cố. Cảnh báo gõ sai vẫn được bắn đúng một lần ở ResolveFor lúc thật sự resolve.
            var probe = _config.Resolve(FGAdProvider.AdMob, format, group);
            if (probe == null || !probe.IsValid || probe.IsFallback) return order;

            var admob = order[idx];
            order.RemoveAt(idx);
            order.Insert(0, admob);
            FGLogHelper.Log($"[Ads] Group '{group}' khớp {format} của AdMob — ưu tiên AdMob trước MAX.");
            return order;
        }

        private FGResolvedUnit ResolveFor(ProviderEntry entry, FGAdFormat format, string group)
        {
            if (_config == null) return null;

            var resolved = _config.Resolve(entry.Kind, format, group);
            if (resolved == null || !resolved.IsValid) return null;

            // Chỉ AdMob mới có nhiều group để chọn. MAX một unit / format nên không bao giờ fallback.
            if (resolved.IsFallback)
            {
                if (string.IsNullOrEmpty(group))
                    // Không truyền group = lấy group đầu. Đây là mặc định có chủ đích, không phải lỗi.
                    FGLogHelper.Log(
                        $"[Ads] {entry.Kind}/{format} không truyền group — dùng group đầu ({resolved.Group}).");
                else
                    // Truyền group mà không khớp thì gần như luôn là gõ sai: ad vẫn lên nên không ai
                    // phát hiện, chỉ có báo cáo về sai unit. Phải kêu.
                    FGLogHelper.Warning(
                        $"[Ads] Group '{group}' không khớp entry nào của {entry.Kind}/{format} — " +
                        $"dùng group đầu ('{resolved.Group}' → {resolved.AdUnitId}). Kiểm tra chính tả " +
                        "trong fg_ads_config.json hoặc trong game.");
            }

            return resolved;
        }

        private bool CanProcessRequest()
        {
            if (_state == FGAdsState.Disabled) return false;

            if (_state == FGAdsState.Initializing)
            {
                // Nói đúng sự thật: request bị BỎ, không được giữ lại show sau. Log cũ ghi "Queued"
                // trong khi không có chỗ nào enqueue — đủ để mất nửa buổi đi tìm nhầm hướng.
                FGLogHelper.Log("[Ads] Ads đang init — bỏ qua request này (không hoãn lại).");
                return false;
            }

            return _state == FGAdsState.Ready;
        }

        // ─── Interstitial ──────────────────────────────────────────────────

        /// <summary>
        /// Nạp cho **mọi** provider, không chỉ provider sẽ được show. Thứ tự không quan trọng ở đây —
        /// nạp sẵn cả hai bên là cái làm cho luật ưu tiên ở <see cref="ProvidersForGroup"/> có tác
        /// dụng: AdMob phải có hàng sẵn thì lúc show mới ưu tiên được.
        /// </summary>
        internal void LoadInterstitial(string group = null)
        {
            if (!CanProcessRequest()) return;
            if (!IsFormatEnabled(FGAdFormat.Interstitial)) return;

            foreach (var p in ActiveProviders())
            {
                var unit = ResolveFor(p, FGAdFormat.Interstitial, group);
                if (unit != null) p.Impl.LoadInterstitial(unit.AdUnitId);
            }
        }

        /// <summary>
        /// <paramref name="group"/> chọn ad unit, <paramref name="placement"/> chỉ đi vào tracking.
        /// Hai đường tách hẳn: đổi nhãn báo cáo không được làm ad nhảy sang unit khác.
        ///
        /// <para><paramref name="group"/> khớp một entry AdMob thì **AdMob được thử trước MAX**
        /// (<see cref="ProvidersForGroup"/>). Rỗng hoặc gõ sai thì theo thứ tự config, tức MAX trước.</para>
        /// </summary>
        internal void ShowInterstitial(string placement, string playMode, double currentLevel,
            string group = null, Dictionary<string, object> parameters = null,
            Action onInterstitialComplete = null)
        {
            if (!CanProcessRequest() || !IsFormatEnabled(FGAdFormat.Interstitial))
            {
                onInterstitialComplete?.Invoke();
                return;
            }

            foreach (var p in ProvidersForGroup(FGAdFormat.Interstitial, group))
            {
                var unit = ResolveFor(p, FGAdFormat.Interstitial, group);
                if (unit == null || !p.Impl.IsInterstitialReady(unit.AdUnitId)) continue;

                p.Impl.ShowInterstitial(unit.AdUnitId, placement, playMode, currentLevel, parameters,
                    onInterstitialComplete);
                return;
            }

            // Không provider nào sẵn sàng: phải gọi callback, nếu không game đứng chờ mãi ở màn
            // chuyển cảnh đang đợi ad đóng.
            FGLogHelper.Log(
                $"[Ads] Interstitial chưa sẵn sàng ở mọi provider | group:{Show(group)} placement:{placement}");
            onInterstitialComplete?.Invoke();
        }

        /// <summary>
        /// "Có provider nào show được không" — cố tình **không** theo luật ưu tiên của
        /// <see cref="ProvidersForGroup"/>: câu trả lời là một bool, provider nào cho ra `true` không
        /// đổi kết quả. Game hỏi để quyết có gọi Show hay không, và Show sẽ tự chọn đúng provider.
        /// </summary>
        internal bool IsInterstitialReady(string group = null)
        {
            if (_state != FGAdsState.Ready || !IsFormatEnabled(FGAdFormat.Interstitial)) return false;

            foreach (var p in ActiveProviders())
            {
                var unit = ResolveFor(p, FGAdFormat.Interstitial, group);
                if (unit != null && p.Impl.IsInterstitialReady(unit.AdUnitId)) return true;
            }

            return false;
        }

        // ─── Rewarded ──────────────────────────────────────────────────────

        internal void LoadReward(string placement = null)
        {
            if (!CanProcessRequest() || !IsFormatEnabled(FGAdFormat.Rewarded)) return;

            foreach (var p in ActiveProviders())
            {
                var unit = ResolveFor(p, FGAdFormat.Rewarded, placement);
                if (unit != null) p.Impl.LoadRewarded(unit.AdUnitId);
            }
        }

        internal void ShowRewarded(string placement, string playMode, double currentLevel, Action onRewarded,
            Dictionary<string, object> parameters = null, Action<string> onFailed = null)
        {
            if (!CanProcessRequest() || !IsFormatEnabled(FGAdFormat.Rewarded))
            {
                onFailed?.Invoke("disabled");
                return;
            }

            foreach (var p in ActiveProviders())
            {
                var unit = ResolveFor(p, FGAdFormat.Rewarded, placement);
                if (unit == null || !p.Impl.IsRewardedReady(unit.AdUnitId)) continue;

                p.Impl.ShowRewarded(unit.AdUnitId, placement, playMode, currentLevel, onRewarded, parameters,
                    onFailed);
                return;
            }

            // KHÔNG gọi onRewarded ở đây: người chơi chưa xem ad thì không được nhận thưởng.
            FGLogHelper.Log($"[Ads] Rewarded chưa sẵn sàng ở mọi provider | placement:{placement}");
            onFailed?.Invoke("not_ready");
        }

        internal bool IsRewardedReady(string group = null)
        {
            if (_state != FGAdsState.Ready || !IsFormatEnabled(FGAdFormat.Rewarded)) return false;

            foreach (var p in ActiveProviders())
            {
                var unit = ResolveFor(p, FGAdFormat.Rewarded, group);
                if (unit != null && p.Impl.IsRewardedReady(unit.AdUnitId)) return true;
            }

            return false;
        }

        // ─── Banner ────────────────────────────────────────────────────────

        internal void LoadBanner(string placement = null)
        {
            if (!CanProcessRequest() || !IsFormatEnabled(FGAdFormat.Banner)) return;

            foreach (var p in ActiveProviders())
            {
                var unit = ResolveFor(p, FGAdFormat.Banner, placement);
                if (unit != null) p.Impl.LoadBanner(unit.AdUnitId);
            }
        }

        /// <summary>
        /// Game chủ động xin hiện banner. Ghi nhớ ý muốn: nếu chưa provider nào có hàng thì banner
        /// sẽ tự lên ngay khi load xong, game không phải gọi lại.
        /// </summary>
        internal void ShowBanner(string placement, string playMode, double currentLevel,
            Dictionary<string, object> parameters = null)
        {
            if (!CanProcessRequest() || !IsFormatEnabled(FGAdFormat.Banner)) return;

            _bannerWanted = true;
            _bannerSuppressed = false;
            _bannerPlacement = placement;
            _bannerPlayMode = playMode;
            _bannerLevel = currentLevel;
            _bannerParams = parameters;

            if (!ShowFirstReadyBanner())
                FGLogHelper.Log("[Ads][Banner] Chưa provider nào có hàng — sẽ tự hiện khi load xong.");
        }

        internal void HideBanner()
        {
            if (!CanProcessRequest()) return;

            _bannerWanted = false;
            _bannerSuppressed = true;
            _bannerOwner = null;

            // Ẩn ở MỌI provider, kể cả provider đang bị lọc theo country: không biết chắc cái nào
            // đang hiện, và sót một cái nghĩa là banner vẫn nằm trên màn hình sau khi game bảo ẩn.
            foreach (var p in _providers)
                p.Impl.HideBanner(ResolveFor(p, FGAdFormat.Banner, null)?.AdUnitId);
        }

        /// <summary>
        /// Banner của một provider vừa load xong. Đây là chỗ DUY NHẤT xử lý auto-show.
        /// </summary>
        private void OnProviderBannerLoaded(ProviderEntry entry)
        {
            if (!BannerWanted()) return;
            if (_bannerOwner == entry) return; // đang là chủ rồi (MAX auto-refresh bắn lại) — kệ

            var active = ActiveProviders();
            int idxNew = active.IndexOf(entry);
            if (idxNew < 0) return; // bị lọc theo country

            if (_bannerOwner != null)
            {
                int idxOwner = active.IndexOf(_bannerOwner);

                // Chủ hiện tại ưu tiên bằng hoặc cao hơn (đứng trước trong `providers`) thì giữ
                // nguyên. Không có cái này thì AdMob load xong sau sẽ hất banner của MAX xuống,
                // và cứ mỗi lần refresh lại đổi chủ một lần.
                if (idxOwner >= 0 && idxOwner <= idxNew) return;
            }

            ShowBannerFor(entry);
        }

        private void OnRemoteConfigFetchedForBanner()
        {
            if (_bannerOwner != null) return;
            if (!BannerWanted()) return;

            ShowFirstReadyBanner();
        }

        /// <summary>Provider đầu tiên (theo thứ tự trong config) đang có banner sẵn sàng.</summary>
        private bool ShowFirstReadyBanner()
        {
            foreach (var p in ActiveProviders())
            {
                var unit = ResolveFor(p, FGAdFormat.Banner, _bannerPlacement);
                if (unit == null) continue;

                // Phải hỏi IsBannerReady chứ không chỉ "có id": trước đây vòng lặp return ngay ở
                // provider đầu có id, nên nếu provider đó chưa load xong thì lệnh Show rơi vào hư
                // không và provider sau không bao giờ được thử.
                if (!p.Impl.IsBannerReady(unit.AdUnitId)) continue;

                ShowBannerFor(p);
                return true;
            }

            return false;
        }

        /// <summary>
        /// Trao slot cho một provider. Ẩn MỌI provider khác TRƯỚC khi hiện — đây là chỗ duy nhất
        /// giữ bất biến "tối đa một banner trên màn hình", nên mọi lối hiện banner phải đi qua đây.
        /// </summary>
        private void ShowBannerFor(ProviderEntry entry)
        {
            var unit = ResolveFor(entry, FGAdFormat.Banner, _bannerPlacement);
            if (unit == null) return;

            foreach (var p in _providers)
            {
                if (p == entry) continue;
                p.Impl.HideBanner(ResolveFor(p, FGAdFormat.Banner, null)?.AdUnitId);
            }

            _bannerOwner = entry;
            entry.Impl.ShowBanner(unit.AdUnitId, _bannerPlacement, _bannerPlayMode, _bannerLevel,
                _bannerParams);

            FGLogHelper.Log($"[Ads][Banner] Slot thuộc về {entry.Kind} | unit:{unit.AdUnitId}");
        }

        /// <summary>
        /// Có ai muốn banner hiện không — do game gọi ShowBanner, hoặc do remote config bật
        /// auto-show.
        ///
        /// <para>Giá trị auto-show chốt ĐÚNG MỘT LẦN. Đọc lại mỗi lần banner load thì cùng một phiên
        /// có thể ra hai câu trả lời khác nhau (remote fetch xong xen giữa hai lần load), và
        /// provider về sau sẽ tự cho mình quyền hiện thêm một banner nữa.</para>
        /// </summary>
        private bool BannerWanted()
        {
            if (_bannerSuppressed) return false;

            if (_bannerWanted) return true;

            if (!_autoShowResolved)
            {
                var sdk = FGSDK.Instance;
                if (sdk == null || !sdk.IsRemoteConfigReady()) return false;

                _bannerAutoShow = sdk.GetRemoteConfigBool("IsBannerAutoShow", false);
                _autoShowResolved = true;
                FGLogHelper.Log($"[Ads][Banner] auto-show = {_bannerAutoShow} (chốt một lần).");
            }

            return _bannerAutoShow;
        }

        // ─── App Open ──────────────────────────────────────────────────────

        /// <summary>Nạp cho mọi provider — cùng lý do với <see cref="LoadInterstitial"/>.</summary>
        internal void LoadAppOpen(string group = null)
        {
            if (!CanProcessRequest() || !IsFormatEnabled(FGAdFormat.AppOpen)) return;

            foreach (var p in ActiveProviders())
            {
                var unit = ResolveFor(p, FGAdFormat.AppOpen, group);
                if (unit != null) p.Impl.LoadAppOpen(unit.AdUnitId);
            }
        }

        /// <summary>
        /// Cùng luật với <see cref="ShowInterstitial"/>: group chọn unit, placement chỉ để tracking,
        /// và group khớp entry AdMob thì AdMob được thử trước MAX.
        /// </summary>
        internal void ShowAppOpen(string placement, string playMode, double currentLevel,
            string group = null, Dictionary<string, object> parameters = null)
        {
            if (!CanProcessRequest() || !IsFormatEnabled(FGAdFormat.AppOpen)) return;

            foreach (var p in ProvidersForGroup(FGAdFormat.AppOpen, group))
            {
                var unit = ResolveFor(p, FGAdFormat.AppOpen, group);
                if (unit == null || !p.Impl.IsAppOpenReady(unit.AdUnitId)) continue;

                p.Impl.ShowAppOpen(unit.AdUnitId, placement, playMode, currentLevel, parameters);
                return;
            }

            FGLogHelper.Log(
                $"[Ads] AppOpen chưa sẵn sàng ở mọi provider | group:{Show(group)} placement:{placement}");
        }

        internal bool IsAppOpenReady(string group = null)
        {
            if (_state != FGAdsState.Ready || !IsFormatEnabled(FGAdFormat.AppOpen)) return false;

            foreach (var p in ActiveProviders())
            {
                var unit = ResolveFor(p, FGAdFormat.AppOpen, group);
                if (unit != null && p.Impl.IsAppOpenReady(unit.AdUnitId)) return true;
            }

            return false;
        }

        // ─── MRec ──────────────────────────────────────────────────────────

        internal void LoadMRec(string placement = null)
        {
            if (!CanProcessRequest() || !IsFormatEnabled(FGAdFormat.MRec)) return;

            foreach (var p in ActiveProviders())
            {
                var unit = ResolveFor(p, FGAdFormat.MRec, placement);
                if (unit != null) p.Impl.LoadMRec(unit.AdUnitId);
            }
        }

        internal void ShowMRec(string placement, string playMode, double currentLevel,
            Dictionary<string, object> parameters = null)
        {
            ForFirstReadyMRec(placement, (p, unit) =>
                p.Impl.ShowMRec(unit.AdUnitId, placement, playMode, currentLevel, parameters));
        }

        internal void ShowMRecAt(string placement, string playMode, double currentLevel, Vector2 screenPos,
            Dictionary<string, object> parameters = null)
        {
            ForFirstReadyMRec(placement, (p, unit) =>
                p.Impl.ShowMRecAt(unit.AdUnitId, placement, playMode, currentLevel, screenPos, parameters));
        }

        internal void ShowMRecPreset(string placement, string playMode, double currentLevel, int adPosition,
            Dictionary<string, object> parameters = null)
        {
            ForFirstReadyMRec(placement, (p, unit) =>
                p.Impl.ShowMRecPreset(unit.AdUnitId, placement, playMode, currentLevel, adPosition, parameters));
        }

        private void ForFirstReadyMRec(string placement, Action<ProviderEntry, FGResolvedUnit> action)
        {
            if (!CanProcessRequest() || !IsFormatEnabled(FGAdFormat.MRec)) return;

            ProviderEntry firstWithUnit = null;
            FGResolvedUnit firstUnit = null;

            foreach (var p in ActiveProviders())
            {
                var unit = ResolveFor(p, FGAdFormat.MRec, placement);
                if (unit == null) continue;

                if (firstWithUnit == null)
                {
                    firstWithUnit = p;
                    firstUnit = unit;
                }

                if (p.Impl.IsMRecReady(unit.AdUnitId))
                {
                    action(p, unit);
                    return;
                }
            }

            // Không cái nào sẵn sàng → nạp ở provider ưu tiên nhất để lần sau có.
            if (firstWithUnit != null) firstWithUnit.Impl.LoadMRec(firstUnit.AdUnitId);
        }

        internal void UpdateMRecPosition(Vector2 screenPos)
        {
            if (!CanProcessRequest()) return;
            foreach (var p in ActiveProviders()) p.Impl.UpdateMRecPosition(screenPos);
        }

        internal void UpdateMRecPosition(int adPosition)
        {
            if (!CanProcessRequest()) return;
            foreach (var p in ActiveProviders()) p.Impl.UpdateMRecPosition(adPosition);
        }

        internal void HideMRec()
        {
            if (!CanProcessRequest()) return;
            foreach (var p in ActiveProviders()) p.Impl.HideMRec();
        }

        internal void DestroyMRec()
        {
            if (!CanProcessRequest()) return;
            foreach (var p in ActiveProviders()) p.Impl.DestroyMRec();
        }

        internal bool IsMRecReady()
        {
            if (_state != FGAdsState.Ready || !IsFormatEnabled(FGAdFormat.MRec)) return false;

            foreach (var p in ActiveProviders())
            {
                var unit = ResolveFor(p, FGAdFormat.MRec, null);
                if (unit != null && p.Impl.IsMRecReady(unit.AdUnitId)) return true;
            }

            return false;
        }

        // ─── Helpers ───────────────────────────────────────────────────────

        private bool IsFormatEnabled(FGAdFormat format)
        {
            if (_config == null) return true; // không có config v2 → không chặn gì, để provider tự quyết
            return _config.IsFormatEnabled(format);
        }
    }
}
