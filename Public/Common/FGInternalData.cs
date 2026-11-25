using FunGlobalSDK.Utils;

namespace FunGlobalSDK.Public.Common
{
    public static class FGInternalData
    {
        public static bool IsRemoveAds
        {
            get => FGPlayerprefHelper.GetBool("FGRemoveAds", false);
            set => FGPlayerprefHelper.SetBool("FGRemoveAds", value);
        }
    }
}