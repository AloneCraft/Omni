using System;
using System.Collections.Generic;

namespace Omni.SolarSystem.Ephemeris{
    /// <summary>
    /// SolarSystem デモが扱う天体。0〜9 は IauRotationTable と SolarSystemFrame の配列の添字と一致し、値を変えません。
    /// 10〜28 は主要な衛星 19 個（惑星の外側へ、各惑星系は内側から外側の順）で、<see cref="SolarBodies.Total"/> が全数です。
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
        /// <summary>
        /// 暦・姿勢の配列（<c>SolarSystemFrame</c>、<c>IauRotationTable</c>）が持つ天体の数（太陽・惑星・月）。
        /// 衛星 19 個を加えた全数は <see cref="Total"/> で、衛星を配列へ載せる段階（Scene へ追加するとき）に <see cref="All"/> とともに広げます。
        /// </summary>
        public const int Count=10;
        /// <summary>太陽・惑星・月・衛星を合わせた天体の数（<see cref="SolarBody"/> の値の個数）。</summary>
        public const int Total=29;
        /// <summary>表示順（太陽から外側へ、月は地球の次）の太陽・惑星・月です。</summary>
        public static readonly SolarBody[] All={
            SolarBody.Sun,SolarBody.Mercury,SolarBody.Venus,SolarBody.Earth,SolarBody.Moon,
            SolarBody.Mars,SolarBody.Jupiter,SolarBody.Saturn,SolarBody.Uranus,SolarBody.Neptune,
        };
        /// <summary>主要な衛星 19 個（<see cref="SolarBody.Phobos"/> から <see cref="SolarBody.Triton"/>）。月は含みません。</summary>
        public static readonly SolarBody[] Satellites={
            SolarBody.Phobos,SolarBody.Deimos,
            SolarBody.Io,SolarBody.Europa,SolarBody.Ganymede,SolarBody.Callisto,
            SolarBody.Mimas,SolarBody.Enceladus,SolarBody.Tethys,SolarBody.Dione,SolarBody.Rhea,SolarBody.Titan,SolarBody.Iapetus,
            SolarBody.Miranda,SolarBody.Ariel,SolarBody.Umbriel,SolarBody.Titania,SolarBody.Oberon,
            SolarBody.Triton,
        };

        /// <summary>衛星（月を含む）なら true。</summary>
        public static bool IsSatellite(SolarBody body)=>body==SolarBody.Moon||(body>=SolarBody.Phobos&&body<=SolarBody.Triton);

        /// <summary>衛星の親の惑星。太陽と惑星は親を持たないので例外にします。</summary>
        public static SolarBody Parent(SolarBody body){
            if(body==SolarBody.Moon){return SolarBody.Earth;}
            if(body>=SolarBody.Phobos&&body<=SolarBody.Deimos){return SolarBody.Mars;}
            if(body>=SolarBody.Io&&body<=SolarBody.Callisto){return SolarBody.Jupiter;}
            if(body>=SolarBody.Mimas&&body<=SolarBody.Iapetus){return SolarBody.Saturn;}
            if(body>=SolarBody.Miranda&&body<=SolarBody.Oberon){return SolarBody.Uranus;}
            if(body==SolarBody.Triton){return SolarBody.Neptune;}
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
                default:return Array.Empty<SolarBody>();
            }
        }

        /// <summary>NAIF の天体 ID（太陽 10、惑星 n99、月 301、衛星 4xx〜8xx）。</summary>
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
                default:throw new ArgumentOutOfRangeException(nameof(body),body,null);
            }
        }

        private static readonly SolarBody[] EarthSatellites={SolarBody.Moon};
        private static readonly SolarBody[] MarsSatellites={SolarBody.Phobos,SolarBody.Deimos};
        private static readonly SolarBody[] JupiterSatellites={SolarBody.Io,SolarBody.Europa,SolarBody.Ganymede,SolarBody.Callisto};
        private static readonly SolarBody[] SaturnSatellites={SolarBody.Mimas,SolarBody.Enceladus,SolarBody.Tethys,SolarBody.Dione,SolarBody.Rhea,SolarBody.Titan,SolarBody.Iapetus};
        private static readonly SolarBody[] UranusSatellites={SolarBody.Miranda,SolarBody.Ariel,SolarBody.Umbriel,SolarBody.Titania,SolarBody.Oberon};
        private static readonly SolarBody[] NeptuneSatellites={SolarBody.Triton};
    }
}
