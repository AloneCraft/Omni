using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;

namespace Omni.EarthToMoon2.Tests{
    /// <summary>
    /// Playerの受入(EarthToMoon2PlayerAcceptance)の集計を検証します。受入の合否(p95/p99、NaNなし、黒くない)はこの集計の値で判断するため、
    /// 百分位の順位、しきい値を超えたフレームの数、NaN/Infの検出、sRGBへの変換が正しい必要があります。
    /// </summary>
    public sealed class EarthToMoon2PlayerAcceptanceTests{
        [Test]
        public void MeasureImage(){
            {
                //線形の値はsRGBへ符号化してから輝度と黒い画素を数える
                var pixels=new[]{new Color(0,0,0,1),new Color(1,1,1,1),new Color(0.214f,0.214f,0.214f,1),new Color(0.0001f,0,0,1)};
                var encoded=new Color32[pixels.Length];
                var statistics=EarthToMoon2PlayerAcceptance.MeasureImage(pixels,true,encoded);
                Assert.That(statistics.NonFinite,Is.EqualTo(0));
                Assert.That(encoded[1],Is.EqualTo(new Color32(255,255,255,255)));
                Assert.That(encoded[2].r,Is.InRange((byte)126,(byte)129));
                Assert.That(statistics.BlackFraction,Is.EqualTo(0.5).Within(1e-9));
            }
            {
                //NaNとInfは数え、黒として書く
                var pixels=new[]{new Color(float.NaN,0,0,1),new Color(0,float.PositiveInfinity,0,1),new Color(0.5f,0.5f,0.5f,1)};
                var encoded=new Color32[pixels.Length];
                var statistics=EarthToMoon2PlayerAcceptance.MeasureImage(pixels,false,encoded);
                Assert.That(statistics.NonFinite,Is.EqualTo(2));
                Assert.That(encoded[0],Is.EqualTo(new Color32(0,0,0,255)));
                Assert.That(encoded[2].r,Is.EqualTo(128));
                Assert.That(statistics.BlackFraction,Is.EqualTo(2.0/3).Within(1e-9));
            }
            {
                //空の画像は0
                var statistics=EarthToMoon2PlayerAcceptance.MeasureImage(new Color[0],true,new Color32[0]);
                Assert.That(statistics.MeanLuminance,Is.EqualTo(0));
            }
        }

        [Test]
        public void Summarize(){
            {
                //1〜100msの100フレーム: p95は95番目、p99は99番目、16.7ms超は84、20ms超は80
                var frames=new List<double>();
                for(int i=100;i>=1;i--){frames.Add(i);}
                var summary=EarthToMoon2PlayerAcceptance.Summarize("test",frames,new List<double>());
                Assert.That(summary.frames,Is.EqualTo(100));
                Assert.That(summary.p50Ms,Is.EqualTo(50));
                Assert.That(summary.p95Ms,Is.EqualTo(95));
                Assert.That(summary.p99Ms,Is.EqualTo(99));
                Assert.That(summary.maxMs,Is.EqualTo(100));
                Assert.That(summary.meanMs,Is.EqualTo(50.5).Within(1e-9));
                Assert.That(summary.over16_7Ms,Is.EqualTo(84));
                Assert.That(summary.over20Ms,Is.EqualTo(80));
                Assert.That(summary.gpuSamples,Is.EqualTo(0));
                Assert.That(summary.gpuMeanMs,Is.EqualTo(-1));
            }
            {
                //GPU時間は取れたフレームだけで集計する
                var summary=EarthToMoon2PlayerAcceptance.Summarize("gpu",new List<double>{10,12},new List<double>{4,6});
                Assert.That(summary.gpuSamples,Is.EqualTo(2));
                Assert.That(summary.gpuMeanMs,Is.EqualTo(5).Within(1e-9));
                Assert.That(summary.gpuP95Ms,Is.EqualTo(6));
            }
        }

        [Test]
        public void Percentile(){
            {
                //最近傍順位(ceil(p·N)番目)
                var sorted=new double[]{1,2,3,4,5,6,7,8,9,10};
                Assert.That(EarthToMoon2PlayerAcceptance.Percentile(sorted,0.95),Is.EqualTo(10));
                Assert.That(EarthToMoon2PlayerAcceptance.Percentile(sorted,0.5),Is.EqualTo(5));
                Assert.That(EarthToMoon2PlayerAcceptance.Percentile(sorted,0),Is.EqualTo(1));
            }
            {
                //空なら0
                Assert.That(EarthToMoon2PlayerAcceptance.Percentile(new double[0],0.95),Is.EqualTo(0));
            }
        }
    }
}
