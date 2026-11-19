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
        internal const string SceneFolder = DevelopmentVerificationPaths.Root + "/Fixtures/Vfx/TerrainSandOnly";
        // 砂塵 Graph はキャッシュの点を Oasis の world Z = -157.44 m に配置します。
        // VFX の親が原点にあるとローカルの Kill Box がずれ、生成された粒子がすべて消えます。
        private static readonly Vector3 s_OasisPosition = new Vector3(0f, 0f, -157.44f);

        public static void Run()
        {
            try
            {
                Debug.Log(BuildPair());
                EditorApplication.Exit(0);
            }
            catch (Exception exception)
            {
                Debug.LogError("[TerrainSandOnlySceneBuilder] failed: " + exception);
                EditorApplication.Exit(1);
            }
        }

        internal static string Rebuild()
        {
            SceneSetup[] previous = DistanceComparisonSceneBuilder.RequireCleanEditMode();
            try
            {
                return BuildPair();
            }
            finally
            {
                EditorSceneManager.RestoreSceneManagerSetup(previous);
            }
        }

        private static string BuildPair()
        {
            LongTriangleDepthVerificationSceneBuilder.EnsureFolder(SceneFolder);
            Build(withGround: true, "TerrainSandOnly_Ground.unity");
            Build(withGround: false, "TerrainSandOnly_NoGround.unity");
            return "[TerrainSandOnlySceneBuilder] built 2 scenes in " + SceneFolder;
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
            instance.transform.position = s_OasisPosition;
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
                ground.transform.position = s_OasisPosition;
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
            cameraObject.transform.SetPositionAndRotation(new Vector3(0f, 12f, -145f), Quaternion.Euler(8f, 180f, 0f));

            string path = SceneFolder + "/" + sceneFileName;
            if (!EditorSceneManager.SaveScene(scene, path))
                throw new IOException("砂塵の検証シーンを保存できません。 " + path);
        }
    }
}
