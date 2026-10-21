using System;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace Omni.CosmicScale.Editor{
    /// <summary>
    /// ゴルフボールのテクスチャを手続きで作ります（外部の画像やフォントを使わない。配布物に外部由来の資産を含めないため）。
    /// どちらも正距円筒（u = (atan2(z, x) + π) / 2π、v = asin(y) / π + 0.5、物体空間の方向。CosmicMicroSurface.hlsl の CosmicGolfUv と同じ）。
    /// カラーマップ: 白の塗装のごく淡いむらだけ（印刷は無い。2026-10-21 のユーザーの指示「ゴルフボールの Omni のテクスチャはやめて」）。
    /// ノーマルマップ: 塗装の細かいざらつき（ディンプルより十分小さい 3 次元の値ノイズの高さ）から求めた、接線空間（東・北・外向き）の法線。
    /// シェーダーは RGB を 2 × 値 − 1 でそのまま読むので、Unity のノーマルマップの取り込み（DXT5nm の詰め替え）は使わず、線形の通常のテクスチャにします。
    /// </summary>
    public static class CosmicScaleTextureBuilder{
        public const int Width=2048,Height=1024;
        public static readonly string ColorPath=CosmicScaleSceneBuilder.Folder+"/Materials/Textures/GolfBallColor.png";
        public static readonly string NormalPath=CosmicScaleSceneBuilder.Folder+"/Materials/Textures/GolfBallNormal.png";
        /// <summary>ゴルフボールのカラーマップの画素（RGBA32、行は v の小さい方から）。</summary>
        public static Color32[] BuildColor(){
            var pixels=new Color32[Width*Height];
            for(int y=0;y<Height;y++){
                for(int x=0;x<Width;x++){
                    Vector3 d=Direction((x+0.5f)/Width,(y+0.5f)/Height);
                    float mottle=Fbm(d*6f,3);
                    float shade=1f-0.035f*Mathf.Clamp01(mottle*0.5f+0.5f);
                    pixels[y*Width+x]=new Color(shade,shade,shade*0.995f,1f);
                }
            }
            return pixels;
        }

        /// <summary>ノーマルマップの画素（RGB = 法線 × 0.5 + 0.5、接線空間 x = 東、y = 北、z = 外向き）。</summary>
        public static Color32[] BuildNormal(){
            var heights=new float[Width*Height];
            for(int y=0;y<Height;y++){
                for(int x=0;x<Width;x++){heights[y*Width+x]=Fbm(Direction((x+0.5f)/Width,(y+0.5f)/Height)*140f,3);}
            }
            var pixels=new Color32[Width*Height];
            const float strength=0.05f;
            for(int y=0;y<Height;y++){
                float latitude=((y+0.5f)/Height-0.5f)*Mathf.PI;
                float cos=Mathf.Max(Mathf.Cos(latitude),0.05f);
                float dEast=2f*Mathf.PI/Width*cos,dNorth=Mathf.PI/Height;
                for(int x=0;x<Width;x++){
                    float hx=heights[y*Width+(x+1)%Width]-heights[y*Width+(x+Width-1)%Width];
                    float hy=heights[Mathf.Min(y+1,Height-1)*Width+x]-heights[Mathf.Max(y-1,0)*Width+x];
                    var n=new Vector3(-strength*hx/(2f*dEast*140f),-strength*hy/(2f*dNorth*140f),1f).normalized;
                    pixels[y*Width+x]=new Color(n.x*0.5f+0.5f,n.y*0.5f+0.5f,n.z*0.5f+0.5f,1f);
                }
            }
            return pixels;
        }

        /// <summary>2 枚を作って PNG として保存し、取り込みの設定（カラーは sRGB、法線は線形）をします。返り値は (カラー, 法線)。</summary>
        public static (Texture2D color,Texture2D normal) CreateAssets(){
            Directory.CreateDirectory(Path.GetDirectoryName(ColorPath));
            Save(ColorPath,BuildColor(),true);
            Save(NormalPath,BuildNormal(),false);
            return (AssetDatabase.LoadAssetAtPath<Texture2D>(ColorPath),AssetDatabase.LoadAssetAtPath<Texture2D>(NormalPath));
        }

        private static void Save(string path,Color32[] pixels,bool srgb){
            var texture=new Texture2D(Width,Height,TextureFormat.RGBA32,false,!srgb);
            try{
                texture.SetPixels32(pixels);texture.Apply(false);
                File.WriteAllBytes(path,texture.EncodeToPNG());
            }finally{UnityEngine.Object.DestroyImmediate(texture);}
            AssetDatabase.ImportAsset(path,ImportAssetOptions.ForceSynchronousImport);
            if(AssetImporter.GetAtPath(path) is TextureImporter importer){
                importer.textureType=TextureImporterType.Default;
                importer.sRGBTexture=srgb;
                importer.mipmapEnabled=true;
                importer.wrapModeU=TextureWrapMode.Repeat;importer.wrapModeV=TextureWrapMode.Clamp;
                importer.maxTextureSize=Width;
                importer.textureCompression=TextureImporterCompression.CompressedHQ;
                importer.SaveAndReimport();
            }
        }

        /// <summary>正距円筒の (u, v) の物体空間の方向。</summary>
        public static Vector3 Direction(float u,float v){
            float longitude=u*2f*Mathf.PI-Mathf.PI,latitude=(v-0.5f)*Mathf.PI;
            return new Vector3(Mathf.Cos(latitude)*Mathf.Cos(longitude),Mathf.Sin(latitude),Mathf.Cos(latitude)*Mathf.Sin(longitude));
        }

        /// <summary>3 次元の値ノイズの fBm（-1..1 付近）。決まった種から作るので、何度作っても同じ画素になります。</summary>
        public static float Fbm(Vector3 p,int octaves){
            float sum=0f,amplitude=0.5f;
            for(int i=0;i<octaves;i++){sum+=amplitude*ValueNoise(p);p*=2.03f;amplitude*=0.5f;}
            return sum*2f;
        }

        private static float ValueNoise(Vector3 p){
            int ix=Mathf.FloorToInt(p.x),iy=Mathf.FloorToInt(p.y),iz=Mathf.FloorToInt(p.z);
            float fx=p.x-ix,fy=p.y-iy,fz=p.z-iz;
            fx=fx*fx*(3f-2f*fx);fy=fy*fy*(3f-2f*fy);fz=fz*fz*(3f-2f*fz);
            float H(int a,int b,int c){
                unchecked{
                    uint h=(uint)(a*374761393+b*668265263+c*1274126177);
                    h=(h^(h>>13))*1274126177u;
                    return (h^(h>>16))/(float)uint.MaxValue*2f-1f;
                }
            }
            float x00=Mathf.Lerp(H(ix,iy,iz),H(ix+1,iy,iz),fx),x10=Mathf.Lerp(H(ix,iy+1,iz),H(ix+1,iy+1,iz),fx);
            float x01=Mathf.Lerp(H(ix,iy,iz+1),H(ix+1,iy,iz+1),fx),x11=Mathf.Lerp(H(ix,iy+1,iz+1),H(ix+1,iy+1,iz+1),fx);
            return Mathf.Lerp(Mathf.Lerp(x00,x10,fy),Mathf.Lerp(x01,x11,fy),fz);
        }
    }
}
