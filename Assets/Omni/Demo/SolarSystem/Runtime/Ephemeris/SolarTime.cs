using System;

namespace Omni.SolarSystem.Ephemeris{
    /// <summary>
    /// 暦の時刻系。正本は「J2000.0（2000-01-01 12:00:00 TT）からの TT 経過秒」です。
    /// UTC との変換は閏秒表で TT−UTC を求めます（TT=TAI+32.184s）。1972 年より前は閏秒制度がないため
    /// TT−UTC を 42.184s に固定します（暦モデル自体の誤差より十分小さい近似）。TDB と TT の差（2ms 未満）は同一視します。
    /// </summary>
    public static class SolarTime{
        public const double SecondsPerDay=86400.0;
        public const double DaysPerJulianCentury=36525.0;
        public const double J2000JulianDay=2451545.0;
        /// <summary>
        /// デモ全体の有効範囲（1900-01-01 から 2050-12-31 まで、UTC）。惑星（Standish Table 1）と月の級数は 1800〜2050 年、
        /// 衛星の暦（<see cref="SatelliteElementsTable"/>）は 1900〜2050 年なので、全天体に共通する範囲に揃えます。
        /// </summary>
        public static readonly DateTime ValidFromUtc=new DateTime(1900,1,1,0,0,0,DateTimeKind.Utc);
        public static readonly DateTime ValidToUtc=new DateTime(2050,12,31,0,0,0,DateTimeKind.Utc);
        private static readonly DateTime J2000Tt=new DateTime(2000,1,1,12,0,0,DateTimeKind.Utc);
        private const double TtMinusTai=32.184;

        // IERS の閏秒表（UTC の切替日時、切替後の TAI−UTC 秒）。2017-01-01 以降は追加がない。
        private static readonly DateTime[] LeapDates={
            new DateTime(1972,1,1,0,0,0,DateTimeKind.Utc),new DateTime(1972,7,1,0,0,0,DateTimeKind.Utc),
            new DateTime(1973,1,1,0,0,0,DateTimeKind.Utc),new DateTime(1974,1,1,0,0,0,DateTimeKind.Utc),
            new DateTime(1975,1,1,0,0,0,DateTimeKind.Utc),new DateTime(1976,1,1,0,0,0,DateTimeKind.Utc),
            new DateTime(1977,1,1,0,0,0,DateTimeKind.Utc),new DateTime(1978,1,1,0,0,0,DateTimeKind.Utc),
            new DateTime(1979,1,1,0,0,0,DateTimeKind.Utc),new DateTime(1980,1,1,0,0,0,DateTimeKind.Utc),
            new DateTime(1981,7,1,0,0,0,DateTimeKind.Utc),new DateTime(1982,7,1,0,0,0,DateTimeKind.Utc),
            new DateTime(1983,7,1,0,0,0,DateTimeKind.Utc),new DateTime(1985,7,1,0,0,0,DateTimeKind.Utc),
            new DateTime(1988,1,1,0,0,0,DateTimeKind.Utc),new DateTime(1990,1,1,0,0,0,DateTimeKind.Utc),
            new DateTime(1991,1,1,0,0,0,DateTimeKind.Utc),new DateTime(1992,7,1,0,0,0,DateTimeKind.Utc),
            new DateTime(1993,7,1,0,0,0,DateTimeKind.Utc),new DateTime(1994,7,1,0,0,0,DateTimeKind.Utc),
            new DateTime(1996,1,1,0,0,0,DateTimeKind.Utc),new DateTime(1997,7,1,0,0,0,DateTimeKind.Utc),
            new DateTime(1999,1,1,0,0,0,DateTimeKind.Utc),new DateTime(2006,1,1,0,0,0,DateTimeKind.Utc),
            new DateTime(2009,1,1,0,0,0,DateTimeKind.Utc),new DateTime(2012,7,1,0,0,0,DateTimeKind.Utc),
            new DateTime(2015,7,1,0,0,0,DateTimeKind.Utc),new DateTime(2017,1,1,0,0,0,DateTimeKind.Utc),
        };
        private static readonly int[] TaiMinusUtc={10,11,12,13,14,15,16,17,18,19,20,21,22,23,24,25,26,27,28,29,30,31,32,33,34,35,36,37};
        private const double PreLeapTtMinusUtc=42.184;

        /// <summary>UTC 日時での TT−UTC（秒）。</summary>
        public static double TtMinusUtcSeconds(DateTime utc){
            utc=Normalize(utc);
            if(utc<LeapDates[0]){return PreLeapTtMinusUtc;}
            int index=LeapDates.Length-1;
            while(utc<LeapDates[index]){index--;}
            return TaiMinusUtc[index]+TtMinusTai;
        }

        /// <summary>UTC 日時を J2000.0 TT からの TT 経過秒へ変換します。</summary>
        public static double UtcToTtSeconds(DateTime utc){
            utc=Normalize(utc);
            return (utc-J2000Tt).Ticks/(double)TimeSpan.TicksPerSecond+TtMinusUtcSeconds(utc);
        }

        /// <summary>J2000.0 TT からの TT 経過秒を UTC 日時へ変換します（閏秒の切替付近は1秒以内の近似）。</summary>
        public static DateTime TtSecondsToUtc(double ttSeconds){
            if(double.IsNaN(ttSeconds)||double.IsInfinity(ttSeconds)){throw new ArgumentOutOfRangeException(nameof(ttSeconds));}
            DateTime guess=J2000Tt.AddTicks((long)Math.Round((ttSeconds-PreLeapTtMinusUtc)*TimeSpan.TicksPerSecond));
            double offset=TtMinusUtcSeconds(guess);
            return J2000Tt.AddTicks((long)Math.Round((ttSeconds-offset)*TimeSpan.TicksPerSecond));
        }

        /// <summary>TT 経過秒から J2000 からのユリウス世紀（TDB≈TT）。</summary>
        public static double JulianCenturies(double ttSeconds)=>ttSeconds/(SecondsPerDay*DaysPerJulianCentury);
        /// <summary>TT 経過秒から J2000 からの日数（TDB≈TT）。</summary>
        public static double Days(double ttSeconds)=>ttSeconds/SecondsPerDay;
        /// <summary>ユリウス日（TDB/TT）を J2000.0 からの秒へ。</summary>
        public static double JulianDayToSeconds(double julianDay)=>(julianDay-J2000JulianDay)*SecondsPerDay;

        /// <summary>UTC 日時がデモ全体の有効範囲（<see cref="ValidFromUtc"/>〜<see cref="ValidToUtc"/>）内なら true。</summary>
        public static bool IsWithinValidRange(DateTime utc){
            utc=Normalize(utc);
            return utc>=ValidFromUtc&&utc<=ValidToUtc;
        }

        private static DateTime Normalize(DateTime value){
            if(value.Kind==DateTimeKind.Local){return value.ToUniversalTime();}
            if(value.Kind==DateTimeKind.Unspecified){return DateTime.SpecifyKind(value,DateTimeKind.Utc);}
            return value;
        }
    }
}
