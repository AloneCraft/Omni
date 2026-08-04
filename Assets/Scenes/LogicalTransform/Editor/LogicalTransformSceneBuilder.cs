using System;
using Omni.Core;
using ScaleSpace;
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
    /// メインカメラには <see cref="RadialCamera"/> / <see cref="LogicalCamera"/> /
    /// <see cref="LogicalFloatOriginComponent"/> を付与します。各Cubeの実Transformは
    /// 常に原点近傍へ補正されるため、float.MaxValue級の論理座標間を破綻なく巡回できます。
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
                logicalTransform.LogicalLocalPosition = position;

                cubes[i] = cube.transform;
            }

            return cubes;
        }

        private static void CreateCameraRig(Transform[] cubes)
        {
            // Main Camera は素のCamera+CinemachineBrainのみにします。CinemachineBrainは
            // 毎フレームこのTransformを上書きするため、LogicalTransformが原点リベース時に
            // 自分の(古い)論理位置から再導出しようとすると、Cinemachineの制御と競合して
            // 位置がハンチングします。RadialCamera/LogicalCameraは別GameObjectへ分離します。
            var cameraObject = new GameObject("Main Camera");
            cameraObject.tag = "MainCamera";
            cameraObject.AddComponent<Camera>();
            cameraObject.AddComponent<AudioListener>();
            cameraObject.AddComponent<CinemachineBrain>();

            // Radial/Logicalカメラ一式は、Cinemachineに駆動されない専用オブジェクトへ付けます。
            // Camera自体は無効化し、あくまでRadialCamera/LogicalCameraのデータ・API提供と
            // 原点リベースのFocus役に徹します。
            var referenceCameraObject = new GameObject("Logical Reference Camera");
            var referenceCamera = referenceCameraObject.AddComponent<Camera>();
            referenceCamera.enabled = false;
            referenceCameraObject.AddComponent<RadialCamera>();

            var logicalCamera = referenceCameraObject.AddComponent<LogicalCamera>();
            logicalCamera.CaptureFromTransform(referenceCameraObject.transform);

            // LogicalFloatOriginComponent に Scope という概念はありません（廃止済み）。除外規則
            // （LogicalFloatOriginIgnore が付いている、ルート自身が LogicalTransform を持つ、等）に
            // 該当しないシーンルートは常にシフト対象になります。"Cubes (LogicalTransform)" ルート
            // 自身にはLogicalTransformが無く(9個の子Cube側にだけ付いている)、上記除外規則の対象外
            // なので、このルート自体はシフトされます。ただし各Cubeは自分のLogicalTransformの論理値
            // からワールド位置を再導出するため(SyncUnityTransformが親のシフトを吸収します)、
            // 親ルートがシフトされても最終的な見た目には影響しません。
            // なお、9点は互いにfloatの表現範囲を超えて離れているため、巨大なOriginジャンプで
            // シフト量がfloatの表現範囲を超える場合がありますが、これは
            // LogicalFloatOriginRebaseSystem.ShiftRoots 側の IsFinite(delta) ガードがシフトそのもの
            // を中止して防ぎます（このシーンで過去に実際に踏んだ、シーンルートの位置がInfinityへ
            // 壊れる不具合の再発防止策です）。
            referenceCameraObject.AddComponent<LogicalFloatOriginComponent>();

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
