using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.Build;
using UnityEngine;

namespace FunGlobalSDK.Public.Define.Editor
{
    // Bat/tat symbol DISABLE_SDK_DEBUGGER tu menu FGSDK.
    // Symbol nay khong nam trong FGSDKDependencyCatalog nen FGSDKDefineSymbolSync khong xoa no:
    // Sync() dung currentDefines lam diem xuat phat va chi them/bo cac symbol trong catalog.
    public static class FGSDKDebuggerToggle
    {
        public const string Symbol = "DISABLE_SDK_DEBUGGER";

        private const string MenuPath = "FGSDK/Setting/Tắt log SDK (DISABLE_SDK_DEBUGGER)";

        private static readonly NamedBuildTarget[] Targets =
        {
            NamedBuildTarget.Android,
            NamedBuildTarget.iOS,
            NamedBuildTarget.Standalone,
        };

        public static bool IsEnabled => GetDefines(NamedBuildTarget.Android).Contains(Symbol);

        [MenuItem(MenuPath, priority = 20)]
        private static void Toggle() => SetEnabled(!IsEnabled);

        [MenuItem(MenuPath, true)]
        private static bool ToggleValidate()
        {
            Menu.SetChecked(MenuPath, IsEnabled);
            return true;
        }

        public static void SetEnabled(bool enabled)
        {
            var touched = new List<string>();

            foreach (var target in Targets)
            {
                var defines = GetDefines(target);
                bool changed = enabled ? defines.Add(Symbol) : defines.Remove(Symbol);
                if (!changed) continue;

                PlayerSettings.SetScriptingDefineSymbols(
                    target,
                    string.Join(";", defines.OrderBy(x => x, StringComparer.Ordinal)));

                touched.Add(target.TargetName);
            }

            if (touched.Count == 0)
            {
                Debug.Log($"[FGSDK] {Symbol} đã ở trạng thái {(enabled ? "ON" : "OFF")} — không đổi gì.");
                return;
            }

            Debug.Log(enabled
                ? $"[FGSDK] {Symbol} = ON ({string.Join(", ", touched)}) — log của FGSDK và AppLovin đã tắt."
                : $"[FGSDK] {Symbol} = OFF ({string.Join(", ", touched)}) — log đã bật lại.");
        }

        private static HashSet<string> GetDefines(NamedBuildTarget target)
        {
            return new HashSet<string>(
                PlayerSettings.GetScriptingDefineSymbols(target)
                    .Split(';')
                    .Select(x => x.Trim())
                    .Where(x => !string.IsNullOrEmpty(x)),
                StringComparer.Ordinal);
        }
    }
}
