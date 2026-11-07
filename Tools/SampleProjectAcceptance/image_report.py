"""Classify approved image pairs for review; no Unity process is started."""
import argparse
import csv
import json
from pathlib import Path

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


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--manifest", type=Path, required=True)
    parser.add_argument("--output", type=Path, required=True)
    args = parser.parse_args()
    try:
        report = generate(workflow.read(args.manifest), args.manifest.resolve().parent, args.output)
    except ModuleNotFoundError as error:
        print(json.dumps({"outcome": "Unavailable", "reason": str(error)}))
        return 2
    print(json.dumps(report["counts"]))
    return 1 if report["counts"]["Failed"] else 2 if report["counts"]["Unavailable"] else 0


if __name__ == "__main__":
    raise SystemExit(main())
