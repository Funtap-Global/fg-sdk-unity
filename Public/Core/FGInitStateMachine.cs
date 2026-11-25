using FunGlobalSDK.Public.Common;
using FunGlobalSDK.Utils;
using UnityEngine;

namespace FunGlobalSDK.Public.Core
{
    public static class FGInitStateMachine
    {
        private static FGEvent.FGInitState _state = FGEvent.FGInitState.None;
        private static bool _hasFiredReady = false;
        private static readonly object _lock = new object();

        public static bool IsReady =>
            (_state & FGEvent.FGInitState.Analystic) != 0 &&
            (_state & FGEvent.FGInitState.Ads) != 0;

        public static bool IsAnalysticReady => (_state & FGEvent.FGInitState.Analystic) != 0;
        public static bool IsMaxReady => (_state & FGEvent.FGInitState.Ads) != 0;

        public static void SetReady(FGEvent.FGInitState state)
        {
            lock (_lock)
            {
                _state |= state;
                CheckReady();
            }
        }

        public static void Reset()
        {
            lock (_lock)
            {
                _state = FGEvent.FGInitState.None;
                _hasFiredReady = false;
                FGLogHelper.Log("[SDK State Machine] Reset — waiting for all modules to re-initialize.");
            }
        }

        private static void CheckReady()
        {
            // Fix #3: đổi label "Firebase" → "Analystic" cho đúng thực tế
            bool analysticReady = (_state & FGEvent.FGInitState.Analystic) != 0;
            bool maxReady = (_state & FGEvent.FGInitState.Ads) != 0;
            FGLogHelper.Log($"[SDK State Machine] CheckReady | Analystic: {analysticReady} | MAX: {maxReady} | AllReady: {IsReady}");

            if (IsReady && !_hasFiredReady)
            {
                _hasFiredReady = true;
                FGLogHelper.Log("[SDK State Machine] ALL SDK READY → firing OnSDKReady");
                FGEvent.InitEvent.OnSDKReady?.Invoke();
            }
        }
    }
}