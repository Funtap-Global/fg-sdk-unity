using FunGlobalSDK.Config;
using UnityEditor;
using UnityEngine;

namespace FunGlobalSDK.Public.Editor
{
    public class FGSDKManagerWindow : EditorWindow
    {
        private FGMainConfig config;

        private readonly string[] _tabLabels = { "General", "Ads Config", "IAP Config" };
        private int _selectedTab;

        private readonly FGGeneralConfigTab  _generalTab  = new FGGeneralConfigTab();
        private readonly FGAdsConfigTab      _adsConfig   = new FGAdsConfigTab();
        private readonly FGIAPConfigTab      _iapConfig   = new FGIAPConfigTab();

        [MenuItem("FGSDK/FGSDK Manager", priority =0)]
        public static void Open()
        {
            GetWindow<FGSDKManagerWindow>("FGSDK Manager");
        }
        

        private void OnEnable()
        {
            config = FGConfigController.MainConfig;
            _iapConfig.OnEnable();
        }

        private void OnFocus()
        {
            // Reload config in case fg_main_config.json was added or changed
            // while the window was in the background.
            FGConfigController.InvalidateCache();
            config = FGConfigController.MainConfig;
        }

        private void OnGUI()
        {
            EditorGUILayout.Space();
            EditorGUILayout.LabelField("FGSDK Manager", EditorStyles.boldLabel);
            EditorGUILayout.Space();

            if (config == null)
            {
                EditorGUILayout.HelpBox(
                    "Config file not found.\nPlease add fg_main_config.json to Assets/Resources/",
                    MessageType.Warning);
                return;
            }

            _selectedTab = GUILayout.Toolbar(_selectedTab, _tabLabels);
            EditorGUILayout.Space();

            switch (_selectedTab)
            {
                case 0: _generalTab.OnGUI();                        break;
                case 1: _adsConfig.OnGUI();                         break;
                case 2: _iapConfig.OnGUI();                         break;
            }

        }
    }
}