using System;
using System.IO;
using System.Text;
using Omni.Sequencer.Path;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Playables;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;
using UnityEngine.Timeline;
using UnityEngine.UIElements;
using VirtualGeometry.World;
using L=Omni.Logical;

namespace Omni.Moon.Editor{
    /// <summary>
    /// Assets/Omni/Demos/Moon/Moon.unity を作る。構成: Moon(月の VG 地形 + ストリーミングの接続)、Sun(太陽の向き)、Main Camera(周回の台本)、Moon HUD。
    /// 月は球のメッシュを持たず、VG の地形(PlanetHeightTerrainSource)で描く。画像は Moon デモの LROC 画像(静的。EarthToMoon・CosmicScale と共有)。
    /// 高さは pack(MoonPackBuilder が作る)からストリーミングで届く。
    /// 背景は星空(<see cref="SkyMaterialPath"/>)。星は SolarSystem・EarthToMoon と同じ部品(SolarSky の Shader と、実在の恒星の表)で描く。
    /// </summary>
    public static class MoonSceneBuilder{
        public const string Folder="Assets/Omni/Demos/Moon";
        /// <summary>Moon のデモの Scene(汎用メッシュの VG 版。<see cref="MoonGenericSceneBuilder"/> が <see cref="SurfaceScenePath"/> から作る)。</summary>
        public const string ScenePath=Folder+"/Moon.unity";
        /// <summary>
        /// 比べる相手の Surface 版の Scene(惑星専用の地形の部品)。このクラスの <see cref="Build"/> が作り直す。
        /// 2026-11-15 に名前を入れ替えた(旧 Moon = Surface 版 → OldMoon、旧 Moon2 = 汎用版 → Moon)。
        /// </summary>
        public const string SurfaceScenePath=Folder+"/OldMoon.unity";
        public const string ShaderPath=Folder+"/Shaders/MoonTerrain.vgshader";
        public const string MaterialPath=Folder+"/Materials/MoonTerrain.mat";
        public const string SettingsPath="Assets/Omni/Demos/Shared/Moon/Configuration/MoonStreamingSettings.asset";
        public const string PanelPath=Folder+"/Configuration/MoonPanel.asset";
        public const string ThemePath="Assets/Omni/Core/Runtime/UI/UnityDefaultRuntimeTheme.tss";
        public const string LrocPath="Assets/Omni/Demos/Shared/Moon/Textures/LrocGlobal4k.png";
        public const string SkyMaterialPath=Folder+"/Materials/MoonSky.mat";
        /// <summary>星空の部品(Shader・星の表・升目の設定)の元。デモ共通(Demos/Shared/Sky)の材質から写す。</summary>
        public const string SharedSkyMaterialPath="Assets/Omni/Demos/Shared/Sky/Materials/SolarSky.mat";
        /// <summary>周回の Timeline(Moon と OldMoon で共有)。キーフレームのクリップのキー(経由点)が経路の正本。</summary>
        public const string TimelinePath=Folder+"/Timeline/MoonOrbitTour.playable";

        private static void BuildFromMenu(){
            if(!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()){return;}
            Build();
            EditorSceneManager.OpenScene(SurfaceScenePath,OpenSceneMode.Single);
        }

        /// <summary>batchmode の入口(-executeMethod)。</summary>
        public static void BuildCommandLine(){
            try{
                Build();
                EditorApplication.Exit(0);
            }catch(Exception error){
                Debug.LogException(error);
                EditorApplication.Exit(1);
            }
        }

        public static void Build(){
            Directory.CreateDirectory(Folder+"/Materials");Directory.CreateDirectory(Folder+"/Configuration");
            AssetDatabase.Refresh();
            MoonStreamingSettings settings=EnsureSettings();
            Material material=EnsureMaterial();
            var scene=EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,NewSceneMode.Single);

            GameObject moon=new GameObject("Moon");
            moon.SetActive(false);
            moon.AddComponent<L.Transform>();
            var terrain=moon.AddComponent<PlanetHeightTerrainSource>();
            moon.AddComponent<global::VirtualGeometry.Omni.OmniPlanetPlacement>();
            var so=new SerializedObject(terrain);
            so.FindProperty("maximumLevel").intValue=MoonDefinition.MaximumLevel;
            so.FindProperty("targetPixels").floatValue=MoonDefinition.TargetPixels;
            so.FindProperty("poolCapacity").intValue=MoonDefinition.PoolCapacity;
            so.ApplyModifiedPropertiesWithoutUndo();
            terrain.Material=material;
            var setup=moon.AddComponent<MoonStreamingSetup>();
            setup.Configure(settings,material);
            setup.ConfigurePom(
                AssetDatabase.LoadAssetAtPath<TextAsset>(MoonPomHeightBuilder.BytesPath),
                AssetDatabase.LoadAssetAtPath<TextAsset>(MoonPomHeightBuilder.FineBytesPath),
                AssetDatabase.LoadAssetAtPath<TextAsset>(MoonPomHeightBuilder.MicroBytesPath));
            moon.SetActive(true);

            var sunObject=new GameObject("Sun");
            var light=sunObject.AddComponent<Light>();
            light.type=LightType.Directional;light.intensity=1f;light.shadows=LightShadows.None;
            sunObject.transform.rotation=Quaternion.LookRotation(new Vector3(-0.78f,-0.28f,-0.56f).normalized,Vector3.up);
            var sun=sunObject.AddComponent<MoonSun>();
            sun.Sun=light;sun.Intensity=0.7f;

            var cameraObject=new GameObject("Main Camera"){tag="MainCamera"};
            Camera camera=cameraObject.AddComponent<Camera>();
            camera.clearFlags=CameraClearFlags.Skybox;camera.backgroundColor=Color.black;
            camera.orthographic=false;camera.fieldOfView=55;camera.nearClipPlane=0.3f;camera.farClipPlane=1000;
            camera.allowHDR=false;camera.allowMSAA=false;
            var data=cameraObject.AddComponent<UniversalAdditionalCameraData>();
            data.SetRenderer(0);data.renderPostProcessing=true;data.antialiasing=AntialiasingMode.SubpixelMorphologicalAntiAliasing;
            cameraObject.AddComponent<L.Transform>();
            var radial=cameraObject.AddComponent<RadialCamera>();
            radial.nearClip=L.ScalarField.FromString("0.05");radial.farClip=L.Scalar.MaxValue;
            cameraObject.AddComponent<AudioListener>();
            var tour=cameraObject.AddComponent<MoonOrbitTour>();
            tour.Configure(setup,radial,camera);
            ConfigureTimeline(tour);

            var hudObject=new GameObject("Moon HUD");
            PanelSettings panel=EnsurePanel();
            ConfigureHudRenderer(hudObject,panel);
            var hud=hudObject.AddComponent<MoonHud>();
            hud.Configure(setup,tour);

            RenderSettings.ambientMode=UnityEngine.Rendering.AmbientMode.Flat;RenderSettings.ambientLight=Color.black;
            RenderSettings.skybox=EnsureSky();RenderSettings.fog=false;
            if(!EditorSceneManager.SaveScene(scene,SurfaceScenePath)){throw new IOException("Could not save scene: "+SurfaceScenePath);}
            AssetDatabase.SaveAssetIfDirty(material);
            AssetDatabase.SaveAssetIfDirty(panel);
        }

        private static MoonStreamingSettings EnsureSettings(){
            var settings=AssetDatabase.LoadAssetAtPath<MoonStreamingSettings>(SettingsPath);
            if(settings==null){
                settings=ScriptableObject.CreateInstance<MoonStreamingSettings>();
                AssetDatabase.CreateAsset(settings,SettingsPath);
            }
            return settings;
        }

        private static Material EnsureMaterial(){
            var shader=AssetDatabase.LoadAssetAtPath<Shader>(ShaderPath);
            if(shader==null){throw new InvalidOperationException("The Moon terrain shader was not found: "+ShaderPath);}
            var material=AssetDatabase.LoadAssetAtPath<Material>(MaterialPath);
            if(material==null){
                material=new Material(shader){name="MoonTerrain"};
                AssetDatabase.CreateAsset(material,MaterialPath);
            }
            material.shader=shader;
            // 色は Cell ごとのタイルがストリーミングで届く(静的な画像は使わない)。
            material.SetTexture("_BaseMap",null);
            material.SetColor("_BaseColor",Color.white);
            EditorUtility.SetDirty(material);
            return material;
        }

        /// <summary>
        /// 星空の材質。Shader・星の表・升目の設定はデモ共通の材質(Demos/Shared/Sky/Materials/SolarSky.mat)と同じにし、向き(_SolarSkyRow0〜2)は回転なしにする。
        /// 表の方向は黄道座標(X = 春分点、Y = 黄道北、Z = 黄経 90 度)。月の北極は黄道の北極から約 1.5 度しか傾いていないので、
        /// 月のワールド(+Y = 月の北極、経度は +X から +Z へ東向きに増える)をそのまま黄道座標とみなす。
        /// 経度 0 の真上にどの星が来るかは、月が約 27.3 日で一回転するので決まった値は無い(X を春分点に置く)。
        /// </summary>
        public static Material EnsureSky(){
            var shared=AssetDatabase.LoadAssetAtPath<Material>(SharedSkyMaterialPath);
            if(shared==null||shared.shader==null){throw new InvalidOperationException("The shared sky material was not found: "+SharedSkyMaterialPath);}
            var sky=AssetDatabase.LoadAssetAtPath<Material>(SkyMaterialPath);
            if(sky==null){
                sky=new Material(shared.shader){name="MoonSky"};
                AssetDatabase.CreateAsset(sky,SkyMaterialPath);
            }
            sky.shader=shared.shader;
            sky.SetTexture("_SolarSkyCells",shared.GetTexture("_SolarSkyCells"));
            sky.SetTexture("_SolarSkyStars",shared.GetTexture("_SolarSkyStars"));
            sky.SetVector("_SolarSkyGrid",shared.GetVector("_SolarSkyGrid"));
            sky.SetFloat("_Exposure",shared.GetFloat("_Exposure"));
            sky.SetVector("_SolarSkyRow0",new Vector4(1,0,0,0));
            sky.SetVector("_SolarSkyRow1",new Vector4(0,1,0,0));
            sky.SetVector("_SolarSkyRow2",new Vector4(0,0,1,0));
            EditorUtility.SetDirty(sky);
            AssetDatabase.SaveAssetIfDirty(sky);
            return sky;
        }

        /// <summary>
        /// 周回の Timeline を用意する。アセットが正本なので、キーフレームのクリップがあれば中身に触らない(Timeline ウィンドウで直した経路を消さない)。
        /// 無いとき(初めて作る・以前の区間ごとのクリップの形のとき)だけ、既定の経由点(<see cref="MoonTourDefaults"/>)からキーを作る。GUID は保つ。
        /// Play の前に Timeline ウィンドウで開くとクリップが見え、Inspector でキーを直せる。スクラブするとカメラがその時刻の姿勢へ動き、プレビューを終えると戻る。
        /// </summary>
        public static TimelineAsset EnsureTimelineAsset(){
            var asset=AssetDatabase.LoadAssetAtPath<TimelineAsset>(TimelinePath);
            if(asset!=null&&MoonOrbitTour.TryRouteFromTimeline(asset,out _,out _)){return asset;}
            if(asset==null){
                Directory.CreateDirectory(Path.GetDirectoryName(TimelinePath));
                asset=ScriptableObject.CreateInstance<TimelineAsset>();asset.name="MoonOrbitTour";
                AssetDatabase.CreateAsset(asset,TimelinePath);
            }else{
                foreach(var track in asset.GetRootTracks()){asset.DeleteTrack(track);}
            }
            var keys=asset.CreateTrack<LogicalKeyframeTrack>(null,"Moon Orbit Tour");
            TimelineClip clip=keys.CreateClip<LogicalKeyframeClip>();
            var waypoints=MoonTourDefaults.Waypoints;
            ((LogicalKeyframeClip)clip.asset).SetKeys(MoonOrbitTour.Channels,MoonOrbitTour.KeysFrom(waypoints));
            clip.start=waypoints[0].Seconds;clip.duration=waypoints[waypoints.Length-1].Seconds-waypoints[0].Seconds;clip.displayName="Orbit tour (keys)";
            EditorUtility.SetDirty(asset);AssetDatabase.SaveAssets();
            Omni.Editor.ReferencedSubAssetCleaner.RemoveUnreferencedSubAssets(asset);
            if(!MoonOrbitTour.TryRouteFromTimeline(asset,out _,out string error)){throw new InvalidOperationException("The saved orbit tour timeline is invalid: "+error);}
            return asset;
        }

        /// <summary>
        /// 周回のカメラに PlayableDirector(手動更新・起動時に自分では再生しない)を付け、Timeline のキーフレームのトラックを周回の部品へ結ぶ。
        /// 時刻は周回の部品が進めるので、Director の時計では進めない。
        /// </summary>
        public static PlayableDirector ConfigureTimeline(MoonOrbitTour tour){
            TimelineAsset asset=EnsureTimelineAsset();
            if(!tour.TryGetComponent(out PlayableDirector director)||(director.hideFlags&HideFlags.DontSave)!=0){
                if(director!=null){UnityEngine.Object.DestroyImmediate(director);}
                director=tour.gameObject.AddComponent<PlayableDirector>();
            }
            director.playOnAwake=false;director.timeUpdateMode=DirectorUpdateMode.Manual;director.extrapolationMode=DirectorWrapMode.None;
            director.playableAsset=asset;
            foreach(var track in asset.GetOutputTracks()){if(track is LogicalKeyframeTrack){director.SetGenericBinding(track,tour);}}
            tour.TourTimeline=asset;
            EditorUtility.SetDirty(director);EditorUtility.SetDirty(tour);
            return director;
        }

        /// <summary>
        /// HUD の表示を PanelRenderer にする(UI Document から移す)。Panel Settings・並び順・有効かどうかは UI Document のものを引き継ぐ。
        /// 何度呼んでも同じ結果になる(PanelRenderer は 1 つだけ残す)。
        /// </summary>
        public static PanelRenderer ConfigureHudRenderer(GameObject owner,PanelSettings fallback){
            var legacy=owner.GetComponent<UIDocument>();
            PanelSettings panel=legacy!=null&&legacy.panelSettings!=null?legacy.panelSettings:fallback;
            if(panel==null){throw new InvalidOperationException("The Moon HUD has no Panel Settings.");}
            var renderers=owner.GetComponents<PanelRenderer>();
            PanelRenderer target=renderers.Length>0?renderers[0]:owner.AddComponent<PanelRenderer>();
            for(int i=1;i<renderers.Length;i++){UnityEngine.Object.DestroyImmediate(renderers[i]);}
            target.panelSettings=panel;
            if(legacy!=null){
                if(legacy.sortingOrder!=Mathf.Round(legacy.sortingOrder)){throw new InvalidOperationException("A fractional HUD sorting order cannot be moved to PanelRenderer without loss.");}
                target.visualTreeAsset=legacy.visualTreeAsset;target.sortingOrder=Mathf.RoundToInt(legacy.sortingOrder);target.enabled=legacy.enabled;
                UnityEngine.Object.DestroyImmediate(legacy);
            }
            EditorUtility.SetDirty(target);
            return target;
        }

        /// <summary>
        /// 保存済みの Moon と OldMoon の Scene に、星空の背景、周回の Timeline、HUD の PanelRenderer を当てて保存する。
        /// 地形・ストリーミング・カメラのほかの設定は作り直さない。開いている Scene に未保存の変更があれば何もしない。
        /// </summary>
        public static string UpdateSavedScenes(){
            if(EditorApplication.isPlayingOrWillChangePlaymode||EditorApplication.isCompiling){throw new InvalidOperationException("Stop Play Mode and wait for compilation first.");}
            var saved=EditorSceneManager.GetSceneManagerSetup();
            for(int i=0;i<SceneManager.sceneCount;i++){
                Scene open=SceneManager.GetSceneAt(i);
                if(open.isLoaded&&open.isDirty){throw new InvalidOperationException("An open scene has unsaved changes: "+open.path);}
            }
            Material sky=EnsureSky();
            PanelSettings panel=EnsurePanel();
            var report=new StringBuilder();
            try{
                foreach(string path in new[]{ScenePath,SurfaceScenePath}){
                    Scene scene=EditorSceneManager.OpenScene(path,OpenSceneMode.Single);
                    var tours=UnityEngine.Object.FindObjectsByType<MoonOrbitTour>(FindObjectsInactive.Include);
                    var huds=UnityEngine.Object.FindObjectsByType<MoonHud>(FindObjectsInactive.Include);
                    if(tours.Length!=1||huds.Length!=1){throw new InvalidOperationException(path+": expected one orbit tour and one HUD, found "+tours.Length+" and "+huds.Length+".");}
                    MoonOrbitTour tour=tours[0];
                    if(!tour.TryGetComponent(out Camera camera)){throw new InvalidOperationException(path+": the orbit tour has no Camera.");}
                    camera.clearFlags=CameraClearFlags.Skybox;EditorUtility.SetDirty(camera);
                    RenderSettings.skybox=sky;
                    ConfigureTimeline(tour);
                    ConfigureHudRenderer(huds[0].gameObject,panel);
                    EditorSceneManager.MarkSceneDirty(scene);
                    if(!EditorSceneManager.SaveScene(scene)){throw new IOException("Could not save scene: "+path);}
                    report.Append(path).Append(": sky, timeline, HUD PanelRenderer\n");
                }
            }finally{
                EditorSceneManager.RestoreSceneManagerSetup(saved);
            }
            return report.ToString();
        }

        private static PanelSettings EnsurePanel(){
            var panel=AssetDatabase.LoadAssetAtPath<PanelSettings>(PanelPath);
            if(panel==null){
                panel=ScriptableObject.CreateInstance<PanelSettings>();
                panel.name="MoonPanel";
                AssetDatabase.CreateAsset(panel,PanelPath);
            }
            panel.scaleMode=PanelScaleMode.ScaleWithScreenSize;panel.referenceResolution=new Vector2Int(1920,1080);
            panel.screenMatchMode=PanelScreenMatchMode.MatchWidthOrHeight;panel.match=1;
            var theme=AssetDatabase.LoadAssetAtPath<ThemeStyleSheet>(ThemePath);
            if(theme!=null){panel.themeStyleSheet=theme;}
            EditorUtility.SetDirty(panel);
            return panel;
        }
    }
}
