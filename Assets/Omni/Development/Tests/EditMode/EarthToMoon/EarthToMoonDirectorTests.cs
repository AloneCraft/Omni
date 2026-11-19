using Omni.Moon;
using NUnit.Framework;
using UnityEngine;

namespace Omni.EarthToMoon.Tests{
    /// <summary>
    /// EarthToMoonDirectorの再生開始前の表面LODの準備判定を検証します(受入の固定ショットと同じ基準)。
    /// </summary>
    public sealed class EarthToMoonDirectorTests{
        [Test]
        public void TerrainReady(){
            //選ばれたCellがすべて描けて作っているCellが無い状態が、WarmupStableSeconds続けば準備済み
            var settled=new PlanetTerrainDiagnostics(16,200,0,0);
            Assert.That(EarthToMoonDirector.TerrainReady(settled,EarthToMoonDirector.WarmupStableSeconds),Is.True);
            Assert.That(EarthToMoonDirector.TerrainReady(settled,EarthToMoonDirector.WarmupStableSeconds-0.1),Is.False);
            //未準備のCellや作成中のCellがあれば、時間が経っても準備済みにしない
            Assert.That(EarthToMoonDirector.TerrainReady(new PlanetTerrainDiagnostics(16,200,3,0),10),Is.False);
            Assert.That(EarthToMoonDirector.TerrainReady(new PlanetTerrainDiagnostics(16,200,0,2),10),Is.False);
            //初期化直後(何も描いていない)は、準備済みにしない(Play直後の粗い地形で再生を始めない)
            Assert.That(EarthToMoonDirector.TerrainReady(default,10),Is.False);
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
