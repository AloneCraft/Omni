using System;
using System.Collections.Generic;
using BigInteger=System.Numerics.BigInteger;
using NUnit.Framework;
using UnityEngine;
using LogicalScalar=Omni.Logical.Scalar;
using LogicalVector3=Omni.Logical.Vector3;
using Vector3=UnityEngine.Vector3;

namespace VirtualGeometry.World.Tests{
    /// <summary>cullingを無効にして球全体の被覆を厳密に数える。画像の穴率ではなく選択集合の不変条件。</summary>
    public sealed class PlanetBudgetCoverageTests{
        private sealed class Residency:IPlanetCellResidency{
            public bool Delayed;
            public int Requests;
            public bool IsReady(in PlanetCellKey key)=>!Delayed||key.Level<=2||key.ChildIndex!=3;
            public void Request(in PlanetCellKey key,float priority){Requests++;}
            public void Touch(in PlanetCellKey key){}
            public bool TryGetBounds(in PlanetCellKey key,out Vector3 offset,out float radius){offset=default;radius=0;return false;}
        }
        [TestCase(8,PlanetErrorMetric.QuadSize,1f)] [TestCase(8,PlanetErrorMetric.QuadSize,2f)] [TestCase(8,PlanetErrorMetric.QuadSize,4f)]
        [TestCase(8,PlanetErrorMetric.ProjectedArea,1f)] [TestCase(8,PlanetErrorMetric.ProjectedArea,2f)] [TestCase(8,PlanetErrorMetric.ProjectedArea,4f)]
        [TestCase(64,PlanetErrorMetric.QuadSize,1f)] [TestCase(64,PlanetErrorMetric.QuadSize,2f)] [TestCase(64,PlanetErrorMetric.QuadSize,4f)]
        [TestCase(64,PlanetErrorMetric.ProjectedArea,1f)] [TestCase(64,PlanetErrorMetric.ProjectedArea,2f)] [TestCase(64,PlanetErrorMetric.ProjectedArea,4f)]
        public void AdaptiveAndFixedThresholdsKeepAReadyAntichainWithinTheDrawBudget(int n,PlanetErrorMetric metric,float basePixels){
            const float radius=1737400;const int budget=96;
            LogicalScalar.TryFromFloat(radius,out var r);LogicalScalar.TryFromFloat(1.7f,out var altitude);LogicalScalar.TryAdd(in r,in altitude,out var y);
            var camera=new LogicalVector3(default,y,default);
            var view=new PlanetSelectionView(in camera,in r,Matrix4x4.identity,Vector3.zero,1,null,691.6f,.03f,false,false);
            foreach(bool delayed in new[]{false,true}){
                var selector=new PlanetCellSelector(radius,0,n,PlanetCellFrame.MaximumLevel,2){MaximumSelectedCells=budget,ErrorMetric=metric,Hysteresis=.1f};
                var residency=new Residency{Delayed=delayed};var controller=new PlanetLodBudgetController();var high=new PlanetLodBudgetSample(2,1.1,1.2);
                var history=new HashSet<PlanetCellKey>();var scratch=new HashSet<PlanetCellKey>();var output=new List<PlanetCellKey>();
                for(int frame=0;frame<3;frame++){
                    double multiplier=controller.Step(frame,frame==2?PlanetLodBudgetMode.Fixed:PlanetLodBudgetMode.Adaptive,.25,in high);
                    selector.TargetPixels=basePixels*(float)multiplier;selector.Select(in view,residency,history,output,scratch);(history,scratch)=(scratch,history);
                    var chosen=new HashSet<PlanetCellKey>(output);Assert.That(chosen.Count,Is.EqualTo(output.Count));Assert.That(output.Count,Is.LessThanOrEqualTo(PlanetCellDrawBudget.MaximumSelectableCells(budget)));
                    var area=new BigInteger[6];foreach(var key in output){
                        Assert.That(residency.IsReady(in key),Is.True,"未準備の子を描かない");
                        area[key.Face]+=BigInteger.One<<(2*(96-key.Level));var ancestor=key;
                        while(ancestor.Level>0){ancestor=ancestor.Parent();Assert.That(chosen.Contains(ancestor),Is.False,"親と子を重ねて被覆を数えない");}
                    }
                    for(int face=0;face<6;face++){Assert.That(area[face],Is.EqualTo(BigInteger.One<<192),"子が揃わなければ準備済みの親で各面を覆う");}
                }
                if(delayed){Assert.That(residency.Requests,Is.GreaterThan(0),"生成待ちの分岐を実際に通る");}
            }
        }
    }
}
