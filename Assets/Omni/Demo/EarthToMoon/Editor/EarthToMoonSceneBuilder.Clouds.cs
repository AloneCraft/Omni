using System.IO;
using UnityEditor;
using UnityEngine;

namespace Omni.EarthToMoon.Editor{
    public static partial class EarthToMoonSceneBuilder{
        public static readonly string CloudNoisePath=Folder+"/Textures/Clouds/CloudNoise64.asset";

        /// <summary>
        /// 体積雲の3Dノイズ(EarthToMoonCloudNoise)を資産として返します。生成規則の版(資産名)が同じなら既存の資産をそのまま使い、
        /// 違えば作り直します。テクスチャは既存資産へ写さず、消して作り直します(写すとGPU側が古いまま残るため)。
        /// </summary>
        private static Texture3D CloudNoiseTexture(){
            var existing=AssetDatabase.LoadAssetAtPath<Texture3D>(CloudNoisePath);
            if(existing!=null&&existing.name==EarthToMoonCloudNoise.Version){return existing;}
            int size=EarthToMoonCloudNoise.Size;
            var texture=new Texture3D(size,size,size,TextureFormat.RGBA32,false){
                name=EarthToMoonCloudNoise.Version,wrapMode=TextureWrapMode.Repeat,filterMode=FilterMode.Bilinear,anisoLevel=0
            };
            texture.SetPixels32(EarthToMoonCloudNoise.Generate());
            texture.Apply(false,false);
            Directory.CreateDirectory(Path.GetDirectoryName(CloudNoisePath));
            if(existing!=null){AssetDatabase.DeleteAsset(CloudNoisePath);}
            AssetDatabase.CreateAsset(texture,CloudNoisePath);
            return texture;
        }
    }
}
