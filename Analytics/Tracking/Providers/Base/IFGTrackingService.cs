using System.Collections.Generic;
using FunGlobalSDK.Analytics.Tracking.Models;

namespace FunGlobalSDK.Analytics.Tracking.Providers.Base
{
    public interface IFGTrackingService
    {
        void Initialize(bool isConsent, bool isATTAuthorized);

        void LogEvent(FGTrackingEvent trackingEvent);

        void SetConsent(bool consent, bool isATTAuthorized);

        void SetUserProperties(Dictionary<string, object> userpropertiesParam);
        
        void SaveUserId(string userId);
    }
}