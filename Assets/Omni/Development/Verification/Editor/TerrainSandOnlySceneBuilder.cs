using System;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Omni.Verification.Editor
{
    /// <summary>
    /// Oasis の <c>VFX_Oasis</c> から <c>VFXG_Terrain_Sand</c> だけを取り出した検証シーンを作ります。
    /// 地面あり（ソフトパーティクルの深度の相手）と地面なしの 2 本を作ります。
    /// <para>
    /// 実行: <c>Unity.exe -batchMode -projectPath &lt;Project&gt; -executeMethod
    /// Omni.Verification.Editor.TerrainSandOnlySceneBuilder.Run -logFile &lt;log&gt;</c>
    /// </para>
    /// </summary>
    public static class TerrainSandOnlySceneBuilder
    {
        private const string PrefabPath = "Assets/Scenes/Oasis/VFX/Prefabs/VFX_Oasis.prefab";
        private const string EffectObjectName = "VFXG_Terrain_Sand";
        private const string SceneFolder = "Assets/Omni/Development/Scenes/TerrainSandOnly";

        public static void Run()
        {
            try
            {
                Directory.CreateDirectory(Path.Combine(Application.dataPath, "Omni/Development/Scenes/TerrainSandOnly"));
                Build(withGround: true, "TerrainSandOnly_Ground.unity");
                Build(withGround: false, "TerrainSandOnly_NoGround.unity");
                AssetDatabase.SaveAssets();
                AssetDatabase.Refresh();
                Debug.Log("[TerrainSandOnlySceneBuilder] built 2 scenes in " + SceneFolder);
                EditorApplication.Exit(0);
            }
            catch (Exception exception)
            {
                Debug.LogError("[TerrainSandOnlySceneBuilder] failed: " + exception);
                EditorApplication.Exit(1);
            }
        }

        private static void Build(bool withGround, string sceneFileName)
        {
            Scene scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
            if (prefab == null)
            {
                throw new InvalidOperationException("Missing prefab: " + PrefabPath);
            }

            GameObject instance = (GameObject)PrefabUtility.InstantiatePrefab(prefab, scene);
            PrefabUtility.UnpackPrefabInstance(instance, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);
            instance.transform.position = Vector3.zero;
            instance.transform.rotation = Quaternion.identity;

            // VFX_Oasis の子のうち、Terrain_Sand 以外は取り除きます。
            for (int index = instance.transform.childCount - 1; index >= 0; index--)
            {
                Transform child = instance.transform.GetChild(index);
                if (child.name != EffectObjectName)
                {
                    UnityEngine.Object.DestroyImmediate(child.gameObject);
                }
            }

            if (withGround)
            {
                GameObject ground = GameObject.CreatePrimitive(PrimitiveType.Plane);
                ground.name = "Ground";
                ground.transform.position = Vector3.zero;
                ground.transform.localScale = new Vector3(40f, 1f, 40f);
            }

            var lightObject = new GameObject("Directional Light");
            Light light = lightObject.AddComponent<Light>();
            light.type = LightType.Directional;
            lightObject.transform.rotation = Quaternion.Euler(50f, -30f, 0f);

            var cameraObject = new GameObject("MainCamera");
            cameraObject.tag = "MainCamera";
            Camera camera = cameraObject.AddComponent<Camera>();
            camera.fieldOfView = 60f;
            camera.nearClipPlane = 0.1f;
            camera.farClipPlane = 1000f;
            cameraObject.transform.position = new Vector3(-8f, 4f, -30f);
            cameraObject.transform.LookAt(new Vector3(-8f, 2f, -7f));

            EditorSceneManager.SaveScene(scene, SceneFolder + "/" + sceneFileName);
        }
    }
}
