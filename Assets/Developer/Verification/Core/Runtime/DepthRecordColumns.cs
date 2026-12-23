namespace Omni.Verification
{
    /// <summary>深度の測定記録（CSV）の列です。測定、比較用の窓、集計の道具が同じ定義を使います。</summary>
    public static class DepthRecordColumns
    {
        public const string Scan = "mode,brg,distanceM,requestedGapM,actualGapM,overlap,ordered,ties,reversed,frontFirstWrong,backFirstWrong,orderedRate,loM,hiM,state";
        public const string Distance = "mode,brg,requestedGapM,actualGapM,distanceM,overlap,frontFirstWrong,backFirstWrong,ordered,ties,reversed,average,passM,failM,state";
        public const string PhaseScan = "mode,brg,iteration,requestedGapM,actualGapM,positions,uniquePackets,uniqueGpuDepths,mean,weighted,median,best,worst,p90,p95,p99,variance,failM,passM,state";
        public const string PhasePoints = "mode,brg,iteration,sample,requestedGapM,actualGapM,cameraXM,distanceM,packetX,packetY,packetZ,packetW,frontDepthBits,overlap,frontFirstWrong,backFirstWrong,ordered,ties,reversed,average,lastReceipt";
        public const string MotionKeys = "mode,brg,phase,distanceM,requestedGapM,actualGapM";
        public const string MotionSummary = MotionKeys + ",validSamples,distinctInputs,errorMean,errorWeighted,errorMedian,errorBest,errorWorst,errorP90,errorP95,errorP99,errorVariance,overlap,orderedRate,tieRate,reversedRate,orderDependentRate,common,fbFlipRate,bfFlipRate,redToBlueRate,blueToRedRate,flipRate,fbLongestWrong,bfLongestWrong,changedSteps,lastChangeStep,coverageChangedSteps";
        public const string MotionSamples = MotionKeys + ",sample,cameraXM,packetX,packetY,packetZ,packetW,lastReceipt,overlap,ordered,ties,reversed,frontFirstWrong,backFirstWrong,errorRate,orderedRate,tieRate,reversedRate,orderDependent,orderDependentRate,common,entered,left,fbRedToBlue,fbBlueToRed,bfRedToBlue,bfBlueToRed,fbFlipRate,bfFlipRate,redToBlueRate,blueToRedRate,flipRate,fbLongestWrongSoFar,bfLongestWrongSoFar";
    }
}
