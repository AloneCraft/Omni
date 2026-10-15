using System;
using System.Collections.Generic;
using UnityEngine;

namespace Omni.Asteria{
    /// <summary>
    /// レイヤードシティ（設計図 S08）の形の規則: 地面・250 m・500 m の 3 層（寸法表の plateLevels）、上の 2 層の板（厚さ plateThickness、
    /// platePitch ごとの plateSize 角）と光の井戸（板の番号 (gx + gy + 層) が 4 の倍数の所は板が無い）、pylonSpacing ごとの柱（幅 pylonWidth）、各層の建物。
    /// 都市の平面座標（m）は中心の東・北を軸にした心射図法（x = R (d·E)/(d·C)、y = R (d·N)/(d·C)）で、地表のシェーダーと同じ式です。
    /// 平面を TileSize の区画に分け、区画の番号と寸法表の種から決定論的に作ります。区画の局所座標は、原点が区画の中心の地面、X が東、Y が上、Z が北で、
    /// 地表の丸みはメッシュを作るときに下げます（AsteriaMeshKit.Build）。物はその中心がある区画に入れます（区画の境をまたいでよい）。
    /// </summary>
    public sealed class AsteriaLayeredCityModel{
        /// <summary>区画の 1 辺（m）。</summary>
        public const double TileSize=2000;
        /// <summary>板の 1 区画の、建物を置く小区画の数（1 辺あたり）と、建物がある確率。</summary>
        public const int SubCells=4;
        public const double BuildingChance=0.3;
        /// <summary>建物の足元の大きさ（m）と、上の板との間に空ける高さ（m、設計図と同じ）、最上層の建物の最高（m）。</summary>
        public const double BuildingMin=40,BuildingMax=100,HeadRoom=20,TopLevelMaxHeight=260,BuildingMinHeight=30;
        /// <summary>地面の建物と柱の足元を地面へ埋める深さ（m）。</summary>
        public const double FootingDepth=10;

        /// <summary>箱（平面座標の中心 x・y、地面からの高さ y0〜y1、大きさ、部位）。</summary>
        public readonly struct Block{
            public readonly double X,Y,Y0,Y1,SizeX,SizeY;
            public readonly int Level;
            public Block(double x,double y,double y0,double y1,double sizeX,double sizeY,int level){
                this.X=x;this.Y=y;this.Y0=y0;this.Y1=y1;this.SizeX=sizeX;this.SizeY=sizeY;this.Level=level;
            }
        }

        private readonly AsteriaHeightSource height;
        private readonly uint seed;
        private readonly double radius,cityRadius,pylonSpacing,thickness,pylonWidth,pitch,plateSize;
        private readonly double[] levels;
        // 中心の単位方向と東・北（天体座標）
        private readonly double cx,cy,cz,ex,ey,ez,nx,ny,nz;

        public AsteriaLayeredCityModel(AsteriaWorld world,AsteriaHeightSource height){
            if(world==null){throw new ArgumentNullException(nameof(world));}
            this.height=height??throw new ArgumentNullException(nameof(height));
            this.seed=world.Seed;
            this.radius=world.PlanetRadius;
            AsteriaNode lc=world.Node("landmarks","layeredCity");
            this.cityRadius=lc.Number("radius");
            this.levels=lc.Numbers("plateLevels");
            this.pylonSpacing=lc.Number("pylonSpacing");
            this.thickness=lc.Number("plateThickness");
            this.pylonWidth=lc.Number("pylonWidth");
            this.pitch=lc.Number("platePitch");
            this.plateSize=lc.Number("plateSize");
            if(this.levels.Length<2||this.levels[0]!=0||!(this.plateSize<this.pitch)){throw new FormatException("layeredCity の plateLevels・platePitch・plateSize が不正です。");}
            double lat=lc.Number("latitudeDeg")*(Math.PI/180),lon=lc.Number("longitudeDeg")*(Math.PI/180);
            AsteriaFrames.BodyFromLatLon(lc.Number("latitudeDeg"),lc.Number("longitudeDeg"),out this.cx,out this.cy,out this.cz);
            // 天体座標の東（経度の増える向き）と北（緯度の増える向き）。名所と撮影の置き方と同じ式
            this.ex=Math.Cos(lon);this.ey=-Math.Sin(lon);this.ez=0;
            this.nx=-Math.Sin(lat)*Math.Sin(lon);this.ny=-Math.Sin(lat)*Math.Cos(lon);this.nz=Math.Cos(lat);
        }

        /// <summary>都市の半径（m）。</summary>
        public double CityRadius=>this.cityRadius;
        /// <summary>層の高さ（m、地面から）。</summary>
        public IReadOnlyList<double> Levels=>this.levels;
        /// <summary>板の厚さ（m）。</summary>
        public double PlateThickness=>this.thickness;
        /// <summary>中心から区画の番号の端までの数（区画の番号は −TileRange 〜 TileRange − 1）。</summary>
        public int TileRange=>(int)Math.Ceiling(this.cityRadius/TileSize);

        /// <summary>天体座標の単位方向 → 都市の平面座標（m）。中心の反対側の半球では false。</summary>
        public bool TryPlane(double bx,double by,double bz,out double x,out double y){
            double c=bx*this.cx+by*this.cy+bz*this.cz;
            x=y=0;
            if(!(c>0)){return false;}
            x=this.radius*(bx*this.ex+by*this.ey+bz*this.ez)/c;
            y=this.radius*(bx*this.nx+by*this.ny+bz*this.nz)/c;
            return true;
        }

        /// <summary>都市の平面座標（m）→ 天体座標の単位方向。</summary>
        public void Direction(double x,double y,out double bx,out double by,out double bz){
            double u=x/this.radius,v=y/this.radius;
            bx=this.cx+this.ex*u+this.nx*v;by=this.cy+this.ey*u+this.ny*v;bz=this.cz+this.ez*u+this.nz*v;
            double l=Math.Sqrt(bx*bx+by*by+bz*bz);
            bx/=l;by/=l;bz/=l;
        }

        /// <summary>区画の番号を 1 つの整数にします（区画の集まりの鍵）。</summary>
        public static long Key(int ix,int iy)=>((long)ix<<32)|(uint)iy;
        public static void FromKey(long key,out int ix,out int iy){ix=(int)(key>>32);iy=(int)(key&0xFFFFFFFF);}

        /// <summary>区画の中心の平面座標（m）。</summary>
        public static void TileCenter(int ix,int iy,out double x,out double y){x=(ix+0.5)*TileSize;y=(iy+0.5)*TileSize;}

        /// <summary>区画が都市（半径）に掛かるか。</summary>
        public bool TileTouchesCity(int ix,int iy){
            double x=Math.Clamp(0,ix*TileSize,(ix+1)*TileSize),y=Math.Clamp(0,iy*TileSize,(iy+1)*TileSize);
            return x*x+y*y<this.cityRadius*this.cityRadius;
        }

        private static bool InTile(double x,double y,int ix,int iy)=>Math.Floor(x/TileSize)==ix&&Math.Floor(y/TileSize)==iy;

        /// <summary>板の区画 (gx, gy) が都市の中に収まるか。</summary>
        private bool CellInCity(int gx,int gy){
            double x=gx*this.pitch,y=gy*this.pitch;
            return Math.Sqrt(x*x+y*y)<=this.cityRadius-this.pitch/2;
        }

        /// <summary>層 level（1 以上）の板の区画 (gx, gy) が光の井戸か（設計図と同じ規則。負の番号も 0〜3 の剰余）。</summary>
        public static bool IsWell(int gx,int gy,int level)=>(((gx+gy+level)%4)+4)%4==0;

        /// <summary>層 level（1 以上）の板の区画 (gx, gy) に板があるか。</summary>
        public bool HasPlate(int gx,int gy,int level)=>level>=1&&level<this.levels.Length&&this.CellInCity(gx,gy)&&!IsWell(gx,gy,level);

        private void CellRange(int ix,int iy,out int g0,out int g1,out int h0,out int h1){
            g0=(int)Math.Floor(ix*TileSize/this.pitch)-1;g1=(int)Math.Ceiling((ix+1)*TileSize/this.pitch)+1;
            h0=(int)Math.Floor(iy*TileSize/this.pitch)-1;h1=(int)Math.Ceiling((iy+1)*TileSize/this.pitch)+1;
        }

        /// <summary>区画 (ix, iy) の板（層 1 以上）。高さは地面から、板の上面が層の高さ。</summary>
        public List<Block> Plates(int ix,int iy){
            var result=new List<Block>();
            this.CellRange(ix,iy,out int g0,out int g1,out int h0,out int h1);
            for(int level=1;level<this.levels.Length;level++){
                for(int gx=g0;gx<=g1;gx++){
                    for(int gy=h0;gy<=h1;gy++){
                        double x=gx*this.pitch,y=gy*this.pitch;
                        if(!InTile(x,y,ix,iy)||!this.HasPlate(gx,gy,level)){continue;}
                        result.Add(new Block(x,y,this.levels[level]-this.thickness,this.levels[level],this.plateSize,this.plateSize,level));
                    }
                }
            }
            return result;
        }

        /// <summary>区画 (ix, iy) の柱（地面から最上層の板の上面まで。足元は埋める）。</summary>
        public List<Block> Pylons(int ix,int iy){
            var result=new List<Block>();
            double top=this.levels[this.levels.Length-1];
            int p0=(int)Math.Floor(ix*TileSize/this.pylonSpacing),p1=(int)Math.Ceiling((ix+1)*TileSize/this.pylonSpacing);
            int q0=(int)Math.Floor(iy*TileSize/this.pylonSpacing),q1=(int)Math.Ceiling((iy+1)*TileSize/this.pylonSpacing);
            for(int px=p0;px<=p1;px++){
                for(int py=q0;py<=q1;py++){
                    double x=px*this.pylonSpacing,y=py*this.pylonSpacing;
                    if(!InTile(x,y,ix,iy)||Math.Sqrt(x*x+y*y)>this.cityRadius-this.pitch){continue;}
                    result.Add(new Block(x,y,-FootingDepth,top,this.pylonWidth,this.pylonWidth,0));
                }
            }
            return result;
        }

        /// <summary>
        /// 区画 (ix, iy) の建物。板の区画ごとに SubCells × SubCells の小区画に分け、BuildingChance の確率で 1 棟を置きます（重ならない）。
        /// 地面の層は都市の中のどこでも、上の層は板の上だけ（板の縁から 15 m 内側）。柱に掛かる小区画には置きません。
        /// 高さは BuildingMinHeight 〜 上の層の板の下面より HeadRoom 低い所まで（最上層は TopLevelMaxHeight まで）。
        /// </summary>
        public List<Block> Buildings(int ix,int iy){
            var result=new List<Block>();
            this.CellRange(ix,iy,out int g0,out int g1,out int h0,out int h1);
            double sub=this.pitch/SubCells;
            for(int level=0;level<this.levels.Length;level++){
                double floor=this.levels[level];
                double ceiling=level+1<this.levels.Length?this.levels[level+1]-this.thickness-HeadRoom:floor+TopLevelMaxHeight;
                for(int gx=g0;gx<=g1;gx++){
                    for(int gy=h0;gy<=h1;gy++){
                        if(!this.CellInCity(gx,gy)){continue;}
                        if(level>0&&!this.HasPlate(gx,gy,level)){continue;}
                        var random=new AsteriaRandom(AsteriaHash.Hash4((uint)gx,(uint)gy,(uint)level,this.seed^0x1A7Eu));
                        for(int sx=0;sx<SubCells;sx++){
                            for(int sy=0;sy<SubCells;sy++){
                                double chance=random.Next(),w=random.Range(BuildingMin,BuildingMax),d=random.Range(BuildingMin,BuildingMax);
                                double jx=random.Next(),jy=random.Next(),h=random.Range(BuildingMinHeight,ceiling-floor);
                                if(chance>=BuildingChance){continue;}
                                // 小区画の中（板の縁から 15 m 内側）に収める
                                double lo=-this.pitch/2+15,hi=this.pitch/2-15;
                                double sx0=Math.Max(lo,-this.pitch/2+sx*sub),sx1=Math.Min(hi,-this.pitch/2+(sx+1)*sub);
                                double sy0=Math.Max(lo,-this.pitch/2+sy*sub),sy1=Math.Min(hi,-this.pitch/2+(sy+1)*sub);
                                w=Math.Min(w,sx1-sx0);d=Math.Min(d,sy1-sy0);
                                double x=gx*this.pitch+sx0+w/2+jx*(sx1-sx0-w),y=gy*this.pitch+sy0+d/2+jy*(sy1-sy0-d);
                                if(!InTile(x,y,ix,iy)||this.NearPylon(x,y,w,d)){continue;}
                                double y0=level==0?-FootingDepth:floor-1;
                                result.Add(new Block(x,y,y0,floor+h,w,d,level));
                            }
                        }
                    }
                }
            }
            return result;
        }

        /// <summary>足元（中心 x・y、大きさ w × d）が柱から 10 m 以内に掛かるか。</summary>
        private bool NearPylon(double x,double y,double w,double d){
            double px=Math.Round(x/this.pylonSpacing)*this.pylonSpacing,py=Math.Round(y/this.pylonSpacing)*this.pylonSpacing;
            double gap=this.pylonWidth/2+10;
            return Math.Abs(x-px)<w/2+gap&&Math.Abs(y-py)<d/2+gap;
        }

        /// <summary>区画 (ix, iy) の置き方: 原点（天体座標、m。中心の地面）と回転（X 東・Y 上・Z 北）、地面の高さ（m）。</summary>
        public void TilePose(int ix,int iy,out double x,out double y,out double z,out Quaternion rotation,out double ground){
            TileCenter(ix,iy,out double px,out double py);
            this.Direction(px,py,out double ux,out double uy,out double uz);
            ground=this.height.SampleHeightMeters(ux,uy,uz);
            double r=this.radius+ground;
            x=ux*r;y=uy*r;z=uz*r;
            // 都市の北を区画の接平面へ射影した向き
            double dot=this.nx*ux+this.ny*uy+this.nz*uz;
            var north=new Vector3((float)(this.nx-ux*dot),(float)(this.ny-uy*dot),(float)(this.nz-uz*dot));
            rotation=Quaternion.LookRotation(north,new Vector3((float)ux,(float)uy,(float)uz));
        }

        /// <summary>区画 (ix, iy) を局所座標で組み立てます（名所の材質の部位。板は上面が明るい床、下面が金の灯り、側面が暗い金属）。</summary>
        public AsteriaMeshKit BuildTile(int ix,int iy){
            var kit=new AsteriaMeshKit();
            TileCenter(ix,iy,out double tx,out double ty);
            foreach(Block b in this.Plates(ix,iy)){this.AddBox(kit,b,tx,ty,AsteriaPart.Dark,AsteriaPart.Light,AsteriaPart.Gold);}
            foreach(Block b in this.Pylons(ix,iy)){this.AddBox(kit,b,tx,ty,AsteriaPart.Dark,AsteriaPart.Dark,AsteriaPart.Dark);}
            foreach(Block b in this.Buildings(ix,iy)){this.AddBox(kit,b,tx,ty,AsteriaPart.Structure,AsteriaPart.Light,AsteriaPart.Dark);}
            return kit;
        }

        /// <summary>箱を局所座標（X 東・Y 上・Z 北、区画の中心から）で加えます。底面は bottomPart（地面の物は底面を作らない）。</summary>
        private void AddBox(AsteriaMeshKit kit,Block b,double tx,double ty,AsteriaPart sidePart,AsteriaPart topPart,AsteriaPart bottomPart){
            float x0=(float)(b.X-b.SizeX/2-tx),x1=(float)(b.X+b.SizeX/2-tx);
            float z0=(float)(b.Y-b.SizeY/2-ty),z1=(float)(b.Y+b.SizeY/2-ty);
            float y0=(float)b.Y0,y1=(float)b.Y1;
            var p000=new Vector3(x0,y0,z0);var p100=new Vector3(x1,y0,z0);var p110=new Vector3(x1,y0,z1);var p010=new Vector3(x0,y0,z1);
            var p001=new Vector3(x0,y1,z0);var p101=new Vector3(x1,y1,z0);var p111=new Vector3(x1,y1,z1);var p011=new Vector3(x0,y1,z1);
            kit.Quad(p000,p100,p101,p001,Vector3.back,sidePart);
            kit.Quad(p100,p110,p111,p101,Vector3.right,sidePart);
            kit.Quad(p110,p010,p011,p111,Vector3.forward,sidePart);
            kit.Quad(p010,p000,p001,p011,Vector3.left,sidePart);
            kit.Quad(p001,p101,p111,p011,Vector3.up,topPart);
            if(b.Y0>0){kit.Quad(p000,p010,p110,p100,Vector3.down,bottomPart);}
        }
    }
}
