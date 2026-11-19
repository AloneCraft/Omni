using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace Omni.Editor.Manager.Issues
{
    /// <summary>隔離プロジェクトで明示した ROI の描画差を反復し、対象を外した対照も測ります。</summary>
    public static class OmniIssueValidation
    {
        [Serializable] internal sealed class Observation
        {
            public int schema = 1;
            public string status = "Unavailable", sceneSha256, unity, urp, errorType;
            public RectInt roi;
            public int width, height;
            public float threshold, first, repeat, withoutTargets, targetContribution;
            public float originalImageMean = -1f;
            public bool expectFixed;
            public string originalSha256;
            public string pipelineProfile, graphicsApi, colorSpace;
            public long[] removed;
            public int revertedTrials;
        }

        internal static string Digest(byte[] bytes)
        {
            using var sha = SHA256.Create();
            return BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-", "").ToLowerInvariant();
        }

        /// <summary>batchmode の独立プロジェクト入口。終了 0 は指定した症状または修正後期待の成立です。</summary>
        public static void ValidateReproduction()
        {
            const string scenePath = "Assets/MinimalReproduction.unity";
            const string marker = "ProjectSettings/OmniIssueWorkspace.txt";
            if (!Application.isBatchMode || !File.Exists(marker) || File.ReadAllText(marker) != "omni-issue/1" || !File.Exists(scenePath))
                throw new InvalidOperationException("生成した隔離プロジェクトから batchmode で実行してください。");
            var observation = new Observation { unity = Application.unityVersion,
                urp = UnityEditor.PackageManager.PackageInfo.FindForPackageName("com.unity.render-pipelines.universal")?.version };
            string[] args = System.Environment.GetCommandLineArgs();
            string Argument(string key)
            {
                int i = Array.IndexOf(args, key);
                if (i < 0 || i + 1 == args.Length) throw new ArgumentException(key);
                return args[i + 1];
            }
            try
            {
                byte[] original = File.ReadAllBytes(scenePath);
                observation.originalSha256 = observation.sceneSha256 = Digest(original);
                int[] roi = Argument("-omniIssueRoi").Split(',').Select(n => int.Parse(n, CultureInfo.InvariantCulture)).ToArray();
                if (roi.Length != 4) throw new ArgumentException("ROI");
                observation.roi = new RectInt(roi[0], roi[1], roi[2], roi[3]);
                observation.threshold = float.Parse(Argument("-omniIssueThreshold"), CultureInfo.InvariantCulture);
                if (!(observation.threshold > 0 && observation.threshold <= 255)) throw new ArgumentException("threshold");
                observation.expectFixed = args.Contains("-omniIssueFixed");
                var size = File.ReadAllText("ProjectSettings/OmniIssueResolution.txt").Trim().Split(',');
                observation.width = int.Parse(size[0], CultureInfo.InvariantCulture);
                observation.height = int.Parse(size[1], CultureInfo.InvariantCulture);
                if (size.Length != 2 || observation.width < 1 || observation.height < 1 ||
                    observation.width > 1920 || observation.height > 1920) throw new InvalidDataException("解像度が範囲外です。");
                var seed = EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Single);
                observation.graphicsApi = SystemInfo.graphicsDeviceType.ToString();
                observation.colorSpace = QualitySettings.activeColorSpace.ToString();
                bool useProjectSettings = args.Contains("-omniIssueProjectPipeline");
                observation.pipelineProfile = useProjectSettings ? "ProjectPipeline" : "DefaultUrp/1";
                var previousDefault = GraphicsSettings.defaultRenderPipeline;
                var previousQuality = QualitySettings.renderPipeline;
                string temporaryFolder = null;
                try
                {
                    if (!useProjectSettings)
                    {
                        // 受入も同じ基準で再実行します。試行中の Scene 切り替えを越えて参照を維持します。
                        temporaryFolder = AssetDatabase.GUIDToAssetPath(AssetDatabase.CreateFolder("Assets", "IssuePipeline-" + Guid.NewGuid().ToString("N")));
                        if (string.IsNullOrEmpty(temporaryFolder)) throw new IOException("隔離先に URP の作業領域を作成できません。");
                        var renderer = ScriptableObject.CreateInstance<UniversalRendererData>();
                        AssetDatabase.CreateAsset(renderer, temporaryFolder + "/Renderer.asset");
                        var pipeline = UniversalRenderPipelineAsset.Create(renderer);
                        AssetDatabase.CreateAsset(pipeline, temporaryFolder + "/Pipeline.asset");
                        GraphicsSettings.defaultRenderPipeline = pipeline;
                        QualitySettings.renderPipeline = pipeline;
                    }
                    Observe(seed, observation);
                    if (args.Contains("-omniIssueMinimize") && !observation.expectFixed && observation.status == "Reproduced")
                        Minimize(original, seed, observation);
                }
                finally
                {
                    if (!string.IsNullOrEmpty(temporaryFolder))
                    {
                        QualitySettings.renderPipeline = previousQuality;
                        GraphicsSettings.defaultRenderPipeline = previousDefault;
                        AssetDatabase.DeleteAsset(temporaryFolder);
                    }
                }
            }
            catch (Exception e)
            {
                observation.status = "Unavailable";
                observation.errorType = e.GetType().Name;
                Debug.LogException(e);
            }
            File.WriteAllText("issue-validation.json", JsonUtility.ToJson(observation, true));
            EditorApplication.Exit(observation.status == (observation.expectFixed ? "Fixed" : "Reproduced") ? 0 : 2);
        }

        private static void Minimize(byte[] original, Scene seed, Observation observation)
        {
            long[] candidates = seed.GetRootGameObjects().Where(o => o.name == "Candidate" && o.GetComponent<Renderer>() != null)
                .Select(o => checked((long)GlobalObjectId.GetGlobalObjectIdSlow(o).targetObjectId)).OrderBy(id => id).ToArray();
            var removed = new List<long>();
            string trials = "Assets/IssueTrials-" + Guid.NewGuid().ToString("N");
            Directory.CreateDirectory(trials);
            string accepted = seed.path;
            foreach (long candidate in candidates)
            {
                if (removed.Count + 1 == candidates.Length) break;
                var trial = removed.Append(candidate).ToArray();
                byte[] bytes = OmniIssueReduction.Remove(original, trial);
                string path = trials + "/Trial-" + candidate + ".unity";
                File.WriteAllBytes(path, bytes);
                AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);
                Observe(EditorSceneManager.OpenScene(path, OpenSceneMode.Single), observation);
                if (observation.status == "Reproduced")
                {
                    removed.Add(candidate);
                    accepted = path;
                }
                else observation.revertedTrials++;
            }
            // 失敗した試行は採用せず、最終ファイルを再ロードして同じ対照を測ります。
            Observe(EditorSceneManager.OpenScene(accepted, OpenSceneMode.Single), observation);
            observation.sceneSha256 = Digest(File.ReadAllBytes(accepted));
            observation.removed = removed.ToArray();
        }

        private static void Observe(Scene scene, Observation observation)
        {
            var roots = scene.GetRootGameObjects();
            var camera = roots.SelectMany(o => o.GetComponentsInChildren<Camera>()).Single();
            var renderers = roots.SelectMany(o => o.GetComponentsInChildren<Renderer>()).Where(r => r.enabled).ToArray();
            if (renderers.Length == 0) throw new InvalidOperationException("候補 Renderer がありません。");
            var previous = camera.targetTexture;
            var viewport = RenderTexture.GetTemporary(observation.width, observation.height, 24);
            try
            {
                camera.targetTexture = viewport;
                var first = OmniIssueCapture.Take(camera);
                var repeat = OmniIssueCapture.Take(camera);
                observation.first = Mean(first.Standard, first.Omni, observation.roi);
                observation.repeat = Mean(repeat.Standard, repeat.Omni, observation.roi);
                try
                {
                    foreach (var renderer in renderers) renderer.enabled = false;
                    var control = OmniIssueCapture.Take(camera);
                    observation.withoutTargets = Mean(control.Standard, control.Omni, observation.roi);
                    observation.targetContribution = Mathf.Max(Mean(first.Standard, control.Standard, observation.roi),
                        Mean(first.Omni, control.Omni, observation.roi));
                }
                finally { foreach (var renderer in renderers) renderer.enabled = true; }
                observation.status = Verdict(observation);
            }
            finally
            {
                camera.targetTexture = previous;
                RenderTexture.ReleaseTemporary(viewport);
            }
        }

        internal static string Verdict(Observation result)
        {
            bool PixelMean(float value) => value >= 0 && value <= 255;
            if (!PixelMean(result.first) || !PixelMean(result.repeat) ||
                !PixelMean(result.withoutTargets) || !PixelMean(result.targetContribution)) return "Inconclusive";
            if (!(result.threshold > 0 && result.threshold <= 255 && result.targetContribution > 1 &&
                result.withoutTargets < result.threshold)) return "Inconclusive";
            if (result.first >= result.threshold && result.repeat >= result.threshold) return "Reproduced";
            if (result.first < result.threshold && result.repeat < result.threshold)
                return result.expectFixed ? "Fixed" : "NotReproduced";
            return "Inconclusive";
        }

        internal static float Mean(byte[] a, byte[] b, RectInt roi)
        {
            var left = new Texture2D(2, 2);
            var right = new Texture2D(2, 2);
            try
            {
                if (!left.LoadImage(a) || !right.LoadImage(b) || left.width != right.width || left.height != right.height ||
                    roi.x < 0 || roi.y < 0 || roi.width <= 0 || roi.height <= 0 ||
                    (long)roi.x + roi.width > left.width || (long)roi.y + roi.height > left.height)
                    throw new ArgumentException("ROI は画像の内側で、原点は左下です。");
                var l = left.GetPixels32();
                var r = right.GetPixels32();
                long sum = 0;
                for (int y = roi.yMin; y < roi.yMax; y++)
                for (int x = roi.xMin; x < roi.xMax; x++)
                {
                    int i = y * left.width + x;
                    sum += Math.Abs(l[i].r - r[i].r) + Math.Abs(l[i].g - r[i].g) + Math.Abs(l[i].b - r[i].b);
                }
                return (float)(sum / (3.0 * roi.width * roi.height));
            }
            finally { UnityEngine.Object.DestroyImmediate(left); UnityEngine.Object.DestroyImmediate(right); }
        }
    }
}
