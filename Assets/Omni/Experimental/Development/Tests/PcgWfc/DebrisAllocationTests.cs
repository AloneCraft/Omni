using NUnit.Framework;
using Omni.PcgWfc.Dots;
using PcgWfc.Pcg;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using Unity.Profiling;
using UnityEngine;

namespace PcgWfc.Tests{
    /// <summary>
    /// 動くブロックの経路(System の更新、着地の書き戻し、メッシュの作り直し、GraphicsBuffer への送り)が、定常の状態で、
    /// 1 フレームに GC.Alloc を出さないこと。Unity の Mono では <c>GC.GetAllocatedBytesForCurrentThread</c> が常に 0 を返す(嘘をつく)ので、
    /// <c>ProfilerRecorder</c> の GC.Alloc を使う。数える前に、実際の確保を 1 回検出できることを確かめる。
    /// (デモの <c>gcBytesPerFrame</c> は、ヒープ全体の増減を割った値で、Editor 側の確保も混ざる。確保そのものの測定ではない。)
    /// </summary>
    public sealed class DebrisAllocationTests{
        private static byte[] controlSink;

        private static ProfilerRecorder StartRecorder(){
            var recorder=new ProfilerRecorder(ProfilerCategory.Memory,"GC.Alloc",1,
                ProfilerRecorderOptions.WrapAroundWhenCapacityReached|ProfilerRecorderOptions.SumAllSamplesInFrame|ProfilerRecorderOptions.CollectOnlyOnCurrentThread);
            Assert.That(recorder.Valid,Is.True,"GC.Alloc の計測器が使えない");
            recorder.Start();controlSink=new byte[1024];recorder.Stop();
            Assert.That(Count(recorder),Is.GreaterThan(0),"計測器が、実際の確保を検出できない(0 を合格にしない)");
            controlSink=null;recorder.Reset();recorder.Start();
            return recorder;
        }

        private static long Count(ProfilerRecorder recorder)=>recorder.Count==0?0:recorder.GetSample(0).Count;

        [Test]
        public void TheSimulationAndTheLandingAndMeshSystemsAllocateNothingInSteadyState(){
            var voxels=new VoxelWorld(new int3(1,1,1),Allocator.Persistent);
            for(int z=0;z<32;z++){for(int x=0;x<32;x++){for(int y=0;y<4;y++){voxels.Set(new int3(x,y,z),true);}}}
            using var world=new World("DebrisAllocationTestWorld",WorldFlags.Game);
            try{
                using var sim=new DebrisSimulation(world);
                sim.AttachVoxelWorld(voxels,double3.zero,100,8);
                for(int i=0;i<2000;i++){
                    Entity e=sim.EntityManager.CreateEntity(typeof(DebrisBlock));
                    sim.EntityManager.SetComponentData(e,new DebrisBlock{
                        P0=new float3(i%40*0.4f,5f,i/40*0.3f),V0=new float3(0,0,0),T0=0,SpinAxis=new float3(0,1,0),SpinRate=1f,EndTime=1f+i*0.001f,
                        Lands=1,HitPosition=new float3(1f+i%30*0.5f,2.1f,1f+i/30*0.2f),HitNormal=new float3(0,1,0),
                    });
                }
                // 暖機: 配列の拡張・最初の確保を済ませる。
                for(int i=0;i<5;i++){sim.Clock=0.1f*i;sim.Update();}
                ProfilerRecorder recorder=StartRecorder();
                long total=0;
                try{
                    for(int i=0;i<20;i++){
                        sim.Clock=0.5f+0.04f*i;
                        sim.Update();
                        total+=Count(recorder);recorder.Reset();
                    }
                }finally{recorder.Dispose();}
                Assert.That(total,Is.EqualTo(0),"System の更新・書き戻し・メッシュの作り直しが、定常の状態で GC.Alloc を出した回数");
            }finally{voxels.Dispose();}
        }
        [Test]
        public void TheRendererUploadAllocatesNothingInSteadyState(){
            Shader shader=Shader.Find("Omni/PcgWfc/VoidDebrisInstanced");
            Assert.That(shader,Is.Not.Null,"シェーダーが見つからない");
            var material=new Material(shader);
            var renderer=new IndirectDebrisRenderer(material);
            using var world=new World("DebrisAllocationUploadWorld",WorldFlags.Game);
            try{
                using var sim=new DebrisSimulation(world);
                for(int i=0;i<3000;i++){
                    Entity e=sim.EntityManager.CreateEntity(typeof(DebrisBlock));
                    sim.EntityManager.SetComponentData(e,new DebrisBlock{P0=new float3(i,0,0),EndTime=100f,SpinAxis=new float3(0,1,0)});
                }
                for(int i=0;i<5;i++){sim.Clock=0.1f*i;sim.Update();renderer.Upload(sim.Positions,sim.Rotations,sim.InstanceCount);}
                ProfilerRecorder recorder=StartRecorder();
                long total=0;
                try{
                    for(int i=0;i<20;i++){
                        sim.Clock=0.5f+0.04f*i;
                        sim.Update();
                        renderer.Upload(sim.Positions,sim.Rotations,sim.InstanceCount);
                        total+=Count(recorder);recorder.Reset();
                    }
                }finally{recorder.Dispose();}
                Assert.That(total,Is.EqualTo(0),"送り(Upload)が、定常の状態で GC.Alloc を出した回数");
            }finally{renderer.Dispose();Object.DestroyImmediate(material);}
        }
    }
}
