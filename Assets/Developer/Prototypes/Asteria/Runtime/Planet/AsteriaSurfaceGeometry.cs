using System;
using UnityEngine;
using global::VirtualGeometry.Omni;
using global::VirtualGeometry.World;
using VirtualizedGeometry;

namespace Omni.Asteria{
    /// <summary>
    /// 惑星と衛星の地表を、Earth と同じ汎用メッシュ VG(<see cref="PlanetMeshGeometrySource"/> と <see cref="VirtualGeometryGeometryRenderer"/>)へつなぐ共通の配線です。
    /// 高さは呼び出し側の供給元(<see cref="IThreadSafePlanetHeightProvider"/>)、表示は呼び出し側の材質(.vgshader)です。
    /// </summary>
    internal static class AsteriaSurfaceGeometry{
        /// <summary>1 辺の quad の数(Cell の格子の分割数。Earth と同じ)。</summary>
        private const double QuadsPerCellSide=64.0;

        /// <summary>Cell の quad の弧長(メートル)。階層が 1 つ深いと半分になる。</summary>
        public static float QuadArcMeters(double radius,int level)=>(float)(Math.PI*0.5*radius*Math.Pow(2.0,-level)/QuadsPerCellSide);

        /// <summary>供給元を作り、描画器へ設定します。失敗したら例外を投げます。poolCapacity は常駐させる Cell の数、drawSlots は 1 つの視点で同時に描ける Cell の数。
        /// 1 つの Cell あたり、頂点(約 44 B × 4,225)の分の GPU メモリを予約するので、地表が複数ある Scene は小さく割り振る(VG の GPU 予算は全体で 1 GiB)。</summary>
        public static PlanetMeshGeometrySource Connect(VirtualGeometryGeometryRenderer renderer,OmniPlanetPlacement placement,IThreadSafePlanetHeightProvider heights,Material material,double radius,int maximumLevel,float targetPixels,int poolCapacity,int drawSlots){
            if(renderer==null){throw new ArgumentNullException(nameof(renderer));}
            var source=new PlanetMeshGeometrySource(heights,null,null,placement,(float)radius,maximumLevel,key=>QuadArcMeters(radius,key.Level));
            source.MaximumPublicationRegions=drawSlots;
            renderer.Configure(source,material,poolCapacity,targetPixels,maximumDrawGroups:drawSlots);
            return source;
        }
    }
}
