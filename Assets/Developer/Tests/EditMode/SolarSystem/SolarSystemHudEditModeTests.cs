using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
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
        /// <summary>EditMode の一時 runtime panel を実描画と同じ更新経路で進める。OS 入力の検証とは別である。</summary>
        internal static void UpdateRuntimePanels(){
            typeof(VisualElement).Assembly.GetType("UnityEngine.UIElements.UIElementsRuntimeUtility").GetMethod("UpdatePanels").Invoke(null,null);
        }
        [Test]
        public void EditModeShowsTheStaticHudWithDisabledControls(){
            var go=new GameObject("SolarSystemHud EditMode");
            var directorGo=new GameObject("SolarSystemDirector EditMode");
            var panel=ScriptableObject.CreateInstance<PanelSettings>();
            try{
                var document=go.AddComponent<PanelRenderer>();
                document.panelSettings=panel;
                var director=directorGo.AddComponent<SolarSystemDirector>();
                var hud=go.AddComponent<SolarSystemHud>();
                hud.Configure(director);
                // 編集中の OnEnable で Build が走るよう、有効化し直します（Configure の後に組まれる）。
                hud.enabled=false;hud.enabled=true;
                UpdateRuntimePanels();

                VisualElement root=hud.Root;
                Assert.That(root,Is.Not.Null,"編集中も HUD のルートが組まれる");
                var buttons=root.Query<Button>().ToList();
                Assert.That(buttons.Count,Is.GreaterThan(20),"天体ツリー・下バー・情報パネルのボタンがある");
                Assert.That(buttons.Any(b=>b.text==SolarSystemStrings.BodyName(SolarBody.Earth)),Is.True,"天体ツリーに地球がある");
                Assert.That(root.Q("solar-time-controls").Query<Button>().ToList().All(b=>!b.enabledSelf),Is.True,"編集中は時間操作が無効");
                Assert.That(root.Query<Label>().ToList().Any(l=>l.text==SolarSystemStrings.Get("status.edit")),Is.True,"状態は編集中の固定の文言");
            }finally{
                Object.DestroyImmediate(go);
                Object.DestroyImmediate(directorGo);
                Object.DestroyImmediate(panel);
            }
        }

        /// <summary>メニューの「このデモについて」と情報パネルの「探索」も、言語を切り替えて HUD を作り直すと文言表の今の言語になる。</summary>
        [Test]
        public void MenuAndExploreButtonsFollowTheLanguage(){
            var previous=SolarSystemStrings.Language;
            var go=new GameObject("SolarSystemHud language");
            var directorGo=new GameObject("SolarSystemDirector language");
            var panel=ScriptableObject.CreateInstance<PanelSettings>();
            try{
                var document=go.AddComponent<PanelRenderer>();document.panelSettings=panel;
                var director=directorGo.AddComponent<SolarSystemDirector>();
                var hud=go.AddComponent<SolarSystemHud>();hud.Configure(director);
                hud.enabled=false;hud.enabled=true;UpdateRuntimePanels();
                foreach(SolarLanguage language in new[]{SolarLanguage.English,SolarLanguage.Japanese}){
                    hud.SetLanguage(language);
                    VisualElement root=hud.Root;
                    Assert.That(root,Is.Not.Null);
                    Assert.That(root.Q<Button>("solar-about-button").text,Is.EqualTo(SolarSystemStrings.Get("menu.about")),$"{SolarSystemStrings.Language} のメニュー");
                    Assert.That(root.Query<Button>().ToList().Any(b=>b.text==SolarSystemStrings.Get("menu.explore")),Is.True,$"{SolarSystemStrings.Language} の探索ボタン");
                }
            }finally{
                SolarSystemStrings.Language=previous;
                Object.DestroyImmediate(go);Object.DestroyImmediate(directorGo);Object.DestroyImmediate(panel);
            }
        }

        private const string HudSourcePath="Omni/Demos/SolarSystem/Runtime/Presentation/SolarSystemHud.cs";
        private static readonly Regex JapaneseText=new Regex(@"[぀-ヿ㐀-鿿＀-￯]");
        /// <summary>英単語だけの文字列（"about"・"Explore" など）。ID（"menu.about"）、要素名（"solar-menu"）、数値の書式（"0.00"）、単位（" km"）、記号（"+"）は当たらない。</summary>
        private static readonly Regex EnglishWords=new Regex(@"^[A-Za-z]{2,}( [A-Za-z]+)*$");

        /// <summary>
        /// 文言表の約束（HUD が画面に出す文字列はすべて SolarSystemStrings の ID を通す）を、HUD のソースの検査に移したもの。
        /// 日本語を含む文字列は例外なく禁止。英単語だけの文字列は、画面に出ない次の使い道だけを許す:
        /// m_NamedButtons の鍵（ボタンを内部で引く名前）、DescribeButtons の KeyValuePair の鍵（自動化へ渡す位置の記録）、
        /// MinorLabelEntries の (小天体の表の名前, "minor.名前") の組の前半（表を引く鍵で、表示は後半の ID を通す）。
        /// </summary>
        [Test]
        public void HudSourcePassesEveryVisibleWordThroughTheStringsTable(){
            string source=File.ReadAllText(Path.Combine(Application.dataPath,HudSourcePath));
            var literals=StringLiterals(source);
            Assert.That(literals.Any(l=>l.value=="menu.display"),Is.True,"文字列の取り出しが働いている（既知の ID が見つかる）");
            var violations=new List<string>();
            foreach((int start,int end,string value) in literals){
                if(JapaneseText.IsMatch(value)){violations.Add(Describe(source,start,value,"日本語の直書き"));continue;}
                if(!EnglishWords.IsMatch(value)){continue;}
                string before=source.Substring(0,start).TrimEnd();
                string after=source.Substring(end,System.Math.Min(64,source.Length-end));
                if(before.EndsWith("m_NamedButtons[",System.StringComparison.Ordinal)){continue;}
                if(before.EndsWith("KeyValuePair<string,Button>(",System.StringComparison.Ordinal)){continue;}
                if(after.StartsWith(",\"minor."+value+"\"",System.StringComparison.Ordinal)){continue;}
                violations.Add(Describe(source,start,value,"英語の直書き"));
            }
            Assert.That(violations,Is.Empty,"文言表を通さない文字列:\n"+string.Join("\n",violations));
        }
        private static string Describe(string source,int start,string value,string kind){
            int line=1;for(int i=0;i<start;i++){if(source[i]=='\n'){line++;}}
            return $"{HudSourcePath}:{line} {kind} \"{value}\"";
        }
        /// <summary>C# のソースから文字列リテラル（開始位置・終了位置の次・中身）を取り出す。コメントと文字リテラルは飛ばす。</summary>
        private static List<(int start,int end,string value)> StringLiterals(string source){
            var result=new List<(int,int,string)>();
            int i=0;
            while(i<source.Length){
                char c=source[i];
                if(c=='/'&&i+1<source.Length&&source[i+1]=='/'){while(i<source.Length&&source[i]!='\n'){i++;}continue;}
                if(c=='/'&&i+1<source.Length&&source[i+1]=='*'){int close=source.IndexOf("*/",i+2,System.StringComparison.Ordinal);i=close<0?source.Length:close+2;continue;}
                if(c=='\''){i++;while(i<source.Length&&source[i]!='\''){if(source[i]=='\\'){i++;}i++;}i++;continue;}
                if(c=='"'){
                    bool verbatim=i>0&&(source[i-1]=='@'||source[i-1]=='$'&&i>1&&source[i-2]=='@');
                    int start=i;var text=new StringBuilder();i++;
                    while(i<source.Length){
                        if(verbatim){if(source[i]=='"'){if(i+1<source.Length&&source[i+1]=='"'){text.Append('"');i+=2;continue;}break;}}
                        else{if(source[i]=='\\'&&i+1<source.Length){text.Append(source,i,2);i+=2;continue;}if(source[i]=='"'){break;}}
                        text.Append(source[i]);i++;
                    }
                    result.Add((start,i+1,text.ToString()));i++;continue;
                }
                i++;
            }
            return result;
        }

        [UnityEngine.TestTools.UnityTest]
        public System.Collections.IEnumerator ReloadAndReenableKeepOneHudAndCatalogSession(){
            var go=new GameObject("HUD lifecycle acceptance");
            var panel=Object.Instantiate(UnityEditor.AssetDatabase.LoadAssetAtPath<PanelSettings>("Assets/Omni/Demos/SolarSystem/UI/SolarSystemPanel.asset"));
            var clone=Object.Instantiate(panel);
            try{
                var renderer=go.AddComponent<PanelRenderer>();renderer.panelSettings=panel;
                var hud=go.AddComponent<SolarSystemHud>();
                var director=go.AddComponent<SolarSystemDirector>();hud.Configure(director);
                var host=go.AddComponent<Omni.SolarSystem.Exploration.Ui.SolarCatalogRuntimeHost>();
                host.Configure(UnityEditor.AssetDatabase.LoadAssetAtPath<TextAsset>("Assets/Omni/Demos/SolarSystem/Data/MinorBodies.bytes"),director);
                double deadline=UnityEditor.EditorApplication.timeSinceStartup+5;
                while(hud.Root==null&&UnityEditor.EditorApplication.timeSinceStartup<deadline){UpdateRuntimePanels();UnityEditor.EditorApplication.QueuePlayerLoopUpdate();yield return null;}
                Assert.That(hud.Root,Is.Not.Null,"Director 後設定でも初回構築する");
                var session=host.Session;session.SetQuery("Earth");
                hud.Root.Q<Button>("solar-menu-button").Focus();yield return null;
                using(var submit=NavigationSubmitEvent.GetPooled(EventModifiers.None)){hud.Root.Q<Button>("solar-menu-button").SendEvent(submit);}
                Assert.That(hud.Root.Q("solar-menu-overlay").style.display.value,Is.EqualTo(DisplayStyle.Flex),"メニューを開いてから再構築を検証する");
                foreach(var language in new[]{SolarLanguage.English,SolarLanguage.Japanese,SolarLanguage.English}){
                    hud.SetLanguage(language);Assert.That(host.Session,Is.SameAs(session));Assert.That(session.Query,Is.EqualTo("Earth"));
                    Assert.That(hud.Root.Query<Label>("solar-brand").ToList().Count,Is.EqualTo(1));
                    Assert.That(hud.Root.Q("solar-menu-overlay").style.display.value,Is.EqualTo(DisplayStyle.Flex));
                }
                var previousBottom=hud.Root.Q("solar-time-bar");
                hud.enabled=false;Assert.That(hud.Root,Is.Null);Assert.That(host.Root,Is.Null);
                using(var geometry=GeometryChangedEvent.GetPooled(Rect.zero,new Rect(0,0,1280,112))){previousBottom.SendEvent(geometry);}
                UpdateRuntimePanels();yield return null;
                hud.enabled=true;UpdateRuntimePanels();yield return null;
                Assert.That(hud.Root,Is.Not.Null);Assert.That(host.Session,Is.SameAs(session));Assert.That(host.Root,Is.Not.Null);
                // Scene/Play の表示パネル交換では UI バージョンが変わらず、リロード通知が来ないことがある。
                var preservedRoot=hud.Root;var previousParent=preservedRoot.parent;
                preservedRoot.RemoveFromHierarchy();Assert.That(hud.Root,Is.Null);Assert.That(host.Root,Is.Null);
                previousParent.Add(preservedRoot);UpdateRuntimePanels();yield return null;
                Assert.That(hud.Root,Is.SameAs(preservedRoot));Assert.That(host.Session,Is.SameAs(session));Assert.That(host.Root,Is.Not.Null);
                renderer.enabled=false;yield return null;renderer.enabled=true;UpdateRuntimePanels();yield return null;
                renderer.panelSettings=clone;UpdateRuntimePanels();yield return null;renderer.panelSettings=panel;UpdateRuntimePanels();yield return null;
                Assert.That(hud.Root,Is.Not.Null);Assert.That(host.Session,Is.SameAs(session));Assert.That(session.Query,Is.EqualTo("Earth"));
                Assert.That(hud.Root.Query<Label>("solar-brand").ToList().Count,Is.EqualTo(1));
                Assert.That(hud.Root.Query<TextField>("catalog-query").ToList().Count,Is.EqualTo(1));
            }finally{Object.DestroyImmediate(go);Object.DestroyImmediate(clone);Object.DestroyImmediate(panel);}
        }

        [Test]
        public void HudGenerationIsIdempotentAndRejectsConflictingRenderers(){
            var go=new GameObject("HUD migration acceptance");var panel=ScriptableObject.CreateInstance<PanelSettings>();var other=ScriptableObject.CreateInstance<PanelSettings>();
            try{
                var document=go.AddComponent<UIDocument>();document.panelSettings=panel;document.sortingOrder=7;
                var renderer=Omni.SolarSystem.Editor.SolarSystemSceneBuilder.ConfigureHudRenderer(go,panel);
                Assert.That(go.GetComponent<UIDocument>(),Is.Null);Assert.That(renderer.panelSettings,Is.SameAs(panel));Assert.That(renderer.sortingOrder,Is.EqualTo(7));
                Assert.That(Omni.SolarSystem.Editor.SolarSystemSceneBuilder.ConfigureHudRenderer(go,panel),Is.SameAs(renderer));
                Assert.That(go.GetComponents<PanelRenderer>().Length,Is.EqualTo(1));
                // 旧 Document と新 Renderer が併存する移行途中でも設定を黙って捨てない。
                var duplicate=go.AddComponent<UIDocument>();duplicate.panelSettings=other;
                Assert.Throws<System.InvalidOperationException>(()=>Omni.SolarSystem.Editor.SolarSystemSceneBuilder.ConfigureHudRenderer(go,panel));
                Assert.That(duplicate.panelSettings,Is.SameAs(other));
            }finally{Object.DestroyImmediate(go);Object.DestroyImmediate(panel);Object.DestroyImmediate(other);}
        }
    }
}
