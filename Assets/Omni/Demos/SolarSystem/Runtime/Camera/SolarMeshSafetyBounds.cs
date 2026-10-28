using System;
using Omni.SolarSystem.Ephemeris;
namespace Omni.SolarSystem{
    /// <summary>SceneBuilderの各軸±0.5正規化とIAU(2a,2c,2b)の静的mesh限定の保守上界。</summary>
    public static class SolarMeshSafetyBounds{
        public static bool TryCanonicalUpper(Double3 radiiMeters,out double upper){
            upper=double.NaN;
            if(!radiiMeters.IsFinite||!(radiiMeters.X>0&&radiiMeters.Y>0&&radiiMeters.Z>0))return false;
            double sum=radiiMeters.X+radiiMeters.Y+radiiMeters.Z;if(!double.IsFinite(sum))return false;
            for(int i=0;i<3;i++)sum=BitConverter.Int64BitsToDouble(BitConverter.DoubleToInt64Bits(sum)+1);
            if(!double.IsFinite(sum))return false;upper=sum;return true;
        }
    }
}
