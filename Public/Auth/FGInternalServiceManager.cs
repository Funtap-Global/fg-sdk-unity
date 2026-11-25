using System.Collections;
using System.Collections.Generic;
using FunGlobalSDK.Utils;
using UnityEngine;

namespace FunGlobalSDK.Public.Auth
{
    // ─────────────────────────────────────────────────────────────────────────
    // FGInternalServiceManager — Gửi thông tin config/checklist lên server
    //
    // Tương tự GLBSDKInternalServiceManager (global-sdk):
    //   • Extends FGBaseAuthServiceManager (giữ AccessToken, auto-sync BearerToken)
    //   • Singleton qua FGSingleton<T>
    //   • UpConfigs():
    //       1. EnsureAuthenticated() — lấy token trước
    //       2. Copy AccessToken từ FGAuthManager
    //       3. POST {BaseUrl}/sdk-checklists/data-checklist
    //          body: bundle_number, app_version, data_verify
    // ─────────────────────────────────────────────────────────────────────────
    internal class FGInternalServiceManager : FGBaseAuthServiceManager
    {
        public static FGInternalServiceManager SharedInstance()
            => FGSingleton<FGInternalServiceManager>.sharedInstance;

        public FGInternalServiceManager() { }

        // ── UpConfigs ─────────────────────────────────────────────────────────
        // POST {BaseUrl}/sdk-checklists/data-checklist
        // body: { bundle_number, app_version, data_verify: {...} }
        public IEnumerator UpConfigs(
            Dictionary<string, object> data,
            FGAuthServiceManager.FGAuthResponseSuccessEvent successEvent = null,
            FGAuthServiceManager.FGAuthResponseFailureEvent failureEvent = null)
        {
            var authMgr = FGAuthManager.SharedInstance();

            // Bước 1: EnsureAuthenticated — giống GLBSDKInternalServiceManager
            yield return authMgr.EnsureAuthenticated(
                failureEvent: (response, code, msg) =>
                {
                    FGLogHelper.Error($"[FGInternal] Auth failed [{code}]: {msg}");
                    failureEvent?.Invoke(response, code, msg);
                });

            // Bước 2: Copy AccessToken — giống AccessToken = authManager.AccessToken
            AccessToken = authMgr.AccessToken;
            if (string.IsNullOrEmpty(AccessToken))
            {
                FGLogHelper.Error("[FGInternal] Access token is missing");
                failureEvent?.Invoke(null, 0, "Access token is missing");
                yield break;
            }

            // Bước 3: Gọi API
            var bodyParams = new Dictionary<string, object>
            {
                { "bundle_number", Application.identifier ?? "Unknown" },
                { "app_version",   Application.version    ?? "Unknown" },
                { "data_verify",   data }
            };

            yield return ServiceManager.CallAPI(
                "/sdk-checklists/data-checklist",
                FGAuthServiceManager.FGAuthHttpMethod.Post,
                bodyParams,
                successEvent: (response, obj) =>
                {
                    FGLogHelper.Log("[FGInternal] UpConfigs success");
                    successEvent?.Invoke(response, obj);
                },
                failureEvent: (response, code, msg) =>
                {
                    FGLogHelper.Error($"[FGInternal] UpConfigs failed [{code}]: {msg}");
                    failureEvent?.Invoke(response, code, msg);
                });
        }
    }
}


