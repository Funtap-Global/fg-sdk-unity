using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using FunGlobalSDK.Config;
using UnityEngine;
using FunGlobalSDK.Public.Common;
using FunGlobalSDK.Utils;

namespace FunGlobalSDK.Public.Deeplink
{
    public static class FGDeeplinkManager
    {
        private static string deepLinkURL;
        private static bool _isDeepLink;
        private static string _action;
        private static int _value;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void InitializeDeepLink()
        {
            Application.deepLinkActivated -= OnDeepLinkActivated;
            Application.deepLinkActivated += OnDeepLinkActivated;

            FGEvent.Deeplink.OnDeferredDeepLinkReceived -= ProcessDeferredDeepLink;
            FGEvent.Deeplink.OnDeferredDeepLinkReceived += ProcessDeferredDeepLink;

            FGEvent.Deeplink.OnRequestDeepLink -= ProcessCallbackToGame;
            FGEvent.Deeplink.OnRequestDeepLink += ProcessCallbackToGame;

            FGLogHelper.Log($"[Deeplink] Checking Application.absoluteURL: '{Application.absoluteURL}'");

            if (!string.IsNullOrEmpty(Application.absoluteURL))
            {
                FGLogHelper.Log("[Deeplink] MANIFEST OK - App was opened directly via deep link.");
                FGLogHelper.Log($"[Deeplink] URL received on launch: {Application.absoluteURL}");
                OnDeepLinkActivated(Application.absoluteURL);
            }
            else
            {
                // ❌ No deep link on app launch
                // Two possible cases:
                //   1. App opened normally (not from a deep link) → expected
                //   2. Testing deep link but URL is empty → Manifest scheme not declared
                deepLinkURL = "[none]";
                FGLogHelper.Log("[Deeplink] No deep link on startup (Application.absoluteURL is empty).");
                FGLogHelper.Log("[Deeplink] Deferred deep link (via AppsFlyer) still works even without Manifest scheme.");
            }

        }


        /// <summary>
        /// callback for appsflyer
        /// </summary>
        private static void ProcessDeferredDeepLink(string action, int value)
        {
            FGLogHelper.Log("[Deeplink] Received deferred deep link from AppsFlyer: " + action + ", value: " + value);
            try
            {
                if (string.IsNullOrEmpty(action))
                {
                    FGLogHelper.Warning($"[Deeplink] Action is empty: {action}");
                    return;
                }

                _action = action;
                _value = value;
                _isDeepLink = true;

            }
            catch (Exception ex)
            {
                FGLogHelper.Error($"[Deeplink] - Error processing deferred deep link: {ex.Message}");
            }
        }

        private static void ProcessNormalDeepLink()
        {
            FGLogHelper.Log($"[Deeplink] Processing normal deep link. URL: {deepLinkURL}");
            try
            {
                Uri uri;
                if (!Uri.TryCreate(deepLinkURL, UriKind.Absolute, out uri))
                {
                    FGLogHelper.Warning($"[Deeplink] ❌ Invalid URL, cannot parse: {deepLinkURL}");
                    return;
                }

                string scheme = uri.Scheme;
                string queryString = !string.IsNullOrEmpty(uri.Query) ? uri.Query.Substring(1) : "";

                var rawAppKey = FGConfigController.MainConfig?.app.appKey;
                if (string.IsNullOrEmpty(rawAppKey))
                {
                    FGLogHelper.Warning($"[Deeplink] ❌ appKey is empty → cannot determine scheme. Please check config.");
                    return;
                }
                string appKey = $"gl{rawAppKey}";
                FGLogHelper.Log($"[Deeplink] Scheme received: '{scheme}' | Expected scheme (gl+appKey): '{appKey}'");

                if (scheme != appKey)
                {
                    FGLogHelper.Warning($"[Deeplink] ❌ Scheme mismatch: received '{scheme}', expected '{appKey}'. " +
                                        $"Check if AndroidManifest has android:scheme=\"{appKey}\" declared!");
                    return;
                }

                FGLogHelper.Log($"[Deeplink] ✅ Scheme matched '{scheme}' → continue parsing query params.");

                var queryParams = ParseQueryString(queryString);
                FGLogHelper.Log($"[Deeplink] Raw query string: '{queryString}'");

                string deepLinkValue = queryParams.GetValueOrDefault("deep_link_value", string.Empty);
                string sub1Str = queryParams.GetValueOrDefault("deep_link_sub1", "0");
                int sub1 = 0;
                if (!int.TryParse(sub1Str, out sub1))
                {
                    FGLogHelper.Warning($"[Deeplink] deep_link_sub1 is not a valid integer: '{sub1Str}' → using default value 0.");
                }

                FGLogHelper.Log($"[Deeplink] Parse result → deep_link_value: '{deepLinkValue}', deep_link_sub1: {sub1}");

                if (string.IsNullOrEmpty(deepLinkValue))
                {
                    FGLogHelper.Warning($"[Deeplink] deep_link_value is empty → skipping, no further processing.");
                    return;
                }

                _action = deepLinkValue;
                _value = sub1;
                _isDeepLink = true;
                FGLogHelper.Log($"[Deeplink] Deep link is valid. Action='{_action}', Value={_value}. Ready to return to game.");
            }
            catch (Exception ex)
            {
                FGLogHelper.Error($"[Deeplink] Error processing normal deep link: {ex.Message}");
            }
        }

        public static (string g_action, int g_value)? ProcessCallbackToGame()
        {
            if(_action == "" || _value == 0)
            {
                FGLogHelper.Warning($"[Deeplink] No valid deep link data to process. Action: {_action}, Value: {_value}");
                return null;
            }
            
            if (_isDeepLink)
            {
                var result = (_action, _value);
                _isDeepLink = false;
                FGLogHelper.Log($"[Deeplink] Game requested → {result._action}-{result._value}");
                return result;
            }
            else
            {
                FGLogHelper.Error($"[Deeplink] No deep link to process for game callback.");
                return null;
            }
        }

        private static Dictionary<string, string> ParseQueryString(string query)
        {
            var dict = new Dictionary<string, string>();
            if (string.IsNullOrEmpty(query)) return dict;

            foreach (var param in query.Split('&'))
            {
                var parts = param.Split('=');
                if (parts.Length == 2)
                {
                    string key = Uri.UnescapeDataString(parts[0]);
                    string value = Uri.UnescapeDataString(parts[1]);
                    dict[key] = value;
                }
            }

            return dict;
        }


        private static void OnDeepLinkActivated(string url)
        {
            deepLinkURL = url;
            // ✅ This callback means the Manifest scheme is correctly declared.
            // If NOT declared in Manifest → this method will NEVER be called when clicking a deep link.
            FGLogHelper.Log($"[Deeplink] OnDeepLinkActivated called → Manifest scheme is correctly declared.");
            FGLogHelper.Log($"[Deeplink] URL received: {url}");

            ProcessNormalDeepLink();
        }
    }
    internal static class DictionaryExtensions
    {
        public static string GetValueOrDefault(this Dictionary<string, string> dict, string key, string defaultValue)
        {
            return dict.TryGetValue(key, out string value) ? value : defaultValue;
        }
    }
}