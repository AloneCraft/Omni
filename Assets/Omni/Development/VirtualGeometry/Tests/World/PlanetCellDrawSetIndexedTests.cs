using System;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using VirtualizedGeometry;

namespace VirtualGeometry.World.Tests{
    // Time.frameCountを使う実際のcache契約を検査するため、Unity EditModeで実行する。
    public sealed class PlanetCellDrawSetIndexedTests{
        private sealed class Owner:PlanetCellDrawSet.IOwner{
            public bool IsOwnerAlive=>true;
            public int Layer=>0;
            public bool EnableFrustumCulling=>true;
            public bool EnableOcclusionCulling=>false;
            public bool TryGetPage(out VirtualGeometryGpuPage page){page=null;return false;}
            public bool TryGetMaterial(out Material material,out int pass){material=null;pass=-1;return false;}
        }
        private sealed class Aggregate:IVirtualGeometryDrawable{
            public bool Alive=true;
            public bool IsAlive=>Alive;
            public int Layer=>0;
            public bool EnableFrustumCulling=>false;
            public bool EnableOcclusionCulling=>false;
            public float LodErrorThresholdPixels=>1;
            public float LodHysteresis=>0;
            public VirtualGeometryDebugView DebugView=>VirtualGeometryDebugView.None;
            public bool TryGetDrawPage(Camera camera,out VirtualGeometryGpuPage page){page=null;return false;}
            public bool TryPlace(Camera camera,in VirtualGeometryClusterView view,Plane[] planes,out VirtualGeometryDrawPlacement placed){placed=default;return false;}
            public bool TryResolveDrawMaterial(int slot,out Material material,out int pass){material=null;pass=-1;return false;}
            public void MarkVirtualDrawn(){}
        }
        private static VirtualGeometryClusterView View()=>new VirtualGeometryClusterView(null,Vector3.zero,Array.Empty<Plane>(),1,.01f,false,Matrix4x4.identity);

        [Test]
        public void PrepassAndForwardReuseOneAggregateInsteadOfThePreviousCellDraws(){
            var set=new PlanetCellDrawSet(new Owner());var state=new PlanetCellDrawSet.CameraState();var view=View();
            var previous=set.Acquire(state,0);previous.Active=true;
            set.Finish(state,1,in view);
            var aggregate=new Aggregate();set.Finish(state,12,in view,aggregate);
            Assert.That(previous.Active,Is.False);
            var result=new List<IVirtualGeometryDrawable>();
            Assert.That(set.TryReuse(state,in view,result),Is.True);
            CollectionAssert.AreEqual(new IVirtualGeometryDrawable[]{aggregate},result);
        }

        [Test]
        public void EditModeDoesNotReuseAnOldResultWhoseFrameCountNeverAdvanced(){
            // Edit Mode の Time.frameCount は進まないので、時間が経った結果を再利用すると最初の(区画がまだ無い)結果を返し続ける。
            var set=new PlanetCellDrawSet(new Owner());var state=new PlanetCellDrawSet.CameraState();var view=View();
            set.Finish(state,12,in view,new Aggregate());
            Assert.That(set.TryReuse(state,in view,new List<IVirtualGeometryDrawable>()),Is.True);
            state.LastTime-=1.0f;
            var result=new List<IVirtualGeometryDrawable>();
            Assert.That(set.TryReuse(state,in view,result),Is.False);
            Assert.That(result,Is.Empty);
        }

        [Test]
        public void DisablingTheAggregateInvalidatesTheSameFrameCache(){
            var set=new PlanetCellDrawSet(new Owner());var state=new PlanetCellDrawSet.CameraState();var view=View();
            var aggregate=new Aggregate();set.Finish(state,12,in view,aggregate);aggregate.Alive=false;
            var result=new List<IVirtualGeometryDrawable>();
            Assert.That(set.TryReuse(state,in view,result),Is.False);
            Assert.That(result,Is.Empty);
        }

        [Test]
        public void ReturningToLegacyDrawsDoesNotReuseTheOldAggregate(){
            var set=new PlanetCellDrawSet(new Owner());var state=new PlanetCellDrawSet.CameraState();var view=View();
            set.Finish(state,12,in view,new Aggregate());
            var cell=set.Acquire(state,0);cell.Active=true;set.Finish(state,1,in view);
            var result=new List<IVirtualGeometryDrawable>();
            Assert.That(set.TryReuse(state,in view,result),Is.True);
            CollectionAssert.AreEqual(new IVirtualGeometryDrawable[]{cell},result);
        }

        [Test]
        public void ASettingChangeInvalidatesTheCutWithoutDiscardingRefinementHistory(){
            var go=new GameObject("Indexed cache test"){hideFlags=HideFlags.HideAndDontSave};
            go.SetActive(false);
            try{
                var camera=go.AddComponent<Camera>();var set=new PlanetCellDrawSet(new Owner());var state=set.GetState(camera);var view=View();
                state.History.Add(PlanetCellKey.Root(0));set.Finish(state,12,in view,new Aggregate());
                Assert.That(set.TryReuse(state,in view,new List<IVirtualGeometryDrawable>()),Is.True);
                set.Invalidate();
                Assert.That(set.TryReuse(state,in view,new List<IVirtualGeometryDrawable>()),Is.False);
                Assert.That(state.History.Contains(PlanetCellKey.Root(0)),Is.True);
            }finally{
                UnityEngine.Object.DestroyImmediate(go);
            }
        }
    }
}
