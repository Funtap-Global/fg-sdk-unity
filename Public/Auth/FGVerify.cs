using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace FunGlobalSDK.Public.Auth
{
    [System.Serializable]
    public class FGVerifyResponseObjects
    {
        [JsonProperty("success")]
        public bool Success;

        [JsonProperty("code")]
        public int Code;

        [JsonProperty("message")]
        public string Message;

        [JsonProperty("data")]
        public JObject Data;

        public FGVerifyResponseObjects()
        {
            Success = true;
            Code = 0;
            Message = "";
            Data = new JObject();
        }

        public string DataToString()
        {
            return JsonConvert.SerializeObject(Data);
        }
    }
}