using System;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.UIElements;

namespace Omni.PlanetSurface.Tests{
    /// <summary>EarthToMoonの下部操作HUDが狭いGame Viewでも操作領域を失わないことを検証します。</summary>
    public sealed class EarthToMoonHudLayoutTests{
        [Test]
        public void CompactFooter_UsesEqualFixedButtonsAndStretchingSeekBar(){
            Type layout=AppDomain.CurrentDomain.GetAssemblies()
                .Select(assembly=>assembly.GetType("Omni.EarthToMoon.EarthToMoonHudLayout"))
                .FirstOrDefault(type=>type!=null);
            Assert.That(layout,Is.Not.Null,"EarthToMoon HUDのレスポンシブレイアウト契約が必要です。");
            MethodInfo configureFooter=layout.GetMethod("ConfigureFooter",BindingFlags.Static|BindingFlags.Public|BindingFlags.NonPublic);
            MethodInfo configureButton=layout.GetMethod("ConfigureButton",BindingFlags.Static|BindingFlags.Public|BindingFlags.NonPublic);
            MethodInfo configureProgress=layout.GetMethod("ConfigureProgress",BindingFlags.Static|BindingFlags.Public|BindingFlags.NonPublic);
            Assert.That(configureFooter,Is.Not.Null);
            Assert.That(configureButton,Is.Not.Null);
            Assert.That(configureProgress,Is.Not.Null);

            var footer=new VisualElement();var row=new VisualElement();var help=new Label();var progress=new VisualElement();
            var first=new Button();var second=new Button();
            configureFooter.Invoke(null,new object[]{footer,row,help});
            configureProgress.Invoke(null,new object[]{progress});
            configureButton.Invoke(null,new object[]{first});configureButton.Invoke(null,new object[]{second});

            Assert.That(footer.style.height.keyword,Is.EqualTo(StyleKeyword.Auto),
                "ボタンが複数行になったとき下部パネルも内容に追従すること。");
            Assert.That(footer.style.minHeight.value.value,Is.EqualTo(128).Within(0.01));
            Assert.That(footer.style.position.value,Is.EqualTo(Position.Absolute));
            Assert.That(footer.style.bottom.value.value,Is.Zero,"高さ不足では下端を維持して上方向へ伸びること。");
            Assert.That(row.style.flexWrap.value,Is.EqualTo(Wrap.Wrap),
                "狭幅ではボタンを画面外へ出さず次の行へ送ること。");
            Assert.That(first.style.width.value.value,Is.EqualTo(second.style.width.value.value));
            Assert.That(first.style.width.value.value,Is.EqualTo(156).Within(0.01));
            Assert.That(first.style.height.value.value,Is.EqualTo(second.style.height.value.value));
            Assert.That(first.style.flexShrink.value,Is.Zero,
                "ラベルとクリック領域が操作不能な幅まで潰れないこと。");
            Assert.That(progress.style.width.value.value,Is.EqualTo(100).Within(0.01));
            Assert.That(progress.style.width.value.unit,Is.EqualTo(LengthUnit.Percent),
                "シークバーはGame View横幅へ追従すること。");
        }

        [Test]
        public void InteractiveGameView_UsesWindowResolutionWithoutDownscaling(){
            Type layout=AppDomain.CurrentDomain.GetAssemblies()
                .Select(assembly=>assembly.GetType("Omni.EarthToMoon.Editor.EarthToMoonGameViewLayout"))
                .FirstOrDefault(type=>type!=null);
            Assert.That(layout,Is.Not.Null,"Game Viewの実ペイン解像度を使うEditor契約が必要です。");
            MethodInfo calculate=layout.GetMethod("CalculateWindowTarget",BindingFlags.Static|BindingFlags.Public|BindingFlags.NonPublic);
            Assert.That(calculate,Is.Not.Null);

            var narrow=(Vector2)calculate.Invoke(null,new object[]{new Vector2(1207,650),1f});
            var wide=(Vector2)calculate.Invoke(null,new object[]{new Vector2(1600,900),1f});
            Assert.That(narrow,Is.EqualTo(new Vector2(1207,650)));
            Assert.That(wide,Is.EqualTo(new Vector2(1600,900)));
            var highDpi=(Vector2)calculate.Invoke(null,new object[]{new Vector2(800,450),2f});
            Assert.That(highDpi,Is.EqualTo(new Vector2(1600,900)),
                "表示点数とbacking scaleから1x用Render Targetを作ること。");
        }
    }
}
