using UnityEditor;
using UnityEngine;

namespace Omni.CosmicScale.Development{
    /// <summary>
    /// 開発用: CosmicScale の画像のガイド（Assets/Omni/Development/DemoAuthoring/CosmicScale/Guides/*.png）の取り込み設定。
    /// 値は色ではなくデータ（平方根で符号化した密度）なので、sRGB 変換と圧縮をしません。ミップマップは compute shader が
    /// 大まかな明るさ（ぼかした値）を読むのに使います。最大の寸法は 1024（ガイドは 1024×1024。主役の段で画面の画素とほぼ 1 対 1。
    /// DevelopmentDocs/Plans/CosmicNebula3D.md）。
    /// </summary>
    internal sealed class CosmicScaleGuideImport:AssetPostprocessor{
        private void OnPreprocessTexture(){
            if(!this.assetPath.Replace('\\','/').StartsWith("Assets/Omni/Development/DemoAuthoring/CosmicScale/Guides/",System.StringComparison.Ordinal)){return;}
            var importer=(TextureImporter)this.assetImporter;
            importer.textureType=TextureImporterType.Default;
            importer.sRGBTexture=false;
            importer.alphaSource=TextureImporterAlphaSource.FromInput;
            importer.alphaIsTransparency=false;
            importer.textureCompression=TextureImporterCompression.Uncompressed;
            importer.mipmapEnabled=true;
            importer.wrapMode=TextureWrapMode.Clamp;
            importer.filterMode=FilterMode.Trilinear;
            importer.npotScale=TextureImporterNPOTScale.None;
            importer.maxTextureSize=1024;
        }
    }
}
