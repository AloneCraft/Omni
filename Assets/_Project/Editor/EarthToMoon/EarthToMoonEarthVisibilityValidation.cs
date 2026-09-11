using System;
using System.Linq;
using UnityEngine;

namespace Omni.EarthToMoon.Editor{
    /// <summary>軌道乗り換えで地球の円盤へ向かう視線が、近傍の不透明部品に隠れる割合を検査します。</summary>
    internal static class EarthToMoonEarthVisibilityValidation{
        public static string Run(EarthToMoonDirector director){
            var all=director.gameObject.scene.GetRootGameObjects().SelectMany(g=>g.GetComponentsInChildren<Transform>(true)).ToArray();
            var cabin=all.Single(t=>t.name=="EarthCabin");var ship=all.Single(t=>t.name=="TransferShip");var dock=all.Single(t=>t.name=="EarthOrbitalDock");
            int minimum=9;double worstTime=0;
            for(int step=0;step<=900;step++){
                double time=125+step/30d;var f=EarthToMoonRideModel.Evaluate(time);
                var delta=EarthToMoonMath.Subtract(Omni.Logical.Vector3.Zero,f.Camera.Position);double distance=EarthToMoonMath.Length(delta);
                var forward=new Vector3((float)(EarthToMoonMath.Read(delta.X)/distance),(float)(EarthToMoonMath.Read(delta.Y)/distance),(float)(EarthToMoonMath.Read(delta.Z)/distance));
                var right=Vector3.Cross(forward,Vector3.up).normalized;var up=Vector3.Cross(right,forward);
                float radius=(float)Math.Tan(Math.Asin(EarthToMoonMath.Read(EarthToMoonMath.EarthRadius)/distance));
                int visible=0;
                for(int y=-1;y<=1;y++){for(int x=-1;x<=1;x++){
                    var direction=(forward+radius*0.6f*(x*right+y*up)).normalized;
                    var dockPose=new EarthToMoonRideModel.Pose(EarthToMoonRideModel.EarthPoint(0,EarthToMoonTetherModel.EarthStationAltitude,0),EarthToMoonRideModel.EarthRotation);
                    if(!Blocked(cabin,f.EarthCabin,f.Camera.Position,direction,f.EarthDoor)&&!Blocked(ship,f.Ship,f.Camera.Position,direction,f.ShipDoor)&&!Blocked(dock,dockPose,f.Camera.Position,direction,0)){visible++;}
                }}
                if(visible<minimum){minimum=visible;worstTime=time;}
            }
            string result="Earth disk unoccluded rays minimum="+minimum+"/9 at "+worstTime+"s over 901 transfer frames.";
            if(minimum<5){throw new InvalidOperationException(result);}
            return "PASS "+result;
        }
        private static bool Blocked(Transform root,EarthToMoonRideModel.Pose pose,Omni.Logical.Vector3 eye,Vector3 worldDirection,float door){
            var delta=EarthToMoonMath.Subtract(eye,pose.Position);if(EarthToMoonMath.Length(delta)>200){return false;}
            var inverse=Quaternion.Inverse(pose.Rotation);
            var localEye=inverse*new Vector3((float)EarthToMoonMath.Read(delta.X),(float)EarthToMoonMath.Read(delta.Y),(float)EarthToMoonMath.Read(delta.Z));
            var localDirection=inverse*worldDirection;
            foreach(var mesh in root.GetComponentsInChildren<MeshFilter>(true)){
                var renderer=mesh.GetComponent<MeshRenderer>();if(renderer==null||!renderer.enabled||!renderer.gameObject.activeInHierarchy){continue;}
                var material=renderer.sharedMaterial;if(material!=null&&material.HasProperty("_Surface")&&material.GetFloat("_Surface")>0.5f){continue;}
                Matrix4x4 matrix=Matrix4x4.identity;var t=mesh.transform;
                while(t!=root){var p=t.localPosition;if(t.name.EndsWith("Door",StringComparison.Ordinal)){p.y=1.15f+door*2.5f;}matrix=Matrix4x4.TRS(p,t.localRotation,t.localScale)*matrix;t=t.parent;}
                var inv=matrix.inverse;var ray=new Ray(inv.MultiplyPoint3x4(localEye),inv.MultiplyVector(localDirection));
                if(mesh.sharedMesh.bounds.IntersectRay(ray,out float hit)&&hit>0.001f){return true;}
            }
            return false;
        }
    }
}
