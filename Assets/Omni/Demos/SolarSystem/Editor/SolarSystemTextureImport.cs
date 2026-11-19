using System;
using Omni.SolarSystem.Ephemeris;
using UnityEditor;
using UnityEngine;

namespace Omni.SolarSystem.Editor{
    /// <summary>
    /// SolarSystem の天体テクスチャ（Tools/PrepareSolarSystemTextures.py が書き出す正距円筒図）の取り込み設定を冪等に揃えます。
    /// 経度方向は継ぎ目で連続するので Repeat、緯度方向は極で折り返さないよう Clamp。WebGL（WebGPU 版）は容量のため 2048 に抑えます。
    /// </summary>
    public static class SolarSystemTextureImport{
        public static readonly string Folder=SolarSystemSceneBuilder.Folder+"/Textures";
        public static readonly string RingPath=Folder+"/SaturnRing.png";
        /// <summary>CosmicScale も使う木星・海王星の画像は、デモ共通の場所（Demos/Shared/Planets）に置きます。</summary>
        public const string SharedPlanetsFolder="Assets/Omni/Demos/Shared/Planets/Textures";
        public static string TexturePath(SolarBody body)=>(body==SolarBody.Jupiter||body==SolarBody.Neptune?SharedPlanetsFolder:Folder)+"/"+body+".jpg";

        /// <summary>
        /// Standalone での上限（Unity の最大 16384）。元画像より大きい値は取り込みで拡大しないので、画像の解像度が上限を兼ねます
        /// （2026-10-08 のユーザー指示「テクスチャは最高画質」。解像度の切り替えは品質設定のミップマップ制限で行い、元の画像は落としません）。
        /// </summary>
        public static int StandaloneMaxSize(SolarBody body)=>16384;
        public const int WebGlMaxSize=2048;

        /// <summary>全天体と環の設定を確認し、違っていれば直して再取り込みします。変更した数を返します。</summary>
        public static int Apply(){
            int changed=0;
            foreach(SolarBody body in SolarBodies.All){
                // 地球はデモ共通の資産（Demos/Shared/Earth）を参照するので、取り込み設定には触れません。
                if(body==SolarBody.Earth){continue;}
                if(Configure(TexturePath(body),StandaloneMaxSize(body),Math.Min(WebGlMaxSize,StandaloneMaxSize(body)),false)){changed++;}
            }
            if(Configure(RingPath,4096,4096,true)){changed++;}
            return changed;
        }

        private static bool Configure(string path,int standaloneMax,int webGlMax,bool alpha){
            var importer=AssetImporter.GetAtPath(path) as TextureImporter;
            if(importer==null){throw new InvalidOperationException("SolarSystem のテクスチャがありません（Tools/PrepareSolarSystemTextures.py を実行してください）: "+path);}
            bool dirty=false;
            void Set<T>(T current,T wanted,Action<T> assign){if(!Equals(current,wanted)){assign(wanted);dirty=true;}}
            Set(importer.textureType,TextureImporterType.Default,v=>importer.textureType=v);
            Set(importer.textureShape,TextureImporterShape.Texture2D,v=>importer.textureShape=v);
            Set(importer.sRGBTexture,true,v=>importer.sRGBTexture=v);
            Set(importer.mipmapEnabled,true,v=>importer.mipmapEnabled=v);
            Set(importer.streamingMipmaps,false,v=>importer.streamingMipmaps=v);
            Set(importer.npotScale,TextureImporterNPOTScale.None,v=>importer.npotScale=v);
            Set(importer.alphaSource,alpha?TextureImporterAlphaSource.FromInput:TextureImporterAlphaSource.None,v=>importer.alphaSource=v);
            Set(importer.alphaIsTransparency,alpha,v=>importer.alphaIsTransparency=v);
            Set(importer.wrapModeU,TextureWrapMode.Repeat,v=>importer.wrapModeU=v);
            Set(importer.wrapModeV,TextureWrapMode.Clamp,v=>importer.wrapModeV=v);
            Set(importer.filterMode,FilterMode.Trilinear,v=>importer.filterMode=v);
            Set(importer.anisoLevel,8,v=>importer.anisoLevel=v);
            Set(importer.maxTextureSize,standaloneMax,v=>importer.maxTextureSize=v);
            Set(importer.textureCompression,TextureImporterCompression.CompressedHQ,v=>importer.textureCompression=v);
            foreach((string platform,int max) in new[]{("Standalone",standaloneMax),("WebGL",webGlMax)}){
                TextureImporterPlatformSettings settings=importer.GetPlatformTextureSettings(platform);
                if(!settings.overridden||settings.maxTextureSize!=max||settings.textureCompression!=TextureImporterCompression.CompressedHQ){
                    settings.overridden=true;settings.maxTextureSize=max;settings.textureCompression=TextureImporterCompression.CompressedHQ;
                    settings.format=TextureImporterFormat.Automatic;
                    importer.SetPlatformTextureSettings(settings);dirty=true;
                }
            }
            if(dirty){importer.SaveAndReimport();}
            return dirty;
        }
    }
}
