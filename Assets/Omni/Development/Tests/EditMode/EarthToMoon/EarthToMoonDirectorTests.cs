using NUnit.Framework;
using UnityEngine;

namespace Omni.EarthToMoon.Tests{
    /// <summary>
    /// EarthToMoonDirectorの再生開始前の表面LODの準備判定を検証します(受入の固定ショットと同じ基準)。
    /// </summary>
    public sealed class EarthToMoonDirectorTests{
        [Test]
        public void SurfaceReady(){
            {
                //要求階層に達して作業が止まれば準備済み
                Assert.That(EarthToMoonDirector.SurfaceReady(16,16,"idle",0),Is.True);
            }
            {
                //要求階層までWarmupLevelDeficit段以内に細分化すれば、作業中でも準備済み(完全な収束は待たない)
                int near=16-EarthToMoonDirector.WarmupLevelDeficit;
                Assert.That(EarthToMoonDirector.SurfaceReady(near,16,"split",0),Is.True);
                Assert.That(EarthToMoonDirector.SurfaceReady(near-1,16,"split",0),Is.False);
            }
            {
                //要求階層から遠くても、葉の数がWarmupStableSeconds変わらなければ準備済み(表示パッチの上限で止まった場合)
                Assert.That(EarthToMoonDirector.SurfaceReady(8,16,"split",EarthToMoonDirector.WarmupStableSeconds),Is.True);
                Assert.That(EarthToMoonDirector.SurfaceReady(8,16,"split",EarthToMoonDirector.WarmupStableSeconds-0.1),Is.False);
            }
            {
                //初期化直後(階層0)は、葉の数が変わらなくても準備済みにしない(Play直後の粗いパッチで再生を始めない)
                Assert.That(EarthToMoonDirector.SurfaceReady(0,16,"select",10),Is.False);
            }
        }

        [Test]
        public void ShouldContinueConverging(){
            //落ち着くまで、実時間の上限に達するまで続ける。上限に達したら未収束でも止める(Editorを固めない)
            Assert.That(EarthToMoonDirector.ShouldContinueConverging(false,0),Is.True);
            Assert.That(EarthToMoonDirector.ShouldContinueConverging(false,EarthToMoonDirector.LockstepFrameTimeoutSeconds-0.01),Is.True);
            Assert.That(EarthToMoonDirector.ShouldContinueConverging(false,EarthToMoonDirector.LockstepFrameTimeoutSeconds),Is.False);
            Assert.That(EarthToMoonDirector.ShouldContinueConverging(true,0),Is.False);
        }

        [Test]
        public void RecordingLockstepTogglesWithoutSurfaces(){
            //表面を持たないDirectorでも切り替えられ、二重の切り替えは何も変えず、切ると既定へ戻る(予算の上書きは表面がある場合だけ)
            var host=new GameObject("EarthToMoonDirectorTests");
            try{
                var director=host.AddComponent<EarthToMoonDirector>();
                Assert.That(director.RecordingLockstep,Is.False);
                director.SetRecordingLockstep(true);
                director.SetRecordingLockstep(true);
                Assert.That(director.RecordingLockstep,Is.True);
                Assert.That(director.LockstepFrames,Is.Zero);
                Assert.That(director.LockstepLastSettled,Is.False);
                director.SetRecordingLockstep(false);
                Assert.That(director.RecordingLockstep,Is.False);
            }finally{Object.DestroyImmediate(host);}
        }
    }
}
