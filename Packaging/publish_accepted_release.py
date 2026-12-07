"""Assemble, check and (on request) release the accepted Core with Samples and Demo, from this machine.

CI does not build Core. The accepted, signed archive lives only in Distribution/<version>/ (not in git),
so the Release is made here, after the release verdict, from a clean worktree of the tag:

1. verdict.py must report releasable for the scope file (R1-R12, receipt included).
2. The tag's Core sources must equal the receipted commit's (later commits may change other files only).
3. Samples and Demo are built in a clean `git worktree` of the tag (LFS from the local cache), the Demo
   embeds the accepted Core, and validate_packages.py checks all three assets.
4. Without flags this only builds and checks (dry run). --create-draft creates a draft Release with the
   assets; --publish makes an existing draft public after its assets match the local files.

usage: python Packaging/publish_accepted_release.py --tag v0.1.0 --scope <scope.json> --results <results>
       --catalog <corpus samples.json> [--create-draft | --publish]
"""
import argparse
import hashlib
import os
import json
from pathlib import Path
import shutil
import subprocess
import sys
import tempfile

REPO = Path(__file__).resolve().parents[1]
HARNESS = REPO / "Tools/SampleProjectAcceptance"
SOURCE_PATHS = ("Assets/Omni/Core", "Assets/Omni/Samples/QuickStart",
                "Assets/Developer/Editor/ShaderManufacturing/OmniDistributionPackageBuilder.cs",
                "Packaging/packages.json")  # same as provenance.SOURCE_PATHS


def harness_modules():
    """Imported only when releasing: CI runs this folder's unit tests without the Windows harness."""
    sys.path.insert(0, str(HARNESS))
    import provenance
    import verdict
    if tuple(provenance.SOURCE_PATHS) != SOURCE_PATHS:
        raise ReleaseError("Receipt source paths changed; update SOURCE_PATHS")
    return provenance, verdict


class ReleaseError(Exception):
    pass


def run(*command, cwd=REPO, capture=True, env=None):
    result = subprocess.run(command, cwd=cwd, capture_output=capture, encoding="utf-8",
                            env=None if env is None else {**os.environ, **env})
    if result.returncode != 0:
        raise ReleaseError(f"{' '.join(map(str, command))} failed: {(result.stderr or result.stdout or '').strip()}")
    return (result.stdout or "").strip()


def sha(path):
    return hashlib.sha256(Path(path).read_bytes()).hexdigest()


def version_of(tag):
    if not tag.startswith("v") or len(tag) < 2:
        raise ReleaseError("Tag must look like v0.1.0")
    return tag[1:]


def check_sources(tag, receipt, repo=REPO):
    """The tag may come after the receipted commit, but not with different Core sources."""
    tag_commit = run("git", "rev-parse", tag + "^{commit}", cwd=repo)
    changed = run("git", "diff", "--name-only", receipt["commit"], tag_commit, "--",
                  *SOURCE_PATHS, cwd=repo)
    if changed:
        raise ReleaseError("Core sources differ between the receipted commit and the tag: " + changed.splitlines()[0])
    return tag_commit


def assemble(tag, archive, work, repo=REPO, ref=None):
    """Build Samples and Demo from a clean worktree of the tag (or ref); Core is the accepted archive."""
    version = version_of(tag)
    tree = Path(work) / "tree"
    dist = Path(work) / "dist"
    # Unity paths exceed MAX_PATH, and LFS content is fetched after checkout from the local cache
    # (the same Assets/Omni/** scope the old CI used). Options are per command, not written to config.
    run("git", "-c", "core.longpaths=true", "worktree", "add", "--detach", str(tree), ref or tag, cwd=repo,
        env={"GIT_LFS_SKIP_SMUDGE": "1"})
    try:
        run("git", "-c", "core.longpaths=true", "lfs", "pull", "--include=Assets/Omni/**", cwd=tree)
        dist.mkdir(parents=True)
        core = dist / f"Omni-{version}.tgz"
        shutil.copyfile(archive, core)
        python = sys.executable
        run(python, "-B", "Packaging/build_packages.py", "timeline", "--tag", tag, "--out", str(dist), cwd=tree)
        run(python, "-B", "Packaging/build_packages.py", "experimental", "--tag", tag, "--out", str(dist), cwd=tree)
        run(python, "-B", "Packaging/build_packages.py", "samples", "--tag", tag, "--out", str(dist), cwd=tree)
        run(python, "-B", "Packaging/build_packages.py", "demo", "--tag", tag, "--out", str(dist),
            "--core-tgz", str(core), "--experimental-tgz", str(dist / f"Omni.Experimental-{version}.tgz"), cwd=tree)
        run(python, "-B", "Packaging/build_packages.py", "demo-unitypackage", "--tag", tag, "--out", str(dist), cwd=tree)
        files = [core, dist / f"Omni-Demos-{version}.unitypackage", dist / f"Omni.Timeline-{version}.tgz", dist / f"Omni.Experimental-{version}.tgz", dist / f"Omni.Samples-{version}.tgz",
                 dist / f"Omni.Demo-{version}.zip"]
        manifest = {"version": version, "files": [{"name": f.name, "bytes": f.stat().st_size, "sha256": sha(f)}
                                                   for f in files]}
        unity = run(python, "-B", "-c", "import sys; sys.path.insert(0, 'Packaging'); import omni_pkg as op; "
                    "print(op.unity_version(op.repo_root())[0])", cwd=tree)
        manifest["unity"] = unity
        (dist / "release-manifest.json").write_text(json.dumps(manifest, indent=2) + "\n", encoding="utf-8")
        (dist / "SHA256SUMS.txt").write_text("".join(f"{item['sha256']}  {item['name']}\n" for item in manifest["files"]),
                                             encoding="utf-8", newline="\n")
        run(python, "-B", "Packaging/validate_packages.py", "--dir", str(dist), "--tag", tag, cwd=tree)
        run("dotnet", "run", "--project", str(Path(repo) / "Developer/Omni.Developer.Cli.csproj"),
            "--configuration", "Release", "--no-launch-profile", "--", "release", "notes",
            "--root", str(tree), "--tag", tag, "--dist", str(dist), "--out", str(dist / "release-notes.md"),
            "--unity-validation", "skipped", cwd=repo)
        if sha(core) != sha(archive):
            raise ReleaseError("Core archive changed while assembling")
        return dist, files
    finally:
        run("git", "worktree", "remove", "--force", str(tree), cwd=repo)


def main(argv=None):
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--tag", required=True)
    parser.add_argument("--scope", type=Path, required=True)
    parser.add_argument("--results", type=Path, required=True)
    parser.add_argument("--catalog", type=Path, required=True)
    parser.add_argument("--work", type=Path, help="empty folder for the worktree and assets (default: a new temp folder)")
    action = parser.add_mutually_exclusive_group()
    action.add_argument("--create-draft", action="store_true")
    action.add_argument("--publish", action="store_true")
    args = parser.parse_args(argv)
    try:
        version = version_of(args.tag)
        scope = json.loads(args.scope.read_text(encoding="utf-8-sig"))
        _, verdict = harness_modules()
        judged = verdict.evaluate(scope, args.results, args.catalog)
        if not judged["releasable"]:
            failed = {key: row["detail"] for key, row in judged["requirements"].items() if row["outcome"] != "Passed"}
            raise ReleaseError("Release verdict is not releasable: " + json.dumps(failed, ensure_ascii=False)[:800])
        receipt = json.loads(Path(scope["receipt"]).read_text(encoding="utf-8"))
        if receipt.get("version") != version:
            raise ReleaseError(f"Receipt is for {receipt.get('version')}, not {version}")
        tag_commit = check_sources(args.tag, receipt)
        archive = Path(scope["archive"])
        work = args.work or Path(tempfile.mkdtemp(prefix="omni-release-"))
        if args.work and args.work.exists() and any(args.work.iterdir()):
            raise ReleaseError("Work folder must be empty")
        dist, files = assemble(args.tag, archive, work, ref=tag_commit)
        assets = [*files, dist / "SHA256SUMS.txt"]
        print(json.dumps({"tag": args.tag, "commit": tag_commit, "core": receipt["packageSha256"],
                          "assets": {f.name: sha(f) for f in assets}, "notes": str(dist / "release-notes.md")}, indent=2))
        if args.create_draft:
            prerelease = ["--prerelease"] if "-" in version else []
            run("gh", "release", "create", args.tag, "--draft", "--verify-tag", *prerelease,
                "--title", f"Omni v{version}", "--notes-file", str(dist / "release-notes.md"), *map(str, assets))
            print("Draft created. Review it on GitHub, then run again with --publish.")
        elif args.publish:
            listed = json.loads(run("gh", "release", "view", args.tag, "--json", "isDraft,assets"))
            if not listed.get("isDraft"):
                raise ReleaseError("The release is not a draft")
            remote = {item["name"]: item.get("size") for item in listed.get("assets", [])}
            local = {f.name: f.stat().st_size for f in assets}
            if remote != local:
                raise ReleaseError(f"Draft assets differ from the locally assembled ones: {remote} vs {local}")
            run("gh", "release", "edit", args.tag, "--draft=false")
            print("Published.")
        else:
            print("Dry run: nothing was uploaded. Use --create-draft to create the draft Release.")
        return 0
    except (ReleaseError, OSError, ValueError, KeyError) as error:
        print("ERROR: " + str(error), file=sys.stderr)
        return 1


if __name__ == "__main__":
    sys.exit(main())
