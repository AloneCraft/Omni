import test from 'node:test';
import assert from 'node:assert/strict';
import {evaluateEarthToMoonBrowserEvidence} from './EarthToMoonBrowserEvidence.mjs';

function sample(){
    return {earthToMoonReports:[
        '[2026-09-13 07:00:00.000 JST] [EarthToMoonSurface] measured base + procedural detail + regional/facility overrides; viewer-following LOD.'
    ],page:{gpu:true,loadingComplete:true,canvases:[{width:1920,height:1080,visible:true}]},
        errors:[],imageHashes:['frame-a','frame-b','frame-c']};
}

test('initialized animated EarthToMoon WebGPU scene passes the smoke gate',()=>{
    assert.equal(evaluateEarthToMoonBrowserEvidence(sample()).completed,true);
});

test('missing runtime initialization, WebGPU, loading completion, or native canvas fails closed',()=>{
    for(const mutate of [
        value=>value.earthToMoonReports=[],
        value=>value.earthToMoonReports[0]=value.earthToMoonReports[0].replace(/^\[[^\]]+\] /,''),
        value=>value.page.gpu=false,
        value=>value.page.loadingComplete=false,
        value=>value.page.canvases[0].width=1280,
        value=>value.page.canvases[0].visible=false
    ]){
        const value=sample();mutate(value);
        assert.equal(evaluateEarthToMoonBrowserEvidence(value).completed,false);
    }
});

test('runtime errors and unchanged or insufficient images fail closed',()=>{
    for(const mutate of [
        value=>value.errors.push('RuntimeError'),
        value=>value.imageHashes=['same','same','same'],
        value=>value.imageHashes=['only-one']
    ]){
        const value=sample();mutate(value);
        assert.equal(evaluateEarthToMoonBrowserEvidence(value).completed,false);
    }
});
