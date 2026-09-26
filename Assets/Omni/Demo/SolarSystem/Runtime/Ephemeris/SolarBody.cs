namespace Omni.SolarSystem.Ephemeris{
    /// <summary>
    /// SolarSystem デモが表示する天体。並びは IauRotationTable と SolarSystemFrame の配列の添字と一致します。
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
        public const int Count=10;
        /// <summary>表示順（太陽から外側へ、月は地球の次）の全天体です。</summary>
        public static readonly SolarBody[] All={
            SolarBody.Sun,SolarBody.Mercury,SolarBody.Venus,SolarBody.Earth,SolarBody.Moon,
            SolarBody.Mars,SolarBody.Jupiter,SolarBody.Saturn,SolarBody.Uranus,SolarBody.Neptune,
        };
    }
}
