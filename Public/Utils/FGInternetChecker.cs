using System.Collections;
using FunGlobalSDK.Public.Common;
using UnityEngine;

namespace FunGlobalSDK.Utils
{
    public class FGInternetChecker : FGMonoAutoSingleton<FGInternetChecker>
    {
        [SerializeField] private bool fakeInternet;

        private const float CheckInterval = 5f;
        private bool _lastState;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void AutoStart() => _ = Instance;

        protected override void Awake()
        {
            base.Awake();
            _lastState = IsConnected;
            StartCoroutine(CheckLoop());
        }

        public bool IsConnected
        {
            get
            {
#if UNITY_EDITOR
                if (fakeInternet) return true;
#endif
                return Application.internetReachability != NetworkReachability.NotReachable;
            }
        }

        private IEnumerator CheckLoop()
        {
            var wait = new WaitForSeconds(CheckInterval);
            while (true)
            {
                yield return wait;
                var current = IsConnected;
                if (!_lastState && current)
                {
                    FGLogHelper.Log("[InternetChecker] Network restored");
                    FGEvent.Network.OnNetworkRestored?.Invoke();
                }
                else if (_lastState && !current)
                {
                    FGLogHelper.Log("[InternetChecker] Network lost");
                    FGEvent.Network.OnNetworkLost?.Invoke();
                }
                _lastState = current;
            }
        }
    }
}
