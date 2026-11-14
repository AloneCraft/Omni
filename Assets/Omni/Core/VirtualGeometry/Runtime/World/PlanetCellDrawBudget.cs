using System;
using UnityEngine;
using UnityEngine.Rendering;
using VirtualizedGeometry;

namespace VirtualGeometry.World{
    /// <summary>
    /// 惑星・平面の Cell を VG で描くときの、選ぶ Cell の数の上限(<see cref="PlanetCellSelector.MaximumSelectedCells"/>)と、描画の容量の対応。
    /// 描く Cell は階層選択で簡略化されず(<see cref="PlanarGridPage"/>)、1 Cell が <see cref="PlanarGridPage.IndicesPerCell"/> 個の可視 index を要る。
    /// 描画の共有 buffer(<see cref="VirtualGeometrySelectionBatch"/>)の容量は固定で、超えた cluster は黙って捨てられ、画面に穴(背景の黒)が開く
    /// (2026-10-23: 既定の容量 16 Mi index は約 607 Cell。Moon の TargetPixels 4 は 611 Cell で境界、3 は 930 Cell で約 5 %、2 は 1796 Cell で 36 % が欠けた)。
    /// 選択の上限と容量を別々に決めると、上限の方が大きいときに穴が開くので、ここで一緒に決める:
    /// 選択の上限から、選びうる Cell の数の最大(<see cref="MaximumSelectableCells"/>)を求め、描画の容量をそれ以上にする。
    /// 機器の上限(<see cref="VisibleIndexLimit"/>)を超えるときは、描画の容量を上限にして、選択の上限を下げる(粗い親を描き続ける。穴にはしない)。
    /// </summary>
    public static class PlanetCellDrawBudget{
        /// <summary>WebGPU の 1 つの storage buffer の binding の上限(既定の maxStorageBufferBindingSize、128 MiB)。</summary>
        private const long WebGpuBindingBytes=128L*1024*1024;
        /// <summary>WebGPU 以外の可視 index の容量の上限(index の数。256 Mi = 1 GiB)。</summary>
        public const int DesktopVisibleIndexLimit=256*1024*1024;
        /// <summary>1 Cell が可視 cluster の一覧に積む cluster の数(最粗の group の出力 = leaf の写し)。</summary>
        private const int ListClustersPerCell=PlanarGridPage.ClusterCount;

        /// <summary>この機器で使える可視 index の容量の上限(index の数)。</summary>
        public static int VisibleIndexLimit(){
            if(SystemInfo.graphicsDeviceType==GraphicsDeviceType.WebGPU){return (int)(WebGpuBindingBytes/sizeof(uint));}
            return DesktopVisibleIndexLimit;
        }

        /// <summary>
        /// 選択の上限 selectionBudget のとき、1 回の選択が選びうる Cell の数の最大。細分化の本体は上限、バランスの補正は上限の 1.25 倍まで、
        /// 接地の領域の Cell(contactCells 個。上限の対象外。精度の約束のため)はその外。
        /// </summary>
        public static int MaximumSelectableCells(int selectionBudget,int contactCells=0){
            if(selectionBudget<=0){return 0;}
            return checked(selectionBudget+selectionBudget/4+4+Math.Max(0,contactCells));
        }

        /// <summary>cells 個の Cell を全部描くのに要る可視 index の数。</summary>
        public static long VisibleIndicesFor(long cells){
            return cells*PlanarGridPage.IndicesPerCell;
        }

        internal static long VisibleIndicesFor(long cells,VirtualGeometryGridLayout layout)=>cells*layout.SlotIndexCount;

        internal static int RequiredVisibleIndices(int selectionBudget,int contactCells,VirtualGeometryGridLayout layout)=>
            (int)Math.Min(VisibleIndicesFor(MaximumSelectableCells(selectionBudget,contactCells),layout),int.MaxValue);

        internal static int MaximumDrawableCells(int visibleIndexLimit,VirtualGeometryGridLayout layout){
            long byIndices=visibleIndexLimit/layout.SlotIndexCount;
            long byList=VirtualGeometrySelectionBatch.VisibleListLimit/PlanarGridPage.ClusterCountFor(layout);
            return (int)Math.Max(0,Math.Min(byIndices,byList));
        }

        internal static int ClampSelectionBudget(int selectionBudget,int visibleIndexLimit,int contactCells,VirtualGeometryGridLayout layout){
            int drawable=MaximumDrawableCells(visibleIndexLimit,layout),target=Math.Max(16,selectionBudget),budget=target;
            if(MaximumSelectableCells(budget,contactCells)<=drawable){return budget;}
            budget=Math.Clamp((int)((drawable-4-contactCells)/1.25),16,target);
            while(budget>16&&MaximumSelectableCells(budget,contactCells)>drawable){budget--;}
            while(budget<target&&MaximumSelectableCells(budget+1,contactCells)<=drawable){budget++;}
            return budget;
        }

        /// <summary>選択の上限 selectionBudget の選択を、穴なく描くのに要る可視 index の容量(int の上限で打ち切る)。</summary>
        public static int RequiredVisibleIndices(int selectionBudget,int contactCells=0){
            return (int)Math.Min(VisibleIndicesFor(MaximumSelectableCells(selectionBudget,contactCells)),int.MaxValue);
        }

        /// <summary>1 回に描ける Cell の数の上限(可視 index の容量 visibleIndexLimit と、可視 cluster の一覧の容量から)。</summary>
        public static int MaximumDrawableCells(int visibleIndexLimit){
            long byIndices=visibleIndexLimit/PlanarGridPage.IndicesPerCell;
            long byList=VirtualGeometrySelectionBatch.VisibleListLimit/ListClustersPerCell;
            return (int)Math.Max(0,Math.Min(byIndices,byList));
        }

        /// <summary>
        /// 選択の上限を、描ける Cell の数(<see cref="MaximumDrawableCells"/>)に収まる最大の値に下げる(収まっていれば selectionBudget のまま)。最小は 16。
        /// </summary>
        public static int ClampSelectionBudget(int selectionBudget,int visibleIndexLimit,int contactCells=0){
            int drawable=MaximumDrawableCells(visibleIndexLimit);
            int budget=Math.Max(16,selectionBudget);
            if(MaximumSelectableCells(budget,contactCells)<=drawable){return budget;}
            // MaximumSelectableCells は単調増加。1.25 倍の分を見込んだ値から、ちょうど収まる最大へ合わせる(16 未満には下げない)。
            int target=budget;
            budget=Math.Clamp((int)((drawable-4-contactCells)/1.25),16,target);
            while(budget>16&&MaximumSelectableCells(budget,contactCells)>drawable){budget--;}
            while(budget<target&&MaximumSelectableCells(budget+1,contactCells)<=drawable){budget++;}
            return budget;
        }

        /// <summary>
        /// 選択の上限 selectionBudget を機器の上限に収めた値を返し、page の可視 index の容量をそれに合わせて広げる(page が null なら選択の上限だけ)。
        /// 既定の容量(<see cref="VirtualGeometrySelectionBatch.IndexBudget"/>)で足りるときは何も変えない。
        /// </summary>
        internal static int Apply(object owner,int selectionBudget,VirtualGeometryGpuPage page,int contactCells=0){
            int limit=VisibleIndexLimit();
            int budget=ClampSelectionBudget(selectionBudget,limit,contactCells);
            if(page!=null){page.RequireVisibleIndexBudget(owner,RequiredVisibleIndices(budget,contactCells),limit);}
            return budget;
        }

        internal static int Apply(object owner,int selectionBudget,VirtualGeometryGpuPage page,int contactCells,VirtualGeometryGridLayout layout){
            int limit=VisibleIndexLimit();
            int budget=ClampSelectionBudget(selectionBudget,limit,contactCells,layout);
            if(page!=null){page.RequireVisibleIndexBudget(owner,RequiredVisibleIndices(budget,contactCells,layout),limit);}
            return budget;
        }
    }
}
