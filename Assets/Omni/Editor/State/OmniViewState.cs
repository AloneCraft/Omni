using System;
using UnityEditor;

namespace Omni.Editor.State
{
    /// <summary>
    /// Perspective Scene Viewの標準座標平面に使う格子密度です。
    /// </summary>
    public enum SpatialGridDisplayMode
    {
        /// <summary>カメラ近傍は詳細、遠方は粗い補助線で表示します。</summary>
        Adaptive,

        /// <summary>選択中の細かさでFloatLimit全域を表示します。</summary>
        Full,

        /// <summary>FloatLimit全域を粗い補助線だけで表示します。</summary>
        Coarse,
    }

    /// <summary>
    /// Radial Scene ViewのFloatLimit外に使う対数目盛りの基数です。
    /// </summary>
    public enum RadialGridGraduation
    {
        /// <summary>10のべき乗を目盛りにします。</summary>
        Decimal,

        /// <summary>2のべき乗を目盛りにします。</summary>
        Binary,
    }

    /// <summary>
    /// 1つのScene Viewに属する一時的な表示状態です。
    /// </summary>
    public sealed class OmniViewState
    {
        private bool m_SyncViewToCamera;
        private bool m_UseGameCameraAsWarpCenter;
        private UnityEngine.Camera m_WarpCameraOverride;
        private bool m_RequiresRepaint;
        private bool m_PendingLevelReset;

        internal OmniViewState()
        {
            m_RequiresRepaint = true;
        }

        /// <summary>状態が変更されたときに発生します。</summary>
        public event Action Changed;

        /// <summary>Scene ViewをWarpカメラ位置に継続追従させるかどうかです。</summary>
        public bool SyncViewToCamera
        {
            get => m_SyncViewToCamera;
            set => SetValue(ref m_SyncViewToCamera, value);
        }

        /// <summary>
        /// 次のScene View描画時に、姿勢からYaw以外（ピッチ・ロール）を取り除いて
        /// 水平へ戻すことを要求する一回限りのフラグです。<see cref="SyncViewToCamera"/>を
        /// 外した直後、同期中に貼り付けていたWarpカメラの回転が傾いたまま残るのを
        /// 直すために使います。UIの変更通知（<see cref="Changed"/>）とは無関係な
        /// 内部シグナルなので、あえて<see cref="SetValue{T}"/>を経由しません。
        /// </summary>
        internal bool PendingLevelReset
        {
            get => m_PendingLevelReset;
            set => m_PendingLevelReset = value;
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

        private const string SpatialGridDisplayModeSessionKey = "Omni.SpatialGridDisplayMode";
        private SpatialGridDisplayMode m_SpatialGridDisplayMode =
            (SpatialGridDisplayMode)SessionState.GetInt(
                SpatialGridDisplayModeSessionKey,
                (int)SpatialGridDisplayMode.Adaptive);

        /// <summary>
        /// Perspective Scene Viewの標準座標平面に使う格子密度です。
        /// Scene ViewごとにEditor起動中だけ保持します。
        /// </summary>
        public SpatialGridDisplayMode SpatialGridDisplayMode
        {
            get => m_SpatialGridDisplayMode;
            set
            {
                SetValue(ref m_SpatialGridDisplayMode, value);
                SessionState.SetInt(SpatialGridDisplayModeSessionKey, (int)value);
            }
        }

        private const string RadialGridGraduationSessionKey = "Omni.RadialGridGraduation";
        private RadialGridGraduation m_RadialGridGraduation =
            (RadialGridGraduation)SessionState.GetInt(
                RadialGridGraduationSessionKey,
                (int)RadialGridGraduation.Decimal);

        /// <summary>
        /// Radial Scene ViewのFloatLimit外に使う対数目盛りの基数です。
        /// Scene ViewごとにEditor起動中だけ保持します。
        /// </summary>
        public RadialGridGraduation RadialGridGraduation
        {
            get => m_RadialGridGraduation;
            set
            {
                SetValue(ref m_RadialGridGraduation, value);
                SessionState.SetInt(RadialGridGraduationSessionKey, (int)value);
            }
        }

        private const string GridXAxisColorSessionKey = "Omni.GridXAxisColor";
        private const string GridYAxisColorSessionKey = "Omni.GridYAxisColor";
        private const string GridZAxisColorSessionKey = "Omni.GridZAxisColor";
        private const string GridXAxisStrengthSessionKey = "Omni.GridXAxisStrength";
        private const string GridYAxisStrengthSessionKey = "Omni.GridYAxisStrength";
        private const string GridZAxisStrengthSessionKey = "Omni.GridZAxisStrength";

        private static readonly UnityEngine.Color DefaultGridXAxisColor =
            new UnityEngine.Color(1.0f, 0.0f, 0.0f, 1.0f);
        private static readonly UnityEngine.Color DefaultGridYAxisColor =
            new UnityEngine.Color(0.0f, 1.0f, 0.0f, 1.0f);
        private static readonly UnityEngine.Color DefaultGridZAxisColor =
            new UnityEngine.Color(0.0f, 0.45f, 1.0f, 1.0f);
        private const float DefaultGridStrength = 0.22f;

        private UnityEngine.Color m_GridXAxisColor = ReadColor(
            GridXAxisColorSessionKey, DefaultGridXAxisColor);
        private UnityEngine.Color m_GridYAxisColor = ReadColor(
            GridYAxisColorSessionKey, DefaultGridYAxisColor);
        private UnityEngine.Color m_GridZAxisColor = ReadColor(
            GridZAxisColorSessionKey, DefaultGridZAxisColor);
        private float m_GridXAxisStrength = SessionState.GetFloat(
            GridXAxisStrengthSessionKey, DefaultGridStrength);
        private float m_GridYAxisStrength = SessionState.GetFloat(
            GridYAxisStrengthSessionKey, DefaultGridStrength);
        private float m_GridZAxisStrength = SessionState.GetFloat(
            GridZAxisStrengthSessionKey, DefaultGridStrength);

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
    }
}
