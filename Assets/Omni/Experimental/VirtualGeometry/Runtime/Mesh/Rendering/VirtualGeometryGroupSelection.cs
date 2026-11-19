using System;
using System.Collections.Generic;
using System.IO;

namespace VirtualizedGeometry{
    /// <summary>通常meshのDAGと実行時供給の疎な階層が共有する、groupの入出力・常駐・投影誤差。</summary>
    internal interface IVirtualGeometryGroupGraph{
        IReadOnlyList<int> CoarseToFine{get;}
        int OutputCount(int group);
        int OutputId(int group,int output);
        int Consumer(int group,int output);
        int InputCount(int group);
        int Input(int group,int input);
        bool IsRoot(int group);
        bool IsResident(int group);
        float ScreenError(int group);
        void Feedback(int group,float priority,bool missing);
    }
    internal sealed class VirtualGeometryGroupCut{
        internal readonly List<int> Groups=new List<int>(),Outputs=new List<int>(),Refined=new List<int>();
    }
    /// <summary>消費者の閉包、可変数の置換入力、未準備時の粗い被覆を共通の規則で選択する。呼ぶたびに新しい結果を返す(CPU 参照・テスト向け)。</summary>
    internal static class VirtualGeometryGroupSelection{
        internal static VirtualGeometryGroupCut Select(IVirtualGeometryGroupGraph graph,float target,float hysteresis,ISet<int> previous)=>new VirtualGeometryGroupSelector().Select(graph,target,hysteresis,previous);
    }
    /// <summary>
    /// <see cref="VirtualGeometryGroupSelection"/> と同じ規則で、入れ物(集合・結果の List)を保持して使い回す選択器。
    /// 毎フレーム・Camera ごとに呼ばれる cut の選択で、フレームごとに集合や List を作り直さない。
    /// 返す結果は同じ物で、次の <see cref="Select"/> まで有効(呼び出し側はすぐに使い切る)。main thread 専用。
    /// </summary>
    internal sealed class VirtualGeometryGroupSelector{
        private readonly HashSet<int> refined=new HashSet<int>(),selected=new HashSet<int>();
        private readonly VirtualGeometryGroupCut result=new VirtualGeometryGroupCut();
        internal VirtualGeometryGroupCut Select(IVirtualGeometryGroupGraph graph,float target,float hysteresis,ISet<int> previous){
            if(graph==null||!float.IsFinite(target)||target<0||!float.IsFinite(hysteresis)||hysteresis<0||hysteresis>=1){throw new ArgumentException("Invalid group selection context.");}
            refined.Clear();selected.Clear();result.Groups.Clear();result.Outputs.Clear();result.Refined.Clear();
            // IReadOnlyList を foreach で回すと、列挙子が毎回ヒープに確保される。番号で回す。
            var order=graph.CoarseToFine;
            for(int g=0;g<order.Count;g++){
                int group=order[g];
                bool reached=true;
                for(int output=0;output<graph.OutputCount(group)&&reached;output++){
                    int consumer=graph.Consumer(group,output);if(consumer>=0&&!refined.Contains(consumer)){reached=false;}
                }
                int count=graph.InputCount(group);bool ready=count>0;
                for(int input=0;input<count&&ready;input++){ready=graph.IsResident(graph.Input(group,input));}
                float error=graph.ScreenError(group);
                bool wants=count>0&&VirtualGeometryReplacement.WantsRefinement(error,target,hysteresis,previous!=null&&previous.Contains(group));
                if(reached){
                    if(graph.IsRoot(group)){graph.Feedback(group,error,false);}
                    if(wants){for(int input=0;input<count;input++){int producer=graph.Input(group,input);graph.Feedback(producer,error,!graph.IsResident(producer));}}
                }
                if(reached&&wants&&ready){refined.Add(group);}
            }
            for(int g=0;g<order.Count;g++){
                int group=order[g];
                if(refined.Contains(group)){continue;}
                for(int output=0;output<graph.OutputCount(group);output++){
                    int consumer=graph.Consumer(group,output);
                    if(consumer>=0&&!refined.Contains(consumer)){continue;}
                    if(!graph.IsResident(group)){throw new InvalidDataException("A selected group has no prepared representation or fallback.");}
                    selected.Add(group);result.Outputs.Add(graph.OutputId(group,output));
                }
            }
            result.Groups.AddRange(selected);VirtualGeometryIntSort.SortAscending(result.Groups);VirtualGeometryIntSort.SortAscending(result.Outputs);
            result.Refined.AddRange(refined);VirtualGeometryIntSort.SortAscending(result.Refined);return result;
        }
    }
}
