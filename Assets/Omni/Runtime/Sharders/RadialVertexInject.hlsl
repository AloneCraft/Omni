// 手書きURPシェーダーと生成URPシェーダーの頂点入口です。
// Core.hlsl / LitInput.hlsl の後、各Pass実装の前にincludeします。
#ifndef OMNI_RADIAL_VERTEX_INJECT_INCLUDED
#define OMNI_RADIAL_VERTEX_INJECT_INCLUDED

#if defined(OMNI_RADIAL_EXPECT_ACTIVE) && !defined(UNIVERSAL_PIPELINE_CORE_INCLUDED)
    #error "RadialVertexInject.hlsl must be included after the pipeline Core.hlsl."
#endif

#include "Assets/Omni/Runtime/Sharders/RadialInject.hlsl"

// ShadowCaster と Meta はカメラ相対Radial投影の対象外です。
#if defined(SHADERPASS) && \
    (SHADERPASS == SHADERPASS_SHADOWCASTER || SHADERPASS == SHADERPASS_META)
    #define OMNI_RADIAL_HOOKS_DISABLED
#endif

#include "Assets/Omni/Runtime/Sharders/RadialVertexHooks.hlsl"

#endif // OMNI_RADIAL_VERTEX_INJECT_INCLUDED
