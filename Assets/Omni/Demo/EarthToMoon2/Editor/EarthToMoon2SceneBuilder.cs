using System;
using System.Collections.Generic;
using System.IO;
using Omni.PlanetSurface;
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

namespace Omni.EarthToMoon2.Editor{
    /// <summary>
    /// Assets/Omni/Demo/EarthToMoon2/EarthToMoon2.unityを、役割ID(EarthToMoon2GeneratedRole)ごとの差分で生成・更新します。
    /// Sceneが無ければ新規作成し、あれば既存の参照・ユーザーオブジェクトを保ったまま生成物だけを更新します。
    /// EarthToMoon2AutomationのbuildコマンドとEditModeテストから呼ばれます。MenuItemは追加しません。
    /// 共有資産(Radial Lit材質・月面LOD資産・音源)はEarthToMoonの既存GUIDを参照し、BRG sidecarの新規生成を必要としません。
    /// </summary>
    public static partial class EarthToMoon2SceneBuilder{
        public const string Folder="Assets/Omni/Demo/EarthToMoon2";
        /// <summary>WebGPU版のHUDの日本語フォント(Tools/Build-EarthToMoon2HudFont.pyで作る)。</summary>
        public const string HudFontPath=Folder+"/UI/Fonts/EarthToMoon2HudJP.ttf";
        public const string ScenePath=Folder+"/EarthToMoon2.unity";
        /// <summary>共有資産の参照元(EarthToMoon)。ここへは書き込みません。</summary>
        public const string SourceFolder="Assets/Omni/Demo/EarthToMoon";
        public const string MoonDefinitionPath=SourceFolder+"/Configuration/PlanetSurface/MoonProcedural.asset";
        public const string MoonMaterialPath=SourceFolder+"/Materials/PlanetSurface/MoonProcedural.mat";
        public const string MoonRegionalPath=SourceFolder+"/SurfaceTrial/Data/sldem-0n-0e-344x344-meters.bytes";
        public const string MoonRegionalHash="b0626f4be0f50ed008fa3ec2ba89b03093f35b89c434625cdde105cda79e8e06";
        public const string MoonDetailShaderPath=SourceFolder+"/Runtime/PlanetSurface/SurfaceDetail.compute";
        /// <summary>月面LOD準備前に表示する立方体球の1面あたりの分割数です。</summary>
        private const int MoonFallbackResolution=32;
        private static Material s_White,s_Dark,s_FoundationCyan,s_Amber,s_Blue,s_Glass,s_Ocean;

        /// <summary>Sceneを生成・差分更新して保存します。呼出し前のアクティブSceneへ戻し、自分で開いたSceneは閉じます。</summary>
        public static string Build(){
            if(EditorApplication.isPlaying||EditorApplication.isCompiling){throw new InvalidOperationException("Playとコンパイルの終了が必要です。");}
            Scene previous=SceneManager.GetActiveScene();
            foreach(string dir in new[]{"Configuration","Materials","Meshes","Timeline","UI"}){Directory.CreateDirectory(Folder+"/"+dir);}
            Scene scene=SceneManager.GetSceneByPath(ScenePath);
            bool opened=false;
            if(!scene.IsValid()){
                if(File.Exists(ScenePath)){scene=EditorSceneManager.OpenScene(ScenePath,OpenSceneMode.Additive);}
                else{scene=EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,NewSceneMode.Additive);EditorSceneManager.SaveScene(scene,ScenePath);}
                opened=true;
            }
            if(scene.isDirty){throw new InvalidOperationException("EarthToMoon2に未保存の変更があります。保存または破棄してから生成してください。");}
            string backup="Logs/EarthToMoon2/Backups/Build-"+DateTime.Now.ToString("yyyyMMdd-HHmmss-fff");
            Directory.CreateDirectory(backup);File.Copy(ScenePath,backup+"/EarthToMoon2.unity");
            try{
                SceneManager.SetActiveScene(scene);
                string report=Populate(scene);
                EditorSceneManager.MarkSceneDirty(scene);
                if(!EditorSceneManager.SaveScene(scene)){throw new InvalidOperationException("EarthToMoon2の保存に失敗しました。");}
                AssetDatabase.SaveAssets();
                // 材質の値を更新してもBRG用の複製(sidecar)は自動では作り直されない(観測: ガラスの旧色が残った)ため、読み込み中Sceneのsidecarを強制照合します。
                report+="\n"+Omni.Editor.BatchRendering.RadialSceneBrgEditorIntegration.PrepareLoadedSceneSidecarsForAutomation();
                File.WriteAllText(backup+"/Generation.txt","Role-based build. UTC "+DateTime.UtcNow.ToString("O")+"\n"+report);
                Debug.Log("[EarthToMoon2] Sceneを生成しました。\n"+report);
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
            // 地球。PlanetSurfaceの天体座標をアンカー経度へ向けたEarthRootで、表面LOD(EarthSurfaceLit)を表示します。
            var earthRoot=Root(world,"EarthRoot",L.Vector3.Zero,EarthToMoon2EarthSurface.BodyRotation());
            RemoveOwned(earthRoot.transform,"Earth");
            Material earthMaterial=EarthMaterial();
            // 地上アンカーの島。高さ格子(上書き層)と、地表シェーダーが読む焼き込み・近景レイヤーを用意します。
            string islandHash=IslandAssets(earthMaterial,out TextAsset islandHeights,out string islandReport);
            EditorUtility.SetDirty(earthMaterial);
            var ground=Root(world,"EarthGroundFrame",EarthToMoon2RideModel.EarthPoint(0,0,0),EarthToMoon2RideModel.EarthRotation);
            MeshRenderer sea=Ground(ground.transform);
            var earthFallback=new List<MeshRenderer>(Globe(earthRoot.transform,"EarthFallback",EarthToMoon2Math.Read(EarthToMoon2Math.EarthRadius),64,earthMaterial,true));
            // 局所の曲率付き海面も準備前の代替表示です。表面LODが準備できたら同じく非表示になります。
            earthFallback.Add(sea);
            var earthDock=Root(world,"EarthOrbitalDock",EarthToMoon2RideModel.EarthPoint(0,EarthToMoon2TetherModel.EarthStationAltitude,0),EarthToMoon2RideModel.EarthRotation);
            var moonDock=Root(world,"MoonL1Dock",EarthToMoon2RideModel.MoonPoint(0,EarthToMoon2RideModel.MoonStationHeight,0),EarthToMoon2RideModel.MoonRotation);
            Dock(earthDock.transform,false);Dock(moonDock.transform,true);
            var earthCabin=Root(world,"EarthCabin",L.Vector3.Zero,EarthToMoon2RideModel.EarthRotation);
            var moonCabin=Root(world,"MoonDescentCabin",L.Vector3.Zero,EarthToMoon2RideModel.MoonRotation);
            var ship=Root(world,"TransferShip",L.Vector3.Zero,Q.identity);
            Transform[] doors=new Transform[9],grips=new Transform[4];
            Cabin(earthCabin.transform,4,6,3,Amber,out doors[0]);Cabin(moonCabin.transform,3,4,2.7f,Blue,out doors[1]);ShipAssembly(ship.transform,out doors[2]);
            var cabinRoots=new[]{earthCabin.transform,moonCabin.transform,ship.transform};
            for(int i=0;i<3;i++){doors[i+3]=FindOwned(cabinRoots[i],"RearDoor");doors[i+6]=FindOwned(cabinRoots[i],"LeftDoor");}
            Grip(earthCabin.transform,grips,0);Grip(moonCabin.transform,grips,2);
            int ribbons=Tether(world,false)+Tether(world,true);
            // 月。EarthToMoonと同じ共有LOD資産を参照し、準備前は低分割の立方体球を表示します。
            var moonRoot=Root(world,"MoonRoot",EarthToMoon2Math.MoonCenter,EarthToMoon2RideModel.MoonRotation);
            MeshRenderer[] fallback=Globe(moonRoot.transform,"MoonFallback",EarthToMoon2Math.Read(EarthToMoon2Math.MoonRadius),MoonFallbackResolution,Load<Material>(MoonMaterialPath),false);
            var surfaceFrame=Root(world,"MoonSurfaceFrame",EarthToMoon2RideModel.MoonPoint(0,0,0),EarthToMoon2RideModel.MoonRotation);
            MoonArrival(surfaceFrame.transform);
            // カメラ。EarthToMoonと同じRadial設定(ThresholdLinearLog、線形半径100m)です。
            var cameraPose=Root(world,"Main Camera",L.Vector3.Zero,Q.identity);
            Camera camera=ConfigureCamera(cameraPose.gameObject);
            var moonSurface=moonRoot.GetComponent<EarthToMoon2MoonSurface>();if(moonSurface==null){moonSurface=moonRoot.gameObject.AddComponent<EarthToMoon2MoonSurface>();}
            moonSurface.Configure(Load<PlanetSurfaceDefinition>(MoonDefinitionPath),LunarMaterial(),cameraPose,Load<TextAsset>(MoonRegionalPath),MoonRegionalHash,Load<ComputeShader>(MoonDetailShaderPath),fallback,Load<TextAsset>(Folder+"/Data/moon-rock-shapes.json"));
            EditorUtility.SetDirty(moonSurface);
            var earthSurface=earthRoot.GetComponent<EarthToMoon2EarthSurface>();if(earthSurface==null){earthSurface=earthRoot.gameObject.AddComponent<EarthToMoon2EarthSurface>();}
            earthSurface.Configure(EarthDefinition(),earthMaterial,cameraPose,earthFallback.ToArray(),islandHeights,islandHash);
            EditorUtility.SetDirty(earthSurface);
            if(earthRoot.GetComponent<EarthToMoon2IslandShading>()==null){earthRoot.gameObject.AddComponent<EarthToMoon2IslandShading>();}
            Light sun=ConfigureSun(scene);
            var atmosphere=cameraPose.GetComponent<EarthToMoon2Atmosphere>();if(atmosphere==null){atmosphere=cameraPose.gameObject.AddComponent<EarthToMoon2Atmosphere>();}
            atmosphere.Configure(Load<Shader>(Folder+"/Shaders/AtmosphereComposite.shader"),Load<Shader>(Folder+"/Shaders/AtmosphereLut.shader"),Load<Texture2D>(Folder+"/Textures/Earth/EarthClouds8k.png"),camera,cameraPose,sun);
            // 体積雲(島の近くの立体的な積雲、DX12の拡張)を有効にします。WebGPUではEarthToMoon2Atmosphereが常に描きません。
            atmosphere.ConfigureCloudVolume(CloudNoiseTexture(),true);
            EditorUtility.SetDirty(atmosphere);
            var director=ConfigureDirector(scene,cameraPose,camera,moonSurface,sun,new[]{earthCabin,moonCabin,ship},doors,grips);
            director.ConfigureEarthSurface(earthSurface);
            var walker=director.GetComponent<EarthToMoon2Walker>();if(walker==null){walker=director.gameObject.AddComponent<EarthToMoon2Walker>();}
            walker.Configure(director,earthSurface,moonSurface,ground,surfaceFrame);
            EditorUtility.SetDirty(walker);
            ConfigureHud(scene,director);
            ConfigurePostProcess(scene,director);
            int swept=0;
            foreach(var root in new[]{ground,earthDock,moonDock,earthCabin,moonCabin,ship,surfaceFrame}){swept+=Sweep(root.transform);}
            foreach(string tether in new[]{"EarthTether","MoonTether"}){swept+=Sweep(FindOwned(world,tether));}
            RenderSettings.fog=false;RenderSettings.ambientMode=AmbientMode.Flat;RenderSettings.ambientLight=new Color(0.18f,0.2f,0.23f);
            RenderSettings.skybox=Load<Material>(SourceFolder+"/Materials/Starfield.mat");RenderSettings.sun=sun;
            return FormattableString.Invariant($"swept={swept}; tetherSegments={ribbons}; moonFallbackFaces={fallback.Length}; earthFallback={earthFallback.Count}; anchorLongitude={EarthToMoon2RideModel.EarthLongitude}; padElevation={EarthToMoon2RideModel.EarthPadElevation}; duration={director.Duration}; {islandReport}");
        }

        private static void LoadMaterials(){
            s_White=Load<Material>(SourceFolder+"/Materials/Ceramic.mat");s_Dark=Load<Material>(SourceFolder+"/Materials/Graphite.mat");
            s_FoundationCyan=Load<Material>(SourceFolder+"/Materials/FoundationCyan.mat");s_Amber=Load<Material>(SourceFolder+"/Materials/LunarAmber.mat");
            s_Blue=Load<Material>(SourceFolder+"/Materials/SolarBlue.mat");s_Glass=Load<Material>(SourceFolder+"/Materials/ObservationGlass.mat");
            s_Ocean=Load<Material>(SourceFolder+"/Materials/EarthOcean.mat");
        }
        private static T Load<T>(string path) where T:UnityEngine.Object{
            T asset=AssetDatabase.LoadAssetAtPath<T>(path);
            if(asset==null){throw new FileNotFoundException("EarthToMoon2の共有資産がありません。",path);}
            return asset;
        }

        private static GameObject RootObject(Scene scene,string id){
            foreach(GameObject root in scene.GetRootGameObjects()){
                var role=root.GetComponent<EarthToMoon2GeneratedRole>();
                if(role!=null&&role.Id==id){return root;}
            }
            foreach(GameObject root in scene.GetRootGameObjects()){if(root.name==id){throw new InvalidOperationException("生成役割名と未所有オブジェクトが競合しています: "+id);}}
            var created=new GameObject(id);SceneManager.MoveGameObjectToScene(created,scene);
            created.AddComponent<EarthToMoon2GeneratedRole>().Configure(id);
            return created;
        }
        private static L.Transform Root(Transform parent,string id,L.Vector3 position,Q rotation){
            Transform child=FindOwned(parent,id);GameObject g;
            if(child==null){g=new GameObject(id);g.transform.SetParent(parent,false);g.AddComponent<EarthToMoon2GeneratedRole>().Configure(id);}
            else{g=child.gameObject;}
            s_Touched.Add(g.transform);
            var pose=g.GetComponent<L.Transform>();if(pose==null){pose=g.AddComponent<L.Transform>();}
            pose.LocalPosition=position;pose.LocalRotation=EarthToMoon2Math.Rotation(rotation);pose.SyncUnityTransform();return pose;
        }
        private static Transform FindOwned(Transform parent,string id){
            foreach(Transform child in parent){var role=child.GetComponent<EarthToMoon2GeneratedRole>();if(role!=null&&role.Id==id){return child;}}
            if(parent.Find(id)!=null){throw new InvalidOperationException("生成役割名と未所有オブジェクトが競合しています: "+id);}
            return null;
        }
        /// <summary>組み込みPrimitiveの部品。Colliderと影は持たず、Unity Transformのローカル値で親Logical Rootに従います。</summary>
        private static Transform Part(Transform parent,string id,PrimitiveType type,V position,V scale,Material material){
            Transform t=FindOwned(parent,id);
            if(t==null){
                GameObject g=GameObject.CreatePrimitive(type);g.name=id;g.transform.SetParent(parent,false);
                UnityEngine.Object.DestroyImmediate(g.GetComponent<Collider>());
                g.AddComponent<EarthToMoon2GeneratedRole>().Configure(id);t=g.transform;
            }
            s_Touched.Add(t);
            var logical=t.GetComponent<L.Transform>();
            if(logical!=null){logical.LocalPosition=EarthToMoon2Math.Local(position.x,position.y,position.z);logical.LocalScale=EarthToMoon2Math.Local(scale.x,scale.y,scale.z);logical.SyncUnityTransform();}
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
        private static MeshRenderer Ground(Transform p){
            MeshRenderer sea=Sea(p);
            GroundAnchor(p);
            return sea;
        }
        /// <summary>基礎直下を除く±100kmの局所海面。パッド面より海抜分だけ下に置き、地表付近の曲率を正確に表します。</summary>
        private static MeshRenderer Sea(Transform parent){
            Mesh mesh=SaveAsset(CreateSeaMesh(),Folder+"/Meshes/EquatorialSea.asset");
            var role=Root(parent,"SeaPatch",EarthToMoon2Math.Local(0,-EarthToMoon2RideModel.EarthPadElevation,0),Q.identity);
            var filter=role.GetComponent<MeshFilter>();if(filter==null){filter=role.gameObject.AddComponent<MeshFilter>();}filter.sharedMesh=mesh;
            var renderer=role.GetComponent<MeshRenderer>();if(renderer==null){renderer=role.gameObject.AddComponent<MeshRenderer>();}
            renderer.sharedMaterial=s_Ocean;renderer.shadowCastingMode=ShadowCastingMode.Off;renderer.receiveShadows=false;
            return renderer;
        }
        private static Mesh CreateSeaMesh(){
            const int resolution=64,holeCell=31;const float halfFoundation=600;
            var axis=new float[resolution+1];
            for(int i=0;i<32;i++){axis[i]=Mathf.Lerp(-100000,-halfFoundation,i/31f);}
            for(int i=32;i<=resolution;i++){axis[i]=Mathf.Lerp(halfFoundation,100000,(i-32)/32f);}
            double radius=EarthToMoon2Math.Read(EarthToMoon2Math.EarthRadius);
            var vertices=new V[(resolution+1)*(resolution+1)];var indices=new int[(resolution*resolution-1)*6];int cursor=0;
            for(int z=0;z<=resolution;z++){
                for(int x=0;x<=resolution;x++){
                    double px=axis[x],pz=axis[z];double height=Math.Sqrt(radius*radius-px*px-pz*pz)-radius+0.01;
                    if((x==holeCell||x==holeCell+1)&&(z==holeCell||z==holeCell+1)){height=0;}
                    vertices[z*(resolution+1)+x]=new V((float)px,(float)height,(float)pz);
                    if(x<resolution&&z<resolution&&!(x==holeCell&&z==holeCell)){
                        int a=z*(resolution+1)+x,b=a+1,c=a+resolution+1,d=c+1;
                        indices[cursor++]=a;indices[cursor++]=c;indices[cursor++]=b;indices[cursor++]=b;indices[cursor++]=c;indices[cursor++]=d;
                    }
                }
            }
            var mesh=new Mesh{name="EquatorialSea"};mesh.vertices=vertices;mesh.triangles=indices;mesh.RecalculateNormals();mesh.RecalculateBounds();return mesh;
        }

        /// <summary>
        /// 表面LOD準備前の立方体球。各面を面中心基準の有限座標でMesh化し、中心をLogical位置に置きます。
        /// equirectUvがtrueなら、PlanetSurfaceと同じ正距円筒UV(u=atan2(X,Y)/2π+0.5、v=asin(Z)/π+0.5)を面中心基準で連続させて付けます。
        /// </summary>
        private static MeshRenderer[] Globe(Transform root,string prefix,double r,int n,Material material,bool equirectUv){
            var renderers=new MeshRenderer[6];
            for(int face=0;face<6;face++){
                int f=face;
                (double x,double y,double z) Point(double u,double v){
                    double a=(u*2-1)*r,b=(v*2-1)*r,c=r;
                    double inv=r/Math.Sqrt(a*a+b*b+c*c);a*=inv;b*=inv;c*=inv;
                    if(f==0){return (a,-c,b);}
                    if(f==1){return (c,a,b);}
                    if(f==2){return (-c,a,b);}
                    if(f==3){return (a,b,c);}
                    if(f==4){return (a,b,-c);}
                    return (a,c,b);
                }
                var center=Point(0.5,0.5);
                double centerU=Math.Atan2(center.x,center.y)/(2*Math.PI)+0.5;
                var verts=new V[(n+1)*(n+1)];var uv=new Vector2[verts.Length];
                for(int y=0;y<=n;y++){
                    for(int x=0;x<=n;x++){
                        var p=Point((double)x/n,(double)y/n);int i=y*(n+1)+x;
                        verts[i]=new V((float)(p.x-center.x),(float)(p.y-center.y),(float)(p.z-center.z));
                        if(equirectUv){
                            double u=Math.Atan2(p.x,p.y)/(2*Math.PI)+0.5;
                            if(u-centerU>0.5){u-=1;}else if(u-centerU<-0.5){u+=1;}
                            uv[i]=new Vector2((float)u,(float)(Math.Asin(Math.Clamp(p.z/r,-1,1))/Math.PI+0.5));
                        }else{uv[i]=new Vector2((float)x/n,(float)y/n);}
                    }
                }
                var triangles=new int[n*n*6];int k=0;V outward=new V((float)center.x,(float)center.y,(float)center.z);
                for(int y=0;y<n;y++){
                    for(int x=0;x<n;x++){
                        int a=y*(n+1)+x,b=a+1,c=a+n+1,d=c+1;
                        if(V.Dot(V.Cross(verts[c]-verts[a],verts[b]-verts[a]),outward)>0){triangles[k++]=a;triangles[k++]=c;triangles[k++]=b;triangles[k++]=b;triangles[k++]=c;triangles[k++]=d;}
                        else{triangles[k++]=a;triangles[k++]=b;triangles[k++]=c;triangles[k++]=b;triangles[k++]=d;triangles[k++]=c;}
                    }
                }
                var mesh=new Mesh{name=prefix+"_"+face};mesh.vertices=verts;mesh.uv=uv;mesh.triangles=triangles;mesh.RecalculateNormals();mesh.RecalculateTangents();mesh.RecalculateBounds();
                mesh=SaveAsset(mesh,Folder+"/Meshes/"+mesh.name+".asset");
                var pose=Root(root,prefix+"_"+face,EarthToMoon2Math.Local(center.x,center.y,center.z),Q.identity);
                var filter=pose.GetComponent<MeshFilter>();if(filter==null){filter=pose.gameObject.AddComponent<MeshFilter>();}filter.sharedMesh=mesh;
                var renderer=pose.GetComponent<MeshRenderer>();if(renderer==null){renderer=pose.gameObject.AddComponent<MeshRenderer>();}
                renderer.sharedMaterial=material;renderer.shadowCastingMode=ShadowCastingMode.Off;renderer.receiveShadows=false;
                renderers[face]=renderer;
            }
            return renderers;
        }

        /// <summary>役割IDが一致する旧生成物を削除します(形式を置き換えた要素の後始末)。</summary>
        private static void RemoveOwned(Transform parent,string id){
            Transform owned=FindOwned(parent,id);
            if(owned!=null){UnityEngine.Object.DestroyImmediate(owned.gameObject);}
        }

        public const string EarthShaderPath=Folder+"/Shaders/EarthSurfaceLit.shader";
        public const string LunarShaderPath=Folder+"/Shaders/LunarSurfaceLit.shader";

        /// <summary>
        /// 月面の材質(LunarSurfaceLit)。共有のMoonProcedural.matの値とキーワードを写し、シェーダーと近景の詳細層だけを差し替えます。
        /// 共有材質は変更しません(EarthToMoonの見た目を保つため)。
        /// </summary>
        private static Material LunarMaterial(){
            Material source=Load<Material>(MoonMaterialPath);
            string path=Folder+"/Materials/LunarSurface.mat";
            Material material=AssetDatabase.LoadAssetAtPath<Material>(path);
            if(material==null){material=new Material(source){name="LunarSurface"};AssetDatabase.CreateAsset(material,path);}
            material.shader=Load<Shader>(LunarShaderPath);
            material.CopyPropertiesFromMaterial(source);
            material.shader=Load<Shader>(LunarShaderPath);
            material.shaderKeywords=source.shaderKeywords;
            material.SetTexture("_MoonDetailA",Load<Texture2DArray>(Folder+"/Textures/Moon/MoonDetailA.png"));
            material.SetTexture("_MoonDetailN",Load<Texture2DArray>(Folder+"/Textures/Moon/MoonDetailN.png"));
            EditorUtility.SetDirty(material);
            return material;
        }
        public const string EarthHeightPath=Folder+"/Data/earth-gebco08-2880x1440-meters.bytes";

        /// <summary>地球表面の材質(EarthSurfaceLit)。昼・夜・陸マスク・雲の生成済みテクスチャを割り当てます。</summary>
        private static Material EarthMaterial(){
            Shader shader=Load<Shader>(EarthShaderPath);
            string path=Folder+"/Materials/EarthSurface.mat";
            Material material=AssetDatabase.LoadAssetAtPath<Material>(path);
            if(material==null){material=new Material(shader){name="EarthSurface"};AssetDatabase.CreateAsset(material,path);}
            material.shader=shader;
            material.SetTexture("_BaseMap",Load<Texture2D>(Folder+"/Textures/Earth/EarthDay8k.jpg"));
            material.SetTexture("_NightMap",Load<Texture2D>(Folder+"/Textures/Earth/EarthNight8k.jpg"));
            material.SetTexture("_LandMask",Load<Texture2D>(Folder+"/Textures/Earth/EarthLandMask8k.png"));
            material.SetTexture("_CloudMap",Load<Texture2D>(Folder+"/Textures/Earth/EarthClouds8k.png"));
            material.SetFloat("_SurfaceMorphEnabled",1);
            EditorUtility.SetDirty(material);
            return material;
        }

        /// <summary>地球のPlanetSurface定義。起伏比0(手続き地形なし)、岩なし、最大階層20(頂点間隔約0.76m)。</summary>
        private static PlanetSurfaceDefinition EarthDefinition(){
            string path=Folder+"/Configuration/EarthSurface.asset";
            var definition=AssetDatabase.LoadAssetAtPath<PlanetSurfaceDefinition>(path);
            if(definition==null){definition=ScriptableObject.CreateInstance<PlanetSurfaceDefinition>();AssetDatabase.CreateAsset(definition,path);}
            definition.Configure("Earth",EarthToMoon2Math.Read(EarthToMoon2Math.EarthRadius),20,6);
            var generation=new SurfaceGenerationSettings{Seed=20260924,AlgorithmVersion=1,LargestDetailMeters=64,ReliefRatio=0,BandCount=1};
            string hash;
            using(var sha=System.Security.Cryptography.SHA256.Create()){hash=BitConverter.ToString(sha.ComputeHash(File.ReadAllBytes(EarthHeightPath))).Replace("-","").ToLowerInvariant();}
            definition.ConfigureBaseData(Load<TextAsset>(EarthHeightPath),Load<Texture2D>(Folder+"/Textures/Earth/EarthDay8k.jpg"),2880,1440,hash,generation);
            definition.Rocks.DensityPerSquareMeter=0;
            EditorUtility.SetDirty(definition);
            return definition;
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
            radial.mode=RadialMode.ThresholdLinearLog;radial.linearRadius=100;radial.octaveStep=20;
            radial.nearClip=L.ScalarField.FromString("0.03");radial.farClip=L.ScalarField.FromString("1000000000");radial.autoRadialScale=true;
            if(g.GetComponent<AudioListener>()==null){g.AddComponent<AudioListener>();}
            return camera;
        }
        private static Light ConfigureSun(Scene scene){
            GameObject g=RootObject(scene,"Sunlight");
            Light light=g.GetComponent<Light>();if(light==null){light=g.AddComponent<Light>();}
            light.type=LightType.Directional;light.intensity=1.6f;light.color=new Color(1,0.96f,0.9f);light.shadows=LightShadows.None;
            g.transform.rotation=EarthToMoon2PhaseLighting.SunRotation(0);
            return light;
        }
        private static EarthToMoon2Director ConfigureDirector(Scene scene,L.Transform cameraPose,Camera camera,EarthToMoon2MoonSurface moonSurface,Light sun,L.Transform[] vehicles,Transform[] doors,Transform[] grips){
            GameObject g=RootObject(scene,"Demo Director");
            var timeline=g.GetComponent<PlayableDirector>();if(timeline==null){timeline=g.AddComponent<PlayableDirector>();}
            timeline.playOnAwake=false;timeline.extrapolationMode=DirectorWrapMode.Hold;
            var control=g.GetComponent<L.BakePlaybackController>();if(control==null){control=g.AddComponent<L.BakePlaybackController>();}
            var director=g.GetComponent<EarthToMoon2Director>();if(director==null){director=g.AddComponent<EarthToMoon2Director>();}
            var sources=g.GetComponents<AudioSource>();
            AudioSource ambience;if(sources.Length>0){ambience=sources[0];}else{ambience=g.AddComponent<AudioSource>();}
            ambience.clip=Load<AudioClip>(SourceFolder+"/Audio/CabinAmbience.wav");ambience.loop=true;ambience.volume=0.16f;ambience.playOnAwake=false;ambience.spatialBlend=0;
            AudioSource music;if(sources.Length>1){music=sources[1];}else{music=g.AddComponent<AudioSource>();}
            music.playOnAwake=false;music.volume=0.35f;
            var rig=g.GetComponent<EarthToMoon2RideRig>();if(rig==null){rig=g.AddComponent<EarthToMoon2RideRig>();}
            if(g.GetComponent<EarthToMoon2JourneySound>()==null){g.AddComponent<EarthToMoon2JourneySound>();}
            var lighting=g.GetComponent<EarthToMoon2PhaseLighting>();if(lighting==null){lighting=g.AddComponent<EarthToMoon2PhaseLighting>();}
            var main=Definition("Journey",false);var preview=Definition("LunarGate",true);
            director.Configure(main,timeline,control,cameraPose,camera,ambience,moonSurface);
            var mainTimeline=Timeline(main,"Journey",director,music,out string mainGuid,out string mainHash,out EarthToMoon2RideBake rides);
            var previewTimeline=Timeline(preview,"LunarGate",director,music,out string previewGuid,out string previewHash,out EarthToMoon2RideBake previewRides);
            rig.Configure(rides,previewRides,vehicles,doors,grips);
            string sceneGuid=AssetDatabase.AssetPathToGUID(ScenePath);
            director.ConfigureSequences(main,preview,mainTimeline,previewTimeline,sceneGuid,mainGuid,mainHash,previewGuid,previewHash,rig);
            lighting.Configure(director,sun);
            director.SelectSequence(false);director.Seek(0);rig.Apply(0);
            EditorUtility.SetDirty(director);EditorUtility.SetDirty(rig);EditorUtility.SetDirty(lighting);
            return director;
        }
        private static void ConfigureHud(Scene scene,EarthToMoon2Director director){
            GameObject g=RootObject(scene,"Demo HUD");
            var document=g.GetComponent<UIDocument>();if(document==null){document=g.AddComponent<UIDocument>();}
            string path=Folder+"/UI/EarthToMoon2Panel.asset";
            PanelSettings panel=AssetDatabase.LoadAssetAtPath<PanelSettings>(path);
            if(panel==null){
                panel=ScriptableObject.CreateInstance<PanelSettings>();panel.name="EarthToMoon2Panel";
                panel.scaleMode=PanelScaleMode.ConstantPixelSize;panel.scale=1f;panel.referenceResolution=new Vector2Int(1920,1080);
                AssetDatabase.CreateAsset(panel,path);
            }
            document.panelSettings=panel;
            var hud=g.GetComponent<EarthToMoon2Hud>();if(hud==null){hud=g.AddComponent<EarthToMoon2Hud>();}
            hud.Configure(director,AssetDatabase.LoadAssetAtPath<Font>(HudFontPath));EditorUtility.SetDirty(hud);
        }
        private static EarthToMoon2Definition Definition(string name,bool preview){
            string path=Folder+"/Configuration/"+name+".asset";
            var d=AssetDatabase.LoadAssetAtPath<EarthToMoon2Definition>(path);
            if(d==null){d=ScriptableObject.CreateInstance<EarthToMoon2Definition>();AssetDatabase.CreateAsset(d,path);}
            d.name=name;d.ConfigureJourney(preview);EditorUtility.SetDirty(d);return d;
        }
        /// <summary>120HzでカメラPoseBakeと乗り物Bakeを書き出し、字幕・音楽Trackを同期したTimelineを返します。</summary>
        private static TimelineAsset Timeline(EarthToMoon2Definition definition,string name,EarthToMoon2Director owner,AudioSource music,out string guid,out string hash,out EarthToMoon2RideBake rides){
            string path=Folder+"/Timeline/"+name+".playable";
            var timeline=AssetDatabase.LoadAssetAtPath<TimelineAsset>(path);
            if(timeline==null){timeline=ScriptableObject.CreateInstance<TimelineAsset>();AssetDatabase.CreateAsset(timeline,path);}
            int rate=EarthToMoon2RideBake.SamplesPerSecond;double interval=1d/rate;int count=(int)(definition.Duration*rate)+1;
            var camera=L.PoseBakeChannel.CreateForBake("Camera",L.PoseBakeChannelKind.CameraPose,count);
            var vehicles=new L.PoseBakeChannel[3];for(int v=0;v<3;v++){vehicles[v]=L.PoseBakeChannel.CreateForBake("Ride"+v,L.PoseBakeChannelKind.CameraPose,count);}
            for(int i=0;i<count;i++){
                double time=i*interval;definition.Sample(time,out L.Position3 p,out L.Quaternion q);
                camera.WritePosition(i,p);camera.WriteRotation(i,q);camera.WriteCameraSettings(i,0,55,0.03f,1000);camera.WriteDistance(i,EarthToMoon2Math.Number(1));camera.WriteLookOffset(i,L.Vector3.Zero);
                var frame=EarthToMoon2RideModel.Evaluate(definition.MainTime(time));var poses=new[]{frame.EarthCabin,frame.MoonCabin,frame.Ship};
                for(int v=0;v<3;v++){vehicles[v].WritePosition(i,new L.Position3(poses[v].Position));vehicles[v].WriteRotation(i,EarthToMoon2Math.Rotation(poses[v].Rotation));}
            }
            string sceneGuid=AssetDatabase.AssetPathToGUID(ScenePath);guid=AssetDatabase.AssetPathToGUID(path);hash=Hash128.Compute(EditorJsonUtility.ToJson(definition)).ToString();
            var bake=ScriptableObject.CreateInstance<L.PoseBake>();bake.name=name+"PoseBake";
            bake.SetData(sceneGuid,guid,hash,"static-route-v1",0,interval,count,new[]{"Earth","Moon"},new[]{camera});
            bake=SaveAsset(bake,Folder+"/Timeline/"+name+"PoseBake.asset");
            rides=ScriptableObject.CreateInstance<EarthToMoon2RideBake>();rides.name=name+"Rides";rides.Configure(vehicles,definition.Duration,interval);
            rides=SaveAsset(rides,Folder+"/Timeline/"+name+"Rides.asset");
            L.PoseBakeTrack cameraTrack=null;EarthToMoon2PresentationTrack captions=null;AudioTrack audio=null;
            foreach(var track in timeline.GetRootTracks()){
                if(track is L.PoseBakeTrack pt&&cameraTrack==null){cameraTrack=pt;}
                if(track is EarthToMoon2PresentationTrack et&&captions==null){captions=et;}
                if(track is AudioTrack at&&audio==null){audio=at;}
            }
            if(cameraTrack==null){cameraTrack=timeline.CreateTrack<L.PoseBakeTrack>(null,"Logical Camera / continuous");}
            cameraTrack.ChannelTargetPath="Camera";
            TimelineClip clip=null;foreach(var c in cameraTrack.GetClips()){clip=c;break;}
            if(clip==null){clip=cameraTrack.CreateClip<L.PoseBakeClip>();}
            clip.start=0;clip.duration=definition.Duration;((L.PoseBakeClip)clip.asset).Bake=bake;((L.PoseBakeClip)clip.asset).ChannelTargetPath="Camera";
            if(captions==null){captions=timeline.CreateTrack<EarthToMoon2PresentationTrack>(null,"日本語字幕 / chapters");}
            var clips=new List<TimelineClip>(captions.GetClips());int desired=definition.Shots.Length-1;
            for(int i=0;i<desired;i++){
                TimelineClip c;
                if(i<clips.Count){c=clips[i];}else{c=captions.CreateClip<EarthToMoon2PresentationPlayableClip>();}
                c.start=definition.Shots[i].Time;c.duration=definition.Shots[i+1].Time-c.start;c.displayName=definition.Shots[i].Title;
            }
            for(int i=desired;i<clips.Count;i++){captions.DeleteClip(clips[i]);}
            if(audio==null){audio=timeline.CreateTrack<AudioTrack>(null,"Original ambient score");}
            TimelineClip score=null;foreach(var c in audio.GetClips()){score=c;break;}
            if(score==null){score=audio.CreateClip<AudioPlayableAsset>();}
            score.start=0;score.duration=definition.Duration;var sound=(AudioPlayableAsset)score.asset;sound.clip=Load<AudioClip>(SourceFolder+"/Audio/LunarScore.wav");sound.loop=true;
            owner.Timeline.SetGenericBinding(cameraTrack,owner.CameraPose);owner.Timeline.SetGenericBinding(captions,owner);owner.Timeline.SetGenericBinding(audio,music);
            EditorUtility.SetDirty(timeline);
            Omni.Editor.ReferencedSubAssetCleaner.RemoveUnreferencedSubAssets(timeline);
            return timeline;
        }
        /// <summary>生成AssetのGUIDを保った更新です。EarthToMoon2フォルダ内の専用生成物だけを対象にします。</summary>
        internal static T SaveAsset<T>(T asset,string path) where T:UnityEngine.Object{
            if(!path.StartsWith(Folder+"/",StringComparison.Ordinal)){throw new ArgumentException("EarthToMoon2フォルダ外へは書き込みません: "+path);}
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
