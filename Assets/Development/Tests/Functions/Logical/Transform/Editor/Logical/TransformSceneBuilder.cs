using Omni.Editor.Samples;
using System;
using Omni.Core;
using Omni;
using Unity.Cinemachine;
using Unity.Mathematics;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Omni.Logical
{
[global::UnityEngine.Scripting.APIUpdating.MovedFrom(true, sourceNamespace: "Omni.Editor.Samples", sourceAssembly: null, sourceClassName: "LogicalTransformSceneBuilder")]
    /// <summary>
    /// 軸上・対角・原点の9箇所へ <see cref="Omni.Logical.Transform"/> を持つCubeを
    /// 論理座標として配置するデモシーンです。
    /// <para>
    /// メインカメラは <see cref="RadialCamera"/> を使い、巨大Logical座標の差分を
    /// camera-relativeに描画します。<see cref="Omni.Logical.Transform"/>はCinemachineBrainと
    /// Transformの書き手が競合するためカメラ自体には付けません。
    /// </para>
    /// </summary>
    internal static class TransformSceneBuilder
    {
        internal const string SceneFolderPath = "Assets/Development/Tests/Functions/Logical/Transform";
        internal static readonly string ScenePath = SceneFolderPath + "/LogicalTransform.unity";

        /// <summary>
        /// 9箇所のテスト座標です（軸上6点＋対角2点＋原点）。
        /// 全軸と対角方向の巨大Logical座標を網羅するため、配置順を固定しています。
        /// </summary>
        internal static (string Name, Omni.Logical.Position3 Position)[] TestPoints => new (string, Omni.Logical.Position3)[]
        {
            ("Axis_PlusX", CreatePosition(float.MaxValue, 0.0f, 0.0f)),
            ("Axis_MinusX", CreatePosition(float.MinValue, 0.0f, 0.0f)),
            ("Axis_PlusY", CreatePosition(0.0f, float.MaxValue, 0.0f)),
            ("Axis_MinusY", CreatePosition(0.0f, float.MinValue, 0.0f)),
            ("Axis_PlusZ", CreatePosition(0.0f, 0.0f, float.MaxValue)),
            ("Axis_MinusZ", CreatePosition(0.0f, 0.0f, float.MinValue)),
            ("Diagonal_Max", CreatePosition(float.MaxValue, float.MaxValue, float.MaxValue)),
            ("Diagonal_Min", CreatePosition(float.MinValue, float.MinValue, float.MinValue)),
            ("Origin", Omni.Logical.Position3.Zero),
        };

        internal static void BuildAndSave()
        {
            string path = Build();
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Debug.Log($"[Omni] LogicalTransform デモシーンを生成しました: {path}");
        }

        internal static string Build()
        {
            EnsureFolder(SceneFolderPath);

            Scene scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

            CreateLight();
            global::UnityEngine.Transform[] cubes = CreateCubes();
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
            lightObject.transform.rotation = global::UnityEngine.Quaternion.Euler(50.0f, -30.0f, 0.0f);
            Light light = lightObject.AddComponent<Light>();
            light.type = LightType.Directional;
            light.intensity = 1.1f;
        }

        private static global::UnityEngine.Transform[] CreateCubes()
        {
            (string Name, Omni.Logical.Position3 Position)[] points = TestPoints;
            var root = new GameObject("Cubes (LogicalTransform)");
            var cubes = new global::UnityEngine.Transform[points.Length];

            for (int i = 0; i < points.Length; i++)
            {
                (string name, Omni.Logical.Position3 position) = points[i];
                GameObject cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
                cube.name = name;

                // AddComponentは必ず親付けより先に行う。親付け後だとReset()が「祖先に
                // LogicalTransformが無い」と判定してダイアログを出してしまう
                // （このビルダーが作る親はLogicalTransformを持たないため必ず該当する）。
                var logicalTransform = cube.AddComponent<Omni.Logical.Transform>();
                cube.transform.SetParent(root.transform, false);

                logicalTransform.LocalPosition = position.Value;

                cubes[i] = cube.transform;
            }

            return cubes;
        }

        /// <summary>
        /// Unityの単精度入力をビット列を保ったLogical位置へ移します。
        /// このビルダーでは比較対象のfloat極値だけを境界入力として受け取り、以後は論理座標を正本にします。
        /// </summary>
        private static Omni.Logical.Position3 CreatePosition(float x, float y, float z)
        {
            if (!Omni.Logical.Position3.TryFromFloat3(new float3(x, y, z), out Omni.Logical.Position3 position))
            {
                throw new InvalidOperationException("テスト用の単精度座標をLogical座標へ変換できません。");
            }

            return position;
        }

        private static void CreateCameraRig(global::UnityEngine.Transform[] cubes)
        {
            // Main CameraにはCamera / CinemachineBrain / RadialCameraを直接付けます。
            // LogicalTransformはCinemachineBrainとTransformの書き手が競合するため付けません。
            // 巨大座標はRadial描画でLogical差分のままcamera-relativeに扱います。
            var cameraObject = new GameObject("Main Camera");
            cameraObject.tag = "MainCamera";
            cameraObject.AddComponent<Camera>();
            cameraObject.AddComponent<AudioListener>();
            cameraObject.AddComponent<CinemachineBrain>();
            cameraObject.AddComponent<RadialCamera>();


            // カメラが実際に追従する中継Transform。LogicalTransformを持たせ、巡回スクリプトが
            // ターゲット間を論理座標で滑らかに補間できるようにします。
            var focusTracker = new GameObject("Tour Focus Tracker");
            focusTracker.AddComponent<Omni.Logical.Transform>();

            var tourObject = new GameObject("Cube Tour");
            var orbital = tourObject.AddComponent<CinemachineOrbitalFollow>();
            orbital.Radius = 10f;
            tourObject.AddComponent<CinemachineCamera>();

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
