using System;
using Omni.Exploration;
using Omni.SolarSystem.Ephemeris;
using UnityEngine;

namespace Omni.SolarSystem.Exploration{
    /// <summary>詳細32とSMB1のIDを同じ明示移動commandへ接続する。小天体の地表providerは準備されるまで拒否する。</summary>
    public sealed class SolarCatalogNavigator:IExplorationNavigator{
        private readonly SolarSystemDirector director;
        private readonly Action selectionApplied;
        private readonly SolarExplorationCatalog catalog;
        public SolarCatalogNavigator(SolarSystemDirector director,Action selectionApplied=null,SolarExplorationCatalog catalog=null){this.director=director;this.selectionApplied=selectionApplied;this.catalog=catalog;}
        private bool Ready=>Application.isPlaying&&this.director!=null&&this.director.Started;
        public bool Moving=>this.Ready&&this.director.CatalogNavigationMoving;
        public static bool TryBody(ExplorationTarget target,out SolarBody body){
            body=default;
            if(target==null||target.LegacyBody<0||target.LegacyBody>=SolarBodies.Count){return false;}
            body=(SolarBody)target.LegacyBody;return target.Id==SolarExplorationCatalog.IdOf(body);
        }
        public void Select(ExplorationTarget target){
            if(!this.Ready){this.selectionApplied?.Invoke();return;}
            if(TryBody(target,out SolarBody body)){this.director.Select(body);this.selectionApplied?.Invoke();return;}
            this.director.Select(null);
            SolarMinorBodySystem minor=this.director.MinorBodies;
            if(minor!=null){minor.Selected=target!=null&&target.MinorRow>=0&&target.MinorRow<minor.Count?target.MinorRow:-1;}
            this.selectionApplied?.Invoke();
        }
        public bool CanBegin(ExplorationTarget target,ExplorationAction action){
            if(!this.Ready){return false;}
            if(!TryBody(target,out SolarBody body)){return (action==ExplorationAction.Frame||action==ExplorationAction.Approach)&&this.director.CanNavigateCatalogMinor(this.catalog,target);}
            switch(action){case ExplorationAction.Frame:return true;case ExplorationAction.Approach:return true;case ExplorationAction.Land:return this.director.CanLand(body);default:return false;}
        }
        public bool Begin(ExplorationTarget target,ExplorationAction action){
            if(!this.CanBegin(target,action)){return false;}
            if(!TryBody(target,out SolarBody body)){return this.director.BeginCatalogMinorNavigation(this.catalog,target,action);}
            switch(action){case ExplorationAction.Frame:this.director.BeginCatalogFrame(body);break;case ExplorationAction.Approach:this.director.BeginCatalogCloseView(body);break;case ExplorationAction.Land:this.director.BeginLanding(body);break;default:return false;}
            return true;
        }
        public void Cancel(){if(this.Ready){this.director.CancelCatalogNavigation();}}
    }
}
