using System;
using UnityEngine;

namespace Omni.CosmicScale{
    /// <summary>
    /// 体積（星雲・銀河・宇宙の網）とブラックホールの円盤が使う、周期的な3次元ノイズのテクスチャ（global の _CosmicNoise3D）。
    /// 起動時に C# で決定論的に作り、資産としては保存しません（配布物の容量を増やさず、どの環境でも同じ模様）。
    /// 光線の積分の中で毎回ハッシュからノイズを計算すると 1080p の全画面で 100ms を超えたため、ハードウェアの3次元補間とミップマップで
    /// 置き換えます（ミップマップは画素の大きさに合わせた帯域制限も兼ねます）。
    /// チャンネル: R = 勾配ノイズ、G = 別のシードの勾配ノイズ、B = Worley の最近距離 F1、A = F2 − F1（細胞の壁）。
    /// テクスチャの1周期は <see cref="Period"/> 格子（1格子 = シェーダーの座標の 1）で、シェーダーは座標 × (1 / Period) で標本化します。
    /// </summary>
    public static class CosmicNoiseVolume{
        public const int Size=64,Period=8;
        private static readonly int TextureId=Shader.PropertyToID("_CosmicNoise3D");
        private static Texture3D s_Texture;

        /// <summary>テクスチャを（無ければ作って）global に設定します。Play 中と、Scene Builder が Edit モードの見た目を整えるときに呼びます。</summary>
        public static void EnsureGlobal(){
            if(s_Texture==null){s_Texture=Create();}
            Shader.SetGlobalTexture(TextureId,s_Texture);
        }

        public static Texture3D Create(){
            var texture=new Texture3D(Size,Size,Size,TextureFormat.RGBAHalf,true){name="CosmicNoise3D",wrapMode=TextureWrapMode.Repeat,filterMode=FilterMode.Trilinear,anisoLevel=0,hideFlags=HideFlags.DontSave};
            var data=new ushort[Size*Size*Size*4];
            float scale=(float)Period/Size;
            for(int z=0;z<Size;z++){
                for(int y=0;y<Size;y++){
                    for(int x=0;x<Size;x++){
                        float px=x*scale,py=y*scale,pz=z*scale;
                        float n0=Gradient(px,py,pz,0),n1=Gradient(px,py,pz,1);
                        Worley(px,py,pz,out float f1,out float f2);
                        int i=((z*Size+y)*Size+x)*4;
                        data[i]=Mathf.FloatToHalf(n0*0.5f+0.5f);
                        data[i+1]=Mathf.FloatToHalf(n1*0.5f+0.5f);
                        data[i+2]=Mathf.FloatToHalf(f1);
                        data[i+3]=Mathf.FloatToHalf(f2-f1);
                    }
                }
            }
            texture.SetPixelData(data,0);
            texture.Apply(true,true);
            return texture;
        }

        private static uint Hash(int x,int y,int z,int seed){
            unchecked{
                uint h=(uint)x*0x8da6b343u^(uint)y*0xd8163841u^(uint)z*0xcb1ab31fu^(uint)seed*0x165667b1u;
                h^=h>>13;h*=0x85ebca6bu;h^=h>>16;h*=0xc2b2ae35u;h^=h>>16;
                return h;
            }
        }
        private static float Unit(uint h)=>(h&0xFFFFFF)/16777216f;
        private static int Wrap(int v)=>((v%Period)+Period)%Period;

        private static void GradientAt(int x,int y,int z,int seed,out float gx,out float gy,out float gz){
            x=Wrap(x);y=Wrap(y);z=Wrap(z);
            gx=Unit(Hash(x,y,z,seed*3))*2-1;gy=Unit(Hash(x,y,z,seed*3+1))*2-1;gz=Unit(Hash(x,y,z,seed*3+2))*2-1;
        }
        private static float Quintic(float t)=>t*t*t*(t*(t*6-15)+10);

        /// <summary>周期 Period の勾配ノイズ（−1..1 程度）。</summary>
        private static float Gradient(float px,float py,float pz,int seed){
            int ix=(int)Math.Floor(px),iy=(int)Math.Floor(py),iz=(int)Math.Floor(pz);
            float fx=px-ix,fy=py-iy,fz=pz-iz;
            float u=Quintic(fx),v=Quintic(fy),w=Quintic(fz);
            float Corner(int dx,int dy,int dz){GradientAt(ix+dx,iy+dy,iz+dz,seed,out float gx,out float gy,out float gz);return gx*(fx-dx)+gy*(fy-dy)+gz*(fz-dz);}
            float x00=Lerp(Corner(0,0,0),Corner(1,0,0),u),x10=Lerp(Corner(0,1,0),Corner(1,1,0),u);
            float x01=Lerp(Corner(0,0,1),Corner(1,0,1),u),x11=Lerp(Corner(0,1,1),Corner(1,1,1),u);
            return Mathf.Clamp(Lerp(Lerp(x00,x10,v),Lerp(x01,x11,v),w)*1.6f,-1,1);
        }
        private static float Lerp(float a,float b,float t)=>a+(b-a)*t;

        /// <summary>周期 Period の Worley（1格子に1点）。</summary>
        private static void Worley(float px,float py,float pz,out float f1,out float f2){
            int ix=(int)Math.Floor(px),iy=(int)Math.Floor(py),iz=(int)Math.Floor(pz);
            f1=8;f2=8;
            for(int dz=-1;dz<=1;dz++){
                for(int dy=-1;dy<=1;dy++){
                    for(int dx=-1;dx<=1;dx++){
                        int cx=ix+dx,cy=iy+dy,cz=iz+dz;
                        int wx=Wrap(cx),wy=Wrap(cy),wz=Wrap(cz);
                        float jx=0.1f+0.8f*Unit(Hash(wx,wy,wz,101)),jy=0.1f+0.8f*Unit(Hash(wx,wy,wz,102)),jz=0.1f+0.8f*Unit(Hash(wx,wy,wz,103));
                        float ddx=cx+jx-px,ddy=cy+jy-py,ddz=cz+jz-pz;
                        float d=(float)Math.Sqrt(ddx*ddx+ddy*ddy+ddz*ddz);
                        if(d<f1){f2=f1;f1=d;}else if(d<f2){f2=d;}
                    }
                }
            }
            f1=Mathf.Min(f1,1.5f);f2=Mathf.Min(f2,1.5f);
        }
    }
}
