using System;
using System.Collections.Generic;

namespace VirtualGeometry.World{
    /// <summary>GPUの優先採用の独立なCPU sort参照。通常frameの選択には使用しない。</summary>
    internal static class PlanetGpuErrorPriority{
        internal static bool[] Admit(ReadOnlySpan<float> errors,ReadOnlySpan<bool> eligible,int capacity){
            if(errors.Length!=eligible.Length||capacity<0){throw new ArgumentException("Invalid error priority inputs");}
            var values=errors.ToArray();var order=new List<int>();
            for(int i=0;i<values.Length;i++){
                if(!float.IsFinite(values[i])||values[i]<0){throw new ArgumentException("Priority errors must be finite and nonnegative");}
                if(eligible[i]){order.Add(i);}
            }
            order.Sort((a,b)=>{int compare=values[b].CompareTo(values[a]);return compare!=0?compare:a.CompareTo(b);});
            var chosen=new bool[values.Length];for(int i=0;i<Math.Min(capacity,order.Count);i++){chosen[order[i]]=true;}return chosen;
        }
    }
}
