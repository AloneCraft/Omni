using System;
using System.IO;
using System.Linq;
using NUnit.Framework;
using Omni.Exploration;
using Omni.SolarSystem.Ephemeris;
using Omni.SolarSystem.Exploration;
using Omni.SolarSystem.Exploration.Ui;
using UnityEngine;
using UnityEngine.UIElements;

namespace Omni.SolarSystem.Tests{
    /// <summary>実SMB1と詳細32のID/検索、および共通Viewを検査するUnity候補。UI Toolkitイベント/API経路の検査は実OSキー入力・操作受入を証明しない。</summary>
    public sealed class SolarCatalogSessionTests{
        private static SolarExplorationCatalog Catalog()=>SolarExplorationCatalog.Create(File.ReadAllBytes(Path.Combine(Application.dataPath,"Omni/Demos/SolarSystem/Data/MinorBodies.bytes")));
        [Test] public void FullCatalogCountsAndMinorIdentityRemainStableAcrossProfiles(){
            SolarExplorationCatalog catalog=Catalog();Assert.That(catalog.Count,Is.EqualTo(47381));
            var sedna=catalog.Search("Sedna",100).First();
            using(var session=new ExplorationSession(catalog)){
                foreach(ExplorationProfile profile in Enum.GetValues(typeof(ExplorationProfile))){
                    session.SetProfile(profile);session.SetQuery(sedna.Id.Value);
                    Assert.That(session.Page.Items.Any(target=>target.Id==sedna.Id),Is.True);
                    Assert.That(session.Select(sedna.Id),Is.True);Assert.That(session.Current.Id,Is.EqualTo(sedna.Id));
                }
                session.SetQuery(string.Empty);session.SetProfile(ExplorationProfile.Representative);Assert.That(session.Page.TotalMatches,Is.EqualTo(10));
                session.SetProfile(ExplorationProfile.Standard);Assert.That(session.Page.TotalMatches,Is.EqualTo(32));
                session.SetProfile(ExplorationProfile.Full);Assert.That(session.Page.TotalMatches,Is.EqualTo(47381));
                Assert.That(session.Current.Id,Is.EqualTo(sedna.Id));
            }
        }
        [Test] public void EveryCatalogIdCanBeSelectedFromTheRepresentativeProfile(){
            SolarExplorationCatalog catalog=Catalog();using(var session=new ExplorationSession(catalog)){
                int selected=0;
                foreach(ExplorationTarget target in catalog.All){Assert.That(session.Select(target.Id),Is.True);Assert.That(session.Current.Id,Is.EqualTo(target.Id));selected++;}
                Assert.That(selected,Is.EqualTo(47381));Assert.That(session.Profile,Is.EqualTo(ExplorationProfile.Representative));
            }
        }
        [Test] public void AllDetailedIdsResolveToTheirOriginalNavigatorBody(){
            SolarExplorationCatalog catalog=Catalog();
            foreach(SolarBody body in SolarBodies.All){Assert.That(SolarCatalogNavigator.TryBody(catalog.Get(SolarExplorationCatalog.IdOf(body)),out SolarBody resolved),Is.True);Assert.That(resolved,Is.EqualTo(body));}
            Assert.That(SolarCatalogNavigator.TryBody(catalog.Search("Sedna",100).First(),out _),Is.False);
        }
        [TestCase(SolarLanguage.Japanese, "地形: 画像からの推定（実測・校正済みではありません）", "地形: 手続きによる推定（実測ではありません）")]
        [TestCase(SolarLanguage.English, "Terrain: image estimate (not measured or calibrated)", "Terrain: procedural estimate (not measured)")]
        public void SelectionShowsEvidenceInTheVisibleDetails(SolarLanguage language,string image,string procedural){
            var previous=SolarSystemStrings.Language;
            try{
                SolarSystemStrings.Language=language;
                var state=new SolarCatalogViewState();
                using(var session=new ExplorationSession(Catalog()))using(var view=new SolarCatalogView(session,state)){
                    session.SetProfile(ExplorationProfile.Standard);
                    string Description(SolarBody body){
                        var id=SolarExplorationCatalog.IdOf(body);state.ToggleDetail(id);
                        var list=view.Root.Q<TreeView>("catalog-results");
                        var rows=Enumerable.Range(0,list.itemsSource.Count).Select(i=>list.GetItemDataForIndex<ValueTuple<SolarCatalogHierarchy.Node,int>>(i)).ToArray();
                        int index=Array.FindIndex(rows,row=>row.Item1.Target.Id==id);
                        var element=list.makeItem();list.bindItem(element,index);
                        return element.Q<Label>("catalog-description-"+id.Value).text;
                    }
                    Assert.That(Description(SolarBody.Europa),Does.Contain(image));
                    Assert.That(Description(SolarBody.Io),Does.Contain(procedural));
                    Assert.That(Description(SolarBody.Earth),Does.Not.Contain(image).And.Not.Contain(procedural));
                    Assert.That(session.Current,Is.Null);
                }
            }finally{SolarSystemStrings.Language=previous;}
        }
        [TestCase(SolarLanguage.Japanese,"着陸できませんでした（地表の接触を確認できません）")]
        [TestCase(SolarLanguage.English,"Landing failed: surface contact unavailable")]
        public void LandingFailureShowsAndClearsWithoutChangingSelection(SolarLanguage language,string notice){
            var previous=SolarSystemStrings.Language;
            try{
                SolarSystemStrings.Language=language;
                using(var session=new ExplorationSession(Catalog()))using(var view=new SolarCatalogView(session)){
                    var id=SolarExplorationCatalog.IdOf(SolarBody.Phobos);Assert.That(session.Select(id),Is.True);
                    view.SetLandingFailure(true);
                    Assert.That(view.Root.Query<Label>().ToList().Any(label=>label.text==notice),Is.True);
                    Assert.That(session.Current.Id,Is.EqualTo(id));
                    view.SetLandingFailure(false);
                    Assert.That(view.Root.Query<Label>().ToList().Any(label=>label.text==notice),Is.False);
                    Assert.That(session.Current.Id,Is.EqualTo(id));
                }
            }finally{SolarSystemStrings.Language=previous;}
        }
        /// <summary>Scene View の Host は言語が変わっても View を作り直さないので、表示の詳しさの選択肢と検索欄の見出しも描き直しで切り替える。</summary>
        [Test] public void LanguageChangeRelabelsProfileChoicesAndSearchKeepingTheSelection(){
            var previous=SolarSystemStrings.Language;
            try{
                SolarSystemStrings.Language=SolarLanguage.Japanese;
                using(var session=new ExplorationSession(Catalog()))using(var view=new SolarCatalogView(session)){
                    session.SetProfile(ExplorationProfile.Standard);
                    var profile=view.Root.Q<DropdownField>("catalog-profile");var query=view.Root.Q<TextField>("catalog-query");
                    Assert.That(profile.index,Is.EqualTo((int)ExplorationProfile.Standard));
                    Assert.That(profile.choices,Is.EqualTo(new[]{"代表","詳細","全件"}));Assert.That(query.label,Is.EqualTo("検索"));
                    // 言語の見張りが呼ぶのと同じ描き直しを、公開の入口（着陸失敗の表示）から呼ぶ。
                    SolarSystemStrings.Language=SolarLanguage.English;view.SetLandingFailure(true);
                    Assert.That(profile.choices,Is.EqualTo(new[]{"Highlights","Detailed","All"}));Assert.That(query.label,Is.EqualTo("Search"));
                    Assert.That(profile.index,Is.EqualTo((int)ExplorationProfile.Standard),"選んでいる番号を保つ");Assert.That(profile.value,Is.EqualTo("Detailed"));
                    Assert.That(session.Profile,Is.EqualTo(ExplorationProfile.Standard));
                    SolarSystemStrings.Language=SolarLanguage.Japanese;view.SetLandingFailure(false);
                    Assert.That(profile.choices,Is.EqualTo(new[]{"代表","詳細","全件"}));Assert.That(query.label,Is.EqualTo("検索"));
                    Assert.That(profile.index,Is.EqualTo((int)ExplorationProfile.Standard));Assert.That(profile.value,Is.EqualTo("詳細"));
                }
            }finally{SolarSystemStrings.Language=previous;}
        }
        [Test] public void CatalogShowsDetailsOnDemandAndCountsOnlyDuringSearch(){
            var state=new SolarCatalogViewState();
            using(var session=new ExplorationSession(Catalog()))using(var view=new SolarCatalogView(session,state)){
                var list=view.Root.Q<TreeView>("catalog-results");var rows=Enumerable.Range(0,list.itemsSource.Count).Select(i=>list.GetItemDataForIndex<ValueTuple<SolarCatalogHierarchy.Node,int>>(i)).ToArray();
                var id=SolarExplorationCatalog.IdOf(SolarBody.Earth);int index=Array.FindIndex(rows,row=>row.Item1.Target.Id==id);
                var element=list.makeItem();list.bindItem(element,index);
                Assert.That(element.Q<Label>("catalog-description-"+id.Value).style.display.value,Is.EqualTo(DisplayStyle.None));
                state.ToggleDetail(id);list.bindItem(element,index);
                Assert.That(element.Q<Label>("catalog-description-"+id.Value).style.display.value,Is.EqualTo(DisplayStyle.Flex));
                Assert.That(element.Q<Label>("catalog-description-"+id.Value).text,Does.Contain(" m"));
                Assert.That(session.Current,Is.Null);
                session.SetQuery("Mercury");Assert.That(state.ExpandedDetail.IsEmpty,Is.True);
                Assert.That(view.Root.Q<Label>("catalog-count").style.display.value,Is.EqualTo(DisplayStyle.Flex));
            }
        }
        /// <summary>状態表示の文字が空・短い・長いのどれでも、欄の高さは同じ。高さが変わるとリストが縮み、クリックした行がずれる。</summary>
        [Test] public void StatusLineKeepsTheSameHeightWhateverItShows(){
            var previous=SolarSystemStrings.Language;
            try{
                SolarSystemStrings.Language=SolarLanguage.Japanese;
                using(var session=new ExplorationSession(Catalog()))using(var view=new SolarCatalogView(session)){
                    var status=view.Root.Q<Label>("catalog-status");
                    float expected=SolarCatalogView.StatusLines*SolarCatalogView.StatusLineHeight;
                    void AssertFixed(string when){
                        Assert.That(status.style.display.value,Is.EqualTo(DisplayStyle.Flex),when);
                        Assert.That(status.style.height.value.value,Is.EqualTo(expected),when);
                        Assert.That(status.style.minHeight.value.value,Is.EqualTo(expected),when);Assert.That(status.style.maxHeight.value.value,Is.EqualTo(expected),when);
                    }
                    Assert.That(status.text,Is.Empty);AssertFixed("空のとき");
                    view.SetLandingFailure(true);Assert.That(status.text,Is.Not.Empty);AssertFixed("着陸失敗のとき");
                    view.SetLandingFailure(false);AssertFixed("空に戻ったとき");
                }
            }finally{SolarSystemStrings.Language=previous;}
        }
        [Test] public void ExpandedDetailSurvivesViewReattachAndClosesWhenAncestorIsFolded(){
            var state=new SolarCatalogViewState();var id=SolarExplorationCatalog.IdOf(SolarBody.Earth);
            using(var session=new ExplorationSession(Catalog())){
                using(var view=new SolarCatalogView(session,state)){state.ToggleDetail(id);}
                using(var view=new SolarCatalogView(session,state)){
                    Assert.That(state.ExpandedDetail,Is.EqualTo(id));
                    var list=view.Root.Q<TreeView>("catalog-results");var rows=Enumerable.Range(0,list.itemsSource.Count).Select(i=>list.GetItemDataForIndex<ValueTuple<SolarCatalogHierarchy.Node,int>>(i)).ToArray();
                    int index=Array.FindIndex(rows,row=>row.Item1.Target.Id==id);var element=list.makeItem();list.bindItem(element,index);
                    Assert.That(element.Q<Label>("catalog-description-"+id.Value).style.display.value,Is.EqualTo(DisplayStyle.Flex));
                    list.unbindItem(element,index);list.bindItem(element,0);
                    Assert.That(element.Q<Label>("catalog-description-"+rows[0].Item1.Target.Id.Value).style.display.value,Is.EqualTo(DisplayStyle.None));
                    state.Toggle(SolarExplorationCatalog.IdOf(SolarBody.Sun));session.SetPage(0);
                    Assert.That(state.ExpandedDetail.IsEmpty,Is.True);Assert.That(session.Current,Is.Null);
                }
            }
        }
        [UnityEngine.TestTools.UnityTest] public System.Collections.IEnumerator DetailSpaceDoesNotRepeatOrSubmitTwice(){
            GameObject host=null;PanelSettings panel=null;RenderTexture target=null;
            try{
                target=new RenderTexture(1280,720,0);target.Create();
                var source=UnityEditor.AssetDatabase.LoadAssetAtPath<PanelSettings>("Assets/Omni/Demos/SolarSystem/UI/SolarSystemPanel.asset");
                panel=UnityEngine.Object.Instantiate(source);panel.targetTexture=target;
                host=new GameObject("Catalog detail input test"){hideFlags=HideFlags.HideAndDontSave};
                var document=host.AddComponent<PanelRenderer>();document.panelSettings=panel; UnityEngine.UIElements.VisualElement panelRoot=null;document.RegisterUIReloadCallback((renderer,root,version)=>panelRoot=root);
                double deadline=UnityEditor.EditorApplication.timeSinceStartup+5;
                while((panelRoot==null||panelRoot.panel==null)&&UnityEditor.EditorApplication.timeSinceStartup<deadline){SolarSystemHudEditModeTests.UpdateRuntimePanels();yield return null;}
                Assert.That(panelRoot.panel,Is.Not.Null);
                // EditMode の一時パネルは Game View の Screen 寸法へ依存させない。
                panelRoot.style.width=1280;panelRoot.style.height=720;
                var state=new SolarCatalogViewState();
                using(var session=new ExplorationSession(Catalog()))using(var view=new SolarCatalogView(session,state)){
                    view.Root.style.height=600;panelRoot.Add(view.Root);
                    var id=SolarExplorationCatalog.IdOf(SolarBody.Sun);Button button=null;
                    deadline=UnityEditor.EditorApplication.timeSinceStartup+5;
                    while(button==null&&UnityEditor.EditorApplication.timeSinceStartup<deadline){SolarSystemHudEditModeTests.UpdateRuntimePanels();UnityEditor.EditorApplication.QueuePlayerLoopUpdate();UnityEditorInternal.InternalEditorUtility.RepaintAllViews();yield return null;button=view.Root.Q<Button>("catalog-detail-"+id.Value);}
                    Assert.That(button,Is.Not.Null,"root="+view.Root.worldBound+" list="+view.Root.Q<TreeView>("catalog-results").worldBound);button.Focus();yield return null;
                    void Key(EventType type){using(var evt=type==EventType.KeyDown?KeyDownEvent.GetPooled(new Event{type=type,keyCode=KeyCode.Space}):null){if(evt!=null)button.SendEvent(evt);}if(type==EventType.KeyUp)using(var evt=KeyUpEvent.GetPooled(new Event{type=type,keyCode=KeyCode.Space}))button.SendEvent(evt);}
                    Key(EventType.KeyDown);Assert.That(state.ExpandedDetail,Is.EqualTo(id));
                    Key(EventType.KeyDown);Assert.That(state.ExpandedDetail,Is.EqualTo(id),"キーリピートで閉じない");
                    using(var submit=NavigationSubmitEvent.GetPooled(EventModifiers.None))button.SendEvent(submit);
                    Assert.That(state.ExpandedDetail,Is.EqualTo(id),"標準 Submit で二重実行しない");
                    Key(EventType.KeyUp);Key(EventType.KeyDown);Assert.That(state.ExpandedDetail.IsEmpty,Is.True);
                    Assert.That(session.Current,Is.Null);Key(EventType.KeyUp);
                }
            }finally{if(host!=null)UnityEngine.Object.DestroyImmediate(host);if(panel!=null)UnityEngine.Object.DestroyImmediate(panel);if(target!=null){target.Release();UnityEngine.Object.DestroyImmediate(target);}}
        }
        [Test] public void TreeExpansionSyncsStateWithoutSelecting(){
            using(var session=new ExplorationSession(Catalog()))using(var view=new SolarCatalogView(session)){
                session.SetProfile(ExplorationProfile.Standard);
                var tree=view.Root.Q<TreeView>("catalog-results");var mars=SolarExplorationCatalog.IdOf(SolarBody.Mars);
                int index=Enumerable.Range(0,tree.itemsSource.Count).First(i=>tree.GetItemDataForIndex<ValueTuple<SolarCatalogHierarchy.Node,int>>(i).Item1.Target.Id==mars);
                var row=tree.makeItem();tree.bindItem(row,index);var button=row.Q<Button>("catalog-target-"+mars.Value);
                int id=tree.GetIdForIndex(index);Assert.That(tree.IsExpanded(id),Is.True);
                tree.CollapseItem(id);
                Assert.That(tree.IsExpanded(id),Is.False);Assert.That(session.Current,Is.Null);
                tree.ExpandItem(id);
                Assert.That(tree.IsExpanded(id),Is.True);Assert.That(session.Current,Is.Null);
                Assert.That(row.Query<Button>().ToList().Any(b=>(b.name??"").StartsWith("catalog-expand-")),Is.False);
            }
        }
        [Test] public void CatalogUsesFixedScaleWithoutScaleSelector(){
            using(var session=new ExplorationSession(Catalog()))using(var view=new SolarCatalogView(session)){
                Assert.That(view.Root.Q<DropdownField>("catalog-scale"),Is.Null);
                Assert.That(view.Root.Q<DropdownField>("catalog-profile"),Is.Not.Null);
                Assert.That(view.Root.style.width.value.value,Is.EqualTo(380));
                Assert.That(view.Root.Q<TreeView>("catalog-results").style.minHeight.value.value,Is.EqualTo(88));
            }
        }
        [Test] public void AllTargetsAreAvailableWithoutCreatingOneButtonPerTarget(){
            using(var session=new ExplorationSession(Catalog()))using(var view=new SolarCatalogView(session)){
                session.SetProfile(ExplorationProfile.Full);
                var list=view.Root.Q<TreeView>("catalog-results");var matches=session.Matches;
                Assert.That(matches.Count,Is.EqualTo(47381));
                Assert.That(list.itemsSource.Count,Is.GreaterThanOrEqualTo(matches.Count));
                Assert.That(view.Root.Q<Button>("catalog-page-next"),Is.Null);
                Assert.That(view.Root.Query<Button>().ToList().Count(button=>button.name.StartsWith("catalog-target-",StringComparison.Ordinal)),Is.LessThan(100));
                Assert.That(session.Select(matches[32].Id),Is.True);Assert.That(session.Matches,Is.SameAs(matches));
                session.SetPage(32);Assert.That(session.Matches,Is.SameAs(matches));
            }
        }
        [Test] public void RebindingARowUpdatesItsTargetAndSelection(){
            using(var session=new ExplorationSession(Catalog()))using(var view=new SolarCatalogView(session)){
                session.SetProfile(ExplorationProfile.Full);var list=view.Root.Q<TreeView>("catalog-results");
                var rows=Enumerable.Range(0,list.itemsSource.Count).Select(i=>list.GetItemDataForIndex<ValueTuple<SolarCatalogHierarchy.Node,int>>(i)).ToArray();
                var element=list.makeItem();list.bindItem(element,0);
                var button=element.Q<Button>("catalog-target-"+rows[0].Item1.Target.Id.Value);Assert.That(button,Is.Not.Null);
                Assert.That(session.Select(rows[32].Item1.Target.Id),Is.True);
                list.unbindItem(element,0);list.bindItem(element,32);
                Assert.That(element.Q<Button>("catalog-target-"+rows[32].Item1.Target.Id.Value),Is.SameAs(button));
                Assert.That(button.style.backgroundColor.value,Is.EqualTo(SolarCatalogTheme.Selected));
                Assert.That(button.style.minHeight.value.value,Is.EqualTo(44));
            }
        }
    }
}
