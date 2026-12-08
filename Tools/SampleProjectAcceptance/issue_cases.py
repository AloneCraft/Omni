"""Register a reviewed, independently reproduced report for the render acceptance stage."""
import hashlib
import json
import math
from pathlib import Path
import re
import shutil


ROOT = Path(__file__).resolve().parent / "IssueCases"
SCENE = "MinimalReproduction.unity"


def read(path):
    return json.loads(path.read_text(encoding="utf-8-sig"))


def sha(path):
    return hashlib.sha256(path.read_bytes()).hexdigest()


def valid_id(value):
    if not re.fullmatch(r"[A-Za-z0-9][A-Za-z0-9_-]{0,62}", value):
        raise ValueError("Invalid issue ID")
    return value


def measurement(data, expected):
    if data.get("schema") != 1 or data.get("status") != expected:
        raise ValueError("Unexpected independent validation status")
    first, repeat, control, target, threshold = (data[k] for k in
        ("first", "repeat", "withoutTargets", "targetContribution", "threshold"))
    if not all(isinstance(v, (int, float)) and math.isfinite(v) and 0 <= v <= 255
               for v in (first, repeat, control, target, threshold)):
        raise ValueError("Invalid pixel measurements")
    if not 0 < threshold or target <= 1 or control >= threshold:
        raise ValueError("Missing target or negative control")
    if expected == "Reproduced" and min(first, repeat) < threshold:
        raise ValueError("Original defect did not recur twice")
    if expected == "Fixed" and (not data.get("expectFixed") or max(first, repeat) >= threshold):
        raise ValueError("Fixed output still exhibits the defect")
    roi = data["roi"]
    rect = [roi[k] for k in ("x", "y", "width", "height")]
    if any(type(v) is not int for v in rect) or min(rect) < 0 or min(rect[2:]) == 0:
        raise ValueError("Invalid region")
    width, height = data["width"], data["height"]
    if (any(type(v) is not int or not 1 <= v <= 1920 for v in (width, height))
            or rect[0] + rect[2] > width or rect[1] + rect[3] > height):
        raise ValueError("Region outside capture resolution")
    return rect, threshold


def entries(root=ROOT):
    return sorted(root.glob("*/case.json"))


def files(root=ROOT):
    for entry in entries(root):
        for name in ("case.json", SCENE, SCENE + ".meta", "validation.json"):
            yield entry.parent / name


def replay(entry, project, invoke, evidence):
    case = read(entry)
    issue = valid_id(case["id"])
    scene = entry.with_name(SCENE)
    if sha(scene) != case["sceneSha256"]:
        raise ValueError("Registered scene fingerprint changed")
    target = project / "Assets" / SCENE
    marker = project / "ProjectSettings/OmniIssueWorkspace.txt"
    size = project / "ProjectSettings/OmniIssueResolution.txt"
    result = project / "issue-validation.json"
    paths = (target, target.with_suffix(".unity.meta"), marker, result, size)
    if any(p.exists() for p in paths):
        raise ValueError("Reserved issue replay paths already exist in disposable project")
    # This project belongs to the acceptance run. Keep failure evidence before cleaning its inputs.
    try:
        shutil.copyfile(scene, target)
        shutil.copyfile(entry.with_name(SCENE + ".meta"), paths[1])
        marker.write_text("omni-issue/1", encoding="utf-8")
        size.write_text(",".join(map(str, case["resolution"])), encoding="utf-8")
        invoke("issue-" + issue, ("-omniIssueFixed", "-omniIssueRoi", ",".join(map(str, case["roi"])),
                                   "-omniIssueThreshold", str(case["threshold"])))
        observed = read(result)
        roi, threshold = measurement(observed, "Fixed")
        if (observed["sceneSha256"] != case["sceneSha256"] or roi != case["roi"] or threshold != case["threshold"]
                or [observed["width"], observed["height"]] != case["resolution"]
                or any(observed.get(key) != case[key] for key in ("graphicsApi", "colorSpace", "pipelineProfile"))):
            raise ValueError("Replay inputs differ from registered case")
    finally:
        if result.is_file():
            shutil.copyfile(result, evidence / ("issue-" + issue + ".json"))
        for path in paths:
            path.unlink(missing_ok=True)
