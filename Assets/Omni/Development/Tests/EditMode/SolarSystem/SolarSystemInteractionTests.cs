using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using NUnit.Framework;
using Omni.SolarSystem.Ephemeris;
using UnityEngine;
using UnityEngine.UIElements;
using UnityEngine.InputSystem;
using L=Omni.Logical;
using Q=UnityEngine.Quaternion;
using V=UnityEngine.Vector3;

namespace Omni.SolarSystem.Tests{
    /// <summary>録画UIの復帰入力を試験用デバイスで検証する。実OS入力の受入ではない。</summary>
    public sealed class SolarTourRecordingInputTests:InputTestFixture{
        private GameObject owner;
        private SolarSystemHud hud;
        private Keyboard keyboard;
        private Mouse mouse;
        private static readonly System.Reflection.BindingFlags Flags=System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic;
        private void SetState(string name,bool value)=>typeof(SolarSystemHud).GetField(name,Flags).SetValue(this.hud,value);
        private bool State(string name)=>(bool)typeof(SolarSystemHud).GetField(name,Flags).GetValue(this.hud);
        private bool Read()=>(bool)typeof(SolarSystemHud).GetMethod("HandleMenuInput",Flags).Invoke(this.hud,null);

        public override void Setup(){
            base.Setup();this.keyboard=InputSystem.AddDevice<Keyboard>();this.mouse=InputSystem.AddDevice<Mouse>();
            this.owner=new GameObject("Tour recording input test");
            var director=this.owner.AddComponent<SolarSystemDirector>();this.hud=this.owner.AddComponent<SolarSystemHud>();this.hud.Configure(director);
            this.SetState("m_TourRecordingHidden",true);this.SetState("m_TourInputReleaseGate",true);
        }
        public override void TearDown(){UnityEngine.Object.DestroyImmediate(this.owner);base.TearDown();}

        [TestCase(true)] [TestCase(false)]
        public void WakeInputIsConsumedUntilRelease(bool useKeyboard){
            var button=useKeyboard?(UnityEngine.InputSystem.Controls.ButtonControl)this.keyboard.wKey:this.mouse.leftButton;
            this.Press(button);Assert.That(this.Read(),Is.True);Assert.That(this.State("m_TourRecordingHidden"),Is.True,"開始時の押下では復帰しない");
            this.Release(button);Assert.That(this.Read(),Is.True);
            this.Set(this.mouse.delta,new Vector2(15,4));Assert.That(this.Read(),Is.True);Assert.That(this.State("m_TourRecordingHidden"),Is.True,"マウス移動だけでは復帰しない");
            this.Press(button);Assert.That(this.Read(),Is.True);Assert.That(this.State("m_TourRecordingHidden"),Is.False);
            InputSystem.Update();Assert.That(this.Read(),Is.True,"押し続けている間は遮断する");
            this.Release(button);Assert.That(this.Read(),Is.True,"解放フレームも遮断する");
            InputSystem.Update();Assert.That(this.Read(),Is.False,"次の入力から通常操作へ戻る");
        }
    }
    /// <summary>
    /// 操作と表示の純粋な部分の検査: 文言表（日英）の完全性、フォントの選択、クリックでの天体の選択（Hit/Miss/Unavailable）、
    /// 周回・ズーム、天体の物理量（既知値）。画面と実入力は Tools/Invoke-SolarSystemEditorInput.ps1 で確かめます。
    /// </summary>
    public sealed class SolarSystemInteractionTests{
        [TestCase("0",true)] [TestCase("off",true)] [TestCase("false",true)] [TestCase("1",false)]
        public void MusicDisableArgumentControlsOptOut(string value,bool disabled){
            Assert.That(SolarSystemMusic.IsDisabledByArguments(new[]{"solar-music="+value},""),Is.EqualTo(disabled));
            Assert.That(SolarSystemMusic.IsDisabledByArguments(Array.Empty<string>(),"https://example.invalid/?solar-music="+value),Is.EqualTo(disabled));
        }
        /// <summary>専用の一時panelで日英・3解像度を描画する。実OS入力の受入とは区別する。</summary>
        [UnityEngine.TestTools.UnityTest]
        public System.Collections.IEnumerator CompactHudKeepsMenuAndTimeBarInsideViewport(){
            SolarLanguage previous=SolarSystemStrings.Language;
            string output=Path.GetFullPath("Temp/SolarHudAcceptance");Directory.CreateDirectory(output);
            foreach(var language in new[]{SolarLanguage.English,SolarLanguage.Japanese})foreach(var size in new[]{new Vector2Int(1280,720),new Vector2Int(1920,1080),new Vector2Int(2560,1440)}){
                GameObject host=null;UnityEngine.UIElements.PanelSettings panel=null;RenderTexture target=null;
                try{
                    target=new RenderTexture(size.x,size.y,0,RenderTextureFormat.ARGB32);target.Create();
                    var source=UnityEditor.AssetDatabase.LoadAssetAtPath<UnityEngine.UIElements.PanelSettings>("Assets/Omni/Demos/SolarSystem/UI/SolarSystemPanel.asset");
                    panel=UnityEngine.Object.Instantiate(source);panel.targetTexture=target;
                    host=new GameObject("Solar HUD isolated acceptance"){hideFlags=HideFlags.HideAndDontSave};
                    var document=host.AddComponent<UnityEngine.UIElements.PanelRenderer>();document.panelSettings=panel; UnityEngine.UIElements.VisualElement panelRoot=null;document.RegisterUIReloadCallback((renderer,root,version)=>panelRoot=root);
                    double attachDeadline=UnityEditor.EditorApplication.timeSinceStartup+5;
                    while((panelRoot==null||panelRoot.panel==null)&&UnityEditor.EditorApplication.timeSinceStartup<attachDeadline){SolarSystemHudEditModeTests.UpdateRuntimePanels();UnityEditor.EditorApplication.QueuePlayerLoopUpdate();yield return null;}
                    Assert.That(panelRoot.panel,Is.Not.Null,"一時PanelRendererがpanelへ接続されること");
                    // EditModeではGame ViewのScreen寸法へ依存せず、検証対象のviewportを明示する。
                    panelRoot.style.width=size.x;panelRoot.style.height=size.y;
                    var director=host.AddComponent<SolarSystemDirector>();var hud=host.AddComponent<SolarSystemHud>();hud.Configure(director);hud.SetLanguage(language);
                    var catalog=host.AddComponent<Omni.SolarSystem.Exploration.Ui.SolarCatalogRuntimeHost>();
                    catalog.Configure(UnityEditor.AssetDatabase.LoadAssetAtPath<TextAsset>("Assets/Omni/Demos/SolarSystem/Data/MinorBodies.bytes"),director);
                    Assert.That(catalog.Session.Select(Omni.SolarSystem.Exploration.SolarExplorationCatalog.IdOf(SolarBody.Earth)),Is.True);
                    double deadline=UnityEditor.EditorApplication.timeSinceStartup+5;
                    while(UnityEditor.EditorApplication.timeSinceStartup<deadline){
                        SolarSystemHudEditModeTests.UpdateRuntimePanels();UnityEditor.EditorApplication.QueuePlayerLoopUpdate();UnityEditorInternal.InternalEditorUtility.RepaintAllViews();yield return null;
                        var bounds=hud.Root?.Q("solar-time-bar")?.worldBound??default;
                        var listBounds=catalog.Root.Q<TreeView>("catalog-results")?.worldBound??default;
                        var catalogBounds=catalog.Root.worldBound;
                        if(float.IsFinite(bounds.yMax)&&bounds.height>0&&float.IsFinite(listBounds.yMax)&&listBounds.width>0&&listBounds.height>0&&float.IsFinite(catalogBounds.yMax)&&catalogBounds.height>0)break;
                    }
                    var root=hud.Root;Assert.That(root,Is.Not.Null);
                    var list=catalog.Root.Q<TreeView>("catalog-results");
                    Assert.That(root.Q<ScrollView>("catalog-details"),Is.Null);
                    Assert.That(float.IsFinite(list.worldBound.yMax)&&float.IsFinite(catalog.Root.worldBound.yMax),Is.True,"レイアウトが期限内に確定すること: list="+list.worldBound+" catalog="+catalog.Root.worldBound);
                    Assert.That(list.worldBound.xMax,Is.LessThanOrEqualTo(catalog.Root.worldBound.xMax));
                    // 一覧の下には状態表示（catalog-status）が 2 行分の固定の高さで常にある（2026-11-16、クリックした行がずれないため）。
                    // 一覧は状態表示のすぐ上まで伸び、状態表示はパネルの下端にある。
                    var status=catalog.Root.Q<Label>("catalog-status");Assert.That(status,Is.Not.Null);
                    string where=" list="+list.worldBound+" status="+status.worldBound+" catalog="+catalog.Root.worldBound+" size="+size+" language="+language;
                    Assert.That(status.worldBound.yMin-list.worldBound.yMax,Is.InRange(-0.5f,16f),"天体一覧は状態表示のすぐ上まで伸びる"+where);
                    Assert.That(catalog.Root.worldBound.yMax-status.worldBound.yMax,Is.InRange(-0.5f,40f),"状態表示はパネルの下端にある"+where);
                    catalog.Session.SetQuery("Earth");
                    for(int i=0;i<5;i++){SolarSystemHudEditModeTests.UpdateRuntimePanels();UnityEditor.EditorApplication.QueuePlayerLoopUpdate();UnityEditorInternal.InternalEditorUtility.RepaintAllViews();yield return null;}
                    Assert.That(((ScrollView)catalog.Root).verticalScroller.resolvedStyle.display,Is.EqualTo(DisplayStyle.None),"検索件数の表示でも外側に余分なスクロールバーを出さない");
                    catalog.Session.SetQuery(string.Empty);
                    var overlay=root.Q("solar-menu-overlay");var labels=root.Q("solar-body-labels");
                    Assert.That(overlay.style.display.value,Is.EqualTo(UnityEngine.UIElements.DisplayStyle.None));
                    Assert.That(labels.style.display.value,Is.EqualTo(UnityEngine.UIElements.DisplayStyle.None),"Director未起動のラベルは表示しない");
                    Assert.That(root.Q<UnityEngine.UIElements.Label>("solar-brand").text,Is.EqualTo("OMNI/SOLAR SYSTEM"));
                    var bar=root.Q("solar-time-bar").worldBound;
                    Assert.That(float.IsFinite(bar.x),Is.True);Assert.That(bar.xMin,Is.GreaterThanOrEqualTo(0));Assert.That(bar.xMax,Is.LessThanOrEqualTo(size.x+1));
                    Action<string> capture=suffix=>{
                        var pixels=new Texture2D(size.x,size.y,TextureFormat.RGBA32,false);var active=RenderTexture.active;
                        try{RenderTexture.active=target;pixels.ReadPixels(new Rect(0,0,size.x,size.y),0,0);pixels.Apply();File.WriteAllBytes(Path.Combine(output,language+"-"+size.x+"-"+suffix+".png"),pixels.EncodeToPNG());}
                        finally{RenderTexture.active=active;UnityEngine.Object.DestroyImmediate(pixels);}
                    };
                    capture("closed");
                    Assert.That(bar.yMax,Is.EqualTo(size.y-12).Within(1),"root="+root.worldBound+" layout="+root.layout+" bar="+bar+" layout="+root.Q("solar-time-bar").layout+" parent="+root.Q("solar-time-bar").parent.worldBound);
                    var button=root.Q<UnityEngine.UIElements.Button>("solar-menu-button");
                    var latePanel=new Button{text="late mounted control"};latePanel.style.position=Position.Absolute;latePanel.style.left=50;latePanel.style.top=100;latePanel.style.width=120;latePanel.style.height=44;hud.CatalogMountRoot.Add(latePanel);
                    button.Focus();yield return null;
                    using(var submit=UnityEngine.UIElements.NavigationSubmitEvent.GetPooled(EventModifiers.None))button.SendEvent(submit);
                    for(int i=0;i<5;i++){SolarSystemHudEditModeTests.UpdateRuntimePanels();UnityEditor.EditorApplication.QueuePlayerLoopUpdate();yield return null;}
                    Assert.That(overlay.style.display.value,Is.EqualTo(UnityEngine.UIElements.DisplayStyle.Flex));
                    Assert.That(root.panel.Pick(latePanel.worldBound.center),Is.SameAs(overlay),"後からmountされたUIもメニュー背景で覆う");
                    var menu=root.Q("solar-menu").worldBound;Assert.That(float.IsFinite(menu.x),Is.True);Assert.That(menu.xMin,Is.GreaterThanOrEqualTo(0));Assert.That(menu.xMax,Is.LessThanOrEqualTo(size.x));Assert.That(menu.yMax,Is.LessThanOrEqualTo(size.y));
                    Assert.That(root.Q<UnityEngine.UIElements.DropdownField>("solar-language"),Is.Not.Null);Assert.That(root.Q("solar-guide"),Is.Not.Null);Assert.That(root.Q("solar-about"),Is.Not.Null);
                    capture("open");
                    var controlsButton=root.Q<Button>("solar-controls-button");controlsButton.Focus();yield return null;
                    using(var submit=NavigationSubmitEvent.GetPooled(EventModifiers.None))controlsButton.SendEvent(submit);
                    Assert.That(root.Q("solar-guide").style.display.value,Is.EqualTo(DisplayStyle.Flex));
                    var aboutButton=root.Q<Button>("solar-about-button");aboutButton.Focus();yield return null;
                    using(var submit=NavigationSubmitEvent.GetPooled(EventModifiers.None))aboutButton.SendEvent(submit);
                    Assert.That(root.Q("solar-about").style.display.value,Is.EqualTo(DisplayStyle.Flex));
                    using(var cancel=NavigationCancelEvent.GetPooled(EventModifiers.None))button.SendEvent(cancel);
                    Assert.That(overlay.style.display.value,Is.EqualTo(UnityEngine.UIElements.DisplayStyle.None));
                }finally{
                    if(host!=null)UnityEngine.Object.DestroyImmediate(host);if(panel!=null)UnityEngine.Object.DestroyImmediate(panel);
                    if(target!=null){target.Release();UnityEngine.Object.DestroyImmediate(target);}SolarSystemStrings.Language=previous;
                }
            }
        }
        private static readonly string[] HudSources={
            "Assets/Omni/Demos/SolarSystem/Runtime/Presentation/SolarSystemHud.cs",
        };

        // ---- 文言表 ----

        [Test]
        public void EveryStringHasBothLanguagesWithMatchingPlaceholders(){
            Assert.That(SolarSystemStrings.Ids.Count,Is.GreaterThan(80));
            foreach(string id in SolarSystemStrings.Ids){
                string en=SolarSystemStrings.English(id),ja=SolarSystemStrings.Japanese(id);
                Assert.That(en,Is.Not.Empty,id);Assert.That(ja,Is.Not.Empty,id);
                Assert.That(Placeholders(en),Is.EqualTo(Placeholders(ja)),"{n} の並びが日英で一致すること: "+id);
            }
        }

        private static string Placeholders(string text)=>string.Join(",",Regex.Matches(text,@"\{(\d+)\}").Cast<Match>().Select(m=>m.Groups[1].Value).OrderBy(v=>v));

        [Test]
        public void EveryBodyHasANameInBothLanguages(){
            foreach(SolarBody body in SolarBodies.All){
                Assert.That(SolarSystemStrings.Contains("body."+body),Is.True,body.ToString());
                Assert.That(SolarSystemStrings.Japanese("body."+body),Is.Not.EqualTo(SolarSystemStrings.English("body."+body)),body.ToString());
            }
        }

        /// <summary>HUD のソースが参照する文言 ID（Get/Format/BodyName の引数）がすべて表にあること、画面へ出す文字列が表の外に無いこと。</summary>
        [Test]
        public void HudOnlyUsesIdsFromTheStringTable(){
            foreach(string path in HudSources){
                string text=File.ReadAllText(path);
                foreach(Match match in Regex.Matches(text,@"SolarSystemStrings\.(?:Get|Format|Contains)\(""([^""]+)""")){
                    Assert.That(SolarSystemStrings.Contains(match.Groups[1].Value),Is.True,path+" の未登録の文言 ID: "+match.Groups[1].Value);
                }
                // Text("...")・AddButton(..., "...") に直書きの英語を渡していないこと（表を通す）。ブランド行と記号だけの文字列は除く。
                foreach(Match match in Regex.Matches(text,@"Text\(""([^""]*)""")){
                    string literal=match.Groups[1].Value;
                    if(literal.Length==0||literal.StartsWith("O M N I",StringComparison.Ordinal)){continue;}
                    Assert.Fail(path+" に表を通さない文字列があります: "+literal);
                }
            }
        }

        [Test]
        public void LanguageResolutionFollowsArgumentThenSystemAndFailsClosedWithoutAJapaneseFont(){
            Assert.That(SolarSystemStrings.Resolve(null,true,true),Is.EqualTo(SolarLanguage.Japanese));
            Assert.That(SolarSystemStrings.Resolve(null,false,true),Is.EqualTo(SolarLanguage.English));
            Assert.That(SolarSystemStrings.Resolve("en",true,true),Is.EqualTo(SolarLanguage.English));
            Assert.That(SolarSystemStrings.Resolve("ja",false,true),Is.EqualTo(SolarLanguage.Japanese));
            Assert.That(SolarSystemStrings.Resolve("ja",false,false),Is.EqualTo(SolarLanguage.English),"日本語のフォントが無ければ豆腐を出さず英語にする");
            Assert.That(SolarSystemStrings.Resolve(null,true,false),Is.EqualTo(SolarLanguage.English));
            SolarLanguage previous=SolarSystemStrings.Language;
            try{
                SolarSystemStrings.Language=SolarLanguage.Japanese;
                Assert.That(SolarSystemStrings.BodyName(SolarBody.Earth),Is.EqualTo("地球"));
                Assert.That(SolarSystemStrings.Format("time.scale","X"),Is.EqualTo("時間  X"));
                SolarSystemStrings.Language=SolarLanguage.English;
                Assert.That(SolarSystemStrings.BodyName(SolarBody.Earth),Is.EqualTo("Earth"));
            }finally{SolarSystemStrings.Language=previous;}
            Assert.Throws<ArgumentException>(()=>SolarSystemStrings.Get("no.such.id"));
        }

        [Test]
        public void JapaneseFontChoiceFollowsThePriorityList(){
            Assert.That(SolarSystemFonts.ChooseJapanese(new[]{"Arial","Meiryo","Yu Gothic"}),Is.EqualTo("Yu Gothic"));
            Assert.That(SolarSystemFonts.ChooseJapanese(new[]{"yu gothic ui","Meiryo"}),Is.EqualTo("Yu Gothic UI"),"大文字小文字を区別しない");
            Assert.That(SolarSystemFonts.ChooseJapanese(new[]{"Hiragino Sans"}),Is.EqualTo("Hiragino Sans"));
            Assert.That(SolarSystemFonts.ChooseJapanese(new[]{"Noto Sans CJK JP","DejaVu Sans"}),Is.EqualTo("Noto Sans CJK JP"));
            Assert.That(SolarSystemFonts.ChooseJapanese(new[]{"Arial","DejaVu Sans"}),Is.Null);
            Assert.That(SolarSystemFonts.ChooseJapanese(new string[0]),Is.Null);
            Assert.That(SolarSystemFonts.ChooseJapanese(null),Is.Null);
        }

        // ---- クリックでの選択 ----

        private static SolarSystemLabelPlacement[] Placements(params (SolarBody body,float x,float y,float radius,double distance,bool visible)[] items){
            var placements=new SolarSystemLabelPlacement[SolarBodies.Count];
            foreach(var item in items){placements[(int)item.body]=new SolarSystemLabelPlacement{X=item.x,Y=item.y,RadiusPixels=item.radius,Distance=item.distance,Visible=item.visible};}
            return placements;
        }

        [Test]
        public void PickChoosesTheNearestBodyUnderThePointerAndKeepsAMinimumRadius(){
            var placements=Placements(
                (SolarBody.Earth,500,400,300,1e7,true),
                (SolarBody.Moon,520,420,2,3e6,true),       // 地球の円板の手前に小さな月
                (SolarBody.Mars,900,300,3,1e11,true),
                (SolarBody.Venus,100,100,50,5e10,false));  // 見えない（隠れている）天体は選ばない
            Assert.That(SolarSystemPicking.Pick(placements,515,415).Body,Is.EqualTo(SolarBody.Moon),"重なるときは手前（カメラに近い）を優先");
            Assert.That(SolarSystemPicking.Pick(placements,300,400).Body,Is.EqualTo(SolarBody.Earth));
            SolarPickResult mars=SolarSystemPicking.Pick(placements,900+12,300);
            Assert.That(mars.Kind,Is.EqualTo(SolarPickKind.Hit));Assert.That(mars.Body,Is.EqualTo(SolarBody.Mars),"半径 3px の天体も最小 14px の円板で選べる");
            Assert.That(SolarSystemPicking.Pick(placements,900+20,300).Kind,Is.EqualTo(SolarPickKind.Miss));
            Assert.That(SolarSystemPicking.Pick(placements,100,100).Kind,Is.EqualTo(SolarPickKind.Miss),"隠れた天体は空クリック");
        }

        [Test]
        public void PickDistinguishesHitMissAndUnavailable(){
            var bodies=new FixedBodies();
            L.Vector3 camera=SolarSystemMath.Vector(0,0,0);
            Q rotation=Q.LookRotation(V.forward,V.up);
            bodies.Set(SolarBody.Mars,SolarSystemMath.Vector(0,0,1e8),3.39e6);
            SolarPickResult hit=SolarSystemPicking.Pick(camera,rotation,50,1920,1080,bodies,960,540,false);
            Assert.That(hit.Kind,Is.EqualTo(SolarPickKind.Hit));Assert.That(hit.Body,Is.EqualTo(SolarBody.Mars));
            Assert.That(SolarSystemPicking.Pick(camera,rotation,50,1920,1080,bodies,200,200,false).Kind,Is.EqualTo(SolarPickKind.Miss));
            Assert.That(SolarSystemPicking.Pick(camera,rotation,50,1920,1080,bodies,960,540,true).Kind,Is.EqualTo(SolarPickKind.Unavailable),"UI がポインタを覆っているとき");
            Assert.That(SolarSystemPicking.Pick(camera,rotation,50,1920,1080,bodies,-5,540,false).Kind,Is.EqualTo(SolarPickKind.Unavailable),"画面の外");
            Assert.That(SolarSystemPicking.Pick(camera,rotation,50,0,0,bodies,0,0,false).Kind,Is.EqualTo(SolarPickKind.Unavailable),"カメラが無効");
        }

        private sealed class FixedBodies:SolarSystemCameraController.IBodyState{
            private readonly L.Vector3[] m_Positions=new L.Vector3[SolarBodies.Count];
            private readonly double[] m_Radii=new double[SolarBodies.Count];
            public FixedBodies(){
                foreach(SolarBody body in SolarBodies.All){this.m_Positions[(int)body]=SolarSystemMath.Vector(0,-1e13,0);this.m_Radii[(int)body]=1;}
            }
            public void Set(SolarBody body,L.Vector3 position,double radius){this.m_Positions[(int)body]=position;this.m_Radii[(int)body]=radius;}
            public L.Vector3 Position(SolarBody body)=>this.m_Positions[(int)body];
            public double Radius(SolarBody body)=>this.m_Radii[(int)body];
        }

        // ---- 周回とズーム ----

        [Test]
        public void OrbitAndZoomKeepTheTargetCentredAndStayAboveTheSurface(){
            var bodies=new FixedBodies();
            bodies.Set(SolarBody.Earth,SolarSystemMath.Vector(1e10,0,0),6.371e6);
            var camera=new SolarSystemCameraController();
            camera.PlaceRelative(SolarBody.Earth,new Double3(0,0,-2e7),bodies);
            Double3 before=SolarSystemMath.Difference(camera.Position,bodies.Position(SolarBody.Earth));
            camera.Orbit(new Vector2(100,0),bodies);
            Double3 after=SolarSystemMath.Difference(camera.Position,bodies.Position(SolarBody.Earth));
            Assert.That(after.Length,Is.EqualTo(before.Length).Within(1e-3),"周回で距離は変わらない");
            Assert.That(Double3.Dot(after.Normalized,before.Normalized),Is.LessThan(0.999),"向きが回る");
            Assert.That(after.X,Is.LessThan(0),"右ドラッグでカメラは天体の左へ回る（表面はカーソルと同じ右へ動く）");
            V forward=camera.Rotation*V.forward;
            Assert.That(V.Dot(forward,SolarSystemMath.ToVector3((-after).Normalized)),Is.GreaterThan(0.9999f),"天体を向いたまま");
            // 極を越えて裏返らない。
            for(int i=0;i<200;i++){camera.Orbit(new Vector2(0,40),bodies);}
            Double3 pole=SolarSystemMath.Difference(camera.Position,bodies.Position(SolarBody.Earth)).Normalized;
            Assert.That(Math.Abs(pole.Y),Is.LessThan(0.99991));
            // ズーム: 上で近づき、表面には入らない。
            for(int i=0;i<200;i++){camera.Zoom(1,bodies);}
            double distance=SolarSystemMath.Difference(camera.Position,bodies.Position(SolarBody.Earth)).Length;
            Assert.That(distance,Is.GreaterThanOrEqualTo(6.371e6*1.02-1));
            double wide=distance;
            camera.Zoom(-3,bodies);
            Assert.That(SolarSystemMath.Difference(camera.Position,bodies.Position(SolarBody.Earth)).Length,Is.EqualTo(wide*Math.Pow(SolarSystemCameraController.ZoomStep,3)).Within(wide*1e-6));
        }

        [Test]
        public void WheelChangesDistanceWhenFollowingAndSpeedWhenFree(){
            var bodies=new FixedBodies();
            bodies.Set(SolarBody.Earth,SolarSystemMath.Vector(1e10,0,0),6.371e6);
            var camera=new SolarSystemCameraController();
            camera.PlaceRelative(SolarBody.Earth,new Double3(0,0,-2e7),bodies);
            double speed=camera.SpeedFactor;
            camera.Update(new SolarSystemInputSnapshot{Scroll=1,DeltaTime=0.016f},bodies);
            Assert.That(camera.SpeedFactor,Is.EqualTo(speed),"追従中のホイールは距離");
            Assert.That(SolarSystemMath.Difference(camera.Position,bodies.Position(SolarBody.Earth)).Length,Is.LessThan(2e7));
            camera.Update(new SolarSystemInputSnapshot{Release=true,DeltaTime=0.016f},bodies);
            camera.Update(new SolarSystemInputSnapshot{Scroll=1,DeltaTime=0.016f},bodies);
            Assert.That(camera.SpeedFactor,Is.GreaterThan(speed),"自由飛行のホイールは速度");
        }

        // ---- 天体の物理量（既知値） ----

        [Test]
        public void BodyInfoReproducesKnownPhysicalValues(){
            double tt=SolarTime.UtcToTtSeconds(new DateTime(2026,9,26,0,0,0,DateTimeKind.Utc));
            double mu=SolarSystemEphemeris.DefaultMoonMassFraction;
            SolarBodyInfo earth=SolarSystemBodyInfo.Compute(SolarBody.Earth,tt,mu);
            Assert.That(earth.SurfaceGravity,Is.EqualTo(9.82).Within(0.05),"地球の表面重力");
            Assert.That(earth.EscapeVelocity/1000,Is.EqualTo(11.19).Within(0.02),"地球の脱出速度 km/s");
            Assert.That(earth.DensityKgPerM3,Is.EqualTo(5514).Within(30));
            Assert.That(earth.RotationPeriodDays,Is.EqualTo(0.99727).Within(0.0002));
            Assert.That(earth.Retrograde,Is.False);
            Assert.That(earth.OrbitalPeriodDays,Is.EqualTo(365.25).Within(1.0));
            Assert.That(earth.SpeedMetersPerSecond/1000,Is.EqualTo(29.8).Within(0.7),"地球の公転速度 km/s");
            Assert.That(earth.DistanceToCenterMeters/PlanetEphemeris.AstronomicalUnitMeters,Is.EqualTo(1.0).Within(0.02));
            SolarBodyInfo venus=SolarSystemBodyInfo.Compute(SolarBody.Venus,tt,mu);
            Assert.That(venus.Retrograde,Is.True,"金星は逆行自転");
            Assert.That(venus.RotationPeriodDays,Is.EqualTo(243.0).Within(0.5));
            SolarBodyInfo moon=SolarSystemBodyInfo.Compute(SolarBody.Moon,tt,mu);
            Assert.That(moon.SurfaceGravity,Is.EqualTo(1.62).Within(0.03));
            Assert.That(moon.EscapeVelocity/1000,Is.EqualTo(2.38).Within(0.03));
            Assert.That(moon.RotationPeriodDays,Is.EqualTo(27.32).Within(0.05));
            Assert.That(moon.OrbitCenter,Is.EqualTo(SolarBody.Earth));
            Assert.That(moon.DistanceToCenterMeters/1000,Is.InRange(356000,407000));
            Assert.That(moon.SpeedMetersPerSecond,Is.InRange(950,1100));
            SolarBodyInfo jupiter=SolarSystemBodyInfo.Compute(SolarBody.Jupiter,tt,mu);
            Assert.That(jupiter.SurfaceGravity,Is.EqualTo(25.9).Within(0.5),"GM/R²（体積平均半径）。赤道の 23.1 や 1 bar 面の 24.8 とは基準が違う");
            Assert.That(jupiter.RotationPeriodDays*24,Is.EqualTo(9.93).Within(0.05));
            SolarBodyInfo io=SolarSystemBodyInfo.Compute(SolarBody.Io,tt,mu);
            Assert.That(io.OrbitCenter,Is.EqualTo(SolarBody.Jupiter));
            Assert.That(io.OrbitalPeriodDays,Is.EqualTo(1.769).Within(0.01));
            Assert.That(io.ErrorKm,Is.GreaterThan(0));
            SolarBodyInfo sun=SolarSystemBodyInfo.Compute(SolarBody.Sun,tt,mu);
            Assert.That(sun.HasOrbit,Is.False);
            Assert.That(sun.SurfaceGravity,Is.EqualTo(274).Within(3));
        }
    }
}
