using System.Reflection;
using NUnit.Framework;
using UnityEngine;

namespace VirtualGeometry.World.Tests{
    /// <summary>UnityのComponent境界。オフラインではコンパイルだけ行う。</summary>
    public sealed class PlanetLodBudgetLayerTests{
        [Test]
        public void LayerKeepsBasePixelsAndFreezesItsEffectiveSelectionThresholdWithinTheFrame(){
            var go=new GameObject("VG budget component test");go.SetActive(false);
            try{
                var source=go.AddComponent<PlanetHeightTerrainSource>();source.Configure(PlanetZeroHeightProvider.Instance,128,6,4);
                var selector=new PlanetCellSelector(128,0,64,6,2);
                typeof(PlanetLayerSource).GetField("selector",BindingFlags.Instance|BindingFlags.NonPublic).SetValue(source,selector);
                var prepare=typeof(PlanetLayerSource).GetMethod("PrepareLodBudget",BindingFlags.Instance|BindingFlags.NonPublic);
                var high=new PlanetLodBudgetSample(4,4,4);source.LodBudgetMode=PlanetLodBudgetMode.Adaptive;source.ReportLodBudgetSample(in high);
                prepare.Invoke(source,new object[]{1,1f});Assert.That(source.TargetPixels,Is.EqualTo(4));Assert.That(source.EffectiveTargetPixels,Is.EqualTo(8));Assert.That(selector.TargetPixels,Is.EqualTo(8));Assert.That(source.ActiveLodBudgetMode,Is.EqualTo(PlanetLodBudgetMode.Adaptive));
                source.LodBudgetMode=PlanetLodBudgetMode.Fixed;prepare.Invoke(source,new object[]{1,1f});Assert.That(selector.TargetPixels,Is.EqualTo(8),"別Camera/passが同じframeの閾値を変更しない");
                prepare.Invoke(source,new object[]{2,1f});Assert.That(source.TargetPixels,Is.EqualTo(4));Assert.That(source.EffectiveTargetPixels,Is.EqualTo(4));Assert.That(selector.TargetPixels,Is.EqualTo(4));Assert.That(source.ActiveLodBudgetMode,Is.EqualTo(PlanetLodBudgetMode.Fixed));
            }finally{Object.DestroyImmediate(go);}
        }
    }
}
