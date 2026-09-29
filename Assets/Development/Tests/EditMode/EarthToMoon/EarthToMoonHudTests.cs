using System.Collections.Generic;
using NUnit.Framework;
using Omni.EarthToMoon.Editor;
using UnityEditor;
using UnityEngine;

namespace Omni.EarthToMoon.Tests{
    /// <summary>
    /// HUD(EarthToMoonHud)がWebGPU版で使う同梱の日本語フォントを検証します。ブラウザにはOSのフォントがないため、
    /// 字幕や見出しの文字がこのフォントにないと表示されません。字幕を変えたらTools/Build-EarthToMoonHudFont.pyでフォントを作り直します。
    /// </summary>
    public sealed class EarthToMoonHudTests{
        [Test]
        public void Configure(){
            {
                //本編と月面の予告の見出し・字幕の全文字が、同梱の日本語フォントにある
                var font=AssetDatabase.LoadAssetAtPath<Font>(EarthToMoonSceneBuilder.HudFontPath);
                Assert.That(font,Is.Not.Null);
                var missing=new SortedSet<char>();
                foreach(string name in new[]{"Journey","LunarGate"}){
                    var definition=AssetDatabase.LoadAssetAtPath<EarthToMoonDefinition>(EarthToMoonSceneBuilder.Folder+"/Configuration/"+name+".asset");
                    Assert.That(definition,Is.Not.Null,name);
                    foreach(EarthToMoonDefinition.Shot shot in definition.Shots){
                        foreach(char character in shot.Title+shot.Caption){
                            if(!char.IsWhiteSpace(character)&&!font.HasCharacter(character)){missing.Add(character);}
                        }
                    }
                }
                Assert.That(missing,Is.Empty,"フォントにない文字: "+string.Concat(missing));
            }
        }
    }
}
