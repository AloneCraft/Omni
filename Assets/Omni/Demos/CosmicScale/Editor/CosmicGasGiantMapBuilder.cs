using System;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace Omni.CosmicScale.Editor{
    /// <summary>
    /// ガス惑星（木星・海王星）の表面の画像（Windows のビルドが使う NASA の画像）を CosmicScale のフォルダへ用意し、資産（<see cref="CosmicGasGiantMapSet"/>）へ結びます。
    /// 画像は SolarSystem デモが持つ NASA 由来の画像（Tools/PrepareSolarSystemTextures.py が ExternalData/SolarSystem の原本から作ったもの。
    /// 木星は Cassini の円筒図法 PIA07782 3601×1801 から 4096×2048、海王星は NASA の 3D モデル（VTAD）から 1024×512）のコピーです。
    /// SolarSystem の画像が無い環境（そのデモを含まない配布物）では何もせず、ガス惑星は手続きの描き方のままです。
    /// </summary>
    public static class CosmicGasGiantMapBuilder{
        public static readonly string JupiterPath=CosmicScaleSceneBuilder.Folder+"/Materials/Textures/GasGiantJupiter.jpg";
        public static readonly string NeptunePath=CosmicScaleSceneBuilder.Folder+"/Materials/Textures/GasGiantNeptune.jpg";
        public static readonly string SetPath=CosmicScaleSceneBuilder.Folder+"/Data/GasGiantMaps.asset";
        public const string JupiterSource="Assets/Omni/Demos/SolarSystem/Textures/Jupiter.jpg";
        public const string NeptuneSource="Assets/Omni/Demos/SolarSystem/Textures/Neptune.jpg";

        /// <summary>画像と資産を用意して返します。元の画像が無ければ null（手続きだけ）。</summary>
        public static CosmicGasGiantMapSet EnsureAssets(){
            if(!File.Exists(JupiterSource)||!File.Exists(NeptuneSource)){
                Debug.LogWarning("[CosmicScale] SolarSystem の NASA の画像が無いので、ガス惑星は手続きの描き方のままです。");
                return null;
            }
            Texture2D jupiter=Import(JupiterSource,JupiterPath),neptune=Import(NeptuneSource,NeptunePath);
            var set=AssetDatabase.LoadAssetAtPath<CosmicGasGiantMapSet>(SetPath);
            if(set==null){
                Directory.CreateDirectory(Path.GetDirectoryName(SetPath));
                set=ScriptableObject.CreateInstance<CosmicGasGiantMapSet>();
                AssetDatabase.CreateAsset(set,SetPath);
            }
            set.Jupiter=jupiter;set.Neptune=neptune;
            EditorUtility.SetDirty(set);
            AssetDatabase.SaveAssets();
            return set;
        }

        /// <summary>元の画像を CosmicScale のフォルダへ（内容が違うときだけ）写し、取り込みの設定（sRGB・ミップ・経度は繰り返し、緯度は端）をします。</summary>
        private static Texture2D Import(string source,string target){
            Directory.CreateDirectory(Path.GetDirectoryName(target));
            byte[] bytes=File.ReadAllBytes(source);
            if(!File.Exists(target)||!bytes.AsSpan().SequenceEqual(File.ReadAllBytes(target).AsSpan())){
                File.WriteAllBytes(target,bytes);
            }
            AssetDatabase.ImportAsset(target,ImportAssetOptions.ForceSynchronousImport);
            if(AssetImporter.GetAtPath(target) is TextureImporter importer){
                bool changed=false;
                void Set<T>(T current,T wanted,Action apply){if(!Equals(current,wanted)){apply();changed=true;}}
                Set(importer.textureType,TextureImporterType.Default,()=>importer.textureType=TextureImporterType.Default);
                Set(importer.sRGBTexture,true,()=>importer.sRGBTexture=true);
                Set(importer.mipmapEnabled,true,()=>importer.mipmapEnabled=true);
                Set(importer.wrapModeU,TextureWrapMode.Repeat,()=>importer.wrapModeU=TextureWrapMode.Repeat);
                Set(importer.wrapModeV,TextureWrapMode.Clamp,()=>importer.wrapModeV=TextureWrapMode.Clamp);
                Set(importer.filterMode,FilterMode.Trilinear,()=>importer.filterMode=FilterMode.Trilinear);
                Set(importer.maxTextureSize,4096,()=>importer.maxTextureSize=4096);
                Set(importer.textureCompression,TextureImporterCompression.CompressedHQ,()=>importer.textureCompression=TextureImporterCompression.CompressedHQ);
                if(changed){importer.SaveAndReimport();}
            }
            return AssetDatabase.LoadAssetAtPath<Texture2D>(target);
        }
    }
}
