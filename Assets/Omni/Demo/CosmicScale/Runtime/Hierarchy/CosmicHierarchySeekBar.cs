using System;

namespace Omni.CosmicScale{
    /// <summary>
    /// 画面下のシークバー（CosmicHierarchyHud）の位置の変換（純関数）。バーは再生位置 u（0〜<see cref="CosmicHierarchyShot.MaxU"/>、場面 1 つが等しい幅）の後に、
    /// 突入の区間（<see cref="PlungeSpan"/> 場面分の幅、固有時 0〜<see cref="CosmicPlungeTrajectory.Duration"/>）を続けます。
    /// 目盛りの名前は段が変わる場面だけに付けます（<see cref="Majors"/>）。
    /// </summary>
    public static class CosmicHierarchySeekBar{
        /// <summary>突入の区間の幅（場面の数）。</summary>
        public const double PlungeSpan=1.5;
        public static double Total=>CosmicHierarchyShot.MaxU+PlungeSpan;

        /// <summary>名前を付ける場面（場面の番号と文言の ID）。突入の区間の名前は <see cref="PlungeLabel"/>（銀河中心の場面は突入の名前と重なるので名前を付けない）。</summary>
        public static readonly (int key,string id)[] Majors={
            (0,"hier.seek.moon"),(1,"hier.seek.earth"),(2,"hier.seek.sun"),(3,"hier.seek.milkyway"),(6,"hier.seek.lens"),(9,"hier.seek.group"),
            (11,"hier.seek.virgo"),(13,"hier.seek.laniakea"),(15,"hier.seek.complex"),(16,"hier.seek.universe"),(18,"hier.seek.return"),
        };
        public const string PlungeLabel="hier.seek.plunge";

        /// <summary>再生位置 u のバーの割合（0..1）。</summary>
        public static double FromU(double u)=>Math.Clamp(u,0,CosmicHierarchyShot.MaxU)/Total;
        /// <summary>突入の固有時（Rs/c）のバーの割合。</summary>
        public static double FromPlunge(double tau,double duration)=>(CosmicHierarchyShot.MaxU+PlungeSpan*Math.Clamp(tau/Math.Max(duration,1e-9),0,1))/Total;
        /// <summary>突入の区間の始まりの割合。</summary>
        public static double PlungeStart=>CosmicHierarchyShot.MaxU/Total;

        /// <summary>バーの割合から、場面の区間なら u を、突入の区間なら固有時を返します（<paramref name="plunge"/> で区別）。</summary>
        public static double ToPosition(double fraction,double duration,out bool plunge){
            double x=Math.Clamp(fraction,0,1)*Total;
            plunge=x>CosmicHierarchyShot.MaxU;
            return plunge?(x-CosmicHierarchyShot.MaxU)/PlungeSpan*duration:x;
        }
    }
}
