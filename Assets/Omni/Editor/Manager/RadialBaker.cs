using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Omni;
using Omni.Bake;
using Omni.Core;
using Omni.Localization;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Omni.Editor.Manager
{
    /// <summary>
    /// <see cref="RadialBaker.IsBakeStale"/>が返す陳腐化理由の分類です。
    /// 表示文言（多言語対応）とは切り離し、呼び出し側が文字列内容に依存せず分岐できるようにします。
    /// </summary>
    public enum RadialBakeStaleReason
    {
        /// <summary>陳腐化していません。</summary>
        None,

        /// <summary>ベイクデータが存在しません。</summary>
        MissingBakeData,

        /// <summary>現在の RadialCamera 設定とベイク時の設定が一致しません。</summary>
        SettingsMismatch,

        /// <summary>ベイク後にシーンの内容が変更されています。</summary>
        ContentChanged,

        /// <summary>RadialBakeBinding とベイクデータの件数が一致しません。</summary>
        BindingCountMismatch,

        /// <summary>RadialBakeBinding に Renderer 参照の欠落があります。</summary>
        MissingRendererReference,

        /// <summary>schema v2または決定的BVHの整合性が失われています。</summary>
        SchemaMismatch,
    }

    /// <summary>
    /// Radial ワープのカメラ非依存な静的データ（<see cref="RadialBakeData"/>）を生成する
    /// Editor ツールです。運用感は Unity の Lightmap ベイクに準じます
    /// （明示実行 → ディスクへアセット保存 → シーン/ワープ設定の変更で再ベイクが要る）。
    /// <para>
    /// ここでベイクするのはカメラ非依存の静的な材料だけです。ワープ後の座標そのものは
    /// 保存しません（カメラは毎フレーム動くため、保存してもカメラが動いた瞬間に無効になります）。
    /// </para>
    /// </summary>
    public static class RadialBaker
    {
        private const string GardenScenePath =
            "Assets/Scenes/Garden/GardenScene.unity";

        /// <summary>遠景分類の閾値係数k。MinDistance &gt; k * characteristicScale を FarField とみなします。</summary>
        public const float DefaultFarFieldFactor = 10f;

        /// <summary>遠景キャッシュの許容角度誤差ε（ラジアン）。既定値は60°FOV/1080p相当の画素サイズ目安です。</summary>
        public const float DefaultAngularTolerance = 1.0e-3f;

        /// <summary>遠景グループ化の空間的近接半径（Logicalワールド単位）。</summary>
        private static readonly LogicalScalar DefaultFarFieldGroupingRadius =
            LogicalScalarField.FromString("100");

        /// <summary>遠景キャッシュの無効化距離に課すLogical下限です。</summary>
        private static readonly LogicalScalar MinimumInvalidationDistance =
            LogicalScalarField.FromString("0.01");

        // LogicalTransformを正本とするSceneのうち、汎用スキーマ再ベイク対象です。
        // GardenはScene/Binding/Registryを変更しない専用asset-only経路だけから処理します。
        private static readonly string[] LogicalMigrationScenePaths =
        {
            "Assets/Scenes/CameraCombinationVerification/CameraCombinationVerification.unity",
            "Assets/Scenes/Galaxy/Galaxy.unity",
            "Assets/Scenes/Galaxy/ScaleProbe.unity",
            "Assets/Scenes/LogicalOriginalTransform/LogicalOriginalTransform.unity",
            "Assets/Scenes/LogicalRadialTransform/LogicalRadialTransform.unity",
            "Assets/Scenes/LogicalTransform/LogicalTransform.unity",
            "Assets/Scenes/Scale/Scale.unity",
        };

        public static void BakeActiveSceneMenuItem()
        {
            Scene scene = SceneManager.GetActiveScene();
            RadialBakeData data = BakeScene(scene);
            if (data != null)
            {
                Debug.Log(OmniL10n.Tr(
                    "[RadialBaker] Bake complete: {0} → {1}", scene.name, AssetDatabase.GetAssetPath(data)));
            }
        }

        public static void BakeAllLoadedScenesMenuItem()
        {
            int count = BakeAllLoadedScenes();
            Debug.Log(OmniL10n.Tr("[RadialBaker] Baked {0} scene(s).", count));
        }

        public static void RebakeLogicalRadialDataMenuItem()
        {
            Debug.Log(RebakeLogicalRadialData());
        }

        /// <summary>
        /// Logical移行対象7 Sceneを明示的に走査し、既存Bindingがそのまま使えるSceneだけを
        /// 再ベイクします。BindingがないSceneに新規コンポーネントを追加したり、Sceneを保存したりは
        /// しません。Bindingを安全に復元できない旧Bake assetはschemaを推測して移行せず、
        /// fail-openのまま明示的な完全再ベイクを要求します。
        /// </summary>
        /// <remarks>
        /// 特にCameraCombinationVerificationは利用者のdirty差分を保護するため、Bindingを自動追加しません。
        /// Binding追加とScene保存は明示承認を要する別作業です。
        /// </remarks>
        public static string RebakeLogicalRadialData()
        {
            if (Application.isPlaying)
            {
                return "[RadialBaker] rebake-logical-radial skipped: Play Mode is active.";
            }

            var rebaked = new List<string>();
            var schemaMigrated = new List<string>();
            var skipped = new List<string>();
            foreach (string scenePath in LogicalMigrationScenePaths)
            {
                bool openedByCommand = !TryGetLoadedScene(scenePath, out Scene scene);
                if (openedByCommand)
                {
                    if (AssetDatabase.LoadAssetAtPath<SceneAsset>(scenePath) == null)
                    {
                        skipped.Add($"{scenePath} (scene missing)");
                        continue;
                    }

                    scene = EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Additive);
                }

                try
                {
                    if (TryGetCompatibleExistingBinding(scene, out string compatibilityReason))
                    {
                        RadialBakeData data = BakeScene(scene);
                        if (data != null)
                        {
                            rebaked.Add(scene.name);
                        }
                        else
                        {
                            skipped.Add($"{scene.name} (bake returned no data)");
                        }
                    }
                    else if (TryMigrateExistingBakeAssetSchemaOnly(scene, out string migrationReason))
                    {
                        schemaMigrated.Add($"{scene.name} ({migrationReason})");
                    }
                    else
                    {
                        skipped.Add($"{scene.name} ({compatibilityReason})");
                    }
                }
                finally
                {
                    if (openedByCommand)
                    {
                        // この経路ではEnsureBindingが既存一致ならSceneをdirty化しない。
                        // 万一dirtyになっていても保存せず閉じるため、Scene本体の変更は残さない。
                        EditorSceneManager.CloseScene(scene, true);
                    }
                }
            }

            return "[RadialBaker] rebake-logical-radial: rebaked=" +
                string.Join(", ", rebaked) + "; schema-only=" +
                string.Join(", ", schemaMigrated) + "; skipped=" +
                string.Join(", ", skipped) + ".";
        }

        /// <summary>
        /// Gardenの既存Bake assetだけをschema v2で再生成します。既存BindingとRegistryが
        /// 同じassetを指す場合に限り実行し、Scene・Binding・Registryは保存しません。
        /// </summary>
        public static string RebakeGardenLogicalRadialData()
        {
            if (Application.isPlaying)
            {
                return "[RadialBaker] rebake-garden-radial skipped: Play Mode is active.";
            }

            bool openedByCommand = !TryGetLoadedScene(GardenScenePath, out Scene scene);
            if (!openedByCommand && scene.isDirty)
            {
                return "[RadialBaker] rebake-garden-radial skipped: " +
                    "the loaded Garden Scene has unsaved changes.";
            }

            if (openedByCommand)
            {
                if (AssetDatabase.LoadAssetAtPath<SceneAsset>(GardenScenePath) == null)
                {
                    return "[RadialBaker] rebake-garden-radial skipped: Garden scene is missing.";
                }

                scene = EditorSceneManager.OpenScene(GardenScenePath, OpenSceneMode.Additive);
            }

            try
            {
                RadialBakeData existingData =
                    AssetDatabase.LoadAssetAtPath<RadialBakeData>(GetBakeAssetPath(scene));
                if (existingData == null)
                {
                    return "[RadialBaker] rebake-garden-radial skipped: Bake asset missing.";
                }

                RadialBakeBinding binding = FindExistingBinding(scene);
                if (binding == null)
                {
                    return "[RadialBaker] rebake-garden-radial skipped: " +
                        "RadialBakeBinding missing.";
                }

                string sceneGuid = AssetDatabase.AssetPathToGUID(scene.path);
                RadialBakeRegistry registry = RadialBakeRegistry.Instance;
                if (registry == null ||
                    !registry.TryGetData(sceneGuid, out RadialBakeData registeredData) ||
                    registeredData != existingData)
                {
                    return "[RadialBaker] rebake-garden-radial skipped: " +
                        "existing Registry mapping does not match the Garden Bake asset.";
                }

                List<Renderer> currentRenderers = CollectSceneTargetsReadOnly(scene);
                if (!TryValidateGardenRendererSet(
                        scene,
                        binding,
                        existingData,
                        currentRenderers,
                        out string compatibilityReason))
                {
                    return "[RadialBaker] rebake-garden-radial skipped: " +
                        compatibilityReason + ".";
                }

                bool rebaked = TryBakeExistingGardenAssetOnly(
                    scene,
                    binding,
                    existingData,
                    out string bakeReason);
                return rebaked
                    ? "[RadialBaker] rebake-garden-radial: rebaked GardenScene without saving Scene, Binding, or Registry."
                    : "[RadialBaker] rebake-garden-radial skipped: " + bakeReason + ".";
            }
            finally
            {
                if (openedByCommand)
                {
                    EditorSceneManager.CloseScene(scene, true);
                }
            }
        }

        /// <summary>
        /// Gardenの既存Bindingと現在Rendererを、配列順に依存しない双方向集合として検証します。
        /// null、重複、別Scene、追加、欠落、Data/件数不一致はすべてfail-closedです。
        /// </summary>
        internal static bool TryValidateGardenRendererSet(
            Scene scene,
            RadialBakeBinding binding,
            RadialBakeData data,
            IReadOnlyList<Renderer> currentRenderers,
            out string reason)
        {
            reason = string.Empty;
            if (!scene.IsValid() || !scene.isLoaded)
            {
                reason = "Garden Scene is invalid or not loaded";
                return false;
            }

            if (binding == null || data == null || binding.Data != data)
            {
                reason = "existing binding Data does not match the Garden Bake asset";
                return false;
            }

            if (currentRenderers == null)
            {
                reason = "current Renderer collection is unavailable";
                return false;
            }

            int bindingCount;
            try
            {
                bindingCount = binding.RendererCount;
            }
            catch (NullReferenceException)
            {
                reason = "existing binding Renderer array is null";
                return false;
            }

            if (bindingCount != data.Entries.Length ||
                bindingCount != currentRenderers.Count)
            {
                reason = "Bake entry, binding, and current Renderer counts do not match";
                return false;
            }

            var bindingSet = new HashSet<Renderer>();
            for (int index = 0; index < bindingCount; index++)
            {
                Renderer renderer;
                try
                {
                    renderer = binding.GetRenderer(index);
                }
                catch (NullReferenceException)
                {
                    reason = "existing binding Renderer array is null";
                    return false;
                }

                if (renderer == null)
                {
                    reason = "existing binding contains a null Renderer";
                    return false;
                }

                if (renderer.gameObject.scene != scene)
                {
                    reason = "existing binding contains a Renderer from another Scene";
                    return false;
                }

                if (!bindingSet.Add(renderer))
                {
                    reason = "existing binding contains a duplicate Renderer";
                    return false;
                }
            }

            var currentSet = new HashSet<Renderer>();
            for (int index = 0; index < currentRenderers.Count; index++)
            {
                Renderer renderer = currentRenderers[index];
                if (renderer == null)
                {
                    reason = "current Renderer collection contains a null reference";
                    return false;
                }

                if (renderer.gameObject.scene != scene)
                {
                    reason = "current Renderer collection contains a Renderer from another Scene";
                    return false;
                }

                if (!currentSet.Add(renderer))
                {
                    reason = "current Renderer collection contains a duplicate Renderer";
                    return false;
                }
            }

            foreach (Renderer renderer in bindingSet)
            {
                if (!currentSet.Contains(renderer))
                {
                    reason = "a Renderer from the existing binding is missing from the Scene";
                    return false;
                }
            }

            foreach (Renderer renderer in currentSet)
            {
                if (!bindingSet.Contains(renderer))
                {
                    reason = "the Scene contains a Renderer missing from the existing binding";
                    return false;
                }
            }

            return true;
        }

        /// <summary>
        /// 既存Binding順をEntry IDの正本として、Gardenの既存Bake assetだけを更新します。
        /// Binding、Registry、Sceneには書き込まず、保存対象も既存Bake assetに限定します。
        /// </summary>
        private static bool TryBakeExistingGardenAssetOnly(
            Scene scene,
            RadialBakeBinding binding,
            RadialBakeData existingData,
            out string reason)
        {
            reason = string.Empty;
            RadialCamera driver = FindRadialCameraInScene(scene);
            if (driver == null)
            {
                reason = "no valid RadialCamera was found in Garden Scene";
                return false;
            }

            var renderersInEntryIdOrder = new List<Renderer>(binding.RendererCount);
            for (int entryId = 0; entryId < binding.RendererCount; entryId++)
            {
                Renderer renderer = binding.GetRenderer(entryId);
                if (renderer == null || renderer.gameObject.scene != scene)
                {
                    reason = "the validated binding changed before payload generation";
                    return false;
                }

                renderersInEntryIdOrder.Add(renderer);
            }

            RadialSettings settings = RadialSettings.FromDriver(driver);
            bool hasLogicalCameraRegion =
                TryComputeSceneRegion(renderersInEntryIdOrder, out LogicalAabb region);
            if (!hasLogicalCameraRegion &&
                !LogicalAabb.TryCreate(
                    LogicalPosition3.Zero,
                    LogicalVector3.Zero,
                    out region))
            {
                reason = "the fallback logical camera region could not be created";
                return false;
            }

            RadialBakeEntry[] entries = BuildEntries(
                renderersInEntryIdOrder,
                settings,
                region,
                hasLogicalCameraRegion);
            RadialFarFieldGroup[] groups = BuildFarFieldGroups(entries);
            RadialBakeSpatialIndex spatialIndex =
                RadialBakeSpatialIndexBuilder.Build(entries);
            string sceneGuid = AssetDatabase.AssetPathToGUID(scene.path);
            string contentHash = ComputeSceneContentHash(renderersInEntryIdOrder);

            // ここまでの構築が全て成功してから一度だけ既存assetへcommitします。
            // Entry/Group/BVHの部分更新を避け、Scene側の参照配列には触れません。
            existingData.SetData(
                sceneGuid,
                settings,
                in region,
                hasLogicalCameraRegion,
                contentHash,
                entries,
                groups,
                in spatialIndex);
            EditorUtility.SetDirty(existingData);
            AssetDatabase.SaveAssetIfDirty(existingData);
            return true;
        }

        /// <summary>
        /// 現在ロード済みの全シーンをベイクします。プロジェクト全体（未ロードのシーン）は対象外です
        /// （対象を広げたい場合は呼び出し側でシーンを開いてから呼んでください）。
        /// </summary>
        public static int BakeAllLoadedScenes()
        {
            int count = 0;
            for (int i = 0; i < SceneManager.sceneCount; i++)
            {
                Scene scene = SceneManager.GetSceneAt(i);
                if (!scene.isLoaded)
                    continue;

                if (BakeScene(scene) != null)
                    count++;
            }
            return count;
        }

        /// <summary>
        /// 指定シーンをベイクします。<paramref name="cameraRegion"/> を省略した場合、
        /// シーン内 Radial 対象 Renderer の合成 Bounds を使います。
        /// シーン内に有効な <see cref="RadialCamera"/> が1つも無い場合はベイクせず null を返します
        /// （ワープ設定が定まらないため）。
        /// </summary>
        public static RadialBakeData BakeScene(Scene scene, LogicalAabb? cameraRegion = null)
        {
            if (Application.isPlaying)
            {
                // EnsureBinding が EditorSceneManager.MarkSceneDirty 等の Play Mode 中に
                // 使用禁止な API を呼ぶため、そのまま進めると InvalidOperationException で落ちる。
                // Play Mode 中の変更はどのみち終了時に破棄されるためベイクする意味も無い。
                Debug.LogWarning(OmniL10n.Tr(
                    "[RadialBaker] Cannot bake during Play Mode. Skipping: {0}", scene.name));
                return null;
            }

            if (!scene.IsValid() || !scene.isLoaded)
            {
                Debug.LogWarning(OmniL10n.Tr(
                    "[RadialBaker] Scene is invalid or not loaded: {0}", scene.path));
                return null;
            }

            RadialCamera driver = FindRadialCameraInScene(scene);
            if (driver == null)
            {
                Debug.LogWarning(OmniL10n.Tr(
                    "[RadialBaker] No valid RadialCamera found in the scene. Skipping bake: {0}", scene.name));
                return null;
            }

            RadialSettings settings = RadialSettings.FromDriver(driver);

            List<Renderer> renderers = CollectSceneTargets(scene);
            renderers.Sort(CompareRenderersDeterministically);

            LogicalAabb region;
            bool hasLogicalCameraRegion;
            if (cameraRegion.HasValue)
            {
                region = cameraRegion.Value;
                hasLogicalCameraRegion = true;
            }
            else
            {
                hasLogicalCameraRegion = TryComputeSceneRegion(renderers, out region);
                if (!hasLogicalCameraRegion &&
                    !LogicalAabb.TryCreate(
                        LogicalPosition3.Zero, LogicalVector3.Zero, out region))
                {
                    return null;
                }
            }

            RadialBakeEntry[] entries = BuildEntries(
                renderers, settings, region, hasLogicalCameraRegion);
            RadialFarFieldGroup[] groups = BuildFarFieldGroups(entries);
            RadialBakeSpatialIndex spatialIndex =
                RadialBakeSpatialIndexBuilder.Build(entries);

            string sceneGuid = AssetDatabase.AssetPathToGUID(scene.path);
            string contentHash = ComputeSceneContentHash(renderers);

            RadialBakeData data = LoadOrCreateBakeAsset(scene);
            data.SetData(
                sceneGuid,
                settings,
                in region,
                hasLogicalCameraRegion,
                contentHash,
                entries,
                groups,
                in spatialIndex);
            EditorUtility.SetDirty(data);

            EnsureBinding(scene, data, renderers);

            RadialBakeRegistry registry = RadialBakeRegistry.GetOrCreateForEditor();
            bool registryChanged =
                !registry.TryGetData(sceneGuid, out RadialBakeData registeredData) ||
                registeredData != data;
            if (registryChanged)
            {
                registry.SetData(sceneGuid, data);
                EditorUtility.SetDirty(registry);
            }

            AssetDatabase.SaveAssetIfDirty(data);
            if (registryChanged)
            {
                AssetDatabase.SaveAssetIfDirty(registry);
            }
            return data;
        }

        // ── エントリ構築 ──────────────────────────────────

        private static RadialBakeEntry[] BuildEntries(
            List<Renderer> renderers,
            RadialSettings settings,
            in LogicalAabb cameraRegion,
            bool hasLogicalCameraRegion)
        {
            LogicalScalar identityRadius = LogicalScalar.Zero;
            LogicalScalar farFieldThreshold = LogicalScalar.Zero;
            bool hasClassificationThresholds = hasLogicalCameraRegion &&
                TryGetClassificationThresholds(
                    settings, out identityRadius, out farFieldThreshold);

            var entries = new RadialBakeEntry[renderers.Count];
            for (int i = 0; i < renderers.Count; i++)
            {
                Renderer renderer = renderers[i];
                var entry = new RadialBakeEntry
                {
                    Tier = RadialBakeTier.NearField,
                    IsStatic = renderer != null && renderer.gameObject.isStatic,
                    BoxProjectionError = 0f,
                    FarFieldGroup = -1,
                };

                // Renderer.localBounds はUnity側のメッシュ境界入力です。この境界を受け取った直後に
                // Logical姿勢でLogical AABBへ変換し、以降の位置・距離・サイズ演算にはfloatを使いません。
                if (!TryGetRendererLogicalBounds(renderer, out LogicalAabb logicalBounds) ||
                    !LogicalVector3.TryLength(logicalBounds.Extents, out LogicalScalar boundingRadius))
                {
                    // Boundsの復元や長さが失敗した対象は、shell culling / far cacheの根拠にしない。
                    // 呼び出し側はこの欠落を可視・毎フレーム更新側として扱う（fail-open）。
                    entries[i] = entry;
                    continue;
                }

                entry.LogicalBounds = RadialLogicalAabb.From(logicalBounds);
                entry.BoundingRadius = boundingRadius;

                if (!hasLogicalCameraRegion ||
                    !RadialDistanceBounds.TryGetRangeFromRegion(
                        cameraRegion, logicalBounds,
                        out LogicalScalar minimumDistance,
                        out LogicalScalar maximumDistance))
                {
                    entries[i] = entry;
                    continue;
                }

                entry.MinimumDistanceFromCameraRegion = minimumDistance;
                entry.MaximumDistanceFromCameraRegion = maximumDistance;
                entry.HasLogicalDistanceRange = true;
                entry.BoxProjectionError = EstimateBoxProjectionError(settings, maximumDistance);

                if (hasClassificationThresholds)
                {
                    entry.Tier = minimumDistance <= identityRadius
                        ? RadialBakeTier.NearField
                        : minimumDistance <= farFieldThreshold
                            ? RadialBakeTier.MidField
                            : RadialBakeTier.FarField;
                }

                entries[i] = entry;
            }

            return entries;
        }

        private static bool TryGetClassificationThresholds(
            in RadialSettings settings,
            out LogicalScalar identityRadius,
            out LogicalScalar farFieldThreshold)
        {
            identityRadius = LogicalScalar.Zero;
            farFieldThreshold = LogicalScalar.Zero;
            if (!LogicalScalar.TryFromFloat(settings.IdentityRadius, out identityRadius) ||
                !LogicalScalar.TryFromFloat(settings.LinearRadius, out LogicalScalar linearRadius) ||
                !LogicalScalar.TryFromFloat(settings.RadialScale, out LogicalScalar radialScale) ||
                !LogicalScalar.TryFromFloat(DefaultFarFieldFactor, out LogicalScalar factor))
            {
                return false;
            }

            LogicalScalar characteristicScale = linearRadius >= radialScale
                ? linearRadius
                : radialScale;
            return LogicalScalar.TryMultiply(
                factor, characteristicScale, out farFieldThreshold);
        }

        private static bool TryGetRendererLogicalBounds(
            Renderer renderer,
            out LogicalAabb bounds)
        {
            bounds = default;
            if (renderer == null)
            {
                return false;
            }

            // ordinary MeshRendererのlocalBoundsはfast-pathが一時的なfail-open値へ広げる場合がある。
            // Bakeは描画派生状態でなくMesh assetの正本Boundsを読み、MPB/localBoundsを変更しない。
            Bounds sourceLocalBounds = renderer.localBounds;
            if (renderer is MeshRenderer)
            {
                MeshFilter filter = renderer.GetComponent<MeshFilter>();
                if (filter != null && filter.sharedMesh != null)
                {
                    sourceLocalBounds = filter.sharedMesh.bounds;
                }
            }

            return renderer != null &&
                LogicalRenderPose.TryResolve(renderer.transform, out LogicalRenderPose pose) &&
                pose.TryGetWorldAabb(sourceLocalBounds, out bounds);
        }

        private static float EstimateBoxProjectionError(
            in RadialSettings settings,
            in LogicalScalar maximumDistance)
        {
            // これはManager GUI用の診断値だけです。Logical距離をfloatへ狭小化できない巨大ケースは
            // 推定不能としてゼロを返し、カリングやベイク分類の判定には一切使いません。
            if (!settings.TryMapDistance(maximumDistance, out float mappedDistance) ||
                !maximumDistance.TryToFloat(out float sourceDistance))
            {
                return 0f;
            }

            float error = Mathf.Abs(mappedDistance - sourceDistance);
            return float.IsFinite(error) ? error : 0f;
        }

        // ── 収集 ──────────────────────────────────────────

        private static RadialCamera FindRadialCameraInScene(Scene scene)
        {
            RadialCamera[] all = UnityEngine.Object.FindObjectsByType<RadialCamera>();
            foreach (RadialCamera candidate in all)
            {
                if (candidate != null && candidate.isActiveAndEnabled && candidate.gameObject.scene == scene)
                    return candidate;
            }
            return null;
        }

        /// <summary>
        /// シーン内の Radial 対象 Renderer を集めます。判定は
        /// <see cref="RadialGlobalRenderSystem.Targets"/>（実行時のMPB配布対象と同一の収集結果）を
        /// 再利用し、ベイク側で独自の分類ロジックを重複させません。
        /// </summary>
        private static List<Renderer> CollectSceneTargets(Scene scene)
        {
            RadialGlobalRenderSystem.MarkDirty();
            RadialGlobalRenderSystem.EnsureTargetsCollected();

            var result = new List<Renderer>();
            IReadOnlyList<Renderer> allTargets = RadialGlobalRenderSystem.Targets;
            foreach (Renderer r in allTargets)
            {
                if (r != null && r.gameObject.scene == scene)
                    result.Add(r);
            }
            return result;
        }

        /// <summary>
        /// Garden専用の読み取り専用収集です。Runtime対象cacheをdirty/refreshせず、
        /// RendererのMPB、localBounds、motion vector設定にも触れません。
        /// </summary>
        private static List<Renderer> CollectSceneTargetsReadOnly(Scene scene)
        {
            var result = new List<Renderer>();
            var sharedMaterials = new List<Material>();
            Renderer[] renderers = UnityEngine.Object.FindObjectsByType<Renderer>();
            for (int index = 0; index < renderers.Length; index++)
            {
                Renderer renderer = renderers[index];
                if (renderer == null ||
                    renderer.gameObject.scene != scene ||
                    RadialGlobalRenderSystem.IsWarpExcluded(renderer) ||
                    !UsesRadialShaderReadOnly(renderer, sharedMaterials))
                {
                    continue;
                }

                result.Add(renderer);
            }

            return result;
        }

        private static bool UsesRadialShaderReadOnly(
            Renderer renderer,
            List<Material> sharedMaterials)
        {
            sharedMaterials.Clear();
            renderer.GetSharedMaterials(sharedMaterials);
            for (int index = 0; index < sharedMaterials.Count; index++)
            {
                Material material = sharedMaterials[index];
                if (material == null || material.shader == null)
                {
                    continue;
                }

                if (string.Equals(
                        material.GetTag(
                            "ScaleSpaceRadial",
                            false,
                            string.Empty),
                        "True",
                        StringComparison.OrdinalIgnoreCase) ||
                    material.HasProperty("_RadialGlobal_UseRadialTransform"))
                {
                    return true;
                }
            }

            return false;
        }

        private static bool TryComputeSceneRegion(
            IReadOnlyList<Renderer> renderers,
            out LogicalAabb region)
        {
            region = default;
            bool hasRegion = false;
            for (int i = 0; i < renderers.Count; i++)
            {
                if (!TryGetRendererLogicalBounds(renderers[i], out LogicalAabb rendererBounds))
                {
                    // 1つでもLogical境界を構築できない対象がある場合、合成Regionは完全ではない。
                    // 推測した領域で距離帯を分類すると遠景キャッシュの誤再利用を招くため、失敗を返す。
                    return false;
                }

                if (!hasRegion)
                {
                    region = rendererBounds;
                    hasRegion = true;
                }
                else if (!TryEncapsulate(region, rendererBounds, out region))
                {
                    return false;
                }
            }

            return hasRegion || LogicalAabb.TryCreate(
                LogicalPosition3.Zero, LogicalVector3.Zero, out region);
        }

        private static bool TryEncapsulate(
            in LogicalAabb left,
            in LogicalAabb right,
            out LogicalAabb result)
        {
            result = default;
            if (!left.TryGetMinimum(out LogicalPosition3 leftMinimum) ||
                !left.TryGetMaximum(out LogicalPosition3 leftMaximum) ||
                !right.TryGetMinimum(out LogicalPosition3 rightMinimum) ||
                !right.TryGetMaximum(out LogicalPosition3 rightMaximum))
            {
                return false;
            }

            var minimum = new LogicalPosition3(new LogicalVector3(
                leftMinimum.Value.X <= rightMinimum.Value.X ? leftMinimum.Value.X : rightMinimum.Value.X,
                leftMinimum.Value.Y <= rightMinimum.Value.Y ? leftMinimum.Value.Y : rightMinimum.Value.Y,
                leftMinimum.Value.Z <= rightMinimum.Value.Z ? leftMinimum.Value.Z : rightMinimum.Value.Z));
            var maximum = new LogicalPosition3(new LogicalVector3(
                leftMaximum.Value.X >= rightMaximum.Value.X ? leftMaximum.Value.X : rightMaximum.Value.X,
                leftMaximum.Value.Y >= rightMaximum.Value.Y ? leftMaximum.Value.Y : rightMaximum.Value.Y,
                leftMaximum.Value.Z >= rightMaximum.Value.Z ? leftMaximum.Value.Z : rightMaximum.Value.Z));

            if (!LogicalPosition3.TryDifference(maximum, minimum, out LogicalVector3 size) ||
                !TryHalve(size, out LogicalVector3 extents) ||
                !LogicalPosition3.TryAdd(minimum, extents, out LogicalPosition3 center))
            {
                return false;
            }

            return LogicalAabb.TryCreate(center, extents, out result);
        }

        private static bool TryHalve(
            in LogicalVector3 value,
            out LogicalVector3 result)
        {
            result = LogicalVector3.Zero;
            if (!LogicalScalar.TryScaleByPowerOfTwo(value.X, -1, out LogicalScalar x) ||
                !LogicalScalar.TryScaleByPowerOfTwo(value.Y, -1, out LogicalScalar y) ||
                !LogicalScalar.TryScaleByPowerOfTwo(value.Z, -1, out LogicalScalar z))
            {
                return false;
            }

            result = new LogicalVector3(x, y, z);
            return true;
        }

        // ── 遠景グルーピング ──────────────────────────────

        /// <summary>
        /// FarField かつ静的な Entry を、中心座標の近接（貪欲法）でグループ化します。
        /// 空間分割構造を使わない単純な O(n^2) 法ですが、「常に遠い背景」は通常シーン内の
        /// ごく一部にしか該当しないため、実用上はこれで十分です。
        /// </summary>
        private static RadialFarFieldGroup[] BuildFarFieldGroups(RadialBakeEntry[] entries)
        {
            // 空間半径と距離閾値はLogicalで比較する。角度εだけは角度契約のfloat入力なので、
            // この境界で一度だけLogicalScalarへ変換して距離との積もLogicalで求める。
            if (!LogicalScalar.TryFromFloat(DefaultAngularTolerance, out LogicalScalar angularTolerance))
            {
                return System.Array.Empty<RadialFarFieldGroup>();
            }

            var candidateIndices = new List<int>();
            for (int i = 0; i < entries.Length; i++)
            {
                if (entries[i].Tier == RadialBakeTier.FarField &&
                    entries[i].IsStatic &&
                    entries[i].HasLogicalDistanceRange &&
                    entries[i].TryGetLogicalBounds(out LogicalAabb _))
                {
                    candidateIndices.Add(i);
                }
            }

            var groups = new List<RadialFarFieldGroup>();
            var assigned = new bool[candidateIndices.Count];

            for (int i = 0; i < candidateIndices.Count; i++)
            {
                if (assigned[i] ||
                    !entries[candidateIndices[i]].TryGetLogicalBounds(out LogicalAabb seedBounds))
                {
                    continue;
                }

                var memberEntryIndices = new List<int> { candidateIndices[i] };
                assigned[i] = true;
                LogicalPosition3 seedCenter = seedBounds.Center;

                for (int j = i + 1; j < candidateIndices.Count; j++)
                {
                    if (assigned[j] ||
                        !entries[candidateIndices[j]].TryGetLogicalBounds(out LogicalAabb candidateBounds) ||
                        !LogicalPosition3.TryDifference(
                            candidateBounds.Center, seedCenter, out LogicalVector3 separation) ||
                        !LogicalVector3.TryLength(separation, out LogicalScalar distance))
                    {
                        continue;
                    }

                    if (distance <= DefaultFarFieldGroupingRadius)
                    {
                        memberEntryIndices.Add(candidateIndices[j]);
                        assigned[j] = true;
                    }
                }

                bool hasMinimumDistance = false;
                LogicalScalar minimumDistance = LogicalScalar.Zero;
                bool hasCompleteRange = true;
                foreach (int entryIndex in memberEntryIndices)
                {
                    if (!entries[entryIndex].TryGetLogicalDistanceRange(
                            out LogicalScalar entryMinimum, out LogicalScalar _))
                    {
                        hasCompleteRange = false;
                        break;
                    }

                    if (!hasMinimumDistance || entryMinimum < minimumDistance)
                    {
                        minimumDistance = entryMinimum;
                        hasMinimumDistance = true;
                    }
                }

                if (!hasCompleteRange || !hasMinimumDistance ||
                    !LogicalScalar.TryMultiply(
                        angularTolerance, minimumDistance, out LogicalScalar invalidationDistance))
                {
                    // 範囲演算・乗算の失敗はキャッシュを作らない。各Rendererは毎フレーム更新される。
                    continue;
                }

                if (invalidationDistance < MinimumInvalidationDistance)
                {
                    invalidationDistance = MinimumInvalidationDistance;
                }

                int groupIndex = groups.Count;
                groups.Add(new RadialFarFieldGroup
                {
                    // 平均中心を絶対座標で合成する必要はない。キャッシュ判定は無効化距離だけを使うため、
                    // Logicalのまま保持できる種中心を代表値にする。
                    RepresentativeCenter = RadialLogicalPosition3.From(seedCenter),
                    MinimumDistanceFromCameraRegion = minimumDistance,
                    InvalidationDistance = invalidationDistance,
                    HasLogicalInvalidationDistance = true,
                    EntryIndices = memberEntryIndices.ToArray(),
                });

                foreach (int entryIndex in memberEntryIndices)
                {
                    entries[entryIndex].FarFieldGroup = groupIndex;
                }
            }

            return groups.ToArray();
        }

        // ── ハッシュ ──────────────────────────────────────

        /// <summary>
        /// 現在のシーン内容から、ベイク時と同じ規則でハッシュを計算します。
        /// <see cref="RadialBakeData.SceneContentHash"/> と比較すれば陳腐化を検出できます
        /// （<c>OmniValidator</c> が使用）。
        /// </summary>
        public static string ComputeCurrentSceneContentHash(Scene scene)
        {
            List<Renderer> renderers = CollectSceneTargets(scene);
            return ComputeSceneContentHash(renderers);
        }

        /// <summary>
        /// シーン内容の陳腐化検出用ハッシュです。Renderer の階層パス・Logical姿勢・静的フラグ・
        /// メッシュ名を、階層パスで安定ソートした順に連結して計算します
        /// （FindObjectsByType は順序を保証しないため、ハッシュ計算前に必ずソートすること）。
        /// <para>
        /// 位置・基底は <see cref="LogicalRenderPose"/> のLogical正本を全精度・Invariantな文字列で
        /// 記録します。これにより巨大座標でUnity Transformのfloatプロキシが同値に潰れても、
        /// 論理的に異なる移動・変形を見逃しません。Logical姿勢を解決できない対象は明示sentinelを
        /// 記録し、floatフォールバックを混ぜずに再ベイクが必要な状態として扱います。
        /// </para>
        /// </summary>
        private static string ComputeSceneContentHash(List<Renderer> renderers)
        {
            // Content hashはBinding/収集順から独立させる。階層pathが同じRenderer同士は
            // Session依存のInstance IDでなくSceneへ永続化されたGlobalObjectIdで順序を固定する。
            var canonicalOrder = new List<Renderer>(renderers);
            canonicalOrder.Sort(CompareRenderersDeterministically);

            var sb = new StringBuilder();
            sb.Append(canonicalOrder.Count).Append('|');
            foreach (Renderer r in canonicalOrder)
            {
                sb.Append(GetHierarchyPath(r.transform)).Append(';');
                sb.Append(GetPersistentGlobalObjectId(r)).Append(';');
                if (LogicalRenderPose.TryResolve(r.transform, out LogicalRenderPose pose))
                {
                    AppendLogicalPoseHash(sb, in pose);
                }
                else
                {
                    sb.Append("logical-pose-unresolved;");
                }
                sb.Append(r.gameObject.isStatic).Append(';');
                MeshFilter mf = r.GetComponent<MeshFilter>();
                Mesh mesh = mf != null ? mf.sharedMesh : null;
                sb.Append(mesh != null ? mesh.name : "none").Append('|');
            }
            return Hash128.Compute(sb.ToString()).ToString();
        }

        private static int CompareRenderersDeterministically(Renderer left, Renderer right)
        {
            if (ReferenceEquals(left, right))
            {
                return 0;
            }

            if (left == null)
            {
                return -1;
            }

            if (right == null)
            {
                return 1;
            }

            int hierarchyComparison = string.CompareOrdinal(
                GetHierarchyPath(left.transform),
                GetHierarchyPath(right.transform));
            return hierarchyComparison != 0
                ? hierarchyComparison
                : string.CompareOrdinal(
                    GetPersistentGlobalObjectId(left),
                    GetPersistentGlobalObjectId(right));
        }

        private static string GetPersistentGlobalObjectId(Renderer renderer)
        {
            return renderer == null
                ? "global-object-id:null"
                : GlobalObjectId.GetGlobalObjectIdSlow(renderer).ToString();
        }

        private static void AppendLogicalPoseHash(StringBuilder sb, in LogicalRenderPose pose)
        {
            LogicalMatrix3x3 basis = pose.Basis;
            sb.Append(pose.Position).Append(';')
                .Append(basis.M00).Append(',').Append(basis.M01).Append(',').Append(basis.M02).Append(',')
                .Append(basis.M10).Append(',').Append(basis.M11).Append(',').Append(basis.M12).Append(',')
                .Append(basis.M20).Append(',').Append(basis.M21).Append(',').Append(basis.M22).Append(';');
        }

        private static string GetHierarchyPath(Transform t)
        {
            return t.parent == null ? t.name : GetHierarchyPath(t.parent) + "/" + t.name;
        }

        // ── アセット入出力 ────────────────────────────────

        private static string GetBakeAssetPath(Scene scene)
        {
            string sceneName = string.IsNullOrEmpty(scene.name) ? "Untitled" : scene.name;
            return $"Assets/Omni/Generated/Bake/{sceneName}.RadialBake.asset";
        }

        private static RadialBakeData LoadOrCreateBakeAsset(Scene scene)
        {
            string path = GetBakeAssetPath(scene);
            RadialBakeData existing = AssetDatabase.LoadAssetAtPath<RadialBakeData>(path);
            if (existing != null)
                return existing;

            string dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir) && !AssetDatabase.IsValidFolder(dir))
            {
                Directory.CreateDirectory(Path.GetFullPath(dir));
                AssetDatabase.Refresh();
            }

            // Assets/Omni/Generated/ は削除→再生成しうるキャッシュ。GUIDマニフェストへ登録し、
            // 次回生成時も同じGUIDになるようにする（マテリアル/シェーダー生成物と同じ方式）。
            Omni.Converter.OmniGuidManifest.PinGuidIfKnown(path);

            RadialBakeData created = ScriptableObject.CreateInstance<RadialBakeData>();
            AssetDatabase.CreateAsset(created, path);
            Omni.Converter.OmniGuidManifest.RecordGuid(path, created);
            Omni.Converter.OmniGuidManifest.SaveIfDirty();
            return created;
        }

        private static void EnsureBinding(Scene scene, RadialBakeData data, List<Renderer> renderers)
        {
            RadialBakeBinding binding = FindExistingBinding(scene);

            if (binding == null)
            {
                var host = new GameObject("RadialBakeBinding");
                SceneManager.MoveGameObjectToScene(host, scene);
                binding = host.AddComponent<RadialBakeBinding>();
            }

            if (BindingMatches(binding, data, renderers))
            {
                return;
            }

            binding.SetData(data, renderers.ToArray());
            EditorUtility.SetDirty(binding);
            EditorSceneManager.MarkSceneDirty(scene);
        }

        private static bool TryGetLoadedScene(string scenePath, out Scene scene)
        {
            scene = default;
            for (int index = 0; index < SceneManager.sceneCount; index++)
            {
                Scene candidate = SceneManager.GetSceneAt(index);
                if (candidate.isLoaded && candidate.path == scenePath)
                {
                    scene = candidate;
                    return true;
                }
            }

            return false;
        }

        private static bool TryGetCompatibleExistingBinding(Scene scene, out string reason)
        {
            reason = string.Empty;
            RadialBakeData data = AssetDatabase.LoadAssetAtPath<RadialBakeData>(GetBakeAssetPath(scene));
            if (data == null)
            {
                reason = "Bake asset missing";
                return false;
            }

            RadialBakeBinding binding = FindExistingBinding(scene);
            if (binding == null)
            {
                reason = "RadialBakeBinding missing";
                return false;
            }

            List<Renderer> renderers = CollectSceneTargets(scene);
            renderers.Sort((left, right) =>
                string.CompareOrdinal(GetHierarchyPath(left.transform), GetHierarchyPath(right.transform)));
            if (!BindingMatches(binding, data, renderers))
            {
                reason = "existing binding does not match current renderers";
                return false;
            }

            return true;
        }

        private static bool TryMigrateExistingBakeAssetSchemaOnly(Scene scene, out string reason)
        {
            reason = string.Empty;
            string path = GetBakeAssetPath(scene);
            RadialBakeData data = AssetDatabase.LoadAssetAtPath<RadialBakeData>(path);
            if (data == null ||
                !data.TryGetSpatialIndex(out _) ||
                !RadialBakeSpatialQuery.HasValidSpatialIndex(FindExistingBinding(scene)))
            {
                reason = "legacy or invalid bake requires a full rebake";
                return false;
            }

            EditorUtility.SetDirty(data);
            AssetDatabase.ForceReserializeAssets(new[] { path });
            reason = "existing v2 asset reserialized without changing the scene";
            return true;
        }

        private static RadialBakeBinding FindExistingBinding(Scene scene)
        {
            foreach (GameObject root in scene.GetRootGameObjects())
            {
                RadialBakeBinding binding = root.GetComponentInChildren<RadialBakeBinding>(true);
                if (binding != null)
                {
                    return binding;
                }
            }

            return null;
        }

        private static bool BindingMatches(
            RadialBakeBinding binding,
            RadialBakeData data,
            IReadOnlyList<Renderer> renderers)
        {
            if (binding == null || binding.Data != data || binding.RendererCount != renderers.Count)
            {
                return false;
            }

            for (int index = 0; index < renderers.Count; index++)
            {
                if (binding.GetRenderer(index) != renderers[index])
                {
                    return false;
                }
            }

            return true;
        }

        // ── 陳腐化判定（共通化）──────────────────────────────────────
        //
        // OmniValidator.ValidateRadialBake と RadialRenderingSwitch の両方が同じ
        // 3 条件（欠落／設定不一致／内容変更）を必要とするため、ここへ集約します。
        // 判定ロジックが 2 箇所に分岐すると、片方だけ直し忘れて食い違う事故のもとです。

        /// <summary>
        /// 指定シーンのベイクデータが、指定ドライバの現在設定に対して有効かどうかを判定します。
        /// </summary>
        /// <param name="scene">判定対象のシーン。</param>
        /// <param name="driver">現在の設定を持つ RadialCamera。</param>
        /// <param name="reasonCode">
        /// 無効・陳腐化している場合はその分類。呼び出し側はこれで分岐し、<paramref name="reason"/>の
        /// 文字列内容には依存しないでください（表示文言はローカライズ対象で変わり得ます）。
        /// </param>
        /// <param name="reason">
        /// 無効・陳腐化している場合はその理由（人間向け表示専用）。有効なら null。
        /// </param>
        /// <returns>再ベイクが必要なら true。</returns>
        public static bool IsBakeStale(
            Scene scene, RadialCamera driver,
            out RadialBakeStaleReason reasonCode, out string reason)
        {
            reasonCode = RadialBakeStaleReason.None;
            reason = null;
            if (driver == null) return false;

            RadialBakeBinding binding = null;
            GameObject[] roots = scene.GetRootGameObjects();
            for (int i = 0; i < roots.Length; i++)
            {
                binding = roots[i].GetComponentInChildren<RadialBakeBinding>(true);
                if (binding != null) break;
            }

            if (binding == null || binding.Data == null)
            {
                reasonCode = RadialBakeStaleReason.MissingBakeData;
                reason = OmniL10n.Tr("No bake data.");
                return true;
            }

            RadialBakeData data = binding.Data;

            RadialSettings currentSettings = RadialSettings.FromDriver(driver);
            if (!currentSettings.Equals(data.BakedSettings))
            {
                reasonCode = RadialBakeStaleReason.SettingsMismatch;
                reason = OmniL10n.Tr("Does not match the current RadialCamera settings.");
                return true;
            }

            string currentHash = ComputeCurrentSceneContentHash(scene);
            if (currentHash != data.SceneContentHash)
            {
                reasonCode = RadialBakeStaleReason.ContentChanged;
                reason = OmniL10n.Tr(
                    "The scene's content has changed since baking (Renderer added/moved, Mesh changed, etc.).");
                return true;
            }

            if (binding.RendererCount != data.Entries.Length)
            {
                reasonCode = RadialBakeStaleReason.BindingCountMismatch;
                reason = OmniL10n.Tr("The RadialBakeBinding and bake data counts do not match.");
                return true;
            }

            for (int i = 0; i < binding.RendererCount; i++)
            {
                if (binding.GetRenderer(i) == null)
                {
                    reasonCode = RadialBakeStaleReason.MissingRendererReference;
                    reason = OmniL10n.Tr("The RadialBakeBinding is missing a Renderer reference.");
                    return true;
                }
            }

            if (!RadialBakeSpatialQuery.HasValidSpatialIndex(binding))
            {
                reasonCode = RadialBakeStaleReason.SchemaMismatch;
                reason = OmniL10n.Tr("The bake schema or deterministic spatial index is invalid.");
                return true;
            }

            return false;
        }
    }
}
