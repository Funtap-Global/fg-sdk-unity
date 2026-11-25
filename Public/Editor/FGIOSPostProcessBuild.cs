using System.Collections.Generic;
using System.IO;
using FunGlobalSDK.Config;
using UnityEditor;
using UnityEditor.Callbacks;
using UnityEngine;

#if UNITY_IOS
using UnityEditor.iOS.Xcode;
#endif

namespace FunGlobalSDK.Public.Editor
{
    /// <summary>
    /// Post-process build script for iOS.
    /// Automatically modifies Info.plist and Xcode project after Unity build.
    ///
    /// Only contains settings NOT handled by 3rd-party SDKs (AppLovin MAX, Google AdMob, Facebook).
    /// Execution order: int.MaxValue (runs last).
    ///
    /// Already handled by 3rd-party SDKs (DO NOT add here):
    ///   - SKAdNetworkItems → AppLovin MAX (dynamic download) + Google AdMob (XML) + FGSDK (hardcoded fallback)
    ///   - GADApplicationIdentifier → Google AdMob + AppLovin MAX
    ///   - NSUserTrackingUsageDescription → AppLovin MAX (with localization) + Google AdMob
    ///   - ENABLE_BITCODE → Facebook SDK DisableBitcode.cs
    ///   - SWIFT_VERSION → AppLovin MAX
    ///   - ARCHS → Unity default (arm64)
    ///   - Version / Build number → Unity auto-sync from PlayerSettings
    ///
    /// Info.plist (FGSDK-specific):
    ///   - NSAppTransportSecurity (AllowArbitraryLoads)
    ///   - GADIsAdManagerApp (AdMob/MAX mediation)
    ///   - FirebaseAutomaticScreenReportingEnabled = false
    ///   - NSAdvertisingAttributionReportEndpoint (AppsFlyer or Adjust)
    ///   - ITSAppUsesNonExemptEncryption = false (export compliance)
    ///   - NSUserTrackingUsageDescription (fallback khi MAX + AdMob không xử lý)
    ///   - SKAdNetworkItems (152 IDs: AppLovin MAX + mediated networks, merge+dedup)
    ///   - CFBundleURLTypes: deep link, Facebook scheme
    ///   - LSApplicationQueriesSchemes (deep link outbound query)
    ///   - FacebookAppID, FacebookClientToken, FacebookDisplayName
    ///   - FacebookAutoLogAppEventsEnabled, FacebookAdvertiserIDCollectionEnabled
    ///
    /// Xcode Project:
    ///   - ALWAYS_EMBED_SWIFT_STANDARD_LIBRARIES = YES (main) / NO (framework+test)
    ///   - Frameworks: AppTrackingTransparency, AdServices, AdSupport,
    ///                 StoreKit, Security, CoreTelephony (weak), UserNotifications
    ///   - Linker flags: -ObjC, -lxml2
    ///   - Project capabilities: Push Notifications, Background Modes (conditional), IAP
    /// </summary>
    public static class FGIOSPostProcessBuild
    {
        [PostProcessBuild(int.MaxValue)]
        public static void OnPostProcessBuild(BuildTarget buildTarget, string buildPath)
        {
#if UNITY_IOS
            if (buildTarget != BuildTarget.iOS) return;

            var config = FGConfigController.MainConfig;
            if (config == null)
            {
                Debug.LogError("[FGSDK-iOS] fg_main_config.json not found");
                return;
            }
                
            ValidateFirebaseConfig(buildPath);
            ModifyInfoPlist(buildPath, config);
            ModifyXcodeProject(buildPath);
#endif
        }

#if UNITY_IOS
        // ─────────────────────────────────────────────────────────────────────
        //  Validation
        // ─────────────────────────────────────────────────────────────────────

        private static void ValidateFirebaseConfig(string buildPath)
        {
#if FIREBASE_ANALYTIC_ENABLE || FIREBASE_CRASHLYTIC_ENABLE || FIREBASE_MESSAGING_ENABLE
            string plistSrc = Path.Combine(buildPath, "GoogleService-Info.plist");
            if (!File.Exists(plistSrc))
            {
                Debug.LogWarning(
                    "[FGSDK-iOS] GoogleService-Info.plist not found in Xcode build. " +
                    "Firebase requires this file. Make sure it is placed under Assets/ " +
                    "and included in the build.");
            }
#endif
        }

        // ─────────────────────────────────────────────────────────────────────
        //  Info.plist
        // ─────────────────────────────────────────────────────────────────────

        private static void ModifyInfoPlist(string buildPath, FGMainConfig config)
        {
            string plistPath = Path.Combine(buildPath, "Info.plist");
            if (!File.Exists(plistPath))
            {
                Debug.LogError("[FGSDK-iOS] Không tìm thấy Info.plist tại: " + plistPath);
                return;
            }

            var plist = new PlistDocument();
            plist.ReadFromFile(plistPath);
            var root = plist.root;

            // ── NSAppTransportSecurity ──────────────────────────────────────
            var ats = root["NSAppTransportSecurity"] as PlistElementDict
                      ?? root.CreateDict("NSAppTransportSecurity");
            ats.SetBoolean("NSAllowsArbitraryLoads", true);
            ats.SetBoolean("NSAllowsArbitraryLoadsInWebContent", true);

            // ── GADIsAdManagerApp ──────────────────────────────────────────
            // Required when serving ads through Google Ad Manager or AppLovin MAX AdMob mediation.
            // GADApplicationIdentifier is handled by Google AdMob SDK and AppLovin MAX — not set here.
#if GOOGLE_MOBILE_ADS_ENABLE || APPLOVIN_MAX_ENABLE
            root.SetBoolean("GADIsAdManagerApp", true);
#endif

            // ── Firebase ───────────────────────────────────────────────────
#if FIREBASE_ANALYTIC_ENABLE || FIREBASE_CRASHLYTIC_ENABLE || FIREBASE_MESSAGING_ENABLE
            root.SetBoolean("FirebaseAutomaticScreenReportingEnabled", false);
            root.SetBoolean("FirebaseAppStoreReceiptURLCheckEnabled", false);
#endif

            // ── SKAdNetwork attribution endpoint ───────────────────────────
            // SKAdNetworkItems are handled by AppLovin MAX (dynamic download) and Google AdMob (XML).
            // We only set the attribution endpoint matching the SDK in use.
#if APPSFLYER_SDK_ENABLE
            root.SetString("NSAdvertisingAttributionReportEndpoint", "https://appsflyer-skadnetwork.com");
#elif ADJUST_SDK_ENABLE
            root.SetString("NSAdvertisingAttributionReportEndpoint", "https://adjust-skadnetwork.com");
#endif

            // ── Export compliance ──────────────────────────────────────────
            root.SetBoolean("ITSAppUsesNonExemptEncryption", false);

            // ── NSUserTrackingUsageDescription (fallback) ──────────────────
#if APPLOVIN_MAX_ENABLE || GOOGLE_MOBILE_ADS_ENABLE
            string attDescription = config.privacy?.trackingUsageDescription;
            if (!string.IsNullOrWhiteSpace(attDescription))
            {
                root.SetString("NSUserTrackingUsageDescription", attDescription);
            }
#endif

            // ── Deep link: LSApplicationQueriesSchemes ─────────────────────
            string appKey = config.app?.appKey;
            if (!string.IsNullOrWhiteSpace(appKey))
            {
                string scheme = $"gl{appKey}";
                var queriesSchemesEl = root["LSApplicationQueriesSchemes"] as PlistElementArray;
                if (queriesSchemesEl == null)
                    queriesSchemesEl = root.CreateArray("LSApplicationQueriesSchemes");

                bool schemeExists = false;
                foreach (var s in queriesSchemesEl.values)
                {
                    if (s is PlistElementString str && str.value == scheme)
                    { schemeExists = true; break; }
                }
                if (!schemeExists) queriesSchemesEl.AddString(scheme);
            }

            // ── URL Schemes (deep link inbound) ───────────────────────────
            if (!string.IsNullOrWhiteSpace(appKey))
            {
                string scheme = $"gl{appKey}";
                AddUrlScheme(root, scheme, "FGSDKDeepLink");
            }

            // ── Facebook URL Scheme & plist keys ──────────────────────────
#if FACEBOOK_SDK_ENABLE
            string fbAppId = config.facebook?.appId;
            if (!string.IsNullOrWhiteSpace(fbAppId))
            {
                AddUrlScheme(root, $"fb{fbAppId}", "FacebookSDK");
                root.SetString("FacebookAppID", fbAppId);

                var fbClientToken = config.facebook?.clientToken;
                if (!string.IsNullOrWhiteSpace(fbClientToken))
                    root.SetString("FacebookClientToken", fbClientToken);

                string fbDisplayName = config.facebook?.appName;
                if (!string.IsNullOrWhiteSpace(fbDisplayName))
                    root.SetString("FacebookDisplayName", fbDisplayName);
            }
#endif

            // ── SKAdNetworkItems ───────────────────────────────────────────
            AddSKAdNetworkItems(root);

            plist.WriteToFile(plistPath);
            Debug.Log("[FGSDK-iOS] Info.plist updated successfully.");
        }

        /// <summary>
        /// Thêm URL scheme vào CFBundleURLTypes trong Info.plist.
        /// </summary>
        private static void AddUrlScheme(PlistElementDict root, string scheme, string identifier)
        {
            var urlTypes = root["CFBundleURLTypes"] as PlistElementArray;
            if (urlTypes == null)
                urlTypes = root.CreateArray("CFBundleURLTypes");

            foreach (var item in urlTypes.values)
            {
                var dict = item as PlistElementDict;
                if (dict == null) continue;
                var schemesEl = dict["CFBundleURLSchemes"] as PlistElementArray;
                if (schemesEl == null) continue;
                foreach (var s in schemesEl.values)
                {
                    if (s is PlistElementString str && str.value == scheme)
                        return;
                }
            }

            var entry = urlTypes.AddDict();
            entry.SetString("CFBundleURLName", identifier);
            var schemes = entry.CreateArray("CFBundleURLSchemes");
            schemes.AddString(scheme);
        }

        // ─────────────────────────────────────────────────────────────────────
        //  SKAdNetwork IDs
        // ─────────────────────────────────────────────────────────────────────
        // AppLovin MAX + all mediated networks (152 IDs)
        //   Official source: https://skadnetwork-ids.applovin.com/v1/skadnetworkids.json
        //   AppLovin MAX and Google AdMob also add their own IDs at build time.
        //   This hardcoded list serves as a fallback guarantee.
        //   HashSet deduplication ensures no duplicates in the final plist.
        private static readonly string[] SKAdNetworkIds =
        {
            "22mmun2rn5.skadnetwork",
            "238da6jt44.skadnetwork",
            "24t9a8vw3c.skadnetwork",
            "24zw6aqk47.skadnetwork",
            "252b5q8x7y.skadnetwork",
            "275upjj5gd.skadnetwork",
            "294l99pt4k.skadnetwork",
            "2fnua5tdw4.skadnetwork",
            "2u9pt9hc89.skadnetwork",
            "32z4fx6l9h.skadnetwork",
            "3l6bd9hu43.skadnetwork",
            "3qcr597p9d.skadnetwork",
            "3qy4746246.skadnetwork",
            "3rd42ekr43.skadnetwork",
            "3sh42y64q3.skadnetwork",
            "424m5254lk.skadnetwork",
            "4468km3ulz.skadnetwork",
            "44jx6755aq.skadnetwork",
            "44n7hlldy6.skadnetwork",
            "47vhws6wlr.skadnetwork",
            "488r3q3dtq.skadnetwork",
            "4dzt52r2t5.skadnetwork",
            "4fzdc2evr5.skadnetwork",
            "4mn522wn87.skadnetwork",
            "4pfyvq9l8r.skadnetwork",
            "4w7y6s5ca2.skadnetwork",
            "523jb4fst2.skadnetwork",
            "52fl2v3hgk.skadnetwork",
            "54nzkqm89y.skadnetwork",
            "578prtvx9j.skadnetwork",
            "5a6flpkh64.skadnetwork",
            "5l3tpt7t6e.skadnetwork",
            "5lm9lj6jb7.skadnetwork",
            "5tjdwbrq8w.skadnetwork",
            "6964rsfnh4.skadnetwork",
            "6g9af3uyq4.skadnetwork",
            "6p4ks3rnbw.skadnetwork",
            "6v7lgmsu45.skadnetwork",
            "6xzpu9s2p8.skadnetwork",
            "737z793b9f.skadnetwork",
            "74b6s63p6l.skadnetwork",
            "79pbpufp6p.skadnetwork",
            "7fmhfwg9en.skadnetwork",
            "7rz58n8ntl.skadnetwork",
            "7ug5zh24hu.skadnetwork",
            "84993kbrcf.skadnetwork",
            "89z7zv988g.skadnetwork",
            "8c4e2ghe7u.skadnetwork",
            "8m87ys6875.skadnetwork",
            "8r8llnkz5a.skadnetwork",
            "8s468mfl3y.skadnetwork",
            "97r2b46745.skadnetwork",
            "9b89h5y424.skadnetwork",
            "9nlqeag3gk.skadnetwork",
            "9rd848q2bz.skadnetwork",
            "9t245vhmpl.skadnetwork",
            "9vvzujtq5s.skadnetwork",
            "9yg77x724h.skadnetwork",
            "a2p9lx4jpn.skadnetwork",
            "a7xqa6mtl2.skadnetwork",
            "a8cz6cu7e5.skadnetwork",
            "av6w8kgt66.skadnetwork",
            "b9bk5wbcq9.skadnetwork",
            "bxvub5ada5.skadnetwork",
            "c3frkrj4fj.skadnetwork",
            "c6k4g5qg8m.skadnetwork",
            "cg4yq2srnc.skadnetwork",
            "cj5566h2ga.skadnetwork",
            "cp8zw746q7.skadnetwork",
            "cs644xg564.skadnetwork",
            "cstr6suwn9.skadnetwork",
            "dbu4b84rxf.skadnetwork",
            "dkc879ngq3.skadnetwork",
            "dzg6xy7pwj.skadnetwork",
            "e5fvkxwrpn.skadnetwork",
            "ecpz2srf59.skadnetwork",
            "eh6m2bh4zr.skadnetwork",
            "ejvt5qm6ak.skadnetwork",
            "f38h382jlk.skadnetwork",
            "f73kdq92p3.skadnetwork",
            "f7s53z58qe.skadnetwork",
            "feyaarzu9v.skadnetwork",
            "g28c52eehv.skadnetwork",
            "g2y4y55b64.skadnetwork",
            "g6gcrrvk4p.skadnetwork",
            "ggvn48r87g.skadnetwork",
            "glqzh8vgby.skadnetwork",
            "gta8lk7p23.skadnetwork",
            "gta9lk7p23.skadnetwork",
            "hb56zgv37p.skadnetwork",
            "hdw39hrw9y.skadnetwork",
            "hs6bdukanm.skadnetwork",
            "k674qkevps.skadnetwork",
            "kbd757ywx3.skadnetwork",
            "kbmxgpxpgc.skadnetwork",
            "klf5c3l5u5.skadnetwork",
            "krvm3zuq6h.skadnetwork",
            "lr83yxwka7.skadnetwork",
            "ludvb6z3bs.skadnetwork",
            "m297p6643m.skadnetwork",
            "m5mvw97r93.skadnetwork",
            "m8dbw4sv7c.skadnetwork",
            "mj797d8u6f.skadnetwork",
            "mlmmfzh3r3.skadnetwork",
            "mls7yz5dvl.skadnetwork",
            "mp6xlyr22a.skadnetwork",
            "mqn7fxpca7.skadnetwork",
            "mtkv5xtk9e.skadnetwork",
            "n38lu8286q.skadnetwork",
            "n66cz3y3bx.skadnetwork",
            "n6fk4nfna4.skadnetwork",
            "n9x2a789qt.skadnetwork",
            "nzq8sh4pbs.skadnetwork",
            "p78axxw29g.skadnetwork",
            "ppxm28t8ap.skadnetwork",
            "prcb7njmu6.skadnetwork",
            "pwa73g5rt2.skadnetwork",
            "pwdxu55a5a.skadnetwork",
            "qqp299437r.skadnetwork",
            "qu637u8glc.skadnetwork",
            "r45fhb6rf7.skadnetwork",
            "rvh3l7un93.skadnetwork",
            "rx5hdcabgc.skadnetwork",
            "s39g8k73mm.skadnetwork",
            "s69wq72ugq.skadnetwork",
            "su67r6k2v3.skadnetwork",
            "t38b2kh725.skadnetwork",
            "tl55sbb4fm.skadnetwork",
            "u679fj5vs4.skadnetwork",
            "uw77j35x4d.skadnetwork",
            "v4nxqhlyqp.skadnetwork",
            "v72qych5uu.skadnetwork",
            "v79kvwwj4g.skadnetwork",
            "v9wttpbfk9.skadnetwork",
            "vcra2ehyfk.skadnetwork",
            "vhf287vqwu.skadnetwork",
            "vutu7akeur.skadnetwork",
            "w9q455wk68.skadnetwork",
            "wg4vff78zm.skadnetwork",
            "wzmmz9fp6w.skadnetwork",
            "x44k69ngh6.skadnetwork",
            "x5l83yy675.skadnetwork",
            "x8jxxk4ff5.skadnetwork",
            "x8uqf25wch.skadnetwork",
            "xga6mpmplv.skadnetwork",
            "xy9t38ct57.skadnetwork",
            "y45688jllp.skadnetwork",
            "y5ghdn5j9k.skadnetwork",
            "yclnxrl5pm.skadnetwork",
            "ydx93a7ass.skadnetwork",
            "zmvfpc5aq8.skadnetwork",
            "zq492l623r.skadnetwork",
        };

        private static void AddSKAdNetworkItems(PlistElementDict root)
        {
            var skAdArray = root["SKAdNetworkItems"] as PlistElementArray
                            ?? root.CreateArray("SKAdNetworkItems");

            var existing = new HashSet<string>(System.StringComparer.OrdinalIgnoreCase);
            foreach (var item in skAdArray.values)
            {
                if (item is PlistElementDict dict)
                {
                    var idEl = dict["SKAdNetworkIdentifier"];
                    if (idEl is PlistElementString str)
                        existing.Add(str.value);
                }
            }

            foreach (var networkId in SKAdNetworkIds)
            {
                if (existing.Contains(networkId)) continue;
                var entry = skAdArray.AddDict();
                entry.SetString("SKAdNetworkIdentifier", networkId);
            }
        }

        // ─────────────────────────────────────────────────────────────────────
        //  Xcode Project
        // ─────────────────────────────────────────────────────────────────────

        private static void ModifyXcodeProject(string buildPath)
        {
            string projectPath = PBXProject.GetPBXProjectPath(buildPath);
            if (!File.Exists(projectPath))
            {
                Debug.LogError("[FGSDK-iOS] project.pbxproj not found at: " + projectPath);
                return;
            }

            var pbxProject = new PBXProject();
            pbxProject.ReadFromFile(projectPath);

            string mainTarget      = pbxProject.GetUnityMainTargetGuid();
            string testTarget      = pbxProject.TargetGuidByName(PBXProject.GetUnityTestTargetName());
            string frameworkTarget = pbxProject.GetUnityFrameworkTargetGuid();
            string projectGuid      = pbxProject.ProjectGuid();
            // ── Swift standard library embedding ──────────────────────────
            // Main target must embed Swift libraries (YES) so the app bundle includes them.
            // Framework/test targets must NOT embed (NO) to avoid duplicate symbol crashes.
            // AppLovin MAX only sets main=YES if not already set; we enforce all three explicitly.
            pbxProject.SetBuildProperty(mainTarget,      "ALWAYS_EMBED_SWIFT_STANDARD_LIBRARIES", "YES");
            pbxProject.SetBuildProperty(testTarget,      "ALWAYS_EMBED_SWIFT_STANDARD_LIBRARIES", "NO");
            pbxProject.SetBuildProperty(frameworkTarget, "ALWAYS_EMBED_SWIFT_STANDARD_LIBRARIES", "NO");
            pbxProject.SetBuildProperty(projectGuid, "ALWAYS_EMBED_SWIFT_STANDARD_LIBRARIES", "NO");
            // ── Frameworks ────────────────────────────────────────────────
            pbxProject.AddFrameworkToProject(mainTarget, "AppTrackingTransparency.framework", false);
            pbxProject.AddFrameworkToProject(mainTarget, "AdServices.framework",              false);
            pbxProject.AddFrameworkToProject(mainTarget, "AdSupport.framework",               false);
            pbxProject.AddFrameworkToProject(mainTarget, "StoreKit.framework",                false);
            pbxProject.AddFrameworkToProject(mainTarget, "Security.framework",                false);
            pbxProject.AddFrameworkToProject(mainTarget, "CoreTelephony.framework",           true);  // deprecated iOS 16, weak link
            pbxProject.AddFrameworkToProject(mainTarget, "UserNotifications.framework",       false);

            // ── Linker Flags ──────────────────────────────────────────────
            AddLdFlagIfMissing(pbxProject, mainTarget,      "-ObjC");
            AddLdFlagIfMissing(pbxProject, frameworkTarget, "-ObjC");
            AddLdFlagIfMissing(pbxProject, mainTarget,      "-lxml2");
            AddLdFlagIfMissing(pbxProject, frameworkTarget, "-lxml2");

            pbxProject.WriteToFile(projectPath);

            // ── Project Capabilities ──────────────────────────────────────
            var capManager = new ProjectCapabilityManager(
                projectPath, "Unity-iPhone.entitlements", null, mainTarget);
#if FIREBASE_MESSAGING_ENABLE
            capManager.AddBackgroundModes(BackgroundModesOptions.RemoteNotifications);
            capManager.AddPushNotifications(false);
#endif
#if UNITY_IAP_ENABLE
            capManager.AddInAppPurchase();
#endif
            capManager.WriteToFile();

            Debug.Log("[FGSDK-iOS] Xcode project updated successfully.");
        }

        /// <summary>
        /// Thêm linker flag vào OTHER_LDFLAGS nếu chưa tồn tại.
        /// </summary>
        private static void AddLdFlagIfMissing(PBXProject project, string targetGuid, string flag)
        {
            var existing = project.GetBuildPropertyForAnyConfig(targetGuid, "OTHER_LDFLAGS");
            if (existing != null && existing.Contains(flag)) return;
            project.AddBuildProperty(targetGuid, "OTHER_LDFLAGS", flag);
        }
#endif
    }
}
