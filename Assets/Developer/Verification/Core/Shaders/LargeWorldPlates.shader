Shader "Hidden/Omni/Verification/LargeWorldPlates"
{
    Properties { _PlateId("Plate",Float)=0 }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "Queue"="Geometry" }
        HLSLINCLUDE
            #pragma target 4.5
            #pragma vertex Vert
            #pragma multi_compile_instancing
            #pragma multi_compile_local _ PLATE_TABLE PLATE_COMPUTE PLATE_LINEAR PLATE_ONE PLATE_SIXTEEN PLATE_REBASED PLATE_BITS PLATE_H2_24 PLATE_H2_32
            #pragma multi_compile_local _ PLATE_TILTED
            #include_with_pragmas "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DOTS.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Assets/Omni/Core/Runtime/Sharders/RadialWarp.hlsl"
            #include "Assets/Omni/Core/Runtime/Sharders/RadialDepthEncoding.hlsl"
            #include "DepthDistributionTable.hlsl"
            CBUFFER_START(UnityPerMaterial)
                float _PlateId;
            CBUFFER_END
            float4 _PlateDepthRow;
            int _PlateMask;
            struct Attributes { float3 positionOS:POSITION; float3 normalOS:NORMAL; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct Output { float4 pos:SV_POSITION; nointerpolation float front:TEXCOORD0; };
            // Evaluate X / (ray.x + slope*ray.z) around the rounded quotient.
            // Split both operands to retain the low product without native FP64.
            Plate DividePlane(Plate p,float divisor)
            {
                precise float q=p.anchor.x/divisor;
                precise float a=asfloat(asuint(q)&0xfffff000u);
                precise float b=asfloat(asuint(divisor)&0xfffff000u);
                precise float da=q-a, db=divisor-b;
                precise float residual=(((p.anchor.x-a*b)-a*db)-da*b)-da*db;
                precise float low=(residual+p.scale.w)/divisor;
                precise float m=q+low;
                p.anchor.x=m;
                p.scale.w=(q-m)+low;
                return p;
            }
            Output Vert(Attributes input)
            {
                UNITY_SETUP_INSTANCE_ID(input);
                Output o;
                float3 delta=TransformObjectToWorld(input.positionOS)-_WorldSpaceCameraPos;
                float3 mapped=RadialSampleRelativeExponent(delta,0,0,log2(1.0/3)).mappedRelative;
                float3 view=mul((float3x3)UNITY_MATRIX_V,mapped);
                o.pos=mul(UNITY_MATRIX_P,float4(view,1));
                o.pos.z=o.pos.w*.5;
                o.front=-input.normalOS.x;
                return o;
            }
            float4 Frag(Output input,out float depth:SV_Depth):SV_Target
            {
                uint id=(uint)_PlateId;
                if ((_PlateMask & (1<<id))==0 || input.front<.99) discard;
                float2 ndc=input.pos.xy/_ScaledScreenParams.xy*2-1;
                ndc.y=-ndc.y;
                float3 viewDir=float3(ndc.x/UNITY_MATRIX_P[0][0],ndc.y/UNITY_MATRIX_P[1][1],-1);
                precise float3 ray=mul(viewDir,(float3x3)UNITY_MATRIX_V);
                Plate p=_Rows[id];
                precise float divisor=ray.x;
                #if defined(PLATE_TILTED)
                    divisor+=p.projection.x*ray.z;
                #endif
                #if defined(PLATE_H2_32) || defined(PLATE_H2_24) || defined(PLATE_TABLE) || defined(PLATE_ONE) || defined(PLATE_SIXTEEN) || defined(PLATE_REBASED) || defined(PLATE_BITS)
                    p.scale.w -= _WorldSpaceCameraPos.x*(1.0/32768);
                    #if defined(PLATE_TILTED)
                        p=DividePlane(p,divisor);
                        divisor=1;
                    #endif
                    #if defined(PLATE_BITS)
                        depth=asfloat(DirectBits(p,(1-divisor)/divisor));
                    #elif defined(PLATE_ONE)
                        depth=asfloat(SecantCode(p,(1-divisor)/divisor,1));
                    #elif defined(PLATE_REBASED)
                        depth=asfloat(SecantCode(p,(1-divisor)/divisor,256));
                    #elif defined(PLATE_H2_24)
                        depth=CommonH2(p,(1-divisor)/divisor,true);
                    #elif defined(PLATE_H2_32)
                        depth=CommonH2(p,(1-divisor)/divisor,false);
                    #elif defined(PLATE_TABLE)
                        float3 parameters;
                        depth=asfloat(TableCode(p,(1-divisor)/divisor,false,parameters));
                    #else
                        depth=asfloat(SecantCode(p,(1-divisor)/divisor,16));
                    #endif
                #elif defined(PLATE_COMPUTE)
                    // Eye depth is plane X / ray.x. Restrict yaw so |u| < .001.
                    precise float u=(1-ray.x)/ray.x;
                    precise float delta=u*(1+u*(-.5+u/3)+p.anchor.w/(1+u));
                    int offset=(int)floor(p.anchor.y+p.anchor.z*delta+.5);
                    depth=asfloat((uint)((int)p.code-offset));
                #else
                    precise float t=((p.anchor.x-_WorldSpaceCameraPos.x*(1.0/32768))+p.scale.w)*32768/divisor;
                    precise float3 hit=ray*t;
                    RadialMapSample mapped=RadialSampleRelativeExponent(hit,0,0,log2(1.0/3));
                    precise float radius=RadialMapLog2ScaledDistance(mapped.log2Distance+log2(1.0/3));
                    precise float3 view=mul((float3x3)UNITY_MATRIX_V,normalize(ray)*radius);
                    precise float z=-view.z;
                    #if defined(PLATE_LINEAR)
                        float n=_PlateDepthRow.z,f=_PlateDepthRow.w;
                        depth=OmniRadialEncodeLinearEyeDepth(z,float4(n,f,f-n,rcp(f-n)));
                    #else
                        depth=OmniRadialEncodeProjectedDepth(float4(0,0,_PlateDepthRow.x-_PlateDepthRow.y*z,z));
                    #endif
                #endif
                return id==0 ? float4(1,0,0,1) : float4(0,0,1,1);
            }
            float4 Normals(Output input,out float depth:SV_Depth):SV_Target
            {
                Frag(input,depth);
                return float4(-1,0,0,0);
            }
        ENDHLSL
        Pass
        {
            Tags { "LightMode"="UniversalForwardOnly" }
            ZWrite On ZTest LEqual Cull Back
            HLSLPROGRAM
            #pragma fragment Frag
            ENDHLSL
        }
        Pass
        {
            Tags { "LightMode"="DepthOnly" }
            ColorMask 0 ZWrite On ZTest LEqual Cull Back
            HLSLPROGRAM
            #pragma fragment Frag
            ENDHLSL
        }
        Pass
        {
            Tags { "LightMode"="DepthNormalsOnly" }
            ZWrite On ZTest LEqual Cull Back
            HLSLPROGRAM
            #pragma fragment Normals
            ENDHLSL
        }
    }
}
