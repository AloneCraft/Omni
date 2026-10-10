using System;
using System.Reflection;
using NUnit.Framework;

namespace Omni.PlanetSurface.Tests{
    /// <summary>診断画像を連続フレームへ集中させず、GPU作業寿命より長い間隔へ分散する契約を確認します。</summary>
    public sealed class SurfaceDiagnosticCaptureSequenceTests{
        private static Type SequenceType=>typeof(MoonSurfaceVerification).Assembly.GetType(
            "Omni.PlanetSurface.SurfaceDiagnosticCaptureSequence");

        [Test]
        public void Sequence_DequeuesExactlyOneDiagnosticPerStep(){
            Type type=SequenceType;
            Assert.That(type,Is.Not.Null,"診断描画をフレーム分散するsequenceが必要です。");
            object sequence=Activator.CreateInstance(type);
            MethodInfo begin=type.GetMethod("TryBegin",BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic);
            MethodInfo take=type.GetMethod("TryTake",BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic);
            Assert.That(begin,Is.Not.Null);
            Assert.That(take,Is.Not.Null);
            const string source=@"C:\capture\stage-3.png";
            Assert.That((bool)begin.Invoke(sequence,new object[]{source}),Is.True);
            Assert.That((bool)begin.Invoke(sequence,new object[]{source}),Is.False,
                "進行中のsequenceを別captureで上書きしてはいけません。");
            for(int expected=1;expected<=5;expected++){
                if(expected>1){
                    for(int gap=0;gap<16;gap++){
                        object[] waiting={0,null};
                        Assert.That((bool)take.Invoke(sequence,waiting),Is.False,
                            "BRG/GPU作業を確実に解放できる16フレームを診断描画間に空けます。");
                    }
                }
                object[] arguments={0,null};
                Assert.That((bool)take.Invoke(sequence,arguments),Is.True);
                Assert.That((int)arguments[0],Is.EqualTo(expected));
                Assert.That((string)arguments[1],Is.EqualTo($@"C:\capture\stage-3-diagnostic-{expected}.png"));
            }
            object[] completed={0,null};
            Assert.That((bool)take.Invoke(sequence,completed),Is.False);
        }
    }
}
