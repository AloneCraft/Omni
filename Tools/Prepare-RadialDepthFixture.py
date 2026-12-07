"""Prepare a new isolated Radial depth fixture from a Git snapshot.

Build it with Unity batchmode, -buildTarget Win64 and
-executeMethod RadialDepthAcceptanceBuilder.BuildWindows via the shared broker.
Run the resulting Player with -force-d3d12 and --depth-output=<new directory>.
"""
import argparse
import json
from pathlib import Path
import subprocess
import tarfile
import tempfile


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("project", type=Path, help="New isolated Unity project directory")
    parser.add_argument("--revision", default="HEAD", help="Git snapshot containing the fixture")
    args = parser.parse_args()
    repo = Path(subprocess.check_output(
        ["git", "rev-parse", "--show-toplevel"], cwd=Path(__file__).resolve().parent, text=True).strip())
    project = args.project.resolve()

    def git(*arguments):
        return subprocess.check_output(["git", *arguments], cwd=repo)

    revision = git("rev-parse", "--verify", "--end-of-options", args.revision + "^{tree}").decode().strip()
    fixture = "Assets/Developer/Verification/Integration/DepthAcceptance"
    shader_roots = [
        "Assets/Omni/Core/Runtime/Sharders",
        "Assets/Omni/Core/Editor/Sharders",
        "Assets/Omni/Demos/SolarSystem/Shaders",
        "Assets/Omni/Demos/CosmicScale/Shaders/Common",
    ]
    mimas = "Assets/Omni/Demos/SolarSystem/Meshes/Mimas.asset"
    picker = shader_roots[1] + "/RadialGpuPicker.shader"
    plane = "Assets/Developer/Prototypes/VirtualGeometry/Shaders/RadialScaledPlane.shader"
    contract = fixture + "/Runtime/RadialDepthContract.shader"
    paths = git("ls-tree", "-r", "--name-only", revision, "--", *shader_roots).decode().splitlines()
    shaders = [path for path in paths if path.endswith((".hlsl", "/SolarBodyLit.shader"))]
    inputs = [*shaders, mimas, picker, plane, fixture, "ProjectSettings/ProjectVersion.txt", "Packages/manifest.json"]
    project.mkdir(exist_ok=False)
    with tempfile.TemporaryFile(dir=project) as archive_file:
        subprocess.run(["git", "archive", revision, "--", *inputs], cwd=repo, stdout=archive_file, check=True)
        archive_file.seek(0)
        with tarfile.open(fileobj=archive_file) as archive:
            archive.extractall(project, filter="data")

    manifest = project / "Packages/manifest.json"
    dependencies = json.loads(manifest.read_bytes())["dependencies"]
    required = {name: version for name, version in dependencies.items()
                if name.startswith("com.unity.modules.") or name == "com.unity.render-pipelines.universal"}
    manifest.write_text(json.dumps({"dependencies": required}, indent=2), encoding="utf-8")
    (project / mimas).replace(project / "Assets/Mimas.asset")
    (project / contract).replace(project / "Assets/RadialDepthContract.shader")
    (project / (contract + ".meta")).replace(project / "Assets/RadialDepthContract.shader.meta")
    picker_path = project / picker
    picker_text = picker_path.read_text(encoding="utf-8").replace(
        "../../Runtime/Sharders/", "Assets/Omni/Core/Runtime/Sharders/")
    (project / "Assets/DepthPicker.shader").write_text(picker_text, encoding="utf-8")
    picker_path.unlink()
    (project / "depth-acceptance-project.txt").write_text(revision + "\n", encoding="utf-8")
    print(project)


if __name__ == "__main__":
    main()
