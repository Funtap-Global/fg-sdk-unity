#if APPSFLYER_SDK_ENABLE
using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.Build;

namespace FunGlobalSDK.Analytics.Editor
{
    public static class FGAppsflyerDefineUtility
    {
        public const string APPSFLYER_CONNECTOR_SANDBOX = "APPSFLYER_CONNECTOR_SANDBOX";

        private const string MENU_CONNECTOR_SANBOX = "FGSDK/APPSFLYER_CONNECTOR_SANDBOX";

        // Menu "FGSDK/Enable Test Device" BỎ ở 4.0.0. Nó bật/tắt symbol USE_TEST_DEVICE, mà symbol
        // đó chỉ còn một chỗ đọc: khối #if trong FGConsentManager nhồi TestDeviceHashedIds cho UMP.
        //
        // Một nút bấm đổi scripting define là thứ tự nó bật đúng lúc build release, và không có gì
        // trong git nói ai bật. Cần thì đặt tay ở Player Settings — chậm hơn vài giây, đổi lại nó
        // nằm trong ProjectSettings.asset và diff nhìn thấy được.

        [MenuItem(MENU_CONNECTOR_SANBOX, false, 2)]
        public static void ToggleConnectorSanbox()
        {
            bool current = HasDefine(APPSFLYER_CONNECTOR_SANDBOX);
            SetDefine(APPSFLYER_CONNECTOR_SANDBOX, !current);
            Menu.SetChecked(MENU_CONNECTOR_SANBOX, !current);
        }

        [MenuItem(MENU_CONNECTOR_SANBOX, true)]
        public static bool ValidateConnectorSanbox()
        {
            Menu.SetChecked(MENU_CONNECTOR_SANBOX, HasDefine(APPSFLYER_CONNECTOR_SANDBOX));
            return true;
        }

        private static bool HasDefine(string define)
        {
            var buildTarget = NamedBuildTarget.FromBuildTargetGroup(
                EditorUserBuildSettings.selectedBuildTargetGroup);
            return PlayerSettings.GetScriptingDefineSymbols(buildTarget)
                .Split(';')
                .Any(x => x.Trim() == define);
        }

        public static void SetConnectorDefines(bool enabled)
        {
            SetDefine(APPSFLYER_CONNECTOR_SANDBOX, enabled);

            string state = enabled ? "enabled" : "disabled";
            UnityEngine.Debug.Log($"[FGSDK] AppsFlyer connector defines are {state}.");
        }

        private static void SetDefine(string define, bool enabled)
        {
            var buildTarget = NamedBuildTarget.FromBuildTargetGroup(
                EditorUserBuildSettings.selectedBuildTargetGroup);

            var defines = new HashSet<string>(
                PlayerSettings.GetScriptingDefineSymbols(buildTarget)
                    .Split(';')
                    .Select(x => x.Trim())
                    .Where(x => !string.IsNullOrEmpty(x)),
                StringComparer.Ordinal);

            if (enabled)
                defines.Add(define);
            else
                defines.Remove(define);

            PlayerSettings.SetScriptingDefineSymbols(
                buildTarget,
                string.Join(";", defines.OrderBy(x => x, StringComparer.Ordinal)));
        }
    }
}
#endif