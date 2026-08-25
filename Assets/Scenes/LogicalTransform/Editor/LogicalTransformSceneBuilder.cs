using System;
using Omni.Core;
using Omni;
using Unity.Cinemachine;
using Unity.Mathematics;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Omni.Editor.Samples
{
    /// <summary>
    /// FloatTransform.unity と同じ9箇所へ、今度は <see cref="LogicalTransform"/> の
    /// 論理座標としてCubeを配置する比較用デモシーンです。
    /// <para>
    /// メインカメラには <see cref="RadialCamera"/> / <see cref="FloatOriginFocus"/> を
    /// 付与します（<see cref="LogicalTransform"/>は付けません。CinemachineBrainと同居すると
    /// Transformの書き手が競合するため）。各Cubeの実Transformは常に原点近傍へ補正されるため、
    /// float.MaxValue級の論理座標間を破綻なく巡回できます。
    /// </para>
    /// </summary>
    internal static class LogicalTransformSceneBuilder
    {
        internal const string SceneFolderPath = "Assets/Scenes/LogicalTransform";
        internal const string ScenePath = SceneFolderPath + "/LogicalTransform.unity";

        /// <summary>
        /// 9箇所のテスト座標です（軸上6点＋対角2点＋原点）。
        /// FloatTransformSceneBuilder.TestPoints と必ず同じ配置にしてください（比較対象のため）。
        /// </summary>
        internal static (string Name, double3 Position)[] TestPoints => new (string, double3)[]
        {
            ("Axis_PlusX", new double3(float.MaxValue, 0.0, 0.0)),
            ("Axis_MinusX", new double3(float.MinValue, 0.0, 0.0)),
            ("Axis_PlusY", new double3(0.0, float.MaxValue, 0.0)),
            ("Axis_MinusY", new double3(0.0, float.MinValue, 0.0)),
            ("Axis_PlusZ", new double3(0.0, 0.0, float.MaxValue)),
            ("Axis_MinusZ", new double3(0.0, 0.0, float.MinValue)),
            ("Diagonal_Max", new double3(float.MaxValue, float.MaxValue, float.MaxValue)),
            ("Diagonal_Min", new double3(float.MinValue, float.MinValue, float.MinValue)),
            ("Origin", new double3(0.0, 0.0, 0.0)),
        };

        [MenuItem("Tools/Omni/Build LogicalTransform Demo Scene")]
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
            (string Name, double3 Position)[] points = TestPoints;
            var root = new GameObject("Cubes (LogicalTransform)");
            var cubes = new Transform[points.Length];

            for (int i = 0; i < points.Length; i++)
            {
                (string name, double3 position) = points[i];
                GameObject cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
                cube.name = name;

                // AddComponentは必ず親付けより先に行う。親付け後だとReset()が「祖先に
                // LogicalTransformが無い」と判定してダイアログを出してしまう
                // （このビルダーが作る親はLogicalTransformを持たないため必ず該当する）。
                var logicalTransform = cube.AddComponent<LogicalTransform>();
                cube.transform.SetParent(root.transform, false);

                // ここだけ意図的にdoubleのまま（[Obsolete]なLogicalLocalPositionを使用）。
                // FloatTransformSceneBuilder（float版）と同一入力を流し込む比較専用シーンで、
                // TestPointsの値はfloat.MaxValue/MinValue/0.0のみ——float→doubleは常に無損失
                // なので、ExactLocalPositionへ切り替えても精度差は生まれない。
#pragma warning disable CS0618
                logicalTransform.LogicalLocalPosition = position;
#pragma warning restore CS0618

                cubes[i] = cube.transform;
            }

            return cubes;
        }

        private static void CreateCameraRig(Transform[] cubes)
        {
            // Main Camera に Camera / CinemachineBrain / RadialCamera / LogicalFloatOriginFocus を
            // 直接付けます。LogicalTransformは付けません（CinemachineBrainと同居すると、
            // どちらもTransformの書き手になろうとして位置がハンチングするため）。
            // カメラの高精度化は、LogicalTransformではなくOrigin(倍精度) + 原点近傍に保たれた
            // Unity Transform(単精度)の組み合わせで実現されます。
            var cameraObject = new GameObject("Main Camera");
            cameraObject.tag = "MainCamera";
            cameraObject.AddComponent<Camera>();
            cameraObject.AddComponent<AudioListener>();
            cameraObject.AddComponent<CinemachineBrain>();
            cameraObject.AddComponent<RadialCamera>();

            // 9点は互いにfloatの表現範囲を超えて離れているため、巨大なOriginジャンプで
            // シフト量がfloatの表現範囲を超える場合がありますが、これは
            // LogicalFloatOriginRebaseSystem.ShiftRoots 側の IsFinite(delta) ガードがシフトそのもの
            // を中止して防ぎます（このシーンで過去に実際に踏んだ、シーンルートの位置がInfinityへ
            // 壊れる不具合の再発防止策です）。
            cameraObject.AddComponent<FloatOriginFocus>();

            // カメラが実際に追従する中継Transform。LogicalTransformを持たせ、巡回スクリプトが
            // ターゲット間を論理座標で滑らかに補間できるようにします。
            var focusTracker = new GameObject("Tour Focus Tracker");
            focusTracker.AddComponent<LogicalTransform>();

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
