using System;
using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using UnityEditor;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using Layout=Omni.EarthToMoon.EarthToMoonIslandLayout;

namespace Omni.EarthToMoon.Editor{
    public static partial class EarthToMoonSceneBuilder{
        public static readonly string IslandHeightsPath=Folder+"/Data/island-heights-2049.bytes";
        public static readonly string IslandRecordPath=Folder+"/Data/island.json";
        public static readonly string IslandTextureFolder=Folder+"/Textures/Island";
        public static readonly string IslandLayersPath=IslandTextureFolder+"/IslandLayers.json";
        public static readonly string IslandAlbedoPath=IslandTextureFolder+"/IslandAlbedo.png";
        public static readonly string IslandMaskPath=IslandTextureFolder+"/IslandMask.png";
        public static readonly string IslandHeightTexturePath=IslandTextureFolder+"/IslandHeight.png";
        /// <summary>近景レイヤーを使う最大距離(メートル)。これより遠くは焼き込みだけで描きます。</summary>
        public const float IslandDetailDistance=600;

        /// <summary>生成物の記録。生成規則・seed・近景レイヤーが変わったときだけ作り直し、buildの冪等性を保ちます。</summary>
        [Serializable]
        public sealed class IslandRecord{
            public int generatorVersion;
            public int seed;
            public string dataHash="";
            public string heightsSha256="";
            public string texturesKey="";
        }
        /// <summary>Tools/PrepareEarthToMoonIsland.pyが書く近景レイヤーの記録です。</summary>
        [Serializable]
        public sealed class IslandLayerFile{
            public IslandLayerEntry[] layers=Array.Empty<IslandLayerEntry>();
            public float[] oceanLinear=Array.Empty<float>();
        }
        [Serializable]
        public sealed class IslandLayerEntry{
            public string name="";
            public float tileMeters;
            public float[] meanLinear=Array.Empty<float>();
        }

        public static IslandLayerFile LoadIslandLayers(){
            if(!File.Exists(IslandLayersPath)){throw new FileNotFoundException("近景レイヤーがありません。Tools/PrepareEarthToMoonIsland.pyを実行してください。",IslandLayersPath);}
            var file=JsonUtility.FromJson<IslandLayerFile>(File.ReadAllText(IslandLayersPath));
            if(file.layers.Length!=6||file.oceanLinear.Length!=3){throw new InvalidDataException("近景レイヤーの記録が不正です: "+IslandLayersPath);}
            return file;
        }
        public static IslandRecord LoadIslandRecord(){
            if(!File.Exists(IslandRecordPath)){return null;}
            return JsonUtility.FromJson<IslandRecord>(File.ReadAllText(IslandRecordPath));
        }

        /// <summary>
        /// 島の高さ格子とテクスチャを用意し、地球の材質へ割り当てます。
        /// 記録(island.json)と一致すれば生成・焼き込みを省きます。高さ格子の内容hash(sha256)を返します。
        /// </summary>
        private static string IslandAssets(Material earth,out TextAsset heights,out string report){
            Directory.CreateDirectory(Folder+"/Data");Directory.CreateDirectory(IslandTextureFolder);
            IslandLayerFile layers=LoadIslandLayers();
            IslandRecord record=LoadIslandRecord();
            bool current=record!=null&&record.generatorVersion==Layout.GeneratorVersion&&record.seed==Layout.Seed&&
                File.Exists(IslandHeightsPath)&&Sha256(File.ReadAllBytes(IslandHeightsPath))==record.heightsSha256;
            string texturesKey=TexturesKey(record?.dataHash??"");
            bool texturesCurrent=current&&record.texturesKey==texturesKey&&File.Exists(IslandAlbedoPath)&&File.Exists(IslandMaskPath)&&File.Exists(IslandHeightTexturePath);
            report="island=cached";
            if(!current||!texturesCurrent){
                var watch=Stopwatch.StartNew();
                EarthToMoonIslandData data=EarthToMoonIslandGenerator.Generate();
                long generated=watch.ElapsedMilliseconds;
                if(current&&data.Hash!=record.dataHash){throw new InvalidOperationException("同じ生成規則で島の生成結果が変わりました(決定性の破れ)。");}
                var bytes=new byte[data.Heights.Length*4];
                Buffer.BlockCopy(data.Heights,0,bytes,0,bytes.Length);
                File.WriteAllBytes(IslandHeightsPath,bytes);
                var means=new double[6][];
                for(int i=0;i<6;i++){means[i]=Array.ConvertAll(layers.layers[i].meanLinear,v=>(double)v);}
                EarthToMoonIslandTextureBaker.Bake(data,means,Array.ConvertAll(layers.oceanLinear,v=>(double)v),out byte[] albedo,out byte[] mask,out ushort[] height);
                int size=Layout.TextureSize;
                File.WriteAllBytes(IslandAlbedoPath,ImageConversion.EncodeArrayToPNG(albedo,GraphicsFormat.R8G8B8A8_UNorm,(uint)size,(uint)size));
                File.WriteAllBytes(IslandMaskPath,ImageConversion.EncodeArrayToPNG(mask,GraphicsFormat.R8G8B8A8_UNorm,(uint)size,(uint)size));
                File.WriteAllBytes(IslandHeightTexturePath,ImageConversion.EncodeArrayToPNG(height,GraphicsFormat.R16_UNorm,(uint)size,(uint)size));
                record=new IslandRecord{generatorVersion=Layout.GeneratorVersion,seed=Layout.Seed,dataHash=data.Hash,heightsSha256=Sha256(bytes)};
                record.texturesKey=TexturesKey(record.dataHash);
                File.WriteAllText(IslandRecordPath,JsonUtility.ToJson(record,true)+"\n");
                AssetDatabase.ImportAsset(IslandHeightsPath,ImportAssetOptions.ForceUpdate);
                AssetDatabase.ImportAsset(IslandRecordPath,ImportAssetOptions.ForceUpdate);
                ConfigureIslandTexture(IslandAlbedoPath,true,TextureImporterFormat.Automatic,TextureImporterFormat.Automatic);
                ConfigureIslandTexture(IslandMaskPath,false,TextureImporterFormat.Automatic,TextureImporterFormat.Automatic);
                ConfigureIslandTexture(IslandHeightTexturePath,false,TextureImporterFormat.R16,TextureImporterFormat.RHalf);
                report=FormattableString.Invariant($"island=generated({generated}ms) hash={data.Hash}");
            }
            heights=Load<TextAsset>(IslandHeightsPath);
            var albedoTexture=Load<Texture2D>(IslandAlbedoPath);
            var heightTexture=Load<Texture2D>(IslandHeightTexturePath);
            earth.SetTexture("_IslandAlbedo",albedoTexture);
            earth.SetTexture("_IslandMask",Load<Texture2D>(IslandMaskPath));
            earth.SetTexture("_IslandHeight",heightTexture);
            earth.SetTexture("_IslandDetailAlbedo",Load<Texture2DArray>(IslandTextureFolder+"/IslandDetailAlbedo.png"));
            earth.SetTexture("_IslandDetailSurface",Load<Texture2DArray>(IslandTextureFolder+"/IslandDetailSurface.png"));
            for(int i=0;i<6;i++){
                float[] m=layers.layers[i].meanLinear;
                earth.SetVector("_IslandMean"+i,new Vector4(m[0],m[1],m[2],layers.layers[i].tileMeters));
            }
            earth.SetVector("_IslandOcean",new Vector4(layers.oceanLinear[0],layers.oceanLinear[1],layers.oceanLinear[2],0));
            earth.SetVector("_IslandParams",new Vector4((float)Layout.HalfExtentMeters,(float)Layout.TextureHeightMin,(float)(Layout.TextureHeightMax-Layout.TextureHeightMin),IslandDetailDistance));
            report+=FormattableString.Invariant($" albedoFormat={albedoTexture.graphicsFormat} heightFormat={heightTexture.graphicsFormat}");
            return record.heightsSha256;
        }

        /// <summary>
        /// 島のテクスチャを、範囲外を繰り返さない(Clamp)ミップ付きで取り込みます。高さは無圧縮で、WindowsはR16、WebGL(WebGPU)はRHalfにします。
        /// WebGPUはr16unormを標準では扱えず、R16のままでは地表のシェーダーが補間付きで読むテクスチャが補間できない種類として束ねられ、
        /// パイプライン作成が検証で拒否されました(RHalfは正規化した0〜1の高さを約1/2048の精度で持ちます)。
        /// </summary>
        private static void ConfigureIslandTexture(string path,bool srgb,TextureImporterFormat format,TextureImporterFormat webFormat){
            AssetDatabase.ImportAsset(path,ImportAssetOptions.ForceUpdate);
            var importer=(TextureImporter)AssetImporter.GetAtPath(path);
            importer.textureType=TextureImporterType.Default;
            importer.sRGBTexture=srgb;
            importer.mipmapEnabled=true;
            importer.wrapMode=TextureWrapMode.Clamp;
            importer.filterMode=FilterMode.Trilinear;
            importer.anisoLevel=8;
            importer.alphaSource=TextureImporterAlphaSource.FromInput;
            importer.maxTextureSize=Layout.TextureSize;
            importer.streamingMipmaps=false;
            if(format==TextureImporterFormat.Automatic){
                importer.textureCompression=TextureImporterCompression.CompressedHQ;
            }else{
                importer.textureCompression=TextureImporterCompression.Uncompressed;
                foreach(string platform in new[]{"Standalone","WebGL"}){
                    var settings=importer.GetPlatformTextureSettings(platform);
                    settings.overridden=true;settings.maxTextureSize=Layout.TextureSize;
                    settings.format=format;
                    if(platform=="WebGL"){settings.format=webFormat;}
                    importer.SetPlatformTextureSettings(settings);
                }
            }
            importer.SaveAndReimport();
        }

        /// <summary>焼き込みの入力(近景レイヤーの記録・生成結果・焼き込み規則)の識別子です。</summary>
        private static string TexturesKey(string dataHash){
            string text=File.ReadAllText(IslandLayersPath)+"|"+dataHash+"|bake-v"+EarthToMoonIslandTextureBaker.BakeVersion;
            return Sha256(System.Text.Encoding.UTF8.GetBytes(text));
        }
        private static string Sha256(byte[] bytes){
            using(var sha=SHA256.Create()){
                return BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-","").ToLowerInvariant();
            }
        }
    }
}
