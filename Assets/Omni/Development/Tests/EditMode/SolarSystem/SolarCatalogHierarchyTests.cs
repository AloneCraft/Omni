using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using Omni.Exploration;
using Omni.SolarSystem.Exploration.Ui;
using UnityEngine.UIElements;

namespace Omni.SolarSystem.Tests{
    public sealed class SolarCatalogHierarchyTests{
        static ExplorationTargetId Id(string id)=>new ExplorationTargetId(id);
        static ExplorationTarget Target(string id,string parent)=>new ExplorationTarget(Id(id),parent==null?default:Id(parent),id,"",ExplorationTargetKind.SmallBody,1,false,SurfaceEvidence.Procedural,"fixture");
        sealed class Catalog:IExplorationCatalog{
            readonly List<ExplorationTarget> all;public Catalog(params ExplorationTarget[] values){all=new List<ExplorationTarget>(values);}
            public IEnumerable<ExplorationTarget> All=>all;public ExplorationTarget Get(ExplorationTargetId id)=>all.First(x=>x.Id==id);
            public IEnumerable<ExplorationTarget> Search(string text,int limit)=>all.Where(t=>t.Name.Contains(text)).Take(limit);
        }
        [Test]public void PageAddsKnownAncestorsInCatalogOrder(){
            using var s=new ExplorationSession(new Catalog(Target("sun",null),Target("earth","sun"),Target("moon","earth"),Target("mars","sun")),pageSize:1);
            s.SetProfile(ExplorationProfile.Full);s.SetPage(2);var root=SolarCatalogHierarchy.Build(s,Id("sun"));
            Assert.That(root.Children.Select(x=>x.Target.Id.Value),Is.EqualTo(new[]{"earth"}));Assert.That(root.Children[0].Children[0].Target.Id.Value,Is.EqualTo("moon"));
            Assert.That(s.Page.TotalMatches,Is.EqualTo(4));Assert.That(s.TryGetTarget(Id("earth"),out _),Is.True);
        }
        [Test]public void MissingAndCyclesFallbackWithoutChangingParents(){
            using var s=new ExplorationSession(new Catalog(Target("sun",null),Target("orphan","missing"),Target("a","b"),Target("b","a"),Target("child","a")),pageSize:32);
            s.SetProfile(ExplorationProfile.Full);var root=SolarCatalogHierarchy.Build(s,Id("sun"));
            Assert.That(root.Children.Select(x=>x.Target.Id.Value),Does.Contain("orphan"));
            Assert.That(root.Children.Select(x=>x.Target.Id.Value),Does.Contain("a"));Assert.That(root.Children.Select(x=>x.Target.Id.Value),Does.Contain("b"));
            Assert.That(root.Children.First(x=>x.Target.Id.Value=="a").Children.Single().Target.Id.Value,Is.EqualTo("child"));
            Assert.That(s.TryGetTarget(Id("a"),out var a),Is.True);Assert.That(a.Parent,Is.EqualTo(Id("b")));
        }
        [Test]public void SearchRevealsAncestorChainThenRestoresHostFoldingWithoutSelecting(){
            using var s=new ExplorationSession(new Catalog(Target("naif:10",null),Target("naif:399","naif:10"),Target("naif:301","naif:399")));
            s.SetProfile(ExplorationProfile.Full);
            var state=new SolarCatalogViewState();
            using var view=new SolarCatalogView(s,state);
            Assert.That(view.Root.Q<Button>("catalog-target-naif:301"),Is.Not.Null);
            state.Toggle(Id("naif:399"));s.SetPage(0);
            Assert.That(view.Root.Q<Button>("catalog-target-naif:301"),Is.Null);
            s.SetQuery("naif:301");
            Assert.That(view.Root.Q<Button>("catalog-target-naif:10"),Is.Not.Null);
            Assert.That(view.Root.Q<Button>("catalog-target-naif:399"),Is.Not.Null);
            Assert.That(view.Root.Q<Button>("catalog-target-naif:301"),Is.Not.Null);
            Assert.That(s.Page.TotalMatches,Is.EqualTo(1));
            Assert.That(state.IsCollapsed(Id("naif:399")),Is.True);
            s.SetQuery("");
            Assert.That(view.Root.Q<Button>("catalog-target-naif:301"),Is.Null);
            state.ToggleContext();s.SetPage(0);
            Assert.That(view.Root.Q<Button>("catalog-target-naif:10"),Is.Null);
            s.SetQuery("naif:301");
            Assert.That(view.Root.Q<Button>("catalog-target-naif:301"),Is.Not.Null);
            s.SetQuery("");
            Assert.That(view.Root.Q<Button>("catalog-target-naif:10"),Is.Null);
            Assert.That(s.Current,Is.Null,"Folding and searching must not select or activate a body.");
            Assert.That(s.LastActivationAction,Is.Null);
        }
    }
}
