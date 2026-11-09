using System;
using System.IO;
using Omni.Converter;
using Omni.SolarSystem.Surface;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.VFX;

namespace Omni.SolarSystem.Editor{
    /// <summary>SolarSystemの砂塵VFXの正本生成器。既存Sceneへ砂塵の参照だけを増分配線し、他の地形・UI・生成器は実行しない。</summary>
    public static class SolarMarsDustAuthoring{
        public const string Folder="Assets/Omni/Demos/SolarSystem/VFX";
        public const string AssetPath=Folder+"/SolarMarsDust.vfx";
        private const string TexturePath=Folder+"/SolarDustSoft.png";
        [Serializable]private sealed class Manifest{
            public string generator,asset,assetGuid,textureGuid,dependencyHash,metresPerUnit;
            public int capacity,renderShaders,patchedShaders;public uint seed;
        }
        [MenuItem("Window/Omni/SolarSystem/Author Mars Dust")]
        public static void AuthorMenu(){Debug.Log(AuthorAndInstall());}
        /// <summary>共有Editorが停止・全Scene保存済みの時だけ実行する。元のScene構成へ戻し、資産GUIDを保持する。</summary>
        public static string AuthorAndInstall(){
            if(EditorApplication.isPlayingOrWillChangePlaymode||EditorApplication.isCompiling)throw new InvalidOperationException("Editor busy");
            for(int i=0;i<SceneManager.sceneCount;i++)if(SceneManager.GetSceneAt(i).isDirty)throw new InvalidOperationException("Unsaved scene");
            Directory.CreateDirectory(Folder);
            Texture2D texture=WriteTexture();
            VisualEffectAsset asset=VfxGraphAuthoring.Author(AssetPath,g=>BuildGraph(g,texture),File.Exists(AssetPath+".meta"));
            VfxGraphAuthoring.RequireExposedProperties(asset,("Observer",typeof(Vector3)),("Wind",typeof(Vector3)),("Opacity",typeof(float)));
            if(!RadialVfxBackend.GenerateForAssetPaths(new[]{AssetPath},out string error))throw new InvalidOperationException(error);
            RadialVfxBackend.CountPatchedShaders(asset,out int shaders,out int patched);
            if(shaders==0||patched!=shaders)throw new InvalidOperationException("Dust render shaders must all carry Radial patch");
            AssetDatabase.SaveAssets();
            var manifest=new Manifest{generator=typeof(SolarMarsDustAuthoring).FullName,asset=AssetPath,assetGuid=AssetDatabase.AssetPathToGUID(AssetPath),textureGuid=AssetDatabase.AssetPathToGUID(TexturePath),dependencyHash=AssetDatabase.GetAssetDependencyHash(AssetPath).ToString(),metresPerUnit="500",capacity=SolarDustParticles.Capacity,seed=SolarDustParticles.Seed,renderShaders=shaders,patchedShaders=patched};
            File.WriteAllText(Folder+"/SolarMarsDust.manifest.json",JsonUtility.ToJson(manifest,true));AssetDatabase.ImportAsset(Folder+"/SolarMarsDust.manifest.json");
            var previous=EditorSceneManager.GetSceneManagerSetup();
            try{
                Scene scene=EditorSceneManager.OpenScene(SolarSystemSceneBuilder.ScenePath,OpenSceneMode.Single);
                Install(UnityEngine.Object.FindAnyObjectByType<SolarSystemDirector>(),UnityEngine.Object.FindAnyObjectByType<SolarSurfaceController>(),asset);
                EditorSceneManager.MarkSceneDirty(scene);if(!EditorSceneManager.SaveScene(scene))throw new IOException("SolarSystem save failed");
            }finally{EditorSceneManager.RestoreSceneManagerSetup(previous);}
            return "Mars dust authored; shaders="+shaders+" patched="+patched+"; original scenes restored";
        }
        /// <summary>SceneBuilderからも同じ増分配線を呼ぶ。検証fixtureを製品Sceneから参照しない。</summary>
        public static void Install(SolarSystemDirector director,SolarSurfaceController surface,VisualEffectAsset asset){
            if(director==null||surface==null||asset==null)throw new InvalidOperationException("Mars dust scene references missing");
            var dust=surface.GetComponent<SolarMarsDust>();if(dust==null)dust=surface.gameObject.AddComponent<SolarMarsDust>();
            dust.Configure(director,surface,asset);EditorUtility.SetDirty(dust);
        }
        private static Texture2D WriteTexture(){
            const int side=64;var image=new Texture2D(side,side,TextureFormat.RGBA32,false,true);
            var pixels=new Color[side*side];
            for(int y=0;y<side;y++)for(int x=0;x<side;x++){
                float u=(x+.5f)/side*2-1,v=(y+.5f)/side*2-1,r=u*u+v*v;
                float shape=Mathf.Exp(-r*4)*Mathf.Clamp01((1-r)*4);
                float wisps=.8f+.2f*Mathf.Sin(12*u+4*Mathf.Sin(7*v));
                pixels[y*side+x]=new Color(1,1,1,shape*wisps);
            }
            image.SetPixels(pixels);image.Apply();File.WriteAllBytes(TexturePath,image.EncodeToPNG());UnityEngine.Object.DestroyImmediate(image);
            AssetDatabase.ImportAsset(TexturePath,ImportAssetOptions.ForceSynchronousImport);
            var importer=(TextureImporter)AssetImporter.GetAtPath(TexturePath);importer.sRGBTexture=false;importer.alphaSource=TextureImporterAlphaSource.FromInput;
            importer.wrapMode=TextureWrapMode.Clamp;importer.mipmapEnabled=true;importer.textureCompression=TextureImporterCompression.Uncompressed;importer.SaveAndReimport();
            return AssetDatabase.LoadAssetAtPath<Texture2D>(TexturePath);
        }
        private const string Init=@"void DustInit(inout VFXAttributes attributes){
            attributes.position=float3(VFXRAND*2-1,0.005+VFXRAND*0.155,VFXRAND*2-1);
            attributes.lifetime=8.0+VFXRAND*4.0;
            attributes.size=0.04+VFXRAND*0.10;
            attributes.color=float3(0.42,0.19,0.07);
            attributes.alpha=1.0;
        }";
        private const string Output=@"void DustOutput(inout VFXAttributes attributes,in float3 observer,in float3 wind,in float opacity){
            float3 p=attributes.position+wind*attributes.age;
            p.xz=frac((p.xz+1)*0.5)*2-1;
            p.y+=0.003*sin(attributes.age*0.7+attributes.position.x*4);
            attributes.position=p;
            float3 away=normalize(p-observer+float3(0,0,1e-6));
            float3 across=cross(float3(0,1,0),away);
            across=dot(across,across)>1e-8?normalize(across):float3(1,0,0);
            attributes.axisX=across;attributes.axisY=normalize(cross(away,across));attributes.axisZ=away;
            attributes.scaleX=3.0;attributes.scaleY=0.3;
            float t=attributes.age/max(attributes.lifetime,0.001);
            float life=smoothstep(0,0.18,t)*(1-smoothstep(0.72,1,t));
            float edge=(1-smoothstep(0.7,1,abs(p.x)))*(1-smoothstep(0.7,1,abs(p.z)));
            float nearFade=smoothstep(0.005,0.04,length(p-observer));
            attributes.alpha=opacity*life*edge*nearFade;
        }";
        private static void BuildGraph(VfxGraphBuilder g,Texture2D texture){
            object rate=g.Parameter(typeof(float),"Rate",128f,new Vector2(-600,0));
            object observer=g.Parameter(typeof(Vector3),"Observer",new Vector3(0,.05f,-1.5f),new Vector2(-600,100));
            object wind=g.Parameter(typeof(Vector3),"Wind",new Vector3(.006f,0,.001f),new Vector2(-600,200));
            object opacity=g.Parameter(typeof(float),"Opacity",.035f,new Vector2(-600,300));
            object spawn=g.Context("VFXBasicSpawner",Vector2.zero);object constant=g.Block(spawn,"VFXSpawnerConstantRate");g.Connect(rate,g.Slot(constant,"Rate"));
            object init=g.Context("VFXBasicInitialize",new Vector2(0,250));g.Set(g.DataOf(init),"capacity",(uint)SolarDustParticles.Capacity);g.SetSpace(init,"Local");g.Link(spawn,init);
            g.Set(g.DataOf(init),"boundsMode","Manual");g.SetValue(g.Slot(init,"bounds"),g.Box(new Vector3(0,.08f,0),new Vector3(2.8f,.6f,2.8f)));
            g.CustomHlslBlock(init,Init);
            object update=g.Context("VFXBasicUpdate",new Vector2(0,600));g.Set(update,"integration","None");g.Link(init,update);
            object output=g.Context("VFXPlanarPrimitiveOutput",new Vector2(0,950));g.Set(output,"primitiveType","Quad");g.Set(output,"blendMode","Alpha");g.Set(output,"zTestMode","Default");g.Link(update,output);
            g.SetValue(g.Slot(output,"mainTexture"),texture);object block=g.CustomHlslBlock(output,Output);
            g.Connect(observer,g.Slot(block,"_observer"));g.Connect(wind,g.Slot(block,"_wind"));g.Connect(opacity,g.Slot(block,"_opacity"));
        }
    }
}
