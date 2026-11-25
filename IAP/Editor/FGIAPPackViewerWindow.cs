// using System.Collections.Generic;
// using System.IO;
// using UnityEditor;
// using UnityEngine;
//
// namespace FunGlobalSDK.IAP.Editor
// {
//     /// <summary>
//     /// Editor Window hiển thị toàn bộ IAP Pack từ file iap_packs.json trong Resources.
//     /// Mở bằng: FGSDK → IAP → View IAP Packs
//     /// </summary>
//     public class FGIAPPackViewerWindow : EditorWindow
//     {
//         // ─── Data ─────────────────────────────────────────────────────────────
//         private FGIAPConfig _config;
//         private string _loadError;
//
//         // ─── UI State ─────────────────────────────────────────────────────────
//         private Vector2 _scrollPos;
//         private bool _foldConsumable   = true;
//         private bool _foldNonConsumable = true;
//         private bool _foldSubscription  = true;
//
//         // Category foldout per pack index
//         private readonly Dictionary<string, bool> _packFoldouts = new Dictionary<string, bool>();
//
//         // ─── Styles (lazy init) ────────────────────────────────────────────────
//         private GUIStyle _headerStyle;
//         private GUIStyle _packTitleStyle;
//         private GUIStyle _tagStyle;
//         private GUIStyle _rewardStyle;
//         private bool _stylesInitialized;
//
//         // ─── Colors ────────────────────────────────────────────────────────────
//         private static readonly Color ConsumableColor   = new Color(0.25f, 0.65f, 0.95f, 1f);
//         private static readonly Color NonConsumableColor = new Color(0.35f, 0.85f, 0.55f, 1f);
//         private static readonly Color SubscriptionColor  = new Color(0.95f, 0.75f, 0.25f, 1f);
//         private static readonly Color RewardBg           = new Color(0.18f, 0.18f, 0.18f, 1f);
//
//         // ─── Constants ─────────────────────────────────────────────────────────
//         private const string JsonFilePath = "Assets/Resources/iap_packs.json";
//
//         // ══════════════════════════════════════════════════════════════════════
//         [MenuItem("FGSDK/IAP/View IAP Packs", priority = 100)]
//         public static void Open()
//         {
//             var win = GetWindow<FGIAPPackViewerWindow>("IAP Pack Viewer");
//             win.minSize = new Vector2(460, 400);
//             win.LoadData();
//         }
//
//         // ──────────────────────────────────────────────────────────────────────
//         private void OnEnable() => LoadData();
//
//         // ──────────────────────────────────────────────────────────────────────
//         private void LoadData()
//         {
//             _config    = null;
//             _loadError = null;
//
//             if (!File.Exists(JsonFilePath))
//             {
//                 _loadError = $"Không tìm thấy file:\n{JsonFilePath}";
//                 return;
//             }
//
//             try
//             {
//                 string json = File.ReadAllText(JsonFilePath);
//                 _config = JsonUtility.FromJson<FGIAPConfig>(json);
//                 if (_config == null)
//                     _loadError = "Parse JSON thất bại — file có thể trống hoặc sai định dạng.";
//             }
//             catch (System.Exception e)
//             {
//                 _loadError = $"Lỗi đọc JSON:\n{e.Message}";
//             }
//         }
//
//         // ──────────────────────────────────────────────────────────────────────
//         private void InitStyles()
//         {
//             if (_stylesInitialized) return;
//
//
//             _packTitleStyle = new GUIStyle(EditorStyles.foldoutHeader)
//             {
//                 fontStyle = FontStyle.Bold,
//                 fontSize  = 12
//             };
//
//             _tagStyle = new GUIStyle(EditorStyles.miniLabel)
//             {
//                 fontStyle = FontStyle.Bold,
//                 alignment = TextAnchor.MiddleCenter,
//                 normal    = { textColor = Color.white }
//             };
//
//             _rewardStyle = new GUIStyle(EditorStyles.label)
//             {
//                 fontSize = 11,
//                 normal   = { textColor = new Color(0.9f, 0.9f, 0.9f) }
//             };
//
//             _stylesInitialized = true;
//         }
//
//         // ══════════════════════════════════════════════════════════════════════
//         private void OnGUI()
//         {
//             InitStyles();
//             DrawToolbar();
//
//             if (_loadError != null)
//             {
//                 DrawError();
//                 return;
//             }
//
//             if (_config == null)
//             {
//                 EditorGUILayout.HelpBox("Chưa có dữ liệu. Nhấn Reload.", MessageType.Info);
//                 return;
//             }
//
//             DrawSummary();
//             EditorGUILayout.Space(4);
//
//             _scrollPos = EditorGUILayout.BeginScrollView(_scrollPos);
//             DrawCategory("🛒  Consumable Packs",     _config.ConsumablePack,    ConsumableColor,    ref _foldConsumable);
//             EditorGUILayout.Space(6);
//             DrawCategory("🔒  Non-Consumable Packs", _config.NonConsumablePack, NonConsumableColor, ref _foldNonConsumable);
//             EditorGUILayout.Space(6);
//             DrawCategory("🔄  Subscription Packs",   _config.SubscriptionPack,  SubscriptionColor,  ref _foldSubscription);
//             EditorGUILayout.EndScrollView();
//         }
//
//         // ──────────────────────────────────────────────────────────────────────
//         private void DrawToolbar()
//         {
//             EditorGUILayout.Space(4);
//             EditorGUILayout.BeginHorizontal(EditorStyles.toolbar);
//
//             GUILayout.Label("IAP Pack Viewer", EditorStyles.toolbarButton);
//             GUILayout.FlexibleSpace();
//
//             if (GUILayout.Button("⟳  Reload", EditorStyles.toolbarButton, GUILayout.Width(80)))
//                 LoadData();
//
//             if (GUILayout.Button("📂  Open JSON", EditorStyles.toolbarButton, GUILayout.Width(100)))
//                 OpenJsonFile();
//
//             EditorGUILayout.EndHorizontal();
//             EditorGUILayout.Space(4);
//         }
//
//         // ──────────────────────────────────────────────────────────────────────
//         private void DrawError()
//         {
//             EditorGUILayout.Space(10);
//             EditorGUILayout.HelpBox(_loadError, MessageType.Error);
//             EditorGUILayout.Space(6);
//             if (GUILayout.Button("⟳  Thử lại"))
//                 LoadData();
//         }
//
//         // ──────────────────────────────────────────────────────────────────────
//         private void DrawSummary()
//         {
//             int c  = _config.ConsumablePack?.Packs?.Count    ?? 0;
//             int nc = _config.NonConsumablePack?.Packs?.Count ?? 0;
//             int s  = _config.SubscriptionPack?.Packs?.Count  ?? 0;
//             int total = c + nc + s;
//
//             EditorGUILayout.BeginVertical(EditorStyles.helpBox);
//             EditorGUILayout.LabelField($"📦  Tổng số pack: {total}", EditorStyles.boldLabel);
//
//             EditorGUILayout.BeginHorizontal();
//             DrawBadge($"Consumable: {c}",     ConsumableColor);
//             DrawBadge($"Non-Consumable: {nc}", NonConsumableColor);
//             DrawBadge($"Subscription: {s}",   SubscriptionColor);
//             GUILayout.FlexibleSpace();
//             EditorGUILayout.EndHorizontal();
//
//             EditorGUILayout.EndVertical();
//         }
//
//         // ──────────────────────────────────────────────────────────────────────
//         private void DrawCategory(string label, FGIAPPackItem packItem, Color accentColor, ref bool foldout)
//         {
//             // Header bar
//             var prevBg = GUI.backgroundColor;
//             GUI.backgroundColor = accentColor * 0.6f;
//
//             EditorGUILayout.BeginVertical(EditorStyles.helpBox);
//             GUI.backgroundColor = prevBg;
//
//             foldout = EditorGUILayout.Foldout(foldout, label, true, _packTitleStyle);
//
//             if (!foldout)
//             {
//                 EditorGUILayout.EndVertical();
//                 return;
//             }
//
//             var packs = packItem?.Packs;
//
//             if (packs == null || packs.Count == 0)
//             {
//                 EditorGUILayout.LabelField("  (Không có pack nào)", EditorStyles.miniLabel);
//                 EditorGUILayout.EndVertical();
//                 return;
//             }
//
//             foreach (var pack in packs)
//                 DrawPackItem(pack, accentColor);
//
//             EditorGUILayout.EndVertical();
//         }
//
//         // ──────────────────────────────────────────────────────────────────────
//         private void DrawPackItem(IAPPackObject pack, Color accentColor)
//         {
//             if (pack == null) return;
//
//             string key = pack.ProductID ?? pack.ID.ToString();
//             if (!_packFoldouts.ContainsKey(key))
//                 _packFoldouts[key] = false;
//
//             EditorGUILayout.BeginVertical(EditorStyles.helpBox);
//
//             // ── Pack header ──────────────────────────────────────────────────
//             EditorGUILayout.BeginHorizontal();
//
//             // ID badge
//             var prevBg = GUI.backgroundColor;
//             GUI.backgroundColor = accentColor;
//             GUILayout.Label($"ID: {pack.ID}", _tagStyle,
//                 GUILayout.Width(56), GUILayout.Height(20));
//             GUI.backgroundColor = prevBg;
//
//             // Title foldout
//             _packFoldouts[key] = EditorGUILayout.Foldout(
//                 _packFoldouts[key],
//                 pack.DisplayName ?? "(no DisplayName)",
//                 true,
//                 EditorStyles.foldout);
//
//             GUILayout.FlexibleSpace();
//             EditorGUILayout.EndHorizontal();
//
//             // ── Pack details ─────────────────────────────────────────────────
//             if (_packFoldouts[key])
//             {
//                 EditorGUI.indentLevel++;
//
//                 // product_id (read-only text field)
//                 EditorGUILayout.BeginHorizontal();
//                 EditorGUILayout.PrefixLabel("Product ID");
//                 EditorGUILayout.SelectableLabel(
//                     pack.ProductID ?? "",
//                     EditorStyles.textField,
//                     GUILayout.Height(EditorGUIUtility.singleLineHeight));
//                 EditorGUILayout.EndHorizontal();
//
//                 // Rewards
//                 var rewardList = pack.Rewards?.Reward;
//                 if (rewardList != null && rewardList.Count > 0)
//                 {
//                     EditorGUILayout.LabelField("Rewards:", EditorStyles.miniBoldLabel);
//
//                     var prevBg2 = GUI.backgroundColor;
//                     GUI.backgroundColor = RewardBg;
//                     EditorGUILayout.BeginVertical(EditorStyles.helpBox);
//                     GUI.backgroundColor = prevBg2;
//
//                     foreach (var reward in rewardList)
//                     {
//                         EditorGUILayout.BeginHorizontal();
//                         EditorGUILayout.LabelField($"  • {reward.RewardName}", _rewardStyle);
//                         GUILayout.FlexibleSpace();
//                         EditorGUILayout.LabelField(
//                             $"x{reward.Value:0.##}",
//                             EditorStyles.boldLabel,
//                             GUILayout.Width(70));
//                         EditorGUILayout.EndHorizontal();
//                     }
//                     EditorGUILayout.EndVertical();
//                 }
//                 else
//                 {
//                     EditorGUILayout.LabelField("Rewards: (trống)", EditorStyles.miniLabel);
//                 }
//
//                 EditorGUI.indentLevel--;
//             }
//
//             EditorGUILayout.EndVertical();
//             EditorGUILayout.Space(2);
//         }
//
//         // ──────────────────────────────────────────────────────────────────────
//         private static void DrawBadge(string text, Color color)
//         {
//             var prevBg = GUI.backgroundColor;
//             GUI.backgroundColor = color * 0.8f;
//             GUILayout.Label(text, EditorStyles.miniButton, GUILayout.Height(18));
//             GUI.backgroundColor = prevBg;
//         }
//
//         // ──────────────────────────────────────────────────────────────────────
//         private static void OpenJsonFile()
//         {
//             var asset = AssetDatabase.LoadAssetAtPath<TextAsset>(JsonFilePath);
//             if (asset != null)
//                 AssetDatabase.OpenAsset(asset);
//             else
//                 EditorUtility.DisplayDialog("Không tìm thấy file",
//                     $"File không tồn tại:\n{JsonFilePath}", "OK");
//         }
//     }
// }