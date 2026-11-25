using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using FunGlobalSDK.Public.Common;
using FunGlobalSDK.Public.Core;
using FunGlobalSDK.Utils;
using Newtonsoft.Json;
using Newtonsoft.Json.Converters;
using Newtonsoft.Json.Linq;
using UnityEngine;
using Object = System.Object;
#if FIREBASE_REMOTECONFIG_ENABLE
using Firebase.RemoteConfig;
#endif

namespace FunGlobalSDK.Analytics.RemoteConfig
{
    public class FGRemoteConfigFirebase
    {
        private bool isInitialize = false;
        private bool _registered;
        public static FGRemoteConfigFirebase Instance => FGSingleton<FGRemoteConfigFirebase>.sharedInstance;

        private void OnFirebaseInitComplete()
        {
#if FIREBASE_REMOTECONFIG_ENABLE
            _ = FetchRemoteConfig();
#endif
        }

        public void RegisterEvent()
        {
            if (_registered) return;
            _registered = true;
#if FIREBASE_REMOTECONFIG_ENABLE
            FGEvent.InitEvent.FirebaseInitComplete += OnFirebaseInitComplete;
            FGEvent.RemoteConfig.OnGetRemoteConfig += GetRemoteConfig;
            FGEvent.RemoteConfig.OnGetRemoteConfigBool += GetRemoteConfigBool;
            FGEvent.RemoteConfig.OnGetRemoteConfigInt += GetRemoteConfigInt;
            FGEvent.RemoteConfig.OnGetRemoteConfigString += GetRemoteConfigString;
            FGEvent.RemoteConfig.IsRemoteConfigReady += RemoteConfigReady;
            FGEvent.Network.OnNetworkRestored += OnNetworkRestored;

            if (FGEvent.InitEvent.FirebaseReady)
                OnFirebaseInitComplete();
#else
            FGInitFunnel.Complete(FGInitFunnel.Step.RemoteConfig, FGInitFunnel.Skip);
#endif
        }

        public void DestroyEvent()
        {
            _registered = false;
#if FIREBASE_REMOTECONFIG_ENABLE
            FGEvent.InitEvent.FirebaseInitComplete -= OnFirebaseInitComplete;
            FGEvent.RemoteConfig.OnGetRemoteConfig -= GetRemoteConfig;
            FGEvent.RemoteConfig.OnGetRemoteConfigBool -= GetRemoteConfigBool;
            FGEvent.RemoteConfig.OnGetRemoteConfigInt -= GetRemoteConfigInt;
            FGEvent.RemoteConfig.OnGetRemoteConfigString -= GetRemoteConfigString;
            FGEvent.RemoteConfig.IsRemoteConfigReady -= RemoteConfigReady;
            FGEvent.Network.OnNetworkRestored -= OnNetworkRestored;
#endif
        }

        private void OnNetworkRestored()
        {
#if FIREBASE_REMOTECONFIG_ENABLE
            if (!isInitialize && FGEvent.InitEvent.FirebaseReady)
                _ = FetchRemoteConfig();
#endif
        }


        public bool RemoteConfigReady()
        {
#if FIREBASE_REMOTECONFIG_ENABLE
            return isInitialize;
#endif
            return false;
        }

        public async Task FetchRemoteConfig()
        {
#if FIREBASE_REMOTECONFIG_ENABLE
            FGInitFunnel.Started(FGInitFunnel.Step.RemoteConfig);
            FGInitFunnel.StartTimeout(FGInitFunnel.Step.RemoteConfig);
            try
            {
                await FirebaseRemoteConfig.DefaultInstance.FetchAsync(TimeSpan.Zero);
                await FirebaseRemoteConfig.DefaultInstance.ActivateAsync();
                isInitialize = true;
                FGLogHelper.Log($"[Firebase Remote Config] Fetched Data");
                FGInitFunnel.Complete(FGInitFunnel.Step.RemoteConfig, FGInitFunnel.Success);
                FGEvent.RemoteConfig.OnRemoteConfigFetched?.Invoke();
                FGPublicEvent.RemoteConfig.OnRemoteConfigFetched?.Invoke();
            }
            catch (Exception e)
            {
                FGLogHelper.Error($"[Firebase Remote Config] Fetch failed: {e.Message}");
                FGInitFunnel.Complete(FGInitFunnel.Step.RemoteConfig, FGInitFunnel.Fail);
            }
#endif
        }

        public object GetRemoteConfig<T>(string key, T defaultValue)
        {
#if FIREBASE_REMOTECONFIG_ENABLE
            if (!isInitialize)
            {
                return null;
            }

            var settings = new JsonSerializerSettings
            {
                Converters = new List<JsonConverter> { new StringEnumConverter() }
            };
            Object config = JObject.Parse(FirebaseRemoteConfig.DefaultInstance
                .GetValue(key).StringValue).ToObject<Object>(JsonSerializer.Create(settings));

            return config;
#endif
            return null;
        }

        public int GetRemoteConfigInt(string key, int defaultValue)
        {
#if FIREBASE_REMOTECONFIG_ENABLE
            if (!isInitialize)
            {
                return defaultValue;
            }

            try
            {
                var value = Firebase.RemoteConfig.FirebaseRemoteConfig.DefaultInstance.GetValue(key);
                if (value.Source != Firebase.RemoteConfig.ValueSource.DefaultValue)
                {
                    FGLogHelper.Log($"remote int {key} = {value.LongValue}");
                    return (int)value.LongValue;
                }

                return defaultValue;
            }
            catch (Exception e)
            {
                return defaultValue;
            }
#endif
            return defaultValue;
        }

        public string GetRemoteConfigString(string key, string defaultValue)
        {
#if FIREBASE_REMOTECONFIG_ENABLE
            if (!isInitialize)
            {
                return defaultValue;
            }

            try
            {
                var value = Firebase.RemoteConfig.FirebaseRemoteConfig.DefaultInstance.GetValue(key);
                if (!string.IsNullOrEmpty(value.StringValue))
                {
                    return value.StringValue;
                }

                return defaultValue;
            }
            catch (Exception e)
            {
                return defaultValue;
            }
#endif
            return defaultValue;
        }

        public bool GetRemoteConfigBool(string key, bool defaultValue)
        {
#if FIREBASE_REMOTECONFIG_ENABLE
            if (!isInitialize)
            {
                return defaultValue;
            }

            try
            {
                var value = Firebase.RemoteConfig.FirebaseRemoteConfig.DefaultInstance.GetValue(key);
                if (value.Source != Firebase.RemoteConfig.ValueSource.DefaultValue)
                {
                    FGLogHelper.Log($"remote bool {key} = {value.BooleanValue}");
                    return value.BooleanValue;
                }

                return defaultValue;
            }
            catch (Exception e)
            {
                return defaultValue;
            }
#endif
            return defaultValue;
        }
    }
}