using FunGlobalSDK.Config;
using FunGlobalSDK.Public.Common;
using FunGlobalSDK.Public.Consent;
using FunGlobalSDK.Utils;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using FunGlobalSDK.Public.Core;
using UnityEngine;

namespace FunGlobalSDK.Public
{
    public class FGSDK : MonoBehaviour
    {
        
        private static FGSDK _instance;
        public static FGSDK Instance => _instance;

        private static bool isInit = false;
        public static bool IsInit => isInit;
        
        private System.Diagnostics.Stopwatch _stopwatch;
        
        public static OpenAppAction openAppAction = OpenAppAction.NONE;

        #region First Ad eCPM
        private const string PrefFirstInterEcpm  = "fg_first_inter_ecpm";
        private const string PrefFirstRewardEcpm = "fg_first_reward_ecpm";

        public void RecordFirstInterEcpm(double revenue)
        {
            if (PlayerPrefs.HasKey(PrefFirstInterEcpm)) return;
            PlayerPrefs.SetString(PrefFirstInterEcpm, revenue.ToString(CultureInfo.InvariantCulture));
            PlayerPrefs.Save();
            FGLogHelper.Log($"[FGSDK] first inter eCPM recorded: {revenue}");
        }

        public void RecordFirstRewardEcpm(double revenue)
        {
            if (PlayerPrefs.HasKey(PrefFirstRewardEcpm)) return;
            PlayerPrefs.SetString(PrefFirstRewardEcpm, revenue.ToString(CultureInfo.InvariantCulture));
            PlayerPrefs.Save();
            FGLogHelper.Log($"[FGSDK] first reward eCPM recorded: {revenue}");
        }

        public double GetFirstInterEcpm()
        {
            var s = PlayerPrefs.GetString(PrefFirstInterEcpm, "");
            return double.TryParse(s, NumberStyles.Any, CultureInfo.InvariantCulture, out var v) ? v : -1;
        }

        public double GetFirstRewardEcpm()
        {
            var s = PlayerPrefs.GetString(PrefFirstRewardEcpm, "");
            return double.TryParse(s, NumberStyles.Any, CultureInfo.InvariantCulture, out var v) ? v : -1;
        }
        #endregion

        #region Tracking

        public void LogEvent(string eventName, Dictionary<string, object> parameters)
        {
            FGEvent.Tracking.LogEventWithParams?.Invoke(eventName, parameters);
        }

        public void LogEvent(string eventName, Dictionary<string, object> parameters, FGEvent.ProviderType provider)
        {
            FGEvent.Tracking.LogEventWithProvider?.Invoke(eventName, parameters, provider);
        }

        public void LogEvent(string eventName, Dictionary<string, object> parameters,
            List<FGEvent.ProviderType> providers)
        {
            FGEvent.Tracking.LogEventWithProviders?.Invoke(eventName, parameters, providers);
        }

        public void LogEvent(string eventName)
        {
            FGEvent.Tracking.LogEvent?.Invoke(eventName);
        }

        public void LogEvent(string eventName, FGEvent.ProviderType provider)
        {
            FGEvent.Tracking.LogEventProvider?.Invoke(eventName, provider);
        }

        public void LogEvent(string eventName, List<FGEvent.ProviderType> providers)
        {
            FGEvent.Tracking.LogEventProviders?.Invoke(eventName, providers);
        }

        public void SetUserProperties(Dictionary<string, object> userpropertiesParam)
        {
            FGEvent.Tracking.SetUserProperties?.Invoke(userpropertiesParam);
        }

        public void LogLevelStart(int level, int playCount, int loseCount, string playMode,
            Dictionary<string, object> additionalParams = null)
        {
            string eventName = "level_start";
            var eventParams = new Dictionary<string, object>
            {
                { "level", level },
                { "play_count", playCount },
                { "lose_count", loseCount },
                { "play_mode", playMode }
            };
            if (additionalParams != null && additionalParams.Count > 0)
            {
                foreach (var param in additionalParams)
                {
                    eventParams[param.Key] = param.Value;
                }
            }

            LogEvent(eventName, eventParams);
        }

        public void LogLevelEnd(int level, int playCount, int loseCount, string playMode,
            long playDuration, bool success, string reason, Dictionary<string, object> additionalParams = null)
        {
            string eventName = "level_end";
            var eventParams = new Dictionary<string, object>
            {
                { "level", level },
                { "play_mode", playMode },
                { "play_count", playCount },
                { "lose_count", loseCount },
                { "play_duration", playDuration },
                { "success", success ? "true" : "false" },
                { "reason", reason }
            };
            if (additionalParams != null && additionalParams.Count > 0)
            {
                foreach (var param in additionalParams)
                {
                    eventParams[param.Key] = param.Value;
                }
            }

            LogEvent(eventName, eventParams);
        }

        public void LogEarnResource(string playMode, int level, string itemType, string name, int amount,
            string earnPlacement, string item, string booster, int balance,
            Dictionary<string, object> additionalParams = null)
        {
            string eventName = "resource_source";
            var eventParams = new Dictionary<string, object>
            {
                { "play_mode", playMode },
                { "level", level },
                { "item_type", itemType },
                { "name", name },
                { "amount", amount },
                { "earn_placement", earnPlacement },
                { "item", item },
                { "booster", booster },
                { "balance", balance }
            };
            if (additionalParams != null && additionalParams.Count > 0)
            {
                foreach (var param in additionalParams)
                {
                    eventParams[param.Key] = param.Value;
                }
            }

            LogEvent(eventName, eventParams);
        }

        public void LogSpendResource(string playMode, int level, string itemType, string name, int amount,
            string spendPlacement, string spendReason, string item, string booster, int balance,
            Dictionary<string, object> additionalParams = null)
        {
            string eventName = "resource_sink";
            var eventParams = new Dictionary<string, object>
            {
                { "play_mode", playMode },
                { "level", level },
                { "item_type", itemType },
                { "name", name },
                { "amount", amount },
                { "spend_placement", spendPlacement },
                { "spend_reason", spendReason },
                { "item", item },
                { "booster", booster },
                { "balance", balance }
            };

            if (additionalParams != null && additionalParams.Count > 0)
            {
                foreach (var param in additionalParams)
                {
                    eventParams[param.Key] = param.Value;
                }
            }

            LogEvent(eventName, eventParams);
        }

        public void LogTutorial(string actionName, string actionValue,
            Dictionary<string, object> additionalParams = null)
        {
            string eventName = "tut_action";
            var eventParams = new Dictionary<string, object>
            {
                { "name", actionName },
                { "value", actionValue }
            };

            if (additionalParams != null && additionalParams.Count > 0)
            {
                foreach (var param in additionalParams)
                {
                    eventParams[param.Key] = param.Value;
                }
            }

            LogEvent(eventName, eventParams);
        }

        /// <summary>
        /// Người chơi mở shop / store trong game — bắn <c>game_shop_enter</c> sang AppLovin.
        ///
        /// <para>Đây là event DUY NHẤT trong bộ AppLovin mà SDK không tự suy ra được: không event
        /// FGSDK nào mang nghĩa "user mở shop". Không gọi thì AppLovin không có tín hiệu này.</para>
        ///
        /// <para>Chỉ đi AppLovin, không sinh thêm event Firebase — tránh đẻ event lạ vào báo cáo
        /// mà bên data không biết.</para>
        /// </summary>
        public void LogShopEnter()
        {
            FGEvent.Tracking.LogShopEnter?.Invoke();
        }

        public void LogLoadingStart(string placement, Dictionary<string, object> additionalParams = null)
        {
            string eventName = "loading_start";
            var eventParams = new Dictionary<string, object>
            {
                { "placement", placement }
            };

            if (additionalParams != null && additionalParams.Count > 0)
            {
                foreach (var param in additionalParams)
                {
                    eventParams[param.Key] = param.Value;
                }
            }

            LogEvent(eventName, eventParams);
        }

        public void LogLoadingEnd(string placement, bool isLoad, double loadTime,
            Dictionary<string, object> additionalParams = null)
        {
            string eventName = "loading_finish";
            var eventParams = new Dictionary<string, object>
            {
                { "placement", placement },
                { "is_load", isLoad ? 1 : 0 },
                { "value", loadTime }
            };

            if (additionalParams != null && additionalParams.Count > 0)
            {
                foreach (var param in additionalParams)
                {
                    eventParams[param.Key] = param.Value;
                }
            }

            LogEvent(eventName, eventParams);
        }

        public void LogIAPShow(string playMode, double level, string location, string type, string productId,
            Dictionary<string, object> additionalParams = null)
        {
            string eventName = "iap_show";
            var eventParams = new Dictionary<string, object>
            {
                { "play_mode", playMode },
                { "level", level },
                { "location", location },
                { "type", type },
                { "product_id", productId }
            };

            if (additionalParams != null && additionalParams.Count > 0)
            {
                foreach (var param in additionalParams)
                {
                    eventParams[param.Key] = param.Value;
                }
            }

            LogEvent(eventName, eventParams);
        }

        public void LogIAPClick(string playMode, double level, string location, string type, string productId,
            Dictionary<string, object> additionalParams = null)
        {
            string eventName = "iap_click";
            var eventParams = new Dictionary<string, object>
            {
                { "play_mode", playMode },
                { "level", level },
                { "location", location },
                { "type", type },
                { "product_id", productId }
            };

            if (additionalParams != null && additionalParams.Count > 0)
            {
                foreach (var param in additionalParams)
                {
                    eventParams[param.Key] = param.Value;
                }
            }

            LogEvent(eventName, eventParams);
        }

        #endregion

        #region Ads
        public void LoadInterstitial(string group = "")
        {
            FGEvent.Ads.LoadInterstitial?.Invoke(group);
        }

        public void LoadAppOpen(string group = "")
        {
            FGEvent.Ads.LoadAppOpen?.Invoke(group);
        }

        public void LoadBanner()
        {
            FGEvent.Ads.LoadBanner?.Invoke();
        }

        public bool IsInterstitialReady(string group = "")
        {
            return FGEvent.Ads.IsInterstitialReady?.Invoke(group) ?? false;
        }

        public bool IsAppOpenReady(string group = "")
        {
            return FGEvent.Ads.IsAppOpenReady?.Invoke(group) ?? false;
        }

        public void ShowInterstitial(string placement, string playMode, double currentLevel, string group = "",
            Dictionary<string, object> parameters = null,
            Action OnInterstitialComplete = null)
        {
            FGEvent.Ads.ShowInterstitial?.Invoke(placement, playMode, currentLevel, group, parameters,
                OnInterstitialComplete);
        }

        public void ShowRewarded(string placement, string playMode, double currentLevel, Action onRewarded,
            Dictionary<string, object> parameters = null, Action<string> onFailed = null)
        {
            FGEvent.Ads.ShowRewarded?.Invoke(placement, playMode, currentLevel, onRewarded, parameters, onFailed);
        }

        public bool IsRewardedReady()
        {
            return FGEvent.Ads.IsRewardedReady?.Invoke() ?? false;
        }

        public void LoadRewarded()
        {
            FGEvent.Ads.LoadRewarded?.Invoke();
        }

        public void ShowBanner(string placement, string playMode, double currentLevel,
            Dictionary<string, object> parameters = null)
        {
            FGEvent.Ads.ShowBanner?.Invoke(placement, playMode, currentLevel, parameters);
        }

        public void HideBanner()
        {
            FGEvent.Ads.HideBanner?.Invoke();
        }

   
        public void ShowAppOpen(string placement, string playMode, double currentLevel, string group = "",
            Dictionary<string, object> parameters = null)
        {
            FGEvent.Ads.ShowAppOpen?.Invoke(placement, playMode, currentLevel, group, parameters);
        }

        #endregion

        #region MREC

        public void LoadMRec()
        {
            FGEvent.Ads.LoadMRec?.Invoke();
        }

        public void ShowMRec(string placement, string playMode, double currentLevel,
            Dictionary<string, object> parameters = null)
        {
            FGEvent.Ads.ShowMRec?.Invoke(placement, playMode, currentLevel, parameters);
        }

        public void ShowMRec(string placement, string playMode, double currentLevel,
            int adPosition, Dictionary<string, object> parameters = null)
        {
            FGEvent.Ads.ShowMRecPreset?.Invoke(placement, playMode, currentLevel, adPosition, parameters);
        }

        /// <summary>
        /// Hiển thị MREC bám theo vị trí của một GameObject.
        /// <para>camera != null → object world (dùng Camera.WorldToScreenPoint).</para>
        /// <para>camera == null → object UI (dùng RectTransformUtility.WorldToScreenPoint).</para>
        /// </summary>
        public void ShowMRec(string placement, string playMode, double currentLevel,
            GameObject target, Camera camera = null, Dictionary<string, object> parameters = null)
        {
            FGEvent.Ads.ShowMRecAt?.Invoke(placement, playMode, currentLevel, ScreenPosOf(target, camera), parameters);
        }

        public void UpdateMRecPosition(GameObject target, Camera camera = null)
        {
            FGEvent.Ads.UpdateMRecPosition?.Invoke(ScreenPosOf(target, camera));
        }

        public void UpdateMRecPosition(int adPosition)
        {
            FGEvent.Ads.UpdateMRecPositionPreset?.Invoke(adPosition);
        }

        public void HideMRec()
        {
            FGEvent.Ads.HideMRec?.Invoke();
        }

        public void DestroyMRec()
        {
            FGEvent.Ads.DestroyMRec?.Invoke();
        }

        public bool IsMRecReady()
        {
            return FGEvent.Ads.IsMRecReady?.Invoke() ?? false;
        }

        public Vector2 GetMRecSize()
        {
            return FGUtils.GetMRecSize();
        }

        private static Vector2 ScreenPosOf(GameObject target, Camera camera)
        {
            if (target == null) return Vector2.zero;
            return camera != null
                ? (Vector2)camera.WorldToScreenPoint(target.transform.position)
                : RectTransformUtility.WorldToScreenPoint(null, target.transform.position);
        }

        #endregion

        #region Native advance (Android only)

     
        public bool IsNativeAdsAvailable()
        {
            return FGEvent.Ads.IsNativeAdsAvailable?.Invoke() ?? false;
        }

       
        public void LoadNativeAd(string group)
        {
            FGEvent.Ads.LoadNativeAd?.Invoke(group);
        }

        public bool IsNativeAdReady(string group)
        {
            return FGEvent.Ads.IsNativeAdReady?.Invoke(group) ?? false;
        }

        public void ShowNativeInter(string group, string playMode = "", double level = 0,
            string placement = "", Action onClosed = null)
        {
            if (FGEvent.Ads.ShowNativeInter == null)
            {
                onClosed?.Invoke();
                return;
            }

            FGEvent.Ads.ShowNativeInter.Invoke(group, playMode, level, placement, onClosed);
        }

      
        public void ShowNativeInline(string group, string playMode = "", double level = 0,
            string placement = "")
        {
            FGEvent.Ads.ShowNativeInline?.Invoke(group, playMode, level, placement);
        }

        public void HideNativeAd(string group)
        {
            FGEvent.Ads.HideNativeAd?.Invoke(group);
        }

        public void SetNativeExpanded(string group, bool expanded)
        {
            FGEvent.Ads.SetNativeExpanded?.Invoke(group, expanded);
        }

       
        public bool IsNativeExpanded(string group)
        {
            return FGEvent.Ads.IsNativeExpanded?.Invoke(group) ?? false;
        }

        #endregion

        #region Remote config

        public int GetRemoteConfigInt(string key, int defaultValue = 0)
        {
            return FGEvent.RemoteConfig.Get(key, defaultValue);
        }

        public bool GetRemoteConfigBool(string key, bool defaultValue = false)
        {
            return FGEvent.RemoteConfig.Get(key, defaultValue);
        }
        
        public string GetRemoteConfigString(string key, string defaultValue = "")
        {
            return FGEvent.RemoteConfig.Get(key, defaultValue);
        }
        public T GetRemoteConfigValue<T>(string key, T defaultValue = default)
        {
            var config = FGEvent.RemoteConfig.Get<T>(key, defaultValue);

            if (config == null || config.Equals(default(T)))
                return defaultValue;

            return config;
        }
        
        /// <summary>Người chơi đến từ campaign UA (AppsFlyer <c>af_status = Non-organic</c>).</summary>
        public bool IsFromUACampaign()
        {
            return FGAttribution.Source == FGUserSource.Campaign;
        }

        /// <summary><c>Unknown</c> = AppsFlyer chưa trả kết quả, chưa kết luận được.</summary>
        public FGUserSource GetUserSource()
        {
            return FGAttribution.Source;
        }

        public string GetMediaSource()
        {
            return FGAttribution.MediaSource;
        }

        public string GetCampaignName()
        {
            return FGAttribution.Campaign;
        }

        public bool IsRemoteConfigReady()
        {
            return FGEvent.RemoteConfig.IsRemoteConfigReady?.Invoke() ?? false;
        }
        #endregion

        #region IAP

        public void ActivateRemoveAds()
        {
            FGEvent.Ads.RemoveAds?.Invoke();
        }

        public void RestorePurchases(Action<bool> callback = null)
        {
            FGEvent.IAP.RestorePurchase?.Invoke(callback);
        }

        public void BuyProduct(string productId, string location, string playMode, int level, Action<bool, string> result)
        {
            FGEvent.IAP.BuyProduct?.Invoke(productId, location, playMode, level, result);
        }

        public bool ProductIsPurchased(string productId)
        {
            return FGEvent.IAP.IsPurchased?.Invoke(productId) ?? false;
        }

        public int GetProductPurchaseCount(string productId)
        {
            return FGEvent.IAP.GetPurchaseCount?.Invoke(productId) ?? 0;
        }

        public string GetProductTitle(string productId)
        {
            return FGEvent.IAP.GetProductTitle?.Invoke(productId) ?? "";
        }

        public string GetProductPrice(string productId)
        {
            return FGEvent.IAP.GetProductPrice?.Invoke(productId) ?? "";
        }

        #endregion

        public (string action, int value)? GetDeeplinkResult()
        {
            return FGEvent.Deeplink.OnRequestDeepLink?.Invoke();
        }


        #region Private methods

        private void Awake()
        {
            if (_instance != null && _instance != this)
            {
                Destroy(gameObject);
                return;
            }

            _instance = this;
            DontDestroyOnLoad(gameObject);

            // Truoc consent va truoc moi SDK: ca ba noi deu can user_id o thoi diem init cua chung.
            FGIdentity.Initialize();
            FGInitFunnel.Begin();

            FGEvent.InitEvent.OnSDKReady += OnSDKReady;
            FGEvent.Ads.ResetAOAction += ResetAOAction;
            if (FGInitStateMachine.IsReady)
            {
                FGEvent.InitEvent.OnSDKReady -= OnSDKReady;
                OnSDKReady();
            }
        }

        private void OnDestroy()
        {
            FGEvent.Ads.ResetAOAction -= ResetAOAction;
        }

        private void Start()
        {
           InitSDK();
        }

        private void InitSDK()
        {
            var config = FGConfigController.MainConfig;
            if (config == null) return;
            FGLogHelper.Log("[SDK] Start");
            if (_stopwatch == null)
                _stopwatch = new System.Diagnostics.Stopwatch();

            _stopwatch.Reset();
            _stopwatch.Start();

            Init();
        }

        private System.Collections.IEnumerator SDKReadyTimeoutCoroutine(float timeout)
        {
            yield return new WaitForSecondsRealtime(timeout);

            if (isInit) yield break;

            FGLogHelper.Warning(
                $"[SDK] OnSDKReady not called after {timeout}s — forcing ready. " +
                $"State: Analystic={(FGInitStateMachine.IsAnalysticReady ? "✅" : "❌")} | Ads={(FGInitStateMachine.IsMaxReady ? "✅" : "❌")}");

            FGEvent.InitEvent.OnSDKReady -= OnSDKReady;
            FGInitStateMachine.SetReady(FGEvent.FGInitState.Analystic | FGEvent.FGInitState.Ads);
            OnSDKReady();
        }

        private void Init()
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            FGLogHelper.Log("[SDK] Init — platform: Android");
#elif UNITY_IOS && !UNITY_EDITOR
            FGLogHelper.Log("[SDK] Init — platform: iOS");
#else
            FGLogHelper.Log("[SDK] Init — platform: Editor");
#endif
            FGConsentManager.Instance.RequestConsent((isConsent, isATTAuthorized) =>
            {
                FGLogHelper.Log(
                    $"[SDK] Consent result — isConsent: {isConsent}, isATTAuthorized: {isATTAuthorized}");

                FGMainThreadDispatcher.EnqueueCallback(() =>
                {
                    StartCoroutine(SDKReadyTimeoutCoroutine(20f));

                    try
                    {
                        FGEvent.InitEvent.ConsentInitComplete?.Invoke(isConsent);
                    }
                    catch (Exception e)
                    {
                        FGLogHelper.Error($"[SDK] Ads initialization failed: {e.Message}");
                    }

                    try
                    {
                        FGEvent.Tracking.OnInitTracking?.Invoke(isConsent, isATTAuthorized);
                    }
                    catch (Exception e)
                    {
                        FGEvent.Consent.OnConsentFailed?.Invoke();
                        FGLogHelper.Error($"[SDK] Tracking initialization failed: {e.Message}");
                    }
                });
            });
        }

        private void OnSDKReady()
        {
            float elapsedTime = 0f;
            if (_stopwatch != null)
            {
                _stopwatch.Stop();
                elapsedTime = _stopwatch.ElapsedMilliseconds / 1000f;
            }

            string reason = "none";
            var success = FGInitStateMachine.IsReady;
            if (!success)
            {
                bool analysticOk = FGInitStateMachine.IsAnalysticReady;
                bool maxOk       = FGInitStateMachine.IsMaxReady;

                if (!analysticOk && !maxOk) reason = "mediation_fail,analytic_fail";
                else if (!maxOk)            reason = "mediation_fail";
                else if (!analysticOk)      reason = "analytic_fail";
            }

            FGLogHelper.Log($"[SDK] OnSDKReady | success={success} | reason={reason} | time={elapsedTime:F2}s");

            Dictionary<string, object> initParams = new Dictionary<string, object>
            {
                { "success", success ? "true" : "false" },
                { "int_time", elapsedTime },
                { "reason", reason },
                { "sdk_version", FGConstValue.SdkVersion }
            };

            FGMainThreadDispatcher.EnqueueCallback(() =>
            {
                LogEvent(FGConstValue.InitSDK, initParams);
            });

            FGInitFunnel.Complete(FGInitFunnel.Step.Done);
            isInit = true;
        }

        private void ResetAOAction()
        {
            StartCoroutine(ResetAOActionIE());
        }
        private IEnumerator ResetAOActionIE()
        {
            FGLogHelper.Log($"reset appopen ads {openAppAction.ToString()}");
            if(openAppAction == OpenAppAction.NONE) yield break;
            yield return new WaitForSeconds(4);
            openAppAction = OpenAppAction.NONE;
            FGLogHelper.Log($"reset appopen ads {openAppAction.ToString()}");
        }
        #endregion
        
        public enum OpenAppAction
        {
            NONE, ATT, Ads, Review, AO
        }

    }
}