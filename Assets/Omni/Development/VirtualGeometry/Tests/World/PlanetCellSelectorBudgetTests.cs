using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using LogicalScalar=Omni.Logical.Scalar;
using LogicalVector3=Omni.Logical.Vector3;

namespace VirtualGeometry.World.Tests{
    /// <summary>
    /// 選ぶ Cell の数の上限（<see cref="PlanetCellSelector.MaximumSelectedCells"/>）: 上限を超える細分化をしない（その Cell を描いて子を要求しない）。
    /// WebGPU の VG の pool は 935 スロットで、平面の遠方が必要とする Cell の集合を収められず、細分化の要求が割り当てられないまま階層 7 で固まった（README の WebGPU の節）。
    /// 上限が働かないとき（0、または十分大きい）は、これまでと同じ選択になる。
    /// </summary>
    public sealed class PlanetCellSelectorBudgetTests{
        private const float Extent=33554432f;

        private sealed class Residency:IPlanetCellResidency{
            public readonly Dictionary<PlanetCellKey,float> Requested=new Dictionary<PlanetCellKey,float>();
            public bool IsReady(in PlanetCellKey key){return true;}
            public void Request(in PlanetCellKey key,float priority){this.Requested[key]=priority;}
            public void Touch(in PlanetCellKey key){}
            public bool TryGetBounds(in PlanetCellKey key,out Vector3 offset,out float radius){offset=default;radius=0;return false;}
        }

        private static PlanetSelectionView View(Vector3 camera){
            Assert.That(LogicalVector3.TryFromFloat3(camera,out LogicalVector3 local),Is.True);
            Assert.That(LogicalScalar.TryFromFloat(Extent*0.5f,out LogicalScalar radius),Is.True);
            return new PlanetSelectionView(in local,in radius,Matrix4x4.identity,camera,1,null,772,0.03f,false,true);
        }

        private static List<PlanetCellKey> Select(int budget,out Residency residency,int maximumLevel=17){
            PlanetCellSelector selector=PlanetCellSelector.CreatePlane(Extent,0f,64,maximumLevel,2);
            selector.TargetPixels=16;selector.MaximumSelectedCells=budget;
            residency=new Residency();
            var output=new List<PlanetCellKey>();
            selector.Select(View(new Vector3(0,1.4f,0)),residency,null,output,new HashSet<PlanetCellKey>());
            return output;
        }

        [Test]
        public void WithoutABudget_TheSelectionRefinesDeeplyAroundTheCamera(){
            List<PlanetCellKey> selected=Select(0,out _);
            int deepest=0;foreach(PlanetCellKey key in selected){deepest=System.Math.Max(deepest,key.Level);}
            Assert.That(deepest,Is.GreaterThanOrEqualTo(12),"カメラの足元は細かい階層まで選ぶ");
            Assert.That(selected.Count,Is.GreaterThan(40));
        }

        [Test]
        public void ABudgetLargerThanTheSelection_ChangesNothing(){
            List<PlanetCellKey> free=Select(0,out _);
            List<PlanetCellKey> roomy=Select(100000,out _);
            Assert.That(roomy,Is.EquivalentTo(free));
        }

        [Test]
        public void ASmallBudget_KeepsTheSelectionWithinTheBudget_AndDoesNotRequestChildrenBeyondIt(){
            const int budget=60;
            List<PlanetCellKey> free=Select(0,out _);
            Assert.That(free.Count,Is.GreaterThan(budget),"前提: 上限が無ければ上限より多く選ぶ");
            List<PlanetCellKey> limited=Select(budget,out Residency residency);
            Assert.That(limited.Count,Is.LessThanOrEqualTo(budget+budget/4+4),"上限（バランスの補正は上限の 1.25 倍まで）");
            Assert.That(limited.Count,Is.GreaterThan(0));
            // 要求した Cell（まだ無い子）の数も、上限の 4 倍を超えない（上限を超えて子を要求しない）
            Assert.That(residency.Requested.Count,Is.LessThanOrEqualTo(4*(budget+budget/4+4)));
        }

        [Test]
        public void ASmallBudget_StillCoversTheWholeVisiblePlane_WithCoarserCells(){
            List<PlanetCellKey> limited=Select(60,out _);
            // 選んだ Cell が覆う面積の合計は、上限が無いときと同じ（平面は 1 点でも欠けない: 子 4 つを 1 つの親に替えるだけ）
            double Area(List<PlanetCellKey> keys){double sum=0;foreach(PlanetCellKey key in keys){sum+=System.Math.Pow(4,-key.Level);}return sum;}
            double free=Area(Select(0,out _));
            Assert.That(Area(limited),Is.EqualTo(free).Within(1e-9),"覆う面積は同じ");
        }

        [Test]
        public void TheBudgetOfAPoolIsAFractionOfItsSlots(){
            Assert.That(PlanetLayerSource.SelectedCellBudgetFraction,Is.GreaterThan(0.1f).And.LessThan(0.5f),"葉の約 1.4 倍と生成中の分が pool に要るので、半分未満");
            // WebGPU の pool（935）では、遠方の面が必要とする葉（約 150）より大きく、resident の見積もり（上限 × 1.4 + 生成中）が pool に収まる
            int webGpuBudget=(int)(935*PlanetLayerSource.SelectedCellBudgetFraction);
            Assert.That(webGpuBudget,Is.GreaterThan(152));
            Assert.That(webGpuBudget*1.25*1.4,Is.LessThan(935),"バランスの余裕を含めても resident の見積もりが pool に収まる");
        }
    }
}
