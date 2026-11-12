using System;

namespace VirtualGeometry.World{
    /// <summary>
    /// 天体のローカル座標の向きの決め方が、高さの供給元(inner)の決め方と違うときに、方向を回してから inner へ聞く。
    /// inner の方向 = (dot(d, xRow), dot(d, yRow), dot(d, zRow))。行は互いに直交する単位ベクトル(回転)であること。
    /// 例: 北極 +Z・経度 0 が +Y・東経 90 度が +X の天体座標から、<see cref="PlanetEquirectangularHeightProvider"/>(北極 +Y・経度 0 が +X・東経 90 度が +Z)へ聞くには
    /// <see cref="ZNorthYPrimeMeridianToEquirectangular"/>。
    /// </summary>
    public sealed class PlanetAxisMappedHeightProvider:IPlanetShadingHeightProvider,IThreadSafePlanetHeightProvider{
        private readonly IPlanetHeightProvider inner;
        private readonly IPlanetShadingHeightProvider innerShading;
        private readonly double ax,ay,az,bx,by,bz,cx,cy,cz;
        public IPlanetHeightProvider Inner=>this.inner;
        public double MaximumAbsoluteHeightMeters=>this.inner.MaximumAbsoluteHeightMeters;

        public PlanetAxisMappedHeightProvider(IPlanetHeightProvider inner,PlanetDouble3 xRow,PlanetDouble3 yRow,PlanetDouble3 zRow){
            this.inner=inner??throw new ArgumentNullException(nameof(inner));
            if(!(inner is IThreadSafePlanetHeightProvider)){throw new ArgumentException("inner は複数のスレッドから呼べる供給元である必要があります。",nameof(inner));}
            this.innerShading=inner as IPlanetShadingHeightProvider;
            const double tolerance=1e-12;
            if(Math.Abs(PlanetDouble3.Dot(xRow,xRow)-1)>tolerance||Math.Abs(PlanetDouble3.Dot(yRow,yRow)-1)>tolerance||Math.Abs(PlanetDouble3.Dot(zRow,zRow)-1)>tolerance||
                Math.Abs(PlanetDouble3.Dot(xRow,yRow))>tolerance||Math.Abs(PlanetDouble3.Dot(yRow,zRow))>tolerance||Math.Abs(PlanetDouble3.Dot(zRow,xRow))>tolerance||
                PlanetDouble3.Dot(PlanetDouble3.Cross(xRow,yRow),zRow)<0){
                throw new ArgumentException("行は右手系の正規直交(回転)である必要があります。");
            }
            this.ax=xRow.X;this.ay=xRow.Y;this.az=xRow.Z;this.bx=yRow.X;this.by=yRow.Y;this.bz=yRow.Z;this.cx=zRow.X;this.cy=zRow.Y;this.cz=zRow.Z;
        }

        /// <summary>
        /// 北極 +Z・経度 0 が +Y・東経 90 度が +X の天体座標(EarthToMoon の地球、旧 PlanetSurface の規約)から、
        /// 正距円筒の供給元の規約(北極 +Y・経度 0 が +X・東経 90 度が +Z)への回転。inner = (y, z, x)。
        /// </summary>
        public static PlanetAxisMappedHeightProvider ZNorthYPrimeMeridianToEquirectangular(IPlanetHeightProvider inner)=>
            new PlanetAxisMappedHeightProvider(inner,new PlanetDouble3(0,1,0),new PlanetDouble3(0,0,1),new PlanetDouble3(1,0,0));

        /// <summary>天体座標の方向を inner の座標へ回す。</summary>
        public void Map(double x,double y,double z,out double innerX,out double innerY,out double innerZ){
            innerX=x*this.ax+y*this.ay+z*this.az;
            innerY=x*this.bx+y*this.by+z*this.bz;
            innerZ=x*this.cx+y*this.cy+z*this.cz;
        }

        public double SampleHeightMeters(double unitX,double unitY,double unitZ,double spacingMeters){
            this.Map(unitX,unitY,unitZ,out double x,out double y,out double z);
            return this.inner.SampleHeightMeters(x,y,z,spacingMeters);
        }

        public double SampleShadingHeightMeters(double unitX,double unitY,double unitZ,double spacingMeters){
            this.Map(unitX,unitY,unitZ,out double x,out double y,out double z);
            return this.innerShading!=null?this.innerShading.SampleShadingHeightMeters(x,y,z,spacingMeters):this.inner.SampleHeightMeters(x,y,z,spacingMeters);
        }
    }
}
