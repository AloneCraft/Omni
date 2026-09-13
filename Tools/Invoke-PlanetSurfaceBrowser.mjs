// 月面WebGPU成果物だけをlocalhostで配信し、独立した実Chrome/Edgeのログと画像を保存する。
// headless機能検証であり、可視ブラウザの最終FPS受入を代替しない。
import http from 'node:http';
import path from 'node:path';
import fs from 'node:fs';
import {createHash} from 'node:crypto';
import {spawn} from 'node:child_process';
import {setTimeout as delay} from 'node:timers/promises';
import {evaluateSurfaceBrowserEvidence} from './PlanetSurfaceBrowserEvidence.mjs';
import {evaluateEarthToMoonBrowserEvidence} from './EarthToMoonBrowserEvidence.mjs';
import {installSurfaceTextureProbe} from './PlanetSurfaceTextureProbe.mjs';

const project=path.resolve(import.meta.dirname,'..');
const browserName=process.argv[2];
const options=new Set(process.argv.slice(3));
const probeOnly=options.has('--probe');
const headless=!options.has('--visible');
const legacy=options.has('--legacy');
const focusEmulation=options.has('--focus-emulation');
const timingDiagnostics=options.has('--timing-diagnostics');
const textureDiagnostics=options.has('--texture-diagnostics');
const earthToMoon=options.has('--earth-to-moon');
const binaries={chrome:'C:/Program Files/Google/Chrome/Application/chrome.exe',edge:'C:/Program Files (x86)/Microsoft/Edge/Application/msedge.exe'};
if(!binaries[browserName]){throw new Error('Specify chrome or edge.');}
if(probeOnly&&earthToMoon){throw new Error('--probe and --earth-to-moon cannot be combined.');}
const root=path.join(project,earthToMoon?'Build/EarthToMoonWebGpu':'Build/PlanetSurfaceWebGpu');
if(!probeOnly&&!fs.existsSync(path.join(root,'index.html'))){throw new Error('WebGPU build index.html is missing.');}
const run=browserName+'-'+new Date().toISOString().replace(/[:.]/g,'-');
const output=path.join(project,earthToMoon?'Logs/EarthToMoon/WebGpu':'Logs/PlanetSurface/WebGpu',run);
const temporary=path.join(project,'Temp/PlanetSurfaceBrowser');
fs.mkdirSync(output,{recursive:true});fs.mkdirSync(temporary,{recursive:true});
const profile=fs.mkdtempSync(path.join(temporary,browserName+'-'));
const mime={'.html':'text/html','.js':'text/javascript','.wasm':'application/wasm','.json':'application/json','.png':'image/png','.css':'text/css'};
const server=http.createServer((request,response)=>{
    try{
        if(probeOnly){response.writeHead(200,{'Content-Type':'text/html'});response.end('<!doctype html><title>WebGPU capability probe</title><p>Browser capability probe only; this is not the Moon application.</p>');return;}
        const pathname=decodeURIComponent(new URL(request.url,'http://localhost').pathname);
        const file=path.resolve(root,'.'+pathname+(pathname.endsWith('/')?'index.html':''));
        if(!file.startsWith(root+path.sep)||!fs.existsSync(file)||!fs.statSync(file).isFile()){
            response.writeHead(404);response.end();return;
        }
        response.writeHead(200,{'Content-Type':mime[path.extname(file)]??'application/octet-stream',
            'Cross-Origin-Opener-Policy':'same-origin','Cross-Origin-Embedder-Policy':'require-corp','Cache-Control':'no-store'});
        fs.createReadStream(file).pipe(response);
    }catch{response.writeHead(400);response.end();}
});
await new Promise(resolve=>server.listen(0,'127.0.0.1',resolve));
const query=earthToMoon?'':('?surface-acceptance=1'+(legacy?'&surface-backend=legacy':''));
const url=`http://127.0.0.1:${server.address().port}/${query}`;
// 可視検証でも、他の作業ウィンドウによる遮蔽を地形生成性能と混同しません。
const child=spawn(binaries[browserName],[...(headless?['--headless=new']:[]),
    // Edgeは新規user-data-dirでもOSアカウントから同期を始める場合があるため、検証をゲストへ隔離します。
    '--guest','--disable-sync','--disable-extensions',
    '--disable-background-timer-throttling','--disable-renderer-backgrounding','--disable-backgrounding-occluded-windows',
    '--remote-debugging-port=0',`--user-data-dir=${profile}`,
    '--no-first-run','--no-default-browser-check','--window-size=1920,1080','about:blank'],{windowsHide:true,stdio:'ignore'});
let socket;
let launchError;
child.on('error',error=>{launchError=error;});
const summary={run,browserName,binary:binaries[browserName],pid:child.pid,url,headless,legacy,probeOnly,earthToMoon,focusEmulation,timingDiagnostics,profileIsolation:'guest-no-sync-no-extensions',viewport:[1920,1080],setupReports:[],reports:[],earthToMoonReports:[],acceptanceReports:[],errors:[],imageHashes:[],visualReviewRequired:true,completed:false};
try{
    const activePort=path.join(profile,'DevToolsActivePort');
    for(let attempt=0;!fs.existsSync(activePort)&&attempt<100;attempt++){
        if(launchError){throw launchError;}
        if(child.exitCode!==null){throw new Error('Owned browser exited before CDP became available.');}
        await delay(200);
    }
    const port=Number(fs.readFileSync(activePort,'utf8').split('\n')[0]);
    const targets=await (await fetch(`http://127.0.0.1:${port}/json/list`)).json();
    const page=targets.find(target=>target.type==='page'&&target.url==='about:blank');
    if(!page){throw new Error('Owned browser has no blank target.');}
    socket=new WebSocket(page.webSocketDebuggerUrl);
    await new Promise((resolve,reject)=>{socket.addEventListener('open',resolve,{once:true});socket.addEventListener('error',reject,{once:true});});
    let sequence=0;
    const pending=new Map();
    const call=(method,params={})=>new Promise((resolve,reject)=>{
        const id=++sequence;
        const timeout=setTimeout(()=>{pending.delete(id);reject(new Error('CDP timeout: '+method));},30000);
        pending.set(id,{resolve,reject,timeout});socket.send(JSON.stringify({id,method,params}));
    });
    socket.addEventListener('message',event=>{
        const message=JSON.parse(event.data);
        if(message.id){
            const task=pending.get(message.id);if(!task){return;}
            pending.delete(message.id);clearTimeout(task.timeout);
            if(message.error){task.reject(new Error(JSON.stringify(message.error)));}else{task.resolve(message.result);}
            return;
        }
        if(message.method==='Runtime.consoleAPICalled'){
            const line=message.params.args.map(arg=>arg.value??arg.description??'').join(' ');
            fs.appendFileSync(path.join(output,'console.log'),line+'\n');
            if(line.includes('[PlanetSurfaceVerification] api=')){summary.reports.push(line);console.log(line);}
            if(line.includes('[PlanetSurfaceVerificationSetup]')){summary.setupReports.push(line);console.log(line);}
            if(line.includes('[PlanetSurfaceAcceptance]')){summary.acceptanceReports.push(line);console.log(line);}
            if(line.includes('[EarthToMoonSurface]')){summary.earthToMoonReports.push(line);console.log(line);}
            if(message.params.type==='error'){summary.errors.push(line);}
        }
        if(message.method==='Runtime.exceptionThrown'){summary.errors.push(JSON.stringify(message.params.exceptionDetails));}
        if(message.method==='Log.entryAdded'){
            const entry=message.params.entry;
            fs.appendFileSync(path.join(output,'browser.log'),JSON.stringify(entry)+'\n');
            if(entry.level==='error'){summary.errors.push(entry.text);}
        }
    });
    await call('Runtime.enable');await call('Page.enable');await call('Log.enable');
    summary.textureDiagnostics=textureDiagnostics;
    if(textureDiagnostics){
        await call('Page.addScriptToEvaluateOnNewDocument',{source:'('+installSurfaceTextureProbe.toString()+')();'});
    }
    summary.version=await call('Browser.getVersion');
    // 背景化の切り分け専用。通常の前面ブラウザ性能の受入証拠とは分けて記録します。
    if(focusEmulation){await call('Emulation.setFocusEmulationEnabled',{enabled:true});}
    await call('Emulation.setDeviceMetricsOverride',{width:1920,height:1080,deviceScaleFactor:1,mobile:false});
    // Unityとは独立したRAF/タイマーを測り、1fpsがブラウザ側かUnity側かを切り分けます。
    // この追加計測を有効にしたrunは通常の性能受入とは別に扱います。
    if(timingDiagnostics){
        await call('Page.addScriptToEvaluateOnNewDocument',{source:`(()=>{
            const state=window.__surfaceTiming={rafFrames:0,intervalTicks:0,maxRafGapMs:0,samples:[]};
            let lastRaf=performance.now(),sampleTime=lastRaf,sampleFrames=0;
            function frame(now){state.rafFrames++;state.maxRafGapMs=Math.max(state.maxRafGapMs,now-lastRaf);lastRaf=now;requestAnimationFrame(frame);}
            requestAnimationFrame(frame);
            setInterval(()=>{
                state.intervalTicks++;const now=performance.now();
                if(now-sampleTime>=4500&&state.samples.length<60){
                    state.samples.push({atMs:now,spanMs:now-sampleTime,rafFrames:state.rafFrames-sampleFrames,
                        visibility:document.visibilityState,focused:document.hasFocus()});
                    sampleTime=now;sampleFrames=state.rafFrames;
                }
            },1000);
        })();`});
    }
    await call('Page.addScriptToEvaluateOnNewDocument',{source:`document.addEventListener('DOMContentLoaded',()=>{
        const canvas=document.querySelector('canvas');if(canvas){canvas.style.width='1920px';canvas.style.height='1080px';canvas.width=1920;canvas.height=1080;}
        const container=document.getElementById('unity-container');if(container){Object.assign(container.style,{position:'fixed',left:'0',top:'0',transform:'none'});}
        const footer=document.getElementById('unity-footer');if(footer){footer.style.display='none';}
    });`});
    await call('Page.navigate',{url});
    if(!headless){await call('Page.bringToFront');}
    if(probeOnly){
        await delay(1000);
        const probe=await call('Runtime.evaluate',{awaitPromise:true,returnByValue:true,expression:`(async()=>{
            if(!navigator.gpu){return {supported:false,reason:'navigator.gpu unavailable'};}
            const adapter=await navigator.gpu.requestAdapter({powerPreference:'high-performance'});
            if(!adapter){return {supported:false,reason:'adapter unavailable'};}
            const device=await adapter.requestDevice();
            const info=adapter.info;
            const result={supported:true,vendor:info?.vendor,architecture:info?.architecture,device:info?.device,
                description:info?.description,fallback:info?.isFallbackAdapter,features:[...adapter.features],
                maxTextureDimension2D:device.limits.maxTextureDimension2D,maxTextureArrayLayers:device.limits.maxTextureArrayLayers,
                maxStorageBufferBindingSize:device.limits.maxStorageBufferBindingSize};
            device.destroy();return result;
        })()`});
        if(probe.exceptionDetails){throw new Error(JSON.stringify(probe.exceptionDetails));}
        summary.capability=probe.result.value;
        console.log(JSON.stringify(summary.capability));
    }
    const deadline=Date.now()+(earthToMoon?180000:240000);
    let captured=0;
    let earthToMoonReadyAt=0;
    const capture=async()=>{
        const screenshot=await call('Page.captureScreenshot',{format:'png'});
        summary.imageHashes.push(createHash('sha256').update(screenshot.data,'base64').digest('hex'));
        fs.writeFileSync(path.join(output,`stage-${captured++}.png`),Buffer.from(screenshot.data,'base64'));
    };
    const acceptanceFinished=()=>summary.acceptanceReports.some(line=>
        line.includes('[PlanetSurfaceAcceptance] status=PASS')||line.includes('[PlanetSurfaceAcceptance] status=FAIL'));
    const runFinished=()=>earthToMoon?
        earthToMoonReadyAt>0&&captured>=3&&Date.now()-earthToMoonReadyAt>=10000:
        acceptanceFinished();
    while(!probeOnly&&Date.now()<deadline&&!runFinished()){
        await delay(1000);
        if(earthToMoon){
            if(!earthToMoonReadyAt&&summary.earthToMoonReports.length>0){earthToMoonReadyAt=Date.now();}
            if(earthToMoonReadyAt&&captured<3&&Date.now()-earthToMoonReadyAt>=captured*5000){await capture();}
        }else if(summary.reports.length>=1+captured*4){
            await capture();
        }
    }
    const diagnostics=await call('Runtime.evaluate',{expression:`JSON.stringify((()=>{
        const loading=document.getElementById('unity-loading-bar');
        return {userAgent:navigator.userAgent,secure:isSecureContext,gpu:!!navigator.gpu,visibility:document.visibilityState,
            focused:document.hasFocus(),timing:window.__surfaceTiming,
            loadingComplete:!loading||getComputedStyle(loading).display==='none',
            canvases:[...document.querySelectorAll('canvas')].map(c=>{const r=c.getBoundingClientRect(),s=getComputedStyle(c);
                return {width:c.width,height:c.height,visible:r.width>0&&r.height>0&&s.display!=='none'&&s.visibility!=='hidden'};}),
            text:document.body.innerText};
    })())`,returnByValue:true});
    summary.page=JSON.parse(diagnostics.result.value);
    if(textureDiagnostics){
        const textures=await call('Runtime.evaluate',{expression:'window.__surfaceTextures',returnByValue:true});
        summary.textures=textures.result.value;
    }
    if(timingDiagnostics){
        // 専用プロファイル内の追加タブや最小化を記録し、非表示化の理由を推測だけで決めません。
        summary.browserTargets=(await call('Target.getTargets')).targetInfos.filter(target=>target.type==='page');
        summary.browserWindow=await call('Browser.getWindowForTarget',{targetId:page.id});
    }
    const finalScreenshot=await call('Page.captureScreenshot',{format:'png'});
    summary.imageHashes.push(createHash('sha256').update(finalScreenshot.data,'base64').digest('hex'));
    fs.writeFileSync(path.join(output,'final.png'),Buffer.from(finalScreenshot.data,'base64'));
    Object.assign(summary,earthToMoon?
        evaluateEarthToMoonBrowserEvidence(summary):evaluateSurfaceBrowserEvidence(summary));
    if(probeOnly){summary.completed=summary.capability?.supported===true&&summary.errors.length===0;}
    if(!summary.completed){process.exitCode=1;}
}catch(error){summary.errors.push(String(error));process.exitCode=1;}
finally{
    if(socket){socket.close();}
    // この呼出しが作った専用プロファイルのプロセスだけを終了する。利用者の既存browserには触れない。
    child.kill();server.closeAllConnections();server.close();
    fs.writeFileSync(path.join(output,'result.json'),JSON.stringify(summary,null,2));
    console.log(JSON.stringify({output,completed:summary.completed,reports:summary.reports.length,errors:summary.errors.length}));
}
