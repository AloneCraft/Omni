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

        // LogicalTransformを正本とするSceneのうち、今回のスキーマ再ベイク対象です。
        // Scene生成はしない。BindingのないSceneはasset schemaのみ移行するか、明示skipする。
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

        [MenuItem("Tools/Omni/Bake Radial Data (Active Scene)")]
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

        [MenuItem("Tools/Omni/Bake Radial Data (All Loaded Scenes)")]
        public static void BakeAllLoadedScenesMenuItem()
        {
            int count = BakeAllLoadedScenes();
            Debug.Log(OmniL10n.Tr("[RadialBaker] Baked {0} scene(s).", count));
        }

        [MenuItem("Tools/Omni/Rebake Logical Radial Data (No Scene Save)")]
        public static void RebakeLogicalRadialDataMenuItem()
        {
            Debug.Log(RebakeLogicalRadialData());
        }

        /// <summary>
        /// Logical移行対象7 Sceneを明示的に走査し、既存Bindingがそのまま使える4 Sceneだけを
        /// 再ベイクします。BindingがないSceneに新規コンポーネントを追加したり、Sceneを保存したりは
        /// しません。既存Bake assetだけがある場合はデータをfail-openの新スキーマへ再シリアライズします。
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
            renderers.Sort((a, b) =>
                string.CompareOrdinal(GetHierarchyPath(a.transform), GetHierarchyPath(b.transform)));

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

            string sceneGuid = AssetDatabase.AssetPathToGUID(scene.path);
            string contentHash = ComputeSceneContentHash(renderers);

            RadialBakeData data = LoadOrCreateBakeAsset(scene);
            data.SetData(sceneGuid, settings, region, hasLogicalCameraRegion, contentHash, entries, groups);
            EditorUtility.SetDirty(data);

            EnsureBinding(scene, data, renderers);

            RadialBakeRegistry registry = RadialBakeRegistry.GetOrCreateForEditor();
            registry.SetData(sceneGuid, data);
            EditorUtility.SetDirty(registry);

            AssetDatabase.SaveAssetIfDirty(data);
            AssetDatabase.SaveAssetIfDirty(registry);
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
            return renderer != null &&
                LogicalRenderPose.TryResolve(renderer.transform, out LogicalRenderPose pose) &&
                pose.TryGetWorldAabb(renderer.localBounds, out bounds);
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
            RadialCamera[] all = Object.FindObjectsByType<RadialCamera>(FindObjectsSortMode.None);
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
            renderers.Sort((a, b) =>
                string.CompareOrdinal(GetHierarchyPath(a.transform), GetHierarchyPath(b.transform)));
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
            var sb = new StringBuilder();
            sb.Append(renderers.Count).Append('|');
            foreach (Renderer r in renderers)
            {
                sb.Append(GetHierarchyPath(r.transform)).Append(';');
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
            if (data == null)
            {
                reason = "Bake asset missing";
                return false;
            }

            EditorUtility.SetDirty(data);
            AssetDatabase.ForceReserializeAssets(new[] { path });
            reason = "existing asset reserialized without changing the scene";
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

            return false;
        }
    }
}
