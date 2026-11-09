using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Omni.BatchRendering;
using Omni.Lighting;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

namespace Omni.Editor.BatchRendering
{
    /// <summary>Radial Scene BRGのLight Probe空間診断結果です。</summary>
    internal enum OmniLightProbeSpaceStatus : byte
    {
        NotApplicable = 0,
        Valid = 1,
        MissingFixable = 2,
        MissingAmbiguous = 3,
        ContractViolation = 4,
    }

    /// <summary>
    /// 1 Sceneに対するLight Probe空間診断を、UI、修復、テストの間で共有します。
    /// </summary>
    internal sealed class OmniLightProbeSpaceValidationReport
    {
        private readonly IReadOnlyList<MeshRenderer> m_AffectedRenderers;

        internal OmniLightProbeSpaceValidationReport(
            Scene scene,
            OmniLightProbeSpaceStatus status,
            Transform candidateRoot,
            IReadOnlyList<MeshRenderer> affectedRenderers,
            Bounds probeBounds,
            bool hasProbeBounds,
            Bounds currentSampleBounds,
            bool hasCurrentSampleBounds,
            Bounds repairedSampleBounds,
            bool hasRepairedSampleBounds,
            string reason,
            string fingerprint)
        {
            Scene = scene;
            Status = status;
            CandidateRoot = candidateRoot;
            m_AffectedRenderers = affectedRenderers ?? Array.Empty<MeshRenderer>();
            ProbeBounds = probeBounds;
            HasProbeBounds = hasProbeBounds;
            CurrentSampleBounds = currentSampleBounds;
            HasCurrentSampleBounds = hasCurrentSampleBounds;
            RepairedSampleBounds = repairedSampleBounds;
            HasRepairedSampleBounds = hasRepairedSampleBounds;
            Reason = reason ?? string.Empty;
            Fingerprint = fingerprint ?? string.Empty;
        }

        /// <summary>診断したSceneです。</summary>
        internal Scene Scene { get; }

        /// <summary>診断の集約状態です。</summary>
        internal OmniLightProbeSpaceStatus Status { get; }

        /// <summary>一意に証明できた追加先Rootです。曖昧な場合はnullです。</summary>
        internal Transform CandidateRoot { get; }

        /// <summary>Light Probe補間空間の影響を受けるRenderer数です。</summary>
        internal int AffectedRendererCount => m_AffectedRenderers.Count;

        /// <summary>影響を受けるRendererの読み取り専用一覧です。</summary>
        internal IReadOnlyList<MeshRenderer> AffectedRenderers => m_AffectedRenderers;

        internal Bounds ProbeBounds { get; }
        internal bool HasProbeBounds { get; }
        internal Bounds CurrentSampleBounds { get; }
        internal bool HasCurrentSampleBounds { get; }
        internal Bounds RepairedSampleBounds { get; }
        internal bool HasRepairedSampleBounds { get; }
        internal string Reason { get; }
        internal string Fingerprint { get; }

        /// <summary>現在の診断結果が自動修復可能かを返します。</summary>
        internal bool IsFixable =>
            Status == OmniLightProbeSpaceStatus.MissingFixable &&
            CandidateRoot != null;
    }

    /// <summary>
    /// BRGが実際に使用するsample位置と、焼成済みLight Probe範囲の不一致を診断します。
    /// TerminalSceneなど、原点付近で焼成した照明を移動済み表示Rootへ適用するSceneで使います。
    /// </summary>
    internal static class OmniLightProbeSpaceValidator
    {
        private const float MinimumBoundsTolerance = 0.01f;
        private const float RelativeBoundsTolerance = 0.02f;

        /// <summary>現在ロード済みのProbeデータで1 Sceneを診断します。</summary>
        /// <param name="scene">Radial CameraとBRG Rendererを含む、ロード済みの通常Sceneです。</param>
        internal static OmniLightProbeSpaceValidationReport AnalyzeScene(Scene scene)
        {
            Vector3[] positions = LightmapSettings.lightProbes != null
                ? LightmapSettings.lightProbes.positions
                : Array.Empty<Vector3>();
            return AnalyzeScene(scene, positions, true);
        }

        /// <summary>
        /// Player Build Sceneコピーを変更せず、明示契約のない空間不一致候補も警告用に診断します。
        /// Editorの一時的なbackend選択には依存しません。
        /// </summary>
        internal static OmniLightProbeSpaceValidationReport AnalyzeSceneForBuild(
            Scene scene)
        {
            Vector3[] positions = LightmapSettings.lightProbes != null
                ? LightmapSettings.lightProbes.positions
                : Array.Empty<Vector3>();
            return AnalyzeScene(scene, positions, false);
        }

        /// <summary>テストが明示したProbe位置で、製品と同じ診断を実行します。</summary>
        internal static OmniLightProbeSpaceValidationReport AnalyzeSceneForTests(
            Scene scene,
            IReadOnlyList<Vector3> probePositions) =>
            AnalyzeScene(scene, probePositions, true);

        private static OmniLightProbeSpaceValidationReport AnalyzeScene(
            Scene scene,
            IReadOnlyList<Vector3> probePositions,
            bool requireBrgMode)
        {
            var affected = new List<MeshRenderer>();
            if (!scene.IsValid() || !scene.isLoaded ||
                EditorSceneManager.IsPreviewScene(scene))
            {
                return CreateReport(
                    scene,
                    OmniLightProbeSpaceStatus.NotApplicable,
                    null,
                    affected,
                    default,
                    false,
                    default,
                    false,
                    default,
                    false,
                    "Preview、未ロード、または無効なSceneは診断対象外です。",
                    probePositions);
            }

            if (!OmniLightProbeSpaceBuildGuard.TryValidateContracts(
                    scene,
                    out string contractReason))
            {
                return CreateReport(
                    scene,
                    OmniLightProbeSpaceStatus.ContractViolation,
                    null,
                    affected,
                    default,
                    false,
                    default,
                    false,
                    default,
                    false,
                    contractReason,
                    probePositions);
            }

            if ((requireBrgMode &&
                 RadialBatchRendererRegistry.Mode !=
                     RadialSceneBatchBackendMode.BatchRendererGroup) ||
                !HasActiveRadialCamera(scene))
            {
                return CreateReport(
                    scene,
                    OmniLightProbeSpaceStatus.NotApplicable,
                    null,
                    affected,
                    default,
                    false,
                    default,
                    false,
                    default,
                    false,
                    "Radial CameraとBatchRendererGroupの両方が有効なSceneだけを診断します。",
                    probePositions);
            }

            if (!TryCreateBounds(probePositions, out Bounds probeBounds))
            {
                return CreateReport(
                    scene,
                    OmniLightProbeSpaceStatus.NotApplicable,
                    null,
                    affected,
                    default,
                    false,
                    default,
                    false,
                    default,
                    false,
                    "有限なLight Probe位置がありません。空間不足を推測しません。",
                    probePositions);
            }

            Bounds acceptedProbeBounds = probeBounds;
            float tolerance = Mathf.Max(
                MinimumBoundsTolerance,
                probeBounds.extents.magnitude * RelativeBoundsTolerance);
            acceptedProbeBounds.Expand(tolerance * 2.0f);
            float coverageRadius = ComputeProbeCoverageRadius(
                probePositions,
                tolerance);
            bool hasSeparatedProbeRegions = HasSeparatedProbeRegions(
                probePositions,
                coverageRadius);

            var missingSpaceRenderers = new List<MeshRenderer>();
            var currentSamples = new List<Vector3>();
            foreach (GameObject root in scene.GetRootGameObjects())
            {
                foreach (MeshRenderer renderer in
                         root.GetComponentsInChildren<MeshRenderer>(true))
                {
                    if (!IsEligible(renderer) ||
                        renderer.lightProbeUsage == LightProbeUsage.Off ||
                        renderer.probeAnchor != null)
                    {
                        continue;
                    }

                    affected.Add(renderer);
                    if (!RadialLightProbeSampling.TryResolve(
                            renderer,
                            renderer.localToWorldMatrix,
                            out Vector3 samplePosition,
                            out string sampleReason))
                    {
                        return CreateReport(
                            scene,
                            OmniLightProbeSpaceStatus.ContractViolation,
                            null,
                            affected,
                            probeBounds,
                            true,
                            default,
                            false,
                            default,
                            false,
                            $"{GetHierarchyPath(renderer.transform)}: {sampleReason}",
                            probePositions);
                    }

                    if (renderer.GetComponentInParent<OmniLightProbeSpace>() != null)
                    {
                        continue;
                    }

                    missingSpaceRenderers.Add(renderer);
                    currentSamples.Add(samplePosition);
                }
            }

            if (affected.Count == 0)
            {
                return CreateReport(
                    scene,
                    OmniLightProbeSpaceStatus.NotApplicable,
                    null,
                    affected,
                    probeBounds,
                    true,
                    default,
                    false,
                    default,
                    false,
                    "Light Probe補間を使用するScene BRG Rendererがありません。",
                    probePositions);
            }

            if (missingSpaceRenderers.Count == 0 ||
                AllCovered(
                    currentSamples,
                    acceptedProbeBounds,
                    probePositions,
                    coverageRadius))
            {
                TryCreateBounds(currentSamples, out Bounds currentBounds);
                return CreateReport(
                    scene,
                    OmniLightProbeSpaceStatus.Valid,
                    null,
                    affected,
                    probeBounds,
                    true,
                    currentBounds,
                    currentSamples.Count > 0,
                    default,
                    false,
                    missingSpaceRenderers.Count == 0
                        ? "既存のLight Probe空間対応が有限なsample位置を返します。"
                        : "現在のBRG sample位置は焼成済みProbe範囲内です。",
                    probePositions);
            }

            Transform candidateRoot = null;
            bool uniqueTopLevelRoot = true;
            bool everyCurrentSampleOutside = true;
            bool everyRepairedSampleInside = true;
            var repairedSamples = new List<Vector3>(currentSamples.Count);
            for (int index = 0; index < missingSpaceRenderers.Count; index++)
            {
                MeshRenderer renderer = missingSpaceRenderers[index];
                Transform root = renderer.transform.root;
                if (root == null || root.parent != null || root.gameObject.scene != scene)
                {
                    uniqueTopLevelRoot = false;
                    break;
                }

                if (candidateRoot == null)
                {
                    candidateRoot = root;
                }
                else if (!ReferenceEquals(candidateRoot, root))
                {
                    uniqueTopLevelRoot = false;
                    break;
                }

                Vector3 current = currentSamples[index];
                everyCurrentSampleOutside &= !IsCovered(
                    current,
                    acceptedProbeBounds,
                    probePositions,
                    coverageRadius);
                Vector3 repaired = root.InverseTransformPoint(current);
                repairedSamples.Add(repaired);
                everyRepairedSampleInside &=
                    IsCovered(
                        repaired,
                        acceptedProbeBounds,
                        probePositions,
                        coverageRadius);
            }

            TryCreateBounds(currentSamples, out Bounds currentSampleBounds);
            TryCreateBounds(repairedSamples, out Bounds repairedSampleBounds);
            if (uniqueTopLevelRoot && candidateRoot != null &&
                everyCurrentSampleOutside && everyRepairedSampleInside &&
                repairedSamples.Count == currentSamples.Count &&
                !hasSeparatedProbeRegions)
            {
                return CreateReport(
                    scene,
                    OmniLightProbeSpaceStatus.MissingFixable,
                    candidateRoot,
                    missingSpaceRenderers,
                    probeBounds,
                    true,
                    currentSampleBounds,
                    true,
                    repairedSampleBounds,
                    true,
                    "単一の表示RootをUnityワールド原点の焼成空間へ戻すと、" +
                    "すべてのBRG sampleがProbe範囲内へ入ります。",
                    probePositions);
            }

            return CreateReport(
                scene,
                OmniLightProbeSpaceStatus.MissingAmbiguous,
                null,
                missingSpaceRenderers,
                probeBounds,
                true,
                currentSampleBounds,
                true,
                repairedSampleBounds,
                repairedSamples.Count > 0,
                (hasSeparatedProbeRegions
                    ? "複数の離れたLight Probe領域があるため、自動追加先を一意に証明できません。"
                    : "Light Probe空間の不一致候補がありますが、単一の安全な表示Rootを証明できません。") +
                "自動追加せず、焼成空間と表示Rootを確認してください。",
                probePositions);
        }

        private static OmniLightProbeSpaceValidationReport CreateReport(
            Scene scene,
            OmniLightProbeSpaceStatus status,
            Transform candidateRoot,
            List<MeshRenderer> affectedRenderers,
            Bounds probeBounds,
            bool hasProbeBounds,
            Bounds currentSampleBounds,
            bool hasCurrentSampleBounds,
            Bounds repairedSampleBounds,
            bool hasRepairedSampleBounds,
            string reason,
            IReadOnlyList<Vector3> probePositions)
        {
            affectedRenderers.Sort(
                (left, right) => GetEntityKey(left).CompareTo(GetEntityKey(right)));
            string fingerprint = BuildFingerprint(
                scene,
                status,
                candidateRoot,
                affectedRenderers,
                probeBounds,
                hasProbeBounds,
                currentSampleBounds,
                hasCurrentSampleBounds,
                repairedSampleBounds,
                hasRepairedSampleBounds,
                probePositions);
            return new OmniLightProbeSpaceValidationReport(
                scene,
                status,
                candidateRoot,
                affectedRenderers.ToArray(),
                probeBounds,
                hasProbeBounds,
                currentSampleBounds,
                hasCurrentSampleBounds,
                repairedSampleBounds,
                hasRepairedSampleBounds,
                reason,
                fingerprint);
        }

        private static bool HasActiveRadialCamera(Scene scene)
        {
            foreach (GameObject root in scene.GetRootGameObjects())
            {
                foreach (RadialCamera radialCamera in
                         root.GetComponentsInChildren<RadialCamera>(true))
                {
                    if (radialCamera != null && radialCamera.isActiveAndEnabled)
                    {
                        return true;
                    }
                }
            }
            return false;
        }

        private static bool IsEligible(MeshRenderer renderer)
        {
            if (RadialSceneBrgEditorIntegration.IsDirectDrawRendererForEditor(renderer)) return false;
            if (renderer == null || renderer.gameObject == null ||
                EditorUtility.IsPersistent(renderer) ||
                !renderer.gameObject.scene.IsValid() ||
                !renderer.gameObject.scene.isLoaded ||
                EditorSceneManager.IsPreviewScene(renderer.gameObject.scene) ||
                RadialBatchRendererRegistry.IsExplicitlyUnregistered(renderer))
            {
                return false;
            }

            bool explicitlyRegistered =
                RadialBatchRendererRegistry.TryGetValues(renderer, out _);
            if (!explicitlyRegistered &&
                (!RadialSceneBatchRendererExclusion.HasAutomaticDrawMaterial(renderer) ||
                 RadialSceneBatchRendererExclusion.IsExcluded(renderer)))
            {
                return false;
            }

            MeshFilter filter = renderer.GetComponent<MeshFilter>();
            if (filter == null || filter.sharedMesh == null ||
                filter.sharedMesh.subMeshCount <= 0)
            {
                // Backendがresidentを作らない遅延Meshへ、Light Probe sample不足を警告しません。
                return false;
            }

            for (Transform current = renderer.transform;
                 current != null;
                 current = current.parent)
            {
                HideFlags flags = current.hideFlags | current.gameObject.hideFlags;
                if ((flags &
                     (HideFlags.DontSaveInEditor | HideFlags.HideAndDontSave)) != 0)
                {
                    return false;
                }
            }
            return true;
        }

        private static bool TryCreateBounds(
            IReadOnlyList<Vector3> positions,
            out Bounds bounds)
        {
            bounds = default;
            bool initialized = false;
            if (positions == null)
            {
                return false;
            }

            for (int index = 0; index < positions.Count; index++)
            {
                Vector3 position = positions[index];
                if (!IsFinite(position))
                {
                    continue;
                }

                if (!initialized)
                {
                    bounds = new Bounds(position, Vector3.zero);
                    initialized = true;
                }
                else
                {
                    bounds.Encapsulate(position);
                }
            }
            return initialized;
        }

        private static bool AllCovered(
            IReadOnlyList<Vector3> positions,
            Bounds bounds,
            IReadOnlyList<Vector3> probePositions,
            float coverageRadius)
        {
            if (positions == null || positions.Count == 0)
            {
                return false;
            }
            for (int index = 0; index < positions.Count; index++)
            {
                if (!IsCovered(
                        positions[index],
                        bounds,
                        probePositions,
                        coverageRadius))
                {
                    return false;
                }
            }
            return true;
        }

        private static bool IsCovered(
            Vector3 position,
            Bounds bounds,
            IReadOnlyList<Vector3> probePositions,
            float coverageRadius)
        {
            if (!IsFinite(position) || !bounds.Contains(position) ||
                probePositions == null || probePositions.Count == 0)
            {
                return false;
            }

            float radiusSquared = coverageRadius * coverageRadius;
            for (int index = 0; index < probePositions.Count; index++)
            {
                Vector3 probe = probePositions[index];
                if (IsFinite(probe) &&
                    (probe - position).sqrMagnitude <= radiusSquared)
                {
                    return true;
                }
            }
            return false;
        }

        private static float ComputeProbeCoverageRadius(
            IReadOnlyList<Vector3> probePositions,
            float minimumRadius)
        {
            List<Vector3> samples = CreateProbeSamples(probePositions);
            if (samples.Count < 2)
            {
                return minimumRadius;
            }

            var nearestDistances = new List<float>(samples.Count);
            for (int first = 0; first < samples.Count; first++)
            {
                float nearestSquared = float.PositiveInfinity;
                for (int second = 0; second < samples.Count; second++)
                {
                    if (first == second)
                    {
                        continue;
                    }
                    float distanceSquared =
                        (samples[first] - samples[second]).sqrMagnitude;
                    if (distanceSquared > 1e-12f &&
                        distanceSquared < nearestSquared)
                    {
                        nearestSquared = distanceSquared;
                    }
                }
                if (float.IsFinite(nearestSquared))
                {
                    nearestDistances.Add(Mathf.Sqrt(nearestSquared));
                }
            }

            if (nearestDistances.Count == 0)
            {
                return minimumRadius;
            }
            nearestDistances.Sort();
            int percentile75 = Mathf.Min(
                nearestDistances.Count - 1,
                Mathf.FloorToInt(nearestDistances.Count * 0.75f));
            return Mathf.Max(
                minimumRadius,
                nearestDistances[percentile75] * 4.0f);
        }

        private static bool HasSeparatedProbeRegions(
            IReadOnlyList<Vector3> probePositions,
            float connectionRadius)
        {
            List<Vector3> samples = CreateProbeSamples(probePositions);
            if (samples.Count < 2)
            {
                return false;
            }

            float radiusSquared = connectionRadius * connectionRadius;
            var visited = new bool[samples.Count];
            var queue = new Queue<int>();
            visited[0] = true;
            queue.Enqueue(0);
            int visitedCount = 1;
            while (queue.Count > 0)
            {
                int first = queue.Dequeue();
                for (int second = 0; second < samples.Count; second++)
                {
                    if (visited[second] ||
                        (samples[first] - samples[second]).sqrMagnitude > radiusSquared)
                    {
                        continue;
                    }
                    visited[second] = true;
                    visitedCount++;
                    queue.Enqueue(second);
                }
            }
            return visitedCount != samples.Count;
        }

        private static List<Vector3> CreateProbeSamples(
            IReadOnlyList<Vector3> probePositions)
        {
            const int maximumSamples = 256;
            var finite = new List<Vector3>();
            if (probePositions == null)
            {
                return finite;
            }

            int stride = Mathf.Max(
                1,
                Mathf.CeilToInt(probePositions.Count / (float)maximumSamples));
            for (int index = 0; index < probePositions.Count; index += stride)
            {
                if (IsFinite(probePositions[index]))
                {
                    finite.Add(probePositions[index]);
                }
            }
            return finite;
        }

        private static bool IsFinite(Vector3 value) =>
            float.IsFinite(value.x) &&
            float.IsFinite(value.y) &&
            float.IsFinite(value.z);

        private static string BuildFingerprint(
            Scene scene,
            OmniLightProbeSpaceStatus status,
            Transform candidateRoot,
            IReadOnlyList<MeshRenderer> renderers,
            Bounds probeBounds,
            bool hasProbeBounds,
            Bounds currentBounds,
            bool hasCurrentBounds,
            Bounds repairedBounds,
            bool hasRepairedBounds,
            IReadOnlyList<Vector3> probePositions)
        {
            var builder = new StringBuilder(256);
            builder.Append(scene.handle.GetRawData()).Append('|')
                .Append(scene.path).Append('|')
                .Append((int)status).Append('|')
                .Append(GetEntityKey(candidateRoot));
            AppendBounds(builder, probeBounds, hasProbeBounds);
            AppendBounds(builder, currentBounds, hasCurrentBounds);
            AppendBounds(builder, repairedBounds, hasRepairedBounds);
            AppendVectorSequenceFingerprint(builder, "probes", probePositions);
            for (int index = 0; index < renderers.Count; index++)
            {
                MeshRenderer renderer = renderers[index];
                builder.Append('|').Append(GetEntityKey(renderer));
                if (RadialLightProbeSampling.TryResolve(
                        renderer,
                        renderer.localToWorldMatrix,
                        out Vector3 samplePosition,
                        out _))
                {
                    AppendVectorFingerprint(builder, samplePosition);
                }
                else
                {
                    builder.Append(":unresolved");
                    Matrix4x4 matrix = renderer.localToWorldMatrix;
                    for (int row = 0; row < 4; row++)
                    {
                        for (int column = 0; column < 4; column++)
                        {
                            AppendFloatBits(builder, matrix[row, column]);
                        }
                    }
                }
            }
            return builder.ToString();
        }

        private static void AppendVectorSequenceFingerprint(
            StringBuilder builder,
            string label,
            IReadOnlyList<Vector3> positions)
        {
            const ulong offsetBasis = 14695981039346656037UL;
            const ulong prime = 1099511628211UL;
            ulong hash = offsetBasis;
            int count = positions?.Count ?? 0;
            for (int index = 0; index < count; index++)
            {
                Vector3 position = positions[index];
                hash ^= unchecked((uint)BitConverter.SingleToInt32Bits(position.x));
                hash *= prime;
                hash ^= unchecked((uint)BitConverter.SingleToInt32Bits(position.y));
                hash *= prime;
                hash ^= unchecked((uint)BitConverter.SingleToInt32Bits(position.z));
                hash *= prime;
            }

            builder.Append('|').Append(label).Append('=').Append(count).Append(':')
                .Append(hash.ToString("X16", CultureInfo.InvariantCulture));
        }

        private static void AppendVectorFingerprint(
            StringBuilder builder,
            Vector3 value)
        {
            builder.Append(':');
            AppendFloatBits(builder, value.x);
            AppendFloatBits(builder, value.y);
            AppendFloatBits(builder, value.z);
        }

        private static void AppendFloatBits(StringBuilder builder, float value)
        {
            builder.Append(unchecked((uint)BitConverter.SingleToInt32Bits(value))
                .ToString("X8", CultureInfo.InvariantCulture));
        }

        private static ulong GetEntityKey(UnityEngine.Object value) =>
            value != null ? EntityId.ToULong(value.GetEntityId()) : 0UL;

        private static void AppendBounds(
            StringBuilder builder,
            Bounds bounds,
            bool available)
        {
            if (!available)
            {
                builder.Append("|-");
                return;
            }
            Vector3 center = bounds.center;
            Vector3 size = bounds.size;
            builder.Append('|')
                .Append(center.x.ToString("R", CultureInfo.InvariantCulture)).Append(',')
                .Append(center.y.ToString("R", CultureInfo.InvariantCulture)).Append(',')
                .Append(center.z.ToString("R", CultureInfo.InvariantCulture)).Append(':')
                .Append(size.x.ToString("R", CultureInfo.InvariantCulture)).Append(',')
                .Append(size.y.ToString("R", CultureInfo.InvariantCulture)).Append(',')
                .Append(size.z.ToString("R", CultureInfo.InvariantCulture));
        }

        private static string GetHierarchyPath(Transform transform)
        {
            string path = transform != null ? transform.name : "<null>";
            for (Transform current = transform != null ? transform.parent : null;
                 current != null;
                 current = current.parent)
            {
                path = current.name + "/" + path;
            }
            return path;
        }
    }

    /// <summary>
    /// 診断直後の同一fingerprintだけを修復し、Sceneへ明示契約をUndo可能に追加します。
    /// </summary>
    internal static class OmniLightProbeSpaceRepair
    {
        /// <summary>現在のProbeデータで再検証してから、原点焼成空間の契約を追加します。</summary>
        internal static bool TryRepair(
            OmniLightProbeSpaceValidationReport report,
            out string reason)
        {
            Vector3[] positions = LightmapSettings.lightProbes != null
                ? LightmapSettings.lightProbes.positions
                : Array.Empty<Vector3>();
            return TryRepair(report, positions, out reason);
        }

        /// <summary>テスト用Probe位置で、製品と同じ再検証・Undo修復を実行します。</summary>
        internal static bool TryRepairForTests(
            OmniLightProbeSpaceValidationReport report,
            IReadOnlyList<Vector3> probePositions,
            out string reason) =>
            TryRepair(report, probePositions, out reason);

        private static bool TryRepair(
            OmniLightProbeSpaceValidationReport report,
            IReadOnlyList<Vector3> probePositions,
            out string reason)
        {
            reason = string.Empty;
            if (report == null || !report.IsFixable ||
                !report.Scene.IsValid() || !report.Scene.isLoaded)
            {
                reason = "現在の診断結果は自動修復できません。";
                return false;
            }

            OmniLightProbeSpaceValidationReport current =
                OmniLightProbeSpaceValidator.AnalyzeSceneForTests(
                    report.Scene,
                    probePositions);
            if (!current.IsFixable ||
                current.CandidateRoot != report.CandidateRoot ||
                !string.Equals(
                    current.Fingerprint,
                    report.Fingerprint,
                    StringComparison.Ordinal))
            {
                reason = "診断後にSceneまたはProbe状態が変わりました。再検証してください。";
                return false;
            }

            Transform root = current.CandidateRoot;
            Undo.IncrementCurrentGroup();
            int undoGroup = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName("Add Omni Light Probe Space");
            try
            {
                if (!OmniLightProbeSpaceAuthoring.TryEnsureContract(
                        root.gameObject,
                        null,
                        true,
                        out bool changed,
                        out reason) ||
                    !changed)
                {
                    if (string.IsNullOrEmpty(reason))
                    {
                        reason = "Light Probe空間の修復対象が診断結果と一致しません。";
                    }
                    Undo.RevertAllDownToGroup(undoGroup);
                    return false;
                }

                Undo.CollapseUndoOperations(undoGroup);
                return true;
            }
            catch (Exception exception)
            {
                Undo.RevertAllDownToGroup(undoGroup);
                reason = "Light Probe空間の追加に失敗しました: " + exception.Message;
                return false;
            }
        }
    }
}
