using UnityEngine;

namespace VirtualGeometry.World{
    public abstract partial class PlanetLayerSource{
        [SerializeField] private PlanetLodBudgetMode lodBudgetMode=PlanetLodBudgetMode.Fixed;
        [SerializeField] private PlanetLodBudgetSignals lodBudgetSignals=PlanetLodBudgetSignals.All;
        private readonly PlanetLodBudgetController lodBudget=new PlanetLodBudgetController();
        private PlanetLodBudgetSample pendingLodBudget;
        private bool hasPendingLodBudget;
        private bool reportedNoLodBudgetSignals;
        /// <summary>既定は固定測定。変更は次のframeの最初の選択で反映する。</summary>
        public PlanetLodBudgetMode LodBudgetMode{get=>this.lodBudgetMode;set=>this.lodBudgetMode=value;}
        public PlanetLodBudgetMode ActiveLodBudgetMode{get;private set;}
        public float LodBudgetMultiplier=>(float)this.lodBudget.Multiplier;
        public float EffectiveTargetPixels=>this.targetPixels*this.LodBudgetMultiplier;
        /// <summary>同じLayerの全Cameraの予算をまとめて報告する。最初の選択後の報告は次frameへ持ち越す。欠測はnull。</summary>
        public void ReportLodBudgetSample(in PlanetLodBudgetSample sample){this.pendingLodBudget=sample;this.hasPendingLodBudget=true;}
        private int lodBudgetFrame=-1;
        private void ResetLodBudget(){this.lodBudget.Reset();this.hasPendingLodBudget=false;this.lodBudgetFrame=-1;this.ActiveLodBudgetMode=PlanetLodBudgetMode.Fixed;}
        private void PrepareLodBudget(int frame,float deltaSeconds){
            if(this.lodBudgetFrame==frame){return;}
            var sample=this.hasPendingLodBudget?this.pendingLodBudget:new PlanetLodBudgetSample(null,null,null);
            this.hasPendingLodBudget=false;this.lodBudgetFrame=frame;
            float before=this.LodBudgetMultiplier;
            // Inspector の「Everything」(-1)は全ての信号として扱う。「Nothing」(0)は見る信号が無いので、調整せず固定の倍率(1)で描き、一度だけ知らせる
            // (例外にすると描画の途中で止まり、URP の後片付けも止まって、毎フレームのエラーが続く)。
            PlanetLodBudgetMode mode=this.lodBudgetMode;
            PlanetLodBudgetSignals signals=PlanetLodBudgetController.FromSerialized(this.lodBudgetSignals);
            if(signals==0){
                if(!this.reportedNoLodBudgetSignals){
                    Debug.LogError("[VirtualGeometry] Lod Budget Signals is set to Nothing on "+this.name+"; the LOD budget stays fixed. Choose at least one signal.",this);
                    this.reportedNoLodBudgetSignals=true;
                }
                mode=PlanetLodBudgetMode.Fixed;signals=PlanetLodBudgetSignals.All;
            }else{this.reportedNoLodBudgetSignals=false;}
            this.lodBudget.Step(frame,mode,deltaSeconds,in sample,signals);
            this.ActiveLodBudgetMode=mode;
            this.selector.TargetPixels=this.EffectiveTargetPixels;
            if(before!=this.LodBudgetMultiplier){this.drawSet?.Invalidate();}
        }
    }
}
