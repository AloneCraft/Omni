using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;

namespace Omni.Earth.Tests{
    /// <summary>
    /// 岩の区画の形づくりで、入れ物(<see cref="EarthGroundScatterModel.MeshData"/>)と作業用の配列を使い回しても、
    /// 毎回新しく作った場合と同じ形になること(2026-11-21。GC を減らすために使い回すようにした)。
    /// 前に作った岩の値が残ると、間に別の岩を挟んだ 2 回目で差が出る。
    /// </summary>
    public sealed class EarthRockMeshReuseTests{
        private static List<EarthGroundScatterModel.Rock> Rocks(uint seed,int count){
            var rocks=new List<EarthGroundScatterModel.Rock>();
            for(int i=0;i<count;i++){
                uint s=EarthGroundScatterModel.Mix(seed+(uint)i);
                // 小石から巨礫まで(細かさ 0〜3 の球を全部通す)。足元は区画の中心から数 m の所。
                float radius=i%7==0?2.0f:i%5==0?1.2f:i%3==0?0.5f:0.1f;
                rocks.Add(new EarthGroundScatterModel.Rock(6371000.0+i*0.7,(i%11)*1.3,(i%13)*0.9,radius,0.5f+0.04f*(i%10),0.1f*(i%10),0.3f*i,s));
            }
            return rocks;
        }

        private static void AssertSame(EarthGroundScatterModel.MeshData expected,EarthGroundScatterModel.MeshData actual){
            Assert.That(actual.Positions,Is.EqualTo(expected.Positions),"位置");
            Assert.That(actual.Normals,Is.EqualTo(expected.Normals),"法線");
            Assert.That(actual.Rock,Is.EqualTo(expected.Rock),"岩の値");
            Assert.That(actual.Tone,Is.EqualTo(expected.Tone),"色調");
            Assert.That(actual.Indices,Is.EqualTo(expected.Indices),"三角形");
            Assert.That(actual.ShadowIndices,Is.EqualTo(expected.ShadowIndices),"影");
            Assert.That(actual.RockCount,Is.EqualTo(expected.RockCount));
        }

        [Test]
        public void ReusingTheContainerAndScratchGivesTheSameRockMesh(){
            var frame=new EarthGroundScatterModel.Frame(6371000.0,0,0,Quaternion.LookRotation(Vector3.forward,Vector3.right));
            var first=Rocks(1u,60);var other=Rocks(99u,80);
            EarthGroundScatterModel.MeshData fresh=EarthGroundScatterModel.BuildRockMesh(frame,first);
            // 同じ入れ物で、別の岩を作ってから、もう一度同じ岩を作る
            var reused=EarthGroundScatterModel.BuildRockMesh(frame,other);
            Assert.That(reused.Positions.Count,Is.GreaterThan(0));
            EarthGroundScatterModel.BuildRockMesh(frame,first,reused);
            AssertSame(fresh,reused);
        }
    }
}
