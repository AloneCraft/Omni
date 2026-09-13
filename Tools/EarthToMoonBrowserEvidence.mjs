const timestampPattern=/^\[\d{4}-\d{2}-\d{2} \d{2}:\d{2}:\d{2}\.\d{3} JST\] /;

export function evaluateEarthToMoonBrowserEvidence(summary){
    const reports=summary.earthToMoonReports??[];
    const canvases=summary.page?.canvases??[];
    const nativeVisibleCanvas=canvases.some(canvas=>
        canvas.width===1920&&canvas.height===1080&&canvas.visible===true);
    const runtimeInitialized=reports.some(line=>
        timestampPattern.test(line)&&
        line.includes('[EarthToMoonSurface] measured base + procedural detail'));
    const webGpuAvailable=summary.page?.gpu===true;
    const loadingComplete=summary.page?.loadingComplete===true;
    const distinctImages=new Set(summary.imageHashes??[]).size;
    const animatedFrames=(summary.imageHashes?.length??0)>=3&&distinctImages>=2;
    const errorFree=(summary.errors?.length??0)===0;
    return {
        runtimeInitialized,webGpuAvailable,loadingComplete,nativeVisibleCanvas,
        animatedFrames,distinctImages,errorFree,
        completed:runtimeInitialized&&webGpuAvailable&&loadingComplete&&nativeVisibleCanvas&&animatedFrames&&errorFree
    };
}
