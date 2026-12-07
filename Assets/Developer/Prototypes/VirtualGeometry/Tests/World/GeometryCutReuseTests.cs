using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using UnityEngine;
using VirtualizedGeometry;
using L=Omni.Logical;

namespace VirtualGeometry.World.Tests{
    /// <summary>
    /// 止まったカメラで、VG の描画器が選択をやり直さずに前の結果を使い回すための前提(2026-11-21)。
    /// cut は、細かくした履歴が前と同じ選択を「落ち着いた」(Stable)とし、出した要求と印を同じ順に出し直せる。惑星の source は、見え方が完全に同じときだけ同じとみなす。
    /// </summary>
    public sealed class GeometryCutReuseTests{
        private sealed class Source:IVirtualGeometryGeometrySource{
            public int Epoch=>1;
            public int CatalogCapacity=>16;
            public IReadOnlyList<int> Roots=>new[]{0};
            public VirtualGeometryPage Topology=>null;
            public VirtualGeometryGeometryGroup Describe(int id){
                L.Scalar.TryFromDouble(10,out var z);var origin=new L.Vector3(L.Scalar.Zero,L.Scalar.Zero,in z);
                return new VirtualGeometryGeometryGroup(id,id==0?-1:0,id==0?0:1,in origin,Vector3.zero,1,id==0?1:0,id==0);
            }
            public IReadOnlyList<int> Inputs(int id)=>new[]{1,2,3};
            public bool Prepare(int id,float priority)=>true;
            public Task<VirtualGeometryPagePayload> ReadAsync(int page,CancellationToken token)=>null;
            public bool TryBeginFrame(in VirtualGeometryClusterView view,Transform transform,out VirtualGeometryGeometryView frame){frame=default;return false;}
            public bool TryPlace(int id,in VirtualGeometryGeometryView frame,MaterialPropertyBlock properties,out VirtualGeometryInstancePose pose){pose=default;return false;}
            public bool IsVisible(int id,in VirtualGeometryGeometryView frame)=>true;
            public void Dispose(){}
        }

        /// <summary>出された要求と印を、順に記録する。</summary>
        private sealed class Residency:IVirtualGeometryGeometryResidency{
            public readonly HashSet<int> Ready=new HashSet<int>{0};
            public readonly List<string> Calls=new List<string>();
            public bool IsReady(int id)=>Ready.Contains(id);
            public void Request(int id,float priority){Calls.Add("R"+id+":"+priority.ToString("R"));}
            public void Touch(int id,float priority){Calls.Add("T"+id+":"+priority.ToString("R"));}
        }

        private static VirtualGeometryGeometryView View(double eyeZ=0,object placement=null){
            L.Scalar.TryFromDouble(eyeZ,out var z);var eye=new L.Vector3(L.Scalar.Zero,L.Scalar.Zero,in z);
            var cull=new VirtualGeometryCullSpace(Vector3.zero,new Plane[6],Matrix4x4.identity,0.1f,false);
            return new VirtualGeometryGeometryView(in eye,Matrix4x4.identity,cull,1,1000,0.1f,false,placement);
        }

        [Test]
        public void TheCutIsSettledOnlyWhenEveryRequestedInputIsResident(){
            var source=new Source();var residency=new Residency();var cut=new VirtualGeometryGeometryCut();var view=View();
            cut.Select(source,in view,residency,2,0.1f,16);
            Assert.That(cut.Settled,Is.False,"置換入力 1〜3 が常駐していない間は、待ちがある");
            residency.Ready.Add(1);residency.Ready.Add(2);cut.Select(source,in view,residency,2,0.1f,16);
            Assert.That(cut.Settled,Is.False,"1 つでも欠けていれば、待ちがある");
            residency.Ready.Add(3);cut.Select(source,in view,residency,2,0.1f,16);
            Assert.That(cut.Settled,Is.True,"全部常駐すれば、落ち着く");
            residency.Ready.Remove(0);cut.Select(source,in view,residency,2,0.1f,16);
            Assert.That(cut.Settled,Is.False,"根が常駐していなければ、落ち着かない");
        }

        [Test]
        public void TheCutIsStableOnlyAfterTheRefinementHistoryRepeats(){
            var source=new Source();var view=View();
            // 置換入力が揃っている: 最初の選択で根を細かくし(履歴が 空 → 根)、2 回目で履歴が同じになる
            var ready=new Residency();ready.Ready.UnionWith(new[]{1,2,3});var cut=new VirtualGeometryGeometryCut();
            cut.Select(source,in view,ready,2,0.1f,16);
            Assert.That(cut.Selected,Is.EquivalentTo(new[]{1,2,3}),"根を置換入力へ細かくした");
            Assert.That(cut.Stable,Is.False,"最初の選択は、細かくした履歴が前(空)と違う");
            cut.Select(source,in view,ready,2,0.1f,16);
            Assert.That(cut.Stable,Is.True,"同じ見え方・同じ常駐で選び直すと、履歴が同じになる");
            Assert.That(cut.Settled,Is.True);
            // 置換入力を待ち続ける(GPU の枠が満杯の場合など): 待ちは残るが、2 回目からは履歴が同じ
            var waiting=new Residency();var waitingCut=new VirtualGeometryGeometryCut();
            waitingCut.Select(source,in view,waiting,2,0.1f,16);waitingCut.Select(source,in view,waiting,2,0.1f,16);
            Assert.That(waitingCut.Settled,Is.False,"置換入力を待っている");
            Assert.That(waitingCut.Stable,Is.True,"待っていても、同じ入力なら選び直しても同じ結果");
            // 根が常駐していなければ、選択そのものができないので落ち着かない
            waiting.Ready.Remove(0);waitingCut.Select(source,in view,waiting,2,0.1f,16);
            Assert.That(waitingCut.Stable,Is.False,"根が常駐していなければ、落ち着かない");
        }

        [Test]
        public void ReplayRepeatsTheSameRequestsAndTouchesInOrder(){
            var source=new Source();var residency=new Residency();residency.Ready.UnionWith(new[]{1,2,3});
            var cut=new VirtualGeometryGeometryCut();var view=View();
            cut.Select(source,in view,residency,2,0.1f,16);
            Assert.That(cut.Settled,Is.True);
            var selected=new List<string>(residency.Calls);
            Assert.That(selected,Is.Not.Empty);
            Assert.That(cut.RecordedCalls,Is.EqualTo(selected.Count));
            residency.Calls.Clear();cut.Replay(residency);
            Assert.That(residency.Calls,Is.EqualTo(selected),"出し直しは、選択で出したのと同じ要求・印を同じ順に出す");
        }

        [Test]
        public void ThePlanetSourceTreatsOnlyAnIdenticalViewAsTheSame(){
            var cull=new VirtualGeometryCullSpace(Vector3.zero,new Plane[6],Matrix4x4.identity,0.1f,false);
            object Placement(double z){L.Scalar.TryFromDouble(z,out var s);var local=new L.Vector3(L.Scalar.Zero,L.Scalar.Zero,in s);return new PlanetPlacementFrame(in local,Matrix4x4.identity,Vector3.zero,1,cull);}
            var a=View(5,Placement(5));var b=View(5,Placement(5));
            Assert.That(PlanetMeshGeometrySource.SameViewOf(in a,in b),Is.True,"目の位置・行列・倍率が全部同じなら同じ");
            var moved=View(5.000001,Placement(5.000001));
            Assert.That(PlanetMeshGeometrySource.SameViewOf(in a,in moved),Is.False,"目が少しでも動けば違う");
            var noPlacement=View(5);
            Assert.That(PlanetMeshGeometrySource.SameViewOf(in a,in noPlacement),Is.False,"惑星の配置の情報が無ければ、同じとはみなさない");
        }
    }
}
