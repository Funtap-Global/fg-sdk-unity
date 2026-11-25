using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.Build;
using UnityEngine;

namespace FunGlobalSDK.Public.Define.Editor
{
    /// <summary>
    /// Bật/tắt symbol <c>FG_TEST_ADS</c> — công tắc "dùng ad TEST của AdMob".
    /// Xem <c>FGTestAdUnits</c> cho phần runtime và lý do chọn symbol thay vì field trong JSON.
    ///
    /// <para>Khác <c>FGAdsDefineSync</c> ở một điểm quan trọng: symbol kia được <b>suy ra</b> từ
    /// config nên có thể tự sync; symbol này là <b>ý định của người đang ngồi máy</b>, không suy ra
    /// từ đâu được, nên chỉ đổi khi có người bấm. Đừng thêm auto-sync cho nó — thứ tự tự bật/tắt
    /// được là thứ sẽ tự bật đúng lúc build release.</para>
    /// </summary>
    public static class FGTestAdsDefine
    {
        public const string Symbol = "FG_TEST_ADS";

        /// <summary>
        /// Trạng thái của **build target đang chọn**, không phải của cả project. Symbol trong Unity
        /// là per-platform: bật ở Android rồi đổi sang iOS là nó tắt. Mọi hàm ở đây dùng chung một
        /// target để đọc và ghi không lệch nhau.
        /// </summary>
        public static bool IsEnabled => Read().Contains(Symbol);

        public static void Set(bool enable)
        {
            var defines = Read();
            bool changed = enable ? defines.Add(Symbol) : defines.Remove(Symbol);
            if (!changed) return;

            PlayerSettings.SetScriptingDefineSymbols(
                Target(),
                string.Join(";", defines.OrderBy(x => x, StringComparer.Ordinal)));

            Debug.LogWarning(enable
                ? $"[FGSDK] {Symbol} BẬT — ad unit AdMob sẽ chạy bằng test id của Google " +
                  "(app id và MAX giữ nguyên). Nhớ tắt trước khi build phát hành."
                : $"[FGSDK] {Symbol} tắt — ad unit AdMob trở lại id thật trong fg_ads_config.json.");
        }

        public static void Toggle() => Set(!IsEnabled);

        private static NamedBuildTarget Target() =>
            NamedBuildTarget.FromBuildTargetGroup(EditorUserBuildSettings.selectedBuildTargetGroup);

        private static HashSet<string> Read()
        {
            var raw = PlayerSettings.GetScriptingDefineSymbols(Target());
            return new HashSet<string>(
                raw.Split(';').Select(s => s.Trim()).Where(s => !string.IsNullOrEmpty(s)),
                StringComparer.Ordinal);
        }
    }
}
