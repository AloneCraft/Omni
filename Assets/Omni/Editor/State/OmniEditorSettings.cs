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
        private double m_NavigationSpeedStepRatio=2.0;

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
        private int m_GridMajorLineEvery = 10;

        [SerializeField]
        private float m_GridMinorLineThickness = 1.0f;

        [SerializeField]
        private float m_GridMajorLineThickness = 2.0f;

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

        /// <summary>
        /// 主線を引く間隔を、補助線何本ごとかで表します。
        /// <b>10の冪へ丸めます。</b>10進LODの階層と噛み合わなくなると、LODが上がるたびに
        /// 主線の位置がずれて格子が波打って見えるためです。
        /// </summary>
        internal int GridMajorLineEvery
        {
            get => RoundUpToPowerOfTen(m_GridMajorLineEvery);
            set
            {
                int rounded = RoundUpToPowerOfTen(value);
                if (m_GridMajorLineEvery == rounded)
                {
                    return;
                }

                m_GridMajorLineEvery = rounded;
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

        /// <summary>主線の線幅（ピクセル）です。</summary>
        internal float GridMajorLineThickness
        {
            get => Mathf.Max(0.5f, m_GridMajorLineThickness);
            set
            {
                float clamped = Mathf.Clamp(value, 0.5f, 8.0f);
                if (m_GridMajorLineThickness.Equals(clamped))
                {
                    return;
                }

                m_GridMajorLineThickness = clamped;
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

        /// <summary>1以上の10の冪へ切り上げます。</summary>
        private static int RoundUpToPowerOfTen(int value)
        {
            if (value <= 1)
            {
                return 1;
            }

            int result = 1;
            while (result < value && result <= 100_000_000)
            {
                result *= 10;
            }

            return result;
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

        /// <summary>Z/Cの1段階あたりの倍率です。</summary>
        internal double NavigationSpeedStepRatio
        {
            get => ResolvePositive(this.m_NavigationSpeedStepRatio,2.0);
            set => this.SetPositive(ref this.m_NavigationSpeedStepRatio,value);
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

        /// <summary>正で有限な値だけを通し、それ以外は既定値へ丸めます。</summary>
        private static double ResolvePositive(double value,double fallback)
        {
            if(!double.IsFinite(value)||value<=0.0)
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
