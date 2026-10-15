using System;
using System.Collections.Generic;

namespace Omni.SolarSystem.Ephemeris{
    /// <summary>
    /// SolarSystem デモが扱う天体。0〜9 は IauRotationTable と SolarSystemFrame の配列の添字と一致し、値を変えません。
    /// 10〜28 は主要な衛星 19 個（惑星の外側へ、各惑星系は内側から外側の順）、29〜31 は詳しく描く準惑星（冥王星、その衛星カロン、ケレス）で、
    /// <see cref="SolarBodies.Total"/> が全数です（影の配列の上限 32 ちょうど）。
    /// </summary>
    public enum SolarBody{
        Sun=0,
        Mercury=1,
        Venus=2,
        Earth=3,
        Moon=4,
        Mars=5,
        Jupiter=6,
        Saturn=7,
        Uranus=8,
        Neptune=9,
        Phobos=10,
        Deimos=11,
        Io=12,
        Europa=13,
        Ganymede=14,
        Callisto=15,
        Mimas=16,
        Enceladus=17,
        Tethys=18,
        Dione=19,
        Rhea=20,
        Titan=21,
        Iapetus=22,
        Miranda=23,
        Ariel=24,
        Umbriel=25,
        Titania=26,
        Oberon=27,
        Triton=28,
        Pluto=29,
        Charon=30,
        Ceres=31,
    }

    /// <summary>Standish の Table 1 の行。地球の行は地球月系の重心です。</summary>
    internal enum StandishBody{
        Mercury=0,
        Venus=1,
        EarthMoonBarycenter=2,
        Mars=3,
        Jupiter=4,
        Saturn=5,
        Uranus=6,
        Neptune=7,
    }

    public static class SolarBodies{
        /// <summary>太陽・惑星・月・衛星を合わせた天体の数（<see cref="SolarBody"/> の値の個数）。暦・姿勢・Scene の配列の長さです。</summary>
        public const int Count=32;
        /// <summary><see cref="Count"/> の別名（全天体の数）。</summary>
        public const int Total=Count;
        /// <summary>
        /// 表示順の全天体（太陽から外側へ、衛星は親の天体の直後で内側から外側の順）。配列の添字は並びではなく <c>(int)SolarBody</c> です。
        /// </summary>
        public static readonly SolarBody[] All={
            SolarBody.Sun,SolarBody.Mercury,SolarBody.Venus,SolarBody.Earth,SolarBody.Moon,
            SolarBody.Mars,SolarBody.Phobos,SolarBody.Deimos,
            SolarBody.Jupiter,SolarBody.Io,SolarBody.Europa,SolarBody.Ganymede,SolarBody.Callisto,
            SolarBody.Saturn,SolarBody.Mimas,SolarBody.Enceladus,SolarBody.Tethys,SolarBody.Dione,SolarBody.Rhea,SolarBody.Titan,SolarBody.Iapetus,
            SolarBody.Uranus,SolarBody.Miranda,SolarBody.Ariel,SolarBody.Umbriel,SolarBody.Titania,SolarBody.Oberon,
            SolarBody.Neptune,SolarBody.Triton,
            SolarBody.Ceres,SolarBody.Pluto,SolarBody.Charon,
        };
        /// <summary>太陽・惑星・月（従来の 10 天体、表示順）。惑星の一覧・遠景・数字キーなど、衛星を含めない操作に使います。</summary>
        public static readonly SolarBody[] Primary={
            SolarBody.Sun,SolarBody.Mercury,SolarBody.Venus,SolarBody.Earth,SolarBody.Moon,
            SolarBody.Mars,SolarBody.Jupiter,SolarBody.Saturn,SolarBody.Uranus,SolarBody.Neptune,
        };
        /// <summary>詳しく描く準惑星（太陽を回るもの、表示順）。カロンは冥王星の衛星なので含みません。</summary>
        public static readonly SolarBody[] Dwarfs={SolarBody.Ceres,SolarBody.Pluto};
        /// <summary>
        /// 主要な衛星 19 個（<see cref="SolarBody.Phobos"/> から <see cref="SolarBody.Triton"/>）。月とカロンは含みません
        /// （この配列は衛星の暦の表 <c>SatelliteElementsTable</c> の並び）。
        /// </summary>
        public static readonly SolarBody[] Satellites={
            SolarBody.Phobos,SolarBody.Deimos,
            SolarBody.Io,SolarBody.Europa,SolarBody.Ganymede,SolarBody.Callisto,
            SolarBody.Mimas,SolarBody.Enceladus,SolarBody.Tethys,SolarBody.Dione,SolarBody.Rhea,SolarBody.Titan,SolarBody.Iapetus,
            SolarBody.Miranda,SolarBody.Ariel,SolarBody.Umbriel,SolarBody.Titania,SolarBody.Oberon,
            SolarBody.Triton,
        };

        /// <summary>
        /// 球（回転楕円体）ではなく、NASA のモデルの実形状のメッシュで描く天体（Mimas、Phobos、Deimos）。
        /// メッシュは IAU の三軸半径で単位直径へ正規化して持ち、Scale に IAU の直径を入れます。
        /// </summary>
        public static bool HasRealShape(SolarBody body)=>body==SolarBody.Mimas||body==SolarBody.Phobos||body==SolarBody.Deimos;

        /// <summary>衛星（月を含む）なら true。</summary>
        public static bool IsSatellite(SolarBody body)=>body==SolarBody.Moon||body==SolarBody.Charon||(body>=SolarBody.Phobos&&body<=SolarBody.Triton);

        /// <summary>太陽を回る準惑星（ケレス、冥王星）なら true。</summary>
        public static bool IsDwarf(SolarBody body)=>body==SolarBody.Ceres||body==SolarBody.Pluto;

        /// <summary>衛星の親の惑星。太陽と惑星は親を持たないので例外にします。</summary>
        public static SolarBody Parent(SolarBody body){
            if(body==SolarBody.Moon){return SolarBody.Earth;}
            if(body>=SolarBody.Phobos&&body<=SolarBody.Deimos){return SolarBody.Mars;}
            if(body>=SolarBody.Io&&body<=SolarBody.Callisto){return SolarBody.Jupiter;}
            if(body>=SolarBody.Mimas&&body<=SolarBody.Iapetus){return SolarBody.Saturn;}
            if(body>=SolarBody.Miranda&&body<=SolarBody.Oberon){return SolarBody.Uranus;}
            if(body==SolarBody.Triton){return SolarBody.Neptune;}
            if(body==SolarBody.Charon){return SolarBody.Pluto;}
            throw new ArgumentOutOfRangeException(nameof(body),body,"衛星ではありません。");
        }

        /// <summary>惑星の衛星（月を含む、内側から外側）。衛星を持たない惑星は空です。</summary>
        public static IReadOnlyList<SolarBody> SatellitesOf(SolarBody planet){
            switch(planet){
                case SolarBody.Earth:return EarthSatellites;
                case SolarBody.Mars:return MarsSatellites;
                case SolarBody.Jupiter:return JupiterSatellites;
                case SolarBody.Saturn:return SaturnSatellites;
                case SolarBody.Uranus:return UranusSatellites;
                case SolarBody.Neptune:return NeptuneSatellites;
                case SolarBody.Pluto:return PlutoSatellites;
                default:return Array.Empty<SolarBody>();
            }
        }

        /// <summary>NAIF の天体 ID（太陽 10、惑星 n99、月 301、衛星 4xx〜8xx、冥王星 999、カロン 901、ケレス 2000001）。</summary>
        public static int NaifId(SolarBody body){
            switch(body){
                case SolarBody.Sun:return 10;
                case SolarBody.Mercury:return 199;
                case SolarBody.Venus:return 299;
                case SolarBody.Earth:return 399;
                case SolarBody.Moon:return 301;
                case SolarBody.Mars:return 499;
                case SolarBody.Jupiter:return 599;
                case SolarBody.Saturn:return 699;
                case SolarBody.Uranus:return 799;
                case SolarBody.Neptune:return 899;
                case SolarBody.Phobos:return 401;
                case SolarBody.Deimos:return 402;
                case SolarBody.Io:return 501;
                case SolarBody.Europa:return 502;
                case SolarBody.Ganymede:return 503;
                case SolarBody.Callisto:return 504;
                case SolarBody.Mimas:return 601;
                case SolarBody.Enceladus:return 602;
                case SolarBody.Tethys:return 603;
                case SolarBody.Dione:return 604;
                case SolarBody.Rhea:return 605;
                case SolarBody.Titan:return 606;
                case SolarBody.Iapetus:return 608;
                case SolarBody.Miranda:return 705;
                case SolarBody.Ariel:return 701;
                case SolarBody.Umbriel:return 702;
                case SolarBody.Titania:return 703;
                case SolarBody.Oberon:return 704;
                case SolarBody.Triton:return 801;
                case SolarBody.Pluto:return 999;
                case SolarBody.Charon:return 901;
                case SolarBody.Ceres:return 2000001;
                default:throw new ArgumentOutOfRangeException(nameof(body),body,null);
            }
        }

        private static readonly SolarBody[] EarthSatellites={SolarBody.Moon};
        private static readonly SolarBody[] MarsSatellites={SolarBody.Phobos,SolarBody.Deimos};
        private static readonly SolarBody[] JupiterSatellites={SolarBody.Io,SolarBody.Europa,SolarBody.Ganymede,SolarBody.Callisto};
        private static readonly SolarBody[] SaturnSatellites={SolarBody.Mimas,SolarBody.Enceladus,SolarBody.Tethys,SolarBody.Dione,SolarBody.Rhea,SolarBody.Titan,SolarBody.Iapetus};
        private static readonly SolarBody[] UranusSatellites={SolarBody.Miranda,SolarBody.Ariel,SolarBody.Umbriel,SolarBody.Titania,SolarBody.Oberon};
        private static readonly SolarBody[] NeptuneSatellites={SolarBody.Triton};
        private static readonly SolarBody[] PlutoSatellites={SolarBody.Charon};
    }
}
