using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;
using UnityEngine.UIElements;
using Omni.BatchRendering;
using Omni.Observer;
using L=Omni.Logical;

namespace Omni.CosmicScale.Editor{
    /// <summary>
    /// Assets/Omni/Demo/CosmicScale/CosmicHierarchy.unity を、役割 ID（CosmicScaleGeneratedRole）ごとの差分で生成・更新します（GUID を保持）。
    /// CosmicHierarchyAutomation の build コマンドから呼ばれます。MenuItem は追加しません。
    /// 構成: LogicalWorld の下に階層のノード（CosmicHierarchyCatalog の親子のまま、Unity の親子 = Logical の親子）。各ノードは向きを持たない枠で、
    /// 本体（球・恒星・ブラックホール・体積）、光点、軌道線、境界の殻をその子に置きます。見た目の定数は CosmicScale と同じ CosmicScaleLooks を使います。
    /// URP のライトは使いません（月・地球は地球から太陽への実際の向きの global で照らす）。
    /// </summary>
    public static class CosmicHierarchySceneBuilder{
        public const string Folder=CosmicScaleSceneBuilder.Folder;
        public const string ScenePath=Folder+"/CosmicHierarchy.unity";
        public const string MaterialFolder=Folder+"/Materials/Hierarchy";
        public const string RingMeshPath=Folder+"/Meshes/CosmicOrbitRing.asset";
        public const string QuadMeshPath=Folder+"/Meshes/CosmicGlowQuad.asset";
        public const string PanelPath=Folder+"/UI/CosmicHierarchyPanel.asset";
        public const string PostProcessPath=Folder+"/Configuration/HierarchyPostProcess.asset";
        /// <summary>BGM（wipics「Outer Space Loop」、CC0、OpenGameArt。配布元の MP3 からエンコーダーの前後の無音を除いて OGG へ変換）。</summary>
        /// <summary>
        /// BGM（Outer Space Loop、CC0）。元のファイルは終わりに 1.26 秒の無音があり、ループのたびに途切れたので、曲が繰り返す区切り
        /// （1.974 秒 → 49.967 秒、波形の継ぎ目が最も滑らかな標本）で切り出した outer_space_seamless.ogg（47.99 秒）をループします（2026-10-06）。
        /// </summary>
        public const string MusicPath=Folder+"/Audio/outer_space_seamless.ogg";
        public const string OrbitShaderPath=CosmicScaleSceneBuilder.ShaderFolder+"/CosmicOrbitLine.shader";
        public const string GlowShaderPath=CosmicScaleSceneBuilder.ShaderFolder+"/CosmicPointGlow.shader";
        public const string ShellShaderPath=CosmicScaleSceneBuilder.ShaderFolder+"/CosmicBoundaryShell.shader";
        public const string LensShaderPath=CosmicScaleSceneBuilder.ShaderFolder+"/CosmicLensingBlackHole.shader";
        public const string CloudShaderPath=CosmicScaleSceneBuilder.ShaderFolder+"/CosmicPointCloud.shader";
        public const string PlungeShaderPath=CosmicScaleSceneBuilder.ShaderFolder+"/CosmicPlunge.shader";
        public const string RelativityShaderPath=CosmicScaleSceneBuilder.ShaderFolder+"/CosmicRelativity.shader";
        public const string SkyShaderPath=CosmicScaleSceneBuilder.ShaderFolder+"/CosmicHierarchySky.shader";
        public const string SkyBakeShaderPath=CosmicScaleSceneBuilder.ShaderFolder+"/CosmicHierarchySkyBake.shader";
        public const string StarMapPath=CosmicScaleSceneBuilder.Folder+"/Data/HierarchySgrAStarMap.asset";
        public const string WebSamplePath=CosmicScaleSceneBuilder.Folder+"/Editor/CosmicWebSample.compute";
        /// <summary>カタログを変換した小さなバイナリ（Tools/Build-CosmicHierarchyCatalogs.py が作る）。</summary>
        public const string StarDataPath=Folder+"/Data/HierarchyStars.bytes",GalaxyDataPath=Folder+"/Data/HierarchyGalaxies.bytes";
        /// <summary>手続き生成の点の数とシード（推定の点群）。</summary>
        public const int MilkyWayPointCount=40000,WebPointCount=30000,MilkyWaySeed=7,WebSeed=11;
        /// <summary>網の点を置く外側の半径（体積の q）。外縁の CMB の殻と一様な減光の切れ目（0.94〜1）には置きません。</summary>
        private const float WebOuterRadius=0.93f;
        /// <summary>観測可能な宇宙の体積の密度（材質の P1.w、CosmicScale は 1.6）と明るさ（P0.w、CosmicScale は 1.0）。</summary>
        private const float UniverseDensity=0.6f,UniverseBrightness=1.0f;
        /// <summary>網目の淡い光の、銀河 1 つあたりの半径（pc）。重なって網目のなめらかな光になる大きさ（3 Mpc、壁とフィラメントの太さ程度）。</summary>
        public const float GalaxyGlowParsecs=3.0e6f;
        /// <summary>グレアを付ける恒星（基準の等級より何等明るいか）と芯の倍率、銀河の形の拡大率（推定の直径の何倍で描くか）。</summary>
        public const float GlareMagnitudes=4,GlareGain=2.5f,GalaxyShapeScale=4;
        /// <summary>銀河団の光（団内の光と高温ガスの表現）の色と明るさ、β モデルの芯の半径（団の半径の割合）。</summary>
        public static readonly Vector4 ClusterGlowColor=new Vector4(0.78f,0.85f,1.0f,0.6f);
        public const float ClusterCoreFraction=0.12f;
        /// <summary>銀河団の光の見かけの半径の下限（画素）。</summary>
        public const float ClusterMinimumPixels=22;
        /// <summary>
        /// Bloom の強さと広がり（しきい値 1）。眩しさは明るい星と降着円盤の発光を上げて出し、Bloom は少しだけ強めます
        /// （0.8 にすると、ラニアケアなどの大きな体積が白くにじんで説明の文字が読みにくくなった。2026-10-05）。
        /// </summary>
        public const float BloomIntensity=0.55f,BloomScatter=0.75f;
        /// <summary>点群の基準の等級（光束 1 の見かけの等級）の上限と、間引きの閾値（光束）。</summary>
        public const float StarReferenceLimit=8.5f,MilkyWayReferenceLimit=16.4f,GalaxyReferenceLimit=12.5f,WebReferenceLimit=24f,PointThreshold=0.04f;
        /// <summary>保存する Scene の時刻（2026-01-01 00:00 UTC）。実行時は起動時の時刻から始めます。</summary>
        /// <summary>Scene に保存する配置と星図を作る時刻（再生の既定の開始時刻と同じ。土星の環の光の向きもこの時刻の太陽から決める）。</summary>
        public static readonly DateTime BuildEpoch=CosmicHierarchyDirector.DefaultEpoch;
        /// <summary>重力レンズの境界の球の半径と、厳密に曲げる範囲（シュバルツシルト半径 Rs の倍数）。カメラ（30 Rs）は球の内側です。</summary>
        public const float LensBoundaryRs=80,LensCoreRs=36;
        private const string ObserverRole="RadialObserverRig";
        private static readonly HashSet<Transform> s_Touched=new HashSet<Transform>();

        public static string Build(){
            if(EditorApplication.isPlaying||EditorApplication.isCompiling){throw new InvalidOperationException("Play とコンパイルの終了が必要です。");}
            Scene previous=SceneManager.GetActiveScene();
            foreach(string dir in new[]{"Configuration","Materials/Hierarchy","Meshes","UI"}){Directory.CreateDirectory(Folder+"/"+dir);}
            // include を後から書いたシェーダーは「include を開けない」エラーのまま残ることがあるので、生成の前に取り込み直します。
            foreach(string path in new[]{OrbitShaderPath,GlowShaderPath,ShellShaderPath,LensShaderPath,CloudShaderPath,PlungeShaderPath,RelativityShaderPath,SkyShaderPath,SkyBakeShaderPath}){AssetDatabase.ImportAsset(path,ImportAssetOptions.ForceUpdate);}
            Scene scene=SceneManager.GetSceneByPath(ScenePath);
            bool opened=false;
            if(!scene.IsValid()){
                if(File.Exists(ScenePath)){scene=EditorSceneManager.OpenScene(ScenePath,OpenSceneMode.Additive);}
                else{scene=EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,NewSceneMode.Additive);EditorSceneManager.SaveScene(scene,ScenePath);}
                opened=true;
            }
            if(scene.isDirty){throw new InvalidOperationException("CosmicHierarchy に未保存の変更があります。保存または破棄してから生成してください。");}
            try{
                SceneManager.SetActiveScene(scene);
                string report=Populate(scene);
                EditorSceneManager.MarkSceneDirty(scene);
                if(!EditorSceneManager.SaveScene(scene)){throw new InvalidOperationException("CosmicHierarchy の保存に失敗しました。");}
                AssetDatabase.SaveAssets();
                report+="\n"+Omni.Editor.BatchRendering.RadialSceneBrgEditorIntegration.PrepareLoadedSceneSidecarsForAutomation();
                Debug.Log("[CosmicHierarchy] Scene を生成しました。\n"+report);
                return report;
            }finally{
                if(previous.IsValid()&&previous.isLoaded&&previous!=scene){SceneManager.SetActiveScene(previous);}
                if(opened&&!scene.isDirty&&previous!=scene&&SceneManager.sceneCount>1){EditorSceneManager.CloseScene(scene,true);}
            }
        }

        /// <summary>生成の始め（作り直した生成子の記録を消す。Sweep が記録に無い生成子を消す）。CosmicEventsSceneBuilder と共有します。</summary>
        internal static void BeginGeneration(){s_Touched.Clear();}

        private static string Populate(Scene scene){
            s_Touched.Clear();
            Mesh sphere=AssetDatabase.LoadAssetAtPath<Mesh>(CosmicScaleSceneBuilder.SphereMeshPath);
            if(sphere==null){sphere=CosmicScaleSceneBuilder.SaveAsset(CosmicScaleMeshBuilder.CreateSphere(CosmicScaleSceneBuilder.SphereLongitudeSegments,CosmicScaleSceneBuilder.SphereLatitudeSegments,"CosmicSphere"),CosmicScaleSceneBuilder.SphereMeshPath);}
            Mesh ring=CosmicScaleSceneBuilder.SaveAsset(CreateRing(1024,0.82f,1.18f),RingMeshPath);
            Mesh quad=CosmicScaleSceneBuilder.SaveAsset(CreateQuad(),QuadMeshPath);
            GameObject worldObject=RootObject(scene,"LogicalWorld");
            if(worldObject.GetComponent<L.Transform>()==null){worldObject.AddComponent<L.Transform>();}
            Transform world=worldObject.transform;
            CosmicHierarchyModel model=CosmicHierarchyModel.Default;
            double t=CosmicOrbit.SecondsSinceJ2000(BuildEpoch);
            int count=CosmicHierarchyCatalog.Count;
            var nodes=new L.Transform[count];var bodies=new L.Transform[count];
            int glows=0,volumes=0;
            for(int i=0;i<count;i++){
                CosmicNode node=CosmicHierarchyCatalog.All[i];
                int parent=model.Parent(i);
                Transform parentTransform=parent<0?world:nodes[parent].transform;
                L.Transform system=Logical(parentTransform,node.Id,CosmicMath.Vector(model.LocalPosition(i,t)),L.Quaternion.Identity,1);
                nodes[i]=system;
                L.Transform body=null;
                switch(node.Visual){
                    case CosmicNodeVisual.Planet:{
                        CosmicEntry entry=CosmicCatalog.Find(node.Id);
                        CosmicLook look=CosmicScaleLooks.For(entry);
                        // 地球と月の自転は本体の向き（グリニッジ恒星時）で描くので、シェーダーの表示上の自転は止めます（ガス惑星は帯の流れなのでそのまま）。
                        if(look.Shader==CosmicShaderKind.Planet){look.P0.x=0;}
                        body=Logical(system.transform,node.Id+" Body",L.Vector3.Zero,model.Rotation(i,t).ToLogical(),node.Diameter);
                        Renderer(body.gameObject,sphere,BodyMaterial(i,node.Id,CosmicScaleSceneBuilder.ShaderPath(look.Shader),look));
                        if(entry.HasRings){AddRings(system.transform,sphere,i,entry,look,model.Rotation(i,t),model.LocalPosition(i,t));}
                        break;
                    }
                    case CosmicNodeVisual.Star:{
                        CosmicLook look=CosmicScaleLooks.For(CosmicCatalog.Find("Sun"));
                        body=Logical(system.transform,node.Id+" Body",L.Vector3.Zero,model.Rotation(i,t).ToLogical(),node.Diameter);
                        Renderer(body.gameObject,sphere,BodyMaterial(i,node.Id,CosmicScaleSceneBuilder.ShaderPath(CosmicShaderKind.Star),look));
                        // コロナの殻は恒星と同じ位置・向きで、直径 × CoronaRatio の Scale を持つ別の Logical Transform にします
                        // （Unity の子の localScale にすると、殻が物体空間へ戻す視点に子の倍率が入らず、光が縁からずれる。CosmicScale と同じ対処）。
                        L.Transform corona=Logical(system.transform,node.Id+" Corona",L.Vector3.Zero,model.Rotation(i,t).ToLogical(),node.Diameter*look.CoronaRatio);
                        Material coronaMaterial=ShaderMaterial(MaterialFolder+"/"+node.Id+"Corona.mat",node.Id+"Corona",CosmicScaleSceneBuilder.CoronaShaderPath);
                        Apply(coronaMaterial,i,0,look.Seed,look.CoronaP0,look.CoronaP1,look.CoronaP2,Vector4.zero);
                        coronaMaterial.renderQueue=look.CoronaRenderQueue;EditorUtility.SetDirty(coronaMaterial);
                        Renderer(corona.gameObject,sphere,coronaMaterial);
                        break;
                    }
                    case CosmicNodeVisual.BlackHole:{
                        CosmicLook look=CosmicScaleLooks.For(CosmicCatalog.Find("SgrA"));
                        look.P0.x=LensBoundaryRs;look.P2.w=LensCoreRs;
                        // 円盤は突入の場面（CosmicPlungeShading.hlsl）と同じ薄い円盤（3〜12 Rs、同じ温度と明るさ）にして、最後の場面から突入へ
                        // 切り替えるときに見た目が跳ばないようにします（CosmicScale のいて座A* は厚い高温ガスの殻）。明るさは控えめで、
                        // 後ろの天体が曲がって見えるアインシュタインリングが主役のまま。
                        look.P0.y=CosmicHierarchyDirector.PlungeDiskInner;look.P0.z=CosmicHierarchyDirector.PlungeDiskOuter;look.P0.w=0;
                        look.P1.x=CosmicHierarchyDirector.PlungeDiskTemperature;look.P1.y=CosmicHierarchyDirector.PlungeDiskBrightness;
                        // 境界の球の直径 = 2 × 境界の半径（Rs）× Rs = 境界の半径 × 事象の地平面の直径。
                        body=Logical(system.transform,node.Id+" Body",L.Vector3.Zero,model.Rotation(i,t).ToLogical(),node.Diameter*LensBoundaryRs);
                        Material material=BodyMaterial(i,node.Id,LensShaderPath,look);
                        Renderer(body.gameObject,sphere,material);
                        // LightMode "CosmicLens" は CosmicLensPass の RendererList で描くので、Scene BRG の自動所有から外して通常の MeshRenderer に残します。
                        if(body.GetComponent<RadialSceneBatchRendererExclusion>()==null){body.gameObject.AddComponent<RadialSceneBatchRendererExclusion>();}
                        break;
                    }
                    case CosmicNodeVisual.Galaxy:
                    case CosmicNodeVisual.Structure:
                    case CosmicNodeVisual.Universe:{
                        CosmicLook look=VolumeLook(node.Id);
                        body=Logical(system.transform,node.Id+" Body",L.Vector3.Zero,model.Rotation(i,t).ToLogical(),node.Diameter);
                        Material volumeMaterial=BodyMaterial(i,node.Id,CosmicScaleSceneBuilder.ShaderPath(CosmicShaderKind.Volume),look);
                        // CosmicScale と1対1に対応する体積は、CosmicScale と同じ焼いた密度（CosmicVolumeAtlas）を引きます。焼かない解析的な経路は
                        // 歩ごとにノイズを引いて最後まで歩くので、画面を大きく占めると重い（観測可能な宇宙を外から見る場面が Player で 32.7 ms、2026-10-03）。
                        Vector4 bodyCode=volumeMaterial.GetVector("_CosmicBody");bodyCode.w=BakedVolumeCode(node.Id);volumeMaterial.SetVector("_CosmicBody",bodyCode);
                        EditorUtility.SetDirty(volumeMaterial);
                        if(node.Visual==CosmicNodeVisual.Structure){
                            // 超銀河団・複合体は手続き生成の網目の体積を描きません（実際の銀河の分布と無関係で、点が浮いて見えた。2026-10-05 のユーザー指摘）。
                            // 網目の淡い光は銀河の点群の2枚目（GalaxyCloudGlow）が実際の銀河から描きます。
                            var oldRenderer=body.GetComponent<MeshRenderer>();if(oldRenderer!=null){UnityEngine.Object.DestroyImmediate(oldRenderer);}
                            var oldFilter=body.GetComponent<MeshFilter>();if(oldFilter!=null){UnityEngine.Object.DestroyImmediate(oldFilter);}
                            break;
                        }
                        Renderer(body.gameObject,sphere,volumeMaterial);
                        volumes++;
                        break;
                    }
                }
                bodies[i]=body;
                if(GlowOf(node,out Vector4 color,out float pixels)){
                    L.Transform glow=Logical(system.transform,node.Id+" Glow",L.Vector3.Zero,L.Quaternion.Identity,node.Diameter);
                    Material material=ShaderMaterial(MaterialFolder+"/"+node.Id+"Glow.mat",node.Id+"Glow",GlowShaderPath);
                    Apply(material,i,0,0,color,new Vector4(pixels,2,6,0),Vector4.zero,Vector4.zero);
                    EditorUtility.SetDirty(material);
                    Renderer(glow.gameObject,quad,material);
                    glows++;
                }
                // 銀河団: 団の見かけの半径に広がる淡い光（CosmicPointGlow の銀河団の形）。
                if(CosmicHierarchyCatalog.IsCluster(node.Id)){
                    L.Transform halo=Logical(system.transform,node.Id+" Cluster Glow",L.Vector3.Zero,L.Quaternion.Identity,node.Diameter);
                    Material material=ShaderMaterial(MaterialFolder+"/"+node.Id+"ClusterGlow.mat",node.Id+"ClusterGlow",GlowShaderPath);
                    Apply(material,i,0,0,ClusterGlowColor,new Vector4(1,0,0,0),new Vector4(1,ClusterCoreFraction,ClusterMinimumPixels,0),Vector4.zero);
                    EditorUtility.SetDirty(material);
                    Renderer(halo.gameObject,quad,material);
                    glows++;
                }
            }
            var lines=new L.Transform[CosmicHierarchyModel.OrbitLineCount];
            for(int line=0;line<lines.Length;line++){
                string id=CosmicHierarchyModel.OrbitLineIds[line];
                L.Transform parent=nodes[CosmicHierarchyCatalog.IndexOf(CosmicHierarchyModel.OrbitLineParents[line])];
                L.Transform pose=Logical(parent.transform,id,L.Vector3.Zero,L.Quaternion.Identity,1);
                CosmicOrbitLinePlacement placement=model.OrbitLine(line,t);
                CosmicHierarchyDirector.WriteOrbitLine(pose,placement);
                Material material=ShaderMaterial(MaterialFolder+"/"+id+".mat",id,OrbitShaderPath);
                Vector4 color=line switch{0=>new Vector4(0.75f,0.82f,0.95f,0.55f),1=>new Vector4(0.4f,0.7f,1.0f,0.6f),_=>new Vector4(1.0f,0.82f,0.45f,0.6f)};
                Apply(material,CosmicHierarchyModel.OrbitLineStateIndex(line),0,0,color,new Vector4((float)placement.AxisRatio,0,0,0),Vector4.zero,Vector4.zero);
                EditorUtility.SetDirty(material);
                Renderer(pose.gameObject,ring,material);
                lines[line]=pose;
            }
            for(int shell=0;shell<CosmicHierarchyModel.ShellCount;shell++){
                CosmicShellPlacement placement=model.Shell(shell);
                L.Transform parent=nodes[CosmicHierarchyCatalog.IndexOf(placement.NodeId)];
                double radius=placement.Radius;
                L.Transform pose=Logical(parent.transform,placement.Id,L.Vector3.Zero,placement.Rotation.ToLogical(),2*radius);
                Material material=ShaderMaterial(MaterialFolder+"/"+placement.Id+".mat",placement.Id,ShellShaderPath);
                CosmicVector axes=placement.Axes*(0.5/radius);
                Apply(material,CosmicHierarchyModel.ShellStateIndex(shell),0,0,new Vector4(0.45f,0.75f,1.0f,0.5f),Vector4.zero,new Vector4((float)axes.X,(float)axes.Y,(float)axes.Z,0),Vector4.zero);
                EditorUtility.SetDirty(material);
                Renderer(pose.gameObject,sphere,material);
            }
            int clouds=ConfigureClouds(model,nodes);
            L.Transform[] flybys=ConfigureFlybys(world,sphere,out L.Transform[] flybyCoronas,out float[] flybyCoronaRatios);
            L.Transform cameraPose=Logical(world,"Main Camera",L.Vector3.Zero,L.Quaternion.Identity,1);
            Camera camera=ConfigureCamera(cameraPose.gameObject);
            var state=new CosmicHierarchyState();
            CosmicHierarchyShot.Evaluate(model,0,t,0,0,state);
            cameraPose.LocalPosition=state.CameraPosition;cameraPose.LocalRotation=state.CameraRotation.ToLogical();cameraPose.SyncUnityTransform();
            GameObject directorObject=RootObject(scene,"CosmicHierarchy Director");
            var director=directorObject.GetComponent<CosmicHierarchyDirector>();if(director==null){director=directorObject.AddComponent<CosmicHierarchyDirector>();}
            director.Configure(cameraPose,camera,nodes,bodies,lines);
            director.ConfigureFlybys(flybys,flybyCoronas,flybyCoronaRatios);
            Texture2D starMap=BakeStarMap(model,t);
            director.ConfigureSky(starMap);
            director.ConfigureStarMapSources(AssetDatabase.LoadAssetAtPath<Mesh>(CloudMeshPath(1)),AssetDatabase.LoadAssetAtPath<Mesh>(CloudMeshPath(0)),t);
            CosmicHierarchyDirector.ApplyStarMap(starMap);
            ComputeShader volumeBake=CosmicScaleSceneBuilder.Load<ComputeShader>(CosmicScaleSceneBuilder.VolumeBakePath);
            director.ConfigureVolumeBake(volumeBake);
            CosmicVolumeAtlas.EnsureBaked(volumeBake);
            var lens=directorObject.GetComponent<CosmicLensPass>();if(lens==null){lens=directorObject.AddComponent<CosmicLensPass>();}
            lens.ConfigureEditMode(false);
            Material plunge=ShaderMaterial(MaterialFolder+"/Plunge.mat","Plunge",PlungeShaderPath);EditorUtility.SetDirty(plunge);
            lens.ConfigurePlunge(plunge);
            Material relativity=ShaderMaterial(MaterialFolder+"/Relativity.mat","Relativity",RelativityShaderPath);EditorUtility.SetDirty(relativity);
            lens.ConfigureRelativity(relativity);EditorUtility.SetDirty(lens);
            var acceptance=directorObject.GetComponent<CosmicHierarchyPlayerAcceptance>();if(acceptance==null){acceptance=directorObject.AddComponent<CosmicHierarchyPlayerAcceptance>();}
            acceptance.Configure(director);EditorUtility.SetDirty(acceptance);
            var recorder=directorObject.GetComponent<CosmicHierarchyRecorder>();if(recorder==null){recorder=directorObject.AddComponent<CosmicHierarchyRecorder>();}
            recorder.Configure(director);EditorUtility.SetDirty(recorder);
            ConfigureHud(scene,director);
            Volume volume=ConfigurePostProcess(scene);
            AudioSource music=ConfigureMusic(scene);
            director.ConfigurePresentation(volume,music,ConfigureObserver(scene,camera.GetComponent<RadialCamera>()));
            EditorUtility.SetDirty(director);
            int swept=Sweep(world);
            RenderSettings.fog=false;RenderSettings.ambientMode=AmbientMode.Flat;RenderSettings.ambientLight=Color.black;
            // 空はデータと一致させます: 架空の星の CosmicSky ではなく、天の川の淡い光だけの CosmicHierarchySky（星はすべて点群）。
            Material sky=ShaderMaterial(MaterialFolder+"/Sky.mat","Sky",SkyShaderPath);EditorUtility.SetDirty(sky);
            RenderSettings.skybox=sky;RenderSettings.sun=null;
            // 淡い光の小さな地図を描く材質（Play 中だけ使う。Edit モードは視線を直接積分する）。
            Material skyBake=ShaderMaterial(MaterialFolder+"/SkyBake.mat","SkyBake",SkyBakeShaderPath);EditorUtility.SetDirty(skyBake);
            director.ConfigureSkyBake(skyBake);EditorUtility.SetDirty(director);
            CosmicHierarchyDirector.WriteGlobals(model,state,0,new Vector4[CosmicScaleDirector.MaxBodies]);
            return FormattableString.Invariant($"nodes={count}; volumes={volumes}; glows={glows}; orbitLines={lines.Length}; shells={CosmicHierarchyModel.ShellCount}; cloudPoints={clouds}; swept={swept}");
        }

        /// <summary>
        /// 点群（内部構造）: 恒星（BSC5、太陽中心）、天の川（推定）、銀河（2MRS、観測者中心）、宇宙の網（推定）。メッシュはデータから作って保存します（実行時に解析しない）。
        /// 材質の定数: P0 = (物体空間の 1 が何 pc、基準の絶対等級、点の半径 画素、明るさ)、P1 = (基準のずらし 等級、固定の限界等級)。
        /// </summary>
        private static int ConfigureClouds(CosmicHierarchyModel model,L.Transform[] nodes){
            var stars=CosmicHierarchyCatalogData.ReadStars(File.ReadAllBytes(StarDataPath));
            var galaxies=CosmicHierarchyCatalogData.ReadGalaxies(File.ReadAllBytes(GalaxyDataPath));
            var points=new[]{
                CosmicHierarchyCatalogData.StarPoints(stars),
                CosmicHierarchyCatalogData.MilkyWayPoints(MilkyWayPointCount,MilkyWaySeed,stars),
                CosmicHierarchyCatalogData.GalaxyPoints(galaxies),
                WebPointsOnVolume(model,WebPointCount,WebSeed),
            };
            // 基準の等級（露出）はカメラの距離に合わせて上げ、下限と上限で止めます（CosmicPointCloudShading.hlsl）。恒星の下限は肉眼の限界 6.5 等。
            // 上限は、その点群を外から見たときに白く飛ばない面輝度になる値（撮影で決めた。天の川は円盤の外へ出た場面 約 30 kpc の露出）。
            var p0=new[]{new Vector4(5000,0,3.0f,1.4f),new Vector4(25000,-3,2.6f,1.0f),new Vector4(4e8f,-24,3.0f,1.2f),new Vector4(1.43e10f,-24,3.0f,0.9f)};
            var p1=new[]{new Vector4(2.5f,6.5f,StarReferenceLimit,PointThreshold),new Vector4(2.0f,6.5f,MilkyWayReferenceLimit,PointThreshold),
                new Vector4(2.5f,-100,GalaxyReferenceLimit,PointThreshold),new Vector4(2.5f,-100,WebReferenceLimit,PointThreshold)};
            // P2: x = 銀河の形を描く、y = グレアを付ける明るさ（基準より何等明るいか）、z = グレアの点の芯の倍率、w = 銀河の形の拡大率。
            // グレアは恒星の点群だけ（肉眼の空で 2.5 等より明るい星、BSC の約 1%。天の川の点群も同じ基準）。
            var p2=new[]{new Vector4(0,GlareMagnitudes,GlareGain,0),new Vector4(0,GlareMagnitudes,GlareGain,0),new Vector4(1,0,0,GalaxyShapeScale),Vector4.zero};
            // P3: 遠くから見るときに大きさの拡大とグレアを止める距離（pc、点群の中心から）。天の川は中心から 8〜20 kpc（太陽の近くの星空はそのまま、
            // 銀河を外から見る場面で止める）、恒星のカタログは太陽から 1.5〜5 kpc。銀河を外から見る場面で明るい点が大きな球に見えた（2026-10-05 のユーザー指摘）。
            var p3=new[]{new Vector4(1,1500,5000,0),new Vector4(1,8000,20000,0),Vector4.zero,Vector4.zero};
            int total=0;
            for(int c=0;c<CosmicHierarchyModel.CloudCount;c++){
                string id=CosmicHierarchyModel.CloudIds[c];
                L.Transform parent=nodes[CosmicHierarchyCatalog.IndexOf(CosmicHierarchyModel.CloudParents[c])];
                L.Transform pose=Logical(parent.transform,id,L.Vector3.Zero,model.CloudRotation(c).ToLogical(),CosmicHierarchyModel.CloudRadii[c]);
                Mesh mesh=SaveCloudMesh(CreateCloud(points[c],"Hierarchy"+id),CloudMeshPath(c));
                Material material=ShaderMaterial(MaterialFolder+"/"+id+".mat",id,CloudShaderPath);
                Apply(material,CosmicHierarchyModel.CloudStateIndex(c),0,0,p0[c],p1[c],p2[c],p3[c]);
                EditorUtility.SetDirty(material);
                Renderer(pose.gameObject,mesh,material);
                total+=points[c].Count;
                if(c==2){
                    // 網目の淡い光: 同じ銀河の点を、半径 GalaxyGlowParsecs のガウスの光として重ねて描きます（CosmicPointCloudShading.hlsl の _CosmicP3.w）。
                    L.Transform glow=Logical(parent.transform,id+"Glow",L.Vector3.Zero,model.CloudRotation(c).ToLogical(),CosmicHierarchyModel.CloudRadii[c]);
                    Material glowMaterial=ShaderMaterial(MaterialFolder+"/"+id+"Glow.mat",id+"Glow",CloudShaderPath);
                    Apply(glowMaterial,CosmicHierarchyModel.CloudStateIndex(c),0,0,p0[c],p1[c],new Vector4(1,0,0,1),new Vector4(0,0,0,GalaxyGlowParsecs));
                    EditorUtility.SetDirty(glowMaterial);
                    Renderer(glow.gameObject,mesh,glowMaterial);
                }
            }
            return total;
        }

        /// <summary>
        /// 宇宙の網の点群を、観測可能な宇宙の体積の網目（CosmicVolumeShading.hlsl の CosmicMediumAt、形 9）の上に置きます。
        /// 一様に置いた候補の点を GPU（CosmicWebSample.compute）で体積と同じ関数に通し、網の強さの 2 乗の確率で選びます（棄却法）。
        /// 色はその点の網の放射の色（空洞の暗い主の色 → 主の色 → 副の色 → 白い結節点）、明るさは網の強い所ほど明るくします。
        /// 以前の点は値ノイズの稜線に置いた白い点で体積の網目と無関係だったため、中で見た網と外から見た球が結びつかなかった（2026-10-06 のユーザー指摘）。
        /// compute shader が使えないときは以前の手続き生成（<see cref="CosmicHierarchyCatalogData.WebPoints"/>）に戻します。
        /// </summary>
        private static List<CosmicCloudPoint> WebPointsOnVolume(CosmicHierarchyModel model,int count,int seed){
            var sampler=AssetDatabase.LoadAssetAtPath<ComputeShader>(WebSamplePath);
            ComputeShader volumeBake=CosmicScaleSceneBuilder.Load<ComputeShader>(CosmicScaleSceneBuilder.VolumeBakePath);
            CosmicNoiseVolume.EnsureGlobal();
            CosmicVolumeAtlas.EnsureBaked(volumeBake);
            int code=BakedVolumeCode("ObservableUniverse");
            if(sampler==null||!SystemInfo.supportsComputeShaders||code<=0||Shader.GetGlobalFloat("_CosmicVolumeBaked")<0.5f){
                Debug.LogWarning("[CosmicHierarchy] 宇宙の網の点群を体積から作れないため、以前の手続き生成の点群を使います。");
                return CosmicHierarchyCatalogData.WebPoints(count,seed);
            }
            int universe=CosmicHierarchyCatalog.IndexOf("ObservableUniverse");
            CosmicNode node=CosmicHierarchyCatalog.All[universe];
            CosmicRotation rotation=model.Rotation(universe,0);
            // 体積の q（境界の球の単位半径、体積の向き）→ 点群の座標（点群の向きは単位、半径 WebCloudRadius を 1）。
            double scale=node.Radius/CosmicHierarchyCatalogData.WebCloudRadius;
            double inner=CosmicHierarchyCatalogData.GalaxyCloudRadius/node.Radius;
            CosmicLook look=VolumeLook("ObservableUniverse");
            int kernel=sampler.FindKernel("SampleWeb");
            const int Batch=1<<18;
            var candidates=new GraphicsBuffer(GraphicsBuffer.Target.Structured,Batch,16);
            var results=new GraphicsBuffer(GraphicsBuffer.Target.Structured,Batch,16);
            var material=new GraphicsBuffer(GraphicsBuffer.Target.Constant,7,16);
            var points=new List<CosmicCloudPoint>(count);
            try{
                // UnityPerMaterial（CosmicCommon.hlsl と同じ並び）: _BaseMap_ST、_BaseColor、_CosmicBody、_CosmicP0〜P3。
                material.SetData(new[]{new Vector4(1,1,0,0),Vector4.one,new Vector4(universe,look.Kind,look.Seed,code),look.P0,look.P1,look.P2,look.P3});
                sampler.SetConstantBuffer("UnityPerMaterial",material,0,7*16);
                sampler.SetFloat("_CosmicVolumeBaked",1);
                sampler.SetFloat("_CosmicGuidedMask",Shader.GetGlobalFloat("_CosmicGuidedMask"));
                sampler.SetVector("_CosmicAtlasInfo",Shader.GetGlobalVector("_CosmicAtlasInfo"));
                sampler.SetVector("_CosmicAtlasPlane",Shader.GetGlobalVector("_CosmicAtlasPlane"));
                foreach(string texture in new[]{"_CosmicNebulaAtlas","_CosmicGalaxyAtlas","_CosmicNoise3D","_CosmicGuideArray","_CosmicGuideColumn","_CosmicNebulaStars"}){
                    Texture value=Shader.GetGlobalTexture(texture);
                    if(value!=null){sampler.SetTexture(kernel,texture,value);}
                }
                sampler.SetBuffer(kernel,"_WebCandidates",candidates);sampler.SetBuffer(kernel,"_WebResults",results);
                sampler.SetInt("_WebCount",Batch);
                var random=new System.Random(seed);
                var q=new Vector4[Batch];var medium=new Vector4[Batch];
                // 画素の大きさ: 宇宙の直径が画面の約 1000 画素（網の稜線が細く、点群を外から見る場面に近い）。
                const float Footprint=0.002f;
                for(int round=0;round<64&&points.Count<count;round++){
                    for(int i=0;i<Batch;i++){
                        float x,y,z,r2;
                        do{x=(float)(random.NextDouble()*2-1);y=(float)(random.NextDouble()*2-1);z=(float)(random.NextDouble()*2-1);r2=x*x+y*y+z*z;}while(r2>WebOuterRadius*WebOuterRadius||r2<inner*inner);
                        q[i]=new Vector4(x,y,z,Footprint);
                    }
                    candidates.SetData(q);
                    sampler.Dispatch(kernel,Batch/64,1,1);
                    results.GetData(medium);
                    for(int i=0;i<Batch&&points.Count<count;i++){
                        // 網の強さ: 吸収 = 網 × 3 + 宇宙の一様な減光 1.8（境界の内側）。候補は境界の内側だけなので、一様な減光をそのまま引きます。
                        float web=Mathf.Max((medium[i].w-1.8f)/3f,0);
                        float pick=Mathf.Clamp01(web);
                        if(random.NextDouble()>=pick*pick){continue;}
                        // 色: 空洞の淡い主の色（0.08 × 主の色）を引いた網の放射の色合い（最大の成分を 1）。
                        Vector3 emission=new Vector3(medium[i].x,medium[i].y,medium[i].z)-0.08f*new Vector3(look.P0.x,look.P0.y,look.P0.z);
                        float peak=Mathf.Max(emission.x,Mathf.Max(emission.y,emission.z));
                        if(peak<=0){continue;}
                        emission/=peak;
                        CosmicVector p=rotation.Rotate(new CosmicVector(q[i].x,q[i].y,q[i].z))*scale;
                        float magnitude=(float)(-22.5-1.5*Math.Min(web,1.5)+(random.NextDouble()-0.5));
                        points.Add(new CosmicCloudPoint(p,magnitude,emission.x,emission.y,emission.z,1.6f,true));
                    }
                }
            }
            finally{candidates.Release();results.Release();material.Release();}
            if(points.Count<count/2){
                Debug.LogWarning(FormattableString.Invariant($"[CosmicHierarchy] 宇宙の網の上の点が {points.Count} 個しか選べないため、以前の手続き生成の点群を使います。"));
                return CosmicHierarchyCatalogData.WebPoints(count,seed);
            }
            Debug.Log(FormattableString.Invariant($"[CosmicHierarchy] 宇宙の網の点群: 体積の網目の上に {points.Count} 個。"));
            return points;
        }

        /// <summary>点群 <paramref name="cloud"/>（CosmicHierarchyModel.CloudIds の順）のメッシュの保存先。</summary>
        public static string CloudMeshPath(int cloud)=>Folder+"/Meshes/Hierarchy"+CosmicHierarchyModel.CloudIds[cloud]+".asset";

        /// <summary>
        /// 点群のメッシュを保存します。既存があれば GUID を保ったまま、位置・uv・uv2・色・添字をすべて写して GPU のバッファも送り直します
        /// （CosmicScale の SaveAsset は位置・法線・uv0 だけを写すので、点群の絶対等級と色が落ちる）。
        /// </summary>
        private static Mesh SaveCloudMesh(Mesh source,string path){
            Mesh existing=AssetDatabase.LoadAssetAtPath<Mesh>(path);
            if(existing==null){AssetDatabase.CreateAsset(source,path);return source;}
            existing.Clear();
            existing.name=source.name;existing.indexFormat=source.indexFormat;
            existing.vertices=source.vertices;existing.uv=source.uv;
            var data=new System.Collections.Generic.List<Vector4>();source.GetUVs(1,data);existing.SetUVs(1,data);
            existing.colors32=source.colors32;existing.triangles=source.triangles;existing.bounds=source.bounds;
            existing.UploadMeshData(false);
            UnityEngine.Object.DestroyImmediate(source);
            EditorUtility.SetDirty(existing);
            return existing;
        }

        /// <summary>
        /// 点群のメッシュ: 1点 = 4頂点（位置 = 点の中心、uv = 角 -1..1、uv2 = (絶対等級, 大きさ, 間引きの乱数, 形)、色）。形 = 銀河なら 1 + 形態 + 8 × 直径 kpc、
        /// 形の無い点で種族か温度があれば −(種族 + 温度 / 10⁵)（CosmicHierarchyStarMap.Encode）、どちらも無ければ 0。
        /// </summary>
        public static Mesh CreateCloud(System.Collections.Generic.List<CosmicCloudPoint> points,string name){
            int n=points.Count;
            var vertices=new Vector3[n*4];var uvs=new Vector2[n*4];var data=new System.Collections.Generic.List<Vector4>(n*4);var colors=new Color32[n*4];var triangles=new int[n*6];
            Vector2[] corners={new Vector2(-1,-1),new Vector2(1,-1),new Vector2(-1,1),new Vector2(1,1)};
            float extent=0;
            for(int i=0;i<n;i++){
                CosmicCloudPoint p=points[i];
                var center=new Vector3((float)p.Position.X,(float)p.Position.Y,(float)p.Position.Z);
                extent=Mathf.Max(extent,center.magnitude);
                var color=new Color32((byte)(p.R*255),(byte)(p.G*255),(byte)(p.B*255),255);
                float random=CosmicHierarchyCatalogData.PointRandom(i);
                // w = 銀河の形（1 + 形態 + 8 × 直径 kpc）、または種族と温度（負）、または 0。
                float shape=p.Morphology>=0?1+p.Morphology+8*Mathf.Round(p.DiameterKpc)
                    :p.Population!=0||p.TemperatureK>0?CosmicHierarchyStarMap.Encode(p.Population,p.TemperatureK):0;
                for(int k=0;k<4;k++){vertices[i*4+k]=center;uvs[i*4+k]=corners[k];data.Add(new Vector4(p.AbsoluteMagnitude,p.Size,random,shape));colors[i*4+k]=color;}
                int v=i*4,t=i*6;
                triangles[t]=v;triangles[t+1]=v+2;triangles[t+2]=v+1;triangles[t+3]=v+1;triangles[t+4]=v+2;triangles[t+5]=v+3;
            }
            var mesh=new Mesh{name=name,indexFormat=IndexFormat.UInt32};
            mesh.vertices=vertices;mesh.uv=uvs;mesh.SetUVs(1,data);mesh.colors32=colors;mesh.triangles=triangles;
            mesh.bounds=new Bounds(Vector3.zero,Vector3.one*(2*Mathf.Max(extent,1e-3f)));
            return mesh;
        }

        /// <summary>体積の見た目。CosmicScale の同じ種類の天体の見た目を元に、シードと色を変えます（形はどれも手続き生成の概略）。</summary>
        /// <summary>
        /// 焼いた体積の番号（CosmicVolumeAtlas.CodeOf）。見た目の元にした CosmicScale の天体と形が同じものだけで、形を変えている M31・M33・SMC は 0（解析的な経路）。
        /// </summary>
        public static int BakedVolumeCode(string id){
            switch(id){
                case "MilkyWay":return CosmicVolumeAtlas.CodeOf(CosmicCatalog.AnchorId);
                case "LMC":return CosmicVolumeAtlas.CodeOf("LMC");
                case "VirgoSC":return CosmicVolumeAtlas.CodeOf("SloanWall");
                case "Laniakea":return CosmicVolumeAtlas.CodeOf("Laniakea");
                case "PiscesCetus":return CosmicVolumeAtlas.CodeOf("HerculesWall");
                case "ObservableUniverse":return CosmicVolumeAtlas.CodeOf("ObservableUniverse");
                default:return 0;
            }
        }

        /// <summary>
        /// いて座A* から見たデータの星の地図を焼きます（CosmicHierarchyStarMap、実行時の焼き直しと同じ処理）。保存した天の川と恒星の点群のメッシュを、
        /// 時刻 <paramref name="t"/> の位置（天の川は差動回転）と、いて座A* からの向きと見かけの等級で地図にします。表面温度は点群の頂点に入れた値
        /// （天の川の点は型から、カタログの星は B−V から Ballesteros 2012 の式）。
        /// </summary>
        private static Texture2D BakeStarMap(CosmicHierarchyModel model,double t){
            // 実行時の焼き直し（天の川の差動回転で星が動いた後）と同じ処理を、保存したばかりの点群のメッシュから使います。
            Texture2D existing=AssetDatabase.LoadAssetAtPath<Texture2D>(StarMapPath);
            Texture2D texture=CosmicHierarchyStarMap.Bake(model,t,AssetDatabase.LoadAssetAtPath<Mesh>(CloudMeshPath(1)),AssetDatabase.LoadAssetAtPath<Mesh>(CloudMeshPath(0)),existing,out int stored,out int dropped);
            if(texture!=existing){AssetDatabase.CreateAsset(texture,StarMapPath);}else{EditorUtility.SetDirty(texture);}
            Debug.Log(FormattableString.Invariant($"[CosmicHierarchy] いて座A* の星の地図: {stored} セル（重なって明るい方を残した {dropped}）。"));
            return texture;
        }

        /// <summary>
        /// 通過天体の枠（CosmicFlybyModel）: 恒星の型ごとに 1 つの球（CosmicScale の恒星の表面とコロナ、型ごとの見た目は <see cref="FlybyStarLook"/>）と、
        /// 体積の見た目ごとに 1 個（星雲・銀河の見た目は CosmicScale と同じで、焼いた密度は使わない解析的な経路）。位置・向き・大きさと明るさは Director が毎フレーム書きます。Scene BRG の自動所有から外します。
        /// 枠は常に有効のままにし、使わない間は明るさ 0（シェーダーが最初に描画を打ち切る）で消します。非表示（SetActive(false)）にすると、
        /// BRG から外す印も無効になって BRG の準備に数えられ（常駐 47 → 105、2026-10-03）、実行中の切り替えは BRG の作り直しを招きます。
        /// </summary>
        private static L.Transform[] ConfigureFlybys(Transform world,Mesh sphere,out L.Transform[] coronas,out float[] coronaRatios){
            var slots=new L.Transform[CosmicFlybyModel.SlotCount];
            coronas=new L.Transform[CosmicFlybyModel.StarSlots];coronaRatios=new float[CosmicFlybyModel.StarSlots];
            for(int s=0;s<CosmicFlybyModel.StarSlots;s++){
                string id=CosmicFlybyModel.Classes[s].Id;
                string name="FlybyStar"+char.ToUpperInvariant(id[5])+id.Substring(6);
                CosmicLook look=FlybyStarLook(id);
                int index=CosmicHierarchyModel.FlybyStateIndex(s);
                L.Transform pose=Logical(world,name,L.Vector3.Zero,L.Quaternion.Identity,1);
                Renderer(pose.gameObject,sphere,BodyMaterial(index,name,CosmicScaleSceneBuilder.ShaderPath(CosmicShaderKind.Star),look));
                // コロナの殻は別の Logical Transform（恒星の子の localScale にすると、殻が物体空間へ戻す視点に子の倍率が入らない）。
                L.Transform corona=Logical(world,name+"Corona",L.Vector3.Zero,L.Quaternion.Identity,1);
                Material coronaMaterial=ShaderMaterial(MaterialFolder+"/"+name+"Corona.mat",name+"Corona",CosmicScaleSceneBuilder.CoronaShaderPath);
                Apply(coronaMaterial,index,0,look.Seed,look.CoronaP0,look.CoronaP1,look.CoronaP2,Vector4.zero);
                coronaMaterial.renderQueue=look.CoronaRenderQueue;EditorUtility.SetDirty(coronaMaterial);
                Renderer(corona.gameObject,sphere,coronaMaterial);
                slots[s]=Exclude(pose);coronas[s]=Exclude(corona);coronaRatios[s]=look.CoronaRatio;
            }
            for(int v=0;v<CosmicFlybyModel.VolumeLooks.Length;v++){
                string id=CosmicFlybyModel.VolumeLooks[v];
                int index=CosmicHierarchyModel.FlybyStateIndex(CosmicFlybyModel.StarSlots+v);
                CosmicLook look=CosmicScaleLooks.For(CosmicCatalog.Find(id));look.Seed=301+v;
                L.Transform pose=Logical(world,"Flyby"+id,L.Vector3.Zero,L.Quaternion.Identity,1);
                Renderer(pose.gameObject,sphere,BodyMaterial(index,"Flyby"+id,CosmicScaleSceneBuilder.ShaderPath(CosmicShaderKind.Volume),look));
                slots[CosmicFlybyModel.StarSlots+v]=Exclude(pose);
            }
            return slots;
        }

        /// <summary>
        /// 土星の環（CosmicScale と同じ CosmicSaturnRing の殻と、遠景の平らな帯 CosmicSaturnRingFar）。本体と同じ位置・向きの別の Logical Transform に描き、
        /// 状態の添字は本体と同じ（表示の重みが揃う）。光の向きは生成した時刻の太陽の向き（物体空間。土星の公転は 29.5 年なので場面の間はほぼ変わらない）。
        /// </summary>
        private static void AddRings(Transform system,Mesh sphere,int index,CosmicEntry entry,CosmicLook look,CosmicRotation rotation,CosmicVector fromSun){
            CosmicVector toSun=(-fromSun).Normalized;
            CosmicRotation inverse=new CosmicRotation(-rotation.X,-rotation.Y,-rotation.Z,rotation.W);
            CosmicVector local=inverse.Rotate(toSun);
            var light=new Vector4((float)local.X,(float)local.Y,(float)local.Z,0);
            double shell=entry.DiameterMeters*entry.Extent;
            Material ringMaterial=ShaderMaterial(MaterialFolder+"/"+entry.Id+"Ring.mat",entry.Id+"Ring",CosmicScaleSceneBuilder.RingShaderPath);
            Apply(ringMaterial,index,0,look.Seed,new Vector4((float)entry.Extent,(float)entry.RingInnerRadii,(float)entry.RingOuterRadii,CosmicScaleSceneBuilder.RingBrightness),light,new Vector4((float)shell,0,0,0),Vector4.zero);
            ringMaterial.renderQueue=CosmicScaleSceneBuilder.RingRenderQueue;EditorUtility.SetDirty(ringMaterial);
            L.Transform ring=Logical(system,entry.Id+" Ring",L.Vector3.Zero,rotation.ToLogical(),shell);
            Renderer(ring.gameObject,sphere,ringMaterial);
            Mesh disk=CosmicScaleSceneBuilder.Load<Mesh>(CosmicScaleSceneBuilder.RingDiskMeshPath);
            if(disk==null){disk=CosmicScaleSceneBuilder.SaveAsset(CosmicScaleMeshBuilder.CreateRingDisk(entry.RingInnerRadii,entry.RingOuterRadii,192,48,"CosmicSaturnRingDisk"),CosmicScaleSceneBuilder.RingDiskMeshPath);}
            Material farMaterial=ShaderMaterial(MaterialFolder+"/"+entry.Id+"RingFar.mat",entry.Id+"RingFar",CosmicScaleSceneBuilder.RingFarShaderPath);
            Apply(farMaterial,index,0,look.Seed,new Vector4(1f,(float)entry.RingInnerRadii,(float)entry.RingOuterRadii,CosmicScaleSceneBuilder.RingBrightness),light,new Vector4((float)entry.DiameterMeters,0,0,0),Vector4.zero);
            farMaterial.renderQueue=CosmicScaleSceneBuilder.RingRenderQueue;EditorUtility.SetDirty(farMaterial);
            L.Transform far=Logical(system,entry.Id+" Ring Far",L.Vector3.Zero,rotation.ToLogical(),entry.DiameterMeters);
            Renderer(far.gameObject,disk,farMaterial);
        }

        /// <summary>
        /// 通過する恒星の型ごとの見た目（CosmicScaleLooks.Star、表示用の値）。温度で色、表面の模様（セルの数・コントラスト）、周縁減光、活動度（黒点・フレア）、
        /// コロナの大きさと色で型の違いを出します。巨星・超巨星は CosmicScale のポルックス・アルデバラン・デネブ・ベテルギウスに、G 型は太陽に寄せています。
        /// </summary>
        public static CosmicLook FlybyStarLook(string id){
            switch(id){
                case "star.o":return CosmicScaleLooks.Star(30000,2.0f,300,0.25f,0.25f,0.2f,40,1.4f,0.1f,100,2.2f,0.25f,0.4f,new Vector3(0.6f,0.75f,1.0f),1.20f,401);
                case "star.b":return CosmicScaleLooks.Star(15000,1.9f,350,0.3f,0.3f,0.2f,40,1.2f,0.1f,150,1.9f,0.2f,0.4f,new Vector3(0.7f,0.8f,1.0f),1f,403);
                case "star.a":return CosmicScaleLooks.Star(9000,1.8f,400,0.35f,0.35f,0.15f,50,1.0f,0.1f,200,1.6f,0.16f,0.3f,new Vector3(0.85f,0.9f,1.0f),0.80f,405);
                case "star.f":return CosmicScaleLooks.Star(6800,1.7f,600,0.6f,0.35f,0.3f,70,1.0f,0.2f,250,1.7f,0.14f,0.6f,new Vector3(1.0f,0.85f,0.6f),1.60f,407);
                case "star.g":return CosmicScaleLooks.Star(5200,1.6f,700,0.9f,0.3f,0.45f,80,1.0f,0.3f,300,1.8f,0.14f,0.9f,new Vector3(1.0f,0.5f,0.18f),2.40f,409);
                case "star.k":return CosmicScaleLooks.Star(4300,1.6f,800,0.9f,0.35f,0.6f,90,1.0f,0.3f,350,1.8f,0.16f,0.9f,new Vector3(1.0f,0.45f,0.15f),2.40f,411);
                case "star.m":return CosmicScaleLooks.Star(3300,1.5f,900,0.95f,0.4f,0.9f,100,1.3f,0.4f,400,2.0f,0.18f,1.0f,new Vector3(1.0f,0.35f,0.12f),3f,413);
                case "star.kgiant":return CosmicScaleLooks.Star(4500,2.2f,180,0.5f,0.7f,0.3f,30,0.6f,0.2f,500,1.6f,0.12f,0.6f,new Vector3(1.0f,0.75f,0.5f),0.60f,415);
                case "star.mgiant":return CosmicScaleLooks.Star(3900,2.2f,80,0.55f,0.75f,0.25f,18,0.45f,0.15f,700,1.7f,0.15f,0.6f,new Vector3(1.0f,0.6f,0.35f),0.60f,417);
                case "star.bsupergiant":return CosmicScaleLooks.Star(10000,2.0f,120,0.35f,0.45f,0.2f,25,0.5f,0.1f,600,1.9f,0.2f,0.5f,new Vector3(0.75f,0.85f,1.0f),0.70f,419);
                case "star.rsupergiant":return CosmicScaleLooks.Star(3600,2.3f,9,0.75f,0.85f,0.5f,4,0.25f,0.1f,1200,2.3f,0.28f,1.0f,new Vector3(1.0f,0.42f,0.22f),0.90f,421);
                case "star.wd":return CosmicScaleLooks.Star(14000,2.4f,2000,0.1f,0.2f,0f,10,0.5f,0f,50,1.3f,0.3f,0.1f,new Vector3(0.8f,0.9f,1.0f),0.40f,423);
                default:throw new ArgumentException("通過する恒星の見た目がありません: "+id);
            }
        }

        private static L.Transform Exclude(L.Transform pose){
            if(pose.GetComponent<RadialSceneBatchRendererExclusion>()==null){pose.gameObject.AddComponent<RadialSceneBatchRendererExclusion>();}
            pose.gameObject.SetActive(true);
            return pose;
        }

        private static CosmicLook VolumeLook(string id){
            CosmicLook From(string source,float seed,int queue){CosmicLook look=CosmicScaleLooks.For(CosmicCatalog.Find(source));look.Seed=seed;look.RenderQueue=queue;return look;}
            switch(id){
                // 天の川は実時間の自転（P2.w）を止め、Director が腕のパターン速度で体積の向きを回します（差動回転と同じ時刻）。
                case "MilkyWay":{CosmicLook look=From(CosmicCatalog.AnchorId,151,2985);look.P2.w=0;return look;}
                case "M31":{CosmicLook look=From(CosmicCatalog.AnchorId,211,2985);look.P2.y=0.22f;look.P3.z=1.1f;return look;}
                case "M33":return From("LMC",223,2985);
                case "LMC":return From("LMC",149,2985);
                case "SMC":return From("Barnard",227,2985);
                // 超銀河団・複合体は宇宙の網。おとめ座超銀河団と複合体は板状（超銀河面に沿う）、ラニアケアは中心へ集まる流れ。
                case "VirgoSC":return From("SloanWall",229,2965);
                case "Laniakea":return From("Laniakea",233,2960);
                case "PiscesCetus":return From("HerculesWall",239,2955);
                // 観測可能な宇宙は一様な減光を弱め（密度 1.6 → 0.6）、外から中の網目が透けて見えるようにします（直径方向の透過率 約 0.003 → 0.1）。
                // 密度は放射にも掛かるので、明るさを上げて網の明るさを保ちます。CosmicScale の見た目は変えません。
                case "ObservableUniverse":{CosmicLook look=From("ObservableUniverse",193,2950);look.P1.w=UniverseDensity;look.P0.w=UniverseBrightness;return look;}
                default:throw new ArgumentException("体積の見た目がありません: "+id);
            }
        }

        /// <summary>光点の色（rgb、w = 明るさ）と半径（画素）。体積の天体・描く物の無い構成員・惑星・恒星に付けます。</summary>
        private static bool GlowOf(CosmicNode node,out Vector4 color,out float pixels){
            color=default;pixels=0;
            switch(node.Visual){
                case CosmicNodeVisual.Planet:color=node.Id=="Earth"?new Vector4(0.55f,0.75f,1.0f,2.5f):new Vector4(0.85f,0.85f,0.8f,1.6f);pixels=node.Id=="Earth"?4:3;return true;
                case CosmicNodeVisual.Star:color=new Vector4(1.0f,0.9f,0.75f,6.0f);pixels=6;return true;
                case CosmicNodeVisual.Galaxy:color=new Vector4(0.85f,0.88f,1.0f,3.5f);pixels=7;return true;
                case CosmicNodeVisual.Marker:color=new Vector4(1.0f,0.86f,0.62f,2.5f);pixels=5;return true;
                default:return false;
            }
        }

        private static Material BodyMaterial(int index,string id,string shaderPath,CosmicLook look){
            Material material=ShaderMaterial(MaterialFolder+"/"+id+".mat",id,shaderPath);
            Apply(material,index,look.Kind,look.Seed,look.P0,look.P1,look.P2,look.P3);
            Texture2D baseMap=look.UsesMoonMap?CosmicScaleSceneBuilder.Load<Texture2D>(CosmicScaleSceneBuilder.MoonTexturePath):look.UsesEarthMaps?CosmicScaleSceneBuilder.Load<Texture2D>(CosmicScaleSceneBuilder.EarthDayPath):null;
            material.SetTexture("_BaseMap",baseMap);
            if(look.Shader==CosmicShaderKind.Planet){
                material.SetTexture("_NightMap",look.UsesEarthMaps?CosmicScaleSceneBuilder.Load<Texture2D>(CosmicScaleSceneBuilder.EarthNightPath):null);
                material.SetTexture("_CloudMap",look.UsesEarthMaps?CosmicScaleSceneBuilder.Load<Texture2D>(CosmicScaleSceneBuilder.EarthCloudsPath):null);
                material.SetTexture("_LandMask",look.UsesEarthMaps?CosmicScaleSceneBuilder.Load<Texture2D>(CosmicScaleSceneBuilder.EarthLandMaskPath):null);
            }
            material.renderQueue=look.RenderQueue>0?look.RenderQueue:-1;
            EditorUtility.SetDirty(material);
            return material;
        }

        internal static void Apply(Material material,int index,float kind,float seed,Vector4 p0,Vector4 p1,Vector4 p2,Vector4 p3){
            material.SetColor("_BaseColor",Color.white);
            material.SetVector("_CosmicBody",new Vector4(index,kind,seed,0));
            material.SetVector("_CosmicP0",p0);material.SetVector("_CosmicP1",p1);material.SetVector("_CosmicP2",p2);material.SetVector("_CosmicP3",p3);
        }

        internal static Material ShaderMaterial(string path,string name,string shaderPath){
            Shader shader=CosmicScaleSceneBuilder.Load<Shader>(shaderPath);
            Material material=AssetDatabase.LoadAssetAtPath<Material>(path);
            if(material==null){material=new Material(shader){name=name};AssetDatabase.CreateAsset(material,path);}
            else if(material.shader!=shader){material.shader=shader;}
            return material;
        }

        internal static void Renderer(GameObject target,Mesh mesh,Material material){
            var filter=target.GetComponent<MeshFilter>();if(filter==null){filter=target.AddComponent<MeshFilter>();}
            filter.sharedMesh=mesh;
            var renderer=target.GetComponent<MeshRenderer>();if(renderer==null){renderer=target.AddComponent<MeshRenderer>();}
            renderer.sharedMaterial=material;renderer.shadowCastingMode=ShadowCastingMode.Off;renderer.receiveShadows=false;
            renderer.lightProbeUsage=LightProbeUsage.Off;renderer.reflectionProbeUsage=ReflectionProbeUsage.Off;
            renderer.motionVectorGenerationMode=MotionVectorGenerationMode.Camera;
            EditorUtility.SetDirty(renderer);
        }

        /// <summary>軌道面の環（物体の XZ 面、半径 inner〜outer、長半径 = 1 の単位）。楕円の線はシェーダーが環の中に描きます。</summary>
        public static Mesh CreateRing(int segments,float inner,float outer){
            var vertices=new Vector3[(segments+1)*2];var uvs=new Vector2[vertices.Length];
            for(int i=0;i<=segments;i++){
                double a=2*Math.PI*i/segments;
                float c=(float)Math.Cos(a),s=(float)Math.Sin(a);
                vertices[i*2]=new Vector3(c*inner,0,s*inner);vertices[i*2+1]=new Vector3(c*outer,0,s*outer);
                uvs[i*2]=new Vector2((float)i/segments,0);uvs[i*2+1]=new Vector2((float)i/segments,1);
            }
            var triangles=new int[segments*6];
            for(int i=0;i<segments;i++){
                int a=i*2;
                triangles[i*6]=a;triangles[i*6+1]=a+2;triangles[i*6+2]=a+1;
                triangles[i*6+3]=a+1;triangles[i*6+4]=a+2;triangles[i*6+5]=a+3;
            }
            var mesh=new Mesh{name="CosmicOrbitRing",indexFormat=IndexFormat.UInt32};
            mesh.vertices=vertices;mesh.uv=uvs;mesh.triangles=triangles;
            var normals=new Vector3[vertices.Length];for(int i=0;i<normals.Length;i++){normals[i]=Vector3.up;}
            mesh.normals=normals;
            mesh.bounds=new Bounds(Vector3.zero,new Vector3(2*outer,0.01f,2*outer));
            return mesh;
        }

        /// <summary>光点の四角形（位置は単位直径の球の大きさ、uv は -1..1 の角。頂点の位置はシェーダーが画素単位で決め直します）。</summary>
        public static Mesh CreateQuad(){
            var mesh=new Mesh{name="CosmicGlowQuad"};
            mesh.vertices=new[]{new Vector3(-0.5f,-0.5f,0),new Vector3(0.5f,-0.5f,0),new Vector3(-0.5f,0.5f,0),new Vector3(0.5f,0.5f,0)};
            mesh.uv=new[]{new Vector2(-1,-1),new Vector2(1,-1),new Vector2(-1,1),new Vector2(1,1)};
            mesh.normals=new[]{Vector3.back,Vector3.back,Vector3.back,Vector3.back};
            mesh.triangles=new[]{0,2,1,1,2,3};
            mesh.bounds=new Bounds(Vector3.zero,Vector3.one);
            return mesh;
        }

        internal static Camera ConfigureCamera(GameObject g){
            g.tag="MainCamera";
            Camera camera=g.GetComponent<Camera>();if(camera==null){camera=g.AddComponent<Camera>();}
            camera.clearFlags=CameraClearFlags.Skybox;camera.orthographic=false;camera.fieldOfView=(float)CosmicHierarchyShot.VerticalFovDegrees;camera.nearClipPlane=0.3f;camera.farClipPlane=1000;
            var data=g.GetComponent<UniversalAdditionalCameraData>();if(data==null){data=g.AddComponent<UniversalAdditionalCameraData>();}
            data.SetRenderer(0);data.renderPostProcessing=true;data.antialiasing=AntialiasingMode.SubpixelMorphologicalAntiAliasing;
            // 重力レンズは引く位置の深度で手前の天体を見分けるので、深度テクスチャを有効にします（URP 資産には触れません）。
            data.requiresColorOption=CameraOverrideOption.UsePipelineSettings;data.requiresDepthOption=CameraOverrideOption.On;
            RadialCamera radial=g.GetComponent<RadialCamera>();if(radial==null){radial=g.AddComponent<RadialCamera>();}
            radial.nearClip=L.ScalarField.FromString("0.03");radial.farClip=L.Scalar.MaxValue;
            if(g.GetComponent<AudioListener>()==null){g.AddComponent<AudioListener>();}
            EditorUtility.SetDirty(camera);EditorUtility.SetDirty(data);EditorUtility.SetDirty(radial);
            return camera;
        }

        private static void ConfigureHud(Scene scene,CosmicHierarchyDirector director){
            GameObject g=RootObject(scene,"CosmicHierarchy HUD");
            var document=g.GetComponent<UIDocument>();if(document==null){document=g.AddComponent<UIDocument>();}
            PanelSettings panel=AssetDatabase.LoadAssetAtPath<PanelSettings>(PanelPath);
            if(panel==null){
                panel=ScriptableObject.CreateInstance<PanelSettings>();panel.name="CosmicHierarchyPanel";
                panel.scaleMode=PanelScaleMode.ScaleWithScreenSize;panel.referenceResolution=new Vector2Int(1920,1080);panel.screenMatchMode=PanelScreenMatchMode.MatchWidthOrHeight;panel.match=1;
                AssetDatabase.CreateAsset(panel,PanelPath);
            }
            document.panelSettings=panel;
            var hud=g.GetComponent<CosmicHierarchyHud>();if(hud==null){hud=g.AddComponent<CosmicHierarchyHud>();}
            hud.Configure(director);EditorUtility.SetDirty(hud);EditorUtility.SetDirty(document);
        }

        /// <summary>ポストエフェクト: ACES、Bloom、弱い Vignette。露出は Director が場面ごとに postExposure へ書きます。</summary>
        internal static Volume ConfigurePostProcess(Scene scene){
            VolumeProfile profile=AssetDatabase.LoadAssetAtPath<VolumeProfile>(PostProcessPath);
            if(profile==null){profile=ScriptableObject.CreateInstance<VolumeProfile>();AssetDatabase.CreateAsset(profile,PostProcessPath);}
            ProfileComponent<Tonemapping>(profile).mode.Override(TonemappingMode.ACES);
            var bloom=ProfileComponent<Bloom>(profile);bloom.threshold.Override(1);bloom.intensity.Override(BloomIntensity);bloom.scatter.Override(BloomScatter);
            var vignette=ProfileComponent<Vignette>(profile);vignette.intensity.Override(0.18f);vignette.smoothness.Override(0.4f);
            ProfileComponent<ColorAdjustments>(profile).postExposure.Override(0.5f);
            EditorUtility.SetDirty(profile);
            GameObject g=RootObject(scene,"Post Process");
            var volume=g.GetComponent<Volume>();if(volume==null){volume=g.AddComponent<Volume>();}
            volume.isGlobal=true;volume.priority=0;volume.weight=1;volume.sharedProfile=profile;
            EditorUtility.SetDirty(volume);
            return volume;
        }

        private static T ProfileComponent<T>(VolumeProfile profile) where T:VolumeComponent{
            if(profile.TryGet(out T component)){return component;}
            component=profile.Add<T>(false);component.name=typeof(T).Name;
            AssetDatabase.AddObjectToAsset(component,profile);
            return component;
        }

        private static AudioSource ConfigureMusic(Scene scene){
            var importer=AssetImporter.GetAtPath(MusicPath) as AudioImporter;
            if(importer!=null){
                AudioImporterSampleSettings settings=importer.defaultSampleSettings;
                if(settings.loadType!=AudioClipLoadType.CompressedInMemory||importer.forceToMono){
                    settings.loadType=AudioClipLoadType.CompressedInMemory;importer.defaultSampleSettings=settings;importer.forceToMono=false;importer.SaveAndReimport();
                }
            }
            GameObject g=RootObject(scene,"CosmicHierarchy Music");
            var source=g.GetComponent<AudioSource>();if(source==null){source=g.AddComponent<AudioSource>();}
            source.playOnAwake=false;source.loop=true;source.spatialBlend=0;source.volume=0.4f;
            source.clip=CosmicScaleSceneBuilder.Load<AudioClip>(MusicPath);
            EditorUtility.SetDirty(source);
            return source;
        }

        /// <summary>右下のワイプ（製品の RadialObserverRig、O キーで切り替え）。CosmicScale と同じ設定です。</summary>
        internal static GameObject ConfigureObserver(Scene scene,RadialCamera source){
            GameObject prefab=CosmicScaleSceneBuilder.Load<GameObject>(CosmicScaleSceneBuilder.ObserverPrefabPath);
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
            if(rig==null){throw new InvalidOperationException("RadialObserverRig がありません: "+CosmicScaleSceneBuilder.ObserverPrefabPath);}
            var serialized=new SerializedObject(rig);
            serialized.FindProperty("m_Source").objectReferenceValue=source;
            serialized.FindProperty("m_Layout").intValue=(int)ObserverLayoutPreset.OrbitWipe;
            serialized.FindProperty("m_Corner").intValue=(int)ObserverCorner.BottomRight;
            serialized.FindProperty("m_OrbitWipeArea").floatValue=CosmicScaleHud.WipeArea;
            // Play していないときも、ワイプを出したら Game View に描きます（2026-10-06 のユーザーの指示。CosmicEditModeAnimation）。
            serialized.FindProperty("m_RunInEditMode").boolValue=true;
            serialized.ApplyModifiedPropertiesWithoutUndo();
            foreach(UniversalAdditionalCameraData data in rigObject.GetComponentsInChildren<UniversalAdditionalCameraData>(true)){
                data.requiresDepthOption=CameraOverrideOption.On;data.renderPostProcessing=true;EditorUtility.SetDirty(data);
                Camera slotCamera=data.GetComponent<Camera>();
                if(slotCamera!=null){slotCamera.clearFlags=CameraClearFlags.Skybox;EditorUtility.SetDirty(slotCamera);}
            }
            // 既定は非表示（O キーで出す）。主画面の階層の説明を優先します。
            rigObject.SetActive(false);
            return rigObject;
        }

        internal static GameObject RootObject(Scene scene,string id){
            foreach(GameObject root in scene.GetRootGameObjects()){
                var role=root.GetComponent<CosmicScaleGeneratedRole>();
                if(role!=null&&role.Id==id){return root;}
            }
            foreach(GameObject root in scene.GetRootGameObjects()){if(root.name==id){throw new InvalidOperationException("生成役割名と未所有オブジェクトが競合しています: "+id);}}
            var created=new GameObject(id);SceneManager.MoveGameObjectToScene(created,scene);
            created.AddComponent<CosmicScaleGeneratedRole>().Configure(id);
            return created;
        }

        /// <summary>Logical Transform を持つ生成子（Logical Transform は SetParent より先に付けます）。scale はメートル（均一）。</summary>
        internal static L.Transform Logical(Transform parent,string id,L.Vector3 position,L.Quaternion rotation,double scale){
            Transform child=FindOwned(parent,id);GameObject g;
            if(child==null){g=new GameObject(id);g.AddComponent<L.Transform>();g.transform.SetParent(parent,false);g.AddComponent<CosmicScaleGeneratedRole>().Configure(id);}
            else{g=child.gameObject;}
            s_Touched.Add(g.transform);
            var pose=g.GetComponent<L.Transform>();if(pose==null){pose=g.AddComponent<L.Transform>();}
            L.Scalar s=CosmicMath.Number(scale);
            pose.LocalPosition=position;pose.LocalRotation=rotation;pose.LocalScale=new L.Vector3(s,s,s);pose.SyncUnityTransform();
            return pose;
        }

        private static Transform FindOwned(Transform parent,string id){
            foreach(Transform child in parent){var role=child.GetComponent<CosmicScaleGeneratedRole>();if(role!=null&&role.Id==id){return child;}}
            if(parent.Find(id)!=null){throw new InvalidOperationException("生成役割名と未所有オブジェクトが競合しています: "+id);}
            return null;
        }

        internal static int Sweep(Transform root){
            int removed=0;
            var children=new List<Transform>();foreach(Transform child in root){children.Add(child);}
            foreach(Transform child in children){
                if(child.GetComponent<CosmicScaleGeneratedRole>()==null){continue;}
                if(!s_Touched.Contains(child)){UnityEngine.Object.DestroyImmediate(child.gameObject);removed++;continue;}
                removed+=Sweep(child);
            }
            return removed;
        }
    }
}
