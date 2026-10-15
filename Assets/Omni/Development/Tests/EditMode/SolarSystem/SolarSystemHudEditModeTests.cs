using System.Linq;
using NUnit.Framework;
using Omni.SolarSystem.Ephemeris;
using UnityEngine;
using UnityEngine.UIElements;

namespace Omni.SolarSystem.Tests{
    /// <summary>
    /// 編集中（Play していない時）の HUD: 静的な UI は組まれ、時刻と状態は固定の表示になり、操作ボタンは無効であること。
    /// Play 中の動き（値の更新・操作）は Tools/Invoke-SolarSystemEditorInput.ps1 と Player の受入で確かめます。
    /// </summary>
    public sealed class SolarSystemHudEditModeTests{
        [Test]
        public void EditModeShowsTheStaticHudWithDisabledControls(){
            var go=new GameObject("SolarSystemHud EditMode");
            var directorGo=new GameObject("SolarSystemDirector EditMode");
            var panel=ScriptableObject.CreateInstance<PanelSettings>();
            try{
                var document=go.AddComponent<UIDocument>();
                document.panelSettings=panel;
                var director=directorGo.AddComponent<SolarSystemDirector>();
                var hud=go.AddComponent<SolarSystemHud>();
                hud.Configure(director);
                // 編集中の OnEnable で Build が走るよう、有効化し直します（Configure の後に組まれる）。
                hud.enabled=false;hud.enabled=true;

                VisualElement root=hud.Root;
                Assert.That(root,Is.Not.Null,"編集中も HUD のルートが組まれる");
                var buttons=root.Query<Button>().ToList();
                Assert.That(buttons.Count,Is.GreaterThan(20),"天体ツリー・下バー・情報パネルのボタンがある");
                Assert.That(buttons.Any(b=>b.text==SolarSystemStrings.BodyName(SolarBody.Earth)),Is.True,"天体ツリーに地球がある");
                Assert.That(buttons.All(b=>!b.enabledSelf),Is.True,"編集中は操作ボタンが無効");
                Assert.That(root.Query<Label>().ToList().Any(l=>l.text==SolarSystemStrings.Get("status.edit")),Is.True,"状態は編集中の固定の文言");
            }finally{
                Object.DestroyImmediate(go);
                Object.DestroyImmediate(directorGo);
                Object.DestroyImmediate(panel);
            }
        }
    }
}
