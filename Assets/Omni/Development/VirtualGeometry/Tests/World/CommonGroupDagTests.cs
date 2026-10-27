using System.Collections.Generic;
using NUnit.Framework;
using VirtualizedGeometry;

namespace VirtualGeometry.World.Tests{
    /// <summary>複数の消費者へ出力するDAGの部分置換と、Cameraごとの履歴分離を共通選択器で検証する。</summary>
    public sealed class CommonGroupDagTests{
        private sealed class Graph:IVirtualGeometryGroupGraph{
            internal readonly HashSet<int> Ready=new HashSet<int>{0,1,2,3,4};
            internal bool SecondRoot=true;
            internal readonly List<(int group,bool missing)> Requests=new List<(int,bool)>();
            public IReadOnlyList<int> CoarseToFine=>new[]{4,3,2,1,0};
            public int OutputCount(int group)=>group==2?2:1;
            public int OutputId(int group,int output)=>group==2?2+output:group>=3?group+1:group;
            public int Consumer(int group,int output)=>group<2?2:group==2?3+output:-1;
            public int InputCount(int group)=>group<2?0:group==2?2:1;
            public int Input(int group,int input)=>group==2?input:2;
            public bool IsRoot(int group)=>group>=3;
            public bool IsResident(int group)=>Ready.Contains(group);
            public float ScreenError(int group)=>group==4&&!SecondRoot?0:group>=2?10:0;
            public void Feedback(int group,float priority,bool missing){Requests.Add((group,missing));}
        }
        [Test]
        public void AProducerWaitsForEveryConsumerAndDrawsOnlyTheReachedOutput(){
            var graph=new Graph{SecondRoot=false};var cut=VirtualGeometryGroupSelection.Select(graph,1,.1f,null);
            Assert.That(cut.Refined,Is.EqualTo(new[]{3}));Assert.That(cut.Outputs,Is.EqualTo(new[]{2,5}));
        }
        [Test]
        public void MissingFinePagesKeepTheCompletePreparedMiddleRepresentation(){
            var graph=new Graph();graph.Ready.Remove(1);var cut=VirtualGeometryGroupSelection.Select(graph,1,.1f,null);
            Assert.That(cut.Refined,Is.EqualTo(new[]{3,4}));Assert.That(cut.Outputs,Is.EqualTo(new[]{2,3}));Assert.That(graph.Requests,Does.Contain((1,true)));
            graph.Ready.Add(1);cut=VirtualGeometryGroupSelection.Select(graph,1,.1f,null);Assert.That(cut.Outputs,Is.EqualTo(new[]{0,1}));
        }
        [Test]
        public void AnUnavailableMiddlePagePreservesBothRoots(){
            var graph=new Graph();graph.Ready.Remove(2);var cut=VirtualGeometryGroupSelection.Select(graph,1,.1f,null);Assert.That(cut.Outputs,Is.EqualTo(new[]{4,5}));
        }
        [Test]
        public void TheExistingMeshAdapterRetainsItsFallbackCycleAndHysteresisContracts(){
            var existing=new VirtualizedGeometry.Tests.VirtualGeometryHierarchyTests();
            existing.Selection_FallsBackToTheCoarseGroupWhenAnyInputPageIsMissing();existing.Selection_RejectsAGroupThatListsItselfAsAnInput();existing.Selection_UsesHysteresisWithoutBreakingTheCut();
        }
    }
}
