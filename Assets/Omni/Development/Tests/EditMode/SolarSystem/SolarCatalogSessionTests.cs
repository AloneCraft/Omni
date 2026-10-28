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
                using(var session=new ExplorationSession(Catalog()))using(var view=new SolarCatalogView(session)){
                    bool Has(string text)=>view.Root.Query<Label>().ToList().Any(label=>label.text!=null&&label.text.Contains(text));
                    Assert.That(session.Select(SolarExplorationCatalog.IdOf(SolarBody.Europa)),Is.True);
                    Assert.That(Has(image),Is.True);Assert.That(Has(procedural),Is.False);
                    Assert.That(session.Select(SolarExplorationCatalog.IdOf(SolarBody.Io)),Is.True);
                    Assert.That(Has(procedural),Is.True);Assert.That(Has(image),Is.False);
                    Assert.That(session.Select(SolarExplorationCatalog.IdOf(SolarBody.Earth)),Is.True);
                    Assert.That(Has(procedural)||Has(image),Is.False);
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
        [Test] public void AllTargetsAreAvailableWithoutCreatingOneButtonPerTarget(){
            using(var session=new ExplorationSession(Catalog()))using(var view=new SolarCatalogView(session)){
                session.SetProfile(ExplorationProfile.Full);
                var list=view.Root.Q<ListView>("catalog-results");var matches=session.Matches;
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
                session.SetProfile(ExplorationProfile.Full);var list=view.Root.Q<ListView>("catalog-results");
                var rows=list.itemsSource.Cast<ValueTuple<SolarCatalogHierarchy.Node,int>>().ToArray();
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
