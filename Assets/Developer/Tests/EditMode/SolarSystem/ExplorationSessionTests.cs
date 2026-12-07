using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using Omni.Exploration;

namespace Omni.SolarSystem.Tests{
    /// <summary>engine非依存sessionの検索、ID履歴、選択同期と対象確定の外部結果を検査する候補。</summary>
    public sealed class ExplorationSessionTests{
        private sealed class Catalog:IExplorationCatalog{
            public readonly List<ExplorationTarget> Targets=new List<ExplorationTarget>();
            public IEnumerable<ExplorationTarget> All=>this.Targets;
            public ExplorationTarget Get(ExplorationTargetId id)=>this.Targets.Single(target=>target.Id==id);
            public IEnumerable<ExplorationTarget> Search(string query,int limit)=>this.Targets.Where(target=>target.SearchName.Contains(query??string.Empty)).Take(limit);
        }
        private sealed class Navigator:IExplorationNavigator{
            public readonly List<(ExplorationTargetId id,ExplorationAction action)> Begins=new List<(ExplorationTargetId,ExplorationAction)>();
            public readonly List<ExplorationTargetId> Selections=new List<ExplorationTargetId>();
            public int Cancels;
            public bool RejectBegin;
            public bool Moving{get;private set;}
            public bool CanBegin(ExplorationTarget target,ExplorationAction action)=>target!=null&&target.LegacyBody>=0&&(action!=ExplorationAction.Land||target.CanLand);
            public void Select(ExplorationTarget target){this.Selections.Add(target?.Id??default);}
            public bool Begin(ExplorationTarget target,ExplorationAction action){if(this.RejectBegin||!this.CanBegin(target,action)){return false;}this.Begins.Add((target.Id,action));this.Moving=true;return true;}
            public void Cancel(){this.Cancels++;this.Moving=false;}
        }
        private static ExplorationTarget Target(string id,string name,int legacy=-1,bool representative=false,ExplorationTargetKind kind=ExplorationTargetKind.RockyPlanet)=>new ExplorationTarget(new ExplorationTargetId(id),default,name,string.Empty,kind,1000,false,SurfaceEvidence.Procedural,string.Empty,legacy,-1,representative);
        private static Catalog Fixture(){var catalog=new Catalog();catalog.Targets.Add(Target("test:earth","Earth",3,true));catalog.Targets.Add(Target("test:moon","Moon",4));catalog.Targets.Add(Target("test:minor","Named Minor"));return catalog;}

        [Test] public void ProfileOnlyFiltersEmptyQueryAndNeverRestrictsIdSelection(){
            var catalog=Fixture();using(var session=new ExplorationSession(catalog)){
                Assert.That(session.Page.TotalMatches,Is.EqualTo(1));
                Assert.That(session.Select(new ExplorationTargetId("test:minor")),Is.True);
                foreach(ExplorationProfile profile in Enum.GetValues(typeof(ExplorationProfile))){
                    session.SetProfile(profile);session.SetQuery("Named Minor");
                    Assert.That(session.Page.Items.Single().Id.Value,Is.EqualTo("test:minor"));
                    Assert.That(session.Current.Id.Value,Is.EqualTo("test:minor"));
                }
                session.SetQuery("test:moon");Assert.That(session.Page.Items.Single().Name,Is.EqualTo("Moon"));
            }
        }
        [Test] public void SelectBackAndForwardNeverBeginOrCancelTravel(){
            var nav=new Navigator();using(var session=new ExplorationSession(Fixture(),nav)){
                session.Select(new ExplorationTargetId("test:earth"));session.Select(new ExplorationTargetId("test:moon"));
                Assert.That(session.Execute(ExplorationCommand.Back),Is.True);Assert.That(session.Current.Id.Value,Is.EqualTo("test:earth"));
                Assert.That(session.Execute(ExplorationCommand.Forward),Is.True);Assert.That(session.Current.Id.Value,Is.EqualTo("test:moon"));
                Assert.That(nav.Begins,Is.Empty);Assert.That(nav.Cancels,Is.Zero);
            }
        }
        [Test] public void ActivatingLandableTargetsFramesThenLandsAndResetsForAnotherTarget(){
            var nav=new Navigator();using(var session=new ExplorationSession(Fixture(),nav)){
                var earth=new ExplorationTargetId("test:earth");var moon=new ExplorationTargetId("test:moon");
                Assert.That(session.ActivateTarget(earth),Is.True);
                Assert.That(session.LastActivationAction,Is.EqualTo(ExplorationAction.Frame));
                Assert.That(session.ActivateTarget(earth),Is.True);
                Assert.That(session.LastActivationAction,Is.EqualTo(ExplorationAction.Land));
                Assert.That(session.ActivateTarget(earth),Is.True);
                Assert.That(session.LastActivationAction,Is.EqualTo(ExplorationAction.Frame));
                Assert.That(session.ActivateTarget(moon),Is.True);
                Assert.That(session.LastActivationAction,Is.EqualTo(ExplorationAction.Frame));
                Assert.That(nav.Begins.Select(item=>item.action),Is.EqualTo(new[]{ExplorationAction.Frame,ExplorationAction.Land,ExplorationAction.Frame,ExplorationAction.Frame}));
            }
        }
        [Test] public void GiantPlanetActivationFallsBackToApproachWhenLandingIsUnavailable(){
            var catalog=Fixture();catalog.Targets.Add(Target("test:jupiter","Jupiter",5,kind:ExplorationTargetKind.GiantPlanet));
            var nav=new Navigator();using(var session=new ExplorationSession(catalog,nav)){
                var giant=new ExplorationTargetId("test:jupiter");
                Assert.That(session.ActivateTarget(giant),Is.True);
                Assert.That(session.LastActivationAction,Is.EqualTo(ExplorationAction.Frame));
                Assert.That(session.ActivateTarget(giant),Is.True);
                Assert.That(session.LastActivationAction,Is.EqualTo(ExplorationAction.Approach));
                Assert.That(nav.Begins.Select(item=>item.action),Is.EqualTo(new[]{ExplorationAction.Frame,ExplorationAction.Approach}));
            }
        }
        [Test] public void FrameApproachLandAndCancelUseDistinctExplicitCommands(){
            var nav=new Navigator();using(var session=new ExplorationSession(Fixture(),nav)){
                session.Select(new ExplorationTargetId("test:earth"));Assert.That(nav.Begins,Is.Empty);
                Assert.That(session.Execute(ExplorationCommand.Frame),Is.True);
                Assert.That(session.Execute(ExplorationCommand.Approach),Is.True);
                Assert.That(session.Execute(ExplorationCommand.Land),Is.True);
                Assert.That(nav.Begins.Select(item=>item.action),Is.EqualTo(new[]{ExplorationAction.Frame,ExplorationAction.Approach,ExplorationAction.Land}));
                session.Select(new ExplorationTargetId("test:minor"));Assert.That(nav.Begins.Count,Is.EqualTo(3));Assert.That(session.Moving,Is.True);
                Assert.That(session.Execute(ExplorationCommand.Cancel),Is.True);Assert.That(nav.Cancels,Is.EqualTo(1));Assert.That(session.Moving,Is.False);
                Assert.That(session.CanExecute(ExplorationCommand.Frame),Is.False,"minor選択は可能だが、この段階のnavigationはない");
            }
        }
        [Test] public void SelectionSyncAloneDoesNotBeginMovementOrAdvanceActivation(){
            var nav=new Navigator();using(var session=new ExplorationSession(Fixture(),nav)){
                Assert.That(session.Select(new ExplorationTargetId("test:earth")),Is.True);
                Assert.That(session.Current.Id.Value,Is.EqualTo("test:earth"));
                Assert.That(nav.Selections.Last().Value,Is.EqualTo("test:earth"));
                Assert.That(nav.Begins,Is.Empty);Assert.That(session.LastActivationAction,Is.Null);Assert.That(session.Moving,Is.False);
            }
        }
        [Test] public void RejectedMovementDoesNotAdvanceTheNextActivationStage(){
            var nav=new Navigator{RejectBegin=true};using(var session=new ExplorationSession(Fixture(),nav)){
                var earth=new ExplorationTargetId("test:earth");
                Assert.That(session.ActivateTarget(earth),Is.False);
                Assert.That(session.Current.Id.Value,Is.EqualTo("test:earth"));
                Assert.That(nav.Begins,Is.Empty);Assert.That(session.LastActivationAction,Is.Null);
                nav.RejectBegin=false;
                Assert.That(session.ActivateTarget(earth),Is.True);
                Assert.That(nav.Begins.Single().action,Is.EqualTo(ExplorationAction.Frame));
            }
        }
        [Test] public void UnknownIdDoesNotEraseSelectionOrForwardHistory(){
            using(var session=new ExplorationSession(Fixture())){
                session.Select(new ExplorationTargetId("test:earth"));session.Select(new ExplorationTargetId("test:moon"));session.Execute(ExplorationCommand.Back);
                Assert.That(session.Select(new ExplorationTargetId("missing")),Is.False);
                Assert.That(session.Current.Id.Value,Is.EqualTo("test:earth"));Assert.That(session.CanForward,Is.True);
                session.Select(new ExplorationTargetId("test:minor"));Assert.That(session.CanForward,Is.False);
            }
        }
        [Test] public void ClearSelectionKeepsBackHistoryAndDoesNotNavigate(){
            var nav=new Navigator();using(var session=new ExplorationSession(Fixture(),nav)){
                session.Select(new ExplorationTargetId("test:earth"));session.Select(default);
                Assert.That(session.Current,Is.Null);Assert.That(session.Execute(ExplorationCommand.Back),Is.True);
                Assert.That(session.Current.Id.Value,Is.EqualTo("test:earth"));Assert.That(nav.Begins,Is.Empty);
            }
        }
        [Test] public void PagesAreBoundedAndLastPageClampsWithoutChangingId(){
            var catalog=new Catalog();for(int i=0;i<101;i++){catalog.Targets.Add(Target("id:"+i,"Target "+i));}
            using(var session=new ExplorationSession(catalog,pageSize:32)){
                session.SetProfile(ExplorationProfile.Full);session.Select(new ExplorationTargetId("id:100"));
                Assert.That(session.Page.Items.Count,Is.EqualTo(32));Assert.That(session.Page.TotalMatches,Is.EqualTo(101));
                Assert.That(session.Matches.Count,Is.EqualTo(101));Assert.That(session.Matches[32].Id.Value,Is.EqualTo("id:32"));
                session.SetPage(999);Assert.That(session.Page.Offset,Is.EqualTo(96));Assert.That(session.Page.Items.Count,Is.EqualTo(5));
                session.SetQuery("no match");Assert.That(session.Page.TotalMatches,Is.Zero);Assert.That(session.Page.Offset,Is.Zero);
                Assert.That(session.Current.Id.Value,Is.EqualTo("id:100"));
            }
        }
        [Test] public void ViewSessionsHaveIndependentQuerySelectionAndHistory(){
            var catalog=Fixture();using(var first=new ExplorationSession(catalog))using(var second=new ExplorationSession(catalog)){
                first.SetQuery("Minor");first.Select(new ExplorationTargetId("test:minor"));
                Assert.That(second.Query,Is.Empty);Assert.That(second.Current,Is.Null);Assert.That(second.CanBack,Is.False);
                Assert.That(first.CanExecute(ExplorationCommand.Frame),Is.False,"編集Viewはnavigatorを持たない");
            }
        }
        [Test] public void CatalogOrderChangesDoNotChangeSelectedIdentity(){
            var catalog=Fixture();var reordered=Fixture();reordered.Targets.Reverse();
            using(var first=new ExplorationSession(catalog))using(var second=new ExplorationSession(reordered)){
                var id=new ExplorationTargetId("test:moon");first.Select(id);second.Select(id);
                Assert.That(first.Current.Id,Is.EqualTo(second.Current.Id));Assert.That(first.Current.Name,Is.EqualTo(second.Current.Name));
            }
        }
    }
}
