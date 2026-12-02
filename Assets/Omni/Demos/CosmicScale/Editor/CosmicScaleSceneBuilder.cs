using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;
using UnityEngine.UIElements;
using Omni.Observer;
using Unity.Cinemachine;
using L=Omni.Logical;

namespace Omni.CosmicScale.Editor{
    /// <summary>
    /// Assets/Omni/Demos/CosmicScale/CosmicScale.unity を、役割 ID（CosmicScaleGeneratedRole）ごとの差分で生成・更新します（GUID を保持）。
    /// CosmicScaleAutomation の build コマンドから呼ばれます。MenuItem は追加しません。
    /// 構成: LogicalWorld（原点 = 天の川銀河の中心）の直下に梯子の各段（単位直径の球 + 種類ごとのシェーダー。ゴルフボール・原子・分子・赤血球・砂粒は専用のメッシュ。
    /// 恒星には同じ位置・向きのコロナの殻、薄い円盤型のブラックホールには降着円盤の粒子）と Main Camera。
    /// ルートに CosmicScale Director、CosmicScale HUD、Post Process。URP のライトは使いません（惑星は演出用の主光源の global で照らす）。
    /// 地球と月の画像はデモ共通の資産（Demos/Shared の地球画像と LROC 月画像）を参照し、取り込み設定には触れません。
    /// </summary>
    public static class CosmicScaleSceneBuilder{
        public static readonly string Folder="Assets/Omni/Demos/CosmicScale";
        private static (Texture2D color,Texture2D normal) s_GolfBallMaps;
        public static readonly string ScenePath=Folder+"/CosmicScale.unity";
        public static readonly string ShaderFolder=Folder+"/Shaders";
        public const string EarthDayPath="Assets/Omni/Demos/Shared/Earth/Textures/EarthDay8k.jpg";
        public const string EarthNightPath="Assets/Omni/Demos/Shared/Earth/Textures/EarthNight8k.jpg";
        public const string EarthLandMaskPath="Assets/Omni/Demos/Shared/Earth/Textures/EarthLandMask8k.png";
        public const string EarthCloudsPath="Assets/Omni/Demos/Shared/Earth/Textures/EarthClouds8k.png";
        public const string MoonTexturePath="Assets/Omni/Demos/Shared/Moon/Textures/LrocGlobal4k.png";
        public static readonly string SphereMeshPath=Folder+"/Meshes/CosmicSphere.asset";
        public static readonly string GolfBallMeshPath=Folder+"/Meshes/CosmicGolfBall.asset",AtomMarksMeshPath=Folder+"/Meshes/CosmicAtomMarks.asset",HemoglobinMeshPath=Folder+"/Meshes/CosmicHemoglobin.asset",
            ProtonMarksMeshPath=Folder+"/Meshes/CosmicProtonMarks.asset",
            NeutronStarFieldLinesMeshPath=Folder+"/Meshes/CosmicNeutronStarFieldLines.asset",
            RedBloodCellMeshPath=Folder+"/Meshes/CosmicRedBloodCell.asset",GrainMeshPath=Folder+"/Meshes/CosmicGrain.asset",
            NucleonMeshPath=Folder+"/Meshes/CosmicNucleon.asset",NucleusMeshPath=Folder+"/Meshes/CosmicNucleus.asset",
            NebulaStarsMeshPath=Folder+"/Meshes/CosmicNebulaStars.asset";
        /// <summary>ゴルフボールのメッシュの分割数（立方体の 1 面あたり。間隔 約 0.011 rad で、ディンプルの半径に頂点 8 個）。</summary>
        public const int GolfBallFacets=144;
        /// <summary>砂粒の形のシード。</summary>
        public const int GrainSeed=3;
        public static readonly string PanelPath=Folder+"/UI/CosmicScalePanel.asset";
        public static readonly string PostProcessPath=Folder+"/Configuration/PostProcess.asset";
        public static readonly string SkyMaterialPath=Folder+"/Materials/CosmicSky.mat";
        public static readonly string ObserverModelMaterialPath=Folder+"/Materials/CosmicObserverModel.mat";
        public static readonly string ObserverModelShaderPath=ShaderFolder+"/CosmicObserverModel.shader";
        public static readonly string VolumeBakePath=ShaderFolder+"/CosmicVolumeBake.compute";
        /// <summary>BGM（Synth-thetic「Cosmic Navigation」、CC0、OpenGameArt。ループ用に作られた曲を OGG へ変換）。</summary>
        public static readonly string MusicPath=Folder+"/Audio/cosmic_navigation_loop.ogg";
        /// <summary>ナレーションの台本（Tools/Generate-CosmicScaleVoice.py が読み、声を生成する）と、声の Ogg（台詞の id.ogg）の置き場所。</summary>
        public static readonly string VoiceFolder=Folder+"/Audio/Voice",VoiceScriptPath=Folder+"/Audio/Voice/CosmicScaleVoiceScript.json";
        /// <summary>製品の観察 Rig（Prefab）。ワイプとして右下に置きます。</summary>
        public static string ObserverPrefabPath => AssetDatabase.GUIDToAssetPath("8fff3a104c875574f981785a8f094381");
        private const string ObserverRole="RadialObserverRig";
        /// <summary>ワイプの一辺（画面の幅・高さに対する比）。</summary>
        public const float ObserverWipeArea=CosmicScaleHud.WipeArea;
        /// <summary>球の分割数（経度 × 緯度）。Radial の頂点ごとの写像で巨大な球が折れて見えないよう細かくします（SolarSystem と同じ）。</summary>
        public const int SphereLongitudeSegments=512,SphereLatitudeSegments=256;
        private static readonly HashSet<Transform> s_Touched=new HashSet<Transform>();

        public static string ShaderPath(CosmicShaderKind kind)=>ShaderFolder+"/"+kind switch{
            CosmicShaderKind.Planet=>"CosmicPlanetLit",CosmicShaderKind.GasGiant=>"CosmicGasGiant",CosmicShaderKind.Star=>"CosmicStarSurface",
            CosmicShaderKind.BlackHole=>"CosmicBlackHole",CosmicShaderKind.Micro=>"CosmicMicroLit",CosmicShaderKind.Marks=>"CosmicMicroMarks",_=>"CosmicVolume",
        }+".shader";
        public static readonly string CoronaShaderPath=ShaderFolder+"/CosmicStarCorona.shader";
        public static readonly string RingShaderPath=ShaderFolder+"/CosmicSaturnRing.shader",RingFarShaderPath=ShaderFolder+"/CosmicSaturnRingFar.shader";
        public static readonly string RingDiskMeshPath=Folder+"/Meshes/CosmicSaturnRingDisk.asset";
        /// <summary>土星の環の明るさ（土星の大気の明るさとそろえる演出の倍率）と描画の順（不透明の後、コロナ・ブラックホールの前）。</summary>
        public const float RingBrightness=1.0f;
        public const int RingRenderQueue=2940;
        /// <summary>画像のガイドの星雲の星（形の模型がある星雲ごとに、本体と同じ位置・向き・大きさの別の Logical Transform に描く）。</summary>
        public static readonly string NebulaStarsShaderPath=ShaderFolder+"/CosmicNebulaStars.shader";
        /// <summary>星雲の星の点の半径の最小と最大（画素）。</summary>
        public const float NebulaStarMinRadius=1.5f,NebulaStarMaxRadius=5f;
        public const string PcRendererPath="Assets/Settings/PC/PC_High_Renderer.asset";
        /// <summary>広げたレンズ（並びのクエーサー型）の梯子の材質の名前の接尾辞（例: CygnusAWide.mat）。</summary>
        public const string WideLensMaterialSuffix="Wide";
        public static readonly string SkyShaderPath=ShaderFolder+"/CosmicSky.shader";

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
            if(scene.isDirty){throw new InvalidOperationException("CosmicScale に未保存の変更があります。保存または破棄してから生成してください。");}
            try{
                SceneManager.SetActiveScene(scene);
                string report=Populate(scene);
                EditorSceneManager.MarkSceneDirty(scene);
                if(!EditorSceneManager.SaveScene(scene)){throw new InvalidOperationException("CosmicScale の保存に失敗しました。");}
                AssetDatabase.SaveAssets();
                // 材質を更新しても BRG 用の複製（sidecar）は自動では作り直されないため、読み込み中 Scene の sidecar を照合します。
                report+="\n"+Omni.Editor.BatchRendering.RadialSceneBrgEditorIntegration.PrepareLoadedSceneSidecarsForAutomation();
                Debug.Log("[CosmicScale] Scene を生成しました。\n"+report);
                return report;
            }finally{
                if(previous.IsValid()&&previous.isLoaded&&previous!=scene){SceneManager.SetActiveScene(previous);}
                if(opened&&!scene.isDirty&&previous!=scene&&SceneManager.sceneCount>1){EditorSceneManager.CloseScene(scene,true);}
            }
        }

        private static string Populate(Scene scene){
            s_Touched.Clear();
            Mesh sphere=SaveAsset(CosmicScaleMeshBuilder.CreateSphere(SphereLongitudeSegments,SphereLatitudeSegments,"CosmicSphere"),SphereMeshPath);
            Mesh golfBall=SaveAsset(CosmicScaleMeshBuilder.CreateGolfBall(GolfBallFacets,"CosmicGolfBall"),GolfBallMeshPath);
            // ゴルフボールの塗装のむらとざらつき（手続きで作るテクスチャ、CosmicScaleTextureBuilder。印刷は無い）。
            s_GolfBallMaps=CosmicScaleTextureBuilder.CreateAssets();
            Mesh atomMarks=SaveAsset(CosmicScaleMeshBuilder.CreateAtomMarks("CosmicAtomMarks"),AtomMarksMeshPath);
            Mesh protonMarks=SaveAsset(CosmicScaleMeshBuilder.CreateProtonMarks("CosmicProtonMarks"),ProtonMarksMeshPath);
            // 中性子星の磁力線（星の半径 = 1）: 電波パルサーは閉じたループと磁極から外へ出る線。
            // 主役のカメラは PSR J0740+6620 の中心から星の半径の約 4 倍にいるので、線は 2.6 倍までにします（遠くまで伸ばすとカメラのそばを通る線が画面を横切った）。
            Mesh fieldLines=SaveAsset(CosmicScaleMeshBuilder.CreateFieldLines("CosmicNeutronStarFieldLines",new[]{1.5f,2.0f,2.6f},new[]{8f,16f},2.6f,6,0,0),NeutronStarFieldLinesMeshPath);
            Mesh hemoglobin=SaveAsset(CosmicScaleMeshBuilder.CreateHemoglobin("CosmicHemoglobin"),HemoglobinMeshPath);
            Mesh redBloodCell=SaveAsset(CosmicScaleMeshBuilder.CreateRedBloodCell("CosmicRedBloodCell"),RedBloodCellMeshPath);
            Mesh grain=SaveAsset(CosmicScaleMeshBuilder.CreateGrain(GrainSeed,160,80,"CosmicGrain"),GrainMeshPath);
            Mesh nucleon=SaveAsset(CosmicScaleMeshBuilder.CreateNucleon("CosmicNucleon"),NucleonMeshPath);
            Mesh nucleus=SaveAsset(CosmicScaleMeshBuilder.CreateNucleus("CosmicNucleus"),NucleusMeshPath);
            Mesh nebulaStars=SaveAsset(CosmicScaleMeshBuilder.CreateNebulaStars("CosmicNebulaStars"),NebulaStarsMeshPath);
            Mesh MeshOf(CosmicMeshKind kind)=>kind switch{
                CosmicMeshKind.GolfBall=>golfBall,CosmicMeshKind.AtomMarks=>atomMarks,CosmicMeshKind.ProtonMarks=>protonMarks,
                CosmicMeshKind.NeutronStarFieldLines=>fieldLines,CosmicMeshKind.Hemoglobin=>hemoglobin,CosmicMeshKind.RedBloodCell=>redBloodCell,CosmicMeshKind.Grain=>grain,CosmicMeshKind.Nucleon=>nucleon,CosmicMeshKind.Nucleus=>nucleus,_=>sphere,
            };
            GameObject worldObject=RootObject(scene,"LogicalWorld");
            if(worldObject.GetComponent<L.Transform>()==null){worldObject.AddComponent<L.Transform>();}
            Transform world=worldObject.transform;
            CosmicLayout layout=CosmicLayout.Default;
            int coronas=0,jets=0,starFields=0;
            L.Transform golfPose=null,soccerPose=null,moonTerrainPose=null;
            for(int i=0;i<CosmicCatalog.Count;i++){
                CosmicEntry entry=CosmicCatalog.All[i];
                CosmicPlacement placement=layout[i];
                CosmicLook look=CosmicScaleLooks.ForLadder(entry);
                L.Transform pose=Root(world,entry.Id,placement.Center,CosmicMath.Rotation(placement.Rotation));
                // 球のメッシュは単位直径。見た目の広がり（ブラックホールの境界の球）まで含めた直径を Logical の Scale にします
                // （材質の _CosmicP0.x と同じ倍率。並びのクエーサー型は広げたレンズ）。
                double scaleMeters=entry.ShaderKind()==CosmicShaderKind.BlackHole?CosmicScaleDirector.LensObjectScaleMeters(entry)
                    :entry.ShaderKind()==CosmicShaderKind.Volume?entry.DiameterMeters*entry.Extent:entry.DiameterMeters;
                // VG の地形で描く天体（月）は球のメッシュを持たず、地形の寸法はメートルのまま VG が持つので、Logical の Scale は 1（OmniPlanetPlacement は Scale を掛ける）。
                L.Scalar scale=CosmicMath.Number(look.VgTerrain?1.0:scaleMeters);
                pose.LocalScale=new L.Vector3(scale,scale,scale);pose.SyncUnityTransform();
                // 広げたレンズは別の材質（<Id>Wide.mat）。<Id>.mat は共有の見た目（CosmicScaleLooks.For）のまま書き、Shader Graph の見本
                // （Verification の GraphSamples/BlackHole.unity が CygnusA.mat を使う）を変えません。
                Material bodyMaterial=CosmicLayout.HasWideLens(entry)?BodyMaterial(i,entry,look,WideLensMaterialSuffix,ShaderPath(look.Shader)):BodyMaterial(i,entry,look);
                if(CosmicLayout.HasWideLens(entry)){BodyMaterial(i,entry,CosmicScaleLooks.For(entry));}
                // VG の地形で描く天体（月）は球のメッシュを持たない（以前の生成が残した無効な Renderer も消す）。
                if(!look.VgTerrain){Renderer(pose.gameObject,MeshOf(look.Mesh),bodyMaterial);}
                else{RemoveSphereRenderer(pose.gameObject);}
                if(entry.Id=="GolfBall"){golfPose=pose;}else if(entry.Id=="SoccerBall"){soccerPose=pose;}
                if(look.HasMarks){
                    L.Transform marks=Root(world,entry.Id+" Marks",placement.Center,CosmicMath.Rotation(placement.Rotation));
                    marks.LocalScale=new L.Vector3(scale,scale,scale);marks.SyncUnityTransform();
                    Renderer(marks.gameObject,MeshOf(look.MarksMesh),MarksMaterial(i,entry,look));
                }
                if(look.Shader==CosmicShaderKind.Volume&&CosmicVolumeAtlas.ModelOf(entry.Id)>0){
                    // 星雲の星（CosmicNebulaStars）: 本体と同じ位置・向き・大きさ。星のデータは実行時に開発用の星の一覧から読みます（配布物では描かない）。
                    L.Transform stars=Root(world,entry.Id+" Stars",placement.Center,CosmicMath.Rotation(placement.Rotation));
                    stars.LocalScale=new L.Vector3(scale,scale,scale);stars.SyncUnityTransform();
                    Renderer(stars.gameObject,nebulaStars,NebulaStarsMaterial(i,entry,look));
                    starFields++;
                }
                if(look.VgTerrain){
                    // VG の地形: 天体そのもの（<Id>）に付ける。位置・向きは天体の Logical Transform、倍率は 1（Cell の位置は Logical の原点からの差で求める）。
                    // 月はデモ共通の月の Prefab（Demos/Shared/Moon/Moon.prefab）の写し。名前・位置・向き・CosmicScale の部品は写しの上書きとして保つ。
                    // Cell の pool（3072。地表 0.45 m の視点と俯瞰の 2 台分）は Prefab の値。
                    L.Transform terrainPose=pose;
                    moonTerrainPose=terrainPose;
                    Omni.Moon.Editor.MoonPrefabBuilder.ConvertToPrefabInstance(terrainPose.gameObject);
                    var surface=terrainPose.GetComponent<Omni.Moon.MoonSurface>();
                    // 視点は Main Camera（null）。ボールの接地を地形の三角形から解くので、近くの岩は置かない。Edit Mode でも月を描く。
                    surface.Configure(Load<Omni.Moon.MoonStreamingSettings>(Omni.Moon.Editor.MoonPrefabBuilder.StreamingSettingsPath),
                        Load<Material>(Omni.Moon.Editor.MoonPrefabBuilder.TerrainMaterialPath),Load<Material>(Omni.Moon.Editor.MoonPrefabBuilder.RockMaterialPath),null,
                        Load<TextAsset>(Omni.Moon.Editor.MoonPrefabBuilder.RockShapesPath));
                    surface.RocksEnabled=false;surface.EditModeTerrain=true;
                    var terrain=terrainPose.GetComponent<CosmicMoonTerrain>();if(terrain==null){terrain=terrainPose.gameObject.AddComponent<CosmicMoonTerrain>();}
                    terrain.Configure(sphere,golfBall);
                    EditorUtility.SetDirty(terrain);EditorUtility.SetDirty(surface);
                }
                if(entry.HasRings){
                    // 環の足元の氷の粒（近景）の殻: 土星と同じ位置・向きの別の Logical Transform（直径 × 見た目の広がりの殻、CosmicSaturnRing.shader）。
                    // 環の面の上へ降りる段（RingHover、土星）だけ。ほかの環（海王星）は遠景のメッシュだけ。
                    if(entry.RingHover){
                        L.Transform ring=Root(world,entry.Id+" Ring",placement.Center,CosmicMath.Rotation(placement.Rotation));
                        double ringScaleMeters=entry.DiameterMeters*entry.Extent;
                        L.Scalar ringScale=CosmicMath.Number(ringScaleMeters);
                        ring.LocalScale=new L.Vector3(ringScale,ringScale,ringScale);ring.SyncUnityTransform();
                        Renderer(ring.gameObject,sphere,RingMaterial(i,entry,look,ringScaleMeters,placement.Rotation));
                    }
                    // 遠景の帯: 土星と同じ位置・向きの平らな円環のメッシュ（直径 1 = 土星の直径）。主画面でも俯瞰でも同じ描き方。
                    // 環の半径は天体ごとに違うので、メッシュ資産も天体ごと（Cosmic<Id>RingDisk.asset。土星は従来の RingDiskMeshPath）。
                    string diskPath=Folder+"/Meshes/Cosmic"+entry.Id+"RingDisk.asset";
                    Mesh ringDisk=SaveAsset(CosmicScaleMeshBuilder.CreateRingDisk(entry.RingInnerRadii,entry.RingOuterRadii,192,48,"Cosmic"+entry.Id+"RingDisk"),diskPath);
                    L.Transform far=Root(world,entry.Id+" Ring Far",placement.Center,CosmicMath.Rotation(placement.Rotation));
                    L.Scalar diskScale=CosmicMath.Number(entry.DiameterMeters);
                    far.LocalScale=new L.Vector3(diskScale,diskScale,diskScale);far.SyncUnityTransform();
                    Renderer(far.gameObject,ringDisk,RingFarMaterial(i,entry,look,entry.DiameterMeters,placement.Rotation));
                }
                if(look.CoronaRatio>0){
                    // コロナの殻は恒星と同じ位置・向きで、直径 × CoronaRatio の Scale を持つ別の Logical Transform にします。
                    // 恒星の Unity の子（localScale）にすると、シェーダーが物体空間へ戻す視点に子の倍率が入らず、
                    // 光が CoronaRatio 倍ずれて縁でほとんど消えていました（プロミネンスも円板の内側へずれた）。
                    L.Transform corona=Root(world,entry.Id+" Corona",placement.Center,CosmicMath.Rotation(placement.Rotation));
                    L.Scalar coronaScale=CosmicMath.Number(scaleMeters*look.CoronaRatio);
                    corona.LocalScale=new L.Vector3(coronaScale,coronaScale,coronaScale);corona.SyncUnityTransform();
                    Renderer(corona.gameObject,sphere,CoronaMaterial(i,entry,look));
                    coronas++;
                }
                if(look.JetLengthRs>0){
                    // ジェット: ブラックホールと同じ位置・向きの別の Logical Transform（半径 = ジェットの長さの球）。
                    L.Transform jet=Root(world,entry.Id+" Jet",placement.Center,CosmicMath.Rotation(placement.Rotation));
                    L.Scalar jetScale=CosmicMath.Number(entry.RadiusMeters*look.JetLengthRs*2);
                    jet.LocalScale=new L.Vector3(jetScale,jetScale,jetScale);jet.SyncUnityTransform();
                    Renderer(jet.gameObject,sphere,JetMaterial(i,entry,look));
                    jets++;
                }
            }
            L.Transform cameraPose=Root(world,"Main Camera",L.Vector3.Zero,L.Quaternion.Identity);
            Camera camera=ConfigureCamera(cameraPose.gameObject);
            // VG の描画 Feature を、カメラの Renderer に足す（月の地形を描く）。
            var pcRenderer=AssetDatabase.LoadAssetAtPath<UniversalRendererData>(PcRendererPath);
            if(pcRenderer!=null){global::VirtualizedGeometry.Editor.VirtualGeometryRendererSetup.EnsureFeature(pcRenderer);}
            // 保存する初期姿勢は再生位置 0（先頭の段）。
            var state=new CosmicShotState(CosmicCatalog.Count);
            CosmicShot.Evaluate(layout,0,state);
            cameraPose.LocalPosition=state.CameraPosition;cameraPose.LocalRotation=CosmicMath.Rotation(state.CameraRotation);cameraPose.SyncUnityTransform();
            // 月は近づく区間（CosmicMoonApproach）で Director が動かす Transform。保存する位置も、Director の Apply と同じ開始位置の月の位置にする
            // （Director の Edit Mode のプレビューが保存より先に走ったかで、並びの位置と開始位置のどちらかになるのを避ける）。
            if(moonTerrainPose!=null&&state.HasBalls){moonTerrainPose.LocalPosition=state.MoonPosition;moonTerrainPose.SyncUnityTransform();}
            // 保存する画角と論理 near も先頭の段のもの（Edit Mode の見た目。Play では Director が毎フレーム書く）。
            camera.fieldOfView=(float)state.VerticalFovDegrees;
            camera.GetComponent<RadialCamera>().nearClip=CosmicMath.Number(state.LogicalNear);
            GameObject directorObject=RootObject(scene,"CosmicScale Director");
            var director=directorObject.GetComponent<CosmicScaleDirector>();if(director==null){director=directorObject.AddComponent<CosmicScaleDirector>();}
            director.Configure(cameraPose,camera);
            director.ConfigureBalls(golfPose,soccerPose,moonTerrainPose);EditorUtility.SetDirty(director);
            CosmicScaleTimelineAuthoring.BindScale(director);
            var acceptance=directorObject.GetComponent<CosmicScalePlayerAcceptance>();if(acceptance==null){acceptance=directorObject.AddComponent<CosmicScalePlayerAcceptance>();}
            acceptance.Configure(director);EditorUtility.SetDirty(acceptance);
            ConfigureHud(scene,director);
            ConfigurePostProcess(scene,director);
            ConfigureMusic(scene,director);
            ConfigureMoonSun(scene);
            ConfigureNarration(scene,director);
            GameObject observer=ConfigureObserver(scene,camera.GetComponent<RadialCamera>());
            director.ConfigureObserver(observer);
            ConfigureObserverView(directorObject,director,observer);
            ComputeShader volumeBake=Load<ComputeShader>(VolumeBakePath);
            director.ConfigureVolumeBake(volumeBake);EditorUtility.SetDirty(director);
            // 木星・海王星の NASA の画像（Windows のビルドだけが使う。WebGPU のビルドは CosmicScalePlayerBuilder が参照を外す）。
            director.ConfigureGasGiantMaps(CosmicGasGiantMapBuilder.EnsureAssets());EditorUtility.SetDirty(director);
            CosmicVolumeAtlas.EnsureBaked(volumeBake);
            int swept=Sweep(world);
            RenderSettings.fog=false;RenderSettings.ambientMode=AmbientMode.Flat;RenderSettings.ambientLight=Color.black;
            RenderSettings.skybox=SkyMaterial();RenderSettings.sun=null;
            // Edit モードの見た目（global）を再生位置 0 で入れておきます。
            CosmicScaleDirector.WriteGlobals(state,0,new Vector4[CosmicScaleDirector.MaxBodies]);
            return FormattableString.Invariant($"entries={CosmicCatalog.Count}; coronas={coronas}; jets={jets}; starFields={starFields}; sphere={SphereLongitudeSegments}x{SphereLatitudeSegments} vertices={sphere.vertexCount}; swept={swept}");
        }

        private static CosmicShaderKind ShaderKind(this CosmicEntry entry)=>CosmicScaleLooks.ShaderOf(entry);

        /// <summary>天体の材質のシェーダー。手書きのシェーダー（Shaders/Graphs/ に Graph 版の月・地球があるが、Play 中の実シーンでの描画を確かめられていないため使わない）。</summary>
        // 地球とガス惑星は Shader Graph（利用者に使い方を示す見本）。月の球は Play 中パッチで隠れる（パッチは手書き）ので手書きのまま。
        private static string BodyShaderPath(CosmicEntry entry,CosmicLook look)=>entry.Id=="Earth"?EarthGraphShaderPath:look.Shader==CosmicShaderKind.GasGiant?GasGiantGraphShaderPath:ShaderPath(look.Shader);
        public static readonly string GasGiantGraphShaderPath=ShaderFolder+"/Graphs/CosmicGasGiant.shadergraph";
        public static readonly string MoonGraphShaderPath=ShaderFolder+"/Graphs/CosmicMoon.shadergraph";
        public static readonly string EarthGraphShaderPath=ShaderFolder+"/Graphs/CosmicEarth.shadergraph";
        private static Material BodyMaterial(int index,CosmicEntry entry,CosmicLook look)=>BodyMaterial(index,entry,look,"",BodyShaderPath(entry,look));

        /// <summary>天体の材質（suffix と shader を変えると、同じ値で別のシェーダーの材質。分割した地面のパッチ用）。</summary>
        private static Material BodyMaterial(int index,CosmicEntry entry,CosmicLook look,string suffix,string shaderPath){
            Material material=ShaderMaterial(Folder+"/Materials/"+entry.Id+suffix+".mat",entry.Id+suffix,shaderPath);
            Apply(material,index,look.Kind,look.Seed,look.P0,look.P1,look.P2,look.P3);
            // 体積は起動時に焼く3次元密度のスラブの番号（CosmicVolumeAtlas）。
            if(look.Shader==CosmicShaderKind.Volume){Vector4 body=material.GetVector("_CosmicBody");body.w=CosmicVolumeAtlas.CodeOf(entry.Id);material.SetVector("_CosmicBody",body);}
            Texture2D baseMap=look.UsesMoonMap?Load<Texture2D>(MoonTexturePath):look.UsesEarthMaps?Load<Texture2D>(EarthDayPath):null;
            if(look.Mesh==CosmicMeshKind.GolfBall&&s_GolfBallMaps.color!=null){baseMap=s_GolfBallMaps.color;}
            material.SetTexture("_BaseMap",baseMap);
            if(look.Shader==CosmicShaderKind.Micro){material.SetTexture("_BumpMap",look.Mesh==CosmicMeshKind.GolfBall?s_GolfBallMaps.normal:null);}
            if(look.Shader==CosmicShaderKind.Planet){
                material.SetTexture("_NightMap",look.UsesEarthMaps?Load<Texture2D>(EarthNightPath):null);
                material.SetTexture("_CloudMap",look.UsesEarthMaps?Load<Texture2D>(EarthCloudsPath):null);
                material.SetTexture("_LandMask",look.UsesEarthMaps?Load<Texture2D>(EarthLandMaskPath):null);
            }
            material.renderQueue=look.RenderQueue>0?look.RenderQueue:-1;
            EditorUtility.SetDirty(material);
            return material;
        }

        private static Material MarksMaterial(int index,CosmicEntry entry,CosmicLook look){
            Material material=ShaderMaterial(Folder+"/Materials/"+entry.Id+"Marks.mat",entry.Id+"Marks",ShaderPath(CosmicShaderKind.Marks));
            Apply(material,index,0,look.Seed,look.MarksP0,look.MarksP1,Vector4.zero,Vector4.zero);
            material.SetFloat("_MarksZTest",(float)(look.MarksOnTop?UnityEngine.Rendering.CompareFunction.Always:UnityEngine.Rendering.CompareFunction.LessEqual));
            EditorUtility.SetDirty(material);
            return material;
        }

        /// <summary>星雲の星の材質: 本体と同じ段の番号・スラブの番号、明るさは星雲の体積と同じ（_CosmicP0.w × _CosmicP1.w）、本体の直後に描きます。</summary>
        private static Material NebulaStarsMaterial(int index,CosmicEntry entry,CosmicLook look){
            Material material=ShaderMaterial(Folder+"/Materials/"+entry.Id+"Stars.mat",entry.Id+"Stars",NebulaStarsShaderPath);
            Apply(material,index,0,look.Seed,new Vector4(0,0,0,look.P0.w*look.P1.w),Vector4.zero,new Vector4(NebulaStarMinRadius,NebulaStarMaxRadius,0,0),Vector4.zero);
            Vector4 body=material.GetVector("_CosmicBody");body.w=CosmicVolumeAtlas.CodeOf(entry.Id);material.SetVector("_CosmicBody",body);
            material.renderQueue=look.RenderQueue+1;
            EditorUtility.SetDirty(material);
            return material;
        }

        /// <summary>
        /// 土星の環の材質: P0 = (見た目の広がり, 環の内縁, A 環の外縁, 明るさ)、P1 = 光源の向き（物体空間、主光源 CosmicScaleDirector.KeyLightDirection を
        /// 環の向きの逆で戻したもの）、P2.x = 物体空間の単位の長さ（m、殻の直径）。
        /// </summary>
        private static Material RingMaterial(int index,CosmicEntry entry,CosmicLook look,double scaleMeters,Quaternion rotation){
            Material material=ShaderMaterial(Folder+"/Materials/"+entry.Id+"Ring.mat",entry.Id+"Ring",RingShaderPath);
            Vector3 light=(Quaternion.Inverse(rotation)*CosmicScaleDirector.KeyLightDirection).normalized;
            Apply(material,index,0,look.Seed,new Vector4((float)entry.Extent,(float)entry.RingInnerRadii,(float)entry.RingOuterRadii,RingBrightness),
                new Vector4(light.x,light.y,light.z,0),new Vector4((float)scaleMeters,0,0,0),Vector4.zero);
            material.renderQueue=RingRenderQueue;
            EditorUtility.SetDirty(material);
            return material;
        }

        /// <summary>遠景の帯の材質: 殻と同じ式を、直径 1（見た目の広がり 1）の座標で使います（P0.x = 1）。</summary>
        private static Material RingFarMaterial(int index,CosmicEntry entry,CosmicLook look,double scaleMeters,Quaternion rotation){
            Material material=ShaderMaterial(Folder+"/Materials/"+entry.Id+"RingFar.mat",entry.Id+"RingFar",RingFarShaderPath);
            Vector3 light=(Quaternion.Inverse(rotation)*CosmicScaleDirector.KeyLightDirection).normalized;
            Apply(material,index,0,look.Seed,new Vector4(1f,(float)entry.RingInnerRadii,(float)entry.RingOuterRadii,RingBrightness),
                new Vector4(light.x,light.y,light.z,0),new Vector4((float)scaleMeters,0,0,0),new Vector4(entry.RingProfile,0,0,0));
            material.renderQueue=RingRenderQueue;
            EditorUtility.SetDirty(material);
            return material;
        }

        private static Material CoronaMaterial(int index,CosmicEntry entry,CosmicLook look){
            Material material=ShaderMaterial(Folder+"/Materials/"+entry.Id+"Corona.mat",entry.Id+"Corona",CoronaShaderPath);
            Apply(material,index,0,look.Seed,look.CoronaP0,look.CoronaP1,look.CoronaP2,look.CoronaP3);
            material.renderQueue=look.CoronaRenderQueue;
            EditorUtility.SetDirty(material);
            return material;
        }

        private static Material JetMaterial(int index,CosmicEntry entry,CosmicLook look){
            Material material=ShaderMaterial(Folder+"/Materials/"+entry.Id+"Jet.mat",entry.Id+"Jet",ShaderPath(CosmicShaderKind.BlackHole));
            Apply(material,index,2,look.Seed,look.JetP0,look.JetP1,look.JetP2,look.JetP3);
            material.renderQueue=look.JetRenderQueue;
            EditorUtility.SetDirty(material);
            return material;
        }

        private static void Apply(Material material,int index,float kind,float seed,Vector4 p0,Vector4 p1,Vector4 p2,Vector4 p3){
            material.SetColor("_BaseColor",Color.white);
            material.SetVector("_CosmicBody",new Vector4(index,kind,seed,0));
            material.SetVector("_CosmicP0",p0);material.SetVector("_CosmicP1",p1);material.SetVector("_CosmicP2",p2);material.SetVector("_CosmicP3",p3);
        }

        private static Material SkyMaterial(){
            Material material=ShaderMaterial(SkyMaterialPath,"CosmicSky",SkyShaderPath);
            material.SetFloat("_Exposure",1);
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

        /// <summary>球のメッシュを描く MeshRenderer・MeshFilter を外します（VG の地形に切り替えた天体に、描かない Renderer を残さない）。</summary>
        private static void RemoveSphereRenderer(GameObject target){
            var renderer=target.GetComponent<MeshRenderer>();if(renderer!=null){UnityEngine.Object.DestroyImmediate(renderer);}
            var filter=target.GetComponent<MeshFilter>();if(filter!=null){UnityEngine.Object.DestroyImmediate(filter);}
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
            camera.clearFlags=CameraClearFlags.Skybox;camera.orthographic=false;camera.fieldOfView=(float)CosmicShot.VerticalFovDegrees;camera.nearClipPlane=(float)CosmicShot.CameraNear;camera.farClipPlane=1000;
            var data=g.GetComponent<UniversalAdditionalCameraData>();if(data==null){data=g.AddComponent<UniversalAdditionalCameraData>();}
            data.SetRenderer(0);data.renderPostProcessing=true;data.antialiasing=AntialiasingMode.SubpixelMorphologicalAntiAliasing;
            // ブラックホールのレンズは星空だけを曲げ、空の画素を深度テクスチャで見分けるので、このカメラだけ深度テクスチャを有効にします
            // （URP 資産には触れません。不透明テクスチャは使いません）。
            data.requiresColorOption=CameraOverrideOption.UsePipelineSettings;data.requiresDepthOption=CameraOverrideOption.On;
            RadialCamera radial=g.GetComponent<RadialCamera>();if(radial==null){radial=g.AddComponent<RadialCamera>();}
            // 保存時に有効にしておく（標準状態の形に揃えて無効で保存すると、描画方式が標準の記録では有効に戻らず、遠方が Camera の far で切られて描かれない）。
            radial.enabled=true;
            // 写像は製品の Smooth Log（S = 1）。論理 near 3cm（M = 10、曲がり始めは約 0.1 m）。far は上限（観測可能な宇宙の外から見るため）。
            radial.nearClip=L.ScalarField.FromString("0.03");radial.farClip=L.Scalar.MaxValue;
            if(g.GetComponent<AudioListener>()==null){g.AddComponent<AudioListener>();}
            EditorUtility.SetDirty(camera);EditorUtility.SetDirty(data);EditorUtility.SetDirty(radial);
            return camera;
        }

        private static void ConfigureHud(Scene scene,CosmicScaleDirector director){
            GameObject g=RootObject(scene,"CosmicScale HUD");
            var document=g.GetComponent<UIDocument>();if(document==null){document=g.AddComponent<UIDocument>();}
            PanelSettings panel=AssetDatabase.LoadAssetAtPath<PanelSettings>(PanelPath);
            if(panel==null){
                panel=ScriptableObject.CreateInstance<PanelSettings>();panel.name="CosmicScalePanel";
                panel.scaleMode=PanelScaleMode.ScaleWithScreenSize;panel.referenceResolution=new Vector2Int(1920,1080);panel.screenMatchMode=PanelScreenMatchMode.MatchWidthOrHeight;panel.match=1;
                AssetDatabase.CreateAsset(panel,PanelPath);
            }
            document.panelSettings=panel;
            var hud=g.GetComponent<CosmicScaleHud>();if(hud==null){hud=g.AddComponent<CosmicScaleHud>();}
            hud.Configure(director);EditorUtility.SetDirty(hud);EditorUtility.SetDirty(document);
        }

        /// <summary>
        /// 俯瞰（画面の下半分）: 製品の RadialObserverRig（Prefab のインスタンス）。Radial で圧縮した世界（対数で縮めた奥行き）を描くための
        /// 登録に使い、カメラの置き方は ConfigureObserverView のデモの Cinemachine カメラで決めます（Rig の Layout・Corner・Area の rect は
        /// CosmicObserverView が下半分へ上書きする）。枠の Camera にはブラックホールのレンズが空の画素を見分ける深度テクスチャを有効にします。
        /// </summary>
        private static GameObject ConfigureObserver(Scene scene,RadialCamera source){
            GameObject prefab=Load<GameObject>(ObserverPrefabPath);
            GameObject rigObject=null;
            foreach(GameObject root in scene.GetRootGameObjects()){
                var role=root.GetComponent<CosmicScaleGeneratedRole>();
                if(role!=null&&role.Id==ObserverRole){rigObject=root;break;}
            }
            if(rigObject==null){
                rigObject=(GameObject)PrefabUtility.InstantiatePrefab(prefab,scene);
                rigObject.name=ObserverRole;
                rigObject.AddComponent<CosmicScaleGeneratedRole>().Configure(ObserverRole);
            }
            var rig=rigObject.GetComponent<RadialObserverRig>();
            if(rig==null){throw new InvalidOperationException("RadialObserverRig がありません: "+ObserverPrefabPath);}
            var serialized=new SerializedObject(rig);
            serialized.FindProperty("m_Source").objectReferenceValue=source;
            serialized.FindProperty("m_Layout").intValue=(int)ObserverLayoutPreset.OrbitWipe;
            serialized.FindProperty("m_Corner").intValue=(int)ObserverCorner.BottomRight;
            serialized.FindProperty("m_OrbitWipeArea").floatValue=ObserverWipeArea;
            // Play していないときも Game View を上下 2 分割で表示します（2026-10-06 のユーザーの指示。CosmicEditModeAnimation）。
            serialized.FindProperty("m_RunInEditMode").boolValue=true;
            serialized.ApplyModifiedPropertiesWithoutUndo();
            // 背景は主画面と同じ星空（単色だと、レンズで曲げた星空だけが円盤として浮いて見える）、色はポスト処理（ACES・露出）で主画面に揃えます。
            foreach(UniversalAdditionalCameraData data in rigObject.GetComponentsInChildren<UniversalAdditionalCameraData>(true)){
                data.requiresDepthOption=CameraOverrideOption.On;data.renderPostProcessing=true;EditorUtility.SetDirty(data);
                Camera slotCamera=data.GetComponent<Camera>();
                if(slotCamera!=null){
                    slotCamera.clearFlags=CameraClearFlags.Skybox;
                    // 以前は降着円盤の粒子（主カメラ相対の代理）をワイプから外していました。今は全てのレイヤーを映します。
                    slotCamera.cullingMask=~0;
                    // 物理カメラのレンズシフトは Radial の描画が投影を作り直すため効かない（HUD の投影とずれる）ので、使いません。
                    slotCamera.usePhysicalProperties=false;slotCamera.lensShift=Vector2.zero;
                    EditorUtility.SetDirty(slotCamera);
                }
            }
            rigObject.SetActive(true);
            return rigObject;
        }

        /// <summary>
        /// 俯瞰の見せ方（CosmicObserverView、director と同じ物体）と、俯瞰の Cinemachine カメラ（Rig の子 "Cosmic Overview Camera"）。
        /// Cinemachine の使い方の例として、標準の部品だけで組みます。
        /// ・CinemachineCamera: 出力チャンネルは Rig の周回枠と同じ（RadialObserverChannelGuard.ChannelForSlot(0)）、優先度は周回枠の VCam
        ///   （優先度なし）より高くし、枠の Brain がこちらを拾うようにします。Follow = "Overview Follow"（主カメラの位置 = Rig の原点。
        ///   向きは主カメラの下の向きから前へ傾けた向き。CosmicObserverView が毎フレーム置く）。LookAt は使いません。
        /// ・Position Control: CinemachineFollow（World Space、FollowOffset = 主カメラの上の向き × 高さ。CosmicObserverView が毎フレーム書く）。
        /// ・Rotation Control: CinemachineRotateWithFollowTarget（Follow の目標の向き）。
        /// </summary>
        private static void ConfigureObserverView(GameObject directorObject,CosmicScaleDirector director,GameObject observer){
            var view=directorObject.GetComponent<CosmicObserverView>();if(view==null){view=directorObject.AddComponent<CosmicObserverView>();}
            Material material=ShaderMaterial(ObserverModelMaterialPath,"CosmicObserverModel",ObserverModelShaderPath);
            EditorUtility.SetDirty(material);
            Transform followTarget=PlainChild(observer.transform,"Overview Follow");
            Transform cameraObject=PlainChild(observer.transform,"Cosmic Overview Camera");
            var camera=cameraObject.GetComponent<CinemachineCamera>();if(camera==null){camera=cameraObject.gameObject.AddComponent<CinemachineCamera>();}
            camera.OutputChannel=RadialObserverChannelGuard.ChannelForSlot(0);
            camera.Priority=OverviewPriority;
            camera.Follow=followTarget;camera.LookAt=null;
            // 以前の注視点の目標（LookAt）と、それを向く CinemachineRotationComposer は使わないので外します。
            Transform oldLookTarget=FindOwned(observer.transform,"Overview Target");
            if(oldLookTarget!=null){UnityEngine.Object.DestroyImmediate(oldLookTarget.gameObject);}
            var oldComposer=cameraObject.GetComponent<CinemachineRotationComposer>();
            if(oldComposer!=null){UnityEngine.Object.DestroyImmediate(oldComposer);}
            LensSettings lens=camera.Lens;lens.FieldOfView=OverviewFieldOfView;lens.NearClipPlane=0.1f;lens.FarClipPlane=20000f;
            lens.PhysicalProperties.LensShift=Vector2.zero;camera.Lens=lens;
            var follow=cameraObject.GetComponent<CinemachineFollow>();if(follow==null){follow=cameraObject.gameObject.AddComponent<CinemachineFollow>();}
            follow.TrackerSettings.BindingMode=Unity.Cinemachine.TargetTracking.BindingMode.WorldSpace;
            follow.TrackerSettings.PositionDamping=Vector3.zero;
            follow.FollowOffset=new Vector3(0,1000,0);
            var rotate=cameraObject.GetComponent<CinemachineRotateWithFollowTarget>();if(rotate==null){rotate=cameraObject.gameObject.AddComponent<CinemachineRotateWithFollowTarget>();}
            rotate.Damping=0;
            EditorUtility.SetDirty(camera);EditorUtility.SetDirty(follow);EditorUtility.SetDirty(rotate);
            // 周回枠（index 0）の Camera の画角も同じ値で保存します（実行中は Brain がこの CinemachineCamera の値で上書きするが、
            // 保存した Scene に以前の画角が残り、Edit Mode と Scene の差分が紛らわしかった）。
            foreach(RadialObserverSlot slot in observer.GetComponentsInChildren<RadialObserverSlot>(true)){
                if(slot.Index==0&&slot.Camera!=null&&!Mathf.Approximately(slot.Camera.fieldOfView,OverviewFieldOfView)){
                    slot.Camera.fieldOfView=OverviewFieldOfView;EditorUtility.SetDirty(slot.Camera);
                }
            }
            view.Configure(director,observer.GetComponent<RadialObserverRig>(),material,camera,follow,followTarget);
            EditorUtility.SetDirty(view);
        }

        /// <summary>俯瞰の CinemachineCamera の優先度（Rig の周回枠の VCam は優先度なし）と縦の視野の既定値（度、<see cref="CosmicObserverView.DefaultFieldOfView"/>。
        /// Play 中は CosmicObserverView が HUD で選んだ値を毎フレーム書く）。</summary>
        public const int OverviewPriority=10;
        public const float OverviewFieldOfView=CosmicObserverView.DefaultFieldOfView;

        /// <summary>Logical Transform を持たない生成子（Rig の中の Cinemachine のカメラと目標）。</summary>
        private static Transform PlainChild(Transform parent,string id){
            Transform child=FindOwned(parent,id);
            if(child!=null){return child;}
            var g=new GameObject(id);g.transform.SetParent(parent,false);g.AddComponent<CosmicScaleGeneratedRole>().Configure(id);
            return g.transform;
        }


        [Serializable]private sealed class VoiceScriptFile{public List<VoiceScriptCue> cues=new List<VoiceScriptCue>();}
        [Serializable]private sealed class VoiceScriptCue{public string id,stage;public float p;}

        /// <summary>
        /// ナレーション（VOICEVOX）。台本の台詞ごとに、声の Ogg（<see cref="VoiceFolder"/>/id.ogg）を段と位置 p に結び付ける。声が無い台詞は付けない
        /// （声は生成物。無いときは警告して、ナレーションの無い Scene になる）。
        /// </summary>
        private static void ConfigureNarration(Scene scene,CosmicScaleDirector director){
            if(!File.Exists(VoiceScriptPath)){Debug.LogWarning("[CosmicScale] ナレーションの台本がありません: "+VoiceScriptPath);return;}
            VoiceScriptFile script=JsonUtility.FromJson<VoiceScriptFile>(File.ReadAllText(VoiceScriptPath));
            var cues=new List<CosmicScaleNarration.Cue>();int missing=0;
            foreach(VoiceScriptCue cue in script.cues){
                var clip=AssetDatabase.LoadAssetAtPath<AudioClip>(VoiceFolder+"/"+cue.id+".ogg");
                if(clip==null){missing++;continue;}
                if(CosmicCatalog.IndexOf(cue.stage)<0){throw new InvalidOperationException("ナレーションの段が梯子にありません: "+cue.stage);}
                cues.Add(new CosmicScaleNarration.Cue{id=cue.id,stage=cue.stage,p=cue.p,clip=clip});
            }
            if(missing>0){Debug.LogWarning("[CosmicScale] 声の無い台詞があります（"+missing+" 件）。Tools/Generate-CosmicScaleVoice.py で生成してください。");}
            GameObject g=RootObject(scene,"CosmicScale Narration");
            var source=g.GetComponent<AudioSource>();if(source==null){source=g.AddComponent<AudioSource>();}
            source.playOnAwake=false;source.loop=false;source.spatialBlend=0;
            var narration=g.GetComponent<CosmicScaleNarration>();if(narration==null){narration=g.AddComponent<CosmicScaleNarration>();}
            narration.Configure(director,cues.ToArray());
            EditorUtility.SetDirty(narration);EditorUtility.SetDirty(source);
        }

        /// <summary>月の光の強さと色（デモ共通の月のシェーダー LunarTerrainVG を URP の主光源で照らす。Moon デモと同じ共通の値）。</summary>
        public const float MoonSunIntensity=Omni.Moon.Editor.MoonPrefabBuilder.SunIntensity;
        public static readonly Color MoonSunColor=Omni.Moon.Editor.MoonPrefabBuilder.SunColor;

        /// <summary>
        /// デモ共通の月を照らす URP の平行光源（Lunar Key Light。試験が「Moon」で始まる名前を月とみなすので、その名前を避ける）。向きは CosmicScale の主光源へ毎フレーム合わせる（<see cref="CosmicKeyLightSync"/>）。
        /// CosmicScale のほかの天体のシェーダーは URP の光を使わないので、この光で見た目は変わらない。影は使わない（天文の距離で影の範囲が合わないため）。
        /// </summary>
        private static void ConfigureMoonSun(Scene scene){
            GameObject sunObject=RootObject(scene,"Lunar Key Light");
            var light=sunObject.GetComponent<Light>();if(light==null){light=sunObject.AddComponent<Light>();}
            light.type=LightType.Directional;light.intensity=MoonSunIntensity;light.color=MoonSunColor;light.shadows=LightShadows.None;
            if(sunObject.GetComponent<CosmicKeyLightSync>()==null){sunObject.AddComponent<CosmicKeyLightSync>();}
            sunObject.transform.rotation=Quaternion.LookRotation(-CosmicScaleDirector.KeyLightDirection,Vector3.up);
            EditorUtility.SetDirty(light);
        }

        private static void ConfigureMusic(Scene scene,CosmicScaleDirector director){
            // 長い曲なので圧縮したままメモリに置きます（展開すると約 29 MB）。
            var importer=AssetImporter.GetAtPath(MusicPath) as AudioImporter;
            if(importer!=null){
                AudioImporterSampleSettings settings=importer.defaultSampleSettings;
                if(settings.loadType!=AudioClipLoadType.CompressedInMemory||importer.forceToMono){
                    settings.loadType=AudioClipLoadType.CompressedInMemory;importer.defaultSampleSettings=settings;importer.forceToMono=false;importer.SaveAndReimport();
                }
            }
            GameObject g=RootObject(scene,"CosmicScale Music");
            var source=g.GetComponent<AudioSource>();if(source==null){source=g.AddComponent<AudioSource>();}
            source.playOnAwake=false;source.loop=true;source.spatialBlend=0;
            var music=g.GetComponent<CosmicScaleMusic>();if(music==null){music=g.AddComponent<CosmicScaleMusic>();}
            music.Configure(director,Load<AudioClip>(MusicPath));
            EditorUtility.SetDirty(music);EditorUtility.SetDirty(source);
        }

        /// <summary>Main Camera のポストエフェクト: ACES、Bloom（しきい値 1、強度 0.4）、弱い Vignette、露出（CosmicExposure が u から設定）。</summary>
        private static void ConfigurePostProcess(Scene scene,CosmicScaleDirector director){
            VolumeProfile profile=AssetDatabase.LoadAssetAtPath<VolumeProfile>(PostProcessPath);
            if(profile==null){profile=ScriptableObject.CreateInstance<VolumeProfile>();AssetDatabase.CreateAsset(profile,PostProcessPath);}
            ProfileComponent<Tonemapping>(profile).mode.Override(TonemappingMode.ACES);
            var bloom=ProfileComponent<Bloom>(profile);bloom.threshold.Override(1);bloom.intensity.Override(0.4f);bloom.scatter.Override(0.7f);
            var vignette=ProfileComponent<Vignette>(profile);vignette.intensity.Override(0.18f);vignette.smoothness.Override(0.4f);
            ProfileComponent<ColorAdjustments>(profile).postExposure.Override(0.5f);
            EditorUtility.SetDirty(profile);
            GameObject g=RootObject(scene,"Post Process");
            var volume=g.GetComponent<Volume>();if(volume==null){volume=g.AddComponent<Volume>();}
            volume.isGlobal=true;volume.priority=0;volume.weight=1;volume.sharedProfile=profile;
            var exposure=g.GetComponent<CosmicExposure>();if(exposure==null){exposure=g.AddComponent<CosmicExposure>();}
            exposure.Configure(director,volume);
            EditorUtility.SetDirty(volume);EditorUtility.SetDirty(exposure);
        }

        private static T ProfileComponent<T>(VolumeProfile profile) where T:VolumeComponent{
            if(profile.TryGet(out T component)){return component;}
            component=profile.Add<T>(false);component.name=typeof(T).Name;
            AssetDatabase.AddObjectToAsset(component,profile);
            return component;
        }

        internal static T Load<T>(string path) where T:UnityEngine.Object{
            T asset=AssetDatabase.LoadAssetAtPath<T>(path);
            if(asset==null){throw new FileNotFoundException("CosmicScale の資産がありません。",path);}
            return asset;
        }

        private static GameObject RootObject(Scene scene,string id){
            foreach(GameObject root in scene.GetRootGameObjects()){
                var role=root.GetComponent<CosmicScaleGeneratedRole>();
                if(role!=null&&role.Id==id){return root;}
            }
            foreach(GameObject root in scene.GetRootGameObjects()){if(root.name==id){throw new InvalidOperationException("生成役割名と未所有オブジェクトが競合しています: "+id);}}
            var created=new GameObject(id);SceneManager.MoveGameObjectToScene(created,scene);
            created.AddComponent<CosmicScaleGeneratedRole>().Configure(id);
            return created;
        }

        /// <summary>Logical Transform を持つ生成子。Logical Transform は SetParent より先に付けます（祖先の検査ダイアログを出さないため）。</summary>
        private static L.Transform Root(Transform parent,string id,L.Vector3 position,L.Quaternion rotation){
            Transform child=FindOwned(parent,id);GameObject g;
            if(child==null){g=new GameObject(id);g.AddComponent<L.Transform>();g.transform.SetParent(parent,false);g.AddComponent<CosmicScaleGeneratedRole>().Configure(id);}
            else{g=child.gameObject;}
            s_Touched.Add(g.transform);
            var pose=g.GetComponent<L.Transform>();if(pose==null){pose=g.AddComponent<L.Transform>();}
            pose.LocalPosition=position;pose.LocalRotation=rotation;pose.SyncUnityTransform();
            return pose;
        }

        private static Transform FindOwned(Transform parent,string id){
            foreach(Transform child in parent){var role=child.GetComponent<CosmicScaleGeneratedRole>();if(role!=null&&role.Id==id){return child;}}
            if(parent.Find(id)!=null){throw new InvalidOperationException("生成役割名と未所有オブジェクトが競合しています: "+id);}
            return null;
        }

        /// <summary>今回の生成で使われなかった役割 ID 付きの子を再帰的に削除します。ユーザーの子は残します。</summary>
        private static int Sweep(Transform root){
            int removed=0;
            var children=new List<Transform>();foreach(Transform child in root){children.Add(child);}
            foreach(Transform child in children){
                if(child.GetComponent<CosmicScaleGeneratedRole>()==null){continue;}
                if(!s_Touched.Contains(child)){UnityEngine.Object.DestroyImmediate(child.gameObject);removed++;continue;}
                removed+=Sweep(child);
            }
            return removed;
        }

        /// <summary>資産を保存します。既存があれば GUID を保って中身だけ写します（メッシュは GPU バッファも送り直す）。</summary>
        internal static T SaveAsset<T>(T asset,string path) where T:UnityEngine.Object{
            if(!path.StartsWith(Folder+"/",StringComparison.Ordinal)){throw new ArgumentException("CosmicScale フォルダ外へは書き込みません: "+path);}
            T existing=AssetDatabase.LoadAssetAtPath<T>(path);
            if(existing!=null){
                if(asset is Mesh source&&existing is Mesh target){CosmicScaleMeshBuilder.CopyMesh(source,target);}
                else{EditorUtility.CopySerialized(asset,existing);}
                UnityEngine.Object.DestroyImmediate(asset);EditorUtility.SetDirty(existing);return existing;
            }
            AssetDatabase.CreateAsset(asset,path);return asset;
        }
    }
}
