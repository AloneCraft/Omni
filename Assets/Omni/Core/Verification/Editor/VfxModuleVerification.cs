using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using Omni.Converter;
using Omni.Verification.Vfx;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.VFX;
using Object = UnityEngine.Object;

namespace Omni.Verification.Editor
{
    /// <summary>
    /// VFX の出力の Module Scene を撮影して採点します。
    /// <para>
    /// A: 近い群で、標準と Radial の画像が一致すること（写像は視線の向きを保つので、違ってよいのは深度だけ）。照明・霧・形のどれかが Radial で崩れると差が出ます
    /// （例: 照明に写像後のカメラ相対の位置が入ると、原点のずれの分だけ光源との距離が変わる）。
    /// B: 遠い群（400 m 先、倍率 40）で、同じ場所・同じ姿勢・同じ色の参照メッシュと VFX を別々に撮って重ね、形（前景の一致率）と
    /// 明るさが一致すること。標準と Radial の両方で行います（標準は配置の正しさの確認）。
    /// </para>
    /// <para>
    /// 撮影は <see cref="LightingVerificationCaptureService.CaptureHdr"/>（線形 HDR）です。前景のマスクはカメラの背景色との差で作り、
    /// 前景の画素数が少なすぎるときは不合格にします（背景だけの一致を合格にしない）。
    /// 結果は <c>Logs/OmniVfxModules/&lt;RunId&gt;/</c> に、Module ごとの JSON・画像と、一覧の <c>summary.md</c> を書きます。
    /// </para>
    /// </summary>
    public static class VfxModuleVerification
    {
        public const int Width = 960;
        public const int Height = 540;
        public const int MinimumForeground = 40;
        public const float ForegroundThreshold = 0.004f;
        /// <summary>色の誤差の分母と、明るさの比の画素の輝度の下限（線形）です。これより暗い差は、比較では見えないものとして扱います。</summary>
        public const float DarkFloor = 0.05f;

        [Serializable]
        public sealed class Comparison
        {
            public string name;
            public int referenceForeground;
            public int candidateForeground;
            public float maskAgreement;
            public float meanLuminanceRatio;
            public float rgbErrorP95;
            public bool passed;
            public string failureReason;
        }

        [Serializable]
        public sealed class ModuleResult
        {
            public string module;
            public string context;
            public string kind;
            public string runId;
            public List<Comparison> comparisons = new List<Comparison>();
            /// <summary>撮影ごとの「名前: Radial が有効だったか」（撮影の前提の確認）。</summary>
            public List<string> captures = new List<string>();
            public bool passed;
        }

        [OmniVerificationSceneAction(VfxModuleDefinitions.SceneFolderRelative + "/", "撮影して採点", Order = 0,
            Tooltip = "開いている Module を、標準と Radial で撮影して採点します（結果は Logs/OmniVfxModules）。")]
        private static string ScoreAction(string scenePath)
        {
            VfxModuleVerificationFixture fixture = FindFixture(SceneManager.GetSceneByPath(scenePath));
            if (fixture == null) return "この Scene に VFX の Module の部品がありません。";
            // 撮影の前に Editor の更新を進めるので、非同期で行い、結果は Console に出します。
            OmniVerificationEditorRoutine.Start(ScoreRoutine(fixture, NewRunId(), result => Debug.Log(Summarize(result))));
            return "撮影と採点を始めました（結果は Console と Logs/OmniVfxModules）。";
        }

        [OmniVerificationSceneAction(VfxModuleDefinitions.SceneFolderRelative + "/", "VFX ／参照 切替", Order = 1,
            Tooltip = "遠い群で VFX と参照メッシュのどちらを表示するかを切り替えます（Scene は保存しません）。")]
        private static string ToggleReferenceAction(string scenePath)
        {
            VfxModuleVerificationFixture fixture = FindFixture(SceneManager.GetSceneByPath(scenePath));
            if (fixture == null) return "この Scene に VFX の Module の部品がありません。";
            bool showingReference = fixture.FarReference.Count > 0 && fixture.FarReference[0] != null && fixture.FarReference[0].enabled;
            fixture.SetDisplay(VfxModuleVerificationFixture.Display.All);
            if (!showingReference && fixture.FarReference.Count > 0)
            {
                foreach (Renderer renderer in fixture.FarReference) renderer.enabled = true;
                if (fixture.FarEffect != null && fixture.FarEffect.TryGetComponent(out Renderer far)) far.enabled = false;
            }
            SceneView.RepaintAll();
            return "遠い群: " + (showingReference || fixture.FarReference.Count == 0 ? "VFX" : "参照メッシュ");
        }

        [OmniVerificationSceneAction(VfxModuleDefinitions.SceneFolderRelative + "/", "霧 切替", Order = 2,
            Tooltip = "線形の霧を切り替えます（霧の計算が写像後の深度と物理の距離のどちらに従うかを見る）。")]
        private static string ToggleFogAction(string scenePath)
        {
            VfxModuleVerificationFixture fixture = FindFixture(SceneManager.GetSceneByPath(scenePath));
            if (fixture == null) return "この Scene に VFX の Module の部品がありません。";
            fixture.FogEnabled = !fixture.FogEnabled;
            SceneView.RepaintAll();
            return "霧: " + (fixture.FogEnabled ? "ON" : "OFF");
        }

        /// <summary>
        /// 指定の Module（null または空なら全て）を順に開いて採点し、終わったら一覧の要約を <paramref name="done"/> へ渡します。
        /// 開いていた Scene の構成は元へ戻します。Editor の更新を進めながら行うので、<see cref="OmniVerificationEditorRoutine"/>
        /// や自動化の Editor コルーチンで回します。
        /// </summary>
        public static IEnumerator RunRoutine(string module, Action<string> done)
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
                throw new InvalidOperationException("Play Mode を終えてから採点してください。");
            string[] dirty = Enumerable.Range(0, SceneManager.sceneCount)
                .Select(SceneManager.GetSceneAt)
                .Where(scene => scene.IsValid() && scene.isLoaded && scene.isDirty)
                .Select(scene => string.IsNullOrEmpty(scene.path) ? scene.name : scene.path)
                .ToArray();
            if (dirty.Length > 0)
                throw new InvalidOperationException("未保存の変更がある Scene が開いているので止めました: " + string.Join(", ", dirty));

            string runId = NewRunId();
            // Radial の撮影は Radial 対応の SSAO で行う（採点の間だけ接続し、終えたら戻す）。
            using IDisposable ssao = RadialSsaoConnection.Acquire();
            SceneSetup[] previousSetup = EditorSceneManager.GetSceneManagerSetup();
            bool restore = previousSetup.Length > 0 && previousSetup.All(setup => !string.IsNullOrEmpty(setup.path));
            var results = new List<ModuleResult>();
            var missing = new List<string>();
            try
            {
                foreach (VfxModuleDefinition definition in VfxModuleDefinitions.All)
                {
                    if (!string.IsNullOrEmpty(module) && !string.Equals(definition.Name, module, StringComparison.Ordinal)) continue;
                    string path = VfxModuleDefinitions.ScenePath(definition);
                    if (AssetDatabase.LoadAssetAtPath<SceneAsset>(path) == null)
                    {
                        missing.Add(definition.Name);
                        continue;
                    }
                    Scene scene = EditorSceneManager.OpenScene(path, OpenSceneMode.Single);
                    VfxModuleVerificationFixture fixture = FindFixture(scene);
                    if (fixture == null)
                    {
                        missing.Add(definition.Name + "（部品が無い）");
                        continue;
                    }
                    // 採点は Renderer の表示と材質を一時的に変え、終わったら戻します（Scene は保存しません）。
                    yield return ScoreRoutine(fixture, runId, results.Add);
                }
            }
            finally
            {
                if (restore) EditorSceneManager.RestoreSceneManagerSetup(previousSetup);
            }
            done?.Invoke(WriteSummary(runId, results, missing));
        }

        /// <summary>
        /// <see cref="RunRoutine"/> の Play Mode 版です。Edit Mode では Editor が Player Loop を回さないと VFX が更新されない
        /// （粒子数 0・culled のまま）ことがあるので、Module ごとに Play Mode に入って採点します。
        /// Enter Play Mode Options を一時的に「ドメインも Scene も再読み込みしない」にして、このコルーチンと Scene の部品を
        /// Play Mode をまたいで保ちます（終わったら元の設定へ戻します）。
        /// </summary>
        public static IEnumerator RunPlayRoutine(string module, Action<string> done) => RunPlayRoutine(module, NewRunId(), null, done);

        /// <summary>
        /// <see cref="RunPlayRoutine(string, Action{string})"/> と同じ採点を、呼び出し側の Run ID で行い、Module ごとの結果を
        /// <paramref name="results"/>（null なら捨てる）へ足します。Scene が無い Module は結果に現れないので、
        /// 全ての Module が揃ったかは呼び出し側が確かめます。
        /// </summary>
        public static IEnumerator RunPlayRoutine(string module, string runId, List<ModuleResult> results, Action<string> done)
        {
            if (string.IsNullOrEmpty(runId)) throw new ArgumentException("Run ID がありません。", nameof(runId));
            if (EditorApplication.isPlayingOrWillChangePlaymode)
                throw new InvalidOperationException("Play Mode を終えてから採点してください。");
            string[] dirty = Enumerable.Range(0, SceneManager.sceneCount)
                .Select(SceneManager.GetSceneAt)
                .Where(scene => scene.IsValid() && scene.isLoaded && scene.isDirty)
                .Select(scene => string.IsNullOrEmpty(scene.path) ? scene.name : scene.path)
                .ToArray();
            if (dirty.Length > 0)
                throw new InvalidOperationException("未保存の変更がある Scene が開いているので止めました: " + string.Join(", ", dirty));

            // Play Mode に入る前に接続する（Play Mode 中に Global Settings を書き換えない）。
            using IDisposable ssao = RadialSsaoConnection.Acquire();
            SceneSetup[] previousSetup = EditorSceneManager.GetSceneManagerSetup();
            bool restore = previousSetup.Length > 0 && previousSetup.All(setup => !string.IsNullOrEmpty(setup.path));
            bool previousEnabled = EditorSettings.enterPlayModeOptionsEnabled;
            EnterPlayModeOptions previousOptions = EditorSettings.enterPlayModeOptions;
            results ??= new List<ModuleResult>();
            var missing = new List<string>();
            try
            {
                EditorSettings.enterPlayModeOptionsEnabled = true;
                EditorSettings.enterPlayModeOptions = EnterPlayModeOptions.DisableDomainReload | EnterPlayModeOptions.DisableSceneReload;
                foreach (VfxModuleDefinition definition in VfxModuleDefinitions.All)
                {
                    if (!string.IsNullOrEmpty(module) && !string.Equals(definition.Name, module, StringComparison.Ordinal)) continue;
                    string path = VfxModuleDefinitions.ScenePath(definition);
                    if (AssetDatabase.LoadAssetAtPath<SceneAsset>(path) == null)
                    {
                        missing.Add(definition.Name);
                        continue;
                    }
                    EditorSceneManager.OpenScene(path, OpenSceneMode.Single);
                    EditorApplication.EnterPlaymode();
                    int waited = 0;
                    while (!EditorApplication.isPlaying && waited++ < 600) yield return null;
                    if (!EditorApplication.isPlaying) throw new InvalidOperationException("Play Mode に入れませんでした: " + definition.Name);
                    yield return OmniVerificationEditorRoutine.Frames(10);
                    VfxModuleVerificationFixture fixture = FindFixture(SceneManager.GetSceneByPath(path));
                    if (fixture == null)
                    {
                        missing.Add(definition.Name + "（部品が無い）");
                    }
                    else
                    {
                        yield return ScoreRoutine(fixture, runId, results.Add);
                    }
                    EditorApplication.ExitPlaymode();
                    waited = 0;
                    while (EditorApplication.isPlaying && waited++ < 600) yield return null;
                    yield return OmniVerificationEditorRoutine.Frames(2);
                    // Play Mode 中の変更（採点が戻し損ねた分）を次の Module へ持ち越さない。
                    EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
                }
            }
            finally
            {
                if (EditorApplication.isPlaying) EditorApplication.ExitPlaymode();
                EditorSettings.enterPlayModeOptions = previousOptions;
                EditorSettings.enterPlayModeOptionsEnabled = previousEnabled;
                if (restore) EditorSceneManager.RestoreSceneManagerSetup(previousSetup);
            }
            done?.Invoke(WriteSummary(runId, results, missing));
        }

        /// <summary>
        /// 開いている Module を撮影して採点し、結果を <paramref name="done"/> へ渡します。表示と材質は終わったら元へ戻します。
        /// 表示・材質・Radial を切り替えるたびに Editor の更新を数回進めてから撮ります（VFX の更新と描画の登録を待つ）。
        /// </summary>
        public static IEnumerator ScoreRoutine(VfxModuleVerificationFixture fixture, string runId, Action<ModuleResult> done)
        {
            VfxModuleDefinition definition = fixture.Definition
                ?? throw new InvalidOperationException("Module の定義がありません: " + fixture.Module);
            Camera camera = fixture.Camera ?? throw new InvalidOperationException("Module のカメラがありません: " + fixture.Module);
            RadialCamera radial = camera.GetComponent<RadialCamera>();
            if (radial == null) throw new InvalidOperationException("Module のカメラに RadialCamera がありません: " + fixture.Module);
            Renderer target = fixture.NearEffect != null ? fixture.NearEffect.GetComponent<Renderer>() : null;
            if (target == null) throw new InvalidOperationException("近い群の VFX の Renderer がありません: " + fixture.Module);

            // 個別に呼ばれたとき（テスト）も Radial の撮影は Radial 対応の SSAO で行う。Run* の中では取得が入れ子になり何もしない。
            using IDisposable ssao = RadialSsaoConnection.Acquire();
            string directory = Path.Combine("Logs", "OmniVfxModules", runId, definition.Name);
            Directory.CreateDirectory(directory);
            var result = new ModuleResult
            {
                module = definition.Name,
                context = definition.Context,
                kind = definition.Kind.ToString(),
                runId = runId,
            };

            bool previousRadial = radial.enabled;
            var materialSwap = new MaterialSwap(fixture);
            var standard = new Captures();
            var mapped = new Captures();
            try
            {
                radial.enabled = false;
                NotifyTargets(fixture);
                yield return CaptureSetRoutine(fixture, camera, target, directory, "standard", definition.HasReference, standard);
                radial.enabled = true;
                materialSwap.UseRadial();
                NotifyTargets(fixture);
                yield return CaptureSetRoutine(fixture, camera, target, directory, "radial", true, mapped);
            }
            finally
            {
                materialSwap.Restore();
                radial.enabled = previousRadial;
                NotifyTargets(fixture);
                fixture.SetDisplay(VfxModuleVerificationFixture.Display.All);
                foreach (Renderer renderer in fixture.FarReference) if (renderer != null) renderer.enabled = false;
            }

            result.captures.AddRange(standard.Notes);
            result.captures.AddRange(mapped.Notes);
            // 前提: Radial の撮影は Radial が有効なカメラで撮れていること（無効なら Radial の比較は意味が無い）。
            if (mapped.Notes.Any(note => note.Contains("radialActive=False")))
            {
                result.comparisons.Add(new Comparison { name = "前提: Radial の撮影で Radial が有効", failureReason = string.Join(", ", mapped.Notes) });
            }
            // Point の出力は粒子1個が1画素なので、前景の下限は粒子の数です。
            int minimumForeground = definition.Context == "VFXPointOutput" ? VfxModuleDefinitions.ParticleCount : MinimumForeground;
            // 受け面や遮蔽板が写っているだけの画像を、VFX が描いた証拠にしない（粒子を描かない出力が、周りの板の画素で
            // 前景の下限を満たして合格していた）。VFX を隠した撮影との差を、VFX が描いた画素として数える。
            result.comparisons.Add(Drawn("VFX が描いた画素（近い群・標準）", standard.Empty, standard.NearVfx, minimumForeground));
            result.comparisons.Add(Drawn("VFX が描いた画素（近い群・Radial）", mapped.Empty, mapped.NearVfx, minimumForeground));
            result.comparisons.Add(Compare("A 近い群: 標準 ↔ Radial", standard.NearVfx, mapped.NearVfx,
                minimumAgreement: 0.97f, maximumErrorP95: definition.NearErrorP95, ratioTolerance: 0.05f, minimumForeground: minimumForeground));
            if (definition.HasReference)
            {
                result.comparisons.Add(Drawn("VFX が描いた画素（遠い群・標準）", standard.Empty, standard.FarVfx, minimumForeground));
                result.comparisons.Add(Drawn("VFX が描いた画素（遠い群・Radial）", mapped.Empty, mapped.FarVfx, minimumForeground));
                result.comparisons.Add(Compare("B 遠い群（標準）: 参照 ↔ VFX", standard.FarReference, standard.FarVfx,
                    minimumAgreement: 0.9f, maximumErrorP95: 0.1f, ratioTolerance: 0.07f));
                result.comparisons.Add(Compare("B 遠い群（Radial）: 参照 ↔ VFX", mapped.FarReference, mapped.FarVfx,
                    minimumAgreement: 0.9f, maximumErrorP95: 0.1f, ratioTolerance: 0.07f));
            }
            else
            {
                result.comparisons.Add(Drawn("遠い群（Radial）: 描かれている", mapped.Empty, mapped.FarVfx, minimumForeground));
            }
            result.passed = result.comparisons.All(comparison => comparison.passed);
            File.WriteAllText(Path.Combine(directory, "result.json"), JsonUtility.ToJson(result, true), new UTF8Encoding(false));
            done?.Invoke(result);
        }

        /// <summary>
        /// Radial の切り替えと材質の差し替えの後に、描画の対象の分類を次のカメラで作り直させます
        /// （Radial の描画は対象の一覧を Editor の更新で集めるので、差し替えただけでは古い分類のまま描かれる）。
        /// </summary>
        private static void NotifyTargets(VfxModuleVerificationFixture fixture)
        {
            var renderers = new List<Renderer>();
            renderers.AddRange(fixture.NearReference);
            renderers.AddRange(fixture.FarReference);
            renderers.AddRange(fixture.Environment);
            if (fixture.NearEffect != null && fixture.NearEffect.TryGetComponent(out Renderer near)) renderers.Add(near);
            if (fixture.FarEffect != null && fixture.FarEffect.TryGetComponent(out Renderer far)) renderers.Add(far);
            foreach (Renderer renderer in renderers)
            {
                if (renderer != null) RadialGlobalRenderSystem.NotifyRendererCompatibilityChanged(renderer);
            }
            RadialGlobalRenderSystem.MarkDirty();
        }

        private sealed class Captures
        {
            public Color[] Empty;
            public Color[] NearVfx;
            public Color[] FarVfx;
            public Color[] FarReference;
            public readonly List<string> Notes = new List<string>();
        }

        private static IEnumerator CaptureSetRoutine(VfxModuleVerificationFixture fixture, Camera camera, Renderer target,
            string directory, string mode, bool far, Captures captures)
        {
            yield return CaptureDisplayRoutine(fixture, camera, target, directory, mode + "-empty",
                VfxModuleVerificationFixture.Display.None, pixels => captures.Empty = pixels);
            captures.Notes.Add(mode + "-empty: radialActive=" + s_LastRadialActive + " " + s_LastRadialSettings);
            yield return CaptureDisplayRoutine(fixture, camera, target, directory, mode + "-near-vfx",
                VfxModuleVerificationFixture.Display.NearVfx, pixels => captures.NearVfx = pixels);
            captures.Notes.Add(mode + "-near-vfx: radialActive=" + s_LastRadialActive + " " + s_LastRadialSettings + " " + s_LastVfxState);
            if (!far) yield break;
            yield return CaptureDisplayRoutine(fixture, camera, target, directory, mode + "-far-vfx",
                VfxModuleVerificationFixture.Display.FarVfx, pixels => captures.FarVfx = pixels);
            captures.Notes.Add(mode + "-far-vfx: radialActive=" + s_LastRadialActive + " " + s_LastRadialSettings + " " + s_LastVfxState);
            if (fixture.FarReference.Count > 0)
            {
                yield return CaptureDisplayRoutine(fixture, camera, target, directory, mode + "-far-reference",
                    VfxModuleVerificationFixture.Display.FarReference, pixels => captures.FarReference = pixels);
                captures.Notes.Add(mode + "-far-reference: radialActive=" + s_LastRadialActive + " " + s_LastRadialSettings);
            }
        }

        private static IEnumerator CaptureDisplayRoutine(VfxModuleVerificationFixture fixture, Camera camera, Renderer target,
            string directory, string stem, VfxModuleVerificationFixture.Display display, Action<Color[]> done)
        {
            fixture.SetDisplay(display);
            fixture.PrepareDeterministic();
            // VFX の更新（Simulate の結果を GPU へ）と、表示の切り替えの登録を待ちます。
            yield return OmniVerificationEditorRoutine.Frames(4);
            // 粒子が写らないとき、Editor が VFX を更新していない（alive=0・culled=True のまま。Edit Mode の Player Loop が回っていない）のか、
            // 製品の描画の不具合なのかを後から見分けられるよう、表示している VFX の状態を残します。
            UnityEngine.VFX.VisualEffect shown = display == VfxModuleVerificationFixture.Display.NearVfx ? fixture.NearEffect
                : display == VfxModuleVerificationFixture.Display.FarVfx ? fixture.FarEffect : null;
            s_LastVfxState = shown != null ? $"vfxAlive={shown.aliveParticleCount} vfxCulled={shown.culled}" : "vfx=none";
            using LightingVerificationCaptureService.Capture capture = LightingVerificationCaptureService.CaptureHdr(
                camera, target, directory, stem, Width, Height,
                requireInputBuffers: false, captureRendererMask: false);
            if (shown != null)
                File.WriteAllLines(Path.Combine(directory, stem + "-vfx.txt"), DescribeSimulation(shown));
            s_LastRadialActive = capture.HasRadialSnapshot && capture.RadialActive;
            s_LastRadialSettings = capture.HasRadialSnapshot
                ? $"SmoothLog S={RadialSettings.RadialScale:0.###} log2M={capture.RadialSettings.Log2ViewScale:0.###}"
                : "none";
            done((Color[])capture.Pixels.Clone());
        }

        private static bool s_LastRadialActive;
        private static string s_LastRadialSettings;
        private static string s_LastVfxState;

        internal static IEnumerable<string> DescribeSimulation(VisualEffect effect)
        {
            yield return $"layer={effect.gameObject.layer} name={effect.name} alive={effect.aliveParticleCount} " +
                $"culled={effect.culled} paused={effect.pause} enabled={effect.enabled} initialEvent={effect.initialEventName}";

            var systems = new List<string>();
            effect.GetSpawnSystemNames(systems);
            foreach (string name in systems)
            {
                using var state = effect.GetSpawnSystemInfo(name);
                yield return FormattableString.Invariant(
                    $"  spawner '{name}' playing={state.playing} time={state.totalTime:R} count={state.spawnCount:R} loop={state.loopIndex}");
            }

            systems.Clear();
            effect.GetParticleSystemNames(systems);
            foreach (string name in systems)
            {
                var state = effect.GetParticleSystemInfo(name);
                yield return $"  particle system '{name}' alive={state.aliveCount} capacity={state.capacity} " +
                    $"sleeping={state.sleeping} bounds={state.bounds}";
            }
        }

        /// <summary>粒子数0の原因を切り分けるため、撮影時の Editor と VFX の登録状態を記録します。</summary>
        internal static IEnumerable<string> DescribePreviewContext(VisualEffect[] effects, Camera standard, Camera radial)
        {
            const BindingFlags flags = BindingFlags.Static | BindingFlags.NonPublic;
            string ReadNativeFlag(string name) =>
                typeof(VFXManager).GetProperty(name, flags)?.GetValue(null)?.ToString() ?? "unavailable";

            HashSet<VisualEffect> registered = VFXManager.GetComponents().ToHashSet();
            yield return $"play={EditorApplication.isPlaying} paused={EditorApplication.isPaused} " +
                $"activateVFX={ReadNativeFlag("activateVFX")} renderInSceneView={ReadNativeFlag("renderInSceneView")}";
            yield return $"registered-effects={effects.Count(registered.Contains)}/{effects.Length} " +
                $"pipeline={UnityEngine.Rendering.GraphicsSettings.currentRenderPipeline?.name ?? "default"}";
            foreach (Camera camera in new[] { standard, radial })
                yield return $"camera={camera.name} enabled={camera.enabled} layer-mask={unchecked((uint)camera.cullingMask):X8} " +
                    $"scene-mask={camera.overrideSceneCullingMask:X16}";
            foreach (Scene scene in effects.Select(effect => effect.gameObject.scene).Distinct())
                yield return $"effect-scene={scene.path} scene-mask={EditorSceneManager.GetSceneCullingMask(scene):X16}";
            foreach (SceneView view in SceneView.sceneViews.OfType<SceneView>())
            {
                SceneView.SceneViewState state = view.sceneViewState;
                yield return $"scene-view={view.GetEntityId()} always-refresh={state.alwaysRefresh} " +
                    $"preview-vfx={state.showVisualEffectGraphs} scene-fx={state.fxEnabled}";
            }
            Type gameView = typeof(EditorWindow).Assembly.GetType("UnityEditor.GameView");
            if (gameView != null)
                yield return $"game-view-windows={Resources.FindObjectsOfTypeAll(gameView).Length}";
        }

        /// <summary>
        /// <paramref name="withVfx"/> が <paramref name="empty"/>（VFX を隠した同じ撮影）から変わった画素を数え、下限以上なら合格にします。
        /// </summary>
        internal static Comparison Drawn(string name, Color[] empty, Color[] withVfx, int minimum)
        {
            var comparison = new Comparison { name = name };
            if (empty == null || withVfx == null || empty.Length != withVfx.Length)
            {
                comparison.failureReason = "撮影がそろっていない";
                return comparison;
            }
            int changed = 0;
            for (int i = 0; i < empty.Length; i++)
            {
                Color a = empty[i];
                Color b = withVfx[i];
                float difference = Mathf.Max(Mathf.Abs(a.r - b.r), Mathf.Max(Mathf.Abs(a.g - b.g), Mathf.Abs(a.b - b.b)));
                if (float.IsFinite(difference) && difference > ForegroundThreshold) changed++;
            }
            comparison.candidateForeground = changed;
            comparison.passed = changed >= minimum;
            comparison.failureReason = comparison.passed
                ? null
                : $"VFX が描いた画素が少なすぎる（{changed} 画素 < {minimum}。VFX を隠した撮影との差）";
            return comparison;
        }

        internal static bool[] Foreground(Color[] pixels)
        {
            if (pixels == null) return Array.Empty<bool>();
            Color background = VfxModuleVerificationSceneBuilder.Background;
            var mask = new bool[pixels.Length];
            for (int i = 0; i < pixels.Length; i++)
            {
                Color c = pixels[i];
                float difference = Mathf.Max(Mathf.Abs(c.r - background.r), Mathf.Max(Mathf.Abs(c.g - background.g), Mathf.Abs(c.b - background.b)));
                mask[i] = float.IsFinite(difference) && difference > ForegroundThreshold;
            }
            return mask;
        }

        /// <summary>
        /// 2つの撮影を比べます。一致率 = 前景の共通部分 ÷ 和集合。誤差は前景の和集合の画素の RGB の差の P95
        /// （明るい方の最大の成分で正規化、分母の下限 0.05）。明るさの比は共通部分の輝度の和の比（候補 ÷ 基準）です。基準と候補の
        /// 大きい方の輝度が上位 0.1%（画素数 ÷ 1000、切り捨て）の画素を両方から除き、各画素の輝度に <see cref="DarkFloor"/> の下限を置きます。
        /// このため、平均の輝度が <see cref="DarkFloor"/> より暗い物体や、上位 0.1% に収まる鏡面の違いは、比に現れません。
        /// </summary>
        internal static Comparison Compare(string name, Color[] reference, Color[] candidate,
            float minimumAgreement, float maximumErrorP95, float ratioTolerance, int minimumForeground = MinimumForeground)
        {
            var comparison = new Comparison { name = name };
            if (reference == null || candidate == null || reference.Length != candidate.Length)
            {
                comparison.failureReason = "撮影がそろっていない";
                return comparison;
            }
            bool[] a = Foreground(reference);
            bool[] b = Foreground(candidate);
            int union = 0, intersection = 0, countA = 0, countB = 0;
            var luminances = new List<(float A, float B)>();
            var errors = new List<float>();
            for (int i = 0; i < a.Length; i++)
            {
                if (a[i]) countA++;
                if (b[i]) countB++;
                if (!a[i] && !b[i]) continue;
                union++;
                Color x = reference[i];
                Color y = candidate[i];
                float denominator = Mathf.Max(Mathf.Max(Mathf.Max(x.r, x.g), Mathf.Max(x.b, Mathf.Max(y.r, Mathf.Max(y.g, y.b)))), DarkFloor);
                errors.Add(Mathf.Max(Mathf.Abs(x.r - y.r), Mathf.Max(Mathf.Abs(x.g - y.g), Mathf.Abs(x.b - y.b))) / denominator);
                if (a[i] && b[i])
                {
                    intersection++;
                    luminances.Add((0.2126f * x.r + 0.7152f * x.g + 0.0722f * x.b, 0.2126f * y.r + 0.7152f * y.g + 0.0722f * y.b));
                }
            }
            comparison.referenceForeground = countA;
            comparison.candidateForeground = countB;
            comparison.maskAgreement = union > 0 ? (float)intersection / union : 0f;
            // 明るさの比は、(1) 両方の画像で最も明るい画素の上位 0.1% を除いた和で取り（同じ画素を両方から除く）、
            // (2) 画素の輝度に色の誤差と同じ下限（DarkFloor）を置く。
            // (1) HDR の撮影では、1 画素の鏡面反射（輝度が数百）が和のほとんどを占めることがあり、その 1 画素の揺れ（標準 554、Radial 622）
            //     だけで比が 1.115 になった（SpeedTree9_URP の遠い群。画像は P95 0.005 で一致）。
            // (2) ほぼ黒の物体（SpeedTree9_URP の近い群は平均の輝度が 0.001）では、見えない差（1e-4）が比を 0.93 にした。
            luminances.Sort((left, right) => Mathf.Max(right.A, right.B).CompareTo(Mathf.Max(left.A, left.B)));
            int skipped = luminances.Count / 1000;
            double luminanceA = 0d, luminanceB = 0d;
            for (int i = skipped; i < luminances.Count; i++)
            {
                luminanceA += Mathf.Max(luminances[i].A, DarkFloor);
                luminanceB += Mathf.Max(luminances[i].B, DarkFloor);
            }
            comparison.meanLuminanceRatio = luminanceA > 1e-9 ? (float)(luminanceB / luminanceA) : 0f;
            errors.Sort();
            comparison.rgbErrorP95 = errors.Count > 0 ? errors[Mathf.Clamp(Mathf.CeilToInt(errors.Count * 0.95f) - 1, 0, errors.Count - 1)] : 1f;

            var reasons = new List<string>();
            if (countA < minimumForeground || countB < minimumForeground)
                reasons.Add($"前景が少なすぎる（基準 {countA}・候補 {countB} 画素）");
            if (comparison.maskAgreement < minimumAgreement)
                reasons.Add($"形が一致しない（一致率 {comparison.maskAgreement:0.000} < {minimumAgreement:0.00}）");
            if (Mathf.Abs(comparison.meanLuminanceRatio - 1f) > ratioTolerance)
                reasons.Add($"明るさが一致しない（比 {comparison.meanLuminanceRatio:0.000}）");
            if (comparison.rgbErrorP95 > maximumErrorP95)
                reasons.Add($"色の誤差が大きい（P95 {comparison.rgbErrorP95:0.000} > {maximumErrorP95:0.00}）");
            comparison.passed = reasons.Count == 0;
            comparison.failureReason = reasons.Count > 0 ? string.Join("、", reasons) : null;
            return comparison;
        }

        private static string Summarize(ModuleResult result)
        {
            var text = new StringBuilder();
            text.Append(result.module).Append(result.passed ? ": 合格" : ": 不合格");
            foreach (Comparison comparison in result.comparisons)
            {
                text.Append(" | ").Append(comparison.name).Append(comparison.passed ? " 合格" : " 不合格（" + comparison.failureReason + "）");
            }
            return text.ToString();
        }

        private static string WriteSummary(string runId, List<ModuleResult> results, List<string> missing)
        {
            var markdown = new StringBuilder();
            markdown.Append("# VFX Module verification ").Append(runId).Append("\n\n");
            markdown.Append("| Module | Context | 比較 | 前景（基準/候補） | 一致率 | 明るさの比 | 誤差 P95 | 結果 |\n|---|---|---|---|---|---|---|---|\n");
            foreach (ModuleResult result in results)
            {
                foreach (Comparison comparison in result.comparisons)
                {
                    markdown.Append($"| {result.module} | {result.context} | {comparison.name} | {comparison.referenceForeground}/{comparison.candidateForeground} | " +
                        $"{comparison.maskAgreement:0.000} | {comparison.meanLuminanceRatio:0.000} | {comparison.rgbErrorP95:0.000} | " +
                        (comparison.passed ? "合格" : "不合格: " + comparison.failureReason) + " |\n");
                }
            }
            if (missing.Count > 0) markdown.Append("\nScene が無い Module: ").Append(string.Join(", ", missing)).Append('\n');
            string directory = Path.Combine("Logs", "OmniVfxModules", runId);
            Directory.CreateDirectory(directory);
            File.WriteAllText(Path.Combine(directory, "summary.md"), markdown.ToString(), new UTF8Encoding(false));
            int passed = results.Count(result => result.passed);
            return $"VFX module verification {runId}: passed={passed}/{results.Count} missing={missing.Count} " +
                $"summary={Path.Combine(directory, "summary.md")}\n" + string.Join("\n", results.Select(Summarize));
        }

        /// <summary>
        /// 全ての Module の名前と VFX 資産のパス、既知の問題（無ければ null）です。変換保証表の更新器が、
        /// 合格した Module の出力の種類を資産から読むときに使います。
        /// </summary>
        public static IReadOnlyList<(string Module, string AssetPath, string KnownIssue)> ModuleFixtures() =>
            VfxModuleDefinitions.All
                .Select(definition => (definition.Name, VfxModuleDefinitions.FixturePath(definition), definition.KnownIssue))
                .ToArray();

        private static VfxModuleVerificationFixture FindFixture(Scene scene)
        {
            if (!scene.IsValid() || !scene.isLoaded) return null;
            return scene.GetRootGameObjects()
                .SelectMany(root => root.GetComponentsInChildren<VfxModuleVerificationFixture>(true))
                .FirstOrDefault();
        }

        private static string NewRunId() => DateTime.Now.ToString("yyyyMMdd-HHmmss", System.Globalization.CultureInfo.InvariantCulture);

        /// <summary>Radial の撮影の間だけ、参照メッシュと周りの物の材質を Radial 版の写しへ差し替えます（Scene は保存しません）。</summary>
        private sealed class MaterialSwap
        {
            private readonly List<(Renderer Renderer, Material[] Materials)> m_Original = new List<(Renderer, Material[])>();
            private readonly List<Renderer> m_Renderers = new List<Renderer>();

            public MaterialSwap(VfxModuleVerificationFixture fixture)
            {
                m_Renderers.AddRange(fixture.NearReference.Where(renderer => renderer != null));
                m_Renderers.AddRange(fixture.FarReference.Where(renderer => renderer != null));
                m_Renderers.AddRange(fixture.Environment.Where(renderer => renderer != null));
            }

            public void UseRadial()
            {
                var cache = new Dictionary<Material, Material>();
                foreach (Renderer renderer in m_Renderers)
                {
                    Material[] materials = renderer.sharedMaterials;
                    m_Original.Add((renderer, materials));
                    var mapped = new Material[materials.Length];
                    for (int i = 0; i < materials.Length; i++)
                    {
                        Material source = materials[i];
                        if (source == null || RadialMaterialContract.DeclaresRadialTransform(source))
                        {
                            mapped[i] = source;
                            continue;
                        }
                        if (!cache.TryGetValue(source, out Material radial))
                        {
                            if (!RadialMaterialPreparationService.TryEnsure(source, false, out radial, out _, out string reason))
                                throw new InvalidOperationException("参照の材質の Radial 版を用意できません: " + source.name + ": " + reason);
                            cache[source] = radial;
                        }
                        mapped[i] = radial;
                    }
                    renderer.sharedMaterials = mapped;
                }
            }

            public void Restore()
            {
                foreach ((Renderer renderer, Material[] materials) in m_Original)
                {
                    if (renderer != null) renderer.sharedMaterials = materials;
                }
                m_Original.Clear();
            }
        }
    }
}
