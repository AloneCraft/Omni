using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Omni.Converter;
using Omni.Editor.Manager;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.VFX;

namespace Omni.Verification.Editor
{
    /// <summary>
    /// Oasis のVFXが標準とRadial（対数）の両方で描かれ、実行時Materialが観測できるかを、
    /// 描画デバイスのあるバッチ実行で確かめるための検証です。
    /// <para>
    /// 実行: <c>Unity.exe -batchMode -projectPath &lt;Project&gt; -executeMethod
    /// Omni.Verification.Editor.OasisRadialVfxProbe.Run -logFile &lt;log&gt;</c>
    /// （<c>-nographics</c> を付けると描画しないため、この検証には使えません）。
    /// 出力先は <c>OMNI_OASIS_PROBE_OUT</c> 環境変数、未設定なら <c>Temp/OasisRadialVfxProbe</c> です。
    /// </para>
    /// </summary>
    public static class OasisRadialVfxProbe
    {
        private const string SceneAsset = "Assets/Scenes/Oasis/OasisScene.unity";
        private const int SettleUpdates = 120;
        private const int Width = 1280;
        private const int Height = 720;

        private static readonly List<string> s_Lines = new List<string>();
        private static string s_OutDir;
        private static int s_Stage;
        private static int s_Update;

        public static void Run()
        {
            string configured = Environment.GetEnvironmentVariable("OMNI_OASIS_PROBE_OUT");
            s_OutDir = string.IsNullOrEmpty(configured)
                ? Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Temp", "OasisRadialVfxProbe"))
                : configured;
            Directory.CreateDirectory(s_OutDir);

            Note("scene=" + SceneAsset);
            EditorSceneManager.OpenScene(SceneAsset, OpenSceneMode.Single);
            EditorApplication.update += Step;
        }

        private static void Step()
        {
            s_Update++;
            try
            {
                switch (s_Stage)
                {
                    case 0:
                        if (s_Update < SettleUpdates) return;
                        Observe("standard");
                        Capture("standard.png");
                        Advance();
                        return;
                    case 1:
                        RadialRenderingSwitch.RadialRenderingSwitchResult result =
                            RadialRenderingSwitch.TrySwitch(RadialRenderingSwitch.RenderingMode.Logarithmic);
                        Note("switch=" + (result.Succeeded ? "ok" : "failed: " + result.Reason));
                        if (!result.Succeeded)
                        {
                            throw new InvalidOperationException("Radial switch failed: " + result.Reason);
                        }
                        Advance();
                        return;
                    case 2:
                        if (s_Update < SettleUpdates) return;
                        Observe("radial");
                        Capture("radial.png");
                        Finish(0);
                        return;
                }
            }
            catch (Exception exception)
            {
                Note("exception=" + exception);
                Finish(1);
            }
        }

        private static void Advance()
        {
            s_Stage++;
            s_Update = 0;
        }

        private static void Observe(string label)
        {
            RadialSceneState state = RadialSceneMaterialState.Scan();
            Note($"{label}: ManagedVfxRuntimeSlots={state.ManagedVfxRuntimeSlots} " +
                 $"UnknownRuntimeSlots={state.UnknownRuntimeSlots} Unreliable={state.Unreliable}");

            VisualEffect[] effects = UnityEngine.Object.FindObjectsByType<VisualEffect>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
            int enabledEffects = 0;
            int aliveEffects = 0;
            long aliveParticles = 0;
            foreach (VisualEffect effect in effects)
            {
                if (!effect.isActiveAndEnabled)
                {
                    continue;
                }

                enabledEffects++;
                int alive = effect.aliveParticleCount;
                aliveParticles += alive;
                if (alive > 0)
                {
                    aliveEffects++;
                }
            }

            Note($"{label}: VisualEffect total={effects.Length} enabled={enabledEffects} " +
                 $"withAliveParticles={aliveEffects} aliveParticles={aliveParticles}");
        }

        private static void Capture(string fileName)
        {
            Camera camera = Camera.main;
            if (camera == null)
            {
                throw new InvalidOperationException("Camera.main is missing in " + SceneAsset);
            }

            var target = new RenderTexture(Width, Height, 24, RenderTextureFormat.ARGBHalf);
            RenderTexture previousTarget = camera.targetTexture;
            RenderTexture previousActive = RenderTexture.active;
            try
            {
                camera.targetTexture = target;
                camera.Render();

                RenderTexture.active = target;
                var readback = new Texture2D(Width, Height, TextureFormat.RGBAHalf, false);
                readback.ReadPixels(new Rect(0, 0, Width, Height), 0, 0);
                readback.Apply();

                // HDRの値を表示用のsRGBへ変換して保存します（8bit直描画では小さな光点が落ちるため）。
                Color[] pixels = readback.GetPixels();
                for (int index = 0; index < pixels.Length; index++)
                {
                    Color color = pixels[index];
                    pixels[index] = new Color(
                        Mathf.Clamp01(Mathf.LinearToGammaSpace(color.r)),
                        Mathf.Clamp01(Mathf.LinearToGammaSpace(color.g)),
                        Mathf.Clamp01(Mathf.LinearToGammaSpace(color.b)),
                        1f);
                }

                var output = new Texture2D(Width, Height, TextureFormat.RGB24, false);
                output.SetPixels(pixels);
                output.Apply();
                File.WriteAllBytes(Path.Combine(s_OutDir, fileName), output.EncodeToPNG());
                UnityEngine.Object.DestroyImmediate(output);
                UnityEngine.Object.DestroyImmediate(readback);
                Note("captured=" + fileName + " camera=" + camera.name);
            }
            finally
            {
                camera.targetTexture = previousTarget;
                RenderTexture.active = previousActive;
                target.Release();
                UnityEngine.Object.DestroyImmediate(target);
            }
        }

        private static void Note(string line)
        {
            s_Lines.Add(line);
            Debug.Log("[OasisRadialVfxProbe] " + line);
        }

        private static void Finish(int exitCode)
        {
            EditorApplication.update -= Step;
            File.WriteAllText(Path.Combine(s_OutDir, "summary.txt"), string.Join(Environment.NewLine, s_Lines),
                new UTF8Encoding(false));
            EditorApplication.Exit(exitCode);
        }
    }
}
