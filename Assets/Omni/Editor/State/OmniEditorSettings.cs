using Omni.Editor.Viewport;
using Omni;
using Omni.Core;
using Omni.Localization;

using UnityEditor;
using UnityEngine;


namespace Omni.Editor.State
{
    /// <summary>
    /// Omniオーバーレイ表示中のRMB見回しで、水平回転に使う上方向の基準です。
    /// </summary>
    internal enum OmniLookRotationBasis
    {
        /// <summary>ワールドY軸を上方向として水平回転します。</summary>
        World = 0,

        /// <summary>RMB押下時のカメラlocal upを上方向として水平回転します。</summary>
        View = 1,
    }

    /// <summary>
    /// プロジェクト共通のOmni Editor既定値を永続化します。
    /// Scene Viewごとの一時状態は保持しません。
    /// </summary>
    [FilePath(
        "ProjectSettings/OmniEditorSettings.asset",
        FilePathAttribute.Location.ProjectFolder)]
    internal sealed class OmniEditorSettings :
        ScriptableSingleton<OmniEditorSettings>
    {
        private static readonly Omni.Logical.Scalar DefaultFlightSpeedBase =
            Omni.Logical.ScalarField.FromString("10");

        private static readonly Omni.Logical.Scalar DefaultApproachMinimumSurfaceDistance =
            Omni.Logical.ScalarField.FromString("0.000001");

        // 表示言語。空文字は「自動(Unity Editorの言語に追従)」を意味する。
        // OmniL10n.AvailableLocalesが返すロケールコード("ja"/"en"等)をそのまま持つ。
        // enumにしないのは、新しい言語の追加が.poファイルを置くだけで済むようにするため。
        [SerializeField]
        private string m_UiLanguage = string.Empty;

        [SerializeField]
[global::UnityEngine.Serialization.FormerlySerializedAs("m_DefaultLogicalEditorAnchorX")]
        private Omni.Logical.ScalarField m_DefaultEditorAnchorX =
            Omni.Logical.ScalarField.FromString("0");

        [SerializeField]
[global::UnityEngine.Serialization.FormerlySerializedAs("m_DefaultLogicalEditorAnchorY")]
        private Omni.Logical.ScalarField m_DefaultEditorAnchorY =
            Omni.Logical.ScalarField.FromString("0");

        [SerializeField]
[global::UnityEngine.Serialization.FormerlySerializedAs("m_DefaultLogicalEditorAnchorZ")]
        private Omni.Logical.ScalarField m_DefaultEditorAnchorZ =
            Omni.Logical.ScalarField.FromString("0");

        [SerializeField]
[global::UnityEngine.Serialization.FormerlySerializedAs("m_DefaultLogicalEditorUnitSize")]
        private Omni.Logical.ScalarField m_DefaultEditorUnitSize =
            Omni.Logical.ScalarField.FromString("1");

        [SerializeField]
[global::UnityEngine.Serialization.FormerlySerializedAs("m_DefaultLogicalBounds")]
        private bool m_DefaultBounds;

        [SerializeField]
        private bool m_DefaultDistortionGuides;

        [SerializeField]
        private RadialSettings m_DefaultRadialSettings =
            RadialSettings.Default;

        [SerializeField]
        private float m_StandardSceneViewNearClip=0.01f;

        [SerializeField]
        private float m_StandardSceneViewFarClip=10000f;

        [SerializeField]
[global::UnityEngine.Serialization.FormerlySerializedAs("m_RadialLogicalNearClip")]
        private Omni.Logical.ScalarField m_RadialNearClip =
            Omni.Logical.Precision.CurrentResolution;

        [SerializeField]
[global::UnityEngine.Serialization.FormerlySerializedAs("m_RadialLogicalFarClip")]
        private Omni.Logical.ScalarField m_RadialFarClip =
            RadialSettings.DefaultFarClip;

        // ── Scene View 物理ピボットの表現限界 ──────────────────────
        // 元は「スケール非依存ナビゲーション」機能の一部だったが、Scene Viewのモード
        // （標準/対数）に依存する一般的な設定として独立させた
        // （SceneViewLogicalViewportController.ResolveCameraPivotFloatLimit参照）。


        [SerializeField]
        private float m_PhysicalCameraPivotFloatLimit = 1000000f;

        [SerializeField]

        private bool m_LogViewportReconstruction;

        [SerializeField]
        private bool m_LogInvariantViolations=true;

        // ── Scene View独自ナビゲーション（OmniFreeFlightDriver／OmniApproachDriver） ──────


        [SerializeField]
[global::UnityEngine.Serialization.FormerlySerializedAs("m_LogicalFlightSpeedBase")]
        private Omni.Logical.ScalarField m_FlightSpeedBase =
            Omni.Logical.ScalarField.FromString("10");


        [SerializeField]
        private float m_FlightSpeedStepMultiplier = 2f;

        [SerializeField]
        private double m_FlightAutoSpeedSeconds=10.0;

        [SerializeField]
        private double m_FlightMaxFrameDeltaSeconds=0.25;

        // 1/(1-0.05) 。ホイール1ノッチで残り距離の5%を詰めるためのfloat入力倍率です。

        [SerializeField]
        private float m_ApproachStepMultiplier = 1f / 0.95f;


        [SerializeField]
[global::UnityEngine.Serialization.FormerlySerializedAs("m_LogicalApproachMinimumSurfaceDistance")]
        private Omni.Logical.ScalarField m_ApproachMinimumSurfaceDistance =
            Omni.Logical.ScalarField.FromString("0.000001");


        [SerializeField]
        private float m_NavigationScrollInputThreshold = 1f;

        [SerializeField]
        private int m_NavigationScrollStepMaxPerEvent=8;
        [SerializeField]
        private bool m_TrackballOrbitEnabled=true;
        [SerializeField]
        private OmniLookRotationBasis m_LookRotationBasis = OmniLookRotationBasis.World;
        [SerializeField]
        private bool m_LookInvertHorizontal;
        [SerializeField]
        private bool m_LookInvertVertical;

        // ── 固定グリッドの2進LOD調整値 ────────────────────────────────
        // Scene Viewごとに変える値ではなく「一度決めたら触らない」チューニング値なので、
        // オーバーレイ（既に縦に長い）ではなくプロジェクト設定側へ置く。
        // グリッド基準スケール・平面色・強さ・平面表示は OmniViewState 側（ビューごと）。
        [SerializeField]
        private float m_GridMinPixelSpacing = 8.0f;

        [SerializeField]
        private float m_GridMinorLineThickness = 1.0f;

        [SerializeField]
        private float m_GridMinorLineOpacity = 0.45f;

        /// <summary>
        /// UI表示言語です。空文字は「自動」（Unity Editorの言語に追従）を意味します。
        /// <see cref="Omni.Localization.OmniL10n.AvailableLocales"/>が返すロケールコードのいずれかです。
        /// </summary>
        internal string UiLanguage
        {
            get => m_UiLanguage;
            set
            {
                string normalized = value ?? string.Empty;
                if (m_UiLanguage == normalized)
                {
                    return;
                }

                m_UiLanguage = normalized;
                Save(true);
                OmniL10n.SetLocale(m_UiLanguage);
            }
        }

        /// <summary>
        /// 固定グリッドが許容する、画面上の最小線間隔（ピクセル）です。
        /// これを下回ると10進LODが1段上がり、線が10分の1に間引かれます。
        /// </summary>
        internal float GridMinPixelSpacing
        {
            get => Mathf.Max(1.0f, m_GridMinPixelSpacing);
            set
            {
                float clamped = Mathf.Clamp(value, 1.0f, 256.0f);
                if (m_GridMinPixelSpacing.Equals(clamped))
                {
                    return;
                }

                m_GridMinPixelSpacing = clamped;
                Save(true);
            }
        }

        /// <summary>補助線の線幅（ピクセル）です。</summary>
        internal float GridMinorLineThickness
        {
            get => Mathf.Max(0.5f, m_GridMinorLineThickness);
            set
            {
                float clamped = Mathf.Clamp(value, 0.5f, 8.0f);
                if (m_GridMinorLineThickness.Equals(clamped))
                {
                    return;
                }

                m_GridMinorLineThickness = clamped;
                Save(true);
            }
        }

        /// <summary>主線の不透明度に対する補助線の倍率です。</summary>
        internal float GridMinorLineOpacity
        {
            get => Mathf.Clamp01(m_GridMinorLineOpacity);
            set
            {
                float clamped = Mathf.Clamp01(value);
                if (m_GridMinorLineOpacity.Equals(clamped))
                {
                    return;
                }

                m_GridMinorLineOpacity = clamped;
                Save(true);
            }
        }

        /// <summary>
        /// シーン固有のSceneView Radial設定が無いときに使う既定のカーブ設定です。
        /// </summary>
        internal RadialSettings DefaultRadialSettings
        {
            get => m_DefaultRadialSettings;
            set
            {
                if (m_DefaultRadialSettings.Equals(value))
                {
                    return;
                }

                m_DefaultRadialSettings = value;
                Save(true);
            }
        }

        /// <summary>Scene View既定の論理ピボット位置です。</summary>
        internal Omni.Logical.Position3 DefaultEditorAnchor
        {
            get
            {
                Omni.Logical.Scalar x = m_DefaultEditorAnchorX;
                Omni.Logical.Scalar y = m_DefaultEditorAnchorY;
                Omni.Logical.Scalar z = m_DefaultEditorAnchorZ;
                return new Omni.Logical.Position3(new Omni.Logical.Vector3(x, y, z));
            }
            set
            {
                if (DefaultEditorAnchor.Equals(value))
                {
                    return;
                }

                m_DefaultEditorAnchorX = value.Value.X;
                m_DefaultEditorAnchorY = value.Value.Y;
                m_DefaultEditorAnchorZ = value.Value.Z;
                Save(true);
            }
        }

        /// <summary>Scene View既定の論理単位長です。</summary>
        internal Omni.Logical.Scalar DefaultEditorUnitSize
        {
            get => ResolvePositive(m_DefaultEditorUnitSize, Omni.Logical.Scalar.One);
            set => SetPositive(ref m_DefaultEditorUnitSize, value);
        }

        /// <summary>標準モードのScene ViewカメラのNear Clipです。</summary>
        /// <remarks>
        /// 2の冪でない値を設定するとConsoleへ警告します（<see cref="WarnIfNearClipNotPowerOfTwo"/>
        /// 参照）。強制はしません（標準モードは対数モードのMの計算に関与しないため、
        /// 2の冪でなくても描画は破綻しません）。
        /// </remarks>
        internal float StandardSceneViewNearClip
        {
            get => this.m_StandardSceneViewNearClip;
            set
            {
                if (this.m_StandardSceneViewNearClip.Equals(value))
                {
                    return;
                }

                this.m_StandardSceneViewNearClip=value;
                if (Omni.Logical.Scalar.TryFromFloat(value, out Omni.Logical.Scalar logicalValue))
                {
                    WarnIfNearClipNotPowerOfTwo(nameof(StandardSceneViewNearClip), logicalValue);
                }
                this.Save(true);
            }
        }

        /// <summary>標準モードのScene ViewカメラのFar Clipです。</summary>
        internal float StandardSceneViewFarClip
        {
            get => this.m_StandardSceneViewFarClip;
            set
            {
                if (this.m_StandardSceneViewFarClip.Equals(value))
                {
                    return;
                }

                this.m_StandardSceneViewFarClip=value;
                this.Save(true);
            }
        }

        /// <summary>対数モードでScene View自身が中心のときの論理Near Clipです。</summary>
        /// <remarks>
        /// 2の冪でない値を設定するとConsoleへ警告します（<see cref="WarnIfNearClipNotPowerOfTwo"/>
        /// 参照）。この値は<c>RadialCamera.nearClip</c>（View Scale Mの分母）に直結するため、
        /// 2の冪でないと<see cref="RadialCamera.EffectiveLog2ViewScale"/>（GPUへ渡すMの対数）が
        /// 超越関数の近似（丸め誤差あり）に落ちます。強制はせず警告のみに留めます。
        /// </remarks>
        internal Omni.Logical.Scalar RadialNearClip
        {
            get
            {
                Omni.Logical.Scalar value = this.m_RadialNearClip;
                return value > Omni.Logical.Scalar.Zero
                    ? value
                    : Omni.Logical.Precision.CurrentResolution;
            }
            set
            {
                Omni.Logical.Scalar resolved = value > Omni.Logical.Scalar.Zero
                    ? value
                    : Omni.Logical.Precision.CurrentResolution;
                Omni.Logical.Scalar current = this.m_RadialNearClip;
                if (current.Equals(resolved))
                {
                    return;
                }

                this.m_RadialNearClip = resolved;
                WarnIfNearClipNotPowerOfTwo(
                    nameof(RadialNearClip), resolved);
                this.Save(true);
            }
        }

        /// <summary>対数モードでScene View自身が中心のときの論理Far Clipです。</summary>
        internal Omni.Logical.Scalar RadialFarClip
        {
            get
            {
                Omni.Logical.Scalar value = this.m_RadialFarClip;
                return value > Omni.Logical.Scalar.Zero
                    ? value
                    : RadialSettings.DefaultFarClip;
            }
            set
            {
                Omni.Logical.Scalar resolved = value > Omni.Logical.Scalar.Zero
                    ? value
                    : RadialSettings.DefaultFarClip;
                Omni.Logical.Scalar current = this.m_RadialFarClip;
                if (current.Equals(resolved))
                {
                    return;
                }

                this.m_RadialFarClip = resolved;
                this.Save(true);
            }
        }

        /// <summary>任意精度10進文字列から論理Near Clipを設定します。</summary>
        internal bool TrySetRadialNearClipFromString(string text)
        {
            if (!TryParsePositiveField(
                    text, out Omni.Logical.Scalar parsed, out Omni.Logical.ScalarField field))
            {
                return false;
            }

            Omni.Logical.Scalar current = m_RadialNearClip;
            if (!current.Equals(parsed))
            {
                m_RadialNearClip = field;
                WarnIfNearClipNotPowerOfTwo(nameof(RadialNearClip), parsed);
                Save(true);
            }

            return true;
        }

        /// <summary>任意精度10進文字列から論理Far Clipを設定します。</summary>
        internal bool TrySetRadialFarClipFromString(string text)
        {
            if (!TryParsePositiveField(
                    text, out Omni.Logical.Scalar parsed, out Omni.Logical.ScalarField field))
            {
                return false;
            }

            Omni.Logical.Scalar current = m_RadialFarClip;
            if (!current.Equals(parsed))
            {
                m_RadialFarClip = field;
                Save(true);
            }

            return true;
        }

        // ── Scene View 物理ピボットの表現限界 ──────────────────────

        /// <summary>
        /// Scene Viewの物理ピボット・カメラ位置の表現限界（メートル）です。
        /// 対数(Radial)モードで使います。標準(Unity)モードは
        /// <see cref="OmniEditorSpatialBoundary.FloatLimit"/>を使います
        /// （<c>SceneViewLogicalViewportController.ResolveCameraPivotFloatLimit</c>参照）。
        /// </summary>
        /// <remarks>
        /// <c>Omni.Editor.Viewport.SceneViewLogicalViewportController.TryResolveNativeGizmoPivot</c>
        /// が使います。<see cref="Omni.Logical.PhysicalSafety.Limit"/>（オブジェクトのfinite proxy切替・
        /// 境界キューブ・グリッド用、既定10000）とは意図的に別の値です。メインのジオメトリ描画は
        /// 固定小数点の正本から再構成されるためこの限界と無関係ですが、剛体アンカー対象と
        /// グローバルシェーダー材質（ShaderGraph等）は物理ピボットから導出したカメラ位置を
        /// 直接読むため、限界を超えると原点近くへ誤描画されます。既定1,000,000mはfloat32の
        /// 絶対精度がこの桁でも1m未満に収まる範囲です。
        /// </remarks>
        internal float CameraPivotFloatLimit
        {
            get => ResolvePositive(m_PhysicalCameraPivotFloatLimit, 1000000f);
            set => SetPositive(ref m_PhysicalCameraPivotFloatLimit, value);
        }

        /// <summary>
        /// 通常のパン・オービット・見回し中の差分吸収・物理ピボット再構築をEditor.logへ
        /// 出すかどうかです。既定は出しません。
        /// </summary>
        /// <remarks>
        /// <para>
        /// 「回転しただけで論理位置が不連続に跳ぶ」という不具合の切り分け用です。
        /// <c>SceneViewLogicalViewportController.OnSceneGui</c>の差分吸収
        /// （<c>delta = currentPivot - state.LastUnityPivot</c>）が正本(<c>state.LogicalPivot</c>)を
        /// どれだけ動かしたか、<c>useVirtualViewport</c>の値、<c>cameraDistance</c>、
        /// <c>physicalCameraOffset</c>、<c>TryResolveNativeGizmoPivot</c>の成否を並べて出します。
        /// 毎フレーム出すとログが溢れるため、<c>delta</c>のノルムが閾値を超えたフレームだけに
        /// 絞っています。
        /// </para>
        /// <para>
        /// 常時出すとログが溢れるため、切り分けのときだけ有効にしてください。
        /// 既定でfalseなのはそのためです。
        /// </para>
        /// </remarks>
        internal bool LogViewportReconstruction
        {
            get => this.m_LogViewportReconstruction;
            set
            {
                if(this.m_LogViewportReconstruction==value)
                {
                    return;
                }

                this.m_LogViewportReconstruction=value;
                this.Save(true);
            }
        }

        /// <summary>
        /// 不変条件の破れ（<c>OmniInvariantMonitor</c>）を検出したとき、Editor.logへ
        /// 出すかどうかです。既定で出します。
        /// </summary>
        /// <remarks>
        /// <b>種類ごとに初回の1件だけ</b>出します（<c>OmniInvariantMonitor</c>参照）。
        /// 毎フレーム出すとConsoleが埋まり、本当に見たいエラーが流れてしまうためです
        /// （実機でテスト由来のエラーが999件積み上がり、シーンの不具合と誤認した経緯があります）。
        /// 2回目以降の件数はOmni Debugオーバーレイの「不変条件」欄で読んでください。
        /// </remarks>
        internal bool LogInvariantViolations
        {
            get => this.m_LogInvariantViolations;
            set
            {
                if(this.m_LogInvariantViolations==value)
                {
                    return;
                }

                this.m_LogInvariantViolations=value;
                this.Save(true);
            }
        }

        // ── Scene View独自ナビゲーション ──────────────────────────────

        /// <summary>
        /// 自由飛行(RMB+WASD)の速度段0の基準速度（m/s）が求まらないときのフォールバック値です。
        /// </summary>
        /// <remarks>
        /// 通常この値が使われることはありません。基準速度は<see cref="FlightAutoSpeedSeconds"/>
        /// のとおり選択対象までの距離（未選択時はcameraDistance）から毎フレーム自動的に決まり、
        /// その距離が0または非有限（対象の内部にいる等）のときだけ、この値へ倒れます
        /// （<see cref="Omni.Editor.SceneViewNavigation.OmniNavigationMath.ResolveAutoFlightSpeed"/>参照）。
        /// </remarks>
        internal Omni.Logical.Scalar FlightSpeedBase
        {
            get => ResolvePositive(m_FlightSpeedBase, DefaultFlightSpeedBase);
            set => SetPositive(ref m_FlightSpeedBase, value);
        }

        /// <summary>自由飛行の速度、1段あたりの倍率です。段数に上限・下限はありません。</summary>
        internal float FlightSpeedStepRatio
        {
            get => ResolvePositive(m_FlightSpeedStepMultiplier, 2f);
            set => SetPositive(ref m_FlightSpeedStepMultiplier, value);
        }

        /// <summary>
        /// 自由飛行の基準速度を、選択対象の表面までの論理距離から自動で決めるための目標秒数です。
        /// </summary>
        /// <remarks>
        /// 基準速度(速度段0) = 対象までの距離 ÷ この秒数、という単純なETA基準です。
        /// 対象を選び直すたびに、その距離だけおおよそこの秒数で詰められる速さへ自動的に
        /// 合います。既定10秒は<see cref="Omni.Editor.SceneViewNavigation.OmniApproachDriver"/>
        /// のホイール接近が想定する体感（1ノッチ5%・数百ノッチで全域踏破）と揃えた値です。
        /// </remarks>
        internal double FlightAutoSpeedSeconds
        {
            get => ResolvePositive(this.m_FlightAutoSpeedSeconds,10.0);
            set => this.SetPositive(ref this.m_FlightAutoSpeedSeconds,value);
        }

        /// <summary>
        /// 自由飛行の1フレームあたりの経過秒の上限です。Domain Reload明けやウィンドウ
        /// 非アクティブからの復帰で経過秒が異常に大きくなることを防ぎます。
        /// </summary>
        internal double FlightMaxFrameDeltaSeconds
        {
            get => ResolvePositive(this.m_FlightMaxFrameDeltaSeconds,0.25);
            set => this.SetPositive(ref this.m_FlightMaxFrameDeltaSeconds,value);
        }

        /// <summary>
        /// ホイール接近・後退の、1ノッチあたりの距離比率です。
        /// <c>newDistance = distance × ApproachStepRatio^(-n)</c>。
        /// </summary>
        /// <remarks>
        /// 既定値<c>1/0.95≒1.05263</c>は「1ノッチで残り距離の5%を詰める」というユーザー確定仕様の
        /// 逆算値です。1より大きい値である必要があります（1だと距離が変化しません）。
        /// </remarks>
        internal float ApproachStepRatio
        {
            get
            {
                float value = ResolvePositive(m_ApproachStepMultiplier, 1f / 0.95f);
                return value.Equals(1f) ? 1f / 0.95f : value;
            }
            set => SetPositive(ref m_ApproachStepMultiplier, value);
        }

        /// <summary>ホイール接近の表面残り距離の下限です。符号破綻を防ぎます。</summary>
        internal Omni.Logical.Scalar ApproachMinimumSurfaceDistance
        {
            get => ResolvePositive(
                m_ApproachMinimumSurfaceDistance,
                DefaultApproachMinimumSurfaceDistance);
            set => SetPositive(ref m_ApproachMinimumSurfaceDistance, value);
        }

        /// <summary>任意精度10進文字列から自由飛行のフォールバック速度を設定します。</summary>
        internal bool TrySetFlightSpeedBaseFromString(string text)
        {
            return TrySetPositiveFromString(ref m_FlightSpeedBase, text);
        }

        /// <summary>任意精度10進文字列から接近の表面残り距離下限を設定します。</summary>
        internal bool TrySetApproachMinimumSurfaceDistanceFromString(string text)
        {
            return TrySetPositiveFromString(
                ref m_ApproachMinimumSurfaceDistance, text);
        }

        /// <summary>
        /// ホイールの<c>delta.y</c>が何単位で1段とみなされるかです。
        /// 接近(<see cref="ApproachStepRatio"/>)・自由飛行の速度段の両方で共用します
        /// （どちらも「ホイールが何ノッチ動いたか」という同じ物理量のため）。
        /// </summary>
        internal float NavigationScrollStepThreshold
        {
            get => ResolvePositive(m_NavigationScrollInputThreshold, 1f);
            set => SetPositive(ref m_NavigationScrollInputThreshold, value);
        }

        /// <summary>
        /// 1回のホイールイベントで進める段数の上限です（段数そのものの上限ではありません）。
        /// マウスホイールの高速スピンやOS側のホイール加速で1フレームに桁違いの段数が
        /// 進むのを防ぎます。
        /// </summary>
        internal int NavigationScrollStepMaxPerEvent
        {
            get => ResolvePositiveInt(this.m_NavigationScrollStepMaxPerEvent,8);
            set => this.SetPositiveInt(ref this.m_NavigationScrollStepMaxPerEvent,value);
        }
        /// <summary>
        /// Scene ViewのAlt+左ドラッグをBlender風Trackball Orbitへ置き換えるかどうかです。
        /// falseのときはUnity標準Orbitへイベントを委譲します。
        /// </summary>
        internal bool TrackballOrbitEnabled
        {
            get => this.m_TrackballOrbitEnabled;
            set
            {
                if (this.m_TrackballOrbitEnabled == value)
                {
                    return;
                }

                this.m_TrackballOrbitEnabled = value;
                this.Save(true);
            }
        }

        /// <summary>
        /// Omniオーバーレイ表示中のRMB見回しで使う回転基準です。
        /// 既定はUnity標準に近いワールド上方向です。
        /// </summary>
        internal OmniLookRotationBasis LookRotationBasis
        {
            get => IsValidLookRotationBasis(this.m_LookRotationBasis)
                ? this.m_LookRotationBasis
                : OmniLookRotationBasis.World;
            set
            {
                OmniLookRotationBasis normalized = IsValidLookRotationBasis(value)
                    ? value
                    : OmniLookRotationBasis.World;
                if (this.m_LookRotationBasis == normalized)
                {
                    return;
                }

                this.m_LookRotationBasis = normalized;
                this.Save(true);
            }
        }

        /// <summary>
        /// RMB自由飛行の見回し(delta.x)を左右反転するかどうかです。既定はfalse
        /// （Unity標準どおり、マウス右で視点が右を向く）です。
        /// </summary>
        internal bool LookInvertHorizontal
        {
            get => this.m_LookInvertHorizontal;
            set
            {
                if (this.m_LookInvertHorizontal == value)
                {
                    return;
                }

                this.m_LookInvertHorizontal = value;
                this.Save(true);
            }
        }

        /// <summary>
        /// RMB自由飛行の見回し(delta.y)を上下反転するかどうかです。既定はfalse
        /// （Unity標準どおり、マウス上で視点が上を向く）です。
        /// </summary>
        internal bool LookInvertVertical
        {
            get => this.m_LookInvertVertical;
            set
            {
                if (this.m_LookInvertVertical == value)
                {
                    return;
                }

                this.m_LookInvertVertical = value;
                this.Save(true);
            }
        }

        private static bool IsValidLookRotationBasis(OmniLookRotationBasis value) =>
            value == OmniLookRotationBasis.World || value == OmniLookRotationBasis.View;

        /// <summary>
        /// Near Clip設定が厳密な2の冪でなければConsoleへ警告します（強制はしません）。
        /// </summary>
        /// <remarks>
        /// Logical値のrawが単一bitならlog2は整数です。複数bitの値では描画用floatへ
        /// log2を渡す際に近似が入るため、その事実を利用者へ知らせます。
        /// </remarks>
        private static void WarnIfNearClipNotPowerOfTwo(
            string settingName,
            in Omni.Logical.Scalar value)
        {
            if (Omni.Logical.Precision.TryGetPowerOfTwoExponent(
                    value, out _))
            {
                return;
            }

            Debug.LogWarning(OmniL10n.Tr(
                "[Omni] {0}={1} is not an exact power of two. The View Scale(M) logarithm calculation " +
                "will fall back to a transcendental-function approximation (with rounding error). A " +
                "value of the form 2^-n (e.g. 0.0078125 = 2^-7) is recommended.",
                settingName, value));
        }

        /// <summary>正のLogical値だけを通し、それ以外は既定値へ丸めます。</summary>
        private static Omni.Logical.Scalar ResolvePositive(
            in Omni.Logical.ScalarField field,
            in Omni.Logical.Scalar fallback)
        {
            Omni.Logical.Scalar value = field;
            return value > Omni.Logical.Scalar.Zero ? value : fallback;
        }

        /// <summary>正で有限なfloat値だけを通し、それ以外は既定値へ丸めます。</summary>
        private static float ResolvePositive(float value, float fallback)
        {
            return float.IsFinite(value) && value > 0f ? value : fallback;
        }

        /// <summary>正で有限な値だけを通し、それ以外は既定値へ丸めます。</summary>
        private static double ResolvePositive(double value,double fallback)
        {
            if(!double.IsFinite(value)||value<=0.0)
            {
                return fallback;
            }

            return value;
        }

        /// <summary>正の値だけを通し、それ以外は既定値へ丸めます。</summary>
        private static int ResolvePositiveInt(int value,int fallback)
        {
            if(value<=0)
            {
                return fallback;
            }

            return value;
        }

        /// <summary>正のLogical値を保存します。</summary>
        private void SetPositive(ref Omni.Logical.ScalarField field, in Omni.Logical.Scalar value)
        {
            if (!(value > Omni.Logical.Scalar.Zero))
            {
                return;
            }

            Omni.Logical.Scalar current = field;
            if (current.Equals(value))
            {
                return;
            }

            field = value;
            Save(true);
        }

        /// <summary>正で有限なfloat値を保存します。</summary>
        private void SetPositive(ref float field, float value)
        {
            if (!float.IsFinite(value) || value <= 0f || field.Equals(value))
            {
                return;
            }

            field = value;
            Save(true);
        }

        /// <summary>
        /// GUIの任意精度10進入力を検証し、LogicalScalarFieldとして保存します。
        /// </summary>
        private bool TrySetPositiveFromString(ref Omni.Logical.ScalarField field, string text)
        {
            if (!TryParsePositiveField(
                    text, out Omni.Logical.Scalar parsed, out Omni.Logical.ScalarField parsedField))
            {
                return false;
            }

            Omni.Logical.Scalar current = field;
            if (!current.Equals(parsed))
            {
                field = parsedField;
                Save(true);
            }

            return true;
        }

        /// <summary>
        /// GUIの任意精度10進文字列をLogicalScalarとUnity保存字段へ同時に変換します。
        /// </summary>
        private static bool TryParsePositiveField(
            string text,
            out Omni.Logical.Scalar parsed,
            out Omni.Logical.ScalarField field)
        {
            field = default;
            if (!Omni.Logical.Scalar.TryParse(text, out parsed) ||
                !(parsed > Omni.Logical.Scalar.Zero))
            {
                return false;
            }

            field = Omni.Logical.ScalarField.FromString(text);
            Omni.Logical.Scalar encoded = field;
            return encoded.Equals(parsed);
        }

        private void SetPositive(ref double field,double value)
        {
            if(!double.IsFinite(value)||value<=0.0||field.Equals(value))
            {
                return;
            }

            field=value;
            this.Save(true);
        }

        private void SetPositiveInt(ref int field,int value)
        {
            if(value<=0||field==value)
            {
                return;
            }

            field=value;
            this.Save(true);
        }

    }
}
