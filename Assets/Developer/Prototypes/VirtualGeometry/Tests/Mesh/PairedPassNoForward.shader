Shader "Hidden/Omni/Tests/PairedPassNoForward" { SubShader {
Pass { Name "VirtualGeometryDepthOnly" HLSLPROGRAM
 #pragma vertex vert
 #pragma fragment frag
 float4 vert(float4 p:POSITION):SV_POSITION{return p;}
 float4 frag():SV_Target{return 1;}
 ENDHLSL
 }
Pass { Name "VirtualGeometryDepthNormals" HLSLPROGRAM
 #pragma vertex vert
 #pragma fragment frag
 float4 vert(float4 p:POSITION):SV_POSITION{return p;}
 float4 frag():SV_Target{return 1;}
 ENDHLSL
 }
} }
