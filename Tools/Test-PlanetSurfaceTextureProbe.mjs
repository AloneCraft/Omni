import test from 'node:test';
import assert from 'node:assert/strict';
import {installSurfaceTextureProbe} from './PlanetSurfaceTextureProbe.mjs';

test('texture probe preserves receiver, input, return and thrown errors',()=>{
    const descriptor={};
    const texture={label:'CameraColor',width:1920,height:1080,depthOrArrayLayers:1,format:'rgba8unorm',usage:16,sampleCount:1};
    class GPUDevice{createTexture(value){assert.equal(this,device);assert.equal(value,descriptor);return texture;}}
    const device=new GPUDevice();const state=installSurfaceTextureProbe({GPUDevice});
    assert.equal(device.createTexture(descriptor),texture);device.createTexture(descriptor);
    assert.equal(state.entries[0].width,1920);assert.equal(state.entries[0].count,2);
    assert.throws(()=>device.createTexture(null));
});
test('texture probe handles unsupported environments and bounds metadata',()=>{
    assert.equal(installSurfaceTextureProbe({}).supported,false);
    class GPUDevice{createTexture(value){return value;}}
    const state=installSurfaceTextureProbe({GPUDevice});const device=new GPUDevice();
    for(let i=0;i<300;i++){device.createTexture({label:String(i),width:i,height:1080});}
    assert.equal(state.entries.length,256);assert.equal(state.overflow,44);
});
