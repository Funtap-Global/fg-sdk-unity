using System.Collections.Generic;
using FunGlobalSDK.Analytics.Tracking.Models;
using FunGlobalSDK.Analytics.Tracking.Providers.Base;
using FunGlobalSDK.Config;
using FunGlobalSDK.Public.Common;

namespace FunGlobalSDK.Analytics.Tracking.Core
{
    internal class FGEventRouter
    {

        internal void RouteEvent(FGTrackingEvent trackingEvent, List<IFGTrackingService> providers)
        {
            if (trackingEvent == null || providers == null)
                return;

            foreach (var provider in providers)
            {
                if (!IsProviderEnabled(trackingEvent, provider))
                    continue;

                provider.LogEvent(trackingEvent);
            }
        }


        private bool IsProviderEnabled(FGTrackingEvent trackingEvent, IFGTrackingService provider)
        {

            FGEvent.ProviderType? type = GetProviderType(provider);
            if (type == null)
                return true;


            return trackingEvent.Providers.Contains(type.Value);
        }

        private FGEvent.ProviderType? GetProviderType(IFGTrackingService provider)
        {
            var name = provider.GetType().Name;

            if (name.Contains("Firebase")) return FGEvent.ProviderType.Firebase;
            if (name.Contains("AppsFlyer")) return FGEvent.ProviderType.AppsFlyer;
            if (name.Contains("Facebook")) return FGEvent.ProviderType.Facebook;

            return null;
        }
    }
}