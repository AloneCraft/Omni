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
                //要求階層に達していても作業中なら、葉の数が落ち着くまで待つ
                Assert.That(EarthToMoon2Director.SurfaceReady(16,16,"split",0.5),Is.False);
            }
            {
                //表示パッチの上限で要求階層に届かなくても、葉の数がWarmupStableSeconds変わらなければ準備済み
                Assert.That(EarthToMoon2Director.SurfaceReady(14,16,"split",EarthToMoon2Director.WarmupStableSeconds),Is.True);
                Assert.That(EarthToMoon2Director.SurfaceReady(14,16,"split",EarthToMoon2Director.WarmupStableSeconds-0.1),Is.False);
            }
            {
                //初期化直後(階層0)は、葉の数が変わらなくても準備済みにしない(Play直後の粗いパッチで再生を始めない)
                Assert.That(EarthToMoon2Director.SurfaceReady(0,16,"select",10),Is.False);
            }
        }
    }
}
