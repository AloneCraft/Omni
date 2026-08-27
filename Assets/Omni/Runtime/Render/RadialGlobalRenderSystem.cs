using System;
using System.Collections.Generic;
using Omni;
using Omni.Core;
using Omni.Diagnostics;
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

        // カメラの位置はGPUへ絶対floatとして渡さない。各RendererのLogical相対姿勢と、
        // このcamera-relative frameだけで、objectMapped - eyeMapped を投影する。
        private static readonly int s_ScaleId = Shader.PropertyToID("_RadialGlobal_RadialScale");
        private static readonly int s_ModeId = Shader.PropertyToID("_RadialGlobal_Mode");
        private static readonly int s_LinearR = Shader.PropertyToID("_RadialGlobal_LinearRadius");
        private static readonly int s_Log2ViewScaleId = Shader.PropertyToID("_RadialGlobal_Log2ViewScale");
        private static readonly int s_EyeRelativeId = Shader.PropertyToID("_RadialGlobal_EyeRelative");
        private static readonly int s_EyeRelativeExponentId =
            Shader.PropertyToID("_RadialGlobal_EyeRelativeExponent");
        private static readonly int s_ViewRow0Id = Shader.PropertyToID("_RadialGlobal_ViewRow0");
        private static readonly int s_ViewRow1Id = Shader.PropertyToID("_RadialGlobal_ViewRow1");
        private static readonly int s_ViewRow2Id = Shader.PropertyToID("_RadialGlobal_ViewRow2");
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
        private static readonly int s_LabelVisibleId =
            Shader.PropertyToID("_RadialGlobal_LabelVisible");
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

        /// <summary>
        /// 投影上書き前のカメラ状態です。Scene View描画後にnear/farと投影行列を
        /// 同じ値へ戻し、GUIViewが一時状態を参照しないようにします。
        /// </summary>
        private readonly struct CameraProjectionState
        {
            internal readonly float NearClipPlane;
            internal readonly float FarClipPlane;
            internal readonly Matrix4x4 ProjectionMatrix;

            internal CameraProjectionState(Camera camera)
            {
                this.NearClipPlane=camera.nearClipPlane;
                this.FarClipPlane=camera.farClipPlane;
                this.ProjectionMatrix=camera.projectionMatrix;
            }
        }

        private static readonly Dictionary<Camera,CameraSortState> s_CameraSortStates=new();

        private static readonly List<Renderer> s_Targets = new List<Renderer>();
        private static readonly HashSet<Renderer> s_CollectedSources=new();
        private static readonly Dictionary<Renderer,ILogicalRenderPoseProvider> s_PoseProviders=new();
        private static readonly List<Terrain> s_TerrainTargets = new List<Terrain>();
        // Terrain patch backendのRendererをカメラごとに取り出す再利用リストです。
        private static readonly List<MeshRenderer> s_TerrainPatchRenderers = new();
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
        /// 読み取るだけで、Scene Viewの選択状態を変更しません。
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
            // 非保存Terrain patchを先に解除し、Native Terrain表示を必ず復元します。
            RadialTerrainPatchRegistry.ReleaseAll();
            s_TerrainPatchRenderers.Clear();
            LogicalRenderProxyRegistry.RestoreAll();
            RestoreCameraScopedBounds();
            RestoreAllCameraSortModes();
            RestoreRuntimeMaterialInstances();
            RadialCullingSystem.ClearAll();
            RadialFarFieldCache.ClearAll();
            RadialViewRegistry.ClearAll();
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
            RadialRendererBoundsRegistry.AbortScope();
            RadialCullingSystem.ClearAll();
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

            // Cameraが破棄された後に辞書だけ残った場合も、ドメイン／Scene切替境界で回収します。
            s_ProjectionStates.Clear();


        }

        /// <summary>
        /// 指定カメラの <see cref="Camera.cullingMatrix"/> / <see cref="Camera.projectionMatrix"/> の
        /// 上書きを復元します。
        /// 上書きされていなければ何もしません（no-op）。
        /// </summary>
        public static void RestoreCameraOverrides(Camera camera)
        {
            if (camera == null) return;
            RestoreCameraScopedBounds();
            RestoreCameraScopedVisibility();
            RadialCullingSystem.ClearAll();
            RestoreSafeSortMode(camera);
            RestoreClipPlaneOverride(camera);
            ResetStandardCullingMatrix(camera);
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
            Camera.onPostRender += OnCameraPostRender;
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
            UnityEditor.AssemblyReloadEvents.beforeAssemblyReload += RestoreAllCameraOverrides;
            UnityEditor.AssemblyReloadEvents.beforeAssemblyReload += LogicalRenderProxyRegistry.RestoreAll;
            UnityEditor.AssemblyReloadEvents.beforeAssemblyReload += RadialViewRegistry.ClearAll;
            UnityEditor.SceneManagement.EditorSceneManager.sceneSaving += OnSceneSaving;
            UnityEditor.EditorApplication.playModeStateChanged += OnPlayModeStateChanged;
            UnityEditor.EditorApplication.quitting += RestoreCameraScopedBounds;
            UnityEditor.EditorApplication.quitting += RestoreAllCameraSortModes;
            UnityEditor.EditorApplication.quitting += RestoreRuntimeMaterialInstances;
            UnityEditor.EditorApplication.quitting += RestoreAllCameraOverrides;
            UnityEditor.EditorApplication.quitting += LogicalRenderProxyRegistry.RestoreAll;
            UnityEditor.EditorApplication.quitting += RadialViewRegistry.ClearAll;
#endif
            s_Subscribed = true;
            MarkDirty();
        }

#if UNITY_EDITOR
        private static void OnSceneSaving(UnityEngine.SceneManagement.Scene scene, string path)
        {
            RestoreAllCameraOverrides();
            LogicalRenderProxyRegistry.RestoreAll();
            RestoreCameraScopedBounds();
            RestoreRuntimeMaterialInstances();
        }

        private static void OnPlayModeStateChanged(UnityEditor.PlayModeStateChange change)
        {
            if (change == UnityEditor.PlayModeStateChange.ExitingEditMode)
            {
                RestoreAllCameraOverrides();
                LogicalRenderProxyRegistry.RestoreAll();
                RestoreCameraScopedBounds();
                RestoreRuntimeMaterialInstances();
                RadialViewRegistry.ClearAll();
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
            RestoreAllCameraOverrides();
            LogicalRenderProxyRegistry.RestoreAll();
            RestoreRuntimeMaterialInstances();
            RadialCullingSystem.ClearAll();
            RadialFarFieldCache.ClearAll();
            RadialViewRegistry.ClearAll();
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
            // 対象・Bindingの対応が変わったフレームは、旧Renderer→group逆引きを使わない。
            // 次の配布で各groupの初回値を全Rendererへ改めて届ける。
            RadialFarFieldCache.ClearAll();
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

            // SphereLabelBillboard が生成する TMP ラベルは、再生成可能な派生データとして
            // DontSaveInEditor を持ちます。FindObjectsByType はそのような隠し Scene Object を
            // 返さないため、既に剛体アンカーとして登録済みのものだけをここで補完する。
            // 通常走査に載る Renderer は上でタグ同期済みなので、この経路は通常の手動指定の
            // 意味を変えず、走査外のラベルだけを描画対象へ戻します。
            foreach (Renderer r in s_RigidAnchor)
            {
                if (r == null || s_WarpExcluded.Contains(r) ||
                    !UsesRadialShader(r) || s_Targets.Contains(r))
                {
                    continue;
                }

                s_Targets.Add(r);
                s_CollectedSources.Add(r);
                RegisterPoseProvider(r);
                EnableObjectMotionVectors(r);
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

            float3 center=(safety.Minimum+safety.Maximum)*0.5f;
            float3 size=safety.Maximum-safety.Minimum;
            var bounds=new Bounds(
                new Vector3(center.x,center.y,center.z),
                new Vector3(size.x,size.y,size.z));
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

        /// <summary>
        /// TerrainDataのローカルBoundsをLogical正本で評価し、patch群が共有する保守Bounds入力を返します。
        /// Terrainのnative surfaceを止める前にこの解決が失敗した場合は、呼び出し側が有限fail-openへ倒します。
        /// </summary>
        private static bool TryGetTerrainLogicalSafety(
            Terrain terrain,
            out LogicalPhysicalSafetyResult safety)
        {
            safety = default;
            if (terrain == null || terrain.terrainData == null ||
                !LogicalRenderPose.TryResolve(terrain.transform, out LogicalRenderPose pose))
            {
                return false;
            }

            Bounds localBounds = terrain.terrainData.bounds;
            safety = LogicalPhysicalSafety.Evaluate(
                in pose,
                in localBounds);
            return safety.LogicalBounds.TryGetMinimum(out LogicalPosition3 _) &&
                safety.LogicalBounds.TryGetMaximum(out LogicalPosition3 _);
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
        //   (2) ShaderGraph: タグを付けにくいので、公開したRadialTransform契約プロパティの有無で判定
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

            return m.HasProperty(s_UseRadialTransformId);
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
            if (!ShouldUseCameraPreCullFallback(
                    GraphicsSettings.currentRenderPipeline != null))
            {
                return;
            }

            OnBeginCameraRendering(default, camera);
        }

        /// <summary>
        /// Built-in Render Pipelineの描画完了後に一時Radial状態を復元します。
        /// SRPではendCameraRenderingが同じ責務を持つため、二重実行しません。
        /// </summary>
        private static void OnCameraPostRender(Camera camera)
        {
            if (ShouldUseCameraPreCullFallback(
                    GraphicsSettings.currentRenderPipeline != null))
            {
                OnEndCameraRendering(default, camera);
            }
        }

        /// <summary>
        /// SRPではbeginCameraRenderingだけがカメラ準備の正本です。Built-in Render Pipelineだけは
        /// 互換用のonPreCull経路を使います。
        /// </summary>
        internal static bool ShouldUseCameraPreCullFallback(bool hasScriptableRenderPipeline)
        {
            return !hasScriptableRenderPipeline;
        }

        private static void OnBeginCameraRendering(ScriptableRenderContext context, Camera camera)
        {
            using (OmniPerformanceMarkers.RadialCameraPreparation.Auto())
            {
                OnBeginCameraRenderingCore(context, camera);
            }
        }

        private static void OnBeginCameraRenderingCore(
            ScriptableRenderContext context, Camera camera)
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
            // 論理Scene ViewのCPUカリングはUnity標準行列へ委ねます。論理座標は頂点側で
            // camera-relativeへ圧縮され、Renderer側の代理Boundsもカメラ中心へ同期されるため、
            // 論理near/farをCamera.cullingMatrixへ写すとCPUとGPUの責務が混ざります。
            bool useUnityStandardCulling = true;

            // Scene Viewではドメインリロードや前フレームの描画失敗後もネイティブ側の
            // 非シリアライズのカリング行列が残ることがあります。標準経路と論理経路の
            // 開始時にだけ一時カリング上書きを復元します。投影行列は、既存の保存状態が
            // あればRestoreClipPlaneOverrideで戻し、未保存のカスタム投影を勝手に破棄しません。
            if (true)
            {
                RestoreClipPlaneOverride(camera);
                ResetStandardCullingMatrix(camera);
            }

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
                if (OmniCullingDebug.DisableCulling && !useUnityStandardCulling)
                {
                    // 「シーンビュー(標準)」や平行投影でも全表示にします。恒等ワープでも
                    // 論理ピボット相対で描かれる対象があり、標準カリングは実座標を見るためです。
                    ResetStandardCullingMatrix(camera);
                    UpdateClipPlaneOverride(camera, source.Driver, synchronizeCameraClipPlanes: true);
                }
                else
                {
                    if (useUnityStandardCulling)
                    {
                        ResetStandardCullingMatrix(camera);
                    }
                    else
                    {
                        RestoreCullingMatrix(camera);
                    }
                    NoteStandardCullingMatrix(camera);

                    // 平行投影は放射ワープが恒等なので、描画座標＝実座標です。写像を挟まない分
                    // 論理 Near 平面をそのまま投影行列の near にでき、中央も四隅も厳密に一致します。
                    // それ以外の恒等（ワープ無効・ドライバ未解決）は従来どおり復元します。
                    if (camera.orthographic&&WarpEnabled&&source.HasDriver)
                    {
                        UpdateOrthographicNearClipOverride(
                            camera, source.Driver, synchronizeCameraClipPlanes: useUnityStandardCulling);
                    }
                    else if (OmniCullingDebug.DisableCulling && useUnityStandardCulling)
                    {
                        UpdateClipPlaneOverride(
                            camera, source.Driver, synchronizeCameraClipPlanes: true);
                    }
                    else
                    {
                        NoteUnresolvedNearClip(camera, camera.orthographic);
                        RestoreClipPlaneOverride(camera);
                    }
                }

                // ClearAll は forceRenderingOff = false しか書かない fail-open な操作です。
                // シェルカリング権限を持たないカメラも含め、ここは常に呼びます。呼ぶのをやめる
                // だけだと、最後に true を書かれた Renderer が消えたまま永久に残ります。
                ResetStandardCullingMatrix(camera);
                NoteStandardCullingMatrix(camera);
                RadialCullingSystem.ClearAll();
            }
            else
            {
                RadialCamera driver = source.Driver;

                // Observerの目の差分は、後段でLogical mantissa/exponentとしてGPUへ渡します。
                // 描画cameraのworldToCameraMatrixは一切上書きしません。
                // cullingMatrix は camera.cullingMatrix でカメラごとにスコープされるため、
                // ワープ中心が描画中カメラ自身の位置と一致してさえいれば上書きしてよい。
                //
                // Scene View が基準カメラを借りる場合（Observer経路）は、ワープ中心と描画カメラの
                // 位置が異なります。ここで標準のカリングへ戻してはいけません。標準のカリングは
                // **ワープ前の実座標**を描画カメラ自身の錐台と比べるのに対し、実際の描画は
                // **ワープ後の座標**で行われるため、判定と描画が食い違い「視点を少し回すまで
                // オブジェクトが出てこない」取りこぼしになります。
                //
                // 代わりにカメラ別の保守Boundsを使います。includeUnwarpedCullingVolume
                // を立てると、ワープ後の逆写像ボリュームに加えて非ワープの錐台も和集合へ含めた
                // 保守的な箱を作るので（RadialObserverCulling.TryBuildCullingMatrix 参照）、
                // 標準カリングより落とす対象が必ず少ない fail-open 側になります。
                // Scene View 用ドライバ（RadialGlobalEditorDriver）は、まさにこれを期待して
                // includeUnwarpedCullingVolume: true を渡しています。
                bool centersAligned = AreCullingCentersAligned(camera, driver);
                if (useUnityStandardCulling)
                {
                    // 論理Scene Viewでは、通常・Observer・fail-openを含む全ての独自
                    // cullingMatrixを使わない。圧縮後の描画座標は代理Boundsで候補に入る。
                    ResetStandardCullingMatrix(camera);
                    NoteStandardCullingMatrix(camera);
                    if (useUnityStandardCulling ||
                        (centersAligned &&
                         (source.ApplyCullingMatrixOverride || source.ApplyConservativeObserverCulling)))
                    {
                        UpdateClipPlaneOverride(
                            camera, driver, synchronizeCameraClipPlanes: true);
                    }
                    else
                    {
                        RestoreClipPlaneOverride(camera);
                    }
                    ResetStandardCullingMatrix(camera);
                    NoteStandardCullingMatrix(camera);
                }
                else if (source.ApplyCullingMatrixOverride && centersAligned)
                {
                    ResetStandardCullingMatrix(camera);
                    UpdateClipPlaneOverride(camera,driver, synchronizeCameraClipPlanes: false);
                }
                else if (source.ApplyConservativeObserverCulling)
                {
                    // Observerは中心一致時だけOwnerと同じnear/far補正を使います。
                    // 中心が異なる場合は基準カメラ中心の保守的なボリュームを使います。
                    if (centersAligned)
                    {
                        ResetStandardCullingMatrix(camera);
                        UpdateClipPlaneOverride(camera,driver, synchronizeCameraClipPlanes: false);
                    }
                    else
                    {
                        // Observerも保守Boundsへ候補を渡し、Unity標準行列のまま描画します。
                        ResetStandardCullingMatrix(camera);
                        NoteStandardCullingMatrix(camera);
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

            }

            // Logical中心・目の差分をGPU用frameへ符号化する。失敗時もframeはゼロeyeの
            // fail-open値を持つため、絶対float座標へ戻して補正しない。
            bool hasCameraRelativeFrame = TryCreateCameraRelativeWarpParameters(
                camera, in source, in logicalContext, identity, out parameters);
            if (!hasCameraRelativeFrame)
            {
                // ObserverのLogical eye差分を符号化できない状態でゼロeyeを使うと、
                // 実際の視点と異なる投影になり画面全体が壊れます。packetを止め、
                // Unityの標準頂点経路へ倒して可視性を優先します。
                RestoreClipPlaneOverride(camera);
                ResetStandardCullingMatrix(camera);
                RadialCullingSystem.ClearAll();
            }
            if (s_Dirty)
            {
                RefreshTargets();
            }

            ApplyLogicalMaterialCompatibility(identity, camera);

            // Scene Viewの論理文脈と相対frame符号化失敗は、通常カメラ用のMPBと互換ではない。
            // これらの経路ではキャッシュを使わず、次に通常経路へ戻るときも必ず再配布する。
            if (logicalContext.IsActive || !hasCameraRelativeFrame)
            {
                RadialFarFieldCache.InvalidateAll();
            }

            // TMPラベルは剛体アンカーで形を保ちますが、論理カメラがUnityの物理安全域を
            // 大きく外れると注釈の投影が画面全体を覆うことがあります。カメラ単位のMPB
            // フラグでラベルだけを抑制し、球本体や他のRadial Rendererは描画し続けます。
            bool rigidLabelsVisible = IsLogicalLabelViewportStable(camera, in logicalContext);

            PublishRadialViewSnapshot(
                camera,in source,in logicalContext,identity,hasCameraRelativeFrame,
                in parameters);

            // グローバルは対象 Renderer の有無に関わらず必ず出します。
            // フルスクリーンパスや Renderer Feature は s_Targets に載らず、
            // plain global 経路（RadialInject.hlsl）からしか値を受け取れません。
            using (OmniPerformanceMarkers.RadialGlobalBindings.Auto())
            {
                WriteGlobalWarpParameters(in parameters);
            }

            if (s_Targets.Count == 0 && s_TerrainTargets.Count == 0)
            {
                return;
            }

            s_Block ??= new MaterialPropertyBlock();

            // 遠景キャッシュ用のキー。位置は無効化半径の判定が担当するので、
            // ここでは「どのカメラか」と「カーブ形状」だけを見ます。
            int curveKey = RadialFarFieldCache.MakeCurveKey(
                parameters.RadialScale, parameters.Mode,
                parameters.LinearRadius, parameters.Log2ViewScale);
            bool hasLogicalCacheCenter = TryResolveLogicalWarpCenter(
                camera, in source, in logicalContext, out LogicalPosition3 logicalCacheCenter);
            bool hasLogicalEye = TryResolveLogicalEyePosition(
                camera, in logicalContext, out LogicalPosition3 logicalEye);
            bool useConservativeRadialBounds =
                !identity && hasCameraRelativeFrame && source.HasDriver;
            RadialSettings cullingBoundsSettings = useConservativeRadialBounds
                ? RadialSettings.FromDriver(source.Driver)
                : RadialSettings.Default;
            // GPUは最終的にcamera-relativeのmapped空間を投影するため、Unity標準カリングへ渡す
            // Boundsの中心は常に描画中Cameraの物理位置に置きます。Observerのdriver位置へ置くと、
            // 別Cameraの錐台で正しく描画される物をCPU側で取りこぼします。
            Vector3 physicalWarpCenter = camera.transform.position;
            if (!IsFinite(physicalWarpCenter))
            {
                physicalWarpCenter = camera.transform.position;
            }
            ulong cameraBoundsRevision = EntityId.ToULong(camera.GetEntityId());
            if (useConservativeRadialBounds)
            {
                RadialRendererBoundsRegistry.BeginScope();
            }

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
                // Logical姿勢の合成と有限Bounds準備より先に、完全に配布済みの遠景だけを止める。
                // 既にProxyを使っている対象はカメラ追従Boundsを更新する必要があるため省略しない。
                bool canUseFarFieldCache =
                    !useConservativeRadialBounds &&
                    !logicalContext.IsActive && hasCameraRelativeFrame && hasLogicalCacheCenter;
                if (canUseFarFieldCache &&
                    !LogicalRenderProxyRegistry.IsCullingBoundsOverridden(r) &&
                    RadialFarFieldCache.ShouldSkipUpdate(
                        r, in logicalCacheCenter, camera, source.Driver, curveKey))
                {
                    continue;
                }

                if(!TryResolveLogicalRenderPose(
                    r,camera,in logicalContext,out LogicalRenderPose pose)||
                    !LogicalRenderProxyRegistry.TryPrepare(
                        r,camera,in pose,
                        out Renderer renderTarget,out LogicalPhysicalSafetyResult safetyResult))
                {
                    continue;
                }

                if (useConservativeRadialBounds)
                {
                    ApplyConservativeRadialCullingBounds(
                        renderTarget, in safetyResult, hasLogicalCacheCenter,
                        in logicalCacheCenter, hasLogicalEye, in logicalEye,
                        physicalWarpCenter,
                        in cullingBoundsSettings, source.IncludeUnwarpedCullingVolume,
                        cameraBoundsRevision, EntityId.ToULong(r.GetEntityId()));
                }

                r.GetPropertyBlock(s_Block);
                WriteWarpParameters(s_Block, in parameters);
                if (!hasCameraRelativeFrame || RequiresDedicatedWorldSpaceConversion(r))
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
                        s_RigidAnchor.Contains(r));
                }
                WriteLabelVisibility(
                    s_Block,
                    !s_RigidAnchor.Contains(r) || rigidLabelsVisible);
                renderTarget.SetPropertyBlock(s_Block);
                if (canUseFarFieldCache)
                {
                    RadialFarFieldCache.MarkApplied(r);
                }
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
                // Terrain は地形そのもの（実体）なので剛体アンカーの対象外です。
                if (hasCameraRelativeFrame)
                {
                    WriteCameraScopedRadialTransform(
                        s_Block, camera, source, in logicalContext, t.transform, identity,
                        rigidAnchor: false);
                }
                else
                {
                    ClearRadialTransformParameters(s_Block);
                }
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

                // TerrainはURP native surfaceが頂点ワープを解釈できないため、RadialTransform契約を
                // 持つ生成materialだけを非保存MeshRenderer patch backendへ切り替えます。shaderまたは
                // mesh構築が失敗した場合はRegistryがNative surfaceを復元するので、ここで強制しません。
                bool canUseTerrainPatchBackend =
                    !identity &&
                    hasCameraRelativeFrame &&
                    t.materialTemplate != null &&
                    t.materialTemplate.HasProperty(s_UseRadialTransformId);
                if (!canUseTerrainPatchBackend)
                {
                    RadialTerrainPatchRegistry.Release(t);
                    continue;
                }

                if (!RadialTerrainPatchRegistry.TryActivate(
                        t,
                        out RadialTerrainPatchDiagnostics _))
                {
                    // Readyになる前はNative Terrainを描き続ける原子的なfail-open経路です。
                    continue;
                }

                s_TerrainPatchRenderers.Clear();
                if (!RadialTerrainPatchRegistry.TryGetPatchRenderers(
                        t,
                        s_TerrainPatchRenderers))
                {
                    RadialTerrainPatchRegistry.Release(t);
                    continue;
                }

                bool hasTerrainSafety = TryGetTerrainLogicalSafety(
                    t,
                    out LogicalPhysicalSafetyResult terrainSafety);
                for (int patchIndex = 0; patchIndex < s_TerrainPatchRenderers.Count; patchIndex++)
                {
                    MeshRenderer patchRenderer = s_TerrainPatchRenderers[patchIndex];
                    if (patchRenderer == null)
                    {
                        continue;
                    }

                    patchRenderer.GetPropertyBlock(s_Block);
                    WriteWarpParameters(s_Block, in parameters);
                    WriteCameraScopedRadialTransform(
                        s_Block,
                        camera,
                        source,
                        in logicalContext,
                        t.transform,
                        identity,
                        rigidAnchor: false);
                    patchRenderer.SetPropertyBlock(s_Block);
                    EnableObjectMotionVectors(patchRenderer);

                    if (useConservativeRadialBounds)
                    {
                        ApplyConservativeRadialCullingBounds(
                            patchRenderer,
                            in terrainSafety,
                            hasTerrainSafety && hasLogicalCacheCenter,
                            in logicalCacheCenter,
                            hasLogicalEye,
                            in logicalEye,
                            physicalWarpCenter,
                            in cullingBoundsSettings,
                            source.IncludeUnwarpedCullingVolume,
                            cameraBoundsRevision,
                            EntityId.ToULong(patchRenderer.GetEntityId()));
                    }
                }

                s_TerrainPatchRenderers.Clear();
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

            // Radialタグだけを持ち、Logical Radial packetを受け取れない生成シェーダーは、ワープ自体は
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
        /// <summary>
        /// 1フレーム・1カメラのcamera-relative Radial frameです。位置はLogical差分を
        /// 仮数・指数へ符号化したEyeRelativeだけで、絶対float座標は持ちません。
        /// </summary>
        internal struct WarpParameters
        {
            public float RadialScale;
            public float Mode;
            public float LinearRadius;
            public float Log2ViewScale;
            public Vector4 EyeRelative;
            public float EyeRelativeExponent;
            public Vector4 ViewRow0;
            public Vector4 ViewRow1;
            public Vector4 ViewRow2;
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
                if (original == null || !IsRadialMaterial(original) || !original.HasProperty(s_UseRadialTransformId))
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
                if (instance == null || !instance.HasProperty(s_UseRadialTransformId))
                    continue;

                // Non-persistent shared instances are used because some URP shader
                // variants do not honor MPB overrides for plain material uniforms.
                instance.SetFloat(s_ScaleId, parameters.RadialScale);
                instance.SetFloat(s_ModeId, parameters.Mode);
                instance.SetFloat(s_LinearR, parameters.LinearRadius);
                instance.SetFloat(s_Log2ViewScaleId, parameters.Log2ViewScale);
                instance.SetVector(s_EyeRelativeId, parameters.EyeRelative);
                instance.SetFloat(s_EyeRelativeExponentId, parameters.EyeRelativeExponent);
                instance.SetVector(s_ViewRow0Id, parameters.ViewRow0);
                instance.SetVector(s_ViewRow1Id, parameters.ViewRow1);
                instance.SetVector(s_ViewRow2Id, parameters.ViewRow2);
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
            RestoreCameraScopedBounds();
            RestoreCameraScopedVisibility();
            RadialCullingSystem.ClearAll();
            RestoreSafeSortMode(camera);

            // 通常のRadialワープ（cullingMatrix / projectionMatrix の上書き）は、描画中だけ
            // 有効であるべきです。Game Viewでも描画直後にUnity EditorのGUI・Input Systemが
            // camera.projectionMatrixを使って画面座標やマウスレイを再計算するため、上書き状態を
            // 次の描画まで残すとCameraのnear/farプロパティと投影行列が食い違います。
            // GUIViewの画面端処理でフラスタム外警告が発生します。
            // 描画完了時点で、全カメラの実投影行列を標準状態へ戻します。
            // （次のOnBeginCameraRenderingで改めて上書きされるため、描画結果自体は変わりません）。
            RestoreClipPlaneOverride(camera);
            ResetStandardCullingMatrix(camera);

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
                        if(renderer.forceRenderingOff)
                        {
                            renderer.forceRenderingOff=false;
                        }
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

            Vector3 relative=radialTransform.RelativePositionMantissa;
            Vector4 row0=radialTransform.BasisRow0;
            Vector4 row1=radialTransform.BasisRow1;
            Vector4 row2=radialTransform.BasisRow2;
            Vector3 center=localBounds.center;
            Vector3 extents=localBounds.extents;

            float relativeMaximum=Mathf.Max(
                Mathf.Abs(relative.x),
                Mathf.Max(Mathf.Abs(relative.y),Mathf.Abs(relative.z)));
            float basisMaximum=Mathf.Max(
                AxisBound(row0,center,extents),
                Mathf.Max(
                    AxisBound(row1,center,extents),
                    AxisBound(row2,center,extents)));
            if (!TryGetLog2Sum(
                    relativeMaximum,
                    radialTransform.RelativePositionExponent,
                    basisMaximum,
                    radialTransform.BasisExponent,
                    out float maximumLog2) ||
                maximumLog2<=MaxSafeSortComponentLog2)
            {
                return false;
            }

            Vector3 safeCenter=Vector3.zero;

            safeBounds=new Bounds(
                safeCenter,Vector3.one*(MaxFarClipPlane*2.0f));
            return IsFinite(safeBounds.center)&&IsFinite(safeBounds.extents)&&
                float.IsFinite(safeBounds.extents.sqrMagnitude);
        }

        private static float AxisBound(
            Vector4 row,Vector3 center,Vector3 extents)
        {
            float transformedCenter=
                row.x*center.x+row.y*center.y+row.z*center.z;
            return Mathf.Abs(transformedCenter)+
                Mathf.Abs(row.x)*extents.x+
                Mathf.Abs(row.y)*extents.y+
                Mathf.Abs(row.z)*extents.z;
        }

        private static bool TryGetLog2Sum(
            float leftMantissa,
            float leftExponent,
            float rightMantissa,
            float rightExponent,
            out float sumLog2)
        {
            sumLog2=0.0f;
            if (!float.IsFinite(leftMantissa)||leftMantissa<0.0f||
                !float.IsFinite(leftExponent)||
                !float.IsFinite(rightMantissa)||rightMantissa<0.0f||
                !float.IsFinite(rightExponent))
            {
                return false;
            }

            float leftLog2=leftMantissa>0.0f
                ? Mathf.Log(leftMantissa,2.0f)+leftExponent
                : float.NegativeInfinity;
            float rightLog2=rightMantissa>0.0f
                ? Mathf.Log(rightMantissa,2.0f)+rightExponent
                : float.NegativeInfinity;
            if (float.IsNegativeInfinity(leftLog2))
            {
                sumLog2=rightLog2;
                return !float.IsNaN(sumLog2);
            }
            if (float.IsNegativeInfinity(rightLog2))
            {
                sumLog2=leftLog2;
                return !float.IsNaN(sumLog2);
            }

            float maximum=Mathf.Max(leftLog2,rightLog2);
            float minimum=Mathf.Min(leftLog2,rightLog2);
            sumLog2=maximum+
                Mathf.Log(1.0f+Mathf.Pow(2.0f,minimum-maximum),2.0f);
            return float.IsFinite(sumLog2);
        }

        /// <summary>
        /// GPU の Radial 頂点変形後を包む有限Boundsを一時適用します。
        /// Camera.cullingMatrixを拡張せず、Unity標準カリングへ候補を渡す唯一の通常経路です。
        /// </summary>
        private static void ApplyConservativeRadialCullingBounds(
            Renderer renderTarget,
            in LogicalPhysicalSafetyResult safetyResult,
            bool hasLogicalWarpCenter,
            in LogicalPosition3 logicalWarpCenter,
            bool hasLogicalEye,
            in LogicalPosition3 logicalEye,
            Vector3 physicalWarpCenter,
            in RadialSettings settings,
            bool includeUnwarpedCullingVolume,
            ulong cameraRevision,
            ulong contentRevision)
        {
            if (renderTarget == null)
            {
                return;
            }

            RadialCullingBoundsResult result;
            if (!OmniCullingDebug.UseCulling)
            {
                result = RadialCullingBoundsBuilder.CreateFailOpen(
                    physicalWarpCenter,
                    RadialCullingBoundsFailure.CullingDisabled,
                    cameraRevision,
                    contentRevision);
            }
            else if (!hasLogicalWarpCenter)
            {
                result = RadialCullingBoundsBuilder.CreateFailOpen(
                    physicalWarpCenter,
                    RadialCullingBoundsFailure.InvalidLogicalBounds,
                    cameraRevision,
                    contentRevision);
            }
            else if (!hasLogicalEye)
            {
                result = RadialCullingBoundsBuilder.CreateFailOpen(
                    physicalWarpCenter,
                    RadialCullingBoundsFailure.EyeDistanceUnavailable,
                    cameraRevision,
                    contentRevision);
            }
            else
            {
                RadialCullingBoundsBuilder.TryBuild(
                    in safetyResult.LogicalBounds,
                    in logicalWarpCenter,
                    in logicalEye,
                    physicalWarpCenter,
                    in settings,
                    includeUnwarpedCullingVolume,
                    cameraRevision,
                    contentRevision,
                    out result);
            }

            if (result.IsVisibleCandidate)
            {
                RadialRendererBoundsRegistry.TryApply(renderTarget, in result.WorldBounds);
            }
            else
            {
                RadialRendererBoundsRegistry.Restore(renderTarget);
            }
        }
        private static void RestoreCameraScopedBounds()
        {
            RadialRendererBoundsRegistry.AbortScope();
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
        /// 確定済みのカメラ別Radial状態をBRG向け不変Snapshotとして公開します。
        /// Shader.SetGlobal*は既存Renderer互換の出力に留め、BRGの正本には使いません。
        /// SaturnシーンのMesoリングBRGが<see cref="RadialViewRegistry"/>から参照します。
        /// </summary>
        private static void PublishRadialViewSnapshot(
            Camera camera,in RadialWarpSource source,
            in SceneViewLogicalRenderContext logicalContext,bool identity,
            bool hasCameraRelativeFrame,in WarpParameters parameters){
            if(camera==null){
                return;
            }

            EntityId viewId=camera.GetEntityId();
            if(viewId==EntityId.None){
                return;
            }

            LogicalPosition3 warpCenter=LogicalPosition3.Zero;
            bool hasWarpCenter=TryResolveLogicalWarpCenter(
                camera,in source,in logicalContext,out warpCenter);
            LogicalPosition3 logicalEye=LogicalPosition3.Zero;
            bool hasLogicalEye=TryResolveLogicalEyePosition(
                camera,in logicalContext,out logicalEye);
            RadialLogicalFrustum logicalFrustum;
            bool hasLogicalFrustum=false;
            if(hasLogicalEye){
                hasLogicalFrustum=RadialLogicalFrustum.TryCreate(
                    camera,in logicalEye,out logicalFrustum);
            }else{
                logicalFrustum=RadialLogicalFrustum.CreateFailOpen(in logicalEye);
            }

            RadialCamera driver=null;
            RadialSettings settings=RadialSettings.Default;
            LogicalScalar logicalNear=RadialCamera.DefaultNearClip;
            LogicalScalar logicalFar=RadialCamera.DefaultFarClip;
            if(source.HasDriver){
                driver=source.Driver;
                settings=RadialSettings.FromDriver(driver);
                logicalNear=driver.EffectiveNearClip;
                logicalFar=driver.EffectiveFarClip;
            }
            logicalNear=LogicalNearClipMath.ConservativeCullingNear(logicalNear);

            var gpuFrame=new RadialGpuFrame(
                parameters.RadialScale,parameters.Mode,parameters.LinearRadius,
                parameters.Log2ViewScale,parameters.EyeRelative,
                parameters.EyeRelativeExponent,parameters.ViewRow0,
                parameters.ViewRow1,parameters.ViewRow2);
            bool isFailOpen=!hasCameraRelativeFrame||!hasWarpCenter||!hasLogicalEye||
                !hasLogicalFrustum||!gpuFrame.IsUsable||
                !float.IsFinite(camera.nearClipPlane)||camera.nearClipPlane<=0.0f||
                !float.IsFinite(camera.farClipPlane)||camera.farClipPlane<=0.0f;
            bool isRadialActive=!identity&&driver!=null&&hasCameraRelativeFrame;
            bool isEyeAtWarpCenter=IsEyeAtWarpCenter(camera,in source);
            var snapshot=new RadialViewSnapshot(
                camera.GetEntityId(),viewId,ResolveRadialViewKind(camera),
                in warpCenter,in logicalFrustum,in logicalNear,in logicalFar,
                camera.nearClipPlane,camera.farClipPlane,in settings,in gpuFrame,
                isRadialActive,isEyeAtWarpCenter,isFailOpen);
            RadialViewRegistry.Publish(
                camera,viewId,in snapshot,out RadialViewSnapshot _);
        }

        /// <summary>
        /// Unity CameraTypeをRadial公開契約のビュー種別へ正規化します。
        /// Saturn v1のBRGは<see cref="RadialViewKind.Camera"/>だけを正確カリングの対象にします。
        /// </summary>
        private static RadialViewKind ResolveRadialViewKind(Camera camera){
            if(camera==null){
                return RadialViewKind.Other;
            }

            if(camera.cameraType==CameraType.Game){
                return RadialViewKind.Camera;
            }

            if(camera.cameraType==CameraType.SceneView){
                return RadialViewKind.SceneView;
            }

            if(camera.cameraType==CameraType.Preview){
                return RadialViewKind.Preview;
            }

            if(camera.cameraType==CameraType.Reflection){
                return RadialViewKind.Reflection;
            }

            return RadialViewKind.Other;
        }

        /// <summary>
        /// ワープを行わないときに配布するcamera-relative frameを組み立てます。
        /// 恒等時もview rotationを明示して、絶対camera位置を頂点シェーダーへ渡しません。
        /// </summary>
        private static WarpParameters CreateIdentityParameters(Camera camera)
        {
            CreateViewRotationRows(
                camera, out Vector4 viewRow0, out Vector4 viewRow1, out Vector4 viewRow2);
            return new WarpParameters
            {
                RadialScale = 1f,
                Mode = IdentityModeValue,
                LinearRadius = 10f,
                Log2ViewScale = 0f,
                EyeRelative = Vector4.zero,
                EyeRelativeExponent = 0f,
                ViewRow0 = viewRow0,
                ViewRow1 = viewRow1,
                ViewRow2 = viewRow2,
            };
        }

        /// <summary>
        /// 指定カメラのLogical中心・目の差分と、平行移動を持たないworld-to-view回転を
        /// GPU用frameへ書き出します。Observerだけが非ゼロのeye差分を持ちます。
        /// </summary>
        internal static bool TryCreateCameraRelativeWarpParameters(
            Camera camera,
            in RadialWarpSource source,
            in SceneViewLogicalRenderContext logicalContext,
            bool identity,
            out WarpParameters parameters)
        {
            parameters = CreateIdentityParameters(camera);
            if (camera == null)
            {
                return false;
            }

            if (!identity && source.HasDriver)
            {
                RadialCamera driver = source.Driver;
                parameters.RadialScale = driver.EffectiveRadialScale;
                parameters.Mode = (float)driver.mode;
                parameters.LinearRadius = driver.linearRadius;
                parameters.Log2ViewScale = Mathf.Clamp(
                    driver.EffectiveLog2ViewScale, -1.0e6f, 1.0e6f);
            }

            if (!TryResolveLogicalWarpCenter(
                    camera, in source, in logicalContext, out LogicalPosition3 center))
            {
                return false;
            }

            // Ownerと自己中心Scene Viewは、物理Transformの参照同一性ではなく意味として
            // 目=中心です。巨大な絶対float座標を一切復元せず、ゼロをそのまま送ります。
            if (IsEyeAtWarpCenter(camera, in source))
            {
                return true;
            }

            if (!TryResolveLogicalEyePosition(
                    camera, in logicalContext, out LogicalPosition3 eye) ||
                !LogicalPosition3.TryDifference(
                    eye, center, out LogicalVector3 eyeRelative) ||
                !RadialTransform.TryEncodeRelativeVector(
                    eyeRelative, out Vector3 eyeMantissa, out float eyeExponent))
            {
                return false;
            }

            parameters.EyeRelative = new Vector4(
                eyeMantissa.x, eyeMantissa.y, eyeMantissa.z, 0.0f);
            parameters.EyeRelativeExponent = eyeExponent;
            return true;
        }

        private static bool IsEyeAtWarpCenter(
            Camera camera, in RadialWarpSource source)
        {
            return camera != null &&
                (source.IsSelfCentered ||
                 (source.HasDriver && source.Driver != null &&
                  source.Driver.transform == camera.transform));
        }

        private static bool TryResolveLogicalEyePosition(
            Camera camera,
            in SceneViewLogicalRenderContext logicalContext,
            out LogicalPosition3 eyePosition)
        {
            eyePosition = LogicalPosition3.Zero;
            if (camera == null)
            {
                return false;
            }

            if (logicalContext.IsActive &&
                logicalContext.TryGetLogicalCameraPosition(
                    camera.transform, out eyePosition))
            {
                return true;
            }

            return LogicalRenderPose.TryResolve(
                    camera.transform, out LogicalRenderPose eyePose) &&
                eyePose.TryGetLogicalPosition(out eyePosition);
        }

        /// <summary>
        /// Unityのworld-to-cameraと同じZ反転を持つ、位置を含まない3x3回転を作ります。
        /// 頂点シェーダーはこの行列の後に投影行列だけを掛けるため、巨大平行移動は混入しません。
        /// </summary>
        private static void CreateViewRotationRows(
            Camera camera,
            out Vector4 row0,
            out Vector4 row1,
            out Vector4 row2)
        {
            Matrix4x4 rotationOnly = Matrix4x4.Scale(new Vector3(1f, 1f, -1f));
            if (camera != null)
            {
                rotationOnly *= Matrix4x4.Rotate(
                    Quaternion.Inverse(camera.transform.rotation));
            }

            row0 = new Vector4(rotationOnly.m00, rotationOnly.m01, rotationOnly.m02, 0.0f);
            row1 = new Vector4(rotationOnly.m10, rotationOnly.m11, rotationOnly.m12, 0.0f);
            row2 = new Vector4(rotationOnly.m20, rotationOnly.m21, rotationOnly.m22, 0.0f);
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

            WriteWarpParameters(block, CreateIdentityParameters(null));
        }

        private static void WriteCameraScopedRadialTransform(
            MaterialPropertyBlock block,
            Camera camera,
            in RadialWarpSource source,
            in SceneViewLogicalRenderContext logicalContext,
            Transform target,
            bool identity,
            bool rigidAnchor)
        {
            if(block==null||target==null||
                !LogicalRenderPose.TryResolve(target,out LogicalRenderPose pose))
            {
                ClearRadialTransformParameters(block);
                return;
            }

            WriteCameraScopedRadialTransform(
                block,camera,source,in logicalContext,in pose,identity,rigidAnchor);
        }

        private static void WriteCameraScopedRadialTransform(
            MaterialPropertyBlock block,Camera camera,in RadialWarpSource source,
            in SceneViewLogicalRenderContext logicalContext,in LogicalRenderPose pose,
            bool identity,bool rigidAnchor)
        {
            if(block==null)
            {
                return;
            }

            if (TryCreateCameraScopedRadialTransform(
                    camera,source,in logicalContext,in pose,out RadialTransform radialTransform))
            {
                WriteRadialTransformParameters(block, in radialTransform);
                // Rigid anchorの中心と局所log2倍率はGPUが同じ相対Radial写像から求める。
                // CPUは絶対座標も写像結果も復元しない。
                if (rigidAnchor && !identity)
                {
                    block.SetFloat(s_UseRigidAnchorId, 1.0f);
                }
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
            return TryResolveLogicalWarpCenter(
                    camera,in source,in logicalContext,out LogicalPosition3 logicalCenter) &&
                RadialTransform.TryCreate(logicalCenter,in pose,out radialTransform);
        }

        /// <summary>
        /// 描画中カメラに対するRadial中心をLogical位置で解決します。
        /// GPU用のfloat中心とは別のキャッシュ正本で、巨大な絶対float座標を経由しません。
        /// </summary>
        private static bool TryResolveLogicalWarpCenter(
            Camera camera,
            in RadialWarpSource source,
            in SceneViewLogicalRenderContext logicalContext,
            out LogicalPosition3 logicalCenter)
        {
            logicalCenter=LogicalPosition3.Zero;
            if(camera==null)
            {
                return false;
            }

            if(source.IsSelfCentered&&logicalContext.IsActive&&
                !logicalContext.IsComparisonMode&&
                logicalContext.TryGetLogicalCameraPosition(
                    camera.transform,out logicalCenter))
            {
                return true;
            }

            if(source.HasDriver&&source.Driver!=null)
            {
                return LogicalRenderPose.TryResolve(
                        source.Driver.transform,out LogicalRenderPose centerPose) &&
                    centerPose.TryGetLogicalPosition(out logicalCenter);
            }

            if(logicalContext.IsActive&&
                logicalContext.TryGetLogicalCameraPosition(
                    camera.transform,out logicalCenter))
            {
                return true;
            }

            return LogicalRenderPose.TryResolve(
                    camera.transform,out LogicalRenderPose cameraPose) &&
                cameraPose.TryGetLogicalPosition(out logicalCenter);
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

            // 剛体アンカーは既定でOFF。camera-relative packetの書込み側だけが有効化します。
            // ここで毎回0を書かないと、前フレーム/前カメラで立てたフラグがMPBに居座り、
            // 剛体指定を外したはずのRendererが剛体のまま描かれます。
            block.SetFloat(s_UseRigidAnchorId, 0.0f);
            block.SetFloat(s_LabelVisibleId, 1.0f);
        }

        /// <summary>
        /// Editor の自己中心 Radial GPU Picking へ、描画と同じ camera-relative frame を
        /// MaterialPropertyBlock へ書き込みます。公開ランタイム API ではありません。
        /// </summary>
        /// <param name="block">値を書き込む一時 MaterialPropertyBlock。null は無視します。</param>
        /// <param name="frame">直近の描画で確定した有限な Radial GPU frame。</param>
        internal static void WriteGpuFrameParameters(
            MaterialPropertyBlock block, in RadialGpuFrame frame)
        {
            if (block == null)
            {
                return;
            }

            block.SetFloat(s_ScaleId, frame.RadialScale);
            block.SetFloat(s_ModeId, frame.Mode);
            block.SetFloat(s_LinearR, frame.LinearRadius);
            block.SetFloat(s_Log2ViewScaleId, frame.Log2ViewScale);
            block.SetVector(s_EyeRelativeId, frame.EyeRelative);
            block.SetFloat(s_EyeRelativeExponentId, frame.EyeRelativeExponent);
            block.SetVector(s_ViewRow0Id, frame.ViewRow0);
            block.SetVector(s_ViewRow1Id, frame.ViewRow1);
            block.SetVector(s_ViewRow2Id, frame.ViewRow2);
        }

        /// <summary>
        /// Editor の GPU Picking 用に RadialTransform と剛体アンカー指定を書き込みます。
        /// </summary>
        /// <param name="block">値を書き込む一時 MaterialPropertyBlock。</param>
        /// <param name="radialTransform">対象 Renderer の論理姿勢から作った変換。</param>
        /// <param name="rigidAnchor">剛体アンカー用シェーダーなら true。</param>
        internal static void WriteRadialTransformParametersForPicking(
            MaterialPropertyBlock block,
            in RadialTransform radialTransform,
            bool rigidAnchor)
        {
            WriteRadialTransformParameters(block, in radialTransform);
            if (block != null && rigidAnchor)
            {
                block.SetFloat(s_UseRigidAnchorId, 1.0f);
            }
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

            if (!LogicalScalar.TryFromFloat(
                    LogicalPhysicalSafety.Limit,
                    out LogicalScalar limit) ||
                !LogicalScalar.TryNegate(
                    limit,out LogicalScalar negativeLimit))
            {
                return false;
            }

            LogicalVector3 value=logicalCameraPosition.Value;
            return value.X>=negativeLimit&&value.X<=limit&&
                value.Y>=negativeLimit&&value.Y<=limit&&
                value.Z>=negativeLimit&&value.Z<=limit;
        }

        /// <summary>カメラ単位のTMPラベル表示フラグをMPBへ書き込みます。</summary>
        /// <param name="block">対象RendererのMPB。nullなら何もしません。</param>
        /// <param name="visible">ラベルを表示するかどうか。</param>
        private static void WriteLabelVisibility(MaterialPropertyBlock block, bool visible)
        {
            block?.SetFloat(s_LabelVisibleId, visible ? 1.0f : 0.0f);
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
            block.SetFloat(s_ScaleId, parameters.RadialScale);
            block.SetFloat(s_ModeId, parameters.Mode);
            block.SetFloat(s_LinearR, parameters.LinearRadius);
            block.SetFloat(s_Log2ViewScaleId, parameters.Log2ViewScale);
            block.SetVector(s_EyeRelativeId, parameters.EyeRelative);
            block.SetFloat(s_EyeRelativeExponentId, parameters.EyeRelativeExponent);
            block.SetVector(s_ViewRow0Id, parameters.ViewRow0);
            block.SetVector(s_ViewRow1Id, parameters.ViewRow1);
            block.SetVector(s_ViewRow2Id, parameters.ViewRow2);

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
            Shader.SetGlobalFloat(s_ScaleId, parameters.RadialScale);
            Shader.SetGlobalFloat(s_ModeId, parameters.Mode);
            Shader.SetGlobalFloat(s_LinearR, parameters.LinearRadius);
            Shader.SetGlobalFloat(s_Log2ViewScaleId, parameters.Log2ViewScale);
            Shader.SetGlobalVector(s_EyeRelativeId, parameters.EyeRelative);
            Shader.SetGlobalFloat(s_EyeRelativeExponentId, parameters.EyeRelativeExponent);
            Shader.SetGlobalVector(s_ViewRow0Id, parameters.ViewRow0);
            Shader.SetGlobalVector(s_ViewRow1Id, parameters.ViewRow1);
            Shader.SetGlobalVector(s_ViewRow2Id, parameters.ViewRow2);
        }

        // OmniCullingDebugへ渡すカリング行列の出所です。Omni Debug Overlayがそのまま表示します。
        private static string RadialCullingMatrixSource => OmniL10n.Tr("Layer 1 (real-distance frustum)");
        private static string ObserverCullingMatrixSource => OmniL10n.Tr("Observer conservative volume");
        private static string FailOpenCullingMatrixSource => OmniL10n.Tr("Show all (fail-open)");
        private static string StandardCullingMatrixSource => OmniL10n.Tr("Unity standard");

        // カリング行列を上書きしたカメラ。ドライバが外れたときに元へ戻すために覚えておきます。
        private static readonly HashSet<Camera> s_CullingOverridden = new();

        // 実投影行列(projectionMatrix)を上書きしたカメラ。UpdateClipPlaneOverride/RestoreClipPlaneOverride
        // 参照。cullingMatrixと同じく非シリアライズのランタイム専用プロパティなので、
        // シーンをdirty化せずに毎フレーム安全に書き換えられる。
        private static readonly HashSet<Camera> s_ProjectionOverridden = new();
        private static readonly Dictionary<Camera,CameraProjectionState> s_ProjectionStates = new();

        // s_UnityBoundsのカバー範囲に対する上乗せ（キャッシュの陳腐化・丸め誤差を吸収する）。
        private const float FarClipMarginFactor = 1.05f;

        // UpdateClipPlaneOverrideが拡張できるFar Clip Planeの絶対上限。深度バッファ精度が
        // 壊れない範囲に留めるための最終防波堤（放射カーブの理論上限である1e12は使わない）。
        private const float MaxFarClipPlane = 1_000_000f;

        // Vector3の距離計算は各成分をfloatで二乗するため、sqrt(float.MaxValue)より
        // 十分手前で代理Boundsへ切り替えます。これを超える実TransformはGPUの
        // RadialTransformだけを正本とし、Unityネイティブのソートへ直接渡しません。
        private static readonly float MaxSafeSortComponentLog2=
            Mathf.Log(1.0e18f,2.0f);

        // cullingMatrixへ渡す物理FarのUnityソート安全上限です。巨大Rendererはワープ後の
        // 代理Boundsを使うため、この値は論理Farを制限しません。
        private const float MaxCullingFarClip=1.0e18f;

        // cullingMatrixへ渡す物理Farの下限です。論理Nearが極小（ナノ以下）のとき
        // cullNear*1.001 だけでは far が 0 に潰れて錐台が退化するため、独立した床を置きます。
        // カリングの far を大きめに取るのは常に安全側（落とす対象が減るだけ）です。
        private const float MinimumCullingFarClip=1.0e-6f;

        // Matrix4x4.Perspective(fov,aspect,near,far)へ渡せる、float32で安全なfar/near比の上限です。
        // near/farの符号でm22=-(far+near)/(far-near)を計算するとき、near/far <= 2^-24
        // （float32の仮数23bit+暗黙1bit）になった時点でfar+nearとfar-nearが丸めでどちらも
        // 厳密にfarへ潰れ、m22が厳密に-1.0fになります。そこからnative側（Unityの
        // Camera.TryGetCullingParameters）がnearやfarを復元しようとする式は0除算相当になり、
        // Consoleへ"Screen position out of view frustum"が毎フレーム出続けます
        // （実機で確認済み。理論上の崩壊点2^24に対し2^4=16倍のマージンを確保）。
        //
        // cullNear（論理Nearをほぼそのまま通す。ナノスケールの手前消え(D2)修正のため下限
        // クランプを撤廃済み）とcullFar（MaxCullingFarClip=1e18の天井に張り付き得る）の
        // 組み合わせでは、この比が容易に理論上の崩壊点を19桁超えます
        // （Scale.unityのGame Camera既定設定だけで再現）。
        private const float MaxSafeCullingFarNearRatio=1_048_576f; // 2^20

        /// <summary>
        /// <paramref name="cullNear"/>/<paramref name="cullFar"/>が、
        /// <see cref="Matrix4x4.Perspective(float,float,float,float)"/>へfloat32のまま渡しても
        /// 数値的に破綻しない比に収まっているかを返します。
        /// </summary>
        internal static bool IsCullingPerspectiveRatioSafe(float cullNear, float cullFar)
        {
            if (!IsPositiveFinite(cullNear) || !IsPositiveFinite(cullFar) || cullFar <= cullNear)
            {
                return false;
            }

            float ratio = cullFar / cullNear;
            return IsPositiveFinite(ratio) && ratio <= MaxSafeCullingFarNearRatio;
        }

        private static bool IsPositiveFinite(float value)
        {
            return !float.IsNaN(value) && !float.IsInfinity(value) && value > 0f;
        }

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
        internal static bool AreCullingCentersAligned(Camera camera, RadialCamera driver)
        {
            if (camera == null || driver == null)
            {
                return false;
            }

            if (!LogicalRenderPose.TryResolve(camera.transform, out LogicalRenderPose cameraPose) ||
                !LogicalRenderPose.TryResolve(driver.transform, out LogicalRenderPose driverPose) ||
                !LogicalPosition3.TryDifference(
                    cameraPose.Position, driverPose.Position, out LogicalVector3 delta))
            {
                // 解決不能をOwner扱いすると、Observerを狭いOwner錐台で誤って落とし得る。
                return false;
            }

            // 近似epsilonでなく、Logical座標が完全に一致するときだけOwner経路を使う。
            // それ以外はObserverの保守的cullingへ倒す。
            return delta.X.IsZero && delta.Y.IsZero && delta.Z.IsZero;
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

        /// <summary>
        /// 旧カリング行列の数値診断を組み立てます。Runtimeはこの行列をCameraへ適用せず、
        /// 回帰テストと診断だけが共有する純粋な入口です。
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
            out float cullNear, out float cullFar, out bool unmapFailed)
        {
            RadialSettings settings = RadialSettings.FromDriver(driver);
            LogicalScalar logicalFar=settings.LogicalFarClip;

            LogicalScalar logicalCullNear=
                LogicalNearClipMath.ConservativeCullingNear(
                driver!=null?driver.EffectiveNearClip:RadialCamera.DefaultNearClip);
            cullNear=logicalCullNear.TryToFloat(out float finiteNear)
                ? finiteNear
                : camera.nearClipPlane;

            unmapFailed=false;
            if (!settings.TryUnmapDistance(
                    camera.farClipPlane,out LogicalScalar logicalCullFar))
            {
                // 逆写像できない設定では、取りこぼしを避けるため
                // 実質カリング無しの広い錐台にします。
                logicalCullFar=logicalFar;
                unmapFailed=true;
            }

            // far 側だけを、退化しない範囲へ収めます。near 側はこの時点で
            // 「N 以下（＝落とす対象が増えない側）」であることが保証されているので触りません。
            // Logical値を比較してから、行列へ渡す最後の境界だけfloat化します。
            LogicalScalar boundedFar=logicalCullFar<logicalFar
                ? logicalCullFar
                : logicalFar;
            cullFar=boundedFar.TryToFloat(out float finiteFar)
                ? Mathf.Min(finiteFar,MaxCullingFarClip)
                : MaxCullingFarClip;
            float farLower=Mathf.Max(
                cullNear*1.001f,MinimumCullingFarClip);
            float farUpper=Mathf.Max(farLower,MaxCullingFarClip);
            cullFar=Mathf.Clamp(cullFar,farLower,farUpper);

            if (!IsCullingPerspectiveRatioSafe(cullNear,cullFar))
            {
                // near/far比がfloat32のMatrix4x4.Perspectiveでは表現できない
                // （m22が-1.0fへ潰れ、native側のfar復元が0除算相当になる）。退化した行列を
                // 作らず、既存のfail-open（実質カリング無しの広い直交ボックス。常に有限）へ
                // 倒す。cullNear/cullFarは診断用の意図値のまま返す（Overlay表示は変えない）。
                unmapFailed=true; // 既存の「fail-openへ倒した」フラグを意味的に流用する
                return RadialObserverCulling.BuildFailOpenCullingMatrix(camera,driver);
            }

            return Matrix4x4.Perspective(
                    camera.fieldOfView, camera.aspect, cullNear, cullFar) *
                BuildPhysicalWorldToCameraMatrix(camera);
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
        /// 論理Scene View開始時に、非シリアライズのカリング行列をUnity標準へ戻します。
        /// </summary>
        private static void ResetStandardCullingMatrix(Camera camera)
        {
            if (camera == null)
            {
                return;
            }

            s_CullingOverridden.Remove(camera);
            camera.ResetCullingMatrix();
        }

        private static void RestoreCullingMatrix(Camera camera)
        {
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
        /// CPU側は、GPU変形後を包むカメラ別の保守BoundsをUnity標準カリングへ渡します。
        /// 一方GPU側の実際のクリップ空間near/farは<see cref="Camera.nearClipPlane"/>/
        /// <see cref="Camera.farClipPlane"/>から計算される投影行列が決めます。Radialマテリアルの
        /// 頂点シェーダーは距離を圧縮してこの範囲内へ収めますが、Radialではない（変換されていない）
        /// マテリアルは何も圧縮しないため、実距離がカメラの本来のfarを超えた時点でGPUに無条件に
        /// クリップされます。保守Boundsだけを広げても、このGPUクリップは素通りできません。
        /// </para>
        /// <para>
        /// <see cref="Camera.projectionMatrix"/>は<see cref="Camera.cullingMatrix"/>と同じくシリアライズ
        /// されないランタイム専用プロパティです。論理Scene Viewではnear/farも一時同期し、
        /// UnityのCPUカリングがプロパティから作る錐台とGPU投影を一致させます。非論理カメラでは
        /// 従来どおりnear/farプロパティを変更せず、投影行列だけを一時上書きします。
        /// </para>
        /// </summary>
        private static void UpdateClipPlaneOverride(
            Camera camera,RadialCamera driver,bool synchronizeCameraClipPlanes=false)
        {
            if (camera.orthographic)
            {
                UpdateOrthographicNearClipOverride(
                    camera,driver,synchronizeCameraClipPlanes);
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

            Matrix4x4 projection = Matrix4x4.Perspective(
                camera.fieldOfView, camera.aspect, newNear, newFar);
            if (synchronizeCameraClipPlanes)
            {
                ApplySynchronizedProjection(camera,newNear,newFar,projection);
            }
            else
            {
                camera.projectionMatrix=projection;
                s_ProjectionOverridden.Add(camera);
            }
        }

        /// <summary>
        /// 透視投影で、論理 Near 平面より奥の点をハードウェア Near が先に切らない
        /// 描画空間 near を返します。決められない場合は Camera の値をそのまま返します。
        /// </summary>
        /// <remarks>
        /// <para>
        /// <b>恒等領域では Camera の値をそのまま返します。</b>
        /// <see cref="LogicalNearClipMath.IsLinearNearPlaneRegime"/> が true のとき、解析的には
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
                    camera.fieldOfView,camera.aspect,out float cosMinAngle))
            {
                NoteUnresolvedNearClip(camera,orthographic:false);
                return fallback;
            }

            RadialSettings settings = RadialSettings.FromDriver(driver);
            LogicalScalar logicalNear = driver.EffectiveNearClip;
            if (LogicalNearClipMath.IsLinearNearPlaneRegime(
                    in settings,logicalNear,cosMinAngle))
            {
                OmniCullingDebug.NoteLogicalNearClip(
                    camera,resolved:true,hardwarePlaneMatchesLogical:true,orthographic:false,logicalNear,
                    fallback,fallback,cosMinAngle,centerUnderClipRatio:0.0f);
                return fallback;
            }

            if (!LogicalNearClipMath.TryGetSafeRenderNear(
                    in settings,logicalNear,cosMinAngle,out float safeRenderNear))
            {
                NoteUnresolvedNearClip(camera,orthographic:false);
                return fallback;
            }

            float candidate=safeRenderNear;
            if (!(candidate>0f)||float.IsNaN(candidate)||float.IsInfinity(candidate))
            {
                NoteUnresolvedNearClip(camera,orthographic:false);
                return fallback;
            }

            // 厳密でない構成でだけ、過小クリップ量を測ります（厳密なら定義上0で、
            // 測るために写像を往復させる意味がありません）。
            if (!LogicalNearClipMath.TryGetCenterUnderClipRatio(
                    in settings,logicalNear,cosMinAngle,out float underClipRatio))
            {
                underClipRatio=0.0f;
            }

            OmniCullingDebug.NoteLogicalNearClip(
                camera,resolved:true,hardwarePlaneMatchesLogical:false,orthographic:false,logicalNear,
                candidate,camera.nearClipPlane,cosMinAngle,underClipRatio);
            return candidate;
        }

        /// <summary>論理 Near Clip を解決できなかったことを記録します。</summary>
        private static void NoteUnresolvedNearClip(Camera camera,bool orthographic)
        {
            OmniCullingDebug.NoteLogicalNearClip(
                camera,resolved:false,hardwarePlaneMatchesLogical:false,orthographic,
                logicalNear:LogicalScalar.Zero,
                renderNear:camera!=null?camera.nearClipPlane:0.0f,
                cameraNear:camera!=null?camera.nearClipPlane:0.0f,
                cosMinAngle:0.0f,centerUnderClipRatio:0.0f);
        }

        /// <summary>
        /// 平行投影カメラへ論理 Near 平面を適用します。
        /// </summary>
        /// <remarks>
        /// 平行投影では放射ワープが恒等（<c>identity</c> 分岐）なので、描画座標＝実座標です。
        /// したがって論理 Near 平面はそのまま投影行列の near になります。写像を挟まないため
        /// 中央も四隅も厳密に同一平面で、安全 near の補正も要りません。
        /// <para>
        /// 論理Scene Viewでは <see cref="Camera.nearClipPlane"/> / farClipPlane も一時同期し、
        /// 描画後に元の値へ戻します。非論理カメラは従来どおりプロパティを変更しません。
        /// </para>
        /// </remarks>
        private static void UpdateOrthographicNearClipOverride(
            Camera camera,RadialCamera driver,bool synchronizeCameraClipPlanes=false)
        {
            if (driver==null||!driver.enabled||camera.usePhysicalProperties)
            {
                NoteUnresolvedNearClip(camera,orthographic:true);
                RestoreClipPlaneOverride(camera);
                return;
            }

            LogicalScalar logicalNear = driver.EffectiveNearClip;
            if (!logicalNear.TryToFloat(out float near))
            {
                NoteUnresolvedNearClip(camera,orthographic:true);
                RestoreClipPlaneOverride(camera);
                return;
            }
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
                logicalNear,halfHeight,camera.aspect,out float cosMinAngle);
            OmniCullingDebug.NoteLogicalNearClip(
                camera,resolved:true,hardwarePlaneMatchesLogical:true,orthographic:true,logicalNear,
                near,camera.nearClipPlane,cosMinAngle,centerUnderClipRatio:0.0f);

            if (near==camera.nearClipPlane)
            {
                RestoreClipPlaneOverride(camera);
                return;
            }

            Matrix4x4 projection = Matrix4x4.Ortho(
                -halfWidth,halfWidth,-halfHeight,halfHeight,near,far);
            if (synchronizeCameraClipPlanes)
            {
                ApplySynchronizedProjection(camera,near,far,projection);
            }
            else
            {
                camera.projectionMatrix=projection;
                s_ProjectionOverridden.Add(camera);
            }
        }

        /// <summary>
        /// near/farプロパティと投影行列を同じ一時状態へ揃えます。Unityのネイティブカリングが
        /// プロパティから復元する錐台と、URPが使う投影行列の範囲を一致させるためのScene View経路です。
        /// </summary>
        private static void ApplySynchronizedProjection(
            Camera camera,float near,float far,Matrix4x4 projection)
        {
            if (camera==null)
            {
                return;
            }

            if (!s_ProjectionStates.ContainsKey(camera))
            {
                s_ProjectionStates.Add(camera,new CameraProjectionState(camera));
            }

            camera.nearClipPlane=near;
            camera.farClipPlane=far;
            camera.ResetProjectionMatrix();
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
            if (!settings.TryMapDistance(
                    settings.LogicalFarClip,out float mappedFar))
            {
                return false;
            }

            float candidate=mappedFar*FarClipMarginFactor;
            if (!float.IsFinite(candidate)||candidate<=0.0f)
            {
                return false;
            }

            neededFar=Mathf.Min(candidate,MaxFarClipPlane);
            return true;
        }

        /// <summary>一時投影を解除し、上書き前のnear/far/投影行列へ戻します。</summary>
        private static void RestoreClipPlaneOverride(Camera camera)
        {
            if (!s_ProjectionOverridden.Remove(camera))
            {
                return;
            }

            if (camera != null)
            {
                if (s_ProjectionStates.TryGetValue(camera,out CameraProjectionState state))
                {
                    s_ProjectionStates.Remove(camera);
                    camera.nearClipPlane=state.NearClipPlane;
                    camera.farClipPlane=state.FarClipPlane;
                    camera.projectionMatrix=state.ProjectionMatrix;
                }
                else
                {
                    camera.ResetProjectionMatrix();
                }
            }
            else
            {
                s_ProjectionStates.Remove(camera);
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
