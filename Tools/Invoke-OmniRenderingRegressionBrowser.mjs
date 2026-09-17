// WebGPU-only Unity Playerをlocalhostで配信し、所有するChromeプロセスからJSON/PNGを回収する。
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
    const equals = argumentValues.find(value => value.startsWith(name + '='));
    if (equals) return equals.slice(name.length + 1);
    const index = argumentValues.indexOf(name);
    return index >= 0 ? argumentValues[index + 1] : undefined;
};
const suite = optionValue('--suite');
const cases = optionValue('--cases');
const binaries = {
    chrome: 'C:/Program Files/Google/Chrome/Application/chrome.exe',
    edge: 'C:/Program Files (x86)/Microsoft/Edge/Application/msedge.exe',
};
if (!binaries[browserName]) throw new Error('Specify chrome or edge.');

const root = path.join(project, 'Build/OmniRenderingRegression/WebGPU');
if (!fs.existsSync(path.join(root, 'index.html'))) {
    throw new Error('WebGPU build index.html is missing. Build it before browser acceptance.');
}
const runId = browserName + '-' + new Date().toISOString().replace(/[:.]/g, '-');
const output = path.join(project, 'Logs/OmniRenderingRegression/WebGPU', runId);
const temporary = path.join(project, 'Temp/OmniRenderingRegressionBrowser');
fs.mkdirSync(output, {recursive: true});
fs.mkdirSync(temporary, {recursive: true});
const profile = fs.mkdtempSync(path.join(temporary, browserName + '-'));
const mime = {
    '.html': 'text/html', '.js': 'text/javascript', '.wasm': 'application/wasm',
    '.json': 'application/json', '.png': 'image/png', '.css': 'text/css',
    '.data': 'application/octet-stream',
};
const server = http.createServer((request, response) => {
    try {
        const pathname = decodeURIComponent(new URL(request.url, 'http://localhost').pathname);
        const file = path.resolve(root, '.' + pathname + (pathname.endsWith('/') ? 'index.html' : ''));
        if (!file.startsWith(root + path.sep) || !fs.existsSync(file) || !fs.statSync(file).isFile()) {
            response.writeHead(404); response.end(); return;
        }
        response.writeHead(200, {
            'Content-Type': mime[path.extname(file)] ?? 'application/octet-stream',
            'Cross-Origin-Opener-Policy': 'same-origin',
            'Cross-Origin-Embedder-Policy': 'require-corp',
            'Cache-Control': 'no-store',
        });
        fs.createReadStream(file).pipe(response);
    } catch {
        response.writeHead(400); response.end();
    }
});
await new Promise(resolve => server.listen(0, '127.0.0.1', resolve));
const launchUrl = new URL(`http://127.0.0.1:${server.address().port}/`);
if (suite) launchUrl.searchParams.set('suite', suite);
if (cases) launchUrl.searchParams.set('cases', cases);
const url = launchUrl.toString();
const child = spawn(binaries[browserName], [
    ...(headless ? ['--headless=new'] : []),
    '--guest', '--disable-sync', '--disable-extensions',
    '--disable-background-timer-throttling', '--disable-renderer-backgrounding',
    '--disable-backgrounding-occluded-windows', '--remote-debugging-port=0',
    `--user-data-dir=${profile}`, '--no-first-run', '--no-default-browser-check',
    '--window-size=1280,720', 'about:blank',
], {windowsHide: headless, stdio: 'ignore'});

let socket;
let launchError;
child.on('error', error => { launchError = error; });
const summary = {
    runId, browserName, binary: binaries[browserName], pid: child.pid, url, headless,
    viewport: [1280, 720], browserVersion: null, adapter: null,
    artifacts: [], consoleErrors: [], resultCounts: null, completed: false,
};
try {
    const activePort = path.join(profile, 'DevToolsActivePort');
    for (let attempt = 0; !fs.existsSync(activePort) && attempt < 150; attempt++) {
        if (launchError) throw launchError;
        if (child.exitCode !== null) throw new Error('Owned browser exited before CDP became available.');
        await delay(200);
    }
    if (!fs.existsSync(activePort)) throw new Error('Timed out waiting for Chrome DevTools port.');
    const port = Number(fs.readFileSync(activePort, 'utf8').split('\n')[0]);
    const targets = await (await fetch(`http://127.0.0.1:${port}/json/list`)).json();
    const page = targets.find(target => target.type === 'page' && target.url === 'about:blank');
    if (!page) throw new Error('Owned browser has no blank target.');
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
            pending.delete(id); reject(new Error('CDP timeout: ' + method));
        }, 30000);
        pending.set(id, {resolve, reject, timeout});
        socket.send(JSON.stringify({id, method, params}));
    });
    socket.addEventListener('message', event => {
        const message = JSON.parse(event.data);
        if (message.id) {
            const task = pending.get(message.id);
            if (!task) return;
            pending.delete(message.id); clearTimeout(task.timeout);
            message.error ? task.reject(new Error(JSON.stringify(message.error))) : task.resolve(message.result);
            return;
        }
        if (message.method === 'Runtime.consoleAPICalled') {
            const line = message.params.args.map(arg => arg.value ?? arg.description ?? '').join(' ');
            fs.appendFileSync(path.join(output, 'console.log'), line + '\n');
            if (message.params.type === 'error') summary.consoleErrors.push(line);
        }
        if (message.method === 'Runtime.exceptionThrown') {
            summary.consoleErrors.push(JSON.stringify(message.params.exceptionDetails));
        }
    });
    await call('Runtime.enable');
    await call('Page.enable');
    summary.browserVersion = await call('Browser.getVersion');
    await call('Emulation.setDeviceMetricsOverride', {
        width: 1280, height: 720, deviceScaleFactor: 1, mobile: false,
    });
    await call('Page.navigate', {url});
    if (!headless) await call('Page.bringToFront');

    const deadline = Date.now() + 10 * 60 * 1000;
    let artifactPayload = null;
    while (Date.now() < deadline) {
        await delay(1000);
        const evaluated = await call('Runtime.evaluate', {
            expression: `JSON.stringify(globalThis.omniRenderingRegressionArtifacts || {})`,
            returnByValue: true,
        });
        artifactPayload = JSON.parse(evaluated.result.value ?? '{}');
        if (artifactPayload['rendering-regression.json'] &&
            artifactPayload['rendering-regression.complete.json']) break;
    }
    if (!artifactPayload?.['rendering-regression.json'] ||
        !artifactPayload?.['rendering-regression.complete.json']) {
        throw new Error('Timed out waiting for completed rendering regression evidence.');
    }
    for (const [name, base64Content] of Object.entries(artifactPayload)) {
        const safeName = path.basename(name).replace(/[^A-Za-z0-9_.-]/g, '_');
        fs.writeFileSync(path.join(output, safeName), Buffer.from(base64Content, 'base64'));
        summary.artifacts.push(safeName);
    }

    const adapter = await call('Runtime.evaluate', {
        awaitPromise: true,
        returnByValue: true,
        expression: `(async()=>{
            if (!navigator.gpu) return {available:false, reason:'navigator.gpu unavailable'};
            const value = await navigator.gpu.requestAdapter({powerPreference:'high-performance'});
            if (!value) return {available:false, reason:'adapter unavailable'};
            const info = value.info;
            return {available:true, vendor:info?.vendor, architecture:info?.architecture,
                device:info?.device, description:info?.description,
                fallback:info?.isFallbackAdapter, features:[...value.features]};
        })()`,
    });
    summary.adapter = adapter.result.value;
    const run = JSON.parse(Buffer.from(
        artifactPayload['rendering-regression.json'], 'base64').toString('utf8'));
    const completion = JSON.parse(Buffer.from(
        artifactPayload['rendering-regression.complete.json'], 'base64').toString('utf8'));
    const statuses = Object.create(null);
    for (const result of run.results ?? []) {
        const name = String(result.status);
        statuses[name] = (statuses[name] ?? 0) + 1;
    }
    summary.resultCounts = statuses;
    summary.unityEnvironment = run.environment;
    summary.completed = summary.adapter?.available === true &&
        completion?.completed === true &&
        completion?.runId === run.environment?.runId &&
        completion?.resultCount === (run.results?.length ?? 0) &&
        run.environment?.webGpuVerified === true &&
        (run.results?.length ?? 0) > 0 &&
        run.results.every(result => result.status === 1 || result.status === 'Passed' ||
            result.status === 5 || result.status === 'ExpectedDiagnosticMismatch') &&
        summary.consoleErrors.length === 0;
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
    console.log(JSON.stringify({output, completed: summary.completed,
        artifacts: summary.artifacts.length, errors: summary.consoleErrors.length}));
}
