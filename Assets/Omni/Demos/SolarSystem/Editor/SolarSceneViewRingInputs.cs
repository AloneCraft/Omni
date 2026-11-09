using System;
using System.Collections.Generic;
using System.Linq;
using Omni.SolarSystem.Ephemeris;
using Omni.SolarSystem.Exploration;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;
using L=Omni.Logical;

namespace Omni.SolarSystem.Editor
{
    /// <summary>SolarSystem編集Sceneの同一世代の32体poseと編集epochから環演出入力を捕捉する。Game Directorを参照しない。</summary>
    internal sealed class SolarSceneViewRingInputs
    {
        private readonly Scene scene;
        private readonly Dictionary<SolarBody,SolarSystemBody> bodies=new Dictionary<SolarBody,SolarSystemBody>();
        private readonly Dictionary<SolarBody,UnityEngine.Transform> parents=new Dictionary<SolarBody,UnityEngine.Transform>();
        private readonly Dictionary<SolarBody,L.Transform> poses=new Dictionary<SolarBody,L.Transform>();
        private readonly SolarSystemShading shading;
        private readonly UnityEngine.Transform shadingParent;
        private readonly bool ready;
        internal string LastFailure{get;private set;}="NotCaptured";
        internal SolarSceneViewRingInputs(Scene source)
        {
            scene=source;
            if(!ValidScene())return;
            foreach(var body in ReadBodies())
            {
                if(body==null||body.Pose==null||!bodies.TryAdd(body.Body,body))return;
                parents[body.Body]=body.transform.parent;poses[body.Body]=body.Pose;
            }
            if(bodies.Count!=SolarBodies.Count)return;
            var lights=ReadLights();if(lights.Length!=1)return;
            shading=lights[0];shadingParent=shading.transform.parent;ready=true;
        }
        private bool ValidScene()=>!EditorApplication.isPlayingOrWillChangePlaymode&&scene.IsValid()&&scene.isLoaded&&
            scene.path==SolarSystemSceneBuilder.ScenePath&&SceneManager.GetActiveScene()==scene;
        private SolarSystemBody[] ReadBodies()=>scene.GetRootGameObjects().SelectMany(x=>x.GetComponentsInChildren<SolarSystemBody>(true)).ToArray();
        private SolarSystemShading[] ReadLights()=>scene.GetRootGameObjects().SelectMany(x=>x.GetComponentsInChildren<SolarSystemShading>(true)).ToArray();
        private bool Fail(string reason){LastFailure=reason;return false;}

        /// <summary>camera移動と描画直前に同じ編集Sceneの入力を捕捉する。追加/差替え/親変更/無効化は拒否する。</summary>
        internal bool TryCapture(out Frame frame)
        {
            frame=null;
            if(!ready||!ValidScene()||SolarSystemShading.EditEpochUtc!=SolarSystemSceneBuilder.BuildEpochUtc)return Fail("SceneOrEpochUnavailable");
            try
            {
                var current=ReadBodies();var lights=ReadLights();
                if(current.Length!=SolarBodies.Count||lights.Length!=1||lights[0]!=shading||shading==null||shading.transform.parent!=shadingParent||
                    !shading.TryGetEditLighting(out double intensity,out double exposure))return Fail("SceneLightingUnavailable");
                var positions=new L.Vector3[SolarBodies.Count];var rotations=new Matrix3[SolarBodies.Count];
                var seen=new HashSet<SolarBody>();
                foreach(var body in current)
                {
                    if(body==null||!seen.Add(body.Body)||!bodies.TryGetValue(body.Body,out var expected)||body!=expected||body.gameObject.scene!=scene||
                        body.transform.parent!=parents[body.Body]||body.Pose!=poses[body.Body]||!body.isActiveAndEnabled||
                        !body.Pose.TryGetWorldAffine(out var center,out var basis)||!TryRotation(body.Body,basis,out var rotation))return Fail("SceneBodyPoseUnavailable");
                    positions[(int)body.Body]=center.Value;rotations[(int)body.Body]=rotation;
                }
                var saturn=bodies[SolarBody.Saturn];var material=saturn.GetComponent<MeshRenderer>()?.sharedMaterial;
                if(material==null||!material.HasProperty("_SolarRing"))return Fail("RingDimensionsUnavailable");
                Vector4 ring=material.GetVector("_SolarRing");
                if(!float.IsFinite(ring.x)||!float.IsFinite(ring.y)||!(ring.x>1&&ring.y>ring.x&&ring.y<3))return Fail("RingDimensionsUnavailable");
                double tt=SolarTime.UtcToTtSeconds(SolarSystemShading.EditEpochUtc);
                if(!SolarMinorLightingFrame.TryCreate(tt,positions,intensity,exposure,out var lighting))return Fail("SceneLightingUnavailable");
                frame=new Frame(positions,rotations,tt,lighting,saturn.EquatorialRadiusMeters*((double)ring.x+ring.y)*.5,saturn.gameObject.layer);
                LastFailure="";return true;
            }
            catch(Exception e){return Fail("SceneCaptureFailed: "+e.GetType().Name);}
        }

        // body meshの基底には直径scaleが入る。実寸契約が変わっているSceneを暗黙に通常サイズとして使わない。
        private static bool TryRotation(SolarBody body,L.Matrix3x3 basis,out Matrix3 rotation)
        {
            rotation=default;
            var a=new Double3(SolarSystemMath.Read(basis.M00),SolarSystemMath.Read(basis.M10),SolarSystemMath.Read(basis.M20));
            var b=new Double3(SolarSystemMath.Read(basis.M01),SolarSystemMath.Read(basis.M11),SolarSystemMath.Read(basis.M21));
            var c=new Double3(SolarSystemMath.Read(basis.M02),SolarSystemMath.Read(basis.M12),SolarSystemMath.Read(basis.M22));
            Double3 expected=SolarSystemMath.Read(SolarSystemBody.DiameterScale(body));
            if(!a.IsFinite||!b.IsFinite||!c.IsFinite||Math.Abs(a.Length/expected.X-1)>1e-7||
                Math.Abs(b.Length/expected.Y-1)>1e-7||Math.Abs(c.Length/expected.Z-1)>1e-7)return false;
            a=a.Normalized;b=b.Normalized;c=c.Normalized;
            if(Math.Abs(Double3.Dot(a,b))>1e-7||Math.Abs(Double3.Dot(a,c))>1e-7||Math.Abs(Double3.Dot(b,c))>1e-7||
                Double3.Dot(Double3.Cross(a,b),c)<1-1e-7)return false;
            rotation=new Matrix3(a.X,b.X,c.X,a.Y,b.Y,c.Y,a.Z,b.Z,c.Z);return true;
        }

        /// <summary>編集poseを1回のTick/提出の間だけ固定した入力。単位はLogicalメートル。</summary>
        internal sealed class Frame:SolarSystemCameraController.IBodyState,ISolarBodyFrames
        {
            private readonly L.Vector3[] positions;
            private readonly Matrix3[] rotations;
            internal double TtSeconds{get;}
            internal SolarMinorLightingFrame Lighting{get;}
            internal double RingRadiusMeters{get;}
            internal int Layer{get;}
            internal Frame(L.Vector3[] p,Matrix3[] r,double tt,SolarMinorLightingFrame lighting,double radius,int layer)
            {positions=p;rotations=r;TtSeconds=tt;Lighting=lighting;RingRadiusMeters=radius;Layer=layer;}
            public L.Vector3 Position(SolarBody body)=>positions[(int)body];
            public double Radius(SolarBody body)=>SolarSystemEphemeris.RadiiMeters(body).X;
            public Matrix3 BodyToWorld(SolarBody body)=>rotations[(int)body];
        }
    }
}
