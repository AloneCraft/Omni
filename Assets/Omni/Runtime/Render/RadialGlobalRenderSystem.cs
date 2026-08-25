using System;
using System.Collections.Generic;
using Omni;
using Omni.Core;
using Omni.Localization;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace Omni
{
    /// <summary>
    /// RadialGlobal 対数ワープ用パラメータ（_RadialGlobal_*）を、カメラごとに
    /// 対象 Renderer の MaterialPropertyBlock へ書き込む描画システムです。
    ///
    /// 対象 Renderer は「RadialGlobal シェーダーのマテリアルを持つ Renderer」を
    /// 自動収集します（マーカーコンポーネント不要）。シーン読み込み・Hierarchy 変更・
    /// 初回に再スキャンし、通常フレームでは既存の収集結果を使い回します。
    ///
    /// <see cref="Terrain"/> は <see cref="Renderer"/> ではなく <see cref="Behaviour"/> 派生の
    /// ため上記の走査には原理的に掛かりません。そこで Terrain だけは別に収集し、
    /// <see cref="Terrain.SetSplatMaterialPropertyBlock"/>（Terrain 版の MPB API）へ
    /// まったく同じ値を書き込みます。判定は Renderer と共通の <see cref="IsRadialMaterial"/> です。
    ///
    /// かつては <see cref="RadialCamera"/> / RadialGlobalEditorDriver が
    /// Shader.SetGlobal* でグローバル設定していましたが、当該 uniform が
    /// UnityPerMaterial CBUFFER 内にあると SRP Batcher がマテリアル値を優先して
    /// 無視され、かつグローバルは複数カメラ（Game/Scene 同時）で「最後に書いた
    /// カメラが勝つ」共有状態になります。MaterialPropertyBlock は Unity が
    /// beginCameraRendering → DrawRenderers のカメラごとの記録時に読み取るため、
    /// カメラごとに正しくスコープされます（ScaleSpaceRenderSystem と同方式）。
    /// </summary>
    public static class RadialGlobalRenderSystem
    {
        // SubShader タグ名。手書き Radial フォークが "ScaleSpaceRadial"="True" を付けて自己申告する。
        private const string RadialTag = "ScaleSpaceRadial";

        // SubShader タグ名。TMP の SDF テキストのように「形を保つべき」手書きフォークが
        // "ScaleSpaceRadialRigidAnchor"="True" を付けて自己申告する（RadialTMPSDF.shader 参照）。
        // per-vertex ワープはSDFのAA/アウトライン尺度を壊すため、剛体アンカーが必須の
        // シェーダーだけがこのタグを持つ。
        private const string RigidAnchorTag = "ScaleSpaceRadialRigidAnchor";

        private static readonly int s_PosId   = Shader.PropertyToID("_RadialGlobal_CameraPos");
        private static readonly int s_PosLoId = Shader.PropertyToID("_RadialGlobal_CameraPosLo");
        private static readonly int s_ScaleId = Shader.PropertyToID("_RadialGlobal_RadialScale");
        private static readonly int s_ModeId  = Shader.PropertyToID("_RadialGlobal_Mode");
        private static readonly int s_LinearR = Shader.PropertyToID("_RadialGlobal_LinearRadius");
        private static readonly int s_PrevPosId = Shader.PropertyToID("_RadialGlobal_PrevCameraPos");
        private static readonly int s_Log2ViewScaleId = Shader.PropertyToID("_RadialGlobal_Log2ViewScale");
        private static readonly int s_ObjectRelativeHiId = Shader.PropertyToID("_RadialGlobal_ObjectRelativeHi");
        private static readonly int s_ObjectRelativeLoId = Shader.PropertyToID("_RadialGlobal_ObjectRelativeLo");
        private static readonly int s_UseObjectRelativeId = Shader.PropertyToID("_RadialGlobal_UseObjectRelative");
        private static readonly int s_UseRadialTransformId =
            Shader.PropertyToID("_RadialGlobal_UseRadialTransform");
        private static readonly int s_RadialTransformRelativeId =
            Shader.PropertyToID("_RadialGlobal_RadialTransformRelative");
        private static readonly int s_RadialTransformExponentsId =
            Shader.PropertyToID("_RadialGlobal_RadialTransformExponents");
        private static readonly int s_RadialTransformBasisRow0Id =
            Shader.PropertyToID("_RadialGlobal_RadialTransformBasisRow0");
        private static readonly int s_RadialTransformBasisRow1Id =
            Shader.PropertyToID("_RadialGlobal_RadialTransformBasisRow1");
        private static readonly int s_RadialTransformBasisRow2Id =
            Shader.PropertyToID("_RadialGlobal_RadialTransformBasisRow2");
        private static readonly int s_RadialTransformNormalRow0Id =
            Shader.PropertyToID("_RadialGlobal_RadialTransformNormalRow0");
        private static readonly int s_RadialTransformNormalRow1Id =
            Shader.PropertyToID("_RadialGlobal_RadialTransformNormalRow1");
        private static readonly int s_RadialTransformNormalRow2Id =
            Shader.PropertyToID("_RadialGlobal_RadialTransformNormalRow2");
        private static readonly int s_UseRigidAnchorId =
            Shader.PropertyToID("_RadialGlobal_UseRigidAnchor");
        private static readonly int s_RigidAnchorWSId =
            Shader.PropertyToID("_RadialGlobal_RigidAnchorWS");
        private static readonly int s_RigidAnchorLog2ScaleId =
            Shader.PropertyToID("_RadialGlobal_RigidAnchorLog2Scale");
        private static readonly int s_LabelVisibleId =
            Shader.PropertyToID("_RadialGlobal_LabelVisible");

        // ── カメラごとの前フレームのワープ中心（MotionVectors パス用） ──────────
        // STP/TAA などの時間的手法は「前フレームで画面のどこに居たか」を必要とします。
        // ワープ中心が動くと同じワールド点でも画面位置が変わるため、前フレームの中心を
        // 覚えておき、シェーダー側が前フレーム位置を同じカーブで写像できるようにします。
        private struct CameraMotionState
        {
            public Vector3 PrevPosition; // 前フレームのワープ中心
            public Vector3 Position;     // 今フレームのワープ中心
            public int Frame;
        }

        private static readonly Dictionary<Camera, CameraMotionState> s_CameraMotion = new();

        private readonly struct CameraSortState
        {
            internal readonly OpaqueSortMode OpaqueSortMode;
            internal readonly TransparencySortMode TransparencySortMode;
            internal readonly Vector3 TransparencySortAxis;

            internal CameraSortState(Camera camera)
            {
                this.OpaqueSortMode=camera.opaqueSortMode;
                this.TransparencySortMode=camera.transparencySortMode;
                this.TransparencySortAxis=camera.transparencySortAxis;
            }
        }

        private static readonly Dictionary<Camera,CameraSortState> s_CameraSortStates=new();

        /// <summary>
        /// Float Origin のリベースで世界が平行移動したことを通知します。
        /// <para>
        /// このキャッシュは前フレームのワープ中心を<b>生の Unity ワールド座標</b>で
        /// 持っています。リベースでは世界とカメラが同時に <c>delta</c> だけ動きますが、
        /// キャッシュ内の前フレーム値だけが取り残されるため、そのフレームだけ
        /// 「カメラが <c>maxLocalRange</c> 級の距離を瞬間移動した」ように見え、
        /// STP/TAA が画面全体を1フレームにじませます（1km 進むごとに1回）。
        /// 保持している座標を同じ量だけずらして辻褄を合わせます。
        /// </para>
        /// </summary>
        /// <param name="delta">世界が動いた量（Unity ワールド単位）。</param>
        public static void NotifyOriginShift(Vector3 delta)
        {
            if (s_CameraMotion.Count == 0 || delta == Vector3.zero)
            {
                return;
            }

            s_MotionKeyBuffer.Clear();
            foreach (Camera key in s_CameraMotion.Keys)
            {
                s_MotionKeyBuffer.Add(key);
            }

            for (int i = 0; i < s_MotionKeyBuffer.Count; i++)
            {
                Camera key = s_MotionKeyBuffer[i];
                CameraMotionState state = s_CameraMotion[key];
                state.PrevPosition += delta;
                state.Position += delta;
                s_CameraMotion[key] = state;
            }

            s_MotionKeyBuffer.Clear();
        }

        // Dictionary を列挙しながら書き換えられないため、キーを退避するバッファです。
        private static readonly List<Camera> s_MotionKeyBuffer = new();

        private static readonly List<Renderer> s_Targets = new List<Renderer>();
        private static readonly HashSet<Renderer> s_CollectedSources=new();
        private static readonly Dictionary<Renderer,ILogicalRenderPoseProvider> s_PoseProviders=new();
        private static readonly List<Terrain> s_TerrainTargets = new List<Terrain>();
        private static readonly List<Renderer> s_LogicalNonRadialTargets = new();
        private static readonly List<Terrain> s_LogicalNonRadialTerrainTargets = new();
        private static readonly List<Renderer> s_CameraHiddenLogicalRenderers = new();
        private static readonly List<(Terrain Terrain, bool Heightmap, bool Foliage)>
            s_CameraHiddenLogicalTerrains = new();
        private static readonly List<(Terrain Terrain, bool Foliage)> s_CameraTerrainFoliage = new();
        private static readonly HashSet<EntityId> s_CompatibilityWarnings = new();

        // 収集から明示的に外す Renderer（SetWarpExcluded 参照）。
        private static readonly HashSet<Renderer> s_WarpExcluded = new HashSet<Renderer>();

        // 剛体アンカーワープを使う Renderer（SetRigidAnchorWarp 参照）。
        // s_WarpExcluded とは<b>排他</b>です。除外すると WriteCameraScopedRadialTransform が
        // 走らず、剛体パラメータが一度も書かれません。
        private static readonly HashSet<Renderer> s_RigidAnchor = new HashSet<Renderer>();

        // Radialマテリアルを使っていない（＝Unityレンダリング設定の）Renderer/Terrainの実座標
        // バウンズです。UpdateClipPlaneOverrideが、実距離のUnityコンテンツをGPUのFarClipで
        // 誤ってクリップしないための必要距離を求めるのに使います。RefreshTargets()と同じ
        // タイミング（dirty時のみ）で再集計します。
        private static Bounds s_UnityBounds;
        private static bool s_HasUnityBounds;

        private static readonly Dictionary<Renderer, Material[]> s_RuntimeOriginalMaterials = new();

        // 元Material（sharedMaterial）ごとに1つだけランタイムインスタンスを共有する。
        // 配布する WarpParameters は同一カメラ内の全 Renderer で完全に同一のため、
        // Renderer ごとに複製すると値が同じインスタンスを対象数だけ無駄に増やし、
        // SRP Batcher / GPU Instancing のバッチ判定（Material インスタンス単位）を
        // 必要以上に分断してしまう。
        private static readonly Dictionary<Material, Material> s_RuntimeMaterialInstanceCache = new();
        private static MaterialPropertyBlock s_Block;
        private static bool s_Subscribed;
        private static bool s_Dirty = true;

        /// <summary>
        /// RadialCamera を自身に持たないカメラ（Scene View 等）へワープ元の
        /// <see cref="RadialWarpSource"/> を供給するオプションのフックです。
        /// Driver が無い（<see cref="RadialWarpSource.HasDriver"/> が false の）場合は
        /// ワープ設定を行いません。Editor 側（RadialGlobalEditorDriver）から設定されます。
        /// <para>
        /// <see cref="RadialWarpSource.ApplyCullingMatrixOverride"/> は、位置が一致する場合に
        /// Owner相当のnear/far補正を許可します。位置が異なる場合は、この許可の有無にかかわらず
        /// 変形後の描画錐台を包む保守的なObserverカリングへフォールバックします。
        /// 基準カメラを切り替えて別カメラのRadialCameraを借りる場合も、見える物体を欠落させない
        /// 代わりに広めのカリングボリュームを使います。ただしScene Viewの基準カメラ比較は
        /// 実物URP描画の欠落を避けるため、Observerカリングを適用せず標準のカリングへ戻します。
        /// </para>
        /// <para>
        /// <see cref="RadialWarpSource.ApplyShellCulling"/> はさらに厳しい条件です。
        /// <see cref="Renderer.forceRenderingOff"/> はカメラ非依存のグローバルなフラグなので、
        /// Play モード中のように Game カメラと Scene View が同一フレーム内で両方描画される状況では、
        /// Scene View 側がこれを true にしてはいけません（Game カメラのシェルカリング結果を
        /// 毎フレーム打ち消してしまいます）。Play 中の Scene View はシェルカリングを実カメラへ
        /// 譲り、Owner相当または保守的ObserverのcullingMatrixだけを行ってください。
        /// </para>
        /// </summary>
        public static Func<Camera, RadialWarpSource> SceneViewDriverProvider;

        /// <summary>
        /// Editorの仮想論理Scene View状態を描画カメラへ供給します。Runtimeはこの値を
        /// 読み取るだけで、グローバルFloat OriginやScene Viewの選択状態を変更しません。
        /// </summary>
        public static Func<Camera, SceneViewLogicalRenderContext> SceneViewLogicalContextProvider;

        /// <summary>
        /// 現在の変形対象 Renderer 一覧（自動収集結果）です。
        /// 未収集（dirty）なら参照時に収集します。
        /// </summary>
        public static IReadOnlyList<Renderer> Targets
        {
            get
            {
                EnsureTargetsCollected();
                return s_Targets;
            }
        }

        /// <summary>
        /// 現在の変形対象 Terrain 一覧（自動収集結果）です。
        /// 未収集（dirty）なら参照時に収集します。
        /// </summary>
        public static IReadOnlyList<Terrain> TerrainTargets
        {
            get
            {
                EnsureTargetsCollected();
                return s_TerrainTargets;
            }
        }

        /// <summary>
        /// 対象一覧が未収集なら収集します。
        /// <para>
        /// 収集はもともとカメラ描画（beginCameraRendering）のタイミングでしか走らないため、
        /// 「まだ一度も描画していない」状態で一覧を読むと空が返ります。Editor の UI は
        /// 描画とは無関係に一覧を参照する（例: シーンが System A 構成かどうかの判定）ので、
        /// 参照側から見て常に正しい内容になるよう、ここで必要なら収集します。
        /// </para>
        /// </summary>
        public static void EnsureTargetsCollected()
        {
            if (s_Dirty)
            {
                RefreshTargets();
            }
        }

        /// <summary>
        /// 現在収集されている「実際に描かれる」Radial対象が、Scene View用の高精度オブジェクト
        /// 相対座標を解釈できるかを返します。未対応シェーダーが1つでもあれば仮想原点へ移行せず、
        /// 従来のfloat描画を維持します。
        /// </summary>
        /// <remarks>
        /// <para>
        /// <b>この経路で必ず隠される対象は拒否権を持ちません。</b>
        /// <see cref="ApplyLogicalMaterialCompatibility"/>は、LogicalTransform配下で
        /// <see cref="SupportsLogicalRadialMaterial"/>がfalseのRendererを
        /// <see cref="Renderer.forceRenderingOff"/>で必ず隠します。仮想ビューポートを使うのは
        /// 対数(Radial)・比較モードのScene View、つまりその隠蔽が働く非identity経路だけなので、
        /// 隠される対象が誤配置されることは原理的にありません。
        /// </para>
        /// <para>
        /// 以前はこの除外が無く、<b>一度も描かれない1個のRenderer</b>（実機では非Radialマテリアルの
        /// <c>Cube</c>）が仮想ビューポート全体を拒否していました。その結果Scene Viewは
        /// 安全域(<c>LogicalPhysicalSafety.Limit</c>)の外を表現する手段を失い、
        /// 論理ピボットが安全域外へ出た瞬間に物理ピボットが原点へピン留めされて
        /// 「飛行するとワールド原点が画面中央へ吸い寄せられ、いくら速度を上げても進まない」という
        /// 症状になっていました（実機のEditor.logで確定済み）。
        /// </para>
        /// <para>
        /// LogicalTransform配下<b>でない</b>未対応Rendererは素のfloat座標でそのまま描かれるため、
        /// 従来どおり拒否権を持ちます。仮想原点へ移ると位置が破綻するのはこちらです。
        /// </para>
        /// </remarks>
        public static bool SupportsSceneViewLogicalViewport()
        {
            return !TryGetLogicalViewportVeto(out string _);
        }

        /// <summary>
        /// 仮想ビューポートを拒否している対象があれば、その名前とともにtrueを返します。
        /// 拒否理由をUIへ名指しで出すための診断APIです。
        /// </summary>
        /// <param name="reason">拒否理由。拒否が無い場合は<c>null</c>です。</param>
        public static bool TryGetLogicalViewportVeto(out string reason)
        {
            EnsureTargetsCollected();

            reason = null;
            if (s_Targets.Count == 0 && s_TerrainTargets.Count == 0)
            {
                reason = OmniL10n.Tr("There are no Radial targets");
                return true;
            }

            for (int i = 0; i < s_Targets.Count; i++)
            {
                Renderer renderer = s_Targets[i];
                if (renderer == null)
                {
                    reason = OmniL10n.Tr("A destroyed Renderer was collected");
                    return true;
                }

                if (SupportsLogicalRadialMaterial(renderer.sharedMaterials))
                {
                    continue;
                }

                // この経路で必ず隠される対象は、描かれない以上、誤配置しようがない。
                if (renderer.GetComponentInParent<LogicalTransform>(true) != null)
                {
                    continue;
                }

                reason = OmniL10n.Tr("'{0}''s material does not support high-precision object-relative coordinates", renderer.name);
                return true;
            }

            for (int i = 0; i < s_TerrainTargets.Count; i++)
            {
                Terrain terrain = s_TerrainTargets[i];
                if (terrain == null)
                {
                    reason = OmniL10n.Tr("A destroyed Terrain was collected");
                    return true;
                }

                if (terrain.materialTemplate != null &&
                    terrain.materialTemplate.HasProperty(s_UseObjectRelativeId) &&
                    terrain.materialTemplate.HasProperty(s_UseRadialTransformId))
                {
                    continue;
                }

                if (terrain.GetComponentInParent<LogicalTransform>(true) != null)
                {
                    continue;
                }

                reason = OmniL10n.Tr("'{0}''s Terrain material does not support high-precision object-relative coordinates", terrain.name);
                return true;
            }

            return false;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void RuntimeInit()
        {
            EnsureSubscribed();
        }

#if UNITY_EDITOR
        [UnityEditor.InitializeOnLoadMethod]
        private static void EditorInit()
        {
            EnsureSubscribed();
        }
#endif

        /// <summary>
        /// <c>RadialWarp.hlsl</c> の恒等センチネル（<c>SCALESPACE_RADIAL_MODE_IDENTITY</c>）です。
        /// <see cref="Omni.RadialMode"/> には入れません —— 列挙値は
        /// <c>RadialCamera.mode</c> としてシーンにシリアライズされるため、Identity が
        /// 保存されると「原因不明でワープしないシーン」が生まれます。
        /// 配布する <see cref="WarpParameters.Mode"/> にだけ現れる値です。
        /// </summary>
        private const float IdentityModeValue = -1f;

        private static bool s_WarpEnabled = true;

        /// <summary>
        /// ワープ全体のキルスイッチです。false の間は<b>マテリアルを一切触らずに</b>
        /// 恒等パラメータを配布し、見た目を圧縮なしへ戻します。
        /// <para>
        /// ビューごとに切ることはできません。<c>Shader.SetGlobal*</c> と共有ランタイム
        /// インスタンスは構造的にグローバルなので、per-view の恒等は原理的に嘘になります。
        /// Game View も含めて全部止まる、という前提で使ってください。
        /// </para>
        /// <para>
        /// 素の static なので、ドメインリロードやビルドされたプレイヤーでは常に true に戻ります。
        /// 人間が手動で切り替えるGUIは持ちません（過去にそうしたトグルが有効/無効の
        /// 切り忘れによる不具合の温床になったため撤去済み）。テストコードが一時的に
        /// 切り替える用途にのみ使ってください。
        /// </para>
        /// </summary>
        public static bool WarpEnabled
        {
            get => s_WarpEnabled;
            set
            {
                if (s_WarpEnabled == value) return;
                s_WarpEnabled = value;

                // 遠景キャッシュは「カメラが動かなければ書かない」ので、
                // 明示的に無効化しないと切替が遠景へ届きません。
                RadialFarFieldCache.InvalidateAll();
                MarkDirty();
            }
        }

        /// <summary>
        /// 指定 Renderer を対象収集から除外するかどうかを設定します。
        /// </summary>
        /// <remarks>
        /// <para>
        /// <see cref="RefreshTargets"/> は<b>シーン中の全 Renderer を走査してマテリアルだけで</b>
        /// 判定するため、Radial マテリアルを載せた一時オブジェクトは作った瞬間に対象へ入ります。
        /// Scene View の比較表示が置く「ワープ前の位置のプロキシ」は、まさに元マテリアルを
        /// そのまま使うのでこれに該当し、除外しないとワープ値を書き込まれて実物と重なります。
        /// </para>
        /// <para>
        /// 除外は<b>その場で</b>効かせます（再収集を待ちません）。待つと1フレームだけワープ値を
        /// 書かれ、プロキシが実物へ吸い寄せられて見えるためです。
        /// </para>
        /// </remarks>
        public static void SetWarpExcluded(Renderer renderer, bool excluded)
        {
            if (renderer == null)
            {
                return;
            }

            bool changed = excluded
                ? s_WarpExcluded.Add(renderer)
                : s_WarpExcluded.Remove(renderer);
            if (!changed)
            {
                return;
            }

            if (excluded)
            {
                // ここで s_Dirty を立てないのは、除外したい対象が GameObject の生成を伴う
                // （＝hierarchyChanged が MarkDirty を起こす）ケースだからです。対象が数千件
                // あるシーンでは RefreshTargets の全走査が重く、余分な再収集を増やしたくありません。
                s_Targets.Remove(renderer);
                return;
            }

            // 解除側は「次の収集で対象へ戻す」しかないので、ここでは再収集を予約します。
            s_Dirty = true;
        }

        /// <summary>
        /// この Renderer を「アンカー1点だけ写像し、局所形状は剛体＋等方スケールで運ぶ」
        /// 対象にします。
        /// </summary>
        /// <param name="renderer">対象。null は無視します。</param>
        /// <param name="rigid">剛体アンカーにするなら true。</param>
        /// <remarks>
        /// <para>
        /// <b>形が保存されるべき注釈（ラベル・UI・ギズモ）専用です。</b>実体へ使ってはいけません。
        /// <c>RadialWarp</c> は非線形写像なので、per-vertex に任せると頂点ごとに圧縮率が変わって
        /// 形が変わります。球のような実体ではその変形こそが見せたい絵ですが、文字は読めなくなります。
        /// </para>
        /// <para>
        /// 崩れ量を決めるのはメッシュの絶対サイズではなく、ワープ中心から見た<b>距離比と立体角</b>です。
        /// 半径方向の局所倍率は対数域で <c>S/(d*ln2)</c> なので d1〜d2 を跨ぐと比 <c>d2/d1</c> だけ
        /// 厚みの縮み方が変わり、接線方向は実寸倍率 <c>mapped(d)/d</c> が d 依存なので広い立体角の
        /// 平面は球殻へ曲がります。
        /// </para>
        /// <para>
        /// これは順序の入れ替えではなく<b>近似</b>です（<c>warp(S*p) != S*warp(p)</c>）。アンカー点に
        /// おける写像の線形化を局所形状全体へ適用しているだけなので、対象がアンカーから見て狭い
        /// 距離比・立体角に収まっているときだけ妥当です。
        /// </para>
        /// <para>
        /// <see cref="SetWarpExcluded"/> と<b>併用しないでください</b>。除外された Renderer は
        /// <c>s_Targets</c> に載らず、剛体パラメータを書く経路
        /// （<c>WriteCameraScopedRadialTransform</c>）自体が走りません。
        /// </para>
        /// <para>
        /// ShaderGraph 経路は非対応です（<c>_RadialGlobal_UseRadialTransform</c> と同じ制約。
        /// ShaderGraph は <c>ScaleSpaceRadialObjectToWarpedWorld</c> を経由しません）。
        /// 手書き／パッチ済みシェーダーでは、CBUFFER 宣言が共有 include の
        /// <c>RadialInject.hlsl</c> 側にあるため再パッチ不要で有効になります。
        /// </para>
        /// <para>
        /// <b>一時的な指定です。</b>マテリアルの SubShader タグ
        /// （<c>"ScaleSpaceRadialRigidAnchor" = "True"</c>、<c>RadialTMPSDF.shader</c> 参照）が
        /// 唯一の真実であり、次回の <see cref="RefreshTargets"/>（Hierarchy 変更・シーン読込等で
        /// dirty になったとき）でタグの有無どおりに上書きされます。恒常的に剛体アンカーへ
        /// したい場合は、Renderer 単位でこのメソッドを呼ぶのではなく、マテリアルへタグを
        /// 持つ手書きシェーダーを割り当ててください。このメソッドは診断・テスト用です。
        /// </para>
        /// </remarks>
        public static void SetRigidAnchorWarp(Renderer renderer, bool rigid)
        {
            if (renderer == null)
            {
                return;
            }

            if (rigid)
            {
                s_RigidAnchor.Add(renderer);
                return;
            }

            s_RigidAnchor.Remove(renderer);
        }

        /// <summary>この Renderer が剛体アンカーワープ対象かを返します。</summary>
        public static bool IsRigidAnchorWarp(Renderer renderer)
        {
            return renderer != null && s_RigidAnchor.Contains(renderer);
        }

        /// <summary>
        /// この Renderer が <see cref="SetWarpExcluded"/> によって対象収集から除外されているかを
        /// 返します。除外された Renderer は <see cref="s_Targets"/> に載らず、ワープ値を
        /// 一切書き込まれません（診断・テスト用の読み取り専用アクセサです）。
        /// </summary>
        public static bool IsWarpExcluded(Renderer renderer)
        {
            return renderer != null && s_WarpExcluded.Contains(renderer);
        }

        /// <summary>対象一覧を次回カメラ描画時に再スキャンさせます。</summary>
        public static void MarkDirty()
        {
            EnsureSubscribed();
            s_Dirty = true;
            RepaintSceneViewsInEditMode();
        }

        /// <summary>収集済み対象を破棄します（テスト用）。</summary>
        public static void ClearAll()
        {
            LogicalRenderProxyRegistry.RestoreAll();
            RestoreCameraScopedBounds();
            RestoreAllCameraSortModes();
            RestoreRuntimeMaterialInstances();
            RadialCullingSystem.ClearAll();
            RadialFarFieldCache.ClearAll();
            RestoreAllCameraOverrides();
            s_Targets.Clear();
            s_TerrainTargets.Clear();
            s_LogicalNonRadialTargets.Clear();
            s_LogicalNonRadialTerrainTargets.Clear();
            s_Dirty = true;
        }

        /// <summary>
        /// <see cref="Camera.cullingMatrix"/> / <see cref="Camera.projectionMatrix"/> の上書きが
        /// 残っている全カメラを復元します。これらは非シリアライズのネイティブ実行時プロパティなので、
        /// 明示的に解除しない限り、上書きしたカメラが二度と描画されなくても残り続けます。
        /// </summary>
        public static void RestoreAllCameraOverrides()
        {
            if (s_CullingOverridden.Count > 0)
            {
                var cullingSnapshot = new List<Camera>(s_CullingOverridden);
                foreach (Camera cam in cullingSnapshot) RestoreCullingMatrix(cam);
            }

            if (s_ProjectionOverridden.Count > 0)
            {
                var projectionSnapshot = new List<Camera>(s_ProjectionOverridden);
                foreach (Camera cam in projectionSnapshot) RestoreClipPlaneOverride(cam);
            }

            if (s_WorldToCameraOverridden.Count > 0)
            {
                var worldToCameraSnapshot = new List<Camera>(s_WorldToCameraOverridden);
                foreach (Camera cam in worldToCameraSnapshot) RestoreWorldToCameraOverride(cam);
            }
        }

        /// <summary>
        /// 指定カメラの <see cref="Camera.cullingMatrix"/> / <see cref="Camera.projectionMatrix"/> /
        /// <see cref="Camera.worldToCameraMatrix"/> の上書きを復元します。
        /// 上書きされていなければ何もしません（no-op）。
        /// </summary>
        public static void RestoreCameraOverrides(Camera camera)
        {
            if (camera == null) return;
            RestoreCullingMatrix(camera);
            RestoreClipPlaneOverride(camera);
            RestoreWorldToCameraOverride(camera);
        }

        private static void EnsureSubscribed()
        {
            if (s_Subscribed)
            {
                return;
            }

            RenderPipelineManager.beginCameraRendering += OnBeginCameraRendering;
            RenderPipelineManager.endCameraRendering += OnEndCameraRendering;
            Camera.onPreCull += OnCameraPreCull;
            UnityEngine.SceneManagement.SceneManager.sceneLoaded += OnSceneLoaded;
            UnityEngine.SceneManagement.SceneManager.sceneUnloaded += OnSceneUnloaded;
#if UNITY_EDITOR
            UnityEditor.EditorApplication.hierarchyChanged += MarkDirty;

            // hierarchyChanged はシーンオープンに直結したタイミング保証を持たない汎用シグナル
            // です。SceneManager.sceneLoaded は Editor の「シーンを開く」操作では発火しない
            // （ランタイムのシーンロード専用）ため、これが無いと「シーンを開いてから最初に
            // 対象が収集されるまで」に不定のタイムラグが生じます。その間、対象RendererはMPBが
            // 一度も書かれず、シェーダーProperties既定値（Mode=2の原点中心ワープ。恒等ではない）
            // のまま描画され、画角の外へ飛んで実質的に見えなくなります。姉妹システム
            // （OrthoScenePreviewRenderer、LogicalLinearReferenceMeshRenderer）は既にこの
            // イベントを購読しており、ここも同じパターンで揃えます。
            UnityEditor.SceneManagement.EditorSceneManager.sceneOpened += (_, _) => MarkDirty();

            // ── ランタイムインスタンスがディスクや境界を跨がないようにする ──
            //
            // EnsureRuntimeMaterialInstances は renderer.sharedMaterials を
            // 「(Omni Runtime)」という *アセットではない* クローンへ差し替えます。
            // 元の配列は static 辞書 s_RuntimeOriginalMaterials にしか無いので、
            // 差し替え中に下のいずれかが起きると元へ戻す手段が消え、
            // シーンに非永続オブジェクトの参照が焼き付いて fake-null になります。
            //
            //   - ドメインリロード（C# 保存・再コンパイル）→ static 辞書が消滅
            //   - シーン保存                                → クローン参照がディスクへ
            //   - Play モード入り                           → 状態を持ち越さない
            //   - Editor 終了                               → 同上
            //
            // 2026-08-01 に TerminalScene で約 120 箇所がダングリングした事故と同じ形です。
            // 特に sceneSaving が重要で、これがあれば「クローン参照がディスクに書かれる」
            // ことが原理的になくなります。
            UnityEditor.AssemblyReloadEvents.beforeAssemblyReload += RestoreCameraScopedBounds;
            UnityEditor.AssemblyReloadEvents.beforeAssemblyReload += RestoreAllCameraSortModes;
            UnityEditor.AssemblyReloadEvents.beforeAssemblyReload += RestoreRuntimeMaterialInstances;
            UnityEditor.AssemblyReloadEvents.beforeAssemblyReload += LogicalRenderProxyRegistry.RestoreAll;
            UnityEditor.SceneManagement.EditorSceneManager.sceneSaving += OnSceneSaving;
            UnityEditor.EditorApplication.playModeStateChanged += OnPlayModeStateChanged;
            UnityEditor.EditorApplication.quitting += RestoreCameraScopedBounds;
            UnityEditor.EditorApplication.quitting += RestoreAllCameraSortModes;
            UnityEditor.EditorApplication.quitting += RestoreRuntimeMaterialInstances;
            UnityEditor.EditorApplication.quitting += LogicalRenderProxyRegistry.RestoreAll;
#endif
            s_Subscribed = true;
            MarkDirty();
        }

#if UNITY_EDITOR
        private static void OnSceneSaving(UnityEngine.SceneManagement.Scene scene, string path)
        {
            LogicalRenderProxyRegistry.RestoreAll();
            RestoreCameraScopedBounds();
            RestoreRuntimeMaterialInstances();
        }

        private static void OnPlayModeStateChanged(UnityEditor.PlayModeStateChange change)
        {
            if (change == UnityEditor.PlayModeStateChange.ExitingEditMode)
            {
                LogicalRenderProxyRegistry.RestoreAll();
                RestoreCameraScopedBounds();
                RestoreRuntimeMaterialInstances();
            }
        }
#endif

        private static void OnSceneLoaded(UnityEngine.SceneManagement.Scene scene,
            UnityEngine.SceneManagement.LoadSceneMode mode)
        {
            MarkDirty();
        }

        private static void OnSceneUnloaded(UnityEngine.SceneManagement.Scene scene)
        {
            LogicalRenderProxyRegistry.RestoreAll();
            RestoreRuntimeMaterialInstances();
            RadialCullingSystem.ClearAll();
            RadialFarFieldCache.ClearAll();
            s_Targets.Clear();
            s_TerrainTargets.Clear();
            s_Dirty = true;
        }

        // 「RadialGlobal シェーダーのマテリアルを持つ Renderer / Terrain」を全走査で収集します。
        // dirty 時（シーン読込・Hierarchy 変更・初回）のみ実行し、毎フレームは走らせません。
        // internal なのは、収集条件だけを実描画なしで検証できるようにするためです（テストの接合点）。
        internal static void RefreshTargets()
        {
            RestoreCameraScopedBounds();
            s_Dirty = false;
            s_Targets.Clear();
            s_CollectedSources.Clear();
            s_PoseProviders.Clear();
            s_TerrainTargets.Clear();

            // 非Radialの収集先もここで空にします。以前は全体teardown（DisableAll）でしか
            // クリアしておらず、Hierarchy変更やシーン読込のたびに走るこの再収集で同じ
            // Rendererが際限なく重複蓄積していました。
            s_LogicalNonRadialTargets.Clear();
            s_LogicalNonRadialTerrainTargets.Clear();
            s_UnityBounds = default;
            s_HasUnityBounds = false;

            // 破棄済みの除外指定を掃除します。Destroy された Renderer は Contains に
            // 引っかからなくなるだけで集合からは消えないため、放置すると比較表示を
            // 開き閉じするたびに無制限に増えます。
            s_WarpExcluded.RemoveWhere(static r => r == null);

            // 剛体アンカー指定も同じ理由で掃除します。ラベルは球を再生成するたびに
            // 作り直されるため、放置すると Count を変えるたびに集合が無制限に増えます。
            s_RigidAnchor.RemoveWhere(static r => r == null);

            Renderer[] renderers =
                UnityEngine.Object.FindObjectsByType<Renderer>(FindObjectsSortMode.None);
            for (int i = 0; i < renderers.Length; i++)
            {
                Renderer r = renderers[i];
                if (r == null)
                {
                    continue;
                }

                // 除外指定された Renderer は s_UnityBounds にも入れません。比較表示のプロキシは
                // ワープ前の位置に置いた「実物の複製」なので、Unity レンダリング設定の実距離
                // コンテンツとして FarClip の必要距離を押し広げる対象ではありません。
                if (s_WarpExcluded.Contains(r))
                {
                    continue;
                }

                if (UsesRadialShader(r))
                {
                    s_Targets.Add(r);
                    s_CollectedSources.Add(r);
                    RegisterPoseProvider(r);
                    EnableObjectMotionVectors(r);

                    // タグを唯一の真実として同期する。SetRigidAnchorWarp による手動指定は
                    // 次回の収集でタグ通りに上書きされるため、診断・テスト用の一時指定に留まる。
                    if (UsesRigidAnchorShader(r))
                    {
                        s_RigidAnchor.Add(r);
                    }
                    else
                    {
                        s_RigidAnchor.Remove(r);
                    }
                }
                else
                {
                    TryEncapsulateUnityRendererBounds(r);
                    if (r.GetComponentInParent<LogicalTransform>(true) != null)
                    {
                        s_LogicalNonRadialTargets.Add(r);
                    }
                }
            }

            LogicalRenderProxyRegistry.RestoreMissing(s_CollectedSources);

            // Terrain は Renderer 派生ではないので上の走査には掛からない（別途収集する）。
            // マテリアルは Terrain.materialTemplate ただ 1 枚で、判定は Renderer と共通。
            Terrain[] terrains =
                UnityEngine.Object.FindObjectsByType<Terrain>(FindObjectsSortMode.None);
            for (int i = 0; i < terrains.Length; i++)
            {
                Terrain t = terrains[i];
                if (t == null)
                {
                    continue;
                }

                if (t.materialTemplate != null && IsRadialMaterial(t.materialTemplate))
                {
                    s_TerrainTargets.Add(t);
                }
                else
                {
                    EncapsulateUnityBounds(GetTerrainWorldBounds(t));
                    if (t.GetComponentInParent<LogicalTransform>(true) != null)
                    {
                        s_LogicalNonRadialTerrainTargets.Add(t);
                    }
                }
            }

            WarnIfOcclusionCullingIncompatible();
        }

        private static void RegisterPoseProvider(Renderer renderer)
        {
            MonoBehaviour[] behaviours=renderer.GetComponentsInParent<MonoBehaviour>(true);
            for(int i=0;i<behaviours.Length;i++)
            {
                if(behaviours[i] is ILogicalRenderPoseProvider provider&&behaviours[i].isActiveAndEnabled)
                {
                    s_PoseProviders[renderer]=provider;
                    return;
                }
            }
        }

        /// <summary>GPU本体、TMP、Editor補助描画が共有する論理描画姿勢を解決します。</summary>
        public static bool TryResolveLogicalRenderPose(
            Renderer renderer,Camera camera,in SceneViewLogicalRenderContext context,
            out LogicalRenderPose pose)
        {
            pose=default;
            if(renderer==null||camera==null)
            {
                return false;
            }

            if(!s_PoseProviders.TryGetValue(renderer,out ILogicalRenderPoseProvider provider))
            {
                RegisterPoseProvider(renderer);
                s_PoseProviders.TryGetValue(renderer,out provider);
            }

            if(provider is MonoBehaviour behaviour&&behaviour!=null&&behaviour.isActiveAndEnabled&&
                provider.TryGetLogicalRenderPose(camera,in context,out pose))
            {
                return true;
            }

            return LogicalRenderPose.TryResolve(renderer.transform,out pose);
        }

        private static void TryEncapsulateUnityRendererBounds(Renderer renderer)
        {
            if(renderer==null||
                !LogicalRenderProxyRegistry.TryGetLocalBounds(renderer,out Bounds localBounds)||
                !LogicalRenderPose.TryResolve(renderer.transform,out LogicalRenderPose pose))
            {
                return;
            }

            LogicalPhysicalSafetyResult safety=
                LogicalPhysicalSafety.Evaluate(in pose,in localBounds);
            if(!safety.IsSafe)
            {
                return;
            }

            double3 center=(safety.Minimum+safety.Maximum)*0.5;
            double3 size=safety.Maximum-safety.Minimum;
            var bounds=new Bounds(
                new Vector3((float)center.x,(float)center.y,(float)center.z),
                new Vector3((float)size.x,(float)size.y,(float)size.z));
            if(IsFinite(bounds.center)&&IsFinite(bounds.extents))
            {
                EncapsulateUnityBounds(bounds);
            }
        }

        /// <summary>
        /// Radialマテリアルを使っていないコンテンツの実座標バウンズへ、指定バウンズを合算します。
        /// <see cref="UpdateClipPlaneOverride"/>がカメラの実Far Clip Planeを必要な分だけ拡張する際の
        /// 「どこまで拡張すれば足りるか」の根拠になります。
        /// </summary>
        private static void EncapsulateUnityBounds(Bounds bounds)
        {
            if (!s_HasUnityBounds)
            {
                s_UnityBounds = bounds;
                s_HasUnityBounds = true;
                return;
            }

            s_UnityBounds.Encapsulate(bounds);
        }

        /// <summary>TerrainDataのローカルバウンズをワールド空間へ変換します。</summary>
        private static Bounds GetTerrainWorldBounds(Terrain terrain)
        {
            if (terrain.terrainData == null)
            {
                return new Bounds(terrain.transform.position, Vector3.zero);
            }

            Bounds local = terrain.terrainData.bounds;
            return new Bounds(terrain.transform.position + local.center, local.size);
        }

        private static bool s_OcclusionWarningShown;

        /// <summary>
        /// GPU オクルージョンカリングとの非互換を検知して一度だけ警告します。
        /// <para>
        /// GPU Resident Drawer のオクルージョンカリングは、オブジェクトの境界ボックスを
        /// <b>実座標</b>で投影し、前フレームの深度バッファと比較して「隠れている」と判定します。
        /// しかし本手法の深度バッファは<b>ワープ後</b>（カメラ近傍へ圧縮された）値で埋まっているため、
        /// 実座標の境界ボックスは常により遠い深度へ投影され、<b>見えているはずの物が「隠れている」と
        /// 誤判定されて消えます</b>。linearRadius の内側へ入ると 1:1 に戻って深度が一致するため、
        /// 「近づくと突然現れる」という症状になります。
        /// </para>
        /// <para>
        /// カリング側にワープを教える手段が無いため、Radial を使う場合は無効化してください。
        /// </para>
        /// </summary>
        private static void WarnIfOcclusionCullingIncompatible()
        {
            if (s_OcclusionWarningShown || (s_Targets.Count == 0 && s_TerrainTargets.Count == 0))
            {
                return;
            }

            if (GraphicsSettings.currentRenderPipeline is not UniversalRenderPipelineAsset urp ||
                !urp.gpuResidentDrawerEnableOcclusionCullingInCameras)
            {
                return;
            }

            s_OcclusionWarningShown = true;
            Debug.LogWarning(
                OmniL10n.Tr(
                    "[ScaleSpace] GPU occlusion culling is enabled, but it cannot be used together with " +
                    "Radial warping. Culling is judged against real-coordinate bounding boxes, while the " +
                    "depth buffer holds post-warp values, so objects outside linearRadius are misjudged as " +
                    "\"hidden\" and disappear (they suddenly appear when you get closer). " +
                    "Disable GPU occlusion culling on the URP asset \"{0}\".", urp.name),
                urp);
        }

        /// <summary>
        /// Radial 対象を MotionVectors パスへ乗せます。
        /// 静的メッシュの既定は <see cref="MotionVectorGenerationMode.Camera"/> で、URP は
        /// 深度とカメラ行列から動きを復元します。しかし本手法は頂点を非線形にワープするため、
        /// 復元される動きが画面上の実際の動きと一致せず、STP/TAA の再投影が破綻します。
        /// Object モードにして、ワープを織り込んだ MotionVectors パスを必ず通します。
        /// <para>
        /// Play Mode 限定です。<see cref="Renderer.motionVectorGenerationMode"/> はシリアライズ
        /// される値のため、Edit Mode で書き換えるとシーンを不用意に dirty 化してしまいます。
        /// 時間的手法が問題になるのは Game View なので、実害はありません。
        /// </para>
        /// </summary>
        private static void EnableObjectMotionVectors(Renderer r)
        {
            if (!Application.isPlaying)
            {
                return;
            }

            if (r.motionVectorGenerationMode == MotionVectorGenerationMode.Camera)
            {
                r.motionVectorGenerationMode = MotionVectorGenerationMode.Object;
            }
        }

        /// <summary>
        /// 指定Rendererが現在Radialマテリアルを使っているかどうかです。
        /// <see cref="RadialCullingSystem"/>がベイク済みEntryの陳腐化（Radial→Unityへ戻された
        /// レンダラーに古い判定を適用してしまう）を検出するために参照するので、internalにしています。
        /// </summary>
        internal static bool UsesRadialShader(Renderer renderer)
        {
            Material[] mats = renderer.sharedMaterials;
            for (int i = 0; i < mats.Length; i++)
            {
                Material m = mats[i];
                if (m != null && IsRadialMaterial(m))
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// 指定Rendererが現在、剛体アンカーが必須のマテリアル（RigidAnchorTag自己申告）を
        /// 使っているかどうかです。<see cref="RefreshTargets"/>が<see cref="s_RigidAnchor"/>を
        /// このタグへ同期させるために参照します。
        /// </summary>
        internal static bool UsesRigidAnchorShader(Renderer renderer)
        {
            Material[] mats = renderer.sharedMaterials;
            for (int i = 0; i < mats.Length; i++)
            {
                Material m = mats[i];
                if (m != null && IsRigidAnchorMaterial(m))
                {
                    return true;
                }
            }

            return false;
        }

        // タグ認識方式のコア。シェーダー名の完全一致に依存しないため、新しい Radial
        // シェーダー（手書きフォークでも ShaderGraph でも）を足してもこの C# は無改修で済む
        // （＝直交）。判定は 2 系統:
        //   (1) 手書き .shader: SubShader タグ "ScaleSpaceRadial"="True"
        //       （GetTag 第2引数 false = 継承を辿らない。未設定時は既定値 "" を返す）
        //   (2) ShaderGraph: タグを付けにくいので、公開した _RadialGlobal_CameraPos の有無で判定
        //
        // ★ 比較は必ず大文字小文字を無視すること。Unity はシェーダータグの「値」を小文字化
        //    して保持するため、.shader に "True" と書いても GetTag は "true" を返す。
        //    以前は序数比較していたため (1) は一度も成立しておらず、RadialGlobal.shader が
        //    収集されていたのは (2)（Properties に _RadialGlobal_* を持つ）のおかげだった。
        //    Properties を持たないフォーク（RadialTerrainLit 等）はこれで静かに収集漏れする。
        private static bool IsRadialMaterial(Material m)
        {
            if (m.shader == null)
            {
                return false;
            }

            if (string.Equals(
                    m.GetTag(RadialTag, false, string.Empty), "True",
                    StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            return m.HasProperty(s_PosId);
        }

        // RigidAnchorTag はタグでのみ自己申告する（ShaderGraph の代替経路は無い。
        // ShaderGraph は ScaleSpaceRadialObjectToWarpedWorld を経由しないため、
        // どのみち剛体アンカー分岐へ到達できない）。
        private static bool IsRigidAnchorMaterial(Material m)
        {
            if (m == null || m.shader == null)
            {
                return false;
            }

            return string.Equals(
                m.GetTag(RigidAnchorTag, false, string.Empty), "True",
                StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>明示的なCamera.Render経路でもカメラごとのRadial値を適用します。</summary>
        public static void ApplyForCamera(Camera camera)
        {
            if (camera == null)
                return;
            EnsureSubscribed();
            OnBeginCameraRendering(default, camera);
        }

        private static void OnCameraPreCull(Camera camera)
        {
            OnBeginCameraRendering(default, camera);
        }

        private static void OnBeginCameraRendering(ScriptableRenderContext context, Camera camera)
        {
            // 「どの層が何件消したか」の集計をフレーム境界で確定させます。Preview/Reflection
            // カメラで早期returnする前に呼ぶことで、描画されるフレームでは必ず1回通ります。
            OmniCullingDebug.BeginFrame();
            RestoreCameraScopedVisibility();
            RestoreCameraScopedBounds();
            RestoreSafeSortMode(camera);
            if (camera == null ||
                camera.cameraType == CameraType.Preview ||
                camera.cameraType == CameraType.Reflection)
            {
                return;
            }

            // このカメラのワープ元を解決します。優先順位は
            //   1. カメラ自身の RadialCamera（Game 等）
            //   2. RadialGlobalWarpSourceRegistry（Debug MiniMap の外部観察カメラ等。
            //      「カメラAの投影を適用した世界をカメラBから観察する」ための対応付け）
            //   3. Editor が供給する Scene View 用ドライバ（ActiveScaleCamera）
            // いずれも無ければ何もしません（干渉しない）。
            RadialCamera ownDriver = camera.GetComponent<RadialCamera>();
            RadialWarpSource source = ownDriver != null && ownDriver.enabled
                ? RadialWarpSource.Owner(ownDriver)
                : RadialWarpSource.None;

            if (!source.HasDriver)
            {
                if (!RadialGlobalWarpSourceRegistry.TryResolve(camera, out source))
                {
                    source = SceneViewDriverProvider != null
                        ? SceneViewDriverProvider(camera)
                        : RadialWarpSource.None;
                }
            }

            SceneViewLogicalRenderContext logicalContext =
                SceneViewLogicalContextProvider != null
                    ? SceneViewLogicalContextProvider(camera)
                    : SceneViewLogicalRenderContext.None;

            // ── 恒等（ワープ無効）か通常かを決める ──────────────────────
            //
            // ここで早期 return してはいけません。生成シェーダーの Properties 既定値は
            // Mode=2 / S=1 / R=10 なので、「一度も書き込まれていないマテリアル」は
            // 既定値のままワープします。さらに MPB と Shader.SetGlobal* に前回書いた値は
            // 誰も消してくれません。したがって無効化は「書かない」では実現できず、
            // 恒等値を能動的に配布するしかありません。
            //
            // 平行投影のScene Viewも、隠しRadialドライバが供給されている場合は同じ
            // 論理カーブを使います。ここで恒等化すると、対数側のCPU補助表示だけが残り、
            // GPU本体が標準座標のままカリングされて消えるためです。
            bool identity = !WarpEnabled || !source.HasDriver || camera.orthographic;

            // 恒等を選んだ判断材料を「決めた時点で」記録します。3条件はどれも描画後に
            // 読み直しても当時の値を復元できないため、Omni Debug Overlay は
            // 「どの層が隠したか」は言えても「なぜ恒等になったか」を言えませんでした。
            // 恒等分岐は ApplyLogicalMaterialCompatibility で Logical 配下の Radial 対象を
            // 丸ごと隠すので、原因を1行で読めることが切り分けの前提になります。
            OmniCullingDebug.NoteWarpMode(
                camera, identity, WarpEnabled, source.HasDriver, camera.orthographic);

            if (!identity||logicalContext.IsActive)
            {
                ApplySafeSortMode(camera);
            }

            WarpParameters parameters;
            if (identity)
            {
                if (OmniCullingDebug.DisableCulling)
                {
                    // 「シーンビュー(標準)」や平行投影でも全表示にします。恒等ワープでも
                    // 論理ピボット相対で描かれる対象があり、標準カリングは実座標を見るためです。
                    ApplyFailOpenCullingMatrix(camera, source.Driver);
                    UpdateClipPlaneOverride(camera, source.Driver);
                }
                else
                {
                    RestoreCullingMatrix(camera);
                    NoteStandardCullingMatrix(camera);

                    // 平行投影は放射ワープが恒等なので、描画座標＝実座標です。写像を挟まない分
                    // 論理 Near 平面をそのまま投影行列の near にでき、中央も四隅も厳密に一致します。
                    // それ以外の恒等（ワープ無効・ドライバ未解決）は従来どおり復元します。
                    if (camera.orthographic&&WarpEnabled&&source.HasDriver)
                    {
                        UpdateOrthographicNearClipOverride(camera, source.Driver);
                    }
                    else
                    {
                        NoteUnresolvedNearClip(camera, camera.orthographic);
                        RestoreClipPlaneOverride(camera);
                    }
                }

                // 恒等（自己中心・自身がドライバ・ワープ無効）では目の上書きは不要。
                // Observer分岐から抜けた場合に備えて必ず復元する。
                RestoreWorldToCameraOverride(camera);

                // ClearAll は forceRenderingOff = false しか書かない fail-open な操作です。
                // シェルカリング権限を持たないカメラも含め、ここは常に呼びます。呼ぶのをやめる
                // だけだと、最後に true を書かれた Renderer が消えたまま永久に残ります。
                RadialCullingSystem.ClearAll();

                parameters = CreateIdentityParameters(camera.transform.position);
            }
            else
            {
                RadialCamera driver = source.Driver;

                // 基準カメラ(Observer)モードでは、オブジェクトはRの論理位置を中心にワープして
                // 配置される一方、Unity標準のworldToCameraMatrixは描画カメラ自身の物理Transform
                // のままだと、Rとは無関係な基準になる。物理ピボットがピン留めされた瞬間に
                // 食い違い、画面が実際にテレポートして見える不具合を、目の位置もRを中心とした
                // 同じワープ規則で再構成することで解消する（TryResolveTrueEyeRenderPositionの
                // doc参照）。
                //
                // 自己中心（Scene View自身が中心）とOwner（Gameカメラ自身がドライバ）は、
                // 目＝ワープ中心が定義そのものなので上書きしてはいけない
                // （ShouldOverrideEyeForWarpCenterのdoc参照）。自己中心のdriverは隠しアンカー
                // GameObjectで、camera.transformとは別インスタンスのため、参照等価性
                // （driver.transform != camera.transform）だけでは正しく除外できない
                // （実機で確認済み: 自己中心モードでドラッグ中に画面が変形する不具合）。
                bool applyEyeOverride = false;
                Vector3 eyeRenderPosition = camera.transform.position;
                if (ShouldOverrideEyeForWarpCenter(in source, camera) &&
                    TryResolveTrueEyeRenderPosition(
                        camera, driver, in logicalContext, out eyeRenderPosition))
                {
                    ApplyWorldToCameraOverride(camera, eyeRenderPosition);
                    applyEyeOverride = true;
                }
                else
                {
                    RestoreWorldToCameraOverride(camera);
                }

                OmniCullingDebug.NoteEyeOverride(
                    camera, applyEyeOverride, driver != null ? driver.transform.position : Vector3.zero,
                    eyeRenderPosition);

                // cullingMatrix は camera.cullingMatrix でカメラごとにスコープされるため、
                // ワープ中心が描画中カメラ自身の位置と一致してさえいれば上書きしてよい。
                //
                // Scene View が基準カメラを借りる場合（Observer経路）は、ワープ中心と描画カメラの
                // 位置が異なります。ここで標準のカリングへ戻してはいけません。標準のカリングは
                // **ワープ前の実座標**を描画カメラ自身の錐台と比べるのに対し、実際の描画は
                // **ワープ後の座標**で行われるため、判定と描画が食い違い「視点を少し回すまで
                // オブジェクトが出てこない」取りこぼしになります。
                //
                // 代わりに UpdateObserverCullingMatrix を使います。includeUnwarpedCullingVolume
                // を立てると、ワープ後の逆写像ボリュームに加えて非ワープの錐台も和集合へ含めた
                // 保守的な箱を作るので（RadialObserverCulling.TryBuildCullingMatrix 参照）、
                // 標準カリングより落とす対象が必ず少ない fail-open 側になります。
                // Scene View 用ドライバ（RadialGlobalEditorDriver）は、まさにこれを期待して
                // includeUnwarpedCullingVolume: true を渡しています。
                bool centersAligned = AreCullingCentersAligned(camera, driver);
                if (source.ApplyCullingMatrixOverride && centersAligned)
                {
                    UpdateCullingMatrix(camera, driver);
                    UpdateClipPlaneOverride(camera,driver);
                }
                else if (source.ApplyConservativeObserverCulling)
                {
                    // Observerは中心一致時だけOwnerと同じnear/far補正を使います。
                    // 中心が異なる場合は基準カメラ中心の保守的なボリュームを使います。
                    if (centersAligned)
                    {
                        UpdateCullingMatrix(camera, driver);
                        UpdateClipPlaneOverride(camera,driver);
                    }
                    else
                    {
                        UpdateObserverCullingMatrix(
                            camera,
                            driver,
                            source.IncludeUnwarpedCullingVolume);
                        RestoreClipPlaneOverride(camera);
                    }
                }
                else
                {
                    RestoreCullingMatrix(camera);

                    RestoreClipPlaneOverride(camera);
                }


                // forceRenderingOff はカメラ非依存のグローバルなので、権限を持つカメラだけが
                // true を適用する。権限の無いカメラは「隠さない」側（fail-open）へ倒す。
                // false を書くことは他カメラの描画欠損を絶対に生まない（次に権限を持つカメラが
                // 自分の描画直前に再適用するため）。
                // RadialCullingSystemは平行投影を対象にせず即returnします。
                // そのまま呼ぶと、直前の透視Scene Viewが書いたforceRenderingOffが残り、
                // 平行投影のScene Viewでは球本体だけが永続的に消えます。平行投影と
                // シェルカリング権限のない観察カメラは、どちらもfail-openで解除します。
                // OmniCullingDebug.DisableCullingも同じくfail-open側（ClearAll）へ倒します。
                if (source.ApplyShellCulling&&!camera.orthographic&&
                    !OmniCullingDebug.DisableCulling)
                {
                    RadialCullingSystem.ApplyShellCulling(camera, driver);
                }
                else
                {
                    RadialCullingSystem.ClearAll();
                }

                ResolveWarpCenterHiLo(driver, out Vector3 pos, out Vector3 posLo);
                parameters = new WarpParameters
                {
                    CameraPos = new Vector4(pos.x, pos.y, pos.z, 0f),
                    CameraPosLo = new Vector4(posLo.x, posLo.y, posLo.z, 0f),
                    RadialScale = driver.EffectiveRadialScale,
                    Mode = (float)driver.mode,
                    LinearRadius = driver.linearRadius,
                    // driver.EffectiveViewScale（double、2^173級になり得る）を直接floatへ
                    // 落とさない。必ずEffectiveLog2ViewScale経由でfloat化する
                    // （Mをfloatとして直接GPUへ渡すとF=173でInfinityになる）。
                    // Clampは、FractionalBitsが将来的に極端な値へ誤設定された場合の
                    // 最終防波堤（通常運用では finite な小さい値にしかならない）。
                    Log2ViewScale = (float)Math.Clamp(driver.EffectiveLog2ViewScale, -1.0e6, 1.0e6),
                };

                // MotionVectors パスが前フレーム位置を同じカーブで写像するための中心。
                // 前フレーム側はhi/lo分割の対象外（下のResolveWarpCenterHiLoのdoc参照）。
                Vector3 prevPos = ResolvePrevWarpCenter(camera, pos);
                parameters.PrevCameraPos = new Vector4(prevPos.x, prevPos.y, prevPos.z, 0f);
            }

            // 非Radial（恒等ワープ）の通常Scene Viewでも、頂点は論理ピボット相対の
            // 局所座標として描かれる。一方でUnityのCPUカリングは遠方の絶対float Boundsを
            // 見るため、モードを問わず保守的なScene Viewカリングへ統一する。
            // カメラ追従Bounds（安全域外Rendererのカリング用Bounds）が、論理Scene View広域錐台
            // （上の`UpdateLogicalSceneViewCulling`）と同じ頂点を共有するための値です。
            // 論理コンテキストが無ければ0のままで、既存の挙動（カメラ位置そのものが頂点）と
            // 一致します（TryResolveLogicalSceneViewCullingOffsetのdoc参照）。
            Vector3 cullingAnchorOffset = Vector3.zero;
            if (logicalContext.IsActive)
            {
                UpdateLogicalSceneViewCulling(camera, in logicalContext);
                TryResolveLogicalSceneViewCullingOffset(in logicalContext, out cullingAnchorOffset);
            }

            if (s_Dirty)
            {
                RefreshTargets();
            }

            ApplyLogicalMaterialCompatibility(identity, camera);

            // TMPラベルは剛体アンカーで形を保ちますが、論理カメラがUnityの物理安全域を
            // 大きく外れると注釈の投影が画面全体を覆うことがあります。カメラ単位のMPB
            // フラグでラベルだけを抑制し、球本体や他のRadial Rendererは描画し続けます。
            bool rigidLabelsVisible = IsLogicalLabelViewportStable(camera, in logicalContext);

            // グローバルは対象 Renderer の有無に関わらず必ず出します。
            // フルスクリーンパスや Renderer Feature は s_Targets に載らず、
            // plain global 経路（RadialInject.hlsl）からしか値を受け取れません。
            WriteGlobalWarpParameters(in parameters);

            if (s_Targets.Count == 0 && s_TerrainTargets.Count == 0)
            {
                return;
            }

            s_Block ??= new MaterialPropertyBlock();

            // 遠景キャッシュ用のキー。位置は無効化半径の判定が担当するので、
            // ここでは「どのカメラか」と「カーブ形状」だけを見ます。
            Vector3 warpCenter = new Vector3(
                parameters.CameraPos.x, parameters.CameraPos.y, parameters.CameraPos.z);
            int curveKey = RadialFarFieldCache.MakeCurveKey(
                parameters.RadialScale, parameters.Mode,
                parameters.LinearRadius, parameters.Log2ViewScale);

            // beginCameraRendering はカメラ描画の直前に発火するため、ここで書いた
            // MaterialPropertyBlock はこのカメラの不透明描画で読み取られます。
            // カメラ順次描画のため、カメラごとに正しい値が反映されます。
            for (int i = s_Targets.Count - 1; i >= 0; i--)
            {
                Renderer r = s_Targets[i];
                if (r == null)
                {
                    s_Targets.RemoveAt(i);
                    continue;
                }

                EnsureRuntimeMaterialInstances(r);
                if(!TryResolveLogicalRenderPose(
                    r,camera,in logicalContext,out LogicalRenderPose pose)||
                    !LogicalRenderProxyRegistry.TryPrepare(
                        r,camera,in pose,cullingAnchorOffset,
                        out Renderer renderTarget,out LogicalPhysicalSafetyResult _))
                {
                    continue;
                }

                // 安全域外の対象は、TryPrepareがカリング用Boundsをカメラ周りへ上書きしている。
                // 描画対象は常に元Renderer自身なので、ここでの分岐は遠景キャッシュの可否だけ。
                bool usesProxy=LogicalRenderProxyRegistry.IsCullingBoundsOverridden(r);

                // 遠景キャッシュ: ベイクで「カメラが無効化半径δmax動くまで結果はほぼ不変」と
                // 判定された静的Rendererは、まだδmax以内ならMPB更新そのものを省略する。
                // カメラ・基準カメラ・カーブ形状もキーに含めないと、基準カメラの切替や
                // ワープ一時停止・パラメータ変更が遠景にだけ届かず画面が割れます
                // （identity分岐ではsource.Driverがnullになりますが、恒等ワープの配布元は
                // カメラごとに単一なのでnull同士の比較で正しく機能します）。
                if (!usesProxy&&!logicalContext.IsActive&&RadialFarFieldCache.ShouldSkipUpdate(
                        r, warpCenter, camera, source.Driver, curveKey))
                    continue;

                r.GetPropertyBlock(s_Block);
                WriteWarpParameters(s_Block, in parameters);
                WriteSceneViewLogicalObjectParameters(s_Block, in logicalContext, r.transform);
                if (RequiresDedicatedWorldSpaceConversion(r))
                {
                    ClearRadialTransformParameters(s_Block);
                    WarnCompatibilityOnce(
                        r,
                        OmniL10n.Tr(
                            "[Omni] '{0}' is a world-space {1}. RadialTransform requires dedicated vertex " +
                            "transformation, so this falls back to the normal float path.", r.name, r.GetType().Name));
                }
                else
                {
                    WriteCameraScopedRadialTransform(
                        s_Block,camera,source,in logicalContext,in pose,identity,
                        s_RigidAnchor.Contains(r), warpCenter);
                }
                WriteLabelVisibility(
                    s_Block,
                    !s_RigidAnchor.Contains(r) || rigidLabelsVisible);
                renderTarget.SetPropertyBlock(s_Block);
            }

            // 元Material単位で共有しているランタイムインスタンスへ、Rendererの数によらず
            // カメラ1つにつき1回だけ書く（対象数ではなく distinct Material 数に比例させる）。
            WriteMaterialParametersForCachedInstances(in parameters);

            // Terrain も同じ値を同じタイミングで配布します。Terrain 側の MPB には Unity 自身が
            // ハイトマップ関連（_TerrainHeightmapScale 等）を入れているため、Renderer と同様に
            // get → 追記 → set の read-modify-write で既存値を壊さないようにします。
            for (int i = s_TerrainTargets.Count - 1; i >= 0; i--)
            {
                Terrain t = s_TerrainTargets[i];
                if (t == null)
                {
                    s_TerrainTargets.RemoveAt(i);
                    continue;
                }

                t.GetSplatMaterialPropertyBlock(s_Block);
                WriteWarpParameters(s_Block, in parameters);
                WriteSceneViewLogicalObjectParameters(s_Block, in logicalContext, t.transform);
                // Terrain は地形そのもの（実体）なので剛体アンカーの対象外です。
                WriteCameraScopedRadialTransform(
                    s_Block, camera, source, in logicalContext, t.transform, identity,
                    rigidAnchor: false);
                t.SetSplatMaterialPropertyBlock(s_Block);
                if (!identity && t.drawTreesAndFoliage)
                {
                    s_CameraTerrainFoliage.Add((t, true));
                    t.drawTreesAndFoliage = false;
                    WarnCompatibilityOnce(
                        t,
                        OmniL10n.Tr(
                            "[Omni] '{0}''s Terrain surface renders in Radial mode, but tree/detail lacks " +
                            "dedicated transform support, so they are hidden on this camera.", t.name));
                }
            }
        }

        private static void ApplyLogicalMaterialCompatibility(bool identity, Camera camera)
        {
            if (identity)
            {
                if (Application.isPlaying)
                {
                    for (int i = 0; i < s_LogicalNonRadialTargets.Count; i++)
                    {
                        Renderer renderer = s_LogicalNonRadialTargets[i];
                        WarnCompatibilityOnce(
                            renderer,
                            renderer != null
                                ? OmniL10n.Tr(
                                    "[Omni] '{0}' is under a LogicalTransform but uses a non-Radial material. " +
                                    "The standard Camera shows the Transform snapshot from when Play started, " +
                                    "and does not follow Logical movement at runtime.", renderer.name)
                                : string.Empty);
                    }
                }

                // 標準Scene Viewでは逆に「Radial対応マテリアル」の方を隠します。
                // 対数Scene Viewが非対応マテリアルを隠すのと対称で、標準は標準マテリアルだけ、
                // 対数は対数マテリアルだけを映すことで、どちらの経路で描かれているのかが
                // 見た目で判別できるようにするためです。
                //
                // Scene Viewだけに限るのが要点です。identityはワープ無効・基準カメラ不在・
                // 平行投影でも真になるため、ここでカメラ種別を見ないとGame Viewや実行時カメラで
                // Radialマテリアルが軒並み消えます。
                //
                // 対象をLogicalTransform配下に絞るのも意図的です。LogicalTransformを持たない
                // 対象はidentityワープが恒等写像そのものなので標準マテリアルと同じ絵になり、
                // 隠しても診断上の意味がありません。
                if (camera != null && camera.cameraType == CameraType.SceneView)
                {
                    for (int i = 0; i < s_Targets.Count; i++)
                    {
                        Renderer renderer = s_Targets[i];
                        if (renderer == null ||
                            renderer.GetComponentInParent<LogicalTransform>(true) == null)
                        {
                            continue;
                        }

                        // 有限描画プロキシ（カリング用Boundsをカメラ周りへ寄せた対象）は
                        // ここでは触りません。OmniEditorSpatialBoundaryのEditor境界層が
                        // 「この経路は描く仕組み」として毎フレームforceRenderingOffを
                        // 解除しにくるため、隠しても層同士で奪い合いになるだけです。
                        // それらは安全域外＝標準Scene Viewのfar clip(10000m)より遠いので、
                        // 触らなくても奥行きクリップで見えません。
                        if (LogicalRenderProxyRegistry.IsCullingBoundsOverridden(renderer))
                        {
                            continue;
                        }

                        HideLogicalRendererForCamera(
                            renderer,
                            OmniL10n.Tr(
                                "[Omni] '{0}' uses a Radial-compatible material, so it is hidden in the " +
                                "standard Scene View. Switch to the logarithmic (Radial) Scene View.", renderer.name));
                    }

                    for (int i = 0; i < s_TerrainTargets.Count; i++)
                    {
                        Terrain terrain = s_TerrainTargets[i];
                        if (terrain == null ||
                            terrain.GetComponentInParent<LogicalTransform>(true) == null)
                        {
                            continue;
                        }

                        HideLogicalTerrainForCamera(
                            terrain,
                            OmniL10n.Tr(
                                "[Omni] '{0}' uses a Radial-compatible Terrain material, so it is hidden in " +
                                "the standard Scene View. Switch to the logarithmic (Radial) Scene View.", terrain.name));
                    }
                }

                return;
            }

            // 以前はScene Viewカメラだけここで早期returnし、Radial非対応マテリアルの
            // 非表示化・警告を素通ししていた。対数(Radial) Scene Viewで見えているのに
            // 実はワープしていない（マテリアルが未対応のまま）というユーザーから見て
            // 気付きようのない状態を生んでいたため、Game View/実行時カメラと同じ扱いへ揃える。
            // 「カリング全オフ」（OmniCullingDebug.DisableCulling）はHideLogicalRendererForCamera
            // 側で見ているので、Scene Viewでも従来通りいつでも強制全表示へ戻せる。

            // Radialタグ／旧CameraPosプロパティだけを持つ生成シェーダーは、ワープ自体は
            // できても新しいカメラ単位RadialTransformを解釈できません。Logical対象を
            // Transformスナップショット位置で誤表示しないよう、明示対応プロパティが無ければ
            // このカメラだけ非表示にします。
            for (int i = 0; i < s_Targets.Count; i++)
            {
                Renderer renderer = s_Targets[i];
                if (renderer == null ||
                    renderer.GetComponentInParent<LogicalTransform>(true) == null ||
                    SupportsLogicalRadialMaterial(renderer.sharedMaterials))
                {
                    continue;
                }

                HideLogicalRendererForCamera(
                    renderer,
                    OmniL10n.Tr(
                        "[Omni] '{0}' is under a LogicalTransform, but its material does not support " +
                        "RadialTransform, so it is hidden on the Radial camera. Change it to a shader that " +
                        "supports _RadialGlobal_UseRadialTransform.", renderer.name));
            }

            for (int i = 0; i < s_TerrainTargets.Count; i++)
            {
                Terrain terrain = s_TerrainTargets[i];
                if (terrain == null || terrain.materialTemplate == null ||
                    terrain.GetComponentInParent<LogicalTransform>(true) == null ||
                    terrain.materialTemplate.HasProperty(s_UseRadialTransformId))
                {
                    continue;
                }

                HideLogicalTerrainForCamera(
                    terrain,
                    OmniL10n.Tr(
                        "[Omni] '{0}' is under a LogicalTransform, but its Terrain material does not " +
                        "support RadialTransform, so it is hidden on the Radial camera.", terrain.name));
            }

            // ここから下は「Radialシェーダーを一切使っていない」対象です。上の2ループは
            // s_Targets／s_TerrainTargetsを見ますが、RefreshTargetsはRadialシェーダーを使う
            // ものだけをそちらへ入れるため、URP/Litのような完全非対応マテリアルは
            // s_LogicalNonRadial*側にしか現れません。上のループだけでは1件も拾えず、
            // 「対数モードなのに素の位置で描かれ続ける」状態を検知できませんでした。
            for (int i = 0; i < s_LogicalNonRadialTargets.Count; i++)
            {
                HideLogicalRendererForCamera(
                    s_LogicalNonRadialTargets[i],
                    s_LogicalNonRadialTargets[i] != null
                        ? OmniL10n.Tr(
                            "[Omni] '{0}' is under a LogicalTransform, but its material does not support " +
                            "Radial, so it is hidden on the Radial camera. Generate and apply one via Omni " +
                            "Manager's \"Materials\"/\"Shaders\" tabs.", s_LogicalNonRadialTargets[i].name)
                        : string.Empty);
            }

            for (int i = 0; i < s_LogicalNonRadialTerrainTargets.Count; i++)
            {
                HideLogicalTerrainForCamera(
                    s_LogicalNonRadialTerrainTargets[i],
                    s_LogicalNonRadialTerrainTargets[i] != null
                        ? OmniL10n.Tr(
                            "[Omni] '{0}' is under a LogicalTransform, but its Terrain material does not " +
                            "support Radial, so it is hidden on the Radial camera.", s_LogicalNonRadialTerrainTargets[i].name)
                        : string.Empty);
            }
        }

        private static void HideLogicalRendererForCamera(Renderer renderer, string message)
        {
            if (renderer == null || renderer.forceRenderingOff ||
                OmniCullingDebug.DisableCulling)
            {
                return;
            }

            renderer.forceRenderingOff = true;
            s_CameraHiddenLogicalRenderers.Add(renderer);
            OmniCullingDebug.NoteHidden(renderer, OmniHideLayer.MaterialCompatibility);
            WarnCompatibilityOnce(renderer, message);
        }

        private static void HideLogicalTerrainForCamera(Terrain terrain, string message)
        {
            if (terrain == null || OmniCullingDebug.DisableCulling)
            {
                return;
            }

            s_CameraHiddenLogicalTerrains.Add(
                (terrain, terrain.drawHeightmap, terrain.drawTreesAndFoliage));
            terrain.drawHeightmap = false;
            terrain.drawTreesAndFoliage = false;
            WarnCompatibilityOnce(terrain, message);
        }

        private static bool RequiresDedicatedWorldSpaceConversion(Renderer renderer)
        {
            if (renderer is LineRenderer line && line.useWorldSpace)
            {
                return true;
            }

            if (renderer is TrailRenderer)
            {
                return true;
            }

            if (renderer is ParticleSystemRenderer particleRenderer &&
                particleRenderer.TryGetComponent(out ParticleSystem particleSystem))
            {
                ParticleSystem.MainModule main = particleSystem.main;
                return main.simulationSpace != ParticleSystemSimulationSpace.Local;
            }

            return false;
        }

        private static void WarnCompatibilityOnce(UnityEngine.Object context, string message)
        {
            if (context == null || string.IsNullOrEmpty(message) ||
                !s_CompatibilityWarnings.Add(context.GetEntityId()))
            {
                return;
            }

            Debug.LogWarning(message, context);
        }

        /// <summary>
        /// 1 フレーム・1 カメラ分のワープ設定です。Renderer 用ループと Terrain 用ループが
        /// まったく同じ値を書くことを型で保証するために切り出しています。
        /// </summary>
        internal struct WarpParameters
        {
            public Vector4 CameraPos;
            /// <summary>
            /// <see cref="CameraPos"/>のfloat32表現からこぼれた残差です（<see cref="ResolveWarpCenterHiLo"/>参照）。
            /// PrevCameraPosには同種のLo値を持ちません（MotionVectorsは時間的再投影の誤差を
            /// 別途許容する設計のため、対称化していません）。
            /// </summary>
            public Vector4 CameraPosLo;
            public Vector4 PrevCameraPos;
            public float RadialScale;
            public float Mode;
            public float LinearRadius;
            public float Log2ViewScale;
        }

        /// <summary>
        /// Renderer の sharedMaterials 中の Radial マテリアルを、元Materialごとに共有する
        /// ランタイムインスタンスへ差し替えます（初回のみ。以降は早期returnで素通り）。
        /// 値の書き込みは行いません（<see cref="WriteMaterialParametersForCachedInstances"/> が担当）。
        /// </summary>
        private static void EnsureRuntimeMaterialInstances(Renderer renderer)
        {
            // ── エディットモードでは差し替えない ──
            //
            // この差し替えは「一部の URP バリアントが MPB を尊重しない」場合の保険ですが、
            // その用途は既に二重化されています。WriteWarpParameters が同じ値を
            // Shader.SetGlobal* にも書いており、手書き経路（RadialInject.hlsl の plain global）は
            // そちらを読みます。ShaderGraph 経路（UnityPerMaterial）は MPB が正規の経路で、
            // MPB を持つ Renderer は SRP Batcher から外れるだけで値は正しく効きます。
            //
            // 一方で、SceneView は常時再描画されるため、この差し替えと復元は
            // エディタで毎フレーム走ります。上の EnsureSubscribed のコメントにあるとおり
            // これが本コードベース最大のマテリアル参照破壊リスクなので、
            // 得るものが無いエディットモードでは走らせません。
            if (!Application.isPlaying)
                return;

            if (renderer == null || s_RuntimeOriginalMaterials.ContainsKey(renderer))
                return;

            Material[] originals = renderer.sharedMaterials;
            if (originals == null || originals.Length == 0)
                return;

            Material[] runtime = (Material[])originals.Clone();
            bool changed = false;
            for (int i = 0; i < originals.Length; i++)
            {
                Material original = originals[i];
                if (original == null || !IsRadialMaterial(original) || !original.HasProperty(s_PosId))
                    continue;

                runtime[i] = GetOrCreateSharedRuntimeInstance(original);
                changed = true;
            }

            if (!changed)
                return;

            s_RuntimeOriginalMaterials[renderer] = originals;
            renderer.sharedMaterials = runtime;
        }

        /// <summary>
        /// 元Materialに対応するランタイムインスタンスを返します。無ければ生成してキャッシュします。
        /// </summary>
        private static Material GetOrCreateSharedRuntimeInstance(Material original)
        {
            if (s_RuntimeMaterialInstanceCache.TryGetValue(original, out Material instance) &&
                instance != null)
            {
                return instance;
            }

            instance = new Material(original)
            {
                name = original.name + " (Omni Runtime)"
            };
            s_RuntimeMaterialInstanceCache[original] = instance;
            return instance;
        }

        /// <summary>
        /// キャッシュ済みの全ランタイムインスタンスへ、カメラ1つにつき1回だけパラメータを書きます。
        /// </summary>
        private static void WriteMaterialParametersForCachedInstances(in WarpParameters parameters)
        {
            foreach (Material instance in s_RuntimeMaterialInstanceCache.Values)
            {
                if (instance == null || !instance.HasProperty(s_PosId))
                    continue;

                // Non-persistent shared instances are used because some URP shader
                // variants do not honor MPB overrides for plain material uniforms.
                instance.SetVector(s_PosId, parameters.CameraPos);
                instance.SetVector(s_PosLoId, parameters.CameraPosLo);
                instance.SetFloat(s_ScaleId, parameters.RadialScale);
                instance.SetFloat(s_ModeId, parameters.Mode);
                instance.SetFloat(s_LinearR, parameters.LinearRadius);
                instance.SetVector(s_PrevPosId, parameters.PrevCameraPos);
                instance.SetFloat(s_Log2ViewScaleId, parameters.Log2ViewScale);
            }
        }

        private static void RestoreRuntimeMaterialInstances()
        {
            foreach (KeyValuePair<Renderer, Material[]> pair in s_RuntimeOriginalMaterials)
            {
                if (pair.Key != null)
                    pair.Key.sharedMaterials = pair.Value;
            }

            foreach (Material instance in s_RuntimeMaterialInstanceCache.Values)
            {
                if (instance == null)
                    continue;

                if (Application.isPlaying)
                    UnityEngine.Object.Destroy(instance);
                else
                    UnityEngine.Object.DestroyImmediate(instance);
            }

            s_RuntimeMaterialInstanceCache.Clear();
            s_RuntimeOriginalMaterials.Clear();
        }

        private static void OnEndCameraRendering(
            ScriptableRenderContext context, Camera camera)
        {
            // Renderer.boundsはこの後にUnityが実行するScene Viewの選択・Gizmo等でも参照されます。
            // ここで戻すと巨大Transformが再びネイティブソートへ入り、distanceForSortがInfinityに
            // なります。次のOnBeginCameraRendering冒頭で必ず復元してから、そのカメラに必要な
            // Boundsを再適用するため、カメラ間の状態は混ざりません。
            RestoreCameraScopedVisibility();
            RestoreSafeSortMode(camera);

            // 通常のRadialワープ（cullingMatrix / projectionMatrix の上書き）は、次に
            // OnBeginCameraRenderingが発火するまで上書きされたままになる設計です。Game
            // ビュー等は次の描画までの間に何もこの値を読まないため実害がありませんが、
            // Scene Viewカメラは違います——選択アウトラインの描画や、マウス移動・
            // オーバーレイ配置等のGUIViewイベント処理が、次の描画を待たずに同じフレーム内で
            // camera.projectionMatrix を使って画面座標を再計算するため、上書きされた
            // ワープ後の投影行列のままだと巨大LogicalTransform選択時のフラスタム外エラーや
            // "Screen position out of view frustum"（GUIView:ProcessEvent）が発生します。
            // Scene Viewカメラに限り、描画完了時点で必ず標準状態へ戻します
            // （次のOnBeginCameraRenderingで改めて上書きされるため、描画結果自体は変わりません）。
            if(camera!=null&&s_LogicalSceneViewCullingOverridden.Contains(camera))
            {
                RestoreCullingMatrix(camera);
            }

            if (camera != null && camera.cameraType == CameraType.SceneView)
            {
                RestoreClipPlaneOverride(camera);
            }

            if (!Application.isPlaying)
                RestoreRuntimeMaterialInstances();
        }

        private static void RestoreCameraScopedVisibility()
        {
            for (int i = 0; i < s_CameraHiddenLogicalRenderers.Count; i++)
            {
                Renderer renderer = s_CameraHiddenLogicalRenderers[i];
                if (renderer != null)
                {
                    if(!LogicalRenderProxyRegistry.IsSourceSuppressed(renderer))
                    {
                        renderer.forceRenderingOff=false;
                    }
                }
            }

            s_CameraHiddenLogicalRenderers.Clear();
            for (int i = 0; i < s_CameraHiddenLogicalTerrains.Count; i++)
            {
                var state = s_CameraHiddenLogicalTerrains[i];
                if (state.Terrain != null)
                {
                    state.Terrain.drawHeightmap = state.Heightmap;
                    state.Terrain.drawTreesAndFoliage = state.Foliage;
                }
            }

            s_CameraHiddenLogicalTerrains.Clear();
            for (int i = 0; i < s_CameraTerrainFoliage.Count; i++)
            {
                var state = s_CameraTerrainFoliage[i];
                if (state.Terrain != null)
                {
                    state.Terrain.drawTreesAndFoliage = state.Foliage;
                }
            }

            s_CameraTerrainFoliage.Clear();
        }

        /// <summary>
        /// 巨大な論理Renderer用に、Unityネイティブのソート距離が有限となる代理Boundsを作ります。
        /// 通常のfloat安全域に収まるRendererではfalseを返し、標準Boundsを維持します。
        /// </summary>
        internal static bool TryBuildSafeSortBounds(
            Camera camera,in RadialTransform radialTransform,in Bounds localBounds,out Bounds safeBounds)
        {
            safeBounds=default;
            if (camera==null||!IsFinite(camera.transform.position)||
                !IsFinite(localBounds.center)||!IsFinite(localBounds.extents))
            {
                return false;
            }

            double positionScale=Math.Pow(2.0,radialTransform.RelativePositionExponent);
            double basisScale=Math.Pow(2.0,radialTransform.BasisExponent);
            if (!double.IsFinite(positionScale)||!double.IsFinite(basisScale))
            {
                return false;
            }

            Vector3 relative=radialTransform.RelativePositionMantissa;
            Vector4 row0=radialTransform.BasisRow0;
            Vector4 row1=radialTransform.BasisRow1;
            Vector4 row2=radialTransform.BasisRow2;
            Vector3 center=localBounds.center;
            Vector3 extents=localBounds.extents;

            double centerX=relative.x*positionScale+
                (row0.x*center.x+row0.y*center.y+row0.z*center.z)*basisScale;
            double centerY=relative.y*positionScale+
                (row1.x*center.x+row1.y*center.y+row1.z*center.z)*basisScale;
            double centerZ=relative.z*positionScale+
                (row2.x*center.x+row2.y*center.y+row2.z*center.z)*basisScale;
            double maximumX=Math.Abs(centerX)+
                (Math.Abs(row0.x)*extents.x+Math.Abs(row0.y)*extents.y+
                 Math.Abs(row0.z)*extents.z)*basisScale;
            double maximumY=Math.Abs(centerY)+
                (Math.Abs(row1.x)*extents.x+Math.Abs(row1.y)*extents.y+
                 Math.Abs(row1.z)*extents.z)*basisScale;
            double maximumZ=Math.Abs(centerZ)+
                (Math.Abs(row2.x)*extents.x+Math.Abs(row2.y)*extents.y+
                 Math.Abs(row2.z)*extents.z)*basisScale;
            double maximumComponent=Math.Max(maximumX,Math.Max(maximumY,maximumZ));
            if (!double.IsFinite(maximumComponent)||maximumComponent<=MaxSafeSortComponent)
            {
                return false;
            }

            Vector3 safeCenter=Vector3.zero;

            safeBounds=new Bounds(
                safeCenter,Vector3.one*(MaxFarClipPlane*2.0f));
            return IsFinite(safeBounds.center)&&IsFinite(safeBounds.extents)&&
                float.IsFinite(safeBounds.extents.sqrMagnitude);
        }

        private static void RestoreCameraScopedBounds()
        {
            // 有限描画プロキシ移行前のライフサイクル入口との互換用no-opです。
        }

        /// <summary>
        /// Radial描画ではワープ前の巨大Transform距離によるソートを避けます。
        /// 不透明は距離順を使わず、透明は距離二乗ではなく前方軸への射影を使います。
        /// </summary>
        internal static void ApplySafeSortMode(Camera camera)
        {
            if (camera==null||s_CameraSortStates.ContainsKey(camera))
            {
                return;
            }

            s_CameraSortStates.Add(camera,new CameraSortState(camera));
            camera.opaqueSortMode=OpaqueSortMode.NoDistanceSort;
            camera.transparencySortMode=TransparencySortMode.CustomAxis;
            camera.transparencySortAxis=camera.transform.forward;
        }

        /// <summary>描画前に退避したカメラの標準ソート設定を復元します。</summary>
        internal static void RestoreSafeSortMode(Camera camera)
        {
            if (camera==null||!s_CameraSortStates.Remove(camera,out CameraSortState state))
            {
                return;
            }

            camera.opaqueSortMode=state.OpaqueSortMode;
            camera.transparencySortMode=state.TransparencySortMode;
            camera.transparencySortAxis=state.TransparencySortAxis;
        }

        private static void RestoreAllCameraSortModes()
        {
            if (s_CameraSortStates.Count==0)
            {
                return;
            }

            var cameras=new List<Camera>(s_CameraSortStates.Keys);
            for (int i=0;i<cameras.Count;i++)
            {
                RestoreSafeSortMode(cameras[i]);
            }
        }

        /// <summary>
        /// ワープを行わない（恒等）ときに配布する <see cref="WarpParameters"/> を組み立てます。
        /// </summary>
        /// <remarks>
        /// 恒等値は「書かない」では実現できず能動的に配布するしかないため（<c>identity</c> 分岐の
        /// コメント参照）、値の定義が散らばると片方だけ古くなって「一部だけワープする」という
        /// 追いにくい不整合になります。定義はここ 1 箇所に置き、
        /// <see cref="WriteIdentityWarpParameters"/> とカメラ描画側の両方から共用します。
        /// </remarks>
        private static WarpParameters CreateIdentityParameters(Vector3 cameraPos)
        {
            return new WarpParameters
            {
                CameraPos = new Vector4(cameraPos.x, cameraPos.y, cameraPos.z, 0f),
                CameraPosLo = Vector4.zero,
                PrevCameraPos = new Vector4(cameraPos.x, cameraPos.y, cameraPos.z, 0f),
                RadialScale = 1f,
                Mode = IdentityModeValue,
                LinearRadius = 10f,
                Log2ViewScale = 0f, // log2(1) = M=1（無変換）
            };
        }

        /// <summary>
        /// 恒等ワープのパラメータを <see cref="MaterialPropertyBlock"/> へ書き出します。
        /// </summary>
        /// <remarks>
        /// <para>
        /// Radial マテリアルを載せたまま<b>ワープさせたくない</b> Renderer のための入口です。
        /// Scene View の比較表示が、ワープ前の位置に実物と同じマテリアルでプロキシを置くために
        /// 使います（<c>LogicalLinearReferenceMeshRenderer.EnsureStandardProxy</c>）。
        /// </para>
        /// <para>
        /// <see cref="IdentityModeValue"/> のとき <c>RadialWarp.hlsl</c> は入力座標をそのまま
        /// 返すため、ワープ中心の指定には意味がありません。呼び出し側が中心を知らなくても
        /// 正しく恒等になるよう、引数は取りません。
        /// </para>
        /// <para>
        /// この呼び出しは <see cref="SetWarpExcluded"/> と対で使ってください。除外していないと、
        /// 次の収集で <c>s_Targets</c> に載って <c>beginCameraRendering</c> がワープ値で
        /// 上書きします。
        /// </para>
        /// </remarks>
        public static void WriteIdentityWarpParameters(MaterialPropertyBlock block)
        {
            if (block == null)
            {
                return;
            }

            WriteWarpParameters(block, CreateIdentityParameters(Vector3.zero));
        }

        /// <summary>
        /// 仮想論理Scene View用のオブジェクト相対原点をMPBへ書き込みます。
        /// 対象がLogicalTransformを持たない場合も描画は続行し、既存float位置からの
        /// Hi/Lo相対値を渡します。
        /// </summary>
        private static void WriteSceneViewLogicalObjectParameters(
            MaterialPropertyBlock block, in SceneViewLogicalRenderContext context, Transform transform)
        {
            if (block == null || !context.IsActive ||
                !context.TryGetObjectRelativeHiLo(transform, out Vector3 hi, out Vector3 lo, out bool _))
            {
                block?.SetFloat(s_UseObjectRelativeId, 0.0f);
                block?.SetVector(s_ObjectRelativeHiId, Vector4.zero);
                block?.SetVector(s_ObjectRelativeLoId, Vector4.zero);
                return;
            }

            block.SetFloat(s_UseObjectRelativeId, 1.0f);
            block.SetVector(s_ObjectRelativeHiId, new Vector4(hi.x, hi.y, hi.z, 0.0f));
            block.SetVector(s_ObjectRelativeLoId, new Vector4(lo.x, lo.y, lo.z, 0.0f));
        }

        private static void WriteCameraScopedRadialTransform(
            MaterialPropertyBlock block,
            Camera camera,
            in RadialWarpSource source,
            in SceneViewLogicalRenderContext logicalContext,
            Transform target,
            bool identity,
            bool rigidAnchor,
            Vector3 warpCenter = default)
        {
            if(block==null||target==null||
                !LogicalRenderPose.TryResolve(target,out LogicalRenderPose pose))
            {
                ClearRadialTransformParameters(block);
                return;
            }

            WriteCameraScopedRadialTransform(
                block,camera,source,in logicalContext,in pose,identity,rigidAnchor,warpCenter);
        }

        private static void WriteCameraScopedRadialTransform(
            MaterialPropertyBlock block,Camera camera,in RadialWarpSource source,
            in SceneViewLogicalRenderContext logicalContext,in LogicalRenderPose pose,
            bool identity,bool rigidAnchor,Vector3 warpCenter=default)
        {
            if(block==null)
            {
                return;
            }

            if (TryCreateCameraScopedRadialTransform(
                    camera,source,in logicalContext,in pose,out RadialTransform radialTransform))
            {
                WriteRadialTransformParameters(block, in radialTransform);
                WriteRigidAnchorParameters(
                    block,in source,in radialTransform,rigidAnchor&&!identity,warpCenter);
            }
            else
            {
                ClearRadialTransformParameters(block);
            }
        }

        internal static bool TryCreateCameraScopedRadialTransform(
            Camera camera,in RadialWarpSource source,
            in SceneViewLogicalRenderContext logicalContext,Transform target,
            out RadialTransform radialTransform)
        {
            radialTransform=default;
            if (camera==null||target==null)
            {
                return false;
            }

            if(!LogicalRenderPose.TryResolve(target,out LogicalRenderPose pose))
            {
                return false;
            }

            return TryCreateCameraScopedRadialTransform(
                camera,source,in logicalContext,in pose,out radialTransform);
        }

        internal static bool TryCreateCameraScopedRadialTransform(
            Camera camera,in RadialWarpSource source,
            in SceneViewLogicalRenderContext logicalContext,in LogicalRenderPose pose,
            out RadialTransform radialTransform)
        {
            radialTransform=default;
            if(camera==null)
            {
                return false;
            }

            if(source.IsSelfCentered&&logicalContext.IsActive&&
                !logicalContext.IsComparisonMode&&
                logicalContext.TryGetLogicalCameraPosition(
                    camera.transform,out LogicalPosition3 selfCenteredLogicalCameraPosition))
            {
                return RadialTransform.TryCreate(
                    selfCenteredLogicalCameraPosition,in pose,out radialTransform);
            }

            if (source.HasDriver&&source.Driver!=null)
            {
                if(LogicalRenderPose.TryResolve(
                    source.Driver.transform,out LogicalRenderPose centerPose)&&
                    centerPose.TryGetLogicalPosition(out LogicalPosition3 driverCenter))
                {
                    return RadialTransform.TryCreate(driverCenter,in pose,out radialTransform);
                }

                return false;
            }

            if (logicalContext.IsActive&&
                logicalContext.TryGetLogicalCameraPosition(
                    camera.transform,out LogicalPosition3 logicalCameraPosition))
            {
                return RadialTransform.TryCreate(
                    logicalCameraPosition,in pose,out radialTransform);
            }

            if(LogicalRenderPose.TryResolve(
                camera.transform,out LogicalRenderPose cameraPose)&&
                cameraPose.TryGetLogicalPosition(out LogicalPosition3 cameraCenter))
            {
                return RadialTransform.TryCreate(cameraCenter,in pose,out radialTransform);
            }

            return false;
        }

        /// <summary>
        /// カスタムRenderer向けに、カメラ単位の一時RadialTransformをMPBへ書き込みます。
        /// </summary>
        public static void WriteRadialTransformParameters(
            MaterialPropertyBlock block, in RadialTransform radialTransform)
        {
            if (block == null)
            {
                return;
            }

            block.SetFloat(s_UseRadialTransformId, 1.0f);
            Vector3 relative = radialTransform.RelativePositionMantissa;
            block.SetVector(
                s_RadialTransformRelativeId,
                new Vector4(relative.x, relative.y, relative.z, 0.0f));
            block.SetVector(
                s_RadialTransformExponentsId,
                new Vector4(
                    radialTransform.RelativePositionExponent,
                    radialTransform.BasisExponent,
                    0.0f,
                    radialTransform.PrecisionGuaranteed ? 1.0f : 0.0f));
            block.SetVector(s_RadialTransformBasisRow0Id, radialTransform.BasisRow0);
            block.SetVector(s_RadialTransformBasisRow1Id, radialTransform.BasisRow1);
            block.SetVector(s_RadialTransformBasisRow2Id, radialTransform.BasisRow2);
            block.SetVector(s_RadialTransformNormalRow0Id, radialTransform.NormalRow0);
            block.SetVector(s_RadialTransformNormalRow1Id, radialTransform.NormalRow1);
            block.SetVector(s_RadialTransformNormalRow2Id, radialTransform.NormalRow2);

            // 剛体アンカーは既定でOFF。ONにするのはWriteRigidAnchorParametersだけです。
            // ここで毎回0を書かないと、前フレーム/前カメラで立てたフラグがMPBに居座り、
            // 剛体指定を外したはずのRendererが剛体のまま描かれます。
            block.SetFloat(s_UseRigidAnchorId, 0.0f);
            block.SetFloat(s_LabelVisibleId, 1.0f);
        }

        /// <summary>
        /// 論理Scene ViewでTMPラベルを表示できるカメラ状態かを判定します。
        /// </summary>
        /// <remarks>
        /// <para>
        /// ラベルは注釈であり、球本体の遠景表示とは異なります。論理カメラが
        /// <see cref="LogicalPhysicalSafety.Limit"/>の外へ出ると、Unityの物理Scene View
        /// 位置は原点へピン留めされ、剛体アンカー後のラベル矩形を安定して読めません。
        /// その状態ではラベルだけを隠し、論理座標の移動・球本体の描画は維持します。
        /// </para>
        /// <para>
        /// 通常のGameカメラ、または論理コンテキストを使わないScene Viewでは常に表示可です。
        /// </para>
        /// </remarks>
        /// <param name="camera">判定対象カメラ。nullなら表示不可です。</param>
        /// <param name="context">カメラへ供給されている論理Scene Viewコンテキスト。</param>
        /// <returns>ラベルを描画可能ならtrueです。</returns>
        internal static bool IsLogicalLabelViewportStable(
            Camera camera, in SceneViewLogicalRenderContext context)
        {
            if (!context.IsActive)
            {
                return true;
            }

            if (camera == null ||
                !context.TryGetLogicalCameraPosition(
                    camera.transform, out LogicalPosition3 logicalCameraPosition))
            {
                return false;
            }

            double3 value = new double3(
                logicalCameraPosition.Value.X.ToDouble(),
                logicalCameraPosition.Value.Y.ToDouble(),
                logicalCameraPosition.Value.Z.ToDouble());
            if (!math.all(math.isfinite(value)))
            {
                return false;
            }

            double limit = LogicalPhysicalSafety.Limit;
            if (!double.IsFinite(limit) || limit <= 0.0)
            {
                return false;
            }

            return math.cmax(math.abs(value)) <= limit;
        }

        /// <summary>カメラ単位のTMPラベル表示フラグをMPBへ書き込みます。</summary>
        /// <param name="block">対象RendererのMPB。nullなら何もしません。</param>
        /// <param name="visible">ラベルを表示するかどうか。</param>
        private static void WriteLabelVisibility(MaterialPropertyBlock block, bool visible)
        {
            block?.SetFloat(s_LabelVisibleId, visible ? 1.0f : 0.0f);
        }

        /// <summary>
        /// 剛体アンカーワープのパラメータをMPBへ書き込みます。
        /// </summary>
        /// <remarks>
        /// <para>
        /// アンカーの基準には、必ずGPUへ配布したワープ中心（<c>_RadialGlobal_CameraPos</c>）
        /// そのものを使います。<c>ResolveWarpCenterHiLo</c> は
        /// <c>hi = driver.transform.position</c> / <c>lo = 0</c> を返すので両者は一致しますが、
        /// ここで独自に中心を導出し直すと、将来hi/lo分割が変わったときに剛体側だけズレます。
        /// </para>
        /// <para>
        /// 倍率は<see cref="RadialSettings.TryProject"/>が返す等方倍率のlog2として渡します。
        /// 倍率そのものをfloatで渡してはいけません（View Scaleが2^173級になり得るのと同じ理由で
        /// Infinityになります）。シェーダー側は<c>basisExponent + log2Scale</c>という指数の加算で
        /// 合成するため、巨大スケール×極小倍率でも中間値が壊れません。
        /// </para>
        /// </remarks>
        private static void WriteRigidAnchorParameters(
            MaterialPropertyBlock block,
            in RadialWarpSource source,
            in RadialTransform radialTransform,
            bool rigidAnchor,
            Vector3 warpCenter)
        {
            if (!rigidAnchor || !source.HasDriver)
            {
                return;
            }

            // RelativePositionMantissa は RelativePositionExponent で正規化済みなので復元する。
            double positionScale = Math.Pow(2.0, radialTransform.RelativePositionExponent);
            Vector3 mantissa = radialTransform.RelativePositionMantissa;
            double3 relative = new double3(mantissa.x, mantissa.y, mantissa.z) * positionScale;
            if (!math.all(math.isfinite(relative)))
            {
                return;
            }

            // カーブはドライバから作る。WarpParameters.Log2ViewScale から ViewScale を復元すると
            // 2^173級で Infinity になり、RadialSettings が既定値1.0へ丸めてしまう。
            RadialSettings settings = RadialSettings.FromDriver(source.Driver);
            if (!settings.TryProject(relative, out double3 mapped, out double scaleFactor) ||
                !math.all(math.isfinite(mapped)) ||
                double.IsNaN(scaleFactor) || double.IsInfinity(scaleFactor) || scaleFactor <= 0.0)
            {
                return;
            }

            var anchor = new Vector4(
                warpCenter.x + (float)mapped.x,
                warpCenter.y + (float)mapped.y,
                warpCenter.z + (float)mapped.z,
                0.0f);
            float log2Scale = (float)(Math.Log(scaleFactor) * InverseNaturalLogOfTwo);
            if (!IsFinite(anchor) || !float.IsFinite(log2Scale))
            {
                return;
            }

            block.SetFloat(s_UseRigidAnchorId, 1.0f);
            block.SetVector(s_RigidAnchorWSId, anchor);
            block.SetFloat(s_RigidAnchorLog2ScaleId, log2Scale);
        }

        private const double InverseNaturalLogOfTwo = 1.4426950408889634;

        private static bool IsFinite(Vector4 value)
        {
            return float.IsFinite(value.x) && float.IsFinite(value.y) &&
                float.IsFinite(value.z) && float.IsFinite(value.w);
        }

        private static bool IsFinite(Vector3 value)
        {
            return float.IsFinite(value.x)&&float.IsFinite(value.y)&&float.IsFinite(value.z);
        }

        /// <summary>MPBから一時RadialTransformの使用フラグを解除します。</summary>
        /// <remarks>
        /// 剛体アンカーは<c>_RadialGlobal_RadialTransform*</c>のサブモードなので、ここで
        /// 一緒に解除します。片方だけ残すと、恒等化したカメラで剛体指定が居座ります。
        /// </remarks>
        public static void ClearRadialTransformParameters(MaterialPropertyBlock block)
        {
            block?.SetFloat(s_UseRadialTransformId, 0.0f);
            block?.SetFloat(s_UseRigidAnchorId, 0.0f);
            block?.SetFloat(s_LabelVisibleId, 1.0f);
        }
        private static bool SupportsLogicalRadialMaterial(Material[] materials)
        {
            if (materials == null || materials.Length == 0)
            {
                return false;
            }

            for (int i = 0; i < materials.Length; i++)
            {
                Material material = materials[i];
                if (material == null ||
                    !material.HasProperty(s_UseObjectRelativeId) ||
                    !material.HasProperty(s_UseRadialTransformId))
                {
                    return false;
                }
            }

            return true;
        }

        internal static void WriteWarpParameters(
            MaterialPropertyBlock block, in WarpParameters parameters)
        {
            block.SetVector(s_PosId, parameters.CameraPos);
            block.SetVector(s_PosLoId, parameters.CameraPosLo);
            block.SetFloat(s_ScaleId, parameters.RadialScale);
            block.SetFloat(s_ModeId, parameters.Mode);
            block.SetFloat(s_LinearR, parameters.LinearRadius);
            block.SetVector(s_PrevPosId, parameters.PrevCameraPos);
            block.SetFloat(s_Log2ViewScaleId, parameters.Log2ViewScale);

        }

        /// <summary>
        /// グローバル uniform 側へ書きます。
        /// <para>
        /// 手書きシェーダー経路（<c>RadialInject.hlsl</c>）は <c>_RadialGlobal_*</c> を
        /// CBUFFER の外の plain global として宣言しており、MPB の per-instance 上書きが
        /// 実 GPU 値へ反映されません。そのため MPB とは別にここへも書きます。
        /// </para>
        /// <para>
        /// <b>対象 Renderer が 0 件でも呼びます。</b>フルスクリーンパスや Renderer Feature は
        /// <c>s_Targets</c> に載らず、この経路からしか値を受け取れないためです。
        /// </para>
        /// </summary>
        internal static void WriteGlobalWarpParameters(in WarpParameters parameters)
        {
            Shader.SetGlobalVector(s_PosId, parameters.CameraPos);
            Shader.SetGlobalVector(s_PosLoId, parameters.CameraPosLo);
            Shader.SetGlobalFloat(s_ScaleId, parameters.RadialScale);
            Shader.SetGlobalFloat(s_ModeId, parameters.Mode);
            Shader.SetGlobalFloat(s_LinearR, parameters.LinearRadius);
            Shader.SetGlobalVector(s_PrevPosId, parameters.PrevCameraPos);
            Shader.SetGlobalFloat(s_Log2ViewScaleId, parameters.Log2ViewScale);
        }

        // OmniCullingDebugへ渡すカリング行列の出所です。Omni Debug Overlayがそのまま表示します。
        private static string RadialCullingMatrixSource => OmniL10n.Tr("Layer 1 (real-distance frustum)");
        private static string ObserverCullingMatrixSource => OmniL10n.Tr("Observer conservative volume");
        private static string LogicalSceneViewCullingMatrixSource => OmniL10n.Tr("Logical Scene View wide frustum");
        private static string FailOpenCullingMatrixSource => OmniL10n.Tr("Show all (fail-open)");
        private static string StandardCullingMatrixSource => OmniL10n.Tr("Unity standard");

        // カリング行列を上書きしたカメラ。ドライバが外れたときに元へ戻すために覚えておきます。
        private static readonly HashSet<Camera> s_CullingOverridden = new();

        // 論理Scene View描画の間だけ広域カリングを使ったカメラです。URP終了後に
        // Unity標準の選択アウトラインへ安全なカリング状態を渡すために追跡します。
        private static readonly HashSet<Camera> s_LogicalSceneViewCullingOverridden = new();

        // 実投影行列(projectionMatrix)を上書きしたカメラ。UpdateClipPlaneOverride/RestoreClipPlaneOverride
        // 参照。cullingMatrixと同じく非シリアライズのランタイム専用プロパティなので、
        // シーンをdirty化せずに毎フレーム安全に書き換えられる。
        private static readonly HashSet<Camera> s_ProjectionOverridden = new();

        // 実ビュー行列(worldToCameraMatrix)を上書きしたカメラ。ApplyWorldToCameraOverride/
        // RestoreWorldToCameraOverride参照。基準カメラ(Observer)モードで、描画カメラ自身の
        // 目の位置をワープ後の位置へ揃えるための上書き。cullingMatrix/projectionMatrixと
        // 同じく非シリアライズのランタイム専用プロパティ。
        private static readonly HashSet<Camera> s_WorldToCameraOverridden = new();

        // s_UnityBoundsのカバー範囲に対する上乗せ（キャッシュの陳腐化・丸め誤差を吸収する）。
        private const float FarClipMarginFactor = 1.05f;

        // UpdateClipPlaneOverrideが拡張できるFar Clip Planeの絶対上限。深度バッファ精度が
        // 壊れない範囲に留めるための最終防波堤（放射カーブの理論上限である1e12は使わない）。
        private const float MaxFarClipPlane = 1_000_000f;

        // Vector3の距離計算は各成分をfloatで二乗するため、sqrt(float.MaxValue)より
        // 十分手前で代理Boundsへ切り替えます。これを超える実TransformはGPUの
        // RadialTransformだけを正本とし、Unityネイティブのソートへ直接渡しません。
        private const double MaxSafeSortComponent=1.0e18;

        // cullingMatrixへ渡す物理FarのUnityソート安全上限です。巨大Rendererはワープ後の
        // 代理Boundsを使うため、この値は論理Farを制限しません。
        private const double MaxCullingFarClip=1.0e18;

        // cullingMatrixへ渡す物理Farの下限です。論理Nearが極小（ナノ以下）のとき
        // cullNear*1.001 だけでは far が 0 に潰れて錐台が退化するため、独立した床を置きます。
        // カリングの far を大きめに取るのは常に安全側（落とす対象が減るだけ）です。
        private const double MinimumCullingFarClip=1.0e-6;

        /// <summary>
        /// カリング専用の錐台を、ワープ後ではなく<b>実距離</b>の範囲で与えます。
        /// <para>
        /// Unity の視錐台カリングは CPU 側で<b>ワープ前の実座標</b>のバウンディングボックスを
        /// カメラの near/far と比較します。しかし本手法は頂点シェーダーで距離を圧縮するため、
        /// 「描画すれば near〜far に収まるはずの物」が実距離では範囲外と判定されて消えます。
        /// 例: near=0.1 / far=300 のとき、実距離 0.08m の物も 8000m の物も
        /// 描画距離は 122 と 237 で画面内なのに、どちらもカリングされてしまいます。
        /// </para>
        /// <para>
        /// そこで <see cref="Camera.cullingMatrix"/> で「カリングにだけ使う錐台」を差し替えます。
        /// 写像は単調なので、描画範囲 [near, far] を逆写像した実距離範囲がそのまま
        /// 正しいカリング範囲になります。カリングを無効化するのではなく<b>正しい範囲で効かせる</b>ため、
        /// 遠方の除去は引き続き働きます。
        /// </para>
        /// <para>
        /// <b>錐台の側面4平面はワープしても崩れません。</b> RadialWarp はカメラ（＝ワープ中心）
        /// からのレイ上で距離だけを動かすため、レイの角度（＝側面の内外判定）は不変です。
        /// 影響するのは near/far だけで、しかもズレ方は非対称です。ワープ後の視線方向Z深度
        /// <c>z</c> と放射距離 <c>d</c> は常に <c>d &gt;= z</c>（<c>z = d・cos(theta)</c>、theta は
        /// 光軸からの角度）なので:
        /// <list type="bullet">
        /// <item>far側: <c>unmap(far)</c> をそのまま使っても過剰カリングは起きない
        /// （<c>d &lt;= unmap(far)</c> なら <c>z &lt;= d &lt;= unmap(far)</c> で必ず残る）。</item>
        /// <item>near側: <c>unmap(near)</c> をそのまま使うと、画面周辺（theta が大きい）の物体で
        /// <c>z &lt; unmap(near)</c> でも <c>d &gt;= unmap(near)</c> になり得るため、可視のはずの
        /// 物体を誤って除外し得る。そこで near には逆写像を使わず、論理 Near Clip
        /// （<see cref="RadialCamera.nearClip"/>）そのものを
        /// <see cref="LogicalNearClipMath.ConservativeCullingNear"/> 経由で入れる。可視点は必ず
        /// <c>d &gt;= z &gt;= N</c> を満たすので、これは定義上いかなる可視物も消さない
        /// （near境界ぎりぎりの物体をわずかに長く残すことはある）。</item>
        /// </list>
        /// </para>
        /// </summary>
        private static bool AreCullingCentersAligned(Camera camera, RadialCamera driver)
        {
            if (camera == null || driver == null)
            {
                return false;
            }

            Vector3 delta = camera.transform.position - driver.transform.position;
            const float epsilon = 0.001f;
            return delta.sqrMagnitude <= epsilon * epsilon;
        }

        /// <summary>
        /// 描画カメラとワープ中心が異なるObserver用の保守的なカリング行列を構築します。
        /// Radialは非線形のため、取りこぼしゼロを優先したボリュームを使用します。
        /// </summary>
        /// <remarks>
        /// <see cref="RadialObserverCulling.TryBuildCullingMatrix"/> は、描画カメラの視錐台を
        /// 包む球と三角不等式から安全な上限を導く設計になっており、描画カメラ（Scene View含む）が
        /// driverからどれだけ離れていても数学的に安全です（詳細は同メソッドのremarks参照）。
        /// そのため Scene View を特別扱いする必要はありません。GPU/シェーダー側には触れず、
        /// カメラ1台につき1回のCPU計算のみで済みます。
        /// </remarks>
        private static void UpdateObserverCullingMatrix(
            Camera camera,
            RadialCamera driver,
            bool includeUnwarpedCullingVolume)
        {
            if (camera == null || driver == null)
            {
                return;
            }

            if (OmniCullingDebug.DisableCulling)
            {
                ApplyFailOpenCullingMatrix(camera, driver);
                return;
            }

            if (!RadialObserverCulling.TryBuildCullingMatrix(
                    camera,
                    driver,
                    includeUnwarpedCullingVolume,
                    out Matrix4x4 cullingMatrix))
            {
                cullingMatrix = RadialObserverCulling.BuildFailOpenCullingMatrix(camera, driver);
            }

            camera.cullingMatrix = cullingMatrix;
            s_CullingOverridden.Add(camera);
            OmniCullingDebug.NoteCullingMatrix(
                camera, in cullingMatrix, ObserverCullingMatrixSource);
        }

        /// <summary>
        /// 実質カリング無しの広いボリュームをカリング行列として与えます。
        /// <see cref="OmniCullingDebug.DisableCulling"/> 用で、逆写像失敗時のfail-open行列
        /// （<see cref="RadialObserverCulling.BuildFailOpenCullingMatrix"/>）をそのまま流用します。
        /// driverがnullなら描画カメラ自身が中心になります。
        /// </summary>
        private static void ApplyFailOpenCullingMatrix(Camera camera, RadialCamera driver)
        {
            if (camera == null)
            {
                return;
            }

            Matrix4x4 failOpen = RadialObserverCulling.BuildFailOpenCullingMatrix(camera, driver);
            camera.cullingMatrix = failOpen;
            s_CullingOverridden.Add(camera);
            OmniCullingDebug.NoteCullingMatrix(camera, in failOpen, FailOpenCullingMatrixSource);

            // Scene Viewカメラは描画完了時点で標準状態へ戻す必要があります（同一フレーム内の
            // GUIViewイベント処理が非標準のカリング状態を読むため。UpdateLogicalSceneViewCullingの
            // コメント参照）。全表示モードでも同じ扱いにします。次の描画で再び上書きされます。
            if (camera.cameraType == CameraType.SceneView)
            {
                s_LogicalSceneViewCullingOverridden.Add(camera);
            }
        }

        /// <summary>
        /// このフレームはカリング行列を上書きせずUnity標準のまま描くことを記録します。
        /// 「上書きが無かった」ことも診断の答えなので、描画直前の判断として明示的に残します。
        /// </summary>
        private static void NoteStandardCullingMatrix(Camera camera)
        {
            if (camera == null)
            {
                return;
            }

            Matrix4x4 standard = camera.cullingMatrix;
            OmniCullingDebug.NoteCullingMatrix(camera, in standard, StandardCullingMatrixSource);
        }

        private static void UpdateCullingMatrix(Camera camera, RadialCamera driver)
        {
            // 平行投影は錐台の形が異なるため対象外（Radial は透視投影を前提とした手法）。
            if (camera.orthographic)
            {
                RestoreCullingMatrix(camera);
                NoteStandardCullingMatrix(camera);
                return;
            }

            if (OmniCullingDebug.DisableCulling)
            {
                ApplyFailOpenCullingMatrix(camera, driver);
                return;
            }

            Matrix4x4 cullingMatrix = BuildRadialCullingMatrix(
                camera, driver, out double cullNear, out double cullFar, out bool unmapFailed);
            camera.cullingMatrix = cullingMatrix;

            s_CullingOverridden.Add(camera);
            OmniCullingDebug.NoteCullingMatrix(camera, in cullingMatrix, RadialCullingMatrixSource);

            // 描画near/farと、それを逆写像した実距離を並べて残します。Scene Viewは
            // cameraDistanceに応じてnear/farを自動で変えるため、遠ざけただけで実距離側の
            // 下限が跳ね上がり手前を刈り尽くす、といった状態を数値で読めるようにします。
            OmniCullingDebug.NoteCullingRange(
                camera, camera.nearClipPlane, camera.farClipPlane, cullNear, cullFar, unmapFailed);
        }

        /// <summary>
        /// Radial カリング錐台の行列を組み立てます。<see cref="UpdateCullingMatrix"/> と
        /// 回帰テストが共有する唯一の入口です。
        /// </summary>
        /// <remarks>
        /// <para>
        /// <b>near は論理 Near Clip そのものが正本です。</b>この行列は「実（論理）座標空間」で
        /// 組まれるため、その near 平面はそのまま論理 Near 平面になります。可視点は必ず
        /// <c>d &gt;= d·cosθ &gt;= N</c> を満たすので、N をそのまま入れれば保守的であることが
        /// 定義から保証されます（逆写像を挟む必要がありません）。
        /// </para>
        /// <para>
        /// 以前はここで <c>unmap(camera.nearClipPlane) × cos(対角半画角)</c> と逆写像経由で
        /// 再導出していましたが、(1) 論理 Near という正本があるのに近似を挟んでいた、
        /// (2) 逆写像失敗時に <c>1.0e-9</c> というハードコードへ落ちていた、
        /// (3) <c>Clamp</c> の下限 <c>1.0e-9</c> が 1nm 未満の論理 Near を<b>切り上げて</b>いた、
        /// という3点があり、特に (3) はナノ用途で直接「手前が消える」不具合になっていました。
        /// </para>
        /// <para>
        /// テストが式を書き写す（＝production と静かにズレる）ことを避けるため、
        /// クランプまで含めてここに閉じ込めています。
        /// </para>
        /// </remarks>
        internal static Matrix4x4 BuildRadialCullingMatrix(
            Camera camera, RadialCamera driver,
            out double cullNear, out double cullFar, out bool unmapFailed)
        {
            RadialSettings settings = RadialSettings.FromDriver(driver);
            double logicalFar=settings.LogicalFarClip;

            cullNear=LogicalNearClipMath.ConservativeCullingNear(
                driver!=null?driver.EffectiveNearClip:RadialCamera.DefaultNearClip);

            unmapFailed=false;
            if (!settings.TryUnmapDistance(camera.farClipPlane, out cullFar))
            {
                // 逆写像できない設定では、取りこぼしを避けるため
                // 実質カリング無しの広い錐台にします。
                cullFar=logicalFar;
                unmapFailed=true;
            }

            // far 側だけを、退化しない範囲へ収めます。near 側はこの時点で
            // 「N 以下（＝落とす対象が増えない側）」であることが保証されているので触りません。
            // 下限と上限が交差しても Math.Clamp が例外を投げないよう、上限を下限で押し上げます。
            double farLower=System.Math.Max(cullNear*1.001,MinimumCullingFarClip);
            double farUpper=System.Math.Max(
                farLower,System.Math.Min(logicalFar,MaxCullingFarClip));
            cullFar=System.Math.Clamp(cullFar,farLower,farUpper);

            return Matrix4x4.Perspective(
                    camera.fieldOfView, camera.aspect, (float)cullNear, (float)cullFar) *
                camera.worldToCameraMatrix;
        }

        /// <summary>
        /// 論理Scene View広域錐台の頂点を、物理カメラ位置ぶんだけワールド原点側へ引き寄せる
        /// 平行移動量です。<see cref="Matrix4x4.Translate"/>へそのまま渡します。
        /// </summary>
        /// <remarks>
        /// <para>
        /// <b>この平行移動の正しい値は<c>PhysicalPivot - renderPivot</c>です。</b>
        /// <see cref="SceneViewLogicalRenderContext.TryGetLogicalCameraPosition"/>が返す
        /// 「実際に描画される論理カメラ位置」は<c>LogicalPivot + (camera.transform.position -
        /// PhysicalPivot)</c>であり、これをオブジェクトのfloat座標系
        /// (<c>p = L - CurrentRenderOrigin</c>)で表すと
        /// <c>C_p = renderPivot + (camPos - PhysicalPivot)</c>になります。
        /// <c>camera.worldToCameraMatrix</c>は頂点が<c>camPos</c>であることを前提とするため、
        /// 錐台の頂点をこの論理カメラ位置に一致させるには平行移動として
        /// <c>PhysicalPivot - renderPivot</c>を渡す必要があります。
        /// </para>
        /// <para>
        /// 以前は<c>-renderPivot</c>（<c>PhysicalPivot==0</c>のときだけ正しい値）を渡しており、
        /// 通常時（物理ピボットが安全域内で表現できている間）は錐台の頂点が
        /// <c>camPos + renderPivot</c>にズレていました。これによりカメラを中心とする
        /// カリング用Bounds（<see cref="LogicalRenderProxyRegistry"/>）の内外判定が視点の
        /// わずかな回転だけで反転し、対象が一斉に消えていました
        /// （実機で確認済み。0.5度の回転で12個の球が同時に消える不具合）。
        /// </para>
        /// </remarks>
        internal static bool TryResolveLogicalSceneViewCullingOffset(
            in SceneViewLogicalRenderContext context, out Vector3 offset)
        {
            offset = Vector3.zero;
            if (!context.IsActive)
            {
                return false;
            }

            // Rendererのfloat Boundsも論理ピボット基準へ平行移動してから判定する。
            // 頂点シェーダーが描く仮想ローカル空間とカリング空間を一致させ、遠方の
            // 絶対座標をScene Viewカメラ（物理原点）から直接見て誤除外しないようにする。
            // 減算は固定小数点のまま行う（両者が銀河スケールの巨大な絶対値でも、
            // 実際の描画に使う差分自体は小さいため無損失）。
            if (!LogicalPosition3.TryDifference(
                    context.LogicalPivot, LogicalFloatOriginRebaseSystem.CurrentRenderOrigin,
                    out LogicalVector3 renderPivotVector))
            {
                return false;
            }

            double3 renderPivot = renderPivotVector.ToDouble3();
            var renderPivotFloat = new Vector3(
                (float)renderPivot.x, (float)renderPivot.y, (float)renderPivot.z);

            // 定数速度モード（Hit無し時の飛行）は段数に上限が無いため、論理ピボットが
            // floatの表現範囲（およそ3.4e38）を超えることがあり得る。素通りすると
            // Matrix4x4.Translateが無限大を含む行列を作り、次のcamera.cullingMatrix代入が
            // 毎フレーム"Assertion failed on expression: 'IsMatrixValid(matrix)'"を吐き続けたうえ、
            // 代入に失敗した古い（現在位置を含まない）カリング行列が居座って何も描画されなくなる
            // （実機で確認済みの不具合。「速度は変わるが視点の位置は変わらない」の症状と一致）。
            if (!IsFinite(renderPivotFloat))
            {
                return false;
            }

            offset = context.PhysicalPivot - renderPivotFloat;
            return IsFinite(offset);
        }

        /// <summary>
        /// 論理Scene View広域錐台のカリング行列を組み立てます。
        /// <see cref="TryResolveLogicalSceneViewCullingOffset"/>が失敗する場合（論理ピボットが
        /// floatの表現範囲を超える等）は構築できず、呼び出し側はfail-openへ倒してください。
        /// </summary>
        /// <remarks>
        /// カメラ自身の<see cref="Camera.worldToCameraMatrix"/>ではなく、
        /// <see cref="BuildPhysicalWorldToCameraMatrix"/>で物理Transformから明示的に
        /// 組み直した行列を使います。基準カメラ(Observer)モードでは
        /// <c>ApplyWorldToCameraOverride</c>が<c>camera.worldToCameraMatrix</c>を
        /// ワープ後の目の位置へ上書きするため、そのまま読むと<see cref="TryResolveLogicalSceneViewCullingOffset"/>
        /// が前提とする「頂点=camPos（物理Transform）」という式と食い違い、錐台の頂点が
        /// ズレます。カメラ追従Bounds（<c>LogicalRenderProxyRegistry.SynchronizeCullingBounds</c>）
        /// はこのズレ分を見込んでいないため、視点をわずかに回すだけで対象が一斉に消えます
        /// （実機で確認済み、以前の「0.5度の回転で12個の球が同時に消える」不具合と同一原因）。
        /// </remarks>
        internal static bool TryBuildLogicalSceneViewCullingMatrix(
            Camera camera, in SceneViewLogicalRenderContext context, out Matrix4x4 cullingMatrix)
        {
            cullingMatrix = default;
            if (camera == null ||
                !TryResolveLogicalSceneViewCullingOffset(in context, out Vector3 offset))
            {
                return false;
            }

            Matrix4x4 worldToVirtualScene = Matrix4x4.Translate(offset);
            cullingMatrix = Matrix4x4.Perspective(
                179.0f, Mathf.Max(camera.aspect, 0.001f), 0.0001f, 1.0e15f) *
                BuildPhysicalWorldToCameraMatrix(camera) * worldToVirtualScene;
            return true;
        }

        /// <summary>
        /// カメラの物理Transformから、<see cref="Camera.worldToCameraMatrix"/>が上書きされて
        /// いない場合と厳密に等しいworldToCamera行列を明示的に組み立てます。
        /// </summary>
        /// <remarks>
        /// 境界キューブ修正の<c>BuildTrueWorldToCameraMatrix</c>（別アセンブリ）と同じ式
        /// （Matrix4x4.Scale(1,1,-1) *
        /// Matrix4x4.TRS(位置,回転,1).inverse、<see cref="RadialObserverCulling.BuildBoxCullingMatrix"/>と
        /// 同一）ですが、こちらは常に<c>camera.transform.position</c>（物理、上書きの影響を
        /// 受けない）を使います。カリング判定のように「上書き前提が崩れると困る」箇所専用です。
        /// </remarks>
        internal static Matrix4x4 BuildPhysicalWorldToCameraMatrix(Camera camera)
        {
            return Matrix4x4.Scale(new Vector3(1f, 1f, -1f)) *
                Matrix4x4.TRS(
                    camera.transform.position, camera.transform.rotation, Vector3.one).inverse;
        }

        /// <summary>
        /// 仮想論理Scene Viewでは、CPUがfloat実座標のBoundsを使ってカリングすると
        /// 相対描画後に可視となる対象を落とし得ます。ほぼ全視野・十分なfarを持つ
        /// 保守的な錐台へ差し替え、頂点側の高精度相対化を優先します。
        /// </summary>
        private static void UpdateLogicalSceneViewCulling(
            Camera camera, in SceneViewLogicalRenderContext context)
        {
            if (camera == null)
            {
                return;
            }

            // このメソッドは分岐の後で呼ばれ、直前に決めたカリング行列を上書きします。
            // したがって全表示のガードは分岐側だけでは足りず、ここにも必要です。
            if (OmniCullingDebug.DisableCulling)
            {
                ApplyFailOpenCullingMatrix(camera, null);
                return;
            }

            if (!TryBuildLogicalSceneViewCullingMatrix(camera, in context, out Matrix4x4 cullingMatrix))
            {
                ApplyFailOpenCullingMatrix(camera, null);
                return;
            }

            camera.cullingMatrix = cullingMatrix;
            s_CullingOverridden.Add(camera);
            s_LogicalSceneViewCullingOverridden.Add(camera);
            OmniCullingDebug.NoteCullingMatrix(
                camera, in cullingMatrix, LogicalSceneViewCullingMatrixSource);
        }
        private static void RestoreCullingMatrix(Camera camera)
        {
            s_LogicalSceneViewCullingOverridden.Remove(camera);
            if (!s_CullingOverridden.Remove(camera))
            {
                return;
            }

            // ここでは記録しません。このメソッドは endCameraRendering の後片付けからも呼ばれるため、
            // 記録すると描画直前に適用した行列を毎フレーム「Unity標準」で上書きしてしまい、
            // 診断が「実際に使われた行列」を指さなくなります（この診断が直そうとしている不具合そのもの）。
            // 上書きしないことが答えである場合は、呼び出し側が NoteStandardCullingMatrix を明示的に呼びます。
            if (camera != null)
            {
                camera.ResetCullingMatrix();
            }
        }

        /// <summary>
        /// カメラの実GPU投影行列（<see cref="Camera.projectionMatrix"/>）だけを、near/far の両方向へ
        /// 必要な分だけ差し替えます。
        /// <para>
        /// <b>far 側</b>: 実距離の非Radialコンテンツがワープ後の描画クリップ範囲外に落ちないよう拡張します。
        /// </para>
        /// <para>
        /// <b>near 側</b>: 論理 Near 平面（<see cref="RadialCamera.nearClip"/>）より奥の点を、
        /// ハードウェア Near が画面端・四隅で先に切らない安全な値へ差し替えます
        /// （<see cref="ResolvePerspectiveSafeRenderNear"/>）。中央方向の <c>map(N)</c> だけを使うと
        /// 四隅で過剰クリップになるため、視錐台の対角で評価した解析解を使います。
        /// 恒等領域では Camera の値と解析的に一致するので、その場合は<b>何も上書きしません</b>
        /// （既存シーンの見え方を1ビットも動かさないため）。
        /// </para>
        /// <para>
        /// <see cref="UpdateCullingMatrix"/> はCPU側カリングテストの範囲だけを実距離基準へ広げますが、
        /// GPU側の実際のクリップ空間near/farは<see cref="Camera.nearClipPlane"/>/<see cref="Camera.farClipPlane"/>
        /// から計算される投影行列が単独で決めます。Radialマテリアルの頂点シェーダーは距離を圧縮してこの
        /// 範囲内へ収めますが、Radialではない（変換されていない）マテリアルは何も圧縮しないため、実距離が
        /// カメラの本来のfarを超えた時点でGPUに無条件にクリップされます。CPUカリングだけを広げても、
        /// このGPUクリップは素通りできません。
        /// </para>
        /// <para>
        /// <see cref="Camera.projectionMatrix"/>は<see cref="Camera.cullingMatrix"/>と同じくシリアライズ
        /// されないランタイム専用プロパティです（.unityのCameraブロックに対応するキーが存在しません）。
        /// したがって<see cref="Camera.nearClipPlane"/>/farClipPlane自体は一切書き換えず、Inspector上の
        /// 表示値も変化しません。<see cref="Camera.ResetProjectionMatrix()"/>でUnity標準の自動計算へ戻せます。
        /// </para>
        /// </summary>
        private static void UpdateClipPlaneOverride(Camera camera,RadialCamera driver)
        {
            if (camera.orthographic)
            {
                UpdateOrthographicNearClipOverride(camera,driver);
                return;
            }

            EnsureTargetsCollected();

            float neededFar=0f;
            if (s_HasUnityBounds)
            {
                Vector3 pos=camera.transform.position;
                neededFar=Mathf.Max(
                    neededFar,
                    (Vector3.Distance(pos,s_UnityBounds.center)+s_UnityBounds.extents.magnitude)*
                    FarClipMarginFactor);
            }

            if (TryGetRadialFarRequirement(driver,out float radialNeededFar))
            {
                neededFar=Mathf.Max(neededFar,radialNeededFar);
            }

            float far = camera.farClipPlane;
            float newFar = far;
            if (neededFar>0f&&!float.IsNaN(neededFar)&&!float.IsInfinity(neededFar))
            {
                // 先にneededFarを上限でクランプしてから現在値とのMaxを取る。逆順（現在値とneededFarの
                // Maxを先に取ってから上限でクランプ）だと、作者が意図的にMaxFarClipPlaneより大きい
                // far clip plane値を設定していた場合にそれを誤って縮めてしまう。
                newFar = Mathf.Max(far, Mathf.Min(neededFar, MaxFarClipPlane));
            }

            float newNear = ResolvePerspectiveSafeRenderNear(camera,driver);

            if (newNear==camera.nearClipPlane&&newFar<=far)
            {
                // near も far も既定の投影行列で足りている。上書きしない。
                RestoreClipPlaneOverride(camera);
                return;
            }

            camera.projectionMatrix =
                Matrix4x4.Perspective(camera.fieldOfView, camera.aspect, newNear, newFar);
            s_ProjectionOverridden.Add(camera);
        }

        /// <summary>
        /// 透視投影で、論理 Near 平面より奥の点をハードウェア Near が先に切らない
        /// 描画空間 near を返します。決められない場合は Camera の値をそのまま返します。
        /// </summary>
        /// <remarks>
        /// <para>
        /// <b>恒等領域では Camera の値をそのまま返します。</b>
        /// <see cref="LogicalNearClipMath.IsExactPlaneRegime"/> が true のとき、解析的には
        /// <c>safeRenderNear == camera.nearClipPlane</c> ですが、実際に計算すると
        /// <c>(N/cosθ)·M·cosθ</c> の丸めで 1〜2ulp ずれます。そのずれで投影行列を毎フレーム
        /// 上書きすると、既存シーンの見え方に理由のない差分が入り、「変更していないのに
        /// 変わった」という最悪の回帰になります。定理が同値を保証している以上、
        /// ここでは計算値ではなく Camera の値を採用します。
        /// </para>
        /// <para>
        /// 非恒等領域（SmoothLinearLog、または恒等半径が Near 近傍を覆えていない構成）では
        /// 解析解を使います。<see cref="RadialCamera.nearClip"/> が示す論理距離と実際の
        /// クリップ位置が食い違っている状態の是正なので、<b>見え方は変わります</b>
        /// （手前がわずかに切られる方向）。
        /// </para>
        /// </remarks>
        private static float ResolvePerspectiveSafeRenderNear(Camera camera,RadialCamera driver)
        {
            float fallback = camera.nearClipPlane;
            if (driver==null||!driver.enabled)
            {
                NoteUnresolvedNearClip(camera,orthographic:false);
                return fallback;
            }

            if (!LogicalNearClipMath.TryGetPerspectiveCosMinAngle(
                    camera.fieldOfView,camera.aspect,out double cosMinAngle))
            {
                NoteUnresolvedNearClip(camera,orthographic:false);
                return fallback;
            }

            RadialSettings settings = RadialSettings.FromDriver(driver);
            double logicalNear = driver.EffectiveNearClip;
            if (LogicalNearClipMath.IsExactPlaneRegime(in settings,logicalNear,cosMinAngle))
            {
                OmniCullingDebug.NoteLogicalNearClip(
                    camera,resolved:true,exactPlane:true,orthographic:false,logicalNear,
                    fallback,fallback,cosMinAngle,centerUnderClipRatio:0.0);
                return fallback;
            }

            if (!LogicalNearClipMath.TryGetSafeRenderNear(
                    in settings,logicalNear,cosMinAngle,out double safeRenderNear))
            {
                NoteUnresolvedNearClip(camera,orthographic:false);
                return fallback;
            }

            var candidate=(float)safeRenderNear;
            if (!(candidate>0f)||float.IsNaN(candidate)||float.IsInfinity(candidate))
            {
                NoteUnresolvedNearClip(camera,orthographic:false);
                return fallback;
            }

            // 厳密でない構成でだけ、過小クリップ量を測ります（厳密なら定義上0で、
            // 測るために写像を往復させる意味がありません）。
            if (!LogicalNearClipMath.TryGetCenterUnderClipRatio(
                    in settings,logicalNear,cosMinAngle,out double underClipRatio))
            {
                underClipRatio=0.0;
            }

            OmniCullingDebug.NoteLogicalNearClip(
                camera,resolved:true,exactPlane:false,orthographic:false,logicalNear,
                candidate,camera.nearClipPlane,cosMinAngle,underClipRatio);
            return candidate;
        }

        /// <summary>論理 Near Clip を解決できなかったことを記録します。</summary>
        private static void NoteUnresolvedNearClip(Camera camera,bool orthographic)
        {
            OmniCullingDebug.NoteLogicalNearClip(
                camera,resolved:false,exactPlane:false,orthographic,logicalNear:0.0,
                renderNear:camera!=null?camera.nearClipPlane:0.0,
                cameraNear:camera!=null?camera.nearClipPlane:0.0,
                cosMinAngle:0.0,centerUnderClipRatio:0.0);
        }

        /// <summary>
        /// 平行投影カメラへ論理 Near 平面を適用します。
        /// </summary>
        /// <remarks>
        /// 平行投影では放射ワープが恒等（<c>identity</c> 分岐）なので、描画座標＝実座標です。
        /// したがって論理 Near 平面はそのまま投影行列の near になります。写像を挟まないため
        /// 中央も四隅も厳密に同一平面で、安全 near の補正も要りません。
        /// <para>
        /// <see cref="Camera.nearClipPlane"/> 自体は書き換えません（Inspector 表示を動かさない）。
        /// 上書きの管理は透視側と同じ <c>s_ProjectionOverridden</c> です。
        /// </para>
        /// </remarks>
        private static void UpdateOrthographicNearClipOverride(Camera camera,RadialCamera driver)
        {
            if (driver==null||!driver.enabled||camera.usePhysicalProperties)
            {
                NoteUnresolvedNearClip(camera,orthographic:true);
                RestoreClipPlaneOverride(camera);
                return;
            }

            double logicalNear = driver.EffectiveNearClip;
            var near=(float)logicalNear;
            float far = camera.farClipPlane;
            float halfHeight = camera.orthographicSize;
            float halfWidth = halfHeight*camera.aspect;
            if (!(near>0f)||float.IsNaN(near)||float.IsInfinity(near)||
                !(far>near)||!(halfHeight>0f)||!(halfWidth>0f))
            {
                NoteUnresolvedNearClip(camera,orthographic:true);
                RestoreClipPlaneOverride(camera);
                return;
            }

            // 平行投影は写像を挟まないので、四隅でも中央でも同じ平面です。
            LogicalNearClipMath.TryGetOrthographicCosMinAngle(
                logicalNear,halfHeight,camera.aspect,out double cosMinAngle);
            OmniCullingDebug.NoteLogicalNearClip(
                camera,resolved:true,exactPlane:true,orthographic:true,logicalNear,
                near,camera.nearClipPlane,cosMinAngle,centerUnderClipRatio:0.0);

            if (near==camera.nearClipPlane)
            {
                RestoreClipPlaneOverride(camera);
                return;
            }

            camera.projectionMatrix =
                Matrix4x4.Ortho(-halfWidth,halfWidth,-halfHeight,halfHeight,near,far);
            s_ProjectionOverridden.Add(camera);
        }

        /// <summary>論理Far Clipを描画空間へ写した実クリップfar要求を返します。</summary>
        public static bool TryGetRadialFarRequirement(RadialCamera driver,out float neededFar)
        {
            neededFar=0f;
            if (driver==null||!driver.enabled)
            {
                return false;
            }

            RadialSettings settings=RadialSettings.FromDriver(driver);
            if (!settings.TryMapDistance(settings.LogicalFarClip,out double mappedFar))
            {
                return false;
            }

            double candidate=mappedFar*FarClipMarginFactor;
            if (!double.IsFinite(candidate)||candidate<=0.0)
            {
                return false;
            }

            neededFar=(float)System.Math.Min(candidate,MaxFarClipPlane);
            return true;
        }

        /// <summary>実投影行列の拡張を解除し、Unity標準の自動計算へ戻します。</summary>
        private static void RestoreClipPlaneOverride(Camera camera)
        {
            if (!s_ProjectionOverridden.Remove(camera))
            {
                return;
            }

            if (camera != null)
            {
                camera.ResetProjectionMatrix();
            }
        }

        /// <summary>目の位置をワープ後の値へ上書きすべきカメラかどうかを返します。</summary>
        /// <remarks>
        /// 自己中心（Scene View自身が中心）とOwner（Gameカメラ自身がドライバ）は、目＝ワープ中心が
        /// 定義そのものなので上書きしてはいけません。上書きすると、目とワープ中心が別々の座標系
        /// （目は<see cref="SceneViewLogicalRenderContext.TryGetLogicalCameraPosition"/>の
        /// 仮想論理ピボット系、driverは<see cref="LogicalRenderPose.TryResolve"/>のFloat Origin系）
        /// で解決されて食い違い、本来ゼロであるべき相対位置が非ゼロになって画面が変形します
        /// （実機で確認済み: 自己中心モードでドラッグ中に変形が出る不具合）。
        /// <para>
        /// 自己中心モードのdriverは隠しアンカーGameObject（<c>RadialGlobalEditorAnchor</c>、
        /// 毎フレーム位置だけを描画カメラへ同期する別インスタンス）なので、
        /// <c>driver.transform != camera.transform</c>という参照等価性だけでは正しく除外できません。
        /// <see cref="RadialWarpSource.IsSelfCentered"/>で意味そのものを判定します。
        /// </para>
        /// </remarks>
        internal static bool ShouldOverrideEyeForWarpCenter(in RadialWarpSource source, Camera camera)
        {
            if (camera == null || source.Driver == null || source.IsSelfCentered)
            {
                return false;
            }

            return source.Driver.transform != camera.transform;
        }

        /// <summary>
        /// 基準カメラ(Observer)モードで、描画カメラ自身の「真の」論理位置を、
        /// 基準カメラRを中心とした対数ワープ後の位置として解決します。
        /// </summary>
        /// <remarks>
        /// <para>
        /// オブジェクトはRの論理位置を中心にワープして配置されるのに対し、Unity標準の
        /// <see cref="Camera.worldToCameraMatrix"/>は描画カメラ自身の物理Transformのまま
        /// （Rとは無関係）なので、物理ピボットがピン留めされた瞬間に食い違い、画面が
        /// 実際にテレポートして見えます（実機で確認済みの不具合）。この関数が返す位置は、
        /// <see cref="ApplyWorldToCameraOverride"/>経由で<see cref="Camera.worldToCameraMatrix"/>
        /// を組み直す際の「目」として使い、Rを中心にオブジェクトと同じ規則でワープするため、
        /// 描画カメラ自身がRからどれだけ離れていても常に有限な値になります。
        /// 呼び出し前に<see cref="ShouldOverrideEyeForWarpCenter"/>で対象かどうかを確認してください。
        /// </para>
        /// <para>
        /// 描画カメラの真の論理位置は、Scene Viewなら<paramref name="logicalContext"/>
        /// （固定小数点の正本から導出済み、物理ピボットのピン留めの影響を受けない）を、
        /// それ以外の一般のカメラなら<see cref="LogicalRenderPose.TryResolve"/>
        /// （<see cref="TryCreateCameraScopedRadialTransform"/>の最終フォールバックと
        /// 同じ経路）を使って解決します。Scene View専用の処置ではありません。
        /// </para>
        /// </remarks>
        internal static bool TryResolveTrueEyeRenderPosition(
            Camera camera, RadialCamera driver, in SceneViewLogicalRenderContext logicalContext,
            out Vector3 eyeRenderPosition)
        {
            eyeRenderPosition = Vector3.zero;

            LogicalPosition3 eyeLogical;
            if (logicalContext.IsActive)
            {
                if (!logicalContext.TryGetLogicalCameraPosition(camera.transform, out eyeLogical))
                {
                    return false;
                }
            }
            else if (!LogicalRenderPose.TryResolve(camera.transform, out LogicalRenderPose cameraPose) ||
                     !cameraPose.TryGetLogicalPosition(out eyeLogical))
            {
                return false;
            }

            if (!LogicalRenderPose.TryResolve(driver.transform, out LogicalRenderPose driverPose) ||
                !driverPose.TryGetLogicalPosition(out LogicalPosition3 driverLogical) ||
                !LogicalPosition3.TryDifference(eyeLogical, driverLogical, out LogicalVector3 relative))
            {
                return false;
            }

            var relativeDouble = new double3(
                relative.X.ToDouble(), relative.Y.ToDouble(), relative.Z.ToDouble());
            RadialSettings curve = RadialSettings.FromDriver(driver);
            if (!curve.TryMap(relativeDouble, out double3 mapped))
            {
                return false;
            }

            eyeRenderPosition = driver.transform.position +
                new Vector3((float)mapped.x, (float)mapped.y, (float)mapped.z);
            return IsFinite(eyeRenderPosition);
        }

        /// <summary>
        /// <see cref="Camera.worldToCameraMatrix"/>を、<paramref name="eyeRenderPosition"/>を
        /// 目とした行列で上書きします。回転はカメラ自身のTransform（ピン留めの影響を受けない）
        /// をそのまま使います。式は<see cref="RadialObserverCulling.BuildBoxCullingMatrix"/>や
        /// 境界キューブ修正の<c>BuildTrueWorldToCameraMatrix</c>と同じです。
        /// </summary>
        private static void ApplyWorldToCameraOverride(Camera camera, Vector3 eyeRenderPosition)
        {
            camera.worldToCameraMatrix =
                Matrix4x4.Scale(new Vector3(1f, 1f, -1f)) *
                Matrix4x4.TRS(eyeRenderPosition, camera.transform.rotation, Vector3.one).inverse;
            s_WorldToCameraOverridden.Add(camera);
        }

        /// <summary>実ビュー行列の上書きを解除し、Unity標準の自動計算へ戻します。</summary>
        private static void RestoreWorldToCameraOverride(Camera camera)
        {
            if (!s_WorldToCameraOverridden.Remove(camera))
            {
                return;
            }

            if (camera != null)
            {
                camera.ResetWorldToCameraMatrix();
            }
        }

        /// <summary>
        /// ワープ中心を hi(float3) + lo(float3) の2値へ分解します。
        /// <para>
        /// 通常（<paramref name="driver"/>が描画中カメラ自身、または Origin が同じカメラを
        /// 追従している）は<paramref name="hi"/>だけで十分な精度があります。これが効くのは
        /// 「基準カメラ」に別カメラを選ぶ・外部観察カメラから見る等、ワープ中心が
        /// Origin から離れたカメラになるケースです。<paramref name="driver"/>に
        /// <see cref="LogicalTransform"/>があれば固定小数点の論理値から再導出することで、
        /// <c>driver.transform.position</c>が double→float32 キャストで既に失っている精度を、
        /// シェーダー側の <c>(worldPos - camHi) - camLo</c> という2段階の減算で補います
        /// （camHi・worldPos は同程度の大きさなので、この引き算はSterbenzの補題により
        /// 丸め誤差なしで実行されます）。
        /// </para>
        /// <para>
        /// <paramref name="hi"/>は既存の<c>driver.transform.position</c>とビット同一になります
        /// （同じ式を同じ丸めで計算し直すだけのため）。カリング行列・Far Clip・遠景キャッシュキー等の
        /// 既存ロジックはそのまま<paramref name="hi"/>を使い続けられます。
        /// </para>
        /// <para>
        /// <see cref="LogicalTransform"/>が無ければ、それ以上精度の高い情報源が無いため
        /// <c>driver.transform.position</c>そのものを返し、<paramref name="lo"/>は0にします
        /// （既存の単一float32経路と完全に同じ挙動）。
        /// </para>
        /// </summary>
        private static void ResolveWarpCenterHiLo(RadialCamera driver, out Vector3 hi, out Vector3 lo)
        {
            // GPU上の出力中心は、実際にクリップ変換を行うUnityカメラ空間と一致させます。
            // Logical座標との差分はオブジェクトごとのRadialTransformが高精度に保持するため、
            // ここへ巨大な論理絶対座標をfloat化して入れてはいけません。
            hi = driver.transform.position;
            lo = Vector3.zero;
        }

        /// <summary>
        /// このカメラの「前フレームのワープ中心」を返し、今フレームの中心を記録します。
        /// 同一フレーム内で複数回呼ばれても前フレーム値は変化しません
        /// （beginCameraRendering が 1 フレームに複数回発火しても破綻させないため）。
        /// </summary>
        private static Vector3 ResolvePrevWarpCenter(Camera camera, Vector3 currentPos)
        {
            int frame = Time.frameCount;

            if (!s_CameraMotion.TryGetValue(camera, out CameraMotionState state))
            {
                // 初回は動きなしとして扱う（前フレーム＝今フレーム）。
                state = new CameraMotionState
                {
                    PrevPosition = currentPos,
                    Position = currentPos,
                    Frame = frame,
                };
                PruneCameraMotion();
            }
            else if (state.Frame != frame)
            {
                // 新しいフレーム: 前フレームに記録した位置を「前」へ送る。
                state = new CameraMotionState
                {
                    PrevPosition = state.Position,
                    Position = currentPos,
                    Frame = frame,
                };
            }

            s_CameraMotion[camera] = state;
            return state.PrevPosition;
        }

        // 破棄済みカメラのエントリが残り続けないよう取り除きます。
        private static void PruneCameraMotion()
        {
            if (s_CameraMotion.Count < 8)
            {
                return;
            }

            var stale = new List<Camera>();
            foreach (KeyValuePair<Camera, CameraMotionState> kv in s_CameraMotion)
            {
                if (kv.Key == null)
                {
                    stale.Add(kv.Key);
                }
            }

            for (int i = 0; i < stale.Count; i++)
            {
                s_CameraMotion.Remove(stale[i]);
            }
        }

        // Scene View は Edit Mode 中トリガーがあったときだけ再描画されるため、dirty 化の
        // たびに（初回スキャン結果を含め）明示的に再描画要求して表示反映を保証します。
        private static void RepaintSceneViewsInEditMode()
        {
#if UNITY_EDITOR
            if (UnityEditor.EditorApplication.isPlaying)
            {
                return;
            }

            ScheduleDeferredRepaint();
#endif
        }

#if UNITY_EDITOR
        private static bool s_DeferredRepaintPending;

        // 連続する dirty 化（シーン読込中の hierarchyChanged 連発等）を 1 回の再描画へ束ね、
        // 読み込み完了後（次の Editor 更新）に確実に再描画要求します。
        private static void ScheduleDeferredRepaint()
        {
            if (s_DeferredRepaintPending)
            {
                return;
            }

            s_DeferredRepaintPending = true;
            UnityEditor.EditorApplication.delayCall += () =>
            {
                s_DeferredRepaintPending = false;
                UnityEditor.SceneView.RepaintAll();
            };
        }
#endif
    }
}
