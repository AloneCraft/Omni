using System;
using UnityEngine;

namespace VirtualGeometry.World{
    /// <summary>1 viewのbatchとanchor/frontier等。Disposeは新規利用を止め、最後のtokenまでGPU資源を保持する。</summary>
    internal sealed class PlanetGpuViewResources:IDisposable{
        internal readonly PlanetIndexedBatch Batch;
        private readonly GraphicsBuffer[] inputs;private int readers;private bool retired;
        internal bool IsDisposed{get;private set;}
        internal PlanetGpuViewResources(PlanetIndexedBatch batch,params GraphicsBuffer[] inputs){
            Batch=batch??throw new ArgumentNullException(nameof(batch));this.inputs=inputs==null?Array.Empty<GraphicsBuffer>():(GraphicsBuffer[])inputs.Clone();
            for(int i=0;i<this.inputs.Length;i++){
                var b=this.inputs[i];if(b==null||!b.IsValid()){throw new ArgumentException("Invalid view input buffer");}
                for(int j=0;j<i;j++){if(ReferenceEquals(this.inputs[j],b)){throw new ArgumentException("Duplicate view input ownership");}}
                if(ReferenceEquals(b,Batch.GridIndices)||ReferenceEquals(b,Batch.SkirtIndices)||ReferenceEquals(b,Batch.SelectedSlots)||ReferenceEquals(b,Batch.CellRecords)||ReferenceEquals(b,Batch.VisibleClusters)||ReferenceEquals(b,Batch.Arguments)||ReferenceEquals(b,Batch.DummyTerrainWords)||ReferenceEquals(b,Batch.DummyTerrainStorage)){throw new ArgumentException("Batch already owns this buffer");}
            }
        }
        private sealed class Retention:IDisposable{
            private PlanetGpuViewResources owner;private IDisposable batch;
            internal Retention(PlanetGpuViewResources owner,IDisposable batch){this.owner=owner;this.batch=batch;}
            public void Dispose(){var current=owner;if(current==null){return;}owner=null;batch.Dispose();batch=null;current.readers--;current.Release();}
        }
        internal IDisposable Retain(){
            if(retired||readers==int.MaxValue){throw new InvalidOperationException("View resources retired or reader count exhausted");}
            var held=Batch.RetainBuffers();readers++;return new Retention(this,held);
        }
        public void Dispose(){if(retired){return;}retired=true;Batch.Dispose();Release();}
        private void Release(){if(!retired||readers!=0||IsDisposed){return;}IsDisposed=true;Batch.ReleaseRetiredDiagnosticsAfterFence();foreach(var b in inputs){b.Dispose();}}
    }
}
