using System;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;

namespace Omni.CosmicScale.Tests{
    /// <summary>
    /// CosmicScale 系デモの起動まわりの回帰: 起動引数 cosmic-u の読み取りと、CosmicEvents・CosmicHierarchy の HUD が
    /// 無効 → 有効にし直した後も言語の切り替えを受け取ること。
    /// </summary>
    public sealed class CosmicDemoStartupTests{
        /// <summary>読めない値（NaN・無限大）は既定の開始位置へ。正常値と範囲外の値はそのまま返し、丸めは呼び出し側が行う。</summary>
        [Test]
        public void StartArgumentFallsBackWhenNotFinite(){
            const double fallback=3.5;
            Assert.That(CosmicScaleDirector.ParseStartU(null,fallback),Is.EqualTo(fallback));
            Assert.That(CosmicScaleDirector.ParseStartU("abc",fallback),Is.EqualTo(fallback));
            Assert.That(CosmicScaleDirector.ParseStartU("NaN",fallback),Is.EqualTo(fallback));
            Assert.That(CosmicScaleDirector.ParseStartU("Infinity",fallback),Is.EqualTo(fallback));
            Assert.That(CosmicScaleDirector.ParseStartU("-Infinity",fallback),Is.EqualTo(fallback));
            Assert.That(CosmicScaleDirector.ParseStartU("2.25",fallback),Is.EqualTo(2.25));
            Assert.That(CosmicScaleDirector.ParseStartU("0",fallback),Is.EqualTo(0));
            Assert.That(CosmicScaleDirector.ParseStartU("-4",fallback),Is.EqualTo(-4),"負の値は今までどおり（呼び出し側で u <= 0 として扱う）");
            Assert.That(CosmicScaleDirector.ParseStartU("1e9",fallback),Is.EqualTo(1e9),"上限の丸めは呼び出し側");
        }

        [Test]
        public void EventsHudReceivesLanguageToggleAfterReenable(){
            var directorObject=new GameObject("TestEventsDirector");directorObject.SetActive(false);
            var hudObject=new GameObject("TestEventsHud");hudObject.SetActive(false);
            CosmicLanguage saved=CosmicStrings.Language;
            try{
                var director=directorObject.AddComponent<CosmicEventsDirector>();
                var hud=hudObject.AddComponent<CosmicEventsHud>();
                hud.Configure(director);
                AssertToggleSurvivesReenable(director,hud,hudObject);
            }finally{CosmicStrings.Language=saved;UnityEngine.Object.DestroyImmediate(hudObject);UnityEngine.Object.DestroyImmediate(directorObject);}
        }

        [Test]
        public void HierarchyHudReceivesLanguageToggleAfterReenable(){
            var directorObject=new GameObject("TestHierarchyDirector");directorObject.SetActive(false);
            var hudObject=new GameObject("TestHierarchyHud");hudObject.SetActive(false);
            CosmicLanguage saved=CosmicStrings.Language;
            try{
                var director=directorObject.AddComponent<CosmicHierarchyDirector>();
                var hud=hudObject.AddComponent<CosmicHierarchyHud>();
                hud.Configure(director);
                AssertToggleSurvivesReenable(director,hud,hudObject);
            }finally{CosmicStrings.Language=saved;UnityEngine.Object.DestroyImmediate(hudObject);UnityEngine.Object.DestroyImmediate(directorObject);}
        }

        /// <summary>有効にしただけ、Start の後、無効→有効の後のいずれでも、1 回の通知で言語がちょうど 1 回切り替わる（二重購読しない）。</summary>
        private static void AssertToggleSurvivesReenable(MonoBehaviour director,MonoBehaviour hud,GameObject hudObject){
            // 日本語から始める（日本語の字形が無い環境では、英語から日本語への切り替えが断られるため）。
            CosmicStrings.Language=CosmicLanguage.Japanese;
            hudObject.SetActive(true);
            Raise(director);
            Assert.That(CosmicStrings.Language,Is.EqualTo(CosmicLanguage.English),"有効にした直後");
            // 初回の Start（Play・Scene 読み込み時に 1 回だけ呼ばれる）を再現する。
            hud.GetType().GetMethod("Start",BindingFlags.Instance|BindingFlags.NonPublic).Invoke(hud,null);
            CosmicStrings.Language=CosmicLanguage.Japanese;
            Raise(director);
            Assert.That(CosmicStrings.Language,Is.EqualTo(CosmicLanguage.English),"Start の後（二重に購読して 2 回切り替わらない）");
            // Domain Reload・コンポーネントの無効 → 有効のとき、Start は再び呼ばれない。
            hudObject.SetActive(false);hudObject.SetActive(true);
            CosmicStrings.Language=CosmicLanguage.Japanese;
            Raise(director);
            Assert.That(CosmicStrings.Language,Is.EqualTo(CosmicLanguage.English),"無効 → 有効の後");
        }

        private static void Raise(MonoBehaviour director){
            FieldInfo field=director.GetType().GetField("LanguageToggleRequested",BindingFlags.Instance|BindingFlags.NonPublic);
            Assert.That(field,Is.Not.Null,"イベントの実体");
            ((Action)field.GetValue(director))?.Invoke();
        }
    }
}
