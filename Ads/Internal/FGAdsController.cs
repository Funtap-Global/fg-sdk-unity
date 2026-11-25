using System.Collections.Generic;
using System.Linq;
using Ads.Providers.Admob;
using FunGlobalSDK.Ads.Core;
using FunGlobalSDK.Ads.Main;
using FunGlobalSDK.Ads.Native;
using FunGlobalSDK.Ads.Providers.Base;
using FunGlobalSDK.Ads.Providers.Max;
using FunGlobalSDK.Config;
using FunGlobalSDK.Public.Common;
using FunGlobalSDK.Public.Core;
using FunGlobalSDK.Utils;
using UnityEngine;

namespace FunGlobalSDK.Ads.Internal
{
    public class FGAdsController : MonoBehaviour
    {
        private FGAdsOrchestrator _orchestrator;
        private bool _initialized;

        private void Awake()
        {
            DontDestroyOnLoad(gameObject);

            // Ads phụ thuộc THỜI ĐIỂM consent, không phụ thuộc kết quả consent — và tuyệt đối
            // không phụ thuộc tracking. Trước 4.0.0 chỗ này bám OnAllProvidersReady: Firebase treo
            // ở CheckAndFixDependencies là ads không bao giờ init, trong khi SDK vẫn báo ready.
            FGEvent.InitEvent.ConsentInitComplete += OnConsentComplete;
        }

        private void OnDestroy()
        {
            FGEvent.InitEvent.ConsentInitComplete -= OnConsentComplete;
            FGAds.Instance.DestroyEvent();
        }

        private void OnConsentComplete(bool isConsent) => Initialize();

        public void Initialize()
        {
            if (_initialized) return;
            _initialized = true;
            FGInitFunnel.Started(FGInitFunnel.Step.Ads);

            var config = LoadConfig();
            if (config == null)
            {
                FGLogHelper.Error("[Ads] Không có config ads — bỏ qua init.");
                FGInitFunnel.CompleteAds(FGInitFunnel.Disabled, "none");
                FGInitStateMachine.SetReady(FGEvent.FGInitState.Ads);
                return;
            }

            // Config có lỗi chặn thì KHÔNG init. Chạy tiếp với id trống / layout không tồn tại chỉ
            // đẩy lỗi xuống tầng native, nơi thông báo mơ hồ hơn nhiều.
            if (FGAdsConfigController.HasBlockingIssue)
            {
                FGLogHelper.Error("[Ads] fg_ads_config.json có lỗi chặn — ads KHÔNG init. Xem log validate ở trên.");
                FGInitFunnel.CompleteAds(FGInitFunnel.Disabled, "none");
                FGInitStateMachine.SetReady(FGEvent.FGInitState.Ads);
                return;
            }

            if (!config.Raw.enabled)
            {
                FGLogHelper.Warning("[Ads] enabled = false trong config — ads tắt hoàn toàn.");
                FGInitFunnel.CompleteAds(FGInitFunnel.Disabled, "none");
                FGInitStateMachine.SetReady(FGEvent.FGInitState.Ads);
                return;
            }

            var providers = CreateProviders(config);
            bool nativeWanted = config.Providers.Contains(FGAdProvider.Native);

            if (providers.Count > 0)
            {
                _orchestrator = new FGAdsOrchestrator(config, providers);
                _orchestrator.Initialize();
            }
            else if (nativeWanted)
            {
                // Chỉ native là cấu hình HỢP LỆ, không phải lỗi: CreateProviders cố tình bỏ qua
                // FGAdProvider.Native vì native không có IFGAdsProvider — nó không nằm trong
                // waterfall. Trả về đây với danh sách rỗng là chuyện bình thường.
                FGLogHelper.Log("[Ads] Chỉ có native trong 'providers' — không dựng waterfall inter/banner.");
            }
            else
            {
                FGLogHelper.Error("[Ads] Không dựng được provider nào — kiểm tra 'providers' và define symbol.");
                FGInitFunnel.CompleteAds(FGInitFunnel.Disabled, "none");
                FGInitStateMachine.SetReady(FGEvent.FGInitState.Ads);
                return;
            }

            // Nối FGEvent.Ads.* trong MỌI trường hợp còn đi tới đây. Bỏ qua bước này ở nhánh
            // native-only là mọi hàm ShowNative* của FGSDK thành no-op im lặng, vì chúng đi qua
            // delegate mà chỉ chỗ này gán. _orchestrator null là hợp lệ — các hàm native không dùng.
            FGAds.Instance.Initialize(_orchestrator);

            // Native có router riêng, độc lập với orchestrator.
            FGNativeAdsRouter.Instance.Initialize(config);

            // Không có waterfall thì không ai bắn cờ ready — native init xong là xong.
            if (providers.Count == 0)
            {
                bool nativeReady = FGNativeAdsRouter.Instance.IsAvailable;
                FGInitFunnel.CompleteAds(nativeReady ? FGInitFunnel.Success : FGInitFunnel.Fail,
                    nativeReady ? "native" : "none");
                FGInitStateMachine.SetReady(FGEvent.FGInitState.Ads);
            }
        }

        private static FGAdsRuntimeConfig LoadConfig() => FGAdsConfigController.Config;

        private static List<KeyValuePair<FGAdProvider, IFGAdsProvider>> CreateProviders(FGAdsRuntimeConfig config)
        {
            var list = new List<KeyValuePair<FGAdProvider, IFGAdsProvider>>();
            bool isFirst = true;

            foreach (var kind in config.Providers)
            {
                IFGAdsProvider impl = null;

                switch (kind)
                {
                    case FGAdProvider.Max:
                        impl = new FGMaxAdsProvider(BuildMaxUnits(config));
                        break;

                    case FGAdProvider.AdMob:
                        impl = new FGAdmobAdsProvider(BuildAdmobOptions(config, isBackfill: !isFirst));
                        break;

                    case FGAdProvider.Native:
                        // Không có provider ads cho native: nó không nằm trong waterfall.
                        // Có mặt trong 'providers' chỉ nghĩa là bật module — xem FGNativeAdsRouter.
                        continue;
                }

                if (impl == null) continue;

                list.Add(new KeyValuePair<FGAdProvider, IFGAdsProvider>(kind, impl));
                isFirst = false;
            }

            return list;
        }

        /// <summary>
        /// Phân giải ad unit của MAX theo nền tảng hiện tại.
        ///
        /// <para>MAX chạy waterfall bên trong một ad unit nên mỗi format đúng một id — không có gì để
        /// định tuyến theo <c>pos</c>, vì vậy phân giải một lần lúc dựng provider là đủ.</para>
        /// </summary>
        private static FGMaxAdUnits BuildMaxUnits(FGAdsRuntimeConfig config)
        {
            return new FGMaxAdUnits
            {
                SdkKey = config.Raw.maxSdkKey,
                AdaptiveBanner = config.AdaptiveBanner,
                BannerPosition = config.BannerPosition ?? "bottom",
                Interstitial = MaxUnit(config, FGAdFormat.Interstitial),
                Rewarded = MaxUnit(config, FGAdFormat.Rewarded),
                Banner = MaxUnit(config, FGAdFormat.Banner),
                AppOpen = MaxUnit(config, FGAdFormat.AppOpen),
                MRec = MaxUnit(config, FGAdFormat.MRec),
            };
        }

        /// <summary>
        /// Dựng ad unit của MAX cho một format, kèm danh sách tầng giá sàn nếu có khai.
        ///
        /// <para>Hai nhánh, một kết quả: format không chia tầng vẫn ra một danh sách một phần tử tên
        /// <c>"all"</c>. Provider vì thế không bao giờ phải hỏi "format này có tầng không" — nó chỉ
        /// duyệt danh sách.</para>
        ///
        /// <para>Khi đã khai tầng thì <c>max.interstitial</c> / <c>max.rewarded</c> phẳng bị BỎ QUA
        /// hoàn toàn — hai nguồn id cho cùng một format là cách chắc chắn nhất để một hôm nào đó
        /// chạy nhầm id mà không ai biết. <see cref="FGMaxAdUnit.Id"/> lúc này mang id của tầng đầu,
        /// chỉ để log.</para>
        /// </summary>
        private static FGMaxAdUnit MaxUnit(FGAdsRuntimeConfig config, FGAdFormat format)
        {
            var floors = config.MaxFloorsOf(format);

            if (floors.Count == 0)
            {
                var resolved = config.Resolve(FGAdProvider.Max, format, null);
                var id = resolved?.AdUnitId ?? "";

                var flat = new FGMaxAdUnit
                {
                    Id = id,
                    Enabled = config.IsFormatEnabled(format) && resolved != null && resolved.IsValid
                };

                if (!string.IsNullOrEmpty(id))
                    flat.Floors.Add(new FGMaxFloor { Name = FGMaxFloors.All, Id = id });

                return flat;
            }

            var unit = new FGMaxAdUnit
            {
                Id = floors[0].AdUnitId,
                Enabled = config.IsFormatEnabled(format)
            };

            foreach (var f in floors)
                unit.Floors.Add(new FGMaxFloor { Name = f.Floor, Id = f.AdUnitId });

            FGLogHelper.Log(
                $"[Ads MAX] {format} floors: {string.Join(" > ", unit.Floors.Select(x => $"{x.Name}={x.Id}"))}");

            return unit;
        }

        private static FGAdmobProviderOptions BuildAdmobOptions(FGAdsRuntimeConfig config, bool isBackfill)
        {
            var raw = config.Raw;
            var b = raw.behavior ?? new FGAdsBehavior();

            return new FGAdmobProviderOptions
            {
                AppId = FGAdsRuntimeConfig.Pick(raw.admobAppId),
                RetryBaseSeconds = b.retryBaseSeconds,
                RetryMaxSeconds = b.retryMaxSeconds,
                RetryMaxAttempts = b.retryMaxAttempts,
                IsBackfill = isBackfill,

                // Hỏi lại config ở thời điểm ad đóng chứ không chốt bool lúc init: cờ nằm ở tầng
                // entry nên mỗi ad unit một câu trả lời.
                AutoReloadInterstitial = id => config.AutoReloadAfterClose(FGAdFormat.Interstitial, id),
                AutoReloadRewarded = id => config.AutoReloadAfterClose(FGAdFormat.Rewarded, id),
                AutoReloadAppOpen = id => config.AutoReloadAfterClose(FGAdFormat.AppOpen, id),

                AdaptiveBanner = config.AdaptiveBanner,
                BannerPosition = config.BannerPosition ?? "bottom",

                // MRecPosition không đọc từ config: MRec đặt vị trí lúc chạy bằng
                // UpdateMRecPosition theo object trong scene, nên giá trị ở đây chỉ là chỗ đứng tạm
                // giữa lúc tạo view và lời gọi đầu tiên của game. Giữ mặc định "center" trong
                // FGAdmobProviderOptions — MAX cũng hardcode Centered lúc CreateMRec.
            };
        }
    }
}
