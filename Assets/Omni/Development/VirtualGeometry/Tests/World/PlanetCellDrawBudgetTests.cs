using NUnit.Framework;
using UnityEngine;
using VirtualizedGeometry;

namespace VirtualGeometry.World.Tests{
    /// <summary>
    /// 選択の上限と、描画の共有 buffer の容量の対応(<see cref="PlanetCellDrawBudget"/>)。
    /// 容量を超えた cluster は黙って捨てられ、画面に穴が開く。選ぶ Cell の数の最大 × 1 Cell の可視 index が、容量に収まること。
    /// </summary>
    public sealed class PlanetCellDrawBudgetTests{
        private const int WebGpuLimit=32*1024*1024;

        [Test]
        public void IndicesPerCell_IsTheNumberOfLeafIndicesOfTheSharedGridPage(){
            VirtualGeometryPage page=PlanarGridPage.Create();
            long leaf=0;
            for(int cluster=0;cluster<PlanarGridPage.ClusterCount;cluster++){leaf+=page.Clusters[cluster].IndexCount;}
            Assert.That(PlanarGridPage.IndicesPerCell,Is.EqualTo(27648));
            Assert.That(leaf,Is.EqualTo(PlanarGridPage.IndicesPerCell),"全 leaf の index(格子 64×64×6 と 4 辺の skirt の両面)");
        }

        [Test]
        public void TheDefaultCapacity_HoldsAboutSixHundredCells(){
            // 既定の容量(16 Mi index)で穴なく描ける Cell は約 607。Moon の TargetPixels 4(611 Cell)が境界、3(930)と 2(1796)で欠けた。
            int cells=(int)(VirtualGeometrySelectionBatch.IndexBudget/PlanarGridPage.IndicesPerCell);
            Assert.That(cells,Is.InRange(600,610));
        }

        [Test]
        public void TheSelectionBudgetOfPool3072_NeedsMoreThanTheDefaultCapacity_SoTheCapacityMustGrow(){
            // 全 demo の pool は 3072(上限 614、バランスの補正で 1.25 倍): 既定の容量では足りない。
            int budget=(int)(3072*PlanetLayerSource.SelectedCellBudgetFraction);
            Assert.That(PlanetCellDrawBudget.RequiredVisibleIndices(budget),Is.GreaterThan(VirtualGeometrySelectionBatch.IndexBudget));
            Assert.That(PlanetCellDrawBudget.RequiredVisibleIndices(budget),Is.LessThanOrEqualTo(PlanetCellDrawBudget.DesktopVisibleIndexLimit));
        }

        [Test]
        public void TheSelectionBudgetOfTheWebGpuPool_FitsTheDefaultCapacity(){
            // WebGPU の pool は 935(上限 187)。既定の容量(64 MiB)のまま足りる(WebGPU の storage buffer の binding は 128 MiB まで)。
            int budget=(int)(935*PlanetLayerSource.SelectedCellBudgetFraction);
            Assert.That(PlanetCellDrawBudget.RequiredVisibleIndices(budget),Is.LessThanOrEqualTo(VirtualGeometrySelectionBatch.IndexBudget));
            Assert.That(PlanetCellDrawBudget.ClampSelectionBudget(budget,WebGpuLimit),Is.EqualTo(budget),"上限は下げない");
        }

        [TestCase(16),TestCase(187),TestCase(614),TestCase(1800),TestCase(4915),TestCase(12288),TestCase(100000)]
        public void ClampSelectionBudget_KeepsTheLargestSelectionThatFits(int budget){
            foreach(int limit in new[]{VirtualGeometrySelectionBatch.IndexBudget,WebGpuLimit,PlanetCellDrawBudget.DesktopVisibleIndexLimit}){
                foreach(int contact in new[]{0,76}){
                    int clamped=PlanetCellDrawBudget.ClampSelectionBudget(budget,limit,contact);
                    int drawable=PlanetCellDrawBudget.MaximumDrawableCells(limit);
                    string label="budget="+budget+" limit="+limit+" contact="+contact+" clamped="+clamped+" drawable="+drawable;
                    Assert.That(clamped,Is.LessThanOrEqualTo(System.Math.Max(16,budget)),label);
                    Assert.That(clamped,Is.GreaterThanOrEqualTo(16),label);
                    if(clamped>16){Assert.That(PlanetCellDrawBudget.MaximumSelectableCells(clamped,contact),Is.LessThanOrEqualTo(drawable),"選びうる Cell が描ける数に収まる: "+label);}
                    // 収まる最大: 1 つ増やすと収まらない(または、もともと収まっている)。
                    if(clamped<budget){Assert.That(PlanetCellDrawBudget.MaximumSelectableCells(clamped+1,contact),Is.GreaterThan(drawable),"最大: "+label);}
                }
            }
        }

        [Test]
        public void TheDrawableCells_AreBoundByTheIndexBufferAndTheVisibleClusterList(){
            // 256 Mi index / 27648 = 9709 Cell。可視 cluster の一覧(1 Mi 件)は 1 Cell 96 cluster で 10922 Cell なので、index のほうが先に尽きる。
            Assert.That(PlanetCellDrawBudget.MaximumDrawableCells(PlanetCellDrawBudget.DesktopVisibleIndexLimit),Is.EqualTo(9709));
            Assert.That(PlanetCellDrawBudget.MaximumDrawableCells(int.MaxValue),Is.EqualTo(VirtualGeometrySelectionBatch.VisibleListLimit/PlanarGridPage.ClusterCount),"一覧が先に尽きる");
        }
    }
}
