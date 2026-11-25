#if UNITY_IOS
using System;
using System.Threading.Tasks;
using FunGlobalSDK.Utils;
using Unity.Advertisement.IosSupport;

namespace FunGlobalSDK.Public.Consent
{
    /// <summary>
    /// Manages App Tracking Transparency (ATT) permission request on iOS 14+.
    ///
    /// Uses Unity's iOS 14 Advertising Support package (com.unity.ads.ios-support)
    /// which wraps the native ATTrackingManager API.
    ///
    /// ATT MUST be requested before initializing any ad SDK (AppLovin MAX, AdMob, etc.)
    /// and before initializing analytics providers (AppsFlyer, Firebase, Facebook).
    ///
    /// Usage:
    ///   var status = await FGATTManager.RequestTrackingAsync();
    /// </summary>
    public static class FGATTManager
    {
        private const int PollIntervalMs = 200;
        private const int TimeoutSeconds = 60;

        private static bool _resolved;
        private static bool _authorized;

        /// <summary>Whether <see cref="RequestTrackingAsync"/> has completed.</summary>
        public static bool IsResolved => _resolved;

        /// <summary>
        /// Returns true only if ATT was requested AND user authorized tracking.
        /// Returns false if not yet resolved or user denied/restricted.
        /// </summary>
        public static bool IsAuthorized => _resolved && _authorized;

        /// <summary>
        /// Request ATT permission asynchronously.
        /// Shows the system ATT dialog (once per installation), polls until user responds or timeout.
        /// </summary>
        public static async Task<ATTrackingStatusBinding.AuthorizationTrackingStatus> RequestTrackingAsync()
        {
            var status = ATTrackingStatusBinding.GetAuthorizationTrackingStatus();

            // Already determined from a previous launch — no dialog needed.
            if (status != ATTrackingStatusBinding.AuthorizationTrackingStatus.NOT_DETERMINED)
            {
                FGLogHelper.Log($"[ATT] Already determined: {status}");
                return Resolve(status);
            }

            // Show native ATT dialog (fire-and-forget).
            FGLogHelper.Log("[ATT] Requesting authorization tracking...");
            ATTrackingStatusBinding.RequestAuthorizationTracking();

            // Poll until the OS updates the status or we time out.
            var deadline = DateTime.UtcNow.AddSeconds(TimeoutSeconds);
            while (DateTime.UtcNow < deadline)
            {
                await Task.Delay(PollIntervalMs);
                status = ATTrackingStatusBinding.GetAuthorizationTrackingStatus();
                if (status != ATTrackingStatusBinding.AuthorizationTrackingStatus.NOT_DETERMINED)
                {
                    FGLogHelper.Log($"[ATT] User responded: {status}");
                    return Resolve(status);
                }
            }

            FGLogHelper.Warning("[ATT] Timed out — defaulting to DENIED.");
            return Resolve(ATTrackingStatusBinding.AuthorizationTrackingStatus.DENIED);
        }

        private static ATTrackingStatusBinding.AuthorizationTrackingStatus Resolve(
            ATTrackingStatusBinding.AuthorizationTrackingStatus status)
        {
            _resolved = true;
            _authorized = status == ATTrackingStatusBinding.AuthorizationTrackingStatus.AUTHORIZED;
            return status;
        }

        /// <summary>Reset state (for testing only).</summary>
        public static void ResetCache()
        {
            _resolved = false;
            _authorized = false;
        }
    }
}
#endif
