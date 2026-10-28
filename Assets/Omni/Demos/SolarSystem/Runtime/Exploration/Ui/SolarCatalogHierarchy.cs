using System;
using System.Collections.Generic;
using Omni.Exploration;

namespace Omni.SolarSystem.Exploration.Ui{
    /// <summary>現在ページに必要な祖先だけを加え、親の欠損・循環を表示上 sun へ接続する。</summary>
    public static class SolarCatalogHierarchy{
        public sealed class Node{
            public ExplorationTarget Target{get;internal set;}
            public readonly List<Node> Children=new List<Node>();
        }
        public static Node Build(IExplorationSession session,ExplorationTargetId sun){
            if(session==null)throw new ArgumentNullException(nameof(session));
            return Build(session,sun,session.Page.Items);
        }
        /// <summary>指定対象と必要な祖先から表示用階層を作る。</summary>
        public static Node Build(IExplorationSession session,ExplorationTargetId sun,IReadOnlyList<ExplorationTarget> targets){
            if(session==null)throw new ArgumentNullException(nameof(session));
            if(targets==null)throw new ArgumentNullException(nameof(targets));
            if(!session.TryGetTarget(sun,out var rootTarget))throw new InvalidOperationException("Sun is absent from catalog.");
            var ordered=new List<ExplorationTargetId>();var nodes=new Dictionary<ExplorationTargetId,Node>();
            void Add(ExplorationTarget target){if(!nodes.ContainsKey(target.Id)){nodes.Add(target.Id,new Node{Target=target});ordered.Add(target.Id);}}
            Add(rootTarget);
            foreach(var item in targets){
                var trail=new List<ExplorationTarget>();var seen=new HashSet<ExplorationTargetId>();var current=item;
                while(current!=null&&current.Id!=sun&&seen.Add(current.Id)){
                    trail.Add(current);
                    if(current.Parent.IsEmpty||!session.TryGetTarget(current.Parent,out current))break;
                }
                for(int i=trail.Count-1;i>=0;i--)Add(trail[i]);
            }
            var parents=new Dictionary<ExplorationTargetId,ExplorationTargetId>();
            foreach(var id in ordered){
                if(id==sun)continue;var p=nodes[id].Target.Parent;
                parents[id]=p.IsEmpty||!nodes.ContainsKey(p)?sun:p;
            }
            // 各循環に含まれる辺だけを sun に向け、子からその既知親への関係は維持。
            foreach(var start in ordered){
                if(start==sun)continue;var path=new List<ExplorationTargetId>();var indexes=new Dictionary<ExplorationTargetId,int>();var current=start;
                while(current!=sun&&parents.TryGetValue(current,out var parent)){
                    if(indexes.TryGetValue(current,out int cycle)){for(int i=cycle;i<path.Count;i++)parents[path[i]]=sun;break;}
                    indexes[current]=path.Count;path.Add(current);current=parent;
                }
            }
            foreach(var id in ordered){if(id!=sun)nodes[parents[id]].Children.Add(nodes[id]);}
            return nodes[sun];
        }
    }
}
