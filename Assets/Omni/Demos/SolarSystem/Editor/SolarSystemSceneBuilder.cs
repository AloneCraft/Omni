using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Omni.SolarSystem.Ephemeris;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;
using UnityEngine.UIElements;
using L=Omni.Logical;
using Q=UnityEngine.Quaternion;

namespace Omni.SolarSystem.Editor{
    /// <summary>
    /// Assets/Omni/Demos/SolarSystem/SolarSystem.unity を、役割 ID（SolarSystemGeneratedRole）ごとの差分で生成・更新します。
    /// Scene が無ければ新規作成し、あれば既存の参照・ユーザーオブジェクトを保ったまま生成物だけを更新します（GUID は保持）。
    /// SolarSystemAutomation の build コマンドと EditMode テストから呼ばれます。MenuItem は追加しません。
    /// 構成: LogicalWorld の直下に 29 天体（太陽・惑星・月・衛星 19 個。単位直径の球 + SolarBodyLit、Mimas・Phobos・Deimos は実形状のメッシュ。LocalScale = IAU 三軸直径）と Main Camera、土星の子に環。
    /// ルートに SolarSystem Director、SolarSystem Shading（照明と影の入力）、SolarSystem HUD、Post Process（Directional Light は使いません）。初期姿勢は <see cref="BuildEpochUtc"/> の暦です。
    /// </summary>
    public static class SolarSystemSceneBuilder{
        public static readonly string Folder="Assets/Omni/Demos/SolarSystem";
        public static readonly string ScenePath=Folder+"/SolarSystem.unity";
        public static readonly string BodyShaderPath=Folder+"/Shaders/SolarBodyLit.shader";
        /// <summary>地表(VG の地形)の shader。.vgshader が SolarTerrainLit.shader の VG pass を作ります。</summary>
        public static readonly string TerrainShaderPath=Folder+"/Shaders/SolarTerrainLit.vgshader";
        public static readonly string TerrainMaterialPath=Folder+"/Materials/SolarTerrain.mat";
        /// <summary>地表の VG の Cell の pool と、カメラ 1 台あたりの描画 slot(Moon デモ・EarthToMoon と同じ。WebGPU では実行時に縮む)。</summary>
        public const int SurfacePoolCapacity=3072,SurfaceDrawSlots=2304;
        public static readonly string RingShaderPath=Folder+"/Shaders/SolarRing.shader";
        /// <summary>小天体の層（全衛星・準惑星・小惑星・TNO）の表と、点・軌道線のシェーダー。</summary>
        public static readonly string MinorBodiesPath=Folder+"/Data/MinorBodies.bytes";
        public static readonly string MinorPointsShaderPath=Folder+"/Shaders/SolarMinorBodyPoints.shader";
        public static readonly string OrbitLinesShaderPath=Folder+"/Shaders/SolarOrbitLines.shader";
        /// <summary>地球はデモ共通の資産（Demos/Shared/Earth の地球画像）を参照で再利用します。取り込み設定には触れません（月は SolarSystem/Textures/Moon.jpg、LROC の 16384 画素の地図から作った 8192 画素）。</summary>
        public const string EarthDayPath="Assets/Omni/Demos/Shared/Earth/Textures/EarthDay8k.jpg";
        public const string EarthNightPath="Assets/Omni/Demos/Shared/Earth/Textures/EarthNight8k.jpg";
        public const string EarthLandMaskPath="Assets/Omni/Demos/Shared/Earth/Textures/EarthLandMask8k.png";
        public const string EarthCloudsPath="Assets/Omni/Demos/Shared/Earth/Textures/EarthClouds8k.png";
        /// <summary>BGM（SolarSystem 専用の claimed_by_the_void_loop.mp3）。</summary>
        public static readonly string MusicPath="Assets/Omni/Demos/SolarSystem/Audio/claimed_by_the_void_loop.mp3";
        /// <summary>天体の表面の画像。地球はデモ共通の資産（Demos/Shared/Earth）、木星・海王星は Demos/Shared/Planets、月を含む他の天体は SolarSystem/Textures。</summary>
        public static string BodyTexturePath(SolarBody body)=>body==SolarBody.Earth?EarthDayPath:SolarSystemTextureImport.TexturePath(body);
        public static readonly string SphereMeshPath=Folder+"/Meshes/SolarSystemSphere.asset";
        public static readonly string RingMeshPath=Folder+"/Meshes/SaturnRing.asset";
        public static readonly string RingMaterialPath=Folder+"/Materials/SaturnRing.mat";
        public static readonly string PanelPath=Folder+"/UI/SolarSystemPanel.asset";
        public static readonly string PostProcessPath=Folder+"/Configuration/PostProcess.asset";
        /// <summary>環の半径（赤道半径の倍数）を記録した派生 manifest（Tools/PrepareSolarSystemTextures.py）。</summary>
        public const string DerivedManifestPath="ExternalData/SolarSystem/derived.manifest.json";
        /// <summary>Scene に保存する初期姿勢の時刻。Play 開始時は SolarSystemDirector が現在時刻（または指定時刻）へ置き直します。</summary>
        public static readonly DateTime BuildEpochUtc=new DateTime(2026,9,26,0,0,0,DateTimeKind.Utc);
        /// <summary>球の分割数（経度 × 緯度）。Radial の頂点ごとの写像で巨大な球が折れて見えないよう細かくします。</summary>
        public const int SphereLongitudeSegments=1024,SphereLatitudeSegments=512;
        public const int RingAngularSegments=512,RingRadialSegments=16;
        /// <summary>太陽の発光の強さ（HDR 倍率）。4 では ACES で黄色一色に飽和して模様が消えたため、Bloom（しきい値1）がわずかに掛かる程度にします。</summary>
        public const float SunEmission=1.6f;
        private static readonly HashSet<Transform> s_Touched=new HashSet<Transform>();

        /// <summary>batchmode の入口（-executeMethod Omni.SolarSystem.Editor.SolarSystemSceneBuilder.BuildCommandLine）。</summary>
        public static void BuildCommandLine(){
            try{
                Build();
                EditorApplication.Exit(0);
            }catch(Exception error){
                Debug.LogException(error);
                EditorApplication.Exit(1);
            }
        }

        /// <summary>Scene を生成・差分更新して保存します。呼出し前のアクティブ Scene へ戻し、自分で開いた Scene は閉じます。</summary>
        public static string Build(){
            if(EditorApplication.isPlaying||EditorApplication.isCompiling){throw new InvalidOperationException("Play とコンパイルの終了が必要です。");}
            Scene previous=SceneManager.GetActiveScene();
            foreach(string dir in new[]{"Configuration","Materials","Meshes","UI"}){Directory.CreateDirectory(Folder+"/"+dir);}
            Scene scene=SceneManager.GetSceneByPath(ScenePath);
            bool opened=false;
            if(!scene.IsValid()){
                if(File.Exists(ScenePath)){scene=EditorSceneManager.OpenScene(ScenePath,OpenSceneMode.Additive);}
                else{scene=EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,NewSceneMode.Additive);EditorSceneManager.SaveScene(scene,ScenePath);}
                opened=true;
            }
            if(scene.isDirty){throw new InvalidOperationException("SolarSystem に未保存の変更があります。保存または破棄してから生成してください。");}
            string backup="Logs/SolarSystem/Backups/Build-"+DateTime.Now.ToString("yyyyMMdd-HHmmss-fff",CultureInfo.InvariantCulture);
            Directory.CreateDirectory(backup);File.Copy(ScenePath,backup+"/SolarSystem.unity");
            try{
                SceneManager.SetActiveScene(scene);
                string report=Populate(scene);
                EditorSceneManager.MarkSceneDirty(scene);
                if(!EditorSceneManager.SaveScene(scene)){throw new InvalidOperationException("SolarSystem の保存に失敗しました。");}
                AssetDatabase.SaveAssets();
                // 材質を更新しても BRG 用の複製（sidecar）は自動では作り直されないため、読み込み中 Scene の sidecar を照合します（EarthToMoon と同じ）。
                report+="\n"+Omni.Editor.BatchRendering.RadialSceneBrgEditorIntegration.PrepareLoadedSceneSidecarsForAutomation();
                File.WriteAllText(backup+"/Generation.txt","Role-based build. UTC "+DateTime.UtcNow.ToString("O",CultureInfo.InvariantCulture)+"\n"+report);
                Debug.Log("[SolarSystem] Scene を生成しました。\n"+report);
                return report;
            }finally{
                if(previous.IsValid()&&previous.isLoaded&&previous!=scene){SceneManager.SetActiveScene(previous);}
                if(opened&&!scene.isDirty&&previous!=scene&&SceneManager.sceneCount>1){EditorSceneManager.CloseScene(scene,true);}
            }
        }

        private static string Populate(Scene scene){
            s_Touched.Clear();
            int reimported=SolarSystemTextureImport.Apply();
            RingRadii(out double ringInner,out double ringOuter);
            Mesh sphere=SaveAsset(SolarSystemMeshBuilder.CreateSphere(SphereLongitudeSegments,SphereLatitudeSegments,"SolarSystemSphere"),SphereMeshPath);
            Mesh ring=SaveAsset(SolarSystemMeshBuilder.CreateRing(ringInner*0.5,ringOuter*0.5,RingAngularSegments,RingRadialSegments,"SaturnRing"),RingMeshPath);
            GameObject worldObject=RootObject(scene,"LogicalWorld");
            if(worldObject.GetComponent<L.Transform>()==null){worldObject.AddComponent<L.Transform>();}
            Transform world=worldObject.transform;
            var simulation=new SolarSystemSimulation(SolarSystemSimulation.MoonMassFractionFromCatalog(global::Omni.Demos.Celestial.DemoCelestialCatalog.LoadForEditor()));
            simulation.Evaluate(SolarTime.UtcToTtSeconds(BuildEpochUtc));
            var bodies=new SolarSystemBody[SolarBodies.Count];
            foreach(SolarBody body in SolarBodies.All){
                L.Transform pose=Root(world,body.ToString(),simulation.Position(body),simulation.Rotation(body));
                pose.LocalScale=SolarSystemBody.DiameterScale(body);pose.SyncUnityTransform();
                var component=pose.GetComponent<SolarSystemBody>();if(component==null){component=pose.gameObject.AddComponent<SolarSystemBody>();}
                component.Configure(body);EditorUtility.SetDirty(component);
                Renderer(pose.gameObject,SolarBodies.HasRealShape(body)?RealShapeMesh(body):sphere,BodyMaterial(body));
                bodies[(int)body]=component;
            }
            Transform saturn=bodies[(int)SolarBody.Saturn].transform;
            Transform ringObject=Child(saturn,"SaturnRing");
            ringObject.localPosition=Vector3.zero;ringObject.localRotation=Q.identity;ringObject.localScale=Vector3.one;
            Renderer(ringObject.gameObject,ring,RingMaterial());
            L.Transform cameraPose=Root(world,"Main Camera",L.Vector3.Zero,Q.identity);
            Camera camera=ConfigureCamera(cameraPose.gameObject);
            var state=new BuildBodyState(simulation);
            var controller=new SolarSystemCameraController();
            controller.PlaceRelative(SolarBody.Earth,SolarSystemCameraController.ArrivalOffset(SolarBody.Earth,state),state);
            cameraPose.LocalPosition=controller.Position;cameraPose.LocalRotation=SolarSystemMath.Rotation(controller.Rotation);cameraPose.SyncUnityTransform();
            RemoveRoot(scene,"Sunlight");
            GameObject directorObject=RootObject(scene,"SolarSystem Director");
            var director=directorObject.GetComponent<SolarSystemDirector>();if(director==null){director=directorObject.AddComponent<SolarSystemDirector>();}
            director.AssignCelestialCatalogForEditor();
            director.Configure(bodies,cameraPose,camera);EditorUtility.SetDirty(director);
            var shading=ConfigureShading(scene,director);
            ConfigureSurface(scene,world,director,shading);
            ConfigureHud(scene,director);
            int minorBodies=ConfigureMinorBodies(scene,director);
            ConfigureCatalogRuntimeHost(scene,director);
            ConfigureMusic(scene,director);
            ConfigurePostProcess(scene,shading);
            int swept=Sweep(world);
            RenderSettings.fog=false;RenderSettings.ambientMode=AmbientMode.Flat;RenderSettings.ambientLight=new Color(0.015f,0.016f,0.02f);
            RenderSettings.skybox=SolarSkyAuthoring.Build();RenderSettings.sun=null;
            return FormattableString.Invariant($"bodies={bodies.Length}; minorBodies={minorBodies}; sphere={SphereLongitudeSegments}x{SphereLatitudeSegments} vertices={sphere.vertexCount}; ring={ringInner:0.#####}-{ringOuter:0.#####} Req; swept={swept}; texturesReimported={reimported}; epoch={BuildEpochUtc:O}");
        }

        /// <summary>派生 manifest から環の内縁・外縁（赤道半径の倍数）を読みます。共有カタログの土星の環（SaturnRingSnapshot）との差は検査で報告します。</summary>
        public static void RingRadii(out double inner,out double outer){
            if(!File.Exists(DerivedManifestPath)){throw new FileNotFoundException("SolarSystem の派生 manifest がありません（Tools/PrepareSolarSystemTextures.py）。",DerivedManifestPath);}
            string text=File.ReadAllText(DerivedManifestPath);
            Match a=Regex.Match(text,"\"innerRadiusInEquatorialRadii\"\\s*:\\s*([0-9.eE+-]+)");
            Match b=Regex.Match(text,"\"outerRadiusInEquatorialRadii\"\\s*:\\s*([0-9.eE+-]+)");
            if(!a.Success||!b.Success){throw new InvalidDataException("派生 manifest に環の半径がありません。");}
            inner=double.Parse(a.Groups[1].Value,CultureInfo.InvariantCulture);outer=double.Parse(b.Groups[1].Value,CultureInfo.InvariantCulture);
            if(!(inner>1&&outer>inner&&outer<3)){throw new InvalidDataException("環の半径が範囲外です。");}
        }

        /// <summary>実形状の天体（Mimas、Phobos、Deimos）のメッシュ資産。Tools/PrepareSolarSystemSatellites.py が書いたデータから作ります。</summary>
        private static Mesh RealShapeMesh(SolarBody body){
            string source=Folder+"/Meshes/"+body+".mesh.bytes";
            if(!File.Exists(source)){throw new FileNotFoundException("実形状のメッシュデータがありません（Tools/PrepareSolarSystemSatellites.py を実行してください）。",source);}
            return SaveAsset(SolarSystemMeshBuilder.CreateFromBytes(File.ReadAllBytes(source),body+"Shape"),Folder+"/Meshes/"+body+".asset");
        }

        private static Material BodyMaterial(SolarBody body){
            Material material=ShaderMaterial(Folder+"/Materials/"+body+".mat",body.ToString(),BodyShaderPath);
            Double3 radii=SolarSystemEphemeris.RadiiMeters(body);
            int kind=body==SolarBody.Sun?1:body==SolarBody.Earth?2:SolarBodies.HasRealShape(body)?4:0;
            // z: 月は地球の大気で屈折した光を本影へ足す（皆既月食の赤銅色）。
            material.SetVector("_SolarBody",new Vector4((int)body,kind,body==SolarBody.Moon?1f:0f,0));
            material.SetFloat("_OmniRadialConservativeDepth",SolarBodies.HasRealShape(body)?1f:0f);
            // Mesh ローカル軸（X=本初子午線、Y=北極、Z=東経90°）ごとの半径 (a, c, b)。
            material.SetVector("_SolarRadii",new Vector4((float)radii.X,(float)radii.Z,(float)radii.Y,0));
            Texture2D bodyTexture=Load<Texture2D>(BodyTexturePath(body));
            material.SetTexture("_BaseMap",bodyTexture);
            // _MainTex（[MainTexture] の旧名）は、削除した旧テクスチャの GUID を残すと配布先で「欠落した参照」になるので、_BaseMap と同じ画像で上書きする。
            material.SetTexture("_MainTex",bodyTexture);
            material.SetColor("_BaseColor",Color.white);
            material.SetColor("_EmissionColor",body==SolarBody.Sun?Color.white*SunEmission:Color.black);
            bool earth=body==SolarBody.Earth;
            material.SetTexture("_NightMap",earth?Load<Texture2D>(EarthNightPath):null);
            material.SetTexture("_LandMask",earth?Load<Texture2D>(EarthLandMaskPath):null);
            material.SetTexture("_CloudMap",earth?Load<Texture2D>(EarthCloudsPath):null);
            material.SetVector("_SolarEarth",new Vector4(1f,0.85f,1.5f,1f));
            // 土星: 環が本体へ落とす影（環の寸法は赤道半径の倍数、不透明度は環の画像のアルファ）。
            bool saturn=body==SolarBody.Saturn;
            material.SetTexture("_RingMap",saturn?Load<Texture2D>(SolarSystemTextureImport.RingPath):null);
            if(saturn){RingRadii(out double ringInner,out double ringOuter);material.SetVector("_SolarRing",new Vector4((float)ringInner,(float)ringOuter,1f,0));}
            else{material.SetVector("_SolarRing",Vector4.zero);}
            EditorUtility.SetDirty(material);
            return material;
        }

        /// <summary>環は半透明（アルファ合成、深度書き込みなし）。上下2層の Cull Back で表裏を分けます。照明と土星の本影は SolarRing シェーダーが描きます。</summary>
        private static Material RingMaterial(){
            Material material=ShaderMaterial(RingMaterialPath,"SaturnRing",RingShaderPath);
            Double3 radii=SolarSystemEphemeris.RadiiMeters(SolarBody.Saturn);
            material.SetTexture("_BaseMap",Load<Texture2D>(SolarSystemTextureImport.RingPath));material.SetColor("_BaseColor",Color.white);
            material.SetVector("_SolarBody",new Vector4((int)SolarBody.Saturn,3,0,0));
            material.SetVector("_SolarRadii",new Vector4((float)radii.X,(float)radii.Z,(float)radii.Y,0));
            material.SetVector("_SolarRing",new Vector4(0.3f,1f,0,0));
            EditorUtility.SetDirty(material);
            return material;
        }

        private static Material ShaderMaterial(string path,string name,string shaderPath){
            Shader shader=Load<Shader>(shaderPath);
            Material material=AssetDatabase.LoadAssetAtPath<Material>(path);
            if(material==null){material=new Material(shader){name=name};AssetDatabase.CreateAsset(material,path);}
            else if(material.shader!=shader){material.shader=shader;}
            return material;
        }

        private static void Renderer(GameObject target,Mesh mesh,Material material){
            var filter=target.GetComponent<MeshFilter>();if(filter==null){filter=target.AddComponent<MeshFilter>();}
            filter.sharedMesh=mesh;
            var renderer=target.GetComponent<MeshRenderer>();if(renderer==null){renderer=target.AddComponent<MeshRenderer>();}
            renderer.sharedMaterial=material;renderer.shadowCastingMode=ShadowCastingMode.Off;renderer.receiveShadows=false;
            renderer.lightProbeUsage=LightProbeUsage.Off;renderer.reflectionProbeUsage=ReflectionProbeUsage.Off;
            renderer.motionVectorGenerationMode=MotionVectorGenerationMode.Camera;
            EditorUtility.SetDirty(renderer);
        }

        private static Camera ConfigureCamera(GameObject g){
            g.tag="MainCamera";
            Camera camera=g.GetComponent<Camera>();if(camera==null){camera=g.AddComponent<Camera>();}
            camera.clearFlags=CameraClearFlags.Skybox;camera.orthographic=false;camera.fieldOfView=50;camera.nearClipPlane=0.3f;camera.farClipPlane=1000;
            var data=g.GetComponent<UniversalAdditionalCameraData>();if(data==null){data=g.AddComponent<UniversalAdditionalCameraData>();}
            data.SetRenderer(0);data.renderPostProcessing=true;data.antialiasing=AntialiasingMode.SubpixelMorphologicalAntiAliasing;
            RadialCamera radial=g.GetComponent<RadialCamera>();if(radial==null){radial=g.AddComponent<RadialCamera>();}
            // 保存時に有効にしておく（標準状態の形に揃えて無効で保存すると、描画方式が標準の記録では有効に戻らず、遠方が Camera の far で切られて描かれない）。
            radial.enabled=true;
            // 写像は製品の Smooth Log（S = 1）で、論理 near 3cm（M = 10）。far は太陽系全体を含むよう上限にします。
            radial.nearClip=L.ScalarField.FromString("0.03");radial.farClip=L.Scalar.MaxValue;
            if(g.GetComponent<AudioListener>()==null){g.AddComponent<AudioListener>();}
            EditorUtility.SetDirty(camera);EditorUtility.SetDirty(data);EditorUtility.SetDirty(radial);
            return camera;
        }

        private static void ConfigureMusic(Scene scene,SolarSystemDirector director){
            GameObject g=RootObject(scene,"SolarSystem Music");
            var source=g.GetComponent<AudioSource>();if(source==null){source=g.AddComponent<AudioSource>();}
            source.playOnAwake=false;source.loop=true;
            var music=g.GetComponent<SolarSystemMusic>();if(music==null){music=g.AddComponent<SolarSystemMusic>();}
            music.Configure(director,Load<AudioClip>(MusicPath));
            EditorUtility.SetDirty(music);EditorUtility.SetDirty(source);
        }

        private static SolarSystemShading ConfigureShading(Scene scene,SolarSystemDirector director){
            GameObject g=RootObject(scene,"SolarSystem Shading");
            var shading=g.GetComponent<SolarSystemShading>();if(shading==null){shading=g.AddComponent<SolarSystemShading>();}
            shading.Configure(director);EditorUtility.SetDirty(shading);
            return shading;
        }

        /// <summary>
        /// 地表（軌道から地上数 m まで）: LogicalWorld 直下の倍率 1 の地表リグ（VG の地形と Omni の配置、ストリーミング）と、それを近づいた天体へ付け替える切替役。
        /// リグは無効で保存し、実行時に地表の定義を持つ天体へ近づいたときだけ有効にします（pool を持つのはその 1 天体だけ）。
        /// </summary>
        private static void ConfigureSurface(Scene scene,Transform world,SolarSystemDirector director,SolarSystemShading shading){
            L.Transform rig=Root(world,"Surface Rig",L.Vector3.Zero,Q.identity);
            rig.LocalScale=SolarSystemMath.Vector(1,1,1);rig.SyncUnityTransform();
            GameObject g=rig.gameObject;
            var terrain=g.GetComponent<global::VirtualGeometry.World.PlanetHeightTerrainSource>();if(terrain==null){terrain=g.AddComponent<global::VirtualGeometry.World.PlanetHeightTerrainSource>();}
            if(g.GetComponent<global::VirtualGeometry.Omni.OmniPlanetPlacement>()==null){g.AddComponent<global::VirtualGeometry.Omni.OmniPlanetPlacement>();}
            // ストリーミングの部品（StreamingBehaviour・StreamedTerrainConnector）は、クラス名とファイル名が違い Scene に保存すると MonoScript が引けないので、実行時に付けます（Moon デモと同じ）。
            var so=new SerializedObject(terrain);
            so.FindProperty("poolCapacity").intValue=SurfacePoolCapacity;
            so.ApplyModifiedPropertiesWithoutUndo();
            Material material=ShaderMaterial(TerrainMaterialPath,"SolarTerrain",TerrainShaderPath);
            material.SetColor("_BaseColor",Color.white);EditorUtility.SetDirty(material);
            terrain.Material=material;EditorUtility.SetDirty(terrain);
            g.SetActive(false);
            GameObject owner=RootObject(scene,"SolarSystem Surface");
            var surface=owner.GetComponent<Omni.SolarSystem.Surface.SolarSurfaceController>();if(surface==null){surface=owner.AddComponent<Omni.SolarSystem.Surface.SolarSurfaceController>();}
            surface.Configure(director,shading,g,material);EditorUtility.SetDirty(surface);
            var dustAsset=AssetDatabase.LoadAssetAtPath<UnityEngine.VFX.VisualEffectAsset>(MarsDustPath);
            if(dustAsset!=null){InstallMarsDust(director,surface,dustAsset);}
        }

        public const string MarsDustPath="Assets/Omni/Demos/SolarSystem/VFX/SolarMarsDust.vfx";
        /// <summary>火星の砂塵の参照だけを Scene へ足します。砂塵の VFX を作る道具(SolarMarsDustAuthoring)からも呼びます。</summary>
        public static void InstallMarsDust(SolarSystemDirector director,Omni.SolarSystem.Surface.SolarSurfaceController surface,UnityEngine.VFX.VisualEffectAsset asset){
            if(director==null||surface==null||asset==null){throw new InvalidOperationException("Mars dust scene references missing");}
            var dust=surface.GetComponent<Omni.SolarSystem.Surface.SolarMarsDust>();if(dust==null){dust=surface.gameObject.AddComponent<Omni.SolarSystem.Surface.SolarMarsDust>();}
            dust.Configure(director,surface,asset);EditorUtility.SetDirty(dust);
        }

        /// <summary>撤去した生成物（役割 ID が id のルート）を Scene から削除します。</summary>
        private static void RemoveRoot(Scene scene,string id){
            foreach(GameObject root in scene.GetRootGameObjects()){
                var role=root.GetComponent<SolarSystemGeneratedRole>();
                if(role!=null&&role.Id==id){UnityEngine.Object.DestroyImmediate(root);}
            }
        }

        /// <summary>小天体の層（SolarMinorBodySystem）。表は Tools/GenerateSolarSystemMinorBodies.py が作ります。戻り値は天体の数。</summary>
        private static int ConfigureMinorBodies(Scene scene,SolarSystemDirector director){
            TextAsset table=Load<TextAsset>(MinorBodiesPath);
            if(table==null){throw new FileNotFoundException("小天体の表がありません（Tools/GenerateSolarSystemMinorBodies.py を実行してください）。",MinorBodiesPath);}
            int count=SolarMinorBodyTable.Read(table.bytes).Count;
            GameObject g=RootObject(scene,"SolarSystem Minor Bodies");
            var system=g.GetComponent<SolarMinorBodySystem>();if(system==null){system=g.AddComponent<SolarMinorBodySystem>();}
            Material points=ShaderMaterial(Folder+"/Materials/MinorBodyPoints.mat","MinorBodyPoints",MinorPointsShaderPath);
            Material lines=ShaderMaterial(Folder+"/Materials/OrbitLines.mat","OrbitLines",OrbitLinesShaderPath);
            system.Configure(table,points,lines,director);EditorUtility.SetDirty(system);
            return count;
        }

        private static void ConfigureCatalogRuntimeHost(Scene scene,SolarSystemDirector director){
            TextAsset table=Load<TextAsset>(MinorBodiesPath);
            if(table==null){throw new FileNotFoundException("全カタログの表がありません。",MinorBodiesPath);}
            GameObject g=RootObject(scene,"SolarSystem HUD");
            var host=g.GetComponent<Omni.SolarSystem.Exploration.Ui.SolarCatalogRuntimeHost>();
            if(host==null){host=g.AddComponent<Omni.SolarSystem.Exploration.Ui.SolarCatalogRuntimeHost>();}
            host.Configure(table,director);EditorUtility.SetDirty(host);
        }

        private static void ConfigureHud(Scene scene,SolarSystemDirector director){
            GameObject g=RootObject(scene,"SolarSystem HUD");
            PanelSettings panel=AssetDatabase.LoadAssetAtPath<PanelSettings>(PanelPath);
            if(panel==null){
                panel=ScriptableObject.CreateInstance<PanelSettings>();panel.name="SolarSystemPanel";
                panel.scaleMode=PanelScaleMode.ConstantPixelSize;panel.scale=1f;panel.referenceResolution=new Vector2Int(1920,1080);
                AssetDatabase.CreateAsset(panel,PanelPath);
            }
            var document=ConfigureHudRenderer(g,panel);
            var hud=g.GetComponent<SolarSystemHud>();if(hud==null){hud=g.AddComponent<SolarSystemHud>();}
            hud.Configure(director);EditorUtility.SetDirty(hud);EditorUtility.SetDirty(document);
        }

        /// <summary>HUD だけの構成を冪等に移行する。通常生成と既存 Scene の移行で同じ処理を使う。</summary>
        public static PanelRenderer ConfigureHudRenderer(GameObject owner,PanelSettings fallback){
            var legacy=owner.GetComponent<UIDocument>();
            PanelSettings panel=legacy!=null&&legacy.panelSettings!=null?legacy.panelSettings:fallback;
            var renderers=owner.GetComponents<PanelRenderer>();
            PanelRenderer target=null;
            foreach(var renderer in renderers){
                if(renderer.panelSettings==null){continue;}
                if(target!=null&&(target.panelSettings!=renderer.panelSettings||target.visualTreeAsset!=renderer.visualTreeAsset||target.sortingOrder!=renderer.sortingOrder)){
                    throw new InvalidOperationException("HUD PanelRenderer settings conflict; scene was not saved.");
                }
                target=renderer;
            }
            if(legacy==null&&target!=null){panel=target.panelSettings;}
            if(legacy!=null&&target!=null&&(target.panelSettings!=panel||target.visualTreeAsset!=legacy.visualTreeAsset||target.sortingOrder!=legacy.sortingOrder)){
                throw new InvalidOperationException("HUD UIDocument and PanelRenderer settings conflict; scene was not saved.");
            }
            if(panel==null){throw new InvalidOperationException("SolarSystem HUD PanelSettings is missing.");}
            if(legacy!=null&&legacy.sortingOrder!=Mathf.RoundToInt(legacy.sortingOrder)){
                throw new InvalidOperationException("Fractional HUD sorting order cannot be migrated without loss.");
            }
            if(target==null){target=renderers.Length>0?renderers[0]:owner.AddComponent<PanelRenderer>();}
            target.panelSettings=panel;
            if(legacy!=null){
                target.visualTreeAsset=legacy.visualTreeAsset;target.sortingOrder=Mathf.RoundToInt(legacy.sortingOrder);target.enabled=legacy.enabled;
                // Unity 6.6 の共通する空間設定も保持する。型が一致する公開プロパティだけをコピーする。
                foreach(string name in new[]{"position","worldSpaceSizeMode","worldSpaceSize","pivotReferenceSize","pivot"}){
                    var source=typeof(UIDocument).GetProperty(name);var destination=typeof(PanelRenderer).GetProperty(name);
                    if(source!=null&&destination!=null&&destination.CanWrite&&source.PropertyType==destination.PropertyType){destination.SetValue(target,source.GetValue(legacy));}
                }
                UnityEngine.Object.DestroyImmediate(legacy);
            }
            foreach(var renderer in renderers){if(renderer!=target){UnityEngine.Object.DestroyImmediate(renderer);}}
            EditorUtility.SetDirty(target);return target;
        }

        /// <summary>既存 SolarSystem の HUD だけを移行して保存する。メッシュや材質は再生成しない。</summary>
        public static string MigrateHudPanelRenderer(){
            if(EditorApplication.isPlaying||EditorApplication.isCompiling){throw new InvalidOperationException("Stop Play and compilation before migration.");}
            Scene scene=SceneManager.GetSceneByPath(ScenePath);Scene previous=SceneManager.GetActiveScene();bool opened=false;
            if(!scene.IsValid()||!scene.isLoaded){scene=EditorSceneManager.OpenScene(ScenePath,OpenSceneMode.Additive);opened=true;}
            try{
                if(scene.isDirty){throw new InvalidOperationException("SolarSystem has unsaved changes; migration did not save them.");}
                var hud=scene.GetRootGameObjects().SelectMany(g=>g.GetComponentsInChildren<SolarSystemHud>(true)).Single();
                string backup="Logs/SolarSystem/Backups/HudPanel-"+DateTime.UtcNow.ToString("yyyyMMdd-HHmmss-fff",CultureInfo.InvariantCulture)+".unity";
                Directory.CreateDirectory(Path.GetDirectoryName(backup));File.Copy(ScenePath,backup);
                ConfigureHudRenderer(hud.gameObject,AssetDatabase.LoadAssetAtPath<PanelSettings>(PanelPath));
                hud.Configure(UnityEngine.Object.FindObjectsByType<SolarSystemDirector>(FindObjectsInactive.Include).Single(d=>d.gameObject.scene==scene));
                EditorSceneManager.MarkSceneDirty(scene);
                if(!EditorSceneManager.SaveScene(scene)){throw new InvalidOperationException("Could not save migrated SolarSystem HUD.");}
                return "SolarSystem HUD migrated to one PanelRenderer. backup="+backup;
            }finally{
                if(previous.IsValid()&&previous.isLoaded){SceneManager.SetActiveScene(previous);}
                if(opened&&!scene.isDirty){EditorSceneManager.CloseScene(scene,true);}
            }
        }

        /// <summary>
        /// Main Camera だけがポストエフェクトを描き、この Scene のグローバル Volume で ACES、Bloom（しきい値1、強度0.3）、弱い Vignette、
        /// 露出（SolarSystemExposure が毎フレーム設定）を掛けます。値は EarthToMoon と同じです。SSAO・被写界深度は使いません。環粒の移動はCameraAndObjectsのMotionBlurを使います。
        /// </summary>
        private static void ConfigurePostProcess(Scene scene,SolarSystemShading shading){
            VolumeProfile profile=AssetDatabase.LoadAssetAtPath<VolumeProfile>(PostProcessPath);
            if(profile==null){profile=ScriptableObject.CreateInstance<VolumeProfile>();AssetDatabase.CreateAsset(profile,PostProcessPath);}
            ConfigureSaturnMotionBlur();
            ProfileComponent<Tonemapping>(profile).mode.Override(TonemappingMode.ACES);
            var bloom=ProfileComponent<Bloom>(profile);bloom.threshold.Override(1);bloom.intensity.Override(0.3f);
            var vignette=ProfileComponent<Vignette>(profile);vignette.intensity.Override(0.15f);vignette.smoothness.Override(0.4f);
            ProfileComponent<ColorAdjustments>(profile).postExposure.Override(SolarSystemExposure.EarthEv);
            EditorUtility.SetDirty(profile);
            GameObject g=RootObject(scene,"Post Process");
            var volume=g.GetComponent<Volume>();if(volume==null){volume=g.AddComponent<Volume>();}
            volume.isGlobal=true;volume.priority=0;volume.weight=1;volume.sharedProfile=profile;
            var exposure=g.GetComponent<SolarSystemExposure>();if(exposure==null){exposure=g.AddComponent<SolarSystemExposure>();}
            exposure.Configure(g.scene.GetRootGameObjects().Select(r=>r.GetComponent<SolarSystemDirector>()).FirstOrDefault(d=>d!=null),shading,volume);
            EditorUtility.SetDirty(volume);EditorUtility.SetDirty(exposure);
        }

        /// <summary>
        /// 既存Sceneを作り直さず、共有SolarSystem profileのMotionBlur設定だけを更新する。
        /// 奥行きを見るモーションブラー(Omni.Rendering.OmniMotionBlur)を使い、URP の Motion Blur は切る(手前と奥を区別せずに混ぜるので、
        /// 周回中に速く流れる背景がほとんど動かない天体の色を拾い、縁の外へもやが出た。2026-11-11)。値は従来の URP の設定と同じ。
        /// 描くのは SolarSystem が使うレンダラー(PC/Web)の OmniMotionBlurFeature。
        /// </summary>
        internal static void ConfigureSaturnMotionBlur(){
            var profile=AssetDatabase.LoadAssetAtPath<VolumeProfile>(PostProcessPath);
            if(profile==null)throw new InvalidOperationException("SolarSystem post process profile is missing");
            if(profile.TryGet(out MotionBlur urpBlur)){urpBlur.intensity.Override(0f);urpBlur.active=false;}
            var blur=ProfileComponent<Omni.Rendering.OmniMotionBlur>(profile);
            blur.quality.Override(MotionBlurQuality.Medium);blur.intensity.Override(.35f);blur.clamp.Override(.012f);
            EditorUtility.SetDirty(profile);
            Material blurMaterial=MotionBlurMaterial();
            foreach(string path in MotionBlurRendererPaths){
                var data=AssetDatabase.LoadAssetAtPath<UniversalRendererData>(path);
                if(data==null)throw new InvalidOperationException("SolarSystem renderer is missing: "+path);
                var feature=data.rendererFeatures.Find(f=>f is Omni.Rendering.OmniMotionBlurFeature);
                if(feature==null){
                    feature=ScriptableObject.CreateInstance<Omni.Rendering.OmniMotionBlurFeature>();feature.name="OmniMotionBlur";
                    AssetDatabase.AddObjectToAsset(feature,data);
                    data.rendererFeatures.Add(feature);
                    var serialized=new SerializedObject(data);var map=serialized.FindProperty("m_RendererFeatureMap");
                    if(map!=null){map.arraySize++;AssetDatabase.TryGetGUIDAndLocalFileIdentifier(feature,out _,out long localId);map.GetArrayElementAtIndex(map.arraySize-1).longValue=localId;serialized.ApplyModifiedPropertiesWithoutUndo();}
                }
                var featureObject=new SerializedObject(feature);
                featureObject.FindProperty("blurMaterial").objectReferenceValue=blurMaterial;
                featureObject.ApplyModifiedPropertiesWithoutUndo();
                EditorUtility.SetDirty(feature);data.SetDirty();EditorUtility.SetDirty(data);
            }
            AssetDatabase.SaveAssets();
        }

        /// <summary>
        /// ブラーを描くマテリアル(Fullscreen の Shader Graph、URP 標準の深度の書き方)。利用者が自分の Graph を付けるのと同じ形で、
        /// Radial のときは Omni の切り替えが変換した Graph へ差し替える。無ければ作る。
        /// </summary>
        private static Material MotionBlurMaterial(){
            var material=AssetDatabase.LoadAssetAtPath<Material>(MotionBlurMaterialPath);
            if(material!=null)return material;
            var graph=AssetDatabase.LoadAssetAtPath<Shader>(MotionBlurGraphPath);
            if(graph==null)throw new InvalidOperationException("SolarSystem motion blur graph is missing: "+MotionBlurGraphPath);
            material=new Material(graph){name="SolarMotionBlur"};
            AssetDatabase.CreateAsset(material,MotionBlurMaterialPath);
            return material;
        }
        private const string MotionBlurGraphPath="Assets/Omni/Demos/SolarSystem/Shaders/Graphs/SolarMotionBlur.shadergraph";
        private const string MotionBlurMaterialPath="Assets/Omni/Demos/SolarSystem/Materials/SolarMotionBlur.mat";
        /// <summary>SolarSystem の Camera が使うレンダラー(PC と Web)。</summary>
        private static readonly string[] MotionBlurRendererPaths={"Assets/Settings/PC/PC_High_Renderer.asset","Assets/Settings/Mobile/Mobile_High_Renderer.asset"};
        private static T ProfileComponent<T>(VolumeProfile profile) where T:VolumeComponent{
            if(profile.TryGet(out T component)){return component;}
            component=profile.Add<T>(false);component.name=typeof(T).Name;
            AssetDatabase.AddObjectToAsset(component,profile);
            return component;
        }

        /// <summary>生成時点の暦で天体の位置と半径を返す、カメラと照明の初期配置用の参照。</summary>
        private sealed class BuildBodyState:SolarSystemCameraController.IBodyState{
            private readonly SolarSystemSimulation m_Simulation;
            public BuildBodyState(SolarSystemSimulation simulation){this.m_Simulation=simulation;}
            public L.Vector3 Position(SolarBody body)=>this.m_Simulation.Position(body);
            public double Radius(SolarBody body)=>SolarSystemEphemeris.RadiiMeters(body).X;
        }

        internal static T Load<T>(string path) where T:UnityEngine.Object{
            T asset=AssetDatabase.LoadAssetAtPath<T>(path);
            if(asset==null){throw new FileNotFoundException("SolarSystem の資産がありません。",path);}
            return asset;
        }

        private static GameObject RootObject(Scene scene,string id){
            foreach(GameObject root in scene.GetRootGameObjects()){
                var role=root.GetComponent<SolarSystemGeneratedRole>();
                if(role!=null&&role.Id==id){return root;}
            }
            foreach(GameObject root in scene.GetRootGameObjects()){if(root.name==id){throw new InvalidOperationException("生成役割名と未所有オブジェクトが競合しています: "+id);}}
            var created=new GameObject(id);SceneManager.MoveGameObjectToScene(created,scene);
            created.AddComponent<SolarSystemGeneratedRole>().Configure(id);
            return created;
        }

        /// <summary>Logical Transform を持つ生成子。Logical Transform は SetParent より先に付けます（祖先の検査ダイアログを出さないため）。</summary>
        private static L.Transform Root(Transform parent,string id,L.Vector3 position,L.Quaternion rotation){
            Transform child=FindOwned(parent,id);GameObject g;
            if(child==null){g=new GameObject(id);g.AddComponent<L.Transform>();g.transform.SetParent(parent,false);g.AddComponent<SolarSystemGeneratedRole>().Configure(id);}
            else{g=child.gameObject;}
            s_Touched.Add(g.transform);
            var pose=g.GetComponent<L.Transform>();if(pose==null){pose=g.AddComponent<L.Transform>();}
            pose.LocalPosition=position;pose.LocalRotation=rotation;pose.SyncUnityTransform();
            return pose;
        }
        private static L.Transform Root(Transform parent,string id,L.Vector3 position,Q rotation)=>Root(parent,id,position,SolarSystemMath.Rotation(rotation));

        /// <summary>Unity Transform だけの生成子（親の Logical Transform に従う葉）。</summary>
        private static Transform Child(Transform parent,string id){
            Transform t=FindOwned(parent,id);
            if(t==null){var g=new GameObject(id);g.transform.SetParent(parent,false);g.AddComponent<SolarSystemGeneratedRole>().Configure(id);t=g.transform;}
            s_Touched.Add(t);
            return t;
        }

        private static Transform FindOwned(Transform parent,string id){
            foreach(Transform child in parent){var role=child.GetComponent<SolarSystemGeneratedRole>();if(role!=null&&role.Id==id){return child;}}
            if(parent.Find(id)!=null){throw new InvalidOperationException("生成役割名と未所有オブジェクトが競合しています: "+id);}
            return null;
        }

        /// <summary>今回の生成で使われなかった役割 ID 付きの子を再帰的に削除します。ユーザーの子は残します。</summary>
        private static int Sweep(Transform root){
            int removed=0;
            var children=new List<Transform>();foreach(Transform child in root){children.Add(child);}
            foreach(Transform child in children){
                if(child.GetComponent<SolarSystemGeneratedRole>()==null){continue;}
                if(!s_Touched.Contains(child)){UnityEngine.Object.DestroyImmediate(child.gameObject);removed++;continue;}
                removed+=Sweep(child);
            }
            return removed;
        }

        /// <summary>資産を保存します。既存があれば GUID を保って中身だけ写します（メッシュは GPU バッファも送り直す）。</summary>
        internal static T SaveAsset<T>(T asset,string path) where T:UnityEngine.Object{
            if(!path.StartsWith(Folder+"/",StringComparison.Ordinal)){throw new ArgumentException("SolarSystem フォルダ外へは書き込みません: "+path);}
            T existing=AssetDatabase.LoadAssetAtPath<T>(path);
            if(existing!=null){
                if(asset is Mesh source&&existing is Mesh target){CopyMesh(source,target);}
                else{EditorUtility.CopySerialized(asset,existing);}
                UnityEngine.Object.DestroyImmediate(asset);EditorUtility.SetDirty(existing);return existing;
            }
            AssetDatabase.CreateAsset(asset,path);return asset;
        }

        /// <summary>
        /// 生成したメッシュを既存のメッシュ資産へ写します。EditorUtility.CopySerialized は読み込み済みメッシュの GPU バッファを送り直さない
        /// （EarthToMoon で観測）ため、Mesh の API で写します。この生成器が作る属性（位置・法線・UV0）だけを扱います。
        /// </summary>
        internal static void CopyMesh(Mesh source,Mesh target){
            target.Clear();
            target.name=source.name;target.indexFormat=source.indexFormat;
            target.SetVertices(source.vertices);target.SetNormals(source.normals);
            var uv=new List<Vector2>();source.GetUVs(0,uv);target.SetUVs(0,uv);
            target.subMeshCount=source.subMeshCount;
            for(int i=0;i<source.subMeshCount;i++){target.SetIndices(source.GetIndices(i),source.GetTopology(i),i,true,(int)source.GetBaseVertex(i));}
            target.bounds=source.bounds;
            target.UploadMeshData(false);
        }
    }
}
