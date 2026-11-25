// using System;
// using System.Collections;
// using System.Collections.Generic;
// using FunGlobalSDK.Public;
// using UnityEngine;
// using UnityEngine.Networking;
//
// namespace FunGlobalSDK.Personalization
// {
//     public class FGPersonalization : MonoBehaviour
//     {
//         public const string RealtimeVariantsKey = "realtime_variants";
//
//         public const string DefaultBaseUrl = "https://hub.databucket.io";
//
//         public const string ApiKeyHeader = "x-api-key";
//
//         public static string ApiKey { get; set; }
//
//         public static string BaseUrl { get; set; } = DefaultBaseUrl;
//
//         private static readonly List<string> _realtimeVariants = new List<string>();
//         public static IReadOnlyList<string> RealtimeVariants => _realtimeVariants;
//
//         private static FGPersonalization _instance;
//
//         public static FGPersonalization Instance
//         {
//             get
//             {
//                 if (_instance == null)
//                 {
//                     var go = new GameObject("[FGPersonalization]");
//                     DontDestroyOnLoad(go);
//                     _instance = go.AddComponent<FGPersonalization>();
//                 }
//
//                 return _instance;
//             }
//         }
//
//         public void DemoGetDataBucketValue()
//         {
//             ApiKey = "Q3bP4LtEx1oDdyAAoI2TIllx0FAM1Gg7ECZgjpEw31zvsxFFXUbM7TcJ5Jpzx4kFEbRn61lJ59vfgCbXKwprRdmS0YeBBVMyr5Azp4tKzB2swZrxXeXMUfJjPVdOuvhU";
//             string uid = SystemInfo.deviceUniqueIdentifier;
//             double ecpm = FGSDK.Instance.GetFirstInterEcpm();
//             string rule1 = "demo_segment";
//             string param1 = "first_reward_ecpm";
//             string rule2 = "demo_personalize";
//             StartCoroutine(GetDataBucketValueIE(uid, ecpm, rule1, param1, rule2));
//         }
//
//         private IEnumerator GetDataBucketValueIE(string uid, double ecpm, string rule1, string  param1, string rule2)
//         {
//             string json = "";
//             Debug.Log($"[Personalize] device id = {uid}, ecpm = {ecpm}");
//             yield return StartCoroutine(Eval("demo_segment", uid, s => json = s,
//                 new Dictionary<string, object> { { "first_reward_ecpm", ecpm } }));
//             string actionJson = "";
//             yield return StartCoroutine(Eval("", uid,
//                 s => actionJson = s));
//             Debug.Log($"[Personalize] = {actionJson}, game xử lý action/cd/tier tại đây");
//         }
//
//
//         /// <summary>
//         /// Gọi eval endpoint của Databucket.
//         /// </summary>
//         public IEnumerator Eval(string ruleName, string userId, Action<string> onResult,
//             Dictionary<string, object> extraParams = null)
//         {
//             string baseUrl = string.IsNullOrEmpty(BaseUrl) ? DefaultBaseUrl : BaseUrl;
//             string url = $"{baseUrl.TrimEnd('/')}/eval" +
//                          $"?rule={UnityWebRequest.EscapeURL(ruleName)}" +
//                          $"&uid={UnityWebRequest.EscapeURL(userId)}";
//
//             if (extraParams != null)
//             {
//                 foreach (var kv in extraParams)
//                 {
//                     string key = UnityWebRequest.EscapeURL(kv.Key);
//                     string val = UnityWebRequest.EscapeURL(Convert.ToString(kv.Value,
//                         System.Globalization.CultureInfo.InvariantCulture) ?? "");
//                     url += $"&{key}={val}";
//                 }
//             }
//
//             string json = "";
//
//             using (var req = UnityWebRequest.Get(url))
//             {
//                 if (!string.IsNullOrEmpty(ApiKey))
//                 {
//                     req.SetRequestHeader(ApiKeyHeader, ApiKey);
//                 }
//                 else
//                 {
//                     Debug.LogWarning("[FGPersonalization] ApiKey chưa set → request sẽ bị 401. " +
//                                      "Gán FGPersonalization.ApiKey trước khi gọi Eval.");
//                 }
//
//                 req.timeout = 15;
//
//                 yield return req.SendWebRequest();
//
//                 if (req.result != UnityWebRequest.Result.Success)
//                 {
//                     string body = req.downloadHandler != null ? req.downloadHandler.text : "";
//                     Debug.LogWarning($"[FGPersonalization] eval failed (rule={ruleName}): " +
//                                      $"{req.error} | code={req.responseCode} | body={body}");
//                     onResult?.Invoke(json);
//                     yield break;
//                 }
//
//                 json = req.downloadHandler != null ? req.downloadHandler.text : "";
//
//                 string segment = ParseSegment(json);
//                 if (!string.IsNullOrEmpty(segment))
//                 {
//                     AppendRealtimeVariant(segment);
//                 }
//             }
//
//             onResult?.Invoke(json);
//         }
//
//         private void AppendRealtimeVariant(string segment)
//         {
//             if (!_realtimeVariants.Contains(segment))
//                 _realtimeVariants.Add(segment);
//
//             // Firebase user property chỉ nhận string scalar (max 36 ký tự) → join bằng ','.
//             string joined = string.Join(",", _realtimeVariants);
//             if (joined.Length > 36)
//             {
//                 Debug.LogWarning($"[FGPersonalization] realtime_variants dài {joined.Length} ký tự (>36) → " +
//                                  "Firebase user property sẽ bị cắt. Đọc FGPersonalization.RealtimeVariants " +
//                                  "để lấy full list và gửi qua event param nếu cần.");
//             }
//
//             FGSDK.Instance.SetUserProperties(
//                 new Dictionary<string, object> { { RealtimeVariantsKey, joined } });
//         }
//
//         [Serializable]
//         private class SegmentResponse
//         {
//             public string segment;
//         }
//
//         private string ParseSegment(string json)
//         {
//             if (string.IsNullOrEmpty(json)) return "";
//             try
//             {
//                 return JsonUtility.FromJson<SegmentResponse>(json)?.segment ?? "";
//             }
//             catch
//             {
//                 return "";
//             }
//         }
//     }
// }