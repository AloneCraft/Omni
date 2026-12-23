Shader "Hidden/Omni/Verification/DepthDistribution"
{
    Properties { _Test("Compare", Float) = 4 }
    SubShader
    {
        HLSLINCLUDE
        #pragma target 4.5
        float4 Vert(uint id : SV_VertexID) : SV_POSITION
        {
            return float4(id == 1 ? 3 : -1, id == 2 ? 3 : -1, .5, 1);
        }
        ENDHLSL
        Pass
        {
            Cull Off ZWrite On ZTest [_Test]
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Common.hlsl"
            #include "Assets/Omni/Core/Runtime/Sharders/RadialDepthEncoding.hlsl"
            #include "Assets/Omni/Core/Runtime/Sharders/RadialWarp.hlsl"
            #include "DepthDistributionTable.hlsl"
            StructuredBuffer<float> _Gaps;
            int _Back, _Mode;
            float4 Frag(float4 pixel : SV_POSITION, out float depth : SV_Depth) : SV_Target
            {
                Plate p = _Rows[(uint)pixel.y];
                // One independent center ray per column. Same offset for both plates.
                precise float u = p.phase + _CameraPhase + (pixel.x / 1024.0f) * .000128f + _Back * _Gaps[(uint)pixel.y];
                precise float d = p.anchor.x * (1 + u);
                RadialMapSample mapped = RadialSampleRelativeExponent(float3(0,0,d),p.scale.x,0,p.scale.y);
                precise float z = RadialMapLog2ScaledDistance(mapped.log2Distance + p.scale.y);
                if (_Mode == 8) z = log2(1 + d * exp2(p.scale.x + p.scale.y));
                float4 v = p.projection;
                precise float raw = (v.x - v.y * z) / z;
                if (_Mode == 0)
                    depth = OmniRadialEncodeLinearEyeDepth(z, float4(v.z, v.w, v.w-v.z, rcp(v.w-v.z)));
                else if (_Mode == 1 || _Mode == 8)
                    depth = saturate(raw);
                else if (_Mode == 2)
                    depth = saturate((v.w-z)/(v.w-v.z));
                else if (_Mode == 16 || _Mode == 10)
                {
                    depth=CommonH2(p,u,_Mode==16);
                }
                else if (_Mode == 17)
                {
                    float n=p.tableOffset==0?.0005:.3;
                    float f=(p.scale.x+log2(p.anchor.x*(1+u)+p.scale.w)-log2(n))/(95-log2(n));
                    depth=max(1.0/16777215,1-f);
                }
                else if (_Mode == 15)
                    depth=asfloat(DirectBits(p,u));
                else if (_Mode == 13 || _Mode == 14)
                    depth=asfloat(SecantCode(p,u,256));
                else if (_Mode == 11 || _Mode == 12)
                    depth=asfloat(SecantCode(p,u,_Mode==11?1:16));
                else if (_Mode == 6 || _Mode == 7)
                {
                    float3 parameters;
                    depth = asfloat(TableCode(p,u,_Mode==7,parameters));
                }
                else
                {
                    // Keep the ~30-bit anchor out of float. |u| < .001 in the sweep.
                    // E uses ln(1 + u*d*M/(1 + d*M)). H uses ln(1+u) and a near correction.
                    if (_Mode == 9) u = (u - _CameraPhase)/(1 + _CameraPhase);
                    precise float x = _Mode == 4 ? u * p.anchor.w : u;
                    precise float delta = x * (1 + x * (-.5 + x / 3));
                    if (_Mode != 4) delta += p.anchor.w * u / (1 + u);
                    precise float local = p.anchor.y + p.anchor.z * delta;
                    uint code = p.code - (uint)floor(local + .5);
                    if (_Mode == 5) code = 0x3f800000u - (uint)round(p.scale.z + p.anchor.z * delta);
                    depth = asfloat(code);
                }
                return float4(1-_Back, _Back, z, raw);
            }
            ENDHLSL
        }
        Pass
        {
            Cull Off ZWrite Off ZTest Always
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Read
            #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Common.hlsl"
            #include "Assets/Omni/Core/Runtime/Sharders/RadialDepthEncoding.hlsl"
            #include "Assets/Omni/Core/Runtime/Sharders/RadialWarp.hlsl"
            #include "DepthDistributionTable.hlsl"
            int _Mode;
            Texture2D<float> _Depth;
            Texture2D<float4> _Color;
            float4 Read(float4 pixel : SV_POSITION) : SV_Target
            {
                int3 pos = int3(pixel.xy,0);
                float raw = _Depth.Load(pos);
                float3 c = _Color.Load(pos).rgb;
                if ((_Mode == 16 || _Mode == 10) && raw > 0)
                {
                    bool d24 = _Mode == 16;
                    int i = OmniH2Load(raw,d24);
                    Plate p = _Rows[pos.y];
                    float n = log2(p.tableOffset==0 ? .0005 : .3);
                    float k = d24 ? 16777214.0 : 1056964608.0;
                    float scaled = OmniH2LogScaledDistance(i,1,float4(n,(95-n)/k,p.scale.y,0));
                    float restored = RadialMapLog2ScaledDistance(scaled);
                    if (!(abs(restored-c.z) <= 0.00004) || abs(OmniH2Store(i,d24)-raw)>0.00000006)
                        c.xy = 0;
                }
                return float4(c, raw);
            }
            ENDHLSL
        }
        Pass
        {
            Name "ReadAttachment"
            Cull Off ZWrite Off ZTest Always
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment RawDepth
            Texture2D<float> _Depth;
            float RawDepth(float4 pixel : SV_POSITION) : SV_Target
            {
                return _Depth.Load(int3(pixel.xy,0));
            }
            ENDHLSL
        }
    }
}
