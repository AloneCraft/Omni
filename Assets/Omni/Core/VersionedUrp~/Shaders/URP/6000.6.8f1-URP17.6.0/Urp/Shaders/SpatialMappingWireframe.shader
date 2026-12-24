// Shader "Universal Render Pipeline/VR/SpatialMapping/Wireframe" // Removed in Omni 0.1.0: Give the converted copy a shader name distinct from the original.
Shader "Omni/Radial/com.unity.render-pipelines.universal/Shaders/SpatialMappingWireframe" // Added in Omni 0.1.0: Give the converted copy a shader name distinct from the original.
{
    Properties
    {
        _WireThickness ("Wire Thickness", RANGE(0, 800)) = 100
    
        [HideInInspector] _RadialGlobal_EyeRelative("_RadialGlobal_EyeRelative", Vector) = (0, 0, 0, 0) // Added in Omni 0.1.0: Expose the converted shader's radial material properties.
        [HideInInspector] _RadialGlobal_EyeRelativeExponent("_RadialGlobal_EyeRelativeExponent", Float) = 0 // Added in Omni 0.1.0: Expose the converted shader's radial material properties.
        [HideInInspector] _RadialGlobal_ViewRow0("_RadialGlobal_ViewRow0", Vector) = (1, 0, 0, 0) // Added in Omni 0.1.0: Expose the converted shader's radial material properties.
        [HideInInspector] _RadialGlobal_ViewRow1("_RadialGlobal_ViewRow1", Vector) = (0, 1, 0, 0) // Added in Omni 0.1.0: Expose the converted shader's radial material properties.
        [HideInInspector] _RadialGlobal_ViewRow2("_RadialGlobal_ViewRow2", Vector) = (0, 0, -1, 0) // Added in Omni 0.1.0: Expose the converted shader's radial material properties.
        [HideInInspector] _RadialGlobal_RadialScale("_RadialGlobal_RadialScale", Float) = 1 // Added in Omni 0.1.0: Expose the converted shader's radial material properties.
        [HideInInspector] _RadialGlobal_Mode("_RadialGlobal_Mode", Float) = 2 // Added in Omni 0.1.0: Expose the converted shader's radial material properties.
        [HideInInspector] _RadialGlobal_LinearRadius("_RadialGlobal_LinearRadius", Float) = 10 // Added in Omni 0.1.0: Expose the converted shader's radial material properties.
        [HideInInspector] _RadialGlobal_Log2ViewScale("_RadialGlobal_Log2ViewScale", Float) = 0 // Added in Omni 0.1.0: Expose the converted shader's radial material properties.
        [HideInInspector] _RadialGlobal_UseRadialTransform("_RadialGlobal_UseRadialTransform", Float) = 0 // Added in Omni 0.1.0: Expose the converted shader's radial material properties.
        [HideInInspector] _RadialGlobal_RadialTransformRelative("_RadialGlobal_RadialTransformRelative", Vector) = (0, 0, 0, 0) // Added in Omni 0.1.0: Expose the converted shader's radial material properties.
        [HideInInspector] _RadialGlobal_RadialTransformExponents("_RadialGlobal_RadialTransformExponents", Vector) = (0, 0, 0, 0) // Added in Omni 0.1.0: Expose the converted shader's radial material properties.
        [HideInInspector] _RadialGlobal_RadialTransformBasisRow0("_RadialGlobal_RadialTransformBasisRow0", Vector) = (1, 0, 0, 0) // Added in Omni 0.1.0: Expose the converted shader's radial material properties.
        [HideInInspector] _RadialGlobal_RadialTransformBasisRow1("_RadialGlobal_RadialTransformBasisRow1", Vector) = (0, 1, 0, 0) // Added in Omni 0.1.0: Expose the converted shader's radial material properties.
        [HideInInspector] _RadialGlobal_RadialTransformBasisRow2("_RadialGlobal_RadialTransformBasisRow2", Vector) = (0, 0, 1, 0) // Added in Omni 0.1.0: Expose the converted shader's radial material properties.
        [HideInInspector] _RadialGlobal_RadialTransformNormalRow0("_RadialGlobal_RadialTransformNormalRow0", Vector) = (1, 0, 0, 0) // Added in Omni 0.1.0: Expose the converted shader's radial material properties.
        [HideInInspector] _RadialGlobal_RadialTransformNormalRow1("_RadialGlobal_RadialTransformNormalRow1", Vector) = (0, 1, 0, 0) // Added in Omni 0.1.0: Expose the converted shader's radial material properties.
        [HideInInspector] _RadialGlobal_RadialTransformNormalRow2("_RadialGlobal_RadialTransformNormalRow2", Vector) = (0, 0, 1, 0) // Added in Omni 0.1.0: Expose the converted shader's radial material properties.
        [HideInInspector] _RadialGlobal_UseRigidAnchor("_RadialGlobal_UseRigidAnchor", Float) = 0 // Added in Omni 0.1.0: Expose the converted shader's radial material properties.
        [HideInInspector] _RadialGlobal_LabelVisible("_RadialGlobal_LabelVisible", Float) = 1 // Added in Omni 0.1.0: Expose the converted shader's radial material properties.
    }
    SubShader
    {
        // Tags {"RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline" } // Removed in Omni 0.1.0: Select the render pipeline and tags of the converted SubShader.
        Tags {"RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline"  "OmniRadial" = "True" } // Added in Omni 0.1.0: Select the render pipeline and tags of the converted SubShader.
        LOD 100

        Pass
        {
            Name "Spatial Mapping Wireframe"

            // Wireframe shader based on the the following
            // http://developer.download.nvidia.com/SDK/10/direct3d/Source/SolidWireframe/Doc/SolidWireframe.pdf

            HLSLPROGRAM
            #pragma require geometry

            #pragma vertex vert
            #pragma geometry geom
            #pragma fragment frag
            #pragma target 4.5 // Added in Omni 0.1.0: Keep spatial mapping operations in physical coordinates.

            // -------------------------------------
            // Unity defined keywords
            #pragma multi_compile_instancing

            // #include "UnlitInput.hlsl" // Removed in Omni 0.1.0: Resolve includes from the converted asset's location.
            #include "Packages/com.unity.render-pipelines.universal/Shaders/UnlitInput.hlsl" // Added in Omni 0.1.0: Resolve includes from the converted asset's location.
#define OMNI_RADIAL_EXPECT_ACTIVE 1 // Added in Omni 0.1.0: Apply radial projection at the vertex transform boundary.
#include "Packages/com.omni.rendering/Runtime/Sharders/RadialVertexInject.hlsl" // Added in Omni 0.1.0: Apply radial projection at the vertex transform boundary.

            float _WireThickness;

            struct Attributes
            {
                float4 positionOS       : POSITION;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct v2g
            {
                float4 projectionSpaceVertex : SV_POSITION;
                // float4 worldSpacePosition : TEXCOORD1; // Removed in Omni 0.1.0: Keep spatial mapping operations in physical coordinates.
                float4 omniDepthPositionOS : TEXCOORD2; // Added in Omni 0.1.0: Keep spatial mapping operations in physical coordinates.
                UNITY_VERTEX_OUTPUT_STEREO
            };

            v2g vert(Attributes input)
            {
                v2g output = (v2g)0;

                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);

                VertexPositionInputs vertexInput = GetVertexPositionInputs(input.positionOS.xyz);
                output.projectionSpaceVertex = vertexInput.positionCS;
                // output.worldSpacePosition = mul(UNITY_MATRIX_M, input.positionOS); // Removed in Omni 0.1.0: Keep spatial mapping operations in physical coordinates.
                output.omniDepthPositionOS = // Added in Omni 0.1.0: Keep spatial mapping operations in physical coordinates.
                    OmniRadialInvariantDepthPosition(input.positionOS.xyz); // Added in Omni 0.1.0: Keep spatial mapping operations in physical coordinates.

                return output;
            }

            struct g2f
            {
                float4 projectionSpaceVertex : SV_POSITION;
                // float4 worldSpacePosition : TEXCOORD0; // Removed in Omni 0.1.0: Keep spatial mapping operations in physical coordinates.
                float4 dist : TEXCOORD1;
                float4 omniDepthPositionOS : TEXCOORD2; // Added in Omni 0.1.0: Keep spatial mapping operations in physical coordinates.
                UNITY_VERTEX_OUTPUT_STEREO
            };

            [maxvertexcount(3)]
            void geom(triangle v2g i[3], inout TriangleStream<g2f> triangleStream)
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i[0]);

                float2 p0 = i[0].projectionSpaceVertex.xy / i[0].projectionSpaceVertex.w;
                float2 p1 = i[1].projectionSpaceVertex.xy / i[1].projectionSpaceVertex.w;
                float2 p2 = i[2].projectionSpaceVertex.xy / i[2].projectionSpaceVertex.w;

                float2 edge0 = p2 - p1;
                float2 edge1 = p2 - p0;
                float2 edge2 = p1 - p0;

                // To find the distance to the opposite edge, we take the
                // formula for finding the area of a triangle Area = Base/2 * Height,
                // and solve for the Height = (Area * 2)/Base.
                // We can get the area of a triangle by taking its cross product
                // divided by 2.  However we can avoid dividing our area/base by 2
                // since our cross product will already be double our area.
                float area = abs(edge1.x * edge2.y - edge1.y * edge2.x);
                float wireThickness = 800 - _WireThickness;

                g2f o;
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                // o.worldSpacePosition = i[0].worldSpacePosition; // Removed in Omni 0.1.0: Keep spatial mapping operations in physical coordinates.
                o.omniDepthPositionOS = i[0].omniDepthPositionOS; // Added in Omni 0.1.0: Keep spatial mapping operations in physical coordinates.
                o.projectionSpaceVertex = i[0].projectionSpaceVertex;
                // o.dist.xyz = float3( (area / length(edge0)), 0.0, 0.0) * o.projectionSpaceVertex.w * wireThickness; // Removed in Omni 0.1.0: Keep spatial mapping operations in physical coordinates.
                // o.dist.w = 1.0 / o.projectionSpaceVertex.w; // Removed in Omni 0.1.0: Keep spatial mapping operations in physical coordinates.
                float physicalW0 = o.projectionSpaceVertex.w / max(o.omniDepthPositionOS.w, 1.0e-30f); // Added in Omni 0.1.0: Keep spatial mapping operations in physical coordinates.
                o.dist = float4(float3( (area / length(edge0)), 0.0, 0.0) * physicalW0 * wireThickness, rcp(physicalW0)) // Added in Omni 0.1.0: Keep spatial mapping operations in physical coordinates.
                    * o.omniDepthPositionOS.w;
                triangleStream.Append(o);

                // o.worldSpacePosition = i[1].worldSpacePosition; // Removed in Omni 0.1.0: Keep spatial mapping operations in physical coordinates.
                o.omniDepthPositionOS = i[1].omniDepthPositionOS; // Added in Omni 0.1.0: Keep spatial mapping operations in physical coordinates.
                o.projectionSpaceVertex = i[1].projectionSpaceVertex;
                // o.dist.xyz = float3(0.0, (area / length(edge1)), 0.0) * o.projectionSpaceVertex.w * wireThickness; // Removed in Omni 0.1.0: Keep spatial mapping operations in physical coordinates.
                // o.dist.w = 1.0 / o.projectionSpaceVertex.w; // Removed in Omni 0.1.0: Keep spatial mapping operations in physical coordinates.
                float physicalW1 = o.projectionSpaceVertex.w / max(o.omniDepthPositionOS.w, 1.0e-30f); // Added in Omni 0.1.0: Keep spatial mapping operations in physical coordinates.
                o.dist = float4(float3(0.0, (area / length(edge1)), 0.0) * physicalW1 * wireThickness, rcp(physicalW1)) // Added in Omni 0.1.0: Keep spatial mapping operations in physical coordinates.
                    * o.omniDepthPositionOS.w;
                triangleStream.Append(o);

                // o.worldSpacePosition = i[2].worldSpacePosition; // Removed in Omni 0.1.0: Keep spatial mapping operations in physical coordinates.
                o.omniDepthPositionOS = i[2].omniDepthPositionOS; // Added in Omni 0.1.0: Keep spatial mapping operations in physical coordinates.
                o.projectionSpaceVertex = i[2].projectionSpaceVertex;
                // o.dist.xyz = float3(0.0, 0.0, (area / length(edge2))) * o.projectionSpaceVertex.w * wireThickness; // Removed in Omni 0.1.0: Keep spatial mapping operations in physical coordinates.
                // o.dist.w = 1.0 / o.projectionSpaceVertex.w; // Removed in Omni 0.1.0: Keep spatial mapping operations in physical coordinates.
                float physicalW2 = o.projectionSpaceVertex.w / max(o.omniDepthPositionOS.w, 1.0e-30f); // Added in Omni 0.1.0: Keep spatial mapping operations in physical coordinates.
                o.dist = float4(float3(0.0, 0.0, (area / length(edge2))) * physicalW2 * wireThickness, rcp(physicalW2)) // Added in Omni 0.1.0: Keep spatial mapping operations in physical coordinates.
                    * o.omniDepthPositionOS.w;
                triangleStream.Append(o);
            }

            // half4 frag(g2f i) : SV_Target // Removed in Omni 0.1.0: Keep spatial mapping operations in physical coordinates.
            half4 frag( // Added in Omni 0.1.0: Keep spatial mapping operations in physical coordinates.
                g2f i, out float outputDepth : SV_Depth) : SV_Target // Added in Omni 0.1.0: Keep spatial mapping operations in physical coordinates.
            {
                outputDepth = OmniRadialResolveFragmentDepth( // Added in Omni 0.1.0: Keep spatial mapping operations in physical coordinates.
                    i.omniDepthPositionOS, i.projectionSpaceVertex.z); // Added in Omni 0.1.0: Keep spatial mapping operations in physical coordinates.
                i.dist /= max(i.omniDepthPositionOS.w, 1.0e-30f); // Added in Omni 0.1.0: Keep spatial mapping operations in physical coordinates.
                float minDistanceToEdge = min(i.dist[0], min(i.dist[1], i.dist[2])) * i.dist[3];

                // Early out if we know we are not on a line segment.
                if(minDistanceToEdge > 0.9)
                {
                    return half4(0,0,0,0);
                }

                // Smooth our line out
                float t = exp2(-2 * minDistanceToEdge * minDistanceToEdge);

                const half4 colors[11] = {
                        half4(1.0, 1.0, 1.0, 1.0),  // White
                        half4(1.0, 0.0, 0.0, 1.0),  // Red
                        half4(0.0, 1.0, 0.0, 1.0),  // Green
                        half4(0.0, 0.0, 1.0, 1.0),  // Blue
                        half4(1.0, 1.0, 0.0, 1.0),  // Yellow
                        half4(0.0, 1.0, 1.0, 1.0),  // Cyan/Aqua
                        half4(1.0, 0.0, 1.0, 1.0),  // Magenta
                        half4(0.5, 0.0, 0.0, 1.0),  // Maroon
                        half4(0.0, 0.5, 0.5, 1.0),  // Teal
                        half4(1.0, 0.65, 0.0, 1.0), // Orange
                        half4(1.0, 1.0, 1.0, 1.0)   // White
                    };

                // float cameraToVertexDistance = length(_WorldSpaceCameraPos - i.worldSpacePosition.xyz); // Removed in Omni 0.1.0: Keep spatial mapping operations in physical coordinates.
                float3 physicalPositionWS = OmniRadialReconstructPhysicalWorldPosition(i.omniDepthPositionOS); // Added in Omni 0.1.0: Keep spatial mapping operations in physical coordinates.
                float cameraToVertexDistance = length(_WorldSpaceCameraPos - physicalPositionWS); // Added in Omni 0.1.0: Keep spatial mapping operations in physical coordinates.
                int index = clamp(floor(cameraToVertexDistance), 0, 10);
                half4 wireColor = colors[index];

                half4 finalColor = lerp(float4(0,0,0,1), wireColor, t);
                finalColor.a = t;

                return finalColor;
            }
            ENDHLSL
        }

        Pass // Added in Omni 0.1.0: Pick the geometry at its rendered position in the Scene View.
        { // Added in Omni 0.1.0: Pick the geometry at its rendered position in the Scene View.
            Name "ScenePickingPass" // Added in Omni 0.1.0: Pick the geometry at its rendered position in the Scene View.
            Tags { "LightMode" = "Picking" } // Added in Omni 0.1.0: Pick the geometry at its rendered position in the Scene View.
            ZWrite On // Added in Omni 0.1.0: Pick the geometry at its rendered position in the Scene View.
            ZTest LEqual // Added in Omni 0.1.0: Pick the geometry at its rendered position in the Scene View.
            Cull Off // Added in Omni 0.1.0: Pick the geometry at its rendered position in the Scene View.

            HLSLPROGRAM // Added in Omni 0.1.0: Pick the geometry at its rendered position in the Scene View.
            #if UNITY_PLATFORM_ANDROID || (UNITY_PLATFORM_WEBGL && !SHADER_API_WEBGPU) || UNITY_PLATFORM_UWP // Added in Omni 0.1.0: Pick the geometry at its rendered position in the Scene View.
                #pragma target 3.5 // Added in Omni 0.1.0: Pick the geometry at its rendered position in the Scene View.
            #else // Added in Omni 0.1.0: Pick the geometry at its rendered position in the Scene View.
                #pragma target 4.5 // Added in Omni 0.1.0: Pick the geometry at its rendered position in the Scene View.
            #endif // Added in Omni 0.1.0: Pick the geometry at its rendered position in the Scene View.
            #include_with_pragmas "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DOTS.hlsl" // Added in Omni 0.1.0: Pick the geometry at its rendered position in the Scene View.
            #pragma vertex OmniPickingVert // Added in Omni 0.1.0: Pick the geometry at its rendered position in the Scene View.
            #pragma fragment OmniPickingPickFrag // Added in Omni 0.1.0: Pick the geometry at its rendered position in the Scene View.
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl" // Added in Omni 0.1.0: Pick the geometry at its rendered position in the Scene View.
            #include "Packages/com.omni.rendering/Runtime/Sharders/RadialInject.hlsl" // Added in Omni 0.1.0: Pick the geometry at its rendered position in the Scene View.
            #include "Packages/com.omni.rendering/Runtime/Sharders/RadialPickingPass.hlsl" // Added in Omni 0.1.0: Pick the geometry at its rendered position in the Scene View.
            ENDHLSL // Added in Omni 0.1.0: Pick the geometry at its rendered position in the Scene View.
        } // Added in Omni 0.1.0: Pick the geometry at its rendered position in the Scene View.

        Pass // Added in Omni 0.1.0: Pick the geometry at its rendered position in the Scene View.
        { // Added in Omni 0.1.0: Pick the geometry at its rendered position in the Scene View.
            Name "SceneSelectionPass" // Added in Omni 0.1.0: Pick the geometry at its rendered position in the Scene View.
            Tags { "LightMode" = "SceneSelectionPass" } // Added in Omni 0.1.0: Pick the geometry at its rendered position in the Scene View.
            ZWrite On // Added in Omni 0.1.0: Pick the geometry at its rendered position in the Scene View.
            ZTest LEqual // Added in Omni 0.1.0: Pick the geometry at its rendered position in the Scene View.
            Cull Off // Added in Omni 0.1.0: Pick the geometry at its rendered position in the Scene View.

            HLSLPROGRAM // Added in Omni 0.1.0: Pick the geometry at its rendered position in the Scene View.
            #if UNITY_PLATFORM_ANDROID || (UNITY_PLATFORM_WEBGL && !SHADER_API_WEBGPU) || UNITY_PLATFORM_UWP // Added in Omni 0.1.0: Pick the geometry at its rendered position in the Scene View.
                #pragma target 3.5 // Added in Omni 0.1.0: Pick the geometry at its rendered position in the Scene View.
            #else // Added in Omni 0.1.0: Pick the geometry at its rendered position in the Scene View.
                #pragma target 4.5 // Added in Omni 0.1.0: Pick the geometry at its rendered position in the Scene View.
            #endif // Added in Omni 0.1.0: Pick the geometry at its rendered position in the Scene View.
            #include_with_pragmas "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DOTS.hlsl" // Added in Omni 0.1.0: Pick the geometry at its rendered position in the Scene View.
            #pragma vertex OmniPickingVert // Added in Omni 0.1.0: Pick the geometry at its rendered position in the Scene View.
            #pragma fragment OmniPickingSelectionFrag // Added in Omni 0.1.0: Pick the geometry at its rendered position in the Scene View.
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl" // Added in Omni 0.1.0: Pick the geometry at its rendered position in the Scene View.
            #include "Packages/com.omni.rendering/Runtime/Sharders/RadialInject.hlsl" // Added in Omni 0.1.0: Pick the geometry at its rendered position in the Scene View.
            #include "Packages/com.omni.rendering/Runtime/Sharders/RadialPickingPass.hlsl" // Added in Omni 0.1.0: Pick the geometry at its rendered position in the Scene View.
            ENDHLSL // Added in Omni 0.1.0: Pick the geometry at its rendered position in the Scene View.
        } // Added in Omni 0.1.0: Pick the geometry at its rendered position in the Scene View.
    }

    FallBack "Hidden/Universal Render Pipeline/FallbackError"
}
