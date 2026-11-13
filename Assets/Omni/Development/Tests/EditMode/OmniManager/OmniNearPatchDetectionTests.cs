using NUnit.Framework;
using UnityEngine;

namespace Omni.Editor.Manager.Tests{
    /// <summary>
    /// 長い三角形を持つ物の判定(<see cref="Omni.OmniNearPatchSystem.NeedsPatch"/>)と、部品の三角形の保存(<see cref="Omni.OmniNearPatch.Bake"/>)。
    /// Inspector の自動付与と実行時の警告は、この判定を使う。
    /// </summary>
    public sealed class OmniNearPatchDetectionTests{
        private static (GameObject owner,MeshFilter filter) Cube(double scaleY){
            var owner=GameObject.CreatePrimitive(PrimitiveType.Cube);
            Object.DestroyImmediate(owner.GetComponent<Collider>());
            var logical=owner.AddComponent<Omni.Logical.Transform>();
            Assert.That(Omni.Logical.Scalar.TryFromDouble(1.0,out var one),Is.True);
            Assert.That(Omni.Logical.Scalar.TryFromDouble(scaleY,out var y),Is.True);
            logical.LocalScale=new Omni.Logical.Vector3(one,y,one);
            logical.SyncUnityTransform();
            return (owner,owner.GetComponent<MeshFilter>());
        }

        [Test, Category("Unit")]
        public void 倍率で長い辺を持つ物だけが対象になる(){
            (GameObject small,MeshFilter smallFilter)=Cube(1.0e3);
            (GameObject large,MeshFilter largeFilter)=Cube(1.0e9);
            try{
                Assert.That(Omni.OmniNearPatchSystem.NeedsPatch(smallFilter),Is.False);
                Assert.That(Omni.OmniNearPatchSystem.NeedsPatch(largeFilter),Is.True);
            }finally{
                Object.DestroyImmediate(small);
                Object.DestroyImmediate(large);
            }
        }

        [Test, Category("Unit")]
        public void 部品は三角形を写して保存する(){
            (GameObject owner,MeshFilter _)=Cube(1.0e9);
            try{
                var patch=owner.AddComponent<Omni.OmniNearPatch>();
                Assert.That(patch.IsBaked,Is.True);
                Assert.That(patch.TriangleCount,Is.EqualTo(12));
            }finally{
                Object.DestroyImmediate(owner);
            }
        }
    }
}
