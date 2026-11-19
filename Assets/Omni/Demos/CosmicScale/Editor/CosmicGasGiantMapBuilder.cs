using System.IO;
using UnityEditor;
using UnityEngine;

namespace Omni.CosmicScale.Editor{
    /// <summary>
    /// ガス惑星（木星・海王星）の表面の画像（Windows のビルドが使う NASA の画像）を、資産（<see cref="CosmicGasGiantMapSet"/>）へ結びます。
    /// 画像はデモ共通の場所（Demos/Shared/Planets/Textures）にあり、SolarSystem デモと同じ物を参照します（写しは作りません）。
    /// 画像は Tools/PrepareSolarSystemTextures.py が ExternalData/SolarSystem の原本から作ったもの
    /// （木星は Cassini の円筒図法 PIA07782 3601×1801 から 4096×2048、海王星は NASA の 3D モデル（VTAD）から 1024×512）。
    /// 取り込みの設定（経度は繰り返し、緯度は端、ミップ、高画質の圧縮）は .meta が持ち、SolarSystem の SolarSystemTextureImport が揃えます。
    /// 画像が無い環境では何もせず、ガス惑星は手続きの描き方のままです。
    /// </summary>
    public static class CosmicGasGiantMapBuilder{
        public const string JupiterPath="Assets/Omni/Demos/Shared/Planets/Textures/Jupiter.jpg";
        public const string NeptunePath="Assets/Omni/Demos/Shared/Planets/Textures/Neptune.jpg";
        public static readonly string SetPath=CosmicScaleSceneBuilder.Folder+"/Data/GasGiantMaps.asset";

        /// <summary>資産を用意して返します。画像が無ければ null（手続きだけ）。</summary>
        public static CosmicGasGiantMapSet EnsureAssets(){
            var jupiter=AssetDatabase.LoadAssetAtPath<Texture2D>(JupiterPath);
            var neptune=AssetDatabase.LoadAssetAtPath<Texture2D>(NeptunePath);
            if(jupiter==null||neptune==null){
                Debug.LogWarning("[CosmicScale] デモ共通の木星・海王星の画像（Demos/Shared/Planets/Textures）が無いので、ガス惑星は手続きの描き方のままです。");
                return null;
            }
            var set=AssetDatabase.LoadAssetAtPath<CosmicGasGiantMapSet>(SetPath);
            if(set==null){
                Directory.CreateDirectory(Path.GetDirectoryName(SetPath));
                set=ScriptableObject.CreateInstance<CosmicGasGiantMapSet>();
                AssetDatabase.CreateAsset(set,SetPath);
            }
            if(set.Jupiter!=jupiter||set.Neptune!=neptune){
                set.Jupiter=jupiter;set.Neptune=neptune;
                EditorUtility.SetDirty(set);
                AssetDatabase.SaveAssets();
            }
            return set;
        }
    }
}
