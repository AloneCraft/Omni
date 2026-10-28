using NUnit.Framework;
using Omni.SolarSystem.Surface;
public sealed class SolarSurfaceContributionTests{
    [Test]public void CommonBackgroundAndLinesAreExcludedWhileDarkDiskIsDetected(){
        const int width=120,height=100;var off=new byte[width*height*3];
        for(int y=0;y<height;y++)for(int x=0;x<width;x++){
            int i=(y*width+x)*3;byte background=(byte)(x==20&&y==40?90:y==59?55:5);
            off[i]=background;off[i+1]=background;off[i+2]=background;
        }
        bool[] Mask(byte[] on){var result=new bool[width*height];for(int i=0;i<result.Length;i++){int j=i*3;result[i]=SolarSurfaceContribution.Changed(on[j],on[j+1],on[j+2],off[j],off[j+1],off[j+2]);}return result;}
        var same=(byte[])off.Clone();Assert.That(SolarSurfaceVisibility.SupportsTarget(Mask(same),width,height,60,40,20),Is.False,"共通背景だけでは対象なし");
        var withDisk=(byte[])off.Clone();for(int y=0;y<height;y++)for(int x=0;x<width;x++)if((x-60)*(x-60)+(y-59)*(y-59)<=17*17){int j=(y*width+x)*3;withDisk[j]=75;withDisk[j+1]=35;withDisk[j+2]=10;}
        Assert.That(SolarSurfaceVisibility.SupportsTarget(Mask(withDisk),width,height,60,40,20),Is.True,"共通背景上の暗い円板を検出");
    }
}
