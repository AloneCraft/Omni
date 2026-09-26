// SolarSystem の Windows Player(D3D12)で受入を実行し、結果を判定する。
// 使い方: node Tools/Invoke-SolarSystemPlayer.mjs [--exe <SolarSystem.exe>] [--modes shots,static,tour] [--extra "<追加の起動引数>"]
// 出力: Logs/SolarSystem/Player/<RunId>/(report.json、complete.json、<ショット>.png、player.log、summary.json)
// 判定: Player側のエラー0件、全ショットでNaN/Inf 0個かつ円板の中心・半径が投影の予測どおり(円板検査の対象外は描画があること)、
// 静止(static)の B-Earth と B-Jupiter がそれぞれ1000フレーム、static と tour の p95 ≤ 16.7 ms・p99 ≤ 20 ms。値は現時点の検証例で恒久的な閾値ではない。
import path from 'node:path';
import fs from 'node:fs';
import {spawn} from 'node:child_process';

const project = path.resolve(import.meta.dirname, '..');
const argumentValues = process.argv.slice(2);
const optionValue = name => {
    const index = argumentValues.indexOf(name);
    return index >= 0 ? argumentValues[index + 1] : undefined;
};
const exe = path.resolve(optionValue('--exe') ?? path.join(project, 'Build/SolarSystem/Windows/SolarSystem.exe'));
const modes = optionValue('--modes') ?? 'shots,static,tour';
if (!fs.existsSync(exe)) throw new Error('Playerがありません。先にビルドしてください: ' + exe);
const runId = 'd3d12-' + new Date().toISOString().replace(/[:.]/g, '-');
const output = path.join(project, 'Logs/SolarSystem/Player', runId);
fs.mkdirSync(output, {recursive: true});
const log = message => {
    console.log(message);
    fs.appendFileSync(path.join(output, 'progress.log'), message + '\n');
};

log(`[SolarSystemPlayer] 開始: ${exe} モード=${modes} 出力=${output}`);
const started = Date.now();
const extra = (optionValue('--extra') ?? '').split(' ').filter(value => value.length > 0);
const child = spawn(exe, [
    '-solar-acceptance', modes, '-solar-output', output,
    '-screen-width', '1920', '-screen-height', '1080', '-screen-fullscreen', '0',
    '-logFile', path.join(output, 'player.log'), ...extra,
], {stdio: 'ignore'});
const exitCode = await new Promise(resolve => {
    child.on('exit', code => resolve(code));
    child.on('error', error => { log('[SolarSystemPlayer] 起動に失敗しました: ' + error); resolve(-1); });
});
log(`[SolarSystemPlayer] Playerが終了しました: 終了コード=${exitCode} 経過=${((Date.now() - started) / 1000).toFixed(0)}秒`);

const summary = {runId, exe, modes, exitCode, checks: [], completed: false};
try {
    const reportPath = path.join(output, 'report.json');
    if (!fs.existsSync(reportPath)) throw new Error('report.jsonがありません(Playerが途中で終了した可能性があります)。');
    const report = JSON.parse(fs.readFileSync(reportPath, 'utf8'));
    summary.environment = {device: report.graphicsDeviceType, gpu: report.graphicsDeviceName, quality: report.qualityLevel,
        pipeline: report.renderPipeline, screen: [report.screenWidth, report.screenHeight]};
    const check = (name, passed, detail) => {
        summary.checks.push({name, passed, detail});
        log(`[SolarSystemPlayer] ${passed ? '合格' : '不合格'} ${name}: ${detail}`);
    };
    check('Player側の受入', report.completed === true && report.errors.length === 0,
        `completed=${report.completed} エラー=${report.errors.length}件 ${report.errors.slice(0, 3).join(' / ')}`);
    if (modes.includes('shots')) {
        for (const shot of report.shots ?? []) {
            check('ショット' + shot.id, shot.nanCount === 0 && shot.diskPassed === true,
                `NaN/Inf=${shot.nanCount} 描画画素=${shot.litPixels} 円板検査=${shot.diskChecked} ${shot.note}`);
        }
    }
    const frames = new Map((report.frames ?? []).map(frame => [frame.label, frame]));
    const frameCheck = (label, minimumFrames) => {
        const frame = frames.get(label);
        if (!frame) { check(label, false, '結果がありません'); return; }
        check(label + ' p95 ≤ 16.7ms・p99 ≤ 20ms', frame.frames >= minimumFrames && frame.p95Ms <= 16.7 && frame.p99Ms <= 20,
            `${frame.frames}フレーム 平均=${frame.meanMs.toFixed(2)}ms p95=${frame.p95Ms.toFixed(2)}ms p99=${frame.p99Ms.toFixed(2)}ms 最大=${frame.maxMs.toFixed(1)}ms GPU p95=${frame.gpuP95Ms.toFixed(2)}ms`);
    };
    if (modes.includes('static')) { frameCheck('static B-Earth', 1000); frameCheck('static B-Jupiter', 1000); }
    if (modes.includes('tour')) frameCheck('tour', 100);
    summary.completed = summary.checks.length > 0 && summary.checks.every(item => item.passed);
} catch (error) {
    summary.error = String(error);
    log('[SolarSystemPlayer] ' + error);
}
fs.writeFileSync(path.join(output, 'summary.json'), JSON.stringify(summary, null, 2));
log(`[SolarSystemPlayer] 終了: 合格=${summary.completed} 出力=${output}`);
if (!summary.completed) process.exitCode = 1;
