using System;
using UnityEngine;

namespace Omni.ProceduralTree{
    /// <summary>
    /// 木の手続きの絵。パラメーターだけから作る(決定論)。
    /// 樹皮: 縦に長い鱗のような板と溝(横に繰り返し、縦にも繰り返す)。色と法線。
    /// 小枝の板: 中心(u = 0.5)を下(v = 0)から上(v = 1)へ茎が通り、左右へ斜め前向きに細い小枝が出て、小枝のまわりに針が付く。色(透け = α)と法線。
    /// </summary>
    public static class ProceduralTreeTextures{
        public const int BarkWidth=256,BarkHeight=512,SprayWidth=256,SprayHeight=512;

        public sealed class Set:IDisposable{
            public Texture2D BarkAlbedo,BarkNormal,SprayAlbedo,SprayNormal;
            public void Dispose(){Destroy(this.BarkAlbedo);Destroy(this.BarkNormal);Destroy(this.SprayAlbedo);Destroy(this.SprayNormal);}
            private static void Destroy(UnityEngine.Object o){if(o==null){return;}if(Application.isPlaying){UnityEngine.Object.Destroy(o);}else{UnityEngine.Object.DestroyImmediate(o);}}
        }

        public static Set Generate(ProceduralTreeSpecies species){
            if(species==null){throw new ArgumentNullException(nameof(species));}
            var set=new Set();
            float[] barkHeight=BarkHeightField(species);
            set.BarkAlbedo=Make("ProceduralTreeBarkAlbedo",BarkWidth,BarkHeight,false,BarkColors(species,barkHeight),TextureWrapMode.Repeat);
            set.BarkNormal=Make("ProceduralTreeBarkNormal",BarkWidth,BarkHeight,true,NormalsFrom(barkHeight,BarkWidth,BarkHeight,6f*species.barkRoughness+0.5f,true),TextureWrapMode.Repeat);
            SprayFields(species,out Color32[] sprayColors,out float[] sprayHeight);
            set.SprayAlbedo=Make("ProceduralTreeSprayAlbedo",SprayWidth,SprayHeight,false,sprayColors,TextureWrapMode.Clamp);
            PreserveCoverage(set.SprayAlbedo,SprayCutoff);
            set.SprayNormal=Make("ProceduralTreeSprayNormal",SprayWidth,SprayHeight,true,NormalsFrom(sprayHeight,SprayWidth,SprayHeight,3f,false),TextureWrapMode.Clamp);
            return set;
        }

        /// <summary>小枝の絵の切り抜きの境(材質の _Cutoff と同じ)。</summary>
        public const float SprayCutoff=0.45f;

        /// <summary>
        /// 縮小した絵(mip)でも、切り抜きの境を越える面積の割合を元の絵と同じにする(α を倍率で持ち上げる)。
        /// 針は 1〜2 画素の細い線なので、ただ縮小すると α が平均されて境を下回り、遠くで小枝が丸ごと消えた。
        /// </summary>
        public static void PreserveCoverage(Texture2D texture,float cutoff){
            Color32[] top=texture.GetPixels32(0);
            float target=Coverage(top,cutoff,1);
            for(int mip=1;mip<texture.mipmapCount;mip++){
                Color32[] pixels=texture.GetPixels32(mip);
                float low=0.5f,high=16f;
                for(int i=0;i<20;i++){
                    float mid=(low+high)*0.5f;
                    if(Coverage(pixels,cutoff,mid)<target){low=mid;}else{high=mid;}
                }
                for(int i=0;i<pixels.Length;i++){pixels[i].a=(byte)Mathf.Min(255,Mathf.RoundToInt(pixels[i].a*high));}
                texture.SetPixels32(pixels,mip);
            }
            texture.Apply(false,false);
        }

        private static float Coverage(Color32[] pixels,float cutoff,float scale){
            int count=0;
            float threshold=cutoff*255f;
            foreach(Color32 p in pixels){if(p.a*scale>threshold){count++;}}
            return (float)count/pixels.Length;
        }

        private static Texture2D Make(string name,int width,int height,bool linear,Color32[] pixels,TextureWrapMode wrap){
            var texture=new Texture2D(width,height,TextureFormat.RGBA32,true,linear){name=name,wrapMode=wrap,filterMode=FilterMode.Trilinear,anisoLevel=4};
            texture.SetPixels32(pixels);
            texture.Apply(true,false);
            return texture;
        }

        // ── 樹皮 ──

        private static float[] BarkHeightField(ProceduralTreeSpecies species){
            var h=new float[BarkWidth*BarkHeight];
            for(int y=0;y<BarkHeight;y++){
                for(int x=0;x<BarkWidth;x++){
                    float u=(float)x/BarkWidth,v=(float)y/BarkHeight;
                    float value;
                    switch(species.barkStyle){
                        case ProceduralBarkStyle.Furrowed:{
                            // 深い縦の溝: 横にだけ細かく、縦に長く伸ばしたノイズの谷
                            float ridge=Fbm(u*10,v*1.5f,10,1,4,13);
                            value=Edge(0.25f,0.7f,ridge)*0.85f+Fbm(u*40,v*8,40,8,2,5)*0.15f;
                            break;
                        }
                        case ProceduralBarkStyle.Smooth:
                            // なめらか: ごく浅いむらだけ
                            value=0.6f+0.15f*Fbm(u*6,v*3,6,3,3,17);
                            break;
                        case ProceduralBarkStyle.Birch:{
                            // 白樺: なめらかな白い皮に、横長の皮目(細い溝)
                            float lenticel=BirchLenticel(u,v);
                            value=0.75f-0.5f*lenticel+0.05f*Fbm(u*8,v*8,8,8,2,23);
                            break;
                        }
                        case ProceduralBarkStyle.Plated:{
                            // 剥がれる板: 大きめの丸い板と浅い境
                            float plates=CellEdge(u*4,v*3,4,3,29);
                            value=Edge(0,0.25f,plates)*0.6f+0.4f*Fbm(u*16,v*12,16,12,3,31);
                            break;
                        }
                        default:{
                            // 鱗(トウヒ): 縦に長い板(横 6 × 縦 4 の細胞)。板の中央が高く、境が溝。
                            float plates=CellEdge(u*6,v*4,6,4,11);
                            value=Edge(0,0.35f,plates)*0.75f+Fbm(u*24,v*6,24,6,3,7)*0.25f;
                            break;
                        }
                    }
                    h[y*BarkWidth+x]=Mathf.Clamp01(value);
                }
            }
            return h;
        }

        private static Color32[] BarkColors(ProceduralTreeSpecies species,float[] height){
            var pixels=new Color32[height.Length];
            Color baseColor=species.barkColor;
            Color crack=species.barkSecondColor;crack.a=1;
            Color light=Color.Lerp(baseColor,new Color(0.55f,0.5f,0.45f),0.35f);
            for(int i=0;i<pixels.Length;i++){
                int x=i%BarkWidth,y=i/BarkWidth;
                float u=(float)x/BarkWidth,v=(float)y/BarkHeight;
                float h=height[i];
                float tint=Fbm(u*8f,v*2f,8,2,2,3);
                Color c;
                switch(species.barkStyle){
                    case ProceduralBarkStyle.Smooth:
                        // ブナ: 灰色のむら(苔や地衣類のような明るい斑)
                        c=Color.Lerp(baseColor,light,Edge(0.4f,0.8f,Fbm(u*5,v*4,5,4,3,41)))*(0.9f+0.2f*tint);
                        break;
                    case ProceduralBarkStyle.Birch:
                        // 白樺: 白い皮に、黒い皮目と黒っぽい斑
                        float patch=Edge(0.7f,0.85f,Fbm(u*3,v*2,3,2,3,43));
                        c=Color.Lerp(Color.Lerp(baseColor,light,tint*0.3f),crack,Mathf.Max(BirchLenticel(u,v),patch*0.6f));
                        break;
                    default:
                        c=Color.Lerp(crack,Color.Lerp(baseColor,light,tint),Edge(0.1f,0.6f,h));
                        break;
                }
                c.a=1;
                pixels[i]=c;
            }
            return pixels;
        }

        // 白樺の皮目: 横に長い細い線(0〜1)。縦 8 段の格子に、長さと位置のばらつきを付ける(繰り返す)。
        // 絵の縦 1 周期は幹の約 1.3 m(周の長さ)なので、1 m あたり約 6 本。24 段では 1 m に約 19 本で、幹が灰色の縞に見えた。
        private static float BirchLenticel(float u,float v){
            const int rows=8;
            int row=Mathf.FloorToInt(v*rows);
            float fy=v*rows-row;
            uint hash=Hash.Of((uint)((row%rows+rows)%rows)*2654435761u^0x9B1u);
            float center=(hash&0xFF)/255f;
            float length=0.06f+0.2f*((hash>>8)&0xFF)/255f;
            float du=Mathf.Abs(Mathf.Repeat(u-center+0.5f,1f)-0.5f);
            float thickness=0.04f+0.05f*((hash>>16)&0xFF)/255f;
            float across=1-Edge(thickness*0.5f,thickness,Mathf.Abs(fy-0.5f));
            float along=1-Edge(length*0.7f,length,du);
            return across*along;
        }

        // ── 小枝の板 ──

        private static void SprayFields(ProceduralTreeSpecies species,out Color32[] colors,out float[] heightField){
            int w=SprayWidth,hgt=SprayHeight;
            var cover=new float[w*hgt];
            var tip=new float[w*hgt];
            switch(species.leafStyle){
                case ProceduralLeafStyle.LarchTuft:DrawLarch(species,cover,tip,w,hgt);break;
                case ProceduralLeafStyle.Elliptic:
                case ProceduralLeafStyle.Serrate:
                case ProceduralLeafStyle.Palmate:DrawLeaves(species,cover,tip,w,hgt);break;
                default:DrawSpruce(species,cover,tip,w,hgt);break;
            }
            FinishSpray(species,cover,tip,w,hgt,out colors,out heightField);
        }

        // トウヒ: 中心の茎から左右へ斜め前向きに小枝が出て、小枝のまわりに針(tip = 新芽の明るさ)
        private static void DrawSpruce(ProceduralTreeSpecies species,float[] cover,float[] tip,int w,int hgt){
            var rng=new Hash(0x51AB3u);
            // 茎(中心、下から上へ細る)
            DrawLine(cover,tip,w,hgt,new Vector2(0.5f,0),new Vector2(0.5f,0.98f),3.2f,1.2f,0);
            int twigs=19;
            for(int side=-1;side<=1;side+=2){
                for(int k=0;k<twigs;k++){
                    float v0=0.04f+0.9f*(k+0.5f*rng.Next())/twigs;
                    // 茎の上ほど小枝は短い。翼の縁(u = 0 / 1)まで届くのは根元の小枝。
                    float reach=0.47f*(1-0.6f*v0)*(0.85f+0.3f*rng.Next());
                    float forward=0.32f*reach*2;
                    var start=new Vector2(0.5f,v0);
                    var end=new Vector2(0.5f+side*reach,Mathf.Min(v0+forward,1));
                    DrawLine(cover,tip,w,hgt,start,end,1.6f,0.8f,0);
                    // 針: 小枝に沿って、両側へ前向きに
                    int needles=(int)(55*species.needleDensity*(0.6f+reach));
                    Vector2 along=(end-start).normalized;
                    var normal=new Vector2(-along.y,along.x);
                    for(int n=0;n<needles;n++){
                        float s=(n+rng.Next())/needles;
                        Vector2 p=Vector2.Lerp(start,end,s);
                        for(int f=-1;f<=1;f+=2){
                            // 針は小枝のまわりを、前向きに長く覆う(びんブラシの形。短く横へ出すと、シダの葉のように見えた)
                            float length=(0.045f+0.02f*rng.Next())*(1-0.3f*s);
                            Vector2 dir=(along*0.9f+normal*f*(0.45f+0.35f*rng.Next())).normalized;
                            // 針の太さ 2 画素(1 画素では、縮小した絵で消えやすかった)
                            DrawLine(cover,tip,w,hgt,p,p+dir*length,2.0f,1.2f,1);
                        }
                    }
                    // 小枝の先の針
                    for(int n=0;n<5;n++){
                        float a=(n-2)*0.35f;
                        Vector2 dir=new Vector2(along.x*Mathf.Cos(a)-along.y*Mathf.Sin(a),along.x*Mathf.Sin(a)+along.y*Mathf.Cos(a));
                        DrawLine(cover,tip,w,hgt,end,end+dir*0.025f,1f,0.6f,1);
                    }
                }
            }
            // 茎の先の針
            for(int n=0;n<30;n++){
                float v=0.85f+0.13f*n/30;
                for(int f=-1;f<=1;f+=2){
                    var p=new Vector2(0.5f,v);
                    DrawLine(cover,tip,w,hgt,p,p+new Vector2(f*0.04f,0.02f),1f,0.6f,1);
                }
            }
        }

        // カラマツ: 細い小枝に、短い針が束(房)で放射状に出る。房どうしの間は透ける。
        private static void DrawLarch(ProceduralTreeSpecies species,float[] cover,float[] tip,int w,int hgt){
            var rng=new Hash(0x1A3C7u);
            DrawLine(cover,tip,w,hgt,new Vector2(0.5f,0),new Vector2(0.5f,0.97f),2.6f,1.0f,0);
            int twigs=9;
            for(int side=-1;side<=1;side+=2){
                for(int k=0;k<twigs;k++){
                    float v0=0.06f+0.85f*(k+0.5f*rng.Next())/twigs;
                    float reach=0.45f*(1-0.55f*v0)*(0.8f+0.4f*rng.Next());
                    var start=new Vector2(0.5f,v0);
                    var end=new Vector2(0.5f+side*reach,Mathf.Min(v0+reach*0.7f,1));
                    DrawLine(cover,tip,w,hgt,start,end,1.4f,0.8f,0);
                    int tufts=(int)(10*species.needleDensity*(0.5f+reach*2));
                    for(int t=0;t<tufts;t++){
                        Vector2 p=Vector2.Lerp(start,end,(t+0.5f+0.3f*rng.Next())/tufts);
                        int needles=20+(int)(10*rng.Next());
                        for(int n=0;n<needles;n++){
                            float a=rng.Next()*6.2831853f;
                            // 房は直径 10〜16 cm ほど(小さいと、遠くで枝だけに見えた)
                            float length=0.055f+0.03f*rng.Next();
                            var dir=new Vector2(Mathf.Cos(a),Mathf.Sin(a)*2f).normalized;
                            DrawLine(cover,tip,w,hgt,p,p+new Vector2(dir.x*length,dir.y*length*0.5f),1.6f,1.0f,1);
                        }
                    }
                }
            }
        }

        // 広葉樹: 中心の細い枝に、葉が互い違いに付く。葉の形は種類ごと(楕円、縁がぎざぎざの三角、手のひら)。
        // tip は葉の明るさ(葉の中ほどが明るく、縁と主脈が暗い)。
        private static void DrawLeaves(ProceduralTreeSpecies species,float[] cover,float[] tip,int w,int hgt){
            var rng=new Hash(0x7EAF5u);
            DrawLine(cover,tip,w,hgt,new Vector2(0.5f,0),new Vector2(0.5f,0.9f),2.2f,1.0f,0);
            ProceduralLeafStyle style=species.leafStyle;
            int leaves=style==ProceduralLeafStyle.Palmate?6:(style==ProceduralLeafStyle.Serrate?12:11);
            for(int k=0;k<leaves;k++){
                float v=0.08f+0.75f*(k+0.5f*rng.Next())/leaves;
                int side=(k&1)==0?-1:1;
                float angle=(30f+25f*rng.Next())*Mathf.Deg2Rad*side;
                // 葉の長さ(絵の高さに対する割合)。手のひら形は大きい。
                // 絵の縁で切れないよう、横へ届く長さを絵の幅の半分より短くする(切れると、房が四角く見えた)
                float length=style==ProceduralLeafStyle.Palmate?0.2f:(style==ProceduralLeafStyle.Serrate?0.14f:0.16f);
                length*=0.85f+0.3f*rng.Next();
                var basePoint=new Vector2(0.5f,v);
                // 葉柄
                var dir=new Vector2(Mathf.Sin(angle),Mathf.Cos(angle)*2f).normalized;
                Vector2 bladeStart=basePoint+new Vector2(dir.x*0.06f,dir.y*0.03f);
                DrawLine(cover,tip,w,hgt,basePoint,bladeStart,1.4f,1.2f,0);
                FillLeaf(cover,tip,w,hgt,bladeStart,dir,length,style,rng.Next());
            }
            // 枝先の葉
            FillLeaf(cover,tip,w,hgt,new Vector2(0.5f,0.86f),new Vector2(0,1),style==ProceduralLeafStyle.Palmate?0.13f:0.12f,style,rng.Next());
        }

        // 葉 1 枚を塗る。start: 付け根(uv)、direction: 葉の向き(絵の画素の縦横比で直した単位ベクトル)、length: 長さ(絵の高さに対する割合)。
        private static void FillLeaf(float[] cover,float[] tip,int w,int h,Vector2 start,Vector2 direction,float length,ProceduralLeafStyle style,float seed){
            // 画素の座標で計算する(縦横の倍率をそろえる)
            var p0=new Vector2(start.x*w,start.y*h);
            Vector2 axis=new Vector2(direction.x*w,direction.y*h).normalized;
            var normal=new Vector2(-axis.y,axis.x);
            float lengthPx=length*h;
            float maxWidth=style==ProceduralLeafStyle.Palmate?lengthPx*0.55f:(style==ProceduralLeafStyle.Serrate?lengthPx*0.38f:lengthPx*0.32f);
            float reach=lengthPx+maxWidth;
            int x0=Mathf.Max(0,Mathf.FloorToInt(p0.x-reach)),x1=Mathf.Min(w-1,Mathf.CeilToInt(p0.x+reach));
            int y0=Mathf.Max(0,Mathf.FloorToInt(p0.y-reach)),y1=Mathf.Min(h-1,Mathf.CeilToInt(p0.y+reach));
            for(int y=y0;y<=y1;y++){
                for(int x=x0;x<=x1;x++){
                    Vector2 d=new Vector2(x+0.5f,y+0.5f)-p0;
                    float u=Vector2.Dot(d,axis)/lengthPx;
                    float across=Vector2.Dot(d,normal);
                    float halfWidth;
                    if(style==ProceduralLeafStyle.Palmate){
                        // 手のひら形: 付け根からの角度で 5 つの裂片
                        float r=d.magnitude/lengthPx;
                        float a=Mathf.Atan2(across,Vector2.Dot(d,axis));
                        if(Mathf.Abs(a)>2.0f){continue;}
                        float lobes=0.62f+0.38f*Mathf.Pow(Mathf.Abs(Mathf.Cos(a*2.5f)),0.6f);
                        float edge=lobes*(1-0.25f*Mathf.Abs(a)/2f)+0.03f*Mathf.Sin(a*40+seed*10);
                        if(r>edge){continue;}
                        float c=Mathf.Clamp01((edge-r)*lengthPx*0.7f);
                        Mark(cover,tip,w,x,y,c,LeafLight(r/edge,Mathf.Abs(Mathf.Sin(a*2.5f))));
                        continue;
                    }
                    if(u<0||u>1){continue;}
                    if(style==ProceduralLeafStyle.Serrate){
                        // 白樺: 付け根が広く先が尖る三角、縁に鋸歯
                        halfWidth=maxWidth*Mathf.Pow(Mathf.Sin(Mathf.PI*Mathf.Pow(u,0.6f)),0.9f)*(1-0.25f*u);
                        halfWidth*=1+0.12f*Mathf.Abs(Mathf.Sin(u*42f+seed*7f));
                    }else{
                        // ブナ: 楕円(縁はゆるく波打つ)
                        halfWidth=maxWidth*Mathf.Pow(Mathf.Sin(Mathf.PI*u),0.75f)*(1+0.04f*Mathf.Sin(u*18f+seed*5f));
                    }
                    float distance=Mathf.Abs(across);
                    if(distance>halfWidth+0.5f){continue;}
                    float coverage=Mathf.Clamp01(halfWidth+0.5f-distance);
                    Mark(cover,tip,w,x,y,coverage,LeafLight(u,distance/Mathf.Max(halfWidth,1e-3f)));
                }
            }
        }

        // 葉の明るさ: 主脈(中心)と縁が暗く、中ほどが明るい。側脈で少しすじを入れる。
        private static float LeafLight(float along,float across){
            float midrib=Edge(0.02f,0.12f,across);
            float rim=1-Edge(0.75f,1f,across);
            float veins=0.9f+0.1f*Mathf.Cos((along*9f-across*2.5f)*6.2831853f);
            return Mathf.Clamp01(0.35f+0.65f*midrib*rim*veins);
        }

        private static void Mark(float[] cover,float[] tip,int w,int x,int y,float coverage,float light){
            int i=y*w+x;
            if(coverage>cover[i]){cover[i]=coverage;tip[i]=light;}
        }

        private static void FinishSpray(ProceduralTreeSpecies species,float[] cover,float[] tip,int w,int hgt,out Color32[] colors,out float[] heightField){
            colors=new Color32[cover.Length];
            heightField=new float[cover.Length];
            Color needle=species.needleColor,newTip=species.needleTipColor;
            for(int i=0;i<cover.Length;i++){
                int x=i%w,y=i/w;
                float a=Mathf.Clamp01(cover[i]);
                float variation=0.8f+0.4f*Fbm(x*6f/w,y*12f/hgt,6,12,2,19);
                bool leaves=species.leafStyle==ProceduralLeafStyle.Elliptic||species.leafStyle==ProceduralLeafStyle.Serrate||species.leafStyle==ProceduralLeafStyle.Palmate;
                // 針: 先の新芽ほど明るい(上の方)。葉: 葉の中ほどが明るい(tip が明るさ)。
                float light=leaves?Mathf.Clamp01(tip[i]):Mathf.Clamp01(tip[i])*Edge(0.3f,1f,(float)y/hgt+0.3f);
                Color c=Color.Lerp(needle,newTip,light)*variation;
                c.a=a;
                colors[i]=c;
                // 葉は中ほどが盛り上がる(主脈がくぼむ)ので、明るさを高さに使う
                heightField[i]=leaves?a*(0.5f+0.5f*light):a;
            }
            // 透ける縁の色を、近くの不透明な色で埋める(mip で縁が黒くならないように)
            Dilate(colors,w,hgt,4);
        }

        // 太さ px の線を、覆う量(cover)と新芽の量(tip)へ描く。太さは start で thick0、end で thick1。
        private static void DrawLine(float[] cover,float[] tip,int w,int h,Vector2 a,Vector2 b,float thick0,float thick1,float tipValue){
            Vector2 pa=new Vector2(a.x*w,a.y*h),pb=new Vector2(b.x*w,b.y*h);
            float length=Vector2.Distance(pa,pb);
            int steps=Mathf.Max(2,Mathf.CeilToInt(length*1.5f));
            for(int i=0;i<=steps;i++){
                float t=(float)i/steps;
                Vector2 p=Vector2.Lerp(pa,pb,t);
                float r=Mathf.Lerp(thick0,thick1,t)*0.5f;
                int x0=Mathf.FloorToInt(p.x-r-1),x1=Mathf.CeilToInt(p.x+r+1),y0=Mathf.FloorToInt(p.y-r-1),y1=Mathf.CeilToInt(p.y+r+1);
                for(int y=Math.Max(0,y0);y<=Math.Min(h-1,y1);y++){
                    for(int x=Math.Max(0,x0);x<=Math.Min(w-1,x1);x++){
                        float d=Vector2.Distance(new Vector2(x+0.5f,y+0.5f),p);
                        float c=Mathf.Clamp01(r+0.5f-d);
                        int index=y*w+x;
                        if(c>cover[index]){cover[index]=c;}
                        if(c>0.3f){tip[index]=Mathf.Max(tip[index],tipValue*t);}
                    }
                }
            }
        }

        private static void Dilate(Color32[] pixels,int w,int h,int passes){
            for(int pass=0;pass<passes;pass++){
                var copy=(Color32[])pixels.Clone();
                for(int y=0;y<h;y++){
                    for(int x=0;x<w;x++){
                        int i=y*w+x;
                        if(copy[i].a>128){continue;}
                        int r=0,g=0,b=0,n=0;
                        for(int dy=-1;dy<=1;dy++){
                            for(int dx=-1;dx<=1;dx++){
                                int xx=x+dx,yy=y+dy;
                                if(xx<0||yy<0||xx>=w||yy>=h){continue;}
                                Color32 c=copy[yy*w+xx];
                                if(c.a>128){r+=c.r;g+=c.g;b+=c.b;n++;}
                            }
                        }
                        if(n>0){pixels[i]=new Color32((byte)(r/n),(byte)(g/n),(byte)(b/n),pixels[i].a);}
                    }
                }
            }
        }

        // 高さの場から接空間の法線(RGB = xyz × 0.5 + 0.5)。wrap = true で端を回り込む。
        private static Color32[] NormalsFrom(float[] height,int w,int h,float strength,bool wrap){
            var pixels=new Color32[height.Length];
            float At(int x,int y){
                if(wrap){x=(x%w+w)%w;y=(y%h+h)%h;}else{x=Mathf.Clamp(x,0,w-1);y=Mathf.Clamp(y,0,h-1);}
                return height[y*w+x];
            }
            for(int y=0;y<h;y++){
                for(int x=0;x<w;x++){
                    float dx=(At(x+1,y)-At(x-1,y))*strength;
                    float dy=(At(x,y+1)-At(x,y-1))*strength;
                    var n=new Vector3(-dx,-dy,1).normalized;
                    pixels[y*w+x]=new Color(n.x*0.5f+0.5f,n.y*0.5f+0.5f,n.z*0.5f+0.5f,1);
                }
            }
            return pixels;
        }

        // ── ノイズ(繰り返す周期を整数で指定) ──

        private static float Fbm(float x,float y,int periodX,int periodY,int octaves,uint seed){
            float sum=0,amplitude=0.5f,norm=0;
            for(int o=0;o<octaves;o++){
                sum+=amplitude*ValueNoise(x,y,periodX,periodY,seed+(uint)o*101u);
                norm+=amplitude;
                x*=2;y*=2;periodX*=2;periodY*=2;amplitude*=0.5f;
            }
            return sum/norm;
        }

        private static float ValueNoise(float x,float y,int px,int py,uint seed){
            int ix=Mathf.FloorToInt(x),iy=Mathf.FloorToInt(y);
            float fx=x-ix,fy=y-iy;
            fx=fx*fx*(3-2*fx);fy=fy*fy*(3-2*fy);
            float a=Lattice(ix,iy,px,py,seed),b=Lattice(ix+1,iy,px,py,seed),c=Lattice(ix,iy+1,px,py,seed),d=Lattice(ix+1,iy+1,px,py,seed);
            return Mathf.Lerp(Mathf.Lerp(a,b,fx),Mathf.Lerp(c,d,fx),fy);
        }

        private static float Lattice(int x,int y,int px,int py,uint seed){
            x=(x%px+px)%px;y=(y%py+py)%py;
            return Hash.Of((uint)x*73856093u^(uint)y*19349663u^seed)*(1f/4294967296f);
        }

        // 細胞(Worley)の、最も近い点と 2 番目の点の距離の差(境で 0)。周期で繰り返す。
        private static float CellEdge(float x,float y,int px,int py,uint seed){
            int ix=Mathf.FloorToInt(x),iy=Mathf.FloorToInt(y);
            float first=9,second=9;
            for(int dy=-1;dy<=1;dy++){
                for(int dx=-1;dx<=1;dx++){
                    int cx=ix+dx,cy=iy+dy;
                    int wx=(cx%px+px)%px,wy=(cy%py+py)%py;
                    uint hash=Hash.Of((uint)wx*92837111u^(uint)wy*689287499u^seed);
                    float ox=(hash&0xFFFF)/65535f,oy=(hash>>16)/65535f;
                    // 縦に長い板: 縦方向の距離を縮める
                    float ddx=cx+ox-x,ddy=(cy+oy-y)*0.45f;
                    float d=Mathf.Sqrt(ddx*ddx+ddy*ddy);
                    if(d<first){second=first;first=d;}else if(d<second){second=d;}
                }
            }
            return second-first;
        }

        // シェーダーの smoothstep と同じ境目の関数(x が e0 から e1 の間で 0 から 1 へなめらかに変わる)。
        // Unity の Mathf.SmoothStep(a, b, t) は a と b の間を t で補間する別の関数で、境目に使うと値がずれる(白樺の幹が暗い灰色になった)。
        private static float Edge(float e0,float e1,float x){float t=Mathf.Clamp01((x-e0)/(e1-e0));return t*t*(3-2*t);}

        private struct Hash{
            private uint state;
            public Hash(uint seed){this.state=seed;}
            public float Next(){this.state=Of(this.state+0x9E3779B9u);return this.state*(1f/4294967296f);}
            public static uint Of(uint x){x^=x>>16;x*=0x7feb352du;x^=x>>15;x*=0x846ca68bu;x^=x>>16;return x;}
        }
    }
}
