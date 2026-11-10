using System;
using System.Threading.Tasks;
using UnityEditor;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using Omni.GasGiants;

namespace Omni.SolarSystem.Editor
{
    /// <summary>SolarSystemの共通3Dノイズを決定的に生成する。Unity APIはメインスレッドだけで呼ぶ。</summary>
    internal static class GasGiantNoiseAuthoring
    {
        internal const int Version=1;
        private const string Folder="Assets/Omni/Demos/SolarSystem/Resources/SolarSystem/";
        private static uint Hash(int x,int y,int z,int seed)=>GasGiantCloudField.Hash(x,y,z,seed);
        private static int Wrap(int x,int period)=>(x%period+period)%period;
        private static float Fade(float t)=>t*t*t*(t*(t*6-15)+10);
        private static float Gradient(uint h,float x,float y,float z){int k=(int)(h&15);float a=k<8?x:y,b=k<4?y:k==12||k==14?x:z;return ((k&1)==0?a:-a)+((k&2)==0?b:-b);}
        private static float Noise(float x,float y,float z,int period,int seed){
            int ix=(int)Math.Floor(x),iy=(int)Math.Floor(y),iz=(int)Math.Floor(z);float fx=x-ix,fy=y-iy,fz=z-iz;
            float u=Fade(fx),v=Fade(fy),w=Fade(fz),sum=0;
            for(int dz=0;dz<2;dz++)for(int dy=0;dy<2;dy++)for(int dx=0;dx<2;dx++){
                float gradient=Gradient(Hash(Wrap(ix+dx,period),Wrap(iy+dy,period),Wrap(iz+dz,period),seed),fx-dx,fy-dy,fz-dz);
                sum+=gradient*(dx==0?1-u:u)*(dy==0?1-v:v)*(dz==0?1-w:w);
            }
            return sum;
        }
        private static float Fbm(float x,float y,float z,int period,int seed){
            float sum=0,gain=.5333333f;
            for(int octave=0;octave<4;octave++){sum+=Noise(x,y,z,period,seed+octave*37)*gain;x*=2;y*=2;z*=2;period*=2;gain*=.5f;}
            return Math.Clamp(.5f+sum*.65f,0,1);
        }
        private static float Worley(float x,float y,float z,int period,int seed){
            int ix=(int)Math.Floor(x),iy=(int)Math.Floor(y),iz=(int)Math.Floor(z);float best=10;
            for(int dz=-1;dz<=1;dz++)for(int dy=-1;dy<=1;dy++)for(int dx=-1;dx<=1;dx++){
                uint h=Hash(Wrap(ix+dx,period),Wrap(iy+dy,period),Wrap(iz+dz,period),seed);
                float px=ix+dx+(h&1023)/1024f-x,py=iy+dy+((h>>10)&1023)/1024f-y,pz=iz+dz+((h>>20)&1023)/1024f-z;
                best=Math.Min(best,px*px+py*py+pz*pz);
            }
            return Math.Clamp(1-(float)Math.Sqrt(best)*.85f,0,1);
        }
        private static byte Byte(float value)=>(byte)Math.Clamp((int)Math.Round(value*255),0,255);
        internal static Texture3D Build(string name,int size,int kind){
            string path=Folder+name+".asset",identity=$"GasNoise:{Version}:{size}:{kind}";
            var texture=AssetDatabase.LoadAssetAtPath<Texture3D>(path);var importer=AssetImporter.GetAtPath(path);
            if(texture!=null&&texture.width==size&&importer!=null&&importer.userData==identity)return texture;
            var pixels=new Color32[size*size*size];
            Parallel.For(0,size,new ParallelOptions{MaxDegreeOfParallelism=2},z=>{
                for(int y=0;y<size;y++)for(int x=0;x<size;x++){
                    float a=x/(float)size*8,b=y/(float)size*8,c=z/(float)size*8;
                    Color32 value;
                    if(kind==2){
                        const float e=.03f;float nx=a*.5f,ny=b*.5f,nz=c*.5f;
                        float curlX=(Noise(nx,ny+e,nz,4,719)-Noise(nx,ny-e,nz,4,719)-Noise(nx,ny,nz+e,4,431)+Noise(nx,ny,nz-e,4,431))/(2*e);
                        float curlY=(Noise(nx,ny,nz+e,4,173)-Noise(nx,ny,nz-e,4,173)-Noise(nx+e,ny,nz,4,719)+Noise(nx-e,ny,nz,4,719))/(2*e);
                        float curlZ=(Noise(nx+e,ny,nz,4,431)-Noise(nx-e,ny,nz,4,431)-Noise(nx,ny+e,nz,4,173)+Noise(nx,ny-e,nz,4,173))/(2*e);
                        float length=Math.Max(1,(float)Math.Sqrt(curlX*curlX+curlY*curlY+curlZ*curlZ));
                        value=new Color32(Byte(.5f+.5f*curlX/length),Byte(.5f+.5f*curlY/length),Byte(.5f+.5f*curlZ/length),255);
                    }else{
                        float fbm=Fbm(a,b,c,8,173+kind*131),low=Worley(a,b,c,8,317+kind*17);
                        float high=Fbm(a*2,b*2,c*2,16,521+kind*29),fine=Worley(a*2,b*2,c*2,16,719+kind*23);
                        value=new Color32(Byte(fbm),Byte(low),Byte(high),Byte(fine));
                    }
                    pixels[(z*size+y)*size+x]=value;
                }
            });
            var generated=new Texture3D(size,size,size,GraphicsFormat.R8G8B8A8_UNorm,TextureCreationFlags.MipChain){name=name,wrapMode=TextureWrapMode.Repeat,filterMode=FilterMode.Trilinear,anisoLevel=0};
            generated.SetPixels32(pixels);generated.Apply(true,false);
            if(texture==null){texture=generated;AssetDatabase.CreateAsset(texture,path);}else{EditorUtility.CopySerialized(generated,texture);UnityEngine.Object.DestroyImmediate(generated);EditorUtility.SetDirty(texture);}
            AssetDatabase.SaveAssets();importer=AssetImporter.GetAtPath(path);importer.userData=identity;EditorUtility.SetDirty(importer);AssetDatabase.WriteImportSettingsIfDirty(path);
            return texture;
        }
    }
}
