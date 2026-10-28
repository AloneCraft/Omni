using System;
using System.IO;
using System.Security.Cryptography;
using Omni.PlanetSurface;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;
using L=Omni.Logical;

namespace Omni.Asteria.Editor{
    /// <summary>
    /// Assets/Omni/Development/Asteria/Asteria.unity を、役割 ID（AsteriaGeneratedRole）ごとの差分で生成・更新します（GUID を保持）。
    /// AsteriaAutomation の build コマンドから呼ばれます。MenuItem は追加しません。
    /// 構成: LogicalWorld（原点 = 惑星アステリアの中心、AsteriaShading）の直下に Planet（AsteriaPlanetSurface）、衛星（AsteriaMoonSurface）、Rings（AsteriaRings）、
    /// Tether（AsteriaTether、イシュアの索と摺動子）、Main Camera（RadialCamera、AsteriaAtmosphere）。地表のパッチ・リングの区間・索は実行時に作ります（Scene には保存しない）。
    /// URP のライトは使いません（地表は AsteriaShading が書く主星の向きの global で照らします）。
    /// 形はすべて実行時に生成するので、保存する資産は材質・LOD の定義と、共有の LOD が要求する 4×2 の空の基礎データだけです。
    /// </summary>
    public static class AsteriaSceneBuilder{
        public const string Folder="Assets/Omni/Development/Asteria";
        public const string ScenePath=Folder+"/Asteria.unity";
        // 実PBRで両actorの正面を確認した補正。Core描画やRGB全受入を意味しません。
        private static readonly Quaternion? ValidatedAndroidFacing=Quaternion.identity,ValidatedMechFacing=Quaternion.identity;

        /// <summary>既存Streetへactor設定だけを接続します。Sceneの生成や保存は行いません。</summary>
        public static void ConfigureStreetActors(AsteriaStreet street){
            AsteriaStreetActorAssets assets=AssetDatabase.LoadAssetAtPath<AsteriaStreetActorAssets>(Folder+"/Generated/StreetActors/AsteriaStreetActorAssets.asset");
            if(assets!=null&&ValidatedAndroidFacing.HasValue&&ValidatedMechFacing.HasValue){
                street.ConfigureValidatedActors(assets,ValidatedAndroidFacing.Value,ValidatedMechFacing.Value,true);
            }else{street.SetActorAssets(assets);}
            if(!Application.isPlaying)EditorUtility.SetDirty(street);
        }
        /// <summary>移民船の待機軌道の位置（緯度・経度、度）。初期のカメラ（北緯 10°・東経 10°）から見える昼側。</summary>
        public const double ShipLatitude=8,ShipLongitude=14;
        public const string SurfaceShaderPath=Folder+"/Shaders/AsteriaSurface.shader";
        /// <summary>惑星と衛星の地形（VG）が使う .vgshader（SurfaceShaderPath の複製）。峡谷の段の通常のメッシュは SurfaceShaderPath のまま。</summary>
        public const string TerrainShaderPath=Folder+"/Shaders/AsteriaTerrain.vgshader";
        /// <summary>地形の Cell の pool と、1 camera あたりに描く Cell の上限（EarthToMoon と同じ。WebGPU は VG が上限に収まる数へ減らす）。</summary>
        public const int TerrainPoolCapacity=2048,TerrainDrawSlots=1536;
        public const string SurfaceMaterialPath=Folder+"/Materials/AsteriaSurface.mat";
        public const string StructureShaderPath=Folder+"/Shaders/AsteriaStructure.shader";
        public const string CityMaterialPath=Folder+"/Materials/AsteriaOrbitalCity.mat";
        public const string LandmarkMaterialPath=Folder+"/Materials/AsteriaLandmark.mat";
        public const string BulkheadMaterialPath=Folder+"/Materials/AsteriaRingBulkhead.mat";
        public const string TetherMaterialPath=Folder+"/Materials/AsteriaTether.mat";
        public const string SliderMaterialPath=Folder+"/Materials/AsteriaTetherSlider.mat";
        public const string SkyShaderPath=Folder+"/Shaders/AsteriaSky.shader";
        public const string SkyMaterialPath=Folder+"/Materials/AsteriaSky.mat";
        public const string AtmosphereShaderPath=Folder+"/Shaders/AsteriaAtmosphereComposite.shader";
        public const string AtmosphereLutShaderPath=Folder+"/Shaders/AsteriaAtmosphereLut.shader";
        public const string SurfaceDefinitionPath=Folder+"/Configuration/AsteriaSurface.asset";
        public const string BaseHeightPath=Folder+"/Configuration/AsteriaBaseHeight.bytes";
        public const string BaseAlbedoPath=Folder+"/Configuration/AsteriaBaseAlbedo.asset";
        public const string PostProcessProfilePath=Folder+"/Configuration/AsteriaPostProcess.asset";
        /// <summary>共有の LOD が要求する基礎データの大きさ（Asteria の高さは AsteriaHeightSource が返すので、中身は使いません）。</summary>
        public const int BaseWidth=4,BaseRows=2;
        /// <summary>Edit モードの初期カメラ: 北緯 10°・経度 10° の上空 20,000 km から惑星の中心を見ます（物語のカメラは Director が動かします）。</summary>
        public const double InitialLatitude=10,InitialLongitude=10,InitialAltitude=2e7;

        /// <summary>Scene を生成・差分更新して保存します。呼出し前のアクティブ Scene へ戻し、自分で開いた Scene は閉じます。</summary>
        public static string Build(){
            if(EditorApplication.isPlaying||EditorApplication.isCompiling){throw new InvalidOperationException("Play とコンパイルの終了が必要です。");}
            Scene previous=SceneManager.GetActiveScene();
            foreach(string dir in new[]{"Configuration","Materials"}){Directory.CreateDirectory(Folder+"/"+dir);}
            Scene scene=SceneManager.GetSceneByPath(ScenePath);
            bool opened=false;
            if(!scene.IsValid()){
                // 開いているのが無題で未変更の Scene だけなら置き換えます（Unity は無題の Scene の横へ加算で開けないため）。
                bool replaceUntitled=SceneManager.sceneCount==1&&string.IsNullOrEmpty(previous.path)&&!previous.isDirty;
                OpenSceneMode openMode=replaceUntitled?OpenSceneMode.Single:OpenSceneMode.Additive;
                if(File.Exists(ScenePath)){scene=EditorSceneManager.OpenScene(ScenePath,openMode);}
                else{scene=EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,replaceUntitled?NewSceneMode.Single:NewSceneMode.Additive);EditorSceneManager.SaveScene(scene,ScenePath);}
                opened=!replaceUntitled;
            }
            if(scene.isDirty){throw new InvalidOperationException("Asteria に未保存の変更があります。保存または破棄してから生成してください。");}
            try{
                SceneManager.SetActiveScene(scene);
                string report=Populate(scene);
                EditorSceneManager.MarkSceneDirty(scene);
                if(!EditorSceneManager.SaveScene(scene)){throw new InvalidOperationException("Asteria の保存に失敗しました。");}
                AssetDatabase.SaveAssets();
                // 材質を更新しても BRG 用の複製（sidecar）は自動では作り直されないため、読み込み中 Scene の sidecar を照合します。
                report+="\n"+Omni.Editor.BatchRendering.RadialSceneBrgEditorIntegration.PrepareLoadedSceneSidecarsForAutomation();
                Debug.Log("[Asteria] Scene を生成しました。\n"+report);
                return report;
            }finally{
                if(previous.IsValid()&&previous.isLoaded&&previous!=scene){SceneManager.SetActiveScene(previous);}
                if(opened&&!scene.isDirty&&previous!=scene&&SceneManager.sceneCount>1){EditorSceneManager.CloseScene(scene,true);}
            }
        }

        private static string Populate(Scene scene){
            TextAsset worldAsset=Load<TextAsset>(AsteriaWorld.AssetPath);
            AsteriaWorld world=AsteriaWorld.FromAsset(worldAsset);
            GameObject worldObject=RootObject(scene,"LogicalWorld");
            L.Transform worldPose=worldObject.GetComponent<L.Transform>();
            if(worldPose==null){worldPose=worldObject.AddComponent<L.Transform>();}
            worldPose.LocalPosition=L.Vector3.Zero;worldPose.LocalRotation=L.Quaternion.Identity;worldPose.SyncUnityTransform();
            L.Transform planet=Child(worldObject.transform,"Planet",L.Vector3.Zero,L.Quaternion.Identity);
            InitialCameraPose(world.PlanetRadius,out L.Vector3 cameraPosition,out L.Quaternion cameraRotation);
            L.Transform cameraPose=Child(worldObject.transform,"Main Camera",cameraPosition,cameraRotation);
            ConfigureCamera(cameraPose.gameObject);
            // 衛星（元期の軌道の位置。物語の時刻での移動は M5）
            AsteriaMoon[] moons=AsteriaMoon.Read(world);
            var moonPoses=new L.Transform[moons.Length];
            for(int i=0;i<moons.Length;i++){
                moons[i].Position(0,out double mx,out double my,out double mz);
                moonPoses[i]=Child(worldObject.transform,moons[i].Name,AsteriaMath.Vector(mx,my,mz),L.Quaternion.Identity);
            }
            var shading=worldObject.GetComponent<AsteriaShading>();if(shading==null){shading=worldObject.AddComponent<AsteriaShading>();}
            shading.Configure(worldAsset,planet.transform,Array.ConvertAll(moonPoses,m=>m.transform));EditorUtility.SetDirty(shading);
            PlanetSurfaceDefinition definition=SurfaceDefinition(SurfaceDefinitionPath,"Asteria",world.PlanetRadius,20,world.Seed);
            Material material=SurfaceMaterial(SurfaceMaterialPath,"AsteriaSurface",0,false,true);
            for(int i=0;i<moons.Length;i++){
                AsteriaMoon moon=moons[i];
                // 最大階層: 頂点間隔が約 1 m になる階層（イシュア 16、ノクティス 15）
                int level=(int)Math.Ceiling(Math.Log(moon.Radius*Math.PI/2/16/1.0,2));
                PlanetSurfaceDefinition moonDefinition=SurfaceDefinition(Folder+"/Configuration/Asteria"+moon.Name+".asset",moon.Name,moon.Radius,Math.Min(level,20),world.Seed^(uint)moon.Body);
                Material moonMaterial=SurfaceMaterial(Folder+"/Materials/Asteria"+moon.Name+".mat","Asteria"+moon.Name,moon.Body,false,true);
                AddTerrainComponents(moonPoses[i].gameObject);
                var moonSurface=moonPoses[i].GetComponent<AsteriaMoonSurface>();if(moonSurface==null){moonSurface=moonPoses[i].gameObject.AddComponent<AsteriaMoonSurface>();}
                moonSurface.Configure(moonDefinition,moonMaterial,cameraPose,shading,moon.Body);EditorUtility.SetDirty(moonSurface);
            }
            AddTerrainComponents(planet.gameObject);
            var surface=planet.GetComponent<AsteriaPlanetSurface>();if(surface==null){surface=planet.gameObject.AddComponent<AsteriaPlanetSurface>();}
            surface.Configure(definition,material,cameraPose,shading);EditorUtility.SetDirty(surface);
            // キットの外装（Blender 製のトリムシートを grammar の箱へ実寸に敷く）と instance（リング・副塔）。キットが取り込まれていなければ外装なしで作る（既存の形だけ）。
            AsteriaKitCatalog kitCatalog=AssetDatabase.LoadAssetAtPath<AsteriaKitCatalog>(AsteriaKitCatalogBuilder.CatalogPath);
            if(kitCatalog==null&&File.Exists(AsteriaKitManifest.ManifestPath)){kitCatalog=AsteriaKitCatalogBuilder.BuildMaster();}
            if(kitCatalog==null){Debug.LogWarning("[Asteria] キットのカタログがありません（"+AsteriaKitManifest.ManifestPath+"）。キットの表現は作りません。");}
            L.Transform ringsPose=Child(worldObject.transform,"Rings",L.Vector3.Zero,L.Quaternion.Identity);
            var ringModel=new AsteriaRingModel(world);
            var ringMaterials=new Material[ringModel.Rings.Length];
            for(int i=0;i<ringMaterials.Length;i++){
                AsteriaRing ring=ringModel.Rings[i];
                ringMaterials[i]=StructureMaterial(Folder+"/Materials/AsteriaRing"+ring.Id+".mat","AsteriaRing"+ring.Id,
                    new Vector4(0,(float)ringModel.BayFor(ring),(float)ring.Width,1),new Color(0.42f,0.43f,0.46f));
            }
            Material city=StructureMaterial(CityMaterialPath,"AsteriaOrbitalCity",new Vector4(1,1000,(float)ringModel.CityWidth,1.5f),new Color(0.55f,0.56f,0.60f));
            // はずみ車のリングの欠けた区間の端の隔壁（軌道都市と同じ種類の板、灯りは弱く）
            Material bulkhead=StructureMaterial(BulkheadMaterialPath,"AsteriaRingBulkhead",new Vector4(1,1000,0,0.5f),new Color(0.58f,0.58f,0.60f));
            var rings=ringsPose.GetComponent<AsteriaRings>();if(rings==null){rings=ringsPose.gameObject.AddComponent<AsteriaRings>();}
            rings.Configure(shading,ringMaterials,city,bulkhead);EditorUtility.SetDirty(rings);
            // リングの詳細の試験（Virtual Object の R2。リング A の 3 区画の部材。基材と同じ材質で描く。Docs/Plans/AsteriaVirtualObject.md「リングの詳細」）
            L.Transform ringDetailPose=Child(worldObject.transform,"RingDetail",L.Vector3.Zero,L.Quaternion.Identity);
            var ringDetail=ringDetailPose.GetComponent<AsteriaRingDetail>();if(ringDetail==null){ringDetail=ringDetailPose.gameObject.AddComponent<AsteriaRingDetail>();}
            ringDetail.Configure(shading,ringMaterials,cameraPose,kitCatalog);EditorUtility.SetDirty(ringDetail);
            // イシュアの索（L1 から垂らし、下端はリング A の摺動子）。索はトラスと同じ種類 0、摺動子は軌道都市と同じ種類 1 の強い灯りで光点にする
            var tetherModel=new AsteriaTetherModel(world);
            int tetherMoon=Array.FindIndex(moons,m=>m.Id==tetherModel.Moon.Id);
            L.Transform tetherPose=Child(worldObject.transform,"Tether",L.Vector3.Zero,L.Quaternion.Identity);
            Material tetherMaterial=StructureMaterial(TetherMaterialPath,"AsteriaTether",
                new Vector4(0,(float)AsteriaTetherModel.Bay,(float)AsteriaTetherModel.PatternWidth,1),new Color(0.30f,0.30f,0.33f));
            Material sliderMaterial=StructureMaterial(SliderMaterialPath,"AsteriaTetherSlider",new Vector4(1,1000,0,30),new Color(0.70f,0.70f,0.72f));
            var tether=tetherPose.GetComponent<AsteriaTether>();if(tether==null){tether=tetherPose.gameObject.AddComponent<AsteriaTether>();}
            tether.Configure(shading,moonPoses[tetherMoon],tetherMaterial,sliderMaterial);EditorUtility.SetDirty(tether);
            L.Transform landmarksPose=Child(worldObject.transform,"Landmarks",L.Vector3.Zero,L.Quaternion.Identity);
            Material landmarkMaterial=StructureMaterial(LandmarkMaterialPath,"AsteriaLandmark",new Vector4(2,0,0,1),new Color(0.52f,0.53f,0.55f));
            var landmarks=landmarksPose.GetComponent<AsteriaLandmarks>();if(landmarks==null){landmarks=landmarksPose.gameObject.AddComponent<AsteriaLandmarks>();}
            landmarks.Configure(shading,landmarkMaterial,kitCatalog);EditorUtility.SetDirty(landmarks);
            // メガキャニオンの近景（名所と同じ材質の部位）
            L.Transform canyonPose=Child(worldObject.transform,"Canyon",L.Vector3.Zero,L.Quaternion.Identity);
            var canyon=canyonPose.GetComponent<AsteriaCanyon>();if(canyon==null){canyon=canyonPose.gameObject.AddComponent<AsteriaCanyon>();}
            Material terraceMaterial=SurfaceMaterial(Folder+"/Materials/AsteriaCanyonTerrace.mat","AsteriaCanyonTerrace",0,true);
            canyon.Configure(shading,landmarkMaterial,terraceMaterial,cameraPose);EditorUtility.SetDirty(canyon);
            // レイヤードシティの近景（名所と同じ材質の部位）
            L.Transform layeredPose=Child(worldObject.transform,"LayeredCity",L.Vector3.Zero,L.Quaternion.Identity);
            var layered=layeredPose.GetComponent<AsteriaLayeredCity>();if(layered==null){layered=layeredPose.gameObject.AddComponent<AsteriaLayeredCity>();}
            layered.Configure(shading,landmarkMaterial,cameraPose);EditorUtility.SetDirty(layered);
            // 中央都市区の都市の近景（設計書 AsteriaCityGeneration.md。名所と同じ材質の部位）
            L.Transform cityPose=Child(worldObject.transform,"City",L.Vector3.Zero,L.Quaternion.Identity);
            var cityComponent=cityPose.GetComponent<AsteriaCity>();if(cityComponent==null){cityComponent=cityPose.gameObject.AddComponent<AsteriaCity>();}
            cityComponent.Configure(shading,landmarkMaterial,cameraPose,kitCatalog);EditorUtility.SetDirty(cityComponent);
            // 地面の岩と遺跡の近景（Virtual Object の R3。名所と同じ材質の部位）
            L.Transform scatterPose=Child(worldObject.transform,"GroundScatter",L.Vector3.Zero,L.Quaternion.Identity);
            var scatter=scatterPose.GetComponent<AsteriaGroundScatter>();if(scatter==null){scatter=scatterPose.gameObject.AddComponent<AsteriaGroundScatter>();}
            scatter.Configure(shading,landmarkMaterial,cameraPose);EditorUtility.SetDirty(scatter);
            // 移民船ハルカ（待機軌道、惑星の中心から 16,000 km。減速の姿勢に固定。AsteriaShipBaker が焼いたメッシュと材質を使う）
            AsteriaNode shipTable=world.Node("lander");
            double orbitRadius=shipTable.Number("separationRadius");
            AsteriaFrames.BodyFromLatLon(ShipLatitude,ShipLongitude,out double sx,out double sy,out double sz);
            AsteriaFreeCameraModel.Basis(sx,sy,sz,out double sex,out double sey,out double sez,out _,out _,out _);
            // 機首は進行方向（東）、上は惑星から離れる向き
            L.Transform shipPose=Child(worldObject.transform,"ColonyShip",AsteriaMath.Vector(sx*orbitRadius,sy*orbitRadius,sz*orbitRadius),
                AsteriaMath.Rotation(Quaternion.LookRotation(new Vector3((float)sex,(float)sey,(float)sez),new Vector3((float)sx,(float)sy,(float)sz))));
            var ship=shipPose.GetComponent<AsteriaColonyShip>();if(ship==null){ship=shipPose.gameObject.AddComponent<AsteriaColonyShip>();}
            var shipLevels=new AsteriaColonyShip.Level[AsteriaShipBaker.Lods.Length];
            for(int li=0;li<shipLevels.Length;li++){
                var meshes=new System.Collections.Generic.List<Mesh>();
                var mats=new System.Collections.Generic.List<Material>();
                foreach(string materialName in AsteriaShipBaker.MaterialNames){
                    var mesh=AssetDatabase.LoadAssetAtPath<Mesh>(AsteriaShipBaker.MeshPath(AsteriaShipBaker.Lods[li],materialName));
                    var shipMaterial=AssetDatabase.LoadAssetAtPath<Material>(AsteriaShipBaker.MaterialPath(materialName));
                    if(mesh==null||shipMaterial==null){continue;}
                    meshes.Add(mesh);mats.Add(shipMaterial);
                }
                shipLevels[li]=new AsteriaColonyShip.Level{Meshes=meshes.ToArray(),Materials=mats.ToArray()};
            }
            ship.Configure(shipLevels,cameraPose);EditorUtility.SetDirty(ship);
            // スウォーム（主星を囲む 4,000 枚の集光板。主星の位置へ根を置き、板は BRG へ登録する）
            L.Transform swarmPose=Child(worldObject.transform,"Swarm",L.Vector3.Zero,L.Quaternion.Identity);
            var swarm=swarmPose.GetComponent<AsteriaSwarm>();if(swarm==null){swarm=swarmPose.gameObject.AddComponent<AsteriaSwarm>();}
            Material collectorMaterial=SwarmMaterial();
            swarm.Configure(shading,collectorMaterial,cameraPose);EditorUtility.SetDirty(swarm);
            // 送電中継（A4。板と北極へのビーム。集光板と同じ材質）
            L.Transform relayPose=Child(worldObject.transform,"Relay",L.Vector3.Zero,L.Quaternion.Identity);
            var relay=relayPose.GetComponent<AsteriaRelay>();if(relay==null){relay=relayPose.gameObject.AddComponent<AsteriaRelay>();}
            relay.Configure(shading,collectorMaterial,cameraPose);EditorUtility.SetDirty(relay);
            // 夜の通り（Docs/Plans/AsteriaNightStreet.md）。既定では何も置かない（street:on・物語の D2 で置く）。材質は AsteriaStructure の Kind 3・y = 6（z = 粗さ）。
            L.Transform streetPose=Child(worldObject.transform,"Street",L.Vector3.Zero,L.Quaternion.Identity);
            var street=streetPose.GetComponent<AsteriaStreet>();if(street==null){street=streetPose.gameObject.AddComponent<AsteriaStreet>();}
            Material streetFloor=StructureMaterial(Folder+"/Materials/AsteriaStreetFloor.mat","AsteriaStreetFloor",new Vector4(3,6,0.05f,1),new Color(0.03f,0.03f,0.035f));
            Material streetWall=StructureMaterial(Folder+"/Materials/AsteriaStreetWall.mat","AsteriaStreetWall",new Vector4(3,6,0.55f,1),new Color(0.06f,0.06f,0.07f));
            // 壁の材質は、建物の外装（頂点の Tag = −1）に都市キットと同じトリムシートを使う（テクスチャだけ AsteriaKitTrim から写す）
            if(kitCatalog!=null&&kitCatalog.Material!=null){
                foreach(string texture in new[]{"_ShipBaseMap","_ShipOrmMap","_ShipEmissionMap","_ShipNormalMap"}){streetWall.SetTexture(texture,kitCatalog.Material.GetTexture(texture));}
                EditorUtility.SetDirty(streetWall);
            }
            // 床の画素の印（床が Stencil の bit を立て、壁と導線の帯が消す。画面空間の反射が、床と導線の帯を分けるのに使う）
            AsteriaStreet.ConfigureFloorStencil(streetFloor,streetWall);
            street.Configure(shading,streetFloor,streetWall);
            ConfigureStreetActors(street);EditorUtility.SetDirty(street);
            // 着陸艇（全長 18 m。物語の進行が位置を与える。名所と同じ材質の部位 11〜15）
            L.Transform landerPose=Child(worldObject.transform,"Lander",L.Vector3.Zero,L.Quaternion.Identity);
            var lander=landerPose.GetComponent<AsteriaLander>();if(lander==null){lander=landerPose.gameObject.AddComponent<AsteriaLander>();}
            lander.Configure(landmarkMaterial);EditorUtility.SetDirty(lander);
            // 語り（声の再生、字幕、クレジット。M5。Play するまで動かない）
            L.Transform narrationPose=Child(worldObject.transform,"Narration",L.Vector3.Zero,L.Quaternion.Identity);
            var narration=narrationPose.GetComponent<AsteriaNarration>();if(narration==null){narration=narrationPose.gameObject.AddComponent<AsteriaNarration>();}
            var voiceClips=new System.Collections.Generic.List<AudioClip>();
            foreach(string guid in AssetDatabase.FindAssets("t:AudioClip",new[]{Folder+"/Audio/Voice"})){
                var clip=AssetDatabase.LoadAssetAtPath<AudioClip>(AssetDatabase.GUIDToAssetPath(guid));
                if(clip!=null){voiceClips.Add(clip);}
            }
            voiceClips.Sort((a,b)=>string.CompareOrdinal(a.name,b.name));
            narration.Configure(AssetDatabase.LoadAssetAtPath<TextAsset>(Folder+"/Audio/Voice/AsteriaVoiceManifest.json"),voiceClips.ToArray(),1f);EditorUtility.SetDirty(narration);
            // 自由カメラ（物語の後の探検。入力があるときだけ Main Camera を動かす）
            L.Transform freePose=Child(worldObject.transform,"FreeCamera",L.Vector3.Zero,L.Quaternion.Identity);
            var freeCamera=freePose.GetComponent<AsteriaFreeCamera>();if(freeCamera==null){freeCamera=freePose.gameObject.AddComponent<AsteriaFreeCamera>();}
            freeCamera.Configure(shading,cameraPose);EditorUtility.SetDirty(freeCamera);
            // 物語の進行（語りの時計に合わせてカメラとショットの主星の時刻を動かす。Play するまで動かない）
            L.Transform storyPose=Child(worldObject.transform,"StoryDirector",L.Vector3.Zero,L.Quaternion.Identity);
            var story=storyPose.GetComponent<AsteriaStoryDirector>();if(story==null){story=storyPose.gameObject.AddComponent<AsteriaStoryDirector>();}
            story.Configure(shading,narration,ship,freeCamera,cameraPose,swarm,lander,relay);EditorUtility.SetDirty(story);
            // BGM（手続き生成のパッド。語りが流れている間だけ鳴る）
            L.Transform musicPose=Child(worldObject.transform,"Music",L.Vector3.Zero,L.Quaternion.Identity);
            var music=musicPose.GetComponent<AsteriaAmbientMusic>();if(music==null){music=musicPose.gameObject.AddComponent<AsteriaAmbientMusic>();}
            music.Configure(narration,story,0.55f);EditorUtility.SetDirty(music);
            var atmosphere=cameraPose.GetComponent<AsteriaAtmosphere>();if(atmosphere==null){atmosphere=cameraPose.gameObject.AddComponent<AsteriaAtmosphere>();}
            atmosphere.Configure(Load<Shader>(AtmosphereShaderPath),Load<Shader>(AtmosphereLutShaderPath),cameraPose.GetComponent<Camera>(),shading,planet.transform);
            EditorUtility.SetDirty(atmosphere);
            // 後処理（URP の Volume と Bloom。夜の灯りのにじみ。Logical の子に置くのは、Scene の根を Logical World だけにするため）
            L.Transform postPose=Child(worldObject.transform,"PostProcess",L.Vector3.Zero,L.Quaternion.Identity);
            var volume=postPose.GetComponent<Volume>();if(volume==null){volume=postPose.gameObject.AddComponent<Volume>();}
            volume.isGlobal=true;volume.priority=10;volume.weight=1;volume.sharedProfile=PostProcessProfile();
            if(postPose.GetComponent<AsteriaPostProcess>()==null){postPose.gameObject.AddComponent<AsteriaPostProcess>();}
            EditorUtility.SetDirty(volume);
            RenderSettings.fog=false;RenderSettings.ambientMode=AmbientMode.Flat;RenderSettings.ambientLight=Color.black;
            RenderSettings.skybox=SkyMaterial();RenderSettings.sun=null;
            return FormattableString.Invariant($"radius={world.PlanetRadius:R} m; maximumLevel={definition.MaximumLevel}; camera altitude={InitialAltitude:R} m above ({InitialLatitude},{InitialLongitude})");
        }

        /// <summary>
        /// 後処理の設定資産（URP の Bloom と、Post Exposure だけを上書きする無効の Color Adjustments）。Bloom はしきい値 1.5（昼の地表と空は超えないので、明るい窓・金・照り返し・主星だけがにじむ。
        /// しきい値 1 では、全地区を点けた夜に点いた窓のにじみが重なって、街全体が茶色いかすみに包まれた）。
        /// 値はここで毎回書き直します（資産を手で直さない）。
        /// </summary>
        private static VolumeProfile PostProcessProfile(){
            var profile=AssetDatabase.LoadAssetAtPath<VolumeProfile>(PostProcessProfilePath);
            if(profile==null){
                profile=ScriptableObject.CreateInstance<VolumeProfile>();
                profile.name="AsteriaPostProcess";
                AssetDatabase.CreateAsset(profile,PostProcessProfilePath);
            }
            if(!profile.TryGet(out Bloom bloom)){
                bloom=profile.Add<Bloom>(true);
                bloom.name=nameof(Bloom);
                AssetDatabase.AddObjectToAsset(bloom,profile);
            }
            bloom.active=true;
            bloom.threshold.Override(1.5f);
            bloom.intensity.Override(0.45f);
            bloom.scatter.Override(0.55f);
            bloom.tint.Override(Color.white);
            bloom.clamp.Override(65472f);
            bloom.highQualityFiltering.Override(false);
            bloom.downscale.Override(BloomDownscaleMode.Half);
            bloom.maxIterations.Override(6);
            EditorUtility.SetDirty(bloom);
            // 暗さへの目の順応の露出（Color Adjustments の Post Exposure）。資産では無効・0 EV（今までの見た目）で、
            // AsteriaShading の自動露出が Play 中の Volume の複製へ EV を書く（AsteriaPostProcess.SetExposure）。
            // 上書きは Post Exposure だけ（コントラスト・色・彩度は品質の既定の Volume のまま。Web の Mobile High は色調整を持つ）。
            if(!profile.TryGet(out ColorAdjustments color)){
                color=profile.Add<ColorAdjustments>(false);
                color.name=nameof(ColorAdjustments);
                AssetDatabase.AddObjectToAsset(color,profile);
            }
            AsteriaPostProcess.ConfigureExposureOverride(color);
            EditorUtility.SetDirty(color);
            EditorUtility.SetDirty(profile);
            return profile;
        }

        /// <summary>緯度・経度の上空から惑星の中心を見る姿勢（天体座標 = LogicalWorld の座標。北を画面の上にします）。</summary>
        internal static void InitialCameraPose(double radius,out L.Vector3 position,out L.Quaternion rotation){
            AsteriaFrames.BodyFromLatLon(InitialLatitude,InitialLongitude,out double x,out double y,out double z);
            double r=radius+InitialAltitude;
            position=AsteriaMath.Vector(x*r,y*r,z*r);
            rotation=AsteriaMath.Rotation(Quaternion.LookRotation(new Vector3((float)-x,(float)-y,(float)-z),Vector3.forward));
        }

        /// <summary>
        /// 地表の LOD の定義（惑星と衛星）: 半径は寸法表、最大階層は頂点間隔が約 1 m になる階層（惑星は 20 で約 0.78 m）、セル 6 画素。
        /// 共有の LOD は基礎データ（高さとアルベド）の大きさからメモリの上限を見積もるので、4×2 の空の値を入れます（描画には使いません）。
        /// 起伏比 0・帯域 1（共有の詳細アトラスは使わない）、岩なし。
        /// </summary>
        private static PlanetSurfaceDefinition SurfaceDefinition(string path,string bodyId,double radius,int maximumLevel,uint seed){
            if(!File.Exists(BaseHeightPath)||new FileInfo(BaseHeightPath).Length!=BaseWidth*BaseRows*4){
                File.WriteAllBytes(BaseHeightPath,new byte[BaseWidth*BaseRows*4]);
                AssetDatabase.ImportAsset(BaseHeightPath,ImportAssetOptions.ForceSynchronousImport);
            }
            var albedo=AssetDatabase.LoadAssetAtPath<Texture2D>(BaseAlbedoPath);
            if(albedo==null){
                albedo=new Texture2D(BaseWidth,BaseRows,TextureFormat.RGBA32,false){name="AsteriaBaseAlbedo"};
                var gray=new Color32[BaseWidth*BaseRows];
                for(int i=0;i<gray.Length;i++){gray[i]=new Color32(128,128,128,255);}
                albedo.SetPixels32(gray);albedo.Apply(false,false);
                AssetDatabase.CreateAsset(albedo,BaseAlbedoPath);
            }
            var definition=AssetDatabase.LoadAssetAtPath<PlanetSurfaceDefinition>(path);
            if(definition==null){definition=ScriptableObject.CreateInstance<PlanetSurfaceDefinition>();AssetDatabase.CreateAsset(definition,path);}
            definition.Configure(bodyId,radius,maximumLevel,6);
            string hash;
            using(var sha=SHA256.Create()){hash=BitConverter.ToString(sha.ComputeHash(File.ReadAllBytes(BaseHeightPath))).Replace("-","").ToLowerInvariant();}
            var generation=new SurfaceGenerationSettings{Seed=(int)(seed&0x7FFFFFFF),AlgorithmVersion=1,LargestDetailMeters=64,ReliefRatio=0,BandCount=1};
            definition.ConfigureBaseData(Load<TextAsset>(BaseHeightPath),albedo,BaseWidth,BaseRows,hash,generation);
            definition.Rocks.DensityPerSquareMeter=0;
            EditorUtility.SetDirty(definition);
            return definition;
        }

        /// <summary>
        /// 地表の材質（AsteriaSurface）。_AsteriaBody.x が天体の番号（0 = 惑星、1.. = 衛星）。terrain が true なら VG の地形用（.vgshader）、
        /// false なら通常のメッシュ用（峡谷の段）。
        /// </summary>
        private static Material SurfaceMaterial(string path,string name,int body,bool terrace=false,bool terrain=false){
            Shader shader=Load<Shader>(terrain?TerrainShaderPath:SurfaceShaderPath);
            var material=AssetDatabase.LoadAssetAtPath<Material>(path);
            if(material==null){material=new Material(shader){name=name};AssetDatabase.CreateAsset(material,path);}
            if(material.shader!=shader){material.shader=shader;}
            // y = 1 は峡谷の近景の段のメッシュ（AsteriaCanyon。メッシュの法線で照らす）
            material.SetVector("_AsteriaBody",new Vector4(body,terrace?1:0,0,0));
            material.enableInstancing=false;
            EditorUtility.SetDirty(material);
            return material;
        }

        /// <summary>VG の地形の部品（PlanetHeightTerrainSource・OmniPlanetPlacement）を足し、pool を設定します。</summary>
        private static void AddTerrainComponents(GameObject target){
            var source=target.GetComponent<global::VirtualGeometry.World.PlanetHeightTerrainSource>();
            if(source==null){source=target.AddComponent<global::VirtualGeometry.World.PlanetHeightTerrainSource>();}
            if(target.GetComponent<global::VirtualGeometry.Omni.OmniPlanetPlacement>()==null){target.AddComponent<global::VirtualGeometry.Omni.OmniPlanetPlacement>();}
            var so=new SerializedObject(source);
            so.FindProperty("poolCapacity").intValue=TerrainPoolCapacity;
            so.FindProperty("maximumDrawSlots").intValue=TerrainDrawSlots;
            so.ApplyModifiedPropertiesWithoutUndo();EditorUtility.SetDirty(source);
        }

        /// <summary>空（AsteriaSky、スカイボックス）。</summary>
        private static Material SkyMaterial(){
            Shader shader=Load<Shader>(SkyShaderPath);
            var material=AssetDatabase.LoadAssetAtPath<Material>(SkyMaterialPath);
            if(material==null){material=new Material(shader){name="AsteriaSky"};AssetDatabase.CreateAsset(material,SkyMaterialPath);}
            if(material.shader!=shader){material.shader=shader;}
            material.SetFloat("_Exposure",1);
            EditorUtility.SetDirty(material);
            return material;
        }

        /// <summary>構造物の材質（AsteriaStructure）。値は区間ごとに変わらないので材質に置きます（BRG は材質を一度だけ写す）。</summary>
        private static Material StructureMaterial(string path,string name,Vector4 structure,Color albedo){
            Shader shader=Load<Shader>(StructureShaderPath);
            var material=AssetDatabase.LoadAssetAtPath<Material>(path);
            if(material==null){material=new Material(shader){name=name};AssetDatabase.CreateAsset(material,path);}
            if(material.shader!=shader){material.shader=shader;}
            material.SetVector("_AsteriaStructure",structure);
            // リニアの値のまま渡します（Color 型の材質の値は色空間の変換を受けるため Vector にしている）。
            material.SetVector("_AsteriaStructureColor",new Vector4(albedo.r,albedo.g,albedo.b,1));
            material.enableInstancing=false;
            EditorUtility.SetDirty(material);
            return material;
        }

        private static Camera ConfigureCamera(GameObject g){
            g.tag="MainCamera";
            Camera camera=g.GetComponent<Camera>();if(camera==null){camera=g.AddComponent<Camera>();}
            camera.clearFlags=CameraClearFlags.Skybox;camera.backgroundColor=Color.black;
            camera.orthographic=false;camera.fieldOfView=40;camera.nearClipPlane=0.3f;camera.farClipPlane=1000;
            var data=g.GetComponent<UniversalAdditionalCameraData>();if(data==null){data=g.AddComponent<UniversalAdditionalCameraData>();}
            data.SetRenderer(0);data.renderPostProcessing=true;data.antialiasing=AntialiasingMode.SubpixelMorphologicalAntiAliasing;
            data.requiresColorOption=CameraOverrideOption.UsePipelineSettings;data.requiresDepthOption=CameraOverrideOption.UsePipelineSettings;
            RadialCamera radial=g.GetComponent<RadialCamera>();if(radial==null){radial=g.AddComponent<RadialCamera>();}
            // 保存時に有効にしておく（標準状態の形に揃えて無効で保存すると、描画方式が標準の記録では有効に戻らず、遠方が Camera の far で切られて描かれない）。
            radial.enabled=true;
            // SolarSystem・EarthToMoon・CosmicScale と同じ設定（Radial は製品の写像 Smooth Log、論理 near 3 cm）。far は上限（恒星系の外縁まで見るため）。
            radial.nearClip=L.ScalarField.FromString("0.03");radial.farClip=L.Scalar.MaxValue;
            if(g.GetComponent<AudioListener>()==null){g.AddComponent<AudioListener>();}
            EditorUtility.SetDirty(camera);EditorUtility.SetDirty(data);EditorUtility.SetDirty(radial);
            return camera;
        }

        private static GameObject RootObject(Scene scene,string id){
            foreach(GameObject root in scene.GetRootGameObjects()){
                var role=root.GetComponent<AsteriaGeneratedRole>();
                if(role!=null&&role.Id==id){return root;}
            }
            foreach(GameObject root in scene.GetRootGameObjects()){if(root.name==id){throw new InvalidOperationException("生成役割名と未所有オブジェクトが競合しています: "+id);}}
            var created=new GameObject(id);SceneManager.MoveGameObjectToScene(created,scene);
            created.AddComponent<AsteriaGeneratedRole>().Configure(id);
            return created;
        }

        /// <summary>Logical Transform を持つ生成子。Logical Transform は SetParent より先に付けます（祖先の検査ダイアログを出さないため）。</summary>
        /// <summary>スウォームの集光板の材質（AsteriaStructure の Kind 3、y = 3。テクスチャは使わない）。</summary>
        private static Material SwarmMaterial(){
            const string path=Folder+"/Materials/AsteriaSwarmCollector.mat";
            Shader shader=Shader.Find("Omni/Asteria/AsteriaStructure");
            var material=AssetDatabase.LoadAssetAtPath<Material>(path);
            if(material==null){material=new Material(shader){name="AsteriaSwarmCollector"};AssetDatabase.CreateAsset(material,path);}
            material.shader=shader;
            material.SetVector("_AsteriaStructure",new Vector4(3,3,0,1));
            material.SetVector("_AsteriaStructureColor",new Vector4(1,1,1,1));
            EditorUtility.SetDirty(material);
            return material;
        }

        private static L.Transform Child(Transform parent,string id,L.Vector3 position,L.Quaternion rotation){
            GameObject g=null;
            for(int i=0;i<parent.childCount;i++){
                Transform child=parent.GetChild(i);
                var role=child.GetComponent<AsteriaGeneratedRole>();
                if(role!=null&&role.Id==id){g=child.gameObject;break;}
            }
            if(g==null){g=new GameObject(id);g.AddComponent<L.Transform>();g.transform.SetParent(parent,false);g.AddComponent<AsteriaGeneratedRole>().Configure(id);}
            var pose=g.GetComponent<L.Transform>();if(pose==null){pose=g.AddComponent<L.Transform>();}
            pose.LocalPosition=position;pose.LocalRotation=rotation;pose.SyncUnityTransform();
            return pose;
        }

        private static T Load<T>(string path) where T:UnityEngine.Object{
            T asset=AssetDatabase.LoadAssetAtPath<T>(path);
            if(asset==null){throw new FileNotFoundException("資産がありません: "+path);}
            return asset;
        }
    }
}
