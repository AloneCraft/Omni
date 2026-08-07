using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using ScaleSpace;
using ScaleSpace.Render;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Omni.Editor.Manager
{
    /// <summary>UnityMaterialBallで元・恒等・対数の描画差分を測る一時診断。</summary>
    public static class OmniCauseProbe
    {
        private const string ScenePath = "Assets/Scenes/Terminal/TerminalScene.unity";
        private const string ReportPath = "Temp/UnityMaterialBall.probe.log";
        private const string GeneratedPrefix = "Assets/Omni/Generated/Project/";
        private static readonly int DedicatedScaleId = Shader.PropertyToID("_ScaleSpaceRadial_RadialScale");
        private static readonly int DedicatedModeId = Shader.PropertyToID("_ScaleSpaceRadial_Mode");
        private static readonly int DedicatedRadiusId = Shader.PropertyToID("_ScaleSpaceRadial_LinearRadius");

        [MenuItem("Tools/Omni/Probe UnityMaterialBall")]
        public static void Run()
        {
            try
            {
                EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
                AssetDatabase.Refresh(ImportAssetOptions.ForceUpdate);
                AssetDatabase.ImportAsset("Assets/Omni/Generated/User/com.unity.render-pipelines.universal/Shaders/Lit.shader", ImportAssetOptions.ForceUpdate);
                AssetDatabase.ImportAsset("Assets/Omni/Runtime/Sharders/RadialInject.hlsl", ImportAssetOptions.ForceUpdate);
                Directory.CreateDirectory(Path.GetFullPath("Temp"));
                string result = Probe();
                File.WriteAllText(Path.GetFullPath(ReportPath), result, Encoding.UTF8);
                Debug.Log("[OmniCauseProbe]\n" + result);
                if (Application.isBatchMode)
                    EditorApplication.Exit(0);
            }
            catch (Exception ex)
            {
                File.WriteAllText(Path.GetFullPath(ReportPath), "success=False\n" + ex, Encoding.UTF8);
                Debug.LogException(ex);
                if (Application.isBatchMode)
                    EditorApplication.Exit(1);
            }
        }

        private static string Probe()
        {
            var report = new StringBuilder();
            Transform root = null;
            Transform[] transforms = Object.FindObjectsByType<Transform>(FindObjectsSortMode.None);
            for (int i = 0; i < transforms.Length; i++)
            {
                if (transforms[i] != null && transforms[i].name == "UnityMaterialBall")
                {
                    root = transforms[i];
                    break;
                }
            }

            Camera camera = Camera.main;
            RadialCamera radialCamera = camera != null ? camera.GetComponent<RadialCamera>() : null;
            Renderer[] all = Object.FindObjectsByType<Renderer>(FindObjectsSortMode.None);
            var ball = new List<Renderer>();
            if (root != null)
                for (int i = 0; i < all.Length; i++)
                    if (all[i] != null && all[i].transform.IsChildOf(root))
                        ball.Add(all[i]);

            report.AppendLine("success=True");
            report.AppendLine("root=" + (root != null ? root.name : "<missing>"));
            report.AppendLine("camera=" + (camera != null ? camera.name : "<missing>"));
            report.AppendLine("renderers=" + ball.Count);            Shader radialShader = Shader.Find("Omni/RadialGlobalLit");
            MethodInfo shaderTextMethod = typeof(ShaderUtil).GetMethod("GetShaderText",
                BindingFlags.Public | BindingFlags.Static, null, new[] { typeof(Shader) }, null);
            string importedShaderText = shaderTextMethod != null && radialShader != null
                ? shaderTextMethod.Invoke(null, new object[] { radialShader }) as string
                : null;
            report.AppendLine($"shaderSupported={(radialShader != null && radialShader.isSupported)} " +
                $"passCount={(radialShader != null ? radialShader.passCount : -1)} " +
                $"shaderTextLength={(importedShaderText != null ? importedShaderText.Length : -1)} " +
                $"shaderTextHasHardcoded={(importedShaderText != null && importedShaderText.Contains("2.0, 0.0"))}");
            if (importedShaderText != null)
                File.WriteAllText(Path.GetFullPath("Temp/OmniRadialGlobalLit.imported.txt"), importedShaderText, Encoding.UTF8);
            if (camera == null || radialCamera == null || ball.Count == 0)
                return report.ToString();

            var original = new Material[ball.Count][];
            var generated = new Material[ball.Count][];
            var source = new Material[ball.Count][];
            var enabled = new bool[all.Length];
            for (int i = 0; i < all.Length; i++)
            {
                enabled[i] = all[i] != null && all[i].enabled;
                if (all[i] != null && !ball.Contains(all[i]))
                    all[i].enabled = false;
            }

            for (int i = 0; i < ball.Count; i++)
            {
                original[i] = ball[i].sharedMaterials;
                generated[i] = original[i];
                source[i] = new Material[generated[i].Length];
                for (int j = 0; j < generated[i].Length; j++)
                {
                    source[i][j] = FindSource(generated[i][j]);
                    if (generated[i][j] != null)
                        report.AppendLine($"material[{i},{j}] path={AssetDatabase.GetAssetPath(generated[i][j])} " +
                            $"shader={generated[i][j].shader.name} " +
                            $"shaderPath={AssetDatabase.GetAssetPath(generated[i][j].shader)} " +
                            $"hasCameraPos={generated[i][j].HasProperty("_RadialGlobal_CameraPos")} " +
                            $"source={(source[i][j] != null ? AssetDatabase.GetAssetPath(source[i][j]) : "<missing>")}");
                }
            }

            Bounds bounds = ball[0].bounds;
            for (int i = 1; i < ball.Count; i++)
                bounds.Encapsulate(ball[i].bounds);
            float distance = Vector3.Distance(camera.transform.position, bounds.center);
            for (int i = 0; i < ball.Count; i++)
            {
                Material material = ball[i].sharedMaterial;
                Vector3 viewport = camera.WorldToViewportPoint(ball[i].bounds.center);
                report.AppendLine($"renderer[{i}] name={ball[i].name} enabled={ball[i].enabled} " +
                    $"visible={ball[i].isVisible} shader={(material != null && material.shader != null ? material.shader.name : "<null>")} " +
                    $"bounds={ball[i].bounds} viewport={viewport}");
            }            report.AppendLine($"cameraPos={camera.transform.position} boundsCenter={bounds.center} " +
                $"boundsSize={bounds.size} centerDistance={distance:G8}");


            // Keep generated assets untouched; the comparison must exercise the actual generated shader.

            ProbeImage sourceImage = default;
            ProbeImage linearImage = default;
            ProbeImage logImage = default;
            try
            {
                // 元マテリアルを基準画像にする。
                radialCamera.enabled = false;
                SetMaterials(ball, source);
                RadialGlobalRenderSystem.MarkDirty();
                sourceImage = Capture(camera, "Temp/UnityMaterialBall.source.png");

                // RadialCamera無効時はRadialGlobalRenderSystemが恒等センチネル
                // （SCALESPACE_RADIAL_MODE_IDENTITY）を配布するため、これを歪みなしの基準にする。
                // 旧: mode=Linear+viewScale=1で代用していたが、fp32の引き算を経由するため
                // カメラ座標が大きいと数cm規模の桁落ち誤差が出た（RadialWarp.hlslのコメント参照）。
                radialCamera.enabled = false;
                SetMaterials(ball, generated);
                RadialGlobalRenderSystem.MarkDirty();
                RadialGlobalRenderSystem.ApplyForCamera(camera);
                camera.ResetCullingMatrix();
                linearImage = Capture(camera, "Temp/UnityMaterialBall.generated-linear.png");
                report.AppendLine("blockAfterLinear=" + ReadBlock(ball));
                report.AppendLine($"globalAfterLinear scale={Shader.GetGlobalFloat(DedicatedScaleId):G8} mode={Shader.GetGlobalFloat(DedicatedModeId):G8} radius={Shader.GetGlobalFloat(DedicatedRadiusId):G8}");

                // ThresholdLogを極端な設定にして、頂点変形が実行されれば必ず差が出る状態にする。
                radialCamera.enabled = true;
                radialCamera.nearClipScale = 1f;
                radialCamera.mode = RadialMode.ThresholdLinearLog;
                radialCamera.octaveStep = 0.25f;
                radialCamera.linearRadius = 0.1f;
                radialCamera.nearClip = 0.01f;
                radialCamera.autoRadialScale = false;
                RadialGlobalRenderSystem.MarkDirty();
                RadialGlobalRenderSystem.ApplyForCamera(camera);
                camera.ResetCullingMatrix();
                logImage = Capture(camera, "Temp/UnityMaterialBall.generated-log.png");
                report.AppendLine("blockAfterLog=" + ReadBlock(ball));
                report.AppendLine($"globalAfterLog scale={Shader.GetGlobalFloat(DedicatedScaleId):G8} mode={Shader.GetGlobalFloat(DedicatedModeId):G8} radius={Shader.GetGlobalFloat(DedicatedRadiusId):G8}");

                // MPBを使わず、同じ生成シェーダーのMaterialプロパティへ直接設定して比較する。
                Material[][] directLog = CloneMaterials(generated);
                try
                {
                    SetMaterialParameters(directLog, camera.transform.position, 0.25f, 2f, 0.1f, 0f);
                    // Keep this comparison focused on radial parameters, not albedo changes.
                    radialCamera.enabled = false;
                    camera.ResetCullingMatrix();
                    SetMaterials(ball, directLog);
                    RadialGlobalRenderSystem.MarkDirty();
                    ProbeImage directLogImage = Capture(camera, "Temp/UnityMaterialBall.generated-direct-log.png");
                    report.AppendLine("generatedLinear_vs_directLog=" + Compare(linearImage, directLogImage));
                }
                finally
                {
                    DestroyMaterials(directLog);
                    radialCamera.enabled = true;
                }
                float mapped = distance <= radialCamera.linearRadius ? distance :
                    radialCamera.linearRadius + radialCamera.octaveStep *
                    Mathf.Log(distance / radialCamera.linearRadius, 2f);
                report.AppendLine($"expectedLogDistance={mapped:G8} " +
                    $"expectedCompression={mapped / Mathf.Max(distance, 1e-30f):G8}");
                report.AppendLine("source_vs_generatedLinear=" + Compare(sourceImage, linearImage));
                report.AppendLine("generatedLinear_vs_generatedLog=" + Compare(linearImage, logImage));
            }
            finally
            {
                for (int i = 0; i < ball.Count; i++)
                {
                    ball[i].sharedMaterials = original[i];
                    ball[i].SetPropertyBlock(null);
                }
                for (int i = 0; i < all.Length; i++)
                    if (all[i] != null)
                        all[i].enabled = enabled[i];
                radialCamera.enabled = true;
                RadialGlobalRenderSystem.MarkDirty();
            }

            return report.ToString();
        }

        private static Material FindSource(Material generated)
        {
            if (generated == null)
                return null;

            string path = AssetDatabase.GetAssetPath(generated);
            if (path.StartsWith(GeneratedPrefix, StringComparison.OrdinalIgnoreCase))
            {
                string relative = path.Substring(GeneratedPrefix.Length).Replace('\\', '/');
                string generatedMaterialPath = "Assets/" + relative;
                Material material = AssetDatabase.LoadAssetAtPath<Material>(generatedMaterialPath);
                if (material != null)
                    return material;

                // Embedded model materials are externalized under <Model>_Materials/<Name>.mat.
                // Reconstruct the FBX path and resolve the exact sub-asset by material name.
                string directory = Path.GetDirectoryName(relative)?.Replace('\\', '/');
                string directoryName = directory != null ? Path.GetFileName(directory) : null;
                const string embeddedSuffix = "_Materials";
                if (!string.IsNullOrEmpty(directoryName) &&
                    directoryName.EndsWith(embeddedSuffix, StringComparison.OrdinalIgnoreCase))
                {
                    string containerName = directoryName.Substring(0, directoryName.Length - embeddedSuffix.Length);
                    string parent = Path.GetDirectoryName(directory)?.Replace('\\', '/');
                    string sourceRelative = string.IsNullOrEmpty(parent)
                        ? containerName + ".fbx"
                        : parent + "/" + containerName + ".fbx";
                    string sourcePath = "Assets/" + sourceRelative;
                    Object[] assets = AssetDatabase.LoadAllAssetsAtPath(sourcePath);
                    for (int i = 0; i < assets.Length; i++)
                    {
                        if (assets[i] is Material candidate &&
                            string.Equals(candidate.name, generated.name, StringComparison.OrdinalIgnoreCase))
                            return candidate;
                    }
                }
            }

            return AssetDatabase.LoadAssetAtPath<Material>(
                "Assets/Scenes/Terminal/Art/Props/Materials/" + generated.name + ".mat");
        }
        private static void SetMaterials(List<Renderer> renderers, Material[][] materials)
        {
            for (int i = 0; i < renderers.Count; i++)
            {
                renderers[i].sharedMaterials = materials[i];
                renderers[i].SetPropertyBlock(null);
            }
        }

        private static Material[][] CloneMaterials(Material[][] source)
        {
            var result = new Material[source.Length][];
            for (int i = 0; i < source.Length; i++)
            {
                result[i] = new Material[source[i].Length];
                for (int j = 0; j < source[i].Length; j++)
                    if (source[i][j] != null)
                        result[i][j] = new Material(source[i][j]);
            }
            return result;
        }

        private static void SetMaterialParameters(Material[][] materials, Vector3 cameraPos,
            float scale, float mode, float linearRadius, float log2ViewScale)
        {
            Vector4 position = new Vector4(cameraPos.x, cameraPos.y, cameraPos.z, 0f);
            for (int i = 0; i < materials.Length; i++)
                for (int j = 0; j < materials[i].Length; j++)
                    if (materials[i][j] != null)
                    {
                        materials[i][j].SetVector("_RadialGlobal_CameraPos", position);
                        materials[i][j].SetFloat("_RadialGlobal_RadialScale", scale);
                        materials[i][j].SetFloat("_RadialGlobal_Mode", mode);
                        materials[i][j].SetFloat("_RadialGlobal_LinearRadius", linearRadius);
                        materials[i][j].SetFloat("_RadialGlobal_Log2ViewScale", log2ViewScale);
                    }
        }

        private static void SetBaseColor(Material[][] materials, Color color)
        {
            for (int i = 0; i < materials.Length; i++)
                for (int j = 0; j < materials[i].Length; j++)
                    if (materials[i][j] != null && materials[i][j].HasProperty("_BaseColor"))
                        materials[i][j].SetColor("_BaseColor", color);
        }
        private static void DestroyMaterials(Material[][] materials)
        {
            for (int i = 0; i < materials.Length; i++)
                for (int j = 0; j < materials[i].Length; j++)
                    if (materials[i][j] != null)
                        Object.DestroyImmediate(materials[i][j]);
        }
        private static string ReadBlock(List<Renderer> renderers)
        {
            var block = new MaterialPropertyBlock();
            Renderer renderer = null;
            for (int i = 0; i < renderers.Count && renderer == null; i++)
            {
                Material[] materials = renderers[i].sharedMaterials;
                for (int j = 0; j < materials.Length; j++)
                {
                    if (materials[j] != null && materials[j].HasProperty("_RadialGlobal_CameraPos"))
                    {
                        renderer = renderers[i];
                        break;
                    }
                }
            }
            if (renderer == null && renderers.Count > 0)
                renderer = renderers[0];
            if (renderer == null)
                return "renderer=<no radial material> targets=" + RadialGlobalRenderSystem.Targets.Count;            renderer.GetPropertyBlock(block);
            return $"renderer={renderer.name} shader={renderer.sharedMaterial.shader.name} " +
                $"targets={RadialGlobalRenderSystem.Targets.Count} " +
                $"pos={block.GetVector("_RadialGlobal_CameraPos")} " +
                $"scale={block.GetFloat("_RadialGlobal_RadialScale"):G8} " +
                $"mode={block.GetFloat("_RadialGlobal_Mode"):G8} " +
                $"linearRadius={block.GetFloat("_RadialGlobal_LinearRadius"):G8} " +
                $"log2ViewScale={block.GetFloat("_RadialGlobal_Log2ViewScale"):G8}";
        }
        private static ProbeImage Capture(Camera camera, string path)
        {
            const int size = 512;
            var result = new ProbeImage();
            RenderTexture oldTarget = camera.targetTexture;
            RenderTexture oldActive = RenderTexture.active;
            var target = new RenderTexture(size, size, 24, RenderTextureFormat.ARGB32);
            var texture = new Texture2D(size, size, TextureFormat.RGBA32, false);
            try
            {
                target.Create();
                camera.targetTexture = target;
                RenderTexture.active = target;
                camera.Render();
                texture.ReadPixels(new Rect(0, 0, size, size), 0, 0);
                texture.Apply();
                result.pixels = texture.GetPixels32();
                File.WriteAllBytes(Path.GetFullPath(path), texture.EncodeToPNG());
                return result;
            }
            finally
            {
                camera.targetTexture = oldTarget;
                RenderTexture.active = oldActive;
                Object.DestroyImmediate(texture);
                target.Release();
                Object.DestroyImmediate(target);
            }
        }

        private static string Compare(ProbeImage left, ProbeImage right)
        {
            if (left.pixels == null || right.pixels == null ||
                left.pixels.Length != right.pixels.Length)
                return "invalid";
            int different = 0;
            int maxDelta = 0;
            long sumDelta = 0;
            for (int i = 0; i < left.pixels.Length; i++)
            {
                Color32 a = left.pixels[i];
                Color32 b = right.pixels[i];
                int delta = Mathf.Abs(a.r - b.r) + Mathf.Abs(a.g - b.g) +
                    Mathf.Abs(a.b - b.b) + Mathf.Abs(a.a - b.a);
                if (delta > 0)
                    different++;
                maxDelta = Mathf.Max(maxDelta, delta);
                sumDelta += delta;
            }
            return $"differentPixels={different}/{left.pixels.Length} " +
                $"maxChannelSum={maxDelta} meanChannelSum={(float)sumDelta / left.pixels.Length:G8}";
        }

        private struct ProbeImage
        {
            public Color32[] pixels;
        }
    }
}