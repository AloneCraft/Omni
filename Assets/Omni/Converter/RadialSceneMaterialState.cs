using System;
using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace Omni.Converter
{
    /// <summary>
    /// シーンの「Radial マテリアル適用状態」を<b>シーンの実データから</b>数えた結果です。
    /// <para>
    /// 以前は UI 側の非シリアライズ bool 1 個で適用状態を覚えていたため、
    /// ドメインリロードのたびに「元に戻す」ボタンが押せなくなり、
    /// 同時に一覧も 0 件になって「放射マテリアル」も押せない、という詰みが起きていました。
    /// 状態は毎回シーンから数え直すこと。覚えないのが正解です。
    /// </para>
    /// </summary>
    public struct RadialSceneState
    {
        /// <summary>生成マテリアルを指しているスロット数。</summary>
        public int AppliedSlots;

        /// <summary>そのうち、元マテリアルを解決できたスロット数。</summary>
        public int RevertibleSlots;

        /// <summary>生成物を持つ元マテリアルを指しているスロット数（＝適用できる）。</summary>
        public int ApplicableSlots;

        /// <summary>解決できなかったスロットの説明。</summary>
        public List<string> Unresolved;

        /// <summary>描画中のランタイムインスタンスを掴んだ等、走査が信用できない場合。</summary>
        public bool Unreliable;
    }

    /// <summary>
    /// シーン内の Renderer / Terrain を走査して、適用・復元の可否を判断します。
    /// </summary>
    public static class RadialSceneMaterialState
    {
        /// <summary>
        /// シーンの Renderer を列挙します。
        /// <para>
        /// <b>非アクティブを含めます。</b>既定の <c>FindObjectsByType</c> は非アクティブを除外するため、
        /// 従来は「適用時に非アクティブだった物」が Revert でも漏れ、生成マテリアルを
        /// 持ったまま取り残されていました。
        /// </para>
        /// <para>
        /// <b>Prefab Stage は除外します。</b>Prefab を開いていると走査がその中身も返し、
        /// 書き込むとプレハブアセット本体が書き換わってしまいます。
        /// </para>
        /// </summary>
        public static IEnumerable<Renderer> EnumerateRenderers()
        {
            Renderer[] all = UnityEngine.Object.FindObjectsByType<Renderer>(
                FindObjectsInactive.Include, FindObjectsSortMode.None);

            foreach (Renderer r in all)
            {
                if (r == null) continue;
                if (EditorSceneManager.IsPreviewScene(r.gameObject.scene)) continue;
                yield return r;
            }
        }

        public static IEnumerable<Terrain> EnumerateTerrains()
        {
            Terrain[] all = UnityEngine.Object.FindObjectsByType<Terrain>(
                FindObjectsInactive.Include, FindObjectsSortMode.None);

            foreach (Terrain t in all)
            {
                if (t == null) continue;
                if (EditorSceneManager.IsPreviewScene(t.gameObject.scene)) continue;
                yield return t;
            }
        }

        /// <summary>Prefab Stage が開いているか。開いている間は適用・復元を拒否します。</summary>
        public static bool IsPrefabStageOpen() =>
            UnityEditor.SceneManagement.PrefabStageUtility.GetCurrentPrefabStage() != null;

        /// <summary>シーンの適用状態を数えます。</summary>
        public static RadialSceneState Scan()
        {
            var state = new RadialSceneState { Unresolved = new List<string>() };

            foreach (Renderer r in EnumerateRenderers())
            {
                Material[] mats = r.sharedMaterials;
                if (mats == null) continue;

                for (int i = 0; i < mats.Length; i++)
                    Count(ref state, mats[i], $"{r.name}[{i}]");
            }

            foreach (Terrain t in EnumerateTerrains())
                Count(ref state, t.materialTemplate, $"{t.name}(Terrain)");

            return state;
        }

        private static void Count(ref RadialSceneState state, Material mat, string label)
        {
            if (mat == null) return;

            string path = AssetDatabase.GetAssetPath(mat);

            if (string.IsNullOrEmpty(path))
            {
                // 描画中のランタイムインスタンスを掴んでいます。この状態で書き込むと
                // 非永続オブジェクトの参照がシーンに残るので、走査結果自体を信用しません。
                state.Unreliable = true;
                state.Unresolved.Add($"{label}: アセットではないマテリアル（{mat.name}）");
                return;
            }

            if (RadialSourceResolver.IsGeneratedPath(path))
            {
                state.AppliedSlots++;
                Material source = RadialSourceResolver.ResolveSourceMaterial(mat, out string reason);
                if (source != null) state.RevertibleSlots++;
                else if (reason != null) state.Unresolved.Add($"{label}: {reason}");
                return;
            }

            // 生成物を持っているなら適用できる。
            string omniPath = RadialMaterialConverter.GetOmniMaterialOutputPath(mat);
            if (!string.IsNullOrEmpty(omniPath) &&
                AssetDatabase.LoadAssetAtPath<Material>(omniPath) != null)
            {
                state.ApplicableSlots++;
            }
        }

        // ── 復元 ────────────────────────────────────────────────────

        public struct RevertResult
        {
            public int Renderers;
            public int Terrains;
            public int Slots;
            public List<string> Unresolved;
            public bool Aborted;
            public string AbortReason;
        }

        /// <summary>
        /// シーンのマテリアルを元へ戻します。
        /// </summary>
        /// <param name="dryRun">true なら何も書き込まず、件数と未解決だけを返します。</param>
        public static RevertResult Revert(bool dryRun)
        {
            var result = new RevertResult { Unresolved = new List<string>() };

            if (IsPrefabStageOpen())
            {
                result.Aborted = true;
                result.AbortReason =
                    "Prefab を開いています。閉じてから実行してください" +
                    "（開いたまま実行するとプレハブアセット本体が書き換わります）。";
                return result;
            }

            var renderers = new List<Renderer>(EnumerateRenderers());
            var terrains = new List<Terrain>(EnumerateTerrains());

            // 先に全件を解決してから書き込みます。途中で中断すると半分だけ戻った
            // 状態になり、何が起きたのか分からなくなるためです。
            var plan = new List<(Renderer renderer, Material[] restored)>();

            foreach (Renderer r in renderers)
            {
                Material[] mats = r.sharedMaterials;
                if (mats == null || mats.Length == 0) continue;

                Material[] restored = null;
                for (int i = 0; i < mats.Length; i++)
                {
                    if (mats[i] == null) continue;

                    string path = AssetDatabase.GetAssetPath(mats[i]);
                    if (string.IsNullOrEmpty(path))
                    {
                        // ランタイムインスタンスを掴んでいます。ここへ来た時点で
                        // 描画との排他が壊れているので、スキップではなく全体を中止します。
                        result.Aborted = true;
                        result.AbortReason =
                            $"{r.name} がアセットではないマテリアル（{mats[i].name}）を参照しています。" +
                            "描画中のランタイムインスタンスを掴んでいる可能性があるため中止しました。" +
                            "Scene ビューの再描画が落ち着いてから再実行してください。";
                        return result;
                    }

                    if (!RadialSourceResolver.IsGeneratedPath(path)) continue;

                    Material source =
                        RadialSourceResolver.ResolveSourceMaterial(mats[i], out string reason);
                    if (source == null)
                    {
                        if (reason != null) result.Unresolved.Add($"{r.name}[{i}]: {reason}");
                        continue;
                    }

                    restored ??= (Material[])mats.Clone();
                    restored[i] = source;
                    result.Slots++;
                }

                if (restored != null) plan.Add((r, restored));
            }

            var terrainPlan = new List<(Terrain terrain, Material restored)>();
            foreach (Terrain t in terrains)
            {
                Material mat = t.materialTemplate;
                if (mat == null) continue;

                string path = AssetDatabase.GetAssetPath(mat);
                if (string.IsNullOrEmpty(path) || !RadialSourceResolver.IsGeneratedPath(path))
                    continue;

                Material source = RadialSourceResolver.ResolveSourceMaterial(mat, out string reason);
                if (source == null)
                {
                    if (reason != null) result.Unresolved.Add($"{t.name}(Terrain): {reason}");
                    continue;
                }

                terrainPlan.Add((t, source));
            }

            result.Renderers = plan.Count;
            result.Terrains = terrainPlan.Count;

            if (dryRun) return result;

            int group = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName("Omni: 元のマテリアルへ復元");

            foreach ((Renderer r, Material[] restored) in plan)
            {
                Undo.RecordObject(r, "Omni: 元のマテリアルへ復元");
                r.sharedMaterials = restored;
                EditorUtility.SetDirty(r);
                TryClearPrefabOverride(r);
            }

            foreach ((Terrain t, Material restored) in terrainPlan)
            {
                Undo.RecordObject(t, "Omni: 元のマテリアルへ復元");
                t.materialTemplate = restored;
                EditorUtility.SetDirty(t);
            }

            Undo.CollapseUndoOperations(group);
            return result;
        }

        /// <summary>
        /// 戻した結果がプレハブ既定値と一致するなら、オーバーライドそのものを消します。
        /// <para>
        /// 単に値を書き戻すだけだと「プレハブと同じ値のオーバーライド」が残り続けます。
        /// これが 2026-08-01 の事故と同じ形（プレハブインスタンスに焼き付いた参照）を作ります。
        /// </para>
        /// </summary>
        private static void TryClearPrefabOverride(Renderer renderer)
        {
            if (!PrefabUtility.IsPartOfPrefabInstance(renderer)) return;

            var source = PrefabUtility.GetCorrespondingObjectFromSource(renderer) as Renderer;
            if (source == null) return;

            Material[] mine = renderer.sharedMaterials;
            Material[] theirs = source.sharedMaterials;
            if (mine == null || theirs == null || mine.Length != theirs.Length) return;

            for (int i = 0; i < mine.Length; i++)
                if (mine[i] != theirs[i]) return;

            try
            {
                var so = new SerializedObject(renderer);
                SerializedProperty prop = so.FindProperty("m_Materials");
                if (prop != null)
                    PrefabUtility.RevertPropertyOverride(prop, InteractionMode.AutomatedAction);
            }
            catch (Exception ex)
            {
                Debug.LogWarning(
                    $"[RadialRevert] プレハブオーバーライドの解除に失敗: {renderer.name}\n{ex.Message}",
                    renderer);
                return;
            }

            // RevertPropertyOverride は「プレハブ既定値と同じ状態にする」操作のはずですが、
            // 多段ネストしたプレハブ（内側のプレハブ自身の既定値と、外側のプレハブインスタンス側の
            // オーバーライドが別々の階層に記録されている場合）では、意図せずスロットが空になる
            // ことが確認されている（2026-08-02, RoomScreens_Prefab配下のScreensレンダラー）。
            // 直前に書いた値(mine)と食い違っていたら、見た目のクリーンアップより実データの
            // 正しさを優先し、強制的に書き戻す。
            Material[] after = renderer.sharedMaterials;
            if (!MaterialArraysEqual(mine, after))
            {
                Debug.LogWarning(
                    $"[RadialRevert] プレハブオーバーライド解除でマテリアルが変化したため復元しました: {renderer.name}",
                    renderer);
                renderer.sharedMaterials = mine;
                EditorUtility.SetDirty(renderer);
            }
        }

        private static bool MaterialArraysEqual(Material[] a, Material[] b)
        {
            if (a == null || b == null) return a == b;
            if (a.Length != b.Length) return false;
            for (int i = 0; i < a.Length; i++)
                if (a[i] != b[i]) return false;
            return true;
        }

        /// <summary>復元結果を人間向けの文字列にします。</summary>
        public static string Describe(in RevertResult r)
        {
            var sb = new StringBuilder();
            if (r.Aborted)
            {
                sb.AppendLine("中止しました: " + r.AbortReason);
                return sb.ToString();
            }

            sb.AppendLine($"Renderer {r.Renderers}件 / Terrain {r.Terrains}件 / スロット {r.Slots}件");
            if (r.Unresolved != null && r.Unresolved.Count > 0)
            {
                sb.AppendLine($"解決できないスロット {r.Unresolved.Count}件:");
                for (int i = 0; i < r.Unresolved.Count && i < 20; i++)
                    sb.AppendLine("  " + r.Unresolved[i]);
                if (r.Unresolved.Count > 20)
                    sb.AppendLine($"  … 他 {r.Unresolved.Count - 20} 件");
            }
            return sb.ToString();
        }
    }
}
