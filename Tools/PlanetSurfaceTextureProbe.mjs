// 診断専用。GPUの内容を読み戻さず、作成されたテクスチャの実寸法を上限付きで記録する。
// 常時の性能測定には使わない。記録数は生存数・実使用メモリではない。
export function installSurfaceTextureProbe(environment=globalThis){
    const state={supported:false,entries:[],overflow:0};
    environment.__surfaceTextures=state;
    if(!environment.GPUDevice){return state;}
    const original=environment.GPUDevice.prototype.createTexture;
    const entries=new Map();
    environment.GPUDevice.prototype.createTexture=function(descriptor){
        const texture=original.call(this,descriptor);
        const entry={label:texture.label,width:texture.width,height:texture.height,
            layers:texture.depthOrArrayLayers,format:texture.format,usage:texture.usage,samples:texture.sampleCount};
        const key=JSON.stringify(entry);
        const found=entries.get(key);
        if(found){found.count++;}
        else if(entries.size<256){entry.count=1;entries.set(key,entry);state.entries.push(entry);}
        else{state.overflow++;}
        return texture;
    };
    state.supported=true;
    return state;
}
