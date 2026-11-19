using System.Diagnostics;
using System.Threading;
using System.Collections.Generic;
namespace VirtualGeometry.World{
    public sealed partial class PlanetHeightTerrainSource{
        /// <summary>SolarSystemの画像なしP0計測。値はこのinstanceでの累計、worker 実行区間の累計はwall時間と別。</summary>
        public bool GenerationDiagnosticsEnabled{get;set;}
        private long timingRead,timingReadCount,timingReady,timingNotProvided,timingPending,timingBudgetSkipped,timingMainMath,timingMainValidate,timingMainBuilds;
        private readonly HashSet<PlanetCellKey> timingGeneratedKeys=new HashSet<PlanetCellKey>();
        private long timingUniqueCells,timingRepeatedCells;
        private void RecordGeneratedCell(int slot){if(!this.GenerationDiagnosticsEnabled||!this.TryGetSlotFrame(slot,out var frame))return;if(this.timingGeneratedKeys.Add(frame.Key))this.timingUniqueCells++;else this.timingRepeatedCells++;}
        private sealed class WaitEntry{public long Last,Seen;public int Phase;}
        private readonly Dictionary<long,WaitEntry> timingWaits=new Dictionary<long,WaitEntry>();
        private readonly long[] timingWaitTicks=new long[4];private long timingWaitFrame;
        // phase: 未分類、予算未訪問、データ未到着、入力済み入場待ち。実行中は4、完了は5。
        private void ObserveWait(int slot,int phase,bool transitionFromExecution=false){
            if(!this.GenerationDiagnosticsEnabled)return;long id=((long)slot<<32)|(uint)this.SlotVersion(slot),now=Stopwatch.GetTimestamp();
            if(!this.timingWaits.TryGetValue(id,out var entry)){if(phase>=4)return;entry=new WaitEntry{Last=now,Seen=this.timingWaitFrame,Phase=phase};this.timingWaits.Add(id,entry);}
            if(entry.Phase<4)this.timingWaitTicks[entry.Phase]+=now-entry.Last;entry.Last=now;
            if(phase==5){this.timingWaits.Remove(id);return;}if(entry.Phase!=4||transitionFromExecution)entry.Phase=phase;
        }
        private void BeginWaitFrame(IReadOnlyList<int> pending){
            if(!this.GenerationDiagnosticsEnabled)return;this.timingWaitFrame++;
            foreach(int slot in pending){if(this.IsGenerationInputReady(slot))continue;long id=((long)slot<<32)|(uint)this.SlotVersion(slot);if(!this.timingWaits.TryGetValue(id,out var entry)){this.ObserveWait(slot,this.cellHeights==null?3:0);entry=this.timingWaits[id];}entry.Seen=this.timingWaitFrame;}
            long now=Stopwatch.GetTimestamp();foreach(var pair in new List<KeyValuePair<long,WaitEntry>>(this.timingWaits)){var entry=pair.Value;if(entry.Phase<4)this.timingWaitTicks[entry.Phase]+=now-entry.Last;entry.Last=now;if(entry.Seen!=this.timingWaitFrame)this.timingWaits.Remove(pair.Key);}
        }
        private long timingWorkerQueue,timingWorkerSample,timingWorkerMath,timingWorkerStarts;
        public string GenerationTimingCsv(){
            double ms=1000.0/Stopwatch.Frequency;
            return System.FormattableString.Invariant($"{this.timingReadCount},{this.timingReady},{this.timingNotProvided},{this.timingPending},{this.timingBudgetSkipped},{this.timingMainBuilds},{this.timingRead*ms:R},{this.timingMainValidate*ms:R},{this.timingMainMath*ms:R},{Interlocked.Read(ref this.timingWorkerStarts)},{Interlocked.Read(ref this.timingWorkerQueue)*ms:R},{Interlocked.Read(ref this.timingWorkerSample)*ms:R},{Interlocked.Read(ref this.timingWorkerMath)*ms:R},{this.NativeSubmitted},{this.NativeCompleted},{this.NativeDiscarded},{this.NativeBurstCompleted},{this.NativeAdmissionWaits},{this.NativeRecoveryMilliseconds:R},{PlanetCellNativeBuild.AllocatedBytes},{this.timingWaitTicks[1]*ms:R},{this.timingWaitTicks[2]*ms:R},{this.timingWaitTicks[3]*ms:R},{this.timingWaitTicks[0]*ms:R},{this.timingWaits.Count},{this.timingUniqueCells},{this.timingRepeatedCells},{this.QueuedWorkerCells},{this.CancelledWorkerCells},{this.NativeProviderSubmitted}");
        }
    }
}
