// 画面の奥行きを読む Shader Graph の写しに挟む、公開の Custom Function の本体です。
// Scene Depth ノード(Eye)が返す縮んだ奥行きを、物理の奥行きへ直します。対数でないカメラでは元の値を返します。
#ifndef OMNI_VFX_SCENE_EYE_INCLUDED
#define OMNI_VFX_SCENE_EYE_INCLUDED
#if defined(HAVE_VFX_MODIFICATION) && defined(REQUIRE_DEPTH_TEXTURE)
// 本体は、後から読み込まれる RadialVfxInject.hlsl にあります。
float OmniVfxGraphSceneEyeDepth(float2 uv);
#endif
void OmniSceneEye_float(float4 UV, float Eye, out float Out)
{
#if defined(HAVE_VFX_MODIFICATION) && defined(REQUIRE_DEPTH_TEXTURE)
    Out = unity_OrthoParams.w == 1.0f ? Eye : OmniVfxGraphSceneEyeDepth(UV.xy);
#else
    Out = Eye;
#endif
}
void OmniSceneEye_half(half4 UV, half Eye, out half Out)
{
    float eye; OmniSceneEye_float(UV, Eye, eye); Out = eye;
}
#endif
