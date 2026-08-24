using System;
using Omni;
using Omni.Core;
using Omni.Editor.SceneViewLogical;
using Omni.Editor.SceneViewNavigation;
using UnityEditor;
using UnityEngine;

namespace Omni.Editor.State
{

    /// <summary>
    /// 1つのScene Viewに属する一時的な表示状態です。
    /// </summary>
    public sealed class OmniViewState
    {
        private bool m_UseGameCameraAsWarpCenter;
        private UnityEngine.Camera m_WarpCameraOverride;
        private bool m_RequiresRepaint;
        private bool m_PendingViewSync;

        internal OmniViewState()
        {
            m_RequiresRepaint = true;
        }

        /// <summary>状態が変更されたときに発生します。</summary>
        public event Action Changed;

        /// <summary>
        /// 次のScene View描画時に、基準カメラへ視点を1回だけ合わせることを要求する
        /// 一回限りのフラグです。「基準カメラに視点を合わせる」ボタンを押すと立ちます。
        /// </summary>
        /// <remarks>
        /// 以前は持続的なトグル（かつての<c>SyncViewToCamera</c>）でしたが、ONの間は
        /// 毎フレーム基準カメラの回転を強制代入し続けるため、手動オービットや
        /// Omniオーバーレイの角度入力欄からの回転設定が1リペイントで無言で
        /// 元へ戻される不具合がありました（実機で確認済み）。単発の要求へ変えることで、
        /// 合わせた直後から手動操作を自由に受け付けられるようにします。
        /// UIの変更通知（<see cref="Changed"/>）とは無関係な内部シグナルなので、
        /// あえて<see cref="SetValue{T}"/>を経由しません。
        /// </remarks>
        internal bool PendingViewSync
        {
            get => m_PendingViewSync;
            set => m_PendingViewSync = value;
        }

        /// <summary>
        /// 対数レンダリングのワープ中心を「ゲームビューが実際に使うカメラ」にするかどうかです。
        /// falseのときはScene Viewカメラ自身が中心になります。
        /// </summary>
        public bool UseGameCameraAsWarpCenter
        {
            get => m_UseGameCameraAsWarpCenter;
            set => SetValue(ref m_UseGameCameraAsWarpCenter, value);
        }

        /// <summary>
        /// 比較モードを有効にするかどうかです。有効な間だけ、選択したゲームカメラを
        /// 固定ワープ中心に使います。通常のScene View操作は常に視点基準です。
        /// </summary>
        public bool ComparisonMode
        {
            get => m_UseGameCameraAsWarpCenter;
            set => SetValue(ref m_UseGameCameraAsWarpCenter, value);
        }

        /// <summary>
        /// ワープ中心に使うゲームカメラを明示的に指定します。
        /// <c>null</c>（既定）なら優先順位1番のカメラが自動で選ばれます。
        /// </summary>
        public UnityEngine.Camera WarpCameraOverride
        {
            get => m_WarpCameraOverride;
            set => SetValue(ref m_WarpCameraOverride, value);
        }

        private SceneViewWarpMode m_SceneViewWarpMode = SceneViewWarpMode.Radial;

        /// <summary>
        /// <see cref="UseGameCameraAsWarpCenter"/>がfalseのとき（Scene Viewカメラ自身が
        /// 中心のとき）、実際にワープを掛けるかどうかです。Gameカメラを使う設定のときは
        /// 参照されません。
        /// </summary>
        public SceneViewWarpMode SceneViewMode
        {
            get => m_SceneViewWarpMode;
            set => SetValue(ref m_SceneViewWarpMode, value);
        }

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

        private const string GridFollowsCameraSessionKey = "Omni.GridFollowsCamera";
        private bool m_GridFollowsCamera = SessionState.GetBool(GridFollowsCameraSessionKey, false);

        /// <summary>
        /// 固定グリッドの3平面を原点に置くか、カメラ位置へ追従させるかです。
        /// 追従時は格子刻みへスナップするため、原点から離れても画面に格子が残ります。
        /// </summary>
        public bool GridFollowsCamera
        {
            get => m_GridFollowsCamera;
            set
            {
                SetValue(ref m_GridFollowsCamera, value);
                SessionState.SetBool(GridFollowsCameraSessionKey, value);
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
        private const string GridXAxisStrengthSessionKey = "Omni.GridXAxisStrength";
        private const string GridYAxisStrengthSessionKey = "Omni.GridYAxisStrength";
        private const string GridZAxisStrengthSessionKey = "Omni.GridZAxisStrength";

        // 既定値の正本は OmniEditorSpatialBoundary.GetDefaultGridAxisColor / DefaultGridStrength。
        // ここで別に定数を持つと、両者が食い違う（実際に本セッション中に発生した）恐れがあるため、
        // 唯一の正本を参照する。
        private UnityEngine.Color m_GridXAxisColor = ReadColor(
            GridXAxisColorSessionKey, OmniEditorSpatialBoundary.GetDefaultGridAxisColor(0));
        private UnityEngine.Color m_GridYAxisColor = ReadColor(
            GridYAxisColorSessionKey, OmniEditorSpatialBoundary.GetDefaultGridAxisColor(1));
        private UnityEngine.Color m_GridZAxisColor = ReadColor(
            GridZAxisColorSessionKey, OmniEditorSpatialBoundary.GetDefaultGridAxisColor(2));
        private float m_GridXAxisStrength = SessionState.GetFloat(
            GridXAxisStrengthSessionKey, OmniEditorSpatialBoundary.DefaultGridStrength);
        private float m_GridYAxisStrength = SessionState.GetFloat(
            GridYAxisStrengthSessionKey, OmniEditorSpatialBoundary.DefaultGridStrength);
        private float m_GridZAxisStrength = SessionState.GetFloat(
            GridZAxisStrengthSessionKey, OmniEditorSpatialBoundary.DefaultGridStrength);

        /// <summary>グリッド上でX方向に平行な線の色です。アルファは強さとは別に保持します。</summary>
        public UnityEngine.Color GridXAxisColor
        {
            get => m_GridXAxisColor;
            set => SetColor(ref m_GridXAxisColor, value, GridXAxisColorSessionKey);
        }

        /// <summary>グリッド上でY方向に平行な線の色です。アルファは強さとは別に保持します。</summary>
        public UnityEngine.Color GridYAxisColor
        {
            get => m_GridYAxisColor;
            set => SetColor(ref m_GridYAxisColor, value, GridYAxisColorSessionKey);
        }

        /// <summary>グリッド上でZ方向に平行な線の色です。アルファは強さとは別に保持します。</summary>
        public UnityEngine.Color GridZAxisColor
        {
            get => m_GridZAxisColor;
            set => SetColor(ref m_GridZAxisColor, value, GridZAxisColorSessionKey);
        }

        /// <summary>グリッド上でX方向に平行な線の不透明度です。</summary>
        public float GridXAxisStrength
        {
            get => m_GridXAxisStrength;
            set => SetFloat(ref m_GridXAxisStrength, value, GridXAxisStrengthSessionKey);
        }

        /// <summary>グリッド上でY方向に平行な線の不透明度です。</summary>
        public float GridYAxisStrength
        {
            get => m_GridYAxisStrength;
            set => SetFloat(ref m_GridYAxisStrength, value, GridYAxisStrengthSessionKey);
        }

        /// <summary>グリッド上でZ方向に平行な線の不透明度です。</summary>
        public float GridZAxisStrength
        {
            get => m_GridZAxisStrength;
            set => SetFloat(ref m_GridZAxisStrength, value, GridZAxisStrengthSessionKey);
        }

        // 開発中にコード変更で再コンパイル（Domain Reload）が起きるたびに、
        // OmniViewStateRegistry.ClearTransientStatesで全Viewの状態が破棄されると
        // チェックが毎回外れて確認が煩雑になる。SessionStateはEditorプロセスの
        // 生存中だけ保持される値（Assetを生成せず、Editor終了で消える）なので、
        // ここに退避してDomain Reloadだけを生き延びさせる。
        private const string OrthoLogGridEnabledSessionKey = "Omni.OrthoLogGridEnabled";

        private bool m_OrthoLogGridEnabled = SessionState.GetBool(OrthoLogGridEnabledSessionKey, false);

        /// <summary>
        /// Orthographic Scene View専用の対数グリッド表示（画面中央50%が無歪みの矩形、
        /// その外側を対数圧縮）を有効にするかどうかです。Perspective側では参照されません。
        /// </summary>
        public bool OrthoLogGridEnabled
        {
            get => m_OrthoLogGridEnabled;
            set
            {
                bool wasEnabled = m_OrthoLogGridEnabled;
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
        private const double DefaultIdentityHalfExtentFraction = 0.5;

        private double m_OrthoIdentityHalfWidthFraction =
            SessionState.GetFloat(OrthoIdentityHalfWidthFractionSessionKey, (float)DefaultIdentityHalfExtentFraction);

        private double m_OrthoIdentityHalfHeightFraction =
            SessionState.GetFloat(OrthoIdentityHalfHeightFractionSessionKey, (float)DefaultIdentityHalfExtentFraction);

        /// <summary>
        /// 恒等領域の半幅（Hw）を、画面半幅（<c>orthographicSize * aspect</c>）に対する比率で
        /// 表したものです。既定は0.5（画面中央50%）。四隅ドラッグ（ScaleView_Plan K節）で
        /// 上書きされます。
        /// </summary>
        public double OrthoIdentityHalfWidthFraction
        {
            get => m_OrthoIdentityHalfWidthFraction;
            set
            {
                SetValue(ref m_OrthoIdentityHalfWidthFraction, value);
                SessionState.SetFloat(OrthoIdentityHalfWidthFractionSessionKey, (float)value);
            }
        }

        /// <summary>
        /// 恒等領域の半高（Hh）を、画面半高（<c>orthographicSize</c>）に対する比率で
        /// 表したものです。既定は0.5（画面中央50%）。四隅ドラッグ（ScaleView_Plan K節）で
        /// 上書きされます。
        /// </summary>
        public double OrthoIdentityHalfHeightFraction
        {
            get => m_OrthoIdentityHalfHeightFraction;
            set
            {
                SetValue(ref m_OrthoIdentityHalfHeightFraction, value);
                SessionState.SetFloat(OrthoIdentityHalfHeightFractionSessionKey, (float)value);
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

        /// <summary>再描画要求を消費します。</summary>
        public bool ConsumeRepaintRequest()
        {
            bool requiresRepaint = m_RequiresRepaint;
            m_RequiresRepaint = false;
            return requiresRepaint;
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
                1.0f);
        }

        private static UnityEngine.Color NormalizeColor(UnityEngine.Color value)
        {
            return new UnityEngine.Color(
                UnityEngine.Mathf.Clamp01(value.r),
                UnityEngine.Mathf.Clamp01(value.g),
                UnityEngine.Mathf.Clamp01(value.b),
                1.0f);
        }

        private static void WriteColor(string key, UnityEngine.Color value)
        {
            SessionState.SetFloat(key + ".R", value.r);
            SessionState.SetFloat(key + ".G", value.g);
            SessionState.SetFloat(key + ".B", value.b);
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
            m_RequiresRepaint = true;
            Changed?.Invoke();
        }

        // ── Scene View独自飛行（OmniFreeFlightDriver／OmniApproachDriver）の一時状態 ──────
        // Navigation自体はスケール非依存ナビゲーション機能の一部だが、値そのものは
        // Undo/Redo・SessionState永続化・Changed通知のいずれも対象にしない
        // （OrthoWarpDepthOffset等と同じ、毎フレーム更新される内部専用値のパターン）。

        private int m_FlightSpeedStep;
        private double m_FlightScrollAccumulator;
        private double m_FlightLastFrameTime;
        private bool m_FlightWasFlying;
        private double m_ApproachScrollAccumulator;
        // ── Trackball Orbit（OmniTrackballOrbitDriver）の一時状態 ──────
        // 回転中の正本は開始時の対象論理座標・カメラ位置・Quaternionです。ここで保持する値は
        // Undo/Redo・SessionState永続化・Changed通知の対象にしません。
        private TrackballOrbitPhase m_TrackballOrbitPhase;
        private int m_TrackballOrbitControlId;
        private Vector2 m_TrackballOrbitStartMousePosition;
        private Quaternion m_TrackballOrbitStartCameraRotation = Quaternion.identity;
        private LogicalPosition3 m_TrackballOrbitStartLogicalPivot = LogicalPosition3.Zero;
        private LogicalPosition3 m_TrackballOrbitStartLogicalCameraPosition = LogicalPosition3.Zero;
        private LogicalPosition3 m_TrackballOrbitTargetLogicalPosition = LogicalPosition3.Zero;
        private Vector3 m_TrackballOrbitStartCameraPhysicalPosition;
        private Vector3 m_TrackballOrbitStartTargetPhysicalPosition;
        private Vector2 m_TrackballOrbitScreenCenter;
        private Vector2 m_TrackballOrbitTargetGuiPosition;
        private Vector2 m_TrackballOrbitCurrentTargetGuiPosition;
        private float m_TrackballOrbitTargetScreenErrorPixels;
        private TrackballOrbitTargetMode m_TrackballOrbitTargetMode;
        private bool m_TrackballOrbitUsesWarpedSpace;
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
        internal int FlightSpeedStep
        {
            get => m_FlightSpeedStep;
            set => m_FlightSpeedStep = value;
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
        internal LogicalPosition3 TrackballOrbitStartLogicalPivot
        {
            get => m_TrackballOrbitStartLogicalPivot;
            set => m_TrackballOrbitStartLogicalPivot = value;
        }

        internal LogicalPosition3 TrackballOrbitStartLogicalCameraPosition { get => m_TrackballOrbitStartLogicalCameraPosition; set => m_TrackballOrbitStartLogicalCameraPosition = value; }

        internal LogicalPosition3 TrackballOrbitTargetLogicalPosition { get => m_TrackballOrbitTargetLogicalPosition; set => m_TrackballOrbitTargetLogicalPosition = value; }

        internal Vector3 TrackballOrbitStartCameraPhysicalPosition { get => m_TrackballOrbitStartCameraPhysicalPosition; set => m_TrackballOrbitStartCameraPhysicalPosition = value; }

        internal Vector3 TrackballOrbitStartTargetPhysicalPosition { get => m_TrackballOrbitStartTargetPhysicalPosition; set => m_TrackballOrbitStartTargetPhysicalPosition = value; }

        internal Vector2 TrackballOrbitScreenCenter { get => m_TrackballOrbitScreenCenter; set => m_TrackballOrbitScreenCenter = value; }

        internal Vector2 TrackballOrbitTargetGuiPosition { get => m_TrackballOrbitTargetGuiPosition; set => m_TrackballOrbitTargetGuiPosition = value; }

        internal Vector2 TrackballOrbitCurrentTargetGuiPosition { get => m_TrackballOrbitCurrentTargetGuiPosition; set => m_TrackballOrbitCurrentTargetGuiPosition = value; }

        internal float TrackballOrbitTargetScreenErrorPixels { get => m_TrackballOrbitTargetScreenErrorPixels; set => m_TrackballOrbitTargetScreenErrorPixels = value; }

        internal TrackballOrbitTargetMode TrackballOrbitTargetMode { get => m_TrackballOrbitTargetMode; set => m_TrackballOrbitTargetMode = value; }

        /// <summary>
        /// このドラッグの軌道を、ワープ(圧縮)空間で組むかどうかです。
        /// </summary>
        /// <remarks>
        /// <b>ドラッグ開始時に決めて、その間は変えません。</b>開始値
        /// （<see cref="TrackballOrbitStartCameraPhysicalPosition"/>と
        /// <see cref="TrackballOrbitStartTargetPhysicalPosition"/>）は、開始時点の経路が定める
        /// 空間で捕捉されています。途中で空間の判定だけが変わると、その開始値を別の空間の量として
        /// 扱うことになり、線形の値をワープ空間の量として回す（またはその逆）という
        /// 単位の取り違えが起きます。
        /// <para>
        /// 実測: 表現可否の境界（<c>|LogicalPivot| + cameraDistance &gt; limit</c>）を
        /// ドラッグ中にまたぐと、経路が Native から ObserverWarped へ切り替わります
        /// （<c>verify-sceneview:trackball-boundary</c> で再現）。判定を毎フレームやり直していると、
        /// その瞬間に軌道の組み立て方が変わってしまいます。
        /// </para>
        /// </remarks>
        internal bool TrackballOrbitUsesWarpedSpace { get => m_TrackballOrbitUsesWarpedSpace; set => m_TrackballOrbitUsesWarpedSpace = value; }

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
                in m_TrackballOrbitStartLogicalPivot,
                in m_TrackballOrbitTargetLogicalPosition,
                m_TrackballOrbitScreenCenter,
                m_TrackballOrbitTargetGuiPosition,
                m_TrackballOrbitCurrentTargetGuiPosition,
                m_TrackballOrbitTargetScreenErrorPixels,
                m_TrackballOrbitTargetMode,
                m_TrackballOrbitStartPivotDistance,
                m_TrackballOrbitHasDiagnostics);
        }
    }
}
