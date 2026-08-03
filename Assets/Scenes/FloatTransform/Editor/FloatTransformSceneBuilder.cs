using System;
using Unity.Cinemachine;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Omni.Editor.Samples
{
    /// <summary>
    /// float.MaxValue / 0 / float.MinValue を組み合わせた9箇所に、素のTransformだけで
    /// Cubeを配置する比較用デモシーンです。
    /// <para>
    /// このシーンの狙いは「巨大な座標で浮動小数点精度がどう壊れるか」をそのまま見せることです。
    /// LogicalTransform / Float Origin による補正を一切行わないため、Cubeの位置によっては
    /// 座標計算がNaN/Infinity化したり、描画が消える・飛ぶといった破綻が起きます。
    /// これは不具合ではなく意図した比較対象です（<see cref="LogicalTransform.unity"/> と対比するため）。
    /// </para>
    /// </summary>
    internal static class FloatTransformSceneBuilder
    {
        internal const string SceneFolderPath = "Assets/Scenes/FloatTransform";
        internal const string ScenePath = SceneFolderPath + "/FloatTransform.unity";

        /// <summary>
        /// 9箇所のテスト座標です（軸上6点＋対角2点＋原点）。
        /// LogicalTransformSceneBuilder と必ず同じ配置にしてください（比較対象のため）。
        /// </summary>
        internal static (string Name, Vector3 Position)[] TestPoints => new (string, Vector3)[]
        {
            ("Axis_PlusX", new Vector3(float.MaxValue, 0f, 0f)),
            ("Axis_MinusX", new Vector3(float.MinValue, 0f, 0f)),
            ("Axis_PlusY", new Vector3(0f, float.MaxValue, 0f)),
            ("Axis_MinusY", new Vector3(0f, float.MinValue, 0f)),
            ("Axis_PlusZ", new Vector3(0f, 0f, float.MaxValue)),
            ("Axis_MinusZ", new Vector3(0f, 0f, float.MinValue)),
            ("Diagonal_Max", new Vector3(float.MaxValue, float.MaxValue, float.MaxValue)),
            ("Diagonal_Min", new Vector3(float.MinValue, float.MinValue, float.MinValue)),
            ("Origin", new Vector3(0f, 0f, 0f)),
        };

        [MenuItem("Tools/Omni/Build FloatTransform Demo Scene")]
        internal static void BuildAndSave()
        {
            string path = Build();
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Debug.Log($"[Omni] FloatTransform デモシーンを生成しました: {path}");
        }

        internal static string Build()
        {
            EnsureFolder(SceneFolderPath);

            Scene scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

            CreateLight();
            Transform[] cubes = CreateCubes();
            CreateCameraRig(cubes);

            if (!EditorSceneManager.SaveScene(scene, ScenePath))
            {
                throw new InvalidOperationException($"シーンの保存に失敗しました: {ScenePath}");
            }

            return ScenePath;
        }

        private static void CreateLight()
        {
            var lightObject = new GameObject("Directional Light");
            lightObject.transform.rotation = Quaternion.Euler(50.0f, -30.0f, 0.0f);
            Light light = lightObject.AddComponent<Light>();
            light.type = LightType.Directional;
            light.intensity = 1.1f;
        }

        private static Transform[] CreateCubes()
        {
            (string Name, Vector3 Position)[] points = TestPoints;
            var root = new GameObject("Cubes (Raw Transform)");
            var cubes = new Transform[points.Length];

            for (int i = 0; i < points.Length; i++)
            {
                (string name, Vector3 position) = points[i];
                GameObject cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
                cube.name = name;
                cube.transform.SetParent(root.transform, false);
                cube.transform.position = position;
                cubes[i] = cube.transform;
            }

            return cubes;
        }

        private static void CreateCameraRig(Transform[] cubes)
        {
            var cameraObject = new GameObject("Main Camera");
            cameraObject.tag = "MainCamera";
            cameraObject.AddComponent<Camera>();
            cameraObject.AddComponent<AudioListener>();
            cameraObject.AddComponent<CinemachineBrain>();

            var focusTracker = new GameObject("Tour Focus Tracker");

            var tourObject = new GameObject("Cube Tour");
            var cmCamera = tourObject.AddComponent<CinemachineCamera>();
            var orbital = tourObject.AddComponent<CinemachineOrbitalFollow>();
            orbital.Radius = 10f;

            var tour = tourObject.AddComponent<CubeTourCameraController>();
            tour.Configure(cubes, focusTracker.transform);
        }

        private static void EnsureFolder(string folderPath)
        {
            if (AssetDatabase.IsValidFolder(folderPath))
            {
                return;
            }

            int lastSeparator = folderPath.LastIndexOf('/');
            string parent = folderPath[..lastSeparator];
            string leaf = folderPath[(lastSeparator + 1)..];
            EnsureFolder(parent);
            AssetDatabase.CreateFolder(parent, leaf);
        }
    }
}
