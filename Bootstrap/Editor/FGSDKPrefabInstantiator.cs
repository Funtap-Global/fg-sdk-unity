using System.Collections;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace FunGlobalSDK.Bootstrap
{
#if UNITY_EDITOR
    public class FGSDKPrefabInstantiator
    {
        [MenuItem("FGSDK/Create Sdk Prefab To Scene(Init Manual)")]
        public static void CreateSdkPrefabToScene()
        {
            string prefabName = string.Concat(FGSDKBootstapConst.SDK_PREFAB_NAME, ".prefab");
            string path = Path.Combine(FGSDKBootstapConst.SDK_PREFAB_FOLDER, prefabName);
            GameObject sdkPrefabAsset = AssetDatabase.LoadAssetAtPath<GameObject>(path);

            if (sdkPrefabAsset == null)
            {
                Debug.LogError($"[FGSDK] Không tìm thấy prefab tại: {path}");
                return;
            }

            GameObject instance = (GameObject)PrefabUtility.InstantiatePrefab(sdkPrefabAsset);

            // Undo + mark scene dirty để save scene mới lưu instance vừa tạo
            Undo.RegisterCreatedObjectUndo(instance, "Create FGSDK Prefab");
            EditorSceneManager.MarkSceneDirty(instance.scene);

            Selection.activeGameObject = instance;
        }
        [MenuItem("GameObject/FGSDK/Sdk Prefab", priority = 10)]
        public static void CreateSdkPrefabWithCreateGameObjectMenu()
        {
            CreateSdkPrefabToScene();
        }
    }
#endif
}