using System;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace Omni.Rendering
{
    /// <summary>
    /// 奥行きを見るモーションブラーの Volume 設定(<see cref="OmniMotionBlurFeature"/> が読む)。
    /// URP の <see cref="MotionBlur"/> は手前と奥を区別せずに混ぜるため、速く流れる背景がほとんど動かない手前の物の色を拾い、縁の外へもやが出る。
    /// これを使う Volume では、URP の Motion Blur を併用しない(二重にぼかさない)。強さ・上限・品質の意味は URP の Motion Blur と同じ。
    /// </summary>
    [Serializable, VolumeComponentMenu("Omni/Motion Blur (Depth Aware)")]
    [SupportedOnRenderPipeline(typeof(UniversalRenderPipelineAsset))]
    public sealed class OmniMotionBlur : VolumeComponent
    {
        /// <summary>ぼかす長さ(フレーム間の動きに対する割合、シャッターの開き)。0 なら働かない。</summary>
        public ClampedFloatParameter intensity = new ClampedFloatParameter(0f, 0f, 1f);
        /// <summary>ぼかす全長の上限(画面に対する割合、UV)。</summary>
        public ClampedFloatParameter clamp = new ClampedFloatParameter(0.05f, 0f, 0.2f);
        /// <summary>標本の数(Low 8、Medium 12、High 16)。</summary>
        public MotionBlurQualityParameter quality = new MotionBlurQualityParameter(MotionBlurQuality.Low);

        public bool IsActive() => this.intensity.value > 0f;
    }
}
