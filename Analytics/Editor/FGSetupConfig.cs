using System;
using System.Collections.Generic;
using System.IO;
using System.Xml;
#if FACEBOOK_SDK_ENABLE
using Facebook.Unity.Settings;
#endif

#if APPLOVIN_MAX_ENABLE
using AppLovinMax.Scripts.IntegrationManager.Editor;
#endif

using FunGlobalSDK.Config;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace FunGlobalSDK.Analytics.Editor
{
    public class FGSetupConfig : EditorWindow
    {
        [MenuItem("FGSDK/Setting/Android Setting")]
        public static void AndroidSetting()
        {
            GenAndroidAllConfigs();
            ProcessAndroidManifest();
        }

        [MenuItem("FGSDK/Setting/iOS Setting")]
        public static void IOSSetting()
        {
            GeniOSAllConfigs();
        }

        #region Settings Analystic

        // KHÔNG cache static: LoadOrCreate() đọc thẳng disk mỗi lần → luôn lấy config mới nhất.
        // Trước đây cache static `config` gây stale: sau khi Fetch Config / sửa JSON, chạy
        // Android/iOS Setting vẫn apply giá trị CŨ từ lần load đầu (InvalidateCache không đụng tới nó).
        private static void GeniOSAllConfigs()
        {
            var config = FGConfigController.MainConfig;
            if (config == null)
            {
                Debug.LogError("[FGSetup] Không tìm thấy fg_main_config. Hãy setup config trước.");
                return;
            }
            GenerateConfigs(config, BuildTarget.iOS);
        }

        private static void GenAndroidAllConfigs()
        {
            var config = FGConfigController.MainConfig;
            if (config == null)
            {
                Debug.LogError("[FGSetup] Không tìm thấy fg_main_config. Hãy setup config trước.");
                return;
            }
            GenerateConfigs(config, BuildTarget.Android);
        }


        private static void GenerateConfigs(FGMainConfig platformConfig, BuildTarget target)
        {
            if (platformConfig == null)
            {
                return;
            }

            ConfigFacebook(platformConfig, target);
            ConfigApplovin(platformConfig, target);
            ConfigGoogleMobileAds(platformConfig, target);
        }

#if FACEBOOK_SDK_ENABLE
        private static void ConfigFacebook(FGMainConfig platformConfig, BuildTarget target)
        {
            if (string.IsNullOrEmpty(platformConfig.facebook?.appId) ||
                string.IsNullOrEmpty(platformConfig.facebook?.clientToken))
            {
                Debug.LogWarning(
                    "Facebook App ID or Client Token is missing in config. Please set them in Facebook > Edit Settings.");
                return;
            }

            var facebookSettings = FacebookSettings.Instance;
            if (facebookSettings == null)
            {
                Debug.LogError("FacebookSettings instance not found.");
                return;
            }

            UpdateSetting("Facebook App Name", platformConfig.facebook.appName,
                value => FacebookSettings.AppLabels = new List<string> { value });

            UpdateSetting("Facebook App ID", platformConfig.facebook.appId,
                value => FacebookSettings.AppIds = new List<string> { value });

            UpdateSetting("Facebook Client Token", platformConfig.facebook.clientToken,
                value => FacebookSettings.ClientTokens = new List<string> { value });

            FacebookSettings.AdvertiserIDCollectionEnabled = true;
        }
#else
         private static void ConfigFacebook(FGMainConfig platformConfig, BuildTarget target)
        {
            Debug.LogWarning("Facebook SDK not imported. Skipping Facebook configuration.");
        }
#endif

#if APPLOVIN_MAX_ENABLE
        private static void ConfigApplovin(FGMainConfig platformConfig, BuildTarget target)
        {
            var applovinSettings = AppLovinSettings.Instance;
            if (applovinSettings == null)
            {
                Debug.LogError("AppLovinSettings instance not found.");
                return;
            }

            // FIX: dùng platformConfig của ĐÚNG target (truyền vào), KHÔNG dùng
            // app — vì trong Editor app luôn = android nên chạy
            // "iOS Setting" sẽ ghi nhầm AdMob ID của Android vào iOS settings.
            var applovinConfig = AdsKeysFor(target);
            UpdateSetting("Applovin SDK Key", applovinConfig.sdkKey,
                value => applovinSettings.SdkKey = value);

            if (target == BuildTarget.iOS)
            {
                UpdateSetting("Applovin Google AdMob iOS ID", applovinConfig.admobAppId,
                    value => applovinSettings.AdMobIosAppId = value);
            }
            else if (target == BuildTarget.Android)
            {
                UpdateSetting("Applovin Google AdMob Android ID", applovinConfig.admobAppId,
                    value => applovinSettings.AdMobAndroidAppId = value);
            }

            applovinSettings.SaveAsync();

            ConfigureConsentFlow(platformConfig);
        }

        private static void ConfigureConsentFlow(FGMainConfig platformConfig)
        {
            var internalSettings = AppLovinInternalSettings.Instance;
            if (internalSettings == null)
            {
                Debug.LogError("AppLovinInternalSettings instance not found.");
                return;
            }

#if GOOGLE_MOBILE_ADS_ENABLE
            Debug.Log("Applovin Consent Flow Enabled set to false");
            internalSettings.ConsentFlowEnabled = false;
            internalSettings.Save();
#else
            Debug.Log("Applovin Consent Flow Enabled set to true");
            internalSettings.ConsentFlowEnabled = true;

            UpdateSetting("Applovin Consent Flow Privacy Policy URL", platformConfig.privacy?.privacyPolicyUrl,
                value => internalSettings.ConsentFlowPrivacyPolicyUrl = value);

            UpdateSetting("Applovin Consent Flow Terms of Service URL", platformConfig.privacy?.termsOfServiceUrl,
                value => internalSettings.ConsentFlowTermsOfServiceUrl = value);

            UpdateSetting("Applovin User Tracking Usage Description (En)", platformConfig.privacy?.trackingUsageDescription,
                value =>
                {
                    internalSettings.OverrideDefaultUserTrackingUsageDescriptions = true;
                    internalSettings.UserTrackingUsageDescriptionEn = value;
                    internalSettings.UserTrackingUsageLocalizationEnabled = false;
                });

            internalSettings.Save();
#endif
        }
#else
        private static void ConfigApplovin(FGMainConfig platformConfig, BuildTarget target)
        {
            Debug.LogWarning("AppLovin SDK not imported. Skipping AppLovin configuration.");
        }
#endif

#if GOOGLE_MOBILE_ADS_ENABLE
        private const string MobileAdsSettingsResDir = "Assets/GoogleMobileAds/Resources";
        private const string MobileAdsSettingsFile = "GoogleMobileAdsSettings";
        private const string MobileAdsSettingsFileExtension = ".asset";

        public static void ConfigGoogleMobileAds(FGMainConfig platformConfig, BuildTarget target)
        {
            // Load GoogleMobileAdsSettings.asset using AssetDatabase
            string assetPath = $"{MobileAdsSettingsResDir}/{MobileAdsSettingsFile}{MobileAdsSettingsFileExtension}";
            var googleMobileAdsSettings = AssetDatabase.LoadAssetAtPath<Object>(assetPath);
            if (googleMobileAdsSettings == null)
            {
                Debug.LogError(
                    $"GoogleMobileAdsSettings not found at {assetPath}. Please go to Assets > Google Mobile Ads > Settings... to create the file.");
                return;
            }

            // Use SerializedObject to access properties
            SerializedObject serializedSettings = new SerializedObject(googleMobileAdsSettings);
            if (serializedSettings == null)
            {
                Debug.LogError("Failed to create SerializedObject for GoogleMobileAdsSettings.");
                return;
            }

            // FIX: dùng platformConfig của ĐÚNG target (truyền vào), KHÔNG dùng app.
            var google_admob_app_id = AdsKeysFor(target).admobAppId;
            if (string.IsNullOrEmpty(google_admob_app_id))
            {
                Debug.LogWarning(
                    "Google Mobile Ads App ID is missing in config. Please set it in Google Mobile Ads > Edit Settings.");
                return;
            }

            // Update App ID based on platform
            if (target == BuildTarget.iOS)
            {
                SerializedProperty iosAppIdProp = serializedSettings.FindProperty("adMobIOSAppId");
                if (iosAppIdProp != null)
                {
                    UpdateSetting("Google Mobile Ads iOS App ID", google_admob_app_id,
                        value => iosAppIdProp.stringValue = value);
                }
                else
                {
                    Debug.LogWarning("Property adMobIOSAppId not found in GoogleMobileAdsSettings.");
                }
            }
            else if (target == BuildTarget.Android)
            {
                SerializedProperty androidAppIdProp = serializedSettings.FindProperty("adMobAndroidAppId");
                if (androidAppIdProp != null)
                {
                    UpdateSetting("Google Mobile Ads Android App ID", google_admob_app_id,
                        value => androidAppIdProp.stringValue = value);
                }
                else
                {
                    Debug.LogWarning("Property adMobAndroidAppId not found in GoogleMobileAdsSettings.");
                }
            }

            // Update additional settings
            SerializedProperty userTrackingProp = serializedSettings.FindProperty("userTrackingUsageDescription");
            if (userTrackingProp != null)
            {
                UpdateSetting("Google Mobile Ads User Tracking Usage Description",
                    platformConfig.privacy?.trackingUsageDescription,
                    value => userTrackingProp.stringValue = value);
            }

            SerializedProperty kotlinCoroutinesProp =
                serializedSettings.FindProperty("enableKotlinXCoroutinesPackagingOption");
            if (kotlinCoroutinesProp != null)
            {
                kotlinCoroutinesProp.boolValue = false;
            }

            SerializedProperty optimizeInitProp = serializedSettings.FindProperty("disableOptimizeInitialization");
            if (optimizeInitProp != null)
            {
                optimizeInitProp.boolValue = false;
            }

            SerializedProperty optimizeAdLoadingProp = serializedSettings.FindProperty("disableOptimizeAdLoading");
            if (optimizeAdLoadingProp != null)
            {
                optimizeAdLoadingProp.boolValue = false;
            }

            // Apply changes and save
            serializedSettings.ApplyModifiedProperties();
            EditorUtility.SetDirty(googleMobileAdsSettings);
            AssetDatabase.SaveAssets();

            // Debug.Log("Google Mobile Ads configuration completed.");
        }
#else
        private static void ConfigGoogleMobileAds(FGMainConfig platformConfig, BuildTarget target)
        {
            Debug.LogWarning("Google Mobile Ads SDK not imported. Skipping Google Mobile Ads configuration.");
        }
#endif

        private static void UpdateSetting(string settingName, string value, Action<string> setter)
        {
            if (string.IsNullOrEmpty(value)) return;

            setter(value);
            Debug.Log($"{settingName} updated. ({value})");
        }

        #endregion

        #region Manifest Helpers

        private static readonly string ManifestPath =
            Path.Combine(Application.dataPath, "Plugins/Android/AndroidManifest.xml");

        private const string AndroidNs = "http://schemas.android.com/apk/res/android";
        private const string SdkComment = "FGSDK_DEEPLINK";

        private static void ProcessAndroidManifest()
        {
            var config = FGConfigController.MainConfig;
            if (config == null)
            {
                Debug.LogError("[FGManifest] Không tìm thấy fg_main_config. Hãy setup config trước.");
                return;
            }

            // Lấy appKey từ cả 2 platform
            var androidKey = config.app?.appKey;
            var iosKey = config.app?.appKey;

            if (string.IsNullOrEmpty(androidKey))
            {
                Debug.LogWarning("[FGManifest] appKey của Android đang rỗng → bỏ qua.");
                return;
            }

            // scheme = "gl" + appKey  (ví dụ: "glacb123")
            string scheme = $"gl{androidKey}";

            EnsureManifestExists();

            var doc = new XmlDocument();
            doc.Load(ManifestPath);

            var nsManager = new XmlNamespaceManager(doc.NameTable);
            nsManager.AddNamespace("android", AndroidNs);

            // Tìm node <application>
            XmlNode applicationNode = doc.SelectSingleNode("/manifest/application");
            if (applicationNode == null)
            {
                Debug.LogError("[FGManifest] Không tìm thấy node <application> trong AndroidManifest.xml");
                return;
            }

            // Kiểm tra đã có chưa (tránh thêm trùng)
            if (HasDeepLinkFilter(doc, nsManager, scheme))
            {
                Debug.Log($"[FGManifest] ✅ DeepLink scheme '{scheme}' đã tồn tại trong Manifest. Không cần thêm lại.");
                return;
            }

            // Xóa block cũ nếu có (khi đổi appKey)
            RemoveExistingSdkDeepLinkBlock(applicationNode);

            // Thêm intent-filter mới
            AddDeepLinkIntentFilter(doc, applicationNode, scheme);

            doc.Save(ManifestPath);
            AssetDatabase.Refresh();

            Debug.Log($"[FGManifest] ✅ Đã thêm DeepLink intent-filter với scheme '{scheme}' vào AndroidManifest.xml");
        }

        private static void EnsureManifestExists()
        {
            string pluginsDir = Path.Combine(Application.dataPath, "Plugins/Android");
            if (!Directory.Exists(pluginsDir))
                Directory.CreateDirectory(pluginsDir);

            if (!File.Exists(ManifestPath))
            {
                // Tạo manifest tối thiểu
                string defaultManifest =
                    "<?xml version=\"1.0\" encoding=\"utf-8\"?>\n" +
                    "<manifest xmlns:android=\"http://schemas.android.com/apk/res/android\">\n" +
                    "    <application>\n" +
                    "        <activity android:name=\"com.unity3d.player.UnityPlayerActivity\"\n" +
                    "                  android:theme=\"@style/UnityThemeSelector\">\n" +
                    "            <intent-filter>\n" +
                    "                <action android:name=\"android.intent.action.MAIN\" />\n" +
                    "                <category android:name=\"android.intent.category.LAUNCHER\" />\n" +
                    "            </intent-filter>\n" +
                    "        </activity>\n" +
                    "    </application>\n" +
                    "</manifest>";

                File.WriteAllText(ManifestPath, defaultManifest);
                Debug.Log("[FGManifest] Đã tạo AndroidManifest.xml mặc định tại Plugins/Android/");
            }
        }

        // ─────────────────────────────────────────────
        // INTERNAL: Kiểm tra scheme đã có chưa
        // ─────────────────────────────────────────────
        private static bool HasDeepLinkFilter(XmlDocument doc, XmlNamespaceManager nsManager, string scheme)
        {
            // Tìm tất cả <data android:scheme="...">
            XmlNodeList dataNodes = doc.SelectNodes(
                $"//intent-filter/data[@android:scheme='{scheme}']", nsManager);
            return dataNodes != null && dataNodes.Count > 0;
        }

        // ─────────────────────────────────────────────
        // INTERNAL: Thêm intent-filter deeplink vào activity chính
        // ─────────────────────────────────────────────
        private static void AddDeepLinkIntentFilter(XmlDocument doc, XmlNode applicationNode, string scheme)
        {
            // Tìm activity chính (UnityPlayerActivity hoặc activity đầu tiên có MAIN intent)
            XmlNode targetActivity = FindMainActivity(doc, applicationNode);

            if (targetActivity == null)
            {
                Debug.LogError("[FGManifest] Không tìm thấy activity chính để thêm intent-filter.");
                return;
            }

            // Comment đánh dấu block của SDK
            XmlComment comment =
                doc.CreateComment($" {SdkComment} - Tự động tạo bởi FGSDK. Không sửa tay! Scheme: {scheme} ");
            targetActivity.AppendChild(comment);

            // <intent-filter>
            XmlElement intentFilter = doc.CreateElement("intent-filter");

            //   <action android:name="android.intent.action.VIEW" />
            XmlElement action = doc.CreateElement("action");
            action.SetAttribute("name", AndroidNs, "android.intent.action.VIEW");
            intentFilter.AppendChild(action);

            //   <category android:name="android.intent.category.DEFAULT" />
            XmlElement categoryDefault = doc.CreateElement("category");
            categoryDefault.SetAttribute("name", AndroidNs, "android.intent.category.DEFAULT");
            intentFilter.AppendChild(categoryDefault);

            //   <category android:name="android.intent.category.BROWSABLE" />
            XmlElement categoryBrowsable = doc.CreateElement("category");
            categoryBrowsable.SetAttribute("name", AndroidNs, "android.intent.category.BROWSABLE");
            intentFilter.AppendChild(categoryBrowsable);

            //   <data android:scheme="gl{appKey}" />
            XmlElement data = doc.CreateElement("data");
            data.SetAttribute("scheme", AndroidNs, scheme);
            intentFilter.AppendChild(data);

            targetActivity.AppendChild(intentFilter);
        }

        // ─────────────────────────────────────────────
        // INTERNAL: Tìm activity chính
        // ─────────────────────────────────────────────
        private static XmlNode FindMainActivity(XmlDocument doc, XmlNode applicationNode)
        {
            // Ưu tiên UnityPlayerActivity
            foreach (XmlNode child in applicationNode.ChildNodes)
            {
                if (child.Name != "activity") continue;
                XmlAttribute nameAttr = child.Attributes?["android:name"];
                if (nameAttr != null && nameAttr.Value.Contains("UnityPlayerActivity"))
                    return child;
            }

            // Fallback: activity có intent MAIN
            XmlNodeList activities = doc.SelectNodes("//activity");
            if (activities == null) return null;
            foreach (XmlNode activity in activities)
            {
                XmlNodeList actions = activity.SelectNodes(".//action[@android:name='android.intent.action.MAIN']",
                    CreateNsManager(doc));
                if (actions != null && actions.Count > 0)
                    return activity;
            }

            // Fallback cuối: activity đầu tiên
            return applicationNode.SelectSingleNode("activity");
        }

        // ─────────────────────────────────────────────
        // INTERNAL: Xóa block cũ của SDK
        // ─────────────────────────────────────────────
        private static int RemoveExistingSdkDeepLinkBlock(XmlNode applicationNode)
        {
            int count = 0;
            // Duyệt tất cả activity
            foreach (XmlNode activity in applicationNode.ChildNodes)
            {
                if (activity.Name != "activity") continue;

                var toRemove = new System.Collections.Generic.List<XmlNode>();

                XmlNode child = activity.FirstChild;
                while (child != null)
                {
                    XmlNode next = child.NextSibling;

                    // Comment đánh dấu SDK
                    if (child.NodeType == XmlNodeType.Comment &&
                        child.Value != null &&
                        child.Value.Contains(SdkComment))
                    {
                        toRemove.Add(child);
                        // intent-filter ngay sau comment cũng xóa
                        if (next != null && next.Name == "intent-filter")
                            toRemove.Add(next);
                    }

                    child = next;
                }

                foreach (var node in toRemove)
                {
                    activity.RemoveChild(node);
                    count++;
                }
            }

            return count;
        }

        private static XmlNamespaceManager CreateNsManager(XmlDocument doc)
        {
            var ns = new XmlNamespaceManager(doc.NameTable);
            ns.AddNamespace("android", AndroidNs);
            return ns;
        }

        #endregion

        /// <summary>
        /// Key SDK ads theo ĐÚNG build target. Đọc từ fg_ads_config.json — main config không còn giữ
        /// key ads nữa.
        ///
        /// <para>Phải theo target truyền vào, KHÔNG theo platform đang chọn trong Editor: chạy
        /// "iOS Setting" lúc Editor đang ở Android sẽ ghi nhầm id Android vào settings của iOS.</para>
        /// </summary>
        private static (string sdkKey, string admobAppId) AdsKeysFor(BuildTarget target)
        {
            var ads = FGAdsConfigController.Raw;
            if (ads == null) return (null, null);

            bool ios = target == BuildTarget.iOS;
            // maxSdkKey dung chung ca 2 nen tang; chi admobAppId moi tach theo target.
            return (ads.maxSdkKey,
                    ios ? ads.admobAppId?.ios : ads.admobAppId?.android);
        }

    }
}