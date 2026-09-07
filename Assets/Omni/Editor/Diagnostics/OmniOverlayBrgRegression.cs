using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Omni.BatchRendering;
using Omni.Core;
using Omni.Editor.SceneViewLogical;
using Omni.Editor.SceneViewNavigation;
using Omni.Editor.State;
using Unity.Mathematics;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace Omni.Editor.Diagnostics
{
    /// <summary>
    /// LogicalOriginalTransformの実Scene ViewでBRGの標準描画と座標保持を検証します。
    /// 実オーバーレイイベントとGPU描画を通し、終了時には元の視点・表示状態へ戻します。
    /// </summary>
    public static class OmniOverlayBrgRegression
    {
        private static bool s_Running;

        /// <summary>開いている再現シーンで近距離・安全域外の表示往復とGPU比較を実行します。</summary>
        public static void Begin(Action<bool, string> completion)
        {
            SceneView view = SceneView.lastActiveSceneView;
            if (s_Running || view?.camera == null ||
                EditorSceneManager.GetActiveScene().name != "LogicalOriginalTransform" ||
                !SceneViewLogicalViewportController.TryGetLogicalCameraPosition(view, out var originalEye))
            {
                throw new InvalidOperationException("LogicalOriginalTransformのScene Viewが必要です。");
            }

            var state = OmniViewStateRegistry.GetOrCreate(view);
            if (state.ComparisonMode || state.UseGameCameraAsWarpCenter)
            {
                throw new InvalidOperationException("自己中心のScene Viewで実行してください。");
            }

            bool originalVisible = OmniSceneNavigationGestureRouter.IsNavigatorOverlayVisible(view);
            Quaternion originalRotation = view.rotation;
            float originalSize = view.size;
            bool originalOrthographic = view.orthographic;
            var originalMode = RadialBatchRendererRegistry.Mode;
            var originalSceneMode = state.SceneViewMode;
            var transforms = new Dictionary<Transform, Matrix4x4>();
            var logicalPositions = new Dictionary<LogicalTransform, LogicalPosition3>();
            Camera gameCamera = null;
            foreach (GameObject root in EditorSceneManager.GetActiveScene().GetRootGameObjects())
            {
                foreach (Transform target in root.GetComponentsInChildren<Transform>(true))
                {
                    transforms.Add(target, target.localToWorldMatrix);
                    if (target.TryGetComponent(out LogicalTransform logical) &&
                        logical.TryGetWorldLogicalAffine(out var position, out _))
                    {
                        logicalPositions.Add(logical, position);
                    }
                    if (target.TryGetComponent(out Camera camera) &&
                        target.TryGetComponent(out RadialCamera radial) && radial.enabled)
                    {
                        gameCamera = camera;
                    }
                }
            }

            string directory = Path.GetFullPath("Temp/OverlayFix");
            Directory.CreateDirectory(directory);
            string[] names =
            {
                "near-radial", "near-standard-brg", "near-standard-native", "near-restored",
                "far-radial", "far-standard-brg", "far-restored"
            };
            var report = new StringBuilder();
            LogicalPosition3 expectedEye = originalEye;
            int stage = 0;
            s_Running = true;
            Next();

            void Require(bool condition, string message)
            {
                if (!condition) throw new InvalidOperationException(message);
            }

            void CheckPosition(in LogicalPosition3 expected, in LogicalPosition3 actual, string label)
            {
                Require(expected.Value.X == actual.Value.X &&
                    expected.Value.Y == actual.Value.Y &&
                    expected.Value.Z == actual.Value.Z, label + ": 論理座標が変化しました。");
            }

            void SetBackend(RadialSceneBatchBackendMode mode)
            {
                RadialSceneBatchRendererService.SetMode(mode);
                RadialSceneBatchRendererService.ProcessPendingChanges();
            }

            void Next()
            {
                try
                {
                    if (stage == names.Length)
                    {
                        string comparison = OmniSceneViewCapture.Compare(
                            Path.Combine(directory, "near-standard-native.png"),
                            Path.Combine(directory, "near-standard-brg.png"));
                        report.AppendLine(comparison);
                        Require(comparison.Contains("pass=true"), "BRGと標準RendererのGPU画像が不一致です。");
                        comparison = OmniSceneViewCapture.Compare(
                            Path.Combine(directory, "near-radial.png"),
                            Path.Combine(directory, "near-restored.png"));
                        report.AppendLine(comparison);
                        Require(comparison.Contains("pass=true"), "再表示後のGPU画像が不一致です。");
                        if (gameCamera != null)
                        {
                            comparison = OmniSceneViewCapture.Compare(
                                Path.Combine(directory, "game-overlay-on.png"),
                                Path.Combine(directory, "game-overlay-off.png"));
                            report.AppendLine(comparison);
                            Require(comparison.Contains("pass=true"), "Scene View切替がGame描画へ漏れました。");
                        }
                        Finish(true);
                        return;
                    }

                    SetBackend(stage == 2
                        ? RadialSceneBatchBackendMode.Legacy
                        : RadialSceneBatchBackendMode.BatchRendererGroup);
                    state.SceneViewMode = SceneViewWarpMode.Radial;
                    bool visible = stage != 1 && stage != 2 && stage != 5;
                    OmniSceneNavigationGestureRouter.SetNavigatorOverlayVisible(view, visible);
                    if (stage == 0 || stage == 4)
                    {
                        view.orthographic = false;
                        view.size = 0.5f;
                        float3 point = stage == 0
                            ? new float3(2f, 0f, 0f)
                            : new float3(50_000_000f, -20_000_000f, 30_000_000f);
                        Require(LogicalPosition3.TryFromFloat3(point, out expectedEye), "座標変換失敗");
                        Require(SceneViewLogicalViewportController.TryMoveLogicalCamera(
                            view, expectedEye, Quaternion.identity), "視点設定失敗");
                    }
                    OmniSceneViewCapture.Begin(Path.Combine(directory, names[stage] + ".png"),
                        (success, message) =>
                        {
                            try
                            {
                                Require(success, message);
                                Require(state.OverlayHidden == !visible, "実オーバーレイイベントが未反映です。");
                                Require(SceneViewLogicalViewportController.TryGetLogicalCameraPosition(
                                    view, out var eye), "視点読出し失敗");
                                CheckPosition(expectedEye, eye, names[stage]);
                                foreach (var pair in transforms)
                                {
                                    Require(pair.Key != null && pair.Key.localToWorldMatrix == pair.Value,
                                        "オブジェクトのTransformが変化しました。");
                                }
                                foreach (var pair in logicalPositions)
                                {
                                    Require(pair.Key.TryGetWorldLogicalAffine(out var position, out _),
                                        "論理オブジェクトの読出し失敗");
                                    CheckPosition(pair.Value, position, pair.Key.name);
                                }
                                if (gameCamera != null && (stage == 0 || stage == 1))
                                {
                                    CaptureGame(gameCamera, Path.Combine(directory,
                                        stage == 0 ? "game-overlay-on.png" : "game-overlay-off.png"));
                                }
                                report.AppendLine(names[stage] + ": coordinates=unchanged; " +
                                    DescribeViewport());
                                stage++;
                                Next();
                            }
                            catch (Exception exception)
                            {
                                report.AppendLine(exception.ToString());
                                Finish(false);
                            }
                        });
                }
                catch (Exception exception)
                {
                    report.AppendLine(exception.ToString());
                    Finish(false);
                }
            }

            string DescribeViewport()
            {
                return $"eye={expectedEye.Value}; pivot={view.pivot}; " +
                    $"overlayHidden={state.OverlayHidden}; brg={RadialBatchRendererRegistry.Mode}";
            }

            void Finish(bool success)
            {
                try
                {
                    SetBackend(originalMode);
                    state.SceneViewMode = originalSceneMode;
                    OmniSceneNavigationGestureRouter.SetNavigatorOverlayVisible(view, originalVisible);
                    view.orthographic = originalOrthographic;
                    view.size = originalSize;
                    Require(SceneViewLogicalViewportController.TryMoveLogicalCamera(
                        view, originalEye, originalRotation), "元の視点へ復元できませんでした。");
                    view.Repaint();
                }
                catch (Exception exception)
                {
                    success = false;
                    report.AppendLine("復元失敗: " + exception);
                }
                finally
                {
                    s_Running = false;
                    string result = "success=" + success + Environment.NewLine + report;
                    File.WriteAllText(Path.Combine(directory, "regression.txt"), result);
                    completion?.Invoke(success, result);
                }
            }
        }

        /// <summary>Scene Viewとは別の実Gameカメラを同じSRP/BRG経路で描画します。</summary>
        private static void CaptureGame(Camera camera, string path)
        {
            RenderTexture target = RenderTexture.GetTemporary(512, 512, 24, RenderTextureFormat.ARGB32);
            RenderTexture previousTarget = camera.targetTexture;
            RenderTexture previousActive = RenderTexture.active;
            Texture2D image = null;
            try
            {
                var request = new UniversalRenderPipeline.SingleCameraRequest { destination = target };
                if (!RenderPipeline.SupportsRenderRequest(camera, request))
                    throw new InvalidOperationException("GameカメラのGPU描画要求に非対応です。");
                camera.targetTexture = target;
                RenderPipeline.SubmitRenderRequest(camera, request);
                RenderTexture.active = target;
                image = new Texture2D(512, 512, TextureFormat.RGBA32, false);
                image.ReadPixels(new Rect(0, 0, 512, 512), 0, 0);
                image.Apply();
                File.WriteAllBytes(path, image.EncodeToPNG());
            }
            finally
            {
                camera.targetTexture = previousTarget;
                RenderTexture.active = previousActive;
                if (image != null) UnityEngine.Object.DestroyImmediate(image);
                RenderTexture.ReleaseTemporary(target);
            }
        }
    }
}
