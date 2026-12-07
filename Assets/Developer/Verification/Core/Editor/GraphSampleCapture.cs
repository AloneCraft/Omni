using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Omni.Verification.Editor
{
    /// <summary>
    /// Shader Graph の見本の Scene を、主 Camera で Radial 有効と標準の両方について撮影します（Edit Mode のまま。Play は不要）。
    /// 画像は <c>Logs/OmniShaderGraphSamples/&lt;RunId&gt;/</c> に、線形 HDR の EXR と閲覧用の PNG で保存します。
    /// 撮影の間だけシェーダーの非同期コンパイルを止めます（初めて描くシェーダーが写らないことがあるため）。
    /// </summary>
    public static class GraphSampleCapture
    {
        public const int Width = 1280;
        public const int Height = 720;

        [OmniVerificationSceneAction(GraphSamplePaths.SceneFolderRelative + "/", "撮影", Order = 0,
            Tooltip = "主 Camera で Radial 有効と標準の両方を撮影します（Logs/OmniShaderGraphSamples）。")]
        private static string CaptureAction(string scenePath)
        {
            GraphSampleFixture fixture = FindFixture(SceneManager.GetSceneByPath(scenePath));
            if (fixture == null) return "この Scene に Shader Graph の見本の部品がありません。";
            OmniVerificationEditorRoutine.Start(CaptureRoutine(fixture, NewRunId(), paths => Debug.Log("[GraphSample] 撮影: " + string.Join(", ", paths))));
            return "撮影を始めました（結果は Console と Logs/OmniShaderGraphSamples）。";
        }

        /// <summary>全ての見本の Scene を順に開いて撮影し、保存した画像の一覧を <paramref name="done"/> へ渡します。開いていた Scene の構成は戻します。</summary>
        public static IEnumerator CaptureAllRoutine(Action<string> done)
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) throw new InvalidOperationException("Play Mode を終えてから実行してください。");
            string runId = NewRunId();
            SceneSetup[] previous = EditorSceneManager.GetSceneManagerSetup();
            bool restore = previous.Length > 0 && previous.All(setup => !string.IsNullOrEmpty(setup.path));
            var saved = new List<string>();
            try
            {
                foreach (string path in Directory.GetFiles(GraphSamplePaths.SceneFolder, "*.unity").Select(p => p.Replace('\\', '/')).OrderBy(p => p, StringComparer.Ordinal))
                {
                    Scene scene = EditorSceneManager.OpenScene(path, OpenSceneMode.Single);
                    GraphSampleRadialMaterials.Apply(scene);
                    GraphSampleFixture fixture = FindFixture(scene);
                    if (fixture != null) yield return CaptureRoutine(fixture, runId, saved.AddRange);
                }
            }
            finally
            {
                if (restore) EditorSceneManager.RestoreSceneManagerSetup(previous);
            }
            done?.Invoke("Shader Graph samples captured " + runId + ": " + string.Join(", ", saved));
        }

        /// <summary>開いている見本を、Radial 有効と標準で撮影します。Radial の有効／無効は終わったら元へ戻します。</summary>
        public static IEnumerator CaptureRoutine(GraphSampleFixture fixture, string runId, Action<IEnumerable<string>> done)
        {
            Camera camera = fixture.gameObject.scene.GetRootGameObjects()
                .SelectMany(root => root.GetComponentsInChildren<Camera>(true))
                .FirstOrDefault(candidate => candidate.CompareTag("MainCamera"))
                ?? throw new InvalidOperationException("見本の主 Camera がありません。");
            RadialCamera radial = camera.GetComponent<RadialCamera>();
            Renderer target = fixture.HandWritten != null ? fixture.HandWritten : fixture.Converted.FirstOrDefault(renderer => renderer != null);
            string directory = Path.Combine("Logs", "OmniShaderGraphSamples", runId);
            Directory.CreateDirectory(directory);
            var paths = new List<string>();
            bool previous = radial != null && radial.enabled;
            using (OmniVerificationEditorRoutine.SynchronousShaderCompilation())
            {
                try
                {
                    foreach (bool radialOn in new[] { true, false })
                    {
                        if (radial != null) radial.enabled = radialOn;
                        RadialGlobalRenderSystem.MarkDirty();
                        yield return OmniVerificationEditorRoutine.Frames(6);
                        string stem = fixture.Sample + (radialOn ? "_radial" : "_standard");
                        using (LightingVerificationCaptureService.CaptureHdr(camera, target, directory, stem, Width, Height,
                                   requireInputBuffers: false, captureRendererMask: false, previewDisplayColor: true))
                        {
                        }
                        paths.Add(Path.Combine(directory, stem + ".png"));
                    }
                }
                finally
                {
                    if (radial != null) radial.enabled = previous;
                    RadialGlobalRenderSystem.MarkDirty();
                }
            }
            done?.Invoke(paths);
        }

        private static GraphSampleFixture FindFixture(Scene scene)
        {
            if (!scene.IsValid() || !scene.isLoaded) return null;
            return scene.GetRootGameObjects().SelectMany(root => root.GetComponentsInChildren<GraphSampleFixture>(true)).FirstOrDefault();
        }

        private static string NewRunId() => DateTime.Now.ToString("yyyyMMdd-HHmmss", System.Globalization.CultureInfo.InvariantCulture);
    }
}
