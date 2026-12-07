using NUnit.Framework;
using UnityEngine;

namespace Omni.Editor.Manager.Tests{
    /// <summary>巨大な絶対座標でも、Unityの自動LODへ正しい相対入力を渡し元設定を復元します。</summary>
    public sealed class RadialLodGroupPresentationTests{
        [Test]
        public void ApplyAndRestore_PreserveLogicalPoseAndAuthoringAcrossCameras(){
            var model=new GameObject("Logical LOD model");
            var view=new GameObject("Logical LOD view");
            try{
                var logical=model.AddComponent<Omni.Logical.Transform>();
                var eye=view.AddComponent<Omni.Logical.Transform>();
                var camera=view.AddComponent<Camera>();
                var group=model.AddComponent<LODGroup>();
                logical.LocalPosition=Position(7,100);
                logical.LocalScale=Vector(2,3,4);
                eye.LocalPosition=Position(0,0);
                logical.SyncUnityTransform();
                eye.SyncUnityTransform();
                Assert.That(logical.IsPoseNeutralizedForFiniteProxy,Is.True);
                group.localReferencePoint=new Vector3(1,2,3);
                group.size=20;
                group.fadeMode=LODFadeMode.CrossFade;
                group.animateCrossFading=true;
                var rawPosition=logical.LocalPosition;
                var rawScale=logical.LocalScale;
                RadialLodGroupPresentation.Refresh();
                {
                    // 非一様Logical scaleを含む参照点と直径をCameraの有限空間へ渡します。
                    RadialLodGroupPresentation.Apply(camera);
                    Assert.That(Vector3.Distance(model.transform.TransformPoint(group.localReferencePoint),
                        new Vector3(9,6,112)),Is.LessThan(0.0001f));
                    Assert.That(group.size,Is.EqualTo(80f).Within(0.0001f));
                    Assert.That(group.fadeMode,Is.EqualTo(LODFadeMode.CrossFade));
                    Assert.That(group.animateCrossFading,Is.True);
                }
                {
                    // endを待たない次Cameraでも、前Cameraの補正を重ねません。
                    eye.LocalPosition=Position(5,0);
                    eye.SyncUnityTransform();
                    RadialLodGroupPresentation.Apply(camera);
                    Assert.That(Vector3.Distance(model.transform.TransformPoint(group.localReferencePoint),
                        new Vector3(4,6,112)),Is.LessThan(0.0001f));
                    RadialLodGroupPresentation.RestoreAll();
                    Assert.That(group.localReferencePoint,Is.EqualTo(new Vector3(1,2,3)));
                    Assert.That(group.size,Is.EqualTo(20));
                    Assert.That(logical.LocalPosition.Equals(rawPosition),Is.True);
                    Assert.That(logical.LocalScale.Equals(rawScale),Is.True);
                }
                {
                    // 所有中の外部編集は復元で消しません。
                    RadialLodGroupPresentation.Apply(camera);
                    group.localReferencePoint=new Vector3(4,5,6);
                    group.size=99;
                    RadialLodGroupPresentation.RestoreAll();
                    Assert.That(group.localReferencePoint,Is.EqualTo(new Vector3(4,5,6)));
                    Assert.That(group.size,Is.EqualTo(99));
                }
            }finally{
                RadialLodGroupPresentation.ClearAll();
                Object.DestroyImmediate(model);
                Object.DestroyImmediate(view);
            }
        }

        private static Omni.Logical.Vector3 Position(double offset,double z){
            Assert.That(Omni.Logical.Vector3.TryAdd(Vector(1e21,0,z),Vector(offset,0,0),out var value),Is.True);
            return value;
        }

        private static Omni.Logical.Vector3 Vector(double x,double y,double z){
            Assert.That(Omni.Logical.Scalar.TryFromDouble(x,out var a),Is.True);
            Assert.That(Omni.Logical.Scalar.TryFromDouble(y,out var b),Is.True);
            Assert.That(Omni.Logical.Scalar.TryFromDouble(z,out var c),Is.True);
            return new Omni.Logical.Vector3(a,b,c);
        }
    }
}
