using UnityEngine;

namespace Omni.Verification
{
    /// <summary>
    /// VFX-006（Soft particle/depth fade）のfixture <c>VFX_SoftParticle</c> の配置と期待値です。
    /// 不透明な受け面（青、深度を書く）と、その手前のsoft particleの粒子（緑、半透明）を、どちらもカメラ面に
    /// 正対させて置き、深度差を薄める距離のちょうど半分にします。VFX Graphのsoft particleは
    /// 「深度差÷薄める距離」をsaturateしてsmoothstepするので、粒子の不透明度は0.5になります。
    /// 寸法はGraph単位で、1単位はbridgeが与える表示寸法（直径D）です。
    /// </summary>
    public static class RenderingRegressionSoftParticleFixture
    {
        public const string FixtureName = "VFX_SoftParticle";

        /// <summary>受け面を粒子からカメラの奥へずらす距離（Graph単位）。</summary>
        public const float ReceiverOffset = 0.5f;

        /// <summary>受け面の一辺（Graph単位、EmitterRange 1のとき）。粒子より十分大きくし、粒子の下を必ず覆います。</summary>
        public const float ReceiverSize = 4f;

        /// <summary>薄める距離（Graph単位）。bridgeが世界単位へ換算して <see cref="FadeDistanceProperty"/> に設定します。</summary>
        public const float FadeDistance = 1f;

        public const string FadeDistanceProperty = "SoftParticleFadeDistance";

        /// <summary>撮影から読む不透明度の許容差（8bitの量子化とTextureの中心の値の余裕を含む）。</summary>
        public const float FadeTolerance = 0.05f;

        /// <summary>緑＋青がこの値（0〜255の和）未満の画素は、受け面も粒子も無い背景として読みません。</summary>
        private const int MinimumSignal = 32;

        /// <summary>
        /// 赤がこの値以上の画素は読みません。受け面と粒子は緑と青だけなので、赤を含む画素は別のfixtureです
        /// （Hubでは同じ範囲に置いたDecalの模様が受け面へ投影されます）。
        /// </summary>
        private const int MaximumRed = 32;

        public static readonly Color ReceiverColor = new Color(0f, 0f, 1f, 1f);
        public static readonly Color ParticleColor = new Color(0f, 1f, 0f, 1f);

        /// <summary>VFX Graphの <c>VFXGetSoftParticleFade</c> と同じ式（saturateしてsmoothstep）です。</summary>
        public static float ExpectedFade(float depthDelta, float fadeDistance)
        {
            if (!(fadeDistance > 0f))
            {
                return 1f;
            }
            float fade = Mathf.Clamp01(depthDelta / fadeDistance);
            return fade * fade * (3f - 2f * fade);
        }

        /// <summary>
        /// 撮影の画素から粒子の不透明度を読みます。受け面は青、粒子は緑なので、粒子が受け面に重なる画素の
        /// 緑の割合（g/(g+b)）は「粒子のTextureの不透明度×薄まり具合」です。Textureが不透明な粒子の中心で
        /// 最大になるので、その最大値を返します。粒子が描かれていなければ0です。赤を含む画素は読みません。
        /// </summary>
        public static float MeasureFade(Color32[] pixels)
        {
            float best = 0f;
            if (pixels == null)
            {
                return best;
            }
            for (int index = 0; index < pixels.Length; index++)
            {
                if (pixels[index].r >= MaximumRed)
                {
                    continue;
                }
                int green = pixels[index].g;
                int sum = green + pixels[index].b;
                if (sum < MinimumSignal)
                {
                    continue;
                }
                float ratio = green / (float)sum;
                if (ratio > best)
                {
                    best = ratio;
                }
            }
            return best;
        }
    }
}
