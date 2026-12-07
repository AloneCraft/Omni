using System;
using NUnit.Framework;
using Omni.Earth;
using Unity.Profiling;
using UnityEngine;
using VirtualGeometry.World;
using VirtualizedGeometry;
using L=Omni.Logical;

namespace Omni.Earth.Tests{
    /// <summary>
    /// Earth の Cell 生成(Worker が実行する <see cref="PlanetCellMeshBuilder.Build"/>)は、結果の頂点配列以外にヒープを確保しない。
    /// Earth の高さは増幅 noise ではないので、ネイティブ生成ではなく、この点ごとのサンプリングの経路を通る。
    /// 実際の飛行の割り当ては <see cref="EarthFlightGcMeasurement"/> で測る。
    /// </summary>
    public sealed class EarthCellBuildAllocationTests{
        /// <summary>Unity の GC.Alloc 計測器で、現在のスレッドの確保の回数を数える(GC.GetAllocatedBytesForCurrentThread は Mono で常に 0 なので使わない)。</summary>
        private static long CountAllocations(Action body,int times){
            body();body();
            var recorder=new ProfilerRecorder(ProfilerCategory.Memory,"GC.Alloc",1,ProfilerRecorderOptions.WrapAroundWhenCapacityReached|ProfilerRecorderOptions.SumAllSamplesInFrame|ProfilerRecorderOptions.CollectOnlyOnCurrentThread);
            Assert.That(recorder.Valid,Is.True);
            recorder.Start();var control=new byte[1024];recorder.Stop();long detected=recorder.Count==0?0:recorder.GetSample(0).Count;GC.KeepAlive(control);
            Assert.That(detected,Is.GreaterThan(0),"計測器が確保を検出できる");
            recorder.Reset();recorder.Start();for(int i=0;i<times;i++){body();}recorder.Stop();
            long count=recorder.Count==0?0:recorder.GetSample(0).Count;recorder.Dispose();return count;
        }
        [TestCase(true)][TestCase(false)]
        public void BuildingACellWithTheEarthReliefHeightDoesNotAllocate(bool prepared){
            var values=new float[256*128];for(int i=0;i<values.Length;i++){values[i]=(float)(Math.Sin(i*0.013)*400+200);}
            var heights=new EarthReliefHeightProvider(new PlanetEquirectangularHeightProvider(values,256,128,EarthDefinition.RadiusMeters));
            double radius=EarthDefinition.RadiusMeters;L.Scalar.TryFromDouble(radius,out var logicalRadius);
            var key=PlanetCellKey.Root(0).Child(1).Child(2).Child(3).Child(0).Child(1);
            Assert.That(PlanetCellFrame.TryCreate(in key,in logicalRadius,out var frame),Is.True);
            var builder=new PlanetCellMeshBuilder(64){UsePreparedSampling=prepared};var vertices=new VirtualGeometryPackedVertex[builder.SlotVertexCount];
            double spacing=radius*Math.PI*0.5*Math.Pow(2,-key.Level)/64;PlanetCellSelector.FaceRange(in key,out float s,out float t,out float size);
            bool ok=true;
            long allocations=CountAllocations(()=>{ok&=builder.Build(in frame,radius,heights,spacing,(float)(spacing*2),new Vector4(s,t,size,0),vertices,0,out _,out _,out _);},8);
            Assert.That(ok,Is.True);Assert.That(allocations,Is.Zero,"結果の頂点配列(呼び出し側が渡す)以外に確保しない");
            Assert.That(float.IsFinite(vertices[100].Position.x),Is.True);
        }
    }
}
