using System.Collections.Generic;
using Omni.Bake;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace ScaleSpace.Render
{
    /// <summary>
    /// 遠景（<see cref="RadialBakeEntry.FarFieldGroup"/> が割り当てられた静的Renderer群）の
    /// ワープパラメータMPB更新を、カメラが十分動くまで省略するキャッシュです。
    /// <para>
    /// ThresholdLinearLog で <c>d &gt;&gt; R</c> のとき <c>mapped(d) = R + S・log2(d/R)</c> であり、
    /// カメラが δ 動いたときの写像距離の変化は概ね <c>S・δ/(d・ln2)</c>、角度の変化は概ね <c>δ/d</c> です。
    /// 十分遠い対象ではワープ後の描画はカメラ移動に対してほぼ不変になるため、<c>RadialBaker</c> が
    /// ベイク時に許容角度誤差εから求めた無効化半径
    /// <c>δmax = ε・dMin</c>（<see cref="RadialFarFieldGroup.InvalidationRadius"/>）の範囲内であれば、
    /// 前回書き込んだMPB値をそのまま使い回してよいとみなします。
    /// </para>
    /// <para>
    /// <see cref="RadialGlobalRenderSystem"/> が対象Rendererを1つずつ処理する際、このキャッシュへ
    /// 「このRendererは今フレームMPB更新をスキップしてよいか」を問い合わせます。
    /// </para>
    /// </summary>
    public static class RadialFarFieldCache
    {
        private struct GroupState
        {
            public Vector3 CachedCameraPosition;
            public bool HasCachedPosition;
        }

        // シーン単位の「Renderer → 所属FarFieldGroupのインデックス」逆引きです。
        private static readonly Dictionary<Scene, Dictionary<Renderer, int>> s_RendererToGroup = new();
        private static readonly Dictionary<Scene, RadialFarFieldGroup[]> s_SceneGroups = new();
        private static readonly Dictionary<Scene, GroupState[]> s_GroupStates = new();
        private static readonly HashSet<Scene> s_IndexedScenes = new();

        /// <summary>
        /// このRendererについて、今フレームの _RadialGlobal_* MPB更新を省略してよいか判定します。
        /// 無効化半径を超えて動いていた場合は、この呼び出し自体がキャッシュ位置を更新します
        /// （＝「再計算した」ことになり、以後 δmax 以内は再びスキップ対象になります）。
        /// </summary>
        public static bool ShouldSkipUpdate(Renderer renderer, Vector3 cameraPosition)
        {
            if (renderer == null)
                return false;

            Scene scene = renderer.gameObject.scene;
            EnsureIndex(scene);

            if (!s_RendererToGroup.TryGetValue(scene, out Dictionary<Renderer, int> map) ||
                !map.TryGetValue(renderer, out int groupIndex))
            {
                return false;
            }

            GroupState[] states = s_GroupStates[scene];
            RadialFarFieldGroup[] groups = s_SceneGroups[scene];
            GroupState state = states[groupIndex];

            if (state.HasCachedPosition)
            {
                float moved = Vector3.Distance(state.CachedCameraPosition, cameraPosition);
                if (moved <= groups[groupIndex].InvalidationRadius)
                    return true; // 無効化半径内 → 前回のMPB値のままでよい
            }

            states[groupIndex] = new GroupState
            {
                CachedCameraPosition = cameraPosition,
                HasCachedPosition = true,
            };
            return false; // 無効化半径を超えた（または初回） → 今フレームは再計算する
        }

        /// <summary>シーン変更時などにキャッシュを破棄します。</summary>
        public static void ClearAll()
        {
            s_RendererToGroup.Clear();
            s_SceneGroups.Clear();
            s_GroupStates.Clear();
            s_IndexedScenes.Clear();
        }

        private static void EnsureIndex(Scene scene)
        {
            if (s_IndexedScenes.Contains(scene))
                return;

            s_IndexedScenes.Add(scene);

            if (!RadialBakeLookup.TryFindBinding(scene, out RadialBakeBinding binding))
                return;

            RadialBakeData data = binding.Data;
            RadialBakeEntry[] entries = data.Entries;
            RadialFarFieldGroup[] groups = data.Groups;
            int count = Mathf.Min(entries.Length, binding.RendererCount);

            var map = new Dictionary<Renderer, int>();
            for (int i = 0; i < count; i++)
            {
                int groupIndex = entries[i].FarFieldGroup;
                if (groupIndex < 0 || groupIndex >= groups.Length)
                    continue;

                Renderer renderer = binding.GetRenderer(i);
                if (renderer != null)
                    map[renderer] = groupIndex;
            }

            s_RendererToGroup[scene] = map;
            s_SceneGroups[scene] = groups;
            s_GroupStates[scene] = new GroupState[groups.Length];
        }
    }
}
