"""Classify approved image pairs for review; no Unity process is started."""
import argparse
import csv
import json
from pathlib import Path
import struct
import zlib

import sample_visual
import workflow


def compare_pair(pair, base, output):
    from PIL import Image, ImageChops
    row = {"id": pair["id"], "sample": pair.get("sample", pair["id"]), "stage": pair.get("stage", "Unknown"),
           "outcome": "Unavailable", "changedPixels": None,
           "changedFraction": None, "reason": "", "folder": "00_unavailable"}
    reference, actual = (workflow.resolve(base, pair[key]) for key in ("reference", "actual"))
    try:
        for path, key in ((reference, "referenceSha256"), (actual, "actualSha256")):
            if not pair.get(key) or workflow.evidence(path).get("sha256") != pair[key]:
                raise ValueError("Missing or changed image fingerprint: " + key)
        visibility = workflow.resolve(base, pair["visibility"])
        if workflow.evidence(visibility).get("sha256") != pair["visibilitySha256"]:
            raise ValueError("Subject evidence changed")
        proof = workflow.read(visibility)
        if (proof.get("referenceSha256") != pair["referenceSha256"] or proof.get("actualSha256") != pair["actualSha256"]
                or proof.get("referenceSubjectPixels", 0) <= 0 or proof.get("actualSubjectPixels", 0) <= 0):
            raise ValueError("Subject visibility is not established for both images")
        tolerance = pair.get("channelTolerance", 0)
        fraction = pair.get("allowedChangedFraction", 0)
        if not isinstance(tolerance, int) or not 0 <= tolerance <= 255 or not isinstance(fraction, (int, float)) or not 0 <= fraction <= 1:
            raise ValueError("Invalid comparison tolerance")
        if (tolerance or fraction) and not pair.get("toleranceReason"):
            raise ValueError("Nonzero tolerances require an approval reason")
        if pair.get("invariantOutcome") not in ("Passed", "Failed"):
            raise ValueError("Fixture invariant evidence is unavailable")
        with Image.open(reference) as first, Image.open(actual) as second:
            a, b = first.convert("RGBA"), second.convert("RGBA")
            if a.size != b.size:
                raise ValueError("Resolution mismatch")
            diff = ImageChops.difference(a, b)
            pixels = list(diff.get_flattened_data() if hasattr(diff, "get_flattened_data") else diff.getdata())
            changed = sum(max(pixel) > tolerance for pixel in pixels)
            raw_changed = sum(max(pixel) > 0 for pixel in pixels)
            ratio = changed / len(pixels)
            passed = ratio <= fraction and pair.get("invariantOutcome") == "Passed"
            row.update(outcome="Passed" if passed else "Failed", changedPixels=changed,
                       rawChangedPixels=raw_changed, changedFraction=ratio,
                       channelTolerance=tolerance, allowedChangedFraction=fraction)
            row["folder"] = ("99_passed_exact" if passed and raw_changed == 0 else "90_passed_within_limit" if passed else
                             "10_failed_10pct_plus" if ratio >= .1 else "20_failed_1_to_10pct" if ratio >= .01 else "30_failed_under_1pct")
            row["reason"] = "Image and fixture invariants passed" if passed else "Image difference or fixture invariant failed"
            target = output / row["folder"] / pair["id"]
            target.mkdir(parents=True)
            a.save(target / "reference.png")
            b.save(target / "actual.png")
            # RGB visualization preserves differences in alpha as visible intensity.
            delta = Image.new("RGB", a.size)
            delta.putdata([(max(p), 0, 0) for p in pixels])
            delta.save(target / "difference.png")
    except (OSError, ValueError, KeyError) as error:
        row["reason"] = str(error)
    target = output / row["folder"] / pair["id"]
    target.mkdir(parents=True, exist_ok=True)
    (target / "comparison.json").write_text(json.dumps(row, ensure_ascii=False, indent=2), encoding="utf-8")
    return row


def generate(manifest, base, output):
    import re
    pairs = manifest["pairs"]
    names = [pair["id"] for pair in pairs]
    if not pairs or len(set(names)) != len(names) or any(not re.fullmatch(r"[A-Za-z0-9_-]{1,100}", name) for name in names):
        raise ValueError("Image pairs require unique safe identifiers")
    output.mkdir(parents=True, exist_ok=False)
    rows = [compare_pair(pair, base, output) for pair in pairs]
    rows.sort(key=lambda row: (row["folder"], -(row["changedFraction"] or 0), -(row["changedPixels"] or 0)))
    with (output / "summary.csv").open("w", encoding="utf-8-sig", newline="") as stream:
        writer = csv.DictWriter(stream, fieldnames=["id", "sample", "stage", "outcome", "changedPixels", "changedFraction", "folder", "reason"])
        writer.writeheader()
        writer.writerows({key: row[key] for key in writer.fieldnames} for row in rows)
    summary = {"counts": {state: sum(row["outcome"] == state for row in rows) for state in ("Passed", "Failed", "Unavailable")}, "pairs": rows}
    summary["samples"] = {sample: {"total": sum(row["sample"] == sample for row in rows),
                                    "failed": sum(row["sample"] == sample and row["outcome"] == "Failed" for row in rows),
                                    "unavailable": sum(row["sample"] == sample and row["outcome"] == "Unavailable" for row in rows)}
                          for sample in sorted({row["sample"] for row in rows})}
    (output / "report.json").write_text(json.dumps(summary, ensure_ascii=False, indent=2), encoding="utf-8")
    return summary


def bisect_differences(points, bounds, *, probe_size=32):
    """Split the longer image axis and keep every half containing changed pixels."""
    if not points:
        return None
    x, y, width, height = bounds
    branch = {"bounds": list(bounds), "differentPixels": len(points)}
    if max(width, height) <= probe_size:
        return branch
    axis = 0 if width >= height else 1
    half = bounds[axis + 2] // 2
    pivot = bounds[axis] + half
    lower = list(bounds)
    upper = list(bounds)
    lower[axis + 2] = half
    upper[axis] = pivot
    upper[axis + 2] -= half
    left = [point for point in points if point[axis] < pivot]
    right = [point for point in points if point[axis] >= pivot]
    children = [node for node in (bisect_differences(left, lower, probe_size=probe_size),
                                   bisect_differences(right, upper, probe_size=probe_size)) if node]
    branch["splitAxis"] = "x" if axis == 0 else "y"
    branch["splitPixel"] = pivot
    branch["children"] = children
    return branch


def write_formal_comparison(first, second, threshold, output):
    width, height, reference = first
    if second[:2] != (width, height):
        raise ValueError("Resolution mismatch")
    actual = second[2]
    divider = b"\xef\xef\xef" * 4
    rows = bytearray()
    changed_points = []
    stride = width * 3
    for start in range(0, len(reference), stride):
        left, middle = reference[start:start + stride], actual[start:start + stride]
        mask = bytearray()
        for offset in range(0, stride, 3):
            pixel = left[offset:offset + 3]
            changed = any(abs(a - b) > threshold for a, b in zip(pixel, middle[offset:offset + 3]))
            if changed:
                changed_points.append((offset // 3, start // stride))
            mask.extend((255, 63, 148) if changed else (value // 2 for value in pixel))
        rows.extend(b"\0" + divider.join((left, middle, mask)))

    def chunk(kind, data):
        return struct.pack(">I", len(data)) + kind + data + struct.pack(">I", zlib.crc32(kind + data))

    header = struct.pack(">IIBBBBB", width * 3 + 8, height, 8, 2, 0, 0, 0)
    with output.open("xb") as stream:
        stream.write(b"\x89PNG\r\n\x1a\n" + chunk(b"IHDR", header)
                     + chunk(b"IDAT", zlib.compress(rows, 3)) + chunk(b"IEND", b""))
    return len(changed_points), width * height, bisect_differences(changed_points, (0, 0, width, height))


def generate_formal_review(receipt, policy, output):
    """Present failed comparisons from a frozen decision without changing its outcome."""
    recorded = workflow.read(receipt)
    if recorded.get("policySha256") != policy["sha256"]:
        raise ValueError("The visual receipt refers to a different policy fingerprint")
    output.mkdir(parents=True, exist_ok=False)
    captured = {step: (sample_visual.step_captures(receipt.parent, step) or ({}, []))[0]
                for step in ("installed", *sample_visual.COMPARED_STEPS)}
    pairs = []
    for row in recorded["rows"]:
        if row["outcome"] != "Failed":
            continue
        key, scene = row["key"], row["scene"]
        failure_steps = {step: item for step, item in row.get("steps", {}).items() if item["outcome"] == "Failed"}
        if not failure_steps:
            failure_steps = {row.get("step"): row}
        for step, recorded_pair in failure_steps.items():
            entry = {"scene": scene, "capture": key, "referenceStep": "installed", "step": step,
                     "image": None, "reason": recorded_pair.get("reason")}
            pairs.append(entry)
            if not recorded_pair.get("sha256") or not row.get("standardSha256"):
                entry["reason"] = entry["reason"] or "A verifiable image pair was not recorded"
                continue
            try:
                reference_scene, standard = captured["installed"][key]
                actual_scene, actual = captured[step][key]
                if reference_scene != scene or actual_scene != scene:
                    raise ValueError("The capture receipts do not match the recorded scene")
                if sample_visual.sha(standard) != row["standardSha256"] or sample_visual.sha(actual) != recorded_pair["sha256"]:
                    raise ValueError("A capture fingerprint differs from the formal receipt")
                name = f"comparison-{len(pairs):04d}.png"
                threshold = recorded_pair.get("channelThreshold", policy["channelThreshold"])
                raw, total, regions = write_formal_comparison(
                    sample_visual.decode_png(standard), sample_visual.decode_png(actual),
                    threshold, output / name)
                entry.update(image=name, rawDifferentPixels=raw, totalPixels=total, channelThreshold=threshold,
                             differenceRegions=regions,
                             scoredDifferentFraction=recorded_pair.get("scoredDifferent", recorded_pair["different"]),
                             thinPlateOrderOnlyPixels=recorded_pair.get("thinPlateOrderOnlyPixels", 0),
                             referenceSha256=row["standardSha256"], actualSha256=recorded_pair["sha256"])
            except (OSError, ValueError, TypeError, KeyError, struct.error, zlib.error) as error:
                entry["reason"] = str(error)
    summary = {"visualReceipt": str(receipt), "visualReceiptSha256": sample_visual.sha(receipt),
               "policySha256": policy["sha256"], "outcome": recorded["outcome"],
               "channelThreshold": policy["channelThreshold"], "highlightedPixels": "raw", "pairs": pairs}
    (output / "report.json").write_text(json.dumps(summary, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")
    return summary


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    mode = parser.add_mutually_exclusive_group(required=True)
    mode.add_argument("--manifest", type=Path)
    mode.add_argument("--formal-visual", type=Path)
    parser.add_argument("--policy", type=Path)
    parser.add_argument("--output", type=Path, required=True)
    args = parser.parse_args()
    if args.formal_visual:
        if not args.policy:
            parser.error("--formal-visual requires the Run's frozen --policy")
        summary = generate_formal_review(args.formal_visual.resolve(), sample_visual.load_policy(args.policy), args.output)
        print(json.dumps({"outcome": summary["outcome"], "failedComparisons": len(summary["pairs"]),
                          "images": sum(pair["image"] is not None for pair in summary["pairs"])}))
        return 0 if all(pair["image"] for pair in summary["pairs"]) else 2
    if args.policy:
        parser.error("--policy requires --formal-visual")
    try:
        report = generate(workflow.read(args.manifest), args.manifest.resolve().parent, args.output)
    except ModuleNotFoundError as error:
        print(json.dumps({"outcome": "Unavailable", "reason": str(error)}))
        return 2
    print(json.dumps(report["counts"]))
    return 1 if report["counts"]["Failed"] else 2 if report["counts"]["Unavailable"] else 0


if __name__ == "__main__":
    raise SystemExit(main())
