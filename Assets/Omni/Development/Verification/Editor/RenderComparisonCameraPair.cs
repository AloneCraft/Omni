using System;
using System.Collections.Generic;
using Omni.BatchRendering;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using Object = UnityEngine.Object;

namespace Omni.Verification.Editor
{
    /// <summary>同一 Play Mode の MeshRenderer 経路を、同じフレームに2台の一時カメラで撮影します。</summary>
    internal static class RenderComparisonCameraPair
    {
        internal static (byte[] Standard, byte[] Radial) Capture(
            Camera source, int width, int height, Omni.Logical.Scalar logicalNear,
            Action verifyStable = null)
        {
            if (!Application.isPlaying || source == null || width <= 0 || height <= 0 ||
                source.orthographic || source.stereoEnabled || source.rect != new Rect(0f, 0f, 1f, 1f) ||
                source.GetComponent<Omni.Logical.Transform>() != null ||
                Mathf.Abs(source.aspect - (float)width / height) > 1e-5f ||
                RadialBatchRendererRegistry.Mode != RadialSceneBatchBackendMode.Legacy ||
                RadialBatchRendererRegistry.RegisteredRendererCount != 0)
            {
                throw new InvalidOperationException("このカメラまたは描画経路には独立した検証コピーが必要です。");
            }
            UniversalAdditionalCameraData cameraData = CheckPipeline(source);
            List<MeshRenderer> meshes = CollectMeshes(source);
            if (!Omni.Logical.Scalar.TryFromFloat(source.farClipPlane, out var logicalFar) ||
                logicalNear <= Omni.Logical.Scalar.Zero || logicalNear >= logicalFar)
            {
                throw new InvalidOperationException("論理 near または far を設定できません。");
            }

            var standardOwner = new GameObject("Comparison Standard Camera") { hideFlags = HideFlags.HideAndDontSave };
            var radialOwner = new GameObject("Comparison Radial Camera") { hideFlags = HideFlags.HideAndDontSave };
            RenderTexture target = null;
            Texture2D image = null;
            RenderTexture previousTarget = RenderTexture.active;
            bool previousWarp = RadialGlobalRenderSystem.WarpEnabled;
            int frame = Time.frameCount;
            try
            {
                target = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32);
                image = new Texture2D(width, height, TextureFormat.RGBA32, false);
                if (!target.Create())
                {
                    throw new InvalidOperationException("比較用 RenderTexture を作成できません。");
                }
                Camera standard = CopyCamera(source, cameraData, standardOwner);
                Camera radial = CopyCamera(source, cameraData, radialOwner);
                var driver = radialOwner.AddComponent<RadialCamera>();
                driver.nearClip = logicalNear;
                driver.farClip = logicalFar;

                verifyStable?.Invoke();
                RadialGlobalRenderSystem.WarpEnabled = false;
                byte[] left = Draw(standard, target, image, false);
                verifyStable?.Invoke();
                byte[] right;
                RadialGlobalRenderSystem.WarpEnabled = true;
                using (RenderComparisonMaterialScope.Apply(meshes))
                {
                    right = Draw(radial, target, image, true);
                }
                verifyStable?.Invoke();
                if (frame != Time.frameCount)
                {
                    throw new InvalidOperationException("左右の撮影中に Unity フレームが進みました。");
                }
                return (left, right);
            }
            finally
            {
                RadialGlobalRenderSystem.WarpEnabled = previousWarp;
                RenderTexture.active = previousTarget;
                Object.DestroyImmediate(radialOwner);
                Object.DestroyImmediate(standardOwner);
                if (image != null)
                {
                    Object.DestroyImmediate(image);
                }
                if (target != null)
                {
                    target.Release();
                    Object.DestroyImmediate(target);
                }
            }
        }

        private static UniversalAdditionalCameraData CheckPipeline(Camera camera)
        {
            if (GraphicsSettings.currentRenderPipeline is not UniversalRenderPipelineAsset pipeline ||
                !camera.TryGetComponent(out UniversalAdditionalCameraData data) ||
                data.renderType != CameraRenderType.Base || data.cameraStack?.Count != 0 ||
                data.renderPostProcessing || data.antialiasing != AntialiasingMode.None ||
                data.scriptableRenderer != pipeline.GetRenderer(-1))
            {
                throw new InvalidOperationException("スタックや後処理のない既定の URP カメラが必要です。");
            }

            // Renderer Feature は撮影カメラの追加だけで同じ動作をするとは限りません。
            using var settings = new SerializedObject(pipeline);
            SerializedProperty renderers = settings.FindProperty("m_RendererDataList");
            SerializedProperty index = settings.FindProperty("m_DefaultRendererIndex");
            if (renderers == null || !renderers.isArray || index == null ||
                index.intValue < 0 || index.intValue >= renderers.arraySize ||
                renderers.GetArrayElementAtIndex(index.intValue).objectReferenceValue is not UniversalRendererData rendererData ||
                rendererData.rendererFeatures.Exists(feature => feature != null && feature.isActive))
            {
                throw new InvalidOperationException("Renderer Feature のない URP 設定を確認できません。");
            }
            return data;
        }

        private static List<MeshRenderer> CollectMeshes(Camera source)
        {
            bool InLayer(GameObject owner) => (source.cullingMask & (1 << owner.layer)) != 0;
            foreach (Terrain terrain in Terrain.activeTerrains)
            {
                if (terrain.enabled && InLayer(terrain.gameObject))
                {
                    throw new InvalidOperationException("Terrain の比較には独立した検証コピーが必要です。");
                }
            }
            var result = new List<MeshRenderer>();
            foreach (Renderer renderer in Object.FindObjectsByType<Renderer>(FindObjectsInactive.Exclude))
            {
                if (!renderer.enabled || renderer.forceRenderingOff || !InLayer(renderer.gameObject))
                {
                    continue;
                }
                if (renderer is not MeshRenderer mesh || mesh.GetComponentInParent<Omni.Logical.Transform>() != null)
                {
                    throw new InvalidOperationException("同一 Editor の比較対象外の Renderer です。 " + renderer.name);
                }
                result.Add(mesh);
            }
            return result;
        }

        private static Camera CopyCamera(Camera source, UniversalAdditionalCameraData data, GameObject owner)
        {
            Camera camera = owner.AddComponent<Camera>();
            camera.CopyFrom(source);
            camera.transform.SetPositionAndRotation(source.transform.position, source.transform.rotation);
            camera.enabled = false;
            camera.targetTexture = null;
            camera.aspect = source.aspect;
            if (!camera.projectionMatrix.Equals(source.projectionMatrix) ||
                !camera.worldToCameraMatrix.Equals(source.worldToCameraMatrix))
            {
                throw new InvalidOperationException("一時カメラが元の投影またはビュー行列を再現できません。");
            }
            var copy = owner.AddComponent<UniversalAdditionalCameraData>();
            copy.renderShadows = data.renderShadows;
            copy.requiresDepthOption = data.requiresDepthOption;
            copy.requiresColorOption = data.requiresColorOption;
            copy.volumeLayerMask = data.volumeLayerMask;
            copy.volumeTrigger = data.volumeTrigger != null ? data.volumeTrigger : source.transform;
            return camera;
        }

        private static byte[] Draw(Camera camera, RenderTexture target, Texture2D image, bool radial)
        {
            var request = new RenderPipeline.StandardRequest { destination = target };
            if (!RenderPipeline.SupportsRenderRequest(camera, request))
            {
                throw new InvalidOperationException("URP が比較カメラの描画要求に対応していません。");
            }
            RenderPipeline.SubmitRenderRequest(camera, request);
            if (!Omni.Logical.OmniCullingDebug.TryGetLastFrameWarpMode(camera, out var mode) ||
                mode.Identity == radial || mode.WarpEnabled != radial || mode.HasDriver != radial)
            {
                throw new InvalidOperationException("撮影カメラで要求した標準・対数の描画経路を確認できません。");
            }
            RenderTexture.active = target;
            image.ReadPixels(new Rect(0, 0, target.width, target.height), 0, 0, false);
            image.Apply(false, false);
            return image.EncodeToPNG();
        }
    }
}
