"""Prepare isolated development project copies for URP manufacturing and qualification."""

import json
import os
from pathlib import Path
import shutil
import subprocess
from uuid import uuid4

import accept


CANDIDATES = Path("ProjectSettings/Omni/UrpProfileCandidates~")
HOST_SETTINGS = Path("UserSettings/OmniUrpQualification.json")


def write_json(path, value):
    """Publish a complete JSON file with an atomic same-directory rename."""
    path.parent.mkdir(parents=True, exist_ok=True)
    pending = path.with_name(f"{path.name}.{uuid4().hex}.tmp")
    try:
        pending.write_text(json.dumps(value, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")
        pending.replace(path)
    finally:
        pending.unlink(missing_ok=True)


def host_config():
    def path(name, default):
        return Path(os.environ.get(name, default)).resolve()

    state = path("BGO_STATE", r"F:\CodexBackgroundOps")
    mailbox = os.environ.get("OMNI_URP_BGO_MAILBOX")
    settings = accept.harness.REPO / HOST_SETTINGS
    if not mailbox and settings.is_file():
        settings_data = accept.read(settings)
        if not isinstance(settings_data, dict):
            raise ValueError(f"BackgroundOps の設定を JSON オブジェクトで指定してください。{settings}")
        mailbox = settings_data.get("mailbox")
    if not isinstance(mailbox, str) or not Path(mailbox).is_absolute():
        raise ValueError("登録済み BackgroundOps メールボックスの絶対パスを "
                         "UserSettings/OmniUrpQualification.json の mailbox に設定してください。")
    mailbox = Path(mailbox).resolve()
    if mailbox == state:
        raise ValueError("共有 BackgroundOps の state とは別に、登録済みメールボックスを指定してください。")
    return {
        "bgo": path("OMNI_URP_BGO", r"F:\OmniAcceptanceHost\AcceptedBackgroundOps\BackgroundOps.exe"),
        "bgoState": state,
        "mailbox": mailbox,
        "transport": "file",
        "temp": path("OMNI_URP_TEMP", r"D:\CodexTemp"),
        "memoryGuard": path("OMNI_URP_MEMORY_GUARD", r"G:\AI\Skills\MachineMemoryGuard\MemoryGuard.py"),
    }


def clone_project(source, destination, output, *, extra_excluded=(), include_package_cache=True):
    if (source / "Assets/OmniAcceptance").exists():
        raise ValueError("The project already contains an OmniAcceptance fixture")
    excluded = (source / CANDIDATES, source / "Assets/OmniActiveShaderConverter",
                source / "ProjectSettings/Omni/UrpProfileActivation~", *extra_excluded)
    folders = ["Assets", "Packages", "ProjectSettings"]
    if include_package_cache:
        folders.append("Library/PackageCache")
    with (output / "copy.log").open("wb") as log:
        for folder in folders:
            if not (source / folder).is_dir():
                raise ValueError(f"Project input is unavailable: {folder}")
            result = subprocess.run(["robocopy.exe", str(source / folder), str(destination / folder),
                                     "/E", "/XJ", "/R:1", "/W:1", "/MT:2", "/NFL", "/NDL", "/NP",
                                     "/XD", *map(str, excluded)], stdout=log, stderr=subprocess.STDOUT)
            if result.returncode >= 8:
                raise OSError(f"Project copy failed ({result.returncode}): {folder}; see copy.log")
    write_json(destination / "ProjectSettings/Omni/RenderingMode.json", {"mode": "Standard"})
    harness = destination / "Assets/OmniAcceptance/Editor"
    harness.mkdir(parents=True)
    for name in ("SampleAcceptance.cs", "SampleRsuvInput.cs", "RepresentativeAcceptance.cs"):
        shutil.copyfile(accept.HERE / name, harness / name)
    shutil.copyfile(accept.HERE / "SamplePlayerAcceptance.cs", harness.parent / "SamplePlayerAcceptance.cs")
