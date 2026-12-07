using System;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace Omni.Asteria.Editor{
    /// <summary>
    /// Blender 製の都市キット（Assets/Developer/Prototypes/Asteria/Kit）の取り込み設定。マスターは 1 組で、ティアの違いは取り込み設定（テクスチャの最大サイズ）と
    /// 採用範囲（AsteriaKitTierScope）で作る。FBX は材質を持ち込まず（材質はカタログの 1 つだけ）、読み書き不可・メッシュ圧縮なし。
    /// テクスチャは名前の末尾で種類を決める（_Normal・_ORM（R = AO、G = 粗さ、B = 金属度）・_Emission）。
    /// </summary>
    public sealed class AsteriaKitImport:AssetPostprocessor{
        public const string Folder="Assets/Developer/Prototypes/Asteria/Kit";
        public const string TexturesFolder=Folder+"/Textures";
        public const string ModelsFolder=Folder+"/Models";
        /// <summary>マスターのテクスチャの大きさ（px）。kit.json の sheet.resolution と一致する。</summary>
        public const int MasterTextureSize=4096;

        /// <summary>取り込み時に使うテクスチャの最大サイズ。Editor の既定はマスター（4096）で、ビルドの間だけティアの値になる（AsteriaKitTierScope）。</summary>
        public static int TextureMaxSize{get;set;}=MasterTextureSize;

        private static bool InKit(string path)=>path.StartsWith(Folder+"/",StringComparison.Ordinal);

        public override uint GetVersion()=>4;

        /// <summary>instance の型の FBX（kit.json の placement = instance。ファイル名の頭で判定する）。</summary>
        public static bool IsInstanceFile(string path){
            string name=Path.GetFileName(path);
            return name.StartsWith("RingBay_",StringComparison.Ordinal)||name.StartsWith("Spire_",StringComparison.Ordinal)||name.StartsWith("SubSpire_",StringComparison.Ordinal);
        }

        private void OnPreprocessModel(){
            if(!InKit(this.assetPath)){return;}
            var importer=(ModelImporter)this.assetImporter;
            importer.materialImportMode=ModelImporterMaterialImportMode.None;
            importer.importAnimation=false;
            importer.importCameras=false;
            importer.importLights=false;
            importer.importBlendShapes=false;
            // instance の型（リング・スパイア・副塔）は実行時に拡大して焼くので読み書き可能。建物（facade）は FBX をビルドに入れない。
            importer.isReadable=IsInstanceFile(this.assetPath);
            importer.meshCompression=ModelImporterMeshCompression.Off;
            importer.optimizeMeshPolygons=true;
            importer.optimizeMeshVertices=true;
            importer.generateSecondaryUV=false;
            importer.importNormals=ModelImporterNormals.Import;
            importer.importTangents=ModelImporterTangents.CalculateMikk;
            importer.useFileScale=true;
        }

        private void OnPreprocessTexture(){
            if(!InKit(this.assetPath)){return;}
            var importer=(TextureImporter)this.assetImporter;
            string name=Path.GetFileNameWithoutExtension(this.assetPath);
            Debug.Log("[AsteriaImportProbe] preprocess pid="+System.Diagnostics.Process.GetCurrentProcess().Id+" worker="+AssetDatabase.IsAssetImportWorkerProcess()+" path="+this.assetPath+" static="+TextureMaxSize+" before="+importer.maxTextureSize);
            importer.maxTextureSize=TextureMaxSize;
            Debug.Log("[AsteriaImportProbe] preprocess-assigned pid="+System.Diagnostics.Process.GetCurrentProcess().Id+" path="+this.assetPath+" after="+importer.maxTextureSize);
            importer.wrapMode=TextureWrapMode.Repeat;
            importer.filterMode=FilterMode.Bilinear;
            importer.anisoLevel=4;
            importer.mipmapEnabled=true;
            importer.streamingMipmaps=false;
            importer.crunchedCompression=false;
            importer.isReadable=false;
            if(name.EndsWith("_Normal",StringComparison.Ordinal)){importer.textureType=TextureImporterType.NormalMap;}
            else{importer.textureType=TextureImporterType.Default;}
            importer.sRGBTexture=!(name.EndsWith("_Normal",StringComparison.Ordinal)||name.EndsWith("_ORM",StringComparison.Ordinal));
        }
    }
}
