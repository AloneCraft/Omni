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
    [Test]public void RecordedHalfLitDiskUsesPixelCenters(){
        // 160x160 on/off mask crop, lower-left origin; projection is in continuous pixel-edge coordinates.
        byte[] packed=Convert.FromBase64String(
            "AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA"+
            "AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA"+
            "AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA"+
            "AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA"+
            "AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA"+
            "AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAEAAA"+
            "AAAAAAAAAAAAAAAAAAAAAAB+AAAAAAAAAAAAAAAAAAAAAADA/z8AAAAAAAAAAAAAAAAAAAAAAPz/jwcAAAAAAAAAAAAAAAAA"+
            "AAAA///DBwAQAAAAAAAAAAAAAAAAAOD///8PAAAAAAAAAAAAAAAAAAAA+P///w8AAAAAAAAAAAAAAAAAAAD+////BwAAAAAA"+
            "AAAAAAAAAAAAgP////8HAAAAAAAAAAAAAAAAAADA/////wcAAAAAAAAAAAAAAAAAAOD/////BwAAAAAAAAAAAAAAAAAA+P//"+
            "//8DAAAAAAAAAAAAAAAAAAD8/////w8AAAAAAAAAAAAAAAAAAP7/////F4AAAAAAAAAAAAAAAAAA//////8fAAAAAAAAAAAA"+
            "AAAAAID//////x8AAAAAAAAAAAAAAAAAwP//////DwAAAAAAAAAAAAAAAADg//////8HAAAAAAAAAAAAAAAAAPD//////wMA"+
            "AAAAAAAAAAAAAAAA+P//////AwAAAAAAAAAAAAAAAAD8//////8DAAAAAAAAAAAAAAAAAP7//////wcAAAAAAAAAAAAAAAAA"+
            "////////BwAAAAAAAAAAAAAAAID///////8HAAAAAAAAAAAAAAAAgP///////wcAAAAAAAAAAAAAAADA////////BwAAAACA"+
            "AAAAAAAAAOD///////8DAAAAAAAAAAAAAAAA8P///////wcAAAAAAAAAAAAAAADw////////AwAAAAAAAAAAAAAAAPD/////"+
            "//8BAAAAAAAAAAAAAAAA+P///////wcAAAAAAAAAAAAAAAD4////////BwAAAAAAAAAAAAAAAPz///////8PAAAAAAAAAAAA"+
            "AAAA/P///////wcAAAAAAAQAAAAAAAD+////////BwAAAAAgAAAAAAAAAP7///////8PAAAAABAAAAAAAAAA/////////w8A"+
            "AAAAEQAAAAAAAAD/////////DwAAAAAAAAAAAAAAgP////////8HAAAAgAAAAAAAAACA/////////w8AAAAAAgAAAAAAAID/"+
            "////////BwAAAAAAAAAAAAAAwP////////8HAAAAgAAAAAAAAADA/////////wMAAACQAAAAAAAAAMD/////////AQAAADwA"+
            "AAAAAAAAwP////////8BAAAABgAAAAAAAADA/////////wEAAAAAAAAAAAAAAOD///////9/AQAAAAAAAAAAAAAA4P//////"+
            "/38BAAAQAAAAAAAAAADg/////////wEAAAACAAAAAAAAAOD/////////AwAAgAAAAAAAAAAA4P////////8BAAAAAAAAAAAA"+
            "AADg////////fwEAAAAAAAAAAAAAAPD///////9/AAAAAAAAAAAAAAAA8P///////38AAAAAAAAAAAAAAADw////////PwAA"+
            "AAAAAAAAAAAAAPD///////9/AAAAAAAAAAAAAAAA8P///////38AAAAAAAAAAAAAAADw/////////wAAAAAAAAAIAAAAAPD/"+
            "////////AAAAAAAAAAgAAAAA8P///////38AABAAAAAABAAAAADw////////fwAAAAAAAAAAAAAAAPD///////9/AAAAAAAA"+
            "AAAAAAAA8P////////8AAAAAAAAAAQAAAADw////////fwAAAAAAAAABAAAAAPD///////9/AAAAAAAAgAEAAAAA8P//////"+
            "/z8AAAAAAACAAAAAAADg////////HwAAAAAAAEAAAAAAAOD///////8PAAgAQAAARgAAAAAA4P///////z8ABgAgAABDAAAA"+
            "AADg////////PwACAAAAECAAAAAAAOD///////8/AAAAAAAAAAAAAAAA4P///////38AAAAAAAAAAAAAAADg/////////wAA"+
            "AAAAAAAAAAAAAMD/////////AQAAAAAAAAAAAAAAwP////////8BAAAAAAAEAAAAAADA/////////wMAAAAAAAQAAAAAAMD/"+
            "////////BwAAAAAAAAAAAAAAwP////////8PAAAAAAACAAAAAACA///////+/w8AAAAAAAAAAAAAAID///////H/DwCAAAAA"+
            "AAAAAAAAAP//////8f8HAOAAAAAAAAAAAAAA///////5/wMA4AAAAAAAAAAAAAD+//////3/AQAAAAAAAAAAAAAAAP7/////"+
            "v/8BAAAAAAAAAAAAAAAA/P//////AwEAAAAAAAAAAAAAAAD8//////8DAAAAAAAAAAAAAAAAAPj//////wMAAAAAABAAAAAA"+
            "AAAA+P//////AwAAAAAAAAAAAAAAAADw//////8HAAAAAAAAAAAAAAAAAPD//////wcAAAAAAAAAAAAAAAAA4P//////PQAA"+
            "AAAAAAAAAAAAAADg//////8/AAAAAAAAAAAAAAAAAMD//////x8AAAAAAAAAAAAAAAAAgP//////Dx4AAAAAAQAAAAAAAACA"+
            "//////+fFgAAAAABAAAAAAAAAAD//////w8BAAAAgAAAAAAAAAAAAP7/////BwAAAACAAAAAAAAAAAAA/v////83AAAAAAAA"+
            "AAAAAAAAAAD8/////y8BAAAAAAAAAAAAAAAAAPj/////DwEAAAAAAAAAAAAAAAAA8P////8HAAAAAAAAAAAAAAAAAADg////"+
            "/wEAAAAAAAAAAAAAAAAAAMD///8fAAAAAAAAAAAAAAAAAAAAgP///x8AAAAAABgAAAAAAAAAAAAA/v//bwAAAAAAGAAAAAAA"+
            "AAAAAAD8//9/AgAAAAAAAAAAAAAAAAAAAPj///8TAAAAAAQAAAAAAAAAAAAA4P///zMAAAAABAAAAAAAAAAAAADA////MwAA"+
            "AAACAAAAAAAAAAAAAID///8fAAAAAAAAAAAAAAAAAAAAAP7//w8AAAAAAAAAAAAAAAAAAAAA+P//DwAAAAAAAAAAAAAAAAAA"+
            "AADg//8fAAAAAAAAAAAAAAAAAAAAAID//38AAEAAAAAAAAAAAAAAAAAAAP7/fwAABgAAAAAAAAAAAAAAAAAA+P9/AAAAAAAA"+
            "AAAAAAAAAAAAAADA//8AAAAAAAAAAAAAAAAAAAAAAAD4/wAAAAAAAAAAAAAAAAAAAAAAAABwAAAAAAAAAAAAAAAAAAAAAAAA"+
            "AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA"+
            "AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA"+
            "AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA"+
            "AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA"+
            "AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA"+
            "AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA=");
        var mask=new bool[160*160];for(int i=0;i<mask.Length;i++)mask[i]=(packed[i>>3]&(1<<(i&7)))!=0;
        const double radius=59.525291442871094;
        Assert.That(SolarSurfaceVisibility.SupportsTarget(mask,160,160,80,80,radius),Is.True,"recorded body is at the projected location");
        Assert.That(SolarSurfaceVisibility.SupportsTarget(mask,160,160,81,80,radius),Is.False,"the same mask does not justify a shifted projection");
    }
}
