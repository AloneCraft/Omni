using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;

namespace Omni.Editor.Manager.Tests{
    /// <summary>
    /// 原点から遠い Point／Spot の診断(<see cref="OmniValidator.AppendFarPositionalLightIssues"/>)を確かめます。
    /// 設計: DevelopmentDocs/refactoring-designs/20261113-1642-logical-far-lights.md(段階 3)。
    /// </summary>
    public sealed class OmniFarLightValidatorTests{
        private readonly List<GameObject> m_Owners=new();

        [TearDown]
        public void TearDown(){
            foreach(GameObject owner in m_Owners) if(owner!=null) Object.DestroyImmediate(owner);
            m_Owners.Clear();
        }

        private Omni.Logical.Transform Frame(double x){
            var owner=new GameObject("Frame"); m_Owners.Add(owner);
            Omni.Logical.Transform frame=owner.AddComponent<Omni.Logical.Transform>();
            Assert.That(Omni.Logical.Scalar.TryFromDouble(x,out var lx),Is.True);
            frame.LocalPosition=new Omni.Logical.Vector3(lx,Omni.Logical.Scalar.Zero,Omni.Logical.Scalar.Zero);
            frame.SyncUnityTransform();
            return frame;
        }

        private RadialCamera Camera(Transform parent){
            var owner=new GameObject("Camera"); m_Owners.Add(owner);
            owner.transform.SetParent(parent,false);
            owner.AddComponent<Omni.Logical.Transform>();
            Camera camera=owner.AddComponent<Camera>(); camera.farClipPlane=1000f;
            return owner.AddComponent<RadialCamera>();
        }

        private Light Point(Transform parent,Vector3 local,float range){
            var owner=new GameObject("Point"); m_Owners.Add(owner);
            if(parent!=null) owner.transform.SetParent(parent,false);
            owner.transform.localPosition=local;
            Light light=owner.AddComponent<Light>(); light.type=LightType.Point; light.range=range;
            return light;
        }

        private static List<OmniIssue> Check(Light light,RadialCamera camera){
            var issues=new List<OmniIssue>();
            OmniValidator.AppendFarPositionalLightIssues(issues,new[]{light},new[]{camera});
            return issues;
        }

        [Test]
        public void LightWithinFar_HasNoIssue(){
            Omni.Logical.Transform frame=Frame(3.2e8);
            RadialCamera camera=Camera(frame.transform);
            Assert.That(Check(Point(frame.transform,new Vector3(0,1,200),50),camera),Is.Empty);
        }

        /// <summary>写像して描く間は far が光の届く範囲まで広がるので、far(1000 m)より遠い 5 km の光は警告しない。</summary>
        [Test]
        public void LightBeyondAuthoredFarButReachable_HasNoIssue(){
            Omni.Logical.Transform frame=Frame(3.2e8);
            RadialCamera camera=Camera(frame.transform);
            Assert.That(Check(Point(frame.transform,new Vector3(0,1,5000),400),camera),Is.Empty);
        }

        /// <summary>far は near との比の上限までしか広がらないので、それより遠い光は警告する。</summary>
        [Test]
        public void LightBeyondReachableFar_IsReported(){
            Omni.Logical.Transform frame=Frame(3.2e8);
            RadialCamera camera=Camera(frame.transform);
            List<OmniIssue> issues=Check(Point(frame.transform,new Vector3(0,1,1e8f),400),camera);
            Assert.That(issues.Count,Is.EqualTo(1));
            StringAssert.Contains("near",issues[0].Description);
        }

        [Test]
        public void FarLightWithoutLogicalAncestor_IsReported(){
            RadialCamera camera=Camera(Frame(0).transform);
            List<OmniIssue> issues=Check(Point(null,new Vector3(2e4f,0,0),10),camera);
            Assert.That(issues.Count,Is.EqualTo(1));
            StringAssert.Contains("Logical",issues[0].Description);
        }
    }
}
