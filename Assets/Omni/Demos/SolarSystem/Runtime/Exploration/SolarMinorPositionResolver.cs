using System;
using Omni.Exploration;
using Omni.SolarSystem.Ephemeris;
using L=Omni.Logical;

namespace Omni.SolarSystem.Exploration{
    /// <summary>SMB1 の同一 row/ID を解決し、Kepler 相対位置だけを Logical の親中心へ加算する。Unity の巨大 float 座標を経由しない。</summary>
    public static class SolarMinorPositionResolver{
        public static bool Matches(SolarExplorationCatalog catalog,ExplorationTarget target){
            if(catalog==null||target==null||target.LegacyBody>=0||target.MinorRow<0||target.MinorRow>=catalog.MinorTable.Count||catalog.MinorId(target.MinorRow)!=target.Id){return false;}
            // 外部から作られた同名/偽 row descriptor で別の対象へ移動しない。
            ExplorationTarget canonical=catalog.Get(target.Id);
            return canonical.MinorRow==target.MinorRow&&canonical.RadiusMeters==target.RadiusMeters;
        }

        /// <summary>描画tableと移動tableの対象行・全minor親を照合する。毎回全件hashを求めず、位置を決める参照連鎖だけを検査する。</summary>
        public static bool MatchesRenderedTable(SolarExplorationCatalog catalog,ExplorationTarget target,SolarMinorBodyTable rendered){
            if(!Matches(catalog,target)||rendered==null||rendered.Count!=catalog.MinorTable.Count){return false;}
            int row=target.MinorRow;
            for(int depth=0;depth<catalog.MinorTable.Count;depth++){
                if(row<0||row>=catalog.MinorTable.Count){return false;}
                var source=catalog.MinorTable[row];var drawing=rendered[row];
                if(!SameRow(source,drawing)){return false;}
                if(source.Parent<SolarMinorBodyTable.MinorParentBase){return source.Parent<0||source.Parent<SolarBodies.Count;}
                row=source.Parent-SolarMinorBodyTable.MinorParentBase;
            }
            return false;
        }

        // 名前/半径/aだけでは、別のe・角度・時刻変化・基準面を持つ同じ行番号を拒否できない。
        private static bool SameRow(in SolarMinorBodyTable.Row a,in SolarMinorBodyTable.Row b)=>
            string.Equals(a.Name,b.Name,StringComparison.Ordinal)&&a.Kind==b.Kind&&a.Flags==b.Flags&&a.Parent==b.Parent&&
            a.SemiMajorAxis==b.SemiMajorAxis&&a.Eccentricity==b.Eccentricity&&a.Inclination==b.Inclination&&
            a.AscendingNode==b.AscendingNode&&a.ArgumentOfPeriapsis==b.ArgumentOfPeriapsis&&a.MeanAnomalyAtJ2000==b.MeanAnomalyAtJ2000&&
            a.MeanMotion==b.MeanMotion&&a.PeriapsisRate==b.PeriapsisRate&&a.NodeRate==b.NodeRate&&
            a.FrameX.Equals(b.FrameX)&&a.FrameZ.Equals(b.FrameZ)&&a.Radius==b.Radius&&a.Albedo==b.Albedo&&a.AbsoluteMagnitude==b.AbsoluteMagnitude;

        /// <summary>既存暦の TT 秒と詳細天体の Logical 位置を使う。未解決/非有限値は false、成功時だけ out position が有効。</summary>
        public static bool TryPosition(SolarExplorationCatalog catalog,ExplorationTarget target,double ttSeconds,Func<SolarBody,L.Vector3> detailedPosition,out L.Vector3 position){
            position=default;
            if(!Matches(catalog,target)||detailedPosition==null||double.IsNaN(ttSeconds)||double.IsInfinity(ttSeconds)){return false;}
            try{return Resolve(catalog,target.MinorRow,ttSeconds,detailedPosition,0,out position);}
            catch(ArithmeticException){position=default;return false;}
        }

        private static bool Resolve(SolarExplorationCatalog catalog,int row,double tt,Func<SolarBody,L.Vector3> detailed,int depth,out L.Vector3 position){
            position=default;
            if(row<0||row>=catalog.MinorTable.Count||depth>catalog.MinorTable.Count){return false;}
            SolarMinorBodyTable.Row element=catalog.MinorTable[row];
            if(!(element.SemiMajorAxis>0)||double.IsInfinity(element.SemiMajorAxis)||!(element.Eccentricity>=0&&element.Eccentricity<1)){return false;}
            Double3 relative;
            try{relative=SolarMinorBodyTable.Position(element,tt).SwapYZ;}
            catch(ArgumentOutOfRangeException){return false;}
            if(!relative.IsFinite){return false;}
            L.Vector3 parent;
            if(element.Parent<0){parent=detailed(SolarBody.Sun);}
            else if(element.Parent<SolarMinorBodyTable.MinorParentBase){
                if(element.Parent>=SolarBodies.Count){return false;}
                parent=detailed((SolarBody)element.Parent);
            }else{
                int parentRow=element.Parent-SolarMinorBodyTable.MinorParentBase;
                if(parentRow<0||parentRow>=catalog.MinorTable.Count){return false;}
                ExplorationTarget descriptor=catalog.Get(catalog.MinorId(parentRow));
                // Pluto/Charon/Ceres の alias は既存詳細暦へ戻す。二重のSMB位置を親中心にしない。
                if(descriptor.LegacyBody>=0){parent=detailed((SolarBody)descriptor.LegacyBody);}
                else if(!Resolve(catalog,parentRow,tt,detailed,depth+1,out parent)){return false;}
            }
            position=SolarSystemMath.Add(parent,SolarSystemMath.Vector(relative));return true;
        }
    }
}
