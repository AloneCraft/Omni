using System;
using System.Collections.Generic;

namespace VirtualizedGeometry{
    /// <summary>全Cameraの描画後receiptを照合し、失敗・未完了のsubmissionを越えてslotを再利用しない。</summary>
    internal sealed class VirtualGeometrySourceLifetime{
        private readonly HashSet<long> pending=new HashSet<long>();
        private readonly SortedSet<long> finished=new SortedSet<long>();
        private Action release;
        private bool stopped;
        public long Submitted{get;private set;}
        public long Completed{get;private set;}
        public bool Failed{get;private set;}
        public long Begin(){
            if(stopped){throw new InvalidOperationException("Geometry source has been stopped.");}
            long next=++Submitted;pending.Add(next);return next;
        }
        public void Complete(long id,bool success){
            if(!pending.Remove(id)){return;}
            if(!success){Failed=true;return;}
            finished.Add(id);
            while(finished.Remove(Completed+1)){Completed++;}
            TryRelease();
        }
        public void Stop(Action whenDrained){stopped=true;release=whenDrained;TryRelease();}
        private void TryRelease(){
            if(!stopped||pending.Count>0||Failed||Completed!=Submitted){return;}
            Action action=release;release=null;action?.Invoke();
        }
    }
}
