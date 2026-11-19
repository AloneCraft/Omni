using System;
using System.Collections.Generic;
using UnityEngine;

namespace VirtualizedGeometry{
    /// <summary>明示indexの全語が一致する時だけGPU bufferを共有する。形状・格子・LODの種類を仮定しない。</summary>
    internal static class VirtualGeometrySharedIndexTemplates{
        internal sealed class Lease:IDisposable{
            private Entry entry;
            internal GraphicsBuffer Buffer=>entry?.Buffer;
            internal Lease(Entry entry){this.entry=entry;}
            public void Dispose(){var current=entry;entry=null;if(current==null||--current.Owners>0){return;}current.Buffer.Dispose();VirtualGeometryGpuBudget.Release(current.Bytes);entries.Remove(current);}
        }
        internal sealed class Entry{
            internal ulong Hash;internal uint[] Indices;internal GraphicsBuffer Buffer;internal int Owners;internal long Bytes;
        }
        private static readonly List<Entry> entries=new List<Entry>();
        internal static int Count=>entries.Count;
        internal static long Bytes{get{long total=0;foreach(var entry in entries){total+=entry.Bytes;}return total;}}
        internal static Lease Acquire(uint[] indices){
            if(indices==null||indices.Length==0||indices.Length%3!=0){throw new ArgumentException("A complete explicit index template is required.");}
            ulong hash=14695981039346656037UL;foreach(uint index in indices){hash=unchecked((hash^index)*1099511628211UL);}
            foreach(var entry in entries){
                if(entry.Hash!=hash||entry.Indices.Length!=indices.Length){continue;}bool same=true;
                for(int i=0;i<indices.Length;i++){if(entry.Indices[i]!=indices[i]){same=false;break;}}
                if(same){entry.Owners++;return new Lease(entry);}
            }
            long bytes=checked((long)indices.Length*4);
            if(!VirtualGeometryGpuBudget.TryReserve(bytes,bytes,out long reserved)){throw new InvalidOperationException("The shared index template exceeds the geometry budget.");}
            GraphicsBuffer buffer=null;
            try{
                buffer=new GraphicsBuffer(GraphicsBuffer.Target.Structured,indices.Length,4);buffer.SetData(indices);
                var entry=new Entry{Hash=hash,Indices=(uint[])indices.Clone(),Buffer=buffer,Owners=1,Bytes=reserved};entries.Add(entry);return new Lease(entry);
            }catch{buffer?.Dispose();VirtualGeometryGpuBudget.Release(reserved);throw;}
        }
    }
}
