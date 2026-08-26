using System.Collections.Generic;
using Omni.Bake;
using Omni.Core;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Omni
{
    /// <summary>
    /// 遠景（<see cref="RadialBakeEntry.FarFieldGroup"/> が割り当てられた静的Renderer群）の
    /// ワープパラメータMPB更新を、カメラが十分動くまで省略するキャッシュです。
    /// <para>
    /// ThresholdLinearLog で <c>d &gt;&gt; R</c> のとき <c>mapped(d) = R + S・log2(d/R)</c> であり、
    /// カメラが δ 動いたときの写像距離の変化は概ね <c>S・δ/(d・ln2)</c>、角度の変化は概ね <c>δ/d</c> です。
    /// 十分遠い対象ではワープ後の描画はカメラ移動に対してほぼ不変になるため、<c>RadialBaker</c> が
    /// ベイク時に許容角度誤差εから求めた無効化半径
    /// <c>δmax = ε・dMin</c>（<see cref="RadialFarFieldGroup.InvalidationDistance"/>）の範囲内であれば、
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
            public LogicalPosition3 CachedCameraPosition;
            public bool HasCachedPosition;

            /// <summary>
            /// 前回書き込んだときのカメラ（＝描画中カメラ。基準カメラ／ドライバではありません）。
            /// カメラが変われば配布する中心も変わります。
            /// 比較は <see cref="object.ReferenceEquals"/> で行い、Unity の <c>==</c> 多重定義
            /// （破棄済みを null 扱いにする）には依存しません。破棄済みなら別物として
            /// 再計算されるだけで、判定として正しいためです。
            /// </summary>
            public Camera CachedCamera;

            /// <summary>
            /// 前回書き込んだときのドライバ（基準カメラ）。<see cref="CachedCamera"/>だけでは
            /// 「描画中カメラ」の同一性しか分からず、基準カメラを切り替えても描画中カメラ
            /// （例: Scene Viewカメラ自身）は変わらないケースを見逃します。新しい基準カメラの
            /// カーブ設定が偶然前回と一致し、位置も無効化半径以内だと、基準カメラが変わった
            /// のに古いMPB値のまま固まってしまうため、これも比較対象に含めます。
            /// </summary>
            public RadialCamera CachedDriver;

            /// <summary>
            /// 前回書き込んだときのカーブ形状（<c>S / Mode / R / Log2ViewScale</c>）の指紋です。
            /// <para>
            /// これが無いと、カメラ位置が δmax 以内である限り<b>カーブを変えても遠景に届きません</b>。
            /// ワープ一時停止へ切り替えた瞬間に遠景だけワープしたまま残り、Terrain は
            /// キャッシュを参照しないので同時に恒等へ落ちて、画面が割れます。δmax は
            /// 遠景ほど巨大なので「そのうち直る」も期待できません。
            /// </para>
            /// </summary>
            public int CachedCurveKey;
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
        /// <param name="camera">描画中のカメラ。</param>
        /// <param name="driver">
        /// ワープ中心を提供している基準カメラ（<see cref="RadialWarpSource.Driver"/>）。
        /// 描画中カメラ（<paramref name="camera"/>）が同じでも基準カメラが切り替わることは
        /// あるため（例: Scene View で基準カメラを切り替える）、別途キーに含めます。
        /// </param>
        /// <param name="curveKey">
        /// ワープカーブ形状の指紋（<see cref="MakeCurveKey"/>）。位置以外のパラメータが
        /// 変わったことを検出するために要ります。
        /// </param>
        public static bool ShouldSkipUpdate(
            Renderer renderer,
            in LogicalPosition3 cameraPosition,
            Camera camera,
            RadialCamera driver,
            int curveKey)
        {
            if (renderer == null)
                return false;

            Scene scene = renderer.gameObject.scene;
            EnsureIndex(scene);

            if (!s_RendererToGroup.TryGetValue(scene, out Dictionary<Renderer, int> map) ||
                !map.TryGetValue(renderer, out int groupIndex) ||
                !s_GroupStates.TryGetValue(scene, out GroupState[] states) ||
                !s_SceneGroups.TryGetValue(scene, out RadialFarFieldGroup[] groups) ||
                groupIndex < 0 || groupIndex >= states.Length || groupIndex >= groups.Length ||
                !groups[groupIndex].TryGetLogicalInvalidationDistance(
                    out LogicalScalar invalidationDistance))
            {
                // データ欠落・旧asset・距離復元失敗は更新を省略しない（fail-open）。
                return false;
            }

            GroupState state = states[groupIndex];

            // 「位置が δmax 以内」だけでは足りません。カメラが替わった場合
            // （Game ↔ SceneView が δmax 以内にいると SceneView が Game カメラの中心で
            // 描画される）や、基準カメラ・カーブを変えた場合に取りこぼします。
            if (state.HasCachedPosition &&
                ReferenceEquals(state.CachedCamera, camera) &&
                ReferenceEquals(state.CachedDriver, driver) &&
                state.CachedCurveKey == curveKey)
            {
                if (!LogicalPosition3.TryDifference(
                        cameraPosition, state.CachedCameraPosition,
                        out LogicalVector3 movement) ||
                    !LogicalVector3.TryLength(movement, out LogicalScalar moved))
                {
                    // overflow等では既存値を更新せず、今フレームも次フレームも再配布する。
                    return false;
                }

                if (moved <= invalidationDistance)
                    return true; // 同一カメラ・同一基準カメラ・同一カーブ・Logical無効化距離内
            }

            states[groupIndex] = new GroupState
            {
                CachedCameraPosition = cameraPosition,
                HasCachedPosition = true,
                CachedCamera = camera,
                CachedDriver = driver,
                CachedCurveKey = curveKey,
            };
            return false; // 条件を満たさない（または初回） → 今フレームは再計算する
        }

        /// <summary>
        /// カーブ形状の指紋を作ります。位置（CameraPos / PrevCameraPos）は含めません
        /// —— 位置は無効化半径の判定が担当し、毎フレーム変わる PrevCameraPos を
        /// 含めるとキャッシュが常に無効になって存在意義が消えるためです。
        /// </summary>
        public static int MakeCurveKey(
            float radialScale, float mode, float linearRadius, float log2ViewScale)
        {
            unchecked
            {
                int h = 17;
                h = h * 31 + radialScale.GetHashCode();
                h = h * 31 + mode.GetHashCode();
                h = h * 31 + linearRadius.GetHashCode();
                h = h * 31 + log2ViewScale.GetHashCode();
                return h;
            }
        }

        /// <summary>
        /// 索引は保持したままキャッシュ済みの値だけを捨てます（<see cref="ClearAll"/> と違い
        /// ベイクの逆引きを作り直しません）。ワープ一時停止の切り替えなど、
        /// 「次フレームに必ず全 Renderer へ配布し直したい」ときに使います。
        /// </summary>
        public static void InvalidateAll()
        {
            foreach (GroupState[] states in s_GroupStates.Values)
            {
                for (int i = 0; i < states.Length; i++)
                    states[i].HasCachedPosition = false;
            }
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
                if (groupIndex < 0 || groupIndex >= groups.Length ||
                    !groups[groupIndex].TryGetLogicalInvalidationDistance(out LogicalScalar _))
                {
                    continue;
                }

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
