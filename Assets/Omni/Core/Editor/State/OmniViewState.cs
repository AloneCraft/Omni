using Omni.Editor.Viewport;
using System;
using System.Globalization;
using Omni;
using Omni.Core;
using Omni.Editor.SceneViewNavigation;
using UnityEditor;
using UnityEngine;

namespace Omni.Editor.State
{

    /// <summary>
    /// 1つのScene Viewに属する表示状態です。RadialCamera選択・探索モード・位置同期は
    /// Scene ViewのEntity IDごとにEditor Sessionへ保存します。
    /// </summary>
    public sealed class OmniViewState
    {
        private bool m_ExploreFromSceneView = true;
        private UnityEngine.Camera m_WarpCameraOverride;
        private readonly string m_ViewSessionPrefix;
        private string m_WarpCameraGlobalId;
        private ulong m_WarpCameraEntityId;
        private bool m_InitialRadialCameraSelectionCompleted;
        private bool m_PendingViewSync;
        private bool m_FollowSourceCamera;
        private bool m_PendingRotationSync;
        private bool m_PendingFitBothSides;
        private const string ShowSafetyBoundaryFacesSessionSuffix = "ShowSafetyBoundaryFaces";
        private bool m_ShowSafetyBoundaryFaces;

        internal OmniViewState() : this(null)
        {
        }

        internal OmniViewState(UnityEngine.Object owner)
        {
            m_NearClip = OmniEditorSettings.instance.RadialNearClip;
            if (owner == null)
                return;

            m_ViewSessionPrefix = $"Omni.SceneView.{EntityId.ToULong(owner.GetEntityId()).ToString(CultureInfo.InvariantCulture)}.";
            m_ShowSafetyBoundaryFaces = SessionState.GetBool(
                m_ViewSessionPrefix + ShowSafetyBoundaryFacesSessionSuffix,
                false);
            m_ExploreFromSceneView = SessionState.GetBool(
                m_ViewSessionPrefix + "ExploreFromSceneView", true);
            m_FollowSourceCamera = SessionState.GetBool(
                m_ViewSessionPrefix + "FollowSourceCamera", false);
            m_WarpCameraGlobalId = SessionState.GetString(
                m_ViewSessionPrefix + "RadialCameraGlobalId", string.Empty);
            ulong.TryParse(
                SessionState.GetString(m_ViewSessionPrefix + "RadialCameraEntityId", string.Empty),
                NumberStyles.None,
                CultureInfo.InvariantCulture,
                out m_WarpCameraEntityId);
            bool legacySelectionExists = !string.IsNullOrEmpty(m_WarpCameraGlobalId) ||
                m_WarpCameraEntityId != 0UL;
            m_InitialRadialCameraSelectionCompleted = SessionState.GetBool(
                m_ViewSessionPrefix + "InitialRadialCameraSelectionCompleted",
                legacySelectionExists);
            TryRestoreWarpCamera();
        }

        private Omni.Logical.Scalar m_NearClip;
        private bool m_AutomaticNear;

        /// <summary>このScene Viewだけの論理Nearです。描画proxyのNearとは独立です。</summary>
        public Omni.Logical.Scalar NearClip
        {
            get => m_NearClip;
            set
            {
                if (value > Omni.Logical.Scalar.Zero) SetValue(ref m_NearClip, value);
            }
        }

        /// <summary>編集尺度と撮影距離からNearを調整します。既定は固定です。</summary>
        public bool AutomaticNear
        {
            get => m_AutomaticNear;
            set => SetValue(ref m_AutomaticNear, value);
        }

        /// <summary>状態が変更されたときに発生します。</summary>
        public event Action Changed;

        /// <summary>
        /// ONの間、毎フレームScene Viewの目の位置だけを設定元カメラの位置へ合わせ続けます
        /// （Play中にカメラが動いても追従します）。向きと画角は変えません。
        /// </summary>
        /// <remarks>
        /// 向きを毎フレーム合わせると、XYZ視点ギズモや手動オービットで向きを変えても
        /// 1リペイントで戻されます（実機で確認済み）。位置だけを固定し、向きは
        /// <see cref="PendingRotationSync"/>（「向きを合わせる」）で必要なときだけ合わせます。
        /// </remarks>
        public bool FollowSourceCamera
        {
            get => m_FollowSourceCamera;
            set
            {
                if (m_FollowSourceCamera == value) return;

                if (m_ViewSessionPrefix != null)
                    SessionState.SetBool(m_ViewSessionPrefix + "FollowSourceCamera", value);
                SetValue(ref m_FollowSourceCamera, value);
            }
        }

        /// <summary>
        /// 次のScene View描画時に、目の位置を保ったまま基準カメラの向きと画角へ1回だけ合わせる
        /// 一回限りのフラグです。「向きを合わせる」ボタンで立ちます。
        /// UIの変更通知（<see cref="Changed"/>）とは無関係な内部シグナルなので、
        /// あえて<see cref="SetValue{T}"/>を経由しません。
        /// </summary>
        internal bool PendingRotationSync
        {
            get => m_PendingRotationSync;
            set => m_PendingRotationSync = value;
        }

        /// <summary>
        /// 次のScene View描画時に、向きを保ったまま、変形前と変形後の両方が画面に入る位置へ目を動かす
        /// 一回限りのフラグです。「両方を収める」ボタンで立ちます。UIの変更通知とは無関係な内部シグナルです。
        /// </summary>
        internal bool PendingFitBothSides
        {
            get => m_PendingFitBothSides;
            set => m_PendingFitBothSides = value;
        }

        /// <summary>
        /// 次のScene View描画時に、基準カメラへ位置・向き・画角を1回だけ合わせる内部フラグです（自動化入口用）。
        /// </summary>
        internal bool PendingViewSync
        {
            get => m_PendingViewSync;
            set => m_PendingViewSync = value;
        }

        /// <summary>
        /// 互換用の旧プロパティです。trueは選択したRadialCamera本体を圧縮基準にする
        /// （＝<see cref="ExploreFromSceneView"/>がfalse）ことを表します。
        /// </summary>
        public bool UseGameCameraAsWarpCenter
        {
            get => !m_ExploreFromSceneView;
            set => ExploreFromSceneView = !value;
        }

        /// <summary>
        /// 互換用の旧プロパティです。trueは実カメラ基準の観察モードを表します。
        /// </summary>
        public bool ComparisonMode
        {
            get => !m_ExploreFromSceneView;
            set => ExploreFromSceneView = !value;
        }

        /// <summary>
        /// 選択したRadialCameraの設定を使い、このScene View自身を圧縮基準として探索するかどうかです。
        /// falseでは選択したRadialCamera本体を圧縮基準にした形状を、このScene Viewから観察します。
        /// </summary>
        public bool ExploreFromSceneView
        {
            get => m_ExploreFromSceneView;
            set
            {
                SetValue(ref m_ExploreFromSceneView, value);
                if (m_ViewSessionPrefix != null)
                    SessionState.SetBool(m_ViewSessionPrefix + "ExploreFromSceneView", value);
            }
        }

        /// <summary>
        /// 設定元として使うシーン内のRadialCameraを持つCameraを明示的に指定します。
        /// <c>null</c>の場合はOmni描画を適用しません。明示的な設定は未選択を含めて
        /// 初期自動選択を完了させるため、後から別カメラへ勝手に切り替わりません。
        /// </summary>
        public UnityEngine.Camera WarpCameraOverride
        {
            get
            {
                TryRestoreWarpCamera();
                return m_WarpCameraOverride;
            }
            set
            {
                SetValue(ref m_WarpCameraOverride, value);
                m_WarpCameraGlobalId = value != null
                    ? GlobalObjectId.GetGlobalObjectIdSlow(value).ToString()
                    : string.Empty;
                m_WarpCameraEntityId = value != null
                    ? EntityId.ToULong(value.GetEntityId())
                    : 0UL;
                if (m_ViewSessionPrefix != null)
                {
                    SessionState.SetString(
                        m_ViewSessionPrefix + "RadialCameraGlobalId", m_WarpCameraGlobalId);
                    SessionState.SetString(
                        m_ViewSessionPrefix + "RadialCameraEntityId",
                        m_WarpCameraEntityId.ToString(CultureInfo.InvariantCulture));
                }

                MarkInitialRadialCameraSelectionCompleted();
            }
        }

        /// <summary>このScene Viewで初期RadialCamera選択を既に確定したかを返します。</summary>
        internal bool InitialRadialCameraSelectionCompleted =>
            m_InitialRadialCameraSelectionCompleted;

        /// <summary>
        /// 初期選択を未完了へ戻します。選んでいたCameraがSceneの切替などで破棄されたとき
        /// （<see cref="TryRestoreWarpCamera"/>）に、次の候補から選び直させるために使います。
        /// ユーザーが明示した未選択には使いません。
        /// </summary>
        internal void ResetInitialRadialCameraSelection()
        {
            m_InitialRadialCameraSelectionCompleted = false;
            if (m_ViewSessionPrefix != null)
            {
                SessionState.SetBool(
                    m_ViewSessionPrefix + "InitialRadialCameraSelectionCompleted", false);
            }
        }

        /// <summary>初期選択を完了済みとして、このScene ViewのEditor Sessionへ保存します。</summary>
        internal void MarkInitialRadialCameraSelectionCompleted()
        {
            m_InitialRadialCameraSelectionCompleted = true;
            if (m_ViewSessionPrefix != null)
            {
                SessionState.SetBool(
                    m_ViewSessionPrefix + "InitialRadialCameraSelectionCompleted", true);
            }
        }

        private void TryRestoreWarpCamera()
        {
            if (m_WarpCameraOverride != null)
            {
                return;
            }

            // 選んでいたCameraが破棄された（Sceneの切替など）状態。起動直後にまだSceneが読めていない
            // 状態（参照そのものが無い）とは区別します。
            bool selectedCameraDestroyed = !ReferenceEquals(m_WarpCameraOverride, null);

            if (!string.IsNullOrEmpty(m_WarpCameraGlobalId) &&
                GlobalObjectId.TryParse(m_WarpCameraGlobalId, out GlobalObjectId globalId))
            {
                m_WarpCameraOverride =
                    GlobalObjectId.GlobalObjectIdentifierToObjectSlow(globalId) as UnityEngine.Camera;
            }

            if (m_WarpCameraOverride == null && m_WarpCameraEntityId != 0UL)
            {
                m_WarpCameraOverride =
                    EditorUtility.EntityIdToObject(EntityId.FromULong(m_WarpCameraEntityId))
                        as UnityEngine.Camera;
            }

            if (selectedCameraDestroyed && m_WarpCameraOverride == null)
            {
                // 失った選択を空にし、次の候補から優先順位で選び直させます。
                // 無効化されただけのCameraはここへ来ません（破棄されていないため）。
                m_WarpCameraOverride = null;
                m_WarpCameraGlobalId = string.Empty;
                m_WarpCameraEntityId = 0UL;
                if (m_ViewSessionPrefix != null)
                {
                    SessionState.SetString(m_ViewSessionPrefix + "RadialCameraGlobalId", string.Empty);
                    SessionState.SetString(m_ViewSessionPrefix + "RadialCameraEntityId", "0");
                }

                ResetInitialRadialCameraSelection();
            }
        }

        private SceneViewWarpMode m_SceneViewWarpMode = SceneViewWarpMode.Radial;

        /// <summary>
        /// 旧Perspective UIとOrthographic経路の互換状態です。PerspectiveでOmni描画を
        /// 実際に有効にする条件は、Overlay表示中かつ有効な設定元RadialCameraがあることです。
        /// </summary>
        public SceneViewWarpMode SceneViewMode
        {
            get => m_SceneViewWarpMode;
            set => SetValue(ref m_SceneViewWarpMode, value);
        }

        /// <summary>
        /// Omniオーバーレイ（<see cref="Omni.Editor.Overlay.OmniSceneOverlay"/>）が
        /// このScene Viewで非表示かどうかです。唯一の書き手はOmniSceneOverlay自身で、
        /// 表示/非表示のたびに書き換えます。
        /// </summary>
        /// <remarks>
        /// 設定元と<see cref="ExploreFromSceneView"/>とは独立した値です。
        /// <see cref="Omni.Editor.SceneViewRadial.RadialGlobalEditorDriver.ResolveDriver"/>が
        /// これを最優先で見て、非表示中は恒等（ワープ無し）を返します。設定値そのものは
        /// 破壊しないため、再表示すると直前の対数レンダリング設定へそのまま復帰します。
        /// UIの変更通知（<see cref="Changed"/>）の対象にはしません — オーバーレイ自身の
        /// 表示/非表示はUnity自身のOverlay機構が既に再描画を発生させるため、ここでの
        /// 通知は不要です。
        /// </remarks>
        internal bool OverlayHidden { get; set; }

        /// <summary>
        /// このScene Viewが「探索Radial」（Scene Viewカメラ自身がワープ中心の
        /// 対数レンダリング）を実際に描画しているかどうかです。
        /// </summary>
        /// <remarks>
        /// <see cref="Omni.Editor.SceneViewRadial.RadialGlobalEditorDriver.ResolveDriver"/>の
        /// 自己中心分岐（<see cref="OverlayHidden"/>を最優先で見た後、有効な設定元があり、
        /// <see cref="ExploreFromSceneView"/>がtrue）と同じ判定を一つにまとめたものです。
        /// 以前はここを描画側（<c>ResolveDriver</c>）だけが
        /// <c>OverlayHidden</c>を見て、選択（<c>IsSelfCenteredRadialPickingMode</c>等）・輪郭
        /// （<c>OmniSelectionOutline</c>等）は<c>SceneViewMode</c>だけを見ていました。その結果、
        /// オーバーレイ非表示中は画面がUnity標準描画なのにクリックはRadial GPUピッカー経路の
        /// ままという食い違いが起きていました。この1つのプロパティへ全箇所を揃えます。
        /// </remarks>
        internal bool IsRadialSceneViewActive =>
            !OverlayHidden &&
            Omni.Logical.WarpCameraSelection.ResolveRadialCamera(this) != null;

        internal bool IsSelfCenteredRadialSceneViewActive =>
            IsRadialSceneViewActive && ExploreFromSceneView;

        private OmniMeshDisplayMode m_StandardDisplayMode;
        private OmniMeshDisplayMode m_RadialDisplayMode = OmniMeshDisplayMode.Shading;
        private bool m_ConnectionWireEnabled;

        /// <summary>Standard側（ワープ前）の比較表示方式です。</summary>
        public OmniMeshDisplayMode StandardDisplayMode
        {
            get => m_StandardDisplayMode;
            set => SetValue(ref m_StandardDisplayMode, value);
        }

        /// <summary>Radial側（ワープ後）の比較表示方式です。</summary>
        public OmniMeshDisplayMode RadialDisplayMode
        {
            get => m_RadialDisplayMode;
            set => SetValue(ref m_RadialDisplayMode, value);
        }

        /// <summary>Standard-Radial間の接続ワイヤー表示です。</summary>
        public bool ConnectionWireEnabled
        {
            get => m_ConnectionWireEnabled;
            set => SetValue(ref m_ConnectionWireEnabled, value);
        }

        /// <summary>
        /// Scene Viewの有限な安全境界を半透明の面で表示するかどうかです。
        /// 通常編集ではシーンを覆わないよう既定OFFとし、境界線はこの設定に関係なく表示します。
        /// </summary>
        public bool ShowSafetyBoundaryFaces
        {
            get => m_ShowSafetyBoundaryFaces;
            set
            {
                SetValue(ref m_ShowSafetyBoundaryFaces, value);
                if (m_ViewSessionPrefix != null)
                {
                    SessionState.SetBool(
                        m_ViewSessionPrefix + ShowSafetyBoundaryFacesSessionSuffix,
                        value);
                }
            }
        }

        private const string GridScaleExponentSessionKey = "Omni.GridScaleExponent";
        private const string LegacyStandardGridScaleExponentSessionKey = "Omni.StandardGridScaleExponent";
        private int m_GridScaleExponent = SessionState.GetInt(
            GridScaleExponentSessionKey,
            SessionState.GetInt(LegacyStandardGridScaleExponentSessionKey, 0));

        /// <summary>
        /// 標準・対数Scene Viewで共有する基準格子の10進指数です。
        /// Scene ViewごとにEditor起動中だけ保持します。
        /// </summary>
        public int GridScaleExponent
        {
            get => m_GridScaleExponent;
            set
            {
                value = UnityEngine.Mathf.Max(-4, value);
                SetValue(ref m_GridScaleExponent, value);
                SessionState.SetInt(GridScaleExponentSessionKey, value);
            }
        }

        private const string GridShowPlaneXZSessionKey = "Omni.GridShowPlaneXZ";
        private const string GridShowPlaneXYSessionKey = "Omni.GridShowPlaneXY";
        private const string GridShowPlaneYZSessionKey = "Omni.GridShowPlaneYZ";
        private bool m_GridShowPlaneXZ = SessionState.GetBool(GridShowPlaneXZSessionKey, true);
        private bool m_GridShowPlaneXY = SessionState.GetBool(GridShowPlaneXYSessionKey, true);
        private bool m_GridShowPlaneYZ = SessionState.GetBool(GridShowPlaneYZSessionKey, true);

        /// <summary>XZ平面（Y軸色）の格子を描くかどうかです。</summary>
        public bool GridShowPlaneXZ
        {
            get => m_GridShowPlaneXZ;
            set
            {
                SetValue(ref m_GridShowPlaneXZ, value);
                SessionState.SetBool(GridShowPlaneXZSessionKey, value);
            }
        }

        /// <summary>XY平面（Z軸色）の格子を描くかどうかです。</summary>
        public bool GridShowPlaneXY
        {
            get => m_GridShowPlaneXY;
            set
            {
                SetValue(ref m_GridShowPlaneXY, value);
                SessionState.SetBool(GridShowPlaneXYSessionKey, value);
            }
        }

        /// <summary>YZ平面（X軸色）の格子を描くかどうかです。</summary>
        public bool GridShowPlaneYZ
        {
            get => m_GridShowPlaneYZ;
            set
            {
                SetValue(ref m_GridShowPlaneYZ, value);
                SessionState.SetBool(GridShowPlaneYZSessionKey, value);
            }
        }

        private const string GridXAxisColorSessionKey = "Omni.GridXAxisColor";
        private const string GridYAxisColorSessionKey = "Omni.GridYAxisColor";
        private const string GridZAxisColorSessionKey = "Omni.GridZAxisColor";

        // 既定値の正本は OmniEditorSpatialBoundary.GetDefaultGridAxisColor。
        // ここで別に定数を持つと、両者が食い違う（実際に本セッション中に発生した）恐れがあるため、
        // 唯一の正本を参照する。
        private UnityEngine.Color m_GridXAxisColor = ReadColor(
            GridXAxisColorSessionKey, OmniEditorSpatialBoundary.GetDefaultGridAxisColor(0));
        private UnityEngine.Color m_GridYAxisColor = ReadColor(
            GridYAxisColorSessionKey, OmniEditorSpatialBoundary.GetDefaultGridAxisColor(1));
        private UnityEngine.Color m_GridZAxisColor = ReadColor(
            GridZAxisColorSessionKey, OmniEditorSpatialBoundary.GetDefaultGridAxisColor(2));

        /// <summary>
        /// グリッド上でX方向に平行な線の色です。アルファ成分がそのまま不透明度です
        /// （専用のStrengthは持たず、ColorFieldのアルファスライダーが唯一の正本です）。
        /// </summary>
        public UnityEngine.Color GridXAxisColor
        {
            get => m_GridXAxisColor;
            set => SetColor(ref m_GridXAxisColor, value, GridXAxisColorSessionKey);
        }

        /// <summary>
        /// グリッド上でY方向に平行な線の色です。アルファ成分がそのまま不透明度です
        /// （専用のStrengthは持たず、ColorFieldのアルファスライダーが唯一の正本です）。
        /// </summary>
        public UnityEngine.Color GridYAxisColor
        {
            get => m_GridYAxisColor;
            set => SetColor(ref m_GridYAxisColor, value, GridYAxisColorSessionKey);
        }

        /// <summary>
        /// グリッド上でZ方向に平行な線の色です。アルファ成分がそのまま不透明度です
        /// （専用のStrengthは持たず、ColorFieldのアルファスライダーが唯一の正本です）。
        /// </summary>
        public UnityEngine.Color GridZAxisColor
        {
            get => m_GridZAxisColor;
            set => SetColor(ref m_GridZAxisColor, value, GridZAxisColorSessionKey);
        }

        // 開発中にコード変更で再コンパイル（Domain Reload）が起きるたびに、
        // OmniViewStateRegistry.ClearTransientStatesで全Viewの状態が破棄されると
        // チェックが毎回外れて確認が煩雑になる。SessionStateはEditorプロセスの
        // 生存中だけ保持される値（Assetを生成せず、Editor終了で消える）なので、
        // ここに退避してDomain Reloadだけを生き延びさせる。
        private const string OrthoLogGridEnabledSessionKey = "Omni.OrthoLogGridEnabled";

        private bool m_OrthoLogGridEnabled = SessionState.GetBool(OrthoLogGridEnabledSessionKey, false);
        private bool m_EditingOrthographicPreview;

        /// <summary>極小編集で投影を切り替えたViewだけの論理プレビューです。</summary>
        internal bool EditingOrthographicPreview
        {
            get => m_EditingOrthographicPreview;
            set => SetValue(ref m_EditingOrthographicPreview, value);
        }

        /// <summary>
        /// Orthographic Scene View専用の対数グリッド表示（画面中央50%が無歪みの矩形、
        /// その外側を対数圧縮）を有効にするかどうかです。Perspective側では参照されません。
        /// </summary>
        public bool OrthoLogGridEnabled
        {
            get => m_OrthoLogGridEnabled || m_EditingOrthographicPreview;
            set
            {
                bool wasEnabled = OrthoLogGridEnabled;
                // 自動プレビューが有効でも、ユーザーの明示OFFを優先します。
                if (!value) EditingOrthographicPreview = false;
                SetValue(ref m_OrthoLogGridEnabled, value);
                SessionState.SetBool(OrthoLogGridEnabledSessionKey, value);

                if (value && !wasEnabled)
                {
                    // OFF→ONの遷移時にワープ深度オフセットを破棄する。OFFの間にカメラが
                    // 任意に動いていても、再度ONにした瞬間のカメラ位置から追跡をやり直す
                    // （ScaleView_Plan J-3-d節）。
                    m_OrthoWarpDepthOffsetInitialized = false;
                }
            }
        }

        // ワープ原点（ScaleView_Plan P節）。ワールド位置（Vector3）としてではなく、
        // 「カメラ位置からカメラ前方への符号付きスカラー距離」だけを保持する。
        // ワープ原点は毎フレーム camPos + forward*offset として再構成するため、
        // Right/Up成分は常にcamPosと一致する（＝常に画面中央）ことが構成上保証される。
        // 以前はワールド位置（Vector3）を直接pivotの差分で追跡していたが、視点の回転
        // （pivotは動かずcamPosだけが回る）を追跡できず、画面中心から外れる不具合があった
        // （P-2節）。cameraDistanceの変化分だけoffsetを補正することで、Ctrl+ホイールの
        // 拡大縮小ではワールド空間で不動（Z窓がズレない）、奥行き移動では対象を通り過ぎると
        // 背後に回り込んで消える、視点回転では常に画面中央、という3つの要件を両立する。
        // UIのChanged通知やSessionState永続化の対象ではない内部の毎フレーム更新値。
        private float m_OrthoWarpDepthOffset;
        private float m_OrthoWarpLastCameraDistance;
        private bool m_OrthoWarpLastWasOrthographic;
        private bool m_OrthoWarpDepthOffsetInitialized;

        /// <summary>ワープ原点の、カメラ位置からカメラ前方への符号付きスカラー距離です。</summary>
        internal float OrthoWarpDepthOffset
        {
            get => m_OrthoWarpDepthOffset;
            set => m_OrthoWarpDepthOffset = value;
        }

        /// <summary>直前フレームで記録した<c>SceneView.cameraDistance</c>です。差分計算の基準に使います。</summary>
        internal float OrthoWarpLastCameraDistance
        {
            get => m_OrthoWarpLastCameraDistance;
            set => m_OrthoWarpLastCameraDistance = value;
        }

        /// <summary>直前フレームがOrthographicだったかどうかです。投影方式の切替直後の補正スキップに使います。</summary>
        internal bool OrthoWarpLastWasOrthographic
        {
            get => m_OrthoWarpLastWasOrthographic;
            set => m_OrthoWarpLastWasOrthographic = value;
        }

        /// <summary><see cref="OrthoWarpDepthOffset"/>が初期化済みかどうかです。</summary>
        internal bool OrthoWarpDepthOffsetInitialized
        {
            get => m_OrthoWarpDepthOffsetInitialized;
            set => m_OrthoWarpDepthOffsetInitialized = value;
        }

        private int m_OrthoDraggingCornerIndex = -1;

        /// <summary>
        /// 恒等領域の4隅ドラッグ（ScaleView_Plan K-3節）で、現在掴んでいる隅のインデックス
        /// （0=左上, 1=右上, 2=右下, 3=左下）です。ドラッグ中でなければ-1。
        /// </summary>
        internal int OrthoDraggingCornerIndex
        {
            get => m_OrthoDraggingCornerIndex;
            set => m_OrthoDraggingCornerIndex = value;
        }

        private const string OrthoIdentityHalfWidthFractionSessionKey = "Omni.OrthoIdentityHalfWidthFraction";
        private const string OrthoIdentityHalfHeightFractionSessionKey = "Omni.OrthoIdentityHalfHeightFraction";
        private const float DefaultIdentityHalfExtentFraction = 0.5f;

        private float m_OrthoIdentityHalfWidthFraction =
            SessionState.GetFloat(OrthoIdentityHalfWidthFractionSessionKey, DefaultIdentityHalfExtentFraction);

        private float m_OrthoIdentityHalfHeightFraction =
            SessionState.GetFloat(OrthoIdentityHalfHeightFractionSessionKey, DefaultIdentityHalfExtentFraction);

        /// <summary>
        /// 恒等領域の半幅（Hw）を、画面半幅（<c>orthographicSize * aspect</c>）に対する比率で
        /// 表したものです。既定は0.5（画面中央50%）。四隅ドラッグ（ScaleView_Plan K節）で
        /// 上書きされます。
        /// </summary>
        public float OrthoIdentityHalfWidthFraction
        {
            get => m_OrthoIdentityHalfWidthFraction;
            set
            {
                SetValue(ref m_OrthoIdentityHalfWidthFraction, value);
                SessionState.SetFloat(OrthoIdentityHalfWidthFractionSessionKey, value);
            }
        }

        /// <summary>
        /// 恒等領域の半高（Hh）を、画面半高（<c>orthographicSize</c>）に対する比率で
        /// 表したものです。既定は0.5（画面中央50%）。四隅ドラッグ（ScaleView_Plan K節）で
        /// 上書きされます。
        /// </summary>
        public float OrthoIdentityHalfHeightFraction
        {
            get => m_OrthoIdentityHalfHeightFraction;
            set
            {
                SetValue(ref m_OrthoIdentityHalfHeightFraction, value);
                SessionState.SetFloat(OrthoIdentityHalfHeightFractionSessionKey, value);
            }
        }

        private const string OrthoLogGridDataTypeSessionKey = "Omni.OrthoLogGridDataType";

        private OrthoLogGridDataType m_OrthoLogGridDataType =
            (OrthoLogGridDataType)SessionState.GetInt(OrthoLogGridDataTypeSessionKey, (int)OrthoLogGridDataType.Float);

        /// <summary>
        /// 対数グリッドの画面端が対応するデータ型です（<c>float</c>または<c>Logic</c>、
        /// ScaleView_Plan Q節）。K節の各フラクションと同じ理由でSessionStateへ永続化します。
        /// </summary>
        public OrthoLogGridDataType OrthoLogGridDataType
        {
            get => m_OrthoLogGridDataType;
            set
            {
                SetValue(ref m_OrthoLogGridDataType, value);
                SessionState.SetInt(OrthoLogGridDataTypeSessionKey, (int)value);
            }
        }

        private void SetValue<T>(ref T field, T value)
        {
            if (Equals(field, value))
            {
                return;
            }

            field = value;
            NotifyChanged();
        }

        private static UnityEngine.Color ReadColor(
            string key, UnityEngine.Color fallback)
        {
            return new UnityEngine.Color(
                SessionState.GetFloat(key + ".R", fallback.r),
                SessionState.GetFloat(key + ".G", fallback.g),
                SessionState.GetFloat(key + ".B", fallback.b),
                SessionState.GetFloat(key + ".A", fallback.a));
        }

        private static UnityEngine.Color NormalizeColor(UnityEngine.Color value)
        {
            return new UnityEngine.Color(
                UnityEngine.Mathf.Clamp01(value.r),
                UnityEngine.Mathf.Clamp01(value.g),
                UnityEngine.Mathf.Clamp01(value.b),
                UnityEngine.Mathf.Clamp01(value.a));
        }

        private static void WriteColor(string key, UnityEngine.Color value)
        {
            SessionState.SetFloat(key + ".R", value.r);
            SessionState.SetFloat(key + ".G", value.g);
            SessionState.SetFloat(key + ".B", value.b);
            SessionState.SetFloat(key + ".A", value.a);
        }

        private void SetColor(
            ref UnityEngine.Color field, UnityEngine.Color value, string sessionKey)
        {
            value = NormalizeColor(value);
            SetValue(ref field, value);
            WriteColor(sessionKey, value);
        }

        private void SetFloat(ref float field, float value, string sessionKey)
        {
            value = UnityEngine.Mathf.Clamp01(value);
            SetValue(ref field, value);
            SessionState.SetFloat(sessionKey, value);
        }

        private void NotifyChanged()
        {
            Changed?.Invoke();
        }

        // ── Scene View独自飛行（OmniFreeFlightDriver／OmniApproachDriver）の一時状態 ──────
        // Navigation自体はスケール非依存ナビゲーション機能の一部だが、値そのものは
        // Undo/Redo・SessionState永続化・Changed通知のいずれも対象にしない
        // （OrthoWarpDepthOffset等と同じ、毎フレーム更新される内部専用値のパターン）。

        private int m_FlightSpeedStep;
        private float m_FlightReferenceDistance;
        private double m_FlightReferenceLastUpdate;
        private double m_FlightScrollAccumulator;
        private double m_FlightLastFrameTime;
        private bool m_FlightWasFlying;
        private bool m_NativeFlySuppressed;
        private double m_ApproachScrollAccumulator;
        // ── Trackball Orbit（OmniTrackballOrbitDriver）の一時状態 ──────
        // 回転中の正本は開始時の対象論理座標・カメラ位置・Quaternionです。ここで保持する値は
        // Undo/Redo・SessionState永続化・Changed通知の対象にしません。
        private TrackballOrbitPhase m_TrackballOrbitPhase;
        private int m_TrackballOrbitControlId;
        private Vector2 m_TrackballOrbitStartMousePosition;
        private Quaternion m_TrackballOrbitStartCameraRotation = Quaternion.identity;
        private Omni.Logical.Position3 m_TrackballOrbitStartPivot = Omni.Logical.Position3.Zero;
        private Omni.Logical.Position3 m_TrackballOrbitStartCameraPosition = Omni.Logical.Position3.Zero;
        private Omni.Logical.Position3 m_TrackballOrbitTargetPosition = Omni.Logical.Position3.Zero;
        private Vector2 m_TrackballOrbitScreenCenter;
        private Vector2 m_TrackballOrbitTargetGuiPosition;
        private Vector2 m_TrackballOrbitCurrentTargetGuiPosition;
        private float m_TrackballOrbitTargetScreenErrorPixels;
        private TrackballOrbitTargetMode m_TrackballOrbitTargetMode;
        private float m_TrackballOrbitStartPivotDistance;
        private Vector3 m_TrackballOrbitStartVector;
        private Vector3 m_TrackballOrbitCurrentVector;
        private Vector3 m_TrackballOrbitAxis;
        private float m_TrackballOrbitAngleDegrees;
        private bool m_TrackballOrbitHasDiagnostics;

        /// <summary>
        /// 自由飛行(RMB+WASD)の速度段です。RMB+ホイールで変更します。
        /// §18「速度倍率はRMBを離した後も保持する」の仕様どおり、飛行終了では
        /// リセットしません（<see cref="OmniNavigationLifecycle.ResetAll"/>でのみ初期化されます）。
        /// </summary>
        /// <summary>
        /// 何も選択していないときのUnity標準飛行の加速状態です（標準のm_FlySpeedTarget、0=停止中）。
        /// 動いている間は押し続けた時間に応じて増え、止まると0へ戻ります。
        /// </summary>
        internal float FlightAccelerationTarget { get; set; }

        /// <summary>飛行速度のゲージを、この時刻（EditorApplication.timeSinceStartup）までScene Viewに出します。</summary>
        internal double FlightSpeedGaugeUntil { get; set; }

        /// <summary>
        /// RMBで動いた（または速度を変えた）ら立ち、RMBを離すまで飛行速度のゲージを出し続けます。
        /// </summary>
        internal bool FlightSpeedGaugeLatched { get; set; }

        /// <summary>直近の飛行で、選択対象を通り抜けないための制限が何をしたか（表示用）。</summary>
        internal int FlightSurfaceGuard { get; set; }

        /// <summary><see cref="FlightSurfaceGuard"/>を記録した時刻です。</summary>
        internal double FlightSurfaceGuardTime { get; set; }

        /// <summary>ホイール接近の量と計算式を、この時刻までScene Viewに出します。</summary>
        internal double WheelApproachHudUntil { get; set; }

        internal int FlightSpeedStep
        {
            get => m_FlightSpeedStep;
            set => m_FlightSpeedStep = value;
        }

        /// <summary>選択が無いときの自由飛行の基準距離（平滑化済み、メートル）です。0なら未算出です。</summary>
        internal float FlightReferenceDistance
        {
            get => m_FlightReferenceDistance;
            set => m_FlightReferenceDistance = value;
        }

        /// <summary>基準距離を最後に更新した<c>EditorApplication.timeSinceStartup</c>です。</summary>
        internal double FlightReferenceLastUpdate
        {
            get => m_FlightReferenceLastUpdate;
            set => m_FlightReferenceLastUpdate = value;
        }

        /// <summary>飛行中のホイール入力の端数蓄積です。</summary>
        internal double FlightScrollAccumulator
        {
            get => m_FlightScrollAccumulator;
            set => m_FlightScrollAccumulator = value;
        }

        /// <summary>飛行中に最後に観測した<c>EditorApplication.timeSinceStartup</c>です。</summary>
        internal double FlightLastFrameTime
        {
            get => m_FlightLastFrameTime;
            set => m_FlightLastFrameTime = value;
        }

        /// <summary>
        /// 直前のフレームで飛行中だったかどうかです。飛行の開始・終了の遷移検出に使います。
        /// </summary>
        internal bool FlightWasFlying
        {
            get => m_FlightWasFlying;
            set => m_FlightWasFlying = value;
        }

        /// <summary>
        /// このScene Viewについて、Unity純正の飛行速度を現在抑止しているかどうかです。
        /// </summary>
        /// <remarks>
        /// <see cref="FlightWasFlying"/>（マウスがこのScene View上にあるかまで見る）とは
        /// 意図的に別の寿命で管理します。抑止の生死は<c>UnityEditor.Tools.viewTool</c>
        /// （一度RMBフライトを使うとアイドルでも<c>ViewTool.FPS</c>のまま固定される）だけで
        /// 決めないと、マウスがScene View外へ出た瞬間に抑止が解除され、Unity純正のFPS分岐が
        /// 入力なしにpivotへ書き込み続けます（実機で確認済みの不具合。
        /// <see cref="OmniFreeFlightDriver"/>参照）。
        /// </remarks>
        internal bool NativeFlySuppressed
        {
            get => m_NativeFlySuppressed;
            set => m_NativeFlySuppressed = value;
        }

        /// <summary>非飛行中（ホイール単独の接近・後退）のホイール入力の端数蓄積です。</summary>
        internal double ApproachScrollAccumulator
        {
            get => m_ApproachScrollAccumulator;
            set => m_ApproachScrollAccumulator = value;
        }

        /// <summary>Trackball Orbitの現在の入力状態です。</summary>
        internal TrackballOrbitPhase TrackballOrbitPhase
        {
            get => m_TrackballOrbitPhase;
            set => m_TrackballOrbitPhase = value;
        }

        /// <summary>Trackball Orbitが保持するGUI制御IDです。</summary>
        internal int TrackballOrbitControlId
        {
            get => m_TrackballOrbitControlId;
            set => m_TrackballOrbitControlId = value;
        }

        /// <summary>Orbit開始時の3DビューポートGUI座標です。</summary>
        internal Vector2 TrackballOrbitStartMousePosition
        {
            get => m_TrackballOrbitStartMousePosition;
            set => m_TrackballOrbitStartMousePosition = value;
        }

        /// <summary>Orbit開始時のScene View回転です。</summary>
        internal Quaternion TrackballOrbitStartCameraRotation
        {
            get => m_TrackballOrbitStartCameraRotation;
            set => m_TrackballOrbitStartCameraRotation = value;
        }

        /// <summary>Orbit開始時の高精度LogicalPivotです。</summary>
        internal Omni.Logical.Position3 TrackballOrbitStartPivot
        {
            get => m_TrackballOrbitStartPivot;
            set => m_TrackballOrbitStartPivot = value;
        }

        internal Omni.Logical.Position3 TrackballOrbitStartCameraPosition { get => m_TrackballOrbitStartCameraPosition; set => m_TrackballOrbitStartCameraPosition = value; }

        internal Omni.Logical.Position3 TrackballOrbitTargetPosition { get => m_TrackballOrbitTargetPosition; set => m_TrackballOrbitTargetPosition = value; }



        internal Vector2 TrackballOrbitScreenCenter { get => m_TrackballOrbitScreenCenter; set => m_TrackballOrbitScreenCenter = value; }

        internal Vector2 TrackballOrbitTargetGuiPosition { get => m_TrackballOrbitTargetGuiPosition; set => m_TrackballOrbitTargetGuiPosition = value; }

        internal Vector2 TrackballOrbitCurrentTargetGuiPosition { get => m_TrackballOrbitCurrentTargetGuiPosition; set => m_TrackballOrbitCurrentTargetGuiPosition = value; }

        internal float TrackballOrbitTargetScreenErrorPixels { get => m_TrackballOrbitTargetScreenErrorPixels; set => m_TrackballOrbitTargetScreenErrorPixels = value; }

        internal TrackballOrbitTargetMode TrackballOrbitTargetMode { get => m_TrackballOrbitTargetMode; set => m_TrackballOrbitTargetMode = value; }


        /// <summary>Orbit開始時のPivot Distanceです。</summary>
        internal float TrackballOrbitStartPivotDistance
        {
            get => m_TrackballOrbitStartPivotDistance;
            set => m_TrackballOrbitStartPivotDistance = value;
        }

        /// <summary>Orbit開始時の仮想球ベクトルです。</summary>
        internal Vector3 TrackballOrbitStartVector
        {
            get => m_TrackballOrbitStartVector;
            set => m_TrackballOrbitStartVector = value;
        }

        /// <summary>直近イベントの仮想球ベクトルです。</summary>
        internal Vector3 TrackballOrbitCurrentVector
        {
            get => m_TrackballOrbitCurrentVector;
            set => m_TrackballOrbitCurrentVector = value;
        }

        /// <summary>直近イベントで得た回転軸です。</summary>
        internal Vector3 TrackballOrbitAxis
        {
            get => m_TrackballOrbitAxis;
            set => m_TrackballOrbitAxis = value;
        }

        /// <summary>直近イベントで得た回転角（度）です。</summary>
        internal float TrackballOrbitAngleDegrees
        {
            get => m_TrackballOrbitAngleDegrees;
            set => m_TrackballOrbitAngleDegrees = value;
        }

        /// <summary>デバッグ表示用のTrackball値が一度でも生成されたかどうかです。</summary>
        internal bool TrackballOrbitHasDiagnostics
        {
            get => m_TrackballOrbitHasDiagnostics;
            set => m_TrackballOrbitHasDiagnostics = value;
        }

        /// <summary>直近のTrackball値を診断スナップショットへ変換します。</summary>
        internal TrackballOrbitDiagnostics GetTrackballOrbitDiagnostics()
        {
            return new TrackballOrbitDiagnostics(
                m_TrackballOrbitPhase,
                m_TrackballOrbitStartVector,
                m_TrackballOrbitCurrentVector,
                m_TrackballOrbitAxis,
                m_TrackballOrbitAngleDegrees,
                in m_TrackballOrbitStartPivot,
                in m_TrackballOrbitTargetPosition,
                m_TrackballOrbitScreenCenter,
                m_TrackballOrbitTargetGuiPosition,
                m_TrackballOrbitCurrentTargetGuiPosition,
                m_TrackballOrbitTargetScreenErrorPixels,
                m_TrackballOrbitTargetMode,
                m_TrackballOrbitStartPivotDistance);
        }
    }
}
