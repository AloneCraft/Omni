using System;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace Omni.CosmicScale.Editor{
    /// <summary>
    /// ゴルフボールのテクスチャを手続きで作ります（外部の画像やフォントを使わない。配布物に外部由来の資産を含めないため）。
    /// どちらも正距円筒（u = (atan2(z, x) + π) / 2π、v = asin(y) / π + 0.5、物体空間の方向。CosmicMicroSurface.hlsl の CosmicGolfUv と同じ）。
    /// カラーマップ: 白の塗装のごく淡いむらと、赤道上の 2 か所の印刷（線分で定義した字形の「OMNI」と番号「1」、濃紺）。
    /// ノーマルマップ: 塗装の細かいざらつき（ディンプルより十分小さい 3 次元の値ノイズの高さ）から求めた、接線空間（東・北・外向き）の法線。
    /// シェーダーは RGB を 2 × 値 − 1 でそのまま読むので、Unity のノーマルマップの取り込み（DXT5nm の詰め替え）は使わず、線形の通常のテクスチャにします。
    /// </summary>
    public static class CosmicScaleTextureBuilder{
        public const int Width=2048,Height=1024;
        public static readonly string ColorPath=CosmicScaleSceneBuilder.Folder+"/Materials/Textures/GolfBallColor.png";
        public static readonly string NormalPath=CosmicScaleSceneBuilder.Folder+"/Materials/Textures/GolfBallNormal.png";
        /// <summary>印刷の字の高さ（v の単位。0.07 で緯度 12.6°）と、字の中心の経度（u）。経度 0（u = 0、1）の継ぎ目と極を避けます。</summary>
        public const float LetterHeight=0.07f;
        public static readonly float[] LogoCenters={0.25f,0.75f};
        public static readonly Color32 InkColor=new Color32(24,30,58,255);

        /// <summary>ゴルフボールのカラーマップの画素（RGBA32、行は v の小さい方から）。</summary>
        public static Color32[] BuildColor(){
            var pixels=new Color32[Width*Height];
            for(int y=0;y<Height;y++){
                for(int x=0;x<Width;x++){
                    Vector3 d=Direction((x+0.5f)/Width,(y+0.5f)/Height);
                    float mottle=Fbm(d*6f,3);
                    float shade=1f-0.035f*Mathf.Clamp01(mottle*0.5f+0.5f);
                    float ink=Ink((x+0.5f)/Width,(y+0.5f)/Height);
                    var paper=new Color(shade,shade,shade*0.995f,1f);
                    Color c=Color.Lerp(paper,(Color)InkColor,ink);
                    pixels[y*Width+x]=c;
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

        /// <summary>(u, v) の印刷の濃さ（0..1）。字は高さ LetterHeight、幅 0.6 × 高さ（角度で）、線の太さ 0.13 × 高さ。</summary>
        public static float Ink(float u,float v){
            float ink=0f;
            ink=Mathf.Max(ink,Word(u,v,"OMNI",LogoCenters[0]));
            ink=Mathf.Max(ink,Word(u,v,"1",LogoCenters[1]));
            return ink;
        }

        private static float Word(float u,float v,string text,float centerU){
            float height=LetterHeight;
            // u は 2π、v は π に対応するので、同じ角度の幅は u では半分。
            float letterWidth=0.6f*height*0.5f,gap=0.25f*height*0.5f;
            float total=text.Length*letterWidth+(text.Length-1)*gap;
            float left=centerU-total*0.5f;
            float du=u-left;
            if(du<-gap||du>total+gap||Mathf.Abs(v-0.5f)>height){return 0f;}
            float ink=0f;
            for(int i=0;i<text.Length;i++){
                float x0=left+i*(letterWidth+gap);
                // 字の中の座標（0..1）。横は角度をそろえるため u の差を 2 倍して高さで割る。
                float gx=(u-x0)/letterWidth,gy=(v-(0.5f-height*0.5f))/height;
                if(gx<-0.3f||gx>1.3f||gy<-0.3f||gy>1.3f){continue;}
                float distance=GlyphDistance(text[i],gx*0.6f,gy);
                float stroke=0.065f,pixel=1f/(Height*height);
                // Mathf.SmoothStep(a, b, t) は a と b の間の補間なので、端の 0..1 は自分で求めます（以前は字の枠が全部塗られた）。
                float edge=Mathf.Clamp01((distance-(stroke-pixel))/(2f*pixel));
                ink=Mathf.Max(ink,1f-edge*edge*(3f-2f*edge));
            }
            return ink;
        }

        /// <summary>字形の線分までの距離（字の座標、横 0..0.6、縦 0..1）。</summary>
        private static float GlyphDistance(char c,float x,float y){
            float best=float.MaxValue;
            void Seg(float ax,float ay,float bx,float by){
                var p=new Vector2(x,y);var a=new Vector2(ax*0.6f,ay);var b=new Vector2(bx*0.6f,by);
                Vector2 ab=b-a;float t=Mathf.Clamp01(Vector2.Dot(p-a,ab)/Mathf.Max(ab.sqrMagnitude,1e-9f));
                best=Mathf.Min(best,Vector2.Distance(p,a+ab*t));
            }
            switch(c){
                case 'O':
                    for(int k=0;k<24;k++){
                        float a0=k*Mathf.PI*2f/24,a1=(k+1)*Mathf.PI*2f/24;
                        Seg(0.5f+0.42f*Mathf.Cos(a0),0.5f+0.45f*Mathf.Sin(a0),0.5f+0.42f*Mathf.Cos(a1),0.5f+0.45f*Mathf.Sin(a1));
                    }
                    break;
                case 'M':Seg(0.08f,0.05f,0.08f,0.95f);Seg(0.08f,0.95f,0.5f,0.35f);Seg(0.5f,0.35f,0.92f,0.95f);Seg(0.92f,0.95f,0.92f,0.05f);break;
                case 'N':Seg(0.12f,0.05f,0.12f,0.95f);Seg(0.12f,0.95f,0.88f,0.05f);Seg(0.88f,0.05f,0.88f,0.95f);break;
                case 'I':Seg(0.5f,0.05f,0.5f,0.95f);break;
                case '1':Seg(0.3f,0.75f,0.55f,0.95f);Seg(0.55f,0.95f,0.55f,0.05f);Seg(0.3f,0.05f,0.8f,0.05f);break;
            }
            return best;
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
