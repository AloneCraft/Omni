using System;
using System.Collections.Generic;

namespace Omni.Asteria{
    /// <summary>
    /// 都市の L1 環境（基準実装 仕様/Asteria/city/env.py、設計書 DevelopmentDocs/Plans/AsteriaCityGeneration.md の 2 章 L1）。
    /// 建てられる所・歩ける所・幹線を通せる所の判定と、名所・峡谷の範囲、日照の向き。平面座標はスパイア中心の心射図法です。
    /// </summary>
    public sealed class AsteriaCityEnvironment{
        public readonly AsteriaWorld World;
        public readonly AsteriaNode Plan;
        public readonly double R;
        public readonly CityPoint Spire,Hero,Layered;
        public readonly double PlazaRadius,RegionRadius;
        public readonly CityPoint[] Canyon;
        public readonly double CanyonHalf,CanyonWallOuter,CanyonNoBuild;
        public readonly double HeroClearance,HeroWalkway;
        public readonly CityPoint[] Avenue;
        public readonly double AvenueHalf;
        public readonly double LayeredRadius,LayeredNoBuild;
        public readonly CityPoint DemoCenter;
        public readonly double DemoSize,DemoMargin;
        /// <summary>太陽の高度（ラジアン）と方位（度）。</summary>
        public readonly double SunElevation,SunAzimuth;

        public AsteriaCityEnvironment(AsteriaWorld world){
            this.World=world??throw new ArgumentNullException(nameof(world));
            this.R=world.PlanetRadius;
            this.Plan=world.Node("city","plan");
            AsteriaNode cs=world.Node("landmarks","centralSpire");
            this.Spire=this.FromLatLon(cs.Number("latitudeDeg"),cs.Number("longitudeDeg"));
            double[] rings=cs.Numbers("plazaRingRadii");
            this.PlazaRadius=rings[rings.Length-1];
            this.RegionRadius=this.Plan.Number("regionRadius");
            AsteriaNode mc=world.Node("landmarks","megaCanyon");
            var path=mc.Children("path");
            this.Canyon=new CityPoint[path.Count];
            for(int i=0;i<path.Count;i++){this.Canyon[i]=this.FromLatLon(path[i].Number("latitudeDeg"),path[i].Number("longitudeDeg"));}
            this.CanyonHalf=mc.Number("width")/2;
            this.CanyonWallOuter=this.CanyonHalf+20+200;
            this.CanyonNoBuild=this.CanyonWallOuter+this.Plan.Child("clearances").Number("canyonSetback");
            AsteriaNode ht=world.Node("landmarks","heroTower");
            this.Hero=this.FromLatLon(ht.Number("latitudeDeg"),ht.Number("longitudeDeg"));
            this.HeroClearance=this.Plan.Child("clearances").Number("heroTower");
            this.HeroWalkway=ht.Numbers("walkwayAltitudes")[0];
            AsteriaNode av=world.Node("landmarks","grandAvenue");
            this.Avenue=new[]{
                this.FromLatLon(av.Child("from").Number("latitudeDeg"),av.Child("from").Number("longitudeDeg")),
                this.FromLatLon(av.Child("to").Number("latitudeDeg"),av.Child("to").Number("longitudeDeg")),
            };
            this.AvenueHalf=this.Plan.Child("clearances").Number("avenueWidth")/2;
            AsteriaNode lc=world.Node("landmarks","layeredCity");
            this.Layered=this.FromLatLon(lc.Number("latitudeDeg"),lc.Number("longitudeDeg"));
            this.LayeredRadius=lc.Number("radius");
            this.LayeredNoBuild=this.LayeredRadius+this.Plan.Child("clearances").Number("layered");
            AsteriaNode demo=this.Plan.Child("demo");
            double[] center=demo.Numbers("center");
            this.DemoCenter=new CityPoint(center[0],center[1]);
            this.DemoSize=demo.Number("size");
            this.DemoMargin=demo.Number("margin");
            double hour=this.Plan.Child("sun").Number("localHour");
            this.SunElevation=(90.0-15.0*Math.Abs(hour-12.0))*AsteriaCityMath.DegToRad;
            this.SunAzimuth=hour>=12?270.0:90.0;
        }

        /// <summary>緯度・経度（度）→ 平面座標。x = R tan(経度)、y = R tan(緯度) / cos(経度)。</summary>
        public CityPoint FromLatLon(double latitudeDeg,double longitudeDeg){
            double lat=latitudeDeg*AsteriaCityMath.DegToRad,lon=longitudeDeg*AsteriaCityMath.DegToRad;
            return new CityPoint(this.R*Math.Tan(lon),this.R*Math.Tan(lat)/Math.Cos(lon));
        }

        /// <summary>平面座標 → 緯度・経度（度）。</summary>
        public void ToLatLon(double x,double y,out double latitudeDeg,out double longitudeDeg){
            double lon=Math.Atan(x/this.R);
            double lat=Math.Atan(y*Math.Cos(lon)/this.R);
            latitudeDeg=lat*AsteriaCityMath.RadToDeg;
            longitudeDeg=lon*AsteriaCityMath.RadToDeg;
        }

        public double CanyonDistance(double x,double y){
            double best=double.PositiveInfinity;
            for(int i=0;i+1<this.Canyon.Length;i++){
                double d=AsteriaCityMath.SegDistance(x,y,this.Canyon[i].X,this.Canyon[i].Y,this.Canyon[i+1].X,this.Canyon[i+1].Y);
                if(d<best){best=d;}
            }
            return best;
        }

        public double AvenueDistance(double x,double y)=>AsteriaCityMath.SegDistance(x,y,this.Avenue[0].X,this.Avenue[0].Y,this.Avenue[1].X,this.Avenue[1].Y);

        public double SpireDistance(double x,double y)=>AsteriaCityMath.Hyp(x-this.Spire.X,y-this.Spire.Y);

        /// <summary>建物を置けない理由の ID（置けるなら null）。ENV-1 の範囲。</summary>
        public string Blocked(double x,double y){
            if(this.SpireDistance(x,y)<this.PlazaRadius){return "ENV-1:plaza";}
            if(this.SpireDistance(x,y)>this.RegionRadius){return "ENV-1:outside";}
            if(this.CanyonDistance(x,y)<this.CanyonNoBuild){return "ENV-1:canyon";}
            if(AsteriaCityMath.Hyp(x-this.Layered.X,y-this.Layered.Y)<this.LayeredNoBuild){return "ENV-1:layered";}
            if(AsteriaCityMath.Hyp(x-this.Hero.X,y-this.Hero.Y)<this.HeroClearance){return "ENV-1:heroTower";}
            if(this.AvenueDistance(x,y)<this.AvenueHalf){return "ENV-1:avenue";}
            return null;
        }

        /// <summary>歩ける所（峡谷の縁の壁の内側と、レイヤードシティの中は除く）。</summary>
        public bool Walkable(double x,double y){
            if(this.SpireDistance(x,y)<this.PlazaRadius){return false;}
            if(this.CanyonDistance(x,y)<this.CanyonWallOuter){return false;}
            if(AsteriaCityMath.Hyp(x-this.Layered.X,y-this.Layered.Y)<this.LayeredRadius){return false;}
            return true;
        }

        /// <summary>幹線を通せない所（峡谷は縁の壁まで、広場の中、レイヤードシティの中）。</summary>
        public bool TransitBlocked(double x,double y){
            if(this.SpireDistance(x,y)<this.PlazaRadius-1){return true;}
            if(this.CanyonDistance(x,y)<this.CanyonWallOuter+100){return true;}
            if(AsteriaCityMath.Hyp(x-this.Layered.X,y-this.Layered.Y)<this.LayeredRadius){return true;}
            return false;
        }
    }
}
