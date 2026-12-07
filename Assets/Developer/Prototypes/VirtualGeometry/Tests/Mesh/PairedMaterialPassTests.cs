using NUnit.Framework;
using UnityEngine;
using VirtualizedGeometry;
namespace VirtualGeometry.Omni.Tests {
public sealed class PairedMaterialPassTests {
    private static Material Make(string name){var shader=Shader.Find(name);Assert.That(shader,Is.Not.Null,name);return new Material(shader);}
    private static void Rejected(Material m,bool opt,Shader shader,VirtualGeometryMaterials.PairedRequirements req){
        Assert.That(VirtualGeometryMaterials.TryResolvePairedSource(m,opt,shader,req,out var p,out _),Is.False);
        Assert.That((p.Forward,p.Depth,p.Normals),Is.EqualTo((-1,-1,-1)));
    }
    [Test] public void AllCameraMasksRequireExactlyTheirPasses(){
        var m=Make("Hidden/Omni/Tests/PairedPassCandidate");try{
            foreach(var req in new[]{VirtualGeometryMaterials.PairedRequirements.None,VirtualGeometryMaterials.PairedRequirements.Depth,VirtualGeometryMaterials.PairedRequirements.Normals,VirtualGeometryMaterials.PairedRequirements.Depth|VirtualGeometryMaterials.PairedRequirements.Normals}){
                Assert.That(VirtualGeometryMaterials.TryResolvePairedSource(m,true,m.shader,req,out var p,out var reason),Is.True,reason);
                Assert.That(p.Forward,Is.EqualTo(m.FindPass(VirtualGeometryMaterials.PassName)));
                Assert.That(p.Depth,Is.EqualTo((req&VirtualGeometryMaterials.PairedRequirements.Depth)!=0?m.FindPass(VirtualGeometryMaterials.DepthOnlyPassName):-1));
                Assert.That(p.Normals,Is.EqualTo((req&VirtualGeometryMaterials.PairedRequirements.Normals)!=0?m.FindPass(VirtualGeometryMaterials.DepthNormalsPassName):-1));
            }
        }finally{Object.DestroyImmediate(m);}
    }
    [Test] public void MissingRequiredPassRejectsEveryOutputWithoutNormalsFallback(){
        var m=Make("Hidden/Omni/Tests/PairedPassForwardDepth");var f=Make("Hidden/Omni/Tests/PairedPassForward");var n=Make("Hidden/Omni/Tests/PairedPassNoForward");try{
            Assert.That(VirtualGeometryMaterials.FindDepthPass(m,true),Is.EqualTo(m.FindPass(VirtualGeometryMaterials.DepthOnlyPassName)));
            Rejected(m,true,m.shader,VirtualGeometryMaterials.PairedRequirements.Normals);
            Rejected(f,true,f.shader,VirtualGeometryMaterials.PairedRequirements.Depth);
            Rejected(n,true,n.shader,VirtualGeometryMaterials.PairedRequirements.None);
        }finally{Object.DestroyImmediate(m);Object.DestroyImmediate(f);Object.DestroyImmediate(n);}
    }
    [Test] public void OptInApprovalAndQueueAreRequired(){
        var m=Make("Hidden/Omni/Tests/PairedPassCandidate");var other=Make("Hidden/Omni/Tests/PairedPassForward");try{
            Rejected(m,false,m.shader,0);Rejected(m,true,other.shader,0);Rejected(m,true,null,0);
            Rejected(m,true,m.shader,(VirtualGeometryMaterials.PairedRequirements)4);m.renderQueue=3000;Rejected(m,true,m.shader,0);
        }finally{Object.DestroyImmediate(m);Object.DestroyImmediate(other);}
    }
    [Test] public void DisabledRequiredPassRejectsWithoutCachedResult(){
        var m=Make("Hidden/Omni/Tests/PairedPassCandidate");try{
            Assert.That(VirtualGeometryMaterials.TryResolvePairedSource(m,true,m.shader,VirtualGeometryMaterials.PairedRequirements.Depth,out _,out _),Is.True);
            m.SetShaderPassEnabled(VirtualGeometryMaterials.DepthOnlyPassName,false);
            Rejected(m,true,m.shader,VirtualGeometryMaterials.PairedRequirements.Depth);
        }finally{Object.DestroyImmediate(m);}
    }
}}
