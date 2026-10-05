using System;
using System.Collections.Generic;

namespace Omni.Asteria{
    /// <summary>
    /// 都市の計画を、遠景の地表シェーダーが読むラスタ（尺度をまたぐ一致 SCALE-1）に焼きます。近景のメッシュと同じ足元・帯から作ります。
    /// 画素（Cell m 四方）ごとに 4×4 の標本点で覆う割合を数えます。重なる部分は 1 回だけ、近景で上に見えるものとして数えるので、R + G + B ≤ 1 です。
    /// ・Surface: R = 明るい面（建物の屋根と広場）、G = 緑（公園・緑地回廊）、B = 水（運河）、A = 建物の平均の高さ（体積 ÷ 画素の面積）÷ HeightScale。
    /// ・Lights: 灯りの点いた地区の建物の平均の高さ ÷ HeightScale（夜の窓の灯りの量。壁の面積は高さにほぼ比例する）。
    /// 平面座標は AsteriaCityModel と同じ（スパイアを中心にした心射図法、m）。行 j が北向き、列 i が東向き。
    /// </summary>
    public sealed class AsteriaCityRaster{
        /// <summary>画素の 1 辺（m）。街路（幅 24 m 前後）がおよそ 1 画素になる大きさ。</summary>
        public const double DefaultCell=20.0;
        /// <summary>平均の高さの目盛り（m。A と Lights の 1.0）。</summary>
        public const double HeightScale=600.0;
        private const int Sub=4,SubCount=Sub*Sub;

        public readonly CityGrid Grid;
        /// <summary>RGBA8 の画素（行優先、Grid.Nx × Grid.Ny × 4）。</summary>
        public readonly byte[] Surface;
        /// <summary>R8 の画素（行優先、Grid.Nx × Grid.Ny）。</summary>
        public readonly byte[] Lights;

        private readonly ushort[] bright,green,water;
        private readonly float[] volume,litVolume;

        /// <summary>窓 window（AsteriaCityDistricts.Grid）を覆うラスタを作ります。</summary>
        public AsteriaCityRaster(AsteriaCityEnvironment environment,AsteriaCityCorridors corridors,AsteriaCityBlocks blocks,CityGrid window,double cell=DefaultCell){
            if(environment==null){throw new ArgumentNullException(nameof(environment));}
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
            this.volume=new float[n];
            this.litVolume=new float[n];
            var corners=new CityPoint[4];
            foreach(CityBlock b in blocks.Blocks){
                if(b.Kind=="park"){this.Fill(b.Corners,this.green,null,0,null);}
                else if(b.Kind=="plaza"){this.Fill(b.Corners,this.bright,null,0,null);}
            }
            foreach(CityStrip strip in AsteriaCityModel.Strips(environment,corridors,window)){
                if(strip.TryCorners(corners)){this.Fill(corners,strip.Canal?this.water:this.green,null,0,null);}
            }
            var boxes=new List<CityBox>(8);
            foreach(CityBuilding bd in blocks.Buildings){
                boxes.Clear();
                AsteriaCityGrammar.Parts(bd,boxes);
                foreach(CityBox box in boxes){
                    AsteriaCityGrammar.Corners(box,corners);
                    double h=box.Z1-Math.Max(box.Z0,0);
                    this.Fill(corners,this.bright,this.volume,h,bd.Active?this.litVolume:null);
                }
            }
            this.Surface=new byte[n*4];
            this.Lights=new byte[n];
            for(int k=0;k<n;k++){
                // 近景のメッシュと同じ重なりの順（上から運河 +1.5 m、広場・公園・建物 +1 m 以上、回廊 +0.5 m）で、標本点ごとに 1 つだけ数える
                ushort water=this.water[k],bright=(ushort)(this.bright[k]&~water);
                int w=PopCount(water);
                int g=PopCount((ushort)(this.green[k]&~water&~bright));
                this.Surface[4*k]=Unit(PopCount(bright)/(double)SubCount);
                this.Surface[4*k+1]=Unit(g/(double)SubCount);
                this.Surface[4*k+2]=Unit(w/(double)SubCount);
                this.Surface[4*k+3]=Unit(this.volume[k]/SubCount/HeightScale);
                this.Lights[k]=Unit(this.litVolume[k]/SubCount/HeightScale);
            }
        }

        /// <summary>画素 (i, j) の値（0..1）。channel は 0..3 = Surface の RGBA、4 = Lights。</summary>
        public double Value(int i,int j,int channel){
            int k=j*this.Grid.Nx+i;
            return (channel<4?this.Surface[4*k+channel]:this.Lights[k])/255.0;
        }

        private static byte Unit(double v)=>(byte)Math.Round(Math.Max(0,Math.Min(1,v))*255);

        private static int PopCount(ushort v){
            int c=0;
            while(v!=0){v&=(ushort)(v-1);c++;}
            return c;
        }

        /// <summary>凸の四角形 q の中の標本点に印を付け、height を体積（volume、灯りの点いた建物は lit にも）に足します。</summary>
        private void Fill(IReadOnlyList<CityPoint> q,ushort[] mask,float[] volume,double height,float[] lit){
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
                    if(lit!=null){lit[k2]+=(float)height;}
                }
            }
        }
    }
}
