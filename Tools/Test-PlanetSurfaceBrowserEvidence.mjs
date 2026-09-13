// ブラウザの機能確認を、未達の解像度・岩・ログ条件で誤合格させないための純粋テスト。
import test from 'node:test';
import assert from 'node:assert/strict';
import {evaluateSurfaceBrowserEvidence} from './PlanetSurfaceBrowserEvidence.mjs';

function sample(){
    return {setupReports:['[2026-09-12 08:00:00.000 JST] [PlanetSurfaceVerificationSetup] renderScale=1.000, screen=1920x1080,'],
        reports:Array(14).fill('[2026-09-12 08:00:05.000 JST] [PlanetSurfaceVerification] api=WebGPU, detailPatches=4, rocks=30,'),
        acceptanceReports:['[2026-09-12 08:01:20.000 JST] [PlanetSurfaceAcceptance] status=PASS, frames=1000, resolution=1920x1080, durationSeconds=33.333, averageFps=30.00, maximumUpdateMs=1.800, overBudgetFrames=0, peakCpuBytes=100000000/134217728, peakGpuBytes=110000000/134217728, staticBudget=True, memory=True, resolutionPassed=True, frameRatePassed=True, updateBudgetPassed=True'],
        page:{canvases:[{width:1920,height:1080}]},errors:[],imageHashes:['first','second']};
}
test('full resolution with rocks and timestamped reports passes the functional gate',()=>{
    assert.equal(evaluateSurfaceBrowserEvidence(sample()).completed,true);
});
test('old 0.8 render scale cannot pass even with a 1080p canvas',()=>{
    const value=sample();value.setupReports[0]=value.setupReports[0].replace('1.000','0.800');
    const result=evaluateSurfaceBrowserEvidence(value);
    assert.equal(result.nativeResolutionConfigured,false);assert.equal(result.completed,false);
});
test('missing setup evidence or a smaller canvas fails closed',()=>{
    for(const mutate of [v=>v.setupReports=[],v=>v.page.canvases[0].height=720]){
        const value=sample();mutate(value);assert.equal(evaluateSurfaceBrowserEvidence(value).completed,false);
    }
});
test('terrain without rocks or timestamped runtime reports is not the latest required behavior',()=>{
    for(const mutate of [s=>s.replace('rocks=30','rocks=0'),s=>s.replace(/^\[[^\]]+\] /,'')]){
        const value=sample();value.reports=value.reports.map(mutate);
        assert.equal(evaluateSurfaceBrowserEvidence(value).completed,false);
    }
});
test('incomplete runtime evidence, errors, and unchanged images still fail',()=>{
    for(const mutate of [v=>v.reports.pop(),v=>v.errors.push('GPU error'),v=>v.imageHashes=['same','same'],
        v=>v.reports[0]=v.reports[0].replace('WebGPU','Direct3D12'),
        v=>v.reports=v.reports.map(s=>s.replace('detailPatches=4','detailPatches=0'))]){
        const value=sample();mutate(value);assert.equal(evaluateSurfaceBrowserEvidence(value).completed,false);
    }
});
test('missing or out-of-budget WebGPU acceptance fails closed',()=>{
    for(const mutate of [v=>v.acceptanceReports=[],
        v=>v.acceptanceReports[0]=v.acceptanceReports[0].replace('status=PASS','status=FAIL'),
        v=>v.acceptanceReports[0]=v.acceptanceReports[0].replace('averageFps=30.00','averageFps=28.49'),
        v=>v.acceptanceReports[0]=v.acceptanceReports[0].replace('maximumUpdateMs=1.800','maximumUpdateMs=2.001'),
        v=>v.acceptanceReports[0]=v.acceptanceReports[0].replace('overBudgetFrames=0','overBudgetFrames=1'),
        v=>v.acceptanceReports[0]=v.acceptanceReports[0].replace('peakGpuBytes=110000000','peakGpuBytes=140000000')]){
        const value=sample();mutate(value);
        assert.equal(evaluateSurfaceBrowserEvidence(value).acceptancePassed,false);
        assert.equal(evaluateSurfaceBrowserEvidence(value).completed,false);
    }
});
