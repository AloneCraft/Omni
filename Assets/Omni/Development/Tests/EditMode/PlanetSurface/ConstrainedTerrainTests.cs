using System;
using NUnit.Framework;

namespace Omni.PlanetSurface.Tests{
    /// <summary>月面の自然地形が元の標高と連続した傾斜を保持する契約です。</summary>
    public sealed class ConstrainedTerrainTests{
        [Test]
        public void GlobalInterpolation_HasContinuousSlopeAtSampleColumns(){
            var data=new float[32];
            for(int y=0;y<4;y++){
                for(int x=0;x<8;x++){
                    data[y*8+x]=(float)(100*Math.Sin(x*1.7));
                }
            }
            var source=new EquirectangularHeightSource(data,8,4,null,0,0,0,1000,0);
            double longitude=((3.5/8)-0.5)*2*Math.PI;
            const double epsilon=1e-6;
            double center=At(source,longitude,0);
            double left=(center-At(source,longitude-epsilon,0))/epsilon;
            double right=(At(source,longitude+epsilon,0)-center)/epsilon;
            Assert.That(left,Is.EqualTo(right).Within(0.01),"元サンプルの左右で傾斜が連続すること");
        }

        private static double At(IPlanetSurfaceHeightSource source,double longitude,double latitude){
            return source.SampleHeightMeters(Math.Sin(longitude)*Math.Cos(latitude),
                Math.Cos(longitude)*Math.Cos(latitude),Math.Sin(latitude));
        }
    }
}
