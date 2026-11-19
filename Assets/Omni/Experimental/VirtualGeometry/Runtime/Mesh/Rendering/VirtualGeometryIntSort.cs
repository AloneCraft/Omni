using System.Collections.Generic;

namespace VirtualizedGeometry{
    /// <summary>
    /// 毎フレーム呼ぶ経路のための、ヒープ確保をしない整数の並べ替え。
    /// List&lt;int&gt;.Sort() は、並び順に関係なく呼び出しごとに比較用の部品を 1 つ確保する
    /// (実測: 64 回の呼び出しで 64 回の GC.Alloc)ので、その場で並べ替える自前の実装を使う。
    /// </summary>
    internal static class VirtualGeometryIntSort{
        /// <summary>昇順に並べ替える(その場・安定ではない・O(n log n)のヒープソート)。</summary>
        internal static void SortAscending(List<int> list){
            int count=list.Count;
            for(int start=count/2-1;start>=0;start--){SiftDown(list,start,count);}
            for(int end=count-1;end>0;end--){int top=list[0];list[0]=list[end];list[end]=top;SiftDown(list,0,end);}
        }
        private static void SiftDown(List<int> list,int root,int count){
            int value=list[root];
            while(true){
                int child=root*2+1;if(child>=count){break;}
                if(child+1<count&&list[child+1]>list[child]){child++;}
                if(list[child]<=value){break;}
                list[root]=list[child];root=child;
            }
            list[root]=value;
        }
    }
}
