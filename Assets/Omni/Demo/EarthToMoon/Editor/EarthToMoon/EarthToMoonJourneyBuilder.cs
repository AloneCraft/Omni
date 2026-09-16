using System;
using System.IO;
using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Playables;
using UnityEngine.Timeline;
using L=Omni.Logical;
using V=UnityEngine.Vector3;
using Q=UnityEngine.Quaternion;

namespace Omni.EarthToMoon.Editor{
    /// <summary>既存Scene・Logical Root・参照を保ち、役割ごとのPrimitiveだけを差分更新します。</summary>
    internal static class EarthToMoonJourneyBuilder{
        private const string Folder=EarthToMoonBuilder.Folder;
        private static Material s_White,s_Dark,s_FoundationCyan,s_Amber,s_Blue,s_Glass;
        private static Mesh s_BuiltinCubeMesh;
        /// <summary>JourneyとLunarGateの章を定義へ同期し、未参照サブアセットをバックアップ後に除去します。</summary>
        public static string CleanTimelineSubAssets(){
            if(EditorApplication.isPlaying){throw new InvalidOperationException("再生中はTimelineを整理できません。");}
            string backup="Logs/EarthToMoon/Backups/TimelineSubAssets-"+DateTime.Now.ToString("yyyyMMdd-HHmmss-fff");Directory.CreateDirectory(backup);
            var report=new List<string>();
            foreach(string name in new[]{"Journey","LunarGate"}){
                string path=Folder+"/Timeline/"+name+".playable";var timeline=AssetDatabase.LoadAssetAtPath<TimelineAsset>(path);
                var definition=AssetDatabase.LoadAssetAtPath<EarthToMoonDefinition>(Folder+"/Configuration/"+name+".asset");
                if(timeline==null){throw new FileNotFoundException("Timelineが見つかりません。",path);}
                if(definition==null){throw new FileNotFoundException("章定義が見つかりません。",name);}
                File.Copy(path,backup+"/"+Path.GetFileName(path));
                EarthToMoonPresentationTrack captions=null;
                foreach(var track in timeline.GetRootTracks()){if(track is EarthToMoonPresentationTrack candidate&&captions==null){captions=candidate;}}
                if(captions==null){captions=timeline.CreateTrack<EarthToMoonPresentationTrack>(null,"日本語字幕 / chapters");}
                SynchronizePresentationClips(captions,definition);
                int removed=Omni.Editor.ReferencedSubAssetCleaner.RemoveUnreferencedSubAssets(timeline);
                report.Add(name+" clips="+(definition.Shots.Length-1)+" removed="+removed);
            }
            AssetDatabase.SaveAssets();return string.Join("\n",report);
        }
        /// <summary>字幕Trackのクリップ数・開始時刻・長さ・章名を定義のShot列へ同期します。</summary>
        private static void SynchronizePresentationClips(EarthToMoonPresentationTrack captions,EarthToMoonDefinition definition){
            var clips=new List<TimelineClip>(captions.GetClips());int desired=definition.Shots.Length-1;
            for(int i=0;i<desired;i++){
                TimelineClip clip=i<clips.Count?clips[i]:captions.CreateClip<EarthToMoonPresentationPlayableClip>();
                clip.start=definition.Shots[i].Time;clip.duration=definition.Shots[i+1].Time-clip.start;clip.displayName=definition.Shots[i].Title;
            }
            for(int i=desired;i<clips.Count;i++){captions.DeleteClip(clips[i]);}
        }
        /// <summary>月面試作と施設をそのまま保ち、同じGUIDの経路・字幕・Bakeだけを再生成します。</summary>
        public static void RebuildRoute(){
            if(EditorApplication.isPlaying){throw new InvalidOperationException("再生中は経路を生成できません。");}
            var director=EarthToMoonAutomation.GetDirector();var scene=director.gameObject.scene;
            if(scene.isDirty){throw new InvalidOperationException("EarthToMoonに未保存の変更があります。経路更新前に保存内容の確認が必要です。");}
            string backup="Logs/EarthToMoon/Backups/Route-"+DateTime.Now.ToString("yyyyMMdd-HHmmss-fff");Directory.CreateDirectory(backup);
            File.Copy(EarthToMoonBuilder.ScenePath,backup+"/EarthToMoon.unity");
            foreach(string folder in new[]{"Timeline","Configuration"}){Directory.CreateDirectory(backup+"/"+folder);foreach(string file in Directory.GetFiles(Folder+"/"+folder)){File.Copy(file,backup+"/"+folder+"/"+Path.GetFileName(file));}}
            var main=Definition("Journey",false);var preview=Definition("LunarGate",true);
            var mainTimeline=Timeline(main,"Journey",director,out string mainGuid,out string mainHash,out var rides);
            var previewTimeline=Timeline(preview,"LunarGate",director,out string previewGuid,out string previewHash,out var previewRides);
            director.ConfigureSequences(main,preview,mainTimeline,previewTimeline,AssetDatabase.AssetPathToGUID(EarthToMoonBuilder.ScenePath),mainGuid,mainHash,previewGuid,previewHash,director.GetComponent<EarthToMoonRideRig>());
            director.SelectSequence(false);director.Seek(0);EditorUtility.SetDirty(director);AssetDatabase.SaveAssets();
            EditorSceneManager.MarkSceneDirty(scene);EditorSceneManager.SaveScene(scene);
            File.WriteAllText(backup+"/Generation.txt","Route and Bake only; facility geometry and surface materials retained.");
        }
        private static GameObject Find(UnityEngine.SceneManagement.Scene scene,string name){
            foreach(var root in scene.GetRootGameObjects()){foreach(var t in root.GetComponentsInChildren<Transform>(true)){if(t.name==name){return t.gameObject;}}}
            throw new InvalidOperationException("既存Sceneの役割がありません: "+name);
        }
        public static void Build(){
            if(EditorApplication.isPlaying){throw new InvalidOperationException("再生中は生成できません。");}
            var scene=UnityEngine.SceneManagement.SceneManager.GetSceneByPath(EarthToMoonBuilder.ScenePath);
            if(!scene.IsValid()){scene=EditorSceneManager.OpenScene(EarthToMoonBuilder.ScenePath,OpenSceneMode.Additive);}
            if(scene.isDirty){throw new InvalidOperationException("EarthToMoonに未保存の変更があります。保存または復旧コピーを先に行ってください。");}
            string backup="Logs/EarthToMoon/Backups/Journey-"+DateTime.Now.ToString("yyyyMMdd-HHmmss");Directory.CreateDirectory(backup);
            File.Copy(EarthToMoonBuilder.ScenePath,backup+"/EarthToMoon.unity");
            foreach(string folder in new[]{"Timeline","Configuration"}){Directory.CreateDirectory(backup+"/"+folder);foreach(string file in Directory.GetFiles(Folder+"/"+folder)){File.Copy(file,backup+"/"+folder+"/"+Path.GetFileName(file));}}
            UnityEngine.SceneManagement.SceneManager.SetActiveScene(scene);
            s_White=AssetDatabase.LoadAssetAtPath<Material>(Folder+"/Materials/Ceramic.mat");s_Dark=AssetDatabase.LoadAssetAtPath<Material>(Folder+"/Materials/Graphite.mat");
            s_FoundationCyan=AssetDatabase.LoadAssetAtPath<Material>(Folder+"/Materials/FoundationCyan.mat");
            s_Amber=AssetDatabase.LoadAssetAtPath<Material>(Folder+"/Materials/LunarAmber.mat");s_Blue=AssetDatabase.LoadAssetAtPath<Material>(Folder+"/Materials/SolarBlue.mat");
            if(s_White==null||s_White.shader==null){throw new InvalidOperationException("既存Radialマテリアルがありません。");}
            if(s_FoundationCyan==null){
                s_FoundationCyan=new Material(s_Dark){name="FoundationCyan"};
                AssetDatabase.CreateAsset(s_FoundationCyan,Folder+"/Materials/FoundationCyan.mat");
            }
            s_FoundationCyan.shader=s_Dark.shader;
            s_FoundationCyan.SetColor("_BaseColor",new Color(0f,0.8980392f,1f,1f));
            s_FoundationCyan.SetFloat("_Smoothness",0.18f);
            s_FoundationCyan.SetFloat("_Metallic",0f);
            s_FoundationCyan.DisableKeyword("_NORMALMAP");
            s_FoundationCyan.DisableKeyword("_EMISSION");
            EditorUtility.SetDirty(s_FoundationCyan);
            s_Glass=AssetDatabase.LoadAssetAtPath<Material>(Folder+"/Materials/ObservationGlass.mat");if(s_Glass==null){s_Glass=new Material(s_White){name="ObservationGlass"};AssetDatabase.CreateAsset(s_Glass,Folder+"/Materials/ObservationGlass.mat");}
            s_Glass.SetFloat("_Surface",1);s_Glass.SetFloat("_SrcBlend",5);s_Glass.SetFloat("_DstBlend",10);s_Glass.SetFloat("_ZWrite",0);s_Glass.SetFloat("_Cull",0);
            s_Glass.SetColor("_BaseColor",new Color(0.2f,0.45f,0.55f,0.06f));s_Glass.SetFloat("_Smoothness",0);s_Glass.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");s_Glass.SetOverrideTag("RenderType","Transparent");s_Glass.renderQueue=3000;s_Glass.SetShaderPassEnabled("ShadowCaster",false);s_Glass.SetShaderPassEnabled("DepthOnly",false);EditorUtility.SetDirty(s_Glass);
            Transform world=Find(scene,"LogicalWorld").transform;
            var moon=Find(scene,"MoonRoot").GetComponent<L.Transform>();moon.LocalRotation=EarthToMoonMath.Rotation(EarthToMoonRideModel.MoonRotation);moon.SyncUnityTransform();
            var surface=Find(scene,"MoonSurfaceFrame").GetComponent<L.Transform>();surface.LocalPosition=EarthToMoonRideModel.MoonPoint(0,0,0);surface.LocalRotation=moon.LocalRotation;surface.SyncUnityTransform();
            // 旧ケーブルと固定キャビンの外観だけを退役させ、ユーザーの子・参照は残します。
            GameObject oldLift=Find(scene,"MoonElevator");
            foreach(var r in oldLift.GetComponentsInChildren<MeshRenderer>(true)){if(r.name=="Cable"||r.name=="LiftCabin"||r.name=="Foundation"||r.name=="Gantry"||r.name=="GantryCrown"){r.enabled=false;}}
            var earthGround=Root(world,"EarthGroundFrame",EarthToMoonRideModel.EarthPoint(0,0,0),EarthToMoonRideModel.EarthRotation);
            Ground(earthGround.transform);
            var earthDock=Root(world,"EarthOrbitalDock",EarthToMoonRideModel.EarthPoint(0,EarthToMoonTetherModel.EarthStationAltitude,0),EarthToMoonRideModel.EarthRotation);
            var moonDock=Root(world,"MoonL1Dock",EarthToMoonRideModel.MoonPoint(0,EarthToMoonRideModel.MoonStationHeight,0),EarthToMoonRideModel.MoonRotation);
            Dock(earthDock.transform,false);Dock(moonDock.transform,true);
            var earthCabin=Root(world,"EarthCabin",L.Vector3.Zero,EarthToMoonRideModel.EarthRotation);
            var moonCabin=Root(world,"MoonDescentCabin",L.Vector3.Zero,EarthToMoonRideModel.MoonRotation);
            var ship=Root(world,"TransferShip",L.Vector3.Zero,Q.identity);
            Transform[] doors=new Transform[9],grips=new Transform[4];
            Cabin(earthCabin.transform,4,6,3,s_Amber,out doors[0]);Cabin(moonCabin.transform,3,4,2.7f,s_Blue,out doors[1]);Cabin(ship.transform,5,8,3,s_Amber,out doors[2]);
            var cabinRoots=new[]{earthCabin.transform,moonCabin.transform,ship.transform};for(int i=0;i<3;i++){doors[i+3]=FindOwned(cabinRoots[i],"RearDoor");doors[i+6]=FindOwned(cabinRoots[i],"LeftDoor");}
            Grip(earthCabin.transform,grips,0);Grip(moonCabin.transform,grips,2);
            Part(ship.transform,"EngineLeft",new V(-3,0,3),new V(1,1,3),s_Blue);Part(ship.transform,"EngineRight",new V(3,0,3),new V(1,1,3),s_Blue);
            Tether(world,false);Tether(world,true);
            Part(surface.transform,"ArrivalPassage",new V(6,0.25f,-4),new V(2.2f,0.5f,4),s_Dark);
            Part(surface.transform,"ArrivalScale1m",new V(4,0.52f,-9),new V(1,0.02f,0.08f),s_Amber);
            for(int i=0;i<=10;i++){Part(surface.transform,"ArrivalScaleTick"+i,new V(3.5f+i*0.1f,0.535f,-9),new V(0.01f,0.01f,0.15f),s_White);}
            Part(surface.transform,"LunarGuideLeft",new V(-2,7,0),new V(0.3f,14,0.3f),s_White);
            Part(surface.transform,"LunarGuideRight",new V(2,7,0),new V(0.3f,14,0.3f),s_White);
            var director=Find(scene,"Demo Director").GetComponent<EarthToMoonDirector>();
            if(director.GetComponent<EarthToMoonJourneyProbe>()==null){director.gameObject.AddComponent<EarthToMoonJourneyProbe>();}
            if(director.GetComponent<EarthToMoonJourneySound>()==null){director.gameObject.AddComponent<EarthToMoonJourneySound>();}
            var control=director.GetComponent<L.BakePlaybackController>();var rig=director.GetComponent<EarthToMoonRideRig>();if(rig==null){rig=director.gameObject.AddComponent<EarthToMoonRideRig>();}
            var main=Definition("Journey",false);var preview=Definition("LunarGate",true);
            var mainTimeline=Timeline(main,"Journey",director,out string mainGuid,out string mainHash,out EarthToMoonRideBake rides);
            var previewTimeline=Timeline(preview,"LunarGate",director,out string previewGuid,out string previewHash,out EarthToMoonRideBake previewRides);
            rig.Configure(rides,previewRides,new[]{earthCabin,moonCabin,ship},doors,grips);
            string sceneGuid=AssetDatabase.AssetPathToGUID(EarthToMoonBuilder.ScenePath);
            director.Configure(main,director.Timeline,control,director.CameraPose,director.RenderCamera,director.GetComponent<AudioSource>());
            director.ConfigureSequences(main,preview,mainTimeline,previewTimeline,sceneGuid,mainGuid,mainHash,previewGuid,previewHash,rig);
            director.RenderCamera.fieldOfView=55;
            var sky=AssetDatabase.LoadAssetAtPath<Material>(Folder+"/Materials/JourneySky.mat");if(sky==null){sky=new Material(Shader.Find("Omni/EarthToMoon/Primitive Sky"));AssetDatabase.CreateAsset(sky,Folder+"/Materials/JourneySky.mat");}
            sky.SetTexture("_MainTex",AssetDatabase.LoadAssetAtPath<Texture>(Folder+"/Materials/ProceduralStars.asset"));sky.SetFloat("_Atmosphere",1);RenderSettings.skybox=sky;
            var atmosphere=director.GetComponent<EarthToMoonAtmosphere>();if(atmosphere==null){atmosphere=director.gameObject.AddComponent<EarthToMoonAtmosphere>();}atmosphere.Configure(director,sky);
            director.SelectSequence(false);director.Seek(0);rig.Apply(0);
            var light=Find(scene,"Sunlight").GetComponent<Light>();light.transform.rotation=Q.Euler(30,90,0);light.intensity=1.6f;
            RenderSettings.ambientLight=new Color(0.18f,0.2f,0.23f);
            EditorUtility.SetDirty(director);EditorUtility.SetDirty(rig);AssetDatabase.SaveAssets();EditorSceneManager.MarkSceneDirty(scene);EditorSceneManager.SaveScene(scene);
            File.WriteAllText(backup+"/Generation.txt","Role-based update; original scene copied before mutation. UTC "+DateTime.UtcNow.ToString("O"));
            Debug.Log("[EarthToMoon] 360秒本編と85秒確認経路を差分生成しました。");
        }
        private static L.Transform Root(Transform parent,string id,L.Vector3 position,Q rotation){
            var child=FindOwned(parent,id);GameObject g;if(child==null){g=new GameObject(id);g.transform.SetParent(parent,false);}else{g=child.gameObject;}
            var role=g.GetComponent<EarthToMoonGeneratedRole>();if(role==null){role=g.AddComponent<EarthToMoonGeneratedRole>();}role.Configure(id);
            var pose=g.GetComponent<L.Transform>();if(pose==null){pose=g.AddComponent<L.Transform>();}pose.LocalPosition=position;pose.LocalRotation=EarthToMoonMath.Rotation(rotation);pose.SyncUnityTransform();return pose;
        }
        private static Transform Part(Transform parent,string id,V position,V scale,Material material){
            Transform t=FindOwned(parent,id);
            if(t==null){t=EarthToMoonGeometry.Part(parent,id,PrimitiveType.Cube,position,scale,material).transform;t.gameObject.AddComponent<EarthToMoonGeneratedRole>().Configure(id);}
            else{
                var logical=t.GetComponent<L.Transform>();
                if(logical!=null){logical.LocalPosition=EarthToMoonMath.Local(position.x,position.y,position.z);logical.LocalScale=EarthToMoonMath.Local(scale.x,scale.y,scale.z);logical.SyncUnityTransform();}
                else{t.localPosition=position;t.localScale=scale;}
                t.GetComponent<MeshRenderer>().sharedMaterial=material;
            }
            return t;
        }
        /// <summary>局所人工物を、頂点追加やTransform補正なしのRadial剛体として生成します。</summary>
        private static Transform RigidPart(Transform parent,string id,V position,V scale,Material material){
            Transform part=Part(parent,id,position,scale,material);
            part.GetComponent<MeshFilter>().sharedMesh=GetBuiltinCubeMesh();
            if(part.GetComponent<Omni.Logical.RadialRigidAnchor>()==null){part.gameObject.AddComponent<Omni.Logical.RadialRigidAnchor>();}
            return part;
        }
        private static Mesh GetBuiltinCubeMesh(){
            if(s_BuiltinCubeMesh!=null){return s_BuiltinCubeMesh;}
            GameObject probe=GameObject.CreatePrimitive(PrimitiveType.Cube);
            s_BuiltinCubeMesh=probe.GetComponent<MeshFilter>().sharedMesh;
            UnityEngine.Object.DestroyImmediate(probe);
            return s_BuiltinCubeMesh;
        }
        private static Transform FindOwned(Transform parent,string id){
            foreach(Transform child in parent){var role=child.GetComponent<EarthToMoonGeneratedRole>();if(role!=null&&role.Id==id){return child;}}
            if(parent.Find(id)!=null){throw new InvalidOperationException("生成役割名と未所有オブジェクトが競合しています: "+id);}return null;
        }
        private static void Beam(Transform p,string id,V a,V b,float width,Material m){var t=Part(p,id,(a+b)/2,new V(width,(b-a).magnitude,width),m);t.localRotation=Q.FromToRotation(V.up,b-a);}
        private static void RigidBeam(Transform p,string id,V a,V b,float width,Material m){V scale=new V(width,(b-a).magnitude,width);var t=RigidPart(p,id,(a+b)/2,scale,m);t.localRotation=Q.FromToRotation(V.up,b-a);}
        private static void Ground(Transform p){
            Land(p);
            RigidPart(p,"Foundation",new V(0,-10,0),new V(1200,20,1200),s_FoundationCyan);
            Part(p,"PassengerFloor",new V(6,0.25f,-7),new V(5,0.5f,10),s_White);
            for(int i=0;i<8;i++){
                double a=i*Math.PI/4;V foot=new V((float)Math.Cos(a)*550,0,(float)Math.Sin(a)*550);
                RigidBeam(p,"Support"+i,foot,new V(foot.x*0.04f,500,foot.z*0.04f),18,s_White);
                RigidPart(p,"Footing"+i,foot+V.down*6,new V(80,24,80),s_White);
            }
            // キャビン通過域はx=4〜8m。塔の脚と案内面はその外側です。
            for(int i=0;i<4;i++){float x=-18;if(i%2==1){x=18;}float z=-18;if(i>=2){z=18;}RigidPart(p,"GuideTower"+i,new V(x,500,z),new V(8,1000,8),s_White);}
            for(int i=0;i<16;i++){Part(p,"ApproachLight"+i,new V(3.5f,0.65f,-14+i*0.65f),new V(0.08f,0.2f,0.35f),s_Amber);}
            RigidPart(p,"MaintenanceBlock",new V(-65,12,40),new V(60,24,40),s_White);
            Part(p,"EntranceHeader",new V(6,4,-10),new V(5,1,1),s_Amber);
        }
        private static void Land(Transform parent){
            var mesh=CreatePrimitiveLandMesh();mesh=EarthToMoonBuilder.Save(mesh,Folder+"/Meshes/PrimitiveEquatorialLand.asset");
            var material=AssetDatabase.LoadAssetAtPath<Material>(Folder+"/Materials/PrimitiveLand.mat");if(material==null){material=new Material(s_White){name="PrimitiveLand"};AssetDatabase.CreateAsset(material,Folder+"/Materials/PrimitiveLand.mat");}material.SetColor("_BaseColor",new Color(0.24f,0.26f,0.18f));EditorUtility.SetDirty(material);
            var role=Root(parent,"PrimitiveLandPatch",L.Vector3.Zero,Q.identity);var filter=role.GetComponent<MeshFilter>();if(filter==null){filter=role.gameObject.AddComponent<MeshFilter>();}filter.sharedMesh=mesh;
            var renderer=role.GetComponent<MeshRenderer>();if(renderer==null){renderer=role.gameObject.AddComponent<MeshRenderer>();}renderer.sharedMaterial=material;renderer.shadowCastingMode=UnityEngine.Rendering.ShadowCastingMode.Off;renderer.receiveShadows=false;
        }
        /// <summary>64x64の頂点予算を増やさず、Foundation直下だけを重複描画しない地形を作ります。</summary>
        private static Mesh CreatePrimitiveLandMesh(){
            const int resolution=64;const int holeCell=31;
            float[] axis=CreateFacilityLandAxis();double radius=EarthToMoonMath.Read(EarthToMoonMath.EarthRadius);
            var vertices=new V[(resolution+1)*(resolution+1)];var indices=new int[(resolution*resolution-1)*6];int cursor=0;
            for(int z=0;z<=resolution;z++){for(int x=0;x<=resolution;x++){
                double px=axis[x],pz=axis[z];double height=Math.Sqrt(radius*radius-px*px-pz*pz)-radius+0.01;
                if((x==holeCell||x==holeCell+1)&&(z==holeCell||z==holeCell+1)){height=0;}
                vertices[z*(resolution+1)+x]=new V((float)px,(float)height,(float)pz);
                if(x<resolution&&z<resolution&&!(x==holeCell&&z==holeCell)){int a=z*(resolution+1)+x,b=a+1,c=a+resolution+1,d=c+1;indices[cursor++]=a;indices[cursor++]=c;indices[cursor++]=b;indices[cursor++]=b;indices[cursor++]=c;indices[cursor++]=d;}
            }}
            var mesh=new Mesh{name="PrimitiveEquatorialLand"};mesh.vertices=vertices;mesh.triangles=indices;mesh.RecalculateNormals();mesh.RecalculateBounds();return mesh;
        }
        private static float[] CreateFacilityLandAxis(){
            const int resolution=64;const float halfFoundation=600;
            var axis=new float[resolution+1];
            for(int i=0;i<32;i++){axis[i]=Mathf.Lerp(-100000,-halfFoundation,i/31f);}
            for(int i=32;i<=resolution;i++){axis[i]=Mathf.Lerp(halfFoundation,100000,(i-32)/32f);}
            return axis;
        }
        private static void Cabin(Transform p,float width,float depth,float height,Material accent,out Transform door){
            Part(p,"PassengerFloor",new V(0,-0.1f,-depth/2+0.4f),new V(width,0.2f,0.8f),s_Dark);
            Part(p,"ObservationFloor",new V(0,-0.025f,0.2f),new V(width-0.2f,0.05f,depth-0.4f),s_Glass);
            Part(p,"ObservationRimLeft",new V(-width/2+0.1f,0,0),new V(0.12f,0.08f,depth),accent);
            Part(p,"ObservationRimRight",new V(width/2-0.1f,0,0),new V(0.12f,0.08f,depth),accent);
            for(int side=-1;side<=1;side+=2){Part(p,"ObservationInnerSide"+side,new V(side*1.2f,-0.01f,0),new V(0.04f,0.02f,2.4f),accent);Part(p,"ObservationInnerEnd"+side,new V(0,-0.01f,side*1.2f),new V(2.4f,0.02f,0.04f),accent);}
            Part(p,"Roof",new V(0,height+0.1f,0),new V(width+0.2f,0.2f,depth+0.2f),s_White);
            for(int i=0;i<4;i++){float x=-width/2-0.05f;if(i%2==1){x=width/2+0.05f;}float z=-depth/2-0.05f;if(i>=2){z=depth/2+0.05f;}Part(p,"WindowPillar"+i,new V(x,height/2,z),new V(0.1f,height,0.1f),s_White);}
            Part(p,"FrontSill",new V(0,0.08f,depth/2+0.06f),new V(width,0.16f,0.12f),accent);
            Part(p,"RearSill",new V(0,2.45f,-depth/2-0.06f),new V(width,0.15f,0.12f),accent);
            // 側面乗降口を床で接続。前方観測窓は床まで開き、下降中も天体を見通せます。
            Material threshold=s_Dark;if(width>=4){threshold=s_Glass;}
            Part(p,"SideBoardingFloor",new V(width/2-0.1f,-0.1f,-0.1f),new V(0.2f,0.2f,2.2f),threshold);
            door=Part(p,"Door",new V(width/2+0.04f,1.15f,0),new V(0.08f,2.3f,1.5f),accent);
            Part(p,"RearDoor",new V(0,1.15f,-depth/2-0.04f),new V(1.5f,2.3f,0.08f),accent);
            Part(p,"LeftDoor",new V(-width/2-0.04f,1.15f,0),new V(0.08f,2.3f,1.5f),accent);
            Part(p,"FrontWindow",new V(0,height/2,depth/2+0.0125f),new V(width-0.1f,height,0.025f),s_Glass);
            for(int side=-1;side<=1;side+=2){
                float pane=(width-1.5f)/2;Part(p,"RearWindow"+side,new V(side*(0.75f+pane/2),height/2,-depth/2-0.0125f),new V(pane,height,0.025f),s_Glass);
                for(int end=-1;end<=1;end+=2){float span=(depth-1.5f)/2;Part(p,"SideWindow"+side+"_"+end,new V(side*(width/2+0.0125f),height/2,end*(0.75f+span/2)),new V(0.025f,height,span),s_Glass);}
            }
            Part(p,"ControlConsole",new V(-width/2+0.3f,0.9f,-1),new V(0.45f,1.2f,0.6f),accent);
        }
        private static void Grip(Transform p,Transform[] grips,int start){
            float hullEdge=-2.1f;if(start==2){hullEdge=-1.6f;}
            Part(p,"DriveFrame",new V((-6+hullEdge)/2,0.6f,0),new V(6+hullEdge,0.18f,0.8f),s_Dark);
            grips[start]=Part(p,"OpposingTrackA",new V(-6,1,-0.15f),new V(2,1.8f,0.3f),s_Blue);
            grips[start+1]=Part(p,"OpposingTrackB",new V(-6,1,0.15f),new V(2,1.8f,0.3f),s_Blue);
            for(int i=0;i<4;i++){Part(p,"SideGuide"+i,new V(-6+(i%2)*2-1,0.3f+(i/2)*1.4f,0),new V(0.15f,0.3f,0.8f),s_White);}
            var oldBrake=FindOwned(p,"HoldingBrake");if(oldBrake!=null){oldBrake.GetComponent<MeshRenderer>().enabled=false;}
            for(int i=0;i<2;i++){Part(grips[start+i],"HoldingBrake",new V(0,1.4f/1.8f,0),new V(1.1f,0.4f/1.8f,1),s_Amber);}
            Part(p,"PowerReceiver",new V(-3,-0.5f,0),new V(2,0.1f,1.6f),s_Blue);
        }
        private static void Dock(Transform p,bool moon){
            Material accent=s_Amber;if(moon){accent=s_Blue;}
            // キャビン床から船床まで、同一高さの幅2.2m通路。
            float start=8.1f;if(moon){start=7.6f;}float end=27.4f,center=(start+end)/2,length=end-start;
            if(moon){Part(p,"TransferFloor",new V(center,-0.15f,0),new V(length+0.2f,0.3f,2.2f),s_Dark);}
            else{
                // 地球を見失わず移動できる展望通路。床面の高さと有効幅は承認値を維持します。
                Part(p,"TransferFloor",new V(center,-0.04f,0),new V(length+0.2f,0.08f,2.2f),s_Glass);
                for(int side=-1;side<=1;side+=2){Part(p,"ObservationEdge"+side,new V(center,-0.06f,side*1.16f),new V(length+0.2f,0.12f,0.12f),accent);}
            }
            for(int i=0;i<13;i++){float x=Mathf.Lerp(start,end,i/12f);Part(p,"CorridorPostA"+i,new V(x,1.35f,-1.15f),new V(0.1f,2.7f,0.1f),s_White);Part(p,"CorridorPostB"+i,new V(x,1.35f,1.15f),new V(0.1f,2.7f,0.1f),s_White);}
            Part(p,"CorridorRoof",new V(center,2.8f,0),new V(length,0.15f,2.4f),s_White);
            for(int i=0;i<8;i++){double a=i*Math.PI/4;float width=3;if(!moon){a+=Math.PI/8;width=1;}V armEnd=new V((float)Math.Cos(a)*65,-5,(float)Math.Sin(a)*65);Beam(p,"DockingArm"+i,new V(0,-5,0),armEnd,width,s_White);Part(p,"DockingBeacon"+i,armEnd,new V(3,3,3),accent);}
        }
        private static void Tether(Transform world,bool moon){
            string name="EarthTether";double length=EarthToMoonTetherModel.EarthLength;Q rotation=EarthToMoonRideModel.EarthRotation;L.Vector3 origin=EarthToMoonRideModel.EarthPoint(0,0,0);
            if(moon){name="MoonTether";length=EarthToMoonTetherModel.MoonLength;rotation=EarthToMoonRideModel.MoonRotation;origin=EarthToMoonRideModel.MoonPoint(0,0,0);}
            var root=Root(world,name,origin,rotation);double h=0,step=64;int index=0;
            while(h<length){
                double next=Math.Min(length,h+step),mid=(h+next)/2,area=EarthToMoonTetherModel.EarthArea(mid);if(moon){area=EarthToMoonTetherModel.MoonArea(mid);}
                for(int side=-1;side<=1;side+=2){
                    var segment=Root(root.transform,"Ribbon"+index+"_"+side,EarthToMoonMath.Local(side*0.6,mid,0),Q.identity);
                    Transform mesh=Part(segment.transform,"Visual",V.zero,V.one,s_Dark);
                    var scale=mesh.GetComponent<L.Transform>();if(scale==null){scale=mesh.gameObject.AddComponent<L.Transform>();}
                    scale.LocalScale=EarthToMoonMath.Local(0.5,next-h,area);scale.SyncUnityTransform();
                }
                h=next;step=Math.Min(step*1.4,500000);index++;
            }
            var counter=Root(root.transform,"Counterweight",EarthToMoonMath.Local(0,length,0),Q.identity);
            double mass=EarthToMoonTetherModel.EarthCounterMass;if(moon){mass=EarthToMoonTetherModel.MoonCounterMass;}float size=(float)Math.Pow(mass/2500,1d/3);
            Part(counter.transform,"Mass",V.zero,V.one*size,s_White);
        }
        private static EarthToMoonDefinition Definition(string name,bool preview){
            var d=AssetDatabase.LoadAssetAtPath<EarthToMoonDefinition>(Folder+"/Configuration/"+name+".asset");
            if(d==null){d=ScriptableObject.CreateInstance<EarthToMoonDefinition>();AssetDatabase.CreateAsset(d,Folder+"/Configuration/"+name+".asset");}d.name=name;d.ConfigureJourney(preview);EditorUtility.SetDirty(d);return d;
        }
        private static TimelineAsset Timeline(EarthToMoonDefinition definition,string name,EarthToMoonDirector owner,out string guid,out string hash,out EarthToMoonRideBake rides){
            string path=Folder+"/Timeline/"+name+".playable";var timeline=AssetDatabase.LoadAssetAtPath<TimelineAsset>(path);
            if(timeline==null){timeline=ScriptableObject.CreateInstance<TimelineAsset>();AssetDatabase.CreateAsset(timeline,path);}
            int rate=EarthToMoonRideBake.SamplesPerSecond;double interval=1d/rate;int count=(int)(definition.Duration*rate)+1;var camera=L.PoseBakeChannel.CreateForBake("Camera",L.PoseBakeChannelKind.CameraPose,count);
            var vehicles=new L.PoseBakeChannel[3];for(int v=0;v<3;v++){vehicles[v]=L.PoseBakeChannel.CreateForBake("Ride"+v,L.PoseBakeChannelKind.CameraPose,count);}
            for(int i=0;i<count;i++){
                double time=i*interval;definition.Sample(time,out L.Position3 p,out L.Quaternion q);camera.WritePosition(i,p);camera.WriteRotation(i,q);camera.WriteCameraSettings(i,0,55,0.03f,1000);camera.WriteDistance(i,EarthToMoonMath.Number(1));camera.WriteLookOffset(i,L.Vector3.Zero);
                var frame=EarthToMoonRideModel.Evaluate(definition.MainTime(time));var poses=new[]{frame.EarthCabin,frame.MoonCabin,frame.Ship};
                for(int v=0;v<3;v++){vehicles[v].WritePosition(i,new L.Position3(poses[v].Position));vehicles[v].WriteRotation(i,EarthToMoonMath.Rotation(poses[v].Rotation));}
            }
            string sceneGuid=AssetDatabase.AssetPathToGUID(EarthToMoonBuilder.ScenePath);guid=AssetDatabase.AssetPathToGUID(path);hash=Hash128.Compute(EditorJsonUtility.ToJson(definition)).ToString();
            string bakeName=name+"PoseBake";if(name=="LunarGate"){bakeName="LunarPoseBake";}
            var bake=ScriptableObject.CreateInstance<L.PoseBake>();bake.name=bakeName;bake.SetData(sceneGuid,guid,hash,"static-route-v1",0,interval,count,new[]{"Earth","Moon"},new[]{camera});bake=EarthToMoonBuilder.Save(bake,Folder+"/Timeline/"+bakeName+".asset");
            rides=ScriptableObject.CreateInstance<EarthToMoonRideBake>();rides.name=name+"Rides";rides.Configure(vehicles,definition.Duration,interval);rides=EarthToMoonBuilder.Save(rides,Folder+"/Timeline/"+name+"Rides.asset");
            L.PoseBakeTrack cameraTrack=null;EarthToMoonPresentationTrack captions=null;
            foreach(var track in timeline.GetRootTracks()){if(track is L.PoseBakeTrack pt&&cameraTrack==null){cameraTrack=pt;}if(track is EarthToMoonPresentationTrack et&&captions==null){captions=et;}}
            if(cameraTrack==null){cameraTrack=timeline.CreateTrack<L.PoseBakeTrack>(null,"Logical Camera / continuous");}
            cameraTrack.ChannelTargetPath="Camera";TimelineClip clip=null;foreach(var c in cameraTrack.GetClips()){clip=c;break;}if(clip==null){clip=cameraTrack.CreateClip<L.PoseBakeClip>();}
            clip.start=0;clip.duration=definition.Duration;((L.PoseBakeClip)clip.asset).Bake=bake;((L.PoseBakeClip)clip.asset).ChannelTargetPath="Camera";
            if(captions==null){captions=timeline.CreateTrack<EarthToMoonPresentationTrack>(null,"日本語字幕 / chapters");}
            SynchronizePresentationClips(captions,definition);
            owner.Timeline.SetGenericBinding(cameraTrack,owner.CameraPose);owner.Timeline.SetGenericBinding(captions,owner);
            // 元の音源を再利用し、ループ可能な環境音を全区間へ延長します。
            AudioTrack audio=null;foreach(var track in timeline.GetRootTracks()){if(track is AudioTrack at){audio=at;break;}}
            if(audio==null){audio=timeline.CreateTrack<AudioTrack>(null,"Original ambient score");}
            TimelineClip score=null;foreach(var c in audio.GetClips()){score=c;break;}if(score==null){score=audio.CreateClip<AudioPlayableAsset>();}
            score.start=0;score.duration=definition.Duration;var sound=(AudioPlayableAsset)score.asset;sound.clip=AssetDatabase.LoadAssetAtPath<AudioClip>(Folder+"/Audio/LunarScore.wav");sound.loop=true;
            var sources=owner.GetComponents<AudioSource>();AudioSource music;if(sources.Length>1){music=sources[1];}else{music=owner.gameObject.AddComponent<AudioSource>();music.playOnAwake=false;music.volume=0.35f;}
            owner.Timeline.SetGenericBinding(audio,music);EditorUtility.SetDirty(timeline);
            Omni.Editor.ReferencedSubAssetCleaner.RemoveUnreferencedSubAssets(timeline);return timeline;
        }
    }
}
