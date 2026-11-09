using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace VirtualGeometry.World{
    /// <summary>実snapshotのGPU誤差を使い、分割と不足要求の両方を容量内で優先採用する。</summary>
    internal static class PlanetGpuPriorityDispatch{
        internal const int StateWords=12;
        internal static void Record(CommandBuffer command,ComputeShader priority,ComputeShader frontier,int count,
            GraphicsBuffer evaluations,GraphicsBuffer decisions,GraphicsBuffer state,GraphicsBuffer histogram,
            GraphicsBuffer prefixes,GraphicsBuffer sums,GraphicsBuffer offsets){
            int blocks=(count+255)/256;
            if(command==null||priority==null||frontier==null||count<1||count>131072||
                evaluations==null||evaluations.count<count||evaluations.stride!=48||decisions==null||decisions.count<count||decisions.stride!=16||
                state==null||state.count<StateWords||state.stride!=4||histogram==null||histogram.count<16||histogram.stride!=4||
                prefixes==null||prefixes.count<count||prefixes.stride!=8||sums==null||sums.count<blocks||sums.stride!=8||offsets==null||offsets.count<blocks||offsets.stride!=8){throw new ArgumentException("Invalid GPU priority resources");}
            command.SetComputeIntParam(priority,"_PriorityCount",count);
            var kernels=new Dictionary<string,int>(8);
            void Bind(string name,params string[] names){
                int k=priority.FindKernel(name);
                kernels.Add(name,k);
                foreach(string resource in names){
                    GraphicsBuffer buffer;
                    switch(resource){
                        case "_PriorityState":buffer=state;break;case "_PriorityEvaluations":buffer=evaluations;break;
                        case "_PriorityDecisions":buffer=decisions;break;case "_PriorityHistogram":buffer=histogram;break;
                        case "_PriorityPrefixes":buffer=prefixes;break;case "_PriorityBlockSums":buffer=sums;break;
                        case "_PriorityBlockOffsets":buffer=offsets;break;default:throw new ArgumentException(resource);
                    }
                    command.SetComputeBufferParam(priority,k,resource,buffer);
                }
            }
            // bindingとkernelの解決は1回だけ。histogramの各桁で繰り返さない。
            Bind("Initialize","_PriorityState");Bind("ResetHistogram","_PriorityHistogram");
            Bind("Histogram","_PriorityHistogram","_PriorityState","_PriorityEvaluations","_PriorityDecisions");
            Bind("ChooseDigit","_PriorityHistogram","_PriorityState");
            Bind("ScanTies","_PriorityState","_PriorityEvaluations","_PriorityDecisions","_PriorityPrefixes","_PriorityBlockSums");
            Bind("ScanTieBlocks","_PriorityState","_PriorityBlockSums","_PriorityBlockOffsets");
            Bind("Filter","_PriorityState","_PriorityEvaluations","_PriorityDecisions","_PriorityPrefixes","_PriorityBlockOffsets");
            Bind("RestoreTotals","_PriorityState");
            void Dispatch(string name,int groups){command.DispatchCompute(priority,kernels[name],groups,1,1);}
            for(int mode=0;mode<2;mode++){
                command.SetComputeIntParam(priority,"_PriorityMode",mode);
                Dispatch("Initialize",1);
                for(int shift=28;shift>=0;shift-=4){
                    command.SetComputeIntParam(priority,"_PriorityShift",shift);
                    Dispatch("ResetHistogram",1);
                    Dispatch("Histogram",blocks);
                    Dispatch("ChooseDigit",1);
                }
                Dispatch("ScanTies",blocks);
                Dispatch("ScanTieBlocks",1);
                Dispatch("Filter",(count+63)/64);
            }
            // 元の順序を保つscatterの位置だけを再計算する。candidate/要求の全件sortはしない。
            command.SetComputeIntParam(frontier,"_PlanetInputCount",count);
            int scan=frontier.FindKernel("LocalScan"),block=frontier.FindKernel("BlockScan");
            command.SetComputeBufferParam(frontier,scan,"_PlanetEvaluations",evaluations);command.SetComputeBufferParam(frontier,scan,"_PlanetLocalPrefixes",prefixes);command.SetComputeBufferParam(frontier,scan,"_PlanetBlockSums",sums);
            command.DispatchCompute(frontier,scan,blocks,1,1);
            command.SetComputeBufferParam(frontier,block,"_PlanetBlockSums",sums);command.SetComputeBufferParam(frontier,block,"_PlanetBlockOffsets",offsets);command.SetComputeBufferParam(frontier,block,"_PlanetSelectionState",state);
            command.DispatchCompute(frontier,block,1,1,1);
            Dispatch("RestoreTotals",1);
        }
    }
}
