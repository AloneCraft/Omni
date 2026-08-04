using System;
using Omni;
using Omni.Core;
using ScaleSpace;
using Unity.Cinemachine;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Omni.Editor.Samples
{
    /// <summary>
    /// <c>FloatTransform.unity</c> と同じ9箇所へ、素の<c>Transform</c>のままCubeを配置しつつ、
    /// カメラ側だけ<see cref="LogicalTransform"/>/<see cref="LogicalCamera"/>/<see cref="RadialCamera"/>を
    /// 付与した比較用デモシーンです。
    /// <para>
    /// <c>FloatTransform.unity</c>(オブジェクトもカメラも素のまま) / <c>LogicalTransform.unity</c>
    /// (オブジェクトもカメラもLogical)に対する第3の組み合わせで、「オブジェクト側は壊れたままの状態で、
    /// カメラだけを補正すると見え方がどう変わるか」を確認するためのものです。
    /// </para>
    /// </summary>
    internal static class RadialFloatTransformSceneBuilder
    {
        internal const string SceneFolderPath = "Assets/Scenes/RadialFloatTransform";
        internal const string ScenePath = SceneFolderPath + "/RadialFloatTransform.unity";

        /// <summary>
        /// 9箇所のテスト座標です（軸上6点＋対角2点＋原点）。
        /// FloatTransformSceneBuilder / LogicalTransformSceneBuilder と必ず同じ配置にしてください
        /// （3シーン間の比較対象のため）。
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

        [MenuItem("Tools/Omni/Build RadialFloatTransform Demo Scene")]
        internal static void BuildAndSave()
        {
            string path = Build();
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Debug.Log($"[Omni] RadialFloatTransform デモシーンを生成しました: {path}");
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

        /// <summary>
        /// FloatTransformSceneBuilder.CreateCubes と同じく、素のTransformのままCubeを配置します。
        /// LogicalTransformは一切付与しません（このシーンの比較対象はカメラ側だけのため）。
        /// </summary>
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

        /// <summary>
        /// LogicalTransformSceneBuilder.CreateCameraRig と同じ構成（Main Cameraは素のまま
        /// CinemachineBrainのみ、Radial/Logicalカメラ一式は別GameObject「Logical Reference Camera」
        /// へ分離）を流用します。理由はLogicalTransformSceneBuilderのコメントを参照してください。
        /// </summary>
        private static void CreateCameraRig(Transform[] cubes)
        {
            var cameraObject = new GameObject("Main Camera");
            cameraObject.tag = "MainCamera";
            cameraObject.AddComponent<Camera>();
            cameraObject.AddComponent<AudioListener>();
            cameraObject.AddComponent<CinemachineBrain>();

            var referenceCameraObject = new GameObject("Logical Reference Camera");
            var referenceCamera = referenceCameraObject.AddComponent<Camera>();
            referenceCamera.enabled = false;
            referenceCameraObject.AddComponent<RadialCamera>();

            var logicalCamera = referenceCameraObject.AddComponent<LogicalCamera>();
            logicalCamera.CaptureFromTransform(referenceCameraObject.transform);

            // LogicalFloatOriginComponent に Scope という概念はありません（廃止済み）。
            // 除外規則（LogicalFloatOriginIgnore が付いている、LogicalTransform を持つ、等）に
            // 該当しないシーンルートは常にシフト対象になります。"Cubes (Raw Transform)" ルートは
            // そのどれにも該当しないため、実際には常にシフトされます（ルート自身の position
            // だけが動き、9個の子Cubeはローカル座標を保ったまま追従するため通常は問題になりません。
            // delta 自体が float の表現範囲を超えるほど巨大な場合は
            // LogicalFloatOriginRebaseSystem.ShiftRoots 側のガードでシフトを中止します）。
            referenceCameraObject.AddComponent<LogicalFloatOriginComponent>();

            // カメラが実際に追従する中継Transform。Cube側にLogicalTransformが無いため、
            // CubeTourCameraControllerは素のVector3.Lerpで補間します
            // （中間座標がfloat精度で破綻し得るのは、このシーンのCube自体が素のTransformである
            // 以上避けられません。それでもカメラ側の演算がLogical/Radialで補正されている状態を
            // 見るのがこのシーンの目的です）。
            var focusTracker = new GameObject("Tour Focus Tracker");

            var tourObject = new GameObject("Cube Tour");
            tourObject.AddComponent<CinemachineCamera>();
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
