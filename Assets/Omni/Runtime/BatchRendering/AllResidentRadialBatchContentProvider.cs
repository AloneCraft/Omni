using Unity.Collections;
using Unity.Jobs;

namespace Omni.BatchRendering
{
    /// <summary>
    /// 診断専用のAllResidentVisible providerです。
    /// <para>
    /// Saturnの性能比較ではFrustumOnly/Omniを主比較とし、本providerはBRG配線、GPU capture、
    /// false-negative調査だけに使います。benchmark JSONではこのproviderを使った結果を
    /// validForComparison=falseとして記録します。
    /// </para>
    /// </summary>
    public sealed class AllResidentRadialBatchContentProvider : IRadialBatchContentProvider
    {
        /// <summary>
        /// 固定Resident数を指定してproviderを作成します。
        /// <param name="residentInstanceCount">sentinelを除く粒子数。0以下は無効でadapterがMacroOnlyへ縮退します。</param>
        /// </summary>
        public AllResidentRadialBatchContentProvider(int residentInstanceCount)
        {
            ResidentInstanceCount = residentInstanceCount;
        }

        /// <inheritdoc />
        public int ResidentInstanceCount { get; }

        /// <inheritdoc />
        public JobHandle ScheduleCulling(
            in RadialBatchCullingInput input,
            NativeArray<int> visibleInstanceIndices,
            NativeReference<int> visibleInstanceCount,
            JobHandle dependency)
        {
            JobHandle idsJob = new WriteAllResidentIdsJob
            {
                VisibleInstanceIndices = visibleInstanceIndices
            }.Schedule(ResidentInstanceCount, 128, dependency);
            return new WriteVisibleCountJob
            {
                VisibleInstanceCount = visibleInstanceCount,
                Count = ResidentInstanceCount
            }.Schedule(idsJob);
        }

        private struct WriteAllResidentIdsJob : IJobParallelFor
        {
            public NativeArray<int> VisibleInstanceIndices;

            public void Execute(int index)
            {
                VisibleInstanceIndices[index] = index + 1;
            }
        }

        private struct WriteVisibleCountJob : IJob
        {
            public NativeReference<int> VisibleInstanceCount;
            public int Count;

            public void Execute()
            {
                VisibleInstanceCount.Value = Count;
            }
        }
    }
}
