using System;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.UIElements;

namespace Omni.PlanetSurface.Tests{
    /// <summary>EarthToMoon HUDが狭いGame Viewでも固定ピクセル寸法とアンカー契約を保つことを検証します。</summary>
    public sealed class EarthToMoonHudLayoutTests{
        [TestCase(true,0f,false)]
        [TestCase(true,1f/30f,true)]
        [TestCase(false,1f/30f,false)]
        public void FixedRateRecorderCapture_PerformanceDiagnosticsAreHiddenOnlyInEditor(bool isEditor,float captureDeltaTime,bool expected){
            Type hud=AppDomain.CurrentDomain.GetAssemblies()
                .Select(assembly=>assembly.GetType("Omni.EarthToMoon.EarthToMoonHud"))
                .FirstOrDefault(type=>type!=null);
            Assert.That(hud,Is.Not.Null,"EarthToMoon HUDのRecorder診断表示契約が必要です。");
            MethodInfo shouldHide=hud.GetMethod("ShouldHidePerformanceDiagnostics",BindingFlags.Static|BindingFlags.Public|BindingFlags.NonPublic);
            Assert.That(shouldHide,Is.Not.Null,"固定fps Recorder中だけ性能診断を隠す判定が必要です。");

            bool actual=(bool)shouldHide.Invoke(null,new object[]{isEditor,captureDeltaTime});

            Assert.That(actual,Is.EqualTo(expected));
        }

        [Test]
        public void FixedFooter_UsesOneLineButtonsAndStretchingSeekBar(){
            Type layout=AppDomain.CurrentDomain.GetAssemblies()
                .Select(assembly=>assembly.GetType("Omni.EarthToMoon.EarthToMoonHudLayout"))
                .FirstOrDefault(type=>type!=null);
            Assert.That(layout,Is.Not.Null,"EarthToMoon HUDの固定レイアウト契約が必要です。");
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

            Assert.That(footer.style.height.value.value,Is.EqualTo(128).Within(0.01));
            Assert.That(footer.style.minHeight.value.value,Is.EqualTo(128).Within(0.01));
            Assert.That(footer.style.maxHeight.value.value,Is.EqualTo(128).Within(0.01));
            Assert.That(footer.style.position.value,Is.EqualTo(Position.Absolute));
            Assert.That(footer.style.bottom.value.value,Is.Zero,"下端を固定して上方向へ配置すること。");
            Assert.That(footer.style.paddingLeft.value.value,Is.EqualTo(42).Within(0.01));
            Assert.That(footer.style.paddingRight.value.value,Is.EqualTo(42).Within(0.01));
            Assert.That(footer.style.overflow.value,Is.EqualTo(Overflow.Hidden));
            Assert.That(row.style.flexWrap.value,Is.EqualTo(Wrap.NoWrap),"狭幅でもボタンを次の行へ送らないこと。");
            Assert.That(first.style.width.value.value,Is.EqualTo(second.style.width.value.value));
            Assert.That(first.style.width.value.value,Is.EqualTo(156).Within(0.01));
            Assert.That(first.style.height.value.value,Is.EqualTo(second.style.height.value.value));
            Assert.That(first.style.height.value.value,Is.EqualTo(34).Within(0.01));
            Assert.That(first.style.flexShrink.value,Is.Zero,"クリック領域を縮小しないこと。");
            Assert.That(first.style.whiteSpace.value,Is.EqualTo(WhiteSpace.NoWrap));
            Assert.That(help.style.whiteSpace.value,Is.EqualTo(WhiteSpace.NoWrap));
            Assert.That(help.style.height.value.value,Is.EqualTo(18).Within(0.01));
            Assert.That(help.style.flexShrink.value,Is.Zero);
            Assert.That(progress.style.width.value.value,Is.EqualTo(100).Within(0.01));
            Assert.That(progress.style.width.value.unit,Is.EqualTo(LengthUnit.Percent),"シークバーはGame View横幅へ追従すること。");
            Assert.That(progress.style.height.value.value,Is.EqualTo(18).Within(0.01));
            Assert.That(progress.style.minHeight.value.value,Is.EqualTo(18).Within(0.01));
            Assert.That(progress.style.maxHeight.value.value,Is.EqualTo(18).Within(0.01));
        }

        [Test]
        public void CaptionAndTopHud_UseFixedAnchorsWithoutTextWrapping(){
            Type layout=AppDomain.CurrentDomain.GetAssemblies()
                .Select(assembly=>assembly.GetType("Omni.EarthToMoon.EarthToMoonHudLayout"))
                .FirstOrDefault(type=>type!=null);
            Assert.That(layout,Is.Not.Null);
            MethodInfo configureCaption=layout.GetMethod("ConfigureCaption",BindingFlags.Static|BindingFlags.Public|BindingFlags.NonPublic);
            MethodInfo configureTopLeft=layout.GetMethod("ConfigureTopLeft",BindingFlags.Static|BindingFlags.Public|BindingFlags.NonPublic);
            MethodInfo configureTopRight=layout.GetMethod("ConfigureTopRight",BindingFlags.Static|BindingFlags.Public|BindingFlags.NonPublic);
            Assert.That(configureCaption,Is.Not.Null);
            Assert.That(configureTopLeft,Is.Not.Null);
            Assert.That(configureTopRight,Is.Not.Null);

            var caption=new Label();var topLeft=new VisualElement();var topRight=new Label();
            configureCaption.Invoke(null,new object[]{caption});
            configureTopLeft.Invoke(null,new object[]{topLeft});
            configureTopRight.Invoke(null,new object[]{topRight,36f});

            Assert.That(caption.style.position.value,Is.EqualTo(Position.Absolute));
            Assert.That(caption.style.left.value.value,Is.EqualTo(160).Within(0.01));
            Assert.That(caption.style.right.value.value,Is.EqualTo(160).Within(0.01));
            Assert.That(caption.style.bottom.value.value,Is.EqualTo(155).Within(0.01),"字幕は固定高のフッターから固定距離だけ上に置くこと。");
            Assert.That(caption.style.whiteSpace.value,Is.EqualTo(WhiteSpace.Normal));
            Assert.That(topLeft.style.left.value.value,Is.EqualTo(42).Within(0.01));
            Assert.That(topLeft.style.top.value.value,Is.EqualTo(30).Within(0.01));
            Assert.That(topLeft.style.whiteSpace.value,Is.EqualTo(WhiteSpace.NoWrap));
            Assert.That(topRight.style.right.value.value,Is.EqualTo(42).Within(0.01));
            Assert.That(topRight.style.top.value.value,Is.EqualTo(36).Within(0.01));
            Assert.That(topRight.style.whiteSpace.value,Is.EqualTo(WhiteSpace.NoWrap));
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
            Assert.That(highDpi,Is.EqualTo(new Vector2(1600,900)),"表示点数とbacking scaleから1x用Render Targetを作ること。");
        }
    }
}
