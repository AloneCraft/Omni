// SolarSystem の WebGPU 版(Build/SolarSystem/WebGPU)を localhost で配信し、自前で起動した Chrome で受入(?solar-acceptance=<モード>)を実行して証跡を回収する。
// Tools/Invoke-EarthToMoon2Browser.mjs の分岐で、配信・CDP の手順は同じ。
// 使い方: node Tools/Invoke-SolarSystemBrowser.mjs [chrome|edge] [--build <フォルダー>] [--modes shots,static] [--query <追加のクエリ>] [--headless]
// 出力: Logs/SolarSystem/WebGPU/<RunId>/(report.json、complete.json、<ショット>.png、console.log、browser-result.json、browser-final.png)
// 合格条件: WebGPU のアダプターがあり(フォールバックでない)、Player 側の受入が完了し(エラー0件)、コンソールのエラーが0件、
// 全ショットで NaN/Inf が0個かつ円板の検査に合格し、ビルドの合計が200MB未満であること。フレーム時間は記録のみ(目安 p95 ≤ 33 ms)。
import http from 'node:http';
import path from 'node:path';
import fs from 'node:fs';
import {spawn} from 'node:child_process';
import {setTimeout as delay} from 'node:timers/promises';

const project = path.resolve(import.meta.dirname, '..');
const browserName = process.argv[2] ?? 'chrome';
const argumentValues = process.argv.slice(3);
const options = new Set(argumentValues);
const headless = options.has('--headless');
const optionValue = name => {
    const index = argumentValues.indexOf(name);
    if (index >= 0) return argumentValues[index + 1];
    return undefined;
};
const modes = optionValue('--modes') ?? 'shots,static';
const binaries = {
    chrome: 'C:/Program Files/Google/Chrome/Application/chrome.exe',
    edge: 'C:/Program Files (x86)/Microsoft/Edge/Application/msedge.exe',
};
if (!binaries[browserName]) throw new Error('chrome か edge を指定してください。');

const root = path.resolve(optionValue('--build') ?? path.join(project, 'Build/SolarSystem/WebGPU'));
if (!fs.existsSync(path.join(root, 'index.html'))) {
    throw new Error('WebGPU版の index.html がありません。先にビルドしてください: ' + root);
}
const runId = browserName + '-' + new Date().toISOString().replace(/[:.]/g, '-');
const output = path.join(project, 'Logs/SolarSystem/WebGPU', runId);
const temporary = path.join(project, 'Temp/SolarSystemBrowser');
fs.mkdirSync(output, {recursive: true});
fs.mkdirSync(temporary, {recursive: true});
const profile = fs.mkdtempSync(path.join(temporary, browserName + '-'));
const mime = {
    '.html': 'text/html', '.js': 'text/javascript', '.wasm': 'application/wasm',
    '.json': 'application/json', '.png': 'image/png', '.css': 'text/css',
    '.data': 'application/octet-stream', '.br': 'application/octet-stream', '.gz': 'application/octet-stream',
};
// Content-Encodingは付けない(Player側の展開のフォールバックで読む。Unity Playと同じく配信側の設定に依存しない確認にする)。
const server = http.createServer((request, response) => {
    try {
        const pathname = decodeURIComponent(new URL(request.url, 'http://localhost').pathname);
        const file = path.resolve(root, '.' + pathname + (pathname.endsWith('/') ? 'index.html' : ''));
        if (!file.startsWith(root + path.sep) || !fs.existsSync(file) || !fs.statSync(file).isFile()) {
            response.writeHead(404); response.end(); return;
        }
        response.writeHead(200, {
            'Content-Type': mime[path.extname(file)] ?? 'application/octet-stream',
            'Content-Length': fs.statSync(file).size,
            'Cache-Control': 'no-store',
        });
        fs.createReadStream(file).pipe(response);
    } catch {
        response.writeHead(400); response.end();
    }
});
await new Promise(resolve => server.listen(0, '127.0.0.1', resolve));
const launchUrl = new URL(`http://127.0.0.1:${server.address().port}/`);
launchUrl.searchParams.set('solar-acceptance', modes);
// 追加のクエリ(例: --query "solar-epoch=2017-10-15T00:00:00Z")。
for (const [key, value] of new URLSearchParams(optionValue('--query') ?? '')) launchUrl.searchParams.set(key, value);
const url = launchUrl.toString();
const child = spawn(binaries[browserName], [
    ...(headless ? ['--headless=new'] : []),
    '--guest', '--disable-sync', '--disable-extensions',
    '--disable-background-timer-throttling', '--disable-renderer-backgrounding',
    '--disable-backgrounding-occluded-windows', '--remote-debugging-port=0',
    `--user-data-dir=${profile}`, '--no-first-run', '--no-default-browser-check',
    '--window-size=1280,760', 'about:blank',
], {windowsHide: headless, stdio: 'ignore'});

let socket;
let launchError;
child.on('error', error => { launchError = error; });
const summary = {
    runId, browserName, url, headless, modes, viewport: [1280, 720],
    browserVersion: null, adapter: null, buildBytes: 0,
    artifacts: [], consoleErrors: [], shotChecks: [], playerCompleted: false, completed: false,
};
for (const name of fs.readdirSync(root, {recursive: true})) {
    const full = path.join(root, name);
    if (fs.statSync(full).isFile() && path.basename(full) !== 'build-report.json') summary.buildBytes += fs.statSync(full).size;
}
const log = message => {
    console.log(message);
    fs.appendFileSync(path.join(output, 'progress.log'), message + '\n');
};
try {
    log(`[SolarSystemブラウザ] 開始: ${url} ビルド=${(summary.buildBytes / 1048576).toFixed(1)}MB`);
    const activePort = path.join(profile, 'DevToolsActivePort');
    for (let attempt = 0; !fs.existsSync(activePort) && attempt < 150; attempt++) {
        if (launchError) throw launchError;
        if (child.exitCode !== null) throw new Error('ブラウザがCDPの準備前に終了しました。');
        await delay(200);
    }
    if (!fs.existsSync(activePort)) throw new Error('ChromeのDevToolsポートを待ちきれませんでした。');
    const port = Number(fs.readFileSync(activePort, 'utf8').split('\n')[0]);
    const targets = await (await fetch(`http://127.0.0.1:${port}/json/list`)).json();
    const page = targets.find(target => target.type === 'page' && target.url === 'about:blank');
    if (!page) throw new Error('起動したブラウザに空のタブがありません。');
    socket = new WebSocket(page.webSocketDebuggerUrl);
    await new Promise((resolve, reject) => {
        socket.addEventListener('open', resolve, {once: true});
        socket.addEventListener('error', reject, {once: true});
    });
    let sequence = 0;
    const pending = new Map();
    const call = (method, params = {}) => new Promise((resolve, reject) => {
        const id = ++sequence;
        const timeout = setTimeout(() => {
            pending.delete(id); reject(new Error('CDPの応答がありません: ' + method));
        }, 60000);
        pending.set(id, {resolve, reject, timeout});
        socket.send(JSON.stringify({id, method, params}));
    });
    socket.addEventListener('message', event => {
        const message = JSON.parse(event.data);
        if (message.id) {
            const task = pending.get(message.id);
            if (!task) return;
            pending.delete(message.id); clearTimeout(task.timeout);
            if (message.error) task.reject(new Error(JSON.stringify(message.error)));
            else task.resolve(message.result);
            return;
        }
        if (message.method === 'Runtime.consoleAPICalled') {
            const line = message.params.args.map(arg => arg.value ?? arg.description ?? '').join(' ');
            fs.appendFileSync(path.join(output, 'console.log'), `[${message.params.type}] ${line}\n`);
            if (message.params.type === 'error') summary.consoleErrors.push(line);
            if (line.includes('[SolarSystem受入]')) console.log(line);
        }
        if (message.method === 'Runtime.exceptionThrown') {
            summary.consoleErrors.push(JSON.stringify(message.params.exceptionDetails));
        }
    });
    await call('Runtime.enable');
    await call('Page.enable');
    summary.browserVersion = await call('Browser.getVersion');
    await call('Emulation.setDeviceMetricsOverride', {width: 1280, height: 720, deviceScaleFactor: 1, mobile: false});
    await call('Page.navigate', {url});
    if (!headless) await call('Page.bringToFront');
    // navigator.gpuは安全なコンテキスト(localhostを含む)だけに出るので、about:blankではなくページを開いてから調べる。
    await delay(3000);
    const adapter = await call('Runtime.evaluate', {
        awaitPromise: true, returnByValue: true,
        expression: `(async()=>{
            if (!navigator.gpu) return {available:false, reason:'navigator.gpu がありません'};
            const value = await navigator.gpu.requestAdapter({powerPreference:'high-performance'});
            if (!value) return {available:false, reason:'アダプターを取得できません'};
            const info = value.info;
            return {available:true, vendor:info?.vendor, architecture:info?.architecture, device:info?.device,
                description:info?.description, fallback:info?.isFallbackAdapter, features:[...value.features]};
        })()`,
    });
    summary.adapter = adapter.result.value;
    log('[SolarSystemブラウザ] アダプター: ' + JSON.stringify(summary.adapter));

    // 受入はショット12件と静止1000フレーム×2で数分なので、余裕を持って20分待つ。
    const deadline = Date.now() + 20 * 60 * 1000;
    let artifacts = {};
    while (Date.now() < deadline) {
        await delay(2000);
        const evaluated = await call('Runtime.evaluate', {
            expression: `JSON.stringify(Object.keys(globalThis.solarSystemArtifacts || {}))`, returnByValue: true,
        });
        const names = JSON.parse(evaluated.result.value ?? '[]');
        if (names.includes('complete.json')) break;
    }
    // 証跡は1件ずつ取り出す(PNGをまとめて文字列にするとCDPの応答が60秒の待ち時間を超える、EarthToMoon2で観測)。
    const listed = await call('Runtime.evaluate', {
        expression: `JSON.stringify(Object.keys(globalThis.solarSystemArtifacts || {}))`, returnByValue: true,
    });
    for (const name of JSON.parse(listed.result.value ?? '[]')) {
        const item = await call('Runtime.evaluate', {
            expression: `globalThis.solarSystemArtifacts[${JSON.stringify(name)}]`, returnByValue: true,
        });
        artifacts[name] = item.result.value;
    }
    if (!artifacts['complete.json']) throw new Error('Player側の受入が期限内に終わりませんでした。');
    for (const [name, base64Content] of Object.entries(artifacts)) {
        const safeName = path.basename(name).replace(/[^A-Za-z0-9_.-]/g, '_');
        fs.writeFileSync(path.join(output, safeName), Buffer.from(base64Content, 'base64'));
        summary.artifacts.push(safeName);
    }
    const report = JSON.parse(Buffer.from(artifacts['report.json'], 'base64').toString('utf8'));
    const completion = JSON.parse(Buffer.from(artifacts['complete.json'], 'base64').toString('utf8'));
    summary.playerCompleted = completion.completed === true && report.completed === true && report.errors.length === 0;
    summary.playerErrors = report.errors;
    for (const shot of report.shots ?? []) {
        const passed = shot.nanCount === 0 && shot.diskPassed === true;
        summary.shotChecks.push({id: shot.id, passed, nanCount: shot.nanCount, litPixels: shot.litPixels, diskChecked: shot.diskChecked, note: shot.note});
        log(`[SolarSystemブラウザ] ${shot.id}: 合格=${passed} NaN/Inf=${shot.nanCount} 描画画素=${shot.litPixels} 円板検査=${shot.diskChecked} ${shot.note}`);
    }
    summary.frames = report.frames ?? [];
    for (const frame of summary.frames) {
        log(`[SolarSystemブラウザ] ${frame.label}: ${frame.frames}フレーム 平均=${frame.meanMs.toFixed(2)}ms p95=${frame.p95Ms.toFixed(2)}ms p99=${frame.p99Ms.toFixed(2)}ms 最大=${frame.maxMs.toFixed(1)}ms`);
    }
    summary.sizeLimitBytes = 200 * 1024 * 1024;
    summary.completed = summary.adapter?.available === true && summary.adapter?.fallback !== true &&
        summary.playerCompleted && summary.consoleErrors.length === 0 &&
        summary.shotChecks.length > 0 && summary.shotChecks.every(check => check.passed) &&
        summary.buildBytes < summary.sizeLimitBytes;
    const screenshot = await call('Page.captureScreenshot', {format: 'png'});
    fs.writeFileSync(path.join(output, 'browser-final.png'), Buffer.from(screenshot.data, 'base64'));
    if (!summary.completed) process.exitCode = 1;
} catch (error) {
    summary.consoleErrors.push(String(error));
    process.exitCode = 1;
} finally {
    if (socket) socket.close();
    child.kill();
    server.closeAllConnections(); server.close();
    fs.writeFileSync(path.join(output, 'browser-result.json'), JSON.stringify(summary, null, 2));
    log(`[SolarSystemブラウザ] 終了: 合格=${summary.completed} コンソールのエラー=${summary.consoleErrors.length}件 出力=${output}`);
}
