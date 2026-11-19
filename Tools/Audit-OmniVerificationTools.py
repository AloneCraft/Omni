"""Omni の検証用スクリプトを、読み取り専用で棚卸しする。"""

import argparse
from collections import defaultdict
from hashlib import sha256
import json
import os
from pathlib import Path
import re
import stat
import subprocess
from tempfile import NamedTemporaryFile


TOOL_EXTENSIONS = {".py", ".ps1", ".psm1", ".cs", ".cmd", ".bat", ".sh", ".js", ".exe", ".dll"}
REFERENCE_EXTENSIONS = TOOL_EXTENSIONS - {".exe", ".dll"} | {".md", ".json", ".xml", ".yml", ".yaml", ".toml", ".txt", ".asset"}
EXCLUDED_DIRS = {".git", "__pycache__", "node_modules", ".venv", "deps"}
SCHEMA = 2
PROCESS_OBSERVER = r"""
$ErrorActionPreference = 'Stop'
[Console]::InputEncoding = [Text.UTF8Encoding]::new($false)
[Console]::OutputEncoding = [Text.UTF8Encoding]::new($false)
$request = [Console]::In.ReadToEnd() | ConvertFrom-Json
$children = @{}
foreach ($path in $request.paths) {
    $leaf = [IO.Path]::GetFileName($path).ToLowerInvariant()
    if (!$children.ContainsKey($leaf)) { $children[$leaf] = [Collections.Generic.List[string]]::new() }
    $children[$leaf].Add($path)
}
$parts = @($children.Keys | Sort-Object { -$_.Length } | ForEach-Object { [regex]::Escape($_) })
$pattern = [regex]::new('(?<![\w.-])(?:' + ($parts -join '|') + ')(?![\w.-])')
$references = [Collections.Generic.List[object]]::new()
$unreadable = 0
foreach ($process in Get-CimInstance -ClassName Win32_Process -Property ProcessId,ExecutablePath,CommandLine) {
    if (!$process.CommandLine -and !$process.ExecutablePath) { $unreadable++; continue }
    $image = ([string]$process.ExecutablePath).Replace('\','/').ToLowerInvariant()
    $text = ([string]$process.CommandLine).Replace('\','/').ToLowerInvariant()
    $mentions = @($pattern.Matches($text) | ForEach-Object Value)
    $leaves = @($mentions)
    if ($image) { $leaves += [IO.Path]::GetFileName($image) }
    foreach ($leaf in $leaves | Sort-Object -Unique) {
        if (!$children.ContainsKey($leaf)) { continue }
        foreach ($path in $children[$leaf]) {
            $relative = $path.ToLowerInvariant()
            $absolute = $request.root + '/' + $relative
            if ($image -ceq $absolute) { $kind = 'executable' }
            elseif ($text.Contains($absolute) -or ($relative.Contains('/') -and $text.Contains($relative))) {
                $kind = 'command-path'
            } elseif ($leaf -cin $mentions) {
                $kind = 'command-name'
            } else { continue }
            $references.Add(@{pid=[int]$process.ProcessId;target=$path;evidence=$kind})
        }
    }
}
@{ unreadable=$unreadable; references=@($references.ToArray()) } | ConvertTo-Json -Depth 4 -Compress
"""


def git(project, *args, input_bytes=None):
    """Git の索引を読み取る。検索結果が空の場合は空リストとして扱う。"""
    result = subprocess.run(["git", *args], cwd=project, input=input_bytes, capture_output=True, check=False)
    if result.returncode == 1 and args[0] == "grep":
        return []
    result.check_returncode()
    return result.stdout.decode("utf-8", errors="replace").strip("\0").split("\0") if result.stdout else []


def reparse(path):
    attributes = path.lstat()
    return path.is_symlink() or bool(getattr(attributes, "st_file_attributes", 0) & stat.FILE_ATTRIBUTE_REPARSE_POINT)


def checked_directory(project, relative, *, create=False):
    """棚卸し対象と保存先をワークスペース内の通常ディレクトリに限定する。"""
    relative = Path(relative)
    if relative.is_absolute() or ".." in relative.parts:
        raise ValueError(f"Workspace-relative directory expected: {relative}")
    resolved = project
    for part in relative.parts:
        resolved = resolved / part
        if not resolved.exists() and create:
            resolved.mkdir(exist_ok=True)
        if not resolved.is_dir() or reparse(resolved):
            raise ValueError(f"Unavailable directory: {resolved}")
    return resolved


def walk_scope(project, scope, problems):
    def on_error(error):
        problems.add(str(error.filename))

    def usable(path):
        try:
            if not reparse(path):
                return True
        except OSError:
            pass
        problems.add(path.relative_to(project).as_posix())
        return False

    for directory, folders, names in os.walk(scope, onerror=on_error):
        parent = Path(directory)
        folders[:] = [
            folder for folder in folders
            if folder.casefold() not in EXCLUDED_DIRS and usable(parent / folder)
        ]
        for name in names:
            path = parent / name
            if path.suffix.casefold() in REFERENCE_EXTENSIONS | TOOL_EXTENSIONS and usable(path):
                yield path.relative_to(project).as_posix()


def fingerprint(path):
    info = path.stat()
    return [info.st_size, info.st_mtime_ns, info.st_ctime_ns, info.st_ino]


def hash_file(path):
    digest = sha256()
    with path.open("rb") as stream:
        for chunk in iter(lambda: stream.read(256 * 1024), b""):
            digest.update(chunk)
    return digest.hexdigest()


def classify_reference(text, names, candidates, source):
    """実際のパス参照と、複数に当たり得るファイル名参照を区別する。"""
    text = re.sub(r"/+", "/", text.casefold().replace("\\", "/"))
    edges = []
    for name in names:
        for target in candidates[name]:
            if source == target:
                continue
            full_path = target.casefold()
            relative = os.path.relpath(target, str(Path(source).parent)).casefold().replace("\\", "/")
            qualified = full_path in text or ("/" in relative and relative in text)
            edges.append([target, "path" if qualified else "name"])
    return edges


def read_state(path):
    try:
        state = json.loads(path.read_text(encoding="utf-8"))
        if state.get("schema") == SCHEMA:
            return state
    except (OSError, ValueError):
        pass
    return {}


def observe_processes(project, paths):
    """候補名・パスとの照合だけを子プロセスで行い、引数の原文を保存しない。"""
    report = {"status": "unavailable", "references": []}
    if os.name != "nt":
        return {**report, "reason": "Windows process inventory is required."}
    if not paths:
        return {"status": "empty-scope", "references": []}

    request = {"root": project.as_posix().casefold(), "paths": paths}
    try:
        result = subprocess.run(
            ["powershell.exe", "-NoProfile", "-NonInteractive", "-Command", PROCESS_OBSERVER],
            input=json.dumps(request).encode("ascii"), capture_output=True, check=True, timeout=30,
        )
        observed = json.loads(result.stdout.decode("utf-8-sig"))
        if not isinstance(observed.get("references"), list) or not isinstance(observed.get("unreadable"), int):
            return {**report, "reason": "Invalid process inventory response."}
        targets = set(paths)
        evidence = {"executable", "command-path", "command-name"}
        references = []
        for item in observed["references"]:
            if (item.get("target") in targets and item.get("evidence") in evidence and
                    isinstance(item.get("pid"), int) and item["pid"] > 0):
                references.append({key: item[key] for key in ("pid", "target", "evidence")})
        return {"status": "observed", "unreadableProcesses": observed["unreadable"],
                "references": sorted(references, key=lambda edge: (edge["target"], edge["pid"], edge["evidence"]))}
    except (OSError, subprocess.SubprocessError, ValueError, AttributeError):
        # WMI の元応答やプロセス引数をレポートへ流さない。
        return {**report, "reason": "Process inventory did not return a usable response."}


def write_json(path, data):
    with NamedTemporaryFile(mode="w", encoding="utf-8", dir=path.parent, delete=False) as temporary:
        temporary_path = Path(temporary.name)
        try:
            json.dump(data, temporary, indent=2, ensure_ascii=False)
            temporary.write("\n")
        except BaseException:
            temporary.close()
            temporary_path.unlink(missing_ok=True)
            raise
    try:
        temporary_path.replace(path)
    finally:
        temporary_path.unlink(missing_ok=True)


def audit(project, scopes, output, *, include_processes=False):
    tracked = {name.casefold() for name in git(project, "ls-files", "-z")}
    problems = set()
    scoped_files = set()
    for scope in scopes:
        scoped_files.update(walk_scope(project, scope, problems))

    paths = sorted(name for name in scoped_files if Path(name).suffix.casefold() in TOOL_EXTENSIONS)
    candidates = defaultdict(list)
    for path in paths:
        candidates[Path(path).name.casefold()].append(path)

    if output.exists() and reparse(output):
        raise ValueError(f"Invalid inventory report path: {output}")
    previous = read_state(output)
    previous_files = previous.get("fingerprints", {})
    previous_references = previous.get("referenceCache", {})
    signatures = {}
    edges = []
    new_references = {}
    reused_hashes = reused_references = 0
    tracked_references = set()
    changed_references = []
    head = git(project, "rev-parse", "--verify", "HEAD")[0].strip()
    for source in paths:
        try:
            current = fingerprint(project / source)
            cached = previous_files.get(source, {})
            if cached.get("stat") == current:
                digest = cached["sha256"]
                reused_hashes += 1
            else:
                digest = hash_file(project / source)
                if current != fingerprint(project / source):
                    problems.add(source)
                    continue
            signatures[source] = {"stat": current, "sha256": digest}
        except OSError:
            problems.add(source)

    names_key = sha256("\n".join(paths).encode("utf-8")).hexdigest()
    if candidates:
        patterns = "\n".join(sorted(candidates)) + "\n"
        pathspecs = [f":(glob)**/*{suffix}" for suffix in sorted(REFERENCE_EXTENSIONS)]
        changed_references = git(project, "diff", "--no-ext-diff", "--name-only", "-z", "HEAD", "--", *pathspecs)
        if previous.get("namesKey") == names_key and previous.get("head") == head:
            tracked_references.update(previous.get("trackedSources", []))
            # 前回の作業ツリー変更を取り消した場合にも、同じ参照元を読み直す。
            tracked_references.update(previous.get("changedSources", []))
        else:
            tracked_references.update(git(
                project, "grep", "--threads=2", "-lziIF", "-f", "-", "--", *pathspecs, input_bytes=patterns.encode("utf-8")
            ))
        tracked_references.update(changed_references)
        name_pattern = re.compile(
            r"(?<![\w.])(?:" + "|".join(re.escape(name) for name in sorted(candidates, key=lambda s: (-len(s), s))) + r")(?![\w.])"
        )
        for source in sorted(scoped_files | tracked_references):
            path = project / source
            if path.suffix.casefold() not in REFERENCE_EXTENSIONS or not path.is_file():
                continue
            try:
                if reparse(path):
                    problems.add(source)
                    continue
                current = fingerprint(path)
                cached = previous_references.get(source, {})
                if previous.get("namesKey") == names_key and cached.get("stat") == current:
                    matches = cached["targets"]
                    reused_references += 1
                elif current[0] > 4 * 1024 * 1024:
                    problems.add(source)
                    continue
                else:
                    data = path.read_bytes()
                    text = data.decode("utf-16" if data.startswith((b"\xff\xfe", b"\xfe\xff")) else "utf-8-sig", errors="replace")
                    found = sorted(set(name_pattern.findall(text.casefold())))
                    matches = classify_reference(text, found, candidates, source)
                    if current != fingerprint(path):
                        problems.add(source)
                        continue
                new_references[source] = {"stat": current, "targets": matches}
                edges.extend({"source": source, "target": target, "evidence": evidence} for target, evidence in matches)
            except OSError:
                problems.add(source)

    groups = defaultdict(list)
    for path, signature in signatures.items():
        groups[signature["sha256"]].append(path)
    incoming = {edge["target"] for edge in edges}
    processes = observe_processes(project, paths) if include_processes else {"status": "not-requested", "references": []}
    live_targets = {edge["target"] for edge in processes["references"]}
    inventory = [
        {
            "path": path,
            "gitTracked": path.casefold() in tracked,
            "processMention": path in live_targets,
            "disposition": (
                "keep-process-reference" if path in live_targets else
                "tracked" if path.casefold() in tracked else
                "referenced" if path in incoming else "keep-unverified"
            ),
            "size": signatures[path]["stat"][0] if path in signatures else None,
        }
        for path in paths
    ]
    report = {
        "schema": SCHEMA,
        "scopes": [scope.relative_to(project).as_posix() for scope in scopes],
        "summary": {
            "tools": len(inventory),
            "tracked": sum(item["gitTracked"] for item in inventory),
            "referenced": len(incoming),
            "referenceEdges": len(edges),
            "processMentions": len(live_targets),
            "duplicateGroups": sum(len(group) > 1 for group in groups.values()),
            "reusedHashes": reused_hashes,
            "reusedReferenceReads": reused_references,
        },
        "inventory": inventory,
        "duplicateGroups": [group for group in groups.values() if len(group) > 1],
        "references": edges,
        "unreadableOrChanged": sorted(problems),
        "processAndExternalReferences": "unverified",
        "processObservation": processes,
        "eligibleForAutomaticRemoval": [],
        "fingerprints": signatures,
        "referenceCache": new_references,
        "namesKey": names_key,
        "head": head,
        "trackedSources": sorted(tracked_references),
        "changedSources": changed_references,
    }
    write_json(output, report)
    return report


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--scope", action="append", required=True, help="workspace-relative directory; repeat for several roots")
    parser.add_argument("--observe-processes", action="store_true", help="also observe Windows process image and argument references")
    args = parser.parse_args()
    project = Path(__file__).resolve().parent.parent
    scopes = [checked_directory(project, scope) for scope in args.scope]
    state = checked_directory(project, "TestResults/VerificationTooling/Inventory", create=True)
    scope_key = sha256("\n".join(sorted(str(scope) for scope in scopes)).encode("utf-8")).hexdigest()[:16]
    output = state / f"tools-{scope_key}.json"
    report = audit(project, scopes, output, include_processes=args.observe_processes)
    print(json.dumps({"report": str(output), **report["summary"]}, ensure_ascii=True))


if __name__ == "__main__":
    main()
