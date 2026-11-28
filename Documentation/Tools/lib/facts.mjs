// 版数などの事実を、プロジェクトの正本のファイルから読む。文書へ手で書いた版数は、ここで読んだ値と突き合わせる。
import fs from 'node:fs';
import path from 'node:path';
import { repoRoot } from './paths.mjs';

const read = (rel) => fs.readFileSync(path.join(repoRoot, ...rel.split('/')), 'utf8');

/** 文書に出してよい Unity のパッケージ(本体が依存するもののうち、利用者が版を気にするもの)。 */
export const SHOWN_PACKAGES = [
	['com.unity.render-pipelines.universal', 'Universal RP'],
	['com.unity.shadergraph', 'Shader Graph'],
	['com.unity.visualeffectgraph', 'Visual Effect Graph'],
	['com.unity.inputsystem', 'Input System'],
	['com.unity.timeline', 'Timeline'],
	['com.unity.cinemachine', 'Cinemachine'],
	['com.unity.burst', 'Burst'],
	['com.unity.mathematics', 'Mathematics'],
	['com.unity.entities', 'Entities'],
	['com.unity.entities.graphics', 'Entities Graphics'],
];

export function loadFacts() {
	const unityDev = /m_EditorVersion:\s*(\S+)/.exec(read('ProjectSettings/ProjectVersion.txt'))?.[1] ?? null;
	const manifest = JSON.parse(read('Packages/manifest.json'));
	const packaging = JSON.parse(read('Packaging/packages.json'));
	const compatibility = JSON.parse(read('Assets/Omni/Core/Documentation/UrpCompatibility.json'));

	const profileDir = path.join(repoRoot, 'Assets', 'Omni', 'Core', 'VersionedUrp~', 'Compatibility');
	const profiles = fs.existsSync(profileDir)
		? fs
				.readdirSync(profileDir)
				.filter((f) => f.endsWith('.json'))
				.sort()
				.map((f) => JSON.parse(fs.readFileSync(path.join(profileDir, f), 'utf8')))
		: [];

	const changelog = read('CHANGELOG.md').replace(/\r\n/g, '\n');
	const releasedVersions = [...changelog.matchAll(/^## \[(\d+\.\d+\.\d+)\]/gm)].map((m) => m[1]);

	return {
		unityDev,
		unityMinimum: packaging.minimumUnity ?? null,
		devPackages: manifest.dependencies ?? {},
		corePackageName: packaging.core?.name ?? null,
		coreDependencies: packaging.core?.dependencies ?? [],
		packageNames: [packaging.core?.name, packaging.samples?.name, packaging.experimental?.name, packaging.demoSample?.name].filter(Boolean),
		compatibility,
		profiles,
		changelog,
		releasedVersions,
	};
}

/** 文書に書いてよい Unity の版(完全な版の表記)。 */
export function knownUnityVersions(facts) {
	const set = new Set([facts.unityDev, facts.unityMinimum]);
	for (const p of facts.profiles) set.add(p.unityVersion);
	for (const o of facts.compatibility.localObservations ?? []) set.add(o.unity);
	set.delete(null);
	return set;
}

/** 文書に書いてよい URP の版(17.6 や 17.6.0)。 */
export function knownUrpVersions(facts) {
	const set = new Set();
	const add = (v) => {
		if (!v) return;
		set.add(v);
		const parts = v.split('.');
		if (parts.length >= 2) set.add(`${parts[0]}.${parts[1]}`);
	};
	add(facts.devPackages['com.unity.render-pipelines.universal']);
	for (const s of facts.compatibility.unityUrpSeries ?? []) add(s.urp);
	for (const o of facts.compatibility.localObservations ?? []) add(o.urp);
	for (const p of facts.profiles) for (const d of p.dependencies ?? []) if (d.name === 'com.unity.render-pipelines.universal') add(d.version);
	return set;
}
