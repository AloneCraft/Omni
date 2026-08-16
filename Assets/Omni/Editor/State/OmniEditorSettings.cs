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

        // 既定はオフ。オンにすると、LogicalTransformを持つオブジェクトはEdit Mode中も
        // RenderOriginが非ゼロになり得るため、Inspectorに入力した論理値と実Transformの数値が
        // 一致しなくなる（Originの分だけずれる）。これは元々「Edit Mode中はLogicalTransformの
        // 数値がそのままTransformに現れる」という直感的な編集体験を意図的に保つ設計だったため、
        // 遠方座標へのScene Viewナビゲーションが必要な作業のときだけ手動でオンにする形にする。
        [SerializeField]
        private bool m_EditModeOriginRebaseEnabled = false;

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
        private int m_GridMajorLineEvery = 8;

        [SerializeField]
        private float m_GridMinorLineThickness = 1.0f;

        [SerializeField]
        private float m_GridMajorLineThickness = 2.0f;

        [SerializeField]
        private float m_GridMinorLineOpacity = 0.45f;

        [SerializeField]
        private float m_GridFadeWidth = 0.5f;

        /// <summary>
        /// Edit Mode でも Float Origin のリベースを行うかどうかです。
        /// <see cref="Omni.Editor.EditModeOriginGuard"/>が保存・アセンブリリロード・
        /// Play Mode 突入の直前に必ず Origin=0 へ巻き戻すため、有効にしてもシーンには
        /// 実座標のまま保存されます。
        /// <para>
        /// 既定はオフです。オンの間はLogicalTransformを持つオブジェクトのInspector上の数値と
        /// 実際のTransformの数値が一致しなくなります（RenderOriginがPlay中と同じ扱いになり、
        /// Originの分だけ実Transformがずれるため）。遠方座標へのScene Viewナビゲーション作業を
        /// したいときだけオンにしてください。
        /// </para>
        /// </summary>
        internal bool EditModeOriginRebaseEnabled
        {
            get => m_EditModeOriginRebaseEnabled;
            set
            {
                if (m_EditModeOriginRebaseEnabled == value)
                {
                    return;
                }

                m_EditModeOriginRebaseEnabled = value;
                Save(true);
            }
        }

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
        /// これを下回ると2進LODが1段上がり、線が半分に間引かれます。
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
        /// <b>2の冪へ丸めます。</b>2進LODの階層と噛み合わなくなると、LODが上がるたびに
        /// 主線の位置がずれて格子が波打って見えるためです。
        /// </summary>
        internal int GridMajorLineEvery
        {
            get => RoundUpToPowerOfTwo(m_GridMajorLineEvery);
            set
            {
                int rounded = RoundUpToPowerOfTwo(value);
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

        /// <summary>
        /// LOD境界で中間線をフェードさせる幅です（0で無効＝従来どおり一斉に消えます）。
        /// <see cref="GridMinPixelSpacing"/>に対する比率で、0.5なら間隔が半分になるまでに消えます。
        /// </summary>
        internal float GridFadeWidth
        {
            get => Mathf.Clamp01(m_GridFadeWidth);
            set
            {
                float clamped = Mathf.Clamp01(value);
                if (m_GridFadeWidth.Equals(clamped))
                {
                    return;
                }

                m_GridFadeWidth = clamped;
                Save(true);
            }
        }

        /// <summary>1以上の2の冪へ切り上げます。</summary>
        private static int RoundUpToPowerOfTwo(int value)
        {
            if (value <= 1)
            {
                return 1;
            }

            int result = 1;
            while (result < value && result < 1 << 20)
            {
                result <<= 1;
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
