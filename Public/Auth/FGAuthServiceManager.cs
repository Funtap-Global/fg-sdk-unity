using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using FunGlobalSDK.Config;
using FunGlobalSDK.Utils;
using Newtonsoft.Json;
using UnityEngine;
using UnityEngine.Networking;

namespace FunGlobalSDK.Public.Auth
{
    // ─────────────────────────────────────────────────────────────────────────
    // FGAuthServiceManager — HTTP client cho Auth module
    //
    // Dựa trên GLBSDKServiceManager (global-sdk):
    //   • BaseUrlString  đọc từ Resources/global-sdk-service.json → baseApiDomain
    //   • AppKey         đọc từ Resources/global-sdk-service.json → appKey
    //   • Platform: UNITY_EDITOR || UNITY_IOS → ios block, còn lại → android block
    //   • BearerToken được set bởi FGBaseAuthServiceManager sau khi login thành công
    //
    // DefaultHeaderParams() build:
    //   Content-Type  : application/json
    //   x-app-key     : AppKey
    //   os            : "ios" hoặc "android"
    //   Authorization : Bearer {BearerToken}  — chỉ khi BearerToken không rỗng
    //
    // URL = BaseUrlString + path  (giống GetFullUrlString trong GLBSDKServiceManager)
    // Retry: maxRetries lần, delay retryDelay giây giữa mỗi lần
    // ─────────────────────────────────────────────────────────────────────────
    public class FGAuthServiceManager
    {
        public delegate void FGAuthResponseSuccessEvent(UnityWebRequest response, FGVerifyResponseObjects data);

        public delegate void FGAuthResponseFailureEvent(UnityWebRequest response, long errorCode, string errorMessage);

        public enum FGAuthHttpMethod
        {
            Get,
            Post,
            Put,
            Delete
        }

        public string BaseUrlString { get; private set; }
        public string AppKey { get; private set; }
        public string BearerToken { get; set; }

        public FGAuthServiceManager()
        {
            var cfg = FGConfigController.MainConfig?.app;
            BaseUrlString = (cfg?.baseApiDomain ?? "").TrimEnd('/');
            AppKey = cfg?.appKey ?? "";
            BearerToken = "";
        }

        public IEnumerator CallAPI(
            string path,
            FGAuthHttpMethod method,
            Dictionary<string, object> bodyParams,
            FGAuthResponseSuccessEvent successEvent = null,
            FGAuthResponseFailureEvent failureEvent = null,
            int maxRetries = 3,
            float retryDelay = 1f)
        {
            string requestUrl = BaseUrlString + path;
            var headers = DefaultHeaderParams();
            bodyParams ??= new Dictionary<string, object>();

            // Query string cho GET
            if (method == FGAuthHttpMethod.Get && bodyParams.Any())
            {
                requestUrl += "?" + string.Join("&", bodyParams
                    .Select(p => $"{p.Key}={UnityWebRequest.EscapeURL(p.Value?.ToString() ?? "")}"));
            }

            FGLogHelper.Log($"[FGAuth] {method} {requestUrl}");

            int retryCount = 0;
            bool success = false;

            while (retryCount < maxRetries && !success)
            {
                UnityWebRequest request;

                if (method == FGAuthHttpMethod.Get)
                {
                    request = UnityWebRequest.Get(requestUrl);
                }
                else
                {
                    var methodStr = method == FGAuthHttpMethod.Post ? "POST"
                        : method == FGAuthHttpMethod.Put ? "PUT"
                        : "DELETE";
                    var body = Encoding.UTF8.GetBytes(JsonConvert.SerializeObject(bodyParams));
                    request = new UnityWebRequest(requestUrl, methodStr)
                    {
                        uploadHandler = new UploadHandlerRaw(body),
                        downloadHandler = new DownloadHandlerBuffer()
                    };
                }

                foreach (var kv in headers)
                    request.SetRequestHeader(kv.Key, kv.Value);

                yield return request.SendWebRequest();

                if (request.result == UnityWebRequest.Result.ConnectionError ||
                    request.result == UnityWebRequest.Result.ProtocolError ||
                    request.result == UnityWebRequest.Result.DataProcessingError)
                {
                    retryCount++;
                    FGLogHelper.Log($"[FGAuth] attempt {retryCount}/{maxRetries} failed: {request.error}");

                    if (retryCount < maxRetries)
                        yield return new WaitForSeconds(retryDelay);
                    else
                        failureEvent?.Invoke(request, request.responseCode, request.error);
                }
                else
                {
                    success = true;
                    var responseText = request.downloadHandler?.text ?? "";
                    FGLogHelper.Log($"[FGAuth] response: {responseText}");

                    if (successEvent != null)
                    {
                        try
                        {
                            var obj = JsonConvert.DeserializeObject<FGVerifyResponseObjects>(responseText);
                            successEvent(request, obj);
                        }
                        catch (System.Exception ex)
                        {
                            FGLogHelper.Error($"[FGAuth] parse error: {ex.Message}");
                            failureEvent?.Invoke(request, 0, ex.Message);
                        }
                    }
                }

                request.Dispose();
            }
        }

        // ── Build headers — giống DefaultHeaderParams() trong GLBSDKServiceManager ──
        private Dictionary<string, string> DefaultHeaderParams()
        {
            var headers = new Dictionary<string, string>
            {
                { "Content-Type", "application/json" },
                { "x-app-key", AppKey },
#if UNITY_IOS || UNITY_EDITOR
                { "os", "ios" }
#else
                { "os", "android" }
#endif
            };

            if (!string.IsNullOrEmpty(BearerToken))
                headers["Authorization"] = $"Bearer {BearerToken}";

            return headers;
        }
    }
}