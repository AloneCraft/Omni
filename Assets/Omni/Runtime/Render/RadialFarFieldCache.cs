using System.Collections.Generic;
using Omni.Bake;
using Omni.Core;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Omni
{
    /// <summary>
    /// 遠景（<see cref="Omni.Rendering.Radial.BakeEntry.FarFieldGroup"/> が割り当てられた静的Renderer群）の
    /// ワープパラメータMPB更新を、カメラが十分動くまで省略するキャッシュです。
    /// <para>
    /// ThresholdLinearLog で <c>d &gt;&gt; R</c> のとき <c>mapped(d) = R + S・log2(d/R)</c> であり、
    /// カメラが δ 動いたときの写像距離の変化は概ね <c>S・δ/(d・ln2)</c>、角度の変化は概ね <c>δ/d</c> です。
    /// 十分遠い対象ではワープ後の描画はカメラ移動に対してほぼ不変になるため、<c>RadialBaker</c> が
    /// ベイク時に許容角度誤差εから求めた無効化半径
    /// <c>δmax = ε・dMin</c>（<see cref="Omni.Rendering.Radial.FarFieldGroup.InvalidationDistance"/>）の範囲内であれば、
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
            public Omni.Logical.Position3 CachedCameraPosition;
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

            public Omni.Logical.WideInt InvalidationDistanceSquared;

            // 同じグループをRendererごとに照会しても、カメラ移動の二乗比較は一度だけ行う。
            public Omni.Logical.Position3 LastCheckedCameraPosition;
            public bool HasLastCheckedCameraPosition;
            public bool LastCheckWithinInvalidation;

            // グループ更新とRenderer個別の適用済み状態を分離する。
            // PendingRendererCountが残る間は、同じグループの全Rendererへ必ず配布する。
            public int Revision;
            public int PendingRendererCount;
        }

        private struct RendererState
        {
            public int AppliedRevision;
            public Matrix4x4 AppliedLocalToWorld;
            public bool HasAppliedLocalToWorld;
        }

        // シーン単位の「Renderer → 所属FarFieldGroupのインデックス」逆引きです。
        private static readonly Dictionary<Scene, Dictionary<Renderer, int>> s_RendererToGroup = new();
        private static readonly Dictionary<Scene, Omni.Rendering.Radial.FarFieldGroup[]> s_SceneGroups = new();
        private static readonly Dictionary<Scene, GroupState[]> s_GroupStates = new();
        private static readonly Dictionary<Scene, Dictionary<Renderer, RendererState>> s_RendererStates = new();
        private static readonly Dictionary<Scene, int[]> s_GroupMemberCounts = new();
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
            in Omni.Logical.Position3 cameraPosition,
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
                !s_SceneGroups.TryGetValue(scene, out Omni.Rendering.Radial.FarFieldGroup[] groups) ||
                !s_GroupMemberCounts.TryGetValue(scene, out int[] groupMemberCounts) ||
                !s_RendererStates.TryGetValue(scene, out Dictionary<Renderer, RendererState> rendererStates) ||
                groupIndex < 0 || groupIndex >= states.Length || groupIndex >= groups.Length ||
                groupIndex >= groupMemberCounts.Length ||
                !groups[groupIndex].TryGetInvalidationDistance(
                    out Omni.Logical.Scalar invalidationDistance))
            {
                // データ欠落・旧asset・距離復元失敗は更新を省略しない（fail-open）。
                return false;
            }

            if (invalidationDistance.IsNegative ||
                !RadialDistanceBounds.TryGetSquaredLength(
                    invalidationDistance, out Omni.Logical.WideInt invalidationDistanceSquared))
            {
                return false;
            }

            GroupState state = states[groupIndex];

            // 「位置が δmax 以内」だけでは足りません。カメラが替わった場合
            // （Game ↔ SceneView が δmax 以内にいると SceneView が Game カメラの中心で
            // 描画される）や、基準カメラ・カーブを変えた場合に取りこぼします。
            if (state.HasCachedPosition &&
                ReferenceEquals(state.CachedCamera, camera) &&
                ReferenceEquals(state.CachedDriver, driver) &&
                state.CachedCurveKey == curveKey &&
                state.InvalidationDistanceSquared == invalidationDistanceSquared)
            {
                // 同一グループの初回配布が途中なら、移動量に関わらず残りのRendererへ配布する。
                if (state.PendingRendererCount > 0)
                {
                    return false;
                }

                if (!state.HasLastCheckedCameraPosition ||
                    state.LastCheckedCameraPosition != cameraPosition)
                {
                    state.LastCheckedCameraPosition = cameraPosition;
                    state.HasLastCheckedCameraPosition = true;
                    if (!Omni.Logical.Position3.TryDifference(
                            cameraPosition, state.CachedCameraPosition,
                            out Omni.Logical.Vector3 movement) ||
                        !RadialDistanceBounds.TryGetSquaredLength(
                            movement, out Omni.Logical.WideInt movementSquared) ||
                        !RadialDistanceBounds.TryCompareNonNegativeSquared(
                            movementSquared, invalidationDistanceSquared, out int comparison))
                    {
                        // overflow等はこのカメラ位置での省略を禁止し、可視側の更新を続ける。
                        state.LastCheckWithinInvalidation = false;
                        states[groupIndex] = state;
                        return false;
                    }

                    state.LastCheckWithinInvalidation = comparison <= 0;
                    states[groupIndex] = state;
                }

                if (!state.LastCheckWithinInvalidation)
                {
                    BeginGroupUpdate(
                        states, groupIndex, groupMemberCounts[groupIndex],
                        in cameraPosition, camera, driver, curveKey,
                        in invalidationDistanceSquared);
                    return false;
                }

                // 実体Transformが変わったRendererは、同じグループ内でも単独で再配布する。
                return IsRendererAppliedForCurrentRevision(
                    renderer, rendererStates, in state);
            }

            BeginGroupUpdate(
                states, groupIndex, groupMemberCounts[groupIndex],
                in cameraPosition, camera, driver, curveKey,
                in invalidationDistanceSquared);
            return false;
        }

        /// <summary>
        /// MPBを実際に書き込んだRendererを記録します。<see cref="ShouldSkipUpdate"/>とは別に呼ぶことで、
        /// グループ更新の初回値が一部のRendererだけへ届く問題を防ぎます。
        /// </summary>
        public static void MarkApplied(Renderer renderer)
        {
            if (renderer == null)
            {
                return;
            }

            Scene scene = renderer.gameObject.scene;
            EnsureIndex(scene);
            if (!s_RendererToGroup.TryGetValue(scene, out Dictionary<Renderer, int> map) ||
                !map.TryGetValue(renderer, out int groupIndex) ||
                !s_GroupStates.TryGetValue(scene, out GroupState[] states) ||
                !s_RendererStates.TryGetValue(scene, out Dictionary<Renderer, RendererState> rendererStates) ||
                groupIndex < 0 || groupIndex >= states.Length)
            {
                return;
            }

            GroupState groupState = states[groupIndex];
            if (groupState.Revision == 0)
            {
                return;
            }

            rendererStates.TryGetValue(renderer, out RendererState rendererState);
            bool firstApplyForRevision =
                rendererState.AppliedRevision != groupState.Revision;
            rendererState.AppliedRevision = groupState.Revision;
            rendererState.AppliedLocalToWorld = renderer.localToWorldMatrix;
            rendererState.HasAppliedLocalToWorld = true;
            rendererStates[renderer] = rendererState;

            if (firstApplyForRevision && groupState.PendingRendererCount > 0)
            {
                groupState.PendingRendererCount--;
                states[groupIndex] = groupState;
            }
        }

        private static bool IsRendererAppliedForCurrentRevision(
            Renderer renderer,
            Dictionary<Renderer, RendererState> rendererStates,
            in GroupState groupState)
        {
            return rendererStates.TryGetValue(renderer, out RendererState rendererState) &&
                rendererState.HasAppliedLocalToWorld &&
                rendererState.AppliedRevision == groupState.Revision &&
                rendererState.AppliedLocalToWorld.Equals(renderer.localToWorldMatrix);
        }

        private static void BeginGroupUpdate(
            GroupState[] states,
            int groupIndex,
            int groupMemberCount,
            in Omni.Logical.Position3 cameraPosition,
            Camera camera,
            RadialCamera driver,
            int curveKey,
            in Omni.Logical.WideInt invalidationDistanceSquared)
        {
            GroupState state = states[groupIndex];
            state.CachedCameraPosition = cameraPosition;
            state.HasCachedPosition = true;
            state.CachedCamera = camera;
            state.CachedDriver = driver;
            state.CachedCurveKey = curveKey;
            state.InvalidationDistanceSquared = invalidationDistanceSquared;
            state.LastCheckedCameraPosition = default;
            state.HasLastCheckedCameraPosition = false;
            state.LastCheckWithinInvalidation = false;
            state.Revision = NextRevision(state.Revision);
            state.PendingRendererCount = groupMemberCount;
            states[groupIndex] = state;
        }

        private static int NextRevision(int revision)
        {
            return revision == int.MaxValue ? 1 : revision + 1;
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
                {
                    GroupState state = states[i];
                    state.HasCachedPosition = false;
                    state.HasLastCheckedCameraPosition = false;
                    state.LastCheckWithinInvalidation = false;
                    state.PendingRendererCount = 0;
                    states[i] = state;
                }
            }
        }

        /// <summary>シーン変更時などにキャッシュを破棄します。</summary>
        public static void ClearAll()
        {
            s_RendererToGroup.Clear();
            s_SceneGroups.Clear();
            s_GroupStates.Clear();
            s_RendererStates.Clear();
            s_GroupMemberCounts.Clear();
            s_IndexedScenes.Clear();
        }

        private static void EnsureIndex(Scene scene)
        {
            if (s_IndexedScenes.Contains(scene))
                return;

            s_IndexedScenes.Add(scene);

            if (!RadialBakeLookup.TryFindBinding(scene, out RadialBakeBinding binding))
                return;

            Omni.Rendering.Radial.BakeData data = binding.Data;
            if (data == null)
                return;

            Omni.Rendering.Radial.BakeEntry[] entries = data.Entries;
            Omni.Rendering.Radial.FarFieldGroup[] groups = data.Groups;
            int count = Mathf.Min(entries.Length, binding.RendererCount);

            var map = new Dictionary<Renderer, int>();
            for (int i = 0; i < count; i++)
            {
                if (!entries[i].IsStatic)
                    continue;

                int groupIndex = entries[i].FarFieldGroup;
                if (groupIndex < 0 || groupIndex >= groups.Length ||
                    !groups[groupIndex].TryGetInvalidationDistance(out Omni.Logical.Scalar _))
                {
                    continue;
                }

                Renderer renderer = binding.GetRenderer(i);
                if (renderer != null)
                    map[renderer] = groupIndex;
            }

            int[] groupMemberCounts = new int[groups.Length];
            foreach (int groupIndex in map.Values)
            {
                groupMemberCounts[groupIndex]++;
            }

            s_RendererToGroup[scene] = map;
            s_SceneGroups[scene] = groups;
            s_GroupStates[scene] = new GroupState[groups.Length];
            s_RendererStates[scene] = new Dictionary<Renderer, RendererState>();
            s_GroupMemberCounts[scene] = groupMemberCounts;
        }
    }
}
