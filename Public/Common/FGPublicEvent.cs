using System;

namespace FunGlobalSDK.Public.Common
{
    public static class FGPublicEvent
    {
        public static class Interstitial
        {
            public static Action<string> OnInterstitialRequestEvent;
            public static Action<FGAdsInfo> OnInterstitialLoadedEvent;
            public static Action<FGAdsInfo> OnInterstitialFailedToLoadEvent;
            public static Action<FGAdsInfo> OnInterstitialShownEvent;
            public static Action<FGAdsInfo> OnInterstitialFailedToShowEvent;
            public static Action<FGAdsInfo> OnInterstitialClickedEvent;
            public static Action<FGAdsInfo> OnInterstitialClosedEvent;
        }

        public static class Rewarded
        {
            public static Action<string> OnRewardedRequestEvent;
            public static Action<FGAdsInfo> OnRewardedLoadedEvent;
            public static Action<FGAdsInfo> OnRewardedFailedToLoadEvent;
            public static Action<FGAdsInfo> OnRewardedShownEvent;
            public static Action<FGAdsInfo> OnRewardedFailedToShowEvent;
            public static Action<FGAdsInfo> OnRewardedClickedEvent;
            public static Action<FGAdsInfo> OnRewardedClosedEvent;
            public static Action<FGAdsInfo> OnRewardedCompletedEvent;
        }

        public static class Banner
        {
            public static Action<string> OnBannerRequestEvent;
            public static Action<FGAdsInfo> OnBannerLoadedEvent;
            public static Action<FGAdsInfo> OnBannerFailedToLoadEvent;
            public static Action<FGAdsInfo> OnBannerShownEvent;
            public static Action<FGAdsInfo> OnBannerHiddenEvent;
            public static Action<FGAdsInfo> OnBannerClickedEvent;
            public static Action<FGAdsInfo> OnBannerRevenuePaidEvent;
        }

        public static class AppOpen
        {
            public static Action<string> OnAppOpenRequestEvent;
            public static Action<FGAdsInfo> OnAppOpenLoadedEvent;
            public static Action<FGAdsInfo> OnAppOpenFailedToLoadEvent;
            public static Action<FGAdsInfo> OnAppOpenShownEvent;
            public static Action<FGAdsInfo> OnAppOpenFailedToShowEvent;
            public static Action<FGAdsInfo> OnAppOpenClickedEvent;
            public static Action<FGAdsInfo> OnAppOpenClosedEvent;
        }

        public static class MRec
        {
            public static Action<string> OnMRecRequestEvent;
            public static Action<FGAdsInfo> OnMRecLoadedEvent;
            public static Action<FGAdsInfo> OnMRecFailedToLoadEvent;
            public static Action<FGAdsInfo> OnMRecShownEvent;
            public static Action<FGAdsInfo> OnMRecHiddenEvent;
            public static Action<FGAdsInfo> OnMRecClickedEvent;
            public static Action<FGAdsInfo> OnMRecRevenuePaidEvent;
        }
        
        public static class RemoteConfig
        {
            public static Action OnRemoteConfigFetched;
        }

        public static class Attribution
        {
            public static Action<FGUserSource> OnUserSourceResolved;
        }
    }
}