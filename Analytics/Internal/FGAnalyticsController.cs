using FunGlobalSDK.Analytics.RemoteConfig;
using FunGlobalSDK.Analytics.Tracking.Core;
using FunGlobalSDK.Analytics.Tracking.Providers.Firebase;
using FunGlobalSDK.Analytics.Tracking.Public;
using FunGlobalSDK.Public.Common;
using UnityEngine;

namespace FunGlobalSDK.Analytics.Internal
{
    public class FGAnalyticsController : MonoBehaviour
    {
        private FGTrackingOrchestrator _orchestrator;

        private void Awake()
        {
            DontDestroyOnLoad(gameObject);

            FGEvent.Tracking.OnInitTracking += Initialize;
        }

        private void Start()
        {
            FGRemoteConfigFirebase.Instance.RegisterEvent();
            FGFirebaseTrackingService.Prepare();
        }

        private void OnDestroy()
        {
            FGEvent.Tracking.OnInitTracking -= Initialize;
            FGTracking.Instance.DestroyEvent();
            FGRemoteConfigFirebase.Instance.DestroyEvent();
        }

        private void LoadConfig()
        {

        }
        public void Initialize(bool isConsent, bool isATTAuthorized)
        {
            LoadConfig();

            _orchestrator = new FGTrackingOrchestrator();
            _orchestrator.Initialize(isConsent, isATTAuthorized);

            FGTracking.Instance.InitializeEvent(_orchestrator);
        }
    }
}
