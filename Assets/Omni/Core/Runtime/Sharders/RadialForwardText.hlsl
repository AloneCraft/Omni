// 3Dの文字（TextMesh Pro）の対数用の本体です。文字の色の計算は、TextMesh Proの距離場のShaderと同じです。
// 1画素の大きさだけは、対数の投影のwでは求まらないので、画面上の微分から求めます。
#ifndef OMNI_RADIAL_FORWARD_TEXT_INCLUDED
#define OMNI_RADIAL_FORWARD_TEXT_INCLUDED

#if defined(UNDERLAY_ON) || defined(UNDERLAY_INNER)
    #define OMNI_TEXT_UNDERLAY
#endif

TEXTURE2D(_MainTex);        SAMPLER(sampler_MainTex);
TEXTURE2D(_FaceTex);        SAMPLER(sampler_FaceTex);
TEXTURE2D(_OutlineTex);     SAMPLER(sampler_OutlineTex);
TEXTURE2D(_BumpMap);        SAMPLER(sampler_BumpMap);
TEXTURECUBE(_Cube);         SAMPLER(sampler_Cube);

CBUFFER_START(UnityPerMaterial)
    float4 _FaceTex_ST, _OutlineTex_ST;
    float4 _FaceColor, _OutlineColor, _UnderlayColor, _GlowColor, _SpecularColor, _ReflectFaceColor, _ReflectOutlineColor;
    float4x4 _EnvMatrix;
    float _FaceUVSpeedX, _FaceUVSpeedY, _FaceDilate, _OutlineUVSpeedX, _OutlineUVSpeedY, _OutlineWidth, _OutlineSoftness;
    float _Bevel, _BevelOffset, _BevelWidth, _BevelClamp, _BevelRoundness, _BumpOutline, _BumpFace;
    float _LightAngle, _SpecularPower, _Reflectivity, _Diffuse, _Ambient;
    float _UnderlayOffsetX, _UnderlayOffsetY, _UnderlayDilate, _UnderlaySoftness;
    float _GlowOffset, _GlowOuter, _GlowInner, _GlowPower;
    float _ShaderFlags, _WeightNormal, _WeightBold, _ScaleRatioA, _ScaleRatioB, _ScaleRatioC;
    float _VertexOffsetX, _VertexOffsetY, _TextureWidth, _TextureHeight, _GradientScale, _ScaleX, _ScaleY;
    float _PerspectiveFilter, _Sharpness;
CBUFFER_END

struct TextAttributes
{
    float3 positionOS : POSITION;
    float3 normalOS : NORMAL;
    float4 color : COLOR;
    float4 uv0 : TEXCOORD0;     // xy = 文字の画像、w = 文字の大きさ（負なら太字）
    float2 uv1 : TEXCOORD1;
    UNITY_VERTEX_INPUT_INSTANCE_ID
};

struct TextVaryings
{
    float4 positionCS : SV_POSITION;
    float4 color : COLOR;
    float4 atlas : TEXCOORD0;               // xy = 文字の画像、z = 太さ、w = 標準の投影で求めた倍率
    float4 textures : TEXCOORD1;
    float4 depthPositionOS : TEXCOORD2;
    float4 view : TEXCOORD3;                // xyz = 視線、w = 面の傾き
    float3 plane : TEXCOORD4;               // xy = 文字の面の上の位置、z = その位置の1単位あたりの倍率
    UNITY_VERTEX_INPUT_INSTANCE_ID
    UNITY_VERTEX_OUTPUT_STEREO
};

float OmniTextPerspectiveFilter(float scale, float facing)
{
    return UNITY_MATRIX_P[3][3] == 0.0 ? lerp(abs(scale) * (1.0 - _PerspectiveFilter), scale, facing) : scale;
}

TextVaryings TextVertex(TextAttributes input)
{
    TextVaryings output = (TextVaryings)0;
    UNITY_SETUP_INSTANCE_ID(input);
    UNITY_TRANSFER_INSTANCE_ID(input, output);
    UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);

    float3 positionOS = input.positionOS + float3(_VertexOffsetX, _VertexOffsetY, 0.0);
    output.depthPositionOS = OmniRadialInvariantDepthPosition(positionOS);
    output.positionCS = TransformObjectToHClip(positionOS);

    float3 viewDirection = OmniGetLogicalViewDirection(positionOS);
    float facing = abs(dot(OmniGetLogicalObjectToWorldNormal(input.normalOS), viewDirection));
    output.view = float4(mul((float3x3)_EnvMatrix, viewDirection), facing);

    float size = abs(input.uv0.w) * _GradientScale * (_Sharpness + 1.0);
    float2 pixelSize = output.positionCS.w /
        (float2(_ScaleX, _ScaleY) * abs(mul((float2x2)UNITY_MATRIX_P, _ScreenParams.xy)));
    float scale = OmniTextPerspectiveFilter(rsqrt(dot(pixelSize, pixelSize)) * size, facing);

    // uv0.wはTransformの大きさを含みます。面の上の位置で微分するので、その分を割り戻します。
    float3 up = float3(UNITY_MATRIX_M[0].y, UNITY_MATRIX_M[1].y, UNITY_MATRIX_M[2].y);
    output.plane = float3(positionOS.xy, size * sqrt(2.0) / max(length(up), 1.0e-30));

    float weight = lerp(_WeightNormal, _WeightBold, step(input.uv0.w, 0.0)) / 4.0;
    output.atlas = float4(input.uv0.xy, (weight + _FaceDilate) * _ScaleRatioA * 0.5, scale);
    output.textures = float4(input.uv1 * _FaceTex_ST.xy + _FaceTex_ST.zw, input.uv1 * _OutlineTex_ST.xy + _OutlineTex_ST.zw);
    output.color = input.color;
#if defined(FORCE_LINEAR) && !defined(UNITY_COLORSPACE_GAMMA)
    output.color.rgb = SRGBToLinear(input.color.rgb);
#endif

    // 対数の投影はwを変えるので、そのまま補間すると、頂点と頂点の間で文字の画像が画面上でずれます。
    // 深度の位置と同じ重みを掛けて渡し、画素で割り戻すと、元の投影の補間になります（対数でない時の重みは1）。
    float weightedBy = output.depthPositionOS.w;
    output.color *= weightedBy;
    output.atlas *= weightedBy;
    output.textures *= weightedBy;
    output.view *= weightedBy;
    output.plane *= weightedBy;
    return output;
}

void OmniTextUnweight(inout TextVaryings input)
{
    float inverse = 1.0 / max(input.depthPositionOS.w, 1.0e-30);
    input.color *= inverse;
    input.atlas *= inverse;
    input.textures *= inverse;
    input.view *= inverse;
    input.plane *= inverse;
}

float OmniTextScale(TextVaryings input)
{
#if defined(OMNI_TMP_SCREEN_DERIVATIVES)
    float pixel = (abs(ddx(input.atlas.y)) + abs(ddy(input.atlas.y))) * _TextureHeight * 0.75;
    return _GradientScale * (_Sharpness + 1.0) / max(pixel, 1.0e-30);
#else
    float2 dx = ddx(input.plane.xy), dy = ddy(input.plane.xy);
    if (!OmniRadialUsesLogicalTransform())
        return input.atlas.w;
    // 面が傾くと1画素が覆う面積は1/facing倍になるので、標準と同じ、正対した時の大きさへ戻します。
    float pixel = sqrt(max(abs(dx.x * dy.y - dx.y * dy.x) * input.view.w, 1.0e-30));
    return OmniTextPerspectiveFilter(input.plane.z / pixel, input.view.w);
#endif
}

float OmniTextDistance(float2 uv)
{
    return SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, uv).a;
}

float4 OmniTextPremultiplied(float4 color)
{
    return float4(color.rgb * color.a, color.a);
}

#if defined(OMNI_TEXT_UNDERLAY)
float OmniTextUnderlay(TextVaryings input, float scale)
{
    scale /= 1.0 + _UnderlaySoftness * _ScaleRatioC * scale;
    float bias = (0.5 - input.atlas.z) * scale - 0.5 - _UnderlayDilate * _ScaleRatioC * 0.5 * scale;
    float2 offset = -float2(_UnderlayOffsetX, _UnderlayOffsetY) * _ScaleRatioC * _GradientScale /
        float2(_TextureWidth, _TextureHeight);
    return saturate(OmniTextDistance(input.atlas.xy + offset) * scale - bias);
}
#endif

#if defined(OMNI_TMP_MOBILE)
float4 OmniTextColor(TextVaryings input)
{
    float scale = OmniTextScale(input);
#if defined(OMNI_TEXT_UNDERLAY)
    float underlay = OmniTextUnderlay(input, scale);
    float opacity = 1.0;
#else
    float opacity = input.color.a;
#endif
    scale /= 1.0 + _OutlineSoftness * _ScaleRatioA * scale;
    float bias = (0.5 - input.atlas.z) * scale - 0.5;
    float outline = _OutlineWidth * _ScaleRatioA * 0.5 * scale;
    float d = OmniTextDistance(input.atlas.xy) * scale;

    float4 face = OmniTextPremultiplied(float4(input.color.rgb, opacity) * _FaceColor);
    float4 color = face * saturate(d - bias);
#if defined(OUTLINE_ON)
    float4 edge = OmniTextPremultiplied(float4(_OutlineColor.rgb, _OutlineColor.a * opacity));
    edge = lerp(face, edge, sqrt(min(1.0, outline * 2.0)));
    color = lerp(edge, face, saturate(d - bias - outline)) * saturate(d - bias + outline);
#endif
#if defined(UNDERLAY_ON)
    color += OmniTextPremultiplied(_UnderlayColor) * underlay * (1.0 - color.a);
#elif defined(UNDERLAY_INNER)
    color += OmniTextPremultiplied(_UnderlayColor) * (1.0 - underlay) * saturate(d - bias - outline) * (1.0 - color.a);
#endif
#if defined(OMNI_TEXT_UNDERLAY)
    color *= input.color.a;
#endif
    return color;
}
#else
float3 OmniTextSurfaceNormal(float2 uv, float weight)
{
    float3 delta = float3(0.5 / _TextureWidth, 0.5 / _TextureHeight, 0.0);
    float4 h = float4(
        OmniTextDistance(uv - delta.xz), OmniTextDistance(uv + delta.xz),
        OmniTextDistance(uv - delta.zy), OmniTextDistance(uv + delta.zy));
    h += weight + _BevelOffset;
    float width = max(0.01, _OutlineWidth + _BevelWidth);
    h = saturate((h - 0.5) / width + 0.5);
    if (fmod(_ShaderFlags, 2.0) >= 1.0)
        h = 1.0 - abs(h * 2.0 - 1.0);
    h = lerp(h, sin(h * 3.141592 / 2.0), _BevelRoundness);
    h = min(h, 1.0 - _BevelClamp) * _Bevel * width * _GradientScale * -2.0;
    return cross(normalize(float3(1.0, 0.0, h.y - h.x)), normalize(float3(0.0, -1.0, h.w - h.z)));
}

float4 OmniTextColor(TextVaryings input)
{
    float scale = OmniTextScale(input);
    float weight = input.atlas.z;
    float sd = (0.5 - weight - OmniTextDistance(input.atlas.xy)) * scale + 0.5;
    float outline = _OutlineWidth * _ScaleRatioA * scale;
    float softness = _OutlineSoftness * _ScaleRatioA * scale;
    float2 faceUV = input.textures.xy + float2(_FaceUVSpeedX, _FaceUVSpeedY) * _Time.y;
    float2 outlineUV = input.textures.zw + float2(_OutlineUVSpeedX, _OutlineUVSpeedY) * _Time.y;

    float4 face = float4(_FaceColor.rgb * input.color.rgb, _FaceColor.a) * SAMPLE_TEXTURE2D(_FaceTex, sampler_FaceTex, faceUV);
    float4 edge = _OutlineColor * SAMPLE_TEXTURE2D(_OutlineTex, sampler_OutlineTex, outlineUV);
    float4 color = lerp(OmniTextPremultiplied(face), OmniTextPremultiplied(edge),
        saturate(sd + outline * 0.5) * sqrt(min(1.0, outline)));
    color *= 1.0 - saturate((sd - outline * 0.5 + softness * 0.5) / (1.0 + softness));

#if defined(BEVEL_ON)
    float3 bump = UnpackNormal(SAMPLE_TEXTURE2D(_BumpMap, sampler_BumpMap, faceUV));
    bump *= lerp(_BumpFace, _BumpOutline, saturate(sd + outline * 0.5));
    float3 normal = normalize(OmniTextSurfaceNormal(input.atlas.xy, weight) - bump);
    float3 light = normalize(float3(sin(_LightAngle), cos(_LightAngle), -1.0));
    color.rgb += _SpecularColor.rgb * pow(max(0.0, dot(normal, light)), _Reflectivity) * _SpecularPower * color.a;
    color.rgb *= 1.0 - dot(normal, light) * _Diffuse;
    color.rgb *= lerp(_Ambient, 1.0, normal.z * normal.z);
    float3 reflected = SAMPLE_TEXTURECUBE(_Cube, sampler_Cube, reflect(input.view.xyz, -normal)).rgb;
    color.rgb += reflected * lerp(_ReflectFaceColor.rgb, _ReflectOutlineColor.rgb, saturate(sd + outline * 0.5)) * color.a;
#endif
#if defined(UNDERLAY_ON)
    color += OmniTextPremultiplied(_UnderlayColor) * OmniTextUnderlay(input, scale) * (1.0 - color.a);
#elif defined(UNDERLAY_INNER)
    color += OmniTextPremultiplied(_UnderlayColor) * (1.0 - OmniTextUnderlay(input, scale)) * saturate(1.0 - sd) * (1.0 - color.a);
#endif
#if defined(GLOW_ON)
    float glow = sd - _GlowOffset * _ScaleRatioB * 0.5 * scale;
    float range = lerp(_GlowInner, _GlowOuter * _ScaleRatioB, step(0.0, glow)) * 0.5 * scale;
    glow = 1.0 - pow(saturate(abs(glow / (1.0 + range))), _GlowPower);
    color.rgb += _GlowColor.rgb * saturate(_GlowColor.a * glow * sqrt(min(1.0, range)) * 2.0);
#endif
    return color * input.color.a;
}
#endif

float4 TextFragment(TextVaryings input, out float depth : SV_Depth) : SV_Target
{
    UNITY_SETUP_INSTANCE_ID(input);
    UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);
    depth = OmniRadialResolveFragmentDepth(input.depthPositionOS, input.positionCS.z);
    OmniTextUnweight(input);
    return OmniTextColor(input);
}

#endif
