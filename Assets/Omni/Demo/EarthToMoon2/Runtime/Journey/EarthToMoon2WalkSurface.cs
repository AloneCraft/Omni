using System;
using System.Collections.Generic;

namespace Omni.EarthToMoon2{
    /// <summary>
    /// 歩行モード(P10)の施設の歩行面と侵入禁止の体積です。施設の局所座標(メートル、xとzが水平、原点はパッド面または月面の到着点)で、
    /// 上面の高さを持つ柱状の塊の集合として表します。形はEarthToMoon2SceneBuilder.Structuresの生成と同じ寸法・同じ切り欠き規則です
    /// (環状の塊はEarthToMoon2MeshKit.Ringと同じ多角形で、切り欠きも同じ区間単位です)。
    /// 塊の上面は歩ける面で、段差StepHeightMeters(0.5m)より高い塊は壁になります。塊の外側は地形(島・パッド・月面)の上です。
    /// 頭上に浮いた部材(目線より高い位置から始まるもの)は含めません。移動体(客室・船)も含めません。
    /// Unityの物理は使わず、doubleの解析的な判定だけで決めます。
    /// </summary>
    public sealed class EarthToMoon2WalkSurface{
        /// <summary>一歩で上がれる段差(メートル)です。</summary>
        public const double StepHeightMeters=0.5;
        /// <summary>歩いて乗れない塊(塔の柱とフィン、テザーなど)の上面です。中へ入ることも上へ乗ることもできません。</summary>
        public const double SolidHeightMeters=1000;
        private readonly List<Block> blocks=new List<Block>();

        /// <summary>局所座標(x,z)での施設の上面の高さ(メートル、地形の上0)です。</summary>
        public double TopAt(double x,double z){
            double top=0;
            foreach(Block block in this.blocks){
                if(block.Top>top&&block.Contains(x,z)){top=block.Top;}
            }
            return top;
        }

        /// <summary>足元の高さfeet(地形からのメートル)から、(x,z)へ一歩で進めるかを返します。上面が段差より高ければ壁です。</summary>
        public bool CanStep(double feet,double x,double z){
            return this.TopAt(x,z)-feet<=StepHeightMeters;
        }

        /// <summary>地球の地上アンカー(塔、基部、テラス、腕の橋脚、周辺の建屋と車両、搭乗路)です。</summary>
        public static EarthToMoon2WalkSurface EarthAnchor(){
            var s=new EarthToMoon2WalkSurface();
            const double boarding=270,gap=12,core=20;
            // エプロンと外周スカート(AnchorFoundation)
            s.AddRing(48,0,600,900,0.05,0,0);
            s.AddRing(48,0,897,901,0.3,0,0);
            // 段状テラスと胸壁
            s.AddRing(8,22.5,190,430,9,boarding,gap);
            s.AddRing(8,22.5,240,380,17,boarding,gap+2);
            s.AddRing(32,0,428,431,10.2,boarding,gap);
            s.AddRing(32,0,378,381,18.2,boarding,gap+2);
            // 基部の台座(AnchorBase)。段ごとの環を重ね、上面は最も高い環です。
            s.AddRing(16,11.25,core+2,120,14,boarding,gap);
            s.AddRing(16,11.25,core+2,100,32,boarding,gap);
            s.AddRing(16,11.25,core+2,104,35,boarding,gap);
            s.AddRing(16,11.25,core+2,82,48,boarding,gap);
            s.AddRing(16,11.25,core+2,86,51,boarding,gap);
            s.AddRing(16,11.25,core+2,68,64,boarding,gap+4);
            // 台座の上の機械室と、入口の門型フレームの柱
            for(int k=0;k<24;k++){
                double deg=7.5+k*15;if(Math.Abs(DeltaAngle(deg,boarding))<gap+6){continue;}
                s.AddBox(Radial(deg,108),5,3,-deg,23);
            }
            for(int side=-1;side<=1;side+=2){
                double deg=boarding+side*(gap+1.5);
                for(int k=0;k<5;k++){s.AddBox(Radial(deg,40+k*18),1.2,1.2,-deg,48);}
            }
            // 塔(AnchorTowerModule): 芯の8本の柱、地面の環状梁(搭乗路側の面は敷居になる)、フィン8枚(搭乗路側の2枚は下部が開口)
            for(int i=0;i<8;i++){
                double deg=22.5+45*i;
                s.AddBox(Radial(deg,core),0.9,0.9,-deg,SolidHeightMeters);
                s.AddBeam(Radial(deg,core),Radial(deg+45,core),0.45,0.45);
                if(i==5||i==6){continue;}
                // フィンの最下部(外縁110m、厚さ18m)と、同じ高さのリブ帯(芯から111.2m、幅19.6m)の平面形です。
                s.AddBox(Radial(deg,(core-1+111.2)/2),(111.2-(core-1))/2,9.8,-deg,SolidHeightMeters);
            }
            // テザーのリボン(中心)
            s.AddColumn((0,0),1,SolidHeightMeters);
            // 腕の橋脚(下段64m角・上段40m角)、上段のヒンジ、トラスの下端、下段の縁の照明帯
            for(int i=0;i<8;i++){
                double deg=22.5+45*i;
                s.AddBox(Radial(deg,550),32,32,-deg,14);
                s.AddBox(Radial(deg,550),20,20,-deg,22);
                s.AddBox(Radial(deg,550),4.5,9,-deg,26.5);
                s.AddBox(Radial(deg,544),6,6,-deg,SolidHeightMeters);
                s.AddBox(Radial(deg,582.3),0.2,12,-deg,14.8);
            }
            // 照明柱、保守建屋(屋上の機器と配管、扉の庇)、作業車両(搭乗路の方位は置かない)
            for(int i=0;i<20;i++){
                double deg=i*18+9;if(Math.Abs(DeltaAngle(deg,boarding))<8){continue;}
                s.AddColumn(Radial(deg,640),0.7,42);
            }
            for(int i=0;i<8;i++){
                double deg=i*45;if(Math.Abs(DeltaAngle(deg,boarding))<30){continue;}
                var c=Radial(deg,760);double yaw=-deg+90;
                s.AddBox(c,36,15,yaw,19.2);
                for(int k=0;k<4;k++){s.AddBox(Offset(c,yaw,-24+k*16,0),4,4,yaw,23);}
                s.AddBox(Offset(c,yaw,0,-10),34,0.9,yaw,20.1);
                s.AddBox(Offset(c,yaw,-20,14.2),5,0.2,yaw,7);
            }
            for(int i=0;i<14;i++){
                double deg=i*25.7+6;if(Math.Abs(DeltaAngle(deg,boarding))<14){continue;}
                double yaw=-deg+(i%2)*90;
                s.AddBox(Offset(Radial(deg,660+(i%3)*30),yaw,0,-0.125),1.35,4.625,yaw,3.4);
            }
            // 搭乗路(BoardingPlaza): 床(0.4m)と乗降台(0.5m)、両側の手すり(1.5m)
            double cx=EarthToMoon2RideModel.CabinOffset;
            s.AddBox((cx,-48),5,38,0,0.4);
            s.AddBox((cx,-7),2.5,5,0,0.5);
            s.AddBox((cx-5,-48),0.1,38,0,1.5);
            s.AddBox((cx+5,-48),0.1,38,0,1.5);
            return s;
        }

        /// <summary>月面の到着施設(乗降台、鋼板、テザー両脇の柱、テザー)です。</summary>
        public static EarthToMoon2WalkSurface MoonArrival(){
            var s=new EarthToMoon2WalkSurface();
            double cx=EarthToMoon2RideModel.CabinOffset;
            s.AddBox((cx,-2),3,5,0,0.3);
            s.AddBox((cx,-10),1.2,3,0,0.2);
            s.AddBox((-2,0),0.25,0.25,0,14);
            s.AddBox((2,0),0.25,0.25,0,14);
            s.AddColumn((0,0),1,SolidHeightMeters);
            return s;
        }

        private void AddColumn((double X,double Z) center,double radius,double top){this.blocks.Add(new Column(center.X,center.Z,radius,top));}
        private void AddRing(int sides,double offsetDegrees,double inner,double outer,double top,double gapCenter,double gapHalf){this.blocks.Add(new Ring(sides,offsetDegrees,inner,outer,top,gapCenter,gapHalf));}
        // yawDegreesはUnityのQuaternion.Euler(0,yaw,0)と同じ向きです(局所+xが(cos,-sin)方向)。
        private void AddBox((double X,double Z) center,double halfX,double halfZ,double yawDegrees,double top){this.blocks.Add(new Box(center.X,center.Z,halfX,halfZ,yawDegrees,top));}
        /// <summary>2点を結ぶ梁(幅halfWidth*2)の平面形です。</summary>
        private void AddBeam((double X,double Z) a,(double X,double Z) b,double halfWidth,double top){
            double dx=b.X-a.X,dz=b.Z-a.Z,length=Math.Sqrt(dx*dx+dz*dz);
            // 局所+xを梁の方向へ向けるyaw(Unityの向き)です。
            double yaw=-Math.Atan2(dz,dx)*180/Math.PI;
            this.AddBox(((a.X+b.X)/2,(a.Z+b.Z)/2),length/2,halfWidth,yaw,top);
        }

        /// <summary>EarthToMoon2SceneBuilder.Radialと同じ方位(x=cos、z=sin)の点です。</summary>
        private static (double X,double Z) Radial(double degrees,double radius){
            double a=degrees*Math.PI/180;
            return (Math.Cos(a)*radius,Math.Sin(a)*radius);
        }
        /// <summary>Unityのr*new Vector3(x,0,z)と同じく、yaw回転した局所オフセットを足した点です。</summary>
        private static (double X,double Z) Offset((double X,double Z) center,double yawDegrees,double x,double z){
            double a=yawDegrees*Math.PI/180,cos=Math.Cos(a),sin=Math.Sin(a);
            return (center.X+x*cos+z*sin,center.Z-x*sin+z*cos);
        }
        private static double DeltaAngle(double a,double b){
            double d=(b-a)%360;
            if(d>180){d-=360;}
            if(d<-180){d+=360;}
            return d;
        }

        private abstract class Block{
            internal readonly double Top;
            protected Block(double top){this.Top=top;}
            internal abstract bool Contains(double x,double z);
        }
        private sealed class Column:Block{
            private readonly double x,z,radius;
            internal Column(double x,double z,double radius,double top):base(top){this.x=x;this.z=z;this.radius=radius;}
            internal override bool Contains(double px,double pz){
                double dx=px-this.x,dz=pz-this.z;
                return dx*dx+dz*dz<=this.radius*this.radius;
            }
        }
        /// <summary>
        /// EarthToMoon2MeshKit.Ringと同じ多角形の環です。頂点は半径inner/outerの上にあり、辺は頂点を結ぶ直線です。
        /// 切り欠きは区間単位で、区間の両端か中点がgapCenter±gapHalf(未満)に入る区間を丸ごと除きます。
        /// </summary>
        private sealed class Ring:Block{
            private readonly double offset,inner,outer,gapCenter,gapHalf,step,apothem;
            internal Ring(int sides,double offset,double inner,double outer,double top,double gapCenter,double gapHalf):base(top){
                this.offset=offset;this.inner=inner;this.outer=outer;this.gapCenter=gapCenter;this.gapHalf=gapHalf;
                this.step=360d/sides;this.apothem=Math.Cos(this.step*0.5*Math.PI/180);
            }
            internal override bool Contains(double x,double z){
                double azimuth=Math.Atan2(z,x)*180/Math.PI;
                double k=Math.Floor((((azimuth-this.offset)%360+360)%360)/this.step);
                double deg0=this.offset+k*this.step,deg1=deg0+this.step,middle=deg0+this.step*0.5;
                if(this.gapHalf>0&&(this.InGap(deg0)||this.InGap(deg1)||this.InGap(middle))){return false;}
                // 区間の中央方向への射影距離が、内外の辺(頂点半径×cos(区間の半角))の間にあれば環の中です。
                double a=middle*Math.PI/180,d=x*Math.Cos(a)+z*Math.Sin(a);
                return d>=this.inner*this.apothem&&d<=this.outer*this.apothem;
            }
            private bool InGap(double degrees){return Math.Abs(DeltaAngle(degrees,this.gapCenter))<this.gapHalf;}
        }
        private sealed class Box:Block{
            private readonly double x,z,halfX,halfZ,cos,sin;
            internal Box(double x,double z,double halfX,double halfZ,double yawDegrees,double top):base(top){
                this.x=x;this.z=z;this.halfX=halfX;this.halfZ=halfZ;
                double a=yawDegrees*Math.PI/180;this.cos=Math.Cos(a);this.sin=Math.Sin(a);
            }
            internal override bool Contains(double px,double pz){
                // 世界(x,z)を箱の局所へ戻します(UnityのY回転の逆)。
                double dx=px-this.x,dz=pz-this.z;
                double lx=this.cos*dx-this.sin*dz,lz=this.sin*dx+this.cos*dz;
                return Math.Abs(lx)<=this.halfX&&Math.Abs(lz)<=this.halfZ;
            }
        }
    }
}
