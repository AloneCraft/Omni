Shader "Hidden/Omni/DepthBoundaryProbe" {
SubShader {
 Cull Off
 HLSLINCLUDE
 struct V { float4 p:SV_POSITION; nointerpolation float z:TEXCOORD0; };
 V vert(uint id:SV_VertexID) {
    // Each column covers one pixel with constant depth. Keep clip w = 1.
    uint col=id/6, corner=id%6;
    float x=col+(corner==1 || corner==2 || corner==4 ? 1 : 0);
    float y=corner==2 || corner==4 || corner==5 ? 1 : 0;
    V o;
    o.z=(col/4096.0)/65535.0;
    o.p=float4(x/4096.0-1,y*2-1,o.z,1);
    return o;
 }
 float4 color(V i):SV_Target { return 0; }
 float writeDepth(V i):SV_Depth { return i.z; }
 V zero(uint id:SV_VertexID) { V o=vert(id); o.p.z=0; return o; }
 float4 white(V i):SV_Target { return 1; }
 ENDHLSL
 Pass {
  ZTest Always ZWrite On ColorMask 0
  HLSLPROGRAM
  #pragma target 4.5
  #pragma vertex vert
  #pragma fragment color
  ENDHLSL
 }
 Pass {
  ZTest Always ZWrite On ColorMask 0
  HLSLPROGRAM
  #pragma target 4.5
  #pragma vertex vert
  #pragma fragment writeDepth
  ENDHLSL
 }
 Pass {
  ZTest NotEqual ZWrite Off
  HLSLPROGRAM
  #pragma target 4.5
  #pragma vertex zero
  #pragma fragment white
  ENDHLSL
 }
}
}
