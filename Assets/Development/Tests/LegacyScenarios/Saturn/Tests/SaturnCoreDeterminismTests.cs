using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using NUnit.Framework;

namespace Omni.Saturn.Tests{
    /// <summary>
    /// Saturnデモの純粋な時刻評価・粒子生成・epochセル索引を検証します。
    /// Assets/Development/Tests/LegacyScenarios/Saturn/Saturn.unity のMesoリング描画へ渡す前段の契約を、
    /// Unity Sceneを開かずに保証するEditModeテストです。
    /// </summary>
    public sealed class SaturnCoreDeterminismTests{
        /// <summary>
        /// 同一の定義と時刻なら、呼び出し順に依存せずフレーム状態の全スカラー値が
        /// bit単位で一致することを確認します。
        /// </summary>
        [Test,Category("Unit")]
        public void Evaluate_SameDefinitionAndTime_ReturnsBitIdenticalFrameState(){
            SaturnDemoDefinition definition=CreateDefinition(257);
            SaturnFrameState before=SaturnSequenceEvaluator.Evaluate(definition,new SaturnSequenceTime(118.0));
            SaturnSequenceEvaluator.Evaluate(definition,new SaturnSequenceTime(12.0));
            SaturnSequenceEvaluator.Evaluate(definition,new SaturnSequenceTime(178.0));
            SaturnFrameState after=SaturnSequenceEvaluator.Evaluate(definition,new SaturnSequenceTime(118.0));

            Assert.That(after.SequenceTime.Seconds,Is.EqualTo(before.SequenceTime.Seconds));
            Assert.That(after.EpochKey,Is.EqualTo(before.EpochKey));
            Assert.That(BitConverter.DoubleToInt64Bits(after.MissionTimeSeconds),Is.EqualTo(BitConverter.DoubleToInt64Bits(before.MissionTimeSeconds)));
            Assert.That(BitConverter.DoubleToInt64Bits(after.RingRotationRadians),Is.EqualTo(BitConverter.DoubleToInt64Bits(before.RingRotationRadians)));
            Assert.That(after.ContentFingerprint,Is.EqualTo(before.ContentFingerprint));
        }

        /// <summary>
        /// 180秒のStandardショーの端点と範囲外クランプが、double境界でも
        /// 誤差なくmission timeへ写像されることを確認します。
        /// </summary>
        [Test,Category("Unit")]
        public void Evaluate_SequenceBoundaries_MapsMissionTimeExactly(){
            SaturnDemoDefinition definition=CreateDefinition(16);
            SaturnFrameState start=SaturnSequenceEvaluator.Evaluate(definition,new SaturnSequenceTime(0.0));
            SaturnFrameState end=SaturnSequenceEvaluator.Evaluate(definition,new SaturnSequenceTime(180.0));
            SaturnFrameState over=SaturnSequenceEvaluator.Evaluate(definition,new SaturnSequenceTime(180.001));

            Assert.That(Math.Abs(start.MissionTimeSeconds-1000.0),Is.LessThanOrEqualTo(1e-12));
            Assert.That(Math.Abs(end.MissionTimeSeconds-1180.0),Is.LessThanOrEqualTo(1e-12));
            Assert.That(BitConverter.DoubleToInt64Bits(over.MissionTimeSeconds),Is.EqualTo(BitConverter.DoubleToInt64Bits(end.MissionTimeSeconds)));
        }

        /// <summary>
        /// 32 byteのGPU粒子レコードが、整数hashだけから同一bit列として生成され、
        /// revision変更時には内容が変わることを確認します。
        /// </summary>
        [Test,Category("Unit")]
        public void ParticleGenerator_SameSeedIdAndRevision_IsBitIdenticalAndFixedStride(){
            SaturnDemoDefinition definition=CreateDefinition(64);
            SaturnParticleRecord first=SaturnParticleGenerator.Generate(definition,17U);
            SaturnParticleRecord second=SaturnParticleGenerator.Generate(definition,17U);
            SaturnDemoDefinition revised=CreateDefinition(64,revision:8U);
            SaturnParticleRecord changed=SaturnParticleGenerator.Generate(revised,17U);

            Assert.That(Marshal.SizeOf<SaturnParticleRecord>(),Is.EqualTo(32));
            Assert.That(second.RadialFractionQ32,Is.EqualTo(first.RadialFractionQ32));
            Assert.That(second.PhaseWithinSectorQ32,Is.EqualTo(first.PhaseWithinSectorQ32));
            Assert.That(second.HeightFractionQ31,Is.EqualTo(first.HeightFractionQ31));
            Assert.That(second.PackedOrbitKey,Is.EqualTo(first.PackedOrbitKey));
            Assert.That(SingleBits(second.SizeMeters),Is.EqualTo(SingleBits(first.SizeMeters)));
            Assert.That(second.PackedSpinAxis,Is.EqualTo(first.PackedSpinAxis));
            Assert.That(SingleBits(second.SpinRate),Is.EqualTo(SingleBits(first.SpinRate)));
            Assert.That(second.SpinPhaseQ32,Is.EqualTo(first.SpinPhaseQ32));
            Assert.That(changed.RadialFractionQ32,Is.Not.EqualTo(first.RadialFractionQ32));
        }

        /// <summary>
        /// 周期分だけmission timeを進めた軌道位相が元へ戻ることを確認します。
        /// </summary>
        [Test,Category("Unit")]
        public void OrbitEvaluator_OneOrbitalPeriod_ReturnsSamePhase(){
            SaturnDemoDefinition definition=CreateDefinition(64);
            SaturnParticleRecord particle=SaturnParticleGenerator.Generate(definition,31U);
            SaturnParticleState initial=SaturnOrbitEvaluator.Evaluate(definition,particle,0.0);
            double period=SaturnMath.TwoPi/initial.AngularVelocityRadiansPerSecond;
            SaturnParticleState repeated=SaturnOrbitEvaluator.Evaluate(definition,particle,period);

            Assert.That(SaturnMath.AbsoluteShortestAngularDifference(initial.PhaseRadians,repeated.PhaseRadians),Is.LessThanOrEqualTo(1e-9));
            Assert.That(Math.Abs(initial.RadiusMeters-repeated.RadiusMeters),Is.LessThanOrEqualTo(initial.RadiusMeters*1e-12));
        }

        /// <summary>
        /// 任意epochを直接構築した結果が、前後epochを経由したキャッシュ結果と
        /// 完全に一致することを確認します。
        /// </summary>
        [Test,Category("Unit")]
        public void EpochCache_DirectSequentialAndReverseSeek_ReturnSameIndex(){
            SaturnDemoDefinition definition=CreateDefinition(257);
            SaturnFrameState targetFrame=SaturnSequenceEvaluator.Evaluate(definition,new SaturnSequenceTime(131.0));
            SaturnEpochCellIndex direct=SaturnEpochCellIndex.Build(definition,targetFrame.EpochKey);
            var cache=new SaturnEpochCellCache(definition);

            cache.GetOrBuildForMissionTime(1005.0);
            cache.GetOrBuildForMissionTime(1250.0);
            SaturnEpochCellIndex sequential=cache.GetOrBuildForMissionTime(targetFrame.MissionTimeSeconds);
            cache.GetOrBuildForMissionTime(900.0);
            SaturnEpochCellIndex reversed=cache.GetOrBuildForMissionTime(targetFrame.MissionTimeSeconds);

            Assert.That(sequential.ContentFingerprint,Is.EqualTo(direct.ContentFingerprint));
            Assert.That(reversed.ContentFingerprint,Is.EqualTo(direct.ContentFingerprint));
            Assert.That(sequential.EpochKey,Is.EqualTo(direct.EpochKey));
            Assert.That(reversed.EpochKey,Is.EqualTo(direct.EpochKey));
        }

        /// <summary>
        /// epoch中の任意時刻で精密位相を中心とする可視範囲を問い合わせても、
        /// 時間窓セル索引が当該粒子を候補から落とさないことを確認します。
        /// </summary>
        [Test,Category("Unit")]
        public void EpochCellIndex_ConservativeQuery_HasNoFalseNegative(){
            SaturnDemoDefinition definition=CreateDefinition(257);
            SaturnEpochCellIndex index=SaturnEpochCellIndex.Build(definition,3L);
            double missionTime=index.WindowStartMissionSeconds+index.WindowMissionSeconds*0.999;
            var candidates=new List<uint>();

            for(uint id=0U;id<(uint)definition.ResidentParticleCount;id++){
                SaturnParticleRecord particle=SaturnParticleGenerator.Generate(definition,id);
                SaturnParticleState state=SaturnOrbitEvaluator.Evaluate(definition,particle,missionTime);
                candidates.Clear();
                index.AppendConservativeCandidateIds(SaturnAngularRange.FromCenterHalfWidth(state.PhaseRadians,1e-10),candidates);
                Assert.That(candidates,Does.Contain(id),$"id={id}, phase={state.PhaseRadians:R}");
            }
        }


        /// <summary>
        /// 精密な角度範囲判定で可視になる全粒子が、epochセル候補集合にも必ず
        /// 含まれることを複数時刻・複数範囲で確認します。
        /// </summary>
        [Test,Category("Unit")]
        public void EpochCellIndex_FullReferenceAngularQuery_HasNoFalseNegative(){
            SaturnDemoDefinition definition=CreateDefinition(257);
            double[] sampleFractions={0.0,0.5,0.999999};
            double[] centers={0.0,0.31,2.8,6.2};
            double[] halfWidths={1e-10,0.02,0.3};
            var candidates=new List<uint>();
            var candidateIds=new HashSet<uint>();

            for(long epoch=0L;epoch<5L;epoch++){
                SaturnEpochCellIndex index=SaturnEpochCellIndex.Build(definition,epoch);
                for(int sample=0;sample<sampleFractions.Length;sample++){
                    double missionTime=index.WindowStartMissionSeconds+index.WindowMissionSeconds*sampleFractions[sample];
                    for(int center=0;center<centers.Length;center++){
                        for(int width=0;width<halfWidths.Length;width++){
                            SaturnAngularRange range=SaturnAngularRange.FromCenterHalfWidth(centers[center],halfWidths[width]);
                            candidates.Clear();
                            index.AppendConservativeCandidateIds(range,candidates);
                            candidateIds.Clear();
                            candidateIds.UnionWith(candidates);

                            for(uint id=0U;id<(uint)definition.ResidentParticleCount;id++){
                                SaturnParticleRecord particle=SaturnParticleGenerator.Generate(definition,id);
                                SaturnParticleState state=SaturnOrbitEvaluator.Evaluate(definition,particle,missionTime);
                                if(range.Contains(state.PhaseRadians)){
                                    Assert.That(candidateIds.Contains(id),Is.True,$"epoch={epoch}, id={id}, phase={state.PhaseRadians:R}");
                                }
                            }
                        }
                    }
                }
            }
        }
        /// <summary>
        /// 1セル内で最大角速度の粒子が窓内に半セルを超えて移動しないよう、
        /// 定義がwindow幅を導出していることを確認します。
        /// </summary>
        [Test,Category("Unit")]
        public void RingDefinition_WindowDuration_NeverExceedsHalfCellTravel(){
            SaturnDemoDefinition definition=CreateDefinition(64);
            SaturnRingDefinition ring=definition.Ring;
            double maximumTravel=ring.MaximumAngularVelocityRadiansPerSecond*ring.WindowMissionSeconds;

            Assert.That(maximumTravel,Is.LessThanOrEqualTo(ring.CellAngularWidthRadians*0.5+1e-15));
        }

        private static SaturnDemoDefinition CreateDefinition(int particleCount,uint revision=7U){
            var ring=new SaturnRingDefinition(
                74658000.0,
                136780000.0,
                40.0,
                64,
                64,
                0.0004);
            var show=new SaturnShowDefinition(180.0,1.0,1000.0,0.00015);
            return new SaturnDemoDefinition(
                0x5A71C0DEU,
                revision,
                particleCount,
                ring,
                show,
                0.25f,
                2.0f,
                -3.0f,
                3.0f,
                3.7931187e16);
        }

        private static int SingleBits(float value){
            return BitConverter.SingleToInt32Bits(value);
        }
    }
}
