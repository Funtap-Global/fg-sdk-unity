using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using FunGlobalSDK.Config;
using FunGlobalSDK.Public.Define.Editor;

#if FACEBOOK_SDK_ENABLE
using Facebook.Unity.Settings;
#endif
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace FunGlobalSDK.Public.Editor
{
    public class FGBuildInfoCollector : IPreprocessBuildWithReport
    {
        private static readonly string mediationPath = "Assets/MaxSdk/Mediation";
        private static readonly string appLovinDependencyPath = "Assets/MaxSdk/AppLovin/Editor/Dependencies.xml";

        /// <summary>
        /// Adapter mediation của AdMob. Cùng bố cục với MAX — mỗi network một thư mục con, version
        /// nằm trong <c>Editor/*Dependencies.xml</c> theo format EDM4U.
        ///
        /// <para>Thư mục này <b>không tồn tại</b> khi chưa cài adapter nào, và đó là thông tin quan
        /// trọng nhất mà bản build info trước đây không nói: AdMob không có adapter thì nó chỉ fill
        /// được bằng kho của chính Google. Nhìn báo cáo thấy fill rate native thấp mà không biết vì
        /// sao — nguyên nhân nằm ở đúng dòng này.</para>
        /// </summary>
        private static readonly string admobMediationPath = "Assets/GoogleMobileAds/Mediation";
        public int callbackOrder => 0;

        public void OnPreprocessBuild(BuildReport report)
        {
            CollectAndExportBuildInfo(report);
        }

        [MenuItem("FGSDK/Export Build Info")]
        public static void ExportBuildInfoManual()
        {
            var info = new StringBuilder();
            info.AppendLine("═══════════════════════════════════════════════════════════════");
            info.AppendLine($"BUILD INFO — {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
            info.AppendLine("═══════════════════════════════════════════════════════════════");
            info.AppendLine();

            // ─── Basic Info ─────────────────────────────────────────────
            info.AppendLine("BASIC BUILD INFO");
            info.AppendLine("─".PadRight(63, '─'));
            var namedTarget = NamedBuildTarget.FromBuildTargetGroup(EditorUserBuildSettings.selectedBuildTargetGroup);
            info.AppendLine($"Package Name      : {PlayerSettings.GetApplicationIdentifier(namedTarget)}");
            info.AppendLine($"App Name          : {PlayerSettings.productName}");
            info.AppendLine($"App Version       : {PlayerSettings.bundleVersion}");
            info.AppendLine($"Build Date/Time   : {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
            info.AppendLine();

            // ─── Google Mobile Ads ──────────────────────────────────────
            info.AppendLine("─".PadRight(63, '─'));
            info.AppendLine("GOOGLE MOBILE ADS");
            string googleMobileAdsVersion = GetGoogleMobileAdsVersion();
            info.AppendLine(
                $"Version           : {(string.IsNullOrEmpty(googleMobileAdsVersion) ? "null" : googleMobileAdsVersion)}");
            info.AppendLine($"Android App ID    : {GetAdmobID().androidId}");
            info.AppendLine($"iOS App ID        : {GetAdmobID().iosId}");
            info.AppendLine($"Adapter Version   : ");
            foreach (string adapter in GetFormattedAdmobAdapterInfo())
            {
                info.AppendLine($"- {adapter}");
            }

            info.AppendLine();

            // ─── AppLovin MAX ───────────────────────────────────────────
            info.AppendLine("─".PadRight(63, '─'));
            info.AppendLine("APPLOVIN MAX");

            var maxMediationVersion = "";
            var max_sdk_key = "";
            var max_admob_android = "";
            var max_admob_ios = "";
            var maxAdapterInfo =  GetFormattedMaxAdapterInfo();
            (var maxAndVer, var maxIosVer) = ("unknown", "unknown");
#if APPLOVIN_MAX_ENABLE
            maxAdapterInfo = GetFormattedMaxAdapterInfo();
            (maxAndVer, maxIosVer) = GetMaxVersion();
            maxMediationVersion = $"Unity {MaxSdk.Version}, Android {maxAndVer}, Ios {maxIosVer}";
            max_sdk_key = GetMaxSdkSettings().SdkKey;
            max_admob_android = GetMaxSdkSettings().AdMobAndroidAppId;
            max_admob_ios = GetMaxSdkSettings().AdMobIosAppId;
#endif
            info.AppendLine($"SDK Version       : {maxMediationVersion}");
            info.AppendLine($"SDK Key           : {max_sdk_key}");
            info.AppendLine($"Google Ads Android: {max_admob_android}");
            info.AppendLine($"Google Ads iOS    : {max_admob_ios}");
            AppendMaxUnits(info, "[Android]", ios: false);
            AppendMaxUnits(info, "[iOS]", ios: true);
            info.AppendLine($"Adapter Version   : ");
            foreach (string adapter in maxAdapterInfo)
            {
                info.AppendLine($"- {adapter}");
            }

            info.AppendLine();

            // ─── Providers + ad unit AdMob ──────────────────────────────
            AppendAdsProviderInfo(info);

            // ─── Firebase ───────────────────────────────────────────────
            info.AppendLine("─".PadRight(63, '─'));
            info.AppendLine("FIREBASE MODULES");
            var firebaseInfo = GetFirebaseAdapterInfo();
            foreach (string plugin in firebaseInfo)
            {
                info.AppendLine($"- {plugin}");
            }

            info.AppendLine();


            // ─── AppsFlyer ──────────────────────────────────────────────
            info.AppendLine("─".PadRight(63, '─'));
            info.AppendLine("APPSFLYER");
            string appsFlyerVersion = GetAppsFlyerVersion();
            info.AppendLine(
                $"Version           : {(string.IsNullOrEmpty(appsFlyerVersion) ? "null" : appsFlyerVersion)}");
            info.AppendLine($"DevKey            : {GetAppsFlyerDevKey()}");
            info.AppendLine($"App ID            : {GetAppsFlyerAppId()}");
            info.AppendLine($"ROI360 (Connector): true");
            info.AppendLine($"AF_SANDBOX_ENABLE  : {GetSymbolState("APPSFLYER_CONNECTOR_SANDBOX")}");
            info.AppendLine();

            // ─── Facebook SDK ───────────────────────────────────────────
            info.AppendLine("─".PadRight(63, '─'));
            info.AppendLine("FACEBOOK SDK");

            var fb_appid = "";
            var fb_clientToken = "";
            var fb_appName = "";
            string facebookVersion = "";

#if FACEBOOK_SDK_ENABLE
            facebookVersion = GetFacebookVersion();
            fb_appid = FacebookSettings.AppId;
            fb_clientToken = FacebookSettings.ClientToken;
            fb_appName = PlayerSettings.productName;
#endif
            info.AppendLine(
                $"Version           : {(string.IsNullOrEmpty(facebookVersion) ? "null" : facebookVersion)}");
            info.AppendLine($"App ID            : {(string.IsNullOrEmpty(fb_appid) ? "null" : fb_appid)}");
            info.AppendLine($"Client Token      : {(string.IsNullOrEmpty(fb_clientToken) ? "null" : fb_clientToken)}");
            info.AppendLine($"App Name          : {(string.IsNullOrEmpty(fb_appName) ? "null" : fb_appName)}");
            info.AppendLine();
            // ─── Funtap SDK ─────────────────────────────────────────────
            info.AppendLine("─".PadRight(63, '─'));
            info.AppendLine("FUNTAP GLOBAL SDK");
            info.AppendLine($"Version           : {GetFuntapSdkVersion()}");
            info.AppendLine($"TEST DEVICE ENABLE : {GetSymbolState("USE_TEST_DEVICE")}");
            AppendTestAdsLine(info);
            info.AppendLine();
            // ─── Scripting Define Symbols ────────────────────────────────
            info.AppendLine("─".PadRight(63, '─'));
            info.AppendLine("SCRIPTING DEFINE SYMBOLS");
            var buildTarget = NamedBuildTarget.FromBuildTargetGroup(EditorUserBuildSettings.selectedBuildTargetGroup);
            var allSymbols = PlayerSettings.GetScriptingDefineSymbols(buildTarget)
                .Split(';')
                .Where(s => !string.IsNullOrWhiteSpace(s))
                .OrderBy(s => s);
            foreach (var sym in allSymbols)
                info.AppendLine($"  + {sym.Trim()}");
            info.AppendLine();
            info.AppendLine("═══════════════════════════════════════════════════════════════");

            // Export ra root project (cùng cấp với Assets/)
            string outputPath = Path.GetFullPath(Path.Combine(Application.dataPath, "..",
                $"{GetFileName()}_BUILD_INFO_{PlayerSettings.bundleVersion}.txt"));
            File.WriteAllText(outputPath, info.ToString());
            Debug.Log($"✅ Build Info exported → {outputPath}");
            EditorUtility.RevealInFinder(outputPath);
        }

        private static void CollectAndExportBuildInfo(BuildReport report)
        {
            
            var info = new StringBuilder();
            info.AppendLine("═══════════════════════════════════════════════════════════════");
            info.AppendLine($"BUILD INFO — {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
            info.AppendLine("═══════════════════════════════════════════════════════════════");
            info.AppendLine();

            // ─── Basic Info ─────────────────────────────────────────────
            info.AppendLine("BASIC BUILD INFO");
            info.AppendLine("─".PadRight(63, '─'));
            var namedTarget = NamedBuildTarget.FromBuildTargetGroup(EditorUserBuildSettings.selectedBuildTargetGroup);
            info.AppendLine($"Package Name      : {PlayerSettings.GetApplicationIdentifier(namedTarget)}");
            info.AppendLine($"App Name          : {PlayerSettings.productName}");
            info.AppendLine($"App Version       : {PlayerSettings.bundleVersion}");
            info.AppendLine(
                $"Build Type        : {(report.summary.platform == BuildTarget.Android ? "APK/AAB" : "iOS")}");
            info.AppendLine($"Build Date/Time   : {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
            info.AppendLine();

            // ─── Google Mobile Ads ──────────────────────────────────────
            info.AppendLine("─".PadRight(63, '─'));
            info.AppendLine("GOOGLE MOBILE ADS");
            string googleMobileAdsVersion = GetGoogleMobileAdsVersion();
            info.AppendLine(
                $"Version           : {(string.IsNullOrEmpty(googleMobileAdsVersion) ? "null" : googleMobileAdsVersion)}");
            info.AppendLine($"Android App ID    : {GetAdmobID().androidId}");
            info.AppendLine($"iOS App ID        : {GetAdmobID().iosId}");
            info.AppendLine($"Adapter Version   : ");
            foreach (string adapter in GetFormattedAdmobAdapterInfo())
            {
                info.AppendLine($"- {adapter}");
            }

            info.AppendLine();

            // ─── AppLovin MAX ───────────────────────────────────────────
            info.AppendLine("─".PadRight(63, '─'));
            info.AppendLine("APPLOVIN MAX");

            var maxMediationVersion = "";
            var max_sdk_key = "";
            var max_admob_android = "";
            var max_admob_ios = "";
            var maxAdapterInfo = GetFormattedMaxAdapterInfo();
            (var maxAndVer, var maxIosVer) = ("unknown", "unknown");
#if APPLOVIN_MAX_ENABLE
            (maxAndVer, maxIosVer) = GetMaxVersion();
            maxMediationVersion = $"Unity {MaxSdk.Version}, Android {maxAndVer}, Ios {maxIosVer}";
            max_sdk_key = GetMaxSdkSettings().SdkKey;
            max_admob_android = GetMaxSdkSettings().AdMobAndroidAppId;
            max_admob_ios = GetMaxSdkSettings().AdMobIosAppId;
#endif
            info.AppendLine($"SDK Version       : {maxMediationVersion}");
            info.AppendLine($"SDK Key           : {max_sdk_key}");
            info.AppendLine($"Google Ads Android: {max_admob_android}");
            info.AppendLine($"Google Ads iOS    : {max_admob_ios}");
            AppendMaxUnits(info, "[Android]", ios: false);
            AppendMaxUnits(info, "[iOS]", ios: true);

            info.AppendLine($"Adapter Version   : ");
            foreach (string adapter in maxAdapterInfo)
            {
                info.AppendLine($"- {adapter}");
            }
            info.AppendLine();
            // ─── Providers + ad unit AdMob ──────────────────────────────
            AppendAdsProviderInfo(info);
            

           
            info.AppendLine();

            // ─── Firebase ───────────────────────────────────────────────
            info.AppendLine("─".PadRight(63, '─'));
            info.AppendLine("FIREBASE MODULES");
            var firebaseInfo = GetFirebaseAdapterInfo();
            foreach (string plugin in firebaseInfo)
            {
                info.AppendLine($"- {plugin}");
            }

            info.AppendLine();


            // ─── AppsFlyer ──────────────────────────────────────────────
            info.AppendLine("─".PadRight(63, '─'));
            info.AppendLine("APPSFLYER");
            string appsFlyerVersion = GetAppsFlyerVersion();
            info.AppendLine(
                $"Version           : {(string.IsNullOrEmpty(appsFlyerVersion) ? "null" : appsFlyerVersion)}");
            info.AppendLine($"DevKey            : {GetAppsFlyerDevKey()}");
            info.AppendLine($"App ID            : {GetAppsFlyerAppId()}");
            info.AppendLine($"ROI360 (Connector): true");
            info.AppendLine();

            // ─── Facebook SDK ───────────────────────────────────────────
            info.AppendLine("─".PadRight(63, '─'));
            info.AppendLine("FACEBOOK SDK");

            var fb_appid = "";
            var fb_clientToken = "";
            var fb_appName = "";
            string facebookVersion = "";

#if FACEBOOK_SDK_ENABLE
            facebookVersion = GetFacebookVersion();
            fb_appid = FacebookSettings.AppId;
            fb_clientToken = FacebookSettings.ClientToken;
            fb_appName = PlayerSettings.productName;
#endif
            info.AppendLine(
                $"Version           : {(string.IsNullOrEmpty(facebookVersion) ? "null" : facebookVersion)}");
            info.AppendLine($"App ID            : {fb_appid}");
            info.AppendLine($"Client Token      : {fb_clientToken}");
            info.AppendLine($"App Name          : {fb_appName}");
            info.AppendLine();
            // ─── Funtap SDK ─────────────────────────────────────────────
            info.AppendLine("─".PadRight(63, '─'));
            info.AppendLine("FUNTAP GLOBAL SDK");
            info.AppendLine($"Version            : {GetFuntapSdkVersion()}");
            info.AppendLine($"TEST DEVICE ENABLE : {GetSymbolState("USE_TEST_DEVICE")}");
            info.AppendLine($"AF SANDBOX ENABLE  : {GetSymbolState("APPSFLYER_CONNECTOR_SANDBOX")}");
            AppendTestAdsLine(info);
            info.AppendLine();
            // ─── Scripting Define Symbols ────────────────────────────────
            info.AppendLine("─".PadRight(63, '─'));
            info.AppendLine("SCRIPTING DEFINE SYMBOLS");
            var buildTarget = NamedBuildTarget.FromBuildTargetGroup(EditorUserBuildSettings.selectedBuildTargetGroup);
            var allSymbols = PlayerSettings.GetScriptingDefineSymbols(buildTarget)
                .Split(';')
                .Where(s => !string.IsNullOrWhiteSpace(s))
                .OrderBy(s => s);
            foreach (var sym in allSymbols)
                info.AppendLine($"  + {sym.Trim()}");
            info.AppendLine();
            info.AppendLine("═══════════════════════════════════════════════════════════════");

            // ─── Export to file ──────────────────────────────────────────
            string buildPath = report.summary.outputPath;
            string buildDir, buildFileName;

            if (report.summary.platform == BuildTarget.iOS)
            {
                buildDir = Path.GetDirectoryName(buildPath);
                buildFileName = $"{GetFileName()}_{PlayerSettings.bundleVersion}";
            }
            else
            {
                buildDir = Path.GetDirectoryName(buildPath);
                buildFileName = Path.GetFileNameWithoutExtension(buildPath);
            }

            string buildInfoPath = Path.Combine(buildDir, $"{buildFileName}_BUILD_INFO.txt");

            try
            {
                File.WriteAllText(buildInfoPath, info.ToString());
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[BuildInfo] Failed to write build info: {e.Message}");
            }
        }

        public static string[] GetFirebaseAdapterInfo()
        {
            if (!Directory.Exists("Assets/Firebase/Editor"))
            {
                return new string[] { "Không tìm thấy thư mục: Firebase/Editor. Kiểm tra lại cài đặt Firebase SDK." };
            }

            List<string> adapterInfoList = new List<string>();

            // Duyệt qua tất cả các file dependencies trong thư mục Firebase
            foreach (string file in Directory.GetFiles("Assets/Firebase/Editor", "*Dependencies.xml",
                         SearchOption.TopDirectoryOnly))
            {
                string firebaseModule =
                    Path.GetFileNameWithoutExtension(file).Replace("Dependencies", ""); // Lấy tên module từ file name
                (string firebaseAndroidVersion, string firebaseIosVersion) = GetFirebaseVersion(file);

                string adapterInfo =
                    $"Firebase {firebaseModule} - Android: {CleanVersion(firebaseAndroidVersion)}, iOS: {CleanVersion(firebaseIosVersion)}";
                adapterInfoList.Add(adapterInfo);
            }

            return adapterInfoList.ToArray();
        }

        private static (string, string) GetFirebaseVersion(string filePath)
        {
            string androidVersion = "Unknown";
            string iosVersion = "Unknown";

            if (!File.Exists(filePath)) return (androidVersion, iosVersion);

            XmlDocument xmlDoc = new XmlDocument();
            xmlDoc.Load(filePath);

            XmlNode androidNode = xmlDoc.SelectSingleNode("//androidPackages/androidPackage");
            if (androidNode != null && androidNode.Attributes["spec"] != null)
            {
                string spec = androidNode.Attributes["spec"].Value;
                androidVersion = spec.Split(':')[2]; // Lấy version từ spec
            }

            XmlNode iosNode = xmlDoc.SelectSingleNode("//iosPods/iosPod");
            if (iosNode != null && iosNode.Attributes["version"] != null)
            {
                iosVersion = iosNode.Attributes["version"].Value;
            }

            return (androidVersion, iosVersion);
        }


        private static string GetFuntapSdkVersion()
        {
            try
            {
                var info = UnityEditor.PackageManager.PackageInfo.FindForAssetPath("Packages/com.funtap.global.sdk");
                return info?.version ?? "null";
            }
            catch
            {
                return "null";
            }
        }

        public static (string androidId, string iosId) GetAdmobID()
        {
            // Load object từ thư mục Resources
            ScriptableObject settings = Resources.Load<ScriptableObject>("GoogleMobileAdsSettings");

            if (settings != null)
            {
                string jsonData = JsonUtility.ToJson(settings, true);

                string androidPattern = "\"adMobAndroidAppId\"\\s*:\\s*\"([^\"]+)\"";
                string iosPattern = "\"adMobIOSAppId\"\\s*:\\s*\"([^\"]+)\"";

                string androidId = Regex.Match(jsonData, androidPattern).Groups[1].Value;
                string iosId = Regex.Match(jsonData, iosPattern).Groups[1].Value;

                return (androidId, iosId);
            }
            else
            {
                return ("", "");
            }
        }


        public static string[] GetFormattedMaxAdapterInfo()
        {
            if (!Directory.Exists(mediationPath))
            {
                return new string[] { "❌ Không tìm thấy thư mục: MaxSdk/Mediation. Kiểm tra lại cài đặt MAX SDK." };
            }

            List<string> formattedAdapters = new List<string>();

            foreach (string directory in Directory.GetDirectories(mediationPath))
            {
                string adapterName = new DirectoryInfo(directory).Name;
                (string androidVersion, string iosVersion) = GetMaxAdapterVersion(directory);

                string formattedAdapter =
                    $"{adapterName} (Android: {CleanVersion(androidVersion)}, iOS: {CleanVersion(iosVersion)})";
                formattedAdapters.Add(formattedAdapter);
            }

            return formattedAdapters.ToArray();
        }

        /// <summary>
        /// Adapter mediation của AdMob, cùng hình dạng với <see cref="GetFormattedMaxAdapterInfo"/>
        /// để hai bảng đọc so được nhau.
        ///
        /// <para><b>KHÔNG bọc <c>#if ADMOB_SDK_ENABLE</c></b>: đây là quét thư mục, không đụng API
        /// nào của GMA. Bọc lại thì bản build tắt define sẽ in ra một khoảng trống thay vì nói thẳng
        /// là không có adapter nào — mà "không có adapter" mới là thứ cần đọc.</para>
        /// </summary>
        public static string[] GetFormattedAdmobAdapterInfo()
        {
            if (!Directory.Exists(admobMediationPath))
            {
                return new string[]
                {
                    "(không có) — thư mục GoogleMobileAds/Mediation không tồn tại. " +
                    "AdMob chỉ fill được bằng kho của chính Google, không có Meta/Pangle/Mintegral…"
                };
            }

            List<string> formattedAdapters = new List<string>();

            foreach (string directory in Directory.GetDirectories(admobMediationPath))
            {
                string adapterName = new DirectoryInfo(directory).Name;
                (string androidVersion, string iosVersion) = ReadEdm4uVersions(directory);

                formattedAdapters.Add(
                    $"{adapterName} (Android: {CleanVersion(androidVersion)}, iOS: {CleanVersion(iosVersion)})");
            }

            if (formattedAdapters.Count == 0)
                formattedAdapters.Add("(không có) — thư mục GoogleMobileAds/Mediation rỗng.");

            return formattedAdapters.ToArray();
        }

        /// <summary>
        /// Đọc version Android/iOS từ file <c>*Dependencies.xml</c> của EDM4U trong
        /// <c>&lt;adapterDirectory&gt;/Editor</c>. MAX và AdMob dùng CHUNG format này nên chung một
        /// hàm đọc — hai bản sao thì sửa một chỗ quên chỗ kia.
        /// </summary>
        private static (string, string) ReadEdm4uVersions(string adapterDirectory)
        {
            string androidVersion = "Unknown";
            string iosVersion = "Unknown";

            string editorPath = Path.Combine(adapterDirectory, "Editor");
            if (!Directory.Exists(editorPath)) return (androidVersion, iosVersion);

            foreach (string file in Directory.GetFiles(editorPath, "*.xml", SearchOption.TopDirectoryOnly))
            {
                try
                {
                    var xmlDoc = new XmlDocument();
                    xmlDoc.Load(file);

                    var androidNode = xmlDoc.SelectSingleNode("//androidPackages/androidPackage");
                    var spec = androidNode?.Attributes?["spec"]?.Value;
                    if (!string.IsNullOrEmpty(spec))
                    {
                        // spec dạng "group:artifact:version". Adapter nào ghi thiếu phần version thì
                        // Split ra 2 phần — đọc [2] là IndexOutOfRange và hỏng CẢ bản build info.
                        var parts = spec.Split(':');
                        if (parts.Length >= 3) androidVersion = parts[2];
                    }

                    var iosNode = xmlDoc.SelectSingleNode("//iosPods/iosPod");
                    var version = iosNode?.Attributes?["version"]?.Value;
                    if (!string.IsNullOrEmpty(version)) iosVersion = version;
                }
                catch (Exception e)
                {
                    // XML hỏng ở một adapter không được kéo sập cả file build info.
                    Debug.LogWarning($"[BuildInfo] Không đọc được {file}: {e.Message}");
                }
            }

            return (androidVersion, iosVersion);
        }

        private static string CleanVersion(string version)
        {
            return Regex.Replace(version, "[^0-9.]", "");
        }
        private static (string, string) GetMaxAdapterVersion(string adapterDirectory)
        {
#if APPLOVIN_MAX_ENABLE
            return ReadEdm4uVersions(adapterDirectory);
#else
            return ("Unknown", "Unknown");
#endif
        }

#if APPLOVIN_MAX_ENABLE
        

        public static (string, string) GetMaxVersion()
        {
            string androidVersion = "Unknown";
            string iosVersion = "Unknown";

            if (!File.Exists(appLovinDependencyPath)) return (androidVersion, iosVersion);

            XmlDocument xmlDoc = new XmlDocument();
            xmlDoc.Load(appLovinDependencyPath);

            XmlNode androidNode = xmlDoc.SelectSingleNode("//androidPackages/androidPackage");
            if (androidNode != null && androidNode.Attributes["spec"] != null)
            {
                string spec = androidNode.Attributes["spec"].Value;
                androidVersion = spec.Split(':')[2]; // Lấy version từ spec
            }

            XmlNode iosNode = xmlDoc.SelectSingleNode("//iosPods/iosPod");
            if (iosNode != null && iosNode.Attributes["version"] != null)
            {
                iosVersion = iosNode.Attributes["version"].Value;
            }

            return (androidVersion, iosVersion);
        }

        private static AppLovinSettings GetMaxSdkSettings()
        {
            return Resources.Load<AppLovinSettings>("AppLovinSettings");
        }
#endif


        private static void CollectFirebaseModules(StringBuilder info)
        {
            // Check Firebase modules bằng cách kiểm tra Type
            var firebaseModules = new Dictionary<string, string>
            {
                { "Analytics", "Firebase.Analytics.FirebaseAnalytics" },
                { "RemoteConfig", "Firebase.RemoteConfig.FirebaseRemoteConfig" },
                { "Crashlytics", "Firebase.Crashlytics.FirebaseCrashlytics" },
                { "Messaging", "Firebase.Messaging.FirebaseMessaging" }
            };

            bool hasAnyFirebase = false;
            foreach (var module in firebaseModules)
            {
                var type = System.Type.GetType(module.Value);
                if (type != null)
                {
                    info.AppendLine($"{module.Key,-15}: installed");
                    hasAnyFirebase = true;
                }
                else
                {
                    info.AppendLine($"{module.Key,-15}: null");
                }
            }

            if (!hasAnyFirebase)
                info.AppendLine("No Firebase modules installed");
        }

        private static string GetAppsFlyerDevKey()
        {
            try
            {
                var config = FunGlobalSDK.Config.FGConfigController.MainConfig;
                if (config?.appsflyer?.devKey != null)
                    return config.appsflyer.devKey;
                return "null";
            }
            catch
            {
                return "null";
            }
        }

        private static string GetAppsFlyerAppId()
        {
            try
            {
                var config = FunGlobalSDK.Config.FGConfigController.MainConfig;
                if (config?.appsflyer?.iosAppId != null)
                    return config.appsflyer.iosAppId;
                return "null";
            }
            catch
            {
                return "null";
            }
        }

        /// <summary>
        /// Dòng trạng thái <c>FG_TEST_ADS</c> ở khối FUNTAP GLOBAL SDK.
        ///
        /// <para>Có mặt ở CẢ HAI đường xuất (menu tay và hook pre-build) — đường pre-build mới là
        /// đường đi kèm file bàn giao, mà đó đúng là lúc quên tắt cờ thì đắt nhất. Khi bật thì viết
        /// hẳn hậu quả ra cùng dòng, không chỉ `true`: người mở file build info thường không phải
        /// người đã bấm nút.</para>
        /// </summary>
        private static void AppendTestAdsLine(StringBuilder info)
        {
            var on = GetSymbolState(FGTestAdsDefine.Symbol) == "true";
            info.AppendLine($"TEST ADS (AdMob)   : {(on ? "true  ← AD UNIT ADMOB ĐANG LÀ TEST ID CỦA GOOGLE" : "false")}");
        }

        private static string GetSymbolState(string symbol)
        {
            var buildTarget = NamedBuildTarget.FromBuildTargetGroup(EditorUserBuildSettings.selectedBuildTargetGroup);
            var symbols = PlayerSettings.GetScriptingDefineSymbols(buildTarget).Split(';');
            foreach (var sym in symbols)
            {
                if (sym.Trim() == symbol)
                    return "true";
            }

            return "false";
        }

        public static string GetGoogleMobileAdsVersion()
        {
            if (!File.Exists("Assets/GoogleMobileAds/Editor/GoogleMobileAdsDependencies.xml"))
            {
                return
                    "Không tìm thấy tệp: GoogleMobileAdsDependencies.xml. Kiểm tra lại cài đặt Google Mobile Ads SDK.";
            }

            (string androidVersion, string iosVersion) =
                GetAdmobVersion("Assets/GoogleMobileAds/Editor/GoogleMobileAdsDependencies.xml");
            return $"Android: {CleanVersion(androidVersion)}, iOS: {CleanVersion(iosVersion)}";
        }

        private static (string, string) GetAdmobVersion(string filePath)
        {
            string androidVersion = "Unknown";
            string iosVersion = "Unknown";

            if (!File.Exists(filePath)) return (androidVersion, iosVersion);

            XmlDocument xmlDoc = new XmlDocument();
            xmlDoc.Load(filePath);

            XmlNode androidNode =
                xmlDoc.SelectSingleNode("//androidPackages/androidPackage[@spec[contains(., 'play-services-ads')]]");
            if (androidNode != null && androidNode.Attributes["spec"] != null)
            {
                string spec = androidNode.Attributes["spec"].Value;
                androidVersion = spec.Split(':')[2]; // Lấy version từ spec
            }

            XmlNode iosNode = xmlDoc.SelectSingleNode("//iosPods/iosPod[@name='Google-Mobile-Ads-SDK']");
            if (iosNode != null && iosNode.Attributes["version"] != null)
            {
                iosVersion = iosNode.Attributes["version"].Value;
            }

            return (androidVersion, iosVersion);
        }

        private static string GetAppsFlyerVersion()
        {
            const string depPath = "Assets/AppsFlyer/Editor/AppsFlyerDependencies.xml";
            if (!File.Exists(depPath))
                return "Không tìm thấy tệp: AppsFlyerDependencies.xml. Kiểm tra lại cài đặt AppsFlyer SDK.";

            XmlDocument xmlDoc = new XmlDocument();
            xmlDoc.Load(depPath);

            string androidVersion = "Unknown";
            string iosVersion = "Unknown";

            XmlNode androidNode =
                xmlDoc.SelectSingleNode("//androidPackages/androidPackage[contains(@spec,'appsflyer:unity-wrapper')]");
            if (androidNode?.Attributes["spec"] != null)
                androidVersion = androidNode.Attributes["spec"].Value.Split(':')[2];

            XmlNode iosNode = xmlDoc.SelectSingleNode("//iosPods/iosPod[@name='AppsFlyerFramework']");
            if (iosNode?.Attributes["version"] != null)
                iosVersion = iosNode.Attributes["version"].Value;

            return $"Android: {CleanVersion(androidVersion)}, iOS: {CleanVersion(iosVersion)}";
        }

        private static string GetFacebookVersion()
        {
            const string depPath = "Assets/FacebookSDK/Plugins/Editor/Dependencies.xml";
            if (!File.Exists(depPath))
                return "Không tìm thấy tệp: FacebookSDK Dependencies.xml. Kiểm tra lại cài đặt Facebook SDK.";

            XmlDocument xmlDoc = new XmlDocument();
            xmlDoc.Load(depPath);

            string androidVersion = "Unknown";
            string iosVersion = "Unknown";

            XmlNode androidNode =
                xmlDoc.SelectSingleNode("//androidPackages/androidPackage[contains(@spec,'facebook-core')]");
            if (androidNode?.Attributes["spec"] != null)
            {
                // spec dạng "com.facebook.android:facebook-core:[18.0.0,19)"
                var parts = androidNode.Attributes["spec"].Value.Split(':');
                if (parts.Length >= 3)
                    androidVersion = parts[2].Trim('[', '(', ']', ')').Split(',')[0];
            }

            XmlNode iosNode = xmlDoc.SelectSingleNode("//iosPods/iosPod[@name='FBSDKCoreKit']");
            if (iosNode?.Attributes["version"] != null)
                iosVersion = iosNode.Attributes["version"].Value.Trim('~', '>', ' ');

            return $"Android: {CleanVersion(androidVersion)}, iOS: {CleanVersion(iosVersion)}";
        }

        // ─── AdMob / provider info ───────────────────────────────────────────
        // In danh sach provider theo thu tu + TOAN BO ad unit AdMob.
        // Khong con khai niem "backfill rule": thu tu trong mang providers CHINH LA thu tu thu.
        private static void AppendAdsProviderInfo(StringBuilder info)
        {
            var ads = FGAdsConfigController.Raw;

            info.AppendLine("─".PadRight(63, '─'));
            info.AppendLine("ADS PROVIDERS");

            if (ads == null)
            {
                info.AppendLine("  (không có fg_ads_config.json)");
                info.AppendLine();
                return;
            }

            info.AppendLine($"  [Android] : {Join(ads.providers?.android)}");
            info.AppendLine($"  [iOS]     : {Join(ads.providers?.ios)}");

            if (ads.maxOnlyCountries != null && ads.maxOnlyCountries.Length > 0)
                info.AppendLine($"  max-only  : {Join(ads.maxOnlyCountries)}");

            info.AppendLine();
            info.AppendLine("─".PadRight(63, '─'));
            info.AppendLine("ADMOB AD UNITS");
            AppendTestAdsBanner(info);

            AppendAdmobUnits(info, "[Android]", ios: false);
            AppendAdmobUnits(info, "[iOS]", ios: true);
            AppendNative(info, ads.admob?.native);

            info.AppendLine();
        }

        /// <summary>
        /// Cảnh báo id bên dưới KHÔNG phải id trong file. <see cref="FGTestAdUnits"/> ghi đè id ngay
        /// lúc dựng <c>FGAdsRuntimeConfig</c>, mà <c>FGAdsConfigController.Raw</c> trả về **chính
        /// object đó** ⇒ mọi số in ra ở đây là id sẽ chạy thật. Đó là điều mình muốn (file build info
        /// phải nói đúng cái sắp ship), nhưng không nói ra thì người đọc tưởng config hỏng.
        /// </summary>
        private static void AppendTestAdsBanner(StringBuilder info)
        {
            if (GetSymbolState(FGTestAdsDefine.Symbol) != "true") return;

            info.AppendLine("  ***********************************************************");
            info.AppendLine("  *  FG_TEST_ADS = ON                                       *");
            info.AppendLine("  *  Ad unit AdMob bên dưới là TEST ID của Google, KHÔNG     *");
            info.AppendLine("  *  phải id trong fg_ads_config.json.                       *");
            info.AppendLine("  *  App id và MAX giữ nguyên. TẮT trước khi phát hành.      *");
            info.AppendLine("  ***********************************************************");
        }

        /// <summary>
        /// Cùng hình dạng với <see cref="AppendMaxUnits"/> — cố ý, để hai bảng đọc so được nhau.
        ///
        /// <para>Bản trước chỉ in interstitial + appOpen, tức <b>rewarded / banner / mrec biến mất</b>
        /// khỏi build info dù chúng vẫn chạy; và nó gộp <c>android ?? ios</c> làm một cột nên id iOS
        /// bị nuốt mất mỗi khi Android có id. Cả hai đều là loại sai làm người soát build tin nhầm.</para>
        /// </summary>
        private static void AppendAdmobUnits(StringBuilder info, string label, bool ios)
        {
            var ads = FGAdsConfigController.Raw;
            var admob = ads?.admob;

            info.AppendLine(label);
            if (admob == null)
            {
                info.AppendLine("  (không có khối admob)");
                return;
            }

            var f = ads.formats;

            AppendAdmobGroups(info, "Interstitial", admob.interstitial, f?.interstitial, ios);
            AppendAdmobGroups(info, "AppOpen", admob.appOpen, f?.appOpen, ios);

            SimpleRow("Rewarded", admob.rewarded, f?.rewarded);
            SimpleRow("Banner", admob.banner, f?.banner);
            SimpleRow("MRec", admob.mrec, f?.mrec);

            void SimpleRow(string name, FGSimpleUnit unit, FGFormatBehavior behavior)
            {
                var id = ios ? unit?.ios : unit?.android;
                if (string.IsNullOrEmpty(id)) id = "null";
                info.AppendLine($"  {name,-17}: {id} [{Enabled(behavior)}]");
            }
        }

        /// <summary>
        /// Format có chia group (interstitial / appOpen). Mỗi group một dòng, giữ nguyên thứ tự trong
        /// file — thứ tự đó có nghĩa: entry đầu là nơi lời gọi không truyền group, hoặc gõ sai group,
        /// rơi về. Không chú thích thêm vào dòng đó (user chốt): tab Ads của cửa sổ FGSDK đã đánh dấu,
        /// còn ở đây nó chỉ làm bảng khó dóng cột.
        /// </summary>
        private static void AppendAdmobGroups(StringBuilder info, string name, FGPositionEntry[] entries,
            FGFormatBehavior behavior, bool ios)
        {
            if (entries == null || entries.Length == 0)
            {
                info.AppendLine($"  {name,-17}: (không có group nào) [{Enabled(behavior)}]");
                return;
            }

            info.AppendLine($"  {name,-17}: {entries.Length} group [{Enabled(behavior)}]");

            foreach (var e in entries)
            {
                if (e == null) continue;
                var id = ios ? e.ios : e.android;
                if (string.IsNullOrEmpty(id)) id = "null";

                // Chỉ ghi chú no-reload khi group đang bật: group tắt thì chuyện nạp lại không bao
                // giờ xảy ra, in ra chỉ bắt người soát build loại trừ thêm một dòng.
                var note = !e.enabled ? " (tắt)" : "";
                if (e.enabled)
                {
                    if (e.autoLoad) note += " (nạp sẵn)";
                    if (!e.autoReloadAfterClose) note += " (không tự nạp lại)";
                }

                info.AppendLine($"      {Show(e.group),-24} {id}{note}");
            }
        }

        /// <summary>Native chỉ có Android — module này không có bản iOS, nên nó nằm ngoài 2 khối nền tảng.</summary>
        private static void AppendNative(StringBuilder info, FGNativeUnits native)
        {
            if (native == null) return;

            var behavior = FGAdsConfigController.Raw?.formats?.native;
            info.AppendLine($"[Native — Android only]  [{Enabled(behavior)}]");

            void Dump(string label, FGNativeEntry[] arr)
            {
                if (arr == null || arr.Length == 0)
                {
                    info.AppendLine($"  {label,-17}: (không có entry nào)");
                    return;
                }

                info.AppendLine($"  {label,-17}: {arr.Length} entry");
                foreach (var e in arr)
                {
                    if (e == null) continue;
                    var id = string.IsNullOrEmpty(e.id) ? "null" : e.id;
                    info.AppendLine($"      {Show(e.group),-24} {id}{(e.enabled ? "" : " (tắt)")}");
                    info.AppendLine($"      {"",-24} layout: {Show(e.layout)}");
                }
            }

            Dump("fullscreen", native.fullscreen);
            Dump("inline", native.inline);
        }

        private static string Enabled(FGFormatBehavior behavior) =>
            behavior?.enabled == true ? "ENABLED" : "DISABLED";

        private static string Join(string[] values) =>
            values == null || values.Length == 0 ? "(rỗng)" : string.Join(",", values);

        private static string Show(string value) =>
            string.IsNullOrWhiteSpace(value) ? "(rỗng)" : value;


        static string GetFileName()
        {
            var productName = PlayerSettings.productName;
            string initials = new string(Regex.Replace(productName, "[^a-zA-Z]", "").Where(char.IsUpper).ToArray());
            initials = string.IsNullOrEmpty(initials)
                ? productName.Substring(0, Mathf.Min(3, productName.Length)).ToUpper()
                : initials;

            return $"{initials}";
        }

        // Ad unit cua MAX theo tung nen tang. Doc tu fg_ads_config.json (khoi `max`), va co ENABLED
        // hay khong thi lay tu `formats.<format>.enabled` — id va hanh vi nam o hai cho khac nhau.
        private static void AppendMaxUnits(StringBuilder info, string label, bool ios)
        {
            info.AppendLine(label);

            var ads = FGAdsConfigController.Raw;
            if (ads?.max == null)
            {
                info.AppendLine("  (không có fg_ads_config.json)");
                return;
            }

            void Row(string name, FGSimpleUnit unit, FGFormatBehavior behavior)
            {
                var id = ios ? unit?.ios : unit?.android;
                if (string.IsNullOrEmpty(id)) id = "null";
                info.AppendLine($"  {name,-17}: {id} [{(behavior?.enabled == true ? "ENABLED" : "DISABLED")}]");
            }

            var f = ads.formats;
            Row("Interstitial", ads.max.interstitial, f?.interstitial);
            Row("Rewarded", ads.max.rewarded, f?.rewarded);
            Row("Banner", ads.max.banner, f?.banner);
            Row("AppOpen", ads.max.appOpen, f?.appOpen);
            Row("MRec", ads.max.mrec, f?.mrec);
        }

    }
}