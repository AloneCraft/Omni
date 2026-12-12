"""Run the actual C# scene exclusion method independently of the Unity Editor."""

import argparse
import json
from pathlib import Path
import shutil
import subprocess
import tempfile

from verdict import expected_release_scenes
from work_plan import UNSUPPORTED_SAMPLE_SCENES


HERE = Path(__file__).resolve().parent
ROOT = HERE.parents[1]
SAMPLE_SCENES = (
    "Assets/Samples/HDRPFeatureExampleScene.unity", "Assets/Samples/TerrainHDRP.unity",
    "Assets/HDRP/Scene.unity", "Assets/BiRP/Scene.unity", "Assets/Samples/Normal.unity",
)
GENERATED_SCENES = (
    "Assets/OmniAcceptance/generated.unity", "Assets/BuildTools/generated.unity", "Assets/Radial/generated.unity",
)


def newest_net9_installation(parent):
    versions = [path for path in parent.glob("9.0.*") if path.is_dir() and path.name[4:].isdigit()]
    if not versions:
        raise FileNotFoundError(f"No .NET 9 installation in {parent}")
    return max(versions, key=lambda path: int(path.name[4:]))


def release_scenes(catalog_path):
    catalog = json.loads(catalog_path.read_text(encoding="utf-8"))
    roster = [item["name"] for item in catalog["samples"] if item["role"] == "convert"]
    scope = json.loads((HERE / "release-scope.example.json").read_text(encoding="utf-8"))
    pin = scope["sceneInventory"]
    selected, _ = expected_release_scenes({**pin, "path": ROOT / pin["path"]}, roster)
    return selected


def probe_source(scenes):
    source = (HERE / "SampleAcceptance.cs").read_text(encoding="utf-8")
    start = source.index("    static string Exclusion(string path)")
    end = source.index("\n    static void", start)
    selected = ",\n".join(f"        ({json.dumps(sample)}, {json.dumps(path)})" for sample, path in scenes)
    excluded = ", ".join(map(json.dumps, GENERATED_SCENES))
    pipeline_exclusions = ",\n".join(
        f"        ({json.dumps(path)}, {json.dumps(reason)})" for path, reason in UNSUPPORTED_SAMPLE_SCENES.items())
    return f"""using System;
class Test {{
{source[start:end]}
    static int Main() {{
        foreach (var (sample, path) in new (string, string)[] {{
{selected}
        }})
            if (Exclusion(path) != null) throw new Exception($"Sample scene was excluded: {{sample}}/{{path}}");
        foreach (string path in new[] {{ {excluded} }})
            if (Exclusion(path) == null) throw new Exception($"Generated fixture was included: {{path}}");
        foreach (var (path, reason) in new (string, string)[] {{
{pipeline_exclusions}
        }})
            if (Exclusion(path) != reason) throw new Exception($"Pipeline exclusion reason changed: {{path}}");
        Console.WriteLine("Passed: {len(scenes)} expected sample entries, {len(GENERATED_SCENES)} generated fixture controls, {len(UNSUPPORTED_SAMPLE_SCENES)} pipeline exclusions");
        return 0;
    }}
}}
"""


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--release-catalog", type=Path, help="Also check every scene in the SHA-pinned release scope")
    args = parser.parse_args()

    executable = shutil.which("dotnet")
    if not executable:
        raise FileNotFoundError("dotnet was not found on PATH")
    dotnet = Path(executable).resolve()
    sdk = newest_net9_installation(dotnet.parent / "sdk")
    targeting_pack = newest_net9_installation(dotnet.parent / "packs/Microsoft.NETCore.App.Ref")
    compiler = sdk / "Roslyn/bincore/csc.dll"
    refs = sorted((targeting_pack / "ref/net9.0").glob("*.dll"))
    if not compiler.is_file() or not refs:
        raise FileNotFoundError("The .NET 9 Roslyn compiler or reference assemblies are missing")

    scenes = [("regression", path) for path in SAMPLE_SCENES]
    if args.release_catalog:
        scope = release_scenes(args.release_catalog)
        scenes.extend((sample, path) for sample, paths in sorted(scope.items()) for path in sorted(paths))
        print(f"Pinned release scope: {len(scope)} samples, {sum(map(len, scope.values()))} scenes", flush=True)

    results = ROOT / "TestResults/SampleProjects"
    results.mkdir(parents=True, exist_ok=True)
    out = Path(tempfile.mkdtemp(prefix="scene-scope-contract-", dir=results))
    print(f"Scene scope evidence: {out}", flush=True)
    source = out / "Probe.cs"
    source.write_text(probe_source(scenes), encoding="utf-8")
    library = out / "probe.dll"
    flags = ["-nologo", "-nostdlib+", "-target:exe", f'-out:"{library}"']
    flags.extend(f'-reference:"{path}"' for path in refs)
    flags.append(f'"{source}"')
    response = out / "compile.rsp"
    response.write_text("\n".join(flags), encoding="utf-8")
    (out / "probe.runtimeconfig.json").write_text(json.dumps({"runtimeOptions": {
        "tfm": "net9.0", "framework": {"name": "Microsoft.NETCore.App", "version": "9.0.0"},
    }}), encoding="utf-8")
    with (out / "compile.log").open("wb") as log:
        subprocess.run([dotnet, compiler, f"@{response}"], stdout=log, stderr=subprocess.STDOUT, check=True,
                       creationflags=subprocess.CREATE_NO_WINDOW)
    completed = subprocess.run([dotnet, library], capture_output=True, creationflags=subprocess.CREATE_NO_WINDOW)
    (out / "probe.log").write_bytes(completed.stdout + completed.stderr)
    print((completed.stdout + completed.stderr).decode("utf-8", errors="replace"), end="")
    return completed.returncode


if __name__ == "__main__":
    raise SystemExit(main())
