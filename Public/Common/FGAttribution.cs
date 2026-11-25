using System;
using FunGlobalSDK.Utils;

namespace FunGlobalSDK.Public.Common
{
    public enum FGUserSource
    {
        Unknown = 0,
        Organic = 1,
        Campaign = 2,
    }

    public static class FGAttribution
    {
        private const string KeySource = "FGUserSource";
        private const string KeyMediaSource = "FGMediaSource";
        private const string KeyCampaign = "FGCampaign";

        public static FGUserSource Source =>
            (FGUserSource)FGPlayerprefHelper.GetInt(KeySource, (int)FGUserSource.Unknown);

        public static string MediaSource => FGPlayerprefHelper.GetString(KeyMediaSource, "");

        public static string Campaign => FGPlayerprefHelper.GetString(KeyCampaign, "");

        public static void Resolve(string afStatus, bool isFirstLaunch, string mediaSource, string campaign)
        {
            var incoming = Parse(afStatus);
            if (incoming == FGUserSource.Unknown) return;

            if (!isFirstLaunch)
            {
                if (Source != FGUserSource.Unknown) return;
                if (incoming == FGUserSource.Organic) return;
            }

            FGPlayerprefHelper.SetInt(KeySource, (int)incoming);
            FGPlayerprefHelper.SetString(KeyMediaSource, mediaSource ?? "");
            FGPlayerprefHelper.SetString(KeyCampaign, campaign ?? "");

            FGLogHelper.Log($"[Attribution] source={incoming} | media_source={mediaSource}" +
                            $" | campaign={campaign} | first_launch={isFirstLaunch}");

            FGPublicEvent.Attribution.OnUserSourceResolved?.Invoke(incoming);
        }

        private static FGUserSource Parse(string afStatus)
        {
            if (string.IsNullOrEmpty(afStatus)) return FGUserSource.Unknown;

            if (afStatus.Equals("Non-organic", StringComparison.OrdinalIgnoreCase))
                return FGUserSource.Campaign;

            if (afStatus.Equals("Organic", StringComparison.OrdinalIgnoreCase))
                return FGUserSource.Organic;

            return FGUserSource.Unknown;
        }
    }
}
