namespace FunGlobalSDK.Public.Common
{
    public class FGAdsInfo
    {
        public string AdID { get; private set; }
        public string AdFormat { get; private set; }
        public string NetworkName { get; private set; }
        public string NetworkPlacement { get; private set; }
        public string Placement { get; private set; }
        public string CreativeIdentifier { get; private set; }
        public double Revenue { get; private set; }
        public string RevenuePrecision { get; private set; }
        public long LatencyMillis { get; private set; }
        public string DspName { get; private set; }

        public FGAdsInfo(string adUnitIdentifier, string adFormat, string networkName, string networkPlacement, string placement, string creativeIdentifier, double revenue, string revenuePrecision, long latencyMillis, string dspName)
        {
            AdID = adUnitIdentifier;
            AdFormat = adFormat;
            NetworkName = networkName;
            NetworkPlacement = networkPlacement;
            Placement = placement;
            CreativeIdentifier = creativeIdentifier;
            Revenue = revenue;
            RevenuePrecision = revenuePrecision;
            LatencyMillis = latencyMillis;
            DspName = dspName;
        }
    }
}