using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using FunGlobalSDK.Public.Common;
using FunGlobalSDK.Utils;
using UnityEngine;

namespace FunGlobalSDK.Public.Core
{
    public static class FGInitFunnel
    {
        public enum Step
        {
            Start,
            Firebase,
            Consent,
            Att,
            Ads,
            RemoteConfig,
            AppsFlyer,
            Done
        }

        public const string Success = "success";
        public const string Fail = "fail";
        public const string Timeout = "timeout";
        public const string Skip = "skip";
        public const string Disabled = "disabled";
        public const string Error = "error";

        private const string LaunchIndexKey = "fg_launch_index";
        private const float StepTimeoutSeconds = 10f;
        private const float DoneTimeoutSeconds = 15f;
        private const int MaxValueLength = 100;

        private static readonly string[] EventNames =
        {
            "sdk_init_start",
            "sdk_init_firebase",
            "sdk_init_consent",
            "sdk_init_att",
            "sdk_init_ads",
            "sdk_init_remote_config",
            "sdk_init_appsflyer",
            "sdk_init_done"
        };

        private static readonly string[] IssueNames =
        {
            null,
            null,
            "consent",
            null,
            "ads",
            "remote_config",
            "appsflyer",
            null
        };

        private sealed class StepState
        {
            public bool Started;
            public long StartedMs;
            public bool Completed;
            public long CompletedMs;
            public string Result;
            public string NetType;
            public Dictionary<string, object> Extra;
        }

        private static readonly StepState[] Steps = new StepState[EventNames.Length];
        private static readonly List<string> ExtraIssues = new List<string>();
        private static readonly Stopwatch Clock = new Stopwatch();

        private static bool _begun;
        private static long _launchIndex;
        private static int _next;
        private static long _lastReachedMs;
        private static bool _startLoggedNatively;
        private static Action<string, Dictionary<string, object>> _sink;

        static FGInitFunnel()
        {
            ResetState();
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetState()
        {
            for (int i = 0; i < Steps.Length; i++) Steps[i] = new StepState();
            ExtraIssues.Clear();
            Clock.Reset();
            _begun = false;
            _launchIndex = 0;
            _next = 0;
            _lastReachedMs = 0;
            _startLoggedNatively = false;
            _sink = null;
        }

        private static long NowMs => Clock.ElapsedMilliseconds;

        public static void Begin()
        {
            if (_begun) return;
            _begun = true;
            Clock.Start();

            _launchIndex = PlayerPrefs.GetInt(LaunchIndexKey, 0) + 1;
            PlayerPrefs.SetInt(LaunchIndexKey, (int)_launchIndex);
            PlayerPrefs.Save();

            var start = Steps[(int)Step.Start];
            start.Completed = true;
            start.CompletedMs = 0;
            start.NetType = NetType();
            start.Extra = new Dictionary<string, object> { { "sdk_version", FGConstValue.SdkVersion } };

            _startLoggedNatively = TryLogNative(EventNames[(int)Step.Start], BuildParams(Step.Start, start, 0));
        }

        public static void Started(Step step)
        {
            var now = NowMs;
            FGMainThreadDispatcher.EnqueueCallback(() =>
            {
                var s = Steps[(int)step];
                if (s.Started || s.Completed) return;
                s.Started = true;
                s.StartedMs = now;
            });
        }

        public static void StartTimeout(Step step)
        {
            FGMainThreadDispatcher.EnqueueCoroutine(CompleteAfter(step, StepTimeoutSeconds));
        }

        public static void Complete(Step step, string result = null, Dictionary<string, object> extra = null)
        {
            var now = NowMs;
            FGMainThreadDispatcher.EnqueueCallback(() => CompleteOnMain(step, result, extra, now));
        }

        public static void CompleteAds(string result, string adNetwork)
        {
            Complete(Step.Ads, result, new Dictionary<string, object> { { "ad_network", adNetwork } });
        }

        public static void AddIssue(string sdk, string result)
        {
            FGMainThreadDispatcher.EnqueueCallback(() =>
            {
                var issue = $"{sdk}:{result}";
                if (!ExtraIssues.Contains(issue)) ExtraIssues.Add(issue);
            });
        }

        public static void AttachSink(Action<string, Dictionary<string, object>> sink)
        {
            FGMainThreadDispatcher.EnqueueCallback(() =>
            {
                _sink = sink;
                Flush();
            });
        }

        private static void CompleteOnMain(Step step, string result, Dictionary<string, object> extra, long now)
        {
            if (!_begun) Begin();

            var s = Steps[(int)step];
            if (s.Completed) return;

            s.Completed = true;
            s.CompletedMs = now;
            s.Result = result;
            s.Extra = extra;
            s.NetType = NetType();

            if (step == Step.Done)
                FGMainThreadDispatcher.EnqueueCoroutine(ExpireAfterDone());

            Flush();
        }

        private static IEnumerator CompleteAfter(Step step, float seconds)
        {
            yield return new WaitForSecondsRealtime(seconds);
            if (step == Step.Ads) CompleteAds(Timeout, "none");
            else Complete(step, Timeout);
        }

        private static IEnumerator ExpireAfterDone()
        {
            yield return new WaitForSecondsRealtime(DoneTimeoutSeconds);
            CompleteAds(Timeout, "none");
            Complete(Step.RemoteConfig, Timeout);
            Complete(Step.AppsFlyer, Timeout);
        }

        private static void Flush()
        {
            while (_next < Steps.Length)
            {
                var s = Steps[_next];
                if (!s.Completed) return;

                var step = (Step)_next;
                var reached = Math.Max(s.CompletedMs, _lastReachedMs);

                if (step == Step.Start && _startLoggedNatively)
                {
                    _lastReachedMs = reached;
                    _next++;
                    continue;
                }

                if (_sink == null) return;

                _lastReachedMs = reached;
                _next++;

                try
                {
                    _sink(EventNames[(int)step], BuildParams(step, s, reached));
                }
                catch (Exception e)
                {
                    FGLogHelper.Error($"[InitFunnel] {EventNames[(int)step]}: {e.Message}");
                }
            }
        }

        private static Dictionary<string, object> BuildParams(Step step, StepState s, long reachedMs)
        {
            var p = new Dictionary<string, object>
            {
                { "launch_index", _launchIndex },
                { "net_type", s.NetType ?? NetType() }
            };

            if (step != Step.Start)
                p["elapsed_ms"] = reachedMs;

            if (step != Step.Start && step != Step.Done)
                p["step_ms"] = s.Started ? Math.Max(0L, s.CompletedMs - s.StartedMs) : 0L;

            if (!string.IsNullOrEmpty(s.Result))
                p["result"] = s.Result;

            if (s.Extra != null)
                foreach (var kv in s.Extra)
                    p[kv.Key] = kv.Value;

            if (step == Step.Done)
                p["issues"] = Issues();

            return p;
        }

        private static string Issues()
        {
            var list = new List<string>();
            for (int i = 0; i < Steps.Length; i++)
            {
                var name = IssueNames[i];
                var result = Steps[i].Result;
                if (name == null || string.IsNullOrEmpty(result)) continue;
                if (result == Fail || result == Timeout || result == Error)
                    list.Add($"{name}:{result}");
            }

            list.AddRange(ExtraIssues);
            if (list.Count == 0) return "none";

            var joined = string.Join(",", list);
            return joined.Length <= MaxValueLength ? joined : joined.Substring(0, MaxValueLength);
        }

        private static string NetType()
        {
            switch (Application.internetReachability)
            {
                case NetworkReachability.ReachableViaLocalAreaNetwork: return "wifi";
                case NetworkReachability.ReachableViaCarrierDataNetwork: return "cellular";
                default: return "none";
            }
        }

        private static bool TryLogNative(string name, Dictionary<string, object> parameters)
        {
#if UNITY_ANDROID && !UNITY_EDITOR && FIREBASE_ANALYTIC_ENABLE
            try
            {
                using (var player = new AndroidJavaClass("com.unity3d.player.UnityPlayer"))
                using (var activity = player.GetStatic<AndroidJavaObject>("currentActivity"))
                using (var analyticsClass = new AndroidJavaClass("com.google.firebase.analytics.FirebaseAnalytics"))
                using (var analytics = analyticsClass.CallStatic<AndroidJavaObject>("getInstance", activity))
                using (var bundle = new AndroidJavaObject("android.os.Bundle"))
                {
                    foreach (var kv in parameters)
                    {
                        if (kv.Value is long l) bundle.Call("putLong", kv.Key, l);
                        else if (kv.Value is int i) bundle.Call("putLong", kv.Key, (long)i);
                        else bundle.Call("putString", kv.Key, kv.Value?.ToString() ?? "");
                    }

                    analytics.Call("logEvent", name, bundle);
                }

                FGLogHelper.TrackingLog($"[InitFunnel] {name} (native)");
                return true;
            }
            catch (Exception e)
            {
                FGLogHelper.Warning($"[InitFunnel] {name} native: {e.Message}");
                return false;
            }
#else
            return false;
#endif
        }
    }
}
