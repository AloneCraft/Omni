using System;
using System.Collections.Generic;
using System.Linq;
using Omni.Editor.SceneViewNavigation;
using Omni.Exploration;
using Omni.SolarSystem.Ephemeris;
using Omni.SolarSystem.Exploration;
using Omni.SolarSystem.Exploration.Ui;
using UnityEditor;
using UnityEditor.Overlays;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UIElements;
using L=Omni.Logical;

namespace Omni.SolarSystem.Editor {
    /// <summary>編集 View 固有 navigation。詳細天体と小天体の Logical 位置を読みます。</summary>
    internal sealed class SolarSceneViewNavigator:IExplorationNavigator,IDisposable {
        private readonly SceneView view;private readonly Scene scene;
        private readonly SolarExplorationCatalog catalog;
        private SolarSceneViewMinorPosition minorPosition;
        private readonly SolarMinorNavigation minorNavigation=new SolarMinorNavigation();
        private ExplorationTarget minorTarget;
        private double minorUpdatedAt;
        private readonly SolarSceneViewRingInputs ringInputs;
        private SolarSystemCameraController ringNavigation;
        private double ringUpdatedAt;
        internal bool RingTravelActive=>Ready&&ringNavigation?.SaturnRingTravelActive==true;
        internal double RingProximityWeight=>RingTravelActive?ringNavigation.SaturnRingProximityWeight:0;
        internal SolarSceneViewRingInputs RingInputs=>ringInputs;
        private readonly Dictionary<SolarBody,SolarSystemBody> bodies=new Dictionary<SolarBody,SolarSystemBody>();
        private OmniSceneViewPose.Snapshot last;private bool disposed,moving;
        private L.Position3 start,end;private Quaternion startRotation,endRotation;private double started,duration;
        internal SolarSceneViewNavigator(SceneView view,Scene scene,SolarExplorationCatalog catalog=null){
            this.view=view;this.scene=scene;this.catalog=catalog;ringInputs=new SolarSceneViewRingInputs(scene);
            foreach(var body in scene.GetRootGameObjects().SelectMany(x=>x.GetComponentsInChildren<SolarSystemBody>(true)))
                if(!bodies.TryAdd(body.Body,body))throw new InvalidOperationException("Duplicate SolarSystemBody");
            EditorSceneManager.sceneOpened+=OnSceneOpened;EditorSceneManager.sceneClosed+=OnSceneClosed;
            EditorSceneManager.activeSceneChangedInEditMode+=OnActiveSceneChanged;EditorApplication.playModeStateChanged+=OnPlayModeChanged;
        }
        private bool Ready=>!disposed&&!EditorApplication.isPlayingOrWillChangePlaymode&&scene.IsValid()&&scene.isLoaded&&SceneManager.GetActiveScene()==scene;
        internal bool Active=>Ready;
        public bool Moving=>Ready&&moving;
        public void Select(ExplorationTarget target){if(ringNavigation!=null&&target?.LegacyBody!=(int)SolarBody.Saturn)Cancel();}
        private bool TryTarget(ExplorationTarget target,out L.Position3 position){
            position=default;
            return Ready&&SolarCatalogNavigator.TryBody(target,out SolarBody body)&&bodies.TryGetValue(body,out var source)&&source!=null&&source.gameObject.scene==scene&&source.Pose!=null&&source.Pose.TryGetWorldAffine(out position,out _);
        }
        private bool IsMinor(ExplorationTarget target)=>target!=null&&target.LegacyBody<0&&target.MinorRow>=0;
        private SolarSceneViewMinorPosition MinorPosition(){
            if(minorPosition==null&&catalog!=null)minorPosition=new SolarSceneViewMinorPosition(catalog,scene);
            return minorPosition;
        }
        public bool CanBegin(ExplorationTarget target,ExplorationAction action){
            if(!Ready||(action!=ExplorationAction.Frame&&action!=ExplorationAction.Approach)||!OmniSceneViewPose.TryCapture(view,out _))return false;
            if(IsMinor(target))return MinorPosition()?.CanBegin(target)==true;
            if(target?.LegacyBody==(int)SolarBody.Saturn&&action==ExplorationAction.Approach)return ringInputs.TryCapture(out _);
            return (action==ExplorationAction.Frame||target!=null)&&TryTarget(target,out _);
        }
        // 視点が対象中心にある場合は、既存Viewの後方を相対方向として使う。
        // Logical絶対位置はfloatへ変換しない。差分が非zeroで正規化不能なら拒否する。
        private static bool TryOutward(in L.Position3 eye,in L.Position3 center,Quaternion rotation,out L.Vector3 outward){
            outward=default;
            if(!L.Position3.TryDifference(eye,center,out var relative))return false;
            if(L.Vector3.TryNormalize(relative,out outward))return true;
            if(!relative.Equals(L.Vector3.Zero))return false;
            Vector3 direction=rotation*Vector3.back;
            if(!float.IsFinite(direction.x)||!float.IsFinite(direction.y)||!float.IsFinite(direction.z)||
                !L.Scalar.TryFromFloat(direction.x,out var x)||!L.Scalar.TryFromFloat(direction.y,out var y)||!L.Scalar.TryFromFloat(direction.z,out var z))return false;
            var value=new L.Vector3(x,y,z);return L.Vector3.TryNormalize(value,out outward);
        }
        public bool Begin(ExplorationTarget target,ExplorationAction action){
            if(!CanBegin(target,action))return false;
            if(IsMinor(target)){ringNavigation=null;return BeginMinor(target,action);}
            if(target?.LegacyBody==(int)SolarBody.Saturn&&action==ExplorationAction.Approach)return BeginSaturnRing();
            ringNavigation=null;
            if(!TryTarget(target,out var center)||!OmniSceneViewPose.TryCapture(view,out var now)||
                !TryOutward(now.Eye,center,now.Rotation,out var outward)||
                !L.Scalar.TryFromDouble(action==ExplorationAction.Frame?Math.Max(target.RadiusMeters*3,100):target.Kind==ExplorationTargetKind.Star?target.RadiusMeters*2:target.RadiusMeters+Math.Max(20,target.RadiusMeters*.02),out var distance)||
                !L.Vector3.TryScale(outward,distance,out var offset)||!L.Position3.TryAdd(center,offset,out var destination)||
                !outward.X.TryToFloat(out float x)||!outward.Y.TryToFloat(out float y)||!outward.Z.TryToFloat(out float z))return false;
            Vector3 facing=-new Vector3(x,y,z);if(facing.sqrMagnitude<.9f)return false;
            Vector3 up=Mathf.Abs(Vector3.Dot(facing.normalized,Vector3.up))>.99f?Vector3.forward:Vector3.up;
            minorNavigation.Cancel();minorTarget=null;last=now;
            start=now.Eye;end=destination;startRotation=now.Rotation;endRotation=Quaternion.LookRotation(facing,up);
            duration=action==ExplorationAction.Frame?2.5:8;started=EditorApplication.timeSinceStartup;moving=true;return true;
        }
        private bool BeginMinor(ExplorationTarget target,ExplorationAction action){
            if(!MinorPosition().TryBegin(target,out var center)||!OmniSceneViewPose.TryCapture(view,out var now)||
                !minorNavigation.Begin(target,action,now.Eye.Value,center))return false;
            minorTarget=target;last=now;startRotation=now.Rotation;
            minorUpdatedAt=EditorApplication.timeSinceStartup;moving=true;return true;
        }
        public void Cancel(){moving=false;minorNavigation.Cancel();minorTarget=null;ringNavigation=null;}
        private bool BeginSaturnRing(){
            if(!ringInputs.TryCapture(out var input)||!OmniSceneViewPose.TryCapture(view,out var now))return false;
            try{
                var controller=new SolarSystemCameraController{Frames=input};controller.Place(now.Eye.Value,now.Rotation);
                controller.TravelViaSaturnRing(input.RingRadiusMeters,input);
                minorNavigation.Cancel();minorTarget=null;ringNavigation=controller;last=now;
                ringUpdatedAt=EditorApplication.timeSinceStartup;moving=true;return true;
            }catch(Exception){Cancel();return false;}
        }
        private void TickSaturnRing(){
            if(!ringInputs.TryCapture(out var input)){Cancel();return;}
            try{
                double now=EditorApplication.timeSinceStartup;if(now<=ringUpdatedAt)return;
                ringNavigation.Frames=input;
                ringNavigation.Update(new SolarSystemInputSnapshot{DeltaTime=(float)(now-ringUpdatedAt)},input);ringUpdatedAt=now;
                if(!OmniSceneViewPose.TryMove(last,new L.Position3(ringNavigation.Position),ringNavigation.Rotation)||!OmniSceneViewPose.TryCapture(view,out last)){Cancel();return;}
                if(!ringNavigation.SaturnRingTravelActive)Cancel();
            }catch(Exception){Cancel();}
        }
        private void TickMinor(){
            if(!MinorPosition().TryPosition(minorTarget,out var center)){Cancel();return;}
            try{
                double current=EditorApplication.timeSinceStartup;
                if(current<=minorUpdatedAt)return;
                minorNavigation.Update(center,Math.Max(0,current-minorUpdatedAt));minorUpdatedAt=current;
                var outward=minorNavigation.Offset.Normalized;
                if(!outward.IsFinite||outward.Length<.9){Cancel();return;}
                Vector3 facing=-new Vector3((float)outward.X,(float)outward.Y,(float)outward.Z);
                if(!float.IsFinite(facing.x)||!float.IsFinite(facing.y)||!float.IsFinite(facing.z)||facing.sqrMagnitude<.9f){Cancel();return;}
                Vector3 up=Mathf.Abs(Vector3.Dot(facing.normalized,Vector3.up))>.99f?Vector3.forward:Vector3.up;
                Quaternion desired=Quaternion.LookRotation(facing,up);
                var rotation=Quaternion.Slerp(startRotation,desired,(float)minorNavigation.LookProgress);
                if(!OmniSceneViewPose.TryMove(last,new L.Position3(minorNavigation.Position),rotation)||!OmniSceneViewPose.TryCapture(view,out last)){Cancel();return;}
                if(!minorNavigation.Moving)Cancel();
            }catch(Exception){Cancel();}
        }
        internal void Tick(){
            if(!moving)return;
            if(!Ready){Cancel();return;}
            if(!OmniSceneViewPose.TryCapture(view,out var now)||!now.Eye.Equals(last.Eye)||!now.Rotation.Equals(last.Rotation)){Cancel();return;}
            if(ringNavigation!=null){TickSaturnRing();return;}
            if(minorTarget!=null){TickMinor();return;}
            double t=Math.Min(1,Math.Max(0,(EditorApplication.timeSinceStartup-started)/duration));double smooth=t*t*(3-2*t);
            if(!L.Scalar.TryFromDouble(smooth,out var amount)||!L.Vector3.TryLerp(start.Value,end.Value,amount,out var value)||
                !OmniSceneViewPose.TryMove(last,new L.Position3(value),Quaternion.Slerp(startRotation,endRotation,(float)smooth))||!OmniSceneViewPose.TryCapture(view,out last)){moving=false;return;}
            if(t>=1)moving=false;
        }
        internal void OnSceneGui(SceneView source){
            if(!moving||source!=view)return;
            var e=Event.current;
            if(e!=null&&(e.type==EventType.MouseDown||e.type==EventType.MouseDrag||e.type==EventType.ScrollWheel||e.type==EventType.KeyDown))Cancel();
        }
        private void OnSceneOpened(Scene _,OpenSceneMode __){Cancel();}
        private void OnSceneClosed(Scene _){Cancel();}
        private void OnActiveSceneChanged(Scene _,Scene __){Cancel();}
        private void OnPlayModeChanged(PlayModeStateChange _){Cancel();}
        public void Dispose(){
            if(disposed)return;Cancel();disposed=true;
            EditorSceneManager.sceneOpened-=OnSceneOpened;EditorSceneManager.sceneClosed-=OnSceneClosed;
            EditorSceneManager.activeSceneChangedInEditMode-=OnActiveSceneChanged;EditorApplication.playModeStateChanged-=OnPlayModeChanged;
        }
    }
}
