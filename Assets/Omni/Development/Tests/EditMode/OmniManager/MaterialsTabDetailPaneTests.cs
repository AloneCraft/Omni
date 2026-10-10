using NUnit.Framework;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// Omni ManagerのMaterialsタブで、選択内容に依存しない詳細ペイン高と
    /// 上端ドラッグによるサイズ変更境界を検証します。
    /// </summary>
    [TestFixture]
    public sealed class MaterialsTabDetailPaneTests
    {
        [Test]
        public void DetailsPane_StartsAtStableDefaultHeight()
        {
            var tab=new MaterialsTab();

            Assert.That(
                tab.DetailsHeightForTesting,
                Is.EqualTo(MaterialsTab.DefaultDetailsHeight));
        }

        [TestCase(-40f,260f)]
        [TestCase(40f,180f)]
        public void DetailsPane_VerticalDragResizesFromTopEdge(
            float verticalDelta,float expectedHeight)
        {
            float result=MaterialsTab.CalculateDetailsHeightAfterDrag(
                MaterialsTab.DefaultDetailsHeight,verticalDelta);

            Assert.That(result,Is.EqualTo(expectedHeight));
        }

        [Test]
        public void DetailsPane_DragHeightStaysWithinVisibleBounds()
        {
            float expanded=MaterialsTab.CalculateDetailsHeightAfterDrag(
                MaterialsTab.DefaultDetailsHeight,-10000f);
            float collapsed=MaterialsTab.CalculateDetailsHeightAfterDrag(
                MaterialsTab.DefaultDetailsHeight,10000f);

            Assert.That(expanded,Is.EqualTo(MaterialsTab.MaximumDetailsHeight));
            Assert.That(collapsed,Is.EqualTo(MaterialsTab.MinimumDetailsHeight));
        }
    }
}
