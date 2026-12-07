using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using VirtualGeometry.World;
using L=Omni.Logical;

namespace Omni.Moon.Tests{
    public sealed class MoonShiftedContactTests{
        private sealed class Ready:IPlanetCellResidency{
            private readonly PlanetCellSelector selector;
            public Ready(PlanetCellSelector selector){this.selector=selector;}
            public bool IsReady(in PlanetCellKey key)=>true;
            public void Request(in PlanetCellKey key,float priority){}
            public void Touch(in PlanetCellKey key){}
            public bool TryGetBounds(in PlanetCellKey key,out Vector3 center,out float radius){
                // Known constant-height mesh bounds, instead of the analytic zero-height fallback sphere.
                selector.Bounds(in key,out center,out radius);
                var frame=selector.Frame(in key);center+=frame.ApproximateSphereOrigin.normalized*frame.HeightShift;
                return true;
            }
        }
        [Test]
        public void AContactBelowTheReferenceSphereSelectsItsActualSurfaceCell(){
            const float radius=1737400;const int level=20;
            var selector=new PlanetCellSelector(radius,0,64,level,2,(in PlanetCellFrame frame,out float shift)=>{shift=-2026;return true;}){TargetPixels=1e9f};
            var key=PlanetCellKey.Root(2);for(int i=0;i<level;i++){key=key.Child(i%4);}
            var local=selector.Frame(in key);var point=local.Origin;
            L.Scalar.TryFromDouble(.01,out var lift);L.Vector3.TryScale(local.Direction,in lift,out var offset);L.Vector3.TryAdd(in point,in offset,out var camera);
            var view=new PlanetSelectionView(in camera,selector.LogicalRadius,Matrix4x4.identity,Vector3.zero,1,null,1000,.0001f,false,false);
            var output=new List<PlanetCellKey>();var refined=new HashSet<PlanetCellKey>();
            selector.ContactRegions=new[]{new PlanetContactRegion(in point,.0001f,level)};
            selector.Select(in view,new Ready(selector),null,output,refined);
            Assert.That(output,Does.Contain(key),"A ready contact must override the coarse display threshold at the displaced surface.");
            selector.ContactRegions=new[]{new PlanetContactRegion(local.SphereOrigin,.0001f,level)};
            selector.Select(in view,new Ready(selector),null,output,refined);
            Assert.That(output.Contains(key),Is.False,"The zero-height sphere does not protect the displaced surface.");
        }
    }
}
