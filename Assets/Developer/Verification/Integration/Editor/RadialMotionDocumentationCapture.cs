using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Omni.BatchRendering;
using Omni.Converter;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace Omni.Verification.Editor
{
    public static partial class LightingVerificationSceneBuilder
    {
        /// <summary>Terminal と Oasis の保存済みシーンから、同じ経路の比較動画を撮ります。</summary>
        public static string CaptureRadialMotionDocumentation(bool preview, bool highDefinition = false)
        {
            RequireQuietEditorForDocCapture();
            SceneSetup[] previousScenes = EditorSceneManager.GetSceneManagerSetup();
            var previousBackend = RadialBatchRendererRegistry.Mode;
            bool previousWarp = RadialGlobalRenderSystem.WarpEnabled;
            string output = Path.GetFullPath("Temp/RadialMotionPreview");
            if (highDefinition)
                output = Path.GetFullPath("TestResults/RadialMotionPreview/hd-staging");
            Directory.CreateDirectory(output);
            var reports = new List<string>();
            try
            {
                RadialSceneBatchRendererService.SetMode(RadialSceneBatchBackendMode.Legacy);
                RadialSceneBatchRendererService.ProcessPendingChanges();
                foreach (string name in new[] { "Terminal", "Oasis" })
                {
                    Scene scene = EditorSceneManager.OpenScene(
                        $"Assets/Scenes/{name}/{name}Scene.unity", OpenSceneMode.Single);
                    reports.Add(RecordRadialMotionScene(scene, name, output, preview, highDefinition));
                }
                return string.Join(Environment.NewLine, reports);
            }
            finally
            {
                RadialGlobalRenderSystem.WarpEnabled = previousWarp;
                RadialSceneBatchRendererService.SetMode(previousBackend);
                EditorSceneManager.RestoreSceneManagerSetup(previousScenes);
                RadialSceneBatchRendererService.ProcessPendingChanges();
                File.WriteAllLines(Path.Combine(output, preview ? "preview-report.txt" : "capture-report.txt"), reports);
            }
        }

        private static string RecordRadialMotionScene(Scene scene, string name, string output, bool preview, bool highDefinition)
        {
            Camera source = scene.GetRootGameObjects()
                .SelectMany(root => root.GetComponentsInChildren<Camera>(true))
                .Where(camera => !camera.orthographic)
                .OrderByDescending(camera => camera.name == "MainCamera" || camera.CompareTag("MainCamera"))
                .ThenByDescending(camera => camera.isActiveAndEnabled)
                .First();
            Camera camera = CreateTerminalSsaoCamera(source, false, out GameObject owner);
            var copies = new Dictionary<Material, Material>();
            var originals = new Dictionary<MeshRenderer, Material[]>();
            RenderTexture previousTarget = camera.targetTexture;
            try
            {
                // 別の撮影経路の履歴を引き継がず、両動画の画面条件を揃えます。
                if (camera.TryGetComponent(out UniversalAdditionalCameraData additional) &&
                    additional.antialiasing == AntialiasingMode.TemporalAntiAliasing)
                    additional.antialiasing = AntialiasingMode.FastApproximateAntialiasing;

                PrepareMotionMaterials(scene, name, copies, originals);

                // 撮影用カメラだけを動かし、2 本に同じ位置と向きを設定します。
                var radial = owner.AddComponent<RadialCamera>();
                radial.SetIdentityViewScale();
                RadialGlobalRenderSystem.MarkDirty();
                RadialGlobalRenderSystem.EnsureTargetsCollected();
                Vector3 origin = owner.transform.position;
                Quaternion rotation = owner.transform.rotation;
                float travel = name == "Terminal" ? 2.0f : 3.0f;
                Vector3 right = rotation * Vector3.right;
                Vector3 forward = rotation * Vector3.forward;
                void SetFrame(int index)
                {
                    float amount = preview ? index : Mathf.Clamp01((index - 8f) / 73f);
                    float t = Mathf.SmoothStep(-1f, 1f, amount);
                    owner.transform.SetPositionAndRotation(
                        origin + travel * t * (right * 0.8f + forward * 0.6f), rotation);
                }

                int frames = preview ? 2 : 90;
                string stem = Path.Combine(output, name.ToLowerInvariant() + (preview ? "-preview" : ""));
                var luminance = new List<float>();
                RadialGlobalRenderSystem.WarpEnabled = false;
                RecordClip(stem + "-identity");
                RadialGlobalRenderSystem.WarpEnabled = true;
                RecordClip(stem + "-radial");
                return $"{name}: source={source.name}; mappedMeshes={originals.Count}; frames={frames} per clip; " +
                       $"centerLuminance={luminance.Min():F4}..{luminance.Max():F4}";

                void RecordClip(string path)
                {
                    if (highDefinition)
                        CaptureRadialHdFrames(path, camera, frames, SetFrame, luminance);
                    else
                        EncodeDocClip(path, camera, frames, SetFrame, luminance);
                }
            }
            finally
            {
                camera.targetTexture = previousTarget;
                foreach (var entry in originals)
                    if (entry.Key != null)
                        entry.Key.sharedMaterials = entry.Value;
                foreach (Material material in copies.Values)
                    if (material != null)
                        Object.DestroyImmediate(material);
                Object.DestroyImmediate(owner);
            }
        }

        private static void PrepareMotionMaterials(Scene scene, string name,
            Dictionary<Material, Material> copies, Dictionary<MeshRenderer, Material[]> originals)
        {
            foreach (MeshRenderer renderer in scene.GetRootGameObjects()
                         .SelectMany(root => root.GetComponentsInChildren<MeshRenderer>()))
            {
                Material[] initial = renderer.sharedMaterials;
                Material[] mapped = (Material[])initial.Clone();
                for (int index = 0; index < initial.Length; index++)
                {
                    Material material = initial[index];
                    if (material == null)
                        continue;
                    if (!copies.TryGetValue(material, out Material clone))
                    {
                        clone = null;
                        if (RadialMaterialPreparationService.TryResolveRadialShader(
                                material.shader, false, out Shader shader, out _, out _) &&
                            shader != null && shader.isSupported)
                        {
                            // Variant を元に生成するとシェーダーを変更できないため、描画先から作ります。
                            clone = new Material(shader)
                            {
                                hideFlags = HideFlags.HideAndDontSave
                            };
                            clone.CopyPropertiesFromMaterial(material);
                            clone.renderQueue = material.renderQueue;
                            clone.shaderKeywords = material.shaderKeywords;
                            for (int pass = 0; pass < material.passCount; pass++)
                            {
                                string passName = material.GetPassName(pass);
                                if (!string.IsNullOrEmpty(passName))
                                    clone.SetShaderPassEnabled(passName, material.GetShaderPassEnabled(passName));
                            }
                        }
                        copies.Add(material, clone);
                    }
                    if (clone != null)
                        mapped[index] = clone;
                }
                if (!initial.SequenceEqual(mapped))
                {
                    originals.Add(renderer, initial);
                    renderer.sharedMaterials = mapped;
                }
            }
            if (originals.Count == 0)
                throw new InvalidOperationException($"{name}: 置換できる描画対象がありません。");
        }

        // RGB24 を直接保存し、元の画素から各配布コーデックへ一度だけ圧縮します。
        private static void CaptureRadialHdFrames(string stem, Camera camera, int frames,
            Action<int> setFrame, List<float> luminance)
        {
            const int width = 1280;
            const int height = 720;
            RenderTexture previousTarget = camera.targetTexture;
            RenderTexture previousActive = RenderTexture.active;
            RenderTexture target = RenderTexture.GetTemporary(width, height, 24,
                RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            var image = new Texture2D(width, height, TextureFormat.RGB24, false);
            try
            {
                camera.targetTexture = target;
                using var output = File.Create(stem + ".rgb24");
                for (int index = 0; index < frames; index++)
                {
                    setFrame(index);
                    camera.Render();
                    RenderTexture.active = target;
                    image.ReadPixels(new Rect(0, 0, width, height), 0, 0, false);
                    output.Write(image.GetRawTextureData<byte>().ToArray());
                    if (index == 0 || index == frames - 1)
                    {
                        image.Apply(false);
                        luminance.Add(MeasureCenterLuminance(image));
                        File.WriteAllBytes(stem + (index == 0 ? "-first.png" : "-last.png"), image.EncodeToPNG());
                    }
                }
            }
            finally
            {
                camera.targetTexture = previousTarget;
                RenderTexture.active = previousActive;
                RenderTexture.ReleaseTemporary(target);
                Object.DestroyImmediate(image);
            }
        }
    }
}
