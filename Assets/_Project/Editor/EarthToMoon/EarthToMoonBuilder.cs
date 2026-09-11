using System;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Playables;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.Timeline;
using UnityEngine.UIElements;
using L=Omni.Logical;
using V=UnityEngine.Vector3;
using Q=UnityEngine.Quaternion;

namespace Omni.EarthToMoon.Editor{
    /// <summary>Tools/Omni/Earth to Moon/Build Lunar Gate から、専用資産と単一Sceneを再現可能に生成します。</summary>
    public static class EarthToMoonBuilder{
        public const string Folder="Assets/Scenes/Demo/Earth to Moon";
        public const string ScenePath=Folder+"/EarthToMoon.unity";
        [MenuItem("Tools/Omni/Earth to Moon/Build Primitive Journey")]
        public static void Build(){EarthToMoonJourneyBuilder.Build();}
        private static void BuildLegacy(){
            if(EditorApplication.isPlaying){throw new InvalidOperationException("Play中は生成できません。");}
            for(int i=UnityEngine.SceneManagement.SceneManager.sceneCount-1;i>=0;i--){
                var empty=UnityEngine.SceneManagement.SceneManager.GetSceneAt(i);
                if(string.IsNullOrEmpty(empty.path)&&empty.rootCount==0&&UnityEngine.SceneManagement.SceneManager.sceneCount>1){EditorSceneManager.CloseScene(empty,true);}
            }
            var previous=UnityEngine.SceneManagement.SceneManager.GetSceneByPath(ScenePath);
            if(previous.IsValid()&&previous.isDirty){throw new InvalidOperationException("デモSceneに未保存の変更があります。");}
            foreach(string dir in new[]{"Meshes","Materials","Prefabs","Timeline","Audio","UI","Configuration"}){Directory.CreateDirectory(Folder+"/"+dir);}
            AssetDatabase.Refresh();
            UnityEngine.SceneManagement.Scene scene;
            try{
                scene=EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,NewSceneMode.Additive);
            }catch(InvalidOperationException error) when(error.Message.IndexOf("untitled scene unsaved",StringComparison.OrdinalIgnoreCase)>=0){
                UnityEngine.SceneManagement.Scene interrupted=FindInterruptedBuildScene();
                if(!interrupted.IsValid()){throw;}
                string recoveryPath=Folder+"/EarthToMoon.InterruptedBuildRecovery.unity";
                EditorSceneManager.SaveScene(interrupted,recoveryPath);
                scene=EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,NewSceneMode.Additive);
            }
            UnityEngine.SceneManagement.SceneManager.SetActiveScene(scene);
            if(previous.IsValid()){EditorSceneManager.CloseScene(previous,true);}
            UnityEngine.SceneManagement.Scene interruptedAfterCreate=FindInterruptedBuildScene();
            if(interruptedAfterCreate.IsValid()){EditorSceneManager.CloseScene(interruptedAfterCreate,true);}
            try{
            Material ground=Material("Regolith",new Color(0.38f,0.39f,0.4f));
            Material white=Material("Ceramic",new Color(0.77f,0.79f,0.79f));
            Material dark=Material("Graphite",new Color(0.055f,0.075f,0.09f));
            Material amber=Material("LunarAmber",new Color(0.95f,0.52f,0.12f));
            Material blue=Material("SolarBlue",new Color(0.035f,0.22f,0.32f));
            Material earth=Material("EarthOcean",new Color(0.025f,0.23f,0.47f));
            GameObject world=new GameObject("LogicalWorld");world.AddComponent<L.Transform>();
            GameObject earthRoot=Root("EarthRoot",world.transform,L.Vector3.Zero);
            GameObject earthSphere=EarthToMoonGeometry.Part(earthRoot.transform,"Earth",PrimitiveType.Sphere,V.zero,V.one,earth);
            L.Transform earthPose=earthSphere.AddComponent<L.Transform>();L.Scalar diameter=EarthToMoonMath.Number(EarthToMoonMath.Read(EarthToMoonMath.EarthRadius)*2);
            earthPose.LocalScale=new L.Vector3(diameter,diameter,diameter);earthPose.SyncUnityTransform();
            GameObject moon=Root("MoonRoot",world.transform,EarthToMoonMath.MoonCenter);EarthToMoonGeometry.BuildMoon(moon.transform,ground);
            GameObject surface=Root("MoonSurfaceFrame",world.transform,EarthToMoonMath.SurfaceOrigin);
            GameObject station=EarthToMoonGeometry.Facility(white,dark,amber,blue);
            InstantiatePrefab(station,"MoonStation",surface.transform,EarthToMoonMath.Local(0,0,0));
            InstantiatePrefab(EarthToMoonGeometry.Elevator(white,dark,amber),"MoonElevator",surface.transform,EarthToMoonMath.Local(90,0,80));
            BuildRocks(surface.transform,ground,white,amber);
            GameObject lightObject=new GameObject("Sunlight");Light light=lightObject.AddComponent<Light>();light.type=LightType.Directional;light.intensity=1.6f;
            light.color=new Color(1,0.94f,0.84f);light.shadows=LightShadows.None;light.transform.rotation=Q.Euler(28,-40,0);
            RenderSettings.ambientMode=AmbientMode.Flat;RenderSettings.ambientLight=new Color(0.055f,0.065f,0.08f);RenderSettings.fog=false;
            RenderSettings.skybox=BuildSky();
            GameObject cameraObject=Root("Main Camera",world.transform,L.Vector3.Zero);cameraObject.tag="MainCamera";
            Camera camera=cameraObject.AddComponent<Camera>();camera.clearFlags=CameraClearFlags.Skybox;camera.fieldOfView=48;camera.nearClipPlane=0.3f;camera.farClipPlane=1000;
            UniversalAdditionalCameraData data=cameraObject.AddComponent<UniversalAdditionalCameraData>();data.SetRenderer(0);data.renderPostProcessing=false;
            data.antialiasing=AntialiasingMode.SubpixelMorphologicalAntiAliasing;
            RadialCamera radial=cameraObject.AddComponent<RadialCamera>();radial.mode=RadialMode.ThresholdLinearLog;radial.linearRadius=100;
            radial.octaveStep=20;radial.nearClip=L.ScalarField.FromString("0.03");radial.farClip=L.ScalarField.FromString("1000000000");radial.autoRadialScale=true;
            cameraObject.AddComponent<AudioListener>();L.Transform cameraPose=cameraObject.GetComponent<L.Transform>();
            GameObject directorObject=new GameObject("Demo Director");PlayableDirector timeline=directorObject.AddComponent<PlayableDirector>();
            timeline.playOnAwake=false;timeline.extrapolationMode=DirectorWrapMode.Hold;
            L.BakePlaybackController control=directorObject.AddComponent<L.BakePlaybackController>();
            EarthToMoonDirector director=directorObject.AddComponent<EarthToMoonDirector>();
            AudioSource ambience=directorObject.AddComponent<AudioSource>();ambience.clip=BuildAudio("CabinAmbience",12,false);ambience.loop=true;ambience.volume=0.16f;ambience.playOnAwake=false;ambience.spatialBlend=0;
            EarthToMoonDefinition definition=BuildDefinition();director.Configure(definition,timeline,control,cameraPose,camera,ambience);
            EditorSceneManager.SaveScene(scene,ScenePath);
            BuildTimeline(definition,timeline,control,cameraPose,director);
            GameObject ui=new GameObject("Demo HUD");UIDocument doc=ui.AddComponent<UIDocument>();
            PanelSettings panel=ScriptableObject.CreateInstance<PanelSettings>();panel.name="EarthToMoonPanel";panel.scaleMode=PanelScaleMode.ConstantPixelSize;panel.scale=1f;panel.referenceResolution=new Vector2Int(1920,1080);
            doc.panelSettings=Save(panel,Folder+"/UI/EarthToMoonPanel.asset");ui.AddComponent<EarthToMoonHud>().Configure(director);
            directorObject.AddComponent<EarthToMoonCapture>();
            directorObject.AddComponent<EarthToMoonStarStepCapture>();
            definition.Sample(0,out L.Position3 initial,out L.Quaternion rotation);cameraPose.LocalPosition=initial.Value;cameraPose.LocalRotation=rotation;cameraPose.SyncUnityTransform();
            AssetDatabase.SaveAssets();EditorSceneManager.SaveScene(scene,ScenePath);
            Debug.Log("[EarthToMoon] 月側Quality Gateを生成しました。");
            }catch{
                EditorSceneManager.CloseScene(scene,true);
                throw;
            }
        }
        private static UnityEngine.SceneManagement.Scene FindInterruptedBuildScene(){
            for(int index=0;index<UnityEngine.SceneManagement.SceneManager.sceneCount;index++){
                UnityEngine.SceneManagement.Scene candidate=UnityEngine.SceneManagement.SceneManager.GetSceneAt(index);
                if(!candidate.IsValid()||!string.IsNullOrEmpty(candidate.path)){continue;}
                bool logicalWorld=false;bool demoDirector=false;bool demoHud=false;
                foreach(GameObject root in candidate.GetRootGameObjects()){
                    logicalWorld|=root.name=="LogicalWorld";
                    demoDirector|=root.name=="Demo Director";
                    demoHud|=root.name=="Demo HUD";
                }
                if(logicalWorld&&demoDirector&&demoHud){return candidate;}
            }
            return default;
        }
        private static GameObject Root(string name,UnityEngine.Transform parent,L.Vector3 p){
            GameObject g=new GameObject(name);g.transform.SetParent(parent,false);L.Transform pose=g.AddComponent<L.Transform>();pose.LocalPosition=p;pose.SyncUnityTransform();return g;
        }
        private static void InstantiatePrefab(GameObject authored,string name,UnityEngine.Transform parent,L.Vector3 position){
            GameObject prefab=PrefabUtility.SaveAsPrefabAsset(authored,Folder+"/Prefabs/"+name+".prefab");UnityEngine.Object.DestroyImmediate(authored);
            GameObject instance=(GameObject)PrefabUtility.InstantiatePrefab(prefab,parent);L.Transform pose=instance.AddComponent<L.Transform>();pose.LocalPosition=position;pose.SyncUnityTransform();
        }
        private static Material Material(string name,Color color){
            Material source=AssetDatabase.LoadAssetAtPath<Material>("Assets/Scenes/Galaxy/Materials/GalaxyMoon.mat");
            if(source==null||source.shader==null){throw new InvalidOperationException("月Materialを解決できません。");}
            string sourcePath=AssetDatabase.GetAssetPath(source.shader);
            string radialPath=Omni.Converter.RadialMaterialConverter.GetOmniOutputPath(sourcePath);
            Shader shader=AssetDatabase.LoadAssetAtPath<Shader>(radialPath);
            if(shader==null){radialPath=Omni.Editor.Manager.OmniShaderGenerator.Generate(sourcePath);shader=AssetDatabase.LoadAssetAtPath<Shader>(radialPath);}
            if(shader==null){throw new InvalidOperationException("Radial Litの生成に失敗しました。");}
            Material m=new Material(source){name=name,shader=shader};
            if(!m.HasProperty("_RadialGlobal_UseRadialTransform")){UnityEngine.Object.DestroyImmediate(m);throw new InvalidOperationException("生成ShaderがRadial非対応です。");}
            m.SetTexture("_BaseMap",null);m.SetTexture("_BumpMap",null);m.SetTexture("_EmissionMap",null);
            m.SetColor("_BaseColor",color);m.SetFloat("_Smoothness",0.18f);m.SetFloat("_Metallic",0);m.DisableKeyword("_NORMALMAP");m.DisableKeyword("_EMISSION");
            return Save(m,Folder+"/Materials/"+name+".mat");
        }
        private static void BuildRocks(UnityEngine.Transform surface,Material rock,Material white,Material amber){
            GameObject cluster=new GameObject("MoonRockClusterRoot");var random=new System.Random(402);
            for(int i=0;i<130;i++){
                float x=(float)(random.NextDouble()*360-180),z=(float)(random.NextDouble()*360-180);
                if(Mathf.Abs(x)<45&&z>-20&&z<28){continue;}
                float size=(float)(0.3+random.NextDouble()*3.5),h=(float)EarthToMoonMath.TerrainHeight(x,z);
                GameObject r=EarthToMoonGeometry.Part(cluster.transform,"Rock_"+i,PrimitiveType.Sphere,new V(x,h+size*0.23f,z),new V(size,size*0.55f,size*0.75f),rock);
                r.transform.localRotation=Q.Euler(i*17,i*47,i*29);
            }
            EarthToMoonGeometry.Part(cluster.transform,"Boulder_2m",PrimitiveType.Sphere,new V(-5,0.45f,-17),new V(2,1.1f,1.6f),rock);
            EarthToMoonGeometry.Part(cluster.transform,"Rock_20cm",PrimitiveType.Sphere,new V(-3.8f,0.13f,-17),new V(0.2f,0.15f,0.25f),white);
            EarthToMoonGeometry.Part(cluster.transform,"Pebble_2cm",PrimitiveType.Sphere,new V(-3.4f,0.06f,-17),new V(0.02f,0.02f,0.02f),white);
            EarthToMoonGeometry.Part(cluster.transform,"ScaleBar_1m",PrimitiveType.Cube,new V(-4.1f,0.08f,-17.4f),new V(1,0.025f,0.06f),amber);
            InstantiatePrefab(cluster,"MoonRocks",surface, L.Vector3.Zero);
        }
        private static EarthToMoonDefinition BuildDefinition(){
            EarthToMoonDefinition d=ScriptableObject.CreateInstance<EarthToMoonDefinition>();
            string r="-"+EarthToMoonMath.Read(EarthToMoonMath.MoonRadius).ToString(System.Globalization.CultureInfo.InvariantCulture);
            d.Configure(new[]{
                Shot(0,"-2000000","1600000","-3600000","0",r,"0","月という世界","月の全景から、人間の大きさへ。ひとつの論理空間を降りていきます。"),
                Shot(14,"-220000","260000","-400000","180","0","200","地域へ","球面の向こうに、これから訪れる場所があります。"),
                Shot(28,"-18000","25000","-26000","180","0","200","地形へ接近","距離の表示を圧縮しても、論理上の位置と大きさは保たれています。"),
                Shot(41,"-450","650","-500","180","0","200","クレーター","クレーター、昇降施設、そして月面基地。すべて同じ月の上にあります。"),
                Shot(54,"-55","65","-100","0","2","0","施設スケール","惑星の大きさから、数十メートルの施設へ。"),
                Shot(67,"-7","3","-21","-4.3","0.2","-17","岩とレゴリス","2メートルの岩、20センチの石、1メートルの目盛り。"),
                Shot(75,"-4.2","0.65","-18.5","-3.8","0.1","-17","人間スケールへ","近づいても、論理座標の精度は失われません。"),
                Shot(85,"-8","3.5","-14","2","2","5","月面に到着","ここからは自由に観察できます。")
            },85);return Save(d,Folder+"/Configuration/LunarGate.asset");
        }
        private static EarthToMoonDefinition.Shot Shot(double t,string x,string y,string z,string lx,string ly,string lz,string title,string caption){
            return new EarthToMoonDefinition.Shot{Time=t,X=x,Y=y,Z=z,LookX=lx,LookY=ly,LookZ=lz,Title=title,Caption=caption};
        }
        private static void BuildTimeline(EarthToMoonDefinition definition,PlayableDirector director,L.BakePlaybackController control,L.Transform pose,EarthToMoonDirector owner){
            string path=Folder+"/Timeline/LunarGate.playable";
            TimelineAsset timeline=ScriptableObject.CreateInstance<TimelineAsset>();timeline.name="LunarGate";timeline=Save(timeline,path);
            // 古いサブトラックを削除し、Scene側GUIDを維持して再生成します。
            foreach(TrackAsset track in new System.Collections.Generic.List<TrackAsset>(timeline.GetRootTracks())){timeline.DeleteTrack(track);}
            int count=(int)(definition.Duration*30)+1;L.PoseBakeChannel channel=L.PoseBakeChannel.CreateForBake("Camera",L.PoseBakeChannelKind.CameraPose,count);
            for(int i=0;i<count;i++){
                definition.Sample(i/30d,out L.Position3 p,out L.Quaternion q);channel.WritePosition(i,p);channel.WriteRotation(i,q);
                channel.WriteCameraSettings(i,0,48,0.3f,1000);channel.WriteDistance(i,EarthToMoonMath.Number(1));channel.WriteLookOffset(i,L.Vector3.Zero);
            }
            L.PoseBake bake=ScriptableObject.CreateInstance<L.PoseBake>();string sceneGuid=AssetDatabase.AssetPathToGUID(ScenePath),sourceGuid=AssetDatabase.AssetPathToGUID(path);
            string hash=Hash128.Compute(EditorJsonUtility.ToJson(definition)).ToString();
            bake.SetData(sceneGuid,sourceGuid,hash,DateTime.UtcNow.ToString("O"),0,1d/30,count,new[]{"Moon"},new[]{channel});
            bake=Save(bake,Folder+"/Timeline/LunarPoseBake.asset");
            L.PoseBakeTrack cameraTrack=timeline.CreateTrack<L.PoseBakeTrack>(null,"Logical Camera / continuous");cameraTrack.ChannelTargetPath="Camera";
            TimelineClip clip=cameraTrack.CreateClip<L.PoseBakeClip>();clip.start=0;clip.duration=definition.Duration;clip.displayName="月全景 → 月面 / Logical";
            ((L.PoseBakeClip)clip.asset).Bake=bake;((L.PoseBakeClip)clip.asset).ChannelTargetPath="Camera";
            EarthToMoonPresentationTrack captions=timeline.CreateTrack<EarthToMoonPresentationTrack>(null,"日本語字幕 / chapters");
            for(int i=0;i<definition.Shots.Length-1;i++){
                TimelineClip c=captions.CreateClip<EarthToMoonPresentationPlayableClip>();c.start=definition.Shots[i].Time;c.duration=definition.Shots[i+1].Time-c.start;c.displayName=definition.Shots[i].Title;
            }
            AudioSource music=owner.gameObject.AddComponent<AudioSource>();music.playOnAwake=false;music.volume=0.35f;
            AudioTrack audio=timeline.CreateTrack<AudioTrack>(null,"Original ambient score");TimelineClip ac=audio.CreateClip<AudioPlayableAsset>();ac.duration=85;((AudioPlayableAsset)ac.asset).clip=BuildAudio("LunarScore",85,true);
            director.playableAsset=timeline;director.SetGenericBinding(cameraTrack,pose);director.SetGenericBinding(captions,owner);director.SetGenericBinding(audio,music);
            director.RebuildGraph();director.time=0;director.Evaluate();
            control.ConfigureExpectations(sceneGuid,sourceGuid,hash);EditorUtility.SetDirty(timeline);
        }
        private static AudioClip BuildAudio(string name,int seconds,bool music){
            string path=Folder+"/Audio/"+name+".wav";int rate=22050,samples=rate*seconds;
            using(var stream=new MemoryStream())using(var w=new BinaryWriter(stream)){
                w.Write(System.Text.Encoding.ASCII.GetBytes("RIFF"));w.Write(36+samples*2);w.Write(System.Text.Encoding.ASCII.GetBytes("WAVEfmt "));
                w.Write(16);w.Write((short)1);w.Write((short)1);w.Write(rate);w.Write(rate*2);w.Write((short)2);w.Write((short)16);w.Write(System.Text.Encoding.ASCII.GetBytes("data"));w.Write(samples*2);
                for(int i=0;i<samples;i++){
                    double t=(double)i/rate,fade=Math.Min(1,Math.Min(t/2,(seconds-t)/3));
                    double a=Math.Sin(t*2*Math.PI*55)*0.12+Math.Sin(t*2*Math.PI*82.406)*0.08+Math.Sin(t*2*Math.PI*110)*0.025;
                    if(music){a+=(Math.Sin(t*2*Math.PI*220)+Math.Sin(t*2*Math.PI*329.628))*0.025*(0.5+0.5*Math.Sin(t*0.35));}
                    w.Write((short)(a*fade*32767));
                }
                File.WriteAllBytes(path,stream.ToArray());
            }
            AssetDatabase.ImportAsset(path,ImportAssetOptions.ForceSynchronousImport);return AssetDatabase.LoadAssetAtPath<AudioClip>(path);
        }
        private static Material BuildSky(){
            Texture2D stars=new Texture2D(1024,512,TextureFormat.RGB24,false);Color[] pixels=new Color[1024*512];
            for(int i=0;i<pixels.Length;i++){pixels[i]=new Color(0.001f,0.002f,0.004f);}
            var random=new System.Random(192);for(int i=0;i<700;i++){float v=(float)(0.15+random.NextDouble()*0.5);pixels[random.Next(pixels.Length)]=new Color(v*0.9f,v,v);}
            stars.SetPixels(pixels);stars.Apply();stars=Save(stars,Folder+"/Materials/ProceduralStars.asset");
            Material sky=new Material(Shader.Find("Skybox/Panoramic"));sky.SetTexture("_MainTex",stars);sky.SetFloat("_Exposure",0.7f);
            return Save(sky,Folder+"/Materials/Starfield.mat");
        }
        /// <summary>専用生成AssetのGUIDを保った更新です。共有資産は対象にしません。</summary>
        internal static T Save<T>(T asset,string path)where T:UnityEngine.Object{
            T existing=AssetDatabase.LoadAssetAtPath<T>(path);
            if(existing!=null){EditorUtility.CopySerialized(asset,existing);UnityEngine.Object.DestroyImmediate(asset);EditorUtility.SetDirty(existing);return existing;}
            AssetDatabase.CreateAsset(asset,path);return asset;
        }
    }
}
