using Omni.Moon;
using System;
using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;

using global::VirtualGeometry.World;
namespace Omni.EarthToMoon.Tests{
    /// <summary>上限付き選択、共通地形への接地、原点変更時の精度、GPU属性を検証します。</summary>
    public sealed class SurfaceRockMeshBuilderTests{
        private sealed class Height:IPlanetHeightProvider{
            public double MaximumAbsoluteHeightMeters=>124;
            public double SampleHeightMeters(double x,double y,double z,double spacing)=>123.456;
        }

        [Test]
        public void Selection_CapacityAndOrderingDoNotMoveOrRescaleSharedRocks(){
            var field=new SurfaceRockField(1737400,RockTestSettings.Rocks(20260911));
            var direction=new PlanetDouble3(1,1,1).Normalized;
            var query=field.Query(direction,40);
            var all=new List<SurfaceRockCandidate>();
            while(!query.IsComplete){if(query.Step(out var rock)){all.Add(rock);}}
            Assert.That(all.Count,Is.GreaterThan(32));
            var forward=new SurfaceRockSelection(direction,field.RadiusMeters,16);
            var reverse=new SurfaceRockSelection(direction,field.RadiusMeters,32);
            foreach(var rock in all){forward.Consider(rock);Assert.That(forward.Count,Is.LessThanOrEqualTo(16));}
            all.Reverse();foreach(var rock in all){reverse.Consider(rock);}
            var a=forward.Snapshot();var b=reverse.Snapshot();
            Assert.That(a.Length,Is.EqualTo(16));Assert.That(b.Length,Is.EqualTo(32));
            for(int i=0;i<a.Length;i++){Assert.That(a[i],Is.EqualTo(b[i]));}
            all.Sort((x,y)=>((x.Direction-direction)*field.RadiusMeters).Length.CompareTo(((y.Direction-direction)*field.RadiusMeters).Length));
            for(int i=0;i<b.Length;i++){Assert.That(b[i],Is.EqualTo(all[i]));}
        }

        [Test]
        public void Mesh_GroundUsesTheHeightSourceAndRebasingPreservesSubMillimeterGeometry(){
            const double radius=1737400;
            PlanetDouble3 direction=new PlanetDouble3(0.2,0.9,0.4).Normalized;
            var rock=new SurfaceRockCandidate(new RockTileKey(0,20,0,0),direction,0.6,1.4,12345);
            PlanetDouble3 ground=direction*(radius+123.456),shift=new PlanetDouble3(23.123,-7.89,11.123);
            var first=new SurfaceRockMeshBuilder(new[]{rock},radius,new Height(),ground);
            var second=new SurfaceRockMeshBuilder(new[]{rock},radius,new Height(),ground+shift);
            Assert.That(first.IsComplete,Is.False);Assert.That(first.Step(),Is.True);
            Assert.That(first.IsComplete,Is.True);Assert.That(first.CompletedRocks,Is.EqualTo(1));
            Assert.That(first.Step(),Is.False);second.Step();
            Assert.That((first.GroundPositions[0]-ground).Length,Is.LessThan(1e-8));
            var a=new Mesh();var b=new Mesh();
            try{
                first.ApplyTo(a);second.ApplyTo(b);
                Assert.That(a.vertexCount,Is.EqualTo(60));
                var av=a.vertices;var bv=b.vertices;var normals=a.normals;
                for(int i=0;i<av.Length;i++){
                    var restored=new PlanetDouble3(bv[i].x,bv[i].y,bv[i].z)+shift;
                    Assert.That((restored-new PlanetDouble3(av[i].x,av[i].y,av[i].z)).Length,Is.LessThan(0.00001));
                    Assert.That(normals[i].magnitude,Is.EqualTo(1).Within(1e-5));
                    Assert.That(av[i].magnitude,Is.LessThan(0.6));
                }
                for(int i=0;i<60;i+=3){
                    Assert.That(Vector3.Dot(Vector3.Cross(av[i+1]-av[i],av[i+2]-av[i]).normalized,normals[i]),Is.GreaterThan(0.999));
                }
                for(int channel=2;channel<=4;channel++){
                    var attributes=new List<Vector4>();a.GetUVs(channel,attributes);
                    Assert.That(attributes.Count,Is.EqualTo(60));
                    foreach(var value in attributes){Assert.That(value,Is.EqualTo(Vector4.zero),"岩に地形のmorphやatlasを適用しない。");}
                }
            }finally{UnityEngine.Object.DestroyImmediate(a);UnityEngine.Object.DestroyImmediate(b);}
        }

        [Test]
        public void PreparedTarget_ReusesGpuLayoutOnFirstPublishedRockSet(){
            var builder=new SurfaceRockMeshBuilder(4,1737400,new Height());
            var mesh=new Mesh();
            try{
                MethodInfo prepare=typeof(SurfaceRockMeshBuilder).GetMethod("PrepareTarget",
                    BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic);
                Assert.That(prepare,Is.Not.Null,"地表接近前に岩GPU bufferを準備する入口が必要です。");
                prepare.Invoke(builder,new object[]{mesh});
                Assert.That(builder.BufferPreparationCount,Is.EqualTo(1));

                PlanetDouble3 direction=new PlanetDouble3(0.2,0.9,0.4).Normalized;
                var rock=new SurfaceRockCandidate(new RockTileKey(0,20,0,0),direction,0.6,1.4,12345);
                builder.Reset(new[]{rock},direction*(1737400+123.456));
                while(builder.Step()){}
                Assert.That(builder.UploadStep(mesh),Is.False);
                Assert.That(builder.LastUploadStage,Is.EqualTo("upload-reuse"),
                    "初回公開時にSetVertexBufferParams/SetIndexBufferParamsを呼び直してはいけません。");
            }finally{UnityEngine.Object.DestroyImmediate(mesh);}
        }

        [Test]
        public void Selection_ResetAndCopyReuseFixedStorageWithoutChangingOrdering(){
            var field=new SurfaceRockField(1737400,RockTestSettings.Rocks(20260911));
            PlanetDouble3 firstDirection=new PlanetDouble3(1,1,1).Normalized;
            PlanetDouble3 secondDirection=new PlanetDouble3(1,0.7,0.4).Normalized;
            var query=field.Query(firstDirection,40);var candidates=new List<SurfaceRockCandidate>();
            while(!query.IsComplete){if(query.Step(out var rock)){candidates.Add(rock);}}
            var selection=new SurfaceRockSelection(firstDirection,field.RadiusMeters,16);
            foreach(var rock in candidates){selection.Consider(rock);}
            var expected=selection.Snapshot();var buffer=new SurfaceRockCandidate[16];
            Assert.That(selection.CopySnapshotTo(buffer),Is.EqualTo(expected.Length));
            for(int i=0;i<expected.Length;i++){Assert.That(buffer[i],Is.EqualTo(expected[i]));}

            selection.Reset(secondDirection);
            Assert.That(selection.Count,Is.Zero);
            foreach(var rock in candidates){selection.Consider(rock);}
            int count=selection.CopySnapshotTo(buffer);
            Assert.That(count,Is.LessThanOrEqualTo(16));
            for(int i=1;i<count;i++){
                double previous=((buffer[i-1].Direction-secondDirection)*field.RadiusMeters).Length;
                double current=((buffer[i].Direction-secondDirection)*field.RadiusMeters).Length;
                Assert.That(current,Is.GreaterThanOrEqualTo(previous));
            }
        }
    }
}
