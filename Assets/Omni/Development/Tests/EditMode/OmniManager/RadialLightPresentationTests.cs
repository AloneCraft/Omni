using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;

namespace Omni.Editor.Manager.Tests{
    /// <summary>
    /// 原点から遠い Logical の枠の中の Point／Spot Light が、描く Camera ごとに「Camera の近くの位置」へ置かれ、
    /// 描き終わると元へ戻ることを確かめます（<see cref="RadialLightPresentation"/>）。
    /// 設計: DevelopmentDocs/refactoring-designs/20261113-1642-logical-far-lights.md（段階 1）。
    /// </summary>
    public sealed class RadialLightPresentationTests{
        private readonly List<GameObject> m_Owners=new();

        [TearDown]
        public void TearDown(){
            RadialLightPresentation.ClearAll();
            RadialCameraPhysicalOrigin.ClearAll();
            foreach(GameObject owner in m_Owners){
                if(owner!=null) Object.DestroyImmediate(owner);
            }
            m_Owners.Clear();
        }

        private static Omni.Logical.Vector3 V(double x,double y,double z){
            Assert.That(Omni.Logical.Scalar.TryFromDouble(x,out var lx),Is.True);
            Assert.That(Omni.Logical.Scalar.TryFromDouble(y,out var ly),Is.True);
            Assert.That(Omni.Logical.Scalar.TryFromDouble(z,out var lz),Is.True);
            return new Omni.Logical.Vector3(lx,ly,lz);
        }

        private Omni.Logical.Transform Logical(string name,Transform parent,Omni.Logical.Vector3 position){
            var owner=new GameObject(name);
            if(parent==null) m_Owners.Add(owner);
            else owner.transform.SetParent(parent,false);
            var logical=owner.AddComponent<Omni.Logical.Transform>();
            logical.LocalPosition=position;
            logical.SyncUnityTransform();
            return logical;
        }

        /// <summary>D05 と同じ形: 遠い枠の子に Camera と、Logical を持たない点光源。</summary>
        private (Omni.Logical.Transform frame,Camera camera,Light light) BuildFrame(double distance,string name="Frame"){
            Omni.Logical.Transform root=Logical(name+" Root",null,V(0,0,0));
            Omni.Logical.Transform frame=Logical(name,root.transform,V(distance,0,0));
            Omni.Logical.Transform cameraLogical=Logical(name+" Camera",frame.transform,V(0,1.7,0));
            Camera camera=cameraLogical.gameObject.AddComponent<Camera>();
            cameraLogical.gameObject.AddComponent<RadialCamera>();
            cameraLogical.SyncUnityTransform();
            var lightOwner=new GameObject(name+" Point Light");
            lightOwner.transform.SetParent(frame.transform,false);
            lightOwner.transform.localPosition=new Vector3(0f,0.8f,8f);
            Light light=lightOwner.AddComponent<Light>();
            light.type=LightType.Point;
            light.range=6f;
            return (frame,camera,light);
        }

        private static void Prepare(Camera camera,params Light[] lights){
            RadialCameraPhysicalOrigin.Prepare(camera);
            RadialLightPresentation.Prepare(camera,lights);
        }

        [TestCase(3.19e8)]
        [TestCase(1e12)]
        public void FarFrame_PlacesCameraAndLightNearUnityOriginWithExactRelativeOffset(double distance){
            (Omni.Logical.Transform frame,Camera camera,Light light)=BuildFrame(distance);
            Vector3 frameBefore=frame.transform.position;
            Vector3 lightLocalBefore=light.transform.localPosition;
            Assert.That(Mathf.Abs(frameBefore.x),Is.GreaterThan(1e6f),"前提: 枠の Unity 位置は遠い（float の刻みが粗い）");

            RadialCameraPhysicalOrigin.BeginContext(new List<Camera>{camera});
            RadialLightPresentation.BeginContext();
            Prepare(camera,light);

            Vector3 cameraPosition=camera.transform.position;
            Assert.That(Mathf.Abs(cameraPosition.x),Is.LessThanOrEqualTo(65536f),"Camera の元の位置は原点の近く");
            Vector3 offset=light.transform.position-cameraPosition;
            Assert.That(Vector3.Distance(offset,new Vector3(0f,-0.9f,8f)),Is.LessThan(1e-3f),
                "光は Camera から Logical の差どおりの位置: "+offset.ToString("R"));

            RadialLightPresentation.EndContext();
            RadialCameraPhysicalOrigin.EndContext();
            Assert.That(frame.transform.position,Is.EqualTo(frameBefore),"描き終わったら枠は元の位置");
            Assert.That(light.transform.localPosition,Is.EqualTo(lightLocalBefore),"光の local 位置も元のまま");
        }

        /// <summary>2 台の Camera（別の遠い枠）を続けて描いても、それぞれの光が自分の Camera の近くに来る。</summary>
        [Test]
        public void TwoCamerasInDifferentFrames_EachSeesItsOwnLightNearby(){
            (Omni.Logical.Transform _,Camera cameraA,Light lightA)=BuildFrame(3.19e8,"A");
            (Omni.Logical.Transform _,Camera cameraB,Light lightB)=BuildFrame(3.2e8,"B");
            RadialCameraPhysicalOrigin.BeginContext(new List<Camera>{cameraA,cameraB});
            RadialLightPresentation.BeginContext();

            Prepare(cameraA,lightA,lightB);
            Assert.That(Vector3.Distance(lightA.transform.position-cameraA.transform.position,new Vector3(0f,-0.9f,8f)),Is.LessThan(1e-3f));
            Prepare(cameraB,lightA,lightB);
            Assert.That(Vector3.Distance(lightB.transform.position-cameraB.transform.position,new Vector3(0f,-0.9f,8f)),Is.LessThan(1e-3f));
            // A の光は B から約 1000 km 先（範囲 6 m では届かない）。
            Assert.That((lightA.transform.position-cameraB.transform.position).magnitude,Is.GreaterThan(9e5f));

            RadialLightPresentation.EndContext();
            RadialCameraPhysicalOrigin.EndContext();
        }

        /// <summary>安全域の内側の光と Camera は書き換えない（今と同じ絵になる）。</summary>
        [Test]
        public void InsideSafetyRange_LeavesTransformsUntouched(){
            (Omni.Logical.Transform frame,Camera camera,Light light)=BuildFrame(100.0);
            Vector3 cameraBefore=camera.transform.position;
            Vector3 lightBefore=light.transform.position;
            RadialCameraPhysicalOrigin.BeginContext(new List<Camera>{camera});
            RadialLightPresentation.BeginContext();
            Prepare(camera,light);
            Assert.That(camera.transform.position,Is.EqualTo(cameraBefore));
            Assert.That(light.transform.position,Is.EqualTo(lightBefore));
            RadialLightPresentation.EndContext();
            RadialCameraPhysicalOrigin.EndContext();
            Assert.That(frame.IsPoseNeutralizedForFiniteProxy,Is.False);
        }

        /// <summary>Radial でない Camera では、前の Camera のために置いた代理を外す。</summary>
        [Test]
        public void NonRadialCamera_ReleasesPlacement(){
            (Omni.Logical.Transform frame,Camera camera,Light light)=BuildFrame(3.19e8);
            Vector3 frameBefore=frame.transform.position;
            var plain=new GameObject("Plain Camera").AddComponent<Camera>();
            m_Owners.Add(plain.gameObject);
            RadialCameraPhysicalOrigin.BeginContext(new List<Camera>{camera,plain});
            RadialLightPresentation.BeginContext();
            Prepare(camera,light);
            Assert.That(frame.transform.position,Is.Not.EqualTo(frameBefore));
            Prepare(plain,light);
            Assert.That(frame.transform.position,Is.EqualTo(frameBefore));
            RadialLightPresentation.EndContext();
            RadialCameraPhysicalOrigin.EndContext();
        }
    }
}
