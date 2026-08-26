using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace Omni.Galaxy.Editor{
    /// <summary>
    /// 天体テクスチャの読み込み設定を、動画用の画質に合わせて整えます。
    /// <para>
    /// Unityの既定の最大サイズは2048なので、8Kのテクスチャを置いても実際には
    /// 2048へ縮小されて読み込まれます。天体へ大きく寄るカットでは地表のディテールが
    /// そのまま画の説得力になるため、8192まで引き上げます。
    /// </para>
    /// </summary>
    internal static class GalaxyTextureImportConfigurer{
        [MenuItem("Tools/Omni/Galaxy/Configure Texture Imports")]
        internal static void ConfigureAndSave(){
            int changed=ConfigureAll();
            AssetDatabase.Refresh();
            Debug.Log($"[Galaxy] テクスチャの読み込み設定を更新しました: {changed}件");
        }

        /// <summary>
        /// カタログが参照する全テクスチャの読み込み設定を適用します。
        /// </summary>
        /// <returns>設定を変更したテクスチャの数。</returns>
        internal static int ConfigureAll(){
            var paths=new HashSet<string>();
            for(int i=0;i<GalaxyBodyCatalog.Bodies.Length;i++){
                GalaxyBodyInfo info=GalaxyBodyCatalog.Bodies[i];
                paths.Add(info.AlbedoTexturePath);
                if(!string.IsNullOrEmpty(info.EmissionTexturePath)){
                    paths.Add(info.EmissionTexturePath);
                }
            }

            paths.Add(GalaxyBodyCatalog.StarfieldTexturePath);

            int changed=0;
            foreach(string path in paths){
                if(Configure(path,false)){
                    changed++;
                }
            }

            // 環はアルファで抜くため、アルファを保持したまま読み込む必要があります。
            if(Configure(GalaxyBodyCatalog.SaturnRingTexturePath,true)){
                changed++;
            }

            return changed;
        }

        /// <summary>
        /// テクスチャ1枚の読み込み設定を適用します。
        /// </summary>
        /// <param name="path">アセットパス。</param>
        /// <param name="keepAlpha">アルファチャンネルを保持するか（環のマスク用）。</param>
        /// <returns>設定を変更したならtrue。</returns>
        private static bool Configure(string path,bool keepAlpha){
            var importer=AssetImporter.GetAtPath(path) as TextureImporter;
            if(importer==null){
                return false;
            }

            bool dirty=false;
            if(importer.maxTextureSize!=8192){
                importer.maxTextureSize=8192;
                dirty=true;
            }

            if(importer.textureCompression!=TextureImporterCompression.CompressedHQ){
                importer.textureCompression=TextureImporterCompression.CompressedHQ;
                dirty=true;
            }

            if(!importer.mipmapEnabled){
                importer.mipmapEnabled=true;
                dirty=true;
            }

            if(importer.wrapModeU!=TextureWrapMode.Repeat){
                importer.wrapModeU=TextureWrapMode.Repeat;
                dirty=true;
            }

            // 正距円筒図法のテクスチャは上下端が極になるため、縦方向に繰り返すと
            // 極の周りで反対側の絵が回り込みます。縦はクランプします。
            if(importer.wrapModeV!=TextureWrapMode.Clamp){
                importer.wrapModeV=TextureWrapMode.Clamp;
                dirty=true;
            }

            if(importer.alphaIsTransparency!=keepAlpha){
                importer.alphaIsTransparency=keepAlpha;
                dirty=true;
            }

            if(keepAlpha&&importer.alphaSource!=TextureImporterAlphaSource.FromInput){
                importer.alphaSource=TextureImporterAlphaSource.FromInput;
                dirty=true;
            }

            if(dirty){
                importer.SaveAndReimport();
            }

            return dirty;
        }
    }
}
