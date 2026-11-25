using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace FunGlobalSDK.Public.Define.Editor
{
    [InitializeOnLoad]
    public static class FGSDKDependencyCatalog
    {
        private const string AssetPath = "Packages/com.funtap.global.sdk/Public/Editor/FGSDKDependencyCatalog.asset";

        #region ID Constants
        // module 
        //public const string ADS_MODULE_ID = "fgsdk_ads";
        //public const string ANALYTIC_MODULE_ID = "fgsdk_tracking";
        //public const string REMOTECONFIG_MODULE_ID = "fgsdk_remoteconfig";

        //third-party
        public const string APPSFLYER_ID = "appsflyer";
        public const string ADJUST_ID = "adjust";
        public const string FACEBOOK_ID = "facebook";
        public const string APPLOVIN_ID  = "applovin_max";
        public const string FIREBASE_ANALYTIC_ID  = "firebase_analytic";
        public const string FIREBASE_REMOTECONFIG_ID = "firebase_remoteconfig";
        public const string FIREBASE_CRASHLYTIC_ID = "firebase_crashlytic";
        public const string FIREBASE_MESSAGING_ID = "firebase_messaging";
        public const string ADMOB_ID  = "admob";
        public const string UNITYIAP_ID = "unity_iap";

        /// <summary>Module native advance — AAR AdMob Native Advanced, chỉ Android.</summary>
        public const string NATIVEADVANCE_ID = "nativeadvance";
        #endregion

        /// <summary>
        /// Registry riêng của Funtap. Phải có trong <c>Packages/manifest.json</c> thì UPM mới kéo
        /// được module <c>com.funtap.global.sdk.*</c> — xem <see cref="FGSDKScopedRegistry"/>.
        /// </summary>
        public const string FuntapRegistryUrl = "https://packages.funtapglobal.com";

        /// <summary>
        /// Scope của registry. Unity khớp scope theo RANH GIỚI DẤU CHẤM, nên chuỗi này bắt được
        /// <c>com.funtap.global.sdk.unity.*</c> nhưng KHÔNG bắt <c>com.funtap.global.sdk</c>.
        ///
        /// <para>Cố tình hẹp như vậy: <c>com.funtap.global.sdk</c> là package <b>embedded</b> nằm
        /// ngay trong <c>Packages/</c>. Để scope là <c>com.funtap</c> thì Unity đi hỏi registry về
        /// một package đã có sẵn trong project — thừa, và sinh lỗi resolve khó hiểu khi registry
        /// không có nó hoặc có bản khác.</para>
        /// </summary>
        public const string FuntapScope = "com.funtap.global.sdk.unity";

        private static FGSDKDependencyCatalogAsset _asset;

        static FGSDKDependencyCatalog()
        {
            // Ensure the catalog is loaded before any postprocessors fire.
            // EnsureLoaded creates an in-memory instance immediately and defers disk write.
            EnsureLoaded();           
        }

        public static FGSDKDependencyCatalogAsset Asset
        {
            get
            {
                if (_asset == null) EnsureLoaded();
                return _asset;
            }
        }

        public static IEnumerable<FGSDKDependencyDefinition> All         => Asset.All;
        public static IReadOnlyList<FGSDKDependencyDefinition> ThirdParties => Asset.ThirdParties;
        public static IReadOnlyList<FGSDKDependencyDefinition> Modules      => Asset.Modules;

        public static bool TryGet(string id, out FGSDKDependencyDefinition definition) =>
            Asset.TryGet(id, out definition);

        public static IEnumerable<string> GetWatchedPaths() => Asset.GetWatchedPaths();

        public static IEnumerable<string> GetAllDefinitions()
        {
            foreach (var def in All)
            {
                if (!string.IsNullOrWhiteSpace(def.DefineSymbol))
                    yield return def.DefineSymbol;
            }
        }

        /// <summary>Clears the in-memory cache so the next access reloads from disk.</summary>
        public static void InvalidateCache() => _asset = null;

        // ------------------------------------------------------------------

        private static void EnsureLoaded()
        {
            if (_asset != null) return;

            _asset = AssetDatabase.LoadAssetAtPath<FGSDKDependencyCatalogAsset>(AssetPath);
            if (_asset != null) return;

            // Asset not on disk yet Ã¢â‚¬â€ create an in-memory instance immediately so
            // callers (e.g. AssetPostprocessor) always get valid data.
            _asset = ScriptableObject.CreateInstance<FGSDKDependencyCatalogAsset>();
            _asset.SetEntries(BuildDefaults());

            // Defer the actual file write to avoid AssetDatabase calls during import.
            EditorApplication.delayCall += PersistToDisk;
        }

        private static void PersistToDisk()
        {
            EditorApplication.delayCall -= PersistToDisk;

            // Another code path may have already created the file.
            if (AssetDatabase.LoadAssetAtPath<FGSDKDependencyCatalogAsset>(AssetPath) != null)
                return;

            var dir = Path.GetDirectoryName(AssetPath);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                Directory.CreateDirectory(dir);

            AssetDatabase.CreateAsset(_asset, AssetPath);
            AssetDatabase.SaveAssets();
            Debug.Log($"[FGSDK] Dependency catalog created at {AssetPath}");
        }

        // ------------------------------------------------------------------

        private static FGSDKDependencyDefinition[] BuildDefaults()
        {
            return new[]
            {
                new FGSDKDependencyDefinition(
                    APPLOVIN_ID,
                    "AppLovin MAX",
                    "MAX mediation platform for mobile ads monetization.",
                    FGSDKDependencyKind.ThirdParty,
                    "APPLOVIN_MAX_ENABLE",
                    FGSDKInstallSource.UnityPackage,
                    null,
                    "https://download.funtapglobal.com/thirdparty-sdk/v0-0-2/FgSdk-v0.0.2-AppLovin-MAX-Unity-Plugin-8.6.0-Android-13.6.0-iOS-13.6.0.unitypackage",
                    "Assets/MaxSdk",
                    new[] { "MaxSdk", "MaxSdkBase", "MaxSdkCallbacks" },
                    requiredVersion: "8.6.0",
                    versionMember:   "MaxSdk:Version",
                    filePaths: new[] { "Assets/MaxSdk/Scripts/MaxSdk.cs" }),

                new FGSDKDependencyDefinition(
                    ADMOB_ID,
                    "Google AdMob",
                    "Google Mobile Ads SDK for banner, interstitial, and rewarded ads.",
                    FGSDKDependencyKind.ThirdParty,
                    "GOOGLE_MOBILE_ADS_ENABLE",
                    FGSDKInstallSource.UnityPackage,
                    null,
                    "https://download.funtapglobal.com/thirdparty-sdk/v0-0-2/FgSdk-v0.0.2-GoogleMobileAds-v11.0.0.unitypackage",
                    "Assets/GoogleMobileAds",
                    new[] { "GoogleMobileAds.Ump.Api.ConsentRequestParameters" },
                    requiredVersion: "11.0.0",
                    versionMember:   "GoogleMobileAds.Api.MobileAds:GetVersion",
                    filePaths: new[] { "Assets/GoogleMobileAds/GoogleMobileAds.dll" }),

                new FGSDKDependencyDefinition(
                    APPSFLYER_ID,
                    "AppsFlyer",
                    "Mobile attribution & marketing analytics platform.",
                    FGSDKDependencyKind.ThirdParty,
                    "APPSFLYER_SDK_ENABLE",
                    FGSDKInstallSource.UnityPackage,
                    null,
                    "https://download.funtapglobal.com/thirdparty-sdk/v0-0-2/FgSdk-v0.0.2-Appsflyer-unity-plugin-6.17.81.unitypackage",
                    "Assets/AppsFlyer",
                    new[] { "AppsFlyerSDK.AppsFlyer", "AppsFlyerSDK.IAppsFlyerConversionData" },
                    requiredVersion: "6.17.81",
                    versionMember:   "AppsFlyerSDK.AppsFlyer:kAppsFlyerPluginVersion",
                    filePaths: new[] { "Assets/AppsFlyer/AppsFlyer.cs" }),

                new FGSDKDependencyDefinition(
                    ADJUST_ID,
                    "Adjust",
                    "Mobile attribution & marketing analytics platform.",
                    FGSDKDependencyKind.ThirdParty,
                    "ADJUST_SDK_ENABLE",
                    FGSDKInstallSource.UnityPackage,
                    null,
                    "https://download.funtapglobal.com/thirdparty-sdk/v0-0-2/FgSdk-v0.0.2-Adjust_v5.5.1.unitypackage",
                    "Assets/Adjust",
                    new[] { "AdjustSdk.Adjust", "AdjustSdk.AdjustConfig", "AdjustSdk.AdjustUtils" },
                    requiredVersion: "5.5.1",
                    versionFilePath: "Assets/Adjust/package.json",
                    filePaths: new[] { "Assets/Adjust/Scripts/Adjust.cs" }),

                new FGSDKDependencyDefinition(
                    FACEBOOK_ID,
                    "Facebook SDK",
                    "Facebook analytics, login, and app events integration.",
                    FGSDKDependencyKind.ThirdParty,
                    "FACEBOOK_SDK_ENABLE",
                    FGSDKInstallSource.UnityPackage,
                    null,
                    "https://download.funtapglobal.com/thirdparty-sdk/v0-0-2/FgSdk-v0.0.2-Facebook-unity-sdk-18.0.0_ios-18.0.1.unitypackage",
                    "Assets/FacebookSDK",
                    new[] { "Facebook.Unity.FB", "Facebook.Unity.AccessToken" },
                    requiredVersion: "18.0.0",
                    versionMember:   "Facebook.Unity.FacebookSdkVersion:Build",
                    filePaths: new[] { "Assets/FacebookSDK/Plugins/Facebook.Unity.dll" }),

                new FGSDKDependencyDefinition(
                    FIREBASE_ANALYTIC_ID,
                    "Firebase Analytics",
                    "Firebase analytics.",
                    FGSDKDependencyKind.ThirdParty,
                    "FIREBASE_ANALYTIC_ENABLE",
                    FGSDKInstallSource.UnityPackage,
                    null,
                    "https://download.funtapglobal.com/thirdparty-sdk/v0-0-2/FgSdk-v0.0.2-FirebaseAnalytics-13.9.0.unitypackage",
                    "Assets/Firebase",
                    new[] { "Firebase.Analytics.FirebaseAnalytics" },
                    requiredVersion: "13.9.0",
                    versionMember:   "Firebase.VersionInfo:SdkVersion",
                    filePaths: new[] { "Assets/Firebase/Plugins/Firebase.Analytics.dll" }),

                new FGSDKDependencyDefinition(
                    FIREBASE_REMOTECONFIG_ID,
                    "Firebase Remote Config",
                    "Firebase remote config.",
                    FGSDKDependencyKind.ThirdParty,
                    "FIREBASE_REMOTECONFIG_ENABLE",
                    FGSDKInstallSource.UnityPackage,
                    null,
                    "https://download.funtapglobal.com/thirdparty-sdk/v0-0-2/FgSdk-v0.0.2-FirebaseRemoteConfig-13.9.0.unitypackage",
                    "Assets/Firebase",
                    new[] { "Firebase.RemoteConfig.FirebaseRemoteConfig" },
                    requiredVersion: "13.9.0",
                    versionMember:   "Firebase.VersionInfo:SdkVersion",
                    filePaths: new[] { "Assets/Firebase/Plugins/Firebase.RemoteConfig.dll" }),

                new FGSDKDependencyDefinition(
                    FIREBASE_CRASHLYTIC_ID,
                    "Firebase Crashlytic",
                    "Firebase crash reporting.",
                    FGSDKDependencyKind.ThirdParty,
                    "FIREBASE_CRASHLYTIC_ENABLE",
                    FGSDKInstallSource.UnityPackage,
                    null,
                    "https://download.funtapglobal.com/thirdparty-sdk/v0-0-2/FgSdk-v0.0.2-FirebaseCrashlytics-13.9.0.unitypackage",
                    "Assets/Firebase",
                    new[] { "Firebase.Crashlytics.FirebaseCrashlyticsFrame" },
                    requiredVersion: "13.9.0",
                    versionMember:   "Firebase.VersionInfo:SdkVersion",
                    filePaths: new[] { "Assets/Firebase/Plugins/Firebase.Crashlytics.dll" }),

                new FGSDKDependencyDefinition(
                    FIREBASE_MESSAGING_ID,
                    "Firebase Messaging",
                    "Firebase Messaging.",
                    FGSDKDependencyKind.ThirdParty,
                    "FIREBASE_MESSAGING_ENABLE",
                    FGSDKInstallSource.UnityPackage,
                    null,
                    "https://download.funtapglobal.com/thirdparty-sdk/v0-0-2/FgSdk-v0.0.2-FirebaseMessaging-13.9.0.unitypackage",
                    "Assets/Firebase",
                    new[] { "Firebase.Messaging.FirebaseMessage", "Firebase.Messaging.FirebaseMessaging" },
                    requiredVersion: "13.9.0",
                    versionMember:   "Firebase.VersionInfo:SdkVersion",
                    filePaths: new[] { "Assets/Firebase/Plugins/Firebase.Messaging.dll" }),

                new FGSDKDependencyDefinition(
                    UNITYIAP_ID,
                    "IAP Package",
                    "Unity In-app Purchase.",
                    FGSDKDependencyKind.ThirdParty,
                    "UNITY_IAP_ENABLE",
                    FGSDKInstallSource.UPM,
                    "com.unity.purchasing",
                    null,
                    null,
                    new[] { "UnityEngine.Purchasing.Product", "UnityEngine.Purchasing.StoreController", "UnityEngine.Purchasing.UnityIAPServices" },
                    requiredVersion: ">= 5.0.0"),

                // Module riêng, không phải third-party: nó là code của Funtap, đóng gói tách ra vì
                // AAR chỉ có Android và không phải game nào cũng dùng native.
                //
                // DefineSymbol để null: SDK gọi thẳng AAR bằng AndroidJavaClass nên KHÔNG có tham
                // chiếu assembly nào cần define để bật/tắt. Có mặt hay không được phát hiện qua
                // TypeNames bên dưới; khai thêm một symbol là hai nguồn sự thật cho cùng câu hỏi.
                new FGSDKDependencyDefinition(
                    NATIVEADVANCE_ID,
                    "FGSDK Native Advance",
                    "AdMob Native Advanced cho Android — native giữ toàn bộ UI + lifecycle của ad.",
                    FGSDKDependencyKind.Module,
                    null,
                    FGSDKInstallSource.UPM,
                    "com.funtap.global.sdk.unity.nativeadvance",
                    null,
                    null,
                    new[] { "Funtap.FGNative.FGNativeAds", "Funtap.FGNative.FGLayouts" })

            //     new FGSDKDependencyDefinition(
            //         ADS_MODULE_ID,
            //         "Ads Module",
            //         "FunGlobal SDK internal ads module.",
            //         FGSDKDependencyKind.Module,
            //         null,
            //         FGSDKInstallSource.UPM,
            //         "com.funtap.global.sdk.ads",
            //         null,
            //         null,
            //         new[] { "FunGlobalSDK.Ads.Main.FGAds", "FunGlobalSDK.Ads.Internal.FGAdsController" }),

            //     new FGSDKDependencyDefinition(
            //         ANALYTIC_MODULE_ID,
            //         "Analytic Module",
            //         "FunGlobal SDK internal analytic module.",
            //         FGSDKDependencyKind.Module,
            //         null,
            //         FGSDKInstallSource.UPM,
            //         "com.funtap.global.sdk.analytic",
            //         null,
            //         null,
            //         new[] { "FunGlobalSDK.Analytics.Tracking.Public.FGTracking", "FunGlobalSDK.Analytics.Internal.FGAnalyticsController" }),

            //     new FGSDKDependencyDefinition(
            //         REMOTECONFIG_MODULE_ID,
            //         "Remote Config Module",
            //         "FunGlobal SDK internal remote config module.",
            //         FGSDKDependencyKind.Module,
            //         null,
            //         FGSDKInstallSource.UPM,
            //         "com.funtap.global.sdk.remoteconfig",
            //         null,
            //         null,
            //         new[] { "FunGlobalSDK.Analytics.RemoteConfig.FGRemoteConfigFirebase" }),
            };
        }
    }
}
