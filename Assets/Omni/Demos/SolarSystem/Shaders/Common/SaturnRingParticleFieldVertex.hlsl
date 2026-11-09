// SolarSystem中距離2D粒。CPUと同じ周期fieldをcamera相対メートルで復元する。
        uint RingNext(inout uint state){state^=state<<13;state^=state>>17;state^=state<<5;return state;}
        float RingUnit(inout uint state){return (RingNext(state)>>8)*(1.0/16777216.0);}
        Varyings RingFieldVertex(uint vertexID:SV_VertexID,uint blockID:SV_InstanceID){
            uint particle=vertexID/6,tile=particle/2,slot=particle&1,tx=tile%32,tz=tile/32;
            float4 block=_RingFieldBlocks[blockID];
            uint state=1+((uint(block.z)+tx)%16)*193+((uint(block.w)+tz)%16)*977+slot*7919;
            RingNext(state);RingNext(state);
            float x=block.x+tx*16+RingUnit(state)*16;
            float z=block.y+tz*16+RingUnit(state)*16;
            float radius=.35+RingUnit(state)*2.65;
            float y=(RingUnit(state)*2-1)*2-_RingFieldEye.y;uint stableSeed=RingNext(state);
            float radial=length(_RingFieldEye.xz+float2(x,z));
            float density=radial<74658000||radial>136780000?0:radial<92000000?.3:radial<117580000?1:radial<122170000?.025:.65;
            density*=.8+.2*sin(radial/15000);radius*=sqrt(max(0,density)*max(.01,_SaturnShapeAreas[stableSeed%8]));
            float distance=max(length(float3(x,y,z)),.001);
            float pixels=2*radius*_RingFieldEye.w/distance;
            float window=smoothstep(0,1,(_RingFieldWindow.y-distance)/128);
            float resolved=smoothstep(.3,1.5,pixels);
            float coverage=resolved*(1-window);
            if(coverage<=0){Varyings empty=(Varyings)0;empty.positionCS=float4(2,2,1,1);return empty;}
            const float2 corners[6]={float2(-.5,-.5),float2(.5,.5),float2(.5,-.5),float2(-.5,-.5),float2(-.5,.5),float2(.5,.5)};
            Attributes input=(Attributes)0;input.positionOS=float4(corners[vertexID%6],0,1);
            // CPUは[0,resolved*window]、GPUは残りのBayer区間を受け持つ。
            input.seed=float2(stableSeed&65535,stableSeed>>16);input.grain=float4(x,y,z,radius*2);input.coverage=float2(resolved*window,resolved);return MinorVertex(input);
        }
