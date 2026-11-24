using System;

namespace VirtualGeometry.World{
    /// <summary>CPUの所有権。GPU完了の世代確認に加え、同じ割当で再試行した古いcallbackを識別する。</summary>
    public readonly struct PlanetGpuGenerationLease{
        public readonly uint PoolEpoch,Serial;
        public readonly int Slot,Version;
        internal PlanetGpuGenerationLease(uint epoch,int slot,int version,uint serial){PoolEpoch=epoch;Slot=slot;Version=version;Serial=serial;}
    }

    /// <summary>GPU書込み完了後に、生成要求の所有者が実行する遷移。</summary>
    public enum PlanetGpuGenerationCompletion{Ignored,PublishReady,Retry,Released,PromoteCpu,Stale}

    /// <summary>
    /// 惑星GPU生成のslot書込み所有権。完了はGPU fence/readbackの後だけ渡す。
    /// この型自身はGPU完了を観測せず、描画readyの変更やbufferの解放もしない。
    /// </summary>
    public sealed class PlanetGpuGenerationLeases{
        private struct Entry{public uint Serial;public int Version;public bool Cancelled,Cpu;}
        private readonly Entry[] entries;
        private readonly uint epoch;
        private uint nextSerial;
        private bool retired;
        private Action drained;
        public int InFlightCount{get;private set;}
        internal int RetainedBufferReaders{get;private set;}
        public bool CanDisposeRetiredBuffers=>retired&&InFlightCount==0&&RetainedBufferReaders==0;
        public uint PoolEpoch=>epoch;
        public bool CanStartGeneration=>!retired&&nextSerial!=uint.MaxValue;
        public PlanetGpuGenerationLeases(int capacity,uint poolEpoch){
            if(capacity<1||poolEpoch==0){throw new ArgumentOutOfRangeException();}
            entries=new Entry[capacity];epoch=poolEpoch;
        }
        private sealed class BufferRetention:IDisposable{
            private PlanetGpuGenerationLeases owner;
            internal BufferRetention(PlanetGpuGenerationLeases owner){this.owner=owner;}
            public void Dispose(){var current=owner;if(current==null){return;}owner=null;current.RetainedBufferReaders--;current.ReleaseIfDrained();}
        }
        /// <summary>bufferの存続だけを保持する。描画slotの再利用保護とGPU完了の観測は呼出し側が行う。</summary>
        internal bool TryRetainBuffers(out IDisposable retention){
            retention=null;if(retired||RetainedBufferReaders==int.MaxValue){return false;}
            retention=new BufferRetention(this);RetainedBufferReaders++;return true;
        }
        public bool IsInFlight(int slot)=>slot>=0&&slot<entries.Length&&entries[slot].Serial!=0;
        /// <summary>未ready・非接地のslotだけを予約する。呼出し側はslotの割当とversionの正本を保持する。</summary>
        public bool TryBegin(int slot,int version,bool currentlyReady,bool contactProtected,out PlanetGpuGenerationLease lease){
            lease=default;
            if(!CanStartGeneration||slot<0||slot>=entries.Length||version<=0||currentlyReady||contactProtected||IsInFlight(slot)){return false;}
            uint serial=++nextSerial;entries[slot]=new Entry{Serial=serial,Version=version};InFlightCount++;
            lease=new PlanetGpuGenerationLease(epoch,slot,version,serial);return true;
        }
        /// <summary>要求を取消す。書込み中のslotは完了まで隔離し、予約を解放しない。</summary>
        public bool Cancel(int slot){
            if(!IsInFlight(slot)){return false;}
            var entry=entries[slot];entry.Cancelled=true;entries[slot]=entry;return true;
        }
        /// <summary>生成中に接地が入ったことを記録する。GPU成功でもCPUの正本を用意する。</summary>
        public bool RequireCpu(int slot){
            if(!IsInFlight(slot)){return false;}
            var entry=entries[slot];entry.Cpu=true;entries[slot]=entry;return true;
        }
        public void Retire(Action releaseAfterWriters=null){
            retired=true;
            for(int slot=0;slot<entries.Length;slot++){if(IsInFlight(slot)){Cancel(slot);}}
            drained+=releaseAfterWriters;ReleaseIfDrained();
        }
        private void ReleaseIfDrained(){
            if(!CanDisposeRetiredBuffers||drained==null){return;}
            Action release=drained;drained=null;release();
        }
        private bool Owns(in PlanetGpuGenerationLease lease)=>lease.PoolEpoch==epoch&&IsInFlight(lease.Slot)&&
            entries[lease.Slot].Serial==lease.Serial&&entries[lease.Slot].Version==lease.Version;
        private static bool Finite(float v)=>!float.IsNaN(v)&&!float.IsInfinity(v);
        private static bool ValidBounds(in PlanetGpuGenerationResult result)=>Finite(result.Bounds.x)&&Finite(result.Bounds.y)&&Finite(result.Bounds.z)&&Finite(result.Bounds.w)&&result.Bounds.w>=0&&
            Finite(result.HeightRange.x)&&Finite(result.HeightRange.y)&&Finite(result.HeightRange.z)&&Finite(result.HeightRange.w)&&result.HeightRange.x<=result.HeightRange.y;
        private PlanetGpuGenerationCompletion RetireLease(in PlanetGpuGenerationLease lease,int currentVersion,uint currentEpoch,bool contactNow,out bool owned){
            owned=Owns(in lease);if(!owned){return PlanetGpuGenerationCompletion.Ignored;}
            Entry entry=entries[lease.Slot];entries[lease.Slot]=default;InFlightCount--;
            ReleaseIfDrained();
            if(entry.Cancelled||retired){return PlanetGpuGenerationCompletion.Released;}
            if(currentEpoch!=epoch||currentVersion!=lease.Version){return PlanetGpuGenerationCompletion.Stale;}
            if(entry.Cpu||contactNow){return PlanetGpuGenerationCompletion.PromoteCpu;}
            return PlanetGpuGenerationCompletion.PublishReady;
        }
        /// <summary>正常readback後の完了。結果の世代・status・boundsが有効な場合だけ公開を返す。</summary>
        public PlanetGpuGenerationCompletion CompleteAfterFence(in PlanetGpuGenerationLease lease,in PlanetGpuGenerationResult result,int currentVersion,uint currentEpoch,bool contactNow){
            var disposition=RetireLease(in lease,currentVersion,currentEpoch,contactNow,out bool owned);
            if(!owned||disposition!=PlanetGpuGenerationCompletion.PublishReady){return disposition;}
            return result.Identity.x==(uint)lease.Slot&&result.Identity.y==(uint)lease.Version&&result.Identity.w==epoch&&result.Identity.z==0&&ValidBounds(in result)&&result.TryGetDispatchSerial(out uint serial)&&serial==lease.Serial
                ?PlanetGpuGenerationCompletion.PublishReady:PlanetGpuGenerationCompletion.Retry;
        }
        /// <summary>readback自体の失敗も、GPU書込み完了が確定した後でだけ渡す。現役の要求は再試行へ残す。</summary>
        public PlanetGpuGenerationCompletion FailedAfterFence(in PlanetGpuGenerationLease lease,int currentVersion,uint currentEpoch,bool contactNow){
            var disposition=RetireLease(in lease,currentVersion,currentEpoch,contactNow,out bool owned);
            return owned&&disposition==PlanetGpuGenerationCompletion.PublishReady?PlanetGpuGenerationCompletion.Retry:disposition;
        }
    }
}
