using System;
using System.Collections.Generic;
using UnityEngine;

namespace VirtualGeometry.World{
    /// <summary>
    /// 1 Camera・1 Layerの共有index描画資源。頂点poolとcluster boundsはLayerから借り、この所有者は解放しない。
    /// RenderGraphへは同じbufferを1回だけimportし、cull書込み→draw読取りの依存を明示する必要がある。
    /// </summary>
    public sealed partial class PlanetIndexedBatch:IDisposable{
        public PlanetClusterTopology Topology{get;}
        public int PoolCapacity{get;}
        public int SelectedCapacity{get;}
        public int SelectedCount{get;private set;}
        public GraphicsBuffer GridIndices{get;private set;}
        public GraphicsBuffer SkirtIndices{get;private set;}
        public GraphicsBuffer SelectedSlots{get;private set;}
        public GraphicsBuffer CellRecords{get;private set;}
        public GraphicsBuffer VisibleClusters{get;private set;}
        public GraphicsBuffer Arguments{get;private set;}
        public GraphicsBuffer DummyTerrainWords{get;private set;}
        public GraphicsBuffer DummyTerrainStorage{get;private set;}
        public int SkirtVisibleBase=>checked(SelectedCount*Topology.GridClusterCount);
        public long OwnedBufferBytes{get;}
        private readonly HashSet<int> uniqueSlots=new HashSet<int>();
        private readonly PlanetClusterRecord[] compactRecords;
        private readonly int[] selectedSnapshot;
        private bool disposed;
        private int retainedReaders;
        private sealed class BufferRetention:IDisposable{
            private PlanetIndexedBatch owner;
            internal BufferRetention(PlanetIndexedBatch owner){this.owner=owner;}
            public void Dispose(){var current=owner;if(current==null){return;}owner=null;current.retainedReaders--;current.ReleaseRetiredBuffers();}
        }
        internal IDisposable RetainBuffers(){
            if(disposed){throw new ObjectDisposedException(nameof(PlanetIndexedBatch));}
            if(retainedReaders==int.MaxValue){throw new InvalidOperationException("Indexed buffer reader count exhausted");}
            retainedReaders++;return new BufferRetention(this);
        }


        /// <summary>単一bindingの上限。頂点pool等の別の制約と合わせて、選択側の上限を決める。</summary>
        public static int MaximumSelectedCells(int n,long maximumStorageBufferBytes){
            var topology=new PlanetClusterTopology(n);
            if(maximumStorageBufferBytes<4){return 0;}
            long perSelected=Math.Max(PlanetClusterRecord.Stride,topology.ClusterCount*4L);
            long maximum=maximumStorageBufferBytes/perSelected;
            return (int)Math.Min(maximum,int.MaxValue);
        }

        /// <summary>1軸65535 groupを超える候補も、2次元dispatchで切り捨てず走査する。</summary>
        internal static void CullDispatchGroups(int candidates,out int x,out int y){
            if(candidates<0){throw new ArgumentOutOfRangeException(nameof(candidates));}
            if(candidates==0){x=0;y=0;return;}
            long groups=((long)candidates+63)/64;x=(int)Math.Min(65535,groups);y=(int)((groups+x-1)/x);
        }

        public PlanetIndexedBatch(int n,int poolCapacity,int selectedCapacity,long maximumStorageBufferBytes){
            Topology=new PlanetClusterTopology(n);
            if(poolCapacity<1){throw new ArgumentOutOfRangeException(nameof(poolCapacity));}
            if(selectedCapacity<1||selectedCapacity>poolCapacity||selectedCapacity>MaximumSelectedCells(n,maximumStorageBufferBytes)){
                throw new ArgumentOutOfRangeException(nameof(selectedCapacity));
            }
            PoolCapacity=poolCapacity;SelectedCapacity=selectedCapacity;
            compactRecords=new PlanetClusterRecord[selectedCapacity];
            selectedSnapshot=new int[selectedCapacity];
            int candidates=checked(selectedCapacity*Topology.ClusterCount);
            OwnedBufferBytes=(PlanetClusterTopology.GridIndexCount+PlanetClusterTopology.SkirtIndexCount)*2L+
                selectedCapacity*4L+selectedCapacity*(long)PlanetClusterRecord.Stride+candidates*4L+40+68;
            try{
                GridIndices=new GraphicsBuffer(GraphicsBuffer.Target.Index,PlanetClusterTopology.GridIndexCount,2);
                SkirtIndices=new GraphicsBuffer(GraphicsBuffer.Target.Index,PlanetClusterTopology.SkirtIndexCount,2);
                GridIndices.SetData(PlanetClusterTopology.CreateGridIndices());
                SkirtIndices.SetData(PlanetClusterTopology.CreateSkirtIndices());
                SelectedSlots=new GraphicsBuffer(GraphicsBuffer.Target.Structured,selectedCapacity,4);
                CellRecords=new GraphicsBuffer(GraphicsBuffer.Target.Structured,selectedCapacity,PlanetClusterRecord.Stride);
                VisibleClusters=new GraphicsBuffer(GraphicsBuffer.Target.Structured,candidates,4);
                Arguments=new GraphicsBuffer(GraphicsBuffer.Target.IndirectArguments|GraphicsBuffer.Target.Raw,10,4);
                // 初回は何も描かない。毎回のcull前にもReset kernelを必ず実行する。
                Arguments.SetData(new uint[]{384,0,0,0,0,96,0,0,0,0});
                DummyTerrainWords=new GraphicsBuffer(GraphicsBuffer.Target.Structured,1,4);DummyTerrainWords.SetData(new uint[1]);
                DummyTerrainStorage=new GraphicsBuffer(GraphicsBuffer.Target.Structured,1,64);DummyTerrainStorage.SetData(new PlanetTerrainStorageRecord[1]);
            }catch{Dispose();throw;}
        }

        /// <summary>Graph記録前の入力転送。重複slotは候補数の上限保証を壊すため拒否する。</summary>
        public void Upload(int[] selected,int count,PlanetClusterRecord[] records){
            if(disposed){throw new ObjectDisposedException(nameof(PlanetIndexedBatch));}
            if(retainedReaders!=0){throw new InvalidOperationException("Cannot replace indexed inputs while GPU readers retain them");}
            GatherRecords(PoolCapacity,selected,count,records,compactRecords,uniqueSlots);
            if(count>0){Array.Copy(selected,selectedSnapshot,count);SelectedSlots.SetData(selectedSnapshot,0,0,count);CellRecords.SetData(compactRecords,0,0,count);}
            SelectedCount=count;
        }

        /// <summary>prepass等の独立bufferへ同じ確定済み入力を送る。重複検査/gatherを二度行わず、GPU書込み先は共有しない。</summary>
        public void UploadFrom(PlanetIndexedBatch source){
            if(disposed){throw new ObjectDisposedException(nameof(PlanetIndexedBatch));}
            if(retainedReaders!=0){throw new InvalidOperationException("Cannot replace indexed inputs while GPU readers retain them");}
            if(source==null){throw new ArgumentNullException(nameof(source));}
            if(source.disposed){throw new ObjectDisposedException(nameof(source));}
            if(ReferenceEquals(source,this)){return;}
            if(source.PoolCapacity!=PoolCapacity||source.Topology.CellQuads!=Topology.CellQuads||source.SelectedCount>SelectedCapacity){throw new ArgumentException("Incompatible batch snapshot.",nameof(source));}
            int count=source.SelectedCount;
            if(count>0){
                Array.Copy(source.selectedSnapshot,selectedSnapshot,count);Array.Copy(source.compactRecords,compactRecords,count);
                SelectedSlots.SetData(selectedSnapshot,0,0,count);CellRecords.SetData(compactRecords,0,0,count);
            }
            SelectedCount=count;
        }

        /// <summary>疎なpool slotを選択順の密なrecordへ写す。検査を終えてから出力を書き換える。</summary>
        internal static void GatherRecords(int poolCapacity,int[] selected,int count,PlanetClusterRecord[] records,PlanetClusterRecord[] destination,HashSet<int> uniqueSlots){
            if(selected==null||records==null||destination==null||uniqueSlots==null){throw new ArgumentNullException();}
            if(poolCapacity<1||count<0||count>destination.Length||count>selected.Length){throw new ArgumentOutOfRangeException(nameof(count));}
            if(records.Length<poolCapacity){throw new ArgumentException("全resident slotを参照できるrecord配列が必要です。",nameof(records));}
            uniqueSlots.Clear();
            for(int i=0;i<count;i++){
                int slot=selected[i];
                if((uint)slot>=(uint)poolCapacity||!uniqueSlots.Add(slot)){
                    throw new ArgumentException("選択slotが範囲外または重複しています。",nameof(selected));
                }
            }
            for(int i=0;i<count;i++){destination[i]=records[selected[i]];}
        }

        public void Dispose(){
            if(disposed){return;}disposed=true;SelectedCount=0;uniqueSlots.Clear();ReleaseRetiredBuffers();
        }
        private void ReleaseRetiredBuffers(){
            if(!disposed||retainedReaders!=0){return;}
            GridIndices?.Dispose();GridIndices=null;SkirtIndices?.Dispose();SkirtIndices=null;
            SelectedSlots?.Dispose();SelectedSlots=null;CellRecords?.Dispose();CellRecords=null;
            VisibleClusters?.Dispose();VisibleClusters=null;
            if(!drawDiagnosticInFlight){Arguments?.Dispose();Arguments=null;}
            DummyTerrainWords?.Dispose();DummyTerrainWords=null;DummyTerrainStorage?.Dispose();DummyTerrainStorage=null;
        }
    }
}
