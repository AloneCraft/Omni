using System;
using UnityEngine;

namespace Omni.EarthToMoon2.Editor{
    /// <summary>
    /// 体積雲(島の近くの立体的な積雲)の3Dノイズです。64^3の周期的(タイル可能)なテクスチャで、
    /// Rは低周波のPerlin-Worley(雲の塊の形)、G/B/Aは周期8・16・32セルのWorley(形の侵食と細部)です(Schneider 2015 の構成)。
    /// 乱数は座標だけから決まる決定論的なハッシュで、生成のたびに同じ値になります。
    /// </summary>
    internal static class EarthToMoon2CloudNoise{
        public const int Size=64;
        /// <summary>生成規則の版です。規則を変えたら上げます(資産名に入り、違えば作り直します)。</summary>
        public const string Version="CloudNoise64-v1";

        private static uint Hash(int x,int y,int z,uint seed){
            uint h=unchecked((uint)x*73856093u^(uint)y*19349663u^(uint)z*83492791u^seed*2654435761u);
            h^=h>>13;h=unchecked(h*0x5bd1e995u);h^=h>>15;h=unchecked(h*0x27d4eb2du);h^=h>>16;
            return h;
        }
        private static float Unit(uint h){return (h&0x00FFFFFFu)/16777216f;}
        private static int Wrap(int v,int period){return ((v%period)+period)%period;}

        /// <summary>周期cells(0〜1の座標をcells個のセルに分ける)の反転Worley(特徴点の近くで1)です。</summary>
        public static float Worley(float x,float y,float z,int cells,uint seed){
            float sx=x*cells,sy=y*cells,sz=z*cells;
            int ix=Mathf.FloorToInt(sx),iy=Mathf.FloorToInt(sy),iz=Mathf.FloorToInt(sz);
            float best=9;
            for(int dz=-1;dz<=1;dz++){
                for(int dy=-1;dy<=1;dy++){
                    for(int dx=-1;dx<=1;dx++){
                        int cx=ix+dx,cy=iy+dy,cz=iz+dz;
                        int wx=Wrap(cx,cells),wy=Wrap(cy,cells),wz=Wrap(cz,cells);
                        float fx=cx+Unit(Hash(wx,wy,wz,seed)),fy=cy+Unit(Hash(wx,wy,wz,seed+1)),fz=cz+Unit(Hash(wx,wy,wz,seed+2));
                        float ex=fx-sx,ey=fy-sy,ez=fz-sz;
                        best=Mathf.Min(best,ex*ex+ey*ey+ez*ez);
                    }
                }
            }
            return 1-Mathf.Clamp01(Mathf.Sqrt(best));
        }

        /// <summary>周期periodの勾配ノイズ(おおむね-1〜1)です。</summary>
        public static float Perlin(float x,float y,float z,int period,uint seed){
            float sx=x*period,sy=y*period,sz=z*period;
            int ix=Mathf.FloorToInt(sx),iy=Mathf.FloorToInt(sy),iz=Mathf.FloorToInt(sz);
            float fx=sx-ix,fy=sy-iy,fz=sz-iz;
            float Fade(float t){return t*t*t*(t*(t*6-15)+10);}
            float Corner(int dx,int dy,int dz){
                uint h=Hash(Wrap(ix+dx,period),Wrap(iy+dy,period),Wrap(iz+dz,period),seed);
                // 12方向の勾配(立方体の辺の中点)から選びます。
                int g=(int)(h%12u);
                float gx=0,gy=0,gz=0;
                if(g<4){gx=(g&1)*2-1;gy=((g>>1)&1)*2-1;}
                else if(g<8){gx=(g&1)*2-1;gz=((g>>1)&1)*2-1;}
                else{gy=(g&1)*2-1;gz=((g>>1)&1)*2-1;}
                return gx*(fx-dx)+gy*(fy-dy)+gz*(fz-dz);
            }
            float u=Fade(fx),v=Fade(fy),w=Fade(fz);
            float x0=Mathf.Lerp(Mathf.Lerp(Corner(0,0,0),Corner(1,0,0),u),Mathf.Lerp(Corner(0,1,0),Corner(1,1,0),u),v);
            float x1=Mathf.Lerp(Mathf.Lerp(Corner(0,0,1),Corner(1,0,1),u),Mathf.Lerp(Corner(0,1,1),Corner(1,1,1),u),v);
            return Mathf.Lerp(x0,x1,w);
        }

        /// <summary>1点のRGBA(0〜1)です。x,y,zは0〜1の周期座標です。</summary>
        public static Color Sample(float x,float y,float z){
            float perlin=0,amplitude=0.5f,sum=0;
            for(int octave=0;octave<4;octave++){
                perlin+=Perlin(x,y,z,4<<octave,11u+(uint)octave)*amplitude;sum+=amplitude;amplitude*=0.5f;
            }
            perlin=Mathf.Clamp01(perlin/sum*0.7f+0.5f);
            float w1=Worley(x,y,z,4,101u),w2=Worley(x,y,z,8,202u),w3=Worley(x,y,z,16,303u),w4=Worley(x,y,z,32,404u);
            float worleyFbm=w1*0.625f+w2*0.25f+w3*0.125f;
            // Perlin-Worley: Perlinの低い所をWorleyの塊で持ち上げ、ふくらんだ積雲の形にします。
            float perlinWorley=worleyFbm+perlin*(1-worleyFbm);
            return new Color(perlinWorley,w2,w3,w4);
        }

        /// <summary>Size^3の全画素(x最速、次にy、最後にz)を生成します。</summary>
        public static Color32[] Generate(){
            var colors=new Color32[Size*Size*Size];
            for(int z=0;z<Size;z++){
                for(int y=0;y<Size;y++){
                    for(int x=0;x<Size;x++){
                        colors[(z*Size+y)*Size+x]=Sample((x+0.5f)/Size,(y+0.5f)/Size,(z+0.5f)/Size);
                    }
                }
            }
            return colors;
        }
    }
}
