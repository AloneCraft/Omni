using System;
using global::VirtualGeometry.World;
using Layout=Omni.EarthToMoon.EarthToMoonIslandLayout;

namespace Omni.EarthToMoon{
    /// <summary>
    /// 島の高さ格子(EarthToMoonIslandGeneratorの生成物)を、地球の高さ正本へ重ねる上書き層です(VGの重ね書き層 <see cref="PlanetLayeredHeightProvider"/> の層)。
    /// 天体座標(+Z北極、+Y経度0、+X東経90度)でアンカー(緯度0、経度-150)を中心に置き、東・北の弧長で格子を読みます。
    /// パッド(半径920m)は格子の補間に関係なく解析的に海抜12mへ揃えます。
    /// flattenSeaFloorがtrueなら海底を海面0で頭打ちにします。海面メッシュ(P5)ができるまでは地表そのものが海面を兼ね、
    /// 水域は地表シェーダーが島の高さテクスチャから水として塗るためです。
    /// 状態を持たないので、複数のスレッドから同時に呼べます(heights も同時に読めること)。
    /// </summary>
    public sealed class EarthToMoonIslandHeight:IPlanetHeightOverride{
        private readonly PlanetLocalHeightOverride layer;
        private readonly Func<int,float> heights;
        private readonly bool flattenSeaFloor;
        public string CacheIdentity=>this.layer.CacheIdentity;
        public double MaximumAbsoluteHeightMeters=>this.layer.MaximumAbsoluteHeightMeters;

        /// <param name="radius">地球の基準半径(メートル)。</param>
        /// <param name="heights">Layout.Resolution四方の海抜メートル(行優先、南から北)。寿命中は不変である必要があります。</param>
        /// <param name="contentHash">heightsの内容hash。キャッシュ識別子に入ります。</param>
        /// <param name="flattenSeaFloor">trueで海底を海面0で頭打ちにします。</param>
        public EarthToMoonIslandHeight(double radius,Func<int,float> heights,string contentHash,bool flattenSeaFloor){
            this.heights=heights??throw new ArgumentNullException(nameof(heights));
            this.flattenSeaFloor=flattenSeaFloor;
            double bound=Math.Max(Layout.MaximumHeightMeters,-Layout.MinimumHeightMeters);
            string identity=FormattableString.Invariant($"island-v{Layout.GeneratorVersion}|{contentHash}|flatten={flattenSeaFloor}|pad={Layout.PadRadiusMeters:R},{Layout.PadBlendMeters:R}");
            this.layer=new PlanetLocalHeightOverride(radius,AnchorDirection(),AnchorEast(),Layout.HalfExtentMeters,Layout.HalfExtentMeters,
                Layout.FeatherMeters,this.Sample,bound,identity,true);
        }

        public PlanetHeightBlend Sample(double unitX,double unitY,double unitZ)=>this.layer.Sample(unitX,unitY,unitZ);
        public PlanetHeightBlend Sample(PlanetDouble3 direction)=>this.layer.Sample(direction.X,direction.Y,direction.Z);

        /// <summary>島座標(東、北の弧長メートル)の海抜メートルです。</summary>
        public double Sample(double east,double north){
            double h=Layout.SampleBicubic(this.heights,Layout.Resolution,Layout.GridX(east),Layout.GridY(north));
            double pad=Layout.PadWeight(east,north);
            h+=(EarthToMoonRideModel.EarthPadElevation-h)*pad;
            if(this.flattenSeaFloor&&h<0){h=0;}
            return h;
        }

        /// <summary>天体座標でのアンカー方向(緯度0、経度EarthLongitude)。</summary>
        public static PlanetDouble3 AnchorDirection(){
            double lon=EarthToMoonRideModel.EarthLongitude*Math.PI/180;
            return new PlanetDouble3(Math.Sin(lon),Math.Cos(lon),0);
        }
        /// <summary>天体座標でのアンカーの東向き単位ベクトル。</summary>
        public static PlanetDouble3 AnchorEast(){
            double lon=EarthToMoonRideModel.EarthLongitude*Math.PI/180;
            return new PlanetDouble3(Math.Cos(lon),-Math.Sin(lon),0);
        }
    }
}
