using System;
using System.IO;
using NUnit.Framework;
using Omni.SolarSystem.Editor;
using UnityEditor;
using UnityEngine.TextCore.Text;

namespace Omni.SolarSystem.Tests{
    /// <summary>HUD のフォント資産へ動的に足した字形が、保存でファイルへ書き込まれない(git の差分にならない)ことを確かめる。</summary>
    public sealed class SolarSystemHudFontSaveGuardTests{
        [Test]public void OnlyTheHudFontIsLeftOutAndOnlyUntilSavingIsAllowed(){
            string font=SolarSystemHudFontBuilder.AssetPath,other="Assets/Omni/Demos/SolarSystem/SolarSystem.unity";
            Assert.That(SolarSystemHudFontSaveGuard.Filter(new[]{other,font},false),Is.EqualTo(new[]{other}));
            Assert.That(SolarSystemHudFontSaveGuard.Filter(new[]{other,font},true),Is.EqualTo(new[]{other,font}));
        }
        [Test]public void DynamicGlyphsAreNotWrittenToTheSavedFont(){
            string path=SolarSystemHudFontBuilder.AssetPath;
            byte[] before=File.ReadAllBytes(path);
            var font=AssetDatabase.LoadAssetAtPath<FontAsset>(path);
            Assert.That(font,Is.Not.Null);
            try{
                // HUD の表示と同じく、使う文字を動的に足す(初期状態に無い字)。
                Assert.That(font.TryAddCharacters("鷲鷹鷺鴎",out string missing),Is.True,missing);
                EditorUtility.SetDirty(font);
                AssetDatabase.SaveAssets();
                AssetDatabase.SaveAssetIfDirty(font);
                Assert.That(File.ReadAllBytes(path),Is.EqualTo(before),"saving must not write the dynamic glyph cache into the committed asset");
            }finally{
                // 失敗しても作業ツリーを汚さない。ファイルを元へ戻し、メモリ上の字形もディスクから読み直して捨てる。
                if(!File.ReadAllBytes(path).AsSpan().SequenceEqual(before))File.WriteAllBytes(path,before);
                AssetDatabase.ImportAsset(path,ImportAssetOptions.ForceUpdate);
            }
        }
    }
}
