using System;
using global::VirtualGeometry.World;

namespace Omni.Asteria{
    /// <summary>
    /// アステリアの地形の高さ（基準半径からのメートル、海面 = 0）。VG の地形（汎用メッシュ VG(PlanetMeshGeometrySource と VirtualGeometryGeometryRenderer)）の高さの供給元として渡し、描画と接地が同じ正本を使います。
    /// 陸と海は配置の規則（AsteriaLayout の L7 の格子の三角形補間）と同じ場から決め、岸はメッシュの間隔に応じた幅でなめらかにします（帯域制限）。
    /// 赤道の環状都市帯・子午線・極の中枢・中央都市区は地面を均し（構造物は別のメッシュで描く）、メガキャニオンは段の下の角を結ぶ斜面に掘り下げます
    /// （段そのものは近景のメッシュ。AsteriaLayout.CanyonTerrainDepth）。
    /// Asteria.unity の Planet（AsteriaPlanetSurface）が作ります。
    /// </summary>
    public sealed class AsteriaHeightSource:IThreadSafePlanetHeightProvider{
        /// <summary>海底の深さ（m）。</summary>
        public const double SeaFloor=-2500;
        /// <summary>陸の台地の基準の高さと起伏（m）。</summary>
        public const double PlateauBase=250,PlateauRelief=1200;
        /// <summary>均した区域の高さ（m）。</summary>
        public const double MeridianBase=200,HubBase=300,CentralBase=300;
        /// <summary>結晶地帯の起伏（m）。</summary>
        public const double CrystalRelief=400;
        /// <summary>岸をなめらかにする最小の幅（m）。</summary>
        public const double MinimumCoastBlend=500;

        private readonly AsteriaLayout layout;
        private readonly double beltHeight,beltHalf;

        /// <summary>寸法表と配置の規則から作ります（地表のシェーダーは同じ規則の格子をテクスチャで受け取ります）。</summary>
        public AsteriaHeightSource(AsteriaWorld world,AsteriaLayout layout){
            if(world==null){throw new ArgumentNullException(nameof(world));}
            this.layout=layout??throw new ArgumentNullException(nameof(layout));
            this.beltHeight=world.Node("megastructures","equatorialBelt","section").Number("plateauHeight");
            this.beltHalf=layout.BeltHalfAngle*layout.Radius;
        }

        /// <inheritdoc/>
        public double MaximumAbsoluteHeightMeters=>6000;

        /// <summary>最も細かい値（網目の間隔 0）の高さ（m）。</summary>
        public double SampleHeightMeters(double unitX,double unitY,double unitZ)=>this.SampleHeightMeters(unitX,unitY,unitZ,0);

        /// <summary>方向（天体座標）と網目の間隔からの高さ（m）。</summary>
        public double SampleHeightMeters(PlanetDouble3 direction,double spacingMeters)=>this.SampleHeightMeters(direction.X,direction.Y,direction.Z,spacingMeters);

        /// <summary>天体座標の方向（長さは問わない）の高さ（m）。spacingMeters はメッシュの間隔（0 は最も細かい値）。状態を持たないので、複数のスレッドから同時に呼べます。</summary>
        public double SampleHeightMeters(double unitX,double unitY,double unitZ,double spacingMeters){
            double h=this.Uncarved(unitX,unitY,unitZ,spacingMeters,out double x,out double y,out double z,out double natural);
            // メガキャニオン（段の下の角を結ぶ斜面。段は近景のメッシュ。幅に比べて間隔が粗いほど浅くする）
            double d=this.layout.CanyonDistance(x,y,z);
            double half=this.layout.CanyonHalfWidth;
            if(d<this.layout.CanyonTerrainHalfWidth){
                double visible=Math.Clamp(2*half/(6*Math.Max(spacingMeters,1)),0,1);
                h-=this.layout.CanyonTerrainDepth(d)*visible;
                natural=0;
            }
            // 地面の微起伏（Virtual Object の R3）。自然の陸だけに入れ、均した区域・峡谷・海には入れない。
            if(natural>0){
                h+=natural*AsteriaMicroRelief.Sample(x,y,z,this.layout.Radius,spacingMeters,this.layout.Seed^0x3A1Du);
            }
            return h;
        }

        /// <summary>
        /// 自然の陸の度合い（0..1）。海・均した区域（環状都市帯、子午線、極の中枢、中央都市区）・峡谷（回廊と斜面）では 0。
        /// 微起伏（AsteriaMicroRelief）と、地面の岩・遺跡の配置（AsteriaGroundScatterModel）が使う。
        /// </summary>
        public double NaturalLand(PlanetDouble3 direction){
            this.Uncarved(direction.X,direction.Y,direction.Z,0,out double x,out double y,out double z,out double natural);
            return this.layout.CanyonDistance(x,y,z)<this.layout.CanyonTerrainHalfWidth?0:natural;
        }

        /// <summary>
        /// 峡谷を掘る前の地面の高さ（m、最も細かい値、天体座標の単位方向）。峡谷の段の踏み面は、この高さから設計の段の深さ
        /// （AsteriaLayout.CanyonTreadDepth）を引いた高さです（台地の起伏に沿う）。
        /// </summary>
        public double SampleUncarvedHeightMeters(double unitX,double unitY,double unitZ){
            return this.Uncarved(unitX,unitY,unitZ,0,out _,out _,out _,out _);
        }

        /// <summary>
        /// 峡谷を掘る前の地面の高さ。natural は自然の陸の度合い（0..1）で、海・均した区域（環状都市帯、子午線、極、中央都市区）・峡谷の回廊では 0。
        /// 微起伏はこの度合いを掛けて足す（構造物の足元と段の基準は平らなまま）。
        /// </summary>
        private double Uncarved(double directionX,double directionY,double directionZ,double spacingMeters,out double x,out double y,out double z,out double natural){
            AsteriaFrames.BodyToLayout(directionX,directionY,directionZ,out x,out y,out z);
            double length=Math.Sqrt(x*x+y*y+z*z);
            x/=length;y/=length;z/=length;
            double blend=Math.Max(2*spacingMeters,MinimumCoastBlend);

            // 陸と海（岸までの符号付きの距離をなめらかに）
            AsteriaCube.Face(x,y,z,out int face,out double a,out double b);
            double coast=this.layout.CoastSignedDistance(face,a,b);
            double landness=SmoothStep(-blend,blend,coast);
            double seaEdge=this.layout.Distance(x,y,z,this.layout.ArtificialSea)-this.layout.ArtificialSea.Radius;
            landness=Math.Min(landness,SmoothStep(-blend,blend,seaEdge));
            // 峡谷の回廊は造成された陸（AsteriaLayout.CanyonCorridorSignedDistance）で、結晶地帯の起伏も入れない
            double corridor=SmoothStep(-blend,blend,this.layout.CanyonCorridorSignedDistance(x,y,z));
            landness=Math.Max(landness,corridor);

            double plateau=PlateauBase+PlateauRelief*AsteriaNoise.Fbm(x,y,z,8.0,4,this.layout.Seed^0x41Du);
            // 結晶地帯（fBm の候補と明示の円）。縁は岸と同じ幅でなめらかに起伏を入れる。
            double crystal=SmoothStep(-blend,blend,this.layout.CrystalSignedDistance(face,a,b));
            foreach(AsteriaLayout.Disc c in this.layout.CrystalFields){
                crystal=Math.Max(crystal,SmoothStep(-blend,blend,c.Radius-this.layout.Distance(x,y,z,c)));
            }
            crystal=Math.Min(crystal,1-corridor);
            if(crystal>0){
                // 鋭い稜線の起伏（帯域制限: 間隔が粗いと均す）
                double ridge=1-Math.Abs(2*AsteriaNoise.Fbm(x,y,z,180.0,3,this.layout.Seed^0xC1Bu)-1);
                double detail=Math.Clamp(1-spacingMeters/2000,0,1);
                plateau+=CrystalRelief*(ridge-0.5)*detail*crystal;
            }
            double h=SeaFloor+(plateau-SeaFloor)*landness;

            // 均す区域（構造物は別のメッシュで描く）
            double lat=Math.Asin(Math.Clamp(z,-1,1));
            double beltWeight=1-SmoothStep(this.beltHalf,this.beltHalf+20000,Math.Abs(lat)*this.layout.Radius);
            h=Lerp(h,this.beltHeight,beltWeight);
            double meridianWeight=1-SmoothStep(this.layout.MeridianHalfWidth,this.layout.MeridianHalfWidth+20000,this.layout.MeridianDistance(x,y,z));
            h=Lerp(h,MeridianBase,meridianWeight);
            double hubWeight=1-SmoothStep(this.layout.HubRadius,this.layout.HubRadius+30000,(Math.PI/2-lat)*this.layout.Radius);
            double southWeight=1-SmoothStep(this.layout.SouthNodeRadius,this.layout.SouthNodeRadius+30000,(Math.PI/2+lat)*this.layout.Radius);
            h=Lerp(h,HubBase,Math.Max(hubWeight,southWeight));
            double centralWeight=1-SmoothStep(AsteriaLayout.CentralCityRadius,AsteriaLayout.CentralCityRadius+20000,this.layout.Distance(x,y,z,this.layout.Spire));
            h=Lerp(h,CentralBase,centralWeight);
            double engineered=Math.Max(Math.Max(beltWeight,meridianWeight),Math.Max(Math.Max(hubWeight,southWeight),centralWeight));
            natural=landness*(1-engineered)*(1-corridor);
            return h;
        }

        private static double SmoothStep(double edge0,double edge1,double x){
            double t=Math.Clamp((x-edge0)/(edge1-edge0),0,1);
            return t*t*(3-2*t);
        }

        private static double Lerp(double a,double b,double t)=>a+(b-a)*t;
    }
}
