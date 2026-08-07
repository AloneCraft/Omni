using System;
using System.IO;
using ScaleSpace;
using ScaleSpace.Render;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Omni.Editor.Manager
{
    /// <summary>
    /// UnityMaterialBallのLinear/Log差分を、プロセスを分けて1回だけ描画して比較する診断。
    /// 同一フレーム内で連続 camera.Render() する既存の OmniCauseProbe は差分ゼロになる
    /// ことがあり、フレーム内キャッシュの影響を切り分けるために別プロセスで実行する。
    /// </summary>
    public static class OmniCauseProbeIsolated
    {
        private const string ScenePath = "Assets/Scenes/Terminal/TerminalScene.unity";

        // Temp/ は Unity 自身が起動・終了時にクリアすることがあるため、専用フォルダへ出力する。
        private const string OutputDir = "ProbeOutput";

        [MenuItem("Tools/Omni/Probe Isolated/Capture Linear")]
        public static void CaptureLinear() => RunAndExit(null, 1f, 10f, OutputDir + "/Isolated.linear.png", false);

        [MenuItem("Tools/Omni/Probe Isolated/Capture Log")]
        public static void CaptureLog() => RunAndExit(RadialMode.ThresholdLinearLog, 0.25f, 0.1f, OutputDir + "/Isolated.log.png", false);

        [MenuItem("Tools/Omni/Probe Isolated/Capture Offset Warp Center")]
        public static void CaptureOffset() => RunAndExit(RadialMode.ThresholdLinearLog, 0.25f, 0.1f, OutputDir + "/Isolated.offset.png", true);

        [MenuItem("Tools/Omni/Probe Isolated/Capture Fresh Material")]
        public static void CaptureFreshMaterial()
        {
            try
            {
                Directory.CreateDirectory(Path.GetFullPath(OutputDir));
                EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
                AssetDatabase.Refresh(ImportAssetOptions.ForceUpdate);

                Transform root = FindBallRoot();
                Camera camera = Camera.main;
                if (root == null || camera == null)
                {
                    File.WriteAllText(Path.GetFullPath(OutputDir + "/Isolated.result.txt"), "success=False (no root/camera)");
                    EditorApplication.Exit(1);
                    return;
                }

                Shader shader = Shader.Find("Omni/RadialGlobalLit");
                var fresh = new Material(shader) { name = "FreshTest" };
                fresh.SetColor("_BaseColor", new Color(0.7f, 0.7f, 0.7f, 1f));

                Renderer[] all = Object.FindObjectsByType<Renderer>(FindObjectsSortMode.None);
                for (int i = 0; i < all.Length; i++)
                {
                    if (all[i] == null) continue;
                    if (!all[i].transform.IsChildOf(root)) { all[i].enabled = false; continue; }
                    Material[] mats = all[i].sharedMaterials;
                    for (int j = 0; j < mats.Length; j++) mats[j] = fresh;
                    all[i].sharedMaterials = mats;
                }

                const int size = 512;
                var target = new RenderTexture(size, size, 24, RenderTextureFormat.ARGB32);
                var texture = new Texture2D(size, size, TextureFormat.RGBA32, false);
                camera.targetTexture = target;
                target.Create();
                RenderTexture.active = target;
                camera.Render();
                texture.ReadPixels(new Rect(0, 0, size, size), 0, 0);
                texture.Apply();
                File.WriteAllBytes(Path.GetFullPath(OutputDir + "/Isolated.fresh.png"), texture.EncodeToPNG());

                File.WriteAllText(Path.GetFullPath(OutputDir + "/Isolated.result.txt"),
                    $"success=True shaderFound={(shader != null)} shaderName={(shader != null ? shader.name : "<null>")} " +
                    $"isSupported={(shader != null && shader.isSupported)} passCount={(shader != null ? shader.passCount : -1)}");
                if (Application.isBatchMode)
                    EditorApplication.Exit(0);
            }
            catch (Exception ex)
            {
                File.WriteAllText(Path.GetFullPath(OutputDir + "/Isolated.result.txt"), "success=False\n" + ex);
                Debug.LogException(ex);
                if (Application.isBatchMode)
                    EditorApplication.Exit(1);
            }
        }

        /// <summary>
        /// <paramref name="mode"/> が null のときは、RadialCamera自体を無効化して
        /// RadialGlobalRenderSystemの恒等センチネル（SCALESPACE_RADIAL_MODE_IDENTITY）を
        /// 歪みなしの基準にする（旧: RadialMode.Linear + viewScale=1で代用していたが、
        /// fp32の引き算を経由するためカメラ座標が大きいと桁落ち誤差が出た）。
        /// </summary>
        private static void RunAndExit(
            RadialMode? mode, float octaveStep, float linearRadius, string outputPath, bool offsetWarpCenter)
        {
            try
            {
                Directory.CreateDirectory(Path.GetFullPath(OutputDir));
                EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
                AssetDatabase.Refresh(ImportAssetOptions.ForceUpdate);

                Transform root = FindBallRoot();
                Camera camera = Camera.main;
                RadialCamera radialCamera = camera != null ? camera.GetComponent<RadialCamera>() : null;
                if (root == null || camera == null || radialCamera == null)
                {
                    File.WriteAllText(Path.GetFullPath(OutputDir + "/Isolated.result.txt"),
                        $"success=False root={(root != null)} camera={(camera != null)} radialCamera={(radialCamera != null)}");
                    EditorApplication.Exit(1);
                    return;
                }

                // 他Rendererを無効化し、UnityMaterialBallだけを描画対象にする。
                Renderer[] all = Object.FindObjectsByType<Renderer>(FindObjectsSortMode.None);
                for (int i = 0; i < all.Length; i++)
                {
                    if (all[i] != null && !all[i].transform.IsChildOf(root))
                        all[i].enabled = false;
                }

                if (mode.HasValue)
                {
                    radialCamera.enabled = true;
                    radialCamera.mode = mode.Value;
                    radialCamera.octaveStep = octaveStep;
                    radialCamera.linearRadius = linearRadius;
                    radialCamera.nearClip = 0.01f;
                    radialCamera.nearClipScale = 1f;
                    radialCamera.autoRadialScale = false;
                }
                else
                {
                    radialCamera.enabled = false;
                }

                RadialGlobalRenderSystem.MarkDirty();
                RadialGlobalRenderSystem.ApplyForCamera(camera);
                camera.ResetCullingMatrix();

                string beforeRender = ReadBlock(root);

                // warp center (_RadialGlobal_CameraPos) がカメラ自身の位置と一致する限り、
                // 「同じ視線（レイ）上の点は深度に関わらず同じ画素へ投影される」ため
                // カラー画像には warp の効果が一切現れない（ピンホールカメラの数学的性質）。
                // これは仕様（深度圧縮のみが目的で見た目は変えない）だが、
                // 値が実際にGPUへ届いているかを検証するには不十分。
                // そこで warp center をカメラ位置からわざとズラし、見た目が変わるかを見る。
                if (offsetWarpCenter)
                {
                    // radialCamera を無効化しないと、camera.Render() 実行時に Unity 自身の
                    // RenderPipelineManager.beginCameraRendering が再度発火し、
                    // OnBeginCameraRendering が driver.transform.position（真のカメラ位置）で
                    // 上書きしてしまい、ここで設定した値がレンダリング前に消される。
                    radialCamera.enabled = false;

                    Vector3 offsetPos = camera.transform.position + camera.transform.right * 5f;
                    var offsetVec = new Vector4(offsetPos.x, offsetPos.y, offsetPos.z, 0f);
                    Renderer[] ballRenderers = Object.FindObjectsByType<Renderer>(FindObjectsSortMode.None);
                    for (int i = 0; i < ballRenderers.Length; i++)
                    {
                        if (ballRenderers[i] == null || !ballRenderers[i].transform.IsChildOf(root)) continue;
                        Material[] mats = ballRenderers[i].sharedMaterials;
                        for (int j = 0; j < mats.Length; j++)
                        {
                            if (mats[j] == null) continue;
                            if (mats[j].HasProperty("_RadialGlobal_CameraPos"))
                                mats[j].SetVector("_RadialGlobal_CameraPos", offsetVec);
                            // Sanity check: does ANY material property mutation reach the GPU
                            // for this renderer/material at all? If _BaseColor also fails to
                            // show up, the problem isn't radial-specific.
                            if (mats[j].HasProperty("_BaseColor"))
                                mats[j].SetColor("_BaseColor", Color.magenta);
                        }
                    }
                }

                string rightBeforeRender = ReadBlock(root);

                const int size = 512;
                var target = new RenderTexture(size, size, 24, RenderTextureFormat.ARGB32);
                var texture = new Texture2D(size, size, TextureFormat.RGBA32, false);
                RenderTexture previous = RenderTexture.active;
                camera.targetTexture = target;
                target.Create();
                RenderTexture.active = target;
                camera.Render();
                texture.ReadPixels(new Rect(0, 0, size, size), 0, 0);
                texture.Apply();
                File.WriteAllBytes(Path.GetFullPath(outputPath), texture.EncodeToPNG());
                camera.targetTexture = null;
                RenderTexture.active = previous;

                string afterRender = ReadBlock(root);
                string modeLabel = mode.HasValue ? mode.Value.ToString() : "Identity(disabled)";
                File.WriteAllText(Path.GetFullPath(OutputDir + "/Isolated.result.txt"),
                    $"success=True mode={modeLabel} octaveStep={octaveStep} linearRadius={linearRadius}\n" +
                    $"beforeRender={beforeRender}\nrightBeforeRender={rightBeforeRender}\nafterRender={afterRender}");
                Debug.Log($"[OmniCauseProbeIsolated] {outputPath}\nbeforeRender={beforeRender}\n" +
                    $"rightBeforeRender={rightBeforeRender}\nafterRender={afterRender}");

                if (Application.isBatchMode)
                    EditorApplication.Exit(0);
            }
            catch (Exception ex)
            {
                File.WriteAllText(Path.GetFullPath(OutputDir + "/Isolated.result.txt"), "success=False\n" + ex);
                Debug.LogException(ex);
                if (Application.isBatchMode)
                    EditorApplication.Exit(1);
            }
        }

        private static string ReadBlock(Transform root)
        {
            Renderer[] all = Object.FindObjectsByType<Renderer>(FindObjectsSortMode.None);
            for (int i = 0; i < all.Length; i++)
            {
                if (all[i] == null || !all[i].transform.IsChildOf(root)) continue;
                Material[] mats = all[i].sharedMaterials;
                for (int j = 0; j < mats.Length; j++)
                {
                    if (mats[j] == null || !mats[j].HasProperty("_RadialGlobal_CameraPos")) continue;
                    var block = new MaterialPropertyBlock();
                    all[i].GetPropertyBlock(block);
                    return $"renderer={all[i].name} material={mats[j].name} shader={mats[j].shader.name} " +
                        $"materialCameraPos={mats[j].GetVector("_RadialGlobal_CameraPos")} " +
                        $"materialScale={mats[j].GetFloat("_RadialGlobal_RadialScale"):G8} " +
                        $"materialMode={mats[j].GetFloat("_RadialGlobal_Mode"):G8} " +
                        $"materialRadius={mats[j].GetFloat("_RadialGlobal_LinearRadius"):G8} " +
                        $"blockScale={block.GetFloat("_RadialGlobal_RadialScale"):G8} " +
                        $"blockMode={block.GetFloat("_RadialGlobal_Mode"):G8} " +
                        $"blockRadius={block.GetFloat("_RadialGlobal_LinearRadius"):G8}";
                }
            }
            return "renderer=<none found>";
        }

        private static Transform FindBallRoot()
        {
            Transform[] transforms = Object.FindObjectsByType<Transform>(FindObjectsSortMode.None);
            for (int i = 0; i < transforms.Length; i++)
            {
                if (transforms[i] != null && transforms[i].name == "UnityMaterialBall")
                    return transforms[i];
            }
            return null;
        }
    }
}
