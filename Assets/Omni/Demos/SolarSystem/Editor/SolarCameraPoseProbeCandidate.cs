using System;
using System.Globalization;
using System.IO;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;
using L=Omni.Logical;
using Q=UnityEngine.Quaternion;

namespace Omni.SolarSystem.Editor{
    /// <summary>SolarSystem 起動時のカメラ姿勢を読み取り比較する、明示呼出し専用の候補です。</summary>
    internal static class SolarCameraPoseProbeCandidate{
        private const string ScenePath="Assets/Omni/Demos/SolarSystem/SolarSystem.unity";
        private const string OutputDirectory="TestResults/ChatConsolidation/20261026-163640/Execution02/PoseProbe";
        private const int FramesAfterCommand=3;
        private static bool s_ComparePending;
        private static int s_TargetFrame;
        private static double s_Deadline;

        [Serializable] private sealed class SnapshotData{
            public string scenePath,sceneHandleRaw,cameraEntityIdHex;
            public string[] cameraPosePositionRaw3Hex,cameraPoseRotationRaw2Hex;
            public float[] cameraTransformLocalRotation;
            public string inputLimitation;
        }
        [Serializable] private sealed class CompareData{
            public string status,scenePath,sceneHandleRaw,snapshotSceneHandleRaw,cameraEntityIdHex,snapshotCameraEntityIdHex,failure;
            public int observedFrame;
            public string[] cameraPosePositionRaw3Hex,controllerPositionRaw3Hex;
            public string[] cameraPoseRotationRaw2Hex,controllerRotationRaw2Hex;
            public bool cameraPoseMatchesSnapshotPosition,cameraPoseMatchesSnapshotRotation,controllerMatchesSnapshotPosition,controllerMatchesSnapshotRotation;
            public bool rawPositionEqual,rawRotationEqual,rawPoseEqual;
            public float floatOrientationDeltaDegrees;
            public string inputLimitation;
        }
        private readonly struct Context{
            public readonly Scene Scene;public readonly SolarSystemDirector Director;public readonly Camera Camera;public readonly L.Transform Pose;
            public Context(Scene scene,SolarSystemDirector director,Camera camera,L.Transform pose){this.Scene=scene;this.Director=director;this.Camera=camera;this.Pose=pose;}
        }

        /// <summary>非Play・非dirtyのSolarSystem Sceneから保存姿勢のraw値を専用JSONへ保存します。</summary>
        public static string Snapshot(){
            if(EditorApplication.isPlaying){throw new InvalidOperationException("Snapshot requires Edit mode.");}
            Context context=FindContext();
            if(context.Scene.isDirty){throw new InvalidOperationException("SolarSystem Scene is dirty; snapshot refused.");}
            SnapshotData data=Capture(context);
            Directory.CreateDirectory(OutputDirectory);
            string path=Path.Combine(OutputDirectory,"camera-pose-snapshot.json");
            File.WriteAllText(path,JsonUtility.ToJson(data,true),new System.Text.UTF8Encoding(false));
            return path;
        }

        /// <summary>Play中に3フレーム進んだ後、Logical CameraPose と Director controller を読み取り専用で比較します。</summary>
        public static string Compare(){
            if(s_ComparePending){throw new InvalidOperationException("A camera pose comparison is already pending.");}
            if(!EditorApplication.isPlaying){throw new InvalidOperationException("Compare requires Play mode.");}
            SnapshotData snapshot=ReadSnapshot();
            Context context=FindContext();
            if(!context.Director.Started){throw new InvalidOperationException("SolarSystem Director has not started.");}
            if(!string.Equals(snapshot.scenePath,context.Scene.path,StringComparison.Ordinal)){throw new InvalidOperationException("Snapshot and Play Scene paths differ.");}
            s_TargetFrame=Time.frameCount+FramesAfterCommand;s_Deadline=EditorApplication.timeSinceStartup+10;s_ComparePending=true;
            EditorApplication.update+=CompareOnUpdate;
            return "queued; waiting for "+FramesAfterCommand+" Play frames";
        }

        private static void CompareOnUpdate(){
            if(!s_ComparePending){return;}
            if(!EditorApplication.isPlaying){WriteFailure("Play ended before sampling.");Unsubscribe();return;}
            if(EditorApplication.timeSinceStartup>s_Deadline){WriteFailure("Play frames did not advance within 10 seconds.");Unsubscribe();return;}
            if(Time.frameCount<s_TargetFrame){EditorApplication.QueuePlayerLoopUpdate();return;}
            try{
                SnapshotData snapshot=ReadSnapshot();Context context=FindContext();
                if(!context.Director.Started){throw new InvalidOperationException("SolarSystem Director is not started at sample time.");}
                L.Vector3 cameraPosition=context.Pose.LocalPosition,controllerPosition=context.Director.CameraController.Position;
                L.Quaternion cameraRotation=context.Pose.LocalRotation;
                L.Quaternion controllerRotation=SolarSystemMath.Rotation(context.Director.CameraController.Rotation);
                Q renderedRotation=context.Camera.transform.localRotation,controllerFloatRotation=context.Director.CameraController.Rotation;
                bool positionEqual=cameraPosition.Equals(controllerPosition),rotationEqual=cameraRotation.Equals(controllerRotation);
                CompareData result=new CompareData{
                    status="sampled",scenePath=context.Scene.path,sceneHandleRaw=SceneHandleRaw(context.Scene),snapshotSceneHandleRaw=snapshot.sceneHandleRaw,cameraEntityIdHex=CameraEntity(context.Camera),
                    snapshotCameraEntityIdHex=snapshot.cameraEntityIdHex,observedFrame=Time.frameCount,
                    cameraPosePositionRaw3Hex=PositionRaw(cameraPosition),controllerPositionRaw3Hex=PositionRaw(controllerPosition),
                    cameraPoseRotationRaw2Hex=RotationRaw(cameraRotation),controllerRotationRaw2Hex=RotationRaw(controllerRotation),
                    cameraPoseMatchesSnapshotPosition=Same(snapshot.cameraPosePositionRaw3Hex,PositionRaw(cameraPosition)),cameraPoseMatchesSnapshotRotation=Same(snapshot.cameraPoseRotationRaw2Hex,RotationRaw(cameraRotation)),
                    controllerMatchesSnapshotPosition=Same(snapshot.cameraPosePositionRaw3Hex,PositionRaw(controllerPosition)),controllerMatchesSnapshotRotation=Same(snapshot.cameraPoseRotationRaw2Hex,RotationRaw(controllerRotation)),
                    rawPositionEqual=positionEqual,rawRotationEqual=rotationEqual,rawPoseEqual=positionEqual&&rotationEqual,
                    floatOrientationDeltaDegrees=Q.Angle(renderedRotation,controllerFloatRotation),inputLimitation=InputLimitation
                };
                WriteCompare(result);
            }catch(Exception error){WriteFailure(error.GetType().Name+": "+error.Message);}
            finally{Unsubscribe();}
        }

        private static Context FindContext(){
            if(SceneManager.sceneCount!=1){throw new InvalidOperationException("Sole SolarSystem Scene required.");}
            Scene found=default;int matches=0;
            for(int i=0;i<SceneManager.sceneCount;i++){Scene scene=SceneManager.GetSceneAt(i);if(scene.isLoaded&&string.Equals(scene.path,ScenePath,StringComparison.Ordinal)){found=scene;matches++;}}
            if(matches!=1){throw new InvalidOperationException("Exactly one loaded SolarSystem Scene is required; found "+matches+".");}
            SolarSystemDirector director=null;int directors=0;
            foreach(GameObject root in found.GetRootGameObjects())foreach(SolarSystemDirector item in root.GetComponentsInChildren<SolarSystemDirector>(true)){director=item;directors++;}
            if(directors!=1||director==null){throw new InvalidOperationException("Exactly one SolarSystemDirector is required.");}
            Camera camera=director.RenderCamera;
            if(camera==null||camera.gameObject.scene.handle.GetRawData()!=found.handle.GetRawData()){throw new InvalidOperationException("Director RenderCamera is missing or belongs to another Scene.");}
            L.Transform pose=camera.GetComponent<L.Transform>();
            if(pose==null||pose!=director.CameraPose){throw new InvalidOperationException("Director RenderCamera has no Logical Transform camera pose.");}
            return new Context(found,director,camera,pose);
        }

        private static SnapshotData Capture(Context context){
            L.Vector3 position=context.Pose.LocalPosition;L.Quaternion rotation=context.Pose.LocalRotation;
            Q local=context.Camera.transform.localRotation;
            return new SnapshotData{scenePath=context.Scene.path,sceneHandleRaw=SceneHandleRaw(context.Scene),cameraEntityIdHex=CameraEntity(context.Camera),
                cameraPosePositionRaw3Hex=PositionRaw(position),cameraPoseRotationRaw2Hex=RotationRaw(rotation),
                cameraTransformLocalRotation=new[]{local.x,local.y,local.z,local.w},inputLimitation=InputLimitation};
        }
        private static SnapshotData ReadSnapshot(){
            string path=Path.Combine(OutputDirectory,"camera-pose-snapshot.json");
            if(!File.Exists(path)){throw new FileNotFoundException("Run camera-pose-snapshot before compare.",path);}
            SnapshotData data=JsonUtility.FromJson<SnapshotData>(File.ReadAllText(path));
            if(data==null||data.cameraPosePositionRaw3Hex==null||data.cameraPoseRotationRaw2Hex==null){throw new InvalidDataException("Snapshot JSON is incomplete.");}
            return data;
        }
        private static readonly string InputLimitation="No user input is collected. Interpretation assumes no real user input occurred after snapshot; this helper cannot detect such input.";
        private static string SceneHandleRaw(Scene scene)=>scene.handle.GetRawData().ToString(CultureInfo.InvariantCulture);
        private static string CameraEntity(Camera camera)=>UnityEngine.EntityId.ToULong(camera.GetEntityId()).ToString("X16",CultureInfo.InvariantCulture);
        private static bool Same(string[] left,string[] right){if(left==null||right==null||left.Length!=right.Length){return false;}for(int i=0;i<left.Length;i++){if(!string.Equals(left[i],right[i],StringComparison.Ordinal)){return false;}}return true;}
        private static string[] PositionRaw(L.Vector3 value)=>new[]{Raw3(value.X.Raw),Raw3(value.Y.Raw),Raw3(value.Z.Raw)};
        private static string[] RotationRaw(L.Quaternion value)=>new[]{Raw2(value.X.Raw),Raw2(value.Y.Raw),Raw2(value.Z.Raw),Raw2(value.W.Raw)};
        private static string Raw3(L.IntRaw value)=>string.Join(":",value.Limb0.ToString("X16",CultureInfo.InvariantCulture),value.Limb1.ToString("X16",CultureInfo.InvariantCulture),value.Limb2.ToString("X16",CultureInfo.InvariantCulture));
        private static string Raw2(L.IntRaw128 value)=>string.Join(":",value.Limb0.ToString("X16",CultureInfo.InvariantCulture),value.Limb1.ToString("X16",CultureInfo.InvariantCulture));
        private static void WriteCompare(CompareData data)=>File.WriteAllText(Path.Combine(OutputDirectory,"camera-pose-compare.json"),JsonUtility.ToJson(data,true),new System.Text.UTF8Encoding(false));
        private static void WriteFailure(string error)=>File.WriteAllText(Path.Combine(OutputDirectory,"camera-pose-compare.json"),JsonUtility.ToJson(new CompareData{status="failed",failure=error,inputLimitation=InputLimitation},true),new System.Text.UTF8Encoding(false));
        private static void Unsubscribe(){EditorApplication.update-=CompareOnUpdate;s_ComparePending=false;}
    }
}