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
    /// Radial ワープのカメラ非依存な静的データ（<see cref="RadialBakeData"/>）を生成する
    /// Editor ツールです。運用感は Unity の Lightmap ベイクに準じます
    /// （明示実行 → ディスクへアセット保存 → シーン/ワープ設定の変更で再ベイクが要る）。
    /// <para>
    /// ここでベイクするのはカメラ非依存の静的な材料だけです。ワープ後の座標そのものは
    /// 保存しません（カメラは毎フレーム動くため、保存してもカメラが動いた瞬間に無効になります）。
    /// </para>
    /// </summary>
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

    public static class RadialBaker
    {
        /// <summary>遠景分類の閾値係数k。MinDistance &gt; k * characteristicScale を FarField とみなします。</summary>
        public const float DefaultFarFieldFactor = 10f;

        /// <summary>遠景キャッシュの許容角度誤差ε（ラジアン）。既定値は60°FOV/1080p相当の画素サイズ目安です。</summary>
        public const float DefaultAngularTolerance = 1.0e-3f;

        /// <summary>遠景グループ化の空間的近接半径（ワールド単位）。</summary>
        public const float DefaultFarFieldGroupingRadius = 100f;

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
        public static RadialBakeData BakeScene(Scene scene, Bounds? cameraRegion = null)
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

            Bounds region = cameraRegion ?? ComputeSceneRegion(renderers);

            RadialBakeEntry[] entries = BuildEntries(renderers, settings, region);
            RadialFarFieldGroup[] groups =
                BuildFarFieldGroups(entries, DefaultFarFieldGroupingRadius, DefaultAngularTolerance);

            string sceneGuid = AssetDatabase.AssetPathToGUID(scene.path);
            string contentHash = ComputeSceneContentHash(renderers);

            RadialBakeData data = LoadOrCreateBakeAsset(scene);
            data.SetData(sceneGuid, settings, region, contentHash, entries, groups);
            EditorUtility.SetDirty(data);

            EnsureBinding(scene, data, renderers);

            RadialBakeRegistry registry = RadialBakeRegistry.GetOrCreateForEditor();
            registry.SetData(sceneGuid, data);
            EditorUtility.SetDirty(registry);

            AssetDatabase.SaveAssets();
            return data;
        }

        // ── エントリ構築 ──────────────────────────────────

        private static RadialBakeEntry[] BuildEntries(
            List<Renderer> renderers, RadialSettings settings, Bounds region)
        {
            float characteristicScale = Mathf.Max((float)settings.LinearRadius, (float)settings.RadialScale);
            float farFieldThreshold = DefaultFarFieldFactor * characteristicScale;
            float identityRadius = (float)settings.IdentityRadius;

            var entries = new RadialBakeEntry[renderers.Count];
            for (int i = 0; i < renderers.Count; i++)
            {
                Renderer r = renderers[i];
                Bounds b = r.bounds;
                float radius = b.extents.magnitude;

                RadialDistanceBounds.GetRangeFromRegion(region, b.center, radius, out float dMin, out float dMax);

                RadialBakeTier tier;
                if (dMin <= identityRadius)
                    tier = RadialBakeTier.NearField;
                else if (dMin <= farFieldThreshold)
                    tier = RadialBakeTier.MidField;
                else
                    tier = RadialBakeTier.FarField;

                float boxProjectionError = 0f;
                if (settings.TryMapDistance(dMax, out double mappedMax))
                    boxProjectionError = Mathf.Abs((float)mappedMax - dMax);

                entries[i] = new RadialBakeEntry
                {
                    CenterWS = b.center,
                    Radius = radius,
                    MinDistanceFromRegion = dMin,
                    MaxDistanceFromRegion = dMax,
                    Tier = tier,
                    IsStatic = r.gameObject.isStatic,
                    BoxProjectionError = boxProjectionError,
                    FarFieldGroup = -1,
                };
            }

            return entries;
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

        private static Bounds ComputeSceneRegion(List<Renderer> renderers)
        {
            if (renderers.Count == 0)
                return new Bounds(Vector3.zero, Vector3.one);

            Bounds region = renderers[0].bounds;
            for (int i = 1; i < renderers.Count; i++)
                region.Encapsulate(renderers[i].bounds);
            return region;
        }

        // ── 遠景グルーピング ──────────────────────────────

        /// <summary>
        /// FarField かつ静的な Entry を、中心座標の近接（貪欲法）でグループ化します。
        /// 空間分割構造を使わない単純な O(n^2) 法ですが、「常に遠い背景」は通常シーン内の
        /// ごく一部にしか該当しないため、実用上はこれで十分です。
        /// </summary>
        private static RadialFarFieldGroup[] BuildFarFieldGroups(
            RadialBakeEntry[] entries, float groupingRadius, float angularTolerance)
        {
            var candidateIndices = new List<int>();
            for (int i = 0; i < entries.Length; i++)
            {
                if (entries[i].Tier == RadialBakeTier.FarField && entries[i].IsStatic)
                    candidateIndices.Add(i);
            }

            var groups = new List<RadialFarFieldGroup>();
            var assigned = new bool[candidateIndices.Count];

            for (int i = 0; i < candidateIndices.Count; i++)
            {
                if (assigned[i])
                    continue;

                var memberEntryIndices = new List<int> { candidateIndices[i] };
                assigned[i] = true;
                Vector3 seedCenter = entries[candidateIndices[i]].CenterWS;

                for (int j = i + 1; j < candidateIndices.Count; j++)
                {
                    if (assigned[j])
                        continue;

                    if (Vector3.Distance(seedCenter, entries[candidateIndices[j]].CenterWS) <= groupingRadius)
                    {
                        memberEntryIndices.Add(candidateIndices[j]);
                        assigned[j] = true;
                    }
                }

                Vector3 sum = Vector3.zero;
                float minDistance = float.MaxValue;
                foreach (int entryIndex in memberEntryIndices)
                {
                    sum += entries[entryIndex].CenterWS;
                    minDistance = Mathf.Min(minDistance, entries[entryIndex].MinDistanceFromRegion);
                    entries[entryIndex].FarFieldGroup = groups.Count;
                }

                groups.Add(new RadialFarFieldGroup
                {
                    CenterWS = sum / memberEntryIndices.Count,
                    MinDistance = minDistance,
                    InvalidationRadius = Mathf.Max(0.01f, angularTolerance * minDistance),
                    EntryIndices = memberEntryIndices.ToArray(),
                });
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
        /// シーン内容の陳腐化検出用ハッシュです。Renderer の階層パス・位置・スケール・静的フラグ・
        /// メッシュ名を、階層パスで安定ソートした順に連結して計算します
        /// （FindObjectsByType は順序を保証しないため、ハッシュ計算前に必ずソートすること）。
        /// <para>
        /// 位置・スケールは <c>transform.position</c>／<c>lossyScale</c>（親階層を辿った行列合成の
        /// 結果）を使います。合成の浮動小数点演算順序はシーンのシリアライズ/デシリアライズを挟むと
        /// 変わり得るため、"R"（完全精度）で文字列化すると最下位ビットだけ違う値が別内容として
        /// 検出され、ベイク直後に保存→再読込しただけで「内容が変更された」と誤検知していました。
        /// "G6"（有効数字6桁、float32の有効桁数7より一段粗い）に丸めることで、この種の丸め誤差を
        /// 吸収しつつ、意味のある移動・変形は引き続き検出します。
        /// </para>
        /// </summary>
        private static string ComputeSceneContentHash(List<Renderer> renderers)
        {
            var sb = new StringBuilder();
            sb.Append(renderers.Count).Append('|');
            foreach (Renderer r in renderers)
            {
                sb.Append(GetHierarchyPath(r.transform)).Append(';');
                Vector3 p = r.transform.position;
                sb.Append(p.x.ToString("G6")).Append(',').Append(p.y.ToString("G6")).Append(',')
                    .Append(p.z.ToString("G6")).Append(';');
                Vector3 s = r.transform.lossyScale;
                sb.Append(s.x.ToString("G6")).Append(',').Append(s.y.ToString("G6")).Append(',')
                    .Append(s.z.ToString("G6")).Append(';');
                sb.Append(r.gameObject.isStatic).Append(';');
                MeshFilter mf = r.GetComponent<MeshFilter>();
                Mesh mesh = mf != null ? mf.sharedMesh : null;
                sb.Append(mesh != null ? mesh.name : "none").Append('|');
            }
            return Hash128.Compute(sb.ToString()).ToString();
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
            RadialBakeBinding binding = null;
            foreach (GameObject root in scene.GetRootGameObjects())
            {
                binding = root.GetComponentInChildren<RadialBakeBinding>(true);
                if (binding != null)
                    break;
            }

            if (binding == null)
            {
                var host = new GameObject("RadialBakeBinding");
                SceneManager.MoveGameObjectToScene(host, scene);
                binding = host.AddComponent<RadialBakeBinding>();
            }

            binding.SetData(data, renderers.ToArray());
            EditorUtility.SetDirty(binding);
            EditorSceneManager.MarkSceneDirty(scene);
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
