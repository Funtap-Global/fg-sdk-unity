using System.Collections.Generic;
using System.IO;
using FunGlobalSDK.IAP;
using UnityEditor;
using UnityEditorInternal;
using UnityEngine;

namespace FunGlobalSDK.Public.Editor
{
    /// <summary>
    /// Tab hiển thị và chỉnh sửa file iap_packs.json trong Assets/Resources/.
    /// </summary>
    internal class FGIAPConfigTab
    {
        private const string JsonFilePath = "Assets/Resources/iap_packs.json";

        private FGIAPConfig _config;
        private string _loadError;
        private bool _isDirty;

        private Vector2 _scrollPos;

        private bool _foldConsumable    = true;
        private bool _foldNonConsumable = true;
        private bool _foldSub           = true;

        // Unity-style reorderable lists (rebuilt mỗi khi load/tạo config mới)
        private ReorderableList _rlConsumable;
        private ReorderableList _rlNonConsumable;
        private ReorderableList _rlSub;

        // ─────────────────────────────────────────────────────────────────────
        internal void OnEnable() => LoadData();

        // ─────────────────────────────────────────────────────────────────────
        internal void OnGUI()
        {
            EditorGUILayout.Space(4);

            // ── Toolbar ──────────────────────────────────────────────────────
            EditorGUILayout.BeginHorizontal();
            EditorGUILayout.LabelField("IAP Config  (iap_packs.json)", EditorStyles.boldLabel);
            GUILayout.FlexibleSpace();

            if (GUILayout.Button("Reload", GUILayout.Width(64)))
            {
                LoadData();
                return;
            }

            if (GUILayout.Button("New Pack File", GUILayout.Width(96)))
                CreateNewConfig();

            GUI.enabled = _config != null && _isDirty;
            Color prevColor = GUI.backgroundColor;
            GUI.backgroundColor = _isDirty ? new Color(0.4f, 0.9f, 0.4f) : Color.white;
            if (GUILayout.Button("💾  Save", GUILayout.Width(80)))
                SaveData();
            GUI.backgroundColor = prevColor;
            GUI.enabled = true;

            EditorGUILayout.EndHorizontal();

            EditorGUILayout.Space(4);

            // ── Error / missing ──────────────────────────────────────────────
            if (_config == null)
            {
                if (!string.IsNullOrEmpty(_loadError))
                    EditorGUILayout.HelpBox(_loadError, MessageType.Warning);
                else
                    EditorGUILayout.HelpBox("Chưa có file iap_packs.json. Nhấn \"New Pack File\" để tạo mới.", MessageType.Info);
                return;
            }

            // ── Dirty notice ─────────────────────────────────────────────────
            if (_isDirty)
                EditorGUILayout.HelpBox("Có thay đổi chưa được lưu. Nhấn 💾 Save để lưu.", MessageType.Warning);

            _scrollPos = EditorGUILayout.BeginScrollView(_scrollPos);

            // ── Consumable ───────────────────────────────────────────────────
            _foldConsumable = EditorGUILayout.BeginFoldoutHeaderGroup(_foldConsumable, "Consumable Packs");
            if (_foldConsumable)
                _rlConsumable?.DoLayoutList();
            EditorGUILayout.EndFoldoutHeaderGroup();

            EditorGUILayout.Space(4);

            // ── Non-Consumable ───────────────────────────────────────────────
            _foldNonConsumable = EditorGUILayout.BeginFoldoutHeaderGroup(_foldNonConsumable, "Non-Consumable Packs");
            if (_foldNonConsumable)
                _rlNonConsumable?.DoLayoutList();
            EditorGUILayout.EndFoldoutHeaderGroup();

            EditorGUILayout.Space(4);

            // ── Subscription ─────────────────────────────────────────────────
            _foldSub = EditorGUILayout.BeginFoldoutHeaderGroup(_foldSub, "Subscription Packs");
            if (_foldSub)
                _rlSub?.DoLayoutList();
            EditorGUILayout.EndFoldoutHeaderGroup();

            EditorGUILayout.EndScrollView();
        }

        // ─────────────────────────────────────────────────────────────────────
        // Tạo lại các ReorderableList bám vào list trong _config hiện tại.
        private void BuildLists()
        {
            if (_config == null)
            {
                _rlConsumable = _rlNonConsumable = _rlSub = null;
                return;
            }

            _rlConsumable    = CreateList(_config.ConsumablePack);
            _rlNonConsumable = CreateList(_config.NonConsumablePack);
            _rlSub           = CreateList(_config.SubscriptionPack);
        }

        private ReorderableList CreateList(List<string> data)
        {
            var rl = new ReorderableList(data, typeof(string),
                draggable: true, displayHeader: false, displayAddButton: true, displayRemoveButton: true);

            rl.elementHeight = EditorGUIUtility.singleLineHeight + 6;

            rl.drawElementCallback = (rect, index, isActive, isFocused) =>
            {
                if (index < 0 || index >= data.Count) return;
                rect.y += 3;
                rect.height = EditorGUIUtility.singleLineHeight;

                EditorGUI.BeginChangeCheck();
                string newVal = EditorGUI.TextField(rect, data[index]);
                if (EditorGUI.EndChangeCheck())
                {
                    data[index] = newVal;
                    _isDirty = true;
                }
            };

            rl.onAddCallback = list =>
            {
                data.Add("");
                _isDirty = true;
            };

            rl.onRemoveCallback = list =>
            {
                ReorderableList.defaultBehaviours.DoRemoveButton(list);
                _isDirty = true;
            };

            rl.onReorderCallback = list => _isDirty = true;

            return rl;
        }

        // ─────────────────────────────────────────────────────────────────────
        private void LoadData()
        {
            _config    = null;
            _loadError = null;
            _isDirty   = false;

            if (!File.Exists(JsonFilePath))
            {
                _loadError = $"Không tìm thấy file:\n{JsonFilePath}\nNhấn \"New Pack File\" để tạo mới.";
                return;
            }

            try
            {
                string json = File.ReadAllText(JsonFilePath);
                _config = JsonUtility.FromJson<FGIAPConfig>(json);
                if (_config == null)
                    _loadError = "Parse JSON thất bại. Kiểm tra lại nội dung file.";
            }
            catch (System.Exception e)
            {
                _loadError = $"Lỗi đọc file: {e.Message}";
            }

            BuildLists();
        }

        // ─────────────────────────────────────────────────────────────────────
        private void SaveData()
        {
            if (_config == null) return;

            try
            {
                string json = JsonUtility.ToJson(_config, true);
                string folder = Path.GetDirectoryName(JsonFilePath);
                if (!Directory.Exists(folder)) Directory.CreateDirectory(folder);
                File.WriteAllText(JsonFilePath, json);
                AssetDatabase.Refresh();
                _isDirty = false;
                EditorUtility.DisplayDialog("Đã lưu", $"iap_packs.json đã được lưu tại:\n{JsonFilePath}", "OK");
            }
            catch (System.Exception e)
            {
                EditorUtility.DisplayDialog("Lỗi lưu", e.Message, "OK");
            }
        }

        // ─────────────────────────────────────────────────────────────────────
        private void CreateNewConfig()
        {
            if (File.Exists(JsonFilePath))
            {
                bool overwrite = EditorUtility.DisplayDialog(
                    "File đã tồn tại",
                    $"File {JsonFilePath} đã tồn tại. Bạn có muốn tạo mới (ghi đè) không?",
                    "Ghi đè", "Huỷ");
                if (!overwrite) return;
            }

            _config  = new FGIAPConfig();
            BuildLists();
            _isDirty = true;
            SaveData();
        }
    }
}


