using System;

namespace Omni.SolarSystem.Ephemeris{
    /// <summary>天体の GM と質量（NAIF gm_de440.tpc、<see cref="BodyGmTable"/>）。</summary>
    public static class BodyGm{
        /// <summary>万有引力定数（m³/kg/s²、CODATA 2018）。質量 = GM/G の換算にだけ使います。</summary>
        public const double GravitationalConstant=6.67430E-11;

        /// <summary>GM（m³/s²）。惑星は惑星本体のみ（衛星を含みません）。</summary>
        public static double GmM3PerS2(SolarBody body){
            int id=SolarBodies.NaifId(body);
            int index=Array.IndexOf(BodyGmTable.NaifIds,id);
            if(index<0){throw new ArgumentOutOfRangeException(nameof(body),body,"GM の表にありません。");}
            return BodyGmTable.GmKm3PerS2[index]*1e9;
        }

        /// <summary>質量（キログラム、GM/G）。</summary>
        public static double MassKg(SolarBody body)=>GmM3PerS2(body)/GravitationalConstant;

        /// <summary>衛星と親の惑星の GM の和（m³/s²）。衛星の接触軌道の中心天体の GM に使います。</summary>
        public static double SystemGmM3PerS2(SolarBody satellite)=>GmM3PerS2(SolarBodies.Parent(satellite))+GmM3PerS2(satellite);
    }
}
