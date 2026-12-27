using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Omni;
using Omni.Bake;
using Omni.Converter;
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
    /// Radial ワープのカメラ非依存な静的データ（<see cref="Omni.Rendering.Radial.BakeData"/>）を生成する
    /// Editor ツールです。運用感は Unity の Lightmap ベイクに準じます
    /// （明示実行 → ディスクへアセット保存 → シーン/ワープ設定の変更で再ベイクが要る）。
    /// <para>
    /// ここでベイクするのはカメラ非依存の静的な材料だけです。ワープ後の座標そのものは
    /// 保存しません（カメラは毎フレーム動くため、保存してもカメラが動いた瞬間に無効になります）。
    /// </para>
    /// </summary>
    public static partial class RadialBaker
    {
        /// <summary>ベイク結果を保持する空のGameObjectの名前です（標準へ戻すとき、この名前の空の入れ物だけを取り除きます）。</summary>
        internal const string BindingHostName = "RadialBakeBinding";

        // 旧ハッシュはEntry順や物理Boundsの一致を証明できないため、再接続には使いません。
        private const string SceneContentHashPrefix = "radial-bake-physical-v1:";

        /// <summary>遠景分類の閾値係数k。MinDistance &gt; k * characteristicScale を FarField とみなします。</summary>
        public const float DefaultFarFieldFactor = 10f;

        /// <summary>遠景キャッシュの許容角度誤差ε（ラジアン）。既定値は60°FOV/1080p相当の画素サイズ目安です。</summary>
        public const float DefaultAngularTolerance = 1.0e-3f;

        /// <summary>遠景グループ化の空間的近接半径（Logicalワールド単位）。</summary>
        private static readonly Omni.Logical.Scalar DefaultFarFieldGroupingRadius =
            Omni.Logical.ScalarField.FromString("100");

        /// <summary>遠景キャッシュの無効化距離に課すLogical下限です。</summary>
        private static readonly Omni.Logical.Scalar MinimumInvalidationDistance =
            Omni.Logical.ScalarField.FromString("0.01");

        public static void BakeActiveSceneMenuItem()
        {
            Scene scene = SceneManager.GetActiveScene();
            Omni.Rendering.Radial.BakeData data = BakeScene(scene);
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
        public static Omni.Rendering.Radial.BakeData BakeScene(Scene scene, Omni.Logical.Aabb? cameraRegion = null)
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

            return BakeScene(scene, driver, cameraRegion, RadialBakeRegistry.LoadForEditor());
        }

        private static Omni.Rendering.Radial.BakeData BakeScene(
            Scene scene, RadialCamera driver, Omni.Logical.Aabb? cameraRegion, RadialBakeRegistry registry)
        {
            RadialSettings settings = RadialSettings.FromDriver(driver);

            List<Renderer> renderers = CollectSceneTargets(scene);
            renderers.Sort(CompareRenderersDeterministically);

            Omni.Logical.Aabb region;
            bool hasCameraRegion;
            if (cameraRegion.HasValue)
            {
                region = cameraRegion.Value;
                hasCameraRegion = true;
            }
            else
            {
                hasCameraRegion = TryComputeSceneRegion(renderers, out region);
                if (!hasCameraRegion &&
                    !Omni.Logical.Aabb.TryCreate(
                        Omni.Logical.Position3.Zero, Omni.Logical.Vector3.Zero, out region))
                {
                    return null;
                }
            }

            Omni.Rendering.Radial.BakeEntry[] entries = BuildEntries(
                renderers, settings, region, hasCameraRegion);
            Omni.Rendering.Radial.FarFieldGroup[] groups = BuildFarFieldGroups(entries);
            RadialBakeSpatialIndex spatialIndex =
                RadialBakeSpatialIndexBuilder.Build(entries);

            string sceneGuid = GetSceneGuid(scene);
            string contentHash = ComputeSceneContentHash(renderers, sceneGuid, out _);

            Omni.Rendering.Radial.BakeData registeredData = GetRegisteredBake(registry, sceneGuid);
            Omni.Rendering.Radial.BakeData data = registeredData != null &&
                registeredData.SceneGuid == sceneGuid && EditorUtility.IsPersistent(registeredData)
                ? registeredData
                : LoadOrCreateBakeAsset(scene, sceneGuid);
            data.SetData(
                sceneGuid,
                settings,
                in region,
                hasCameraRegion,
                contentHash,
                entries,
                groups,
                in spatialIndex);
            EditorUtility.SetDirty(data);

            EnsureBinding(scene, data, renderers);

            bool registryChanged = !string.IsNullOrEmpty(sceneGuid) && registeredData != data;
            if (registryChanged)
            {
                registry ??= RadialBakeRegistry.GetOrCreateForEditor();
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

        /// <summary>
        /// 対数への切替後、登録済みのベイクを有効な状態に戻します。
        /// ManagerのLoaded Scenesでは、ベイクを登録していないSceneの初回生成を見送ります。
        /// </summary>
        internal static void UpdateSceneBakeAfterSwitch(
            Scene scene, RadialCamera driver, RadialBakeRegistry registry, bool bakeUnregisteredScene)
        {
            if (Application.isPlaying || !scene.IsValid() || !scene.isLoaded ||
                driver == null || !driver.isActiveAndEnabled || driver.gameObject.scene != scene)
            {
                return;
            }

            string sceneGuid = GetSceneGuid(scene);
            Omni.Rendering.Radial.BakeData registeredData = GetRegisteredBake(registry, sceneGuid);
            if (registeredData == null && !bakeUnregisteredScene)
            {
                return;
            }

            if (!IsBakeStale(scene, driver, out RadialBakeStaleReason reasonCode, out string reason))
            {
                return;
            }

            if (reasonCode == RadialBakeStaleReason.MissingBakeData && registeredData != null)
            {
                if (TryReconnectSceneBake(scene, driver, sceneGuid, registeredData, out string rejection))
                {
                    Debug.Log(OmniL10n.Tr("[RadialSwitch] Reconnected bake: {0}", scene.name));
                    return;
                }

                reason = rejection;
            }

            Debug.Log(OmniL10n.Tr("[RadialSwitch] Bake needed: {0}: {1}", scene.name, reason));
            BakeScene(scene, driver, null, registry);
            Debug.Log(OmniL10n.Tr("[RadialSwitch] Bake complete: {0}", scene.name));
        }

        private static bool TryReconnectSceneBake(
            Scene scene, RadialCamera driver, string sceneGuid, Omni.Rendering.Radial.BakeData data,
            out string rejection)
        {
            if (!EditorUtility.IsPersistent(data) ||
                data.SceneGuid != sceneGuid ||
                !data.IsCurrentSchema)
            {
                rejection = $"Registered bake identity/schema mismatch: sceneGuid={sceneGuid}, " +
                    $"bakedSceneGuid={data.SceneGuid}, path={AssetDatabase.GetAssetPath(data)}, schema={data.SchemaVersion}.";
                return false;
            }
            RadialSettings settings = RadialSettings.FromDriver(driver);
            if (!settings.Equals(data.BakedSettings))
            {
                rejection = $"Registered bake settings mismatch: camera={driver.name}, " +
                    $"viewScale={settings.Log2ViewScale}/{data.BakedSettings.Log2ViewScale}, " +
                    $"farClip={settings.FarClip}/{data.BakedSettings.FarClip}.";
                return false;
            }
            if (data.SceneContentHash?.StartsWith(SceneContentHashPrefix, StringComparison.Ordinal) != true)
            {
                rejection = "Registered bake uses a previous input fingerprint.";
                return false;
            }

            List<Renderer> renderers = CollectSceneTargets(scene);
            renderers.Sort(CompareRenderersDeterministically);
            if (renderers.Count != data.Entries.Length)
            {
                rejection = $"Registered bake Renderer count mismatch: current={renderers.Count}, baked={data.Entries.Length}.";
                return false;
            }

            string currentHash = ComputeSceneContentHash(renderers, sceneGuid, out bool canReconnect);
            if (currentHash != data.SceneContentHash || !canReconnect)
            {
                rejection = $"Registered bake input mismatch: current={currentHash}, baked={data.SceneContentHash}, " +
                    $"inputsResolved={canReconnect}.";
                return false;
            }

            // 切替による通常ベイクは、物理Boundsの合成をカメラ可動領域として使います。
            bool hasRegion = TryComputeSceneRegion(renderers, out Omni.Logical.Aabb region);
            if ((!hasRegion && renderers.Count > 0) ||
                hasRegion != data.HasCameraRegion ||
                (hasRegion && (!data.TryGetCameraRegion(out Omni.Logical.Aabb bakedRegion) || !region.Equals(bakedRegion))))
            {
                rejection = $"Registered bake camera region mismatch: current={hasRegion}, baked={data.HasCameraRegion}, " +
                    $"center={region.Center}, extents={region.Extents}.";
                return false;
            }
            if (!RadialBakeSpatialQuery.HasValidSpatialData(data))
            {
                rejection = "Registered bake BVH validation failed.";
                return false;
            }

            // 資産・Registryには書き込まず、Scene内のRenderer対応表だけを再構築します。
            EnsureBinding(scene, data, renderers);
            rejection = string.Empty;
            return true;
        }

        // ── エントリ構築 ──────────────────────────────────

        private static Omni.Rendering.Radial.BakeEntry[] BuildEntries(
            List<Renderer> renderers,
            RadialSettings settings,
            in Omni.Logical.Aabb cameraRegion,
            bool hasCameraRegion)
        {
            Omni.Logical.Scalar identityRadius = Omni.Logical.Scalar.Zero;
            Omni.Logical.Scalar farFieldThreshold = Omni.Logical.Scalar.Zero;
            bool hasClassificationThresholds = hasCameraRegion &&
                TryGetClassificationThresholds(
                    settings, out identityRadius, out farFieldThreshold);

            var entries = new Omni.Rendering.Radial.BakeEntry[renderers.Count];
            for (int i = 0; i < renderers.Count; i++)
            {
                Renderer renderer = renderers[i];
                var entry = new Omni.Rendering.Radial.BakeEntry
                {
                    Tier = Omni.Rendering.Radial.BakeTier.NearField,
                    IsStatic = renderer != null && renderer.gameObject.isStatic,
                    BoxProjectionError = 0f,
                    FarFieldGroup = -1,
                };

                // 物理のローカルBoundsはUnity側のメッシュ境界入力です。この境界を受け取った直後に
                // Logical姿勢でLogical AABBへ変換し、以降の位置・距離・サイズ演算にはfloatを使いません。
                if (!RadialBakeBounds.TryResolve(renderer, out Omni.Logical.Aabb logicalBounds) ||
                    !Omni.Logical.Vector3.TryLength(logicalBounds.Extents, out Omni.Logical.Scalar boundingRadius))
                {
                    // Boundsの復元や長さが失敗した対象は、shell culling / far cacheの根拠にしない。
                    // 呼び出し側はこの欠落を可視・毎フレーム更新側として扱う（fail-open）。
                    entries[i] = entry;
                    continue;
                }

                entry.Bounds = Omni.Rendering.Radial.Aabb.From(logicalBounds);
                entry.BoundingRadius = boundingRadius;

                if (!hasCameraRegion ||
                    !RadialDistanceBounds.TryGetRangeFromRegion(
                        cameraRegion, logicalBounds,
                        out Omni.Logical.Scalar minimumDistance,
                        out Omni.Logical.Scalar maximumDistance))
                {
                    entries[i] = entry;
                    continue;
                }

                entry.MinimumDistanceFromCameraRegion = minimumDistance;
                entry.MaximumDistanceFromCameraRegion = maximumDistance;
                entry.HasDistanceRange = true;
                entry.BoxProjectionError = EstimateBoxProjectionError(settings, maximumDistance);

                if (hasClassificationThresholds)
                {
                    entry.Tier = minimumDistance <= identityRadius
                        ? Omni.Rendering.Radial.BakeTier.NearField
                        : minimumDistance <= farFieldThreshold
                            ? Omni.Rendering.Radial.BakeTier.MidField
                            : Omni.Rendering.Radial.BakeTier.FarField;
                }

                entries[i] = entry;
            }

            return entries;
        }

        private static bool TryGetClassificationThresholds(
            in RadialSettings settings,
            out Omni.Logical.Scalar identityRadius,
            out Omni.Logical.Scalar farFieldThreshold)
        {
            // 写像は Smooth Log だけで、歪まない（恒等の）範囲はありません。近傍の区分は空です。
            identityRadius = Omni.Logical.Scalar.Zero;
            farFieldThreshold = Omni.Logical.Scalar.Zero;
            if (!Omni.Logical.Scalar.TryFromFloat(RadialSettings.RadialScale, out Omni.Logical.Scalar radialScale) ||
                !Omni.Logical.Scalar.TryFromFloat(DefaultFarFieldFactor, out Omni.Logical.Scalar factor))
            {
                return false;
            }

            return Omni.Logical.Scalar.TryMultiply(
                factor, radialScale, out farFieldThreshold);
        }

        private static float EstimateBoxProjectionError(
            in RadialSettings settings,
            in Omni.Logical.Scalar maximumDistance)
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

        /// <summary>ベイクに使える、有効な RadialCamera がシーンにあるかを返します。画面がボタンを押せるか決めるのに使います。</summary>
        internal static bool HasActiveRadialCamera(Scene scene) =>
            scene.IsValid() && scene.isLoaded && FindRadialCameraInScene(scene) != null;

        private static RadialCamera FindRadialCameraInScene(Scene scene)
        {
            // 自動付与のRadialCameraはDontSaveInEditorでFindObjectsByType<RadialCamera>に出ないため、Cameraを経由して探します。
            var all = new List<RadialCamera>();
            RadialCamera.FindAll(all);
            foreach (RadialCamera candidate in all)
            {
                if (candidate != null && candidate.isActiveAndEnabled && candidate.gameObject.scene == scene)
                    return candidate;
            }
            return null;
        }

        /// <summary>
        /// シーン内の Radial 対象 Renderer を集めます。Legacy warpの対象に加え、
        /// BRGへ移管済みの元Rendererも物理ベイクの入力に含めます。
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

            // BRGの所有権移管で変わるのは描画先です。元Rendererの姿勢・Meshは同じ物理入力です。
            foreach (Renderer renderer in RadialGlobalRenderSystem.WarpExcludedRenderers)
            {
                if (renderer != null && renderer is MeshRenderer &&
                    renderer.gameObject.scene == scene && renderer.gameObject.activeInHierarchy &&
                    ((renderer.hideFlags | renderer.gameObject.hideFlags) & HideFlags.DontSaveInEditor) == 0 &&
                    RadialRendererSuppressionRegistry.IsPersistentlySuppressed(renderer) &&
                    RadialGlobalRenderSystem.UsesRadialShader(renderer))
                {
                    result.Add(renderer);
                }
            }
            return result;
        }

        private static bool TryComputeSceneRegion(
            IReadOnlyList<Renderer> renderers,
            out Omni.Logical.Aabb region)
        {
            region = default;
            bool hasRegion = false;
            for (int i = 0; i < renderers.Count; i++)
            {
                if (!RadialBakeBounds.TryResolve(renderers[i], out Omni.Logical.Aabb rendererBounds))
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

            return hasRegion || Omni.Logical.Aabb.TryCreate(
                Omni.Logical.Position3.Zero, Omni.Logical.Vector3.Zero, out region);
        }

        private static bool TryEncapsulate(
            in Omni.Logical.Aabb left,
            in Omni.Logical.Aabb right,
            out Omni.Logical.Aabb result)
        {
            result = default;
            if (!left.TryGetMinimum(out Omni.Logical.Position3 leftMinimum) ||
                !left.TryGetMaximum(out Omni.Logical.Position3 leftMaximum) ||
                !right.TryGetMinimum(out Omni.Logical.Position3 rightMinimum) ||
                !right.TryGetMaximum(out Omni.Logical.Position3 rightMaximum))
            {
                return false;
            }

            var minimum = new Omni.Logical.Position3(new Omni.Logical.Vector3(
                leftMinimum.Value.X <= rightMinimum.Value.X ? leftMinimum.Value.X : rightMinimum.Value.X,
                leftMinimum.Value.Y <= rightMinimum.Value.Y ? leftMinimum.Value.Y : rightMinimum.Value.Y,
                leftMinimum.Value.Z <= rightMinimum.Value.Z ? leftMinimum.Value.Z : rightMinimum.Value.Z));
            var maximum = new Omni.Logical.Position3(new Omni.Logical.Vector3(
                leftMaximum.Value.X >= rightMaximum.Value.X ? leftMaximum.Value.X : rightMaximum.Value.X,
                leftMaximum.Value.Y >= rightMaximum.Value.Y ? leftMaximum.Value.Y : rightMaximum.Value.Y,
                leftMaximum.Value.Z >= rightMaximum.Value.Z ? leftMaximum.Value.Z : rightMaximum.Value.Z));

            if (!Omni.Logical.Position3.TryDifference(maximum, minimum, out Omni.Logical.Vector3 size) ||
                !TryHalve(size, out Omni.Logical.Vector3 extents) ||
                !Omni.Logical.Position3.TryAdd(minimum, extents, out Omni.Logical.Position3 center))
            {
                return false;
            }

            return Omni.Logical.Aabb.TryCreate(center, extents, out result);
        }

        private static bool TryHalve(
            in Omni.Logical.Vector3 value,
            out Omni.Logical.Vector3 result)
        {
            result = Omni.Logical.Vector3.Zero;
            if (!Omni.Logical.Scalar.TryScaleByPowerOfTwo(value.X, -1, out Omni.Logical.Scalar x) ||
                !Omni.Logical.Scalar.TryScaleByPowerOfTwo(value.Y, -1, out Omni.Logical.Scalar y) ||
                !Omni.Logical.Scalar.TryScaleByPowerOfTwo(value.Z, -1, out Omni.Logical.Scalar z))
            {
                return false;
            }

            result = new Omni.Logical.Vector3(x, y, z);
            return true;
        }

        // ── 遠景グルーピング ──────────────────────────────

        /// <summary>
        /// FarField かつ静的な Entry を、中心座標の近接（貪欲法）でグループ化します。
        /// 空間分割構造を使わない単純な O(n^2) 法ですが、「常に遠い背景」は通常シーン内の
        /// ごく一部にしか該当しないため、実用上はこれで十分です。
        /// </summary>
        private static Omni.Rendering.Radial.FarFieldGroup[] BuildFarFieldGroups(Omni.Rendering.Radial.BakeEntry[] entries)
        {
            // 空間半径と距離閾値はLogicalで比較する。角度εだけは角度契約のfloat入力なので、
            // この境界で一度だけLogicalScalarへ変換して距離との積もLogicalで求める。
            if (!Omni.Logical.Scalar.TryFromFloat(DefaultAngularTolerance, out Omni.Logical.Scalar angularTolerance))
            {
                return System.Array.Empty<Omni.Rendering.Radial.FarFieldGroup>();
            }

            var candidateIndices = new List<int>();
            for (int i = 0; i < entries.Length; i++)
            {
                if (entries[i].Tier == Omni.Rendering.Radial.BakeTier.FarField &&
                    entries[i].IsStatic &&
                    entries[i].HasDistanceRange &&
                    entries[i].TryGetBounds(out Omni.Logical.Aabb _))
                {
                    candidateIndices.Add(i);
                }
            }

            var groups = new List<Omni.Rendering.Radial.FarFieldGroup>();
            var assigned = new bool[candidateIndices.Count];

            for (int i = 0; i < candidateIndices.Count; i++)
            {
                if (assigned[i] ||
                    !entries[candidateIndices[i]].TryGetBounds(out Omni.Logical.Aabb seedBounds))
                {
                    continue;
                }

                var memberEntryIndices = new List<int> { candidateIndices[i] };
                assigned[i] = true;
                Omni.Logical.Position3 seedCenter = seedBounds.Center;

                for (int j = i + 1; j < candidateIndices.Count; j++)
                {
                    if (assigned[j] ||
                        !entries[candidateIndices[j]].TryGetBounds(out Omni.Logical.Aabb candidateBounds) ||
                        !Omni.Logical.Position3.TryDifference(
                            candidateBounds.Center, seedCenter, out Omni.Logical.Vector3 separation) ||
                        !Omni.Logical.Vector3.TryLength(separation, out Omni.Logical.Scalar distance))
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
                Omni.Logical.Scalar minimumDistance = Omni.Logical.Scalar.Zero;
                bool hasCompleteRange = true;
                foreach (int entryIndex in memberEntryIndices)
                {
                    if (!entries[entryIndex].TryGetDistanceRange(
                            out Omni.Logical.Scalar entryMinimum, out Omni.Logical.Scalar _))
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
                    !Omni.Logical.Scalar.TryMultiply(
                        angularTolerance, minimumDistance, out Omni.Logical.Scalar invalidationDistance))
                {
                    // 範囲演算・乗算の失敗はキャッシュを作らない。各Rendererは毎フレーム更新される。
                    continue;
                }

                if (invalidationDistance < MinimumInvalidationDistance)
                {
                    invalidationDistance = MinimumInvalidationDistance;
                }

                int groupIndex = groups.Count;
                groups.Add(new Omni.Rendering.Radial.FarFieldGroup
                {
                    // 平均中心を絶対座標で合成する必要はない。キャッシュ判定は無効化距離だけを使うため、
                    // Logicalのまま保持できる種中心を代表値にする。
                    RepresentativeCenter = Omni.Rendering.Radial.Position3.From(seedCenter),
                    MinimumDistanceFromCameraRegion = minimumDistance,
                    InvalidationDistance = invalidationDistance,
                    HasInvalidationDistance = true,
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
        /// <see cref="Omni.Rendering.Radial.BakeData.SceneContentHash"/> と比較すれば陳腐化を検出できます
        /// （<c>OmniValidator</c> が使用）。
        /// </summary>
        public static string ComputeCurrentSceneContentHash(Scene scene)
        {
            List<Renderer> renderers = CollectSceneTargets(scene);
            renderers.Sort(CompareRenderersDeterministically);
            return ComputeSceneContentHash(renderers, GetSceneGuid(scene), out _);
        }

        /// <summary>
        /// Entryと同じRenderer順で、永続ID、Logical姿勢、物理Bounds、静的フラグ、Meshを照合します。
        /// Rendererを永続IDで一意に特定できない場合や空間値を解決できない場合は再接続を許可しません。
        /// </summary>
        internal static string ComputeSceneContentHash(
            IReadOnlyList<Renderer> renderers, string sceneGuid, out bool canReconnect)
        {
            var sb = new StringBuilder();
            sb.Append(renderers.Count).Append('|');
            canReconnect = !string.IsNullOrEmpty(sceneGuid);
            var sceneObjects = new HashSet<GlobalObjectId>();
            foreach (Renderer renderer in renderers)
            {
                GlobalObjectId rendererId = GlobalObjectId.GetGlobalObjectIdSlow(renderer);
                if (rendererId.targetObjectId == 0 ||
                    !string.Equals(rendererId.assetGUID.ToString(), sceneGuid, StringComparison.Ordinal) ||
                    !sceneObjects.Add(rendererId))
                {
                    canReconnect = false;
                }

                sb.Append(rendererId).Append(';');
                AppendHashString(sb, GetHierarchyPath(renderer.transform));
                if (Omni.Logical.RenderPose.TryResolve(renderer.transform, out Omni.Logical.RenderPose pose) &&
                    RadialBakeBounds.TryResolve(renderer, in pose, out Omni.Logical.Aabb bounds))
                {
                    AppendPoseHash(sb, in pose);
                    sb.Append(bounds.Center).Append(';').Append(bounds.Extents).Append(';');
                }
                else
                {
                    sb.Append("physical-input-unresolved;");
                    canReconnect = false;
                }

                sb.Append(renderer.gameObject.isStatic).Append(';');
                // MeshFilter を持たない Renderer（VFX など）もある。Editor の GetComponent は見つからないとき
                // C# の null ではない偽物を返し、`?.` を素通りして MissingComponentException になるため、TryGetComponent で判定する。
                Mesh mesh = renderer is SkinnedMeshRenderer skinned
                    ? skinned.sharedMesh
                    : renderer.TryGetComponent(out MeshFilter meshFilter) ? meshFilter.sharedMesh : null;
                AppendHashString(sb, mesh != null ? mesh.name : string.Empty);
                if (mesh != null && AssetDatabase.TryGetGUIDAndLocalFileIdentifier(
                        mesh, out string meshGuid, out long meshFileId))
                {
                    sb.Append(meshGuid).Append(';').Append(meshFileId);
                }
                sb.Append('|');
            }
            return SceneContentHashPrefix + Hash128.Compute(sb.ToString());
        }

        private static void AppendHashString(StringBuilder buffer, string value)
        {
            buffer.Append(value.Length).Append(':').Append(value).Append(';');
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

        private static void AppendPoseHash(StringBuilder sb, in Omni.Logical.RenderPose pose)
        {
            Omni.Logical.Matrix3x3 basis = pose.Basis;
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

        private const string BakeSuffix = ".RadialBake.asset";

        /// <summary>
        /// 焼き込みのデータの GUID を、Scene の GUID だけから計算します（純関数）。データを消して作り直しても、
        /// 別の PC で作っても、Scene の焼き込みへの参照が切れません。
        /// </summary>
        internal static string ComputeBakeGuid(string sceneGuid) =>
            OmniVfxCopyLedger.Hash("omni-scene-bake|" + sceneGuid.ToLowerInvariant());

        /// <summary>Scene の焼き込みのデータを返します。無ければ null です。</summary>
        private static Omni.Rendering.Radial.BakeData FindBakeAsset(Scene scene, string sceneGuid)
        {
            if (!string.IsNullOrEmpty(sceneGuid))
            {
                Omni.Rendering.Radial.BakeData own = AssetDatabase.LoadAssetAtPath<Omni.Rendering.Radial.BakeData>(
                    AssetDatabase.GUIDToAssetPath(ComputeBakeGuid(sceneGuid)));
                if (own != null) return own;
            }

            // GUID を計算で決める前に作ったデータと、保存していない Scene のデータは、Scene の名前で置いてあります。
            Omni.Rendering.Radial.BakeData named =
                AssetDatabase.LoadAssetAtPath<Omni.Rendering.Radial.BakeData>(GetNamedBakePath(scene));
            return named != null && (named.SceneGuid == sceneGuid || string.IsNullOrEmpty(named.SceneGuid)) ? named : null;
        }

        private static string GetNamedBakePath(Scene scene) => OmniGeneratedAssetPaths.BakeRoot + "/" +
            (string.IsNullOrEmpty(scene.name) ? "Untitled" : scene.name) + BakeSuffix;

        private static string GetSceneGuid(Scene scene) =>
            AssetDatabase.AssetPathToGUID(scene.path, AssetPathToGUIDOptions.OnlyExistingAssets);

        private static Omni.Rendering.Radial.BakeData GetRegisteredBake(
            RadialBakeRegistry registry, string sceneGuid) =>
            registry != null && !string.IsNullOrEmpty(sceneGuid) &&
            registry.TryGetData(sceneGuid, out Omni.Rendering.Radial.BakeData data)
                ? data
                : null;

        private static Omni.Rendering.Radial.BakeData LoadOrCreateBakeAsset(Scene scene, string sceneGuid)
        {
            Omni.Rendering.Radial.BakeData existing = FindBakeAsset(scene, sceneGuid);
            if (existing != null) return existing;

            bool saved = !string.IsNullOrEmpty(sceneGuid);
            string path = saved
                ? OmniGeneratedAssetPaths.BakeRoot + "/" + sceneGuid + BakeSuffix
                : GetNamedBakePath(scene);
            OmniGeneratedAssets.EnsureFolder(path);
            // 別のものが同じ場所にあっても、上書きしません。
            if (File.Exists(Path.GetFullPath(path))) path = AssetDatabase.GenerateUniqueAssetPath(path);

            if (!saved)
            {
                // 保存していない Scene には GUID が無いので、データの GUID も計算できません。
                Omni.Rendering.Radial.BakeData unsaved = ScriptableObject.CreateInstance<Omni.Rendering.Radial.BakeData>();
                AssetDatabase.CreateAsset(unsaved, path);
                return unsaved;
            }

            OmniGeneratedAssets.CreateScriptableObject<Omni.Rendering.Radial.BakeData>(path, ComputeBakeGuid(sceneGuid));
            return AssetDatabase.LoadAssetAtPath<Omni.Rendering.Radial.BakeData>(path) ??
                throw new IOException("Could not create the bake data: " + path);
        }

        private static void EnsureBinding(Scene scene, Omni.Rendering.Radial.BakeData data, List<Renderer> renderers)
        {
            RadialBakeBinding binding = FindExistingBinding(scene);

            if (binding == null)
            {
                var host = new GameObject(BindingHostName);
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
            Omni.Rendering.Radial.BakeData data,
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

            RadialBakeBinding binding = FindExistingBinding(scene);
            if (binding == null || binding.Data == null)
            {
                reasonCode = RadialBakeStaleReason.MissingBakeData;
                reason = OmniL10n.Tr("No bake data.");
                return true;
            }

            Omni.Rendering.Radial.BakeData data = binding.Data;

            RadialSettings currentSettings = RadialSettings.FromDriver(driver);
            if (!currentSettings.Equals(data.BakedSettings))
            {
                reasonCode = RadialBakeStaleReason.SettingsMismatch;
                reason = OmniL10n.Tr("Does not match the current RadialCamera settings.");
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

            string sceneGuid = GetSceneGuid(scene);
            var currentRenderers = new HashSet<Renderer>(CollectSceneTargets(scene));
            var renderersInEntryOrder = new List<Renderer>(binding.RendererCount);
            for (int i = 0; i < binding.RendererCount; i++)
            {
                Renderer renderer = binding.GetRenderer(i);
                if (currentRenderers.Remove(renderer))
                {
                    renderersInEntryOrder.Add(renderer);
                }
            }

            // Gardenの既存Binding順など、明示的なEntry順で焼いた資産も、接続中はその順で照合します。
            if (sceneGuid != data.SceneGuid ||
                currentRenderers.Count != 0 ||
                renderersInEntryOrder.Count != binding.RendererCount ||
                ComputeSceneContentHash(renderersInEntryOrder, sceneGuid, out _) != data.SceneContentHash)
            {
                reasonCode = RadialBakeStaleReason.ContentChanged;
                reason = OmniL10n.Tr(
                    "The scene's content has changed since baking (Renderer added/moved, Mesh changed, etc.).");
                return true;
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
