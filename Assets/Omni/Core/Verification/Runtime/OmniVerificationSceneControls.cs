using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.Universal;
using UnityEngine.UIElements;

namespace Omni.Verification
{
    /// <summary>
    /// Functions検証Sceneの主Cameraへ付ける共通操作です。Play中は画面左端のパネルから、
    /// 対数（Radial）／標準描画の切替、物体の往復、MotionVectorsの表示、検証一覧への復帰を行います。
    /// Edit ModeではScene ViewのOverlayとInspectorが同じ <see cref="SetRadialEnabled"/> を使います。
    /// Sceneの説明文と比較列の見出しもここが持ち、Play中はパネルと画面上に、Edit ModeではGame View（OnGUI）と
    /// Scene Viewに出します（3D文字の資産を使わないため）。
    /// </summary>
    /// <remarks>
    /// MotionVectorsの表示はURPのRendering Debugger（<see cref="DebugFullScreenMode.MotionVector"/>）を
    /// 画面全体へ出します。URPはこの表示だけではMotionVectorsを作らないため、表示中はこのCameraへ
    /// Motion入力を要求する空のPassを積みます。Rendering DebuggerはEditorと開発ビルドにだけあります。
    /// </remarks>
    [AddComponentMenu("Omni/Verification/Verification Scene Controls")]
    [ExecuteAlways]
    [DisallowMultipleComponent]
    [RequireComponent(typeof(Camera))]
    public sealed class OmniVerificationSceneControls : MonoBehaviour
    {
        internal const string PanelName = "omni-verification-scene-controls";
        internal const string RadialButtonName = "omni-verification-radial";
        internal const string MotionButtonName = "omni-verification-motion";
        internal const string MotionVectorsButtonName = "omni-verification-motion-vectors";
        internal const string BackButtonName = "omni-verification-back";
        internal const string DescriptionLabelName = "omni-verification-description";
        internal const string ColumnLabelClassName = "omni-verification-column-label";
        internal const string BodyName = "omni-verification-body";
        internal const string PinButtonName = "omni-verification-pin";
        internal const string TabButtonName = "omni-verification-tab";
        internal const string ResetViewButtonName = "omni-verification-reset-view";
        internal const string LanguageButtonName = "omni-verification-language";
        internal const string DetailsButtonName = "omni-verification-details";

        /// <summary>パネルが滑り出る・畳まれる時間（秒）です。</summary>
        private const float SlideSeconds = 0.18f;

        /// <summary>マウスがパネルから離れてから畳むまでの時間（ミリ秒）です。</summary>
        private const long CollapseDelayMilliseconds = 600;
        internal const string MotionVectorsLegendName = "omni-verification-motion-vectors-legend";

        /// <summary>パネルの幅です（1280x720基準の座標）。検証の対象を隠さないよう細い1列にします。</summary>
        public const float PanelWidth = 440f;

        /// <summary>列見出しを基準の物体から上へ離す距離（m）です。</summary>
        public const float ColumnLabelHeight = 1.6f;

        /// <summary>
        /// 見本の見出しと説明です。基準の物体の上に表示します。日本語と英語を持ち、パネルの言語の切り替えで表示を替えます
        /// (英語が空なら日本語を出します)。
        /// </summary>
        [System.Serializable]
        public struct ColumnLabel
        {
            [Tooltip("見出しの文字(日本語)です。")]
            public string text;

            [Tooltip("見出しを出す位置の基準にする物体です。")]
            public Transform anchor;

            [Tooltip("見出しの文字(英語)です。空なら日本語を出します。")]
            public string english;

            [Tooltip("見出しの下に出す説明(日本語)です。何を見るかを書きます。空なら見出しだけです。")]
            [TextArea]
            public string detail;

            [Tooltip("見出しの下に出す説明(英語)です。空なら日本語を出します。")]
            [TextArea]
            public string detailEnglish;

            [Tooltip("見出しの位置を求める Camera です。空ならこの部品の Camera です(画面を分けて並べる Scene で、副 Camera の画面に出すときに使う)。")]
            public Camera camera;

            [Tooltip("見出しの最大の幅です(1280x720 基準)。0 なら 320 です。")]
            public float width;

            [Tooltip("見出しの置き場所です。0: 基準の物体の上(説明も続けて出す)。1: 列の上端の中央(説明は列の下端)。" +
                "2 以上: 列の上端の (値 − 1) 行目で、基準の物体の真上の横位置(物の名前など)。1 以上は見本の絵を隠しません。")]
            public int placement;

            /// <summary>見出しの最大の幅(1280x720 基準)。</summary>
            public float MaxWidth => this.width > 0f ? this.width : 320f;

            public ColumnLabel(string text, Transform anchor)
            {
                this.text = text;
                this.anchor = anchor;
                this.english = null;
                this.detail = null;
                this.detailEnglish = null;
                this.camera = null;
                this.width = 0f;
                this.placement = PlacementAnchor;
            }

            public ColumnLabel(string text, string english, Transform anchor, string detail = null, string detailEnglish = null)
            {
                this.text = text;
                this.anchor = anchor;
                this.english = english;
                this.detail = detail;
                this.detailEnglish = detailEnglish;
                this.camera = null;
                this.width = 0f;
                this.placement = PlacementAnchor;
            }
        }

        /// <summary>今の表示言語での見出しと説明(説明があれば改行して続ける)です。</summary>
        public static string ColumnLabelText(ColumnLabel column)
        {
            bool japanese = OmniVerificationUiText.Japanese;
            string title = japanese || string.IsNullOrEmpty(column.english) ? column.text : column.english;
            string detail = japanese || string.IsNullOrEmpty(column.detailEnglish) ? column.detail : column.detailEnglish;
            return string.IsNullOrEmpty(detail) ? title : title + "\n" + detail;
        }

        /// <summary>見出しを基準の物体の上に出す(説明も続けて出す。既定)。</summary>
        public const int PlacementAnchor = 0;

        /// <summary>見出しを列の上端の中央に出す。説明は「説明を出す」にしたときだけ列の下端に出す。</summary>
        public const int PlacementColumnTop = 1;

        /// <summary>
        /// 見出しを列の上端の 2 行目、基準の物体の真上の横位置に出す(画面を貫く長い物の名前など)。3 以上は 3 行目以降
        /// (同じ横位置に並ぶ別の段の名前を重ねないため)。
        /// </summary>
        public const int PlacementTopAtAnchor = 2;

        /// <summary>今の言語での見出しだけ。</summary>
        public static string ColumnLabelTitle(ColumnLabel column) =>
            OmniVerificationUiText.Japanese || string.IsNullOrEmpty(column.english) ? column.text : column.english;

        /// <summary>今の言語での説明だけ(無ければ空)。</summary>
        public static string ColumnLabelDetail(ColumnLabel column) =>
            (OmniVerificationUiText.Japanese || string.IsNullOrEmpty(column.detailEnglish) ? column.detail : column.detailEnglish) ?? string.Empty;

        /// <summary>
        /// 画面に出す見出しの文字です。基準の物体の上に出す見出し(<see cref="PlacementAnchor"/>)は、「説明を出す」にしたときだけ説明を続けます。
        /// ほかの置き場所では見出しだけです(説明は <see cref="TryColumnDetailGuiPoint"/> の位置へ別に出す)。
        /// </summary>
        public static string ColumnLabelDisplayText(ColumnLabel column)
        {
            if (column.placement == PlacementAnchor && OmniVerificationUiVisibility.DetailsShown) return ColumnLabelText(column);
            return ColumnLabelTitle(column);
        }

        /// <summary>見出しの 1 行の高さ(画面のピクセル)。上端の 2 行目の位置に使う。</summary>
        public static float ColumnLabelRowHeight => OmniVerificationUiText.BaseFontSize * 1.9f * Mathf.Max(0.25f, Screen.width / 1280f);

        /// <summary>
        /// 見出しの置き場所(左上が原点の画面のピクセル)です。<paramref name="topAligned"/> が true なら見出しの上端、false なら下端の位置です。
        /// 置けないとき(物体が後ろ、列の外)は false。
        /// </summary>
        public static bool TryColumnLabelGuiPoint(Camera camera, ColumnLabel column, out Vector2 point, out bool topAligned)
        {
            Rect rect = camera.pixelRect;
            float top = Screen.height - rect.yMax + 4f;
            point = default;
            topAligned = true;
            if (column.placement == PlacementColumnTop)
            {
                point = new Vector2(rect.center.x, top);
                return true;
            }
            Vector3 screen = ColumnLabelScreenPoint(camera, column);
            if (screen.z <= 0f) return false;
            if (column.placement >= PlacementTopAtAnchor)
            {
                // 物が列(操作のタブを除く)の外なら出さない。端へ寄せると、ほかの名前と重なるため。
                Vector2 bounds = ColumnGuiHorizontalBounds(camera);
                if (screen.x < bounds.x || screen.x > bounds.y) return false;
                point = new Vector2(screen.x, top + ColumnLabelRowHeight * (column.placement - 1));
                return true;
            }
            point = new Vector2(screen.x, Screen.height - screen.y);
            topAligned = false;
            return true;
        }

        /// <summary>
        /// 見出しを収める横の範囲(左上が原点の画面のピクセル)。列の外へはみ出して隣の列の絵を隠さないようにする。
        /// 画面の左端の列は、左上の操作のタブの幅だけ空ける。
        /// </summary>
        public static Vector2 ColumnGuiHorizontalBounds(Camera camera)
        {
            Rect rect = camera.pixelRect;
            float left = rect.xMin + 4f;
            if (rect.xMin < 1f) left += 100f * Mathf.Max(0.25f, Screen.width / 1280f);
            return new Vector2(left, rect.xMax - 4f);
        }

        /// <summary>見出しの左端を、幅 <paramref name="width"/> の箱が <paramref name="bounds"/> に収まるように決めます。</summary>
        public static float ClampLabelLeft(float centerX, float width, Vector2 bounds)
        {
            float left = centerX - width * 0.5f;
            if (left + width > bounds.y) left = bounds.y - width;
            if (left < bounds.x) left = bounds.x;
            return left;
        }

        /// <summary>
        /// 説明を見出しと別に出す置き場所(列の下端の中央。下端の位置)。「説明を出す」でないとき、説明が無いとき、
        /// 見出しに説明を続けて出す置き場所(<see cref="PlacementAnchor"/>)では false。
        /// </summary>
        public static bool TryColumnDetailGuiPoint(Camera camera, ColumnLabel column, out Vector2 point)
        {
            point = default;
            if (!OmniVerificationUiVisibility.DetailsShown || column.placement == PlacementAnchor || string.IsNullOrEmpty(ColumnLabelDetail(column)))
                return false;
            Rect rect = camera.pixelRect;
            point = new Vector2(rect.center.x, Screen.height - rect.yMin - 4f);
            return true;
        }

        /// <summary>Editorの生成器がパネルへ設定する、Omni同梱のRuntimeテーマです。</summary>
        public static readonly string DefaultThemePath = OmniProductPaths.Combine("Runtime/UI/UnityDefaultRuntimeTheme.tss");

        [Tooltip("対数／標準を切り替えるRadialCameraです。空なら同じGameObjectのものを使います。")]
        [SerializeField]
        private RadialCamera m_RadialCamera;

        [Tooltip("「Motion」で往復させる対象です。空ならSceneから探します。")]
        [SerializeField]
        private OmniVerificationMotion m_Motion;

        [Tooltip("パネルのUI Toolkitテーマです。")]
        [SerializeField]
        private ThemeStyleSheet m_Theme;

        [Tooltip("他のUI Toolkit画面より手前に表示するための並び順です。")]
        [SerializeField]
        private int m_SortingOrder = 1001;

        [Tooltip("このSceneで何を確かめるかの説明です。")]
        [SerializeField, TextArea]
        private string m_Description = string.Empty;

        [Tooltip("このSceneで何を確かめるかの説明(英語)です。空なら日本語を出します。")]
        [SerializeField, TextArea]
        private string m_DescriptionEnglish = string.Empty;

        [Tooltip("比較する列の見出しです。")]
        [SerializeField]
        private ColumnLabel[] m_ColumnLabels = System.Array.Empty<ColumnLabel>();

        [Tooltip("対数（Radial）描画を OFF にしたとき画面の中央に出す説明です（例: 原点から遠く、標準描画では何も描かれない理由）。空なら出しません。")]
        [SerializeField, TextArea]
        private string m_RadialOffNote = string.Empty;

        [Tooltip("対数描画を OFF にしたときの説明(英語)です。空なら日本語を出します。")]
        [SerializeField, TextArea]
        private string m_RadialOffNoteEnglish = string.Empty;

        private Label m_RadialOffLabel;
        private Label m_CapabilityLabel;

        [Tooltip("新方式(面と視線の交点)と Geometry Shader を使えない環境で、その理由を画面に出します。")]
        [SerializeField]
        private bool m_ShowFacePlaneCapabilityNote;
        private static GUIStyle s_EditLabelStyle;
        private static Texture2D s_EditLabelBackground;

        private static string s_ReturnScenePath;
        private static OmniVerificationSceneControls s_Active;

        /// <summary>パネルを作ったときに呼ばれます（描画回帰の欄を足すため）。</summary>
        public static event System.Action<OmniVerificationSceneControls> PanelCreated;

        /// <summary>Play中にパネルを出している共通操作です。無ければnullです。</summary>
        public static OmniVerificationSceneControls Active => s_Active != null && s_Active.m_Body != null ? s_Active : null;

        private VisualElement m_Panel;
        private ScrollView m_Body;
        private Button m_PinButton;
        private Button m_Tab;
        private int m_PointerInsideCount;
        private int m_CollapseRequestId;
        private bool m_Expanded;
        private bool m_Pinned;
        private Label m_MotionVectorsLegend;

        private GameObject m_UiObject;
        private PanelSettings m_PanelSettings;
        private Button m_RadialButton;
        private Button m_MotionButton;
        private Button m_MotionVectorsButton;
        private MotionInputPass m_MotionInputPass;
        private bool m_ShowingMotionVectors;
        private DebugFullScreenMode m_PreviousFullScreenMode;
        private int m_PreviousFullScreenPercent;
        private readonly List<Label> m_ColumnElements = new List<Label>();
        private readonly List<Label> m_DetailElements = new List<Label>();
        private Button m_DetailsButton;

        /// <summary>
        /// 検証一覧から開いたときに戻り先となるScene pathです。一覧を経由しないPlayでは空です。
        /// </summary>
        public static string ReturnScenePath
        {
            get => s_ReturnScenePath;
            set => s_ReturnScenePath = value;
        }

        /// <summary>切替対象のRadialCameraです。無ければnullです。</summary>
        public RadialCamera RadialCamera
        {
            get
            {
                if (this.m_RadialCamera == null)
                {
                    this.m_RadialCamera = this.GetComponent<RadialCamera>();
                }

                return this.m_RadialCamera;
            }
        }

        /// <summary>往復させる対象です。無ければnullです。</summary>
        public OmniVerificationMotion Motion
        {
            get
            {
                if (this.m_Motion == null)
                {
                    this.m_Motion = FindAnyObjectByType<OmniVerificationMotion>();
                }

                return this.m_Motion;
            }
        }

        /// <summary>対数描画が有効ならtrueです。</summary>
        public bool RadialEnabled
        {
            get
            {
                RadialCamera radialCamera = this.RadialCamera;
                return radialCamera != null && radialCamera.enabled;
            }
        }

        /// <summary>MotionVectorsを表示中ならtrueです。</summary>
        public bool ShowingMotionVectors => this.m_ShowingMotionVectors;

        /// <summary>このSceneで何を確かめるかの説明です(日本語)。</summary>
        public string Description => this.m_Description;

        /// <summary>このSceneで何を確かめるかの説明です(英語。空なら日本語)。</summary>
        public string DescriptionEnglish => this.m_DescriptionEnglish;

        /// <summary>今の表示言語での説明です。</summary>
        public string LocalizedDescription =>
            OmniVerificationUiText.Japanese || string.IsNullOrEmpty(this.m_DescriptionEnglish) ? this.m_Description : this.m_DescriptionEnglish;

        /// <summary>比較する列の見出しです。</summary>
        public IReadOnlyList<ColumnLabel> ColumnLabels => this.m_ColumnLabels;

        /// <summary>説明文と列見出しを設定します。表示中のパネルには次にパネルを作るときに反映します。</summary>
        public void ConfigureLabels(string description, ColumnLabel[] columns)
        {
            this.ConfigureLabels(description, null, columns);
        }

        /// <summary>説明文(日本語・英語)と列見出しを設定します。表示中のパネルには次にパネルを作るときに反映します。</summary>
        public void ConfigureLabels(string description, string descriptionEnglish, ColumnLabel[] columns)
        {
            this.m_Description = description ?? string.Empty;
            this.m_DescriptionEnglish = descriptionEnglish ?? string.Empty;
            this.m_ColumnLabels = columns ?? System.Array.Empty<ColumnLabel>();
        }

        /// <summary>対数（Radial）描画を OFF にしたとき画面の中央に出す説明(日本語・英語)を設定します。空なら出しません。</summary>
        /// <summary>
        /// 新方式(面と視線の交点)と Geometry Shader を使えない環境(WebGPU・Metal など)で、その理由を画面に出すかを設定します
        /// (長い三角形を比べる D05・D06 で使う。<see cref="Omni.OmniFacePlaneCapability"/>)。
        /// </summary>
        public void ConfigureFacePlaneCapabilityNote(bool show)
        {
            this.m_ShowFacePlaneCapabilityNote = show;
        }

        /// <summary>画面に出す、新方式を使えない理由(出さないなら空)。</summary>
        public string FacePlaneCapabilityNote =>
            this.m_ShowFacePlaneCapabilityNote ? Omni.OmniFacePlaneCapability.CurrentReason(OmniVerificationUiText.Japanese) : string.Empty;

        public void ConfigureRadialOffNote(string note, string noteEnglish)
        {
            this.m_RadialOffNote = note ?? string.Empty;
            this.m_RadialOffNoteEnglish = noteEnglish ?? string.Empty;
        }

        /// <summary>今の表示言語での、対数描画を OFF にしたときの説明です。</summary>
        public string LocalizedRadialOffNote =>
            OmniVerificationUiText.Japanese || string.IsNullOrEmpty(this.m_RadialOffNoteEnglish) ? this.m_RadialOffNote : this.m_RadialOffNoteEnglish;

        /// <summary>
        /// 表示言語(日本語・英語)を切り替え、パネルと見出しを作り直します。Editor と Player の両方で使えます
        /// (Play を止めると、Editor では Omni の表示言語へ戻ります)。
        /// </summary>
        public void ToggleLanguage()
        {
            OmniVerificationUiText.SetJapanese(!OmniVerificationUiText.Japanese);
            if (this.m_UiObject != null)
            {
                bool expanded = this.m_Expanded;
                bool pinned = this.m_Pinned;
                this.CreatePanel();
                if (pinned) this.SetPinned(true);
                else if (expanded) this.SetExpanded(true);
            }
        }

        /// <summary>
        /// 列見出しを出す画面の位置(ピクセル。z はカメラからの奥行き、0 以下なら後ろ)です。
        /// 基準の物体とカメラが Logical の座標で精度を保てるときは、Logical で差を取ってから投影します
        /// (原点から遠い Scene では Unity の座標が float で数十 m ずれるため)。Radial の写像は視線の向きを保つので、写像の前の向きで置けます。
        /// </summary>
        public static Vector3 ColumnLabelScreenPoint(Camera camera, ColumnLabel column)
        {
            if (Omni.Logical.RenderPose.TryResolve(column.anchor, out Omni.Logical.RenderPose anchorPose) && anchorPose.PrecisionGuaranteed &&
                Omni.Logical.RenderPose.TryResolve(camera.transform, out Omni.Logical.RenderPose cameraPose) && cameraPose.PrecisionGuaranteed &&
                Omni.Logical.Position3.TryDifference(anchorPose.Position, cameraPose.Position, out Omni.Logical.Vector3 difference) &&
                difference.TryToFloat3(out Unity.Mathematics.float3 offset))
            {
                Vector3 relative = new Vector3(offset.x, offset.y, offset.z) + Vector3.up * ColumnLabelHeight;
                Vector3 local = Quaternion.Inverse(camera.transform.rotation) * relative;
                Vector4 clip = camera.projectionMatrix * new Vector4(local.x, local.y, -local.z, 1f);
                if (!(clip.w > 0f))
                {
                    return new Vector3(0f, 0f, -1f);
                }
                // 画面の一部へ描く Camera(rect)では、その範囲の左下からの位置にする。
                Rect pixelRect = camera.pixelRect;
                return new Vector3(
                    pixelRect.x + (clip.x / clip.w * 0.5f + 0.5f) * camera.pixelWidth,
                    pixelRect.y + (clip.y / clip.w * 0.5f + 0.5f) * camera.pixelHeight,
                    local.z);
            }
            return camera.WorldToScreenPoint(ColumnLabelPosition(column));
        }

        /// <summary>列見出しを出すワールド位置です。基準の物体の上です。</summary>
        public static Vector3 ColumnLabelPosition(ColumnLabel column)
        {
            return column.anchor.position + Vector3.up * ColumnLabelHeight;
        }

        /// <summary>
        /// MotionVectorsを表示できる環境ならtrueです。URPのRendering DebuggerはEditorと開発ビルドにだけあります。
        /// </summary>
        public static bool MotionVectorsDisplayAvailable => Debug.isDebugBuild;

        /// <summary>
        /// 主Cameraへ自由飛行と共通操作を付け、同じCameraのRadialCameraと往復対象を配線します。
        /// 既存のComponentは再利用し、Inspectorで変えた値を上書きしません（参照だけを揃えます）。
        /// </summary>
        public static OmniVerificationSceneControls Install(Camera camera, OmniVerificationMotion motion, ThemeStyleSheet theme)
        {
            if (camera == null)
            {
                return null;
            }

            OmniVerificationFlyCamera.GetOrAdd(camera);
            if (!camera.TryGetComponent(out OmniVerificationSceneControls controls))
            {
                controls = camera.gameObject.AddComponent<OmniVerificationSceneControls>();
            }

            controls.Configure(camera.GetComponent<RadialCamera>(), motion, theme);
            return controls;
        }

        /// <summary>生成器が参照を設定します。</summary>
        public void Configure(RadialCamera radialCamera, OmniVerificationMotion motion, ThemeStyleSheet theme)
        {
            this.m_RadialCamera = radialCamera;
            this.m_Motion = motion;
            if (theme != null)
            {
                this.m_Theme = theme;
            }
        }

        /// <summary>対数描画（true）と標準描画（false）を切り替えます。RadialCameraが無ければfalseを返します。</summary>
        public bool SetRadialEnabled(bool enabled)
        {
            RadialCamera radialCamera = this.RadialCamera;
            if (radialCamera == null)
            {
                this.UpdateButtons();
                return false;
            }

            radialCamera.enabled = enabled;
            this.UpdateButtons();
            RadialEnabledChanged?.Invoke(this);
            return true;
        }

        /// <summary>
        /// <see cref="SetRadialEnabled"/>でRadialの有効／無効が切り替わった後に呼ばれます。
        /// 比較の列を持たない検証Sceneの、Radial版のMaterialへの差し替えと復元に使います（Editor側が購読）。
        /// </summary>
        public static event System.Action<OmniVerificationSceneControls> RadialEnabledChanged;

        /// <summary>往復を開始または停止します。Play中で対象があるときだけ動きます。</summary>
        public bool SetMotionPlaying(bool playing)
        {
            OmniVerificationMotion motion = this.Motion;
            if (motion == null || !motion.HasTargets)
            {
                this.UpdateButtons();
                return false;
            }

            motion.SetPlaying(playing);
            this.UpdateButtons();
            return motion.Playing == playing;
        }

        /// <summary>MotionVectorsの画面全体表示を切り替えます。表示できない環境ではfalseを返します。</summary>
        public bool SetMotionVectorsVisible(bool visible)
        {
            if (visible == this.m_ShowingMotionVectors)
            {
                return true;
            }

            if (visible && !MotionVectorsDisplayAvailable)
            {
                this.UpdateButtons();
                return false;
            }

            DebugDisplaySettingsRendering rendering = UniversalRenderPipelineDebugDisplaySettings.Instance.renderingSettings;
            if (visible)
            {
                this.m_PreviousFullScreenMode = rendering.fullScreenDebugMode;
                this.m_PreviousFullScreenPercent = rendering.fullScreenDebugModeOutputSizeScreenPercent;
                rendering.fullScreenDebugMode = DebugFullScreenMode.MotionVector;
                rendering.fullScreenDebugModeOutputSizeScreenPercent = 100;
                this.m_MotionInputPass ??= new MotionInputPass();
                RenderPipelineManager.beginCameraRendering += this.OnBeginCameraRendering;
            }
            else
            {
                RenderPipelineManager.beginCameraRendering -= this.OnBeginCameraRendering;
                rendering.fullScreenDebugMode = this.m_PreviousFullScreenMode;
                rendering.fullScreenDebugModeOutputSizeScreenPercent = this.m_PreviousFullScreenPercent;
            }

            this.m_ShowingMotionVectors = visible;
            this.UpdateButtons();
            return true;
        }

        /// <summary>検証一覧のSceneへ戻ります。一覧を経由していなければfalseを返します。</summary>
        public bool ReturnToList()
        {
            if (string.IsNullOrEmpty(s_ReturnScenePath))
            {
                return false;
            }

            FunctionsVerificationLauncher.LoadScene(s_ReturnScenePath);
            return true;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            s_ReturnScenePath = null;
            s_Active = null;
            PanelCreated = null;
        }

        private void OnEnable()
        {
            if (Application.isPlaying)
            {
                this.CreatePanel();
            }
        }

        private void OnDisable()
        {
            if (Application.isPlaying)
            {
                this.SetMotionVectorsVisible(false);
            }
            this.DestroyPanel();
        }

        /// <summary>
        /// Edit Mode の Game View に、比較列の見出しと説明(と対数描画 OFF の説明)を出します。Play 中はパネルが同じものを出すので何もしません。
        /// 大きさは Play 中のパネル(1280x720 基準で画面の幅に合わせて拡大)に合わせます。
        /// </summary>
        private void OnGUI()
        {
            if (Application.isPlaying)
            {
                return;
            }

            Camera camera = this.GetComponent<Camera>();
            if (camera == null)
            {
                return;
            }

            float scale = Mathf.Max(0.25f, Screen.width / 1280f);
            // 長い説明の表示を切り替えるボタン(右下。上端は列の見出しを出すので空ける。Play 中はパネルのボタンと N キー)。
            if (this.HasColumnDetails)
            {
                var buttonRect = new Rect(Screen.width - 190f * scale - 8f, Screen.height - 26f * scale - 8f, 190f * scale, 26f * scale);
                var buttonStyle = new GUIStyle(GUI.skin.button) { fontSize = Mathf.RoundToInt(OmniVerificationUiText.BaseFontSize * scale) };
                if (GUI.Button(buttonRect, OmniVerificationUiText.DetailsButton, buttonStyle))
                {
                    OmniVerificationUiVisibility.ToggleDetails();
                }
            }
            if (Event.current.type != EventType.Repaint)
            {
                return;
            }

            if (s_EditLabelBackground == null)
            {
                s_EditLabelBackground = new Texture2D(1, 1) { hideFlags = HideFlags.HideAndDontSave };
                s_EditLabelBackground.SetPixel(0, 0, new Color(0.1f, 0.1f, 0.1f, 0.7f));
                s_EditLabelBackground.Apply();
            }
            if (s_EditLabelStyle == null)
            {
                s_EditLabelStyle = new GUIStyle(GUI.skin.label)
                {
                    alignment = TextAnchor.UpperCenter,
                    wordWrap = true,
                    richText = false,
                };
                s_EditLabelStyle.normal.textColor = Color.white;
            }
            s_EditLabelStyle.normal.background = s_EditLabelBackground;
            s_EditLabelStyle.fontSize = Mathf.RoundToInt(OmniVerificationUiText.BaseFontSize * scale);
            s_EditLabelStyle.padding = new RectOffset(Mathf.RoundToInt(6 * scale), Mathf.RoundToInt(6 * scale), 2, 2);

            foreach (ColumnLabel column in this.m_ColumnLabels)
            {
                if (column.anchor == null || string.IsNullOrEmpty(column.text))
                {
                    continue;
                }

                Camera columnCamera = column.camera != null ? column.camera : camera;
                Vector2 bounds = column.placement == PlacementAnchor ? new Vector2(float.MinValue, float.MaxValue) : ColumnGuiHorizontalBounds(columnCamera);
                if (TryColumnLabelGuiPoint(columnCamera, column, out Vector2 point, out bool topAligned))
                {
                    bool compact = column.placement >= PlacementTopAtAnchor;
                    s_EditLabelStyle.fontSize = Mathf.RoundToInt(OmniVerificationUiText.BaseFontSize * scale * (compact ? 0.8f : 1f));
                    s_EditLabelStyle.wordWrap = column.placement == PlacementAnchor;
                    DrawEditLabel(ColumnLabelDisplayText(column), point, column.MaxWidth * scale, topAligned ? 2 : 0, bounds);
                    s_EditLabelStyle.fontSize = Mathf.RoundToInt(OmniVerificationUiText.BaseFontSize * scale);
                    s_EditLabelStyle.wordWrap = true;
                }
                if (TryColumnDetailGuiPoint(columnCamera, column, out Vector2 detailPoint))
                {
                    DrawEditLabel(ColumnLabelDetail(column), detailPoint, column.MaxWidth * scale, 0, bounds);
                }
            }

            string note = this.LocalizedRadialOffNote;
            if (!this.RadialEnabled && !string.IsNullOrEmpty(note))
            {
                DrawEditLabel(note, new Vector2(Screen.width * 0.5f, Screen.height * 0.5f), 640f * scale, 1);
            }

            string capability = this.FacePlaneCapabilityNote;
            if (!string.IsNullOrEmpty(capability))
            {
                DrawEditLabel(capability, new Vector2(Screen.width * 0.5f, Screen.height * 0.75f), 640f * scale, 1);
            }
        }

        /// <summary>説明を持つ列があるなら true(説明の切り替えボタンを出す)。</summary>
        private bool HasColumnDetails
        {
            get
            {
                foreach (ColumnLabel column in this.m_ColumnLabels)
                    if (!string.IsNullOrEmpty(column.detail)) return true;
                return false;
            }
        }

        /// <summary><paramref name="align"/>: 0 は point が下端、1 は中央、2 は上端。</summary>
        private static void DrawEditLabel(string text, Vector2 point, float maxWidth, int align)
        {
            DrawEditLabel(text, point, maxWidth, align, new Vector2(float.MinValue, float.MaxValue));
        }

        private static void DrawEditLabel(string text, Vector2 point, float maxWidth, int align, Vector2 bounds)
        {
            var content = new GUIContent(text);
            float width = Mathf.Min(maxWidth, bounds.y - bounds.x, s_EditLabelStyle.CalcSize(content).x + 1f);
            float height = s_EditLabelStyle.CalcHeight(content, width);
            float top = align == 1 ? point.y - height * 0.5f : align == 2 ? point.y : point.y - height;
            GUI.Label(new Rect(ClampLabelLeft(point.x, width, bounds), top, width, height), content, s_EditLabelStyle);
        }

        private void LateUpdate()
        {
            if (!Application.isPlaying)
            {
                return;
            }

            if (this.m_CapabilityLabel != null)
            {
                string capability = this.FacePlaneCapabilityNote;
                if (this.m_CapabilityLabel.text != capability) this.m_CapabilityLabel.text = capability;
                this.m_CapabilityLabel.style.display = string.IsNullOrEmpty(capability) ? DisplayStyle.None : DisplayStyle.Flex;
            }

            if (this.m_RadialOffLabel != null)
            {
                this.m_RadialOffLabel.style.display = !this.RadialEnabled && !string.IsNullOrEmpty(this.LocalizedRadialOffNote)
                    ? DisplayStyle.Flex
                    : DisplayStyle.None;
            }

            if (this.m_ColumnElements.Count == 0)
            {
                return;
            }

            Camera camera = this.GetComponent<Camera>();
            IPanel panel = this.m_ColumnElements[0].panel;
            if (camera == null || panel == null)
            {
                return;
            }

            // 見出しは物体のTransform位置（Radialの写像前）から置きます。Radial表示では物体が少し
            // ずれて見えることがありますが、列の見出しとしては十分です。
            for (int index = 0; index < this.m_ColumnElements.Count; index++)
            {
                Label element = this.m_ColumnElements[index];
                Label detail = this.m_DetailElements[index];
                ColumnLabel column = this.m_ColumnLabels[index];
                Camera columnCamera = column.camera != null ? column.camera : camera;
                string text = ColumnLabelDisplayText(column);
                if (element.text != text) element.text = text;
                if (column.anchor == null || !TryColumnLabelGuiPoint(columnCamera, column, out Vector2 point, out bool topAligned))
                {
                    element.style.display = DisplayStyle.None;
                }
                else
                {
                    Vector2 position = RuntimePanelUtils.ScreenToPanel(panel, point);
                    element.style.display = DisplayStyle.Flex;
                    element.style.left = column.placement == PlacementAnchor
                        ? position.x - element.resolvedStyle.width * 0.5f
                        : ClampLabelLeft(position.x, element.resolvedStyle.width, PanelBounds(panel, columnCamera));
                    element.style.top = topAligned ? position.y : position.y - element.resolvedStyle.height;
                }

                if (column.anchor != null && TryColumnDetailGuiPoint(columnCamera, column, out Vector2 detailPoint))
                {
                    string detailText = ColumnLabelDetail(column);
                    if (detail.text != detailText) detail.text = detailText;
                    Vector2 position = RuntimePanelUtils.ScreenToPanel(panel, detailPoint);
                    detail.style.display = DisplayStyle.Flex;
                    detail.style.left = ClampLabelLeft(position.x, detail.resolvedStyle.width, PanelBounds(panel, columnCamera));
                    detail.style.top = position.y - detail.resolvedStyle.height;
                }
                else
                {
                    detail.style.display = DisplayStyle.None;
                }
            }
        }

        private static Vector2 PanelBounds(IPanel panel, Camera camera)
        {
            Vector2 bounds = ColumnGuiHorizontalBounds(camera);
            return new Vector2(RuntimePanelUtils.ScreenToPanel(panel, new Vector2(bounds.x, 0f)).x,
                RuntimePanelUtils.ScreenToPanel(panel, new Vector2(bounds.y, 0f)).x);
        }

        private void OnBeginCameraRendering(ScriptableRenderContext context, Camera camera)
        {
            if (camera == null || camera.gameObject != this.gameObject)
            {
                return;
            }

            UniversalAdditionalCameraData data = camera.GetUniversalAdditionalCameraData();
            if (data != null && data.scriptableRenderer != null)
            {
                data.scriptableRenderer.EnqueuePass(this.m_MotionInputPass);
            }
        }

        private void CreatePanel()
        {
            this.DestroyPanel();
            this.m_PanelSettings = ScriptableObject.CreateInstance<PanelSettings>();
            this.m_PanelSettings.name = "Omni Verification Scene Controls Panel";
            this.m_PanelSettings.hideFlags = HideFlags.DontSave;
            this.m_PanelSettings.themeStyleSheet = this.m_Theme;
            this.m_PanelSettings.sortingOrder = this.m_SortingOrder;
            // 描画回帰パネルと同じ基準（1280x720）で画面の大きさに合わせて拡大し、大きな画面でも文字が小さくならないようにする。
            this.m_PanelSettings.scaleMode = PanelScaleMode.ScaleWithScreenSize;
            this.m_PanelSettings.referenceResolution = new Vector2Int(1280, 720);

            this.m_UiObject = new GameObject("Omni Verification Scene Controls UI")
            {
                hideFlags = HideFlags.DontSave
            };
            this.m_UiObject.transform.SetParent(this.transform, false);
            UIDocument document = this.m_UiObject.AddComponent<UIDocument>();
            document.panelSettings = this.m_PanelSettings;
            VisualElement root = document.rootVisualElement;
            root.pickingMode = PickingMode.Ignore;

            // 検証の対象を隠さないよう、普段は左上の小さなタブだけを出し、タブにマウスを乗せると
            // パネル（描画回帰の欄もここへ入る）が左から滑り出る。離れると畳む。「固定」で開いたままにできる。
            VisualElement panel = new VisualElement
            {
                name = PanelName
            };
            panel.style.position = Position.Absolute;
            panel.style.left = OmniVerificationUiVisibility.Margin;
            panel.style.top = OmniVerificationUiVisibility.Margin;
            panel.style.maxHeight = new Length(100f, LengthUnit.Percent);
            panel.style.bottom = StyleKeyword.Auto;
            panel.style.width = PanelWidth;
            panel.style.flexDirection = FlexDirection.Column;
            panel.style.transitionProperty = new List<StylePropertyName>
                { new StylePropertyName("translate"), new StylePropertyName("opacity") };
            panel.style.transitionDuration = new List<TimeValue>
                { new TimeValue(SlideSeconds, TimeUnit.Second), new TimeValue(SlideSeconds, TimeUnit.Second) };
            panel.style.transitionTimingFunction = new List<EasingFunction>
                { new EasingFunction(EasingMode.EaseOut), new EasingFunction(EasingMode.EaseOut) };
            root.Add(panel);
            this.m_Panel = panel;
            // 画面の高さに収まるよう、最大の高さは root の高さから余白を引いた値にする。
            root.RegisterCallback<GeometryChangedEvent>(_ =>
            {
                float height = root.layout.height;
                if (!float.IsNaN(height))
                {
                    panel.style.maxHeight = Mathf.Max(120f, height - OmniVerificationUiVisibility.Margin * 2f);
                }
            });

            VisualElement header = new VisualElement();
            header.style.flexDirection = FlexDirection.Row;
            header.style.alignItems = Align.Center;
            header.style.flexShrink = 0f;
            header.style.backgroundColor = OmniVerificationUiText.PanelColor;
            panel.Add(header);

            Label title = new Label(this.gameObject.scene.name);
            title.style.flexGrow = 1f;
            title.style.flexShrink = 1f;
            title.style.color = OmniVerificationUiText.TextColor;
            title.style.paddingLeft = 8;
            title.style.paddingRight = 8;
            title.style.paddingTop = 8;
            title.style.paddingBottom = 8;
            title.style.fontSize = OmniVerificationUiText.TitleFontSize;
            title.style.whiteSpace = WhiteSpace.Normal;
            title.style.unityTextAlign = TextAnchor.MiddleLeft;
            title.style.minHeight = OmniVerificationUiText.TitleFontSize + 18;
            header.Add(title);
            // Sceneの説明は常時は出さず、見出しにマウスを乗せたときに出す。
            OmniVerificationUiText.AttachHelp(title, string.IsNullOrEmpty(this.LocalizedDescription)
                ? OmniVerificationUiText.HideHint
                : this.LocalizedDescription + "\n\n" + OmniVerificationUiText.HideHint);

            this.m_PinButton = CreateButton(PinButtonName, () => this.SetPinned(!this.m_Pinned));
            this.m_PinButton.style.marginTop = 0;
            this.m_PinButton.style.marginLeft = 4;
            this.m_PinButton.style.paddingLeft = 10;
            this.m_PinButton.style.paddingRight = 10;
            OmniVerificationUiText.AttachHelp(this.m_PinButton, OmniVerificationUiText.PinHelp);
            header.Add(this.m_PinButton);

            ScrollView body = new ScrollView(ScrollViewMode.Vertical)
            {
                name = BodyName
            };
            body.style.flexShrink = 1f;
            body.style.backgroundColor = OmniVerificationUiText.PanelColor;
            body.style.paddingLeft = 6;
            body.style.paddingRight = 6;
            body.style.paddingBottom = 6;
            panel.Add(body);
            this.m_Body = body;

            foreach (ColumnLabel column in this.m_ColumnLabels)
            {
                Label element = new Label(ColumnLabelText(column));
                element.AddToClassList(ColumnLabelClassName);
                element.pickingMode = PickingMode.Ignore;
                element.style.position = Position.Absolute;
                element.style.color = Color.white;
                element.style.backgroundColor = new Color(0.1f, 0.1f, 0.1f, 0.7f);
                element.style.paddingLeft = 6;
                element.style.paddingRight = 6;
                element.style.fontSize = OmniVerificationUiText.BaseFontSize;
                element.style.whiteSpace = WhiteSpace.Normal;
                element.style.maxWidth = column.MaxWidth;
                element.style.unityTextAlign = TextAnchor.UpperCenter;
                element.style.display = DisplayStyle.None;
                if (column.placement != PlacementAnchor)
                {
                    // 上端の見出しは 1 行にする(折り返すと下の行の名前と重なるため)。
                    element.style.whiteSpace = WhiteSpace.NoWrap;
                }
                if (column.placement >= PlacementTopAtAnchor)
                {
                    element.style.fontSize = OmniVerificationUiText.BaseFontSize * 0.8f;
                }
                root.Add(element);
                this.m_ColumnElements.Add(element);

                // 説明(「説明を出す」のときだけ、列の下端に出す)。
                Label detail = new Label(ColumnLabelDetail(column));
                detail.AddToClassList(ColumnLabelClassName);
                detail.pickingMode = PickingMode.Ignore;
                detail.style.position = Position.Absolute;
                detail.style.color = Color.white;
                detail.style.backgroundColor = new Color(0.1f, 0.1f, 0.1f, 0.7f);
                detail.style.paddingLeft = 6;
                detail.style.paddingRight = 6;
                detail.style.fontSize = OmniVerificationUiText.BaseFontSize;
                detail.style.whiteSpace = WhiteSpace.Normal;
                detail.style.maxWidth = column.MaxWidth;
                detail.style.unityTextAlign = TextAnchor.UpperCenter;
                detail.style.display = DisplayStyle.None;
                root.Add(detail);
                this.m_DetailElements.Add(detail);
            }

            // 対数描画を OFF にしたときの説明(画面の中央)。表示は LateUpdate が切り替える。
            // 新方式を使えない環境の理由(画面の下寄りの中央)。表示は LateUpdate が切り替える。
            this.m_CapabilityLabel = new Label(this.FacePlaneCapabilityNote);
            this.m_CapabilityLabel.pickingMode = PickingMode.Ignore;
            this.m_CapabilityLabel.style.position = Position.Absolute;
            this.m_CapabilityLabel.style.left = new Length(25f, LengthUnit.Percent);
            this.m_CapabilityLabel.style.width = new Length(50f, LengthUnit.Percent);
            this.m_CapabilityLabel.style.top = new Length(70f, LengthUnit.Percent);
            this.m_CapabilityLabel.style.color = Color.white;
            this.m_CapabilityLabel.style.backgroundColor = new Color(0.25f, 0.1f, 0.05f, 0.8f);
            this.m_CapabilityLabel.style.whiteSpace = WhiteSpace.Normal;
            this.m_CapabilityLabel.style.unityTextAlign = TextAnchor.MiddleCenter;
            this.m_CapabilityLabel.style.display = DisplayStyle.None;
            root.Add(this.m_CapabilityLabel);

            this.m_RadialOffLabel = new Label(this.LocalizedRadialOffNote);
            this.m_RadialOffLabel.pickingMode = PickingMode.Ignore;
            this.m_RadialOffLabel.style.position = Position.Absolute;
            this.m_RadialOffLabel.style.left = new Length(25f, LengthUnit.Percent);
            this.m_RadialOffLabel.style.width = new Length(50f, LengthUnit.Percent);
            this.m_RadialOffLabel.style.top = new Length(40f, LengthUnit.Percent);
            this.m_RadialOffLabel.style.color = Color.white;
            this.m_RadialOffLabel.style.backgroundColor = new Color(0.1f, 0.1f, 0.1f, 0.8f);
            this.m_RadialOffLabel.style.paddingLeft = 10;
            this.m_RadialOffLabel.style.paddingRight = 10;
            this.m_RadialOffLabel.style.paddingTop = 8;
            this.m_RadialOffLabel.style.paddingBottom = 8;
            this.m_RadialOffLabel.style.fontSize = OmniVerificationUiText.BaseFontSize;
            this.m_RadialOffLabel.style.whiteSpace = WhiteSpace.Normal;
            this.m_RadialOffLabel.style.unityTextAlign = TextAnchor.MiddleCenter;
            this.m_RadialOffLabel.style.display = DisplayStyle.None;
            root.Add(this.m_RadialOffLabel);

            this.m_RadialButton = CreateButton(RadialButtonName, () => this.SetRadialEnabled(!this.RadialEnabled));
            OmniVerificationUiText.AttachHelp(this.m_RadialButton, OmniVerificationUiText.RadialHelp);
            body.Add(this.m_RadialButton);
            this.m_MotionButton = CreateButton(MotionButtonName, () => this.SetMotionPlaying(this.Motion == null || !this.Motion.Playing));
            OmniVerificationUiText.AttachHelp(this.m_MotionButton, OmniVerificationUiText.MotionHelp);
            body.Add(this.m_MotionButton);
            this.m_MotionVectorsButton = CreateButton(MotionVectorsButtonName, () => this.SetMotionVectorsVisible(!this.m_ShowingMotionVectors));
            OmniVerificationUiText.AttachHelp(this.m_MotionVectorsButton, OmniVerificationUiText.MotionVectorsHelp);
            body.Add(this.m_MotionVectorsButton);
            // 全面が黄色になるのは「動きが無い」正常な表示なので、表示中は色の意味を出す。
            this.m_MotionVectorsLegend = OmniVerificationUiText.CreateHelpLabel(OmniVerificationUiText.MotionVectorsLegend);
            this.m_MotionVectorsLegend.name = MotionVectorsLegendName;
            this.m_MotionVectorsLegend.style.marginTop = 4;
            body.Add(this.m_MotionVectorsLegend);
            if (this.HasColumnDetails)
            {
                this.m_DetailsButton = CreateButton(DetailsButtonName, () => OmniVerificationUiVisibility.ToggleDetails());
                this.m_DetailsButton.text = OmniVerificationUiText.DetailsButton;
                OmniVerificationUiText.AttachHelp(this.m_DetailsButton, OmniVerificationUiText.DetailsHelp);
                body.Add(this.m_DetailsButton);
            }
            Button language = CreateButton(LanguageButtonName, () => this.ToggleLanguage());
            language.text = OmniVerificationUiText.LanguageButton;
            OmniVerificationUiText.AttachHelp(language, OmniVerificationUiText.LanguageHelp);
            body.Add(language);
            Button resetView = CreateButton(ResetViewButtonName, () => this.ResetView());
            resetView.text = OmniVerificationUiText.ResetViewButton;
            OmniVerificationUiText.AttachHelp(resetView, OmniVerificationUiText.ResetViewHelp);
            body.Add(resetView);
            if (!string.IsNullOrEmpty(s_ReturnScenePath))
            {
                Button back = CreateButton(BackButtonName, () => this.ReturnToList());
                back.text = OmniVerificationUiText.Tr("Back to List", "一覧へ戻る");
                OmniVerificationUiText.AttachHelp(back, OmniVerificationUiText.BackHelp);
                body.Add(back);
            }

            // 畳んでいる間に出す小さなタブ。乗せると開き、クリックで固定／隠した状態からの復帰。
            this.m_Tab = CreateButton(TabButtonName, () =>
            {
                OmniVerificationUiVisibility.SetHidden(false);
                this.SetExpanded(true);
            });
            this.m_Tab.text = OmniVerificationUiText.TabButton;
            this.m_Tab.style.position = Position.Absolute;
            this.m_Tab.style.left = OmniVerificationUiVisibility.Margin;
            this.m_Tab.style.top = OmniVerificationUiVisibility.Margin;
            this.m_Tab.style.marginTop = 0;
            OmniVerificationUiText.AttachHelp(this.m_Tab, OmniVerificationUiText.TabHelp);
            root.Add(this.m_Tab);

            // マウスが乗ったら開き、パネルからもタブからも離れたら、少し待って畳む。
            this.m_Tab.RegisterCallback<PointerEnterEvent>(_ => this.OnPointerEnterUi());
            this.m_Tab.RegisterCallback<PointerLeaveEvent>(_ => this.OnPointerLeaveUi());
            panel.RegisterCallback<PointerEnterEvent>(_ => this.OnPointerEnterUi());
            panel.RegisterCallback<PointerLeaveEvent>(_ => this.OnPointerLeaveUi());

            OmniVerificationUiVisibility.Changed -= this.ApplyVisibility;
            OmniVerificationUiVisibility.Changed += this.ApplyVisibility;
            this.m_Expanded = this.m_Pinned;
            this.ApplyVisibility();
            this.UpdateButtons();
            s_Active = this;
            PanelCreated?.Invoke(this);
        }

        /// <summary>
        /// このパネルの本体へ欄を足して返します（描画回帰の操作など）。同じ1つのパネルに入るので、
        /// ドロップダウンの一覧が別のパネルの下に隠れることがありません。パネルが無ければnullです。
        /// </summary>
        public VisualElement AddSection()
        {
            if (this.m_Body == null)
            {
                return null;
            }

            var section = new VisualElement();
            section.style.marginTop = 10;
            section.style.paddingTop = 8;
            section.style.borderTopWidth = 1;
            section.style.borderTopColor = OmniVerificationUiText.BorderColor;
            this.m_Body.Add(section);
            return section;
        }

        /// <summary>パネルを開いている（true）か、タブに畳んでいる（false）かです。</summary>
        public bool Expanded => this.m_Expanded;

        /// <summary>パネルを開いたままにする（true）かどうかです。</summary>
        public bool Pinned => this.m_Pinned;

        /// <summary>パネルを開く（true）か、タブに畳む（false）かを設定します。固定中は畳みません。</summary>
        public void SetExpanded(bool expanded)
        {
            this.m_Expanded = expanded || this.m_Pinned;
            this.ApplyVisibility();
        }

        /// <summary>パネルを開いたままにする（true）か、離れたら畳む（false）かを設定します。</summary>
        public void SetPinned(bool pinned)
        {
            this.m_Pinned = pinned;
            this.m_Expanded = pinned || this.m_Expanded;
            this.ApplyVisibility();
            this.UpdateButtons();
        }

        /// <summary>自由飛行で動かした視点を Play 開始時の姿勢へ戻します。</summary>
        public bool ResetView()
        {
            return this.TryGetComponent(out OmniVerificationFlyCamera fly) && fly.ResetToInitialPose();
        }

        private void OnPointerEnterUi()
        {
            this.m_PointerInsideCount++;
            OmniVerificationUiVisibility.PointerOverUi = true;
            this.m_CollapseRequestId++;
            if (!OmniVerificationUiVisibility.Hidden && !this.m_Expanded)
            {
                this.SetExpanded(true);
            }
        }

        private void OnPointerLeaveUi()
        {
            this.m_PointerInsideCount = Mathf.Max(0, this.m_PointerInsideCount - 1);
            if (this.m_PointerInsideCount > 0)
            {
                return;
            }

            OmniVerificationUiVisibility.PointerOverUi = false;
            int request = ++this.m_CollapseRequestId;
            this.m_Panel?.schedule.Execute(() => this.TryCollapse(request)).StartingIn(CollapseDelayMilliseconds);
        }

        private void TryCollapse(int request)
        {
            if (request != this.m_CollapseRequestId || this.m_Pinned || this.m_PointerInsideCount > 0)
            {
                return;
            }

            // ドロップダウンの一覧はパネルの外に出るので、開いている間は畳まずに待つ。
            if (OmniVerificationUiText.HasOpenDropdown(this.m_Panel))
            {
                this.m_Panel.schedule.Execute(() => this.TryCollapse(request)).StartingIn(CollapseDelayMilliseconds);
                return;
            }

            this.SetExpanded(false);
        }

        private void ApplyVisibility()
        {
            bool hidden = OmniVerificationUiVisibility.Hidden;
            bool open = !hidden && this.m_Expanded;
            if (!open)
            {
                // 畳んだ後に、開いていたドロップダウンの一覧やホバーの説明だけが残らないようにする。
                OmniVerificationUiText.ClosePopups(this.m_Panel);
            }

            if (this.m_Panel != null)
            {
                this.m_Panel.style.translate = new Translate(
                    open ? 0f : -(PanelWidth + OmniVerificationUiVisibility.Margin * 2f), 0f);
                this.m_Panel.style.opacity = open ? 1f : 0f;
                this.m_Panel.pickingMode = open ? PickingMode.Position : PickingMode.Ignore;
                this.m_Panel.SetEnabled(open);
            }

            if (this.m_Tab != null)
            {
                this.m_Tab.style.display = open ? DisplayStyle.None : DisplayStyle.Flex;
                this.m_Tab.text = hidden ? OmniVerificationUiText.RestoreButton : OmniVerificationUiText.TabButton;
            }

            foreach (Label element in this.m_ColumnElements)
            {
                element.visible = !hidden;
            }
            foreach (Label element in this.m_DetailElements)
            {
                element.visible = !hidden;
            }
            if (this.m_DetailsButton != null)
            {
                this.m_DetailsButton.text = OmniVerificationUiText.DetailsButton;
            }
        }

        private void Update()
        {
            if (!Application.isPlaying)
            {
                return;
            }

            Keyboard keyboard = Keyboard.current;
            if (keyboard != null && keyboard.hKey.wasPressedThisFrame)
            {
                OmniVerificationUiVisibility.Toggle();
            }
            if (keyboard != null && keyboard.nKey.wasPressedThisFrame)
            {
                OmniVerificationUiVisibility.ToggleDetails();
            }
        }

        private static Button CreateButton(string name, System.Action clicked)
        {
            Button button = new Button(clicked)
            {
                name = name,
                focusable = false,
                tabIndex = -1
            };
            button.style.marginLeft = 0;
            button.style.marginRight = 0;
            button.style.marginTop = 4;
            button.style.paddingLeft = 16;
            button.style.paddingRight = 16;
            button.style.paddingTop = 9;
            button.style.paddingBottom = 9;
            button.style.fontSize = OmniVerificationUiText.BaseFontSize;
            // 実行時に作るPanelではテーマのButton装飾が効かず暗い背景で読めないため、RadialCameraToggleと同じく明示します。
            button.style.color = OmniVerificationUiText.TextColor;
            button.style.backgroundColor = OmniVerificationUiText.ControlColor;
            button.style.borderTopWidth = 1;
            button.style.borderBottomWidth = 1;
            button.style.borderLeftWidth = 1;
            button.style.borderRightWidth = 1;
            Color border = new Color(1f, 1f, 1f, 0.4f);
            button.style.borderTopColor = border;
            button.style.borderBottomColor = border;
            button.style.borderLeftColor = border;
            button.style.borderRightColor = border;
            button.style.borderTopLeftRadius = 4;
            button.style.borderTopRightRadius = 4;
            button.style.borderBottomLeftRadius = 4;
            button.style.borderBottomRightRadius = 4;
            return button;
        }

        private void DestroyPanel()
        {
            if (this.m_UiObject != null)
            {
                Destroy(this.m_UiObject);
                this.m_UiObject = null;
            }

            if (this.m_PanelSettings != null)
            {
                Destroy(this.m_PanelSettings);
                this.m_PanelSettings = null;
            }

            OmniVerificationUiVisibility.Changed -= this.ApplyVisibility;
            if (s_Active == this)
            {
                s_Active = null;
            }

            this.m_RadialButton = null;
            this.m_MotionButton = null;
            this.m_MotionVectorsButton = null;
            this.m_Panel = null;
            this.m_Body = null;
            this.m_PinButton = null;
            this.m_Tab = null;
            this.m_PointerInsideCount = 0;
            OmniVerificationUiVisibility.PointerOverUi = false;
            this.m_MotionVectorsLegend = null;
            this.m_ColumnElements.Clear();
            this.m_DetailElements.Clear();
            this.m_DetailsButton = null;
        }

        private void UpdateButtons()
        {
            if (this.m_RadialButton != null)
            {
                bool hasRadial = this.RadialCamera != null;
                this.m_RadialButton.SetEnabled(hasRadial);
                if (!hasRadial)
                {
                    this.m_RadialButton.text = OmniVerificationUiText.Tr(
                        "Radial: none (standard only)", "対数描画（Radial）: なし（標準のみ）");
                }
                else if (this.RadialEnabled)
                {
                    this.m_RadialButton.text = OmniVerificationUiText.Tr("Radial: ON", "対数描画（Radial）: ON");
                }
                else
                {
                    this.m_RadialButton.text = OmniVerificationUiText.Tr(
                        "Radial: OFF (standard)", "対数描画（Radial）: OFF（標準）");
                }
            }

            if (this.m_MotionButton != null)
            {
                OmniVerificationMotion motion = this.Motion;
                bool hasMotion = motion != null && motion.HasTargets;
                this.m_MotionButton.SetEnabled(hasMotion);
                if (!hasMotion)
                {
                    this.m_MotionButton.text = OmniVerificationUiText.Tr("Motion: none", "動き（Motion）: なし");
                }
                else if (motion.Playing)
                {
                    this.m_MotionButton.text = OmniVerificationUiText.Tr("Motion: ON", "動き（Motion）: ON");
                }
                else
                {
                    this.m_MotionButton.text = OmniVerificationUiText.Tr("Motion: OFF", "動き（Motion）: OFF");
                }
            }

            if (this.m_PinButton != null)
            {
                this.m_PinButton.text = this.m_Pinned
                    ? OmniVerificationUiText.PinnedButton
                    : OmniVerificationUiText.PinButton;
            }

            if (this.m_MotionVectorsLegend != null)
            {
                this.m_MotionVectorsLegend.style.display =
                    this.m_ShowingMotionVectors ? DisplayStyle.Flex : DisplayStyle.None;
            }

            if (this.m_MotionVectorsButton != null)
            {
                this.m_MotionVectorsButton.SetEnabled(MotionVectorsDisplayAvailable);
                if (!MotionVectorsDisplayAvailable)
                {
                    this.m_MotionVectorsButton.text = OmniVerificationUiText.Tr(
                        "Motion Vectors: development build only", "モーションベクトル表示: 開発ビルドのみ");
                }
                else if (this.m_ShowingMotionVectors)
                {
                    this.m_MotionVectorsButton.text = OmniVerificationUiText.Tr(
                        "Motion Vectors: ON", "モーションベクトル表示: ON");
                }
                else
                {
                    this.m_MotionVectorsButton.text = OmniVerificationUiText.Tr(
                        "Motion Vectors: OFF", "モーションベクトル表示: OFF");
                }
            }
        }

        internal string RadialButtonTextForTests
        {
            get
            {
                if (this.m_RadialButton == null)
                {
                    return null;
                }

                return this.m_RadialButton.text;
            }
        }

        /// <summary>URPへMotionVectorsの生成を要求するだけの空のPassです。</summary>
        private sealed class MotionInputPass : ScriptableRenderPass
        {
            public MotionInputPass()
            {
                this.renderPassEvent = RenderPassEvent.AfterRenderingOpaques;
                this.ConfigureInput(ScriptableRenderPassInput.Motion);
            }

            public override void RecordRenderGraph(RenderGraph renderGraph, ContextContainer frameData)
            {
            }
        }
    }
}
