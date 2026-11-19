using System.IO;
using UnityEditor;
using UnityEngine;

namespace Omni.Earth.Editor{
    /// <summary>
    /// 雲の形を作る 3D ノイズ。128^3 の周期的(継ぎ目なく繰り返せる)テクスチャで、
    /// R は低周波の Perlin-Worley(雲の塊の形)、G・B・A は周期 8・16・32 セルの Worley(形の侵食と細部)(Schneider 2015 の構成)。
    /// 乱数は座標だけから決まる決定論のハッシュで、生成のたびに同じ値になる。
    /// mip は Editor で作って資産に入れる(実行時の 3D の mip 生成は、ブラウザ版(WebGPU)で使えない)。
    /// 生成の式は EarthToMoon の雲のノイズ(64^3)と同じで、大きさだけが違う。
    /// </summary>
    public static class EarthCloudNoiseBuilder{
        public const int Size=128;
        /// <summary>生成規則の版。規則を変えたら上げる(資産名に入り、違えば作り直す)。</summary>
        public const string Version="EarthCloudNoise128-v1";
        public const string AssetPath=EarthSceneBuilder.Folder+"/Textures/Clouds/EarthCloudNoise128.asset";

        private static uint Hash(int x,int y,int z,uint seed){
            uint h=unchecked((uint)x*73856093u^(uint)y*19349663u^(uint)z*83492791u^seed*2654435761u);
            h^=h>>13;h=unchecked(h*0x5bd1e995u);h^=h>>15;h=unchecked(h*0x27d4eb2du);h^=h>>16;
            return h;
        }
        private static float Unit(uint h){return (h&0x00FFFFFFu)/16777216f;}
        private static int Wrap(int v,int period){return ((v%period)+period)%period;}

        /// <summary>周期 cells(0〜1 の座標を cells 個のセルに分ける)の反転 Worley(特徴点の近くで 1)。</summary>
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

        /// <summary>周期 period の勾配ノイズ(おおむね −1〜1)。</summary>
        public static float Perlin(float x,float y,float z,int period,uint seed){
            float sx=x*period,sy=y*period,sz=z*period;
            int ix=Mathf.FloorToInt(sx),iy=Mathf.FloorToInt(sy),iz=Mathf.FloorToInt(sz);
            float fx=sx-ix,fy=sy-iy,fz=sz-iz;
            float Fade(float t){return t*t*t*(t*(t*6-15)+10);}
            float Corner(int dx,int dy,int dz){
                uint h=Hash(Wrap(ix+dx,period),Wrap(iy+dy,period),Wrap(iz+dz,period),seed);
                // 12 方向の勾配(立方体の辺の中点)から選ぶ。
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

        /// <summary>1 点の RGBA(0〜1)。x・y・z は 0〜1 の周期座標。</summary>
        public static Color Sample(float x,float y,float z){
            float perlin=0,amplitude=0.5f,sum=0;
            for(int octave=0;octave<4;octave++){
                perlin+=Perlin(x,y,z,4<<octave,11u+(uint)octave)*amplitude;sum+=amplitude;amplitude*=0.5f;
            }
            perlin=Mathf.Clamp01(perlin/sum*0.7f+0.5f);
            float w1=Worley(x,y,z,4,101u),w2=Worley(x,y,z,8,202u),w3=Worley(x,y,z,16,303u),w4=Worley(x,y,z,32,404u);
            float worleyFbm=w1*0.625f+w2*0.25f+w3*0.125f;
            // Perlin-Worley: Perlin の低い所を Worley の塊で持ち上げ、ふくらんだ雲の形にする。
            float perlinWorley=worleyFbm+perlin*(1-worleyFbm);
            return new Color(perlinWorley,w2,w3,w4);
        }

        /// <summary>size^3 の全画素(x が最速、次に y、最後に z)を生成する。</summary>
        public static Color32[] Generate(int size){
            var colors=new Color32[size*size*size];
            for(int z=0;z<size;z++){
                for(int y=0;y<size;y++){
                    for(int x=0;x<size;x++){
                        colors[(z*size+y)*size+x]=Sample((x+0.5f)/size,(y+0.5f)/size,(z+0.5f)/size);
                    }
                }
            }
            return colors;
        }

        /// <summary>
        /// ノイズの資産を返す。生成規則の版(資産名)が同じなら既存の資産をそのまま使い、違えば作り直す。
        /// 既存の資産へ写さず、消して作り直す(写すと GPU 側が古いまま残る)。
        /// </summary>
        public static Texture3D EnsureAsset(){
            var existing=AssetDatabase.LoadAssetAtPath<Texture3D>(AssetPath);
            if(existing!=null&&existing.name==Version){return existing;}
            var texture=new Texture3D(Size,Size,Size,TextureFormat.RGBA32,true){
                name=Version,wrapMode=TextureWrapMode.Repeat,filterMode=FilterMode.Trilinear,anisoLevel=0
            };
            texture.SetPixels32(Generate(Size));
            // mip を CPU で作ってから GPU へ送る。
            texture.Apply(true,false);
            Directory.CreateDirectory(Path.GetDirectoryName(AssetPath));
            if(existing!=null){AssetDatabase.DeleteAsset(AssetPath);}
            AssetDatabase.CreateAsset(texture,AssetPath);
            return texture;
        }
    }
}
