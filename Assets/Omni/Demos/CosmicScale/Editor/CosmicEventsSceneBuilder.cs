using System;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using UnityEngine.UIElements;
using L=Omni.Logical;
using H=Omni.CosmicScale.Editor.CosmicHierarchySceneBuilder;

namespace Omni.CosmicScale.Editor{
    /// <summary>
    /// CosmicEvents.unity（宇宙イベント図鑑）の生成器。場面ごとの根（Logical Transform、どれも原点）に、その場面の天体を CosmicScale の部品
    /// （シェーダーと見た目の値）で作り、進め役（<see cref="CosmicEventStage"/>）を付けます。カメラ・Post Process・ワイプは CosmicHierarchy の生成器と共有します。
    /// 材質は Materials/Events に作ります（CosmicScale の材質は変えない）。何度実行しても同じ結果になります（生成子は役割名で探し、記録に無いものは消す）。
    /// </summary>
    public static class CosmicEventsSceneBuilder{
        public static readonly string Folder=CosmicScaleSceneBuilder.Folder;
        public static readonly string ScenePath=Folder+"/CosmicEvents.unity";
        public static readonly string MaterialFolder=Folder+"/Materials/Events";
        /// <summary>
        /// BGM: OpenGameArt の "Last Journey"（Crocdent、CC0）のループ用素材 Loop1.ogg を、終わりの 20 ms を始めへ重ねて継ぎ目なくしたもの
        /// （2026-10-06 のユーザー指示「ループ可能な別の BGM、クラシック的なやつ」。CosmicHierarchy とは別の曲）。
        /// </summary>
        public static readonly string MusicPath=Folder+"/Audio/last_journey_loop.ogg";

        public static string Build(){
            if(EditorApplication.isPlaying||EditorApplication.isCompiling){throw new InvalidOperationException("Play とコンパイルの終了が必要です。");}
            Scene previous=SceneManager.GetActiveScene();
            Directory.CreateDirectory(MaterialFolder);
            Scene scene=SceneManager.GetSceneByPath(ScenePath);
            bool opened=false;
            if(!scene.IsValid()){
                if(File.Exists(ScenePath)){scene=EditorSceneManager.OpenScene(ScenePath,OpenSceneMode.Additive);}
                else{scene=EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,NewSceneMode.Additive);EditorSceneManager.SaveScene(scene,ScenePath);}
                opened=true;
            }
            if(scene.isDirty){throw new InvalidOperationException("CosmicEvents に未保存の変更があります。保存または破棄してから生成してください。");}
            try{
                SceneManager.SetActiveScene(scene);
                string report=Populate(scene);
                EditorSceneManager.MarkSceneDirty(scene);
                if(!EditorSceneManager.SaveScene(scene)){throw new InvalidOperationException("CosmicEvents の保存に失敗しました。");}
                AssetDatabase.SaveAssets();
                report+="\n"+Omni.Editor.BatchRendering.RadialSceneBrgEditorIntegration.PrepareLoadedSceneSidecarsForAutomation();
                Debug.Log("[CosmicEvents] Scene を生成しました。\n"+report);
                return report;
            }finally{
                if(previous.IsValid()&&previous.isLoaded&&previous!=scene){SceneManager.SetActiveScene(previous);}
                if(opened&&!scene.isDirty&&previous!=scene&&SceneManager.sceneCount>1){EditorSceneManager.CloseScene(scene,true);}
            }
        }

        private static string Populate(Scene scene){
            H.BeginGeneration();
            Mesh sphere=AssetDatabase.LoadAssetAtPath<Mesh>(CosmicScaleSceneBuilder.SphereMeshPath);
            if(sphere==null){throw new InvalidOperationException("球のメッシュがありません（CosmicScale の Scene を先に生成してください）: "+CosmicScaleSceneBuilder.SphereMeshPath);}
            GameObject worldObject=H.RootObject(scene,"LogicalWorld");
            if(worldObject.GetComponent<L.Transform>()==null){worldObject.AddComponent<L.Transform>();}
            Transform world=worldObject.transform;
            var stages=new CosmicEventStage[CosmicEventsScript.Count];
            int objects=0;
            for(int i=0;i<CosmicEventsScript.Count;i++){
                CosmicEventScene script=CosmicEventsScript.Scenes[i];
                L.Transform root=H.Logical(world,"Event "+script.Id,L.Vector3.Zero,L.Quaternion.Identity,1);
                switch(script.Id){
                    case "pulsar":{
                        var stage=Stage<CosmicPulsarStage>(root);
                        objects+=BuildPulsar(root,sphere,stage);
                        stages[i]=stage;break;
                    }
                    case "bbh":{
                        var stage=Stage<CosmicBinaryBlackHoleStage>(root);
                        objects+=BuildBinaryBlackHole(root,sphere,stage);
                        stages[i]=stage;break;
                    }
                    case "m87":{
                        var stage=Stage<CosmicM87Stage>(root);
                        objects+=BuildM87(root,sphere,stage);
                        stages[i]=stage;break;
                    }
                    case "bns":{
                        var stage=Stage<CosmicNeutronStarMergerStage>(root);
                        objects+=BuildNeutronStarMerger(root,sphere,stage);
                        stages[i]=stage;break;
                    }
                    case "nsbh":{
                        var stage=Stage<CosmicNeutronStarBlackHoleStage>(root);
                        objects+=BuildNeutronStarBlackHole(root,sphere,stage);
                        stages[i]=stage;break;
                    }
                    case "magnetar":{
                        var stage=Stage<CosmicMagnetarStage>(root);
                        objects+=BuildMagnetar(root,sphere,stage);
                        stages[i]=stage;break;
                    }
                    case "proxima":{
                        var stage=Stage<CosmicProximaStage>(root);
                        objects+=BuildProxima(root,sphere,stage);
                        stages[i]=stage;break;
                    }
                    case "sun":{
                        var stage=Stage<CosmicSunStormStage>(root);
                        objects+=BuildSunStorm(root,sphere,stage);
                        stages[i]=stage;break;
                    }
                    case "nova":{
                        var stage=Stage<CosmicNovaStage>(root);
                        objects+=BuildNova(root,sphere,stage);
                        stages[i]=stage;break;
                    }
                    case "tde":{
                        var stage=Stage<CosmicTidalDisruptionStage>(root);
                        objects+=BuildTidalDisruption(root,sphere,stage);
                        stages[i]=stage;break;
                    }
                    case "supernova":{
                        var stage=Stage<CosmicSupernovaStage>(root);
                        objects+=BuildSupernova(root,sphere,stage);
                        stages[i]=stage;break;
                    }
                    case "remnant":{
                        var stage=Stage<CosmicRemnantStage>(root);
                        objects+=BuildRemnant(root,sphere,stage);
                        stages[i]=stage;break;
                    }
                    case "starburst":{
                        var stage=Stage<CosmicStarburstStage>(root);
                        objects+=BuildStarburst(root,sphere,stage);
                        stages[i]=stage;break;
                    }
                    case "collision":{
                        var stage=Stage<CosmicGalaxyCollisionStage>(root);
                        objects+=BuildGalaxyCollision(root,sphere,stage);
                        stages[i]=stage;break;
                    }
                    case "lifecycle":{
                        var stage=Stage<CosmicStellarLifecycleStage>(root);
                        objects+=BuildStellarLifecycle(root,sphere,stage);
                        stages[i]=stage;break;
                    }
                    case "oj287":{
                        var stage=Stage<CosmicOj287Stage>(root);
                        objects+=BuildOj287(root,sphere,stage);
                        stages[i]=stage;break;
                    }
                    default:stages[i]=Stage<CosmicEventPlaceholderStage>(root);break;
                }
                root.gameObject.SetActive(i==0);
            }
            L.Transform cameraPose=H.Logical(world,"Main Camera",L.Vector3.Zero,L.Quaternion.Identity,1);
            Camera camera=H.ConfigureCamera(cameraPose.gameObject);
            GameObject directorObject=H.RootObject(scene,"CosmicEvents Director");
            var director=directorObject.GetComponent<CosmicEventsDirector>();if(director==null){director=directorObject.AddComponent<CosmicEventsDirector>();}
            director.Configure(cameraPose,camera,stages);
            ComputeShader volumeBake=CosmicScaleSceneBuilder.Load<ComputeShader>(CosmicScaleSceneBuilder.VolumeBakePath);
            director.ConfigureVolumeBake(volumeBake);
            CosmicVolumeAtlas.EnsureBaked(volumeBake);
            ConfigureHud(scene,director);
            Volume volume=H.ConfigurePostProcess(scene);
            GameObject observer=H.ConfigureObserver(scene,camera.GetComponent<RadialCamera>());
            director.ConfigurePresentation(volume,ConfigureMusic(scene),Source(scene,"CosmicEvents Effects"),Source(scene,"CosmicEvents Loop"),observer);
            CosmicScaleTimelineAuthoring.BindEvents(director);
            EditorUtility.SetDirty(director);
            int swept=H.Sweep(world);
            RenderSettings.fog=false;RenderSettings.ambientMode=AmbientMode.Flat;RenderSettings.ambientLight=Color.black;
            Material sky=H.ShaderMaterial(MaterialFolder+"/Sky.mat","EventsSky",CosmicScaleSceneBuilder.SkyShaderPath);
            sky.SetFloat("_Exposure",1);EditorUtility.SetDirty(sky);
            RenderSettings.skybox=sky;RenderSettings.sun=null;
            // 保存する姿勢は開始位置（Edit Mode の見た目。Play では Director が毎フレーム書く）。
            director.Apply();
            return FormattableString.Invariant($"scenes={CosmicEventsScript.Count}; objects={objects}; swept={swept}");
        }

        private static T Stage<T>(L.Transform root) where T:CosmicEventStage{
            foreach(CosmicEventStage other in root.GetComponents<CosmicEventStage>()){if(!(other is T)){UnityEngine.Object.DestroyImmediate(other);}}
            T stage=root.GetComponent<T>();if(stage==null){stage=root.gameObject.AddComponent<T>();}
            EditorUtility.SetDirty(stage);
            return stage;
        }

        /// <summary>
        /// パルサーの場面: かに星雲の体積（CosmicScale のかに星雲の見た目、自前の時間では動かさない）と、その中心の中性子星（CosmicScale の中性子星の見た目を
        /// 半径 10 km に縮め、磁軸の傾きと表示上の周期を <see cref="CosmicPulsarStage"/> に合わせる）と灯台のビーム。
        /// </summary>
        private static int BuildPulsar(L.Transform root,Mesh sphere,CosmicPulsarStage stage){
            CosmicEntry nebula=CosmicCatalog.Find("Crab");
            CosmicLook nebulaLook=CosmicScaleLooks.For(nebula);
            nebulaLook.P2.w=0;
            Material nebulaMaterial=Body("PulsarCrab",1,CosmicShaderKind.Volume,nebulaLook,CosmicVolumeAtlas.CodeOf(nebula.Id));
            L.Transform nebulaPose=H.Logical(root.transform,"Crab Nebula",L.Vector3.Zero,L.Quaternion.Identity,nebula.DiameterMeters*nebula.Extent);
            H.Renderer(nebulaPose.gameObject,sphere,nebulaMaterial);
            stage.Configure(1,nebula.DiameterMeters*nebula.Extent*0.5);EditorUtility.SetDirty(stage);
            CosmicEntry star=CosmicCatalog.Find("PSRJ0740");
            CosmicLook starLook=CosmicScaleLooks.For(star);
            // CosmicScale の中性子星の見た目（CosmicScaleLooks.NeutronStar、9f808880 の閃光・扁平・磁力線）を、かに星雲のパルサー（1.4 太陽質量・半径 10 km・
            // 周期 33.7 ms）の値で入れ直します。単位の Rs・Rs ÷ R・見かけの半径・扁平率はこの星の質量と半径から求めます（J0740 の値のままだと Rs ÷ R が 0.50、
            // 扁平率が 1.7% になる。かに星雲のパルサーは 0.41・約 0.01%）。磁軸の傾きと表示上の周期は進め役（Events のカメラの仰角）に合わせます。
            double rs=CosmicCatalog.SchwarzschildRadiusMeters(CrabPulsarMassSolar);
            float surface=(float)(CrabPulsarRadius/rs);
            float apparent=(float)(1/Math.Sqrt(1-rs/CrabPulsarRadius));
            starLook.P0.x=(float)star.Extent*CosmicScaleLooks.BlackHoleLensScale*surface;starLook.P0.y=surface;
            starLook.P1.w=CosmicPulsarStage.DisplayPeriod;starLook.P2.x=CosmicPulsarStage.MagneticTilt;
            starLook.P3.x=(float)CrabPulsarOblateness();
            starLook.JetP2.w=apparent;
            starLook.JetP3=new Vector4(CosmicPulsarStage.MagneticTilt,(float)(rs/CrabPulsarRadius),CosmicPulsarStage.DisplayPeriod,starLook.JetP3.w);
            starLook.MarksP0=new Vector4(starLook.MarksP0.x,CosmicPulsarStage.DisplayPeriod,CosmicPulsarStage.MagneticTilt,apparent);
            // 形はシェーダーが星の半径を単位に描くので、全体の倍率だけを変えます。
            double factor=CrabPulsarRadius/star.RadiusMeters;
            Material starMaterial=Body("PulsarStar",2,CosmicShaderKind.BlackHole,starLook,0);
            L.Transform starPose=H.Logical(root.transform,"Pulsar",L.Vector3.Zero,L.Quaternion.Identity,star.DiameterMeters*star.Extent*CosmicScaleLooks.BlackHoleLensScale*factor);
            H.Renderer(starPose.gameObject,sphere,starMaterial);
            // 磁力線（CosmicMicroMarks の種類 4、星の半径 = 1 のメッシュ）。本体と同じ位置・向き・大きさで、本体と同じ状態の添字（表示の重み）を使います。
            Mesh fieldLines=AssetDatabase.LoadAssetAtPath<Mesh>(CosmicScaleSceneBuilder.NeutronStarFieldLinesMeshPath);
            Material marksMaterial=H.ShaderMaterial(MaterialFolder+"/PulsarFieldLines.mat","PulsarFieldLines",CosmicScaleSceneBuilder.ShaderPath(CosmicShaderKind.Marks));
            H.Apply(marksMaterial,2,0,starLook.Seed,starLook.MarksP0,starLook.MarksP1,Vector4.zero,Vector4.zero);
            marksMaterial.SetFloat("_MarksZTest",(float)UnityEngine.Rendering.CompareFunction.LessEqual);EditorUtility.SetDirty(marksMaterial);
            L.Transform marksPose=H.Logical(root.transform,"Pulsar Field Lines",L.Vector3.Zero,L.Quaternion.Identity,star.DiameterMeters*star.Extent*CosmicScaleLooks.BlackHoleLensScale*factor);
            H.Renderer(marksPose.gameObject,fieldLines,marksMaterial);
            Material beamMaterial=H.ShaderMaterial(MaterialFolder+"/PulsarBeam.mat","PulsarBeam",CosmicScaleSceneBuilder.ShaderPath(CosmicShaderKind.BlackHole));
            H.Apply(beamMaterial,3,2,starLook.Seed,starLook.JetP0,starLook.JetP1,starLook.JetP2,starLook.JetP3);
            beamMaterial.renderQueue=starLook.JetRenderQueue;EditorUtility.SetDirty(beamMaterial);
            L.Transform beamPose=H.Logical(root.transform,"Pulsar Beam",L.Vector3.Zero,L.Quaternion.Identity,star.RadiusMeters*starLook.JetLengthRs*2*factor);
            H.Renderer(beamPose.gameObject,sphere,beamMaterial);
            // 遠くから見たときの点滅する光点（中性子星が数画素より小さい間だけ見える）。
            Mesh quad=AssetDatabase.LoadAssetAtPath<Mesh>(H.QuadMeshPath);
            Material glowMaterial=H.ShaderMaterial(MaterialFolder+"/PulsarGlow.mat","PulsarGlow",H.GlowShaderPath);
            H.Apply(glowMaterial,4,0,0,new Vector4(0.75f,0.85f,1f,10f),new Vector4(16,2,6,0),Vector4.zero,Vector4.zero);EditorUtility.SetDirty(glowMaterial);
            L.Transform glowPose=H.Logical(root.transform,"Pulsar Glow",L.Vector3.Zero,L.Quaternion.Identity,2*CrabPulsarRadius);
            H.Renderer(glowPose.gameObject,quad,glowMaterial);
            return 5;
        }

        /// <summary>かに星雲のパルサーの扁平率（CosmicCatalog.NeutronStarOblateness と同じ式、周期 33.7 ms・1.4 太陽質量・半径 10 km）。</summary>
        public static double CrabPulsarOblateness(){
            double gm=CosmicCatalog.SolarGm*CrabPulsarMassSolar,r=CrabPulsarRadius,omega=2*Math.PI/CosmicPulsarStage.Period;
            double omegaBar2=omega*omega*r*r*r/gm,compactness=gm/(r*CosmicCatalog.SpeedOfLight*CosmicCatalog.SpeedOfLight);
            return -omegaBar2*(1.030*compactness-0.788);
        }

        public static readonly string GridMeshPath=Folder+"/Meshes/CosmicSpacetimeGrid.asset";
        /// <summary>
        /// 格子の描画順。ブラックホール・中性子星の本体（2950〜2956）より前に描き、ブラックホールの影（不透明度 1 の黒）が格子を隠すようにします
        /// （シェーダーの既定 Transparent+4 では格子が影の上に描かれ、ブラックホールが見えなかった）。
        /// </summary>
        public const int GridRenderQueue=2940;
        public static readonly string GridShaderPath=CosmicScaleSceneBuilder.ShaderFolder+"/CosmicSpacetimeGrid.shader";

        /// <summary>
        /// ブラックホール合体の場面（GW150914）: 時空の格子（半径 <see cref="CosmicBinaryBlackHoleStage.GridRadius"/>）と、円盤の無い 2 つのブラックホール
        /// （CosmicScale のブラックホールのシェーダー、明るさ 0 で影と重力レンズだけ）。格子の材質にはチャープの式の値を進め役と同じに入れます。
        /// </summary>
        private static int BuildBinaryBlackHole(L.Transform root,Mesh sphere,CosmicBinaryBlackHoleStage stage){
            Mesh grid=CosmicScaleSceneBuilder.SaveAsset(CreateGrid(GridRings,GridSegments,GridInnerRadius),GridMeshPath);
            Material gridMaterial=H.ShaderMaterial(MaterialFolder+"/SpacetimeGrid.mat","SpacetimeGrid",GridShaderPath);
            double radius=CosmicBinaryBlackHoleStage.GridRadius;
            double inner=CosmicBinaryBlackHoleStage.Separation(0)/radius;
            H.Apply(gridMaterial,10,0,0,
                new Vector4(0.45f,0.75f,1.0f,0.9f),
                // 振幅は格子の半径の 1%（約 400 km）。3% では寄った場面で線が縦に暴れ、ブラックホールの影が埋もれた。
                new Vector4(0.01f,40f,(float)inner,0.008f),
                new Vector4((float)CosmicBinaryBlackHoleStage.MergeTime,(float)CosmicBinaryBlackHoleStage.ChirpConstant,(float)CosmicBinaryBlackHoleStage.PeakFrequency,(float)CosmicBinaryBlackHoleStage.RingdownSeconds),
                new Vector4((float)(CosmicBinaryBlackHoleStage.SpeedOfLight/radius),0,0,0));
            gridMaterial.renderQueue=GridRenderQueue;EditorUtility.SetDirty(gridMaterial);
            L.Transform gridPose=H.Logical(root.transform,"Spacetime Grid",L.Vector3.Zero,L.Quaternion.Identity,radius);
            H.Renderer(gridPose.gameObject,grid,gridMaterial);
            CosmicLook look=CosmicScaleLooks.For(CosmicCatalog.Find("OJ287"));
            // 淡い演出の円盤（実際には無い、注記で明記）と重力レンズ。境界の球は BoundaryRadii。
            look.P0=new Vector4(CosmicBinaryBlackHoleStage.BoundaryRadii,CosmicBinaryBlackHoleStage.DiskInnerRadii,CosmicBinaryBlackHoleStage.DiskOuterRadii,look.P0.w);
            look.P1.y=CosmicBinaryBlackHoleStage.DiskBrightness;
            look.P2.w=Mathf.Min(look.P2.w,CosmicBinaryBlackHoleStage.BoundaryRadii*0.9f);
            Material primaryMaterial=Body("BinaryHoleA",11,CosmicShaderKind.BlackHole,look,0);
            Material secondaryMaterial=Body("BinaryHoleB",12,CosmicShaderKind.BlackHole,look,0);
            double a=CosmicBinaryBlackHoleStage.Separation(0),total=CosmicBinaryBlackHoleStage.PrimaryMass+CosmicBinaryBlackHoleStage.SecondaryMass;
            L.Transform primary=H.Logical(root.transform,"Black Hole A",CosmicMath.Vector(new CosmicVector(a*CosmicBinaryBlackHoleStage.SecondaryMass/total,0,0)),L.Quaternion.Identity,CosmicBinaryBlackHoleStage.Scale(CosmicBinaryBlackHoleStage.PrimaryMass));
            L.Transform secondary=H.Logical(root.transform,"Black Hole B",CosmicMath.Vector(new CosmicVector(-a*CosmicBinaryBlackHoleStage.PrimaryMass/total,0,0)),L.Quaternion.Identity,CosmicBinaryBlackHoleStage.Scale(CosmicBinaryBlackHoleStage.SecondaryMass));
            H.Renderer(primary.gameObject,sphere,primaryMaterial);
            H.Renderer(secondary.gameObject,sphere,secondaryMaterial);
            stage.Configure(primary,secondary,12);
            EditorUtility.SetDirty(stage);
            return 3;
        }

        /// <summary>
        /// 中性子星の合体の場面（GW170817）: 時空の格子（ブラックホールの合体と同じメッシュ、この連星のチャープの値）、2 つの中性子星（CosmicScale の中性子星の見た目を
        /// この星の質量と半径 12 km で入れ直したもの。ビームと磁力線は無し）、合体の光点、軌道面に垂直な両極のジェット（mode 2）、キロノバの殻（青: 極へ伸びた殻、赤: 赤道面の環）。
        /// 状態の添字は 40〜47（<see cref="CosmicNeutronStarMergerStage"/> と同じ）。
        /// </summary>
        private static int BuildNeutronStarMerger(L.Transform root,Mesh sphere,CosmicNeutronStarMergerStage stage){
            Mesh grid=AssetDatabase.LoadAssetAtPath<Mesh>(GridMeshPath);
            if(grid==null){grid=CosmicScaleSceneBuilder.SaveAsset(CreateGrid(GridRings,GridSegments,GridInnerRadius),GridMeshPath);}
            Material gridMaterial=H.ShaderMaterial(MaterialFolder+"/MergerGrid.mat","MergerGrid",GridShaderPath);
            double radius=CosmicNeutronStarMergerStage.GridRadius;
            H.Apply(gridMaterial,40,0,0,
                new Vector4(0.45f,0.75f,1.0f,0.9f),
                new Vector4(0.01f,40f,(float)(CosmicNeutronStarMergerStage.Separation(0)/radius),0.008f),
                new Vector4((float)CosmicNeutronStarMergerStage.MergeTime,(float)CosmicNeutronStarMergerStage.ChirpConstant,(float)CosmicNeutronStarMergerStage.PeakFrequency,(float)CosmicNeutronStarMergerStage.RingdownSeconds),
                new Vector4((float)(CosmicNeutronStarMergerStage.SpeedOfLight/radius),0,0,0));
            gridMaterial.renderQueue=GridRenderQueue;EditorUtility.SetDirty(gridMaterial);
            L.Transform gridPose=H.Logical(root.transform,"Merger Grid",L.Vector3.Zero,L.Quaternion.Identity,radius);
            H.Renderer(gridPose.gameObject,grid,gridMaterial);
            // 中性子星: 大きさの単位 Rs・見かけの半径・扁平率をそれぞれの質量と半径から入れ直します（パルサーの場面と同じ考え方）。
            CosmicEntry entry=CosmicCatalog.Find("PSRJ0740");
            L.Transform primary=NeutronStarBody(root,sphere,entry,"MergerStarA",41,CosmicNeutronStarMergerStage.PrimaryMass);
            L.Transform secondary=NeutronStarBody(root,sphere,entry,"MergerStarB",42,CosmicNeutronStarMergerStage.SecondaryMass);
            // ジェット（mode 2）: 軌道面に垂直な物体の Y。単位は長さの 1/100、根元 1 単位、広がりの傾き 0.1（約 6°）。P3.x = β（ビーミング）。
            const float units=100;
            Material jetMaterial=H.ShaderMaterial(MaterialFolder+"/MergerJet.mat","MergerJet",CosmicScaleSceneBuilder.ShaderPath(CosmicShaderKind.BlackHole));
            H.Apply(jetMaterial,43,2,131,new Vector4(units,1f,0.1f,2),new Vector4(0.5f,30f,40f,3),Vector4.zero,new Vector4((float)CosmicNeutronStarMergerStage.JetBeta,0,0,0));
            jetMaterial.renderQueue=2958;EditorUtility.SetDirty(jetMaterial);
            L.Transform jet=H.Logical(root.transform,"Merger Jet",L.Vector3.Zero,L.Quaternion.Identity,2*CosmicNeutronStarMergerStage.JetLength);
            H.Renderer(jet.gameObject,sphere,jetMaterial);
            // キロノバの殻: 青い成分は極の方向へ伸びた殻（CosmicVolume の形 1、双極の惑星状星雲の殻）、赤い成分（重い元素で不透明）は赤道面の環（形 0）。
            // 色は高温（約 1 万 K）の青白と低温（約 2500 K）の赤橙。星雲の atlas（実際の画像から焼いた模様）は使わず、手続きの形で色を材質の値どおりにします。
            CosmicEntry ring=CosmicCatalog.Find("Ring");
            CosmicLook blueLook=CosmicScaleLooks.For(ring);
            blueLook.Kind=1;blueLook.P0=new Vector4(0.45f,0.65f,1.0f,1.6f);blueLook.P1=new Vector4(0.7f,0.85f,1.0f,blueLook.P1.w);
            Material blueMaterial=Body("KilonovaBlue",44,CosmicShaderKind.Volume,blueLook,0);
            L.Transform blue=H.Logical(root.transform,"Kilonova Blue",L.Vector3.Zero,L.Quaternion.Identity,1);
            H.Renderer(blue.gameObject,sphere,blueMaterial);
            CosmicLook redLook=CosmicScaleLooks.For(ring);
            redLook.P0=new Vector4(1.0f,0.35f,0.15f,1.4f);redLook.P1=new Vector4(1.0f,0.55f,0.25f,redLook.P1.w);redLook.Seed+=7;
            Material redMaterial=Body("KilonovaRed",45,CosmicShaderKind.Volume,redLook,0);
            L.Transform red=H.Logical(root.transform,"Kilonova Red",L.Vector3.Zero,L.Quaternion.Identity,1);
            H.Renderer(red.gameObject,sphere,redMaterial);
            // 合体の閃光の光点。
            Mesh quad=AssetDatabase.LoadAssetAtPath<Mesh>(H.QuadMeshPath);
            Material glowMaterial=H.ShaderMaterial(MaterialFolder+"/MergerGlow.mat","MergerGlow",H.GlowShaderPath);
            H.Apply(glowMaterial,46,0,0,new Vector4(0.85f,0.9f,1f,12f),new Vector4(60,4000,8000,0),Vector4.zero,Vector4.zero);EditorUtility.SetDirty(glowMaterial);
            L.Transform glow=H.Logical(root.transform,"Merger Flash",L.Vector3.Zero,L.Quaternion.Identity,2*CosmicNeutronStarMergerStage.StarRadius);
            H.Renderer(glow.gameObject,quad,glowMaterial);
            // 正面から見たジェットの眩しさ（画面の中央の大きな光。円板の大きさでは消さない）。
            Material beamGlowMaterial=H.ShaderMaterial(MaterialFolder+"/MergerBeamGlow.mat","MergerBeamGlow",H.GlowShaderPath);
            H.Apply(beamGlowMaterial,47,0,0,new Vector4(0.9f,0.95f,1f,40f),new Vector4(900,1e7f,2e7f,0),Vector4.zero,Vector4.zero);EditorUtility.SetDirty(beamGlowMaterial);
            L.Transform beamGlow=H.Logical(root.transform,"Merger Beam Glow",L.Vector3.Zero,L.Quaternion.Identity,2*CosmicNeutronStarMergerStage.StarRadius);
            H.Renderer(beamGlow.gameObject,quad,beamGlowMaterial);
            stage.Configure(primary,secondary,blue,red);
            EditorUtility.SetDirty(stage);
            return 8;
        }

        /// <summary>
        /// 中性子星とブラックホールの合体の場面（GW200105）: 時空の格子（この連星のチャープの値）、円盤の無いブラックホール（ブラックホールの合体の場面と同じ見た目）、
        /// 中性子星（<see cref="NeutronStarBody"/>）。状態の添字は 50〜52。
        /// </summary>
        private static int BuildNeutronStarBlackHole(L.Transform root,Mesh sphere,CosmicNeutronStarBlackHoleStage stage){
            Mesh grid=AssetDatabase.LoadAssetAtPath<Mesh>(GridMeshPath);
            if(grid==null){grid=CosmicScaleSceneBuilder.SaveAsset(CreateGrid(GridRings,GridSegments,GridInnerRadius),GridMeshPath);}
            Material gridMaterial=H.ShaderMaterial(MaterialFolder+"/SwallowGrid.mat","SwallowGrid",GridShaderPath);
            double radius=CosmicNeutronStarBlackHoleStage.GridRadius;
            H.Apply(gridMaterial,50,0,0,
                new Vector4(0.45f,0.75f,1.0f,0.9f),
                // 振幅は格子の半径の 0.3%（約 12 km）。1% ではカメラ（約 300 km）に対して波が大きすぎ、ブラックホールの影が格子に隠れた。
                new Vector4(0.003f,40f,(float)(CosmicNeutronStarBlackHoleStage.Separation(0)/radius),0.003f),
                new Vector4((float)CosmicNeutronStarBlackHoleStage.MergeTime,(float)CosmicNeutronStarBlackHoleStage.ChirpConstant,(float)CosmicNeutronStarBlackHoleStage.PeakFrequency,(float)CosmicNeutronStarBlackHoleStage.RingdownSeconds),
                new Vector4((float)(CosmicNeutronStarBlackHoleStage.SpeedOfLight/radius),0,0,0));
            gridMaterial.renderQueue=GridRenderQueue;EditorUtility.SetDirty(gridMaterial);
            L.Transform gridPose=H.Logical(root.transform,"Swallow Grid",L.Vector3.Zero,L.Quaternion.Identity,radius);
            H.Renderer(gridPose.gameObject,grid,gridMaterial);
            CosmicLook look=CosmicScaleLooks.For(CosmicCatalog.Find("OJ287"));
            look.P0=new Vector4(CosmicNeutronStarBlackHoleStage.BoundaryRadii,CosmicBinaryBlackHoleStage.DiskInnerRadii,CosmicBinaryBlackHoleStage.DiskOuterRadii,look.P0.w);
            look.P1.y=CosmicBinaryBlackHoleStage.DiskBrightness;
            look.P2.w=Mathf.Min(look.P2.w,CosmicNeutronStarBlackHoleStage.BoundaryRadii*0.9f);
            Material holeMaterial=Body("SwallowHole",51,CosmicShaderKind.BlackHole,look,0);
            double a=CosmicNeutronStarBlackHoleStage.Separation(0),total=CosmicNeutronStarBlackHoleStage.HoleMass+CosmicNeutronStarBlackHoleStage.StarMass;
            L.Transform hole=H.Logical(root.transform,"Swallow Black Hole",CosmicMath.Vector(new CosmicVector(a*CosmicNeutronStarBlackHoleStage.StarMass/total,0,0)),L.Quaternion.Identity,CosmicNeutronStarBlackHoleStage.HoleScale(CosmicNeutronStarBlackHoleStage.HoleMass));
            H.Renderer(hole.gameObject,sphere,holeMaterial);
            L.Transform star=NeutronStarBody(root,sphere,CosmicCatalog.Find("PSRJ0740"),"SwallowStar",52,CosmicNeutronStarBlackHoleStage.StarMass,CosmicNeutronStarBlackHoleStage.StarRadius);
            star.LocalPosition=CosmicMath.Vector(new CosmicVector(-a*CosmicNeutronStarBlackHoleStage.HoleMass/total,0,0));star.SyncUnityTransform();
            stage.Configure(hole,star,52);
            EditorUtility.SetDirty(stage);
            return 3;
        }

        /// <summary>質量 <paramref name="mass"/>（kg）・半径 <paramref name="r"/>（m、既定は <see cref="CosmicNeutronStarMergerStage.StarRadius"/>）の中性子星（ビームと磁力線は無し）。</summary>
        private static L.Transform NeutronStarBody(L.Transform root,Mesh sphere,CosmicEntry entry,string name,int index,double mass,double r=CosmicNeutronStarMergerStage.StarRadius){
            CosmicLook look=CosmicScaleLooks.For(entry);
            double rs=2*CosmicNeutronStarMergerStage.GravitationalConstant*mass/(CosmicNeutronStarMergerStage.SpeedOfLight*CosmicNeutronStarMergerStage.SpeedOfLight);
            float surface=(float)(r/rs);
            look.P0.x=(float)entry.Extent*CosmicScaleLooks.BlackHoleLensScale*surface;look.P0.y=surface;
            // 扁平と閃光は無し（合体の直前の自転は遅い）。
            look.P3.x=0;look.P3.w=0;
            Material material=Body(name,index,CosmicShaderKind.BlackHole,look,0);
            L.Transform pose=H.Logical(root.transform,name,L.Vector3.Zero,L.Quaternion.Identity,2*r*entry.Extent*CosmicScaleLooks.BlackHoleLensScale);
            H.Renderer(pose.gameObject,sphere,material);
            return pose;
        }

        // ───────── 場面 5〜15 の残り（状態の添字は CosmicEventKit.FirstSharedBody から場面ごとに使い回す） ─────────

        /// <summary>恒星（表面とコロナ。コロナは別の Logical Transform）。返り値は表面の姿勢、<paramref name="corona"/> はコロナの姿勢。</summary>
        private static L.Transform StarBody(L.Transform root,Mesh sphere,string name,int index,CosmicLook look,CosmicVector position,double radius,out L.Transform corona){
            Material surface=Body(name,index,CosmicShaderKind.Star,look,0);
            L.Transform pose=H.Logical(root.transform,name,CosmicMath.Vector(position),L.Quaternion.Identity,2*radius);
            H.Renderer(pose.gameObject,sphere,surface);
            corona=null;
            if(look.CoronaRatio>0){
                Material coronaMaterial=H.ShaderMaterial(MaterialFolder+"/"+name+"Corona.mat",name+"Corona",CosmicScaleSceneBuilder.CoronaShaderPath);
                H.Apply(coronaMaterial,index,0,look.Seed,look.CoronaP0,look.CoronaP1,look.CoronaP2,look.CoronaP3);
                coronaMaterial.renderQueue=look.CoronaRenderQueue;EditorUtility.SetDirty(coronaMaterial);
                corona=H.Logical(root.transform,name+" Corona",CosmicMath.Vector(position),L.Quaternion.Identity,2*radius*look.CoronaRatio);
                H.Renderer(corona.gameObject,sphere,coronaMaterial);
            }
            return pose;
        }

        /// <summary>光点（CosmicPointGlow）。<paramref name="color"/> の w は明るさ、<paramref name="pixels"/> は光の半径（画素）。円板の大きさでは消しません。</summary>
        private static L.Transform GlowAt(L.Transform root,string name,int index,Vector4 color,float pixels,CosmicVector position){
            Mesh quad=AssetDatabase.LoadAssetAtPath<Mesh>(H.QuadMeshPath);
            Material material=H.ShaderMaterial(MaterialFolder+"/"+name+".mat",name,H.GlowShaderPath);
            H.Apply(material,index,0,0,color,new Vector4(pixels,1e7f,2e7f,0),Vector4.zero,Vector4.zero);EditorUtility.SetDirty(material);
            L.Transform pose=H.Logical(root.transform,name,CosmicMath.Vector(position),L.Quaternion.Identity,1e3);
            H.Renderer(pose.gameObject,quad,material);
            return pose;
        }

        /// <summary>体積（CosmicVolume）。<paramref name="code"/> は焼いた密度の番号（0 なら手続きの形）。</summary>
        private static L.Transform VolumeAt(L.Transform root,Mesh sphere,string name,int index,CosmicLook look,int code,CosmicVector position,double diameter,L.Quaternion rotation=default){
            Material material=Body(name,index,CosmicShaderKind.Volume,look,code);
            L.Transform pose=H.Logical(root.transform,name,CosmicMath.Vector(position),rotation.Equals(default(L.Quaternion))?L.Quaternion.Identity:rotation,diameter);
            H.Renderer(pose.gameObject,sphere,material);
            return pose;
        }

        /// <summary>地球（CosmicScale の地球の見た目と画像）。</summary>
        private static L.Transform EarthAt(L.Transform root,Mesh sphere,string name,int index,CosmicVector position){
            CosmicEntry earth=CosmicCatalog.Find("Earth");
            CosmicLook look=CosmicScaleLooks.For(earth);
            Material material=Body(name,index,CosmicShaderKind.Planet,look,0);
            material.SetTexture("_BaseMap",CosmicScaleSceneBuilder.Load<Texture2D>(CosmicScaleSceneBuilder.EarthDayPath));
            material.SetTexture("_NightMap",CosmicScaleSceneBuilder.Load<Texture2D>(CosmicScaleSceneBuilder.EarthNightPath));
            material.SetTexture("_CloudMap",CosmicScaleSceneBuilder.Load<Texture2D>(CosmicScaleSceneBuilder.EarthCloudsPath));
            material.SetTexture("_LandMask",CosmicScaleSceneBuilder.Load<Texture2D>(CosmicScaleSceneBuilder.EarthLandMaskPath));
            EditorUtility.SetDirty(material);
            L.Transform pose=H.Logical(root.transform,name,CosmicMath.Vector(position),L.Quaternion.Identity,earth.DiameterMeters);
            H.Renderer(pose.gameObject,sphere,material);
            return pose;
        }

        /// <summary>体積の見た目の色を替えた写し（手続きの形で使う）。</summary>
        private static CosmicLook Recolor(string id,int shape,Vector3 color,float brightness,Vector3 secondary,float seed){
            CosmicLook look=CosmicScaleLooks.For(CosmicCatalog.Find(id));
            look.Kind=shape;look.Seed=seed;
            look.P0=new Vector4(color.x,color.y,color.z,brightness);look.P1=new Vector4(secondary.x,secondary.y,secondary.z,look.P1.w);
            return look;
        }

        private const int B=CosmicEventKit.FirstSharedBody;

        /// <summary>マグネター（SGR 1806-20）: 磁力線つきの中性子星、閃光、火の玉、地球と電離層の光。</summary>
        private static int BuildMagnetar(L.Transform root,Mesh sphere,CosmicMagnetarStage stage){
            CosmicEntry entry=CosmicCatalog.Find("PSRJ0740");
            L.Transform star=NeutronStarBody(root,sphere,entry,"MagnetarStar",B,1.4*CosmicBinaryBlackHoleStage.SolarMass,12e3);
            CosmicLook look=CosmicScaleLooks.For(entry);
            double rs=2*CosmicBinaryBlackHoleStage.GravitationalConstant*1.4*CosmicBinaryBlackHoleStage.SolarMass/(CosmicBinaryBlackHoleStage.SpeedOfLight*CosmicBinaryBlackHoleStage.SpeedOfLight);
            float apparent=(float)(1/Math.Sqrt(1-rs/12e3));
            Mesh fieldLines=AssetDatabase.LoadAssetAtPath<Mesh>(CosmicScaleSceneBuilder.NeutronStarFieldLinesMeshPath);
            Material marks=H.ShaderMaterial(MaterialFolder+"/MagnetarFieldLines.mat","MagnetarFieldLines",CosmicScaleSceneBuilder.ShaderPath(CosmicShaderKind.Marks));
            H.Apply(marks,B+1,0,look.Seed,new Vector4(look.MarksP0.x,(float)CosmicMagnetarStage.SpinPeriod,0.6f,apparent),look.MarksP1,Vector4.zero,Vector4.zero);
            marks.SetFloat("_MarksZTest",(float)UnityEngine.Rendering.CompareFunction.LessEqual);EditorUtility.SetDirty(marks);
            L.Transform marksPose=H.Logical(root.transform,"Magnetar Field Lines",L.Vector3.Zero,L.Quaternion.Identity,2*12e3*entry.Extent*CosmicScaleLooks.BlackHoleLensScale);
            H.Renderer(marksPose.gameObject,fieldLines,marks);
            GlowAt(root,"MagnetarFlash",B+2,new Vector4(0.9f,0.95f,1f,40f),900,CosmicVector.Zero);
            GlowAt(root,"MagnetarFireball",B+3,new Vector4(1f,0.75f,0.45f,6f),90,CosmicVector.Zero);
            L.Transform earth=EarthAt(root,sphere,"MagnetarEarth",B+5,CosmicMagnetarStage.EarthPosition);
            // 電離層の光は夜側（主役の点から見て地球の向こう側ではなく、カメラの側）に置く: 地球の中心から少し手前。
            GlowAt(root,"MagnetarIonosphere",B+4,new Vector4(0.4f,1f,0.6f,6f),260,CosmicMagnetarStage.EarthPosition+new CosmicVector(0,0,6.6e6));
            EditorUtility.SetDirty(stage);
            return 7;
        }

        /// <summary>プロキシマ・ケンタウリ: 赤い恒星、フレアの光点、惑星 b（月の見た目で代用、拡大）。</summary>
        private static int BuildProxima(L.Transform root,Mesh sphere,CosmicProximaStage stage){
            StarBody(root,sphere,"ProximaStar",B,H.FlybyStarLook("star.m"),CosmicVector.Zero,CosmicProximaStage.StarRadius,out _);
            GlowAt(root,"ProximaFlash",B+1,new Vector4(0.95f,0.95f,1f,16f),500,CosmicVector.Zero);
            CosmicLook rock=CosmicScaleLooks.For(CosmicCatalog.Find("Moon"));rock.VgTerrain=false;
            Material planetMaterial=Body("ProximaPlanet",B+2,CosmicShaderKind.Planet,rock,0);
            planetMaterial.SetTexture("_BaseMap",CosmicScaleSceneBuilder.Load<Texture2D>(CosmicScaleSceneBuilder.MoonTexturePath));EditorUtility.SetDirty(planetMaterial);
            L.Transform planet=H.Logical(root.transform,"Proxima b",CosmicMath.Vector(CosmicProximaStage.PlanetPosition(0)),L.Quaternion.Identity,2*CosmicProximaStage.PlanetRadius*CosmicProximaStage.PlanetExaggeration);
            H.Renderer(planet.gameObject,sphere,planetMaterial);
            stage.Configure(planet);EditorUtility.SetDirty(stage);
            return 4;
        }

        /// <summary>太陽の嵐: 太陽（表面とコロナ）、フレアの光点、CME の殻、地球、オーロラの光点。</summary>
        private static int BuildSunStorm(L.Transform root,Mesh sphere,CosmicSunStormStage stage){
            StarBody(root,sphere,"StormSun",B,CosmicScaleLooks.For(CosmicCatalog.Find("Sun")),CosmicVector.Zero,CosmicSunStormStage.SunRadius,out _);
            GlowAt(root,"StormFlare",B+1,new Vector4(1f,0.97f,0.9f,20f),220,CosmicSunStormStage.FlareOffset);
            // CME（shape 11: 明るい前面の弧・暗い空洞・明るい核の三部構造）と太陽風（shape 12: ストリーマと渦を巻く腕）。
            CosmicLook cmeLook=Recolor("CatsEye",11,new Vector3(0.85f,0.9f,1f),0.4f,new Vector3(1f,0.55f,0.3f),211);
            cmeLook.P2=new Vector4(0,0,0,1);
            L.Transform cme=VolumeAt(root,sphere,"StormCme",B+2,cmeLook,0,CosmicVector.Zero,1);
            CosmicLook windLook=Recolor("CatsEye",12,new Vector3(0.8f,0.88f,1f),1.0f,new Vector3(0.8f,0.88f,1f),217);
            windLook.P2=new Vector4((float)(CosmicSunStormStage.WindRadius/CosmicSunStormStage.SunRadius),0,2.2f,1);
            VolumeAt(root,sphere,"StormWind",B+6,windLook,0,CosmicVector.Zero,2*CosmicSunStormStage.WindRadius);
            EarthAt(root,sphere,"StormEarth",B+3,CosmicSunStormStage.EarthPosition);
            double re=CosmicSunStormStage.EarthRadius;
            GlowAt(root,"StormAuroraNorth",B+4,new Vector4(0.3f,1f,0.55f,5f),70,CosmicSunStormStage.EarthPosition+new CosmicVector(0,1.05*re,0));
            GlowAt(root,"StormAuroraSouth",B+5,new Vector4(0.3f,1f,0.55f,5f),70,CosmicSunStormStage.EarthPosition+new CosmicVector(0,-1.05*re,0));
            stage.Configure(cme);EditorUtility.SetDirty(stage);
            return 8;
        }

        /// <summary>新星（へびつかい座 RS 星）: 赤色巨星、白色矮星の光点、流れの光点、爆発の光点、放出された殻（双極）。</summary>
        private static int BuildNova(L.Transform root,Mesh sphere,CosmicNovaStage stage){
            StarBody(root,sphere,"NovaGiant",B,H.FlybyStarLook("star.mgiant"),CosmicVector.Zero,CosmicNovaStage.GiantRadius,out _);
            GlowAt(root,"NovaDwarf",B+1,new Vector4(0.85f,0.92f,1f,6f),14,CosmicNovaStage.DwarfPosition);
            GlowAt(root,"NovaFlash",B+2,new Vector4(0.95f,0.97f,1f,30f),700,CosmicNovaStage.DwarfPosition);
            GlowAt(root,"NovaStream",B+4,new Vector4(1f,0.55f,0.35f,2f),24,CosmicNovaStage.DwarfPosition*0.82);
            L.Transform shell=VolumeAt(root,sphere,"NovaShell",B+3,Recolor("CatsEye",1,new Vector3(1f,0.55f,0.6f),0.15f,new Vector3(0.6f,0.8f,1f),223),0,CosmicNovaStage.DwarfPosition,1);
            stage.Configure(shell);EditorUtility.SetDirty(stage);
            return 5;
        }

        /// <summary>潮汐破壊（AT2022cmc）: 巨大ブラックホール（いて座A* の見た目を太陽の 300 万倍に）、ジェット、星（表面とコロナ、拡大）、光点。</summary>
        private static int BuildTidalDisruption(L.Transform root,Mesh sphere,CosmicTidalDisruptionStage stage){
            double rs=CosmicBinaryBlackHoleStage.SchwarzschildRadius(CosmicTidalDisruptionStage.HoleMass);
            CosmicLook look=CosmicScaleLooks.For(CosmicCatalog.Find("SgrA"));
            Material holeMaterial=Body("TdeHole",B+1,CosmicShaderKind.BlackHole,look,0);
            L.Transform hole=H.Logical(root.transform,"TDE Black Hole",L.Vector3.Zero,L.Quaternion.Identity,2*rs*look.P0.x);
            H.Renderer(hole.gameObject,sphere,holeMaterial);
            // ジェット（mode 2）: 円盤に垂直な物体の Y。長さ 3×10^12 m、単位は長さの 1/200。
            const double jetLength=3e12;
            Material jetMaterial=H.ShaderMaterial(MaterialFolder+"/TdeJet.mat","TdeJet",CosmicScaleSceneBuilder.ShaderPath(CosmicShaderKind.BlackHole));
            H.Apply(jetMaterial,B+2,2,137,new Vector4(200,1f,0.04f,2),new Vector4(0.4f,30f,40f,3),Vector4.zero,new Vector4(0.9f,0,0,0));
            jetMaterial.renderQueue=2958;EditorUtility.SetDirty(jetMaterial);
            L.Transform jet=H.Logical(root.transform,"TDE Jet",L.Vector3.Zero,L.Quaternion.Identity,2*jetLength);
            H.Renderer(jet.gameObject,sphere,jetMaterial);
            CosmicLook starLook=H.FlybyStarLook("star.g");
            L.Transform star=StarBody(root,sphere,"TdeStar",B,starLook,CosmicTidalDisruptionStage.Position(CosmicTidalDisruptionStage.Tau(0)),CosmicTidalDisruptionStage.StarRadius*CosmicTidalDisruptionStage.StarExaggeration,out L.Transform corona);
            GlowAt(root,"TdeFlare",B+3,new Vector4(0.85f,0.9f,1f,12f),300,CosmicVector.Zero);
            stage.Configure(star,corona,starLook.CoronaRatio);EditorUtility.SetDirty(stage);
            return 5;
        }

        /// <summary>もしベテルギウスが超新星になったら: ベテルギウス（表面とコロナ）、閃光、放出物の殻、遠くからの光点。</summary>
        private static int BuildSupernova(L.Transform root,Mesh sphere,CosmicSupernovaStage stage){
            StarBody(root,sphere,"SupernovaStar",B,CosmicScaleLooks.For(CosmicCatalog.Find("Betelgeuse")),CosmicVector.Zero,CosmicSupernovaStage.StarRadius,out _);
            GlowAt(root,"SupernovaFlash",B+1,new Vector4(0.9f,0.95f,1f,40f),900,CosmicVector.Zero);
            CosmicEntry crab=CosmicCatalog.Find("Crab");
            CosmicLook shellLook=CosmicScaleLooks.For(crab);shellLook.P2.w=0;shellLook.P0.w*=0.3f;
            // 焼いた密度（かに星雲の画像の形）は大きく広げると箱の縁が見えたので、手続きの繊維の形にします。
            L.Transform shell=VolumeAt(root,sphere,"SupernovaShell",B+2,shellLook,0,CosmicVector.Zero,2*CosmicSupernovaStage.StarRadius);
            GlowAt(root,"SupernovaGlow",B+3,new Vector4(0.95f,0.9f,0.85f,8f),40,CosmicVector.Zero);
            // 地球の夜空のオリオン座（主要 7 星）。明るさは等級の差、位置は地球から見た実際の方向。
            int stars=CosmicSupernovaStage.Orion.Length;
            for(int i=0;i<stars;i++){
                var star=CosmicSupernovaStage.Orion[i];
                double relative=CosmicSupernovaStage.RelativeBrightness(star.Mag);
                GlowAt(root,"Orion"+star.Name,B+4+i,new Vector4(star.Tint.r,star.Tint.g,star.Tint.b,(float)(8*Math.Sqrt(relative))),(float)(10+16*Math.Sqrt(relative)),CosmicSupernovaStage.OrionPosition(i));
            }
            stage.Configure(shell);EditorUtility.SetDirty(stage);
            return 5+stars;
        }

        /// <summary>超新星残骸: 若い殻（かに星雲の繊維の形）と年老いた殻（環の形、淡い赤と青緑）。</summary>
        private static int BuildRemnant(L.Transform root,Mesh sphere,CosmicRemnantStage stage){
            CosmicEntry crab=CosmicCatalog.Find("Crab");
            CosmicLook young=CosmicScaleLooks.For(crab);young.P2.w=0;young.P0=new Vector4(0.6f,1f,0.7f,0.6f);
            L.Transform youngPose=VolumeAt(root,sphere,"RemnantYoung",B,young,CosmicVolumeAtlas.CodeOf(crab.Id),CosmicVector.Zero,2*CosmicRemnantStage.StartRadius);
            // 年老いた殻は、中が空っぽの薄い球殻の繊維（shape 10。環状星雲の形だと中心に青白いガスがにじんだ）。
            CosmicLook old=Recolor("Helix",10,new Vector3(1f,0.35f,0.3f),1.6f,new Vector3(0.35f,0.8f,1f),239);
            old.P2=new Vector4(0.8f,0.09f,0.8f,1f);
            L.Transform oldPose=VolumeAt(root,sphere,"RemnantOld",B+1,old,0,CosmicVector.Zero,2*CosmicRemnantStage.StartRadius);
            stage.Configure(youngPose,oldPose);EditorUtility.SetDirty(stage);
            return 2;
        }

        /// <summary>スターバースト（M82）: 円盤の銀河（天の川の見た目）、超銀河風（双極の体積、赤）、超新星の光点。</summary>
        private static int BuildStarburst(L.Transform root,Mesh sphere,CosmicStarburstStage stage){
            CosmicLook galaxy=CosmicScaleLooks.For(CosmicCatalog.Find(CosmicCatalog.AnchorId));galaxy.Seed+=11;
            VolumeAt(root,sphere,"StarburstGalaxy",B,galaxy,CosmicVolumeAtlas.CodeOf(CosmicCatalog.AnchorId),CosmicVector.Zero,2*CosmicStarburstStage.GalaxyRadius);
            L.Transform wind=VolumeAt(root,sphere,"StarburstWind",B+1,Recolor("CatsEye",1,new Vector3(1f,0.25f,0.3f),1.0f,new Vector3(1f,0.5f,0.4f),241),0,CosmicVector.Zero,2*CosmicStarburstStage.CoreRadius);
            var flashes=new L.Transform[CosmicStarburstStage.FlashSlots];
            for(int i=0;i<flashes.Length;i++){flashes[i]=GlowAt(root,"StarburstFlash"+i,B+2+i,new Vector4(0.85f,0.9f,1f,8f),26,CosmicStarburstStage.FlashPosition(i,0));}
            stage.Configure(wind,flashes);EditorUtility.SetDirty(stage);
            return 2+flashes.Length;
        }

        /// <summary>天の川とアンドロメダの衝突: 2 つの円盤の銀河と、合体後の楕円銀河。</summary>
        private static int BuildGalaxyCollision(L.Transform root,Mesh sphere,CosmicGalaxyCollisionStage stage){
            CosmicLook milky=CosmicScaleLooks.For(CosmicCatalog.Find(CosmicCatalog.AnchorId));
            L.Transform milkyWay=VolumeAt(root,sphere,"CollisionMilkyWay",B,milky,CosmicVolumeAtlas.CodeOf(CosmicCatalog.AnchorId),CosmicVector.Zero,2*CosmicGalaxyCollisionStage.MilkyWayRadius);
            CosmicLook andromedaLook=CosmicScaleLooks.For(CosmicCatalog.Find(CosmicCatalog.AnchorId));andromedaLook.Seed+=23;
            // アンドロメダは円盤を傾け（約 60°）、焼いた密度は使わない手続きの形にします（天の川と同じ模様にならないように）。
            L.Transform andromeda=VolumeAt(root,sphere,"CollisionAndromeda",B+1,andromedaLook,0,CosmicVector.Zero,2*CosmicGalaxyCollisionStage.AndromedaRadius,
                CosmicRotation.FromAxes(new CosmicVector(1,0,0),new CosmicVector(0,Math.Cos(1.05),Math.Sin(1.05))).ToLogical());
            CosmicEntry ic1101=CosmicCatalog.Find("IC1101");
            L.Transform elliptical=VolumeAt(root,sphere,"CollisionElliptical",B+2,CosmicScaleLooks.For(ic1101),CosmicVolumeAtlas.CodeOf(ic1101.Id),CosmicVector.Zero,2*CosmicGalaxyCollisionStage.EllipticalRadius);
            stage.Configure(milkyWay,andromeda,elliptical);EditorUtility.SetDirty(stage);
            return 3;
        }

        /// <summary>
        /// 星の一生: 分子雲（わし星雲の見た目）、原始星の光点とジェット、主系列の星（O 型）、赤色超巨星、超新星の閃光と殻、中性子星（かに星雲のパルサーの値。
        /// ビームと磁力線つき、<see cref="BuildPulsar"/> と同じ組み方）、マグネターの閃光。状態の添字は 53〜63（<see cref="CosmicStellarLifecycleStage"/> と同じ並び）。
        /// </summary>
        private static int BuildStellarLifecycle(L.Transform root,Mesh sphere,CosmicStellarLifecycleStage stage){
            CosmicEntry eagle=CosmicCatalog.Find("Eagle");
            CosmicLook cloud=CosmicScaleLooks.For(eagle);
            VolumeAt(root,sphere,"LifecycleCloud",B,cloud,CosmicVolumeAtlas.CodeOf(eagle.Id),CosmicVector.Zero,20*CosmicEventsScript.LightYear);
            GlowAt(root,"LifecycleProtostar",B+1,new Vector4(1f,0.45f,0.25f,6f),40,CosmicVector.Zero);
            // 原始星のジェット（mode 2）: 長さ 0.3 光年、細く淡く。
            Material protoJet=H.ShaderMaterial(MaterialFolder+"/LifecycleProtoJet.mat","LifecycleProtoJet",CosmicScaleSceneBuilder.ShaderPath(CosmicShaderKind.BlackHole));
            H.Apply(protoJet,B+2,2,151,new Vector4(200,1f,0.02f,2),new Vector4(0.3f,20f,40f,3),Vector4.zero,new Vector4(0.3f,0,0,0));
            protoJet.renderQueue=2958;EditorUtility.SetDirty(protoJet);
            L.Transform protoJetPose=H.Logical(root.transform,"Lifecycle Proto Jet",L.Vector3.Zero,L.Quaternion.Identity,0.6*CosmicEventsScript.LightYear);
            H.Renderer(protoJetPose.gameObject,sphere,protoJet);
            CosmicLook starLook=H.FlybyStarLook("star.o");
            L.Transform mainStar=StarBody(root,sphere,"LifecycleStar",B+3,starLook,CosmicVector.Zero,CosmicStellarLifecycleStage.MainSequenceRadius,out L.Transform mainCorona);
            CosmicLook giantLook=H.FlybyStarLook("star.rsupergiant");
            L.Transform giant=StarBody(root,sphere,"LifecycleSupergiant",B+4,giantLook,CosmicVector.Zero,CosmicStellarLifecycleStage.MainSequenceRadius,out L.Transform giantCorona);
            GlowAt(root,"LifecycleFlash",B+5,new Vector4(0.9f,0.95f,1f,40f),900,CosmicVector.Zero);
            CosmicLook shellLook=CosmicScaleLooks.For(CosmicCatalog.Find("Crab"));shellLook.P2.w=0;shellLook.P0.w*=0.3f;
            L.Transform shell=VolumeAt(root,sphere,"LifecycleShell",B+6,shellLook,0,CosmicVector.Zero,2*CosmicStellarLifecycleStage.SupergiantRadius);
            // 中性子星（かに星雲のパルサーの値）、磁力線、ビーム。
            CosmicEntry star=CosmicCatalog.Find("PSRJ0740");
            CosmicLook look=CosmicScaleLooks.For(star);
            double rs=CosmicCatalog.SchwarzschildRadiusMeters(CrabPulsarMassSolar);
            float surface=(float)(CrabPulsarRadius/rs);
            float apparent=(float)(1/Math.Sqrt(1-rs/CrabPulsarRadius));
            float tilt=CosmicStellarLifecycleStage.MagneticTilt,period=CosmicStellarLifecycleStage.DisplayPeriod;
            look.P0.x=(float)star.Extent*CosmicScaleLooks.BlackHoleLensScale*surface;look.P0.y=surface;
            look.P1.w=period;look.P2.x=tilt;look.P3.x=(float)CrabPulsarOblateness();
            look.JetP2.w=apparent;
            look.JetP3=new Vector4(tilt,(float)(rs/CrabPulsarRadius),period,look.JetP3.w);
            look.MarksP0=new Vector4(look.MarksP0.x,period,tilt,apparent);
            double factor=CrabPulsarRadius/star.RadiusMeters;
            double size=star.DiameterMeters*star.Extent*CosmicScaleLooks.BlackHoleLensScale*factor;
            Material starMaterial=Body("LifecycleNeutronStar",B+7,CosmicShaderKind.BlackHole,look,0);
            L.Transform starPose=H.Logical(root.transform,"Lifecycle Neutron Star",L.Vector3.Zero,L.Quaternion.Identity,size);
            H.Renderer(starPose.gameObject,sphere,starMaterial);
            Mesh fieldLines=AssetDatabase.LoadAssetAtPath<Mesh>(CosmicScaleSceneBuilder.NeutronStarFieldLinesMeshPath);
            Material marks=H.ShaderMaterial(MaterialFolder+"/LifecycleFieldLines.mat","LifecycleFieldLines",CosmicScaleSceneBuilder.ShaderPath(CosmicShaderKind.Marks));
            H.Apply(marks,B+9,0,look.Seed,look.MarksP0,look.MarksP1,Vector4.zero,Vector4.zero);
            marks.SetFloat("_MarksZTest",(float)UnityEngine.Rendering.CompareFunction.LessEqual);EditorUtility.SetDirty(marks);
            L.Transform marksPose=H.Logical(root.transform,"Lifecycle Field Lines",L.Vector3.Zero,L.Quaternion.Identity,size);
            H.Renderer(marksPose.gameObject,fieldLines,marks);
            Material beam=H.ShaderMaterial(MaterialFolder+"/LifecycleBeam.mat","LifecycleBeam",CosmicScaleSceneBuilder.ShaderPath(CosmicShaderKind.BlackHole));
            H.Apply(beam,B+8,2,look.Seed,look.JetP0,look.JetP1,look.JetP2,look.JetP3);
            beam.renderQueue=look.JetRenderQueue;EditorUtility.SetDirty(beam);
            L.Transform beamPose=H.Logical(root.transform,"Lifecycle Beam",L.Vector3.Zero,L.Quaternion.Identity,star.RadiusMeters*look.JetLengthRs*2*factor);
            H.Renderer(beamPose.gameObject,sphere,beam);
            GlowAt(root,"LifecycleMagnetar",B+10,new Vector4(0.9f,0.95f,1f,40f),900,CosmicVector.Zero);
            stage.Configure(mainStar,mainCorona,starLook.CoronaRatio,giant,giantCorona,giantLook.CoronaRatio,shell);EditorUtility.SetDirty(stage);
            return 12;
        }

        /// <summary>M87 の銀河の半径（m、表示用の概略値）と、ジェットの模様の単位の数（ジェットの長さ = この数 × 単位）。</summary>
        public const double M87GalaxyRadius=6e4*CosmicEventsScript.LightYear;
        public const float M87JetUnits=1000;

        /// <summary>
        /// M87 の場面: 楕円銀河の体積（CosmicScale の IC 1101 の見た目を M87 の大きさに）、中心の光点、相対論的ジェット（CosmicBlackHole の mode 2。
        /// 単位はジェットの長さの 1/1000、模様の流れは塊の見かけの速さ）、塊の光点。ジェットの軸は台本のカメラの向き（方位 35°・仰角 15°）から 15° 傾けます。
        /// </summary>
        private static int BuildM87(L.Transform root,Mesh sphere,CosmicM87Stage stage){
            CosmicLook galaxyLook=CosmicScaleLooks.For(CosmicCatalog.Find("IC1101"));
            Material galaxyMaterial=Body("M87Galaxy",30,CosmicShaderKind.Volume,galaxyLook,0);
            L.Transform galaxy=H.Logical(root.transform,"M87 Galaxy",L.Vector3.Zero,L.Quaternion.Identity,2*M87GalaxyRadius);
            H.Renderer(galaxy.gameObject,sphere,galaxyMaterial);
            double yaw=35*Math.PI/180,pitch=15*Math.PI/180;
            var outward=new CosmicVector(Math.Cos(pitch)*Math.Sin(yaw),Math.Sin(pitch),Math.Cos(pitch)*Math.Cos(yaw));
            CosmicVector side=CosmicVector.Cross(outward,new CosmicVector(0,1,0)).Normalized;
            CosmicVector axis=(outward*Math.Cos(CosmicM87Stage.ViewAngle)+side*Math.Sin(CosmicM87Stage.ViewAngle)).Normalized;
            CosmicRotation rotation=CosmicRotation.FromAxes(side,axis);
            double unit=CosmicM87Stage.TrueLength/M87JetUnits;
            float flow=(float)(CosmicM87Stage.ApparentAlongJet*CosmicBinaryBlackHoleStage.SpeedOfLight*CosmicEventsScript.Year/unit);
            Material jetMaterial=H.ShaderMaterial(MaterialFolder+"/M87Jet.mat","M87Jet",CosmicScaleSceneBuilder.ShaderPath(CosmicShaderKind.BlackHole));
            // 細く（根元 1 単位 = 約 19 光年、先で約 400 光年）、明るさは控えめ。ビーミングは見た目用の値（CosmicScale のジェットと同じ程度）で、
            // 塊の本当の速さ（0.99）にすると、ほぼ正面から見るので数十倍に明るくなり白い円錐に飛んだ（2026-10-06 の撮影）。
            H.Apply(jetMaterial,33,2,79,new Vector4(M87JetUnits,1f,0.02f,2),new Vector4(0.35f,flow,300f,3),Vector4.zero,new Vector4(0.6f,0,0,0));
            jetMaterial.renderQueue=2958;EditorUtility.SetDirty(jetMaterial);
            L.Transform jet=H.Logical(root.transform,"M87 Jet",L.Vector3.Zero,rotation.ToLogical(),2*CosmicM87Stage.TrueLength);
            H.Renderer(jet.gameObject,sphere,jetMaterial);
            Mesh quad=AssetDatabase.LoadAssetAtPath<Mesh>(H.QuadMeshPath);
            Material coreMaterial=H.ShaderMaterial(MaterialFolder+"/M87Core.mat","M87Core",H.GlowShaderPath);
            H.Apply(coreMaterial,31,0,0,new Vector4(1f,0.92f,0.8f,8f),new Vector4(10,4000,8000,0),Vector4.zero,Vector4.zero);EditorUtility.SetDirty(coreMaterial);
            L.Transform core=H.Logical(root.transform,"M87 Core",L.Vector3.Zero,L.Quaternion.Identity,CosmicEventsScript.LightYear);
            H.Renderer(core.gameObject,quad,coreMaterial);
            Material knotMaterial=H.ShaderMaterial(MaterialFolder+"/M87Knot.mat","M87Knot",H.GlowShaderPath);
            H.Apply(knotMaterial,32,0,0,new Vector4(0.7f,0.85f,1f,5f),new Vector4(7,4000,8000,0),Vector4.zero,Vector4.zero);EditorUtility.SetDirty(knotMaterial);
            L.Transform knot=H.Logical(root.transform,"M87 Knot",CosmicMath.Vector(axis*CosmicM87Stage.KnotStart),L.Quaternion.Identity,30*CosmicEventsScript.LightYear);
            H.Renderer(knot.gameObject,quad,knotMaterial);
            stage.Configure(knot,32,31,30,M87GalaxyRadius,new Vector3((float)axis.X,(float)axis.Y,(float)axis.Z));
            EditorUtility.SetDirty(stage);
            return 4;
        }

        /// <summary>小さい方のブラックホール（約 1.5 億太陽質量）の表示の拡大率（実際の大きさでは主の円盤に比べて見えない）。</summary>
        public const double Oj287SecondaryMass=1.5e8*CosmicBinaryBlackHoleStage.SolarMass,Oj287SecondaryExaggeration=30;

        /// <summary>
        /// OJ 287 の場面: 主のブラックホール（CosmicScale の OJ 287 の見た目: 円盤とジェット）と、小さい方のブラックホール（円盤なし、拡大）とその光点、
        /// 円盤を通るときの閃光の光点。
        /// </summary>
        private static int BuildOj287(L.Transform root,Mesh sphere,CosmicOj287Stage stage){
            CosmicEntry entry=CosmicCatalog.Find("OJ287");
            CosmicLook look=CosmicScaleLooks.For(entry);
            Material primaryMaterial=Body("Oj287Primary",20,CosmicShaderKind.BlackHole,look,0);
            L.Transform primary=H.Logical(root.transform,"OJ 287 Primary",L.Vector3.Zero,L.Quaternion.Identity,entry.DiameterMeters*entry.Extent*CosmicScaleLooks.BlackHoleLensScale);
            H.Renderer(primary.gameObject,sphere,primaryMaterial);
            int count=1;
            if(look.JetLengthRs>0){
                Material jetMaterial=H.ShaderMaterial(MaterialFolder+"/Oj287Jet.mat","Oj287Jet",CosmicScaleSceneBuilder.ShaderPath(CosmicShaderKind.BlackHole));
                H.Apply(jetMaterial,20,2,look.Seed,look.JetP0,look.JetP1,look.JetP2,look.JetP3);
                jetMaterial.renderQueue=look.JetRenderQueue;EditorUtility.SetDirty(jetMaterial);
                L.Transform jet=H.Logical(root.transform,"OJ 287 Jet",L.Vector3.Zero,L.Quaternion.Identity,entry.RadiusMeters*look.JetLengthRs*2);
                H.Renderer(jet.gameObject,sphere,jetMaterial);
                count++;
            }
            CosmicLook small=CosmicScaleLooks.For(entry);
            small.P0.x=CosmicBinaryBlackHoleStage.BoundaryRadii;small.P1.y=0;small.JetLengthRs=0;
            small.P2.w=Mathf.Min(small.P2.w,CosmicBinaryBlackHoleStage.BoundaryRadii*0.9f);
            Material secondaryMaterial=Body("Oj287Secondary",21,CosmicShaderKind.BlackHole,small,0);
            double secondaryScale=CosmicBinaryBlackHoleStage.Scale(Oj287SecondaryMass)*Oj287SecondaryExaggeration;
            L.Vector3 start=CosmicMath.Vector(CosmicOj287Stage.Position(0));
            L.Transform secondary=H.Logical(root.transform,"OJ 287 Secondary",start,L.Quaternion.Identity,secondaryScale);
            H.Renderer(secondary.gameObject,sphere,secondaryMaterial);
            Mesh quad=AssetDatabase.LoadAssetAtPath<Mesh>(H.QuadMeshPath);
            Material glowMaterial=H.ShaderMaterial(MaterialFolder+"/Oj287SecondaryGlow.mat","Oj287SecondaryGlow",H.GlowShaderPath);
            H.Apply(glowMaterial,21,0,0,new Vector4(0.75f,0.85f,1f,2.5f),new Vector4(5,3,8,0),Vector4.zero,Vector4.zero);EditorUtility.SetDirty(glowMaterial);
            L.Transform glow=H.Logical(root.transform,"OJ 287 Secondary Glow",start,L.Quaternion.Identity,secondaryScale);
            H.Renderer(glow.gameObject,quad,glowMaterial);
            Material flareMaterial=H.ShaderMaterial(MaterialFolder+"/Oj287Flare.mat","Oj287Flare",H.GlowShaderPath);
            H.Apply(flareMaterial,22,0,0,new Vector4(0.85f,0.92f,1f,9f),new Vector4(48,4000,8000,0),Vector4.zero,Vector4.zero);EditorUtility.SetDirty(flareMaterial);
            L.Transform flare=H.Logical(root.transform,"OJ 287 Flare",start,L.Quaternion.Identity,secondaryScale);
            H.Renderer(flare.gameObject,quad,flareMaterial);
            stage.Configure(secondary,glow,flare,21,22);
            EditorUtility.SetDirty(stage);
            return count+3;
        }

        /// <summary>格子のメッシュの輪の数・周の分割・最も内側の半径（物体の単位、半径 1）。輪の半径は等比（中心ほど細かい。中心の波長は外側より短い）。</summary>
        public const int GridRings=400,GridSegments=360;
        public const float GridInnerRadius=0.005f;

        /// <summary>時空の格子のメッシュ（物体の XZ 面、半径 1、中心は穴なしの扇で閉じる）。揺れの分だけ上下に余裕を持たせた境界。</summary>
        public static Mesh CreateGrid(int rings,int segments,float inner){
            var vertices=new Vector3[1+(rings+1)*(segments+1)];var uvs=new Vector2[vertices.Length];
            vertices[0]=Vector3.zero;uvs[0]=Vector2.zero;
            for(int i=0;i<=rings;i++){
                float r=inner*Mathf.Pow(1f/inner,(float)i/rings);
                for(int j=0;j<=segments;j++){
                    float a=2*Mathf.PI*j/segments;
                    int v=1+i*(segments+1)+j;
                    vertices[v]=new Vector3(r*Mathf.Cos(a),0,r*Mathf.Sin(a));
                    uvs[v]=new Vector2(r,(float)j/segments);
                }
            }
            var triangles=new int[segments*3+rings*segments*6];
            int t=0;
            for(int j=0;j<segments;j++){triangles[t++]=0;triangles[t++]=1+j+1;triangles[t++]=1+j;}
            for(int i=0;i<rings;i++){
                for(int j=0;j<segments;j++){
                    int a=1+i*(segments+1)+j,b=a+segments+1;
                    triangles[t++]=a;triangles[t++]=a+1;triangles[t++]=b;
                    triangles[t++]=b;triangles[t++]=a+1;triangles[t++]=b+1;
                }
            }
            var mesh=new Mesh{name="CosmicSpacetimeGrid",indexFormat=UnityEngine.Rendering.IndexFormat.UInt32};
            mesh.vertices=vertices;mesh.uv=uvs;mesh.triangles=triangles;
            var normals=new Vector3[vertices.Length];for(int i=0;i<normals.Length;i++){normals[i]=Vector3.up;}
            mesh.normals=normals;
            mesh.bounds=new Bounds(Vector3.zero,new Vector3(2,0.4f,2));
            return mesh;
        }

        /// <summary>かに星雲のパルサーの半径（m）。</summary>
        public const double CrabPulsarRadius=10e3,CrabPulsarMassSolar=1.4;

        private static Material Body(string name,int index,CosmicShaderKind kind,CosmicLook look,int slab){
            Material material=H.ShaderMaterial(MaterialFolder+"/"+name+".mat",name,CosmicScaleSceneBuilder.ShaderPath(kind));
            H.Apply(material,index,look.Kind,look.Seed,look.P0,look.P1,look.P2,look.P3);
            if(slab>0){Vector4 body=material.GetVector("_CosmicBody");body.w=slab;material.SetVector("_CosmicBody",body);}
            material.renderQueue=look.RenderQueue>0?look.RenderQueue:-1;
            EditorUtility.SetDirty(material);
            return material;
        }

        private static void ConfigureHud(Scene scene,CosmicEventsDirector director){
            GameObject g=H.RootObject(scene,"CosmicEvents HUD");
            var document=g.GetComponent<UIDocument>();if(document==null){document=g.AddComponent<UIDocument>();}
            PanelSettings panel=AssetDatabase.LoadAssetAtPath<PanelSettings>(H.PanelPath);
            if(panel==null){throw new InvalidOperationException("HUD の PanelSettings がありません（CosmicHierarchy の Scene を先に生成してください）: "+H.PanelPath);}
            document.panelSettings=panel;
            var hud=g.GetComponent<CosmicEventsHud>();if(hud==null){hud=g.AddComponent<CosmicEventsHud>();}
            hud.Configure(director);EditorUtility.SetDirty(hud);EditorUtility.SetDirty(document);
        }

        private static AudioSource ConfigureMusic(Scene scene){
            AudioSource source=Source(scene,"CosmicEvents Music");
            source.loop=true;source.volume=0.4f;
            source.clip=CosmicScaleSceneBuilder.Load<AudioClip>(MusicPath);
            EditorUtility.SetDirty(source);
            return source;
        }

        private static AudioSource Source(Scene scene,string id){
            GameObject g=H.RootObject(scene,id);
            var source=g.GetComponent<AudioSource>();if(source==null){source=g.AddComponent<AudioSource>();}
            source.playOnAwake=false;source.spatialBlend=0;
            EditorUtility.SetDirty(source);
            return source;
        }
    }
}
