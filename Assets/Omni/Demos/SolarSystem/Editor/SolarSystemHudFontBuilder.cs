using System;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.TextCore.Text;

namespace Omni.SolarSystem.Editor{
    /// <summary>SolarSystemの日英HUD用フォントを原本OTFから生成し、MaterialとAtlasも永続資産として所有する。</summary>
    public static class SolarSystemHudFontBuilder{
        private const string Folder="Assets/Omni/Demos/SolarSystem/Resources/SolarSystem/";
        public const string AssetPath=Folder+"HudFont.asset";
        public static void Build(){
            var existing=AssetDatabase.LoadAssetAtPath<FontAsset>(AssetPath);
            if(existing!=null){
                if(existing.sourceFontFile==null||existing.material==null){throw new InvalidOperationException("Incomplete SolarSystem HUD font asset");}
                return;
            }
            Font source=AssetDatabase.LoadAssetAtPath<Font>(Folder+"NotoSansCJKjp-Regular.otf");
            if(source==null){throw new InvalidOperationException("Bundled Noto Sans CJK JP source is unavailable");}
            var font=FontAsset.CreateFontAsset(source,90,9,UnityEngine.TextCore.LowLevel.GlyphRenderMode.SDFAA,1024,1024,AtlasPopulationMode.Dynamic,true);
            if(font==null){throw new InvalidOperationException("Cannot create the SolarSystem HUD font");}
            font.name="SolarSystem HUD Noto Sans CJK JP";font.hideFlags=HideFlags.None;
            string warmup=new string(Enumerable.Range(32,95).Select(x=>(char)x).ToArray())+"太陽系を探す 地球 日本語";
            if(!font.TryAddCharacters(warmup,out string missing)){UnityEngine.Object.DestroyImmediate(font);throw new InvalidOperationException("Missing HUD glyphs: "+missing);}
            // 通常の保存では動的な字形を書き込まないよう外している(SolarSystemHudFontSaveGuard)。作るときだけ保存を許す。
            using(SolarSystemHudFontSaveGuard.AllowSave()){
                AssetDatabase.CreateAsset(font,AssetPath);
                font.material.name="SolarSystem HUD Font Material";font.material.hideFlags=HideFlags.None;
                AssetDatabase.AddObjectToAsset(font.material,font);
                foreach(Texture2D texture in font.atlasTextures){
                    if(texture==null){continue;}texture.name="SolarSystem HUD Font Atlas";texture.hideFlags=HideFlags.None;AssetDatabase.AddObjectToAsset(texture,font);
                }
                EditorUtility.SetDirty(font);AssetDatabase.SaveAssetIfDirty(font);
            }
            Debug.Log("SolarSystem HUD dynamic font generated from bundled Noto Sans CJK JP.");
        }
    }
}
