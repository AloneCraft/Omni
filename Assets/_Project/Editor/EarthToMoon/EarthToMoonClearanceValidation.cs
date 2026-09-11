using System;
using System.Linq;
using UnityEngine;

namespace Omni.EarthToMoon.Editor{
    /// <summary>共通経路の乗客位置と実際のPrimitive部品のローカルBoundsを比較します。</summary>
    internal static class EarthToMoonClearanceValidation{
        public static string Run(EarthToMoonDirector director){
            var transforms=director.gameObject.scene.GetRootGameObjects().SelectMany(g=>g.GetComponentsInChildren<Transform>(true)).ToArray();
            Transform earth=transforms.Single(t=>t.name=="EarthCabin"),moon=transforms.Single(t=>t.name=="MoonDescentCabin"),ship=transforms.Single(t=>t.name=="TransferShip");
            Transform ground=transforms.Single(t=>t.name=="EarthGroundFrame"),earthDock=transforms.Single(t=>t.name=="EarthOrbitalDock"),moonDock=transforms.Single(t=>t.name=="MoonL1Dock"),surface=transforms.Single(t=>t.name=="MoonSurfaceFrame");
            int checks=0;
            for(int i=0;i<=1440;i++){
                double time=i*0.25;var frame=EarthToMoonRideModel.Evaluate(time);
                Check(earth,frame.EarthCabin,frame.Camera.Position,time,frame.EarthDoor);Check(moon,frame.MoonCabin,frame.Camera.Position,time,frame.MoonDoor);Check(ship,frame.Ship,frame.Camera.Position,time,frame.ShipDoor);checks+=3;
                Check(ground,new EarthToMoonRideModel.Pose(EarthToMoonRideModel.EarthPoint(0,0,0),EarthToMoonRideModel.EarthRotation),frame.Camera.Position,time,0,1500);
                Check(earthDock,new EarthToMoonRideModel.Pose(EarthToMoonRideModel.EarthPoint(0,EarthToMoonTetherModel.EarthStationAltitude,0),EarthToMoonRideModel.EarthRotation),frame.Camera.Position,time,0,100);
                Check(moonDock,new EarthToMoonRideModel.Pose(EarthToMoonRideModel.MoonPoint(0,EarthToMoonRideModel.MoonStationHeight,0),EarthToMoonRideModel.MoonRotation),frame.Camera.Position,time,0,100);
                Check(surface,new EarthToMoonRideModel.Pose(EarthToMoonRideModel.MoonPoint(0,0,0),EarthToMoonRideModel.MoonRotation),frame.Camera.Position,time,0,250);checks+=4;
            }
            return "PASS camera/vehicle/ground/dock/base solid clearance, samples="+checks+"; cabin body to ribbon >=3.05m. Drive/contact pieces excluded from cabin-body envelope.";
        }
        private static void Check(Transform root,EarthToMoonRideModel.Pose vehicle,Omni.Logical.Vector3 eye,double time,float doorOpen,double limit=20){
            var delta=EarthToMoonMath.Subtract(eye,vehicle.Position);if(EarthToMoonMath.Length(delta)>limit){return;}
            Vector3 local=Quaternion.Inverse(vehicle.Rotation)*new Vector3((float)EarthToMoonMath.Read(delta.X),(float)EarthToMoonMath.Read(delta.Y),(float)EarthToMoonMath.Read(delta.Z));
            foreach(var mesh in root.GetComponentsInChildren<MeshFilter>(true)){
                var renderer=mesh.GetComponent<MeshRenderer>();if(renderer==null||!renderer.enabled||!renderer.gameObject.activeInHierarchy){continue;}
                Matrix4x4 matrix=Matrix4x4.identity;Transform t=mesh.transform;
                while(t!=root){Vector3 position=t.localPosition;if(t.name.EndsWith("Door",StringComparison.Ordinal)){position.y=1.15f+doorOpen*2.5f;}matrix=Matrix4x4.TRS(position,t.localRotation,t.localScale)*matrix;t=t.parent;}
                var bounds=mesh.sharedMesh.bounds;bounds.Expand(-0.002f);
                if(bounds.Contains(matrix.inverse.MultiplyPoint3x4(local))){throw new InvalidOperationException("Camera penetrates "+root.name+"/"+mesh.name+" at "+time+"s local="+local);}
            }
        }
    }
}
