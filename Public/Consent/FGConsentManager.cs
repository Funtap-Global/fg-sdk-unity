using FunGlobalSDK.Utils;
using FunGlobalSDK.Public.Common;
using FunGlobalSDK.Public.Core;
#if GOOGLE_MOBILE_ADS_ENABLE
using GoogleMobileAds.Ump.Api;
using GoogleMobileAds.Common;
#endif
using System;
using System.Collections;
using System.Collections.Generic;
using System.Threading.Tasks;
using UnityEngine;

#if UNITY_IOS
using Unity.Advertisement.IosSupport;
#endif
namespace FunGlobalSDK.Public.Consent
{
    public class FGConsentManager
    {
        public static FGConsentManager Instance => FGSingleton<FGConsentManager>.sharedInstance;

        /// <summary>
        /// Callback UMP không về (form không load được, domain bị chặn) thì cả chuỗi init đứng im.
        /// Hết giờ → fail-open: coi như có consent, chạy tiếp. Ads sẽ ở chế độ non-personalized,
        /// còn hơn là không có ads.
        /// </summary>
        private const float NetworkTimeoutSeconds = 5f;

        private const string ResultNotRequired = "not_required";
        private const string ResultObtained = "obtained";
        private const string ResultFormDone = "form_done";

        /// <summary>0 = chưa trả kết quả, 1 = đã trả. Chặn callback UMP về muộn gọi lần hai.</summary>
        private int _resultDelivered;

        // ─────────────────────────────────────────────────────────────────────
        //  Main entry point — platform-split consent flow
        //
        //  Android : UMP Consent → Ads init
        //  iOS     : UMP Consent → ATT → Ads init   (Google mandate)
        //  Editor  : Android flow (UMP only)
        //
        //  Callback: (bool isConsent, bool isATTAuthorized)
        //    isConsent       — UMP result: user allows ads (CanRequestAds)
        //    isATTAuthorized — ATT result: user authorized tracking (always true on Android)
        // ─────────────────────────────────────────────────────────────────────

        /// <summary>
        /// Runs the full consent + tracking permission flow for the current platform.
        /// <para><b>Android/Editor:</b> UMP only → <c>isATTAuthorized</c> is always <c>true</c>.</para>
        /// <para><b>iOS:</b> UMP → ATT → <c>isATTAuthorized</c> reflects the ATT dialog result.</para>
        /// </summary>
        /// <param name="onResult">Callback: (isConsent, isATTAuthorized)</param>
        public async void RequestConsent(Action<bool, bool> onResult)
        {
            _resultDelivered = 0;

            // Gọi đúng một lần dù đường nào về trước — UMP, exception, hay timeout.
            void Deliver(bool isConsent, bool isATT, string source)
            {
                if (System.Threading.Interlocked.Exchange(ref _resultDelivered, 1) != 0)
                {
                    FGLogHelper.Log($"[Consent] Kết quả từ '{source}' về muộn — đã trả rồi, bỏ qua.");
                    return;
                }

                FGLogHelper.Log($"[Consent] Deliver ({source}) — isConsent: {isConsent}, ATT: {isATT}");
                onResult?.Invoke(isConsent, isATT);
            }

            try
            {
#if UNITY_IOS && !UNITY_EDITOR
                FGLogHelper.Log("[Consent] iOS — starting UMP → ATT flow.");
                var (isConsent, isATTAuthorized) = await RequestConsentIOS();
#else
                FGLogHelper.Log("[Consent] Android — starting UMP flow.");
                var (isConsent, isATTAuthorized) = await RequestConsentAndroid();
#endif
                Deliver(isConsent, isATTAuthorized, "ump");
            }
            catch (Exception e)
            {
                Time.timeScale = 1;
                FGLogHelper.Error($"[Consent] Unexpected error: {e.Message}");
                FGInitFunnel.Complete(FGInitFunnel.Step.Consent, FGInitFunnel.Error);
                CompleteAttWithoutPrompt();
                Deliver(true, false, "exception");
            }
        }

        // ─────────────────────────────────────────────────────────────────────
        //  Platform-specific flows
        // ─────────────────────────────────────────────────────────────────────

        private Task<bool> RequestUMPConsentAsync()
        {
            var tcs = new TaskCompletionSource<bool>();
            RequestUMPConsent(canRequestAds => tcs.TrySetResult(canRequestAds));
            return tcs.Task;
        }

#if !UNITY_IOS || UNITY_EDITOR
        private async Task<(bool isConsent, bool isATTAuthorized)> RequestConsentAndroid()
        {
            bool canRequestAds = await RequestUMPConsentAsync();
            FGLogHelper.Log($"[Consent] Android done — canRequestAds: {canRequestAds}");
            CompleteAttWithoutPrompt();
            return (canRequestAds, true);
        }
#endif

#if UNITY_IOS && !UNITY_EDITOR
        private async Task<(bool isConsent, bool isATTAuthorized)> RequestConsentIOS()
        {

            // Step 1: UMP Consent (GDPR / privacy form)
            bool canRequestAds = await RequestUMPConsentAsync();

            // Step 2: ATT — only show if user consented in UMP.
            // If UMP was denied, IDFA is useless and showing another dialog is bad UX.
            if (!canRequestAds)
            {
                FGLogHelper.Log("[Consent] iOS — UMP denied, skipping ATT dialog.");
                CompleteAttWithoutPrompt();
                return (false, false);
            }

            bool prompt = ATTrackingStatusBinding.GetAuthorizationTrackingStatus() ==
                          ATTrackingStatusBinding.AuthorizationTrackingStatus.NOT_DETERMINED;
            if (prompt) FGInitFunnel.Started(FGInitFunnel.Step.Att);

            var status = await FGATTManager.RequestTrackingAsync();
            CompleteAtt(status, prompt);
            FGLogHelper.Log($"[Consent] iOS — ATT: {status}");
            return (true, status == ATTrackingStatusBinding.AuthorizationTrackingStatus.AUTHORIZED);
        }

        private static void CompleteAtt(ATTrackingStatusBinding.AuthorizationTrackingStatus status, bool prompt)
        {
            FGInitFunnel.Complete(FGInitFunnel.Step.Att, null, new Dictionary<string, object>
            {
                { "att_status", AttStatusName(status) },
                { "prompt_shown", prompt ? 1L : 0L }
            });
        }

        private static string AttStatusName(ATTrackingStatusBinding.AuthorizationTrackingStatus status)
        {
            switch (status)
            {
                case ATTrackingStatusBinding.AuthorizationTrackingStatus.AUTHORIZED: return "authorized";
                case ATTrackingStatusBinding.AuthorizationTrackingStatus.DENIED: return "denied";
                case ATTrackingStatusBinding.AuthorizationTrackingStatus.RESTRICTED: return "restricted";
                default: return "not_determined";
            }
        }
#endif

        private static void CompleteAttWithoutPrompt()
        {
#if UNITY_IOS && !UNITY_EDITOR
            CompleteAtt(ATTrackingStatusBinding.GetAuthorizationTrackingStatus(), false);
#else
            FGInitFunnel.Complete(FGInitFunnel.Step.Att, null, new Dictionary<string, object>
            {
                { "att_status", "na" },
                { "prompt_shown", 0L }
            });
#endif
        }

        private async Task WaitUntilAsync(Func<bool> predicate, int checkDelayMs = 100)
        {
            while (!predicate())
            {
                await Task.Delay(checkDelayMs);
            }
        }
        // ─────────────────────────────────────────────────────────────────────
        //  UMP Consent (internal — Google Mobile Ads User Messaging Platform)
        // ─────────────────────────────────────────────────────────────────────

        private void RequestUMPConsent(Action<bool> onResult)
        {
#if GOOGLE_MOBILE_ADS_ENABLE
            FGInitFunnel.Started(FGInitFunnel.Step.Consent);
            Time.timeScale = 0;
            FGLogHelper.Log("[Consent] Requesting UMP consent...");

            var session = new UmpSession(onResult);

            try
            {
                DebugGeography debugGeography = DebugGeography.Disabled;
#if USE_TEST_DEVICE
                // debugGeography = DebugGeography.EEA;
#endif
                ConsentRequestParameters request = new ConsentRequestParameters
                {
                    TagForUnderAgeOfConsent = false,
                    ConsentDebugSettings = new ConsentDebugSettings
                    {
                        TestDeviceHashedIds = new System.Collections.Generic.List<string>
                        {
                            FGUtils.GetDeviceId()
                        },
                        DebugGeography = debugGeography
                    }
                };

                session.Watch();
                ConsentInformation.Update(request,
                    (FormError error) => FGMainThreadDispatcher.EnqueueCallback(
                        () => OnUmpUpdated(error, session)));
            }
            catch (Exception ex)
            {
                FGLogHelper.Error($"[Consent] Exception requesting UMP update: {ex.Message}");
                session.Finish(true, FGInitFunnel.Error);
            }
#else
        FGLogHelper.Log("[Consent] Google Mobile Ads SDK not imported. Skipping UMP consent check.");
        FGInitFunnel.Complete(FGInitFunnel.Step.Consent, FGInitFunnel.Skip);
        onResult?.Invoke(true);
#endif
        }

#if GOOGLE_MOBILE_ADS_ENABLE
        private sealed class UmpSession
        {
            private readonly Action<bool> _onResult;
            private bool _finished;
            private int _phase;

            public UmpSession(Action<bool> onResult)
            {
                _onResult = onResult;
            }

            public bool Finished => _finished;

            public void Watch()
            {
                var phase = ++_phase;
                FGMainThreadDispatcher.EnqueueCoroutine(WatchPhase(phase));
            }

            public void StopWatching()
            {
                _phase++;
            }

            private IEnumerator WatchPhase(int phase)
            {
                yield return new WaitForSecondsRealtime(NetworkTimeoutSeconds);
                if (_finished || phase != _phase) yield break;

                FGLogHelper.Warning(
                    $"[Consent] Không có phản hồi sau {NetworkTimeoutSeconds}s — fail-open, chạy tiếp non-personalized.");
                Finish(true, FGInitFunnel.Timeout);
            }

            public void Finish(bool canRequestAds, string result)
            {
                if (_finished) return;
                _finished = true;
                _phase++;

                Time.timeScale = 1;
                FGInitFunnel.Complete(FGInitFunnel.Step.Consent, result);
                _onResult?.Invoke(canRequestAds);
            }
        }

        private void OnUmpUpdated(FormError error, UmpSession session)
        {
            if (session.Finished) return;

            try
            {
                if (error != null)
                {
                    FGLogHelper.Error($"[Consent] UMP update error: {error.Message}");
                    session.Finish(true, FGInitFunnel.Error);
                    return;
                }

                var status = ConsentInformation.ConsentStatus;
                bool isConsentFormAvailable = ConsentInformation.IsConsentFormAvailable();

                FGLogHelper.Log($"[Consent] UMP — FormAvailable: {isConsentFormAvailable}, CanRequestAds: {ConsentInformation.CanRequestAds()}, Status: {status}");

                if (status == ConsentStatus.NotRequired)
                {
                    session.Finish(true, ResultNotRequired);
                    return;
                }

                if (status == ConsentStatus.Obtained)
                {
                    session.Finish(true, ResultObtained);
                    return;
                }

                if (status != ConsentStatus.Required || !isConsentFormAvailable)
                {
                    session.Finish(true, FGInitFunnel.Error);
                    return;
                }

                session.Watch();
                ConsentForm.Load((form, loadError) =>
                    FGMainThreadDispatcher.EnqueueCallback(() => OnConsentFormLoaded(form, loadError, session)));
            }
            catch (Exception ex)
            {
                FGLogHelper.Error($"[Consent] Exception in UMP update callback: {ex.Message}");
                session.Finish(true, FGInitFunnel.Error);
            }
        }

        private void OnConsentFormLoaded(ConsentForm form, FormError loadError, UmpSession session)
        {
            if (session.Finished) return;

            if (loadError != null || form == null)
            {
                FGLogHelper.Error($"[Consent] Error loading consent form: {loadError?.Message}");
                session.Finish(true, FGInitFunnel.Error);
                return;
            }

            session.StopWatching();

            try
            {
                form.Show((FormError showError) => FGMainThreadDispatcher.EnqueueCallback(() =>
                {
                    if (showError != null)
                    {
                        FGLogHelper.Error($"[Consent] Error showing consent form: {showError.Message}");
                        session.Finish(true, FGInitFunnel.Error);
                        return;
                    }

                    session.Finish(ConsentInformation.CanRequestAds(), ResultFormDone);
                }));
            }
            catch (Exception ex)
            {
                FGLogHelper.Error($"[Consent] Exception in consent form callback: {ex.Message}");
                session.Finish(true, FGInitFunnel.Error);
            }
        }
#endif

#if GOOGLE_MOBILE_ADS_ENABLE
        void UpdateErrorPopup(string message)
        {
            MobileAdsEventExecutor.ExecuteInUpdate(() =>
            {
                if (string.IsNullOrEmpty(message))
                {
                    return;
                }

                FGLogHelper.Error($"[Admob UMP] Error with message: {message}");
            });
        }

#endif
        // Show privacy options form
        public void ShowPrivacyOptionsForm(Action<bool> onFormShown)
        {
#if GOOGLE_MOBILE_ADS_ENABLE
            if (ConsentInformation.PrivacyOptionsRequirementStatus == PrivacyOptionsRequirementStatus.Required)
            {
                ConsentForm.ShowPrivacyOptionsForm((FormError error) =>
                {
                    if (error != null)
                    {
                        FGLogHelper.Error(
                            $"Error showing privacy options form: {error.Message}");
                        onFormShown?.Invoke(false);
                        return;
                    }

                    onFormShown?.Invoke(true);
                });
            }
            else
            {
                FGLogHelper.Log("Privacy options form not required.");
                onFormShown?.Invoke(false);
            }
#else
        // FGLogHelper.SimulatorLog("FGLogHelperGoogle Mobile Ads SDK not imported. Privacy options form not available.");
        onFormShown?.Invoke(true);
#endif
        }

        // Reset consent state (for testing)
        public void ResetConsentState()
        {
#if GOOGLE_MOBILE_ADS_ENABLE
            ConsentInformation.Reset();
#endif
            FGLogHelper.Log("Consent state reset (for testing only).");
        }

        // Check if consent form is available
        public bool IsConsentFormAvailable()
        {
#if GOOGLE_MOBILE_ADS_ENABLE
            return ConsentInformation.IsConsentFormAvailable()
                   || ConsentInformation.ConsentStatus == GoogleMobileAds.Ump.Api.ConsentStatus.Obtained;
#else
        return true;
#endif
        }

        // Check if ads can be requested
        public bool CanRequestAds()
        {
#if GOOGLE_MOBILE_ADS_ENABLE
            return ConsentInformation.CanRequestAds();
#else
        return true;
#endif
        }

        public bool HasConsentForAds()
        {
#if GOOGLE_MOBILE_ADS_ENABLE
            return ConsentInformation.ConsentStatus == GoogleMobileAds.Ump.Api.ConsentStatus.Obtained
                   || ConsentInformation.ConsentStatus == GoogleMobileAds.Ump.Api.ConsentStatus.NotRequired;
#else
        return true;
#endif
        }
    }
}
