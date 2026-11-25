using System.Collections;
using System.Collections.Generic;
using FunGlobalSDK.Utils;
using UnityEngine;

namespace FunGlobalSDK.Public.Auth
{
    // ─────────────────────────────────────────────────────────────────────────
    // FGAuthManager — Quản lý xác thực, lấy và giữ AccessToken
    //
    // Dựa trên GLBSDKAuthServiceManager (global-sdk):
    //   • Singleton qua FGSingleton<T>
    //   • DoAuthen():
    //       POST {BaseUrl}/auth/login   body: { "device_id": "..." }
    //       Response JSON: { "success": true, "data": { "access_token": "eyJ..." } }
    //       → AccessToken = data["access_token"]  (setter tự sync → BearerToken)
    //   • EnsureAuthenticated(): gate keeper trước mọi API call cần auth
    //       Tình huống 1 — IsAuthed()  → đã có token, tiếp tục ngay
    //       Tình huống 2 — IsAuthing() → đang auth, polling tối đa 5 giây
    //       Tình huống 3 — chưa auth   → tự gọi DoAuthen()
    //   • IsAuthed()  → AccessToken không rỗng
    //   • IsAuthing() → _isAuthing flag
    // ─────────────────────────────────────────────────────────────────────────
    public class FGAuthManager : FGBaseAuthServiceManager
    {
        // Singleton — tương tự GLBSDKAuthServiceManager.SharedInstance()
        public static FGAuthManager SharedInstance() => FGSingleton<FGAuthManager>.sharedInstance;

        private bool _isAuthing;

        public FGAuthManager()
        {
            _isAuthing = false;
        }

        // ── DoAuthen ─────────────────────────────────────────────────────────
        // POST {BaseUrl}/auth/login  |  body: { "device_id": "..." }
        // server trả: { "success": true, "data": { "access_token": "eyJ..." } }
        // AccessToken = token → setter tự sync → ServiceManager.BearerToken
        public IEnumerator DoAuthen(
            FGAuthServiceManager.FGAuthResponseSuccessEvent successEvent = null,
            FGAuthServiceManager.FGAuthResponseFailureEvent failureEvent = null)
        {
            _isAuthing = true;
            FGLogHelper.Log("[FGAuth] DoAuthen → POST /auth/login");

            var body = new Dictionary<string, object>
            {
                { "device_id", SystemInfo.deviceUniqueIdentifier }
            };

            yield return ServiceManager.CallAPI(
                "/auth/login",
                FGAuthServiceManager.FGAuthHttpMethod.Post,
                body,
                successEvent: (response, data) =>
                {
                    if (data?.Data != null && data.Data.ContainsKey("access_token"))
                    {
                        AccessToken = (string)data.Data["access_token"];
                        FGLogHelper.Log("[FGAuth] DoAuthen success — AccessToken set");
                    }
                    else
                    {
                        FGLogHelper.Warning("[FGAuth] DoAuthen — access_token not found in response");
                    }

                    _isAuthing = false;
                    successEvent?.Invoke(response, data);
                },
                failureEvent: (response, errorCode, errorMessage) =>
                {
                    FGLogHelper.Error($"[FGAuth] DoAuthen failed [{errorCode}]: {errorMessage}");
                    _isAuthing = false;
                    failureEvent?.Invoke(response, errorCode, errorMessage);
                });
        }

        // ── EnsureAuthenticated ───────────────────────────────────────────────
        // Gate keeper — gọi trước mọi API call cần auth
        // Tương tự GLBSDKAuthServiceManager.EnsureAuthenticated()
        public IEnumerator EnsureAuthenticated(
            FGAuthServiceManager.FGAuthResponseFailureEvent failureEvent = null)
        {
            // Tình huống 1: đã có token → đi thẳng
            if (IsAuthed()) yield break;

            if (IsAuthing())
            {
                // Tình huống 2: đang auth ở chỗ khác → polling tối đa 5 giây
                FGLogHelper.Log("[FGAuth] EnsureAuthenticated — waiting for ongoing auth...");
                float waited = 0f;
                while (IsAuthing() && waited < 5f)
                {
                    yield return new WaitForSeconds(1f);
                    waited += 1f;
                }

                if (!IsAuthed())
                {
                    FGLogHelper.Error("[FGAuth] EnsureAuthenticated — timeout after 5s");
                    failureEvent?.Invoke(null, 401, "Authentication timeout");
                    yield break;
                }
            }
            else
            {
                // Tình huống 3: chưa auth → tự gọi DoAuthen
                FGLogHelper.Log("[FGAuth] EnsureAuthenticated — no token, calling DoAuthen...");
                yield return DoAuthen(
                    failureEvent: (response, errorCode, errorMessage) =>
                        failureEvent?.Invoke(response, errorCode, errorMessage));

                if (!IsAuthed()) yield break;
            }
        }

        public bool IsAuthed()  => !string.IsNullOrEmpty(AccessToken);
        public bool IsAuthing() => _isAuthing;
    }
}
