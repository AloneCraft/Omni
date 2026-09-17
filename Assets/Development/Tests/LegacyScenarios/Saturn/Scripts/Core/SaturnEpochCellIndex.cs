using System;
using System.Collections.Generic;
using System.Threading;
using Omni.Units;

namespace Omni.Saturn{
    /// <summary>
    /// 円環上の可視角度範囲です。角度セル問い合わせはこの型を受け、0/2π境界を跨いでも
    /// Assets/Development/Tests/LegacyScenarios/Saturn/Saturn.unity のMeso粒子候補を欠落させません。
    /// </summary>
    public readonly struct SaturnAngularRange{
        /// <summary>開始角（rad、0〜2π未満）です。</summary>
        public double StartRadians{get;}

        /// <summary>開始角から反時計回りへ進む弧長（rad、0〜2π）です。</summary>
        public double ArcLengthRadians{get;}

        /// <summary>全周を含むかを示します。</summary>
        public bool IsFullCircle{
            get{
                return this.ArcLengthRadians>=SaturnMath.TwoPi;
            }
        }

        private SaturnAngularRange(double startRadians,double arcLengthRadians){
            this.StartRadians=SaturnMath.NormalizeRadians(startRadians);
            this.ArcLengthRadians=SaturnMath.Clamp(arcLengthRadians,0.0,SaturnMath.TwoPi);
        }

        /// <summary>
        /// 中心角と半幅から円環クエリを作ります。
        /// </summary>
        /// <param name="centerRadians">可視範囲の中心角（rad）。非有限値なら全周としてfail-openします。</param>
        /// <param name="halfWidthRadians">中心から両側への半幅（rad）。負値は0へ丸めます。</param>
        public static SaturnAngularRange FromCenterHalfWidth(double centerRadians,double halfWidthRadians){
            if(!SaturnMath.IsFinite(centerRadians)||!SaturnMath.IsFinite(halfWidthRadians)){
                return FullCircle;
            }

            double halfWidth=Math.Max(0.0,halfWidthRadians);
            if(halfWidth*2.0>=SaturnMath.TwoPi){
                return FullCircle;
            }

            return new SaturnAngularRange(centerRadians-halfWidth,halfWidth*2.0);
        }

        /// <summary>全周を表すfail-openクエリです。</summary>
        public static SaturnAngularRange FullCircle{
            get{
                return new SaturnAngularRange(0.0,SaturnMath.TwoPi);
            }
        }


        /// <summary>
        /// 指定位相がこの可視角度範囲に入るかを、精密参照判定として返します。
        /// </summary>
        /// <param name="phaseRadians">確認する正規化前または正規化済み位相（rad）。非有限値はfalseです。</param>
        public bool Contains(double phaseRadians){
            if(this.IsFullCircle){
                return SaturnMath.IsFinite(phaseRadians);
            }

            if(!SaturnMath.IsFinite(phaseRadians)){
                return false;
            }

            double distance=SaturnMath.NormalizeRadians(phaseRadians-this.StartRadians);
            return distance<=this.ArcLengthRadians;
        }
        internal bool IntersectsCell(double cellStartRadians,double cellWidthRadians,double maximumDriftRadians){
            if(this.IsFullCircle||!SaturnMath.IsFinite(cellStartRadians)||!SaturnMath.IsFinite(cellWidthRadians)||!SaturnMath.IsFinite(maximumDriftRadians)){
                return true;
            }

            double safeDrift=Math.Max(0.0,maximumDriftRadians);
            double expandedLength=this.ArcLengthRadians+safeDrift*2.0;
            if(expandedLength>=SaturnMath.TwoPi){
                return true;
            }

            double rangeStart=this.StartRadians-safeDrift;
            double rangeEnd=rangeStart+expandedLength;
            double cellEnd=cellStartRadians+cellWidthRadians;
            for(int wrap=-1;wrap<=1;wrap++){
                double offset=wrap*SaturnMath.TwoPi;
                double shiftedStart=cellStartRadians+offset;
                double shiftedEnd=cellEnd+offset;
                if(shiftedEnd>=rangeStart&&shiftedStart<=rangeEnd){
                    return true;
                }
            }

            return false;
        }
    }

    /// <summary>
    /// 1つのepochにだけ属する派生セル索引です。粒子の永久所属ではなく、
    /// 指定epochの開始時点を直接評価して常に同じ配列ID順で再構築します。
    /// </summary>
    public sealed class SaturnEpochCellIndex{
        private readonly int[] m_CellOffsets;
        private readonly uint[] m_ParticleIds;

        /// <summary>この索引が表すepochキーです。</summary>
        public long EpochKey{get;}

        /// <summary>epoch開始のmission time（秒）です。</summary>
        public Duration WindowStartMissionTime{get;}
        public double WindowStartMissionSeconds{
            get{
                return this.WindowStartMissionTime.TryToSeconds(out double value)?value:0.0;
            }
        }

        /// <summary>このepochの時間窓（mission秒）です。</summary>
        public Duration WindowMissionTime{get;}
        public double WindowMissionSeconds{
            get{
                return this.WindowMissionTime.TryToSeconds(out double value)?value:0.0;
            }
        }

        /// <summary>角度セル総数です。</summary>
        public int CellCount{
            get{
                return this.m_CellOffsets.Length-1;
            }
        }

        /// <summary>索引のepochと配列順を含む64bit fingerprintです。</summary>
        public ulong ContentFingerprint{get;}

        private SaturnEpochCellIndex(long epochKey,Duration windowStartMissionTime,Duration windowMissionTime,int[] cellOffsets,uint[] particleIds,ulong contentFingerprint){
            this.EpochKey=epochKey;
            this.WindowStartMissionTime=windowStartMissionTime;
            this.WindowMissionTime=windowMissionTime;
            this.m_CellOffsets=cellOffsets;
            this.m_ParticleIds=particleIds;
            this.ContentFingerprint=contentFingerprint;
        }

        /// <summary>
        /// 指定epochを旧索引に依存せず直接構築します。
        /// </summary>
        /// <param name="definition">粒子生成と軌道評価の不変定義です。nullまたは無効なら例外にします。</param>
        /// <param name="epochKey">floor(missionTime/window)で得たepochキーです。</param>
        public static SaturnEpochCellIndex Build(SaturnDemoDefinition definition,long epochKey){
            if(definition==null){
                throw new ArgumentNullException(nameof(definition));
            }

            if(!definition.IsValid){
                throw new ArgumentException("Saturnデモ定義が無効です。",nameof(definition));
            }

            Duration window=definition.Ring.WindowMissionTime;
            if(!Duration.TryMultiply(window,epochKey,out Duration windowStart)){
                throw new ArgumentOutOfRangeException(nameof(epochKey));
            }

            int cellCount=definition.Ring.AngularCellCount;
            var counts=new int[cellCount];
            for(uint id=0U;id<(uint)definition.ResidentParticleCount;id++){
                SaturnParticleRecord particle=SaturnParticleGenerator.GenerateUnchecked(definition,id);
                SaturnParticleState state=SaturnOrbitEvaluator.Evaluate(definition,particle,windowStart);
                if(!state.IsValid){
                    throw new InvalidOperationException("有効なSaturn定義から粒子軌道を評価できません。");
                }

                counts[state.Phase.GetCellIndex(definition.Ring.AngularCellCount)]++;
            }

            var offsets=new int[cellCount+1];
            for(int cell=0;cell<cellCount;cell++){
                checked{
                    offsets[cell+1]=offsets[cell]+counts[cell];
                }
            }

            var particleIds=new uint[definition.ResidentParticleCount];
            var writeOffsets=new int[cellCount];
            Array.Copy(offsets,writeOffsets,cellCount);
            for(uint id=0U;id<(uint)definition.ResidentParticleCount;id++){
                SaturnParticleRecord particle=SaturnParticleGenerator.GenerateUnchecked(definition,id);
                SaturnParticleState state=SaturnOrbitEvaluator.Evaluate(definition,particle,windowStart);
                int cell=state.Phase.GetCellIndex(definition.Ring.AngularCellCount);
                particleIds[writeOffsets[cell]++]=id;
            }

            ulong fingerprint=SaturnContentFingerprint.ComputeIndex(epochKey,offsets,particleIds);
            return new SaturnEpochCellIndex(epochKey,windowStart,window,offsets,particleIds,fingerprint);
        }

        /// <summary>
        /// 指定セルに入る粒子数を返します。
        /// </summary>
        /// <param name="cellIndex">0〜CellCount-1のセル索引です。</param>
        public int GetCellParticleCount(int cellIndex){
            ValidateCellIndex(cellIndex);
            return this.m_CellOffsets[cellIndex+1]-this.m_CellOffsets[cellIndex];
        }

        /// <summary>
        /// 指定セル内の相対位置にある粒子IDを返します。
        /// </summary>
        /// <param name="cellIndex">0〜CellCount-1のセル索引です。</param>
        /// <param name="indexInCell">セル内の0始まり相対位置です。</param>
        public uint GetCellParticleId(int cellIndex,int indexInCell){
            int count=this.GetCellParticleCount(cellIndex);
            if(indexInCell<0||indexInCell>=count){
                throw new ArgumentOutOfRangeException(nameof(indexInCell));
            }

            return this.m_ParticleIds[this.m_CellOffsets[cellIndex]+indexInCell];
        }

        /// <summary>
        /// 可視角度範囲に対して、時間窓中の最大移動を含めた候補粒子IDを追加します。
        /// ここでの候補は保守的であり、精密なFrustum/Omni判定は呼び出し側Jobが行います。
        /// </summary>
        /// <param name="visibleRange">カメラから見える円環の角度範囲です。不正値は全周として扱います。</param>
        /// <param name="destination">候補IDの追加先です。nullは許可しません。</param>
        public void AppendConservativeCandidateIds(SaturnAngularRange visibleRange,List<uint> destination){
            if(destination==null){
                throw new ArgumentNullException(nameof(destination));
            }

            double cellWidth=SaturnMath.TwoPi/this.CellCount;
            // indexはepoch開始で所属させるため、窓全体の最大移動（半セル以下）を両側へ拡張します。
            double maximumDrift=cellWidth*0.5;
            for(int cell=0;cell<this.CellCount;cell++){
                if(!visibleRange.IntersectsCell(cell*cellWidth,cellWidth,maximumDrift)){
                    continue;
                }

                int start=this.m_CellOffsets[cell];
                int end=this.m_CellOffsets[cell+1];
                for(int index=start;index<end;index++){
                    destination.Add(this.m_ParticleIds[index]);
                }
            }
        }

        private void ValidateCellIndex(int cellIndex){
            if(cellIndex<0||cellIndex>=this.CellCount){
                throw new ArgumentOutOfRangeException(nameof(cellIndex));
            }
        }
    }

    /// <summary>
    /// 現在epochの派生索引を保持するスレッドセーフなキャッシュです。
    /// Build完了後だけ参照をatomic swapするため、seek時に旧索引を履歴更新せず、
    /// Runtimeは準備不能なら精密全数判定またはMacroOnlyへ安全に縮退できます。
    /// </summary>
    public sealed class SaturnEpochCellCache{
        private readonly SaturnDemoDefinition m_Definition;
        private SaturnEpochCellIndex m_Current;

        /// <summary>
        /// 対象定義のepochキャッシュを作ります。
        /// </summary>
        /// <param name="definition">粒子生成と窓幅を固定する定義です。nullは許可しません。</param>
        public SaturnEpochCellCache(SaturnDemoDefinition definition){
            this.m_Definition=definition??throw new ArgumentNullException(nameof(definition));
        }

        /// <summary>最後に構築してatomic swapした索引です。未構築ならnullです。</summary>
        public SaturnEpochCellIndex Current{
            get{
                return Volatile.Read(ref this.m_Current);
            }
        }

        /// <summary>
        /// mission timeに対応するepochを直接構築または返します。
        /// </summary>
        /// <param name="missionTimeSeconds">評価するmission time（秒）。非有限値は例外にします。</param>
        public SaturnEpochCellIndex GetOrBuildForMissionTime(double missionTimeSeconds){
            if(!Duration.TryFromSeconds(missionTimeSeconds,out Duration missionTime)){
                throw new ArgumentOutOfRangeException(nameof(missionTime));
            }

            return this.GetOrBuildForMissionTime(missionTime);
        }

        public SaturnEpochCellIndex GetOrBuildForMissionTime(Duration missionTime){
            if(!Duration.TryDivideToFloor(
                    missionTime,
                    this.m_Definition.Ring.WindowMissionTime,
                    out long epochKey)){
                throw new ArgumentOutOfRangeException(nameof(missionTime));
            }

            return this.GetOrBuild(epochKey);
        }

        /// <summary>
        /// epochキーを直接指定して構築または返します。
        /// </summary>
        /// <param name="epochKey">構築対象のepochキーです。</param>
        public SaturnEpochCellIndex GetOrBuild(long epochKey){
            SaturnEpochCellIndex current=Volatile.Read(ref this.m_Current);
            if(current!=null&&current.EpochKey==epochKey){
                return current;
            }

            SaturnEpochCellIndex prepared=SaturnEpochCellIndex.Build(this.m_Definition,epochKey);
            Interlocked.Exchange(ref this.m_Current,prepared);
            return prepared;
        }
    }
}
