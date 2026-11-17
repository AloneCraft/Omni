using System;
using UnityEngine;

namespace Omni.ProceduralTree{
    /// <summary>
    /// 生成した 1 本の木(メッシュ、手続きの絵、樹皮と小枝の 2 つの材質)。保存しない(HideFlags.DontSave)。使い終わったら Dispose する。
    /// </summary>
    public sealed class ProceduralTreeModel:IDisposable{
        public const string ShaderPath="Assets/Omni/Development/ProceduralTree/Shaders/ProceduralTree.shader";
        public const string ShaderName="Omni/ProceduralTree/Tree";

        public Mesh Mesh{get;private set;}
        public Material Bark{get;private set;}
        public Material Spray{get;private set;}
        public ProceduralTreeTextures.Set Textures{get;private set;}
        public ProceduralTreeMeshData Data{get;private set;}
        public Material[] Materials=>new[]{this.Bark,this.Spray};

        public static ProceduralTreeModel Create(ProceduralTreeSpecies species,int seed,bool withBones=false){
            if(species==null){throw new ArgumentNullException(nameof(species));}
            Shader shader=species.shader!=null?species.shader:Shader.Find(ShaderName);
            if(shader==null){throw new InvalidOperationException("木のシェーダーがありません: "+ShaderName);}
            var model=new ProceduralTreeModel{Data=ProceduralTreeGenerator.Generate(species,seed)};
            model.Mesh=model.Data.ToMesh(species.name+"_"+seed,withBones);
            model.Mesh.hideFlags=HideFlags.DontSave;
            model.Textures=ProceduralTreeTextures.Generate(species);
            foreach(Texture2D t in new[]{model.Textures.BarkAlbedo,model.Textures.BarkNormal,model.Textures.SprayAlbedo,model.Textures.SprayNormal}){t.hideFlags=HideFlags.DontSave;}
            model.Bark=new Material(shader){name=species.name+"_Bark",hideFlags=HideFlags.DontSave};
            model.Spray=new Material(shader){name=species.name+"_Spray",hideFlags=HideFlags.DontSave};
            ConfigureBark(model.Bark,species,model.Textures.BarkAlbedo,model.Textures.BarkNormal,false);
            ConfigureSpray(model.Spray,species,model.Textures.SprayAlbedo,model.Textures.SprayNormal,false);
            return model;
        }

        /// <summary>樹皮の材質の値(表だけ、切り抜きなし)。bones = true で幹と枝の揺れをボーンに任せる。</summary>
        public static void ConfigureBark(Material material,ProceduralTreeSpecies species,Texture albedo,Texture normal,bool bones){
            material.SetTexture("_BaseMap",albedo);
            material.SetTexture("_BumpMap",normal);
            material.SetFloat("_Cutoff",0);
            material.SetFloat("_Translucency",0);
            material.SetFloat("_Cull",(float)UnityEngine.Rendering.CullMode.Back);
            material.SetFloat("_NormalStrength",1);
            ConfigureWind(material,species,bones);
        }

        /// <summary>小枝の材質の値(両面、切り抜き、透け)。</summary>
        public static void ConfigureSpray(Material material,ProceduralTreeSpecies species,Texture albedo,Texture normal,bool bones){
            material.SetTexture("_BaseMap",albedo);
            material.SetTexture("_BumpMap",normal);
            material.SetFloat("_Cutoff",ProceduralTreeTextures.SprayCutoff);
            material.SetFloat("_Translucency",0.6f);
            material.SetFloat("_Cull",(float)UnityEngine.Rendering.CullMode.Off);
            material.SetFloat("_NormalStrength",0.6f);
            ConfigureWind(material,species,bones);
        }

        private static void ConfigureWind(Material material,ProceduralTreeSpecies species,bool bones){
            // BRG(Omni のまとめ描き)で描くには instancing が要る(実行時の材質を、検証済みの sidecar の shader へ写すときの条件)
            material.enableInstancing=true;
            material.SetFloat("_TreeHeight",species.height);
            material.SetFloat("_TrunkSway",species.trunkSway);
            material.SetFloat("_TrunkFrequency",species.trunkFrequency);
            material.SetFloat("_BranchSway",species.branchSway);
            material.SetFloat("_BranchFrequency",species.branchFrequency);
            material.SetFloat("_SprayFlutter",species.sprayFlutter);
            material.SetFloat("_FlutterFrequency",species.flutterFrequency);
            material.SetFloat("_WindBones",bones?1:0);
        }

        public void Dispose(){
            Destroy(this.Mesh);Destroy(this.Bark);Destroy(this.Spray);
            this.Textures?.Dispose();
            this.Mesh=null;this.Bark=null;this.Spray=null;this.Textures=null;
        }

        private static void Destroy(UnityEngine.Object o){
            if(o==null){return;}
            if(Application.isPlaying){UnityEngine.Object.Destroy(o);}else{UnityEngine.Object.DestroyImmediate(o);}
        }
    }
}
