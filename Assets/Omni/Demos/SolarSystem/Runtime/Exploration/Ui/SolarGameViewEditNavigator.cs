#if UNITY_EDITOR
using System;
using Omni.Exploration;
using Omni.SolarSystem.Exploration;
using Omni.SolarSystem.Ephemeris;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.UIElements;
using UnityEngine.Rendering;
using L=Omni.Logical;

namespace Omni.SolarSystem.Exploration.Ui{
    /// <summary>SolarSystem Game Viewの編集用カタログと初期カメラ姿勢をシーンへ接続する。</summary>
    internal sealed class SolarGameViewEditNavigator:IExplorationNavigator,SolarSystemCameraController.IBodyState,IDisposable{
        private readonly SolarSystemDirector director;
        private readonly SolarSystemBody[] bodies=new SolarSystemBody[SolarBodies.Count];
        private VisualElement background;
        private IExplorationSession session;
        private SolarExplorationCatalog catalog;
        private ExplorationTarget selectedMinor;
        private SolarSelectedMinorRenderer minorRenderer;
        private SolarSaturnRingRenderer ringRenderer;
        private SolarSystemShading editShading;
        private SolarBody? selected;
        private bool dragging,bodiesLoaded;
        private int compareIndex=-1;
        private L.Transform.RawLocalPose[] savedBodies,previewBodies;
        private L.Transform.RawLocalPose savedCamera,previewCamera;
        private Vector2 last,down;
        internal SolarGameViewEditNavigator(SolarSystemDirector director){
            this.director=director;
            Undo.undoRedoPerformed+=OnUndoCompare;
            EditorSceneManager.sceneSaving+=OnSceneSaving;
            EditorSceneManager.sceneClosing+=OnSceneClosing;
            EditorApplication.playModeStateChanged+=OnPlayModeChanged;
            AssemblyReloadEvents.beforeAssemblyReload+=EndCompare;
            if(director!=null&&director.RenderCamera!=null)ringRenderer=SolarSaturnRingRenderer.ForEditGame(director.RenderCamera,()=>Ready&&!CompareActive);
            RenderPipelineManager.beginCameraRendering+=OnBeginCameraRendering;
        }
        /// <summary>編集時のカタログ選択を、この編集セッションに接続する。</summary>
        internal void BindSession(IExplorationSession value){session=value;}
        internal void BindCatalog(SolarExplorationCatalog value){catalog=value;}
        private void LoadBodies(){
            if(bodiesLoaded||director==null)return;
            var scene=director.gameObject.scene;
            if(!scene.IsValid()||!scene.isLoaded)return;
            foreach(var root in scene.GetRootGameObjects())
                foreach(var body in root.GetComponentsInChildren<SolarSystemBody>(true))
                    if((int)body.Body>=0&&(int)body.Body<bodies.Length)bodies[(int)body.Body]=body;
            bodiesLoaded=true;
        }
        public bool Moving=>false;
        private bool Ready=>!Application.isPlaying&&director!=null&&director.CameraPose!=null&&director.RenderCamera!=null;
        public L.Vector3 Position(SolarBody body)=>bodies[(int)body].Pose.LocalPosition;
        public double Radius(SolarBody body)=>SolarSystemEphemeris.RadiiMeters(body).X;
        private bool Available(SolarBody body){LoadBodies();return Ready&&(int)body>=0&&(int)body<bodies.Length&&bodies[(int)body]!=null&&bodies[(int)body].Pose!=null;}
        internal bool TryPosition(SolarBody body,out L.Vector3 position){
            if(Available(body)){position=Position(body);return true;}
            position=default;return false;
        }
        internal bool HasAllBodies(){foreach(var body in SolarBodies.All)if(!Available(body))return false;return true;}
        internal bool CompareActive=>compareIndex>=0;
        /// <summary>実寸の比較配置を一時表示し、最後の組の次に元の姿勢を戻す。</summary>
        internal void CycleCompare(){
            if(!HasAllBodies())return;
            if(compareIndex<0){
                savedBodies=new L.Transform.RawLocalPose[bodies.Length];previewBodies=new L.Transform.RawLocalPose[bodies.Length];
                foreach(var body in SolarBodies.All)savedBodies[(int)body]=bodies[(int)body].Pose.CaptureRawLocalPose();
                savedCamera=director.CameraPose.CaptureRawLocalPose();
            }
            compareIndex++;
            if(compareIndex>=SolarSystemCompare.Sets.Count){EndCompare();return;}
            director.EditCompareActive=true;
            try{
            var camera=director.RenderCamera;
            var layout=SolarSystemCompare.Layout(SolarSystemCompare.Sets[compareIndex],camera.fieldOfView,camera.aspect,director.BottomOccludedFraction);
            var positions=new L.Vector3[bodies.Length];var hidden=SolarSystemMath.Vector(new Double3(0,0,-4e13));
            for(int i=0;i<positions.Length;i++)positions[i]=hidden;
            for(int i=0;i<layout.Bodies.Count;i++)positions[(int)layout.Bodies[i]]=SolarSystemMath.Vector(layout.Positions[i]);
            foreach(var body in SolarBodies.All){var pose=bodies[(int)body].Pose;pose.LocalPosition=positions[(int)body];pose.SyncUnityTransform();previewBodies[(int)body]=pose.CaptureRawLocalPose();}
            director.CameraPose.LocalPosition=SolarSystemMath.Vector(layout.CameraPosition);
            director.CameraPose.LocalRotation=SolarSystemMath.Rotation(Quaternion.identity);director.CameraPose.SyncUnityTransform();
            previewCamera=director.CameraPose.CaptureRawLocalPose();EditorApplication.QueuePlayerLoopUpdate();
            }catch{EndCompare();throw;}
        }
        private void OnSceneSaving(UnityEngine.SceneManagement.Scene scene,string path){if(director!=null&&scene==director.gameObject.scene)EndCompare();}
        private void OnSceneClosing(UnityEngine.SceneManagement.Scene scene,bool removing){if(director!=null&&scene==director.gameObject.scene)EndCompare();}
        private void OnPlayModeChanged(PlayModeStateChange state){if(state==PlayModeStateChange.ExitingEditMode)EndCompare();}
        private void OnUndoCompare(){
            if(!CompareActive)return;
            // Undo が比較中の姿勢そのものを変更した場合は、その結果を復元先とする。
            foreach(var body in SolarBodies.All){int i=(int)body;savedBodies[i]=MergeUndo(savedBodies[i],previewBodies[i],bodies[i].Pose.CaptureRawLocalPose());}
            savedCamera=MergeUndo(savedCamera,previewCamera,director.CameraPose.CaptureRawLocalPose());
            EndCompare();
        }
        private static L.Transform.RawLocalPose MergeUndo(L.Transform.RawLocalPose saved,L.Transform.RawLocalPose preview,L.Transform.RawLocalPose current){
            return new L.Transform.RawLocalPose(
                current.Position.Equals(preview.Position)?saved.Position:current.Position,
                current.Rotation.Equals(preview.Rotation)?saved.Rotation:current.Rotation,
                current.Scale.Equals(preview.Scale)?saved.Scale:current.Scale);
        }
        private void EndCompare(){
            if(!CompareActive)return;
            compareIndex=-1;
            if(director!=null)director.EditCompareActive=false;
            if(director!=null&&director.CameraPose!=null){
                foreach(var body in SolarBodies.All){int i=(int)body;if(bodies[i]!=null&&bodies[i].Pose!=null)bodies[i].Pose.RestoreRawLocalPose(savedBodies[i]);}
                director.CameraPose.RestoreRawLocalPose(savedCamera);
            }
            savedBodies=null;previewBodies=null;EditorApplication.QueuePlayerLoopUpdate();
        }
        public void Select(ExplorationTarget target){
            if(SolarCatalogNavigator.TryBody(target,out var body)&&Available(body)){selectedMinor=null;minorRenderer?.ClearTarget();this.Frame(body);return;}
            if(TryMinor(target,out var center))FrameMinor(target,center);
        }
        public bool CanBegin(ExplorationTarget target,ExplorationAction action)=>(action==ExplorationAction.Frame||action==ExplorationAction.Approach)&&
            (SolarCatalogNavigator.TryBody(target,out var body)&&Available(body)||TryMinor(target,out _));
        public bool Begin(ExplorationTarget target,ExplorationAction action){
            if(!CanBegin(target,action))return false;
            // Select already frames on activation; repeated commands retain the adjusted view.
            return true;
        }
        public void Cancel(){}
        private static double EditTt=>SolarTime.UtcToTtSeconds(SolarSystemShading.EditEpochUtc);
        private bool TryMinor(ExplorationTarget target,out L.Vector3 center){
            center=default;
            return Ready&&target!=null&&target.MinorRow>=0&&double.IsFinite(target.RadiusMeters)&&target.RadiusMeters>0&&HasAllBodies()&&
                SolarMinorPositionResolver.TryPosition(catalog,target,EditTt,Position,out center);
        }
        private void FrameMinor(ExplorationTarget target,L.Vector3 center){
            EndCompare();var offset=SolarSystemMath.Difference(director.CameraPose.LocalPosition,center);
            var outward=offset.IsFinite&&offset.Length>0?offset.Normalized:new Double3(0,0,-1);
            if(TryPosition(SolarBody.Sun,out var sun))outward=PreferSunlitHemisphere(outward,SolarSystemMath.Difference(sun,center).Normalized);
            selected=null;selectedMinor=target;
            if(minorRenderer==null)minorRenderer=new SolarSelectedMinorRenderer(()=>!Application.isPlaying&&selectedMinor!=null&&!CompareActive);
            SetOffset(center,outward*Math.Max(target.RadiusMeters*4,SolarMinorNavigation.MinimumDistance(target.RadiusMeters)),"小天体を表示");
        }
        private void OnBeginCameraRendering(ScriptableRenderContext context,Camera camera){
            if(!Ready||CompareActive||camera!=director.RenderCamera||!HasAllBodies()){ringRenderer?.ClearRequest("Inactive");return;}
            if(ringRenderer==null)ringRenderer=SolarSaturnRingRenderer.ForEditGame(camera,()=>Ready&&!CompareActive);
            if(editShading==null){foreach(var root in director.gameObject.scene.GetRootGameObjects()){editShading=root.GetComponentInChildren<SolarSystemShading>(true);if(editShading!=null)break;}}
            if(editShading==null||!editShading.TryGetEditLighting(out double intensity,out double exposure))return;
            var positions=new L.Vector3[SolarBodies.Count];foreach(var body in SolarBodies.All)positions[(int)body]=Position(body);
            if(!SolarMinorLightingFrame.TryCreate(EditTt,positions,intensity,exposure,out var frame))return;
            var saturn=bodies[(int)SolarBody.Saturn];
            // 編集した実poseの軸を使い、暦から姿勢を取り直してSceneの編集を無視しない。
            if(saturn.Pose.TryGetWorldAffine(out var saturnCenter,out var basis)){
                Double3 x=new Double3(SolarSystemMath.Read(basis.M00),SolarSystemMath.Read(basis.M10),SolarSystemMath.Read(basis.M20));
                Double3 y=new Double3(SolarSystemMath.Read(basis.M01),SolarSystemMath.Read(basis.M11),SolarSystemMath.Read(basis.M21));
                Double3 z=new Double3(SolarSystemMath.Read(basis.M02),SolarSystemMath.Read(basis.M12),SolarSystemMath.Read(basis.M22));
                if(x.IsFinite&&y.IsFinite&&z.IsFinite&&x.Length>0&&y.Length>0&&z.Length>0){
                    x=x.Normalized;y=y.Normalized;z=z.Normalized;
                    var rotation=new Matrix3(x.X,y.X,z.X,x.Y,y.Y,z.Y,x.Z,y.Z,z.Z);
                    var worldPositions=new L.Vector3[SolarBodies.Count];bool complete=true;
                    foreach(var body in SolarBodies.All){if(!bodies[(int)body].Pose.TryGetWorldAffine(out var world,out _)){complete=false;break;}worldPositions[(int)body]=world.Value;}
                    if(complete&&Math.Abs(Double3.Dot(x,y))<1e-7&&Math.Abs(Double3.Dot(x,z))<1e-7&&Math.Abs(Double3.Dot(y,z))<1e-7&&
                        Double3.Dot(Double3.Cross(x,y),z)>1-1e-7&&SolarMinorLightingFrame.TryCreate(EditTt,worldPositions,intensity,exposure,out var ringFrame))
                        ringRenderer.TrySubmitEditGame(camera,director.gameObject.layer,saturnCenter.Value,rotation,EditTt,ringFrame);
                    else ringRenderer.ClearRequest("RingWorldPoseUnavailable");
                }
            }
            if(selectedMinor!=null&&minorRenderer!=null&&TryMinor(selectedMinor,out var center))
                minorRenderer.TrySubmitEditGame(selectedMinor,center,camera,EditTt,catalog.MinorTable[selectedMinor.MinorRow].Albedo,frame,director.gameObject.layer);
        }
        internal void Attach(VisualElement mount,IExplorationSession session){
            this.background?.RemoveFromHierarchy();this.session=session;
            background=new VisualElement{name="solar-edit-camera-input",pickingMode=PickingMode.Position,focusable=true};
            background.style.position=UnityEngine.UIElements.Position.Absolute;
            background.RegisterCallback<PointerDownEvent>(OnDown);background.RegisterCallback<PointerMoveEvent>(OnMove);background.RegisterCallback<PointerUpEvent>(OnUp);background.RegisterCallback<WheelEvent>(OnWheel);
            mount.Insert(0,background);
        }
        internal void SetInputRect(Rect rect){
            if(background==null)return;
            background.style.left=rect.x;background.style.top=rect.y;background.style.width=rect.width;background.style.height=rect.height;
        }
        private void Frame(SolarBody body){
            EndCompare();
            var camera=director.CameraPose;var center=Position(body);
            var outward=SolarSystemMath.Difference(camera.LocalPosition,center).Normalized;
            if(!outward.IsFinite||outward.Length<.9)outward=new Double3(0,0,-1);
            if(body!=SolarBody.Sun&&TryPosition(SolarBody.Sun,out var sun)){
                var sunDirection=SolarSystemMath.Difference(sun,center).Normalized;
                outward=PreferSunlitHemisphere(outward,sunDirection);
            }
            var facing=new Vector3((float)-outward.X,(float)-outward.Y,(float)-outward.Z);
            var up=Mathf.Abs(Vector3.Dot(facing,Vector3.up))>.99f?Vector3.forward:Vector3.up;
            Undo.RecordObjects(new UnityEngine.Object[]{camera,camera.transform},"天体を表示");
            camera.LocalPosition=SolarSystemMath.Add(center,SolarSystemMath.Vector(outward*(Radius(body)*3)));
            camera.LocalRotation=SolarSystemMath.Rotation(Quaternion.LookRotation(facing,up));camera.SyncUnityTransform();
            selected=body;EditorUtility.SetDirty(camera);EditorSceneManager.MarkSceneDirty(director.gameObject.scene);EditorApplication.QueuePlayerLoopUpdate();
        }
        /// <summary>夜側からの選択時は太陽方向の成分だけ反転し、昼側を初期表示する。</summary>
        private static Double3 PreferSunlitHemisphere(Double3 outward,Double3 sunDirection){
            if(!sunDirection.IsFinite||sunDirection.Length<.9)return outward;
            double dot=Double3.Dot(outward,sunDirection);
            return dot<0?(outward-sunDirection*(2*dot)).Normalized:outward;
        }
        private void OnDown(PointerDownEvent e){if(!Ready||e.button!=0)return;EndCompare();dragging=true;down=last=e.localPosition;background.CapturePointer(e.pointerId);e.StopPropagation();}
        private void OnMove(PointerMoveEvent e){
            if(!dragging)return;
            Vector2 current=e.localPosition,delta=current-last;last=current;
            if((current-down).sqrMagnitude<16)return;
            if(selectedMinor!=null&&TryMinor(selectedMinor,out var minorCenter)){
                var motion=new SolarMinorNavigation();
                if(motion.Begin(selectedMinor,ExplorationAction.Frame,director.CameraPose.LocalPosition,minorCenter)){
                    motion.InterruptTravel();motion.Update(minorCenter,0,delta.x,-delta.y);
                    SetOffset(minorCenter,SolarSystemMath.Difference(motion.Position,minorCenter),"小天体の視点を回転");
                }
                e.StopPropagation();return;
            }
            if(!selected.HasValue||!Available(selected.Value))return;
            // UI Toolkitは下向きが正、Input Systemは上向きが正。変換後は実行時と同じ周回処理を使う。
            var camera=director.CameraPose;
            var pose=EvaluateOrbit(camera.LocalPosition,SolarSystemMath.UnityRotation(camera.LocalRotation),selected.Value,this,delta);
            SetPose(pose.Position,pose.Rotation,"初期視点を回転");e.StopPropagation();
        }
        private static SolarMotionPose EvaluateOrbit(L.Vector3 position,Quaternion rotation,SolarBody body,SolarSystemCameraController.IBodyState bodies,Vector2 pointerDelta){
            var orbit=new SolarSystemCameraController();
            orbit.Place(position,rotation);orbit.FollowFromCurrent(body,bodies);
            orbit.Orbit(new Vector2(pointerDelta.x,-pointerDelta.y),bodies);
            return new SolarMotionPose(orbit.Position,orbit.Rotation);
        }
        private void OnUp(PointerUpEvent e){
            if(!dragging)return;dragging=false;background.ReleasePointer(e.pointerId);
            bool allAvailable=true;foreach(SolarBody body in SolarBodies.All)if(!Available(body)){allAvailable=false;break;}
            if(((Vector2)e.localPosition-down).sqrMagnitude<16&&Ready&&allAvailable){
                var pick=SolarSystemPicking.Pick(director.CameraPose.LocalPosition,SolarSystemMath.UnityRotation(director.CameraPose.LocalRotation),director.RenderCamera.fieldOfView,background.layout.width,background.layout.height,this,e.localPosition.x,e.localPosition.y,false);
                if(pick.Kind==SolarPickKind.Hit&&Available(pick.Body))session.Select(SolarExplorationCatalog.IdOf(pick.Body));
            }
            e.StopPropagation();
        }
        private void OnWheel(WheelEvent e){
            EndCompare();
            if(selectedMinor!=null&&TryMinor(selectedMinor,out var minorCenter)){
                var minorOffset=SolarSystemMath.Difference(director.CameraPose.LocalPosition,minorCenter);
                double minorDistance=Math.Max(SolarMinorNavigation.MinimumDistance(selectedMinor.RadiusMeters),minorOffset.Length*Math.Exp(e.delta.y*.05));
                if(minorOffset.Length>0&&double.IsFinite(minorDistance))SetOffset(minorCenter,minorOffset.Normalized*minorDistance,"小天体の視点の距離");
                e.StopPropagation();return;
            }
            if(!selected.HasValue||!Available(selected.Value))return;
            var body=selected.Value;var center=Position(body);var offset=SolarSystemMath.Difference(director.CameraPose.LocalPosition,center);
            double distance=Math.Max(Radius(body)*1.02,offset.Length*Math.Exp(e.delta.y*.05));
            if(offset.Length>0&&double.IsFinite(distance))SetOffset(center,offset.Normalized*distance,"初期視点の距離");e.StopPropagation();
        }
        private void SetOffset(L.Vector3 center,Double3 offset,string name){
            var direction=offset.Normalized;
            if(!direction.IsFinite||direction.Length<.9)return;
            var facing=new Vector3((float)-direction.X,(float)-direction.Y,(float)-direction.Z);
            var up=Mathf.Abs(Vector3.Dot(facing,Vector3.up))>.99f?Vector3.forward:Vector3.up;
            SetPose(SolarSystemMath.Add(center,SolarSystemMath.Vector(offset)),Quaternion.LookRotation(facing,up),name);
        }
        private void SetPose(L.Vector3 position,Quaternion rotation,string name){
            var camera=director.CameraPose;
            Undo.RecordObjects(new UnityEngine.Object[]{camera,camera.transform},name);
            camera.LocalPosition=position;camera.LocalRotation=SolarSystemMath.Rotation(rotation);camera.SyncUnityTransform();
            EditorUtility.SetDirty(camera);EditorSceneManager.MarkSceneDirty(director.gameObject.scene);EditorApplication.QueuePlayerLoopUpdate();
        }
        public void Dispose(){ringRenderer?.Dispose();ringRenderer=null;EndCompare();RenderPipelineManager.beginCameraRendering-=OnBeginCameraRendering;minorRenderer?.Dispose();minorRenderer=null;Undo.undoRedoPerformed-=OnUndoCompare;EditorSceneManager.sceneSaving-=OnSceneSaving;EditorSceneManager.sceneClosing-=OnSceneClosing;EditorApplication.playModeStateChanged-=OnPlayModeChanged;AssemblyReloadEvents.beforeAssemblyReload-=EndCompare;background?.RemoveFromHierarchy();background=null;session=null;catalog=null;selectedMinor=null;}
    }
}
#endif
