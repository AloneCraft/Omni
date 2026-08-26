using System;
using System.IO;
using System.Reflection;
using Omni;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Omni.Editor.Samples
{
    /// <summary>
    /// <see cref="LogicalTransform"/>（Logical）と<see cref="RadialCamera"/>（Radial）の
    /// 3通りの組み合わせを独立したカメラとして比較する検証用デモシーンです。
    /// </summary>
    internal static class CameraCombinationVerificationSceneBuilder
    {
        internal const string SceneFolderPath = "Assets/Scenes/CameraCombinationVerification";
        internal const string ScenePath = SceneFolderPath + "/CameraCombinationVerification.unity";

        private static readonly Vector3 CameraPosition = new(0f, 1f, -10f);
        private const float ViewportSize = 1.0f / 3.0f;

        [MenuItem("Tools/Omni/Build Camera Combination Verification Demo Scene")]
        internal static void BuildAndSave()
        {
            string path = Build();
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Debug.Log($"[Omni] Camera Combination Verification デモシーンを生成しました: {path}");
        }

        internal static string Build()
        {
            EnsureFolder(SceneFolderPath);

            // CameraCombinationVerification は手動で追加したRoot・生成済みターゲット・
            // 各カメラの検証状態を保持するシーンです。既存アセットをNewScene(EmptyScene)
            // で置き換えると、保存済みの検証対象が全て失われるため、既存シーンは開くだけにします。
            if (File.Exists(ScenePath))
            {
                Scene existingScene = EditorSceneManager.OpenScene(
                    ScenePath, OpenSceneMode.Single);
                EditorSceneManager.SaveScene(existingScene, ScenePath);
                return ScenePath;
            }

            Scene scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

            CreateLight();
            CreateInitialTransform();
            CreateCameras();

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
        /// 全カメラから同じものを見て精度崩壊を比較できるよう、原点疎・端点密のCube群を
        /// 1つだけ配置します。
        /// </summary>
        private static void CreateInitialTransform()
        {
            var targetRoots = new GameObject("TargetRoots");
            var initialTransform = targetRoots.AddComponent<InitialTransform>();
            var so = new SerializedObject(initialTransform);
            so.FindProperty("range").floatValue = 1000f;
            so.FindProperty("count").intValue = 10;
            so.FindProperty("power").floatValue = 0.5f;
            so.ApplyModifiedPropertiesWithoutUndo();

            // AddComponent時のReset()は既定値(range=1,count=1)でCubeを同期生成済み。
            // OnValidate()側の再生成はEditorApplication.delayCall経由の非同期のため、
            // シーン保存前に確実に新しい設定へ反映されるよう、privateなApply()を
            // リフレクションで直接呼び同期的に再生成する。
            var applyMethod = typeof(InitialTransform).GetMethod(
                "Apply", BindingFlags.Instance | BindingFlags.NonPublic);
            applyMethod?.Invoke(initialTransform, null);
        }

        private static void CreateCameras()
        {
            // Game View中央行に3台を同時比較します。
            CreateCamera("1_Logical+Radial", true, true, true, Viewport(0, 1), 0);
            CreateCamera("2_Logical", true, false, true, Viewport(1, 1), 1);
            CreateCamera("3_Radial", false, true, true, Viewport(2, 1), 2);
        }

        /// <summary>3×3比較グリッド内のカメラ表示領域を返します。</summary>
        private static Rect Viewport(int column, int row) => new(
            column * ViewportSize, row * ViewportSize, ViewportSize, ViewportSize);

        private static void CreateCamera(
            string name,
            bool useLogical,
            bool useRadial,
            bool startActive,
            Rect viewport,
            float depth)
        {
            var cameraObject = new GameObject(name);
            cameraObject.tag = "MainCamera";
            cameraObject.transform.position = CameraPosition;
            cameraObject.transform.LookAt(Vector3.zero);

            Camera camera = cameraObject.AddComponent<Camera>();
            camera.rect = viewport;
            camera.depth = depth;
            camera.clearFlags = CameraClearFlags.SolidColor;
            cameraObject.AddComponent<AudioListener>();
            cameraObject.AddComponent<CameraOriginOverlay>();

            if (useLogical)
            {
                var logicalTransform = cameraObject.AddComponent<LogicalTransform>();
                logicalTransform.CaptureFromTransform(cameraObject.transform);
            }

            if (useRadial)
            {
                cameraObject.AddComponent<RadialCamera>();
            }

            cameraObject.SetActive(startActive);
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
