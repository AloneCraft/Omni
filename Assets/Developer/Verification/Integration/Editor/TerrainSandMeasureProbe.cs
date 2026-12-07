using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Omni.Editor.Manager;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.VFX;

namespace Omni.Verification.Editor
{
    /// <summary>
    /// <c>VFXG_Terrain_Sand</c> だけの検証シーンを、標準または対数（Radial）で Play Mode にし、
    /// 同じ再生時間で粒子数と画像を記録します。
    /// <para>
    /// 実行: 環境変数を設定してから
    /// <c>Unity.exe -batchMode -projectPath &lt;Project&gt; -executeMethod
    /// Omni.Verification.Editor.TerrainSandMeasureProbe.Run -logFile &lt;log&gt;</c>。
    /// 環境変数: <c>OMNI_TSAND_SCENE</c>（Assets からのパス）、<c>OMNI_TSAND_MODE</c>（standard|radial）、
    /// <c>OMNI_TSAND_OUT</c>（出力先）、<c>OMNI_TSAND_SECONDS</c>（再生秒数、既定 10）。
    /// </para>
    /// </summary>
    public static class TerrainSandMeasureProbe
    {
        private const string SceneVariable = "OMNI_TSAND_SCENE";
        private const string ModeVariable = "OMNI_TSAND_MODE";
        private const string OutVariable = "OMNI_TSAND_OUT";
        private const string SecondsVariable = "OMNI_TSAND_SECONDS";
        private const int Width = 1280;
        private const int Height = 720;
        private const float SampleEarlySeconds = 5f;
        private const float BootTimeoutSeconds = 1500f;

        /// <summary>Play に入ってから、再生秒数に加えて待つ上限（実時間の秒）。Play 中に止まっても batch の Editor を終わらせる。</summary>
        internal const float PlayTimeoutMarginSeconds = 600f;

        // Play に入るときの Domain Reload で static は消えるので、記録の行は SessionState にも置いて引き継ぐ。
        private const string LinesSessionKey = "Omni.Verification.TerrainSandMeasureProbe.Lines";

        private static readonly List<string> s_Lines = new List<string>();
        private static bool s_Finished;
        private static bool s_EarlySampled;
        private static float s_PlayStart = -1f;
        private static float s_PlayStartRealtime = -1f;

        [InitializeOnLoadMethod]
        private static void Subscribe()
        {
            if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable(OutVariable)))
            {
                return;
            }

            s_Finished = false;
            s_EarlySampled = false;
            s_PlayStart = -1f;
            s_PlayStartRealtime = -1f;
            s_Lines.Clear();
            string saved = SessionState.GetString(LinesSessionKey, string.Empty);
            if (saved.Length > 0)
            {
                s_Lines.AddRange(saved.Split('\n'));
            }

            EditorApplication.update -= Tick;
            EditorApplication.update += Tick;
        }

        /// <summary>シーンを開き、対数なら切替えてから Play Mode に入ります。</summary>
        public static void Run()
        {
            string scenePath = Required(SceneVariable);
            string mode = Required(ModeVariable).ToLowerInvariant();
            Directory.CreateDirectory(Required(OutVariable));

            EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Single);
            if (mode == "radial")
            {
                RadialRenderingSwitch.RadialRenderingSwitchResult result =
                    RadialRenderingSwitch.TrySwitch(RadialRenderingSwitch.RenderingMode.Logarithmic);
                if (!result.Succeeded)
                {
                    WriteAndExit("switch failed: " + result.Reason, 1);
                    return;
                }
            }
            else if (mode != "standard")
            {
                WriteAndExit("unknown mode: " + mode, 1);
                return;
            }

            Note("scene=" + scenePath + " mode=" + mode);
            EditorApplication.EnterPlaymode();
        }

        private static void Tick()
        {
            if (s_Finished)
            {
                return;
            }

            RunGuarded(TickBody, WriteAndExit);
        }

        /// <summary>
        /// <paramref name="body"/> を実行し、例外が出たら理由を付けて <paramref name="exit"/>（終了コード 1）で終えます。
        /// 撮影などで例外が出たまま -batchMode の Editor が終わらず、毎フレーム同じ失敗を繰り返すのを防ぐ。
        /// </summary>
        internal static void RunGuarded(Action body, Action<string, int> exit)
        {
            try
            {
                body();
            }
            catch (Exception exception)
            {
                exit("failed: " + exception, 1);
            }
        }

        /// <summary>Play に入った実時間 <paramref name="playStartRealtime"/> から、再生秒数と余裕を超えたかを返します。</summary>
        internal static bool PlayTimedOut(float playStartRealtime, float nowRealtime, float seconds)
        {
            return nowRealtime - playStartRealtime > seconds + PlayTimeoutMarginSeconds;
        }

        private static void TickBody()
        {
            if (!EditorApplication.isPlaying)
            {
                if (Time.realtimeSinceStartup > BootTimeoutSeconds)
                {
                    WriteAndExit("timed out before Play Mode", 3);
                }

                return;
            }

            if (s_PlayStart < 0f)
            {
                s_PlayStart = Time.time;
                s_PlayStartRealtime = Time.realtimeSinceStartup;
                Note("play started");
            }

            float played = Time.time - s_PlayStart;
            float seconds = ReadSeconds();
            if (PlayTimedOut(s_PlayStartRealtime, Time.realtimeSinceStartup, seconds))
            {
                WriteAndExit("timed out in Play Mode (played=" + played.ToString("F2") + "s)", 3);
                return;
            }

            if (!s_EarlySampled && played >= SampleEarlySeconds)
            {
                s_EarlySampled = true;
                Observe("t" + SampleEarlySeconds);
            }

            if (played >= seconds)
            {
                Observe("t" + seconds);
                Capture("frame.png");
                WriteAndExit("done", 0);
            }
        }

        private static float ReadSeconds()
        {
            string value = Environment.GetEnvironmentVariable(SecondsVariable);
            return float.TryParse(value, out float parsed) && parsed > SampleEarlySeconds ? parsed : 10f;
        }

        private static void Observe(string label)
        {
            VisualEffect[] effects = UnityEngine.Object.FindObjectsByType<VisualEffect>(FindObjectsInactive.Exclude);
            int enabled = 0;
            long alive = 0;
            foreach (VisualEffect effect in effects)
            {
                if (!effect.isActiveAndEnabled)
                {
                    continue;
                }

                enabled++;
                alive += effect.aliveParticleCount;
            }

            Note($"{label}: visualEffects={effects.Length} enabled={enabled} aliveParticles={alive} " +
                 $"time={Time.time:F2}");
        }

        private static void Capture(string fileName)
        {
            Camera camera = Camera.main;
            if (camera == null)
            {
                throw new InvalidOperationException("Camera.main is missing");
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
                File.WriteAllBytes(Path.Combine(Required(OutVariable), fileName), output.EncodeToPNG());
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
            SessionState.SetString(LinesSessionKey, string.Join("\n", s_Lines));
            Debug.Log("[TerrainSandMeasureProbe] " + line);
        }

        private static void WriteAndExit(string message, int exitCode)
        {
            if (s_Finished)
            {
                return;
            }

            s_Finished = true;
            Note(message);
            string outDir = Environment.GetEnvironmentVariable(OutVariable);
            if (!string.IsNullOrEmpty(outDir))
            {
                Directory.CreateDirectory(outDir);
                File.WriteAllText(Path.Combine(outDir, "summary.txt"), string.Join(Environment.NewLine, s_Lines),
                    new UTF8Encoding(false));
            }

            EditorApplication.update -= Tick;
            if (EditorApplication.isPlaying)
            {
                EditorApplication.isPlaying = false;
            }

            EditorApplication.Exit(exitCode);
        }

        private static string Required(string variable)
        {
            string value = Environment.GetEnvironmentVariable(variable);
            if (string.IsNullOrEmpty(value))
            {
                throw new InvalidOperationException("Environment variable is required: " + variable);
            }

            return value;
        }
    }
}
