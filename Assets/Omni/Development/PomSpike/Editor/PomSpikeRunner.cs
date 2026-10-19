using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Omni;
using PomSpike;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace PomSpike.Editor
{
    /// <summary>
    /// Radial 有効/無効 × 視線 × 引き継ぎ位置 × 方式 を撮り、実メッシュ(参照)との色・深度・論理距離の差を測ります。
    /// -batchmode -executeMethod PomSpike.Editor.PomSpikeRunner.RunCommandLine で実行します。結果は TestResults/PomSpike/(実行ID)/。
    /// </summary>
    public static class PomSpikeRunner
    {
        const int W = 960, H = 540;
        static readonly float[] BandEdges = { 0f, 2f, 4f, 8f, 16f, 1000f };
        static readonly string[] BandNames = { "0-2m", "2-4m", "4-8m", "8-16m", "16m-" };

        struct View { public string name; public float height; public float lookZ; }
        struct RadialSetting { public string name; public bool on; public float viewScale; }

        static readonly View[] Views =
        {
            new View { name = "standFar",   height = 1.7f, lookZ = 12f },
            new View { name = "standDown",  height = 1.7f, lookZ = 0.8f },
            new View { name = "crawlGraze", height = 0.3f, lookZ = 6f },
        };
        static readonly RadialSetting[] Radials =
        {
            new RadialSetting { name = "off", on = false, viewScale = 1f },
            new RadialSetting { name = "M1", on = true, viewScale = 1f },
            new RadialSetting { name = "M1000", on = true, viewScale = 1000f },
        };
        static readonly float[] SeamZ = { 1f, 3f, 6f, 12f };

        static string s_OutDir;
        static StringBuilder s_Report;
        static StringBuilder s_Csv;
        static IEnumerator s_Routine;
        static bool s_Quit;

        const string ActiveKey = "PomSpike.Active";
        const string OutDirKey = "PomSpike.OutDir";
        const string QuitKey = "PomSpike.Quit";

        const string VideoKey = "PomSpike.Video";

        /// <summary>デモ動画用: 60秒・30fps の連番PNG(左=平面のまま、右=POM、Radial M=1000)を出力します。</summary>
        public static void RecordVideoCommandLine()
        {
            SessionState.SetBool(LoadKey, false);
            s_Quit = true;
            SessionState.SetBool(QuitKey, true);
            SessionState.SetBool(VideoKey, true);
            Start();
        }

        const string BrgKey = "PomSpike.BrgFollow";

        /// <summary>Scene BRG が Material 変更に追従するかを経路ごとに測ります(PomSpikeBrgFollow)。</summary>
        public static void RunBrgFollowCommandLine()
        {
            s_Quit = true;
            SessionState.SetBool(QuitKey, true);
            SessionState.SetBool(VideoKey, false);
            SessionState.SetBool(LoadKey, false);
            SessionState.SetBool(BrgKey, true);
            Start();
        }

        const string Brg2Key = "PomSpike.BrgFollow2";

        /// <summary>BRG追従の補足実験(保存だけで自動再生成されるか、有効化前のMPB)。</summary>
        public static void RunBrgFollow2CommandLine()
        {
            s_Quit = true;
            SessionState.SetBool(QuitKey, true);
            SessionState.SetBool(VideoKey, false);
            SessionState.SetBool(LoadKey, false);
            SessionState.SetBool(BrgKey, false);
            SessionState.SetBool(Brg2Key, true);
            Start();
        }

        const string LoadKey = "PomSpike.Load";
        const string RebuiltKey = "PomSpike.Rebuilt";

        /// <summary>層数・方式ごとの描画時間(1920x1080、同期読み戻し付き)を測り、load.csv に出します。Sceneも作り直します。</summary>
        public static void RunLoadCommandLine()
        {
            s_Quit = true;
            SessionState.SetBool(QuitKey, true);
            SessionState.SetBool(VideoKey, false);
            SessionState.SetBool(LoadKey, true);
            SessionState.SetBool(RebuiltKey, false);
            Start();
        }

        public static void RunCommandLine()
        {
            SessionState.SetBool(LoadKey, false);
            SessionState.SetBool(VideoKey, false);
            s_Quit = true;
            SessionState.SetBool(QuitKey, true);
            Start();
        }

        // Scene を開いた直後に Omni 側の処理が強制ドメインリロードを起こし、静的な更新ループが消える(2回観測)。
        // リロード後も SessionState の印から最初からやり直す。
        [InitializeOnLoadMethod]
        static void ResumeAfterDomainReload()
        {
            if (!SessionState.GetBool(ActiveKey, false) || s_Routine != null) return;
            s_Quit = SessionState.GetBool(QuitKey, false);
            BeginRun(SessionState.GetString(OutDirKey, ""));
        }

        [MenuItem("Window/Omni Development/Pom Spike/Run")]
        public static void Start()
        {
            string runId = DateTime.Now.ToString("yyyyMMdd-HHmmss");
            BeginRun(Path.Combine(Directory.GetCurrentDirectory(), "TestResults", "PomSpike", runId));
        }

        static void BeginRun(string outDir)
        {
            s_OutDir = outDir;
            SessionState.SetBool(ActiveKey, true);
            SessionState.SetString(OutDirKey, outDir);
            Directory.CreateDirectory(s_OutDir);
            s_Report = new StringBuilder();
            s_Csv = new StringBuilder("radial,view,seamZ,mode,band,source,n,colorMean,colorOver32Pct,distMeanMm,distP99Mm,distMaxMm,hitMeanMm,hitP99Mm,hitMaxMm,depthRawMax,holesDebug,holesColor\n");
            s_Routine = WithEditMode(SelectRoutine());
            EditorApplication.update += Tick;
        }

        // 起動時に前回のScene(別セッションの検証Scene)がPlay Modeへ入ることがある。測定はEdit Modeで行うので先に抜ける。
        static IEnumerator WithEditMode(IEnumerator inner)
        {
            for (int i = 0; i < 5; i++) yield return null;
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                Log("Editor is in (or entering) Play Mode at startup; leaving it.");
                EditorApplication.isPlaying = false;
                while (EditorApplication.isPlayingOrWillChangePlaymode || EditorApplication.isPlaying || EditorApplication.isCompiling) yield return null;
                for (int i = 0; i < 5; i++) yield return null;
            }
            while (inner.MoveNext()) yield return inner.Current;
        }

        static IEnumerator SelectRoutine()
        {
            return SessionState.GetBool(Brg2Key, false)
                ? PomSpikeBrgFollow.Run2(Log, c => Render(c, false, new Color(0.03f, 0.04f, 0.08f, 1)).color)
                : SessionState.GetBool(BrgKey, false)
                ? PomSpikeBrgFollow.Run(Log, c => Render(c, false, new Color(0.03f, 0.04f, 0.08f, 1)).color)
                : SessionState.GetBool(LoadKey, false) ? RunLoad() : SessionState.GetBool(VideoKey, false) ? RunVideo() : Run();
        }

        static void Tick()
        {
            try
            {
                if (!s_Routine.MoveNext()) Finish(0);
            }
            catch (Exception e)
            {
                Debug.LogError("[PomSpike] " + e);
                File.WriteAllText(Path.Combine(s_OutDir, "error.txt"), e.ToString());
                Finish(1);
            }
        }

        static void Finish(int code)
        {
            EditorApplication.update -= Tick;
            SessionState.SetBool(ActiveKey, false);
            File.WriteAllText(Path.Combine(s_OutDir, "report.txt"), s_Report.ToString());
            File.WriteAllText(Path.Combine(s_OutDir, "result.csv"), s_Csv.ToString());
            Debug.Log("[PomSpike] done " + s_OutDir);
            if (s_Quit) EditorApplication.Exit(code);
        }

        static void Log(string line)
        {
            s_Report.AppendLine(line);
            Debug.Log("[PomSpike] " + line);
        }

        sealed class Frame
        {
            public Color32[] color;
            public float[] r, g, b, a;
        }

        static IEnumerator Run()
        {
            if (!File.Exists(PomSpikeSceneBuilder.ScenePath)) PomSpikeSceneBuilder.BuildScene();
            EditorSceneManager.OpenScene(PomSpikeSceneBuilder.ScenePath, OpenSceneMode.Single);
            yield return null;
            // Scene BRG は材質の複製(sidecar)を描き、Material.SetFloat に追従しない。Legacyへ固定して撮る。
            Omni.BatchRendering.RadialSceneBatchRendererService.SetMode(Omni.BatchRendering.RadialSceneBatchBackendMode.Legacy);
            Omni.BatchRendering.RadialSceneBatchRendererService.ProcessPendingChanges();
            Log("Scene BRG active=" + Omni.BatchRendering.RadialSceneBatchRendererService.IsActive);
            yield return null;
            var cam = GameObject.Find("Cam").GetComponent<Camera>();
            var quad = GameObject.Find("PomQuad").GetComponent<MeshRenderer>();
            var patch = GameObject.Find("MeshPatch").GetComponent<MeshRenderer>();
            Material pomMat = quad.sharedMaterial, meshMat = patch.sharedMaterial;
            Log("PomSpike run " + DateTime.Now + " Unity " + Application.unityVersion + " " + SystemInfo.graphicsDeviceType + " / " + SystemInfo.graphicsDeviceName);
            foreach (var rs in Radials)
            {
                foreach (var v in Views)
                {
                    SetCamera(cam, v);
                    ApplyRadial(cam, rs);
                    for (int i = 0; i < 3; i++) yield return null;

                    // 参照: 実メッシュだけ(z 24 mまで)
                    quad.enabled = false; patch.enabled = true;
                    ConfigMesh(meshMat, 24.5f);
                    Render(cam, true);
                    Render(cam, false);
                    Frame refDbg = Render(cam, true);
                    Frame refCol = Render(cam, false);
                    string tag = rs.name + "_" + v.name;
                    SavePng(refCol, tag + "_ref.png");
                    int covered = 0, logicalFlag = 0;
                    for (int p = 0; p < refDbg.b.Length; p++)
                    {
                        if (refDbg.b[p] > 0.5f) { covered++; if (((int)refDbg.b[p] & 1) == 1) logicalFlag++; }
                    }
                    Log($"[{tag}] ref covered={covered} ({100.0 * covered / refDbg.b.Length:F1}%) logicalTransformFlag={logicalFlag}");
                    LogStats(refDbg, tag);
                    SanityCheck(cam, refDbg, tag);

                    foreach (float seam in SeamZ)
                    {
                        for (int mode = 0; mode <= 2; mode++)
                        {
                            quad.enabled = true; patch.enabled = true;
                            ConfigMesh(meshMat, seam);
                            ConfigPom(pomMat, mode, seam);
                            Render(cam, true); // warm-up
                            Frame dbg = Render(cam, true);
                            Frame col = Render(cam, false);
                            if (Mathf.Approximately(seam, 3f) || Mathf.Approximately(seam, 1f))
                            {
                                SavePng(col, $"{tag}_seam{seam:0}_mode{mode}.png");
                                SaveDiffPng(col, refCol, $"{tag}_seam{seam:0}_mode{mode}_diff4x.png");
                            }
                            Compare(rs.name, v.name, seam, mode, refDbg, refCol, dbg, col);
                            if (mode == 2 && rs.on && rs.viewScale > 100f && (Mathf.Approximately(seam, 3f) || Mathf.Approximately(seam, 1f)))
                                LogHoles(refDbg, dbg, col, $"{tag}_seam{seam:0}");
                        }
                        yield return null;
                    }
                }
            }
            // 層数の感度(Radial M=1000、引き継ぎ3m、深度補正あり)
            ApplyRadial(cam, Radials[2]);
            foreach (var v in Views)
            {
                SetCamera(cam, v);
                for (int i = 0; i < 3; i++) yield return null;
                quad.enabled = false; patch.enabled = true;
                ConfigMesh(meshMat, 24.5f);
                Render(cam, true); Render(cam, false);
                Frame refDbg = Render(cam, true);
                Frame refCol = Render(cam, false);
                foreach (float steps in new[] { 16f, 32f, 128f, 256f })
                {
                    s_Steps = steps;
                    quad.enabled = true;
                    ConfigMesh(meshMat, 3f);
                    ConfigPom(pomMat, 2, 3f);
                    Render(cam, true);
                    Frame dbg = Render(cam, true);
                    Frame col = Render(cam, false);
                    Compare("M1000", v.name, 3f, 2, refDbg, refCol, dbg, col);
                }
                s_Steps = 64;
            }
            ResetMaterials(pomMat, meshMat);
            quad.enabled = true;
        }

        static IEnumerator RunLoad()
        {
            if (!SessionState.GetBool(RebuiltKey, false))
            {
                SessionState.SetBool(RebuiltKey, true);
                PomSpikeSceneBuilder.BuildScene();
            }
            EditorSceneManager.OpenScene(PomSpikeSceneBuilder.ScenePath, OpenSceneMode.Single);
            yield return null;
            Omni.BatchRendering.RadialSceneBatchRendererService.SetMode(Omni.BatchRendering.RadialSceneBatchBackendMode.Legacy);
            Omni.BatchRendering.RadialSceneBatchRendererService.ProcessPendingChanges();
            yield return null;
            var cam = GameObject.Find("Cam").GetComponent<Camera>();
            var quad = GameObject.Find("PomQuad").GetComponent<MeshRenderer>();
            var patch = GameObject.Find("MeshPatch").GetComponent<MeshRenderer>();
            Material pomMat = quad.sharedMaterial;
            cam.aspect = 16f / 9f;
            Log("load run " + DateTime.Now + " " + SystemInfo.graphicsDeviceName + " 1920x1080");
            var csv = new StringBuilder("radial,view,mode,steps,msPerFrame,fps\n");
            var rt = new RenderTexture(1920, 1080, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB) { antiAliasing = 1 };
            var one = new Texture2D(1, 1, TextureFormat.RGBA32, false);
            string[] modeNames = { "flat", "pomColor", "pomDepth", "realMesh" };
            foreach (var rs in new[] { Radials[0], Radials[2] })
            {
                foreach (var v in Views)
                {
                    SetCamera(cam, v);
                    cam.aspect = 16f / 9f;
                    ApplyRadial(cam, rs);
                    for (int i = 0; i < 3; i++) yield return null;
                    foreach (int mode in new[] { 0, 2, 3 })
                    {
                        float[] stepList = mode == 2 ? new[] { 8f, 16f, 32f, 64f, 128f, 256f, 512f } : new[] { 64f };
                        foreach (float st in stepList)
                        {
                            bool mesh = mode == 3;
                            quad.enabled = !mesh; patch.enabled = mesh;
                            pomMat.SetFloat("_PomMode", Mathf.Min(mode, 2)); pomMat.SetFloat("_PomClipSide", 0);
                            pomMat.SetFloat("_PomXMax", 2.1f); pomMat.SetFloat("_PomSteps", st); pomMat.SetFloat("_PomDebug", 0);
                            var meshMat = patch.sharedMaterial;
                            meshMat.SetFloat("_PomMode", 0); meshMat.SetFloat("_PomClipSide", 0); meshMat.SetFloat("_PomXMax", 2.1f); meshMat.SetFloat("_PomDebug", 0);
                            cam.targetTexture = rt; cam.enabled = true;
                            for (int i = 0; i < 5; i++) { cam.Render(); RenderTexture.active = rt; one.ReadPixels(new Rect(0, 0, 1, 1), 0, 0); }
                            var sw = System.Diagnostics.Stopwatch.StartNew();
                            const int n = 40;
                            for (int i = 0; i < n; i++) { cam.Render(); RenderTexture.active = rt; one.ReadPixels(new Rect(0, 0, 1, 1), 0, 0); }
                            sw.Stop();
                            cam.enabled = false; cam.targetTexture = null; RenderTexture.active = null;
                            double ms = sw.Elapsed.TotalMilliseconds / n;
                            csv.AppendLine($"{rs.name},{v.name},{modeNames[mode]},{(mode == 2 ? st.ToString("0") : "-")},{ms:F2},{1000.0 / ms:F0}");
                            Log($"load {rs.name} {v.name} {modeNames[mode]} steps={(mode == 2 ? st.ToString("0") : "-")}: {ms:F2} ms ({1000.0 / ms:F0} fps)");
                        }
                        yield return null;
                    }
                }
            }
            File.WriteAllText(Path.Combine(s_OutDir, "load.csv"), csv.ToString());
            UnityEngine.Object.DestroyImmediate(rt);
            quad.enabled = true; patch.enabled = false;
        }

        static IEnumerator RunVideo()
        {
            if (!File.Exists(PomSpikeSceneBuilder.ScenePath)) PomSpikeSceneBuilder.BuildScene();
            EditorSceneManager.OpenScene(PomSpikeSceneBuilder.ScenePath, OpenSceneMode.Single);
            yield return null;
            Omni.BatchRendering.RadialSceneBatchRendererService.SetMode(Omni.BatchRendering.RadialSceneBatchBackendMode.Legacy);
            Omni.BatchRendering.RadialSceneBatchRendererService.ProcessPendingChanges();
            yield return null;
            var cam = GameObject.Find("Cam").GetComponent<Camera>();
            var quad = GameObject.Find("PomQuad").GetComponent<MeshRenderer>();
            var patch = GameObject.Find("MeshPatch").GetComponent<MeshRenderer>();
            Material pomMat = quad.sharedMaterial;
            patch.enabled = false; quad.enabled = true;
            cam.aspect = W / (float)H;
            ApplyRadial(cam, Radials[2]);
            for (int i = 0; i < 3; i++) yield return null;
            string frames = Path.Combine(s_OutDir, "frames");
            Directory.CreateDirectory(frames);
            const int fps = 30, seconds = 60;
            for (int f = 0; f < fps * seconds; f++)
            {
                float t = f / (float)fps;
                float h = 0.3f + 1.4f * (0.5f - 0.5f * Mathf.Cos(2f * Mathf.PI * t / 30f));
                float x = 0.6f * Mathf.Sin(t * 0.21f);
                float z = t * 0.05f;
                Vector3 eye = new Vector3(x, h, z);
                Vector3 target = new Vector3(0.3f * Mathf.Sin(t * 0.13f), 0f, z + 6f);
                cam.transform.position = eye;
                cam.transform.rotation = Quaternion.LookRotation(target - eye, Vector3.up);
                var left = Frame2(cam, pomMat, 0, f == 0);
                var right = Frame2(cam, pomMat, 2, f == 0);
                var combo = new Color32[W * 2 * H];
                for (int y = 0; y < H; y++)
                {
                    Array.Copy(left, y * W, combo, y * W * 2, W);
                    Array.Copy(right, y * W, combo, y * W * 2 + W, W);
                }
                var tex = new Texture2D(W * 2, H, TextureFormat.RGBA32, false, false);
                tex.SetPixels32(combo);
                File.WriteAllBytes(Path.Combine(frames, $"f{f:D5}.png"), tex.EncodeToPNG());
                UnityEngine.Object.DestroyImmediate(tex);
                if (f % 120 == 0) { Log("video frame " + f); yield return null; }
            }
            Log("video frames done: " + frames);
        }

        static Color32[] Frame2(Camera cam, Material pomMat, int mode, bool warm)
        {
            pomMat.SetFloat("_PomMode", mode); pomMat.SetFloat("_PomClipSide", 0);
            pomMat.SetFloat("_PomXMax", 2.1f); pomMat.SetFloat("_PomSource", 2); pomMat.SetFloat("_PomSteps", 128);
            if (warm) Render(cam, false);
            cam.backgroundColor = new Color(0.03f, 0.04f, 0.08f, 1);
            return Render(cam, false, new Color(0.03f, 0.04f, 0.08f, 1)).color;
        }

        static void SetCamera(Camera cam, View v)
        {
            cam.aspect = W / (float)H;
            cam.transform.position = new Vector3(0, v.height, 0);
            cam.transform.rotation = Quaternion.LookRotation(new Vector3(0, -v.height, v.lookZ), Vector3.up);
        }

        static void ApplyRadial(Camera cam, RadialSetting rs)
        {
            var rc = RadialCamera.GetOrAdd(cam);
            rc.enabled = rs.on;
            if (rs.on) rc.SetViewScale(rs.viewScale);
        }

        static void ConfigMesh(Material m, float clipZ)
        {
            m.SetFloat("_PomMode", 0); m.SetFloat("_PomClipSide", -1); m.SetFloat("_PomClipZ", clipZ);
            m.SetFloat("_PomXMax", 1.95f); m.SetFloat("_PomSource", 1); m.SetFloat("_PomSteps", 64);
        }

        static float s_Steps = 64;
        static void ConfigPom(Material m, int mode, float clipZ)
        {
            m.SetFloat("_PomMode", mode); m.SetFloat("_PomClipSide", 1); m.SetFloat("_PomClipZ", clipZ);
            m.SetFloat("_PomXMax", 1.95f); m.SetFloat("_PomSource", 2); m.SetFloat("_PomSteps", s_Steps);
        }

        static void ResetMaterials(Material pom, Material mesh)
        {
            pom.SetFloat("_PomDebug", 0); mesh.SetFloat("_PomDebug", 0);
        }

        static Frame Render(Camera cam, bool debug, Color? background = null)
        {
            var pom = GameObject.Find("PomQuad").GetComponent<MeshRenderer>().sharedMaterial;
            var mesh = GameObject.Find("MeshPatch").GetComponent<MeshRenderer>().sharedMaterial;
            pom.SetFloat("_PomDebug", debug ? 1 : 0);
            mesh.SetFloat("_PomDebug", debug ? 1 : 0);
            var rt = debug
                ? new RenderTexture(W, H, 24, RenderTextureFormat.ARGBFloat, RenderTextureReadWrite.Linear)
                : new RenderTexture(W, H, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            rt.antiAliasing = 1;
            cam.targetTexture = rt;
            cam.backgroundColor = background ?? (debug ? new Color(0, 0, 0, 0) : new Color(1, 0, 1, 1));
            cam.enabled = true;
            cam.Render();
            cam.enabled = false;
            var prev = RenderTexture.active;
            RenderTexture.active = rt;
            var f = new Frame();
            if (debug)
            {
                var tex = new Texture2D(W, H, TextureFormat.RGBAFloat, false, true);
                tex.ReadPixels(new Rect(0, 0, W, H), 0, 0);
                var px = tex.GetPixelData<float>(0);
                int n = W * H;
                f.r = new float[n]; f.g = new float[n]; f.b = new float[n]; f.a = new float[n];
                for (int i = 0; i < n; i++)
                {
                    f.r[i] = px[i * 4]; f.g[i] = px[i * 4 + 1]; f.b[i] = px[i * 4 + 2]; f.a[i] = px[i * 4 + 3];
                }
                UnityEngine.Object.DestroyImmediate(tex);
            }
            else
            {
                var tex = new Texture2D(W, H, TextureFormat.RGBA32, false, false);
                tex.ReadPixels(new Rect(0, 0, W, H), 0, 0);
                f.color = tex.GetPixels32();
                UnityEngine.Object.DestroyImmediate(tex);
            }
            RenderTexture.active = prev;
            cam.targetTexture = null;
            rt.Release();
            UnityEngine.Object.DestroyImmediate(rt);
            return f;
        }

        static void LogStats(Frame f, string tag)
        {
            float[][] ch = { f.r, f.g, f.b, f.a };
            string[] names = { "r(depth)", "g(dist)", "b(flag)", "a(hit)" };
            for (int c = 0; c < 4; c++)
            {
                float mn = float.MaxValue, mx = float.MinValue; int nz = 0, nan = 0;
                foreach (float v in ch[c])
                {
                    if (float.IsNaN(v)) { nan++; continue; }
                    if (v != 0f) nz++;
                    mn = Mathf.Min(mn, v); mx = Mathf.Max(mx, v);
                }
                Log($"[{tag}] debug {names[c]} min={mn} max={mx} nonzero={nz} nan={nan}");
            }
        }

        // 参照(メッシュ)の論理距離が、平面(y=0)との交点距離と、最深(y=-amp)との交点距離の間に入る画素の割合。
        static void SanityCheck(Camera cam, Frame dbg, string tag)
        {
            int ok = 0, n = 0;
            for (int y = 0; y < H; y += 4)
            {
                for (int x = 0; x < W; x += 4)
                {
                    int i = y * W + x;
                    if (dbg.b[i] < 0.5f) continue;
                    Ray ray = cam.ViewportPointToRay(new Vector3((x + 0.5f) / W, (y + 0.5f) / H, 0));
                    if (ray.direction.y >= -1e-4f) continue;
                    float t0 = -ray.origin.y / ray.direction.y;
                    float t1 = (-PomSpikeSceneBuilder.Amplitude - ray.origin.y) / ray.direction.y;
                    n++;
                    float d = dbg.g[i];
                    if (d >= t0 - 0.002f && d <= t1 + 0.002f) ok++;
                }
            }
            Log($"[{tag}] sanity: mesh logical distance within [plane, plane-depth] = {ok}/{n}");
        }

        static void Compare(string radial, string view, float seam, int mode, Frame refDbg, Frame refCol, Frame dbg, Frame col)
        {
            int nb = BandNames.Length;
            var dist = new List<float>[nb, 3];
            var hit = new List<float>[nb, 3];
            var colorSum = new double[nb, 3];
            var colorOver = new int[nb, 3];
            var depthMax = new float[nb, 3];
            var matched = new List<float>[nb, 3];
            for (int b = 0; b < nb; b++) for (int s = 0; s < 3; s++) { dist[b, s] = new List<float>(); hit[b, s] = new List<float>(); matched[b, s] = new List<float>(); }
            int holesDbg = 0, holesCol = 0;
            for (int i = 0; i < W * H; i++)
            {
                bool refCov = refDbg.b[i] > 0.5f;
                if (!refCov) continue;
                bool compCov = dbg.b[i] > 0.5f;
                Color32 c = col.color[i];
                bool magenta = c.r > 250 && c.g < 5 && c.b > 250;
                if (!compCov) holesDbg++;
                if (magenta) holesCol++;
                if (!compCov) continue;
                int band = 0;
                float rd = refDbg.a[i];
                while (band < nb - 1 && rd >= BandEdges[band + 1]) band++;
                int src = ((int)dbg.b[i]) >> 1; // 1=mesh 2=POM
                if (src < 1 || src > 2) src = 0;
                dist[band, src].Add(Mathf.Abs(dbg.g[i] - refDbg.g[i]) * 1000f);
                hit[band, src].Add(Mathf.Abs(dbg.a[i] - refDbg.a[i]) * 1000f);
                depthMax[band, src] = Mathf.Max(depthMax[band, src], Mathf.Abs(dbg.r[i] - refDbg.r[i]));
                // 色の点が実メッシュと0.5mm以内で一致する画素だけ、書いた深度の相対差を見る(深度の符号化の誤差)。
                if (Mathf.Abs(dbg.a[i] - refDbg.a[i]) < 0.0005f && Mathf.Abs(dbg.g[i] - dbg.a[i]) < 1e-6f)
                    matched[band, src].Add(Mathf.Abs(dbg.r[i] - refDbg.r[i]) / Mathf.Max(refDbg.r[i], 1e-12f));
                Color32 rc = refCol.color[i];
                float cd = (Mathf.Abs(c.r - rc.r) + Mathf.Abs(c.g - rc.g) + Mathf.Abs(c.b - rc.b)) / 3f;
                colorSum[band, src] += cd;
                if (cd > 32f) colorOver[band, src]++;
            }
            for (int b = 0; b < nb; b++)
            {
                for (int s = 1; s <= 2; s++)
                {
                    int n = dist[b, s].Count;
                    if (n == 0) continue;
                    dist[b, s].Sort(); hit[b, s].Sort();
                    double dm = 0, hm = 0;
                    foreach (var d in dist[b, s]) dm += d;
                    foreach (var d in hit[b, s]) hm += d;
                    s_Csv.AppendLine(string.Join(",", radial, view, seam.ToString("0.#"), mode, BandNames[b], s == 1 ? "mesh" : "pom", n,
                        (colorSum[b, s] / n).ToString("F2"), (100.0 * colorOver[b, s] / n).ToString("F1"),
                        (dm / n).ToString("F2"), dist[b, s][(int)(n * 0.99)].ToString("F2"), dist[b, s][n - 1].ToString("F2"),
                        (hm / n).ToString("F2"), hit[b, s][(int)(n * 0.99)].ToString("F2"), hit[b, s][n - 1].ToString("F2"),
                        depthMax[b, s].ToString("E2"), Pct(matched[b, s], 0.99f), Pct(matched[b, s], 1f), matched[b, s].Count, holesDbg, holesCol, s_Steps));
                }
            }
        }

        // 継ぎ目の穴(参照では描かれているが合成では背景色の画素)の位置と、4近傍の由来(0=なし 1=メッシュ 2=POM)を記録する。
        static void LogHoles(Frame refDbg, Frame dbg, Frame col, string tag)
        {
            int shown = 0;
            for (int y = 0; y < H; y++)
            {
                for (int x = 0; x < W; x++)
                {
                    int i = y * W + x;
                    if (refDbg.b[i] < 0.5f || dbg.b[i] > 0.5f) continue;
                    int[] n = new int[4];
                    int[] dx = { -1, 1, 0, 0 }, dy = { 0, 0, -1, 1 };
                    for (int k = 0; k < 4; k++)
                    {
                        int xx = x + dx[k], yy = y + dy[k];
                        n[k] = xx < 0 || yy < 0 || xx >= W || yy >= H ? 0 : (dbg.b[yy * W + xx] > 0.5f ? ((int)dbg.b[yy * W + xx]) >> 1 : 0);
                    }
                    if (shown++ < 24)
                        Log($"[{tag}] hole x={x} y={y} refDist={refDbg.a[i]:F2}m refSrc=mesh neighbors(L,R,U,D)={n[0]},{n[1]},{n[2]},{n[3]}");
                }
            }
            Log($"[{tag}] holes total={shown}");
        }

        static string Pct(List<float> l, float q)
        {
            if (l.Count == 0) return "NA";
            l.Sort();
            return l[Mathf.Min(l.Count - 1, (int)(l.Count * q))].ToString("E2");
        }

        static void SavePng(Frame f, string name)
        {
            var tex = new Texture2D(W, H, TextureFormat.RGBA32, false, false);
            tex.SetPixels32(f.color);
            File.WriteAllBytes(Path.Combine(s_OutDir, name), tex.EncodeToPNG());
            UnityEngine.Object.DestroyImmediate(tex);
        }

        static void SaveDiffPng(Frame a, Frame b, string name)
        {
            var px = new Color32[a.color.Length];
            for (int i = 0; i < px.Length; i++)
            {
                int d = (Mathf.Abs(a.color[i].r - b.color[i].r) + Mathf.Abs(a.color[i].g - b.color[i].g) + Mathf.Abs(a.color[i].b - b.color[i].b)) / 3;
                byte v = (byte)Mathf.Min(255, d * 4);
                px[i] = new Color32(v, v, v, 255);
            }
            var tex = new Texture2D(W, H, TextureFormat.RGBA32, false, false);
            tex.SetPixels32(px);
            File.WriteAllBytes(Path.Combine(s_OutDir, name), tex.EncodeToPNG());
            UnityEngine.Object.DestroyImmediate(tex);
        }
    }
}
