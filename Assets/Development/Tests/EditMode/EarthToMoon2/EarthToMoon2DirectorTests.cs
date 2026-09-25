using NUnit.Framework;

namespace Omni.EarthToMoon2.Tests{
    /// <summary>
    /// EarthToMoon2Directorの再生開始前の表面LODの準備判定を検証します(受入の固定ショットと同じ基準)。
    /// </summary>
    public sealed class EarthToMoon2DirectorTests{
        [Test]
        public void SurfaceReady(){
            {
                //要求階層に達して作業が止まれば準備済み
                Assert.That(EarthToMoon2Director.SurfaceReady(16,16,"idle",0),Is.True);
            }
            {
                //要求階層までWarmupLevelDeficit段以内に細分化すれば、作業中でも準備済み(完全な収束は待たない)
                int near=16-EarthToMoon2Director.WarmupLevelDeficit;
                Assert.That(EarthToMoon2Director.SurfaceReady(near,16,"split",0),Is.True);
                Assert.That(EarthToMoon2Director.SurfaceReady(near-1,16,"split",0),Is.False);
            }
            {
                //要求階層から遠くても、葉の数がWarmupStableSeconds変わらなければ準備済み(表示パッチの上限で止まった場合)
                Assert.That(EarthToMoon2Director.SurfaceReady(8,16,"split",EarthToMoon2Director.WarmupStableSeconds),Is.True);
                Assert.That(EarthToMoon2Director.SurfaceReady(8,16,"split",EarthToMoon2Director.WarmupStableSeconds-0.1),Is.False);
            }
            {
                //初期化直後(階層0)は、葉の数が変わらなくても準備済みにしない(Play直後の粗いパッチで再生を始めない)
                Assert.That(EarthToMoon2Director.SurfaceReady(0,16,"select",10),Is.False);
            }
        }
    }
}
