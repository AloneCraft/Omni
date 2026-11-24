using Omni.Moon;
using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Playables;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;
using UnityEngine.Timeline;
using UnityEngine.UIElements;
using L=Omni.Logical;
using V=UnityEngine.Vector3;
using Q=UnityEngine.Quaternion;

namespace Omni.EarthToMoon.Editor{
    /// <summary>
    /// Assets/Omni/Demos/EarthToMoon/EarthToMoon.unityを、役割ID(EarthToMoonGeneratedRole)ごとの差分で生成・更新します。
    /// Sceneが無ければ新規作成し、あれば既存の参照・ユーザーオブジェクトを保ったまま生成物だけを更新します。
    /// EarthToMoonAutomationのbuildコマンドとEditModeテストから呼ばれます。MenuItemは追加しません。
    /// 共有資産(Radial Lit材質・月面LOD資産・音源)は旧EarthToMoonの既存GUIDを参照し、BRG sidecarの新規生成を必要としません。
    /// </summary>
    public static partial class EarthToMoonSceneBuilder{
        public const string Folder="Assets/Omni/Demos/EarthToMoon";
        public static readonly string ScenePath=Folder+"/EarthToMoon.unity";
        /// <summary>月のパックの読み込みの設定(Moon デモと共有。月全体の標高は Moon デモと同じパックを読みます)。</summary>
        public const string MoonStreamingSettingsPath="Assets/Omni/Demos/Shared/Moon/Configuration/MoonStreamingSettings.asset";
        /// <summary>到着地点(0N/0E)の SLDEM2015(344×344、float32 メートル)と、その内容の sha256。2026-11-12 に旧 PlanetSurface から移した。</summary>
        public const string MoonRegionalPath=Folder+"/Data/sldem-0n-0e-344x344-meters.bytes";
        public const string MoonRegionalHash="b0626f4be0f50ed008fa3ec2ba89b03093f35b89c434625cdde105cda79e8e06";
        /// <summary>月面LOD準備前に表示する立方体球の1面あたりの分割数です。</summary>
        private static Material s_White,s_Dark,s_FoundationCyan,s_Amber,s_Blue,s_Glass;

        /// <summary>Sceneを生成・差分更新して保存します。呼出し前のアクティブSceneへ戻し、自分で開いたSceneは閉じます。</summary>
        public static string Build(){
            if(EditorApplication.isPlaying||EditorApplication.isCompiling){throw new InvalidOperationException("Playとコンパイルの終了が必要です。");}
            Scene previous=SceneManager.GetActiveScene();
            foreach(string dir in new[]{"Configuration","Materials","Meshes","Timeline","UI"}){Directory.CreateDirectory(Folder+"/"+dir);}
            // 乗り物Bake(gitで管理しない)が無ければ、Sceneを開く前に固定GUIDで作る(Timeline()は既存の資産へ写すだけにし、新しいGUIDを振らない)。
            EarthToMoonRideBakeAssets.EnsureExist();
            Scene scene=SceneManager.GetSceneByPath(ScenePath);
            bool opened=false;
            if(!scene.IsValid()){
                if(File.Exists(ScenePath)){scene=EditorSceneManager.OpenScene(ScenePath,OpenSceneMode.Additive);}
                else{scene=EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,NewSceneMode.Additive);EditorSceneManager.SaveScene(scene,ScenePath);}
                opened=true;
            }
            if(scene.isDirty){throw new InvalidOperationException("EarthToMoonに未保存の変更があります。保存または破棄してから生成してください。");}
            string backup="Logs/EarthToMoon/Backups/Build-"+DateTime.Now.ToString("yyyyMMdd-HHmmss-fff");
            Directory.CreateDirectory(backup);File.Copy(ScenePath,backup+"/EarthToMoon.unity");
            try{
                SceneManager.SetActiveScene(scene);
                string report=Populate(scene);
                EditorSceneManager.MarkSceneDirty(scene);
                if(!EditorSceneManager.SaveScene(scene)){throw new InvalidOperationException("EarthToMoonの保存に失敗しました。");}
                AssetDatabase.SaveAssets();
                // 材質の値を更新してもBRG用の複製(sidecar)は自動では作り直されない(観測: ガラスの旧色が残った)ため、読み込み中Sceneのsidecarを強制照合します。
                report+="\n"+Omni.Editor.BatchRendering.RadialSceneBrgEditorIntegration.PrepareLoadedSceneSidecarsForAutomation();
                File.WriteAllText(backup+"/Generation.txt","Role-based build. UTC "+DateTime.UtcNow.ToString("O")+"\n"+report);
                Debug.Log("[EarthToMoon] Sceneを生成しました。\n"+report);
                return report;
            }finally{
                if(previous.IsValid()&&previous.isLoaded&&previous!=scene){SceneManager.SetActiveScene(previous);}
                if(opened&&!scene.isDirty&&previous!=scene&&SceneManager.sceneCount>1){EditorSceneManager.CloseScene(scene,true);}
            }
        }

        private static string Populate(Scene scene){
            LoadMaterials();
            StructurePalette();
            s_Touched.Clear();
            GameObject worldObject=RootObject(scene,"LogicalWorld");
            if(worldObject.GetComponent<L.Transform>()==null){worldObject.AddComponent<L.Transform>();}
            Transform world=worldObject.transform;
            // 地球。地球の天体座標(+Z北極、+Y経度0)をアンカー経度へ向けたEarthRootで、VGの地形(EarthTerrainVG)を表示します。
            var earthRoot=Root(world,"EarthRoot",L.Vector3.Zero,EarthToMoonEarthSurface.BodyRotation());
            RemoveOwned(earthRoot.transform,"Earth");
            Material earthMaterial=EarthMaterial();
            // 地上アンカーの島。高さ格子(上書き層)と、地表シェーダーが読む焼き込み・近景レイヤーを用意します。
            string islandHash=IslandAssets(earthMaterial,out TextAsset islandHeights,out string islandReport);
            EditorUtility.SetDirty(earthMaterial);
            var ground=Root(world,"EarthGroundFrame",EarthToMoonRideModel.EarthPoint(0,0,0),EarthToMoonRideModel.EarthRotation);
            GroundAnchor(ground.transform);
            // 地球はVGの地形(PlanetHeightTerrainSource)で描きます。準備前の代替(立方体球EarthFallback_*・局所の海面SeaPatch)はありません。
            if(earthRoot.GetComponent<global::VirtualGeometry.World.PlanetHeightTerrainSource>()==null){earthRoot.gameObject.AddComponent<global::VirtualGeometry.World.PlanetHeightTerrainSource>();}
            if(earthRoot.GetComponent<global::VirtualGeometry.Omni.OmniPlanetPlacement>()==null){earthRoot.gameObject.AddComponent<global::VirtualGeometry.Omni.OmniPlanetPlacement>();}
            ConfigureTerrainPool(earthRoot.GetComponent<global::VirtualGeometry.World.PlanetHeightTerrainSource>());
            var earthDock=Root(world,"EarthOrbitalDock",EarthToMoonRideModel.EarthPoint(0,EarthToMoonTetherModel.EarthStationAltitude,0),EarthToMoonRideModel.EarthRotation);
            var moonDock=Root(world,"MoonL1Dock",EarthToMoonRideModel.MoonPoint(0,EarthToMoonRideModel.MoonStationHeight,0),EarthToMoonRideModel.MoonRotation);
            Dock(earthDock.transform,false);Dock(moonDock.transform,true);
            var earthCabin=Root(world,"EarthCabin",L.Vector3.Zero,EarthToMoonRideModel.EarthRotation);
            var moonCabin=Root(world,"MoonDescentCabin",L.Vector3.Zero,EarthToMoonRideModel.MoonRotation);
            var ship=Root(world,"TransferShip",L.Vector3.Zero,Q.identity);
            Transform[] doors=new Transform[9],grips=new Transform[4];
            Cabin(earthCabin.transform,4,6,3,Amber,out doors[0]);Cabin(moonCabin.transform,3,4,2.7f,Blue,out doors[1]);ShipAssembly(ship.transform,out doors[2]);
            var cabinRoots=new[]{earthCabin.transform,moonCabin.transform,ship.transform};
            for(int i=0;i<3;i++){doors[i+3]=FindOwned(cabinRoots[i],"RearDoor");doors[i+6]=FindOwned(cabinRoots[i],"LeftDoor");}
            Grip(earthCabin.transform,grips,0);Grip(moonCabin.transform,grips,2);
            int ribbons=Tether(world,false)+Tether(world,true);
            // 月。VG(Virtual Geometry)の地形(PlanetHeightTerrainSource)で描きます。準備前の代替の球(MoonFallback_*)はありません。
            // MoonRootは月と同じ位置・向きの倍率1のLogical Transformで、Cellの位置はLogicalの原点からの差で求めます。
            var moonRoot=Root(world,"MoonRoot",EarthToMoonMath.MoonCenter,EarthToMoonRideModel.MoonBodyRotation);
            if(moonRoot.GetComponent<global::VirtualGeometry.World.PlanetHeightTerrainSource>()==null){moonRoot.gameObject.AddComponent<global::VirtualGeometry.World.PlanetHeightTerrainSource>();}
            if(moonRoot.GetComponent<global::VirtualGeometry.Omni.OmniPlanetPlacement>()==null){moonRoot.gameObject.AddComponent<global::VirtualGeometry.Omni.OmniPlanetPlacement>();}
            var surfaceFrame=Root(world,"MoonSurfaceFrame",EarthToMoonRideModel.MoonPoint(0,0,0),EarthToMoonRideModel.MoonRotation);
            MoonArrival(surfaceFrame.transform);
            // カメラ。Radial は製品の写像(Smooth Log、S = 1)で、論理 near 3 cm(M = 10)です。
            var cameraPose=Root(world,"Main Camera",L.Vector3.Zero,Q.identity);
            Camera camera=ConfigureCamera(cameraPose.gameObject);
            ConfigureMoonPool(moonRoot.GetComponent<global::VirtualGeometry.World.PlanetHeightTerrainSource>());
            var moonSurface=ConfigureMoonSurface(moonRoot,cameraPose);
            var earthSurface=earthRoot.GetComponent<EarthToMoonEarthSurface>();if(earthSurface==null){earthSurface=earthRoot.gameObject.AddComponent<EarthToMoonEarthSurface>();}
            earthSurface.Configure(Load<TextAsset>(EarthHeightPath),EarthHeightWidth,EarthHeightRows,earthMaterial,cameraPose,islandHeights,islandHash);
            EditorUtility.SetDirty(earthSurface);
            if(earthRoot.GetComponent<EarthToMoonIslandShading>()==null){earthRoot.gameObject.AddComponent<EarthToMoonIslandShading>();}
            Light sun=ConfigureSun(scene);
            var atmosphere=cameraPose.GetComponent<EarthToMoonAtmosphere>();if(atmosphere==null){atmosphere=cameraPose.gameObject.AddComponent<EarthToMoonAtmosphere>();}
            atmosphere.Configure(Load<Shader>(Folder+"/Shaders/AtmosphereComposite.shader"),Load<Shader>(Folder+"/Shaders/AtmosphereLut.shader"),Load<Texture2D>("Assets/Omni/Demos/Shared/Earth/Textures/EarthClouds8k.png"),camera,cameraPose,sun);
            // 体積雲(島の近くの立体的な積雲、DX12の拡張)を有効にします。WebGPUではEarthToMoonAtmosphereが常に描きません。
            atmosphere.ConfigureCloudVolume(CloudNoiseTexture(),true);
            EditorUtility.SetDirty(atmosphere);
            var director=ConfigureDirector(scene,cameraPose,camera,moonSurface,sun,new[]{earthCabin,moonCabin,ship},doors,grips);
            director.ConfigureEarthSurface(earthSurface);
            var walker=director.GetComponent<EarthToMoonWalker>();if(walker==null){walker=director.gameObject.AddComponent<EarthToMoonWalker>();}
            walker.Configure(director,earthSurface,moonSurface,ground,surfaceFrame);
            EditorUtility.SetDirty(walker);
            ConfigureHud(scene,director);
            ConfigurePostProcess(scene,director);
            int swept=0;
            foreach(var root in new[]{ground,earthDock,moonDock,earthCabin,moonCabin,ship,surfaceFrame}){swept+=Sweep(root.transform);}
            foreach(string tether in new[]{"EarthTether","MoonTether"}){swept+=Sweep(FindOwned(world,tether));}
            RenderSettings.fog=false;RenderSettings.ambientMode=AmbientMode.Flat;RenderSettings.ambientLight=new Color(0.18f,0.2f,0.23f);
            RenderSettings.skybox=Load<Material>(Folder+"/Materials/Starfield.mat");RenderSettings.sun=sun;
            return FormattableString.Invariant($"swept={swept}; tetherSegments={ribbons}; anchorLongitude={EarthToMoonRideModel.EarthLongitude}; padElevation={EarthToMoonRideModel.EarthPadElevation}; duration={director.Duration}; {islandReport}");
        }

        private static void LoadMaterials(){
            s_White=Load<Material>(Folder+"/Materials/Ceramic.mat");s_Dark=Load<Material>(Folder+"/Materials/Graphite.mat");
            s_FoundationCyan=Load<Material>(Folder+"/Materials/FoundationCyan.mat");s_Amber=Load<Material>(Folder+"/Materials/LunarAmber.mat");
            s_Blue=Load<Material>(Folder+"/Materials/SolarBlue.mat");s_Glass=Load<Material>(Folder+"/Materials/ObservationGlass.mat");
        }
        private static T Load<T>(string path) where T:UnityEngine.Object{
            T asset=AssetDatabase.LoadAssetAtPath<T>(path);
            if(asset==null){throw new FileNotFoundException("EarthToMoonの共有資産がありません。",path);}
            return asset;
        }

        private static GameObject RootObject(Scene scene,string id){
            foreach(GameObject root in scene.GetRootGameObjects()){
                var role=root.GetComponent<EarthToMoonGeneratedRole>();
                if(role!=null&&role.Id==id){return root;}
            }
            foreach(GameObject root in scene.GetRootGameObjects()){if(root.name==id){throw new InvalidOperationException("生成役割名と未所有オブジェクトが競合しています: "+id);}}
            var created=new GameObject(id);SceneManager.MoveGameObjectToScene(created,scene);
            created.AddComponent<EarthToMoonGeneratedRole>().Configure(id);
            return created;
        }
        private static L.Transform Root(Transform parent,string id,L.Vector3 position,Q rotation){
            Transform child=FindOwned(parent,id);GameObject g;
            if(child==null){g=new GameObject(id);g.transform.SetParent(parent,false);g.AddComponent<EarthToMoonGeneratedRole>().Configure(id);}
            else{g=child.gameObject;}
            s_Touched.Add(g.transform);
            var pose=g.GetComponent<L.Transform>();if(pose==null){pose=g.AddComponent<L.Transform>();}
            pose.LocalPosition=position;pose.LocalRotation=EarthToMoonMath.Rotation(rotation);pose.SyncUnityTransform();return pose;
        }
        private static Transform FindOwned(Transform parent,string id){
            foreach(Transform child in parent){var role=child.GetComponent<EarthToMoonGeneratedRole>();if(role!=null&&role.Id==id){return child;}}
            if(parent.Find(id)!=null){throw new InvalidOperationException("生成役割名と未所有オブジェクトが競合しています: "+id);}
            return null;
        }
        /// <summary>組み込みPrimitiveの部品。Colliderと影は持たず、Unity Transformのローカル値で親Logical Rootに従います。</summary>
        private static Transform Part(Transform parent,string id,PrimitiveType type,V position,V scale,Material material){
            Transform t=FindOwned(parent,id);
            if(t==null){
                GameObject g=GameObject.CreatePrimitive(type);g.name=id;g.transform.SetParent(parent,false);
                UnityEngine.Object.DestroyImmediate(g.GetComponent<Collider>());
                g.AddComponent<EarthToMoonGeneratedRole>().Configure(id);t=g.transform;
            }
            s_Touched.Add(t);
            var logical=t.GetComponent<L.Transform>();
            if(logical!=null){logical.LocalPosition=EarthToMoonMath.Local(position.x,position.y,position.z);logical.LocalScale=EarthToMoonMath.Local(scale.x,scale.y,scale.z);logical.SyncUnityTransform();}
            else{t.localPosition=position;t.localScale=scale;t.localRotation=Q.identity;}
            var renderer=t.GetComponent<MeshRenderer>();renderer.sharedMaterial=material;renderer.shadowCastingMode=ShadowCastingMode.Off;renderer.receiveShadows=false;
            return t;
        }
        private static Transform Cube(Transform parent,string id,V position,V scale,Material material){return Part(parent,id,PrimitiveType.Cube,position,scale,material);}
        /// <summary>局所人工物をRadial剛体(RadialRigidAnchor)として生成します。頂点追加やTransform補正は行いません。</summary>
        private static Transform RigidCube(Transform parent,string id,V position,V scale,Material material){
            Transform part=Cube(parent,id,position,scale,material);
            if(part.GetComponent<L.RadialRigidAnchor>()==null){part.gameObject.AddComponent<L.RadialRigidAnchor>();}
            return part;
        }
        private static void Beam(Transform p,string id,V a,V b,float width,Material m){var t=Cube(p,id,(a+b)/2,new V(width,(b-a).magnitude,width),m);t.localRotation=Q.FromToRotation(V.up,b-a);}
        private static void RigidBeam(Transform p,string id,V a,V b,float width,Material m){var t=RigidCube(p,id,(a+b)/2,new V(width,(b-a).magnitude,width),m);t.localRotation=Q.FromToRotation(V.up,b-a);}

        /// <summary>島の地上アンカー。局所海面と、手続きメッシュの地上アンカー一式を生成します。局所海面のRendererを返します。</summary>
        /// <summary>基礎直下を除く±100kmの局所海面。パッド面より海抜分だけ下に置き、地表付近の曲率を正確に表します。</summary>

        /// <summary>
        /// 表面LOD準備前の立方体球。各面を面中心基準の有限座標でMesh化し、中心をLogical位置に置きます。
        /// equirectUvがtrueなら、地球の天体座標(+Z北極、+Y経度0)の正距円筒UV(u=atan2(X,Y)/2π+0.5、v=asin(Z)/π+0.5)を面中心基準で連続させて付けます。
        /// </summary>

        /// <summary>役割IDが一致する旧生成物を削除します(形式を置き換えた要素の後始末)。</summary>
        private static void RemoveOwned(Transform parent,string id){
            Transform owned=FindOwned(parent,id);
            if(owned!=null){UnityEngine.Object.DestroyImmediate(owned.gameObject);}
        }

        public static readonly string LunarShaderPath="Assets/Omni/Demos/Shared/Moon/Shaders/LunarRockLit.shader";

        /// <summary>月面の岩の材質の元(LunarRockLit)。値は資産(LunarSurface.mat)が持ち、シェーダーと近景の詳細層だけを組み直します。月の地形(VG)の材質もこの値を写します。</summary>
        private static Material LunarMaterial(){
            // 岩の材質の元(LunarSurface.mat)。値(月面のカラー・滑らかさなど)はこの資産が持ち、シェーダー(LunarRockLit)と近景の詳細の画像だけを組み直す。
            string path="Assets/Omni/Demos/Shared/Moon/Materials/LunarSurface.mat";
            Material material=AssetDatabase.LoadAssetAtPath<Material>(path);
            if(material==null){throw new InvalidOperationException(path+"がありません。");}
            material.shader=Load<Shader>(LunarShaderPath);
            material.SetTexture("_MoonDetailA",Load<Texture2DArray>("Assets/Omni/Demos/Shared/Moon/Textures/MoonDetailA.png"));
            material.SetTexture("_MoonDetailN",Load<Texture2DArray>("Assets/Omni/Demos/Shared/Moon/Textures/MoonDetailN.png"));
            EditorUtility.SetDirty(material);
            return material;
        }
        public static readonly string LunarTerrainShaderPath="Assets/Omni/Demos/Shared/Moon/Shaders/LunarTerrainVG.vgshader";
        /// <summary>月の地形(VG)の材質(LunarTerrain.mat)。LunarRockLitの材質(LunarSurface.mat)の値を写し、シェーダーだけLunarTerrainVG.vgshaderにします。</summary>
        private static Material LunarTerrainMaterial(){
            Material source=LunarMaterial();
            Shader shader=Load<Shader>(LunarTerrainShaderPath);
            string path="Assets/Omni/Demos/Shared/Moon/Materials/LunarTerrain.mat";
            Material material=AssetDatabase.LoadAssetAtPath<Material>(path);
            if(material==null){material=new Material(shader){name="LunarTerrain"};AssetDatabase.CreateAsset(material,path);}
            material.shader=shader;
            material.CopyPropertiesFromMaterial(source);
            material.shader=shader;
            material.SetTexture("_MoonDetailA",source.GetTexture("_MoonDetailA"));
            material.SetTexture("_MoonDetailN",source.GetTexture("_MoonDetailN"));
            EditorUtility.SetDirty(material);
            return material;
        }
        /// <summary>
        /// 保存済みのEarthToMoon.unityの月(MoonRoot)を、VGの地形へ直接更新します(月の代替の球MoonFallback_*を消し、PlanetHeightTerrainSource・OmniPlanetPlacementを足し、
        /// MoonSurfaceを組み直す)。Build()はSceneの全体を作り直すので、島の元データ(Tools/PrepareEarthToMoonIsland.py)が無い環境では走りません。
        /// その代わり、月だけを更新できます。Build()の月の組み立て(Populate)と同じ結果になります(MoonRoot の回転は EarthToMoonRideModel.MoonBodyRotation)。
        /// 共有のEditorで開いているSceneを置き換えないよう、EarthToMoon.unityは追加で開き、開いていなかった場合は保存後に閉じます。
        /// </summary>
        public static string ApplyMoonTerrain(){
            Scene scene=SceneManager.GetSceneByPath(ScenePath);
            bool opened=false;
            if(!scene.IsValid()||!scene.isLoaded){scene=EditorSceneManager.OpenScene(ScenePath,OpenSceneMode.Additive);opened=true;}
            try{
            EarthToMoonDirector director=null;
            foreach(GameObject root in scene.GetRootGameObjects()){director=root.GetComponentInChildren<EarthToMoonDirector>(true);if(director!=null){break;}}
            if(director==null){throw new InvalidOperationException("EarthToMoonDirectorがSceneにありません。");}
            L.Transform moonRoot=null;
            foreach(L.Transform candidate in UnityEngine.Object.FindObjectsByType<L.Transform>(FindObjectsInactive.Include)){
                if(candidate.name=="MoonRoot"&&candidate.gameObject.scene==scene){moonRoot=candidate;break;}
            }
            if(moonRoot==null){throw new InvalidOperationException("MoonRootがSceneにありません。");}
            // 月のローカル座標は VG の向き(Moon デモのパックと同じ)。外から見た月の向きは変わらない。
            moonRoot.LocalRotation=EarthToMoonMath.Rotation(EarthToMoonRideModel.MoonBodyRotation);moonRoot.SyncUnityTransform();
            int removed=0;
            for(int i=moonRoot.transform.childCount-1;i>=0;i--){
                Transform child=moonRoot.transform.GetChild(i);
                if(!child.name.StartsWith("MoonFallback_",StringComparison.Ordinal)){continue;}
                UnityEngine.Object.DestroyImmediate(child.gameObject);removed++;
            }
            if(moonRoot.GetComponent<global::VirtualGeometry.World.PlanetHeightTerrainSource>()==null){moonRoot.gameObject.AddComponent<global::VirtualGeometry.World.PlanetHeightTerrainSource>();}
            if(moonRoot.GetComponent<global::VirtualGeometry.Omni.OmniPlanetPlacement>()==null){moonRoot.gameObject.AddComponent<global::VirtualGeometry.Omni.OmniPlanetPlacement>();}
            ConfigureMoonPool(moonRoot.GetComponent<global::VirtualGeometry.World.PlanetHeightTerrainSource>());
            ConfigureMoonSurface(moonRoot,director.CameraPose);
            EditorSceneManager.MarkSceneDirty(scene);
            if(!EditorSceneManager.SaveScene(scene)){throw new InvalidOperationException("Sceneを保存できません: "+ScenePath);}
            // 月を描くVGの描画Featureを、品質レベルの両方のRenderer(PC High=Windows、Mobile High=WebGPU)に足します。足さないRendererでは月が描かれません。
            int features=0;
            foreach(string rendererPath in new[]{"Assets/Settings/PC/PC_High_Renderer.asset","Assets/Settings/Mobile/Mobile_High_Renderer.asset"}){
                var rendererData=AssetDatabase.LoadAssetAtPath<UnityEngine.Rendering.Universal.UniversalRendererData>(rendererPath);
                if(rendererData==null){throw new InvalidOperationException("Rendererがありません: "+rendererPath);}
                global::VirtualizedGeometry.Editor.VirtualGeometryRendererSetup.EnsureFeature(rendererData);features++;
            }
            AssetDatabase.SaveAssets();
            return "removedFallback="+removed+"; vgFeatureRenderers="+features+"; moon terrain applied (body rotation + Moon packs)";
            }finally{
                if(opened&&scene.IsValid()&&scene.isLoaded){EditorSceneManager.CloseScene(scene,true);}
            }
        }
        /// <summary>
        /// MoonRoot の月の部品(デモ共通の <see cref="MoonSurface"/>)を組み直し、EarthToMoon の高さの組み立て(<see cref="EarthToMoonMoonHeights"/>、SLDEM と地ならし)を足します。
        /// 材質・読み込みの設定・岩の型はデモ共通の資産(Demos/Shared/Moon)を使います。
        /// </summary>
        private static MoonSurface ConfigureMoonSurface(L.Transform moonRoot,L.Transform viewer){
            // MoonRoot はデモ共通の月の Prefab(Demos/Shared/Moon/Moon.prefab)の写し。名前・位置・向きは写しの上書きとして保つ。
            Omni.Moon.Editor.MoonPrefabBuilder.ConvertToPrefabInstance(moonRoot.gameObject);
            var moonSurface=moonRoot.GetComponent<MoonSurface>();if(moonSurface==null){moonSurface=moonRoot.gameObject.AddComponent<MoonSurface>();}
            moonSurface.Configure(Load<MoonStreamingSettings>(MoonStreamingSettingsPath),LunarTerrainMaterial(),LunarMaterial(),viewer,Load<TextAsset>(Omni.Moon.Editor.MoonPrefabBuilder.RockShapesPath));
            EditorUtility.SetDirty(moonSurface);
            var heights=moonRoot.GetComponent<EarthToMoonMoonHeights>();if(heights==null){heights=moonRoot.gameObject.AddComponent<EarthToMoonMoonHeights>();}
            heights.Configure(Load<TextAsset>(MoonRegionalPath),MoonRegionalHash);
            EditorUtility.SetDirty(heights);
            return moonSurface;
        }
        /// <summary>月の地形のCellのpool。降下は約1500個のCellを使うので、既定の1024では足りず(要求が割り当てられず描けない)、2048にします(頂点buffer約290 MB)。WebGPUはVG側が上限(128 MiB)に収まる数へ減らします。</summary>
        public const int MoonPoolCapacity=3072;
        /// <summary>1 camera あたりに描く Cell の上限。島の空撮(約1100 Cell)が既定の1024を超えて描けなくなるため、1536にします(可視 index buffer 約160 MB)。</summary>
        private static void ConfigureMoonPool(global::VirtualGeometry.World.PlanetHeightTerrainSource source)=>ConfigureTerrainPool(source);
        /// <summary>月・地球の地形のCellのpoolを2048にします(<see cref="MoonPoolCapacity"/>)。</summary>
        private static void ConfigureTerrainPool(global::VirtualGeometry.World.PlanetHeightTerrainSource source){
            if(source==null){return;}
            var so=new SerializedObject(source);
            so.FindProperty("poolCapacity").intValue=MoonPoolCapacity;
            so.ApplyModifiedPropertiesWithoutUndo();EditorUtility.SetDirty(source);
        }
        public static readonly string EarthTerrainShaderPath=Folder+"/Shaders/EarthTerrainVG.vgshader";
        /// <summary>
        /// 保存済みのEarthToMoon.unityの地球(EarthRoot)を、VGの地形へ直接更新します(代替の立方体球EarthFallback_*と局所の海面SeaPatchを消し、
        /// PlanetHeightTerrainSource・OmniPlanetPlacementを足し、EarthToMoonEarthSurfaceを組み直す)。ApplyMoonTerrainと同じく、Build()が走らない環境でも使えます。
        /// 島の高さ格子とhashは、保存済みのEarthToMoonEarthSurfaceの値を引き継ぎます。
        /// </summary>
        public static string ApplyEarthTerrain(){
            Scene scene=EditorSceneManager.OpenScene(ScenePath,OpenSceneMode.Single);
            var director=UnityEngine.Object.FindAnyObjectByType<EarthToMoonDirector>();
            if(director==null){throw new InvalidOperationException("EarthToMoonDirectorがSceneにありません。");}
            var earthSurface=UnityEngine.Object.FindAnyObjectByType<EarthToMoonEarthSurface>();
            if(earthSurface==null){throw new InvalidOperationException("EarthToMoonEarthSurfaceがSceneにありません。");}
            var serialized=new SerializedObject(earthSurface);
            var islandHeights=serialized.FindProperty("m_IslandHeights").objectReferenceValue as TextAsset;
            string islandHash=serialized.FindProperty("m_IslandHash").stringValue;
            var earthRoot=earthSurface.gameObject;
            int removed=0;
            var doomed=new List<GameObject>();
            foreach(Transform t in UnityEngine.Object.FindObjectsByType<Transform>(FindObjectsInactive.Include)){
                if(t.gameObject.scene!=scene){continue;}
                if(t.name.StartsWith("EarthFallback_",StringComparison.Ordinal)||t.name=="SeaPatch"){doomed.Add(t.gameObject);}
            }
            foreach(GameObject o in doomed){if(o!=null){UnityEngine.Object.DestroyImmediate(o);removed++;}}
            if(earthRoot.GetComponent<global::VirtualGeometry.World.PlanetHeightTerrainSource>()==null){earthRoot.AddComponent<global::VirtualGeometry.World.PlanetHeightTerrainSource>();}
            if(earthRoot.GetComponent<global::VirtualGeometry.Omni.OmniPlanetPlacement>()==null){earthRoot.AddComponent<global::VirtualGeometry.Omni.OmniPlanetPlacement>();}
            ConfigureTerrainPool(earthRoot.GetComponent<global::VirtualGeometry.World.PlanetHeightTerrainSource>());
            earthSurface.Configure(Load<TextAsset>(EarthHeightPath),EarthHeightWidth,EarthHeightRows,EarthMaterial(),director.CameraPose,islandHeights,islandHash);
            EditorUtility.SetDirty(earthSurface);
            EditorSceneManager.MarkSceneDirty(scene);
            if(!EditorSceneManager.SaveScene(scene)){throw new InvalidOperationException("Sceneを保存できません: "+ScenePath);}
            AssetDatabase.SaveAssets();
            return "removedFallback="+removed+"; earth terrain applied; island="+(islandHeights!=null);
        }
        public static readonly string EarthHeightPath="Assets/Omni/Demos/Shared/Earth/Data/earth-gebco08-2880x1440-meters.bytes";
        /// <summary>地球の陸標高(EarthHeightPath)の寸法。</summary>
        public const int EarthHeightWidth=2880,EarthHeightRows=1440;

        /// <summary>地球の地形(VG)の材質(EarthTerrain.mat、EarthTerrainVG.vgshader)。昼・夜・陸マスク・雲の生成済みテクスチャを割り当てます。</summary>
        private static Material EarthMaterial(){
            Shader shader=Load<Shader>(EarthTerrainShaderPath);
            string path=Folder+"/Materials/EarthTerrain.mat";
            Material material=AssetDatabase.LoadAssetAtPath<Material>(path);
            if(material==null){material=new Material(shader){name="EarthTerrain"};AssetDatabase.CreateAsset(material,path);}
            material.shader=shader;
            material.SetTexture("_BaseMap",Load<Texture2D>("Assets/Omni/Demos/Shared/Earth/Textures/EarthDay8k.jpg"));
            material.SetTexture("_NightMap",Load<Texture2D>("Assets/Omni/Demos/Shared/Earth/Textures/EarthNight8k.jpg"));
            material.SetTexture("_LandMask",Load<Texture2D>("Assets/Omni/Demos/Shared/Earth/Textures/EarthLandMask8k.png"));
            material.SetTexture("_CloudMap",Load<Texture2D>("Assets/Omni/Demos/Shared/Earth/Textures/EarthClouds8k.png"));
            EditorUtility.SetDirty(material);
            return material;
        }

        private static Camera ConfigureCamera(GameObject g){
            g.tag="MainCamera";
            Camera camera=g.GetComponent<Camera>();if(camera==null){camera=g.AddComponent<Camera>();}
            camera.clearFlags=CameraClearFlags.Skybox;camera.fieldOfView=55;camera.nearClipPlane=0.3f;camera.farClipPlane=1000;
            var data=g.GetComponent<UniversalAdditionalCameraData>();if(data==null){data=g.AddComponent<UniversalAdditionalCameraData>();}
            data.SetRenderer(0);data.renderPostProcessing=true;data.antialiasing=AntialiasingMode.SubpixelMorphologicalAntiAliasing;
            // 大気合成が深度から物理距離を復元するため、このカメラだけ深度テクスチャを要求します。
            data.requiresDepthOption=CameraOverrideOption.On;
            RadialCamera radial=g.GetComponent<RadialCamera>();if(radial==null){radial=g.AddComponent<RadialCamera>();}
            // 保存時に有効にしておく（標準状態の形に揃えて無効で保存すると、描画方式が標準の記録では有効に戻らず、遠方が Camera の far で切られて描かれない）。
            radial.enabled=true;
            radial.nearClip=L.ScalarField.FromString("0.03");radial.farClip=L.ScalarField.FromString("1000000000");
            if(g.GetComponent<AudioListener>()==null){g.AddComponent<AudioListener>();}
            return camera;
        }
        private static Light ConfigureSun(Scene scene){
            GameObject g=RootObject(scene,"Sunlight");
            Light light=g.GetComponent<Light>();if(light==null){light=g.AddComponent<Light>();}
            light.type=LightType.Directional;light.intensity=1.6f;light.color=new Color(1,0.96f,0.9f);light.shadows=LightShadows.None;
            g.transform.rotation=EarthToMoonPhaseLighting.SunRotation(0);
            return light;
        }
        private static EarthToMoonDirector ConfigureDirector(Scene scene,L.Transform cameraPose,Camera camera,MoonSurface moonSurface,Light sun,L.Transform[] vehicles,Transform[] doors,Transform[] grips){
            GameObject g=RootObject(scene,"Demo Director");
            var timeline=g.GetComponent<PlayableDirector>();if(timeline==null){timeline=g.AddComponent<PlayableDirector>();}
            timeline.playOnAwake=false;timeline.extrapolationMode=DirectorWrapMode.Hold;
            var control=g.GetComponent<L.BakePlaybackController>();if(control==null){control=g.AddComponent<L.BakePlaybackController>();}
            var director=g.GetComponent<EarthToMoonDirector>();if(director==null){director=g.AddComponent<EarthToMoonDirector>();}
            director.AssignCelestialCatalogForEditor();
            var sources=g.GetComponents<AudioSource>();
            AudioSource ambience;if(sources.Length>0){ambience=sources[0];}else{ambience=g.AddComponent<AudioSource>();}
            ambience.clip=Load<AudioClip>(Folder+"/Audio/CabinAmbience.wav");ambience.loop=true;ambience.volume=0.16f;ambience.playOnAwake=false;ambience.spatialBlend=0;
            AudioSource music;if(sources.Length>1){music=sources[1];}else{music=g.AddComponent<AudioSource>();}
            music.playOnAwake=false;music.volume=0.35f;
            var rig=g.GetComponent<EarthToMoonRideRig>();if(rig==null){rig=g.AddComponent<EarthToMoonRideRig>();}
            if(g.GetComponent<EarthToMoonJourneySound>()==null){g.AddComponent<EarthToMoonJourneySound>();}
            var lighting=g.GetComponent<EarthToMoonPhaseLighting>();if(lighting==null){lighting=g.AddComponent<EarthToMoonPhaseLighting>();}
            var main=Definition("Journey",false);var preview=Definition("LunarGate",true);
            director.Configure(main,timeline,control,cameraPose,camera,ambience,moonSurface);
            var mainTimeline=Timeline(main,"Journey",director,music,out string mainGuid,out string mainHash,out EarthToMoonRideBake rides);
            var previewTimeline=Timeline(preview,"LunarGate",director,music,out string previewGuid,out string previewHash,out EarthToMoonRideBake previewRides);
            rig.Configure(rides,previewRides,vehicles,doors,grips);
            string sceneGuid=AssetDatabase.AssetPathToGUID(ScenePath);
            director.ConfigureSequences(main,preview,mainTimeline,previewTimeline,sceneGuid,mainGuid,mainHash,previewGuid,previewHash,rig);
            lighting.Configure(director,sun);
            director.SelectSequence(false);director.Seek(0);rig.Apply(0);
            EditorUtility.SetDirty(director);EditorUtility.SetDirty(rig);EditorUtility.SetDirty(lighting);
            return director;
        }
        private static void ConfigureHud(Scene scene,EarthToMoonDirector director){
            GameObject g=RootObject(scene,"Demo HUD");
            var document=g.GetComponent<UIDocument>();if(document==null){document=g.AddComponent<UIDocument>();}
            string path=Folder+"/UI/EarthToMoonPanel.asset";
            PanelSettings panel=AssetDatabase.LoadAssetAtPath<PanelSettings>(path);
            if(panel==null){
                panel=ScriptableObject.CreateInstance<PanelSettings>();panel.name="EarthToMoonPanel";
                panel.scaleMode=PanelScaleMode.ConstantPixelSize;panel.scale=1f;panel.referenceResolution=new Vector2Int(1920,1080);
                AssetDatabase.CreateAsset(panel,path);
            }
            document.panelSettings=panel;
            var hud=g.GetComponent<EarthToMoonHud>();if(hud==null){hud=g.AddComponent<EarthToMoonHud>();}
            hud.Configure(director);EditorUtility.SetDirty(hud);
        }
        private static EarthToMoonDefinition Definition(string name,bool preview){
            string path=Folder+"/Configuration/"+name+".asset";
            var d=AssetDatabase.LoadAssetAtPath<EarthToMoonDefinition>(path);
            if(d==null){d=ScriptableObject.CreateInstance<EarthToMoonDefinition>();AssetDatabase.CreateAsset(d,path);}
            d.name=name;d.ConfigureJourney(preview);EditorUtility.SetDirty(d);return d;
        }
        /// <summary>120HzでカメラPoseBakeと乗り物Bakeを書き出し、字幕・音楽Trackを同期したTimelineを返します。</summary>
        private static TimelineAsset Timeline(EarthToMoonDefinition definition,string name,EarthToMoonDirector owner,AudioSource music,out string guid,out string hash,out EarthToMoonRideBake rides){
            string path=Folder+"/Timeline/"+name+".playable";
            var timeline=AssetDatabase.LoadAssetAtPath<TimelineAsset>(path);
            if(timeline==null){timeline=ScriptableObject.CreateInstance<TimelineAsset>();AssetDatabase.CreateAsset(timeline,path);}
            int rate=EarthToMoonRideBake.SamplesPerSecond;double interval=1d/rate;int count=(int)(definition.Duration*rate)+1;
            L.PoseBakeChannel camera=CameraChannel(definition);
            string sceneGuid=AssetDatabase.AssetPathToGUID(ScenePath);guid=AssetDatabase.AssetPathToGUID(path);hash=Hash128.Compute(EditorJsonUtility.ToJson(definition)).ToString();
            var bake=ScriptableObject.CreateInstance<L.PoseBake>();bake.name=name+"PoseBake";
            bake.SetData(sceneGuid,guid,hash,"static-route-v1",0,interval,count,new[]{"Earth","Moon"},new[]{camera});
            bake=SaveAsset(bake,Folder+"/Timeline/"+name+"PoseBake.asset");
            // 乗り物Bakeは作り直し(EarthToMoonRideBakeAssets)と同じ計算で、Build()の最初に固定GUIDで用意した資産へ写す。
            EarthToMoonRideBakeAssets.Sequence sequence=EarthToMoonRideBakeAssets.Find(name);
            if(sequence.Preview!=definition.LunarPreview){throw new InvalidOperationException(name+"の章定義と乗り物Bakeの区間(本編/月側確認区間)が食い違っています。");}
            EarthToMoonRideBakeAssets.RequireFixedGuid(sequence);
            rides=SaveAsset(EarthToMoonRideBakeAssets.Create(definition,name),sequence.AssetPath);
            L.PoseBakeTrack cameraTrack=null;EarthToMoonPresentationTrack captions=null;AudioTrack audio=null;
            foreach(var track in timeline.GetRootTracks()){
                if(track is L.PoseBakeTrack pt&&cameraTrack==null){cameraTrack=pt;}
                if(track is EarthToMoonPresentationTrack et&&captions==null){captions=et;}
                if(track is AudioTrack at&&audio==null){audio=at;}
            }
            if(cameraTrack==null){cameraTrack=timeline.CreateTrack<L.PoseBakeTrack>(null,"Logical Camera / continuous");}
            cameraTrack.ChannelTargetPath="Camera";
            TimelineClip clip=null;foreach(var c in cameraTrack.GetClips()){clip=c;break;}
            // クリップの置き方(開始・長さ・Clip In)は Timeline のアセットが正本なので、初めて作るときだけ決める(作り直しでは焼き込みの中身だけを替える)。
            if(clip==null){clip=cameraTrack.CreateClip<L.PoseBakeClip>();clip.start=0;clip.duration=definition.Duration;}
            ((L.PoseBakeClip)clip.asset).Bake=bake;((L.PoseBakeClip)clip.asset).ChannelTargetPath="Camera";
            if(captions==null){captions=timeline.CreateTrack<EarthToMoonPresentationTrack>(null,"日本語字幕 / chapters");}
            // 字幕の章のクリップは Timeline のアセットが正本(クリップの時刻が字幕を出す時刻)。無いときだけ章の定義から作り、あれば時刻を変えない。
            // 章番号が未設定のクリップ(以前の形)には、開始の順に章番号を入れる。
            var clips=new List<TimelineClip>(captions.GetClips());int desired=definition.Shots.Length-1;
            if(clips.Count==0){
                for(int i=0;i<desired;i++){
                    TimelineClip c=captions.CreateClip<EarthToMoonPresentationPlayableClip>();
                    c.start=definition.Shots[i].Time;c.duration=definition.Shots[i+1].Time-c.start;c.displayName=definition.Shots[i].Title;
                    ((EarthToMoonPresentationPlayableClip)c.asset).Chapter=definition.ChapterAt(i);
                }
            }else{
                clips.Sort((a,b)=>a.start.CompareTo(b.start));
                for(int i=0;i<clips.Count;i++){
                    if(clips[i].asset is EarthToMoonPresentationPlayableClip c&&c.Chapter<0){c.Chapter=definition.ChapterAt(Math.Min(i,desired-1));EditorUtility.SetDirty(c);}
                }
            }
            if(audio==null){audio=timeline.CreateTrack<AudioTrack>(null,"Original ambient score");}
            TimelineClip score=null;foreach(var c in audio.GetClips()){score=c;break;}
            if(score==null){score=audio.CreateClip<AudioPlayableAsset>();}
            score.start=0;score.duration=definition.Duration;var sound=(AudioPlayableAsset)score.asset;sound.clip=Load<AudioClip>(Folder+"/Audio/LunarScore.wav");sound.loop=true;
            owner.Timeline.SetGenericBinding(cameraTrack,owner.CameraPose);owner.Timeline.SetGenericBinding(captions,owner);owner.Timeline.SetGenericBinding(audio,music);
            EditorUtility.SetDirty(timeline);
            Omni.Editor.ReferencedSubAssetCleaner.RemoveUnreferencedSubAssets(timeline);
            return timeline;
        }
        /// <summary>
        /// カメラのPoseBakeチャンネル(120 Hz)を計算します。Timeline()と、保存済みのPoseBakeが今の生成器の出力と一致するかのテストが使います
        /// (乗り物Bakeは無ければ今の生成器で作り直すので、カメラのPoseBakeが古いと輸送船の中でカメラと船の位置が食い違う)。
        /// </summary>
        internal static L.PoseBakeChannel CameraChannel(EarthToMoonDefinition definition){
            int rate=EarthToMoonRideBake.SamplesPerSecond;double interval=1d/rate;int count=(int)(definition.Duration*rate)+1;
            var camera=L.PoseBakeChannel.CreateForBake("Camera",L.PoseBakeChannelKind.CameraPose,count);
            for(int i=0;i<count;i++){
                double time=i*interval;definition.Sample(time,out L.Position3 p,out L.Quaternion q);
                camera.WritePosition(i,p);camera.WriteRotation(i,q);camera.WriteCameraSettings(i,0,55,0.03f,1000);camera.WriteDistance(i,EarthToMoonMath.Number(1));camera.WriteLookOffset(i,L.Vector3.Zero);
            }
            return camera;
        }
        /// <summary>
        /// カメラのPoseBake(Timeline/*PoseBake.asset)だけを今の生成器の出力で書き直します(SceneとTimelineは変えない)。
        /// 乗り物Bakeは起動時に今の生成器で作り直されるので、カメラ側が古いままだと輸送船の中でカメラと船が数cmずれて振動する(Journeyの180秒付近)。
        /// メタ情報(Scene・Timelineの識別子とdefinitionのハッシュ)は既存の資産のものを保つ。書き直した資産の名前を返す。
        /// </summary>
        public static string RebuildCameraBakes(){
            var report=new System.Text.StringBuilder();
            foreach(string name in new[]{"Journey","LunarGate"}){
                string path=Folder+"/Timeline/"+name+"PoseBake.asset";
                var existing=AssetDatabase.LoadAssetAtPath<L.PoseBake>(path);
                if(existing==null){throw new InvalidOperationException(path+"がありません。EarthToMoonSceneBuilder.Build()で作ってください。");}
                EarthToMoonRideBakeAssets.Sequence sequence=EarthToMoonRideBakeAssets.Find(name);
                EarthToMoonDefinition definition=EarthToMoonRideBakeAssets.CreateDefinition(sequence);
                try{
                    L.PoseBakeChannel camera=CameraChannel(definition);
                    var bake=ScriptableObject.CreateInstance<L.PoseBake>();bake.name=name+"PoseBake";
                    bake.SetData(existing.SceneGuid,existing.SourceGuid,existing.SourceContentHash,"static-route-v1",0,1d/EarthToMoonRideBake.SamplesPerSecond,camera.SampleCount,existing.TargetIds,new[]{camera});
                    SaveAsset(bake,path);
                    report.Append(name).Append(": ").Append(camera.SampleCount).Append(" samples; ");
                }finally{UnityEngine.Object.DestroyImmediate(definition);}
            }
            AssetDatabase.SaveAssets();
            return report.ToString();
        }
        /// <summary>生成AssetのGUIDを保った更新です。EarthToMoonフォルダ内の専用生成物だけを対象にします。</summary>
        internal static T SaveAsset<T>(T asset,string path) where T:UnityEngine.Object{
            if(!path.StartsWith(Folder+"/",StringComparison.Ordinal)){throw new ArgumentException("EarthToMoonフォルダ外へは書き込みません: "+path);}
            T existing=AssetDatabase.LoadAssetAtPath<T>(path);
            if(existing!=null){
                if(asset is Mesh source&&existing is Mesh target){CopyMesh(source,target);}
                else{EditorUtility.CopySerialized(asset,existing);}
                UnityEngine.Object.DestroyImmediate(asset);EditorUtility.SetDirty(existing);return existing;
            }
            AssetDatabase.CreateAsset(asset,path);return asset;
        }

        /// <summary>
        /// 生成したメッシュを既存のメッシュ資産へ写します。EditorUtility.CopySerializedはCPU側のデータとファイルだけを更新し、
        /// 読み込み済みのMeshのGPUの頂点・索引バッファを送り直しません(新しい索引と古い頂点で描かれ、塔のフィンが搭乗路をふさいだ)。
        /// MeshのAPIで写してGPUへ送り直させます。生成物が使わない属性(骨・ブレンドシェイプ)は扱わず、あれば失敗させます。
        /// </summary>
        internal static void CopyMesh(Mesh source,Mesh target){
            if(source.blendShapeCount>0||source.HasVertexAttribute(VertexAttribute.BlendWeight)){throw new NotSupportedException("骨やブレンドシェイプを持つメッシュは写せません: "+source.name);}
            target.Clear();
            target.name=source.name;
            target.indexFormat=source.indexFormat;
            target.SetVertices(source.vertices);
            if(source.HasVertexAttribute(VertexAttribute.Normal)){target.SetNormals(source.normals);}
            if(source.HasVertexAttribute(VertexAttribute.Tangent)){target.SetTangents(source.tangents);}
            if(source.HasVertexAttribute(VertexAttribute.Color)){target.SetColors(source.colors);}
            for(int channel=0;channel<8;channel++){
                var attribute=(VertexAttribute)((int)VertexAttribute.TexCoord0+channel);
                if(!source.HasVertexAttribute(attribute)){continue;}
                int dimension=source.GetVertexAttributeDimension(attribute);
                if(dimension==2){var uv=new List<Vector2>();source.GetUVs(channel,uv);target.SetUVs(channel,uv);}
                else if(dimension==3){var uv=new List<V>();source.GetUVs(channel,uv);target.SetUVs(channel,uv);}
                else{var uv=new List<Vector4>();source.GetUVs(channel,uv);target.SetUVs(channel,uv);}
            }
            target.subMeshCount=source.subMeshCount;
            // サブメッシュの境界は頂点から計算し直し(生成元もRecalculateBoundsで同じ値)、全体の境界は生成元の値を保ちます。
            for(int i=0;i<source.subMeshCount;i++){target.SetIndices(source.GetIndices(i),source.GetTopology(i),i,true,(int)source.GetBaseVertex(i));}
            target.bounds=source.bounds;
            target.UploadMeshData(false);
        }
    }
}
