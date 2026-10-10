using System;
using Omni.SolarSystem.Ephemeris;

namespace Omni.SolarSystem.Tests{
    /// <summary>指定時刻の暦の枠と照明データを、SolarSystemの各テストで共通に作ります。</summary>
    internal static class SolarTestFrames{
        internal static SolarSystemFrame FrameAt(DateTime utc)=>FrameAtTtSeconds(SolarTime.UtcToTtSeconds(utc));

        internal static SolarSystemFrame FrameAt(double jdTdb)=>FrameAtTtSeconds((jdTdb-2451545.0)*86400.0);

        internal static SolarShadingData ShadingAt(DateTime utc){
            var data=new SolarShadingData();
            SolarShadingModel.Compute(FrameAt(utc),SolarSystemLighting.DefaultIntensityAt1Au,SolarSystemLighting.DefaultExposureCompensation,data);
            return data;
        }

        private static SolarSystemFrame FrameAtTtSeconds(double ttSeconds){
            var frame=new SolarSystemFrame();
            SolarSystemEphemeris.Evaluate(ttSeconds,SolarSystemEphemeris.DefaultMoonMassFraction,frame);
            return frame;
        }
    }
}
