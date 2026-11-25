using System.IO;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEngine;

namespace FunGlobalSDK.Public.Define.Editor
{
    /// <summary>
    /// Bảo đảm <c>Packages/manifest.json</c> có scoped registry của Funtap trước khi UPM đi kéo
    /// module <c>com.funtap.global.sdk.*</c>.
    ///
    /// <para>Thiếu nó thì <c>Client.Add</c> thất bại với thông báo "package not found" — không nói
    /// gì về registry, nên người dùng sẽ đi tìm sai chỗ.</para>
    ///
    /// <para><b>4.0.0 bỏ hai menu <c>FGSDK/Install Native Advance module</c> và
    /// <c>FGSDK/Config/Add Funtap scoped registry</c>.</b> Cả hai sửa <c>Packages/manifest.json</c>
    /// — file mà người cài đọc và sửa tay thường xuyên, và là file duy nhất nói project đang dùng
    /// package gì. Một nút bấm sửa nó sau lưng thì diff trong git không giải thích được ai sửa và vì
    /// sao. Giờ khai tay 2 dòng, tường minh và soát được.</para>
    ///
    /// <para><see cref="EnsureRegistry"/> GIỮ LẠI: <c>FGSDKInstaller</c> gọi nó trong luồng cài
    /// package, ở đó việc sửa manifest là hệ quả trực tiếp của một lệnh cài mà người dùng vừa bấm.</para>
    /// </summary>
    public static class FGSDKScopedRegistry
    {
        private const string ManifestPath = "Packages/manifest.json";

        /// <summary>
        /// Thêm registry nếu chưa có. Trả về true khi manifest bị sửa (gọi phải tự
        /// <c>Client.Resolve()</c> hoặc để Unity tự reload).
        ///
        /// <para>Sửa bằng thao tác chuỗi thay vì parse/serialize lại cả manifest: JsonUtility không
        /// giữ được thứ tự và comment, mà manifest là file người dùng đọc và sửa tay thường xuyên —
        /// ghi đè nguyên file là cách nhanh nhất để làm hỏng project của họ.</para>
        /// </summary>
        public static bool EnsureRegistry()
        {
            if (!File.Exists(ManifestPath))
            {
                Debug.LogError($"[FGSDK] Không tìm thấy {ManifestPath}.");
                return false;
            }

            var text = File.ReadAllText(ManifestPath);

            if (text.Contains(FGSDKDependencyCatalog.FuntapRegistryUrl))
                return false;

            var entry =
                "  \"scopedRegistries\": [\n" +
                "    {\n" +
                "      \"name\": \"Funtap\",\n" +
                $"      \"url\": \"{FGSDKDependencyCatalog.FuntapRegistryUrl}\",\n" +
                $"      \"scopes\": [\"{FGSDKDependencyCatalog.FuntapScope}\"]\n" +
                "    }\n" +
                "  ],\n";

            if (text.Contains("\"scopedRegistries\""))
            {
                // Đã có mảng scopedRegistries của registry khác — chèn thêm phần tử vào đầu mảng.
                var m = Regex.Match(text, "\"scopedRegistries\"\\s*:\\s*\\[");
                if (!m.Success)
                {
                    Debug.LogError("[FGSDK] manifest.json có scopedRegistries nhưng không parse được — thêm tay:\n" + entry);
                    return false;
                }

                var insertAt = m.Index + m.Length;

                // Mảng rỗng (`"scopedRegistries": []`) thì KHÔNG được thêm dấu phẩy — chèn kèm phẩy
                // vào mảng rỗng ra `},]`, JSON hỏng và UPM từ chối cả file. Ngó ký tự có nghĩa đầu
                // tiên sau dấu '[' để biết mảng có phần tử nào không.
                var probe = insertAt;
                while (probe < text.Length && char.IsWhiteSpace(text[probe])) probe++;
                bool arrayIsEmpty = probe < text.Length && text[probe] == ']';

                var element =
                    "\n    {\n" +
                    "      \"name\": \"Funtap\",\n" +
                    $"      \"url\": \"{FGSDKDependencyCatalog.FuntapRegistryUrl}\",\n" +
                    $"      \"scopes\": [\"{FGSDKDependencyCatalog.FuntapScope}\"]\n" +
                    "    }" + (arrayIsEmpty ? "\n  " : ",");

                text = text.Insert(insertAt, element);
            }
            else
            {
                // Chưa có — chèn ngay sau dấu { mở đầu file.
                var brace = text.IndexOf('{');
                if (brace < 0)
                {
                    Debug.LogError("[FGSDK] manifest.json không hợp lệ.");
                    return false;
                }

                text = text.Insert(brace + 1, "\n" + entry);
            }

            File.WriteAllText(ManifestPath, text);
            AssetDatabase.Refresh();
            Debug.Log($"[FGSDK] Đã thêm scoped registry '{FGSDKDependencyCatalog.FuntapRegistryUrl}' vào manifest.json.");
            return true;
        }

    }
}
