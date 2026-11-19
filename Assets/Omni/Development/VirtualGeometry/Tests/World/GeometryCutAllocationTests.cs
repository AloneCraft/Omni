using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using VirtualGeometry.World;
using VirtualizedGeometry;
using L=Omni.Logical;

namespace VirtualGeometry.World.Tests{
    /// <summary>
    /// 毎フレーム・Camera ごとに呼ばれる cut の選択が、ヒープを確保しない(実測: 以前は 384 グループの選択で 1 回あたり約 800 回)。
    /// 結果が変わらないこと(選択数・完全 cut)は <see cref="GeometrySourceContractTests"/> などが確かめる。
    /// </summary>
    public sealed class GeometryCutAllocationTests{
        private sealed class Placement:IPlanetPlacement{
            public bool UsesProperties=>true;
            public bool TryBeginFrame(in VirtualGeometryClusterView view,Transform transform,out PlanetPlacementFrame frame){frame=default;return false;}
            public bool Describe(in PlanetPlacementFrame frame,in PlanetCellFrame cell,out Matrix4x4 world,out Matrix4x4 cull,MaterialPropertyBlock properties){world=cull=Matrix4x4.identity;return false;}
        }
        private sealed class FlatHeight:IPlanetHeightProvider{
            public double MaximumAbsoluteHeightMeters=>0;
            public double SampleHeightMeters(double unitX,double unitY,double unitZ,double spacingMeters)=>0;
        }
        private sealed class ReadyResidency:IVirtualGeometryGeometryResidency{
            public bool IsReady(int id)=>true;public void Request(int id,float priority){}public void Touch(int id,float priority){}
        }
        [Test]
        public void SelectingAnUnchangedViewDoesNotAllocate(){
            // 誤差 8/2^レベル を目標 1 ピクセルで細分すると、レベル 3 の 6×64 = 384 グループが選ばれる。
            using(var source=new PlanetMeshGeometrySource(new FlatHeight(),null,null,new Placement(),1737400,30,key=>8f/(1<<key.Level))){
                var eye=L.Vector3.Zero;var cullSpace=new VirtualGeometryCullSpace(Vector3.zero,new Plane[6],Matrix4x4.identity,0.1f,false);
                var planet=new PlanetPlacementFrame(in eye,Matrix4x4.identity,Vector3.zero,1,cullSpace);
                var view=new VirtualGeometryGeometryView(in eye,Matrix4x4.identity,cullSpace,1,1,0.1f,true,planet);
                var residency=new ReadyResidency();var cut=new VirtualGeometryGeometryCut();
                // 1 回目は階層を作り、2・3 回目で使い回しの入れ物が育つ。計測は 4 回目以降。
                for(int i=0;i<3;i++){cut.Select(source,in view,residency,1f,0.1f,2304);}
                Assert.That(cut.Selected.Count,Is.EqualTo(384));Assert.That(cut.Complete.Count,Is.EqualTo(384));
                var first=new List<int>(cut.Complete);
                var recorder=AllocationProbe.Start();
                for(int i=0;i<32;i++){cut.Select(source,in view,residency,1f,0.1f,2304);}
                recorder.Stop();long allocations=AllocationProbe.Count(recorder);recorder.Dispose();
                Assert.That(allocations,Is.Zero,"cut の選択は割り当てを出さない");
                Assert.That(cut.Complete,Is.EqualTo(first),"同じ入力なら同じ cut");
            }
        }
    }
}
