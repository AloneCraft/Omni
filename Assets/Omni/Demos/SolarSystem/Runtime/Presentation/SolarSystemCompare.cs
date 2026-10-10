using System;
using System.Collections.Generic;
using Omni.SolarSystem.Ephemeris;

namespace Omni.SolarSystem{
    /// <summary>大きさ比較の組。表示名と説明は文言表の compare.&lt;Id&gt;.name / .text。</summary>
    public sealed class SolarCompareSet{
        public string Id{get;}
        public IReadOnlyList<SolarBody> Bodies{get;}
        public SolarCompareSet(string id,IReadOnlyList<SolarBody> bodies){this.Id=id;this.Bodies=bodies;}
        public string NameId=>"compare."+this.Id+".name";
        public string TextId=>"compare."+this.Id+".text";
    }

    /// <summary>大きさ比較の並べ方の結果。位置は表示用の Unity 座標（メートル）で、各天体は X 軸に沿って左から右へ並ぶ。</summary>
    public sealed class SolarCompareLayout{
        public IReadOnlyList<SolarBody> Bodies{get;}
        public IReadOnlyList<Double3> Positions{get;}
        /// <summary>カメラの位置（行の中心の手前、Z 軸の負の側）。向きは +Z（Unity の標準）。</summary>
        public Double3 CameraPosition{get;}
        public SolarCompareLayout(IReadOnlyList<SolarBody> bodies,IReadOnlyList<Double3> positions,Double3 cameraPosition){
            this.Bodies=bodies;this.Positions=positions;this.CameraPosition=cameraPosition;
        }
    }

    /// <summary>
    /// 大きさ比較: 天体を実寸のまま X 軸に沿って一列に並べる表示用の配置（実際の距離は無視する）。組は 3 つ:
    /// 太陽と惑星（太陽からの順）、惑星と月（大きさの順）、大きな衛星と水星・地球（大きさの順）、準惑星（ケレス・冥王星・カロン）と衛星・月・水星（大きさの順）。
    /// 純粋な計算で、カメラの距離は行全体（左右 5% の余白）と最大の天体（上下、下の HUD が覆う分を除く）が視野に収まるように決めます。
    /// </summary>
    public static class SolarSystemCompare{
        public static IReadOnlyList<SolarCompareSet> Sets{get;}=Build();

        private static SolarCompareSet[] Build(){
            return new[]{
                new SolarCompareSet("SunPlanets",new[]{SolarBody.Sun,SolarBody.Mercury,SolarBody.Venus,SolarBody.Earth,SolarBody.Mars,SolarBody.Jupiter,SolarBody.Saturn,SolarBody.Uranus,SolarBody.Neptune}),
                new SolarCompareSet("PlanetsMoon",BySize(SolarBody.Moon,SolarBody.Mercury,SolarBody.Mars,SolarBody.Venus,SolarBody.Earth,SolarBody.Neptune,SolarBody.Uranus,SolarBody.Saturn,SolarBody.Jupiter)),
                new SolarCompareSet("Moons",BySize(SolarBody.Mercury,SolarBody.Earth,SolarBody.Moon,SolarBody.Io,SolarBody.Europa,SolarBody.Ganymede,SolarBody.Callisto,SolarBody.Titan,SolarBody.Triton,SolarBody.Mars)),
                new SolarCompareSet("Dwarfs",BySize(SolarBody.Ceres,SolarBody.Charon,SolarBody.Pluto,SolarBody.Triton,SolarBody.Europa,SolarBody.Moon,SolarBody.Io,SolarBody.Mercury)),
            };
        }

        private static SolarBody[] BySize(params SolarBody[] bodies){
            var list=new List<SolarBody>(bodies);
            list.Sort((x,y)=>SolarSystemEphemeris.RadiiMeters(x).X.CompareTo(SolarSystemEphemeris.RadiiMeters(y).X));
            return list.ToArray();
        }

        public static SolarCompareSet Find(string id){
            foreach(SolarCompareSet set in Sets){if(string.Equals(set.Id,id,StringComparison.OrdinalIgnoreCase)){return set;}}
            return null;
        }

        /// <summary>土星の環の外縁（赤道半径の倍数）。環が隣の天体に重ならないよう、土星の並びの幅に使う。</summary>
        public const double SaturnRingOuterRadii=2.34;

        /// <summary>並びの幅に使う半径（メートル）。土星は環の外縁まで。</summary>
        public static double ExtentRadius(SolarBody body){
            double radius=SolarSystemEphemeris.RadiiMeters(body).X;
            return body==SolarBody.Saturn?radius*SaturnRingOuterRadii:radius;
        }

        /// <summary>隣どうしの隙間（メートル）: 両者の半径の和の 10% と、最大の半径の 3%。ラベルが重ならない程度に離しつつ、行を長くしすぎない。</summary>
        public static double Gap(double radiusA,double radiusB,double maxRadius)=>0.1*(radiusA+radiusB)+0.03*maxRadius;

        /// <summary>
        /// 組の配置を求めます。verticalFovDegrees と aspect はカメラの縦の視野角と画面の縦横比、bottomOccludedFraction は下端を HUD が覆う高さの比（0〜0.45）。
        /// </summary>
        public static SolarCompareLayout Layout(SolarCompareSet set,double verticalFovDegrees,double aspect,double bottomOccludedFraction){
            if(set==null||set.Bodies.Count==0){throw new ArgumentException("組が空です。",nameof(set));}
            int count=set.Bodies.Count;
            var radii=new double[count];double maxRadius=0;
            for(int i=0;i<count;i++){radii[i]=ExtentRadius(set.Bodies[i]);maxRadius=Math.Max(maxRadius,SolarSystemEphemeris.RadiiMeters(set.Bodies[i]).X);}
            var x=new double[count];
            double cursor=0;
            for(int i=0;i<count;i++){
                if(i>0){cursor+=radii[i-1]+Gap(radii[i-1],radii[i],maxRadius)+radii[i];}
                x[i]=cursor;
            }
            double left=x[0]-radii[0],right=x[count-1]+radii[count-1];
            double centerX=(left+right)*0.5;
            var positions=new Double3[count];
            for(int i=0;i<count;i++){positions[i]=new Double3(x[i]-centerX,0,0);}
            double tanHalf=Math.Tan(verticalFovDegrees*Math.PI/360.0);
            double halfWidth=(right-left)*0.5*1.05;
            double byWidth=halfWidth/(tanHalf*aspect);
            double visibleHeight=1-2*Math.Clamp(bottomOccludedFraction,0,0.45);
            double byHeight=maxRadius*1.1/(tanHalf*visibleHeight);
            double distance=Math.Max(byWidth,byHeight);
            return new SolarCompareLayout(set.Bodies,positions,new Double3(0,0,-distance));
        }
    }
}
