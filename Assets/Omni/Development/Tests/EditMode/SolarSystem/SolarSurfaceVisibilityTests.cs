using System;
using NUnit.Framework;
using Omni.SolarSystem.Surface;
public sealed class SolarSurfaceVisibilityTests{
    const int W=120,H=100;const double Cx=60,Cy=40,R=20;
    static bool[] Image(){return new bool[W*H];}
    static void Disk(bool[] a,int cx,int cy,int radius,int r,int g,int b){for(int y=0;y<H;y++)for(int x=0;x<W;x++)if((x-cx)*(x-cx)+(y-cy)*(y-cy)<=radius*radius)a[y*W+x]=r+g+b>=24;}
    static bool Pass(bool[] a)=>SolarSurfaceVisibility.SupportsTarget(a,W,H,Cx,Cy,R);
    [TestCase(35,20,4)][TestCase(9,9,9)]public void DimTargetIsVisible(int r,int g,int b){var a=Image();Disk(a,60,H-1-(int)Cy,17,r,g,b);Assert.That(Pass(a),Is.True);}
    [Test]public void EmptyStarsLineAndWrongLocationFail(){var a=Image();Assert.That(Pass(a),Is.False);Array.Fill(a,true);Assert.That(Pass(a),Is.False);a=Image();a[(H-1-(int)Cy)*W+(int)Cx]=true;Assert.That(Pass(a),Is.False);a=Image();for(int x=35;x<85;x++)a[(H-1-(int)Cy)*W+x]=true;Assert.That(Pass(a),Is.False);a=Image();Disk(a,18,20,12,35,20,4);Assert.That(Pass(a),Is.False);}
    [Test]public void ThickBandAndOffCenterBlobFail(){var a=Image();for(int y=54;y<=64;y++)for(int x=0;x<W;x++)a[y*W+x]=true;Assert.That(Pass(a),Is.False);a=Image();Disk(a,74,59,5,35,20,4);Assert.That(Pass(a),Is.False);}
    [Test]public void InvalidProjectionAndInputFail(){Assert.That(SolarSurfaceVisibility.SupportsTarget(null,W,H,Cx,Cy,R),Is.False);Assert.That(SolarSurfaceVisibility.SupportsTarget(Image(),W,H,1,1,R),Is.False);Assert.That(SolarSurfaceVisibility.SupportsTarget(Image(),W,H,double.NaN,Cy,R),Is.False);}
    [Test]public void ObservedDarkDiskWithCrossingThinLinePassesButLinesBandsAndBackgroundDoNot(){
        int y=H-1-(int)Cy;var crossed=Image();Disk(crossed,(int)Cx,y,17,8,8,8);for(int x=0;x<W;x++)crossed[y*W+x]=true;
        Assert.That(Pass(crossed),Is.True,"the dark lit disk remains detectable after the crossing line is removed from the core");
        var line=Image();for(int x=0;x<W;x++)line[y*W+x]=true;Assert.That(Pass(line),Is.False,"a line without a disk remains rejected");
        var band=Image();for(int by=y-4;by<=y+4;by++)for(int x=0;x<W;x++)band[by*W+x]=true;Assert.That(Pass(band),Is.False,"a broad band remains rejected");
        var background=Image();Array.Fill(background,true);Assert.That(Pass(background),Is.False,"uniform background remains rejected");
        Assert.That(Pass(Image()),Is.False,"empty image remains rejected");
    }
}
