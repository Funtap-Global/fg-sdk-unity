using System;
using System.Collections.Generic;
using FunGlobalSDK.Public.Common;

namespace FunGlobalSDK.Analytics.Tracking.Models
{
    public class FGSetUserPropertiesEvent
    {

        public Dictionary<string, object> UserProperties { get; }

       
        public FGSetUserPropertiesEvent(Dictionary<string, object> userProperties)
        {
            UserProperties = userProperties ?? new Dictionary<string, object>();
        }

    }
    public class FGTrackingEvent
    {
        #region Properties

        public string EventName { get; }


        public Dictionary<string, object> Parameters { get; }

        public List<FGEvent.ProviderType> Providers { get; }

        public long Timestamp { get; }

        #endregion

        #region Constructor

        public FGTrackingEvent(string name)
        {
            EventName = name;
            Parameters = new Dictionary<string, object>();
            Providers = null;
            Timestamp = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        }

        public FGTrackingEvent(string name, List<FGEvent.ProviderType> providerTypes,
            Dictionary<string, object> parameters)
        {
            EventName = name;
            Providers = providerTypes;
            Parameters = parameters ?? new Dictionary<string, object>();
            Timestamp = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        }

        public FGTrackingEvent(string name, List<FGEvent.ProviderType> providerTypes,
            params (string key, object value)[] parameters)
        {
            EventName = name;
            Providers = providerTypes;
            Parameters = new Dictionary<string, object>();

            if (parameters == null)
                return;

            foreach (var (key, value) in parameters)
            {
                if (string.IsNullOrEmpty(key))
                    continue;

                if (value == null)
                    continue;

                if (key == default)
                    continue;

                Parameters[key] = value;
            }
        }

        #endregion
    }
}