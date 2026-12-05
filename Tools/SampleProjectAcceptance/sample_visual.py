"""Compare each sample's Omni captures with its own Standard captures (no Unity, no Pillow).

Standard (installed) is the reference. Omni steps (convert, repeat, reenter) and the
Standard restore must stay within the policy tolerance of it. The baseline capture
(Standard before Core install, separate launch) is the determinism control: a scene
whose two Standard captures disagree cannot be judged and is never counted as passed.
Agreements may only explain Unavailable rows (nondeterministic, no subject, no
capture); a Failed comparison can never be agreed away here.
"""
import argparse
import hashlib
import json
from collections import Counter
from pathlib import Path
import struct
import zlib

HERE = Path(__file__).resolve().parent
POLICY = HERE / "visual-policy.json"
OMNI_STEPS = ("convert", "repeat", "reenter")
COMPARED_STEPS = (*OMNI_STEPS, "restore")
UNAVAILABLE_CATEGORIES = ("nondeterministic", "noSubject", "noCapture")
WATER_SCENE = "Assets/Samples/URP Water System/3.0.0/Water Effects Buffers/WaterEffectBuffers.unity"
LOD_SCENE = "Assets/ThirdParty/ShadingRateDemo/Scenes/LOD.unity"
SHIP_SETUP_SCENE = "Assets/Scenes/Cockpit/Scenes/ShipSetup.unity"
SUBJECT_CONTROLS = {
    "base": ("shipSetupWorm", SHIP_SETUP_SCENE, "worm", "ShipSetup Worm"),
    "water": ("waterSurface", WATER_SCENE, "water", "Water surface"),
    "shadingrate": ("lodGrass", LOD_SCENE, "lod", "LOD grass"),
}


def sha(path):
    return hashlib.sha256(Path(path).read_bytes()).hexdigest()


def decode_png(path):
    """Return (width, height, rgb bytes) for 8-bit, non-interlaced RGB/RGBA PNG files."""
    data = Path(path).read_bytes()
    if data[:8] != b"\x89PNG\r\n\x1a\n":
        raise ValueError(f"Not a PNG file: {path}")
    position, header, chunks = 8, None, []
    while position < len(data):
        length, kind = struct.unpack(">I4s", data[position:position + 8])
        body = data[position + 8:position + 8 + length]
        if kind == b"IHDR":
            header = struct.unpack(">IIBBBBB", body)
        elif kind == b"IDAT":
            chunks.append(body)
        elif kind == b"IEND":
            break
        position += 12 + length
    if header is None:
        raise ValueError(f"PNG header missing: {path}")
    width, height, depth, color, _, _, interlace = header
    if depth != 8 or color not in (2, 6) or interlace != 0:
        raise ValueError(f"Unsupported PNG format (depth={depth}, color={color}, interlace={interlace}): {path}")
    channels = 3 if color == 2 else 4
    stride = width * channels
    raw = zlib.decompress(b"".join(chunks))
    if len(raw) != height * (stride + 1):
        raise ValueError(f"PNG data length mismatch: {path}")
    rows, previous = [], bytearray(stride)
    for y in range(height):
        start = y * (stride + 1)
        kind, line = raw[start], bytearray(raw[start + 1:start + 1 + stride])
        if kind == 1:
            for i in range(channels, stride):
                line[i] = (line[i] + line[i - channels]) & 255
        elif kind == 2:
            for i in range(stride):
                line[i] = (line[i] + previous[i]) & 255
        elif kind == 3:
            for i in range(stride):
                left = line[i - channels] if i >= channels else 0
                line[i] = (line[i] + ((left + previous[i]) >> 1)) & 255
        elif kind == 4:
            for i in range(stride):
                a = line[i - channels] if i >= channels else 0
                b = previous[i]
                c = previous[i - channels] if i >= channels else 0
                p = a + b - c
                pa, pb, pc = abs(p - a), abs(p - b), abs(p - c)
                line[i] = (line[i] + (a if pa <= pb and pa <= pc else b if pb <= pc else c)) & 255
        elif kind != 0:
            raise ValueError(f"Unknown PNG filter {kind}: {path}")
        rows.append(bytes(line))
        previous = line
    pixels = b"".join(rows)
    if channels == 4:
        pixels = bytes(value for index, value in enumerate(pixels) if index % 4 != 3)
    return width, height, pixels


def differing_fraction(first, second, threshold):
    """Fraction of pixels whose largest channel difference exceeds the threshold."""
    if first[:2] != second[:2]:
        raise ValueError("Resolution mismatch")
    a, b = first[2], second[2]
    if a == b:
        return 0.0
    width = first[0] * 3
    changed = 0
    for start in range(0, len(a), width):
        row_a, row_b = a[start:start + width], b[start:start + width]
        if row_a == row_b:
            continue
        for i in range(0, width, 3):
            if (abs(row_a[i] - row_b[i]) > threshold or abs(row_a[i + 1] - row_b[i + 1]) > threshold
                    or abs(row_a[i + 2] - row_b[i + 2]) > threshold):
                changed += 1
    return changed / (first[0] * first[1])


def subject_fraction(image, threshold):
    """Fraction of pixels that differ from the most common colour (a background-only image is ~0)."""
    pixels = image[2]
    colours = Counter(pixels[i:i + 3] for i in range(0, len(pixels), 3))
    mode = colours.most_common(1)[0][0]
    count = sum(n for colour, n in colours.items()
                if max(abs(colour[0] - mode[0]), abs(colour[1] - mode[1]), abs(colour[2] - mode[2])) > threshold)
    return count / (image[0] * image[1])


def cyan_outline_presence(directory):
    """Pillow-free form of the corpus 'cyan-outline-presence' fixture check (same pixel rule and decision)."""
    directory, counts, rows = Path(directory), {}, []
    for step in ("baseline", "installed", *COMPARED_STEPS):
        paths = sorted((directory / "captures" / step).glob("*.png"))
        if len(paths) != 1:
            continue
        pixels = decode_png(paths[0])[2]
        counts[step] = sum(g > r + 35 and b > r + 35 and g > 100
                           for r, g, b in zip(pixels[0::3], pixels[1::3], pixels[2::3]))
        rows.append({"step": step, "image": str(paths[0]), "sha256": sha(paths[0]), "cyanPixels": counts[step]})
    if counts.get("baseline", 0) == 0 or counts.get("installed", 0) == 0:
        outcome = "Unavailable"
    elif any(counts.get(step) == 0 for step in COMPARED_STEPS):
        outcome = "Failed"
    else:
        outcome = "Passed" if all(step in counts for step in COMPARED_STEPS) else "Unavailable"
    return {"outcome": outcome, "check": "cyan-outline-presence", "counts": counts, "captures": rows,
            "reason": "Standardの水色outlineが変換・再変換・標準復元・再適用でも描画されること"}


def load_policy(path=POLICY):
    policy = json.loads(Path(path).read_text(encoding="utf-8-sig"))
    threshold, fraction, subject = (policy.get(key) for key in
                                    ("channelThreshold", "maxDifferentFraction", "minSubjectFraction"))
    if not isinstance(threshold, int) or not 0 <= threshold < 255:
        raise ValueError("Invalid channelThreshold")
    if not isinstance(fraction, (int, float)) or not 0 <= fraction < 1:
        raise ValueError("Invalid maxDifferentFraction")
    if not isinstance(subject, (int, float)) or not 0 < subject < 1:
        raise ValueError("Invalid minSubjectFraction")
    for item in policy.get("agreements", []):
        if item.get("category") not in UNAVAILABLE_CATEGORIES:
            raise ValueError("Agreements may only explain Unavailable categories")
        if not all(isinstance(item.get(key), str) and item[key].strip()
                   for key in ("sample", "key", "reason", "agreedBy", "agreedAt")):
            raise ValueError("Agreement requires sample, key, reason, agreedBy and agreedAt")
    policy["sha256"] = sha(path)
    return policy


def step_captures(directory, step):
    """Map capture key (scene GUID-index) to (scene path, image path) from the step receipt."""
    receipt = Path(directory) / (step + ".json")
    if not receipt.is_file():
        return None
    scenes = json.loads(receipt.read_text(encoding="utf-8-sig"))["scenes"]
    captures, uncaptured = {}, []
    for scene in scenes:
        if not scene.get("captures"):
            uncaptured.append(scene["path"])
        for file in scene.get("captures", []):
            key = Path(file).stem
            if key in captures:
                raise ValueError(f"Duplicate capture key {key} in {receipt}")
            # Receipts record absolute paths of the original run; resolve inside this result folder.
            captures[key] = (scene["path"], Path(directory) / "captures" / step / (key + ".png"))
    return captures, uncaptured


def subject_presence(directory, sample, policy):
    _, scene_path, subject, label = SUBJECT_CONTROLS[sample]
    directory = Path(directory)
    threshold = policy["channelThreshold"]
    min_subject = policy["minSubjectFraction"]
    max_repeat = policy["maxDifferentFraction"]
    rows = []
    for phase in ("baseline", "installed", *COMPARED_STEPS):
        row = {"phase": phase}
        rows.append(row)
        try:
            captures, _ = step_captures(directory, phase)
            keys = [(key, path) for key, (scene, path) in captures.items() if scene == scene_path]
            if len(keys) != 1:
                raise ValueError(f"Expected one authored {label} scene capture")
            key, authored = keys[0]
            paths = {"authored": authored,
                     "hidden": directory / "captures" / f"{phase}-{subject}-hidden" / (key + ".png"),
                     "restored": directory / "captures" / f"{phase}-{subject}-restored" / (key + ".png")}
            original, hidden, restored = (decode_png(paths[name]) for name in ("authored", "hidden", "restored"))
            first_contribution = differing_fraction(original, hidden, threshold)
            restored_contribution = differing_fraction(restored, hidden, threshold)
            restore_difference = differing_fraction(original, restored, threshold)
            row.update(firstContribution=first_contribution, restoredContribution=restored_contribution,
                       restoreDifference=restore_difference, hashes={name: sha(path) for name, path in paths.items()})
            if restore_difference > max_repeat:
                row.update(outcome="Unavailable", reason=f"{label} capture did not stabilize after restoring the subject")
            elif min(first_contribution, restored_contribution) < min_subject:
                row.update(outcome="Failed", reason=f"{label} contribution was not visible")
            else:
                row.update(outcome="Passed")
        except (OSError, ValueError, TypeError, KeyError, struct.error, zlib.error) as error:
            row.update(outcome="Unavailable", reason=str(error))
    outcomes = {row["outcome"] for row in rows}
    outcome = "Failed" if "Failed" in outcomes else "Unavailable" if "Unavailable" in outcomes else "Passed"
    return {"outcome": outcome, "rows": rows}


def inspect(directory, sample, policy):
    directory = Path(directory)
    threshold, limit = policy["channelThreshold"], policy["maxDifferentFraction"]
    agreed = {(item["sample"], item["key"]): item for item in policy.get("agreements", [])}
    rows = []

    def unavailable(key, scene, category, reason):
        agreement = agreed.get((sample, key))
        accepted = agreement is not None and agreement["category"] == category
        rows.append({"key": key, "scene": scene, "outcome": "Unavailable", "category": category, "reason": reason,
                     "agreed": accepted, "agreement": agreement if accepted else None})

    reference = step_captures(directory, "installed")
    if reference is None:
        return {"outcome": "Unavailable", "reason": "Standard capture receipt is missing", "rows": []}
    installed, uncaptured = reference
    for scene in uncaptured:
        unavailable(scene, scene, "noCapture", "Standard has no capturable Game camera")
    others = {}
    for step in ("baseline", *COMPARED_STEPS):
        result = step_captures(directory, step)
        others[step] = result[0] if result else None
    for step in COMPARED_STEPS:
        if others[step] is None:
            rows.append({"key": "*", "scene": "*", "step": step, "outcome": "Failed",
                         "reason": f"{step} receipt is missing"})
            continue
        for key in sorted(set(others[step]) - set(installed)):
            rows.append({"key": key, "scene": others[step][key][0], "step": step, "outcome": "Failed",
                         "reason": f"{step} produced a capture Standard did not"})
    for key in sorted(installed):
        scene, path = installed[key]
        if not path.is_file():
            rows.append({"key": key, "scene": scene, "outcome": "Failed", "reason": "Standard capture file is missing"})
            continue
        standard = decode_png(path)
        baseline = (others["baseline"] or {}).get(key)
        if baseline is None or not baseline[1].is_file():
            unavailable(key, scene, "nondeterministic", "Baseline control capture is missing")
            continue
        control = differing_fraction(decode_png(baseline[1]), standard, threshold)
        if control > limit:
            unavailable(key, scene, "nondeterministic",
                        f"Two Standard launches differ ({control:.4%}); time-varying or launch-dependent")
            continue
        presence = subject_fraction(standard, threshold)
        if presence < policy["minSubjectFraction"]:
            unavailable(key, scene, "noSubject", f"Standard image is near-uniform ({presence:.4%} non-background)")
            continue
        row = {"key": key, "scene": scene, "outcome": "Passed", "control": control, "subject": presence,
               "standardSha256": sha(path), "steps": {}}
        for step in COMPARED_STEPS:
            entry = (others[step] or {}).get(key)
            if entry is None or not entry[1].is_file():
                row["steps"][step] = {"outcome": "Failed", "reason": "Capture missing"}
                row["outcome"] = "Failed"
                continue
            try:
                fraction = differing_fraction(standard, decode_png(entry[1]), threshold)
            except ValueError as error:
                row["steps"][step] = {"outcome": "Failed", "reason": str(error)}
                row["outcome"] = "Failed"
                continue
            passed = fraction <= limit
            row["steps"][step] = {"outcome": "Passed" if passed else "Failed", "different": fraction,
                                  "sha256": sha(entry[1])}
            if not passed:
                row["outcome"] = "Failed"
        rows.append(row)
    counts = Counter(row["outcome"] for row in rows)
    open_unavailable = [row for row in rows if row["outcome"] == "Unavailable" and not row["agreed"]]
    compared = sum(row["outcome"] in ("Passed", "Failed") for row in rows)
    if counts["Failed"]:
        outcome, reason = "Failed", f"{counts['Failed']} capture(s) differ from Standard"
    elif compared == 0:
        outcome, reason = "Unavailable", "No capture could be compared with a deterministic Standard image"
    elif open_unavailable:
        outcome, reason = "Unavailable", f"{len(open_unavailable)} capture(s) cannot be judged and have no agreement"
    else:
        outcome, reason = "Passed", f"{compared} capture(s) match Standard"
    result = {"outcome": outcome, "reason": reason, "check": "standard-parity", "policySha256": policy["sha256"],
              "counts": dict(counts), "rows": rows}
    if sample in SUBJECT_CONTROLS:
        key, _, _, label = SUBJECT_CONTROLS[sample]
        observed = subject_presence(directory, sample, policy)
        result[key] = observed
        if outcome != "Failed" and observed["outcome"] != "Passed":
            result["outcome"] = observed["outcome"]
            result["reason"] = f"{reason}. {label} presence is {observed['outcome']}"
    return result


def write_report(directory, sample, policy):
    result = inspect(directory, sample, policy)
    (Path(directory) / "visual-parity.json").write_text(json.dumps(result, ensure_ascii=False, indent=2),
                                                        encoding="utf-8")
    return result


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("results", type=Path, help="samples-*/results folder, or one sample folder")
    parser.add_argument("--policy", type=Path, default=POLICY)
    parser.add_argument("--write", action="store_true", help="write visual-parity.json into each sample folder")
    args = parser.parse_args()
    policy = load_policy(args.policy)
    folders = [args.results] if (args.results / "installed.json").is_file() else sorted(
        path for path in args.results.iterdir() if (path / "installed.json").is_file())
    summary = {}
    for folder in folders:
        result = write_report(folder, folder.name, policy) if args.write else inspect(folder, folder.name, policy)
        summary[folder.name] = {"outcome": result["outcome"], "reason": result["reason"],
                                "failed": [{"scene": row["scene"], "key": row["key"],
                                            "steps": {step: value.get("different") for step, value in row.get("steps", {}).items()
                                                      if value["outcome"] == "Failed"} or row.get("reason")}
                                           for row in result["rows"] if row["outcome"] == "Failed"],
                                "unavailable": [{"scene": row["scene"], "category": row["category"], "agreed": row["agreed"]}
                                                for row in result["rows"] if row["outcome"] == "Unavailable"]}
    print(json.dumps(summary, ensure_ascii=False, indent=2))
    outcomes = {item["outcome"] for item in summary.values()}
    return 1 if "Failed" in outcomes else 2 if "Unavailable" in outcomes or not summary else 0


if __name__ == "__main__":
    raise SystemExit(main())
