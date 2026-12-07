using System;
using System.IO;
using Omni.Earth.Demo;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering.Universal;
using L=Omni.Logical;

namespace Omni.Earth.Editor{
    /// <summary>
    /// 検証用の Scene(<see cref="ScenePath"/>)と、地球の Prefab(<see cref="PrefabPath"/>)を作る。Scene の構成: Earth(Prefab。汎用の VG の地表と、大気の描画)、Sun(太陽の向き)、Main Camera(地球を見るカメラ)。
    /// 地球は球のメッシュを持たず、VG の地形で描く。標高と画像はデモ共通の資産(Demos/Shared/Earth)を参照する。
    /// 背景の星空は SolarSystem・Moon と同じ部品(SolarSky の Shader と、実在の恒星の表)。
    /// </summary>
    public static class EarthSceneBuilder{
        /// <summary>地球の資産(部品・シェーダー・材質・データ・Prefab)の場所。デモ共通(2026-11-20 に Development/Earth から移した)。</summary>
        public const string Folder="Assets/Omni/Demos/Shared/Earth";
        /// <summary>地球だけを確かめる検証用の Scene。デモではないので Development に残す。</summary>
        public const string ScenePath="Assets/Developer/Prototypes/Earth/Earth.unity";
        /// <summary>地球の Prefab(デモ共通の地球のもと。落ち着いたら Demos/Shared/Earth へ移す)。</summary>
        public const string PrefabPath=Folder+"/Earth.prefab";
        public const string ShaderPath=Folder+"/Shaders/EarthTerrain.vgshader";
        public const string MaterialPath=Folder+"/Materials/EarthTerrain.mat";
        public const string SkyMaterialPath=Folder+"/Materials/EarthSky.mat";
        public const string SkyShaderPath=Folder+"/Shaders/EarthSky.shader";
        public const string LutShaderPath=Folder+"/Shaders/EarthAtmosphereLut.shader";
        public const string RockShaderPath=Folder+"/Shaders/EarthRock.shader";
        public const string RockMaterialPath=Folder+"/Materials/EarthRock.mat";
        public const string TreeMaterialPath=Folder+"/Materials/EarthTree.mat";
        public const string TreeShadowShaderPath=Folder+"/Shaders/EarthTreeShadow.shader";
        public const string TreeShadowMaterialPath=Folder+"/Materials/EarthTreeShadow.mat";
        public const string RockShadowMaterialPath=Folder+"/Materials/EarthRockShadow.mat";
        public const string ForestTemplatePath=Folder+"/Materials/EarthForestTemplate.mat";
        public const string TreeImpostorShaderPath=Folder+"/Shaders/EarthTreeImpostor.shader";
        public const string TreeImpostorMaterialPath=Folder+"/Materials/EarthTreeImpostor.mat";
        public const string AlpsCoarsePath=Folder+"/Data/Alps/AlpsDem90m.bytes";
        public const string AlpsFinePath=Folder+"/Data/Alps/AlpsDem30m.bytes";
        public const string AlpsLakesPath=Folder+"/Data/Alps/AlpsLakes.bytes";
        public const string AlpsRiversPath=Folder+"/Data/Alps/AlpsRivers.bytes";
        public const string ErosionShaderPath=Folder+"/Shaders/EarthErosion.compute";
        /// <summary>標高と画像の元(デモ共通の地球のデータ)。</summary>
        public const string SharedFolder="Assets/Omni/Demos/Shared/Earth";
        public const string HeightPath=SharedFolder+"/Data/earth-gebco08-2880x1440-meters.bytes";
        public const string DayPath=SharedFolder+"/Textures/EarthDay8k.jpg";
        public const string NightPath=SharedFolder+"/Textures/EarthNight8k.jpg";
        public const string LandMaskPath=SharedFolder+"/Textures/EarthLandMask8k.png";
        public const string CloudPath=SharedFolder+"/Textures/EarthClouds8k.png";
        /// <summary>星空の部品(Shader・星の表・升目の設定)の元。デモ共通の星空の材質から写す。</summary>
        public const string SharedSkyMaterialPath="Assets/Omni/Demos/Shared/Sky/Materials/SolarSky.mat";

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
            var scene=EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,NewSceneMode.Single);
            GameObject prefab=BuildPrefab();

            var sunObject=new GameObject("Sun");
            var light=sunObject.AddComponent<Light>();
            // URP のライトの強さは、地表と空が使う太陽の放射照度 ÷ π に揃える(URP で照らす物が、地表と同じ明るさになる)。
            light.type=LightType.Directional;light.intensity=EarthSkyRenderer.DefaultSunIrradiance/Mathf.PI;light.shadows=LightShadows.None;
            SetSunDirection(light,10,30);

            var cameraObject=new GameObject("Main Camera"){tag="MainCamera"};
            Camera camera=cameraObject.AddComponent<Camera>();
            camera.clearFlags=CameraClearFlags.Skybox;camera.backgroundColor=Color.black;
            camera.orthographic=false;camera.fieldOfView=55;camera.nearClipPlane=0.3f;camera.farClipPlane=1000;
            camera.allowHDR=true;camera.allowMSAA=false;
            var data=cameraObject.AddComponent<UniversalAdditionalCameraData>();
            data.SetRenderer(0);data.renderPostProcessing=true;data.antialiasing=AntialiasingMode.SubpixelMorphologicalAntiAliasing;
            // Stop NaNs(NaN/Inf の画素を黒にする後処理)は切っておく。オンにすると、NaN を出す式が入っても黒い 1 画素になるだけで気づけない。
            // 切っておけば、ブルームが白い円盤に広げるので、すぐ目に入る(山の輪郭の光点は EarthTerrain.shader で直した。2026-11-21、DevelopmentDocs/Plans/EarthDesign.md)。
            // 切り分けでオンにするときは Temp/EarthPlayFlags.txt の stopnan=on。
            data.stopNaN=false;
            cameraObject.AddComponent<L.Transform>();
            var radial=cameraObject.AddComponent<RadialCamera>();
            radial.nearClip=L.ScalarField.FromString("0.05");radial.farClip=L.Scalar.MaxValue;
            cameraObject.AddComponent<AudioListener>();
            var orbit=cameraObject.AddComponent<EarthOrbitCamera>();
            orbit.Configure(radial);
            orbit.SetPose(20,0,2.0e7,0,-90);
            // 決まった飛行(R5)。Play に入ると宇宙から谷の森まで自動で飛ぶ(手で動かすと止まり、F で飛び直す)。
            cameraObject.AddComponent<EarthFlight>();

            // 地球の Prefab を置き、Scene の物(カメラと太陽)を口に渡す(Prefab の上書きとして Scene に残る)。
            // 置いた時点で Edit Mode の用意(降りる場所の侵食の計算を含む)が走る。
            var earth=(GameObject)PrefabUtility.InstantiatePrefab(prefab,scene);
            earth.GetComponent<EarthSurfaceSetup>().Viewer=camera;
            earth.GetComponent<EarthSkyRenderer>().Sun=light;
            PrefabUtility.RecordPrefabInstancePropertyModifications(earth.GetComponent<EarthSurfaceSetup>());
            PrefabUtility.RecordPrefabInstancePropertyModifications(earth.GetComponent<EarthSkyRenderer>());

            RenderSettings.sun=light;
            RenderSettings.ambientMode=UnityEngine.Rendering.AmbientMode.Flat;RenderSettings.ambientLight=Color.black;
            RenderSettings.skybox=EnsureSky();RenderSettings.fog=false;
            if(!EditorSceneManager.SaveScene(scene,ScenePath)){throw new IOException("Could not save scene: "+ScenePath);}
        }

        /// <summary>batchmode の入口(-executeMethod)。地球の Prefab だけを作り直す。</summary>
        public static void BuildPrefabCommandLine(){
            try{
                EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,NewSceneMode.Single);
                BuildPrefab();
                EditorApplication.Exit(0);
            }catch(Exception error){
                Debug.LogException(error);
                EditorApplication.Exit(1);
            }
        }

        /// <summary>
        /// 地球の Prefab(<see cref="PrefabPath"/>)を作り直して返す。開いている Scene に一時的に組み立て、保存した後に Scene から消す。
        /// 中身: Earth(地表・大気と雲) と、その子の GroundScatter(岩)・TreeScatter(近くの木)・FarTreeScatter(遠くの木の絵)。
        /// Prefab は Scene の物を参照しない。カメラ(<see cref="EarthSurfaceSetup.Viewer"/>)と太陽(<see cref="EarthSkyRenderer.Sun"/>)は、置いた側が渡す
        /// (渡さなければ MainCamera の札のカメラと、Scene の Lighting の Sun Source)。使い方(<see cref="EarthSurfaceSetup.Usage"/>)の既定は地上まで降りる。
        /// </summary>
        public static GameObject BuildPrefab(){
            Directory.CreateDirectory(Folder+"/Materials");
            AssetDatabase.Refresh();
            Material material=EnsureMaterial();
            var height=AssetDatabase.LoadAssetAtPath<TextAsset>(HeightPath);
            if(height==null){throw new InvalidOperationException("標高のデータがありません: "+HeightPath);}

            // 組み立ての間は無効にしておく(有効だと Edit Mode の用意が走り、実行時に作る区画が子に入る)
            var earth=new GameObject("Earth");
            earth.SetActive(false);
            try{
                earth.AddComponent<L.Transform>();
                earth.AddComponent<global::VirtualGeometry.Omni.OmniPlanetPlacement>();
                earth.AddComponent<VirtualizedGeometry.VirtualGeometryGeometryRenderer>();
                var setup=earth.AddComponent<EarthSurfaceSetup>();
                setup.Configure(height,EarthDefinition.HeightWidth,EarthDefinition.HeightRows,material);
                setup.Usage=EarthUsage.Landing;
                // 地表へ降りる場所(アルプス)の実在の標高。Tools/EarthData/alps_bake.py が焼いたもの(Git LFS)。
                setup.ConfigureRegion(RequireAsset<TextAsset>(AlpsCoarsePath),RequireAsset<TextAsset>(AlpsFinePath),
                    RequireAsset<TextAsset>(AlpsLakesPath),RequireAsset<TextAsset>(AlpsRiversPath));
                // 降りる場所(ベルニナ)の周りの侵食。起動のときに GPU で計算する(保存するのは決まりだけ)。
                setup.ConfigureErosion(RequireAsset<ComputeShader>(ErosionShaderPath));

                var skyShader=AssetDatabase.LoadAssetAtPath<Shader>(SkyShaderPath);
                var lutShader=AssetDatabase.LoadAssetAtPath<Shader>(LutShaderPath);
                if(skyShader==null||lutShader==null){throw new InvalidOperationException("大気のシェーダーがありません: "+SkyShaderPath+" / "+LutShaderPath);}
                var sky=earth.AddComponent<EarthSkyRenderer>();
                sky.Configure(skyShader,lutShader,null);
                sky.ConfigureClouds(RequireTexture(CloudPath),EarthCloudNoiseBuilder.EnsureAsset());
                sky.CloudMode=EarthCloudMode.Auto;

                // 地表の岩(カメラの近くの区画だけ実行時に作る)。地球の Root の子で、回転なし・原点は地球の中心。
                var scatterObject=new GameObject("GroundScatter");
                scatterObject.AddComponent<L.Transform>();
                scatterObject.transform.SetParent(earth.transform,false);
                scatterObject.AddComponent<EarthGroundScatter>().Configure(EnsureRockMaterial(),null,setup,EarthScatterKind.Rocks,EnsureRockShadowMaterial());
                // 森の木(地域の実在の標高がある所の、森林限界より下。同じ区画の仕組みで 60〜80 m)
                var treeObject=new GameObject("TreeScatter");
                treeObject.AddComponent<L.Transform>();
                treeObject.transform.SetParent(earth.transform,false);
                var trees=treeObject.AddComponent<EarthGroundScatter>();
                trees.Configure(EnsureTreeMaterial(TreeMaterialPath,"EarthTree",1),null,setup,EarthScatterKind.Trees,EnsureTreeShadowMaterial());
                // 森の形: 手続きの木(トウヒ、カラマツ、ブナ、白樺、カエデ)を 1 本ずつ BRG のインスタンシングで描く(描き方 A)
                trees.ConfigureForest(EnsureForestSpecies(),EnsureForestTemplate());
                // 遠くの木(近くの森と同じ木を、木の絵(インポスター)で。近くの木が消える距離〜1.5 km)
                var farTreeObject=new GameObject("FarTreeScatter");
                farTreeObject.AddComponent<L.Transform>();
                farTreeObject.transform.SetParent(earth.transform,false);
                var farTrees=farTreeObject.AddComponent<EarthGroundScatter>();
                farTrees.Configure(EnsureTreeImpostorMaterial(),null,setup,EarthScatterKind.TreesFar);
                farTrees.ConfigureForest(EnsureForestSpecies(),null);
                AssetDatabase.SaveAssetIfDirty(material);

                GameObject prefab=PrefabUtility.SaveAsPrefabAsset(earth,PrefabPath,out bool saved);
                if(!saved||prefab==null){throw new IOException("地球の Prefab を保存できません: "+PrefabPath);}
                // 資産の根を有効にして保存し直す(資産は Scene に無いので、Edit Mode の用意は走らない)
                prefab.SetActive(true);
                PrefabUtility.SavePrefabAsset(prefab);
                return prefab;
            }finally{
                UnityEngine.Object.DestroyImmediate(earth);
            }
        }

        /// <summary>太陽の向きを、太陽が真上に来る地点の緯度・経度(度)で決める。</summary>
        public static void SetSunDirection(Light light,double latitudeDegrees,double longitudeDegrees){
            EarthDefinition.Direction(latitudeDegrees,longitudeDegrees,out double x,out double y,out double z);
            var toSun=new Vector3((float)x,(float)y,(float)z);
            Vector3 up=Mathf.Abs(toSun.y)>0.99f?Vector3.right:Vector3.up;
            light.transform.rotation=Quaternion.LookRotation(-toSun,up);
        }

        private static Material EnsureMaterial(){
            var shader=AssetDatabase.LoadAssetAtPath<Shader>(ShaderPath);
            if(shader==null){throw new InvalidOperationException("地表のシェーダーがありません: "+ShaderPath);}
            var material=AssetDatabase.LoadAssetAtPath<Material>(MaterialPath);
            if(material==null){
                material=new Material(shader){name="EarthTerrain"};
                AssetDatabase.CreateAsset(material,MaterialPath);
            }
            material.shader=shader;
            material.SetTexture("_BaseMap",RequireTexture(DayPath));
            material.SetTexture("_NightMap",RequireTexture(NightPath));
            material.SetTexture("_LandMask",RequireTexture(LandMaskPath));
            material.SetTexture("_CloudMap",RequireTexture(CloudPath));
            material.SetColor("_BaseColor",Color.white);
            EditorUtility.SetDirty(material);
            return material;
        }

        private static Material EnsureRockMaterial(){
            var shader=AssetDatabase.LoadAssetAtPath<Shader>(RockShaderPath);
            if(shader==null){throw new InvalidOperationException("岩のシェーダーがありません: "+RockShaderPath);}
            var rock=AssetDatabase.LoadAssetAtPath<Material>(RockMaterialPath);
            if(rock==null){
                rock=new Material(shader){name="EarthRock"};
                AssetDatabase.CreateAsset(rock,RockMaterialPath);
            }
            rock.shader=shader;
            rock.SetTexture("_BaseMap",RequireTexture(DayPath));
            // 石の反射率(リニア)。0.10〜0.30 では、暗い草地の中で岩だけが白く浮いた。
            // 花崗岩の灰色(リニア)。明るいベージュ(0.22 と地域の色合い 35%)では、暗い草地の中で石けんのように浮き、
            // 0.06〜0.16 では高山の花崗岩の砂利の地面より暗く、日陰で真っ黒に見えた(2026-11-20)。
            rock.SetVector("_EarthRockDark",new Vector4(0.10f,0.10f,0.095f,1));
            rock.SetVector("_EarthRockLight",new Vector4(0.22f,0.215f,0.205f,1));
            rock.SetFloat("_EarthRockTint",0.1f);
            EditorUtility.SetDirty(rock);
            AssetDatabase.SaveAssetIfDirty(rock);
            return rock;
        }

        /// <summary>木の材質(岩と同じシェーダー。針葉樹の暗い緑、遠くで縮める距離は木用)。</summary>
        private static Material EnsureTreeMaterial(string path,string name,float channel){
            var shader=AssetDatabase.LoadAssetAtPath<Shader>(RockShaderPath);
            if(shader==null){throw new InvalidOperationException("岩のシェーダーがありません: "+RockShaderPath);}
            var tree=AssetDatabase.LoadAssetAtPath<Material>(path);
            if(tree==null){
                tree=new Material(shader){name=name};
                AssetDatabase.CreateAsset(tree,path);
            }
            tree.shader=shader;
            tree.SetTexture("_BaseMap",RequireTexture(DayPath));
            // 針葉樹の葉の反射率(リニア)。0.045〜0.075 では明るい緑の三角に見えた。
            tree.SetVector("_EarthRockDark",new Vector4(0.012f,0.024f,0.013f,1));
            tree.SetVector("_EarthRockLight",new Vector4(0.032f,0.052f,0.024f,1));
            tree.SetFloat("_EarthRockTint",0.15f);
            tree.SetFloat("_EarthScatterChannel",channel);
            EditorUtility.SetDirty(tree);
            AssetDatabase.SaveAssetIfDirty(tree);
            return tree;
        }

        /// <summary>
        /// 森の木の種類の資産(パラメーターだけ。Vegetation/ に、EarthForestLibrary.Kind の順)。無ければ既定の値(ProceduralTreePresets)で作る。
        /// 有れば値は変えない(Inspector で直した値を残す)。
        /// </summary>
        private static Omni.ProceduralTree.ProceduralTreeSpecies[] EnsureForestSpecies(){
            string folder=Folder+"/Vegetation";
            if(!AssetDatabase.IsValidFolder(folder)){AssetDatabase.CreateFolder(Folder,"Vegetation");}
            var shader=AssetDatabase.LoadAssetAtPath<Shader>(Omni.ProceduralTree.ProceduralTreeModel.ShaderPath);
            if(shader==null){throw new InvalidOperationException("木のシェーダーがありません: "+Omni.ProceduralTree.ProceduralTreeModel.ShaderPath);}
            var presets=new[]{Omni.ProceduralTree.ProceduralTreePreset.Spruce,Omni.ProceduralTree.ProceduralTreePreset.Larch,
                Omni.ProceduralTree.ProceduralTreePreset.Beech,Omni.ProceduralTree.ProceduralTreePreset.Birch,Omni.ProceduralTree.ProceduralTreePreset.Maple};
            var species=new Omni.ProceduralTree.ProceduralTreeSpecies[presets.Length];
            for(int i=0;i<presets.Length;i++){
                string path=folder+"/"+presets[i]+".asset";
                species[i]=AssetDatabase.LoadAssetAtPath<Omni.ProceduralTree.ProceduralTreeSpecies>(path);
                if(species[i]==null){
                    species[i]=ScriptableObject.CreateInstance<Omni.ProceduralTree.ProceduralTreeSpecies>();
                    species[i].shader=shader;
                    Omni.ProceduralTree.ProceduralTreePresets.Apply(species[i],presets[i]);
                    AssetDatabase.CreateAsset(species[i],path);
                }
            }
            AssetDatabase.SaveAssets();
            return species;
        }

        /// <summary>手続きの木のシェーダーの材質(BRG の sidecar の元。実行時に作る種類ごとの材質は、この sidecar の shader へ写して描く)。</summary>
        private static Material EnsureTreeImpostorMaterial(){
            var shader=AssetDatabase.LoadAssetAtPath<Shader>(TreeImpostorShaderPath);
            if(shader==null){throw new InvalidOperationException("木の絵のシェーダーがありません: "+TreeImpostorShaderPath);}
            var material=AssetDatabase.LoadAssetAtPath<Material>(TreeImpostorMaterialPath);
            if(material==null){
                material=new Material(shader){name="EarthTreeImpostor"};
                AssetDatabase.CreateAsset(material,TreeImpostorMaterialPath);
            }
            material.shader=shader;
            EditorUtility.SetDirty(material);
            AssetDatabase.SaveAssetIfDirty(material);
            return material;
        }

        private static Material EnsureForestTemplate(){
            var shader=AssetDatabase.LoadAssetAtPath<Shader>(Omni.ProceduralTree.ProceduralTreeModel.ShaderPath);
            var template=AssetDatabase.LoadAssetAtPath<Material>(ForestTemplatePath);
            if(template==null){
                template=new Material(shader){name="EarthForestTemplate"};
                AssetDatabase.CreateAsset(template,ForestTemplatePath);
            }
            template.shader=shader;
            template.enableInstancing=true;
            template.SetFloat("_Cutoff",Omni.ProceduralTree.ProceduralTreeTextures.SprayCutoff);
            EditorUtility.SetDirty(template);
            AssetDatabase.SaveAssetIfDirty(template);
            return template;
        }

        /// <summary>近くの木の影の材質(EarthTreeShadow。木の区画の 2 つ目の submesh)。</summary>
        private static Material EnsureTreeShadowMaterial()=>EnsureShadowMaterial(TreeShadowMaterialPath,"EarthTreeShadow",1);

        /// <summary>地面の岩の影の材質(同じ EarthTreeShadow のシェーダー。岩と同じ距離で縮める _EarthScatterChannel = 0)。</summary>
        private static Material EnsureRockShadowMaterial()=>EnsureShadowMaterial(RockShadowMaterialPath,"EarthRockShadow",0);

        private static Material EnsureShadowMaterial(string path,string name,float channel){
            var shader=AssetDatabase.LoadAssetAtPath<Shader>(TreeShadowShaderPath);
            if(shader==null){throw new InvalidOperationException("木の影のシェーダーがありません: "+TreeShadowShaderPath);}
            var shadow=AssetDatabase.LoadAssetAtPath<Material>(path);
            if(shadow==null){
                shadow=new Material(shader){name=name};
                AssetDatabase.CreateAsset(shadow,path);
            }
            shadow.shader=shader;
            shadow.SetFloat("_EarthScatterChannel",channel);
            shadow.renderQueue=(int)UnityEngine.Rendering.RenderQueue.Transparent;
            EditorUtility.SetDirty(shadow);
            AssetDatabase.SaveAssetIfDirty(shadow);
            return shadow;
        }

        private static T RequireAsset<T>(string path) where T:UnityEngine.Object{
            var asset=AssetDatabase.LoadAssetAtPath<T>(path);
            if(asset==null){throw new InvalidOperationException("資産がありません(Git LFS の取り込みを確かめる): "+path);}
            return asset;
        }

        private static Texture2D RequireTexture(string path){
            var texture=AssetDatabase.LoadAssetAtPath<Texture2D>(path);
            if(texture==null){throw new InvalidOperationException("地球の画像がありません: "+path);}
            return texture;
        }

        /// <summary>
        /// 星空の材質。Shader・星の表・升目の設定は SolarSystem の材質と同じにし、向きは回転なしにする(表は黄道座標。地軸の傾きは入れていない)。
        /// </summary>
        public static Material EnsureSky(){
            var shared=AssetDatabase.LoadAssetAtPath<Material>(SharedSkyMaterialPath);
            if(shared==null||shared.shader==null){throw new InvalidOperationException("星空の元の材質がありません: "+SharedSkyMaterialPath);}
            var sky=AssetDatabase.LoadAssetAtPath<Material>(SkyMaterialPath);
            if(sky==null){
                sky=new Material(shared.shader){name="EarthSky"};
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
    }
}
