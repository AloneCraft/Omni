using System;
using UnityEngine;

namespace Omni.Asteria{
    /// <summary>
    /// 暗さへの目の順応（自動露出）の設定。AsteriaShading が持ち、いまの場所の明るさ（地上の照度）から目標の露出（EV）を求めて、後処理（URP Volume の Color Adjustments の Post Exposure）へ書きます。
    /// 計算は <see cref="AsteriaAdaptation"/>。EV = clamp(強さ × log2(基準の照度 / いまの照度), 0, 最大 EV)。
    /// 基準の照度（主星の高度 約 54°）より明るい昼と宇宙は 0 EV で、今までの見た目のまま。主星がそれより低い昼は、部分的に順応して少し明るくなる（主星 30° で約 +0.5 EV、20° で約 +1 EV）。
    /// <see cref="AutoExposure"/> を false にすると EV は常に 0 で、今までの固定の見た目と同じ（Color Adjustments を無効にする）。画素の比較で回帰を確かめる撮影は、自動化の adapt:off で撮る。
    /// </summary>
    [Serializable]
    public sealed class AsteriaAdaptationSettings{
        /// <summary>順応の強さ k（0.6）。1 なら暗さを完全に補う（夜も昼と同じ明るさ）。0.5〜0.6 は部分的な順応で、夜は暗いまま見える。</summary>
        public const float DefaultStrength=0.6f;
        /// <summary>EV の上限（6）。星明かりだけの闇でも +6 EV（64 倍）で止める。</summary>
        public const float DefaultMaxExposureEv=6f;
        /// <summary>基準の照度（lx）。主星の高度 55° の昼の地上（<see cref="AsteriaAdaptation.SceneIlluminance"/> で約 10,200 lx）以上は 0 EV。</summary>
        public const float DefaultReferenceLux=10000f;
        /// <summary>暗順応（EV が増える向き）の時定数（秒）。</summary>
        public const float DefaultDarkAdaptationSeconds=6f;
        /// <summary>明順応（EV が減る向き）の時定数（秒）。暗順応より速い。</summary>
        public const float DefaultLightAdaptationSeconds=1.2f;
        /// <summary>人工の灯りの補償の割合（0.75。夜の +4.4 EV で灯りは EV 0 の約 2 倍に見える）。</summary>
        public const float DefaultLightsCompensation=0.75f;

        [SerializeField]private bool m_AutoExposure=true;
        [SerializeField,Range(0f,1f)]private float m_AdaptationStrength=DefaultStrength;
        [SerializeField,Range(0f,12f)]private float m_MaxExposureEv=DefaultMaxExposureEv;
        [SerializeField]private float m_ReferenceLux=DefaultReferenceLux;
        [SerializeField]private float m_DarkAdaptationSeconds=DefaultDarkAdaptationSeconds;
        [SerializeField]private float m_LightAdaptationSeconds=DefaultLightAdaptationSeconds;
        [SerializeField,Range(0f,1f)]private float m_LightsCompensation=DefaultLightsCompensation;
        [SerializeField]private bool m_UseFixedEv;
        [SerializeField,Range(-4f,12f)]private float m_FixedEv;

        /// <summary>自動露出を使うか（既定 true）。false なら EV は 0（固定の見た目）。<see cref="UseFixedEv"/> が true の間は固定の EV が優先。</summary>
        public bool AutoExposure{
            get=>this.m_AutoExposure;
            set=>this.m_AutoExposure=value;
        }

        /// <summary>順応の強さ k（0〜1）。</summary>
        public float AdaptationStrength{
            get=>this.m_AdaptationStrength;
            set=>this.m_AdaptationStrength=Mathf.Clamp01(value);
        }

        /// <summary>EV の上限。</summary>
        public float MaxExposureEv{
            get=>this.m_MaxExposureEv;
            set=>this.m_MaxExposureEv=Mathf.Clamp(value,0f,12f);
        }

        /// <summary>基準の照度（lx。これ以上の明るさでは 0 EV）。</summary>
        public float ReferenceLux{
            get=>this.m_ReferenceLux;
            set=>this.m_ReferenceLux=Mathf.Max(value,1e-3f);
        }

        /// <summary>暗順応の時定数（秒。EV が増える向き）。</summary>
        public float DarkAdaptationSeconds{
            get=>this.m_DarkAdaptationSeconds;
            set=>this.m_DarkAdaptationSeconds=Mathf.Max(value,0f);
        }

        /// <summary>明順応の時定数（秒。EV が減る向き）。</summary>
        public float LightAdaptationSeconds{
            get=>this.m_LightAdaptationSeconds;
            set=>this.m_LightAdaptationSeconds=Mathf.Max(value,0f);
        }

        /// <summary>
        /// 人工の灯り（窓・街路と線の灯り・名所の照らし上げ・金の縁・地表の発光）の放射と Bloom のしきい値（線形）に掛ける 2^(−補償 × EV) の割合（0〜1）。
        /// 灯りの放射は昼の目（EV 0）で見える値で作ってあり、物理の輝度（窓は数十 cd/m²、画素値で 0.01 未満）より 1〜2 桁明るいので、補償なしでは夜の +4〜6 EV で白く飛ぶ。
        /// 1 なら灯りと滲みは EV 0 と同じ見え方（順応で明るくなるのは、主星とブラックホールに照らされた物・空・ブラックホールの像だけ）、0 なら灯りも 2^EV 倍。
        /// しきい値も同じ倍率で下げるので、滲む灯りの範囲と滲みの割合は EV 0 と同じ（滲みの見え方も灯りと同じ 2^((1 − 補償) EV) 倍）。
        /// </summary>
        public float LightsCompensation{
            get=>this.m_LightsCompensation;
            set=>this.m_LightsCompensation=Mathf.Clamp01(value);
        }

        /// <summary>true なら照度によらず <see cref="FixedEv"/> を使う（撮影での比較用。自動化の adapt:&lt;EV&gt;）。</summary>
        public bool UseFixedEv{
            get=>this.m_UseFixedEv;
            set=>this.m_UseFixedEv=value;
        }

        /// <summary>固定の EV。</summary>
        public float FixedEv{
            get=>this.m_FixedEv;
            set=>this.m_FixedEv=Mathf.Clamp(value,-4f,12f);
        }
    }
}
