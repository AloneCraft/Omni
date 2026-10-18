using System;
using System.Collections.Generic;
using VirtualGeometry.World;

namespace Omni.VirtualObject{
    /// <summary>
    /// VG の地形（R1）を 1 つの段の表現として包む。描くのは VG 自身（Cell を選んで描く）なので、Show / Hide は描くものを作らず、
    /// 「この段が望まれている」という印だけを持つ。つなぐのは準備の状態:
    /// IsReady = 必要な Cell（<c>required</c> が返す <see cref="PlanetCellKey"/>）がすべて <see cref="IPlanetCellResidency"/> に常駐していること。
    /// Prepare は、常駐していない Cell の生成を要求する（優先度は <c>priority</c>）。描いている間は <see cref="OnFrame"/> で Cell を退避させない（Touch）。
    /// 必要な Cell が 1 つも無いとき（空の列）は、待つものが無いので常に準備できている。
    /// </summary>
    public sealed class VgCellRepresentation:IVirtualRepresentation,IVirtualRepresentationFrame{
        /// <summary>1 つの Cell の三角形の数の既定（64 × 64 の quad、各 2 三角形）。</summary>
        public const int DefaultTrianglesPerCell=2*64*64;

        private readonly IPlanetCellResidency residency;
        private readonly Func<IReadOnlyList<PlanetCellKey>> required;
        private readonly float priority;
        private readonly int trianglesPerCell;
        private bool shown;

        public VgCellRepresentation(IPlanetCellResidency residency,Func<IReadOnlyList<PlanetCellKey>> required,float priority=1f,int trianglesPerCell=DefaultTrianglesPerCell){
            this.residency=residency??throw new ArgumentNullException(nameof(residency));
            this.required=required??throw new ArgumentNullException(nameof(required));
            this.priority=priority;this.trianglesPerCell=trianglesPerCell;
        }

        /// <summary>必要な Cell が 1 つでも欠けているとき、その数（診断用）。</summary>
        public int MissingCellCount{get{
            IReadOnlyList<PlanetCellKey> keys=this.required();
            int missing=0;
            for(int i=0;i<keys.Count;i++){
                PlanetCellKey key=keys[i];
                if(!this.residency.IsReady(in key)){missing++;}
            }
            return missing;
        }}

        public bool IsReady=>this.MissingCellCount==0;
        public bool IsShown=>this.shown;

        /// <summary>必要な Cell の数 × 1 Cell の三角形（見積もり。VG が実際に描く数ではない）。</summary>
        public int TriangleCount=>this.required().Count*this.trianglesPerCell;

        /// <summary>VG の pool が持つので、この表現は資源を持たない。</summary>
        public long ByteCount=>0;

        public void Prepare(){
            IReadOnlyList<PlanetCellKey> keys=this.required();
            for(int i=0;i<keys.Count;i++){
                PlanetCellKey key=keys[i];
                if(!this.residency.IsReady(in key)){this.residency.Request(in key,this.priority);}
            }
        }

        public void Show(){
            if(!this.IsReady){throw new InvalidOperationException("VG の Cell が常駐する前に、VG の地形の表現を Show しました。");}
            this.shown=true;
            this.TouchAll();
        }

        public void Hide(){
            this.shown=false;
        }

        /// <summary>描いている間、必要な Cell を退避させず、欠けた Cell は要求し直す。</summary>
        public void OnFrame(){
            if(!this.shown){return;}
            this.TouchAll();
            this.Prepare();
        }

        private void TouchAll(){
            IReadOnlyList<PlanetCellKey> keys=this.required();
            for(int i=0;i<keys.Count;i++){
                PlanetCellKey key=keys[i];
                this.residency.Touch(in key);
            }
        }
    }
}
