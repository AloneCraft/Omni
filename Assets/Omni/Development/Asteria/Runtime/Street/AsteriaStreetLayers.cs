using System;
using System.Collections.Generic;
using Omni.VirtualObject;

namespace Omni.Asteria{
    /// <summary>
    /// 層の資源の作成（段の Prepare が呼ぶ）。実物（AsteriaStreet）はメッシュ（<see cref="AsteriaStreetLayerBuild"/>）を作り終えた後、チャンクの GameObject も予算の中で作る
    /// （GameObject の作成は 1 つ数 ms かかり、段の切り替えのフレームにまとめると 100 ms を超えたため）。
    /// </summary>
    public interface IAsteriaStreetLayerSource{
        /// <summary>層を描ける（メッシュと GameObject がそろった）か。</summary>
        bool IsLayerReady(AsteriaStreetLayer layer);
        /// <summary>予算の中で層の作成を 1 歩以上進める。</summary>
        void StepLayer(AsteriaStreetLayer layer,AsteriaStreetBudget budget);
        int LayerTriangles(AsteriaStreetLayer layer);
        long LayerBytes(AsteriaStreetLayer layer);
    }

    /// <summary>層の描画の登録先（実物は AsteriaStreet が BRG へ、試験は偽物が記録する）。</summary>
    public interface IAsteriaStreetLayerHost{
        /// <summary>層のメッシュを描き始める（BRG へ登録する）。</summary>
        void ShowLayer(AsteriaStreetLayer layer);
        /// <summary>層を描くのをやめる（BRG から外す。メッシュは残す）。</summary>
        void HideLayer(AsteriaStreetLayer layer);
    }

    /// <summary>
    /// 夜の通りの層の参照の数（計画書「E4 の設計」の 2: 段は置き換えではなく積み増し）。段（<see cref="AsteriaStreetTier"/>）の Show が層を <see cref="Acquire"/> し、Hide が <see cref="Release"/> する。
    /// 層は参照の数が 0 → 1 のときだけ登録し、1 → 0 のときだけ外す。VirtualObjectController が「新の Show → 旧の Hide」を呼んでも、共有の層は外れも登録し直しもしない
    /// （穴（旧を外して新が未着）と二重描画を構造でなくす）。
    /// 浮きの防止: 層は支える層（<see cref="AsteriaStreetLayout.Supports"/>）が描かれているときだけ登録する。欠けていれば例外（Fail Closed。段は切り替わらず今の段のまま）。
    /// </summary>
    public sealed class AsteriaStreetLayers{
        private readonly IAsteriaStreetLayerHost host;
        private readonly int[] references=new int[Enum.GetValues(typeof(AsteriaStreetLayer)).Length];

        public AsteriaStreetLayers(IAsteriaStreetLayerHost host){this.host=host??throw new ArgumentNullException(nameof(host));}

        /// <summary>層 layer の参照の数。</summary>
        public int References(AsteriaStreetLayer layer)=>this.references[(int)layer];
        /// <summary>層が描かれているか。</summary>
        public bool IsShown(AsteriaStreetLayer layer)=>this.references[(int)layer]>0;
        /// <summary>登録・解除の回数（診断。段の往復で共有の層が登録し直されないことの確認）。</summary>
        public int ShowCalls{get;private set;}
        public int HideCalls{get;private set;}

        /// <summary>層の参照を 1 つ増やす（0 → 1 なら支えを確かめてから登録する）。</summary>
        public void Acquire(AsteriaStreetLayer layer){
            int i=(int)layer;
            if(this.references[i]==0){
                foreach(AsteriaStreetLayer support in AsteriaStreetLayout.Supports(layer)){
                    if(this.references[(int)support]==0){throw new InvalidOperationException("層 "+layer+" を支える層 "+support+" が描かれていません（浮きを防ぐため登録しません）。");}
                }
                this.host.ShowLayer(layer);
                this.ShowCalls++;
            }
            this.references[i]++;
        }

        /// <summary>層の参照を 1 つ減らす（1 → 0 なら外す）。支える側の層が先に外れることはない（段は支えの後に登録し、逆順に外す）。</summary>
        public void Release(AsteriaStreetLayer layer){
            int i=(int)layer;
            if(this.references[i]<=0){throw new InvalidOperationException("層 "+layer+" は描かれていません。");}
            this.references[i]--;
            if(this.references[i]==0){
                this.host.HideLayer(layer);
                this.HideCalls++;
            }
        }

        /// <summary>描かれている層の支えがすべて描かれているか（不変条件の検査）。</summary>
        public bool SupportsHold(){
            foreach(AsteriaStreetLayer layer in Enum.GetValues(typeof(AsteriaStreetLayer))){
                if(this.references[(int)layer]==0){continue;}
                foreach(AsteriaStreetLayer support in AsteriaStreetLayout.Supports(layer)){
                    if(this.references[(int)support]==0){return false;}
                }
            }
            return true;
        }
    }

    /// <summary>
    /// 夜の通りの段 1 つ（Virtual Object の表現）。段 k は段 0〜k の層の集合（<see cref="AsteriaStreetLayout.TierLayers"/>）。
    /// IsReady = すべての層の資源（メッシュと GameObject）ができている。Prepare = できていない層を下の段から、通り全体で共有する予算の中で作る。
    /// Show = 層を支えの順に Acquire（途中で失敗したらこの呼び出しで増やした分を戻して例外。VirtualObjectController が今の段を描き続ける）。Hide = 逆順に Release。
    /// </summary>
    public sealed class AsteriaStreetTier:IVirtualRepresentation{
        private readonly int tier;
        private readonly AsteriaStreetLayers layers;
        private readonly IAsteriaStreetLayerSource source;
        private readonly Func<AsteriaStreetBudget> budget;
        private readonly List<AsteriaStreetLayer> members=new();
        private bool shown;

        public AsteriaStreetTier(int tier,AsteriaStreetLayers layers,IAsteriaStreetLayerSource source,Func<AsteriaStreetBudget> budget){
            this.tier=tier;this.layers=layers;this.source=source;this.budget=budget;
            for(int t=0;t<=tier;t++){this.members.AddRange(AsteriaStreetLayout.TierLayers(t));}
        }

        public int Tier=>this.tier;
        public IReadOnlyList<AsteriaStreetLayer> Members=>this.members;
        public bool IsShown=>this.shown;
        public bool IsReady{get{
            if(this.shown){return true;}
            foreach(AsteriaStreetLayer l in this.members){if(!this.source.IsLayerReady(l)){return false;}}
            return true;
        }}

        /// <summary>直近の Prepare の時間（ミリ秒）。</summary>
        public double LastPrepareMilliseconds{get;private set;}

        public void Prepare(){
            if(this.IsReady){return;}
            AsteriaStreetBudget b=this.budget();
            double before=b.Used;
            foreach(AsteriaStreetLayer l in this.members){
                if(b.Exhausted){break;}
                if(this.source.IsLayerReady(l)){continue;}
                this.source.StepLayer(l,b);
                // 1 回に 1 層ずつ（メッシュ化を 1 フレームに重ねない）
                break;
            }
            this.LastPrepareMilliseconds=b.Used-before;
        }

        public void Show(){
            if(this.shown){return;}
            if(!this.IsReady){throw new InvalidOperationException("夜の通りの段 "+this.tier+" のメッシュを作っていません。");}
            int acquired=0;
            try{
                foreach(AsteriaStreetLayer l in this.members){this.layers.Acquire(l);acquired++;}
            }catch{
                for(int i=acquired-1;i>=0;i--){this.layers.Release(this.members[i]);}
                throw;
            }
            this.shown=true;
        }

        public void Hide(){
            if(!this.shown){return;}
            for(int i=this.members.Count-1;i>=0;i--){this.layers.Release(this.members[i]);}
            this.shown=false;
        }

        public int TriangleCount{get{int sum=0;foreach(AsteriaStreetLayer l in this.members){sum+=this.source.LayerTriangles(l);}return sum;}}
        public long ByteCount{get{long sum=0;foreach(AsteriaStreetLayer l in this.members){sum+=this.source.LayerBytes(l);}return sum;}}
    }
}
