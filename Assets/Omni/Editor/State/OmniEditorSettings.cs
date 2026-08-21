using Omni;
using Omni.Core;
using Unity.Mathematics;
using UnityEditor;
using UnityEngine;

namespace Omni.Editor.State
{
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
        [SerializeField]
        private ScaleProjectionMode m_DefaultProjectionMode =
            ScaleProjectionMode.Linear;

        [SerializeField]
        private double3 m_DefaultEditorAnchor = double3.zero;

        [SerializeField]
        private double m_DefaultEditorUnitSize = 1.0;

        [SerializeField]
        private bool m_DefaultLogicalBounds;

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
        private double m_RadialLogicalNearClip=
            LogicalPrecisionValidation.Resolution(LogicalPrecision.FractionalBits);

        [SerializeField]
        private double m_RadialLogicalFarClip=RadialSettings.DefaultLogicalFarClip;

        // ── Scene Viewスケール非依存ナビゲーション ──────────────────────
        // Scene Viewごとに変える値ではなく「一度決めたら触らない」チューニング値なので、
        // オーバーレイではなくプロジェクト設定側へ置く（固定グリッドの2進LOD調整値と同じ判断）。
        // Current・Previous・速度倍率そのものはScene Viewごとの一時状態で、
        // Omni.Editor.SceneViewNavigation.OmniNavigationState が持つ。

        [SerializeField]
        private bool m_NavigationEnabled=true;

        [SerializeField]
        private double m_NavigationDefaultScale=1.0;

        [SerializeField]
        private double m_NavigationSpeedRatio=1.0;

        [SerializeField]
        private double m_NavigationBoostMultiplier=4.0;

        [SerializeField]
        private double m_NavigationSmoothingAlpha=0.2;

        [SerializeField]
        private double m_NavigationApproachThreshold=0.2;

        [SerializeField]
        private double m_NavigationApproachReleaseRatio=0.9;

        [SerializeField]
        private double m_NavigationAnchorInterpolationSeconds=0.25;

        [SerializeField]
        private double m_NavigationSpeedStepRatio=4.0;

        [SerializeField]
        private double m_NavigationConstantSpeedBase=1.0;

        [SerializeField]
        private double m_NavigationConstantSpeedRampSeconds=2.0;

        [SerializeField]
        private double m_NavigationScrollStepThreshold=3.0;

        [SerializeField]
        private int m_NavigationScrollStepMaxPerEvent=3;

        [SerializeField]
        private double m_NavigationCameraPivotFloatLimit=1000000.0;

        [SerializeField]
        private double m_NavigationApproachTargetSeconds=10.0;

        [SerializeField]
        private double m_NavigationApproachTargetResidualMetres=1.0;

        [SerializeField]
        private double m_NavigationLookSensitivity=0.15;

        [SerializeField]
        private double m_NavigationCandidateCycleSeconds=0.6;

        [SerializeField]
        private double m_NavigationCandidateCyclePixels=6.0;

        [SerializeField]
        private bool m_NavigationScientificNotation;

        [SerializeField]
        private bool m_NavigationScientificNotationDefault;

        [SerializeField]
        private bool m_NavigationLogCentreRayCandidates;

        [SerializeField]
        private bool m_NavigationLogFlightTranslation;

        [SerializeField]
        private bool m_NavigationLogViewportReconstruction;

        // Scale 固定小数点の構成。実際にコードへ効くのは ScalePrecision.Generated.cs の方で、
        // ここに持つのは「UI が編集中の値」。Apply を押して初めて生成・再コンパイルされる。
        // 保存しておかないと、再コンパイル後に UI が生成済みの値を復元できない。
        [SerializeField]
        private int m_ScaleTotalBits = LogicalPrecision.TotalBits;

        [SerializeField]
        private int m_ScaleFractionalBits = LogicalPrecision.FractionalBits;

        // 「どこからどこまで扱いたいか」の入力。ビット配分を導出する電卓の入力であって、
        // 正本ではない（正本は上の 2 つ）。覚えておかないと、再コンパイルのたびに
        // 入力し直しになる。
        [SerializeField]
        private double m_RequiredMaxDistance =
            LogicalPrecisionRequirement.ObservableUniverseDiameter;

        [SerializeField]
        private double m_RequiredMinResolution = LogicalPrecisionRequirement.PlanckLength;

        [SerializeField]
        private double m_EditModeOriginMaxLocalRange = 1_024.0;

        [SerializeField]
        private double m_EditModeOriginAnchorGridSize = 1_024.0;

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

        /// <summary>Edit Mode リベースの許容最大距離（Unity 単位）。<see cref="OriginFocus"/>と同じ意味です。</summary>
        internal double EditModeOriginMaxLocalRange
        {
            get => m_EditModeOriginMaxLocalRange;
            set
            {
                if (m_EditModeOriginMaxLocalRange.Equals(value))
                {
                    return;
                }

                m_EditModeOriginMaxLocalRange = value;
                Save(true);
            }
        }

        /// <summary>Edit Mode リベースのグリッドスナップサイズ（論理単位）。<see cref="OriginFocus"/>と同じ意味です。</summary>
        internal double EditModeOriginAnchorGridSize
        {
            get => m_EditModeOriginAnchorGridSize;
            set
            {
                if (m_EditModeOriginAnchorGridSize.Equals(value))
                {
                    return;
                }

                m_EditModeOriginAnchorGridSize = value;
                Save(true);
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
        /// シーンに<see cref="ScaleSpaceSceneViewRadialConfig"/>が無いときに使う
        /// SceneView Radialのカーブ設定です。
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

        /// <summary>標準モードのScene ViewカメラのNear Clipです。</summary>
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
        internal double RadialLogicalNearClip
        {
            get => this.m_RadialLogicalNearClip;
            set
            {
                if (this.m_RadialLogicalNearClip.Equals(value))
                {
                    return;
                }

                this.m_RadialLogicalNearClip=value;
                this.Save(true);
            }
        }

        /// <summary>対数モードでScene View自身が中心のときの論理Far Clipです。</summary>
        internal double RadialLogicalFarClip
        {
            get => this.m_RadialLogicalFarClip;
            set
            {
                if (this.m_RadialLogicalFarClip.Equals(value))
                {
                    return;
                }

                this.m_RadialLogicalFarClip=value;
                this.Save(true);
            }
        }

        // ── Scene Viewスケール非依存ナビゲーション ──────────────────────

        /// <summary>
        /// スケール非依存ナビゲーション（右クリック飛行とFフォーカス）を使うかどうかです。
        /// </summary>
        /// <remarks>
        /// オフの間は入力イベントを一切消費しないため、右クリック飛行・WASD・Q/E・Shift・
        /// Z・C・Ctrl・F がすべてUnity標準の挙動へ戻ります。Unity標準と見比べて切り分けるための
        /// 逃げ道であり、この機能が原因で操作できなくなったときに残る唯一の復帰手段です。
        /// </remarks>
        internal bool NavigationEnabled
        {
            get => this.m_NavigationEnabled;
            set
            {
                if(this.m_NavigationEnabled==value)
                {
                    return;
                }

                this.m_NavigationEnabled=value;
                this.Save(true);
            }
        }

        /// <summary>
        /// Scene Viewを新規作成・リセットしたときの初期Navigation Scale（論理メートル）です。
        /// </summary>
        /// <remarks>
        /// 既に開いているScene ViewのCurrentは即時変更しません。この値が読まれるのは
        /// <c>OmniNavigationState.Reset</c>のときだけです。
        /// </remarks>
        internal double NavigationDefaultScale
        {
            get => ResolvePositive(this.m_NavigationDefaultScale,1.0);
            set => this.SetPositive(ref this.m_NavigationDefaultScale,value);
        }

        /// <summary>Navigation Scale 1 に対する移動速度（m/s）の比です。</summary>
        internal double NavigationSpeedRatio
        {
            get => ResolvePositive(this.m_NavigationSpeedRatio,1.0);
            set => this.SetPositive(ref this.m_NavigationSpeedRatio,value);
        }

        /// <summary>Shiftを押している間だけ掛かる一時加速の倍率です。</summary>
        internal double NavigationBoostMultiplier
        {
            get => ResolvePositive(this.m_NavigationBoostMultiplier,4.0);
            set => this.SetPositive(ref this.m_NavigationBoostMultiplier,value);
        }

        /// <summary>
        /// 平滑化スケールの対数EMA係数です。0で据え置き、1で即時一致します。
        /// </summary>
        /// <remarks>
        /// Currentは即時更新され、この平滑化値は接近・離脱の判定にだけ使われます。
        /// 移動速度へ直接は使いません。
        /// </remarks>
        internal double NavigationSmoothingAlpha
        {
            get => ResolveUnitInterval(this.m_NavigationSmoothingAlpha,0.2);
            set => this.SetUnitInterval(ref this.m_NavigationSmoothingAlpha,value);
        }

        /// <summary>接近開始と判定する、移動方向と表面法線の内向き成分のしきい値です。</summary>
        internal double NavigationApproachThreshold
        {
            get => ResolveUnitInterval(this.m_NavigationApproachThreshold,0.2);
            set => this.SetUnitInterval(ref this.m_NavigationApproachThreshold,value);
        }

        /// <summary>
        /// 接近状態を解除する、Previousに対する平滑化スケールの回復率です。
        /// </summary>
        /// <remarks>
        /// 外向き入力が一瞬発生しただけでは解除しません。この率まで戻って初めて解除します。
        /// </remarks>
        internal double NavigationApproachReleaseRatio
        {
            get => ResolveUnitInterval(this.m_NavigationApproachReleaseRatio,0.9);
            set => this.SetUnitInterval(ref this.m_NavigationApproachReleaseRatio,value);
        }

        /// <summary>Surface Anchorへ入るときの、対数空間での補間時間（秒）です。</summary>
        internal double NavigationAnchorInterpolationSeconds
        {
            get => ResolvePositive(this.m_NavigationAnchorInterpolationSeconds,0.25);
            set => this.SetPositive(ref this.m_NavigationAnchorInterpolationSeconds,value);
        }

        /// <summary>
        /// ホイールの1段階あたりの倍率です。
        /// </summary>
        /// <remarks>
        /// 既定値4.0は、対象へ寄るほどCurrentが縮み移動量が遅くなる仕様（画面中央Rayの
        /// 表面距離を毎フレーム即時反映するため）を、少ないホイール操作で補えるようにする調整です。
        /// 実機確認で「寄るほどスピードが上げれない」という指摘を受け、2.0から引き上げました。
        /// Hitが無いとき（<see cref="NavigationConstantSpeedBase"/>基準の定数速度モード）の
        /// 段比率としても共用します。
        /// </remarks>
        internal double NavigationSpeedStepRatio
        {
            get => ResolvePositive(this.m_NavigationSpeedStepRatio,4.0);
            set => this.SetPositive(ref this.m_NavigationSpeedStepRatio,value);
        }

        /// <summary>
        /// 画面中央Rayが何もHitしていないときに使う、定数速度モードの基準速度(m/s)です。
        /// </summary>
        /// <remarks>
        /// ホイール段数0のときの目標速度で、<see cref="NavigationSpeedStepRatio"/>で
        /// 対数的に増減します。安全域の外など「見ている対象が無い」方向へ飛ぶときの
        /// 頼れる基準がCurrentに無いことへの対処です。
        /// </remarks>
        internal double NavigationConstantSpeedBase
        {
            get => ResolvePositive(this.m_NavigationConstantSpeedBase,1.0);
            set => this.SetPositive(ref this.m_NavigationConstantSpeedBase,value);
        }

        /// <summary>
        /// 定数速度モードで、目標速度へ到達するまでの秒数です。
        /// </summary>
        /// <remarks>
        /// <see cref="OmniNavigationMath.TryResolveRampedSpeed"/>の<c>rampSeconds</c>です。
        /// 瞬時に切り替えず、この秒数で対数補間しながら目標速度へ近づけます。
        /// </remarks>
        internal double NavigationConstantSpeedRampSeconds
        {
            get => ResolvePositive(this.m_NavigationConstantSpeedRampSeconds,2.0);
            set => this.SetPositive(ref this.m_NavigationConstantSpeedRampSeconds,value);
        }

        /// <summary>
        /// ホイールの1ノッチとみなす<c>Event.delta.y</c>の累積量です。
        /// </summary>
        /// <remarks>
        /// Windowsのマウスホイール1ノッチの目安値を既定にしていますが、デバイス・OSにより
        /// 実際の値は変わり得るため未検証の初期値です。ホイール操作の感度が合わない場合は
        /// この値を調整してください。
        /// </remarks>
        internal double NavigationScrollStepThreshold
        {
            get => ResolvePositive(this.m_NavigationScrollStepThreshold,3.0);
            set => this.SetPositive(ref this.m_NavigationScrollStepThreshold,value);
        }

        /// <summary>
        /// ホイールの1回のイベント（1回のスピン等）で進める段数の上限です。
        /// </summary>
        /// <remarks>
        /// 段数そのものへの上限ではありません。マウスホイールの高速スピンやOS側のホイール加速で
        /// 1イベントの<c>delta.y</c>が大きくまとまって届いても、定数速度モードの目標速度
        /// （段数の指数）が1フレームで安全域を吹き飛ばすほど跳躍しないための歯止めです。
        /// ホイールを繰り返し回せば段数はどこまでも上げられます。
        /// </remarks>
        internal int NavigationScrollStepMaxPerEvent
        {
            get => ResolvePositiveInt(this.m_NavigationScrollStepMaxPerEvent,3);
            set => this.SetPositiveInt(ref this.m_NavigationScrollStepMaxPerEvent,value);
        }

        /// <summary>
        /// Scene Viewカメラの物理ピボット（<c>sceneView.pivot</c>）が表現できるとみなす、
        /// Origin相対のfloat32座標の限界(m)です。
        /// </summary>
        /// <remarks>
        /// <c>Omni.Editor.SceneViewLogical.SceneViewLogicalViewportController.TryResolveNativeGizmoPivot</c>
        /// が使います。<see cref="LogicalPhysicalSafety.Limit"/>（オブジェクトのfinite proxy切替・
        /// 境界キューブ・グリッド用、既定10000）とは意図的に別の値です。メインのジオメトリ描画は
        /// 固定小数点の正本から再構成されるためこの限界と無関係ですが、剛体アンカー対象と
        /// グローバルシェーダー材質（ShaderGraph等）は物理ピボットから導出したカメラ位置を
        /// 直接読むため、限界を超えると原点近くへ誤描画されます。既定1,000,000mはfloat32の
        /// 絶対精度がこの桁でも1m未満に収まる範囲です。
        /// </remarks>
        internal double NavigationCameraPivotFloatLimit
        {
            get => ResolvePositive(this.m_NavigationCameraPivotFloatLimit,1000000.0);
            set => this.SetPositive(ref this.m_NavigationCameraPivotFloatLimit,value);
        }

        /// <summary>
        /// 接近開始時の距離を基準に速度係数を自動計算するとき、目標とする到達秒数です。
        /// </summary>
        /// <remarks>
        /// <see cref="OmniNavigationMath.TryResolveApproachRate"/>の<c>targetSeconds</c>です。
        /// 「開始距離によらず、この秒数でだいたい寄り切れる」という体感を作るための値です。
        /// </remarks>
        internal double NavigationApproachTargetSeconds
        {
            get => ResolvePositive(this.m_NavigationApproachTargetSeconds,10.0);
            set => this.SetPositive(ref this.m_NavigationApproachTargetSeconds,value);
        }

        /// <summary>
        /// 接近開始時の距離を基準に速度係数を自動計算するとき、目標とする残り距離（メートル）です。
        /// </summary>
        /// <remarks>
        /// <see cref="OmniNavigationMath.TryResolveApproachRate"/>の<c>targetResidual</c>です。
        /// </remarks>
        internal double NavigationApproachTargetResidualMetres
        {
            get => ResolvePositive(this.m_NavigationApproachTargetResidualMetres,1.0);
            set => this.SetPositive(ref this.m_NavigationApproachTargetResidualMetres,value);
        }

        /// <summary>
        /// 視点回転の感度（度／ピクセル）です。
        /// </summary>
        /// <remarks>
        /// Navigation Scaleには依存させません。どのスケールでも同じマウス移動量で同じ角度だけ
        /// 回るのが、この機能の目的そのものだからです。
        /// </remarks>
        internal double NavigationLookSensitivity
        {
            get => ResolvePositive(this.m_NavigationLookSensitivity,0.15);
            set => this.SetPositive(ref this.m_NavigationLookSensitivity,value);
        }

        /// <summary>重なり候補の順送りを継続とみなす最大の間隔（秒）です。</summary>
        internal double NavigationCandidateCycleSeconds
        {
            get => ResolvePositive(this.m_NavigationCandidateCycleSeconds,0.6);
            set => this.SetPositive(ref this.m_NavigationCandidateCycleSeconds,value);
        }

        /// <summary>重なり候補の順送りを継続とみなす最大の移動距離（ピクセル）です。</summary>
        internal double NavigationCandidateCyclePixels
        {
            get => ResolvePositive(this.m_NavigationCandidateCyclePixels,6.0);
            set => this.SetPositive(ref this.m_NavigationCandidateCyclePixels,value);
        }

        /// <summary>
        /// 現在の科学表記の状態です。Overlay全体へ即時反映します。
        /// </summary>
        /// <remarks>
        /// 表示状態そのものをProject Settingsへ保存するのは、Overlayで切り替えた結果を
        /// Editorを閉じても覚えておくためです。新規Scene Viewの初期値は
        /// <see cref="NavigationScientificNotationDefault"/>が持ちます。
        /// </remarks>
        internal bool NavigationScientificNotation
        {
            get => this.m_NavigationScientificNotation;
            set
            {
                if(this.m_NavigationScientificNotation==value)
                {
                    return;
                }

                this.m_NavigationScientificNotation=value;
                this.Save(true);
            }
        }

        /// <summary>Scene Viewをリセットまたは新規作成したときの科学表記の初期状態です。</summary>
        internal bool NavigationScientificNotationDefault
        {
            get => this.m_NavigationScientificNotationDefault;
            set
            {
                if(this.m_NavigationScientificNotationDefault==value)
                {
                    return;
                }

                this.m_NavigationScientificNotationDefault=value;
                this.Save(true);
            }
        }

        /// <summary>
        /// 画面中央Rayの候補リストをEditor.logへ出すかどうかです。既定は出しません。
        /// </summary>
        /// <remarks>
        /// <para>
        /// Navigation Scaleが想定外の値になったとき、Overlayの1行だけでは
        /// 「意図した対象が優先順位で負けた」のか「そもそも候補に入っていない」のかを
        /// 区別できません。これを有効にすると、採用された対象が変わった瞬間に1回だけ、
        /// 近い順の候補とそれぞれの距離が出ます。
        /// </para>
        /// <para>
        /// 飛行中は毎フレーム判定が走るので、常時出すとログが溢れます。切り分けのときだけ
        /// 有効にしてください。既定でfalseなのはそのためです。
        /// </para>
        /// </remarks>
        internal bool NavigationLogCentreRayCandidates
        {
            get => this.m_NavigationLogCentreRayCandidates;
            set
            {
                if(this.m_NavigationLogCentreRayCandidates==value)
                {
                    return;
                }

                this.m_NavigationLogCentreRayCandidates=value;
                this.Save(true);
            }
        }

        /// <summary>
        /// 飛行中の並進適用をEditor.logへ出すかどうかです。既定は出しません。
        /// </summary>
        /// <remarks>
        /// <para>
        /// 「計算された並進量は正しいのに論理位置がほとんど動かない」という不具合の切り分け用です。
        /// <see cref="Omni.Editor.SceneViewNavigation.OmniNavigationDriver"/>が要求した並進量、
        /// <c>SceneViewLogicalViewportController.TryApplyFlightTranslation</c>が適用前後に持つ
        /// 論理ピボット、物理pivotへの反映が成功したか（<c>TryResolveNativeGizmoPivot</c>が
        /// 失敗して原点ピン留めへ落ちていないか）、そして次フレーム入口での値を並べて出します。
        /// どの段で戻されているかは実測でしか確定できないため、このログで1フレーム分の
        /// 全経路を追えるようにしています。
        /// </para>
        /// <para>
        /// 飛行中は毎フレーム走るので、常時出すとログが溢れます。切り分けのときだけ
        /// 有効にしてください。既定でfalseなのはそのためです。
        /// </para>
        /// </remarks>
        internal bool NavigationLogFlightTranslation
        {
            get => this.m_NavigationLogFlightTranslation;
            set
            {
                if(this.m_NavigationLogFlightTranslation==value)
                {
                    return;
                }

                this.m_NavigationLogFlightTranslation=value;
                this.Save(true);
            }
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
        internal bool NavigationLogViewportReconstruction
        {
            get => this.m_NavigationLogViewportReconstruction;
            set
            {
                if(this.m_NavigationLogViewportReconstruction==value)
                {
                    return;
                }

                this.m_NavigationLogViewportReconstruction=value;
                this.Save(true);
            }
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

        /// <summary>0より大きく1以下の値だけを通し、それ以外は既定値へ丸めます。</summary>
        private static double ResolveUnitInterval(double value,double fallback)
        {
            if(!double.IsFinite(value)||value<=0.0||value>1.0)
            {
                return fallback;
            }

            return value;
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

        private void SetUnitInterval(ref double field,double value)
        {
            if(!double.IsFinite(value)||value<=0.0||value>1.0||field.Equals(value))
            {
                return;
            }

            field=value;
            this.Save(true);
        }

        /// <summary>
        /// Project Settings で編集中の総ビット数です。
        /// 生成済みコードに反映されるのは Apply を押した後です。
        /// </summary>
        internal int ScaleTotalBits
        {
            get => m_ScaleTotalBits;
            set
            {
                if (m_ScaleTotalBits == value)
                {
                    return;
                }

                m_ScaleTotalBits = value;
                Save(true);
            }
        }

        /// <summary>
        /// Project Settings で編集中の小数部ビット数です。
        /// 生成済みコードに反映されるのは Apply を押した後です。
        /// </summary>
        internal int ScaleFractionalBits
        {
            get => m_ScaleFractionalBits;
            set
            {
                if (m_ScaleFractionalBits == value)
                {
                    return;
                }

                m_ScaleFractionalBits = value;
                Save(true);
            }
        }

        /// <summary>扱いたい最大距離（m）。ビット配分を導出する電卓の入力です。</summary>
        internal double RequiredMaxDistance
        {
            get => m_RequiredMaxDistance;
            set
            {
                if (m_RequiredMaxDistance.Equals(value))
                {
                    return;
                }

                m_RequiredMaxDistance = value;
                Save(true);
            }
        }

        /// <summary>欲しい最小分解能（m）。ビット配分を導出する電卓の入力です。</summary>
        internal double RequiredMinResolution
        {
            get => m_RequiredMinResolution;
            set
            {
                if (m_RequiredMinResolution.Equals(value))
                {
                    return;
                }

                m_RequiredMinResolution = value;
                Save(true);
            }
        }

        /// <summary>
        /// 編集中の値を、実際にコンパイルされている構成へ戻します。
        /// 再コンパイル後に UI と生成済みコードがずれないようにするために使います。
        /// </summary>
        internal void ResetLogicalPrecisionToCompiled()
        {
            m_ScaleTotalBits = LogicalPrecision.TotalBits;
            m_ScaleFractionalBits = LogicalPrecision.FractionalBits;
            Save(true);
        }

        internal OmniViewDefaults GetDefaults()
        {
            if (!OmniViewValidation.IsValid(m_DefaultProjectionMode) ||
                !OmniViewValidation.IsFinite(m_DefaultEditorAnchor) ||
                !OmniViewValidation.IsValidEditorUnitSize(
                    m_DefaultEditorUnitSize))
            {
                return OmniViewDefaults.SafeDefaults;
            }

            return new OmniViewDefaults(
                m_DefaultProjectionMode,
                m_DefaultEditorAnchor,
                m_DefaultEditorUnitSize,
                m_DefaultLogicalBounds,
                m_DefaultDistortionGuides);
        }
    }
}
