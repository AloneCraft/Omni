using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using Omni.BatchRendering;
using Omni.Converter;
using Omni.Editor.Build;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Omni.Editor.BatchRendering
{
    /// <summary>Scene BRGのEditor通知集約、sidecar生成、Build検証を管理します。</summary>
    [InitializeOnLoad]
    public static partial class RadialSceneBrgEditorIntegration
    {
        private const string DotsInstancingKeyword = "DOTS_INSTANCING_ON";
        /// <summary>
        /// 依存Hashへ含める生成器の版です。既存BRG Shaderのファイルが変わらなくても生成器の
        /// 出力規則が変わった場合は、この値を変えて既存sidecarを1度ずつ再生成させます。
        /// v8: URP全Passを同期検査し、DirectDraw判定を保存します。
        /// </summary>
        private const string SidecarGeneratorSchema = "radial-base-v10-smooth-log";
        private const string GeneratedRoot = OmniGeneratedAssetPaths.GeneratedRoot + "/BRG";
        private const string MaterialsRoot = GeneratedRoot + "/Materials";
        private const string ShadersRoot = GeneratedRoot + "/Shaders";
        private const string EditorRoot = GeneratedRoot + "/Editor";
        private const string ManifestPath = EditorRoot + "/RadialBrgMaterialManifest.asset";
        private const string LegacyManifestPath =
            GeneratedRoot + "/Resources/RadialBrgMaterialManifest.asset";
        private static bool s_RefreshQueued;
        private static bool s_FullRebuildQueued;
        private static bool s_IsGeneratingSidecars;

        private static IDisposable s_MaterialPreparationScope;
        /// <summary>
        /// 自分の <c>AssetDatabase.SaveAssets/Refresh</c> が起こす
        /// <see cref="EditorApplication.projectChanged"/> を握り潰すための残り回数です。
        /// </summary>
        /// <remarks>
        /// <c>projectChanged</c> は <c>Refresh()</c> の中で同期発火せず、<b>後続の update ティックで
        /// 配送</b>されます。そのときには <see cref="s_IsGeneratingSidecars"/> は
        /// <c>finally</c> で既に false へ戻っているため、生成フラグだけでは自分の書き込みを
        /// 自分で拾って <see cref="QueueRefresh"/> し、sidecar 突合 → SaveAssets/Refresh →
        /// projectChanged → sidecar 突合 … と回り続けます。
        /// <para>
        /// 生成パス側で SaveAssets/Refresh を呼んだ回数だけこのカウンタを立て、
        /// <see cref="OnProjectChanged"/> で 1 件ずつ消費します。無関係な project 変更を
        /// 取りこぼさないよう、握り潰すのは<b>自分が発行した回数ぶんだけ</b>にします。
        /// </para>
        /// </remarks>
        private static int s_SelfInducedProjectChanges;

        /// <summary>
        /// 自動準備で生成器を呼んでもRadial Shaderを作れなかった元Shaderと、その理由です（このドメインの間だけ）。
        /// </summary>
        /// <remarks>
        /// 自動準備はScene開閉・<c>projectChanged</c>・Undo・Materialの変更のたびに走ります。生成器は失敗のたびに
        /// Consoleへ理由を出すので、変換できないShader（SetTextureやLightingを使う固定機能のShaderなど）が読み込み済みSceneにあると、
        /// 同じエラーを繰り返し出していました。鍵は元Shaderのパスと名前、値は生成の入力（元Shaderの依存Hashと
        /// 登録された代わりのShader）と理由で、入力が変われば作り直しを試みます。Omni ManagerのScene BRGタブの再確認と
        /// 全体生成（Build）は記録を見ずに試みます。失敗の内容は従来どおり準備結果（Managerの表示）に残し、
        /// Scene BRGは準備保留のまま（Fail Closed）です。
        /// </remarks>
        private static readonly Dictionary<string, (string Input, string Reason)> s_FailedRadialBaseGenerations =
            new Dictionary<string, (string Input, string Reason)>(StringComparer.Ordinal);

        /// <summary>最後に全突合したときの、対象Material集合の署名です。</summary>
        private static ulong s_LastReconciledSourceSignature;
        private static bool s_LastReconciledRequiresRadial;
        private static bool s_HasReconciledSourceSet;
        private static string s_LastAutomaticFailure = string.Empty;

        /// <summary>
        /// 読み込み済みSceneに有効なRadialCameraが無く、Render Objectsの上書きにRadial投影を要求しない基準で
        /// 検査して有効にしたときtrueです。この状態でRadialCameraが有効になったら検査し直します。
        /// Play開始のDomain Reloadをまたいで保持します（Play中の準備は検査し直さないため）。
        /// </summary>
        private static bool RenderObjectsValidatedWithoutRadial
        {
            get => SessionState.GetBool(RenderObjectsValidatedWithoutRadialKey, false);
            set => SessionState.SetBool(RenderObjectsValidatedWithoutRadialKey, value);
        }

        private const string RenderObjectsValidatedWithoutRadialKey =
            "Omni.SceneBrg.RenderObjectsValidatedWithoutRadial";

        /// <summary>
        /// 上の状態でRadialCameraが有効になり、Radial投影を要求する基準で通らなかったため止めているときtrueです。
        /// Play中の準備は検査せずにmanifestを戻すので、Edit Modeで検査し直すまで有効にしません。
        /// </summary>
        private static bool BlockedUntilRadialRevalidation
        {
            get => SessionState.GetBool(BlockedUntilRadialRevalidationKey, false);
            set => SessionState.SetBool(BlockedUntilRadialRevalidationKey, value);
        }

        private const string BlockedUntilRadialRevalidationKey =
            "Omni.SceneBrg.BlockedUntilRadialRevalidation";

        static RadialSceneBrgEditorIntegration()
        {
            RadialCamera.Enabled -= OnRadialCameraEnabled;
            RadialCamera.Enabled += OnRadialCameraEnabled;
            // Domain Reload/Scene切替の最初の更新では、Manifestとsidecarの読込・準備が
            // まだ終わっていないため、BRG Service側の空Manifest判定を一時停止します。
            RadialSceneBatchRendererService.SetEditorManifestPreparationPending(true);
            // Native BRG/TransformAccessArrayと元Renderer所有権はdomain reloadを跨げません。
            // static参照が消える前に必ずDisposeし、forceRenderingOffとwarp除外を復元します。
            AssemblyReloadEvents.beforeAssemblyReload +=
                RadialSceneBatchRendererService.Shutdown;
            ScheduleInitializationAfterReload();
            // hierarchyChanged は Transform の位置・回転・Scale変更にも発火します。
            // それをBRG全再構築へ結び付けると、通常のギズモ操作だけで全Rendererを
            // 再収集して常駐世代を失います。ObjectChangeEventsで構造変更と姿勢変更を分離し、
            // Transform/LogicalTransformの姿勢は常駐backendの増分更新へ任せます。
            ObjectChangeEvents.changesPublished -= OnObjectChangesPublished;
            ObjectChangeEvents.changesPublished += OnObjectChangesPublished;
            EditorApplication.projectChanged += OnProjectChanged;
            Undo.undoRedoPerformed += QueueRefresh;
            EditorSceneManager.sceneOpened += OnSceneOpened;
            EditorSceneManager.sceneClosing += OnSceneClosing;
            EditorSceneManager.sceneClosed += OnSceneClosed;
            EditorApplication.playModeStateChanged += OnPlayModeStateChanged;
        }

        /// <summary>
        /// 読み込み済みSceneに有効な（GameObjectも有効な）RadialCameraがあるかを返します。Preview Sceneは除きます。
        /// 無効なRadialCameraは数えません。後から有効になったときは、Play中は<see cref="RadialCamera.Enabled"/>、
        /// Edit ModeはInspector等のプロパティ変更（<see cref="OnObjectChangesPublished"/>）で検査し直します。
        /// </summary>
        internal static bool LoadedScenesContainEnabledRadialCamera()
        {
            // 自動付与のRadialCameraはDontSaveInEditorでFindObjectsByType<RadialCamera>に出ないため、Cameraを経由して探します。
            var drivers = new List<RadialCamera>();
            RadialCamera.FindAll(drivers, FindObjectsInactive.Include);
            foreach (RadialCamera camera in drivers)
            {
                if (camera != null && camera.enabled && camera.gameObject.activeInHierarchy &&
                    !EditorSceneManager.IsPreviewScene(camera.gameObject.scene))
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// Radial投影を要求しない基準で有効にした後にRadialCameraが有効になったら、Radial投影を要求する基準で
        /// その場で検査し直し、通らなければ描画前にBRGを止めます（上書きPassだけ物理位置へ描かれるのを防ぎます）。
        /// </summary>
        internal static void OnRadialCameraEnabled()
        {
            if (!EditorApplication.isPlayingOrWillChangePlaymode)
            {
                QueueRefresh();
            }
            else if (EditorApplication.isPlaying &&
                     RadialBatchRendererRegistry.Mode != RadialSceneBatchBackendMode.Legacy &&
                     RadialSceneBatchRendererService.EditorManifestPresentForDiagnostics &&
                     !TryValidateLoadedPlayManifest(
                         AssetDatabase.LoadAssetAtPath<RadialBrgMaterialManifest>(ManifestPath),
                         out string preparationReason))
            {
                // Play中の有効化では生成できません。標準描画用のManifestでBRGの所有権を保持しません。
                BlockedUntilRadialRevalidation = true;
                RadialSceneBatchRendererService.BlockEditorActivation(preparationReason);
                Debug.LogError("[Omni][Scene BRG] Activation blocked: " + preparationReason);
                return;
            }

            if (!RenderObjectsValidatedWithoutRadial)
            {
                return;
            }

            RenderObjectsValidatedWithoutRadial = false;
            if (OmniRenderObjectsBrgCompatibilityValidator.TryValidateActiveRendererData(
                    true,
                    out string reason))
            {
                return;
            }

            string failure =
                "Render Objects override is not Scene BRG compatible once a RadialCamera is enabled. " +
                reason;
            BlockedUntilRadialRevalidation = true;
            RadialSceneBatchRendererService.BlockEditorActivation(failure);
            Debug.LogError("[Omni][Scene BRG] Activation blocked: " + failure);
            if (!EditorApplication.isPlayingOrWillChangePlaymode)
            {
                QueueRefresh();
            }
        }

        /// <summary>変更されたObjectがRadialCamera、またはRadialCameraを持つGameObjectならtrueです。</summary>
        private static bool IsRadialCameraEnableChange(UnityEngine.Object changedObject)
        {
            if (changedObject is RadialCamera)
            {
                return true;
            }

            return changedObject is GameObject gameObject &&
                gameObject.GetComponentInChildren<RadialCamera>(true) != null;
        }

        /// <summary>テスト用: Radial投影を要求しない基準で有効にした状態を設定・取得します。</summary>
        internal static bool RenderObjectsValidatedWithoutRadialForTests
        {
            get => RenderObjectsValidatedWithoutRadial;
            set => RenderObjectsValidatedWithoutRadial = value;
        }

        /// <summary>テスト用: RadialCameraが有効になったため止めているかを返し、消せます。</summary>
        internal static bool BlockedUntilRadialRevalidationForTests
        {
            get => BlockedUntilRadialRevalidation;
            set => BlockedUntilRadialRevalidation = value;
        }

        /// <summary>
        /// Domain Reload完了時にもEditor Manifest登録を必ず再予約します。
        /// InitializeOnLoadの型初期化と重なってもdelayCallは1件へ集約します。
        /// </summary>
        [InitializeOnLoadMethod]
        private static void ScheduleInitializationAfterReload()
        {
            EditorApplication.update -= InitializeOnNextUpdate;
            EditorApplication.update += InitializeOnNextUpdate;
        }

        private static void InitializeOnNextUpdate()
        {
            if (EditorApplication.isCompiling || EditorApplication.isUpdating)
            {
                return;
            }

            EditorApplication.update -= InitializeOnNextUpdate;
            InitializeDelayed();
        }

        /// <summary>
        /// Build Settingsの有効Sceneとロード済みScene向けsidecarを全件再生成し、
        /// Manifestをその集合で置き換えます。失敗時は生成物を中途半端に書き換えず、
        /// Scene BRGを準備保留（Fail Closed）のまま例外を投げます。
        /// </summary>
        public static void GenerateSidecars()
        {
            using (IDisposable materialPreparation =
                   RadialMaterialPreparationState.Begin())
            {
                RadialSceneBatchRendererService.SetEditorManifestPreparationPending(true);
                if (s_IsGeneratingSidecars)
                {
                    throw new InvalidOperationException(
                        "Sidecar generation is already in progress.");
                }

                var result = new SidecarPreparationResult();
                bool succeeded;
                try
                {
                    s_IsGeneratingSidecars = true;
                    HashSet<Material> collected;
                    try
                    {
                        collected = CollectRequiredMaterials();
                    }
                    catch (Exception exception)
                    {
                        result.Failure = CreateFailure(
                            RadialSceneBrgPreparationStage.CollectMaterials,
                            null,
                            null,
                            exception.Message);
                        collected = null;
                    }

                    succeeded = collected != null &&
                        TryPrepareSidecars(
                            collected,
                            forceRewrite: true,
                            replaceEntries: true,
                            retryFailedRadialBases: true,
                            result);
                }
                finally
                {
                    s_IsGeneratingSidecars = false;
                }

                // 全体生成はManifestを置き換えるため、ロード済みScene向けの集合署名も捨て、
                // 次の通知では必ず全突合させます。
                s_HasReconciledSourceSet = false;
                RecordPreparationReport(
                    RadialSceneBrgPreparationTrigger.BuildScenes,
                    RadialSceneBrgPreparationScope.BuildSettingsAndLoadedScenes,
                    result);
                if (!succeeded)
                {
                    throw new BuildFailedException(result.Failure.ToString());
                }

                if (!TryPrepareEditorOverrides(result.Manifest, LoadedScenesContainEnabledRadialCamera(), out string overrideFailure))
                {
                    RadialSceneBatchRendererService.BlockEditorActivation(overrideFailure);
                    throw new BuildFailedException(overrideFailure);
                }
                RadialSceneBatchRendererService.SetEditorManifest(result.Manifest);
                Debug.Log(
                    $"[Omni][Scene BRG] Generated {result.UpdatedSidecars} material sidecars.");
            }
        }

        /// <summary>
        /// 外部検証がScene open直後の遅延生成と競合しないよう、ロード済みScene分だけを
        /// 同期準備します。Player/runtime APIではなくEditor automation専用入口です。
        /// </summary>
        public static string PrepareLoadedSceneSidecarsForAutomation()
        {
            using (IDisposable materialPreparation =
                   RadialMaterialPreparationState.Begin())
            {
                RadialSceneBatchRendererService.SetEditorManifestPreparationPending(true);
                if (!TryEnsureLoadedSceneSidecars(
                        forceReconcile: true,
                        forceRewrite: false,
                        out SidecarPreparationResult preparation))
                {
                    RecordPreparationReport(
                        RadialSceneBrgPreparationTrigger.Automation,
                        RadialSceneBrgPreparationScope.LoadedScenes,
                        preparation);
                    throw new InvalidOperationException(
                        "Loaded Scene BRG sidecar preparation failed: " +
                        preparation.Failure);
                }

                RecordPreparationReport(
                    RadialSceneBrgPreparationTrigger.Automation,
                    RadialSceneBrgPreparationScope.LoadedScenes,
                    preparation);
                if (!TryPrepareEditorOverrides(preparation.Manifest, LoadedScenesContainEnabledRadialCamera(), out string overrideFailure))
                {
                    RadialSceneBatchRendererService.BlockEditorActivation(overrideFailure);
                    throw new InvalidOperationException(overrideFailure);
                }
                RadialSceneBatchRendererService.SetEditorManifest(preparation.Manifest);
                RadialSceneBatchRendererService.RequestRebuild();
                RadialSceneBatchRendererService.ProcessPendingChanges();
                return $"Loaded Scene BRG sidecars ready: changed={preparation.Changed}, " +
                       $"state={RadialSceneBatchRendererService.BackendState}, " +
                       $"residents={RadialSceneBatchRendererService.ResidentInstanceCount}.";
            }
        }

        private static RadialBrgMaterialManifest LoadEditorManifest()
        {
            EnsureFolder(GeneratedRoot, "Editor");
            RadialBrgMaterialManifest manifest =
                AssetDatabase.LoadAssetAtPath<RadialBrgMaterialManifest>(ManifestPath);
            RadialBrgMaterialManifest legacy =
                AssetDatabase.LoadAssetAtPath<RadialBrgMaterialManifest>(LegacyManifestPath);
            if (manifest == null && legacy != null)
            {
                string error = AssetDatabase.MoveAsset(LegacyManifestPath, ManifestPath);
                if (!string.IsNullOrEmpty(error))
                {
                    throw new InvalidOperationException(
                        $"Failed to move BRG manifest out of Resources: {error}");
                }

                manifest =
                    AssetDatabase.LoadAssetAtPath<RadialBrgMaterialManifest>(ManifestPath);
            }
            else if (manifest != null && legacy != null)
            {
                AssetDatabase.DeleteAsset(LegacyManifestPath);
            }

            return manifest;
        }

        /// <summary>現行Manifest対象から外れた生成Shaderだけを削除します。</summary>
        private static void DeleteStaleGeneratedShaders(HashSet<string> requiredPaths)
        {
            if (!Directory.Exists(ShadersRoot)) return;
            string projectRoot = Directory.GetParent(Application.dataPath)
                .FullName.Replace('\\', '/').TrimEnd('/') + "/";
            foreach (string file in Directory.GetFiles(
                         ShadersRoot, "*_BRG.shader", SearchOption.TopDirectoryOnly))
            {
                string assetPath = Path.GetFullPath(file).Replace('\\', '/');
                if (assetPath.StartsWith(projectRoot, StringComparison.OrdinalIgnoreCase))
                    assetPath = assetPath.Substring(projectRoot.Length);
                if (!requiredPaths.Contains(assetPath))
                {
                    // Parse error中のShaderはAssetとして認識されずDeleteAssetが失敗するため、
                    // Generated配下に限定してFileUtilへフォールバックします。
                    if (!AssetDatabase.DeleteAsset(assetPath))
                    {
                        FileUtil.DeleteFileOrDirectory(assetPath);
                        FileUtil.DeleteFileOrDirectory(assetPath + ".meta");
                    }
                }
            }
        }

        public static bool TryValidateManifest(out string reason)
        {
            reason = string.Empty;
            RadialBrgMaterialManifest manifest = LoadEditorManifest();
            if (manifest == null)
            {
                reason = "Scene BRG manifest is missing.";
                return false;
            }

            var entries = new Dictionary<Material, RadialBrgMaterialManifestEntry>();
            foreach (RadialBrgMaterialManifestEntry entry in manifest.Entries)
            {
                if (entry?.SourceMaterial != null) entries[entry.SourceMaterial] = entry;
            }

            if (!TryNormalizeMaterialSources(
                    CollectRequiredMaterials(),
                    manifest,
                    out HashSet<Material> normalizedSources,
                    out reason))
            {
                return false;
            }

            foreach (Material source in normalizedSources)
            {
                if (!TryResolveBrgShader(
                        source,
                        out Shader baseShader,
                        out reason))
                {
                    return false;
                }

                if (!entries.TryGetValue(source, out RadialBrgMaterialManifestEntry entry) ||
                    (!entry.DirectDraw && entry.SidecarMaterial == null))
                {
                    reason = $"BRG sidecar is missing: {AssetDatabase.GetAssetPath(source)}";
                    return false;
                }

                string sourcePath = AssetDatabase.GetAssetPath(source);
                Shader expectedBrgShader = GetExpectedBrgShader(baseShader);
                string currentHash = expectedBrgShader != null
                    ? ComputeDependencyHash(source, expectedBrgShader, baseShader)
                    : string.Empty;
                if (!IsEntryCurrent(
                        entry,
                        source,
                        expectedBrgShader,
                        currentHash))
                {
                    reason = $"BRG sidecar is stale: {sourcePath}";
                    return false;
                }
            }

            return true;
        }

        /// <summary>
        /// Player Build開始時にManifestを準備します。未作成か空ならBuild Settingsとロード済みSceneから生成します。
        /// ビルドで使う変換済みMaterialに未保存の取り込み結果がある場合は、
        /// そのMaterialを同期保存し、影響するsidecarを確定した依存Hashで更新します。
        /// Build対象Sceneのsidecar不足・古いHash・
        /// 未対応ShaderはIProcessSceneWithReportで、そのSceneコピーに対して厳格に
        /// 検証します。EditorBuildSettings外の明示Scene buildが無関係なSceneへ依存しない
        /// ための境界です。
        /// </summary>
        internal static bool TryValidateBuildManifestAvailability(
            IReadOnlyList<string> buildScenes, out string reason)
        {
            reason = string.Empty;
            try
            {
                RadialBrgMaterialManifest manifest = LoadEditorManifest();
                // 途中で止まった準備は、空の一覧だけを残します。空なら、まだ無いときと同じに作ります。
                if (manifest == null || manifest.Entries.Count == 0)
                {
                    GenerateSidecars();
                    manifest = LoadEditorManifest();
                }

                if (manifest == null)
                {
                    reason = "Scene BRG manifest is missing.";
                    return false;
                }

                HashSet<Material> committed = CommitDirtyBuildMaterialSources(manifest, buildScenes);
                if (committed.Count != 0)
                {
                    RefreshCommittedBuildSidecars(committed);
                }
                return true;
            }
            catch (Exception exception)
            {
                reason = "Scene BRG manifest preparation failed: " + exception.Message;
                return false;
            }
        }

        /// <summary>
        /// 選択したBuild Sceneが参照する、対数用シェーダーの未保存な元Materialと、Omniの写しだけを確定します。
        /// </summary>
        internal static HashSet<Material> CommitDirtyBuildMaterialSources(
            RadialBrgMaterialManifest manifest, IReadOnlyList<string> buildScenes)
        {
            var committed = new HashSet<Material>();
            if (buildScenes == null || buildScenes.Count == 0) return committed;

            HashSet<string> dependencies = null;
            foreach (RadialBrgMaterialManifestEntry entry in manifest.Entries)
            {
                Material source = entry?.SourceMaterial;
                if (source == null || !EditorUtility.IsDirty(source) || committed.Contains(source)) continue;

                string path = AssetDatabase.GetAssetPath(source);
                if (string.IsNullOrEmpty(path) || !path.StartsWith("Assets/", StringComparison.Ordinal) ||
                    !path.EndsWith(".mat", StringComparison.OrdinalIgnoreCase) ||
                    AssetDatabase.IsSubAsset(source) ||
                    !OmniMaterialCopies.TryParse(path, out _, out _, out _) &&
                    !OmniMaterialShaderSwitchService.IsApplied(source)) continue;

                if (dependencies == null)
                {
                    var paths = new List<string>(buildScenes);
                    paths.RemoveAll(string.IsNullOrEmpty);
                    dependencies = new HashSet<string>(
                        AssetDatabase.GetDependencies(paths.ToArray(), recursive: true),
                        StringComparer.OrdinalIgnoreCase);
                }
                if (!dependencies.Contains(path)) continue;
                // 描画しただけのMaterialは、ビルドの中でも保存されないので、依存Hashは変わりません。
                if (OmniMaterialSaveFilter.IsOnlyRevalidated(path)) continue;

                // Unityがビルド途中で書き込む前に、取り込み済みの元Materialと依存Hashをそろえます。
                AssetDatabase.SaveAssetIfDirty(source);
                if (EditorUtility.IsDirty(source))
                    throw new BuildFailedException($"Scene BRG source material could not be saved: {path}");
                AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);
                if (source == null || EditorUtility.IsDirty(source))
                    throw new BuildFailedException($"Scene BRG source material did not settle after import: {path}");

                committed.Add(source);
            }
            return committed;
        }

        private static void RefreshCommittedBuildSidecars(HashSet<Material> committed)
        {
            using IDisposable preparation = RadialMaterialPreparationState.Begin();
            if (s_IsGeneratingSidecars)
                throw new InvalidOperationException("Sidecar generation is already in progress.");

            s_IsGeneratingSidecars = true;
            RadialSceneBatchRendererService.SetEditorManifestPreparationPending(true);
            try
            {
                var result = new SidecarPreparationResult();
                if (!TryPrepareSidecars(committed, forceRewrite: false, replaceEntries: false,
                        retryFailedRadialBases: true, result))
                    throw new BuildFailedException(result.Failure.ToString());

                if (!TryPrepareEditorOverrides(result.Manifest, LoadedScenesContainEnabledRadialCamera(), out string overrideFailure))
                {
                    RadialSceneBatchRendererService.BlockEditorActivation(overrideFailure);
                    throw new BuildFailedException(overrideFailure);
                }
                RadialSceneBatchRendererService.SetEditorManifest(result.Manifest);
                Debug.Log($"[Omni][Scene BRG] Prepared sidecars for {committed.Count} saved build materials.");
            }
            finally
            {
                s_HasReconciledSourceSet = false;
                s_IsGeneratingSidecars = false;
            }
        }

        internal static bool TryBuildSceneManifestEntries(
            Scene scene,
            out List<RadialBrgMaterialManifestEntry> sceneEntries,
            out string reason)
        {
            sceneEntries = new List<RadialBrgMaterialManifestEntry>();
            reason = string.Empty;
            RadialBrgMaterialManifest manifest = LoadEditorManifest();
            if (manifest == null)
            {
                reason = "Scene BRG manifest is missing.";
                return false;
            }

            var entriesBySource =
                new Dictionary<Material, RadialBrgMaterialManifestEntry>();
            foreach (RadialBrgMaterialManifestEntry entry in manifest.Entries)
            {
                if (entry?.SourceMaterial != null)
                {
                    entriesBySource[entry.SourceMaterial] = entry;
                }
            }

            var collectedSources = new HashSet<Material>();
            CollectSceneMaterials(scene, collectedSources);
            if (!TryNormalizeMaterialSources(
                    collectedSources,
                    manifest,
                    out HashSet<Material> sources,
                    out reason))
            {
                return false;
            }
            var orderedSources = new List<Material>(sources);
            orderedSources.Sort((left, right) => string.Compare(
                AssetDatabase.GetAssetPath(left),
                AssetDatabase.GetAssetPath(right),
                StringComparison.OrdinalIgnoreCase));

            foreach (Material source in orderedSources)
            {
                if (!TryResolveBrgShader(
                        source,
                        out Shader baseShader,
                        out reason))
                {
                    return false;
                }

                if (!entriesBySource.TryGetValue(
                        source,
                        out RadialBrgMaterialManifestEntry entry) ||
                    (!entry.DirectDraw && entry.SidecarMaterial == null))
                {
                    reason =
                        $"BRG sidecar is missing: {AssetDatabase.GetAssetPath(source)}";
                    return false;
                }

                Shader expectedBrgShader = GetExpectedBrgShader(baseShader);
                string currentHash = expectedBrgShader != null
                    ? ComputeDependencyHash(source, expectedBrgShader, baseShader)
                    : string.Empty;
                if (!IsEntryCurrent(
                        entry,
                        source,
                        expectedBrgShader,
                        currentHash))
                {
                    reason=DescribeStaleEntry(
                        source,entry,expectedBrgShader,currentHash);
                    return false;
                }

                if (entry.DirectDraw)
                {
                    var directEntry = new RadialBrgMaterialManifestEntry();
                    directEntry.Initialize(source, null, entry.DependencyHash, true, entry.DirectDrawReason);
                    sceneEntries.Add(directEntry);
                }
                else sceneEntries.Add(entry);
            }

            return true;
        }

        private static void InitializeDelayed()
        {
            RadialSceneBatchRendererService.SetEditorManifestPreparationPending(true);
            // FlushRefreshが同じ更新境界で全ロード済みSceneのsidecarを準備するまで、
            // manifestを公開しません。ここで旧manifestを公開すると、Material sourceが
            // 未準備のSceneに対してServiceが再構築してしまいます。
            RadialSceneBatchRendererService.EnsureInitialized();
            QueueRefresh();
        }

        internal static void QueueRefresh()
        {
            s_FullRebuildQueued = true;
            QueueRefreshWork();
        }

        /// <summary>
        /// 生成・破棄・Component構造変更を同一Editor更新へ集約し、
        /// Stable Resident Cache有効時はmembership Patchだけを要求します。
        /// </summary>
        private static void QueueMembershipPatch()
        {
            QueueRefreshWork();
        }

        private static void QueueRefreshWork()
        {
            if (s_RefreshQueued) return;
            s_RefreshQueued = true;
            EditorApplication.update -= FlushRefresh;
            if (s_MaterialPreparationScope == null)
            {
                s_MaterialPreparationScope =
                    RadialMaterialPreparationState.Begin();
            }

            EditorApplication.update += FlushRefresh;
            RaisePreparationStatusChanged();
        }

        private static void FlushRefresh()
        {
            EditorApplication.update -= FlushRefresh;
            try
            {
                FlushRefreshCore();
            }
            finally
            {
                if (!s_RefreshQueued)
                {
                    CompleteMaterialPreparation();
                    RaisePreparationStatusChanged();
                }
            }
        }

        // Batch studies own an in-memory manifest across Editor updates. Defer automatic
        // asset preparation until the study restores the project manifest.
        private static bool s_BatchManifestOwned;
        internal static void SetBatchManifestOwnerForTests(bool owned)
        {
            if (!Application.isBatchMode || owned == s_BatchManifestOwned)
                throw new InvalidOperationException("Invalid batch manifest ownership transition.");
            s_BatchManifestOwned = owned;
            if (!owned) QueueRefresh();
        }

        private static void FlushRefreshCore()
        {
            EditorApplication.update -= FlushRefresh;
            s_RefreshQueued = false;
            bool fullRebuild = s_FullRebuildQueued;

            s_FullRebuildQueued = false;
            if (s_BatchManifestOwned) return;
            // 同期生成中の入れ子更新では準備を失敗扱いにせず、次の更新境界へ回します。
            if (EditorApplication.isCompiling || EditorApplication.isUpdating ||
                s_IsGeneratingSidecars)
            {
                if (fullRebuild)
                {
                    QueueRefresh();
                }
                else
                {
                    QueueMembershipPatch();
                }
                return;
            }

            // Play移行中のScene入れ替えでは再構築しません。Entered通知で再予約します。
            if (!EditorApplication.isPlaying && EditorApplication.isPlayingOrWillChangePlaymode)
            {
                return;
            }

            // Play中にRadialCameraが有効になって止めた後は、検査しないmanifest復元で戻しません。
            if (EditorApplication.isPlaying && BlockedUntilRadialRevalidation)
            {
                return;
            }

            if (EditorApplication.isPlaying &&
                RadialBatchRendererRegistry.Mode != RadialSceneBatchBackendMode.Legacy &&
                (RadialSceneBatchRendererService.EditorManifestPreparationPendingForDiagnostics ||
                 !RadialSceneBatchRendererService.EditorManifestPresentForDiagnostics))
            {
                if (!TryRestorePlayManifest(out string playReason))
                {
                    AbortPlayPreparation(playReason);
                    return;
                }
            }

            if (!EditorApplication.isPlayingOrWillChangePlaymode)
            {
                // Omni Managerの明示要求は、自動準備と同じ更新境界・同じ重複排除で実行します。
                bool manual = s_ManualLoadedSceneRequested;
                s_ManualLoadedSceneRequested = false;
                RadialSceneBrgPreparationTrigger trigger =
                    RadialSceneBrgPreparationTrigger.Automatic;
                if (manual)
                {
                    trigger = RadialSceneBrgPreparationTrigger.Manual;
                }
                if (!TryEnsureLoadedSceneSidecars(
                        fullRebuild || manual,
                        forceRewrite: manual,
                        out SidecarPreparationResult preparation,
                        requireRadial: manual || LoadedScenesContainEnabledRadialCamera()))
                {
                    // 一次準備失敗後もServiceを保留し、同一更新内で二次的な
                    // 空manifestエラーを出さないようにします。
                    RadialSceneBatchRendererService.SetEditorManifestPreparationPending(true);
                    RecordPreparationReport(
                        trigger,
                        RadialSceneBrgPreparationScope.LoadedScenes,
                        preparation);
                    string prefix = "[Omni][Scene BRG] Automatic sidecar preparation failed: ";
                    if (manual)
                    {
                        prefix = "[Omni][Scene BRG] Omni Manager sidecar check failed: ";
                    }

                    ReportPreparationFailure(
                        trigger,
                        prefix,
                        preparation.Failure.ToString());

                    // 一次原因だけをConsoleへ残し、同じ更新境界でServiceが空Manifestを
                    // 再評価して二次エラーを出さないようにします。次のScene/Asset更新で再試行します。
                    return;
                }

                // 有効なRadialCameraが無いSceneでは上書きPassにRadial投影は要らず、BRGのinstanceを読めれば足ります。
                // 後から有効になったときはOnRadialCameraEnabledで、描画前に検査し直します。
                bool requireRadialProjection = LoadedScenesContainEnabledRadialCamera();
                RenderObjectsValidatedWithoutRadial = false;
                if (!TryPrepareEditorOverrides(preparation.Manifest, requireRadialProjection, out string compatibilityReason))
                {
                    string failure =
                        "Render Objects override is not Scene BRG compatible. " +
                        compatibilityReason;
                    RadialSceneBatchRendererService.BlockEditorActivation(failure);
                    preparation.Failure = CreateFailure(
                        RadialSceneBrgPreparationStage.RenderObjectsCompatibility,
                        null,
                        null,
                        failure);
                    RecordPreparationReport(
                        trigger,
                        RadialSceneBrgPreparationScope.LoadedScenes,
                        preparation);
                    ReportPreparationFailure(
                        trigger,
                        "[Omni][Scene BRG] Activation blocked: ",
                        failure);
                    return;
                }

                BlockedUntilRadialRevalidation = false;
                s_LastAutomaticFailure = string.Empty;
                RadialSceneBatchRendererService.SetEditorManifest(preparation.Manifest);
                if (!preparation.SkippedAsUnchanged || manual)
                {
                    RecordPreparationReport(
                        trigger,
                        RadialSceneBrgPreparationScope.LoadedScenes,
                        preparation);
                }

                if (manual)
                {
                    fullRebuild = true;
                    Debug.Log(
                        "[Omni][Scene BRG] Loaded Scene sidecars were checked from " +
                        $"Omni Manager: materials={preparation.RequiredMaterials}, " +
                        $"updated={preparation.UpdatedSidecars}.");
                }
                else if (preparation.Changed)
                {
                    Debug.Log(
                        "[Omni][Scene BRG] Loaded Scene sidecars were " +
                        "updated incrementally.");
                }
            }

            ApplyQueuedServiceChanges(fullRebuild);
        }

        /// <summary>
        /// EditorApplication.updateはEdit Mode BRGの安全なcommit境界です。
        /// ExecuteAlways.UpdateはScene変更がないEdit Modeで継続呼び出しを保証しないため、
        /// requestだけを残さず、この境界内で必ず消化します。
        /// </summary>
        private static void ApplyQueuedServiceChanges(bool fullRebuild)
        {
            if (fullRebuild)
            {
                RadialSceneBatchRendererService.RequestRebuild();
            }
            else
            {
                RadialSceneBatchRendererService.RequestPatch();
            }

            RadialSceneBatchRendererService.ProcessPendingChanges();
        }

        private static void OnProjectChanged()
        {
            // 自分の SaveAssets/Refresh が返ってきただけなら、1件消費して何もしません。
            // s_IsGeneratingSidecars は同期スコープ用で、遅延配送のここまでは届きません。
            if (s_SelfInducedProjectChanges > 0)
            {
                s_SelfInducedProjectChanges--;
                return;
            }

            if (!s_IsGeneratingSidecars)
            {
                QueueRefresh();
            }
        }

        private static void OnObjectChangesPublished(ref ObjectChangeEventStream stream)
        {
            // Play中の動的Objectは公開Registry/VisibilityRelay/MarkDirtyを正本にします。
            // EditorのObjectChangeを重ねて全Rebuildすると、同じ変更を二重処理してしまいます。
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                return;
            }

            bool requiresFullRebuild = false;
            bool requiresMembershipPatch = false;
            for (int eventIndex = 0;
                 eventIndex < stream.length && !requiresFullRebuild;
                 eventIndex++)
            {
                switch (stream.GetEventType(eventIndex))
                {
                    case ObjectChangeKind.CreateGameObjectHierarchy:
                    case ObjectChangeKind.DestroyGameObjectHierarchy:
                    case ObjectChangeKind.ChangeGameObjectStructureHierarchy:
                    case ObjectChangeKind.ChangeGameObjectStructure:
                        requiresMembershipPatch = true;
                        break;

                    case ObjectChangeKind.ChangeGameObjectParent:
                    case ObjectChangeKind.UpdatePrefabInstances:
                        // Scene culling mask、Logical依存、BatchKeyが同時に変わり得るため、
                        // membershipだけと断定できない通知は厳格な再構築を維持します。
                        requiresFullRebuild = true;
                        break;

                    case ObjectChangeKind.ChangeGameObjectOrComponentProperties:
                        stream.GetChangeGameObjectOrComponentPropertiesEvent(
                            eventIndex,
                            out ChangeGameObjectOrComponentPropertiesEventArgs properties);
                        UnityEngine.Object propertyObject =
                            EditorUtility.EntityIdToObject(properties.entityId);
                        // Edit ModeではRadialCameraのOnEnableが呼ばれないので、有効化（Inspectorの
                        // チェックやGameObjectの有効化）をここで受けて検査し直します。
                        if (IsRadialCameraEnableChange(propertyObject) &&
                            LoadedScenesContainEnabledRadialCamera())
                        {
                            OnRadialCameraEnabled();
                        }
                        if (RequiresMembershipPatchForPropertyObject(propertyObject))
                        {
                            requiresMembershipPatch = true;
                        }
                        else
                        {
                            requiresFullRebuild =
                                RequiresBrgRebuildForPropertyObject(propertyObject);
                        }
                        break;

                    case ObjectChangeKind.ChangeAssetObjectProperties:
                        stream.GetChangeAssetObjectPropertiesEvent(
                            eventIndex,
                            out ChangeAssetObjectPropertiesEventArgs assetProperties);
                        requiresFullRebuild = RequiresBrgRebuildForPropertyObject(
                            EditorUtility.EntityIdToObject(assetProperties.entityId));
                        break;

                    case ObjectChangeKind.ChangeChildrenOrder:
                    case ObjectChangeKind.ChangeRootOrder:
                    case ObjectChangeKind.ChangeScene:
                    case ObjectChangeKind.CreateAssetObject:
                    case ObjectChangeKind.DestroyAssetObject:
                    case ObjectChangeKind.None:
                    default:
                        // 並び順、Scene dirty、姿勢とは無関係なasset通知では
                        // MeshRendererのmembership/BatchKeyは変化しません。
                        break;
                }
            }

            if (requiresFullRebuild)
            {
                QueueRefresh();
            }
            else if (requiresMembershipPatch)
            {
                QueueMembershipPatch();
            }
        }

        private static bool RequiresMembershipPatchForPropertyObject(
            UnityEngine.Object changedObject)
        {
            if (changedObject is MeshRenderer renderer)
            {
                return CanEverBecomeResident(renderer) &&
                    !RadialSceneBatchRendererService
                        .TryGetResidentHandleForDiagnostics(renderer, out _);
            }

            if (changedObject is MeshFilter filter)
            {
                MeshRenderer owner = filter.GetComponent<MeshRenderer>();
                return owner != null &&
                    CanEverBecomeResident(owner) &&
                    !RadialSceneBatchRendererService
                        .TryGetResidentHandleForDiagnostics(owner, out _);
            }

            if (changedObject is not GameObject gameObject ||
                EditorUtility.IsPersistent(gameObject) ||
                !gameObject.scene.IsValid() || !gameObject.scene.isLoaded ||
                EditorSceneManager.IsPreviewSceneObject(gameObject))
            {
                return false;
            }

            MeshRenderer[] renderers =
                gameObject.GetComponentsInChildren<MeshRenderer>(true);
            if (renderers.Length == 0)
            {
                return false;
            }

            // 常駐になり得ない Renderer（DontSave 系）しか無い GameObject では、
            // membership が変化しようがないので patch を要求しません。上の
            // MeshRenderer / MeshFilter 分岐と同じ理由です。
            bool hasEligible = false;
            for (int index = 0; index < renderers.Length; index++)
            {
                if (!CanEverBecomeResident(renderers[index]))
                {
                    continue;
                }

                hasEligible = true;
                if (RadialSceneBatchRendererService
                    .TryGetResidentHandleForDiagnostics(renderers[index], out _))
                {
                    return false;
                }
            }

            return hasEligible;
        }

        /// <summary>
        /// この Renderer がそもそも Scene BRG の常駐対象になり得るかを判定します。
        /// </summary>
        /// <remarks>
        /// <para>
        /// 常駐可否の正本は <see cref="IsEligible"/> で、そこは
        /// <see cref="HasDontSaveInHierarchy"/> により DontSave 系を親までさかのぼって除外します。
        /// つまり DontSave の Renderer は<b>絶対に常駐にならない</b>ので、
        /// 「常駐していない」ことを根拠に membership patch を要求するのは誤りです。
        /// </para>
        /// <para>
        /// これを見ていなかったため、Scene View 比較表示の
        /// <c>Omni Standard Reference Proxy</c>（HideFlags.HideAndDontSave）が毎 Repaint で
        /// patch を要求し、再描画と BRG 再構築が互いを起こし続ける自己持続ループになっていました。
        /// 兄弟の <see cref="RequiresBrgRebuildForPropertyObject"/> は同じ除外を既に持っています。
        /// </para>
        /// </remarks>
        private static bool CanEverBecomeResident(MeshRenderer renderer)
        {
            return IsEligible(renderer);
        }

        private static bool RequiresBrgRebuildForPropertyObject(
            UnityEngine.Object changedObject)
        {
            // TransformAccessArrayとLogicalTransform.RenderPoseChangedが、これらの姿勢を
            // resident単位で更新します。Scene全体再構築へ昇格させてはいけません。
            if (changedObject is Transform || changedObject is Omni.Logical.Transform ||
                changedObject is Camera)
            {
                return false;
            }

            if (changedObject is MeshRenderer || changedObject is MeshFilter ||
                changedObject is Material || changedObject is Mesh ||
                changedObject is Shader)
            {
                return true;
            }

            if (changedObject is not GameObject gameObject ||
                EditorUtility.IsPersistent(gameObject) ||
                !gameObject.scene.IsValid() || !gameObject.scene.isLoaded ||
                EditorSceneManager.IsPreviewSceneObject(gameObject))
            {
                return false;
            }

            const HideFlags excluded =
                HideFlags.DontSaveInEditor | HideFlags.HideAndDontSave;
            return (gameObject.hideFlags & excluded) == 0;
        }

        internal static bool RequiresBrgRebuildForPropertyObjectForTests(
            UnityEngine.Object changedObject) =>
            RequiresBrgRebuildForPropertyObject(changedObject);

        internal static bool RequiresMembershipPatchForPropertyObjectForTests(
            UnityEngine.Object changedObject) =>
            RequiresMembershipPatchForPropertyObject(changedObject);

        private static void OnSceneOpened(Scene scene, OpenSceneMode mode)
        {
            // Opening the same path in Single mode can reload the Scene without
            // delivering sceneClosing. Release the old native BRG before the
            // first SceneView repaint so it cannot cull destroyed residents.
            if (mode == OpenSceneMode.Single)
            {
                RadialSceneBatchRendererService.PrepareForEditorSceneTransition();
            }

            QueueRefresh();
        }
        private static void OnSceneClosing(Scene scene, bool removingScene)
        {
            RadialSceneBatchRendererService.PrepareForEditorSceneTransition();
        }
        private static void OnSceneClosed(Scene scene) => QueueRefresh();

        /// <summary>
        /// 現在ロード済みの通常Sceneに不足するsidecarだけを生成します。
        /// Build Settings外の作業Sceneを開いた場合も、全Manifestを作り直しません。
        /// </summary>
        /// <param name="forceReconcile">
        /// true なら Material 集合が前回と同じでも全突合します。Scene 開閉・Play切替・Undo・
        /// Asset変更・Material/Shader の内容変更など、集合に現れない陳腐化を拾う経路では必ず true を渡します。
        /// false は「GameObject の増減など membership だけが動いた」通知に限定します。
        /// </param>
        /// <param name="forceRewrite">
        /// true なら依存Hashが一致するsidecarも元Materialから複製し直します。Omni Managerの
        /// 明示的な再生成だけが使います。保存せずに変更された元Materialの値は依存Hashに
        /// 現れないため、利用者が明示した場合に限り全件を写し直します。
        /// 同じ明示操作なので、生成に失敗したと記録した元Shaderの生成も試み直します
        /// （<see cref="s_FailedRadialBaseGenerations"/>）。
        /// </param>
        /// <param name="result">準備結果。失敗時は段階・元Material・影響Rendererを保持します。</param>
        private static bool TryEnsureLoadedSceneSidecars(
            bool forceReconcile,
            bool forceRewrite,
            out SidecarPreparationResult result,
            bool requireRadial = true)
        {
            result = new SidecarPreparationResult();
            if (s_IsGeneratingSidecars)
            {
                result.Failure = CreateFailure(
                    RadialSceneBrgPreparationStage.CollectMaterials,
                    null,
                    null,
                    "Sidecar generation is already in progress.");
                return false;
            }

            try
            {
                s_IsGeneratingSidecars = true;
                HashSet<Material> collectedSources = CollectLoadedSceneMaterials();

                // membershipだけの通知で、かつ対象Material集合が前回突合時と同一なら、
                // Material 1枚あたり3回の AssetDatabase.GetAssetDependencyHash
                // （ComputeDependencyHash）を丸ごと省きます。
                //
                // 集合に現れない陳腐化（元Materialの内容変更、Shader再生成、import）は
                // すべて requiresFullRebuild 側の通知になり forceReconcile=true で来るため、
                // ここで取りこぼしません（OnObjectChangesPublished の Material/Shader 分岐、
                // OnProjectChanged、sceneOpened/Closed、playModeStateChanged、undoRedoPerformed）。
                ulong signature = ComputeSourceSetSignature(collectedSources);
                if (!forceReconcile &&
                    !forceRewrite &&
                    s_HasReconciledSourceSet &&
                    s_LastReconciledRequiresRadial == requireRadial &&
                    s_LastReconciledSourceSignature == signature)
                {
                    result.Manifest = LoadEditorManifest();
                    if (result.Manifest != null)
                    {
                        result.SkippedAsUnchanged = true;
                        return true;
                    }
                }

                if (!TryPrepareSidecars(
                        collectedSources,
                        forceRewrite,
                        replaceEntries: false,
                        retryFailedRadialBases: forceRewrite,
                        result,
                        requireRadial))
                {
                    // 失敗した集合を「突合済み」のまま残すと、次のmembership通知で上の近道が
                    // 成功を返し、Fail Closed中のServiceへ古いManifestを再公開してしまいます。
                    s_HasReconciledSourceSet = false;
                    return false;
                }

                // Shader・Material・Hashの最終検証後だけ、この集合を公開可能として記録します。
                s_LastReconciledSourceSignature = signature;
                s_LastReconciledRequiresRadial = requireRadial;
                s_HasReconciledSourceSet = true;
                return true;
            }
            catch (Exception exception)
            {
                s_HasReconciledSourceSet = false;
                result.Failure ??= CreateFailure(
                    RadialSceneBrgPreparationStage.CollectMaterials,
                    null,
                    null,
                    exception.Message);
                return false;
            }
            finally
            {
                s_IsGeneratingSidecars = false;
            }
        }

        /// <summary>
        /// 収集済みMaterialのsidecarを3段階で準備します。
        /// <list type="number">
        /// <item>書込み前に、全Materialの正規化・Radial基礎・BRG Shader解決・Shader本文変換を検証します。</item>
        /// <item>BRG Shaderを書き込み、全件のImport成功を確認します。</item>
        /// <item>その後にだけsidecar MaterialとManifestを更新します。</item>
        /// </list>
        /// 以前は1件ずつShader書込み→sidecar書換えを進めたため、後続Materialの変換失敗で
        /// Manifestに載らない書換え済みsidecarと生成Shaderが残りました。
        /// </summary>
        /// <param name="collectedSources">Scene収集結果。Runtime cloneを含み得ます。</param>
        /// <param name="forceRewrite">依存Hashが一致するsidecarも複製し直すならtrue。</param>
        /// <param name="replaceEntries">
        /// trueならManifestをこの集合だけで置き換え、対象外になった生成Shaderを削除します
        /// （Build Settingsを含む全体生成）。falseなら既存entryへ差分を統合します。
        /// </param>
        /// <param name="retryFailedRadialBases">
        /// trueなら、このドメインで生成に失敗したと記録した元Shaderも生成を試み直します（明示操作）。
        /// falseなら記録した理由で失敗し、生成器を呼びません（自動準備）。
        /// </param>
        /// <param name="result">結果の格納先。呼出し側で <see cref="s_IsGeneratingSidecars"/> を保持します。</param>
        private static bool TryPrepareSidecars(
            HashSet<Material> collectedSources,
            bool forceRewrite,
            bool replaceEntries,
            bool retryFailedRadialBases,
            SidecarPreparationResult result,
            bool requireRadial = true)
        {
            var stage = RadialSceneBrgPreparationStage.LoadManifest;
            try
            {
                return TryPrepareSidecarsCore(
                    collectedSources,
                    forceRewrite,
                    replaceEntries,
                    retryFailedRadialBases,
                    result,
                    requireRadial,
                    ref stage);
            }
            catch (Exception exception)
            {
                // 各段階で分類済みの失敗は保持し、予期しない例外だけを実行中の段階へ帰属させます。
                result.Failure ??= CreateFailure(stage, null, null, exception.Message);
                return false;
            }
        }

        private static bool TryPrepareSidecarsCore(
            HashSet<Material> collectedSources,
            bool forceRewrite,
            bool replaceEntries,
            bool retryFailedRadialBases,
            SidecarPreparationResult result,
            bool requireRadial,
            ref RadialSceneBrgPreparationStage stage)
        {
            EnsureFolder(OmniGeneratedAssetPaths.GeneratedRoot, "BRG");
            EnsureFolder(GeneratedRoot, "Materials");
            EnsureFolder(GeneratedRoot, "Shaders");
            EnsureFolder(GeneratedRoot, "Editor");

            RadialBrgMaterialManifest manifest = LoadEditorManifest();
            if (manifest == null)
            {
                manifest = ScriptableObject.CreateInstance<RadialBrgMaterialManifest>();
                AssetDatabase.CreateAsset(manifest, ManifestPath);
                result.Changed = true;
            }

            stage = RadialSceneBrgPreparationStage.ResolveAuthoringMaterial;
            if (!TryNormalizeMaterialSources(
                    collectedSources,
                    manifest,
                    out HashSet<Material> sources,
                    out Material unresolvedMaterial,
                    out string reason))
            {
                result.Failure = CreateFailure(
                    RadialSceneBrgPreparationStage.ResolveAuthoringMaterial,
                    unresolvedMaterial,
                    null,
                    reason);
                return false;
            }

            var orderedSources = new List<Material>(sources);
            orderedSources.Sort((left, right) => string.Compare(
                AssetDatabase.GetAssetPath(left),
                AssetDatabase.GetAssetPath(right),
                StringComparison.OrdinalIgnoreCase));
            result.RequiredMaterials = orderedSources.Count;
            stage = RadialSceneBrgPreparationStage.PrepareRadialMaterial;
            bool radialBasesChanged = false;
            if (requireRadial && !TryEnsureRadialMaterialBases(
                    orderedSources,
                    retryFailedRadialBases,
                    out radialBasesChanged,
                    out Material radialFailureSource,
                    out reason))
            {
                result.Failure = CreateFailure(
                    RadialSceneBrgPreparationStage.PrepareRadialMaterial,
                    radialFailureSource,
                    null,
                    reason);
                return false;
            }
            result.Changed |= radialBasesChanged;

            var existingBySource =
                new Dictionary<Material, RadialBrgMaterialManifestEntry>();
            foreach (RadialBrgMaterialManifestEntry entry in manifest.Entries)
            {
                if (entry?.SourceMaterial != null)
                {
                    existingBySource[entry.SourceMaterial] = entry;
                }
            }

            // 1. 検証: ここまでで失敗したら、生成Shader・sidecar・Manifestへ一切書き込みません。
            stage = RadialSceneBrgPreparationStage.ResolveBrgShader;
            var workItems = new List<SidecarWorkItem>();
            var shaderPlans = new Dictionary<Shader, BrgShaderPlan>();
            var orderedPlans = new List<BrgShaderPlan>();
            var replacements = new List<RadialBrgMaterialManifestEntry>();
            foreach (Material source in orderedSources)
            {
                string sourcePath = AssetDatabase.GetAssetPath(source);
                if (!EditorUtility.IsPersistent(source) ||
                    string.IsNullOrEmpty(sourcePath))
                {
                    result.Failure = CreateFailure(
                        RadialSceneBrgPreparationStage.ResolveAuthoringMaterial,
                        source,
                        null,
                        $"Scene Material is not a persistent asset: {source?.name}");
                    return false;
                }

                if (!TryResolveBrgShader(
                        source,
                        out Shader baseShader,
                        out reason))
                {
                    if (!requireRadial && CanKeepStandardMaterialOnRenderer(source))
                    {
                        if (!existingBySource.TryGetValue(source, out var current) ||
                            !IsStandardMaterialDirectDraw(current))
                        {
                            var directEntry = new RadialBrgMaterialManifestEntry();
                            directEntry.Initialize(
                                source, null, string.Empty, true,
                                RadialBrgMaterialManifestEntry.StandardRenderingDirectDrawReason);
                            replacements.Add(directEntry);
                        }
                        continue;
                    }

                    result.Failure = CreateFailure(
                        RadialSceneBrgPreparationStage.ResolveBrgShader,
                        source,
                        null,
                        reason);
                    return false;
                }

                if (!forceRewrite)
                {
                    existingBySource.TryGetValue(
                        source,
                        out RadialBrgMaterialManifestEntry existing);
                    Shader expectedBrgShader = GetExpectedBrgShader(baseShader);
                    string currentHash = expectedBrgShader != null
                        ? ComputeDependencyHash(source, expectedBrgShader, baseShader)
                        : string.Empty;
                    if (IsEntryCurrent(
                            existing,
                            source,
                            expectedBrgShader,
                            currentHash))
                    {
                        continue;
                    }
                }

                string guid = AssetDatabase.AssetPathToGUID(sourcePath);
                if (string.IsNullOrEmpty(guid))
                {
                    result.Failure = CreateFailure(
                        RadialSceneBrgPreparationStage.ResolveAuthoringMaterial,
                        source,
                        baseShader,
                        $"Material GUID is unavailable: {sourcePath}");
                    return false;
                }

                if (!TryPlanBrgShaderTree(
                        baseShader,
                        source,
                        shaderPlans,
                        orderedPlans,
                        new HashSet<Shader>(),
                        out BrgShaderPlan plan,
                        out reason))
                {
                    result.Failure = CreateFailure(
                        RadialSceneBrgPreparationStage.ConvertBrgShader,
                        source,
                        baseShader,
                        reason);
                    return false;
                }

                workItems.Add(new SidecarWorkItem(source, baseShader, guid, plan));
            }

            // 2. BRG Shader: 全件のImport成功を確認してからsidecarへ進みます。
            // ここで書いたShaderは元Shaderから決定的に作る派生物なので、後続の失敗で残っても
            // 次回の生成で同じ内容になります。
            stage = RadialSceneBrgPreparationStage.ImportBrgShader;
            var requiredGeneratedShaders =
                new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (BrgShaderPlan plan in orderedPlans)
            {
                try
                {
                    bool terrainInputChanged = false;
                    if (plan.UsesTerrainInput)
                    {
                        terrainInputChanged =
                            WriteBrgTerrainInput(plan.TerrainInputPath, plan.TerrainInputText);
                    }

                    WriteBrgShader(plan, terrainInputChanged);
                }
                catch (Exception exception)
                {
                    result.Failure = CreateFailure(
                        RadialSceneBrgPreparationStage.ImportBrgShader,
                        plan.FirstSource,
                        plan.BaseShader,
                        exception.Message);
                    return false;
                }

                string brgShaderPath = AssetDatabase.GetAssetPath(plan.Result);
                if (brgShaderPath.StartsWith(
                        ShadersRoot + "/", StringComparison.OrdinalIgnoreCase))
                {
                    requiredGeneratedShaders.Add(brgShaderPath);
                }
            }

            // 3. sidecar Material: 全Shaderが揃った後にだけ書き換えます。
            stage = RadialSceneBrgPreparationStage.WriteSidecar;
            foreach (SidecarWorkItem item in workItems)
            {
                try
                {
                    string sidecarPath = $"{MaterialsRoot}/{item.Guid}_BRG.mat";
                    Material sidecar =
                        AssetDatabase.LoadAssetAtPath<Material>(sidecarPath);
                    bool created = sidecar == null;
                    if (created)
                    {
                        // 作成してから設定すると、設定前の状態でディスクへ書かれたあと、後続のCreateAssetが
                        // 起こすimportで設定が捨てられ、保存時には元のShader・Instancing無しのsidecarになります
                        // （新規Materialの最初のPlayだけが「incomplete／stale」で止まった原因）。
                        // 新規は設定を終えてから作成します。
                        sidecar = new Material(item.Source);
                    }
                    else
                    {
                        EditorUtility.CopySerialized(item.Source, sidecar);
                    }

                    // 元がMaterial Variantだと写しもVariantになり、Shaderを設定できません（Unityが拒否し、
                    // sidecarが親のShaderのまま残って準備全体が「incomplete」で止まっていました）。
                    // 親を外して現在の値を持つ独立Materialにしてから、BRG Shaderを設定します。
                    if (sidecar.isVariant)
                    {
                        sidecar.parent = null;
                    }

                    Shader brgShader = item.Plan.Result;
                    sidecar.shader = brgShader;
                    // Shaderを設定すると custom render queue が既定(-1)へ戻り、元Materialで指定した
                    // 透明物体の描画順がBRGだけ失われます（CosmicScaleのブラックホールで観測）。元の値を写し直します。
                    sidecar.renderQueue = item.Source.rawRenderQueue;
                    sidecar.name = GetSidecarAssetName(item.Guid);
                    sidecar.enableInstancing = true;
                    sidecar.EnableKeyword(DotsInstancingKeyword);
                    EditorUtility.SetDirty(sidecar);
                    if (created)
                    {
                        AssetDatabase.CreateAsset(sidecar, sidecarPath);
                    }
                    else
                    {
                        AssetDatabase.SaveAssetIfDirty(sidecar);
                    }

                    bool directDraw = HasBrgCompileError(sidecar, out string directReason)
                        || RequiresNativeWindData(brgShader, out directReason);
                    string checkedHash = ComputeDependencyHash(item.Source, brgShader, item.BaseShader);
                    if (directDraw && (!existingBySource.TryGetValue(item.Source, out var previousEntry) ||
                        !previousEntry.DirectDraw || previousEntry.DependencyHash != checkedHash ||
                        previousEntry.DirectDrawReason != directReason))
                    {
                        Debug.LogWarning($"[Omni][Scene BRG] {item.Source.name} ({brgShader.name}) remains on the native Radial renderer path: {directReason}", item.Source);
                    }
                    var replacement = new RadialBrgMaterialManifestEntry();
                    replacement.Initialize(
                        item.Source,
                        directDraw ? null : sidecar,
                        checkedHash,
                        directDraw, directReason);
                    replacements.Add(replacement);
                }
                catch (Exception exception)
                {
                    result.Failure = CreateFailure(
                        RadialSceneBrgPreparationStage.WriteSidecar,
                        item.Source,
                        item.BaseShader,
                        exception.Message);
                    return false;
                }
            }

            result.UpdatedSidecars = replacements.Count;
            stage = RadialSceneBrgPreparationStage.FinalizeManifest;
            if (replaceEntries)
            {
                DeleteStaleGeneratedShaders(requiredGeneratedShaders);
                manifest.ReplaceEntries(replacements);
                EditorUtility.SetDirty(manifest);
                result.Changed = true;
            }
            else if (replacements.Count > 0)
            {
                manifest.ReplaceEntries(
                    MergeIncrementalEntries(
                        manifest.Entries,
                        replacements));
                EditorUtility.SetDirty(manifest);
                result.Changed = true;
            }

            if (result.Changed)
            {
                // ここの SaveAssets/Refresh は projectChanged を後続ティックへ遅延発火します。
                // 自分で自分を再起動しないよう、発行する件数を先に登録しておきます
                // （s_SelfInducedProjectChanges の remarks 参照）。
                s_SelfInducedProjectChanges += 2;
                SaveManifestAndSidecars(manifest, replacements);
                AssetDatabase.Refresh();
                var finalizeSources = new HashSet<Material>();
                foreach (RadialBrgMaterialManifestEntry replacement in replacements)
                {
                    finalizeSources.Add(replacement.SourceMaterial);
                }

                if (!TryRecomputeDependencyHashes(
                        manifest,
                        finalizeSources,
                        out Material finalizeSource,
                        out reason))
                {
                    result.Failure = CreateFailure(
                        RadialSceneBrgPreparationStage.FinalizeManifest,
                        finalizeSource,
                        null,
                        reason);
                    return false;
                }

                EditorUtility.SetDirty(manifest);
                AssetDatabase.SaveAssetIfDirty(manifest);
            }

            result.Manifest = manifest;
            return true;
        }

        /// <summary>
        /// 対象Material集合の順序非依存な署名です。集合が同じなら同じ値になります。
        /// </summary>
        /// <remarks>
        /// 各要素の <c>GetInstanceID</c> を可換に畳み込むため、<see cref="HashSet{T}"/> の
        /// 列挙順に依存しません。Material の<b>内容</b>変更は検出しませんが、その経路は
        /// forceReconcile=true で来るため、ここで見る必要はありません。
        /// </remarks>
        private static ulong ComputeSourceSetSignature(HashSet<Material> sources)
        {
            unchecked
            {
                ulong accumulated = (ulong)sources.Count;
                foreach (Material source in sources)
                {
                    if (source == null)
                    {
                        continue;
                    }

                    // 可換な畳み込み（加算とXOR）で列挙順の影響を消します。
                    ulong id = EntityId.ToULong(source.GetEntityId());
                    accumulated += id;
                    accumulated ^= id * 2654435761UL;
                }

                return accumulated;
            }
        }

        private static HashSet<Material> CollectLoadedSceneMaterials()
        {
            var result = new HashSet<Material>();
            for (int sceneIndex = 0;
                 sceneIndex < SceneManager.sceneCount;
                 sceneIndex++)
            {
                Scene scene = SceneManager.GetSceneAt(sceneIndex);
                if (!scene.IsValid() ||
                    !scene.isLoaded ||
                    EditorSceneManager.IsPreviewScene(scene))
                {
                    continue;
                }

                CollectSceneMaterials(scene, result);
            }

            return result;
        }

        internal static void PrepareStandardBuildSidecars(IReadOnlyList<string> scenes)
        {
            if (scenes == null || scenes.Count == 0 || s_IsGeneratingSidecars)
                throw new BuildFailedException("Standard Scene BRG requires a resolved build scene list and an idle generator.");
            using (RadialMaterialPreparationState.Begin())
            {
                s_IsGeneratingSidecars = true;
                try
                {
                    var materials = new HashSet<Material>();
                    foreach (string path in scenes)
                    {
                        var preview = EditorSceneManager.OpenPreviewScene(path);
                        try { CollectSceneMaterials(preview, materials, allowPreviewScene: true); }
                        finally { EditorSceneManager.ClosePreviewScene(preview); }
                    }
                    // 通常の MeshRenderer 用 Material は差し替えず、BRG の描画用だけを準備する。
                    var result = new SidecarPreparationResult();
                    if (!TryPrepareSidecars(materials, forceRewrite: false, replaceEntries: false,
                            retryFailedRadialBases: true, result: result))
                        throw new BuildFailedException(result.Failure.ToString());
                }
                finally
                {
                    s_IsGeneratingSidecars = false;
                    s_HasReconciledSourceSet = false;
                }
            }
        }

        private static HashSet<Material> CollectRequiredMaterials()
        {
            var result = new HashSet<Material>();
            var loadedPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            for (int sceneIndex = 0; sceneIndex < SceneManager.sceneCount; sceneIndex++)
            {
                Scene scene = SceneManager.GetSceneAt(sceneIndex);
                if (!scene.IsValid() || !scene.isLoaded || EditorSceneManager.IsPreviewScene(scene)) continue;
                loadedPaths.Add(scene.path);
                CollectSceneMaterials(scene, result);
            }

            // 依存Material全体にはSkyboxなど対象外の資産も含まれるため、
            // Build SceneをPreviewとして読み、実在するMeshRenderer参照だけを収集します。
            foreach (EditorBuildSettingsScene buildScene in EditorBuildSettings.scenes)
            {
                if (!buildScene.enabled || string.IsNullOrEmpty(buildScene.path) ||
                    loadedPaths.Contains(buildScene.path)) continue;
                Scene preview = EditorSceneManager.OpenPreviewScene(buildScene.path);
                try
                {
                    CollectSceneMaterials(preview, result, allowPreviewScene: true);
                }
                finally
                {
                    EditorSceneManager.ClosePreviewScene(preview);
                }
            }

            return result;
        }

        private static void CollectSceneMaterials(
            Scene scene,
            HashSet<Material> result,
            bool allowPreviewScene = false)
        {
            if (!scene.IsValid() || !scene.isLoaded ||
                (!allowPreviewScene && EditorSceneManager.IsPreviewScene(scene))) return;
            foreach (GameObject root in scene.GetRootGameObjects())
            {
                foreach (MeshRenderer renderer in root.GetComponentsInChildren<MeshRenderer>(true))
                {
                    if (!IsEligible(renderer, allowPreviewScene, includeDirectDraw: true)) continue;
                    Material[] materials = renderer.sharedMaterials;
                    for (int materialIndex = 0;
                         materials != null && materialIndex < materials.Length;
                         materialIndex++)
                    {
                        Material material = materials[materialIndex];
                        if (material != null &&
                            RadialGlobalRenderSystem.TryGetRuntimeOriginalMaterial(
                                renderer, materialIndex, out Material authoring))
                        {
                            material = authoring;
                        }

                        if (material != null) result.Add(material);
                    }
                }

                CollectRuntimeMaterialDependencies(root, result);
            }
        }

        internal static HashSet<Material> CollectSceneMaterialsForTests(Scene scene)
        {
            var result = new HashSet<Material>();
            CollectSceneMaterials(scene, result);
            return result;
        }

        /// <summary>
        /// Scene収集結果を、永続的なAuthoring Materialだけへ正規化します。
        /// Renderer単位で元Material辞書が残っている場合はそれを優先し、
        /// domain reload直後など辞書が無い場合はManifestの一意なclone契約へフォールバックします。
        /// </summary>
        private static bool TryNormalizeMaterialSources(
            HashSet<Material> collected,
            RadialBrgMaterialManifest manifest,
            out HashSet<Material> normalized,
            out string reason) =>
            TryNormalizeMaterialSources(
                collected, manifest, out normalized, out _, out reason);

        /// <param name="unresolvedMaterial">失敗時、Authoringへ戻せなかったMaterialです。</param>
        private static bool TryNormalizeMaterialSources(
            HashSet<Material> collected,
            RadialBrgMaterialManifest manifest,
            out HashSet<Material> normalized,
            out Material unresolvedMaterial,
            out string reason)
        {
            normalized = new HashSet<Material>();
            unresolvedMaterial = null;
            reason = string.Empty;
            if (collected == null)
            {
                return true;
            }

            foreach (Material material in collected)
            {
                if (!TryResolveAuthoringSource(
                        material, manifest, out Material authoring, out reason))
                {
                    unresolvedMaterial = material;
                    normalized.Clear();
                    return false;
                }

                // 明示登録Rendererの実行時Materialは正本を持たず、backendが直接変換します。
                if (authoring == null)
                {
                    continue;
                }

                string authoringPath = AssetDatabase.GetAssetPath(authoring);
                if (RadialMaterialConverter.IsExternallyOwnedAsset(authoringPath) ||
                    IsUnityBuiltinMaterialPath(authoringPath))
                {
                    continue;
                }

                normalized.Add(authoring);
            }

            return true;
        }

        private static bool IsUnityBuiltinMaterialPath(string assetPath)
        {
            return !string.IsNullOrEmpty(assetPath) &&
                (assetPath.StartsWith("Library/", StringComparison.OrdinalIgnoreCase) ||
                 string.Equals(
                     assetPath,
                     "Resources/unity_builtin_extra",
                     StringComparison.OrdinalIgnoreCase));
        }

        internal static bool TryNormalizeMaterialSourcesForTests(
            HashSet<Material> collected,
            RadialBrgMaterialManifest manifest,
            out HashSet<Material> normalized,
            out string reason) =>
            TryNormalizeMaterialSources(collected, manifest, out normalized, out reason);

        private static bool TryResolveAuthoringSource(
            Material material,
            RadialBrgMaterialManifest manifest,
            out Material authoring,
            out string reason)
        {
            authoring = null;
            reason = string.Empty;
            if (material == null)
            {
                return true;
            }

            string materialPath = AssetDatabase.GetAssetPath(material);
            if (EditorUtility.IsPersistent(material) && !string.IsNullOrEmpty(materialPath))
            {
                if (RadialSourceResolver.IsGeneratedPath(materialPath) &&
                    !RadialMaterialContract.DeclaresRadialTransform(material))
                {
                    reason =
                        "Generated Material cannot be used as a Scene BRG source: " +
                        materialPath + ". Assign a persistent Authoring Material instead.";
                    return false;
                }

                authoring = material;
                return true;
            }

            // 通常はCollectSceneMaterials内のRenderer辞書が先にcloneを戻します。
            // ここはprovider依存やdomain reload直後の最後の復元手段です。
            if (manifest != null &&
                manifest.TryResolveAuthoringMaterial(material, out authoring) &&
                EditorUtility.IsPersistent(authoring) &&
                !string.IsNullOrEmpty(AssetDatabase.GetAssetPath(authoring)))
            {
                return true;
            }

            // WashiLightControllerのように、明示登録RendererへPlay中に割り当てた照明ごとの複製は
            // 正本へ戻さず、backendがRadialBrgRuntimeMaterialCacheで検証済みsidecar shaderへ
            // 変換します。ここでも同じ規則で判定し、正本はProvider依存として別に収集済みです。
            if (manifest != null &&
                IsRegisteredRendererMaterial(material) &&
                RadialBrgRuntimeMaterialCache.TryResolveShader(material, manifest, out _))
            {
                authoring = null;
                return true;
            }

            reason =
                $"Scene Material is not a persistent asset: {material.name}. " +
                "A unique Authoring Material mapping is required for Scene BRG.";
            return false;
        }

        /// <summary>明示登録されたRendererのどれかが、このMaterialを現在使っているかを返します。</summary>
        private static bool IsRegisteredRendererMaterial(Material material)
        {
            s_RegisteredRendererScratch.Clear();
            RadialBatchRendererRegistry.AppendRegisteredRenderers(s_RegisteredRendererScratch);
            foreach (MeshRenderer renderer in s_RegisteredRendererScratch)
            {
                if (renderer == null)
                {
                    continue;
                }

                s_RegisteredMaterialScratch.Clear();
                renderer.GetSharedMaterials(s_RegisteredMaterialScratch);
                if (s_RegisteredMaterialScratch.Contains(material))
                {
                    s_RegisteredRendererScratch.Clear();
                    s_RegisteredMaterialScratch.Clear();
                    return true;
                }
            }

            s_RegisteredRendererScratch.Clear();
            s_RegisteredMaterialScratch.Clear();
            return false;
        }

        private static readonly List<MeshRenderer> s_RegisteredRendererScratch = new();
        private static readonly List<Material> s_RegisteredMaterialScratch = new();

        internal static bool TryNormalizeMaterialForTests(
            Material material,
            RadialBrgMaterialManifest manifest,
            out Material authoring,
            out string reason) =>
            TryResolveAuthoringSource(material, manifest, out authoring, out reason);

        /// <summary>
        /// WashiLightController等がPlay時にRendererへ割り当てるMaterialも、
        /// Scene内MonoBehaviourのserialized参照から事前にManifestへ含めます。
        /// </summary>
        private static void CollectRuntimeMaterialDependencies(
            GameObject root,
            HashSet<Material> result)
        {
            var dependencies = new List<Material>();
            foreach (MonoBehaviour behaviour in
                     root.GetComponentsInChildren<MonoBehaviour>(true))
            {
                if (behaviour == null ||
                    EditorUtility.IsPersistent(behaviour) ||
                    HasDontSaveInHierarchy(behaviour.transform))
                {
                    continue;
                }

                if (behaviour is not IRadialBatchMaterialDependencyProvider provider)
                    continue;
                dependencies.Clear();
                provider.CollectBatchMaterialDependencies(dependencies);
                foreach (Material material in dependencies)
                    if (material != null) result.Add(material);
            }
        }

        /// <summary>
        /// sidecar Material のメインオブジェクト名を返します。ファイル名の語幹と必ず一致させます。
        /// </summary>
        /// <remarks>
        /// sidecar のファイル名は元 Material の GUID から <c>{guid}_BRG.mat</c> で決まります。
        /// ここで元 Material の名前を入れると、NativeFormatImporter が
        /// <c>Main Object Name '...' does not match filename '..._BRG'</c> を
        /// <b>インポートのたびに全 sidecar 分</b>出力します（実測で1セッション1106件）。
        /// 人間が読む名前は Manifest エントリの SourceMaterial 側にあるので、
        /// ここをファイル名へ揃えても情報は失われません。
        /// </remarks>
        private static string GetSidecarAssetName(string sourceGuid)
        {
            return sourceGuid + "_BRG";
        }

        private static bool IsEntryCurrent(
            RadialBrgMaterialManifestEntry entry,
            Material source,
            Shader expectedBrgShader,
            string currentDependencyHash)
        {
            if (entry != null && entry.DirectDraw)
            {
                return entry.SourceMaterial == source && expectedBrgShader != null &&
                       !string.IsNullOrEmpty(currentDependencyHash) &&
                       string.Equals(entry.DependencyHash, currentDependencyHash, StringComparison.Ordinal);
            }
            return entry != null &&
                   entry.SourceMaterial == source &&
                   entry.SidecarMaterial != null &&
                   expectedBrgShader != null &&
                   entry.SidecarMaterial.shader == expectedBrgShader &&
                   entry.SidecarMaterial.enableInstancing &&
                   entry.SidecarMaterial.IsKeywordEnabled(DotsInstancingKeyword) &&
                   entry.SidecarMaterial.rawRenderQueue == source.rawRenderQueue &&
                   string.Equals(
                       entry.DependencyHash,
                       currentDependencyHash,
                       StringComparison.Ordinal) &&
                   HasMatchingSidecarAssetName(entry.SidecarMaterial);
        }

        // 元の標準Shaderを保持する素材だけを通常描画に残します。壊れた生成物は検査対象です。
        private static bool CanKeepStandardMaterialOnRenderer(Material source) =>
            source != null && source.shader != null && source.shader.isSupported &&
            !RadialMaterialContract.DeclaresRadialTransform(source) &&
            !RadialSourceResolver.IsGeneratedPath(AssetDatabase.GetAssetPath(source));

        private static bool IsStandardMaterialDirectDraw(RadialBrgMaterialManifestEntry entry) =>
            entry != null && entry.DirectDraw &&
            entry.DirectDrawReason == RadialBrgMaterialManifestEntry.StandardRenderingDirectDrawReason;

        private static string DescribeStaleEntry(
            Material source,
            RadialBrgMaterialManifestEntry entry,
            Shader expectedBrgShader,
            string currentDependencyHash)
        {
            Material sidecar=entry?.SidecarMaterial;
            string storedHash=entry!=null&&!string.IsNullOrEmpty(entry.DependencyHash)
                ?entry.DependencyHash
                :"<missing>";
            string sidecarShader=sidecar!=null&&sidecar.shader!=null
                ?AssetDatabase.GetAssetPath(sidecar.shader)
                :"<missing>";
            string expectedShader=expectedBrgShader!=null
                ?AssetDatabase.GetAssetPath(expectedBrgShader)
                :"<missing>";
            return $"BRG sidecar is stale: {AssetDatabase.GetAssetPath(source)}; "+
                $"storedHash={storedHash}; "+
                $"currentHash={currentDependencyHash}; "+
                $"sidecarShader={sidecarShader}; expectedShader={expectedShader}; "+
                $"instancing={sidecar!=null&&sidecar.enableInstancing}; "+
                $"dotsKeyword={sidecar!=null&&sidecar.IsKeywordEnabled(DotsInstancingKeyword)}; "+
                $"renderQueue={(sidecar!=null?sidecar.rawRenderQueue.ToString(System.Globalization.CultureInfo.InvariantCulture):"<missing>")}/{(source!=null?source.rawRenderQueue.ToString(System.Globalization.CultureInfo.InvariantCulture):"<missing>")}; "+
                $"assetNameMatches={sidecar!=null&&HasMatchingSidecarAssetName(sidecar)}";
        }

        /// <summary>
        /// sidecar のメインオブジェクト名がファイル名の語幹と一致しているかを判定します。
        /// </summary>
        /// <remarks>
        /// 依存Hashは元Material・元Shader・生成Shaderからしか計算しないため、名前の不一致だけでは
        /// 陳腐化を検出できません。ここを見ないと、旧命名（<c>"... (BRG Sidecar)"</c>）で生成済みの
        /// 資産が永久に作り直されず、NativeFormatImporter の
        /// <c>Main Object Name ... does not match filename ...</c> が出続けます。
        /// この判定を入れることで、旧命名の資産は次の突合で1度だけ作り直され、以後は安定します。
        /// </remarks>
        private static bool HasMatchingSidecarAssetName(Material sidecar)
        {
            string path = AssetDatabase.GetAssetPath(sidecar);
            if (string.IsNullOrEmpty(path))
            {
                // ディスク上に無いMaterialにはファイル名が存在しないので、この判定は適用外です。
                // ここで false を返すと、非永続Materialを常に陳腐化扱いしてしまいます。
                return true;
            }

            return string.Equals(
                sidecar.name,
                Path.GetFileNameWithoutExtension(path),
                StringComparison.Ordinal);
        }

        internal static bool IsEntryCurrentForTests(
            RadialBrgMaterialManifestEntry entry,
            Material source,
            Shader expectedBrgShader,
            string currentDependencyHash) =>
            IsEntryCurrent(entry, source, expectedBrgShader, currentDependencyHash);

        private static List<RadialBrgMaterialManifestEntry>
            MergeIncrementalEntries(
                IReadOnlyList<RadialBrgMaterialManifestEntry> existing,
                IReadOnlyList<RadialBrgMaterialManifestEntry> replacements)
        {
            var mergedBySource =
                new Dictionary<Material, RadialBrgMaterialManifestEntry>();
            if (existing != null)
            {
                foreach (RadialBrgMaterialManifestEntry entry in existing)
                {
                    if (entry?.SourceMaterial != null)
                    {
                        mergedBySource[entry.SourceMaterial] = entry;
                    }
                }
            }

            if (replacements != null)
            {
                foreach (RadialBrgMaterialManifestEntry entry in replacements)
                {
                    if (entry?.SourceMaterial != null)
                    {
                        mergedBySource[entry.SourceMaterial] = entry;
                    }
                }
            }

            var result =
                new List<RadialBrgMaterialManifestEntry>(mergedBySource.Values);
            result.Sort((left, right) =>
            {
                string leftPath =
                    AssetDatabase.GetAssetPath(left.SourceMaterial);
                string rightPath =
                    AssetDatabase.GetAssetPath(right.SourceMaterial);
                int pathComparison = string.Compare(
                    leftPath,
                    rightPath,
                    StringComparison.OrdinalIgnoreCase);
                if (pathComparison != 0)
                {
                    return pathComparison;
                }

                int nameComparison = string.Compare(
                    left.SourceMaterial.name,
                    right.SourceMaterial.name,
                    StringComparison.Ordinal);
                return nameComparison;
            });
            return result;
        }

        internal static List<RadialBrgMaterialManifestEntry>
            MergeIncrementalEntriesForTests(
                IReadOnlyList<RadialBrgMaterialManifestEntry> existing,
                IReadOnlyList<RadialBrgMaterialManifestEntry> replacements) =>
            MergeIncrementalEntries(existing, replacements);

        internal static bool TryResolveBrgShaderForTests(
            Material material,
            out Shader brgShader,
            out string reason) =>
            TryResolveBrgShader(material, out brgShader, out reason);
        /// <summary>
        /// BRG sidecarより先に、全元MaterialのRadial基礎Shader（BRG Shaderの変換元）を検証・確保します。
        /// 検証passではAssetを書き換えず、全件が有効な場合だけ生成passへ進みます。
        /// </summary>
        /// <remarks>
        /// Radial Materialの写しは作りません（<see cref="RadialMaterialPreparationService.TryEnsureRadialShader"/>）。
        /// sidecarは元Materialの値を写し、ShaderだけをRadial ShaderのBRG版にするので、写しは使わないためです。
        /// 標準の描画方式でもScene BRGは物体を描く（2026-10-01のユーザー判断）ので、Radial Shaderは標準でも要ります。
        /// </remarks>
        /// <param name="retryFailedGeneration">
        /// falseなら、このドメインで生成に失敗したと記録した元Shaderは生成器を呼ばずに同じ理由で失敗します
        /// （<see cref="s_FailedRadialBaseGenerations"/>）。trueなら記録を消して試み直します。
        /// </param>
        private static bool TryEnsureRadialMaterialBases(
            IEnumerable<Material> sources,
            bool retryFailedGeneration,
            out bool changed,
            out Material failedSource,
            out string reason)
        {
            changed = false;
            failedSource = null;
            reason = string.Empty;
            var ordered = new List<Material>();
            if (sources != null)
            {
                foreach (Material source in sources)
                {
                    if (source != null)
                    {
                        ordered.Add(source);
                    }
                }
            }

            ordered.Sort((left, right) => string.Compare(
                AssetDatabase.GetAssetPath(left),
                AssetDatabase.GetAssetPath(right),
                StringComparison.OrdinalIgnoreCase));

            foreach (Material source in ordered)
            {
                string sourcePath = AssetDatabase.GetAssetPath(source);
                string shaderPath = source.shader != null
                    ? AssetDatabase.GetAssetPath(source.shader)
                    : string.Empty;
                if (!EditorUtility.IsPersistent(source) ||
                    string.IsNullOrEmpty(sourcePath) ||
                    source.shader == null ||
                    !source.shader.isSupported ||
                    string.IsNullOrEmpty(shaderPath))
                {
                    failedSource = source;
                    reason =
                        $"BRG Radial source validation failed: {sourcePath}.";
                    return false;
                }

                if (RadialSourceResolver.IsGeneratedPath(sourcePath) &&
                    !RadialMaterialContract.DeclaresRadialTransform(source))
                {
                    failedSource = source;
                    reason =
                        "Generated Material does not expose the Omni Radial contract: " +
                        sourcePath;
                    return false;
                }
            }

            foreach (Material source in ordered)
            {
                // 記録の無いShader（ふつうの場合）は、依存Hashを読みません。
                string shaderIdentity = GetShaderIdentity(source.shader);
                if (s_FailedRadialBaseGenerations.TryGetValue(
                        shaderIdentity, out (string Input, string Reason) recorded))
                {
                    if (!retryFailedGeneration &&
                        string.Equals(
                            recorded.Input,
                            GetRadialBaseGenerationInput(source.shader),
                            StringComparison.Ordinal))
                    {
                        failedSource = source;
                        reason = DescribeRadialBaseFailure(source, recorded.Reason);
                        return false;
                    }

                    s_FailedRadialBaseGenerations.Remove(shaderIdentity);
                }

                if (!RadialMaterialPreparationService.TryEnsureRadialShader(
                        source,
                        out _,
                        out bool sourceChanged,
                        out bool generationFailed,
                        out string sourceReason))
                {
                    if (generationFailed)
                    {
                        s_FailedRadialBaseGenerations[shaderIdentity] =
                            (GetRadialBaseGenerationInput(source.shader), sourceReason);
                    }

                    failedSource = source;
                    reason = DescribeRadialBaseFailure(source, sourceReason);
                    return false;
                }

                changed |= sourceChanged;
            }

            return true;
        }

        private static string DescribeRadialBaseFailure(Material source, string sourceReason)
        {
            return $"Radial base preparation failed for " +
                   $"{AssetDatabase.GetAssetPath(source)}: {sourceReason}";
        }

        /// <summary>
        /// 記録の鍵にする元Shaderの識別です。Built-inのShaderは同じパス（Resources/unity_builtin_extra）を
        /// 共有するので名前も含めます。
        /// </summary>
        private static string GetShaderIdentity(Shader shader)
        {
            return shader == null
                ? string.Empty
                : AssetDatabase.GetAssetPath(shader) + "|" + shader.name;
        }

        /// <summary>
        /// Radial Shaderの生成の入力（元Shaderの依存Hashと、登録された代わりのShader）です。
        /// 元Shaderの内容・取り込み設定が変わるか、代わりのShaderの登録が変われば別の値になります。
        /// </summary>
        private static string GetRadialBaseGenerationInput(Shader shader)
        {
            if (shader == null)
            {
                return string.Empty;
            }

            string shaderPath = AssetDatabase.GetAssetPath(shader);
            string shaderHash = string.IsNullOrEmpty(shaderPath)
                ? string.Empty
                : AssetDatabase.GetAssetDependencyHash(shaderPath).ToString();
            string substitute;
            if (OmniRadialShaderSubstitutes.TryGetSubstitute(
                    shader, out Shader substituteShader, out string substituteReason) &&
                substituteShader != null)
            {
                string substitutePath = AssetDatabase.GetAssetPath(substituteShader);
                substitute = substitutePath + "@" + (string.IsNullOrEmpty(substitutePath)
                    ? string.Empty
                    : AssetDatabase.GetAssetDependencyHash(substitutePath).ToString());
            }
            else
            {
                substitute = substituteReason ?? string.Empty;
            }

            return shaderHash + "|" + substitute;
        }


        private static bool TryResolveBrgShader(
            Material material,
            out Shader brgShader,
            out string reason)
        {
            brgShader = null;

            reason = string.Empty;
            if (material == null || material.shader == null || !material.shader.isSupported)
            {
                reason = "BRG source Material or supported Shader is missing.";
                return false;
            }

            if (RadialMaterialContract.DeclaresRadialTransform(material))
            {
                brgShader = material.shader;
            }
            else
            {
                string sourcePath = AssetDatabase.GetAssetPath(material);
                if (RadialSourceResolver.IsGeneratedPath(sourcePath))
                {
                    reason =
                        "Generated Material does not expose the Omni Radial contract: " +
                        sourcePath + ". " +
                        DescribeLoadedSceneMaterialUsage(material);
                    return false;
                }

                // 元のShaderからRadial Shaderを解決します。ここでは生成しません（生成は
                // TryEnsureRadialMaterialBasesが先に済ませ、Build・Playの検証は生成済みのものだけを読みます）。
                // Radial Materialの写しは使いません。sidecarは元Materialの値を写し、ShaderだけをこのRadial Shaderの
                // BRG版にするためです（以前は写しを作ってそのShaderを読んでおり、標準へ戻した直後の準備が
                // 全Materialの写しを1件ずつ作っていました）。
                if (!RadialMaterialPreparationService.TryResolveRadialShader(
                        material.shader,
                        false,
                        out Shader radialShader,
                        out _,
                        out string resolveReason) ||
                    radialShader == null)
                {
                    reason =
                        $"Generated Omni Radial Shader is missing for BRG: {sourcePath}" +
                        (string.IsNullOrEmpty(resolveReason) ? string.Empty : ": " + resolveReason);
                    return false;
                }

                if (!radialShader.isSupported ||
                    !RadialMaterialContract.DeclaresRadialTransform(radialShader))
                {
                    reason =
                        "Generated Omni Radial Shader has no supported Radial contract: " +
                        AssetDatabase.GetAssetPath(radialShader) + " (source " + sourcePath + ")";
                    return false;
                }

                brgShader = radialShader;
            }

            if (brgShader == null)
            {
                reason = $"Shader is not Omni Radial/DOTS compatible: {material.shader.name}";
                return false;
            }

            string shaderPath = AssetDatabase.GetAssetPath(brgShader);
            if (string.IsNullOrEmpty(shaderPath) || !File.Exists(shaderPath))
            {
                reason = $"Shader source is unavailable for BRG conversion: {brgShader.name}";
                return false;
            }
            return true;

        }

        private static void CompleteMaterialPreparation()
        {
            IDisposable scope = s_MaterialPreparationScope;
            s_MaterialPreparationScope = null;
            if (scope == null)
            {
                return;
            }

            scope.Dispose();
            RadialGlobalRenderSystem.MarkDirty();
        }

        /// <summary>厳格検証失敗時だけ、Materialを現在保持するScene objectを列挙します。</summary>
        private static string DescribeLoadedSceneMaterialUsage(Material target)
        {
            var owners = new List<string>();
            for (int sceneIndex = 0;

                 sceneIndex < SceneManager.sceneCount && owners.Count < 8;
                 sceneIndex++)
            {
                Scene scene = SceneManager.GetSceneAt(sceneIndex);
                if (!scene.IsValid() || !scene.isLoaded ||
                    EditorSceneManager.IsPreviewScene(scene))
                {
                    continue;
                }

                foreach (GameObject root in scene.GetRootGameObjects())
                {
                    foreach (MeshRenderer renderer in
                             root.GetComponentsInChildren<MeshRenderer>(true))
                    {
                        if (!IsEligible(renderer)) continue;
                        foreach (Material material in renderer.sharedMaterials)
                        {
                            if (material != target) continue;
                            owners.Add(
                                $"renderer={scene.path}:{GetHierarchyPath(renderer.transform)}");
                            break;
                        }
                        if (owners.Count >= 8) break;
                    }
                    if (owners.Count >= 8) break;
                }
            }

            return owners.Count == 0
                ? "loadedSceneOwner=<not-found>"
                : "loadedSceneOwners=[" + string.Join(", ", owners) + "]";
        }

        private static string GetHierarchyPath(Transform transform)
        {
            string path = transform != null ? transform.name : "<null>";
            for (Transform current = transform?.parent;
                 current != null;
                 current = current.parent)
            {
                path = current.name + "/" + path;
            }
            return path;
        }

        /// <summary>元Shader種別に応じてMaterial sidecarが参照すべきShaderを返します。</summary>
        private static Shader GetExpectedBrgShader(Shader source)
        {
            if (source == null)
            {
                return null;
            }

            string sourcePath = AssetDatabase.GetAssetPath(source);
            string sourceGuid = AssetDatabase.AssetPathToGUID(sourcePath);
            if (string.IsNullOrEmpty(sourcePath) || string.IsNullOrEmpty(sourceGuid) ||
                !File.Exists(sourcePath))
            {
                return null;
            }

            string sourceText = File.ReadAllText(sourcePath);
            if (IsShaderGraphSource(sourcePath, sourceText))
            {
                return source;
            }

            return AssetDatabase.LoadAssetAtPath<Shader>(
                $"{ShadersRoot}/{sourceGuid}_BRG.shader");
        }

        private static bool IsShaderGraphSource(string sourcePath, string sourceText)
        {
            return sourcePath.EndsWith(".shadergraph", StringComparison.OrdinalIgnoreCase) ||
                   sourcePath.EndsWith(".shadersubgraph", StringComparison.OrdinalIgnoreCase) ||
                   (sourceText.TrimStart().StartsWith("{", StringComparison.Ordinal) &&
                    sourceText.Contains("m_SGVersion"));
        }

        internal static Shader GetExpectedBrgShaderForTests(Shader source) =>
            GetExpectedBrgShader(source);

        /// <summary>
        /// 元ShaderのBRG Shader（UsePass先を含む）だけを生成します。sidecarとManifestには書きません。
        /// BRG Shaderは追跡しない生成物なので、テストや検証は以前の生成が残っている前提にせず、使う前にこれで作ります。
        /// </summary>
        internal static bool TryEnsureBrgShader(
            Shader source,
            out Shader brgShader,
            out string reason)
        {
            brgShader = null;
            EnsureFolder(OmniGeneratedAssetPaths.GeneratedRoot, "BRG");
            EnsureFolder(GeneratedRoot, "Shaders");
            var plans = new Dictionary<Shader, BrgShaderPlan>();
            var orderedPlans = new List<BrgShaderPlan>();
            if (!TryPlanBrgShaderTree(
                    source, null, plans, orderedPlans, new HashSet<Shader>(),
                    out BrgShaderPlan plan, out reason))
            {
                return false;
            }

            foreach (BrgShaderPlan ordered in orderedPlans)
            {
                bool terrainInputChanged = false;
                if (ordered.UsesTerrainInput)
                {
                    terrainInputChanged =
                        WriteBrgTerrainInput(ordered.TerrainInputPath, ordered.TerrainInputText);
                }
                WriteBrgShader(ordered, terrainInputChanged);
            }

            brgShader = plan.Result;
            return brgShader != null;
        }
        /// <summary>
        /// 元Shaderを変更せず、全HLSL passへDOTS variantを持つBRG Shader本文を作ります。
        /// ここではファイルを書き込みません。変換できない場合は理由を返し、呼出し側は
        /// 生成Shader・sidecar・Manifestのどれにも書き込まずに失敗します。
        /// </summary>
        private static bool TryPlanBrgShader(
            Shader source,
            out BrgShaderPlan plan,
            out string reason)
        {
            plan = null;
            reason = string.Empty;
            string sourcePath = AssetDatabase.GetAssetPath(source);
            string sourceGuid = AssetDatabase.AssetPathToGUID(sourcePath);
            try
            {
                string destinationPath = $"{ShadersRoot}/{sourceGuid}_BRG.shader";
                string sourceText = File.ReadAllText(sourcePath);
                // Shader GraphはJSON資産であり、ShaderLabとして複製できません。
                // UnityのShader Graph importerがBRG/DOTS variantを生成するため、
                // Material sidecarから元Graph Shaderを参照します。
                if (IsShaderGraphSource(sourcePath, sourceText))
                {
                    if (!source.isSupported)
                    {
                        reason =
                            $"Shader Graph is not supported for BRG: {source.name} ({sourcePath})";
                        return false;
                    }

                    plan = new BrgShaderPlan(source, destinationPath, null);
                    return true;
                }

                string shaderName = $"Omni/Generated/BRG/{sourceGuid}";
                string text = RenameShaderDeclaration(sourceText, shaderName);
                // 本体のシェーダーの相対includeは、sidecar（Assets/Radial/BRG/Shaders）の位置では解決できないので、元の位置を基準にした資産パスへ直す。
                text = Omni.Converter.OmniShaderIncludePaths.AbsolutizeRelativeIncludes(
                    text, sourcePath, path => File.Exists(FileUtil.GetPhysicalPath(path)));
                text = StripBrgOnlyRadialMaterialProperties(text);
                text = RewriteBrgRadialPropertyAccess(text);
                text = PrepareBrgShaderPrograms(text, sourcePath);
                string terrainInputPath = null;
                string terrainInputText = null;
                if (RadialBrgTerrainInputRewriter.ContainsSourceInclude(text))
                {
                    if (!TryBuildBrgTerrainInput(
                            RadialBrgTerrainInputRewriter.ExtractDeclaredProperties(text),
                            out terrainInputText,
                            out List<string> movedProperties,
                            out reason))
                    {
                        reason += $" (source={sourcePath})";
                        return false;
                    }

                    if (movedProperties.Count > 0)
                    {
                        terrainInputPath =
                            RadialBrgTerrainInputRewriter.GetGeneratedIncludePath(sourceGuid);
                        text = RadialBrgTerrainInputRewriter.RewriteIncludes(
                            text, terrainInputPath, out _);
                    }
                    else
                    {
                        terrainInputText = null;
                    }
                }

                if (!TryRewriteUsePassTargets(
                        text,
                        ResolveUsePassTarget,
                        out text,
                        out List<string> usePassTargetNames,
                        out reason))
                {
                    reason += $" (source={sourcePath})";
                    return false;
                }

                foreach (string target in new[] { "2.0", "2.5", "3.0", "3.5", "4.0" })
                    text = text.Replace("#pragma target " + target, "#pragma target 4.5");
                text = NormalizeGeneratedLineEndings(text, sourceText);
                plan = new BrgShaderPlan(source, destinationPath, text);
                plan.TerrainInputPath = terrainInputPath;
                plan.TerrainInputText = terrainInputText;
                foreach (string targetName in usePassTargetNames)
                {
                    plan.UsePassTargets.Add(Shader.Find(targetName));
                }

                return true;
            }
            catch (Exception exception)
            {
                reason = exception.Message + $" (source={sourcePath})";
                return false;
            }
        }

        /// <summary>
        /// BRG Shaderと、UsePassで参照する別Radial ShaderのBRG版を、参照先が先に並ぶよう計画します。
        /// </summary>
        private static bool TryPlanBrgShaderTree(
            Shader shader,
            Material firstSource,
            Dictionary<Shader, BrgShaderPlan> plans,
            List<BrgShaderPlan> orderedPlans,
            HashSet<Shader> visiting,
            out BrgShaderPlan plan,
            out string reason)
        {
            reason = string.Empty;
            if (plans.TryGetValue(shader, out plan))
            {
                return true;
            }

            if (!visiting.Add(shader))
            {
                reason = "UsePass references form a cycle at " + AssetDatabase.GetAssetPath(shader);
                return false;
            }

            if (!TryPlanBrgShader(shader, out plan, out reason))
            {
                return false;
            }

            plan.FirstSource = firstSource;
            foreach (Shader target in plan.UsePassTargets)
            {
                if (!TryPlanBrgShaderTree(
                        target,
                        firstSource,
                        plans,
                        orderedPlans,
                        visiting,
                        out BrgShaderPlan dependency,
                        out reason))
                {
                    return false;
                }

                plan.Dependencies.Add(dependency);
            }

            visiting.Remove(shader);
            plans.Add(shader, plan);
            orderedPlans.Add(plan);
            return true;
        }

        /// <summary>
        /// 対象ShaderのPropertiesに合わせたBRG用TerrainLitInput複製を作ります。URP package本文から
        /// 毎回決定的に作るため、URP更新でアンカーが変われば部分変換せず失敗します。
        /// </summary>
        private static bool TryBuildBrgTerrainInput(
            ISet<string> declaredProperties,
            out string text,
            out List<string> movedProperties,
            out string reason)
        {
            text = null;
            movedProperties = new List<string>();
            string physicalPath =
                FileUtil.GetPhysicalPath(RadialBrgTerrainInputRewriter.SourceIncludePath);
            if (string.IsNullOrEmpty(physicalPath) || !File.Exists(physicalPath))
            {
                reason = "URP TerrainLitInput.hlsl was not found: " +
                    RadialBrgTerrainInputRewriter.SourceIncludePath;
                return false;
            }

            return RadialBrgTerrainInputRewriter.TryBuild(
                File.ReadAllText(physicalPath),
                declaredProperties,
                out text,
                out movedProperties,
                out reason);
        }

        /// <summary>BRG用TerrainLitInput複製を書き込み、変更した場合trueを返します。</summary>
        private static bool WriteBrgTerrainInput(string path, string text)
        {
            string directory = Path.GetDirectoryName(path).Replace('\\', '/');
            int separator = directory.LastIndexOf('/');
            EnsureFolder(directory.Substring(0, separator), directory.Substring(separator + 1));
            if (File.Exists(path) &&
                string.Equals(File.ReadAllText(path), text, StringComparison.Ordinal))
            {
                return false;
            }

            File.WriteAllText(path, text);
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);
            return true;
        }

        /// <summary>計画済みBRG Shaderを書き込み、Import後の有効なShaderを確定します。</summary>
        private static void WriteBrgShader(BrgShaderPlan plan, bool forceImport)
        {
            if (plan.IsShaderGraph)
            {
                // 旧変換で誤生成したShaderLab資産があれば、Compiler errorを残さないよう除去します。
                if (File.Exists(plan.DestinationPath))
                    AssetDatabase.DeleteAsset(plan.DestinationPath);
                plan.Result = plan.BaseShader;
                return;
            }

            bool changed = !File.Exists(plan.DestinationPath) ||
                !string.Equals(
                    File.ReadAllText(plan.DestinationPath),
                    plan.Text,
                    StringComparison.Ordinal);
            if (changed)
            {
                File.WriteAllText(plan.DestinationPath, plan.Text);
                plan.Written = true;
            }

            // UsePassの参照先や共有includeを書き換えた場合、本文が同じでも古いPassを掴んだまま
            // にしないよう再Importします。
            foreach (BrgShaderPlan dependency in plan.Dependencies)
            {
                forceImport |= dependency.Written;
            }

            if (changed || forceImport)
            {
                AssetDatabase.ImportAsset(
                    plan.DestinationPath, ImportAssetOptions.ForceSynchronousImport);
            }

            Shader result = AssetDatabase.LoadAssetAtPath<Shader>(plan.DestinationPath);
            if (result == null || !result.isSupported)
            {
                string sourcePath = AssetDatabase.GetAssetPath(plan.BaseShader);
                throw new BuildFailedException(
                    $"Generated BRG shader failed to import: {plan.BaseShader.name} " +
                    $"({sourcePath} -> {plan.DestinationPath})");
            }

            plan.Result = result;
        }

        /// <summary>
        /// BRG sidecarではRadial object値をDOTS metadata、camera値をglobal packetから読むため、
        /// 元ShaderのRadial Material propertyを公開しません。ShaderLab propertyとして残すと
        /// 独自CBUFFERとの組合せがSRP Batcher非互換となり、UnityがDraw Commandを拒否します。
        /// HLSL本文のDOTS property宣言は維持します。
        /// </summary>
        private static string StripBrgOnlyRadialMaterialProperties(string shaderText)
        {
            if (string.IsNullOrEmpty(shaderText)) return shaderText;
            int properties = shaderText.IndexOf("Properties", StringComparison.Ordinal);
            int open = properties >= 0 ? shaderText.IndexOf('{', properties) : -1;
            if (open < 0) return shaderText;

            int depth = 0;
            int close = -1;
            for (int index = open; index < shaderText.Length; index++)
            {
                if (shaderText[index] == '{') depth++;
                else if (shaderText[index] == '}' && --depth == 0)
                {
                    close = index;
                    break;
                }
            }
            if (close < 0) return shaderText;

            string block = shaderText.Substring(open + 1, close - open - 1);
            using var reader = new StringReader(block);
            using var writer = new StringWriter();
            string line;
            while ((line = reader.ReadLine()) != null)
            {
                if (line.IndexOf("_RadialGlobal_", StringComparison.Ordinal) < 0)
                    writer.WriteLine(line);
            }
            return shaderText.Substring(0, open + 1) + writer +
                shaderText.Substring(close);
        }

        internal static string StripBrgOnlyRadialMaterialPropertiesForTests(
            string shaderText) =>
            StripBrgOnlyRadialMaterialProperties(shaderText);

        /// <summary>
        /// 元ShaderのMaterial CBUFFER宣言はAuthoring経路に必要なため変更しません。
        /// BRG sidecarだけはLabelVisibleをDOTS metadataから読むので、重複する宣言を除去し、
        /// 直接参照を共通アクセサへ置換します。
        /// </summary>
        private static string RewriteBrgRadialPropertyAccess(string shaderText)
        {
            if (string.IsNullOrEmpty(shaderText)) return shaderText;

            using var reader = new StringReader(shaderText);
            using var writer = new StringWriter();
            string line;
            while ((line = reader.ReadLine()) != null)
            {
                string trimmed = line.Trim();
                if (string.Equals(
                    trimmed,
                    "float _RadialGlobal_LabelVisible;",
                    StringComparison.Ordinal))
                {
                    continue;
                }

                writer.WriteLine(line.Replace(
                    "_RadialGlobal_LabelVisible",
                    "OmniRadialLabelVisibleValue()"));
            }
            return writer.ToString();
        }

        internal static string RewriteBrgRadialPropertyAccessForTests(
            string shaderText) =>
            RewriteBrgRadialPropertyAccess(shaderText);

        private static string NormalizeGeneratedLineEndings(
            string shaderText,
            string sourceText)
        {
            string lineEnding =
                sourceText != null &&
                sourceText.IndexOf("\r\n", StringComparison.Ordinal) >= 0
                    ? "\r\n"
                    : "\n";
            return shaderText
                .Replace("\r\n", "\n")
                .Replace("\r", "\n")
                .Replace("\n", lineEnding);
        }

        internal static string NormalizeGeneratedLineEndingsForTests(
            string shaderText,
            string sourceText) =>
            NormalizeGeneratedLineEndings(shaderText, sourceText);

        private static string RenameShaderDeclaration(
            string shaderText,
            string shaderName)
        {
            if (string.IsNullOrEmpty(shaderText))
                throw new BuildFailedException("Shader declaration is invalid.");

            int lineStart = 0;
            while (lineStart < shaderText.Length)
            {
                int lineEnd = shaderText.IndexOf('\n', lineStart);
                if (lineEnd < 0) lineEnd = shaderText.Length;
                int tokenStart = lineStart;
                while (tokenStart < lineEnd && char.IsWhiteSpace(shaderText[tokenStart]))
                    tokenStart++;

                const string token = "Shader";
                bool isDeclaration =
                    tokenStart + token.Length <= lineEnd &&
                    string.CompareOrdinal(
                        shaderText,
                        tokenStart,
                        token,
                        0,
                        token.Length) == 0;
                if (isDeclaration)
                {
                    int nameStart = shaderText.IndexOf((char)34, tokenStart + token.Length);
                    int nameEnd = nameStart >= 0
                        ? shaderText.IndexOf((char)34, nameStart + 1)
                        : -1;
                    if (nameStart >= 0 && nameStart < lineEnd &&
                        nameEnd > nameStart && nameEnd <= lineEnd)
                    {
                        return shaderText.Substring(0, nameStart + 1) +
                            shaderName +
                            shaderText.Substring(nameEnd);
                    }
                }

                lineStart = lineEnd + 1;
            }

            throw new BuildFailedException("Shader declaration is invalid.");
        }

        internal static string RenameShaderDeclarationForTests(
            string shaderText,
            string shaderName) =>
            RenameShaderDeclaration(shaderText, shaderName);

        /// <summary>
        /// BRG専用sidecarの全programをDOTS instancing経路へ固定します。
        /// Unity 6.5では複製Shaderのoptional DOTS variantがBRG drawで安定して選ばれず、
        /// 非DOTS側がinstance transformを読めないまま描画されるためです。元Rendererはこの
        /// Shaderを使わないのでoptional variantは不要で、単一経路にすることでBuild variantも
        /// 増やしません。
        /// </summary>
        /// <param name="shaderText">元ShaderLab本文。</param>
        /// <param name="sourcePath">
        /// 元Shaderのasset path。相対includeの基準に使います。nullならproject基準
        /// （Assets/、Packages/）のincludeだけを辿ります。
        /// </param>
        /// <param name="readInclude">
        /// include本文の読込み。nullならAssets/とPackages/を実ファイルから読みます（テスト差し替え用）。
        /// </param>
        private static string PrepareBrgShaderPrograms(
            string shaderText,
            string sourcePath = null,
            Func<string, string> readInclude = null)
        {
            if (string.IsNullOrEmpty(shaderText)) return shaderText;
            var includeScope =
                new BrgShaderIncludeScope(shaderText, sourcePath, readInclude);

            var cleaned = new System.Text.StringBuilder(shaderText.Length);
            using (var reader = new StringReader(shaderText))
            {
                string line;
                while ((line = reader.ReadLine()) != null)
                {
                    string trimmed = line.Trim();
                    bool optionalDotsPragma =
                        trimmed.StartsWith("#pragma multi_compile", StringComparison.Ordinal) &&
                        trimmed.IndexOf("DOTS_INSTANCING_ON", StringComparison.Ordinal) >= 0;
                    bool genericInstancingPragma = string.Equals(
                        trimmed,
                        "#pragma multi_compile_instancing",
                        StringComparison.Ordinal);
                    bool dotsPragmaInclude =
                        trimmed.StartsWith("#include_with_pragmas", StringComparison.Ordinal) &&
                        trimmed.IndexOf(
                            "ShaderLibrary/DOTS.hlsl",
                            StringComparison.OrdinalIgnoreCase) >= 0;
                    bool motionVectorPragmaInclude =
                        trimmed.StartsWith("#include_with_pragmas", StringComparison.Ordinal) &&
                        trimmed.IndexOf(
                            "ObjectMotionVectors.hlsl",
                            StringComparison.OrdinalIgnoreCase) >= 0;
                    if (motionVectorPragmaInclude)
                    {
                        // include_with_pragmas内のmulti_compile_instancingはDOTS必須pragmaと
                        // 重複するため通常のincludeにします。その際に失うvertex/fragment等は
                        // Passへ明示します。Unityはentry pragmaの無いPassを黙って捨てます。
                        AppendMotionVectorIncludePragmas(cleaned, line, includeScope);
                        line = line.Replace("#include_with_pragmas", "#include");
                    }
                    if (!optionalDotsPragma && !genericInstancingPragma && !dotsPragmaInclude)
                    {
                        cleaned.AppendLine(line);
                    }
                }
            }

            string prologue =
                "HLSLPROGRAM\n            #define OMNI_BRG_SIDECAR 1\n" +
                "            #pragma target 4.5\n" +
                "            #pragma editor_sync_compilation\n" +
                "            #pragma multi_compile DOTS_INSTANCING_ON";
            string prepared = cleaned.ToString().Replace("HLSLPROGRAM", prologue);
            return EnsureLocalVertexInstanceSetup(prepared, includeScope);
        }

        /// <summary>
        /// MotionVectors includeが持つpragmaを、include行の直前へ書き出します。
        /// prologueと衝突するtarget、multi_compile_instancing、optional DOTS pragmaと
        /// DOTS.hlslのinclude_with_pragmasは除きます。include本文が読めない場合や
        /// entry pragmaが揃わない場合は、Passを失ったsidecarを作らず変換を失敗させます。
        /// </summary>
        private static void AppendMotionVectorIncludePragmas(
            System.Text.StringBuilder output,
            string includeLine,
            BrgShaderIncludeScope includeScope)
        {
            Match include = Regex.Match(
                includeLine, @"#include_with_pragmas\s+""(?<path>[^""]+)""");
            string includePath = include.Groups["path"].Value;
            string includeText = null;
            if (include.Success)
            {
                includeText = includeScope.ReadInclude(includePath);
            }
            if (string.IsNullOrEmpty(includeText))
            {
                throw new BuildFailedException(
                    $"BRG MotionVectors include could not be read: {includeLine.Trim()}");
            }

            string indent = includeLine.Substring(
                0, includeLine.Length - includeLine.TrimStart().Length);
            bool hasVertex = false;
            bool hasFragment = false;
            using (var reader = new StringReader(includeText))
            {
                string line;
                while ((line = reader.ReadLine()) != null)
                {
                    string trimmed = line.Trim();
                    bool pragma = trimmed.StartsWith("#pragma", StringComparison.Ordinal);
                    bool pragmaInclude =
                        trimmed.StartsWith("#include_with_pragmas", StringComparison.Ordinal);
                    if (!pragma && !pragmaInclude)
                    {
                        continue;
                    }

                    bool conflicting =
                        Regex.IsMatch(trimmed, @"^#pragma\s+target\b") ||
                        Regex.IsMatch(trimmed, @"^#pragma\s+multi_compile_instancing\b") ||
                        (pragma && trimmed.IndexOf(
                            "DOTS_INSTANCING_ON", StringComparison.Ordinal) >= 0) ||
                        (pragmaInclude && trimmed.IndexOf(
                            "ShaderLibrary/DOTS.hlsl",
                            StringComparison.OrdinalIgnoreCase) >= 0);
                    if (conflicting)
                    {
                        continue;
                    }

                    hasVertex |= Regex.IsMatch(trimmed, @"^#pragma\s+vertex\s+\w+");
                    hasFragment |= Regex.IsMatch(trimmed, @"^#pragma\s+fragment\s+\w+");
                    output.AppendLine(indent + trimmed);
                }
            }

            if (!hasVertex || !hasFragment)
            {
                throw new BuildFailedException(
                    $"BRG MotionVectors include has no vertex/fragment pragma: {includePath}");
            }
        }

        /// <summary>
        /// ShaderLab本文に実装された頂点entryへ、BRGのvisible instance IDをDOTS
        /// metadata参照へ渡す標準macroを補います。URP package include内のentryは既に同じ
        /// 契約を持つため、本文に関数定義が見つからない場合は変更しません。
        /// </summary>
        private static string EnsureLocalVertexInstanceSetup(
            string shaderText,
            BrgShaderIncludeScope includeScope)
        {
            if (string.IsNullOrEmpty(shaderText)) return shaderText;

            int search = 0;
            while (search < shaderText.Length)
            {
                int begin = shaderText.IndexOf(
                    "HLSLPROGRAM", search, StringComparison.Ordinal);
                if (begin < 0) break;
                int end = shaderText.IndexOf(
                    "ENDHLSL", begin, StringComparison.Ordinal);
                if (end < 0) break;

                int length = end - begin;
                string program = shaderText.Substring(begin, length);
                string prepared = EnsureProgramVertexInstanceSetup(program, includeScope);
                prepared = EnsureProgramFragmentSHSetup(prepared, includeScope);
                shaderText = shaderText.Substring(0, begin) + prepared +
                    shaderText.Substring(end);
                search = begin + prepared.Length + "ENDHLSL".Length;
            }

            return shaderText;
        }

        /// <summary>
        /// 頂点entryの入力structへinstance IDを持たせ、本文先頭でSETUPします。
        /// structがHLSLINCLUDEやinclude先で宣言されている場合、その宣言は複数Shaderで
        /// 共有されるため書き換えません。既にinstance IDを持つ場合だけSETUPを補い、
        /// 持たない場合は変換を失敗させます。
        /// </summary>
        private static string EnsureProgramVertexInstanceSetup(
            string program,
            BrgShaderIncludeScope includeScope)
        {
            MatchCollection entries = Regex.Matches(
                program,
                @"(?m)^\s*#pragma\s+vertex\s+(?<entry>[A-Za-z_]\w*)\s*$");
            var names = new List<string>(entries.Count);
            foreach (Match entry in entries)
            {
                string name = entry.Groups["entry"].Value;
                if (!names.Contains(name)) names.Add(name);
            }

            foreach (string entry in names)
            {
                string escapedEntry = Regex.Escape(entry);
                string signaturePattern =
                    @"(?m)\b[A-Za-z_]\w*\s+" + escapedEntry +
                    @"\s*\(\s*(?:in\s+)?(?<type>[A-Za-z_]\w*)\s+" +
                    @"(?<parameter>[A-Za-z_]\w*)\s*\)\s*\{";
                Match signature = Regex.Match(program, signaturePattern);
                if (!signature.Success) continue;

                string inputType = signature.Groups["type"].Value;
                string parameter = signature.Groups["parameter"].Value;
                string structPattern =
                    @"(?s)\bstruct\s+" + Regex.Escape(inputType) +
                    @"\s*\{(?<body>.*?)\};";
                Match inputStruct = Regex.Match(program, structPattern);
                if (!inputStruct.Success)
                {
                    RequireIncludedInstanceId(
                        includeScope, program, "vertex", entry, inputType);
                }
                else if (inputStruct.Groups["body"].Value.IndexOf(
                        "UNITY_VERTEX_INPUT_INSTANCE_ID",
                        StringComparison.Ordinal) < 0)
                {
                    int insert = inputStruct.Groups["body"].Index +
                        inputStruct.Groups["body"].Length;
                    program = program.Insert(
                        insert,
                        "\n    UNITY_VERTEX_INPUT_INSTANCE_ID\n");
                    signature = Regex.Match(program, signaturePattern);
                }

                int bodyOpen = signature.Index + signature.Length - 1;
                int bodyClose = FindMatchingBrace(program, bodyOpen);
                if (bodyClose < 0)
                {
                    throw new BuildFailedException(
                        $"BRG vertex function body is invalid: {entry}.");
                }

                string setup = $"UNITY_SETUP_INSTANCE_ID({parameter});";
                if (program.IndexOf(
                        setup,
                        bodyOpen,
                        bodyClose - bodyOpen,
                        StringComparison.Ordinal) < 0)
                {
                    program = program.Insert(
                        bodyOpen + 1,
                        "\n    " + setup);
                }
            }

            return program;
        }

        /// <summary>
        /// SAMPLE_GIを呼ぶfragment entryへ、DOTS instancing下でunity_SHAr等が読む
        /// キャッシュ変数(unity_DOTS_Sampled_SHAr等)を実際に埋めるための呼び出しを補います。
        /// UNITY_ACCESS_DOTS_INSTANCED_PROPと違い、unity_SHArはUNITY_SETUP_DOTS_SH_COEFFS
        /// (SetupDOTSSHCoeffs)を明示的に呼ぶまでstatic変数がゼロ初期化のままで、
        /// GPUバッファへ正しい値をuploadしていても環境光ゼロ(=光源の乏しいシーンでは
        /// 完全な黒)として描画されます。UNITY_SETUP_INSTANCE_IDは仕様上vertex/fragment
        /// 両方で個別に呼ぶ必要があるため、Varyings側のinstance ID運搬(TRANSFER)と
        /// fragment側のSETUPを合わせて補います。SAMPLE_GIを使わないShadowCaster/DepthOnly/
        /// Picking等のpassは対象外です。
        /// </summary>
        private static string EnsureProgramFragmentSHSetup(
            string program,
            BrgShaderIncludeScope includeScope)
        {
            if (program.IndexOf("SAMPLE_GI(", StringComparison.Ordinal) < 0)
            {
                return program;
            }

            MatchCollection entries = Regex.Matches(
                program,
                @"(?m)^\s*#pragma\s+fragment\s+(?<entry>[A-Za-z_]\w*)\s*$");
            var names = new List<string>(entries.Count);
            foreach (Match entry in entries)
            {
                string name = entry.Groups["entry"].Value;
                if (!names.Contains(name)) names.Add(name);
            }

            foreach (string entry in names)
            {
                string escapedEntry = Regex.Escape(entry);
                // URP Litの物理depth variantは、戻り値のSV_Target形式だけでなく
                // void Frag(Varyings input, out color : SV_Target, out depth : SV_Depth)
                // 形式も生成する。先頭のVaryings引数を基準に両方を受理する。
                string signaturePattern =
                    @"(?ms)\b[A-Za-z_]\w*\s+" + escapedEntry +
                    @"\s*\(\s*(?:in\s+)?(?<type>[A-Za-z_]\w*)\s+" +
                    @"(?<parameter>[A-Za-z_]\w*)\b[^)]*\)\s*" +
                    @"(?::\s*SV_Target\d*)?\s*\{";
                Match signature = Regex.Match(program, signaturePattern);
                if (!signature.Success) continue;

                string inputType = signature.Groups["type"].Value;
                string parameter = signature.Groups["parameter"].Value;
                string structPattern =
                    @"(?s)\bstruct\s+" + Regex.Escape(inputType) +
                    @"\s*\{(?<body>.*?)\};";
                Match inputStruct = Regex.Match(program, structPattern);
                if (!inputStruct.Success)
                {
                    RequireIncludedInstanceId(
                        includeScope, program, "fragment", entry, inputType);
                }
                else if (inputStruct.Groups["body"].Value.IndexOf(
                        "UNITY_VERTEX_INPUT_INSTANCE_ID",
                        StringComparison.Ordinal) < 0)
                {
                    int insert = inputStruct.Groups["body"].Index +
                        inputStruct.Groups["body"].Length;
                    program = program.Insert(
                        insert,
                        "\n    UNITY_VERTEX_INPUT_INSTANCE_ID\n");
                    signature = Regex.Match(program, signaturePattern);
                }

                program = EnsureVertexTransfersInstanceId(program, inputType);
                signature = Regex.Match(program, signaturePattern);
                if (!signature.Success) continue;

                int bodyOpen = signature.Index + signature.Length - 1;
                int bodyClose = FindMatchingBrace(program, bodyOpen);
                if (bodyClose < 0)
                {
                    throw new BuildFailedException(
                        $"BRG fragment function body is invalid: {entry}.");
                }

                if (program.IndexOf(
                        "UNITY_SETUP_DOTS_SH_COEFFS",
                        bodyOpen,
                        bodyClose - bodyOpen,
                        StringComparison.Ordinal) < 0)
                {
                    string setup =
                        $"UNITY_SETUP_INSTANCE_ID({parameter});\n    " +
                        "UNITY_SETUP_DOTS_SH_COEFFS;";
                    program = program.Insert(bodyOpen + 1, "\n    " + setup);
                }
            }

            return program;
        }

        /// <summary>
        /// 指定したVaryings型を返すvertex entryのreturn文直前へ、instance IDを
        /// 運ぶUNITY_TRANSFER_INSTANCE_IDを補います。既に運んでいる場合は変更しません。
        /// </summary>
        private static string EnsureVertexTransfersInstanceId(
            string program, string varyingsType)
        {
            string escapedType = Regex.Escape(varyingsType);
            string vertexPattern =
                @"(?m)\b" + escapedType + @"\s+[A-Za-z_]\w*\s*\(\s*(?:in\s+)?" +
                @"[A-Za-z_]\w*\s+(?<inputParam>[A-Za-z_]\w*)\s*\)\s*\{";
            Match vertexSignature = Regex.Match(program, vertexPattern);
            if (!vertexSignature.Success) return program;

            int bodyOpen = vertexSignature.Index + vertexSignature.Length - 1;
            int bodyClose = FindMatchingBrace(program, bodyOpen);
            if (bodyClose < 0) return program;

            string body = program.Substring(bodyOpen, bodyClose - bodyOpen + 1);
            if (body.IndexOf("UNITY_TRANSFER_INSTANCE_ID", StringComparison.Ordinal) >= 0)
            {
                return program;
            }

            Match returnMatch = Regex.Match(body, @"return\s+(?<output>[A-Za-z_]\w*)\s*;");
            if (!returnMatch.Success) return program;

            string outputVar = returnMatch.Groups["output"].Value;
            string inputParam = vertexSignature.Groups["inputParam"].Value;
            string transfer =
                "UNITY_TRANSFER_INSTANCE_ID(" + inputParam + ", " + outputVar + ");\n    ";
            int insertIndex = bodyOpen + returnMatch.Index;
            return program.Insert(insertIndex, transfer);
        }

        private static int FindMatchingBrace(string text, int open)
        {
            int depth = 0;
            for (int index = open; index < text.Length; index++)
            {
                if (text[index] == '{') depth++;
                else if (text[index] == '}' && --depth == 0) return index;
            }
            return -1;
        }

        internal static string PrepareBrgShaderProgramsForTests(string shaderText) =>
            PrepareBrgShaderPrograms(shaderText);

        internal static string PrepareBrgShaderProgramsForTests(
            string shaderText,
            string sourcePath,
            Func<string, string> readInclude) =>
            PrepareBrgShaderPrograms(shaderText, sourcePath, readInclude);

        /// <summary>
        /// ロード済みSceneの準備を、Service公開や結果記録なしで実行します。
        /// 失敗時に書込み済みの生成物が残らないことを検証するテスト専用入口です。
        /// </summary>
        internal static bool TryRecomputeDependencyHashesForTests(
            RadialBrgMaterialManifest manifest,
            HashSet<Material> finalizeSources,
            out Material failedSource,
            out string reason) =>
            TryRecomputeDependencyHashes(manifest, finalizeSources, out failedSource, out reason);

        internal static bool TryEnsureLoadedSceneSidecarsForTests(
            bool forceRewrite,
            out RadialSceneBrgPreparationFailure failure,
            bool requireRadial = true)
        {
            bool prepared = TryEnsureLoadedSceneSidecars(
                forceReconcile: true,
                forceRewrite,
                out SidecarPreparationResult result,
                requireRadial);
            failure = result.Failure;
            return prepared;
        }

        private static string ComputeDependencyHash(
            Material source,
            Shader brgShader,
            Shader radialBaseShader)
        {
            string sourceHash = AssetDatabase.GetAssetDependencyHash(
                AssetDatabase.GetAssetPath(source)).ToString();
            string shaderHash = AssetDatabase.GetAssetDependencyHash(
                AssetDatabase.GetAssetPath(brgShader)).ToString();
            string radialBaseHash = AssetDatabase.GetAssetDependencyHash(
                AssetDatabase.GetAssetPath(radialBaseShader)).ToString();
            return Hash128.Compute(
                SidecarGeneratorSchema + ":" + sourceHash + ":" +
                radialBaseHash + ":" + shaderHash).ToString();
        }

        /// <summary>
        /// Shader import完了後のdependency hashをManifestへ確定します。生成直後の未確定Hashを
        /// 保存すると、同じ呼び出し内のRefresh後にstaleと判定されるため二段階で更新します。
        /// 1件でも確定できなければManifestを変更せず、失敗元の元Materialを返します。
        /// </summary>
        /// <param name="finalizeSources">
        /// 今回sidecarを作り直した元Materialです。これ以外のentryはHashも内容も変更しません。
        /// 以前は全entryを再計算していたため、ロードしていないSceneのentryの解決失敗で準備全体が
        /// 止まり、また作り直していない古いsidecarへ最新のHashを付けて陳腐化を隠していました。
        /// </param>
        private static bool TryRecomputeDependencyHashes(
            RadialBrgMaterialManifest manifest,
            HashSet<Material> finalizeSources,
            out Material failedSource,
            out string reason)
        {
            failedSource = null;
            reason = string.Empty;
            if (manifest == null) return true;
            var finalized = new List<RadialBrgMaterialManifestEntry>();
            foreach (RadialBrgMaterialManifestEntry entry in manifest.Entries)
            {
                if (entry?.SourceMaterial == null)
                {
                    continue;
                }

                if (finalizeSources == null || !finalizeSources.Contains(entry.SourceMaterial))
                {
                    finalized.Add(entry);
                    continue;
                }

                if (IsStandardMaterialDirectDraw(entry))
                {
                    finalized.Add(entry);
                    continue;
                }

                if (!entry.DirectDraw && (entry.SidecarMaterial == null || entry.SidecarMaterial.shader == null))
                {
                    failedSource = entry.SourceMaterial;
                    reason =
                        $"BRG sidecar is incomplete: " +
                        $"{AssetDatabase.GetAssetPath(entry.SourceMaterial)}";
                    return false;
                }

                var replacement = new RadialBrgMaterialManifestEntry();
                if (!TryResolveBrgShader(
                        entry.SourceMaterial,
                        out Shader radialBaseShader,
                        out reason))
                {
                    failedSource = entry.SourceMaterial;
                    return false;
                }

                Shader expectedBrgShader = GetExpectedBrgShader(radialBaseShader);
                if (!entry.DirectDraw && (expectedBrgShader == null ||
                    entry.SidecarMaterial.shader != expectedBrgShader ||
                    !entry.SidecarMaterial.enableInstancing ||
                    !entry.SidecarMaterial.IsKeywordEnabled(DotsInstancingKeyword)))
                {
                    failedSource = entry.SourceMaterial;
                    reason =
                        $"BRG sidecar is incomplete: " +
                        $"{AssetDatabase.GetAssetPath(entry.SourceMaterial)}; " +
                        $"expectedShader={(expectedBrgShader != null ? AssetDatabase.GetAssetPath(expectedBrgShader) : "<null>")}; " +
                        $"sidecarShader={(entry.SidecarMaterial.shader != null ? AssetDatabase.GetAssetPath(entry.SidecarMaterial.shader) : "<null>")}; " +
                        $"sameShaderObject={entry.SidecarMaterial.shader == expectedBrgShader}; " +
                        $"instancing={entry.SidecarMaterial.enableInstancing}; " +
                        $"dotsKeyword={entry.SidecarMaterial.IsKeywordEnabled(DotsInstancingKeyword)}";
                    return false;
                }

                replacement.Initialize(
                    entry.SourceMaterial,
                    entry.SidecarMaterial,
                    ComputeDependencyHash(
                        entry.SourceMaterial,
                        expectedBrgShader,
                        radialBaseShader), entry.DirectDraw, entry.DirectDrawReason);
                finalized.Add(replacement);
            }
            manifest.ReplaceEntries(finalized);
            return true;
        }

        private static bool IsEligible(MeshRenderer renderer, bool allowPreviewScene = false, bool includeDirectDraw = false)
        {
            if (!includeDirectDraw && IsDirectDrawRendererForEditor(renderer)) return false;
            if (renderer == null || EditorUtility.IsPersistent(renderer) ||
                (!allowPreviewScene &&
                 EditorSceneManager.IsPreviewScene(renderer.gameObject.scene))) return false;
            // 保存対象外の生成 Renderer は素材判定とその除外診断の対象にしません。
            if (HasDontSaveInHierarchy(renderer.transform)) return false;
            bool explicitlyRegistered =
                RadialBatchRendererRegistry.TryGetValues(renderer, out _);
            if (!explicitlyRegistered &&
                (!RadialSceneBatchRendererExclusion.HasAutomaticDrawMaterial(renderer) ||
                 RadialSceneBatchRendererExclusion.IsExcluded(renderer)))
            {
                return false;
            }

            return true;
        }

        private static bool HasDontSaveInHierarchy(Transform transform)
        {
            for (Transform current = transform; current != null; current = current.parent)
            {
                HideFlags flags = current.hideFlags | current.gameObject.hideFlags;
                if ((flags & (HideFlags.DontSaveInEditor | HideFlags.HideAndDontSave)) != 0)
                    return true;
            }
            return false;
        }

        private static void EnsureFolder(string parent, string child)
        {
            string normalizedParent = parent.Replace('\\', '/').TrimEnd('/');
            string path = normalizedParent + "/" + child;
            if (AssetDatabase.IsValidFolder(path)) return;

            if (!AssetDatabase.IsValidFolder(normalizedParent))
            {
                int separator = normalizedParent.LastIndexOf('/');
                if (separator <= 0)
                {
                    throw new DirectoryNotFoundException(
                        "Unable to create asset folder below missing parent: " +
                        normalizedParent);
                }

                EnsureFolder(
                    normalizedParent.Substring(0, separator),
                    normalizedParent.Substring(separator + 1));
            }

            string guid = AssetDatabase.CreateFolder(normalizedParent, child);
            if (string.IsNullOrEmpty(guid) && !AssetDatabase.IsValidFolder(path))
            {
                throw new IOException("Failed to create asset folder: " + path);
            }
        }

        private static void SaveManifestAndSidecars(
            RadialBrgMaterialManifest manifest,
            IEnumerable<RadialBrgMaterialManifestEntry> entries)
        {
            if (entries != null)
            {
                foreach (RadialBrgMaterialManifestEntry entry in entries)
                {
                    if (entry?.SidecarMaterial != null)
                    {
                        AssetDatabase.SaveAssetIfDirty(entry.SidecarMaterial);
                    }
                }
            }

            if (manifest != null)
            {
                AssetDatabase.SaveAssetIfDirty(manifest);
            }
        }
    }

    /// <summary>
    /// Scene BRGを含むPlayer Buildを、開始前にRender Objectsの互換とsidecar manifestの順で検査します。
    /// 標準 Player では明示的に Scene BRG を選んだ Windows x64 ビルドだけを処理します。
    /// </summary>
    /// <remarks>
    /// Unityは1つのIPreprocessBuildWithReportが失敗しても残りを呼ぶため、2つの検査を別の型に分けると、
    /// Render Objectsで止めたビルドでもmanifestの準備（sidecarの全件生成）が走り、同じ拒否文も2回出ます。
    /// 1つの型の中で順に検査し、Render Objectsで止めたときはmanifestの準備をしません。
    /// </remarks>
    internal sealed class RadialSceneBrgBuildValidator : IPreprocessBuildWithReport
    {
        internal static List<StandardBrgOverridePlan> GetStandardPlans() =>
            OmniBrgShaderStrippingBuildCallback.Active.StandardPlans ??
            throw new BuildFailedException("No verified standard Scene BRG plans for this build.");

        public int callbackOrder => -1000;
        public void OnPreprocessBuild(BuildReport report)
        {
            if (Omni.Editor.State.OmniEditorSettings.SkipSceneBrgBuild(report))
                return;
            BuildTarget target = report != null
                ? report.summary.platform
                : EditorUserBuildSettings.activeBuildTarget;
            if (OmniBuildRadialScope.IsStandardPlayerBuild(report))
            {
                if (!OmniRenderObjectsBrgCompatibilityValidator.TryPrepareStandardPlayer(
                        target, out var plans, out string standardReason))
                    throw new BuildFailedException(standardReason);
                RadialSceneBrgEditorIntegration.PrepareStandardBuildSidecars(OmniBuildRadialScope.ForBuild(report).Scenes);
                OmniBrgShaderStrippingBuildCallback.Active.StandardPlans = plans;
                return;
            }
            if (!OmniRenderObjectsBrgCompatibilityValidator.TryValidateForPlayerBuild(
                    target,
                    out string compatibilityReason))
                throw new BuildFailedException(compatibilityReason);
            if (!RadialSceneBrgEditorIntegration.TryValidateBuildManifestAvailability(
                    OmniBuildRadialScope.IsPlayerBuild(report) ? OmniBuildRadialScope.ForBuild(report).Scenes : null,
                    out string reason))
                throw new BuildFailedException(reason);
        }
    }
}
