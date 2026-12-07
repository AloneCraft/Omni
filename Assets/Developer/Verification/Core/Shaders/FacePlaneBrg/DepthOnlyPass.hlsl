// 検証用(段階 1)の写し: Assets/Radial の生成済み HLSL を元に、奥行き・照明の位置・模様を「面と視線の交点」から作る形へ書き換えたもの。
// 生成器の出力ではありません。元の生成物が変わったら Tools/Make-FacePlaneVerificationShaders.py で作り直します。
// FacePlaneLit.shader(Radial 用 Lit の検証用の写し)と、BRG の生成器がそこから作る BRG 用の版だけが読み込みます。
#include "../../../../../Omni/Core/Runtime/Sharders/RadialInject.hlsl"
#ifndef UNIVERSAL_DEPTH_ONLY_PASS_INCLUDED
#define UNIVERSAL_DEPTH_ONLY_PASS_INCLUDED

#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
#include "../../../../../Omni/Core/Runtime/Sharders/RadialFacePlane.hlsl"
#if defined(LOD_FADE_CROSSFADE)
    #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/LODCrossFade.hlsl"
#endif

#if defined(_PARALLAXMAP) && defined(_ALPHATEST_ON)
#define REQUIRES_TANGENT_SPACE_VIEW_DIR_INTERPOLATOR
#endif

struct Attributes
{
    float4 position     : POSITION;
    float2 texcoord     : TEXCOORD0;
#if defined(REQUIRES_TANGENT_SPACE_VIEW_DIR_INTERPOLATOR)
    float3 normalOS     : NORMAL;
    float4 tangentOS    : TANGENT;
#endif
    UNITY_VERTEX_INPUT_INSTANCE_ID
};

struct Varyings
{
    #if defined(_ALPHATEST_ON)
        float2 uv       : TEXCOORD0;
    #endif
#if defined(REQUIRES_TANGENT_SPACE_VIEW_DIR_INTERPOLATOR)
    half3 viewDirTS     : TEXCOORD1;
#endif
    float4 positionCS : SV_POSITION;
    float4 omniDepthPositionOS : TEXCOORD13;
    nointerpolation float4 omniFacePosition : TEXCOORD14;
    nointerpolation float4 omniFaceRelative : TEXCOORD15;
    UNITY_VERTEX_INPUT_INSTANCE_ID
    UNITY_VERTEX_OUTPUT_STEREO
};

Varyings DepthOnlyVertex(Attributes input)
{
    Varyings output = (Varyings)0;
    UNITY_SETUP_INSTANCE_ID(input);
    UNITY_TRANSFER_INSTANCE_ID(input, output);
    UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);

    #if defined(_ALPHATEST_ON)
        output.uv = TRANSFORM_TEX(input.texcoord, _BaseMap);
    #endif
    output.positionCS = TransformObjectToHClip(input.position.xyz);

#if defined(REQUIRES_TANGENT_SPACE_VIEW_DIR_INTERPOLATOR)
    VertexPositionInputs vertexInput = GetVertexPositionInputs(input.position.xyz);
    VertexNormalInputs normalInput = GetVertexNormalInputs(input.normalOS, input.tangentOS);

    half3 viewDirWS = GetWorldSpaceNormalizeViewDir(vertexInput.positionWS);
    half sign = input.tangentOS.w * float(GetOddNegativeScale());
    half4 tangentWS = half4(normalInput.tangentWS.xyz, sign);
    output.viewDirTS = GetViewDirectionTangentSpace(tangentWS, half3(normalInput.normalWS), viewDirWS);
#endif

    output.omniDepthPositionOS = OmniRadialInvariantDepthPosition(input.position.xyz);
#if defined(_ALPHATEST_ON)
    output.uv *= output.omniDepthPositionOS.w;
#endif
    {
        OmniFacePlaneVertex face = OmniFacePlaneVertexValues(input.position.xyz);
        output.omniFacePosition = face.positionOS;
        output.omniFaceRelative = face.relative;
    }
    output.positionCS = OmniRadialLogicalNearRasterClip(output.positionCS);
    output.positionCS = OmniFacePlaneRasterClip(output.positionCS);
    return output;
}

half DepthOnlyFragment(Varyings input, out float outputDepth : SV_Depth) : SV_TARGET
{
    UNITY_SETUP_INSTANCE_ID(input);
    outputDepth = OmniRadialResolveFragmentDepth(input.omniDepthPositionOS, input.positionCS.z, 1.0f, true);
#if defined(_ALPHATEST_ON)
    input.uv /= max(input.omniDepthPositionOS.w, 1.0e-30f);
#endif
    if (OmniFacePlaneActive())
    {
        OmniFacePlaneHit omniHit = OMNI_FACE_PLANE_READ_HIT(input);
        if (!omniHit.valid) clip(-1.0f);
        outputDepth = OmniFacePlaneDepth(omniHit);
    }
    UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);

    #if defined(_PARALLAXMAP) && defined(_ALPHATEST_ON)
        ApplyPerPixelDisplacement(input.viewDirTS, input.uv);
    #endif

    #if defined(_ALPHATEST_ON)
        Alpha(SampleAlbedoAlpha(input.uv, TEXTURE2D_ARGS(_BaseMap, sampler_BaseMap)).a, _BaseColor, _Cutoff);
    #endif

    #if defined(LOD_FADE_CROSSFADE)
        LODFadeCrossFade(input.positionCS);
    #endif

    return outputDepth;
}
#endif
