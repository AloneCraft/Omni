using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Omni.CosmicScale;
using Omni.CosmicScale.Editor;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;
using Object=UnityEngine.Object;

namespace Omni.Verification.Editor{
    /// <summary>
    /// Shader Graph の見本の Scene（<see cref="GraphSamplePaths.SceneFolder"/>）を作ります。
    /// <para>
    /// 物体の見本（BlackHole・Nebula・Star・Planet）は、既存のシェーダーの Module の Scene と同じ並びの4列です:
    /// Shader Graph（URP、変換前）／ Radial 恒等（同じ Graph を製品の変換器で Radial 化し、写像を恒等にした列）／ Radial 対数 ／
    /// 手書き（同じ効果の CosmicScale のシェーダー。Graph 版を作るときの手本）。全ての列は同じ球のメッシュ（CosmicScale と同じ単位直径の球）です。
    /// Scene は変換前の Material だけを保存し、Radial の列は Editor が開いたときに利用者の環境で生成した Radial 版へ差し替えます（<see cref="GraphSampleFixture"/>）。
    /// </para>
    /// <para>
    /// 全画面の見本（DepthMarch）は、Fullscreen の Graph が書く深度と、普通のメッシュ（URP Lit の床と柱。Radial の切替で Radial 版へ差し替える）の前後を見せます。
    /// </para>
    /// 手書きのシェーダーは CosmicScale のデモの資産です。製品（デモを含む）は Verification を参照せず、製品の Verification はデモに依存しないので、
    /// この生成器は両方を参照できる開発用の Editor（Assembly-CSharp-Editor）に置きます。
    /// </summary>
    public static class GraphSampleSceneBuilder{
        /// <summary>見本の名前と、比べる CosmicScale の材質（無ければ null）。</summary>
        public static readonly IReadOnlyList<(string Sample,string HandWritten,float Size)> ObjectSamples=new[]{
            ("BlackHole","CygnusA",3.2f),
            ("Nebula","Ring",2.8f),
            ("Star","Sun",2.4f),
            ("Planet","Moon",2.4f),
        };
        public const string DepthMarchSample="DepthMarch";
        public const string MoonTexturePath=CosmicScaleSceneBuilder.MoonTexturePath;
        private const string CameraName="Main Camera";
        private const float ColumnGap=0.9f,ColumnHeight=1.6f;
        private static readonly Color Background=new Color(0.004f,0.006f,0.012f,1f);

        /// <summary>見本ごとの深度の制限（画面の説明と文書に同じ内容を書きます）。</summary>
        public static string DepthLimit(string sample)=>sample switch{
            "BlackHole"=>"深度: Lit／Unlit の Graph は画素ごとの深度（SV_Depth）を書けません。境界の球（このメッシュ）は深度を書かない透明で描くので、"+
                "球の中にある物体とは正しく前後しません。空の置き換えは Scene Depth が遠い（空の）画素だけで行います。",
            "Nebula"=>"深度: 体積は殻（このメッシュ）の面で描く透明で、深度を書きません。殻の中の物体とは、殻の面の位置で前後します。",
            "Star"=>"深度: 不透明の面なので、普通のメッシュの深度（頂点の位置から求まる深度）で正しく前後します。",
            "Planet"=>"深度: 不透明の面なので、普通のメッシュの深度で正しく前後します。",
            DepthMarchSample=>"深度: Fullscreen の Graph は Depth Write（Fullscreen Eye Depth）で画素ごとの深度を書けます。光線追跡の形が床と柱に正しく交わります。"+
                "Radial では深度バッファが写像後の深度なので、Omni の変換器が書く深度を写像後の深度へ直します。",
            _=>"",
        };

        [MenuItem("Window/Omni Development/Verification/Build Shader Graph Sample Scenes")]
        private static void BuildMenu()=>Debug.Log(Build());

        /// <summary>全ての見本の Scene を作り直します。開いていた Scene の構成は元へ戻します。</summary>
        public static string Build(){
            if(EditorApplication.isPlayingOrWillChangePlaymode){throw new InvalidOperationException("Play Mode を終えてから実行してください。");}
            SceneSetup[] previous=EditorSceneManager.GetSceneManagerSetup();
            bool restore=previous.Length>0&&previous.All(setup=>!string.IsNullOrEmpty(setup.path));
            var built=new List<string>();
            try{
                EnsureFolder(GraphSamplePaths.SceneFolder);
                EnsureFolder(GraphSamplePaths.MaterialFolder);
                foreach(var (sample,handWritten,size) in ObjectSamples){BuildObjectScene(sample,handWritten,size);built.Add(sample);}
                BuildDepthMarchScene();built.Add(DepthMarchSample);
                AssetDatabase.SaveAssets();
            }finally{
                if(restore){EditorSceneManager.RestoreSceneManagerSetup(previous);}
            }
            return "Built Shader Graph sample scenes: "+string.Join(", ",built);
        }

        private static void BuildObjectScene(string sample,string handWrittenName,float size){
            Shader graph=Load<Shader>(GraphSamplePaths.GraphPath(sample));
            Material source=GraphMaterial(sample,graph);
            Material handWritten=Load<Material>(CosmicScaleSceneBuilder.Folder+"/Materials/"+handWrittenName+".mat");
            Mesh sphere=Load<Mesh>(CosmicScaleSceneBuilder.SphereMeshPath);
            string path=GraphSamplePaths.ScenePath(sample);
            string previousGuid=AssetDatabase.AssetPathToGUID(path);
            Scene scene=EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,NewSceneMode.Single);
            ConfigureEnvironment();

            var root=new GameObject(sample+" Shader Graph Sample");
            float pitch=size+ColumnGap;
            Quaternion tilt=Tilt(sample);
            Renderer graphColumn=Column(root.transform,"Shader Graph",-1.5f*pitch,size,tilt,sphere,source);
            Renderer identityColumn=Column(root.transform,"Radial Identity",-0.5f*pitch,size,tilt,sphere,source);
            identityColumn.gameObject.AddComponent<RadialIdentityWarp>();
            Renderer logColumn=Column(root.transform,"Radial Log",0.5f*pitch,size,tilt,sphere,source);
            Renderer handColumn=Column(root.transform,"Hand Written",1.5f*pitch,size,tilt,sphere,handWritten);

            var globals=new GameObject("CosmicScale Globals");
            globals.transform.SetParent(root.transform,false);
            globals.AddComponent<CosmicGraphSampleGlobals>();
            var fixture=root.AddComponent<GraphSampleFixture>();
            fixture.Configure(sample,source,new[]{identityColumn,logColumn},null,handColumn,DepthLimit(sample));

            // 4 列の幅がちょうど画面に入る距離（縦の画角 50°、横長 16:9）。
            Camera camera=CreateCamera(new Vector3(0f,ColumnHeight+0.4f,-(3f*pitch+size)*0.8f),new Vector3(0f,ColumnHeight,0f));
            // 手書きの CosmicScale と同じ露出とトーンマッピングで比べます（発光の強い効果は、無いと白く飛ぶ）。
            camera.GetUniversalAdditionalCameraData().renderPostProcessing=true;
            var volumeObject=new GameObject("CosmicScale Post Process");
            volumeObject.transform.SetParent(root.transform,false);
            var volume=volumeObject.AddComponent<Volume>();
            volume.isGlobal=true;volume.sharedProfile=Load<VolumeProfile>(CosmicScaleSceneBuilder.PostProcessPath);
            OmniVerificationMotion motion=root.AddComponent<OmniVerificationMotion>();
            motion.Configure(new[]{graphColumn.transform.parent},1f);
            OmniVerificationSceneControls controls=InstallControls(camera,motion);
            controls.ConfigureLabels(Description(sample),new[]{
                new OmniVerificationSceneControls.ColumnLabel("Shader Graph（URP）",graphColumn.transform),
                new OmniVerificationSceneControls.ColumnLabel("Radial 恒等",identityColumn.transform),
                new OmniVerificationSceneControls.ColumnLabel("Radial 対数",logColumn.transform),
                new OmniVerificationSceneControls.ColumnLabel("手書き（CosmicScale）",handColumn.transform),
            });
            Save(scene,path,previousGuid);
        }

        private static void BuildDepthMarchScene(){
            string sample=DepthMarchSample;
            Shader graph=Load<Shader>(GraphSamplePaths.GraphPath(sample));
            Material source=GraphMaterial(sample,graph);
            string path=GraphSamplePaths.ScenePath(sample);
            string previousGuid=AssetDatabase.AssetPathToGUID(path);
            Scene scene=EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,NewSceneMode.Single);
            ConfigureEnvironment();
            var sun=new GameObject("Directional Light");
            Light light=sun.AddComponent<Light>();
            light.type=LightType.Directional;light.intensity=1.2f;light.shadows=LightShadows.Soft;
            sun.transform.rotation=Quaternion.Euler(48f,-32f,0f);
            RenderSettings.ambientLight=new Color(0.18f,0.2f,0.24f,1f);

            var root=new GameObject("DepthMarch Shader Graph Sample");
            Shader lit=Shader.Find("Universal Render Pipeline/Lit")??throw new InvalidOperationException("URP の Lit シェーダーがありません。");
            Material floorMaterial=LitMaterial("DepthMarch_Floor",lit,new Color(0.42f,0.44f,0.48f));
            Material pillarMaterial=LitMaterial("DepthMarch_Pillar",lit,new Color(0.85f,0.55f,0.3f));
            var meshes=new List<Renderer>{
                Primitive(root.transform,PrimitiveType.Plane,"Floor",new Vector3(0f,0f,0f),Vector3.zero,new Vector3(2.4f,1f,2.4f),floorMaterial),
                // 柱は光線追跡の球と輪を貫き、半分が隠れ、半分が見えます（深度の前後の確認）。
                Primitive(root.transform,PrimitiveType.Cylinder,"Pillar Through Sphere",new Vector3(0.6f,1.2f,-0.4f),Vector3.zero,new Vector3(0.35f,1.2f,0.35f),pillarMaterial),
                Primitive(root.transform,PrimitiveType.Cylinder,"Pillar Through Torus",new Vector3(-2.2f,1.2f,0f),Vector3.zero,new Vector3(0.3f,1.2f,0.3f),pillarMaterial),
                Primitive(root.transform,PrimitiveType.Cube,"Box In Front",new Vector3(1.6f,0.5f,-2.6f),new Vector3(0f,25f,0f),new Vector3(0.9f,1f,0.9f),pillarMaterial),
                Primitive(root.transform,PrimitiveType.Cube,"Box Behind",new Vector3(-1.2f,0.7f,3.2f),new Vector3(0f,-15f,0f),new Vector3(1.4f,1.4f,1.4f),pillarMaterial),
            };
            Camera camera=CreateCamera(new Vector3(1.5f,3.2f,-9.5f),new Vector3(0f,1.2f,0f));
            UniversalAdditionalCameraData data=camera.GetUniversalAdditionalCameraData();
            // Scene Depth（Graph の中で床の深度を読む）のため、Camera の深度テクスチャを要求します。
            data.requiresDepthOption=CameraOverrideOption.On;
            var passObject=new GameObject("Fullscreen Graph Pass");
            passObject.transform.SetParent(root.transform,false);
            GraphSampleFullscreenPass pass=passObject.AddComponent<GraphSampleFullscreenPass>();
            pass.Camera=camera;pass.Material=source;
            var fixture=root.AddComponent<GraphSampleFixture>();
            // 床と柱も Radial の列と同じく、開いたときに Radial 版へ差し替えます（Radial の Camera では深度バッファが写像後の深度なので、全てを同じ約束で描く）。
            fixture.Configure(sample,source,meshes.ToArray(),pass,null,DepthLimit(sample));
            OmniVerificationMotion motion=root.AddComponent<OmniVerificationMotion>();
            motion.Configure(new[]{meshes[1].transform,meshes[2].transform},0.6f);
            OmniVerificationSceneControls controls=InstallControls(camera,motion);
            controls.ConfigureLabels(Description(sample),new[]{
                new OmniVerificationSceneControls.ColumnLabel("Fullscreen Graph の球と輪（深度を書く）",meshes[1].transform),
            });
            Save(scene,path,previousGuid);
        }

        private static string Description(string sample){
            string what=sample switch{
                "BlackHole"=>"ブラックホールの重力レンズ（光線を曲げた星空、光子リング、降着円盤）の Shader Graph。重い計算は Custom Function（File）の HLSL です。",
                "Nebula"=>"環状の惑星状星雲（殻の中を歩いて放射を足す体積）の Shader Graph。",
                "Star"=>"恒星の表面（粒状斑・黒点・フレア・周縁減光）の Shader Graph。",
                "Planet"=>"月（UV を求める Custom Function → Sample Texture 2D → 照明の Custom Function）の Shader Graph。",
                DepthMarchSample=>"全画面の光線追跡（距離関数の球と輪）を Fullscreen の Shader Graph で描き、Depth Write で深度を書く見本。",
                _=>sample,
            };
            return what+"\n"+DepthLimit(sample)+"\n文書: "+GraphSamplePaths.DocumentHtml+"（操作の「文書を開く」）";
        }

        private static void ConfigureEnvironment(){
            RenderSettings.skybox=null;RenderSettings.fog=false;
            RenderSettings.ambientMode=AmbientMode.Flat;RenderSettings.ambientLight=Color.black;
            RenderSettings.reflectionIntensity=0f;
        }

        // 環状星雲は環の面（物体空間の xz）を斜めにして、正面寄りから見せます（真横からだと細い帯に見える）。
        private static Quaternion Tilt(string sample)=>sample=="Nebula"?Quaternion.Euler(-62f,0f,18f):Quaternion.identity;

        private static Renderer Column(Transform parent,string name,float x,float size,Quaternion rotation,Mesh mesh,Material material){
            var owner=new GameObject(name);
            owner.transform.SetParent(parent,false);
            owner.transform.localPosition=new Vector3(x,ColumnHeight,0f);
            owner.transform.localRotation=rotation;
            owner.transform.localScale=Vector3.one*size;
            owner.AddComponent<MeshFilter>().sharedMesh=mesh;
            var renderer=owner.AddComponent<MeshRenderer>();
            renderer.sharedMaterial=material;
            renderer.shadowCastingMode=ShadowCastingMode.Off;renderer.receiveShadows=false;
            renderer.lightProbeUsage=LightProbeUsage.Off;renderer.reflectionProbeUsage=ReflectionProbeUsage.Off;
            renderer.motionVectorGenerationMode=MotionVectorGenerationMode.Camera;
            return renderer;
        }

        private static Renderer Primitive(Transform parent,PrimitiveType type,string name,Vector3 position,Vector3 euler,Vector3 scale,Material material){
            GameObject owner=GameObject.CreatePrimitive(type);
            owner.name=name;
            Object.DestroyImmediate(owner.GetComponent<Collider>());
            owner.transform.SetParent(parent,false);
            owner.transform.localPosition=position;owner.transform.localRotation=Quaternion.Euler(euler);owner.transform.localScale=scale;
            var renderer=owner.GetComponent<Renderer>();
            renderer.sharedMaterial=material;
            return renderer;
        }

        private static Camera CreateCamera(Vector3 position,Vector3 focus){
            var owner=new GameObject(CameraName);
            owner.tag="MainCamera";
            Camera camera=owner.AddComponent<Camera>();
            camera.clearFlags=CameraClearFlags.SolidColor;camera.backgroundColor=Background;
            camera.nearClipPlane=0.1f;camera.farClipPlane=500f;camera.fieldOfView=50f;camera.allowHDR=true;
            owner.transform.position=position;
            owner.transform.rotation=Quaternion.LookRotation(focus-position,Vector3.up);
            // 既存のシェーダーの Module の Scene と同じ Radial の設定（線形の範囲 10 m、表示倍率は恒等）。
            RadialCamera radial=RadialCamera.GetOrAdd(camera);
            radial.SetIdentityViewScale();
            return camera;
        }

        private static OmniVerificationSceneControls InstallControls(Camera camera,OmniVerificationMotion motion){
            return OmniVerificationSceneControls.Install(camera,motion,
                AssetDatabase.LoadAssetAtPath<UnityEngine.UIElements.ThemeStyleSheet>(OmniVerificationSceneControls.DefaultThemePath));
        }

        /// <summary>見本の Graph の Material（値は Graph の既定値。月だけ LROC の画像を割り当てる）。</summary>
        private static Material GraphMaterial(string sample,Shader graph){
            Material material=UpsertMaterial(GraphSamplePaths.MaterialFolder+"/"+sample+".mat",graph);
            if(sample=="Planet"){material.SetTexture("_BaseMap",Load<Texture2D>(MoonTexturePath));}
            EditorUtility.SetDirty(material);
            return material;
        }

        private static Material LitMaterial(string name,Shader lit,Color color){
            Material material=UpsertMaterial(GraphSamplePaths.MaterialFolder+"/"+name+".mat",lit);
            material.SetColor("_BaseColor",color);material.SetFloat("_Smoothness",0.3f);
            EditorUtility.SetDirty(material);
            return material;
        }

        // 既存の Material は GUID を保ったまま、Shader と既定値を作り直します。
        private static Material UpsertMaterial(string path,Shader shader){
            var generated=new Material(shader){name=Path.GetFileNameWithoutExtension(path)};
            Material existing=AssetDatabase.LoadAssetAtPath<Material>(path);
            if(existing==null){AssetDatabase.CreateAsset(generated,path);return generated;}
            EditorUtility.CopySerialized(generated,existing);
            Object.DestroyImmediate(generated);
            return existing;
        }

        private static void Save(Scene scene,string path,string previousGuid){
            if(!EditorSceneManager.SaveScene(scene,path)){throw new IOException("Scene を保存できませんでした: "+path);}
            if(!string.IsNullOrEmpty(previousGuid)&&AssetDatabase.AssetPathToGUID(path)!=previousGuid){
                throw new IOException("作り直しで Scene の GUID が変わりました: "+path);
            }
        }

        private static T Load<T>(string path) where T:Object{
            T asset=AssetDatabase.LoadAssetAtPath<T>(path);
            if(asset==null){throw new FileNotFoundException("資産がありません。",path);}
            return asset;
        }

        private static void EnsureFolder(string path){
            if(string.IsNullOrEmpty(path)||AssetDatabase.IsValidFolder(path)){return;}
            string parent=Path.GetDirectoryName(path)?.Replace('\\','/');
            EnsureFolder(parent);
            AssetDatabase.CreateFolder(parent,Path.GetFileName(path));
        }
    }
}
