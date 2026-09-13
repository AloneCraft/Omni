// 機能確認の証拠だけを判定する。これがtrueでもp95/GC・外観・2ms予算の受入完了ではない。
export function evaluateSurfaceBrowserEvidence(summary){
    const reports=summary.reports??[];
    const setup=summary.setupReports??[];
    const acceptanceReports=summary.acceptanceReports??[];
    const timestamp=/^\[\d{4}-\d{2}-\d{2} \d{2}:\d{2}:\d{2}\.\d{3} JST\] /;
    const nativeResolutionConfigured=setup.length>0&&setup.every(line=>
        /(?:^|[ ,])renderScale=1\.000(?:,|$)/.test(line)&&/(?:^|[ ,])screen=1920x1080(?:,|$)/.test(line))&&
        (summary.page?.canvases??[]).some(canvas=>canvas.width===1920&&canvas.height===1080);
    const detailObserved=reports.some(line=>/\bdetailPatches=[1-9]\d*(?:,|;|$)/.test(line));
    const rocksObserved=reports.some(line=>/\brocks=[1-9]\d*(?:,|;|$)/.test(line));
    const timestampedReports=reports.length>0&&reports.every(line=>timestamp.test(line))&&setup.every(line=>timestamp.test(line));
    const acceptance=acceptanceReports.find(line=>line.includes('[PlanetSurfaceAcceptance] status=PASS'));
    const metric=(name)=>{
        const match=acceptance?.match(new RegExp(`(?:^|[ ,])${name}=([0-9.]+)(?:,|;|$)`));
        return match?Number(match[1]):NaN;
    };
    const budget=(name)=>{
        const match=acceptance?.match(new RegExp(`(?:^|[ ,])${name}=(\\d+)/(\\d+)(?:,|;|$)`));
        return match?[Number(match[1]),Number(match[2])]:[NaN,NaN];
    };
    const [peakCpu,cpuBudget]=budget('peakCpuBytes');const [peakGpu,gpuBudget]=budget('peakGpuBytes');
    const acceptancePassed=!!acceptance&&timestamp.test(acceptance)&&metric('frames')===1000&&
        acceptance.includes('resolution=1920x1080')&&metric('averageFps')>=28.5&&
        metric('maximumUpdateMs')<=2&&metric('overBudgetFrames')===0&&
        peakCpu<=cpuBudget&&peakGpu<=gpuBudget&&
        acceptance.includes('staticBudget=True')&&acceptance.includes('memory=True')&&
        acceptance.includes('resolutionPassed=True')&&acceptance.includes('frameRatePassed=True')&&
        acceptance.includes('updateBudgetPassed=True');
    const completed=reports.length>=14&&reports.every(line=>line.includes('api=WebGPU'))&&
        nativeResolutionConfigured&&detailObserved&&rocksObserved&&timestampedReports&&acceptancePassed&&
        Array.isArray(summary.errors)&&summary.errors.length===0&&new Set(summary.imageHashes??[]).size>1;
    return {nativeResolutionConfigured,detailObserved,rocksObserved,timestampedReports,acceptancePassed,completed};
}
