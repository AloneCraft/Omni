// EarthToMoon2のWindows Player(D3D12)で受入(計画書P12)を実行し、結果を判定する。
// 使い方: node Tools/Invoke-EarthToMoon2Player.mjs [--exe <EarthToMoon2.exe>] [--modes through,static,shots] [--extra "<追加の起動引数>"]
// 出力: Logs/EarthToMoon2/Player/<RunId>/(report.json、complete.json、<ショット>.png、player.log、summary.json)
// 判定: 通し再生(through)のp95 ≤ 16.7 ms、p99 ≤ 20 ms、静止(static)のS3とS8がそれぞれ1000フレーム、
// 全ショットでNaN/Infが0個・黒い画素が5割未満、Player側のエラーが0件。値は現時点の検証例で、恒久的な閾値ではない。
import path from 'node:path';
import fs from 'node:fs';
import {spawn} from 'node:child_process';

const project = path.resolve(import.meta.dirname, '..');
const argumentValues = process.argv.slice(2);
const optionValue = name => {
    const index = argumentValues.indexOf(name);
    if (index >= 0) return argumentValues[index + 1];
    return undefined;
};
const exe = path.resolve(optionValue('--exe') ?? path.join(project, 'Build/EarthToMoon2/Windows/EarthToMoon2.exe'));
const modes = optionValue('--modes') ?? 'through,static,shots';
if (!fs.existsSync(exe)) throw new Error('Playerがありません。先にビルドしてください: ' + exe);
const runId = 'd3d12-' + new Date().toISOString().replace(/[:.]/g, '-');
const output = path.join(project, 'Logs/EarthToMoon2/Player', runId);
fs.mkdirSync(output, {recursive: true});
const log = message => {
    console.log(message);
    fs.appendFileSync(path.join(output, 'progress.log'), message + '\n');
};

log(`[EarthToMoon2Player] 開始: ${exe} モード=${modes} 出力=${output}`);
const started = Date.now();
// 診断用の追加の起動引数(例: --extra "-e2-cloudvolume 1 -e2-static C1,S1")。空白で区切って渡す。
const extra = (optionValue('--extra') ?? '').split(' ').filter(value => value.length > 0);
const child = spawn(exe, [
    '-e2-acceptance', modes, '-e2-output', output,
    '-screen-width', '1920', '-screen-height', '1080', '-screen-fullscreen', '0',
    '-logFile', path.join(output, 'player.log'), ...extra,
], {stdio: 'ignore'});
const exitCode = await new Promise(resolve => {
    child.on('exit', code => resolve(code));
    child.on('error', error => { log('[EarthToMoon2Player] 起動に失敗しました: ' + error); resolve(-1); });
});
log(`[EarthToMoon2Player] Playerが終了しました: 終了コード=${exitCode} 経過=${((Date.now() - started) / 1000).toFixed(0)}秒`);

const summary = {runId, exe, modes, exitCode, checks: [], completed: false};
try {
    const reportPath = path.join(output, 'report.json');
    if (!fs.existsSync(reportPath)) throw new Error('report.jsonがありません(Playerが途中で終了した可能性があります)。');
    const report = JSON.parse(fs.readFileSync(reportPath, 'utf8'));
    summary.environment = {device: report.graphicsDeviceType, gpu: report.graphicsDeviceName, quality: report.qualityLevel,
        pipeline: report.renderPipeline, screen: [report.screenWidth, report.screenHeight]};
    const check = (name, passed, detail) => {
        summary.checks.push({name, passed, detail});
        log(`[EarthToMoon2Player] ${passed ? '合格' : '不合格'} ${name}: ${detail}`);
    };
    check('Player側の受入', report.completed === true && report.errors.length === 0,
        `completed=${report.completed} エラー=${report.errors.length}件 ${report.errors.slice(0, 3).join(' / ')}`);
    const frames = new Map((report.frames ?? []).map(frame => [frame.label, frame]));
    if (modes.includes('through')) {
        const through = frames.get('through');
        if (!through) check('通し再生', false, '結果がありません');
        else {
            check('通し再生 p95 ≤ 16.7ms', through.p95Ms <= 16.7, `${through.frames}フレーム p95=${through.p95Ms.toFixed(2)}ms 平均=${through.meanMs.toFixed(2)}ms GPU p95=${through.gpuP95Ms.toFixed(2)}ms`);
            check('通し再生 p99 ≤ 20ms', through.p99Ms <= 20, `p99=${through.p99Ms.toFixed(2)}ms 最大=${through.maxMs.toFixed(1)}ms 20ms超=${through.over20Ms}フレーム`);
            for (const frame of report.frames) {
                if (frame.label.startsWith('through ')) log(`[EarthToMoon2Player]   区間 ${frame.label.substring(8)}: p95=${frame.p95Ms.toFixed(2)}ms p99=${frame.p99Ms.toFixed(2)}ms 最大=${frame.maxMs.toFixed(1)}ms GPU p95=${frame.gpuP95Ms.toFixed(2)}ms`);
            }
        }
    }
    if (modes.includes('static')) {
        for (const id of ['S3', 'S8']) {
            const frame = frames.get('static ' + id);
            if (!frame) { check('静止' + id, false, '結果がありません'); continue; }
            check('静止' + id + ' 1000フレーム', frame.frames >= 1000,
                `${frame.frames}フレーム p95=${frame.p95Ms.toFixed(2)}ms p99=${frame.p99Ms.toFixed(2)}ms GPU p95=${frame.gpuP95Ms.toFixed(2)}ms ${frame.note}`);
        }
    }
    if (modes.includes('shots')) {
        for (const shot of report.shots ?? []) {
            check('ショット' + shot.id, shot.nanCount === 0 && shot.blackFraction < 0.5 && shot.meanLuminance > 0.02,
                `平均輝度=${shot.meanLuminance.toFixed(4)} 黒=${(shot.blackFraction * 100).toFixed(2)}% NaN/Inf=${shot.nanCount}(検査=${shot.nanChecked}) 収束=${shot.surfaceReady} ${shot.level}`);
        }
    }
    summary.completed = summary.checks.length > 0 && summary.checks.every(item => item.passed);
} catch (error) {
    summary.error = String(error);
    log('[EarthToMoon2Player] ' + error);
}
fs.writeFileSync(path.join(output, 'summary.json'), JSON.stringify(summary, null, 2));
log(`[EarthToMoon2Player] 終了: 合格=${summary.completed} 出力=${output}`);
if (!summary.completed) process.exitCode = 1;
