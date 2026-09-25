using NUnit.Framework;
using Omni.EarthToMoon2.Editor;
using UnityEngine;

namespace Omni.EarthToMoon2.Tests{
    /// <summary>
    /// 体積雲の3Dノイズ(EarthToMoon2CloudNoise)を検証します。テクスチャはRepeatで繰り返すので、座標1の周期で継ぎ目がなく、
    /// 同じ座標からは常に同じ値(決定論的)で、各チャンネルは0〜1に収まる必要があります。
    /// </summary>
    public sealed class EarthToMoon2CloudNoiseTests{
        [Test]
        public void Worley(){
            {
                //周期1で繰り返す(テクスチャの継ぎ目がない)
                Assert.That(EarthToMoon2CloudNoise.Worley(1.13f,0.27f,0.61f,8,202u),Is.EqualTo(EarthToMoon2CloudNoise.Worley(0.13f,0.27f,0.61f,8,202u)).Within(1e-4f));
                Assert.That(EarthToMoon2CloudNoise.Worley(0.13f,-0.73f,0.61f,8,202u),Is.EqualTo(EarthToMoon2CloudNoise.Worley(0.13f,0.27f,0.61f,8,202u)).Within(1e-4f));
            }
            {
                //0〜1に収まる
                for(int i=0;i<64;i++){
                    float v=EarthToMoon2CloudNoise.Worley(i*0.137f,i*0.071f,i*0.223f,16,303u);
                    Assert.That(v,Is.InRange(0f,1f));
                }
            }
        }

        [Test]
        public void Perlin(){
            {
                //周期1で繰り返す
                Assert.That(EarthToMoon2CloudNoise.Perlin(1.4f,0.3f,0.8f,4,11u),Is.EqualTo(EarthToMoon2CloudNoise.Perlin(0.4f,0.3f,0.8f,4,11u)).Within(1e-4f));
                Assert.That(EarthToMoon2CloudNoise.Perlin(0.4f,0.3f,1.8f,8,12u),Is.EqualTo(EarthToMoon2CloudNoise.Perlin(0.4f,0.3f,0.8f,8,12u)).Within(1e-4f));
            }
        }

        [Test]
        public void Sample(){
            {
                //同じ座標は同じ値(決定論的)で、全チャンネルが0〜1
                for(int i=0;i<32;i++){
                    float x=i*0.031f,y=i*0.053f,z=i*0.097f;
                    Color a=EarthToMoon2CloudNoise.Sample(x,y,z),b=EarthToMoon2CloudNoise.Sample(x,y,z);
                    Assert.That(a,Is.EqualTo(b));
                    Assert.That(a.r,Is.InRange(0f,1f));Assert.That(a.g,Is.InRange(0f,1f));Assert.That(a.b,Is.InRange(0f,1f));Assert.That(a.a,Is.InRange(0f,1f));
                }
            }
            {
                //テクスチャの両端(x=0とx=1)がつながる
                Color left=EarthToMoon2CloudNoise.Sample(0.0f,0.4f,0.7f),right=EarthToMoon2CloudNoise.Sample(1.0f,0.4f,0.7f);
                Assert.That(right.r,Is.EqualTo(left.r).Within(1e-3f));
                Assert.That(right.g,Is.EqualTo(left.g).Within(1e-3f));
            }
        }
    }
}
