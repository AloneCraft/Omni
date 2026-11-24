using System;
using System.Collections.Generic;
using Unity.Collections;
using Unity.Jobs;

namespace PcgWfc.Pcg{
    /// <summary>部品の実行の仕方。</summary>
    public enum PcgExecutionMode{
        /// <summary>呼んだスレッドでその場で流す(Web 版のようにスレッドが使えない環境、テスト、一番簡単な使い方)。</summary>
        Inline,
        /// <summary>Job として出し、終わるのを次の Step で確かめる(画面の更新を止めない)。</summary>
        Worker,
    }

    /// <summary>1 つの区画を作るときの共通の値。部品と Job に渡す。</summary>
    public struct PcgContext{
        /// <summary>細かさの段を問わず、すべての点を使う段(一番簡単な使い方で使う)。</summary>
        public const int AllLevels=int.MaxValue;
        public GenerationKey Key;
        public RegionId Region;
        public RegionBounds Bounds;
        public int Level=>Region.Level;
    }

    /// <summary>部品が受け渡す入れ物。生成器が持ち、区画ごとに使い回す。</summary>
    public struct PcgBuffers{
        public PointSet Points;
        public NativeList<PcgInstance> Instances;
        /// <summary>部品が見つけた失敗の数(場が有限でない値を返した等)。部品ごとに 0 に戻す。</summary>
        public NativeReference<int> Failures;
    }

    /// <summary>
    /// PCG の部品。Id は部品ごとに決めた固定の番号で、乱数の起点に混ぜる。並び順ではないので、
    /// グラフに部品を足したり並べ替えたりしても、他の部品の乱数は変わらない。
    /// </summary>
    public abstract class PcgNode{
        public uint Id{get;}
        protected PcgNode(uint id){Id=id;}
        /// <summary>
        /// 部品を流す。inline なら、その場で流して default を返す。そうでなければ Job を出して、その handle を返す。
        /// 入れ物の大きさを変える準備(容量の確保)は、Job を出す前にここで行う。
        /// </summary>
        internal abstract JobHandle Schedule(in PcgContext context,PcgBuffers buffers,bool inline);
        /// <summary>Failures が 0 でなかったときの理由。</summary>
        internal virtual string FailureReason=>GetType().Name+"(Id="+Id+"): 場が有限でない値を返しました。";
        public override string ToString()=>GetType().Name+"#"+Id;
    }

    /// <summary>部品を順につないだもの。部品の番号の重複は、組み立てるときにエラーにする。</summary>
    public sealed class PcgGraph{
        private readonly PcgNode[] nodes;
        public PcgGraph(params PcgNode[] nodes){
            if(nodes==null||nodes.Length==0){throw new ArgumentException("部品が 1 つもありません。",nameof(nodes));}
            var ids=new HashSet<uint>();
            foreach(PcgNode node in nodes){
                if(node==null){throw new ArgumentNullException(nameof(nodes),"部品に null があります。");}
                if(!ids.Add(node.Id)){throw new ArgumentException("部品の番号が重複しています: "+node.Id,nameof(nodes));}
            }
            this.nodes=(PcgNode[])nodes.Clone();
        }
        public IReadOnlyList<PcgNode> Nodes=>nodes;
    }
}
