using System;
using System.Collections.Generic;

namespace Omni.Asteria{
    /// <summary>
    /// 都市の夜の灯りの、建物ごとの値（近景のメッシュの UV2 と遠景のラスタが同じ関数を使う。SCALE-1）。
    /// 窓の灯りの色温度は地区の用途で寄せ（住宅は暖かい 2700 K 寄り、商業・研究は 5000 K 寄り）、地区ごとに揺らします。地区の境が夜に色の違いとして読めます。
    /// </summary>
    public static class AsteriaCityLights{
        /// <summary>建物の種 [0, 1)（窓の灯りの建物ごと・階ごとのばらつき）。</summary>
        public static double Seed(CityBuilding bd)=>AsteriaCityMath.Unit(bd.Key,0x5EED);

        /// <summary>窓の灯りの色温度の寄せ（0 = 2700 K、1 = 5000 K。AsteriaLighting.hlsl の AsteriaWindowColor）。</summary>
        public static double Warmth(CityBuilding bd){
            double role=bd.Role switch{
                "residential"=>0.15,
                "culture"=>0.35,
                "park"=>0.3,
                "civic"=>0.55,
                "commercial"=>0.7,
                "research"=>0.85,
                "energy"=>0.9,
                "production"=>0.95,
                _=>0.5,
            };
            return Math.Clamp(role+0.3*(AsteriaCityMath.Unit(bd.District,0x3A7)-0.5),0,1);
        }
    }

    /// <summary>
    /// 都市の計画を、遠景の地表シェーダーが読むラスタ（尺度をまたぐ一致 SCALE-1）に焼きます。近景のメッシュと同じ足元・帯から作ります。
    /// 画素（Cell m 四方）ごとに 4×4 の標本点で覆う割合を数えます。重なる部分は 1 回だけ、近景で上に見えるものとして数えるので、R + G + B ≤ 1 です。
    /// ・Surface: R = 明るい面（建物の屋根と広場）、G = 緑（公園・緑地回廊）、B = 水（運河）、A = 建物の平均の高さ（体積 ÷ 画素の面積）÷ HeightScale。
    /// ・Lights: R = 灯りの点いた地区の建物の平均の高さ ÷ HeightScale（夜の窓の灯りの量。壁の面積は高さにほぼ比例する）、
    ///   G = 線の灯り（幹線の軌道・運河の岸・緑地回廊の縁）の覆う割合、B = 窓の灯りの色温度の寄せ（灯りの点いた体積の重みの平均。
    ///   建物の無い画素は 0.5）、A = 駅前広場の覆う割合（弱い暖色の灯り）。近景の都市の地面のメッシュ（公園・広場・帯）も同じ G と A を読んで光ります。
    /// 平面座標は AsteriaCityModel と同じ（スパイアを中心にした心射図法、m）。行 j が北向き、列 i が東向き。
    /// </summary>
    public sealed class AsteriaCityRaster{
        /// <summary>画素の 1 辺（m）。街路（幅 24 m 前後）がおよそ 1 画素になる大きさ。</summary>
        public const double DefaultCell=20.0;
        /// <summary>平均の高さの目盛り（m。A と Lights の 1.0）。</summary>
        public const double HeightScale=600.0;
        /// <summary>運河の岸と緑地回廊の縁の灯りの帯の幅（m）。</summary>
        public const double BankLightWidth=6,EdgeLightWidth=4;
        private const int Sub=4,SubCount=Sub*Sub;

        public readonly CityGrid Grid;
        /// <summary>RGBA8 の画素（行優先、Grid.Nx × Grid.Ny × 4）。</summary>
        public readonly byte[] Surface;
        /// <summary>RGBA8 の画素（行優先、Grid.Nx × Grid.Ny × 4）。</summary>
        public readonly byte[] Lights;

        private readonly ushort[] bright,green,water,lines,plazas;
        private readonly float[] volume,litVolume,litWarmth;

        /// <summary>窓 window（AsteriaCityDistricts.Grid）を覆うラスタを作ります。trunkWidth は幹線の軌道の幅（m、寸法表の landmarks.maglev.trackWidth）。</summary>
        public AsteriaCityRaster(AsteriaCityEnvironment environment,AsteriaCitySkeleton skeleton,AsteriaCityCorridors corridors,AsteriaCityBlocks blocks,CityGrid window,double trunkWidth,double cell=DefaultCell){
            if(environment==null){throw new ArgumentNullException(nameof(environment));}
            if(skeleton==null){throw new ArgumentNullException(nameof(skeleton));}
            if(corridors==null){throw new ArgumentNullException(nameof(corridors));}
            if(blocks==null){throw new ArgumentNullException(nameof(blocks));}
            if(window==null){throw new ArgumentNullException(nameof(window));}
            if(!(cell>0)){throw new ArgumentOutOfRangeException(nameof(cell));}
            int nx=(int)Math.Ceiling(window.Nx*window.Cell/cell);
            int ny=(int)Math.Ceiling(window.Ny*window.Cell/cell);
            this.Grid=new CityGrid(window.X0,window.Y0,cell,nx,ny);
            int n=nx*ny;
            this.bright=new ushort[n];
            this.green=new ushort[n];
            this.water=new ushort[n];
            this.lines=new ushort[n];
            this.plazas=new ushort[n];
            this.volume=new float[n];
            this.litVolume=new float[n];
            this.litWarmth=new float[n];
            var corners=new CityPoint[4];
            foreach(CityBlock b in blocks.Blocks){
                if(b.Kind=="park"){this.Fill(b.Corners,this.green);}
                else if(b.Kind=="plaza"){
                    this.Fill(b.Corners,this.bright);
                    this.Fill(b.Corners,this.plazas);
                }
            }
            foreach(CityStrip strip in AsteriaCityModel.Strips(environment,corridors,window)){
                if(!strip.TryCorners(corners)){continue;}
                this.Fill(corners,strip.Canal?this.water:this.green);
                // 運河の岸と緑地回廊の縁の灯り（帯の両側の線）
                this.FillEdges(strip,strip.Canal?BankLightWidth:EdgeLightWidth,corners);
            }
            // 幹線の軌道の灯り（高架の床の下の線。近景の形は無いので、地面の灯りの線として描く）
            foreach(CityEdge edge in skeleton.Edges){
                var pts=AsteriaCityMath.Resample(edge.Pts,100.0);
                for(int k=0;k+1<pts.Count;k++){
                    if(new CityStrip(pts[k],pts[k+1],trunkWidth,false).TryCorners(corners)){this.Fill(corners,this.lines);}
                }
            }
            var boxes=new List<CityBox>(8);
            foreach(CityBuilding bd in blocks.Buildings){
                boxes.Clear();
                AsteriaCityGrammar.Parts(bd,boxes);
                double warmth=AsteriaCityLights.Warmth(bd);
                foreach(CityBox box in boxes){
                    AsteriaCityGrammar.Corners(box,corners);
                    double h=box.Z1-Math.Max(box.Z0,0);
                    this.Fill(corners,this.bright,this.volume,h,bd.Active?this.litVolume:null,warmth);
                }
            }
            this.Surface=new byte[n*4];
            this.Lights=new byte[n*4];
            for(int k=0;k<n;k++){
                // 近景のメッシュと同じ重なりの順（上から運河 +1.5 m、広場・公園・建物 +1 m 以上、回廊 +0.5 m）で、標本点ごとに 1 つだけ数える
                ushort water=this.water[k],bright=(ushort)(this.bright[k]&~water);
                int w=PopCount(water);
                int g=PopCount((ushort)(this.green[k]&~water&~bright));
                this.Surface[4*k]=Unit(PopCount(bright)/(double)SubCount);
                this.Surface[4*k+1]=Unit(g/(double)SubCount);
                this.Surface[4*k+2]=Unit(w/(double)SubCount);
                this.Surface[4*k+3]=Unit(this.volume[k]/SubCount/HeightScale);
                this.Lights[4*k]=Unit(this.litVolume[k]/SubCount/HeightScale);
                this.Lights[4*k+1]=Unit(PopCount(this.lines[k])/(double)SubCount);
                this.Lights[4*k+2]=Unit(this.litVolume[k]>0?this.litWarmth[k]/this.litVolume[k]:0.5);
                this.Lights[4*k+3]=Unit(PopCount(this.plazas[k])/(double)SubCount);
            }
        }

        /// <summary>画素 (i, j) の値（0..1）。channel は 0..3 = Surface の RGBA、4..7 = Lights の R（灯りの点いた高さ）・G（線の灯り）・B（色温度の寄せ）・A（駅前広場）。</summary>
        public double Value(int i,int j,int channel){
            int k=j*this.Grid.Nx+i;
            return (channel<4?this.Surface[4*k+channel]:this.Lights[4*k+channel-4])/255.0;
        }

        /// <summary>帯の両側の縁（幅 width の線）に、線の灯りの印を付けます。corners は帯の 4 隅（CityStrip.TryCorners）。</summary>
        private void FillEdges(CityStrip strip,double width,CityPoint[] corners){
            var edge=new CityPoint[4];
            for(int side=0;side<2;side++){
                CityPoint a=side==0?corners[0]:corners[3],b=side==0?corners[1]:corners[2];
                if(new CityStrip(a,b,width,false).TryCorners(edge)){this.Fill(edge,this.lines);}
            }
        }

        private static byte Unit(double v)=>(byte)Math.Round(Math.Max(0,Math.Min(1,v))*255);

        private static int PopCount(ushort v){
            int c=0;
            while(v!=0){v&=(ushort)(v-1);c++;}
            return c;
        }

        private void Fill(IReadOnlyList<CityPoint> q,ushort[] mask)=>this.Fill(q,mask,null,0,null,0);

        /// <summary>
        /// 凸の四角形 q の中の標本点に印を付け、height を体積（volume、灯りの点いた建物は lit にも）に足します。
        /// 灯りの点いた建物は、色温度の寄せ warmth を体積の重みで足します（litWarmth）。
        /// </summary>
        private void Fill(IReadOnlyList<CityPoint> q,ushort[] mask,float[] volume,double height,float[] lit,double warmth){
            double x0=double.PositiveInfinity,y0=double.PositiveInfinity,x1=double.NegativeInfinity,y1=double.NegativeInfinity;
            for(int k=0;k<4;k++){
                x0=Math.Min(x0,q[k].X);x1=Math.Max(x1,q[k].X);
                y0=Math.Min(y0,q[k].Y);y1=Math.Max(y1,q[k].Y);
            }
            CityGrid g=this.Grid;
            double step=g.Cell/Sub;
            // 標本点 (s + 0.5) × step の範囲（窓の外は切る）
            int s0=Math.Max(0,(int)Math.Ceiling((x0-g.X0)/step-0.5));
            int s1=Math.Min(g.Nx*Sub-1,(int)Math.Floor((x1-g.X0)/step-0.5));
            int t0=Math.Max(0,(int)Math.Ceiling((y0-g.Y0)/step-0.5));
            int t1=Math.Min(g.Ny*Sub-1,(int)Math.Floor((y1-g.Y0)/step-0.5));
            // 4 辺の向き（時計回りでも反時計回りでもよい）
            double area2=0;
            for(int k=0;k<4;k++){
                CityPoint a=q[k],b=q[(k+1)%4];
                area2+=a.X*b.Y-b.X*a.Y;
            }
            double orient=area2>=0?1:-1;
            for(int t=t0;t<=t1;t++){
                double y=g.Y0+(t+0.5)*step;
                for(int s=s0;s<=s1;s++){
                    double x=g.X0+(s+0.5)*step;
                    bool inside=true;
                    for(int k=0;k<4&&inside;k++){
                        CityPoint a=q[k],b=q[(k+1)%4];
                        inside=orient*((b.X-a.X)*(y-a.Y)-(b.Y-a.Y)*(x-a.X))>=0;
                    }
                    if(!inside){continue;}
                    int k2=(t/Sub)*g.Nx+s/Sub;
                    mask[k2]|=(ushort)(1<<((t%Sub)*Sub+s%Sub));
                    if(volume!=null){volume[k2]+=(float)height;}
                    if(lit!=null){lit[k2]+=(float)height;this.litWarmth[k2]+=(float)(height*warmth);}
                }
            }
        }
    }
}
