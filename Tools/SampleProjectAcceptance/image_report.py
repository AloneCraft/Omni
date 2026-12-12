"""Classify approved image pairs for review; no Unity process is started."""
import argparse
from collections import Counter, defaultdict
import csv
import hashlib
from html import escape
import json
from pathlib import Path
import re
import shutil
import struct
import tempfile
import zlib
from urllib.parse import quote

import comparison_animation
import sample_visual
import workflow


STAGE_LABELS = {
    "installed": "Core導入後の標準",
    "convert": "初回対数化",
    "repeat": "対数のまま再変換",
    "restore": "標準に復元",
    "reenter": "標準から対数を再適用",
}
COMPARISON_STAGE_ORDER = {"convert": "01", "repeat": "02", "restore": "03", "reenter": "04"}
KAGE_BALL_SCENE = "Assets/Samples/Unity Toon Shader/0.15.1-preview/URP/Scenes/KageBall/KageBall.unity"
KAGE_BALL_CAPTURE = "84e407fe6ccc4b6291f02236f927d15e-0"
# The two areas were reviewed at 640 × 360 with the authored Main Camera.
KAGE_BALL_REGIONS = (("球の下端", (29, 250, 452, 272)), ("床の影", (29, 272, 452, 327)))
SCENE_FOCUS = {
    "GlitchEffect": "色付き物体の輪郭が横にずれる範囲",
    "LargeWorld": "赤青の板の前後順と、矩形の縁や立方体の描画",
    "SSAO": "建物の縁と、面が接する部分の陰影",
    "MixedFOV": "画角の異なるベースカメラとオーバーレイの境界",
    "PaintSplat": "デカールの形、色、貼り付く位置",
    "DistortTunnel": "噴射の軌跡と、その周囲の歪み",
    "TrailEffect": "移動する物体が残す軌跡",
    "KeepFrame": "画面に保持された像と周囲の更新",
    "KageBall": "球の下側の輪郭と床に落ちる影",
    "MirrorTest": "ミラー内の反射対象とミラー面の境界",
    "OasisScene": "水面の反射、右奥の霧、ヤシの落ち影",
    "WaterEffectBuffers": "水面、反射、手前の遮蔽物との境界",
    "VolumetricFog_Perspective": "透視投影で見た手前と奥の霧の濃さ",
    "VolumetricFog_Orthographic": "正投影で見た霧の範囲と濃さ",
    "MDI-Demo": "間接描画の草とトラクター",
    "LOD": "草の輪郭と距離による LOD 切替",
}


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
            error = comparison_animation.component_error(a, b)
            histogram = error.histogram()
            changed = sum(histogram[tolerance + 1:])
            raw_changed = a.width * a.height - histogram[0]
            ratio = changed / (a.width * a.height)
            passed = ratio <= fraction and pair.get("invariantOutcome") == "Passed"
            row.update(outcome="Passed" if passed else "Failed", changedPixels=changed,
                       rawChangedPixels=raw_changed, changedFraction=ratio,
                       channelTolerance=tolerance, allowedChangedFraction=fraction)
            row["folder"] = ("99_passed_exact" if passed and raw_changed == 0 else "90_passed_within_limit" if passed else
                             "10_failed_10pct_plus" if ratio >= .1 else "20_failed_1_to_10pct" if ratio >= .01 else "30_failed_under_1pct")
            row["reason"] = "Image and fixture invariants passed" if passed else "Image difference or fixture invariant failed"
            target = output / row["folder"] / pair["id"]
            target.mkdir(parents=True)
            name = comparison_animation.comparison_filename("comparison", row["outcome"])
            metrics = comparison_animation.metric_lines(
                error, tolerance, ratio, channels=ImageChops.difference(a, b).split(), channel_label="RGBA")
            comparison_animation.write_animation(
                target / name, a, [("移行後", b, error, tolerance, row["outcome"], metrics)],
                baseline_label="移行前")
            row["image"] = name
    except (OSError, ValueError, KeyError) as error:
        if row["outcome"] != "Unavailable":
            raise
        row["reason"] = str(error)
    target = output / row["folder"] / pair["id"]
    target.mkdir(parents=True, exist_ok=True)
    (target / "comparison.json").write_text(json.dumps(row, ensure_ascii=False, indent=2), encoding="utf-8")
    return row


def generate(manifest, base, output):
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


def write_formal_comparison(first, second, threshold, output, *,
                            outcome, scored_fraction, perceptual=None, observed_label="対数"):
    error = comparison_animation.write_rgb_pair(
        output, first, second, threshold, outcome, scored_fraction,
        perceptual=perceptual, observed_label=observed_label)
    width, height = error.size
    points = [(index % width, index // width)
              for index, delta in enumerate(error.tobytes()) if delta > threshold]
    return len(points), width * height, bisect_differences(points, (0, 0, width, height))


def write_comparison_evidence(reference, observed, threshold, directory, stem, *,
                              observed_label="対数", animation=None):
    """Keep the untouched capture PNGs and extract the WebP's scoring-threshold frame."""
    from PIL import Image

    first, second = (sample_visual.decode_png(path) for path in (reference, observed))
    if animation is None:
        animation = directory / f"{stem}.webp"
        metrics = write_formal_comparison(first, second, threshold, animation,
                                          outcome=None, scored_fraction=None, observed_label=observed_label)
    else:
        metrics = None
    files = {"standard": f"{stem}-01-標準.png", "observed": f"{stem}-02-{observed_label}.png",
             "difference": f"{stem}-03-差分.png"}
    shutil.copyfile(reference, directory / files["standard"])
    shutil.copyfile(observed, directory / files["observed"])
    with Image.open(animation) as review:
        if review.format != "WEBP" or review.n_frames != 6:
            raise ValueError("Expected a standard, observed, and four-difference WebP")
        review.seek(4)
        review.convert("RGB").crop((0, 0, *first[:2])).save(directory / files["difference"])
    return files, metrics


def capture_settings(directory, step):
    path = directory / f"{step}.json"
    if not path.is_file():
        return {}
    result = {}
    for scene in workflow.read(path)["scenes"]:
        notes = [note for note in scene.get("captureNotes", [])
                 if note.startswith(("StandardRequest: ", "Camera.Render: ", "PlayMode; "))]
        captures = scene.get("captures", [])
        if len(notes) != len(captures):
            continue
        for name, note in zip(captures, notes, strict=True):
            settings = {}
            time = re.search(r"(?:^|;\s*)shaderTimeSeconds=([-+.0-9]+)(?:;|$)", note)
            if time:
                settings["shaderTimeSeconds"] = time[1]
            prefix, _, _ = note.partition(";")
            if prefix.startswith(("StandardRequest: ", "Camera.Render: ")):
                settings["camera"] = prefix.split(": ", 1)[1]
            else:
                camera = re.search(r"(?:^|;\s*)camera=([^;]+)", note)
                if camera:
                    settings["camera"] = camera[1]
            result[Path(name).stem] = settings
    return result


def write_review_markdown(pairs, output):
    lines = ["# 画像比較", "", "標準・指定工程・差分4段階を順に表示します。", ""]
    for pair in pairs:
        scene = Path(pair["scene"]).stem
        context = pair["comparisonContext"]
        heading = [scene]
        if exhibit := context.get("showcaseExhibit"):
            heading.append(exhibit["name"])
        heading.append(context["actual"])
        lines.extend(["## " + " / ".join(heading), ""])
        if not pair["image"]:
            lines.extend([pair["reason"], ""])
            continue
        left, right = context["referenceSettings"], context["actualSettings"]
        fixed = []
        if left.get("camera") and left.get("camera") == right.get("camera"):
            fixed.append(f"カメラ {left['camera']}")
        if left.get("shaderTimeSeconds") and left.get("shaderTimeSeconds") == right.get("shaderTimeSeconds"):
            fixed.append(f"シェーダー時刻 {left['shaderTimeSeconds']} 秒")
        if fixed:
            lines.append(f"{'、'.join(fixed)}をそろえて比較しました。")
        if context.get("view"):
            lines.append(f"撮影位置は{context['view']}です。")
        if steps := pair.get("failedSteps"):
            labels = "、".join(STAGE_LABELS.get(step, step) for step in steps)
            lines.append(f"この撮影条件で不合格だった工程は {labels} です。")
        lines.extend([f"{context['focus']}を確認します。",
                      "差分コマは標準を半分の明るさにし、差のある画素を青から赤で重ねています。",
                      f"RGB最大差が{pair['channelThreshold']}を超えた画素は{pair['rawDifferentPixels']}画素です。"])
        if maximum := pair.get("perceptualMaximum"):
            lines.append(f"採点対象の最大 ΔE00 は {maximum['value']:.2f}、上限は {maximum['limit']:.2f} です。")
        lines.extend(["", f"![標準・{context['actual']}・差分](<{pair['image']}>)", ""])
        if detail := pair.get("kageBallDetail"):
            lines.extend(f"{region['name']}は{region['differentPixels']}画素、RGB最大差は{region['maximum']}です。"
                         for region in detail["regions"])
            lines.extend(["", f"![球の下端と床の影・標準と{context['actual']}と差分](<{detail['image']}>)", ""])
    (output / "review.md").write_text("\n".join(lines), encoding="utf-8")


def review_name(value):
    return re.sub(r"[^\w .-]", "_", value).strip(" .")[:64]


def webp_review_stem(sample, scene, capture, step, index, context):
    sample_name = review_name(sample or "")
    name = review_name(Path(scene).stem)
    order = COMPARISON_STAGE_ORDER.get(step, "00")
    label = STAGE_LABELS.get(step, "工程不明")
    conditions = [review_name(context.get("view", ""))]
    if seconds := context["actualSettings"].get("shaderTimeSeconds"):
        conditions.append(f"{seconds}秒")
    matched = re.fullmatch(r"[0-9a-f]{22}([0-9a-f]{10}-\d+)", capture)
    capture_name = matched[1] if matched else f"撮影-{index:04d}"
    return "-".join(part for part in (sample_name, name, capture_name, *conditions, order, label) if part)


def write_kage_ball_detail(first, second, threshold, output, stem, observed_label):
    from PIL import Image

    reference = Image.frombytes("RGB", first[:2], first[2])
    observed = Image.frombytes("RGB", second[:2], second[2])
    error = comparison_animation.component_error(reference, observed)
    regions = []
    for label, bounds in KAGE_BALL_REGIONS:
        region = error.crop(bounds)
        regions.append({"name": label, "bounds": list(bounds),
                        "differentPixels": sum(region.histogram()[threshold + 1:]),
                        "maximum": region.getextrema()[1]})
    _, (left, top, right, _) = KAGE_BALL_REGIONS[0]
    _, (_, _, _, bottom) = KAGE_BALL_REGIONS[-1]
    bounds = (left, top, right, bottom)
    name = f"詳細/{stem}-球下端と床の影.webp"
    metrics = [f"{region['name']}　{region['differentPixels']}画素　最大差 {region['maximum']}"
               for region in regions]
    comparison_animation.write_animation(
        output / name, reference.crop(bounds),
        [(observed_label, observed.crop(bounds), error.crop(bounds), threshold, None, metrics)],
        title="KageBall・球の下端と床の影", threshold_only=True)
    return {"image": name, "bounds": list(bounds), "regions": regions}


def generate_formal_review(receipt, policy, output, *, include_all=False, all_steps=False,
                           showcase_webp=False, keep_source_evidence=False, scene_filter=None):
    """Present frozen image comparisons without changing the recorded decision."""
    recorded = workflow.read(receipt)
    if recorded.get("policySha256") != policy["sha256"]:
        raise ValueError("The visual receipt refers to a different policy fingerprint")
    rows = recorded["rows"]
    if scene_filter is not None:
        rows = [row for row in rows if scene_filter in (row["scene"], Path(row["scene"]).stem)]
        if not rows:
            raise ValueError(f"No saved capture was found for {scene_filter}")
    output.mkdir(parents=True, exist_ok=False)
    captured = {step: (sample_visual.step_captures(receipt.parent, step) or ({}, []))[0]
                for step in ("installed", *sample_visual.COMPARED_STEPS)}
    settings = {step: capture_settings(receipt.parent, step) for step in captured}
    pairs = []
    seen_exhibit_frames = {}
    identical_exhibit_captures = []
    for row in rows:
        key, scene = row["key"], row["scene"]
        exhibit = re.fullmatch(r"[^-]+-\d+-showcase-(\d+)-(.+)", key)
        if showcase_webp and not exhibit:
            continue
        if not (include_all or all_steps or showcase_webp) and row["outcome"] != "Failed":
            continue
        selected_steps = {step: item for step, item in row.get("steps", {}).items()
                          if all_steps or item["outcome"] == "Failed" or (include_all and step == "convert")}
        if showcase_webp:
            selected_steps = {"reenter": row.get("steps", {}).get("reenter", {
                "outcome": "Unavailable", "reason": "No reentry comparison was recorded",
            })}
        elif not selected_steps:
            selected_steps = {row.get("step"): row}
        for step, recorded_pair in selected_steps.items():
            entry = {"scene": scene, "capture": key, "referenceStep": "installed", "step": step,
                     "outcome": recorded_pair["outcome"], "image": None, "reason": recorded_pair.get("reason")}
            if showcase_webp:
                entry["overallOutcome"] = row["outcome"]
                entry["failedSteps"] = [phase for phase, item in row.get("steps", {}).items()
                                        if item["outcome"] == "Failed"]
            entry["comparisonContext"] = {
                "reference": STAGE_LABELS["installed"], "actual": STAGE_LABELS.get(step, step or "工程不明"),
                "referenceSettings": settings["installed"].get(key, {}),
                "actualSettings": settings.get(step, {}).get(key, {}),
                "focus": SCENE_FOCUS.get(Path(scene).stem, "形状、色と境界"),
            }
            view = row.get("distortView", {}).get("view")
            if view in ("authored", "near"):
                entry["comparisonContext"]["view"] = "通常視点" if view == "authored" else "近距離"
            if exhibit:
                entry["comparisonContext"]["showcaseExhibit"] = {
                    "index": int(exhibit[1]), "name": exhibit[2],
                }
                entry["comparisonContext"]["view"] = "展示に設定された ViewPoint"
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
                context = entry["comparisonContext"]
                left, right = context["referenceSettings"], context["actualSettings"]
                if left.get("camera") and right.get("camera") and left["camera"] != right["camera"]:
                    raise ValueError("The standard and observed cameras differ")
                if (left.get("shaderTimeSeconds") and right.get("shaderTimeSeconds") and
                        abs(float(left["shaderTimeSeconds"]) - float(right["shaderTimeSeconds"])) > 1e-6):
                    raise ValueError("The standard and observed shader times differ")
                threshold = recorded_pair.get("channelThreshold", policy["channelThreshold"])
                scored_fraction = recorded_pair.get("scoredDifferent", recorded_pair["different"])
                annotation = {"outcome": recorded_pair["outcome"], "scored_fraction": scored_fraction,
                              "perceptual": recorded_pair.get("perceptual")}
                stem = webp_review_stem(recorded.get("sample"), scene, key, step, len(pairs), context)
                if showcase_webp:
                    signatures = (scene, exhibit[1], exhibit[2], row["standardSha256"], recorded_pair["sha256"],
                                  tuple(entry["failedSteps"]))
                    if signatures in seen_exhibit_frames:
                        identical_exhibit_captures.append({
                            "scene": scene, "capture": key, "representative": seen_exhibit_frames[signatures],
                        })
                        pairs.pop()
                        continue
                    safe_name = review_name(exhibit[2])
                    seconds = context["actualSettings"].get("shaderTimeSeconds")
                    timing = f"{seconds}秒" if seconds else f"撮影-{len(pairs):04d}"
                    stem = f"{review_name(Path(scene).stem)}-{exhibit[1]}-{safe_name}-{timing}"
                name = comparison_animation.comparison_filename(stem, entry.get("overallOutcome", entry["outcome"]))
                first, second = sample_visual.decode_png(standard), sample_visual.decode_png(actual)
                raw, total, regions = write_formal_comparison(
                    first, second,
                    threshold, output / name, observed_label=entry["comparisonContext"]["actual"], **annotation)
                if keep_source_evidence:
                    entry["files"], _ = write_comparison_evidence(
                        standard, actual, threshold, output, stem,
                        observed_label="復元標準" if step == "restore" else "対数", animation=output / name)
                if showcase_webp:
                    seen_exhibit_frames[signatures] = key
                entry.update(image=name, rawDifferentPixels=raw, totalPixels=total, channelThreshold=threshold,
                             differenceRegions=regions,
                             scoredDifferentFraction=scored_fraction,
                             thinPlateOrderOnlyPixels=recorded_pair.get("thinPlateOrderOnlyPixels", 0),
                             referenceSha256=row["standardSha256"], actualSha256=recorded_pair["sha256"])
                if metrics := recorded_pair.get("perceptual"):
                    entry["perceptualMaximum"] = {"value": metrics["values"]["maximum"],
                                                  "limit": metrics["limits"]["maximum"]}
                if ((scene, key, first[:2]) == (KAGE_BALL_SCENE, KAGE_BALL_CAPTURE, (640, 360)) and
                        left.get("camera") == right.get("camera") == "Main Camera"):
                    entry["kageBallDetail"] = write_kage_ball_detail(
                        first, second, threshold, output, stem, context["actual"])
            except (OSError, ValueError, TypeError, KeyError, struct.error, zlib.error) as error:
                entry["reason"] = str(error)
    summary = {"visualReceipt": str(receipt), "visualReceiptSha256": sample_visual.sha(receipt),
               "policySha256": policy["sha256"], "outcome": recorded["outcome"],
               "channelThreshold": policy["channelThreshold"], "highlightedPixels": "all RGB differences",
               "pairs": pairs}
    if showcase_webp:
        summary["identicalExhibitCaptures"] = identical_exhibit_captures
    (output / "report.json").write_text(json.dumps(summary, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")
    write_review_markdown(pairs, output)
    return summary


def write_scene_ledger(run, report, attempts):
    """List all planned scenes, including scenes a blocked Run never opened."""
    inventory = run / "scene-inventory.json"
    expected = report.get("sceneInventorySha256")
    if not expected:
        return None
    if sample_visual.sha(inventory) != expected:
        raise ValueError("The frozen scene inventory fingerprint differs")
    plan = workflow.read(inventory)
    inputs = report["inputs"]
    if (plan["candidateSha256"] != inputs["packageSha256"] or
            set(plan["projects"]) != set(inputs["requested"])):
        raise ValueError("The scene inventory does not match the formal Run")

    latest = {(item["stage"], item["sample"]): item for item in attempts}
    rows = []
    for sample, project in plan["projects"].items():
        if project["sourceTreeSha256"] != inputs["sources"][sample]["sha256"]:
            raise ValueError(f"The scene inventory uses different inputs for {sample}")
        paths = [item["path"] for item in project["scenes"]]
        if len(paths) != len(set(paths)):
            raise ValueError(f"The scene inventory contains duplicate paths for {sample}")
        editor = scene_ledger_stage(run, report["stages"], plan["stages"], latest.get(("samples", sample)),
                                    "samples", sample)
        player = scene_ledger_stage(run, report["stages"], plan["stages"], latest.get(("player", sample)),
                                    "player", sample)
        parity = scene_ledger_receipt(editor[2], "visual-parity.json")
        build = scene_ledger_receipt(player[2], "build.json")
        player_check = scene_ledger_receipt(player[2], "player-check.json")
        standard_check = scene_ledger_receipt(player[2], "standard-player-check.json")
        fog = scene_ledger_receipt(player[2], "fog-player-pair.json") if sample == "urpfog" else {}
        fog_scenes = {pair["scene"]: pair for pair in fog.get("rows", ())}
        subject_scene, subject_files = {
            "grass": (sample_visual.GRASS_SCENE, ("grass-player-pair.json",) +
                      (("grass-near-player-pair.json",) if inputs.get("grassNearView") else ())),
            "water": (sample_visual.WATER_SCENE, ("water-player-pair.json",)),
        }.get(sample, (None, ()))
        subject_pairs = {filename: pair for filename in subject_files
                         if (pair := scene_ledger_receipt(player[2], filename)).get("outcome")
                         in ("Failed", "Unavailable", "Passed")}
        missing_subject_pairs = [filename for filename in subject_files if filename not in subject_pairs]
        subject_result = next(((filename, pair) for status in ("Failed", "Unavailable", "Passed")
                               for filename, pair in subject_pairs.items() if pair["outcome"] == status), None)
        for scene in project["scenes"]:
            path = scene["path"]
            row = [plan["candidateSha256"], sample, path, scene["sha256"]]
            if reason := scene.get("exclusion"):
                rows.append([*row, "NotApplicable", "NotApplicable", reason, "", "", "", "", "",
                             "NotApplicable", "NotApplicable", reason, "", "", "", ""])
                continue
            captures = [capture for capture in parity.get("rows", ()) if capture.get("scene") == path]
            image = scene_ledger_editor_image(captures)
            observations = [observation for capture in captures
                            for observation in (capture, *capture.get("steps", {}).values())]
            why_image = " / ".join(dict.fromkeys(item["reason"] for item in observations if item.get("reason")))
            if not image:
                image = "NotRun" if editor[0] == "NotRun" else "Unavailable"
                why_image = editor[1] or "No completed Editor image decision for this scene"
            scene_in_build = path in build.get("scenes", ())
            observed = player_check.get("scenes", {}).get(path)
            observed_standard = standard_check.get("scenes", {}).get(path)
            scene_check_link = scene_ledger_link(run, player[2], "player-check.json") if observed else ""
            player_pixels, pair_link = "", ""
            if scene_in_build and (failure := next((item for item in (observed, observed_standard)
                                                    if item and item.get("outcome") == "Failed"), None)):
                actual_player, why_player = "Failed", failure["reason"]
                if failure is observed_standard:
                    scene_check_link = scene_ledger_link(run, player[2], "standard-player-check.json")
            elif scene_in_build and (pair := fog_scenes.get(path)) is not None:
                if pair.get("outcome") == "Unavailable":
                    actual_player, why_player = "Unavailable", pair["reason"]
                else:
                    actual_player = "Passed" if pair["passed"] else "Failed"
                    why_player = "" if pair["passed"] else "Fog Player scene pair failed visual or overlay controls"
                    player_pixels = pair["differentPixels"]
                pair_link = scene_ledger_link(run, player[2], "fog-player-pair.json")
            elif scene_in_build and path == subject_scene:
                if subject_result and (subject_result[1]["outcome"] != "Passed" or not missing_subject_pairs):
                    filename, pair = subject_result
                    actual_player, why_player = pair["outcome"], pair["reason"]
                    pair_link = scene_ledger_link(run, player[2], filename)
                else:
                    actual_player = "Unavailable"
                    why_player = player[1] or ("Required Player comparison evidence is missing: " + ", ".join(missing_subject_pairs))
            elif scene_in_build and observed and sample != "urpfog":
                if observed_standard:
                    observed = observed_standard if observed_standard["outcome"] != "Passed" else observed
                    if observed is observed_standard:
                        scene_check_link = scene_ledger_link(run, player[2], "standard-player-check.json")
                elif sample in ("grass", "water") and player[0] != "Passed" and observed["outcome"] == "Passed":
                    observed = {"outcome": "Unavailable", "reason": player[1]}
                actual_player, why_player = observed["outcome"], observed["reason"]
            elif (not scene_in_build and isinstance(build.get("scenes"), list)
                  and (build.get("result") == "Succeeded" or player[0] == "Passed")):
                actual_player, why_player = "NotRun", "The scene was outside the authored Player build"
            elif player[0] == "Passed":
                actual_player = "Unavailable"
                why_player = ("No completed Player comparison evidence for this fog scene" if scene_in_build and sample == "urpfog"
                              else "No completed Player scene evidence for this scene")
            else:
                actual_player = "NotRun" if player[0] == "NotRun" else "Unavailable"
                why_player = player[1] or "No completed Player scene evidence for this scene"
            rows.append([*row, editor[0], image, why_image or editor[1],
                         *(scene_ledger_rgb_max(captures, step) for step in ("convert", "repeat", "restore", "reenter")),
                         scene_ledger_link(run, editor[2], "visual-parity.json"), player[0], actual_player, why_player,
                         scene_ledger_link(run, player[2], "build.json"), player_pixels, pair_link, scene_check_link])
    output = run / "scene-ledger.csv"
    staging = output.with_suffix(".csv.pending")
    try:
        with staging.open("w", encoding="utf-8", newline="") as stream:
            writer = csv.writer(stream)
            writer.writerow(("candidateSha256", "sample", "scene", "sourceSceneSha256", "editorSampleOutcome",
                             "editorImageOutcome", "editorReason", "convertRgbOverThresholdMax",
                             "repeatRgbOverThresholdMax", "restoreRgbOverThresholdMax", "reenterRgbOverThresholdMax",
                             "editorImageReceipt", "playerSampleOutcome", "playerSceneOutcome", "playerReason",
                             "playerBuildReceipt", "playerPairRgbOverThreshold", "playerPairReceipt", "playerSceneCheckReceipt"))
            writer.writerows(rows)
        staging.replace(output)
    finally:
        staging.unlink(missing_ok=True)
    return output


def scene_ledger_stage(run, stages, selected, attempt, stage, sample):
    if attempt is not None:
        evidence = Path(attempt["evidence"]).resolve() if attempt.get("evidence") else None
        if evidence is not None and not evidence.is_relative_to(run.resolve()):
            raise ValueError("A scene ledger attempt references another Run")
        return attempt["outcome"], attempt.get("reason", ""), evidence
    if stage not in selected:
        return "NotRun", f"{stage} was not scheduled", None
    entry = stages.get(stage, {})
    infrastructure_stop = entry.get("infrastructureFailure") if sample in entry.get("notRun", ()) else None
    reason = entry.get("notRunReasons", {}).get(sample) or infrastructure_stop or entry.get("reason")
    if not reason:
        for earlier in selected[:selected.index(stage)]:
            result = stages.get(earlier, {})
            if result.get("status") in ("Failed", "Unavailable"):
                cause = result.get("reason") or result.get("infrastructureFailure") or result["status"]
                reason = f"Blocked by {earlier}: {cause}"
                break
    return "NotRun", reason or "The Run has no completed attempt for this sample", None


def scene_ledger_editor_image(captures):
    outcomes = {capture.get("outcome") for capture in captures}
    for status in ("Failed", "Unavailable", "DeferredToPlayer"):
        if status in outcomes:
            return status
    if outcomes == {"Passed"}:
        return "Passed"
    return ""


def scene_ledger_rgb_max(captures, step):
    values = []
    for row in captures:
        item = row.get("steps", {}).get(step, {})
        if type(pixels := item.get("differentPixels")) is int:
            values.append(pixels)
            continue
        fraction = item.get("different")
        count = (item.get("perceptual") or {}).get("totalPixels")
        if type(count) is int and isinstance(fraction, (int, float)):
            values.append(round(count * fraction))
        elif fraction == 0:
            values.append(0)
    return max(values) if values else ""


def scene_ledger_receipt(evidence, filename):
    path = evidence / filename if evidence else None
    return workflow.read(path) if path and path.is_file() else {}


def scene_ledger_link(run, evidence, filename):
    path = evidence / filename if evidence else None
    return path.relative_to(run.resolve()).as_posix() if path and path.is_file() else ""


def write_run_index(run, unity, names, stages, status, receipt):
    """Show the recorded decisions and artifacts, including cases without captures."""
    def read_if_present(path, default):
        return workflow.read(path) if path.is_file() else default

    def link(path):
        if not path.is_file() or not path.resolve().is_relative_to(run.resolve()):
            return ""
        url = quote(path.relative_to(run).as_posix())
        return f'<a href="{url}">{escape(path.name)}</a>'

    report = read_if_present(run / "report.json", {})
    attempts = read_if_present(run / "sample-attempts.json", [])
    scene_ledger = write_scene_ledger(run, report, attempts)
    rows = []
    for stage in stages:
        entry = report.get("stages", {}).get(stage, {})
        rows.append((stage, "全体", entry.get("status", "NotRun"), entry.get("reason", ""), ""))
        observed = set()
        for attempt in (item for item in attempts if item["stage"] == stage):
            sample = attempt["sample"]
            observed.add(sample)
            proof = Path(attempt["evidence"])
            files = []
            if proof.resolve().is_relative_to(run.resolve()):
                files = sorted(proof.glob("*.log")) + sorted(proof.glob("perceptual-review/*.webp"))
                files += [proof / "visual-parity.json"]
            rows.append((stage, sample, attempt["outcome"], attempt["reason"],
                         "<br>".join(item for path in files if (item := link(path)))))
        if stage in ("samples", "player"):
            rows.extend((stage, name, "NotRun", "", "") for name in names if name not in observed)
    rows.extend(("適用範囲", name, "NotApplicable", reason, "")
                for name, reason in report.get("inputs", {}).get("projectScope", {}).get("excluded", {}).items())
    html = ['<!doctype html><html lang="ja"><meta charset="utf-8"><title>Omni 正式受入</title>',
            f'<h1>Omni 正式受入 · Unity {escape(unity)}</h1><p>{escape(status)}</p>',
            '<p>' + ' · '.join(item for path in (run / "report.json", run / "sample-attempts.json", scene_ledger, receipt)
                                if path is not None and (item := link(path))) + '</p>',
            '<table border="1"><thead><tr><th>工程<th>原本<th>判定<th>理由<th>証跡</thead><tbody>']
    for stage, name, outcome, reason, links in rows:
        html.append(f"<tr><td>{escape(stage)}<td>{escape(name)}<td>{escape(outcome)}"
                    f"<td>{escape(reason or '')}<td>{links}")
    html.append("</tbody></table></html>")
    staging = run / "index.html.pending"
    staging.write_text("\n".join(html), encoding="utf-8")
    staging.replace(run / "index.html")


def write_run_comparison(previous, current, output):
    """Compare official attempts at matching project scope without reclassifying saved images."""
    run_inputs = []
    for run in (previous.resolve(), current.resolve()):
        report_path = run / "report.json"
        attempts_path = run / "sample-attempts.json"
        report_bytes = report_path.read_bytes()
        attempts_bytes = attempts_path.read_bytes() if attempts_path.is_file() else None
        report = json.loads(report_bytes)
        inputs = report["inputs"]
        names = inputs["requested"]
        if not names or len(set(names)) != len(names) or not {"samples", "player"} <= report["stages"].keys():
            raise ValueError(f"Expected a full sample Run with distinct projects: {run}")
        if sample_visual.sha(run / "Omni.tgz") != inputs["packageSha256"]:
            raise ValueError(f"The Core archive fingerprint differs from {report_path}")
        attempts = json.loads(attempts_bytes) if attempts_bytes is not None else []
        latest = {(item["stage"], item["sample"]): item for item in attempts}
        selected = list(report["stages"])
        stages = {name: {stage: scene_ledger_stage(run, report["stages"], selected, latest.get((stage, name)),
                                                   stage, name) for stage in ("samples", "player")}
                  for name in names}
        environment = inputs["environment"]
        run_inputs.append({"run": str(run), "reportSha256": hashlib.sha256(report_bytes).hexdigest(),
                           "attemptsSha256": hashlib.sha256(attempts_bytes).hexdigest() if attempts_bytes is not None else None,
                           "candidateSha256": inputs["packageSha256"], "requested": names, "stages": stages,
                           "environment": {field: environment[field] for field in ("unity", "revision", "urp")},
                           "sourceFingerprints": {name: inputs["sources"][name]["sha256"] for name in names}})
    before, after = run_inputs
    if (before["environment"] != after["environment"] or
            set(before["requested"]) != set(after["requested"])):
        raise ValueError("The comparison requires equal Unity/URP versions and the same project scope")
    output.mkdir(parents=True, exist_ok=False)
    with (output / "sample-comparison.csv").open("w", encoding="utf-8", newline="") as stream:
        fields = ["sample", "sameSourceTree"]
        for label in ("previous", "current"):
            fields.extend(f"{label}{stage}{field}" for stage in ("Editor", "Player")
                          for field in ("Outcome", "Reason", "Evidence"))
        writer = csv.writer(stream)
        writer.writerow(fields)
        for name in after["requested"]:
            same_source = before["sourceFingerprints"][name] == after["sourceFingerprints"][name]
            values = [value for receipt in run_inputs for stage in ("samples", "player")
                      for value in receipt["stages"][name][stage]]
            writer.writerow([name, same_source, *values])
    for item in run_inputs:
        item["counts"] = {stage: dict(Counter(outcomes[stage][0] for outcomes in item["stages"].values()))
                          for stage in ("samples", "player")}
        del item["stages"]
    result = {"sampleCount": len(after["requested"]), "previous": before, "current": after}
    (output / "comparison.json").write_text(json.dumps(result, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")
    return result


def write_gallery_json(path, value):
    with tempfile.NamedTemporaryFile(dir=path.parent, suffix=".next", delete=False,
                                     mode="w", encoding="utf-8") as stream:
        staging = Path(stream.name)
        try:
            json.dump(value, stream, ensure_ascii=False, indent=2)
        except BaseException:
            stream.close()
            staging.unlink(missing_ok=True)
            raise
    try:
        staging.replace(path)
    finally:
        staging.unlink(missing_ok=True)


def update_gallery_links(document, field, replacements):
    for row in document["scenes"]:
        if field in row:
            row[field] = list(dict.fromkeys(replacements.get(name, name) for name in row[field]))


def publish_approved_webp_replacements(root, *, dry_run=False):
    """Publish explicitly approved successors and retire the fingerprinted older comparisons."""
    root = root.resolve()
    gallery = root / "WebP"
    history = root / "履歴・診断WebP"
    actions = []
    names = set()
    for ledger in sorted(history.glob("*/閲覧台帳.json")):
        records = workflow.read(ledger)
        if not records.get("replacementRecords"):
            continue
        approval = (root / records["humanReview"]).resolve(strict=True)
        if not approval.is_relative_to(gallery):
            raise ValueError(f"Approval is outside the review gallery: {approval}")
        decision = workflow.read(approval)
        if decision["decision"] != "Approved":
            raise ValueError(f"Replacement requires an approved comparison: {approval}")
        approved = {(row["file"], row["webpSha256"]) for row in decision["images"]}
        for old_name, recipe in records["replacementRecords"].items():
            row = recipe["indexRow"]
            new_name = row["file"]
            old_digest = records["archived"][old_name]["sha256"]
            if (old_name == new_name or any(Path(name).name != name or Path(name).suffix != ".webp" or name in names
                                            for name in (old_name, new_name))):
                raise ValueError(f"Invalid or duplicate replacement filenames: {old_name}, {new_name}")
            names.update((old_name, new_name))
            original = (root / recipe["source"]).resolve(strict=True)
            if (not original.is_relative_to(gallery) or (original.name, row["sha256"]) not in approved
                    or sample_visual.sha(original) != row["sha256"]):
                raise ValueError(f"Replacement source does not match the approved image: {original}")
            old, saved, new = gallery / old_name, ledger.parent / old_name, gallery / new_name
            if any(path.resolve() != path for path in (old, saved, new)):
                raise ValueError(f"A replacement destination was redirected: {old_name}")
            if not (old.is_file() or saved.is_file()) or any(
                    path.exists() and sample_visual.sha(path) != digest
                    for path, digest in ((old, old_digest), (saved, old_digest), (new, row["sha256"]))):
                raise ValueError(f"Replacement would hide or overwrite a different comparison: {old_name}")
            actions.append((old, saved, original, new, row))
    if dry_run or not actions:
        return len(actions)
    index = root / "webp-index.json"
    rows = workflow.read(index)
    for old, saved, original, new, row in actions:
        if not new.exists():
            with tempfile.NamedTemporaryFile(dir=gallery, suffix=".next", delete=False) as stream:
                staging = Path(stream.name)
            try:
                shutil.copyfile(original, staging)
                if sample_visual.sha(staging) != row["sha256"]:
                    raise ValueError(f"Replacement changed while copying: {original}")
                staging.replace(new)
            finally:
                staging.unlink(missing_ok=True)
        if old.exists():
            if saved.exists():
                old.unlink()
            else:
                old.replace(saved)
    updated = [row for row in rows if row["file"] not in names] + [action[-1] for action in actions]
    if rows != updated:
        write_gallery_json(index, updated)
    return len(actions)


def set_gallery_user_review_pending(root, filename, *, pending=True, dry_run=False):
    """Label one explicitly selected public comparison without changing its recorded judgement."""
    gallery = root.resolve() / "WebP"
    relative = Path(filename)
    if relative.is_absolute() or relative.anchor or ".." in relative.parts or relative.suffix != ".webp":
        raise ValueError("Specify a WebP filename relative to the WebP directory")
    suffix = "-ユーザー判定待ち"
    stem = relative.stem.removesuffix(suffix)
    original_name = relative.with_name(stem + ".webp").as_posix()
    marked_name = relative.with_name(stem + suffix + ".webp").as_posix()
    paths = {name: gallery / name for name in (original_name, marked_name)}
    if any(path.resolve() != path for path in paths.values()):
        raise ValueError("A WebP comparison path was redirected")

    index = root / "webp-index.json"
    links = {root / "webp-251-coverage.json": "published",
             root / "webp-formal-publication.json": "files",
             root / "webp-formal-fighters-publication.json": "files"}
    aliases = root / "webp-duplicate-aliases.json"
    fingerprints = {path: sample_visual.sha(path) for path in (index, *links, aliases) if path.is_file()}
    rows = workflow.read(index)
    matches = [row for row in rows if row["file"] in paths]
    if len(matches) != 1:
        raise ValueError("The requested comparison must have exactly one index record")
    row = matches[0]
    previous = row["file"]
    current, alternate = (marked_name, original_name) if pending else (original_name, marked_name)
    source, destination = paths[previous], paths[current]
    digest = row.get("sha256")
    if not digest or not source.is_file() or sample_visual.sha(source) != digest:
        raise ValueError("The selected WebP does not match its indexed fingerprint")
    other = paths[alternate]
    if (other.exists() and sample_visual.sha(other) != digest or
            destination.exists() and sample_visual.sha(destination) != digest):
        raise ValueError("Another image already uses a filename for this comparison")
    result = {"file": current, "previousFile": previous, "sha256": digest, "userReviewPending": pending}
    if dry_run:
        return result

    replacements = {alternate: current}
    updates = {}
    for path, field in links.items():
        if path in fingerprints:
            document = workflow.read(path)
            update_gallery_links(document, field, replacements)
            updates[path] = document
    if aliases in fingerprints:
        document = workflow.read(aliases)
        for versions in document["versions"].values():
            for version in versions.values():
                version["displayFile"] = replacements.get(version["displayFile"], version["displayFile"])
        updates[aliases] = document
    row["file"] = current
    if pending:
        row["userReviewPending"] = True
    else:
        row.pop("userReviewPending", None)
    if any(sample_visual.sha(path) != saved for path, saved in fingerprints.items()):
        raise ValueError("The WebP gallery changed during review marking")

    # Keep both filenames available until all public references use the new name.
    if not destination.exists():
        with destination.open("xb") as output:
            try:
                with source.open("rb") as original:
                    shutil.copyfileobj(original, output)
            except BaseException:
                output.close()
                destination.unlink(missing_ok=True)
                raise
        if sample_visual.sha(destination) != digest:
            destination.unlink()
            raise ValueError("The copied WebP does not match its indexed fingerprint")
    for path, document in updates.items():
        write_gallery_json(path, document)
    write_gallery_json(index, rows)
    if other.is_file() and sample_visual.sha(other) == digest:
        other.unlink()
    return result


def vfx_gallery_evidence(root, row):
    context = row.get("comparisonContext")
    if not context or not context.get("effect") or not row.get("runId"):
        return None
    try:
        run_id = row["runId"]
        if not re.fullmatch(r"[A-Za-z0-9_-]+", run_id):
            return None
        run = root.parent / "RawReview103-668" / run_id
        inputs = workflow.read(run / "input-proof.json")
        if not re.fullmatch(r"[0-9a-f]{64}", inputs["candidate"]):
            return None
        paths = [Path(path).resolve(strict=True) for path in row["sources"]]
        if (len(paths) != 2 or not all(path.is_relative_to(run.resolve()) for path in paths) or
                [sample_visual.sha(path) for path in paths] != row["sourceSha256"]):
            return None
        expected = (context["scene"], context["camera"], context["seed"], context["simulationFrames"])
        receipts = []
        for path, phase in zip(paths, ("installed", context["stage"]), strict=True):
            if path.parent.name != phase:
                return None
            entry = workflow.read(path.parent.parent.parent / f"{phase}-vfx.json")
            if (entry["scene"], entry["camera"], entry["targetSeed"], entry["simulationFrames"]) != expected:
                return None
            receipts.append(entry)
        first, second = receipts
        if (first["targetId"] != second["targetId"] or first["visualEffectAssetPath"] != second["visualEffectAssetPath"] or
                first["radial"] is not False or second["radial"] is not True):
            return None
        views = tuple(sample_visual.vfx_camera_view(item["frameViews"][0]) for item in receipts)
        key = (inputs["candidate"], context["scene"], first["targetId"], context["effect"], context["camera"],
               context["stage"], context["seed"], bool(first.get("frozenSceneClock")))
        return key, views, paths, paths[1].stat().st_mtime_ns
    except (OSError, ValueError, TypeError, KeyError, IndexError):
        return None


def deduplicate_webp_gallery(root, *, dry_run=False, vfx_effect=None):
    from PIL import Image
    from accept import filesystem_path

    gallery = root / "WebP"
    index = root / "webp-index.json"
    coverage = root / "webp-251-coverage.json"
    if not index.is_file() or not coverage.is_file():
        return {"groups": 0, "archived": 0}
    if gallery.resolve() != root.resolve() / gallery.name:
        raise ValueError("The WebP comparison directory was redirected")

    documents = (index, coverage, root / "webp-formal-publication.json", root / "webp-formal-fighters-publication.json")
    fingerprints = {path: sample_visual.sha(path) for path in documents if path.is_file()}
    rows = workflow.read(index)
    coverage_rows = workflow.read(coverage)
    ledger_path = root / "webp-duplicate-aliases.json"
    ledger = workflow.read(ledger_path) if ledger_path.is_file() else {"versions": {}}
    archived = ledger["versions"]
    scenes_by_file = defaultdict(set)
    for scene in coverage_rows["scenes"]:
        for name in scene.get("published", []):
            scenes_by_file[name].add(scene["scene"])

    # 既存の一巡閲覧画像の描画領域は 16:9。下部の工程・サンプル名を除き、先頭2フレーム全RGBを照合する。
    groups = defaultdict(list)
    vfx_groups = defaultdict(list)
    for row in rows:
        name = row["file"]
        path = gallery / name
        context = row.get("comparisonContext") or {}
        if context.get("effect"):
            if ((vfx_effect is None or context["effect"] == vfx_effect) and Path(name).name == name and
                    path.is_file() and path.resolve().parent == gallery.resolve() and
                    row.get("sha256") == sample_visual.sha(path)):
                evidence = vfx_gallery_evidence(root, row)
                if evidence is not None:
                    key, *record = evidence
                    vfx_groups[key].append((row, *record))
            continue
        if vfx_effect is not None:
            continue
        capture = re.search(r"-(?P<capture>[0-9a-f]{10,32}-\d+)-(?:.*-)?"
                            r"(?:04-対数再適用|標準から対数を再適用)(?:-(?P<judgment>不合格|判定不能))?\.webp$", name)
        if not capture or Path(name).name != name or not path.is_file() or path.resolve().parent != gallery.resolve():
            continue
        scenes = scenes_by_file[name] | ({row["scene"]} if row.get("scene") else set())
        if not scenes and name in archived:
            previous = archived[name].get(sample_visual.sha(path))
            if previous:
                scenes.add(previous["scene"])
        if len(scenes) != 1:
            continue
        if row.get("sha256") and sample_visual.sha(path) != row["sha256"]:
            continue
        with Image.open(path) as animation:
            width, height = animation.size
            content_height = width * 9 // 16
            if (width not in (640, 1280, 1920) or content_height >= height or animation.n_frames < 3):
                continue
            hashes = []
            for frame in (0, 1):
                animation.seek(frame)
                captured = animation.convert("RGB").crop((0, 0, width, content_height))
                hashes.append(hashlib.sha256(captured.tobytes()).hexdigest())
        key = (next(iter(scenes)), capture["capture"], capture["judgment"], width, content_height, *hashes)
        groups[key].append(row)

    archive_root = root / "履歴・診断WebP" / "同一画像"
    if archive_root.resolve() != root.resolve() / "履歴・診断WebP" / "同一画像":
        raise ValueError("The WebP archive directory was redirected")
    replacements = {}
    sources = {}
    found_groups = 0

    def record_duplicate(row, representative, scene, capture, proof):
        name = row["file"]
        original = gallery / name
        digest = sample_visual.sha(original)
        archive = archive_root / digest / name
        sources[name] = original, archive, digest
        replacements[name] = representative["file"]
        archived.setdefault(name, {})[digest] = {
            "displayFile": representative["file"], "archive": archive.relative_to(root).as_posix(),
            "scene": scene, "capture": capture, "indexRecord": row, **proof,
        }

    for key, matches in groups.items():
        cameras = {row.get("settings", {}).get("camera") for row in matches} - {None, ""}
        times = {row.get("settings", {}).get("shaderTimeSeconds") for row in matches} - {None, ""}
        if len(matches) < 2 or len(cameras) > 1 or len(times) > 1:
            continue
        found_groups += 1
        representative, *copies = sorted(matches, key=lambda row: (not bool(row.get("receipt")), row["file"]))
        for row in copies:
            record_duplicate(row, representative, key[0], key[1], {"rgbSha256": list(key[-2:])})

    policy = sample_visual.load_policy() if any(len(group) > 1 for group in vfx_groups.values()) else None
    for key, matches in vfx_groups.items():
        representatives = []
        compared = set()
        for row, views, paths, _ in sorted(
                matches, key=lambda item: (item[0].get("machineOutcome") == "Passed", item[3], item[0]["file"]),
                reverse=True):
            for representative, camera_views, images in representatives:
                if not all(sample_visual.same_vfx_camera_view(a, b) for a, b in zip(views, camera_views, strict=True)):
                    continue
                phases = {}
                for phase, reference, current in zip(("standard", "radial"), images, paths, strict=True):
                    other = sample_visual.decode_png(current)
                    if reference[:2] != other[:2]:
                        break
                    difference = sample_visual.differing_fraction(reference, other, policy["channelThreshold"])
                    if difference > policy["maxDifferentFraction"]:
                        break
                    perceptual = sample_visual.vfx_perceptual_comparison(reference, other, policy)
                    if not perceptual["passed"]:
                        break
                    phases[phase] = {"differentPixels": round(difference * reference[0] * reference[1]),
                                     "maximumDeltaE00": perceptual["values"]["maximum"]}
                if len(phases) != 2:
                    continue
                record_duplicate(row, representative, key[1], key[2], {"vfxEquivalence": phases})
                compared.add(representative["file"])
                break
            else:
                if len(matches) > 1:
                    representatives.append((row, views, [sample_visual.decode_png(path) for path in paths]))
        found_groups += len(compared)

    # 台帳を更新した直後に中断していた場合も、同じハッシュの保管済み複製だけを片付ける。
    indexed = {row["file"] for row in rows}
    for name, versions in archived.items():
        original = gallery / name
        if (name in indexed or Path(name).name != name or not original.is_file() or
                original.resolve().parent != gallery.resolve()):
            continue
        digest = sample_visual.sha(original)
        reference = versions.get(digest)
        if vfx_effect is not None and (not reference or
                reference.get("indexRecord", {}).get("comparisonContext", {}).get("effect") != vfx_effect):
            continue
        archive = archive_root / digest / name
        archive_file = filesystem_path(archive.absolute())
        if (reference and reference["displayFile"] in indexed and
                (gallery / reference["displayFile"]).is_file() and archive_file.is_file() and
                sample_visual.sha(archive_file) == digest):
            sources[name] = original, archive, digest

    result = {"groups": found_groups, "archived": len(sources), "replacements": replacements}
    if dry_run or not sources:
        return result

    if any(sample_visual.sha(path) != digest for path, digest in fingerprints.items()):
        raise ValueError("The WebP gallery changed during duplicate detection")

    for original, archive, digest in sources.values():
        archive_file = filesystem_path(archive.absolute())
        archive_file.parent.mkdir(parents=True, exist_ok=True)
        if archive.resolve().parent != archive_root.resolve() / digest:
            raise ValueError("The WebP archive directory was redirected")
        if not archive_file.is_file():
            shutil.copy2(filesystem_path(original.absolute()), archive_file)
        if sample_visual.sha(archive_file) != digest:
            raise ValueError(f"WebP archive verification failed: {archive}")

    if replacements:
        for versions in archived.values():
            for version in versions.values():
                display = version["displayFile"]
                version["displayFile"] = replacements.get(display, display)
        write_gallery_json(ledger_path, ledger)
        update_gallery_links(coverage_rows, "published", replacements)
        write_gallery_json(coverage, coverage_rows)
        for path in documents[2:]:
            if path.is_file():
                document = workflow.read(path)
                update_gallery_links(document, "files", replacements)
                write_gallery_json(path, document)
        write_gallery_json(index, [row for row in rows if row["file"] not in replacements])

    for original, _, digest in sources.values():
        if original.is_file() and sample_visual.sha(original) == digest:
            original.unlink()
    return result


def compare_revisions(standard, before, after, scene, output, threshold):
    from PIL import Image, ImageChops

    captures = []
    for path in (standard, before, after):
        with Image.open(path) as frame:
            captures.append(frame.convert("RGB"))
    reference, previous, current = captures
    variants, counts = [], []
    for label, capture in (("旧対数", previous), ("新対数", current)):
        error = comparison_animation.component_error(reference, capture)
        counts.append(sum(error.histogram()[threshold + 1:]))
        metrics = comparison_animation.metric_lines(
            error, threshold, None, channels=ImageChops.difference(reference, capture).split())
        variants.append((label, capture, error, threshold, None, metrics))
    comparison_animation.write_animation(output, reference, variants, title=scene)
    return tuple(counts)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    mode = parser.add_mutually_exclusive_group(required=True)
    mode.add_argument("--manifest", type=Path)
    mode.add_argument("--formal-visual", type=Path)
    mode.add_argument("--compare-runs", type=Path, nargs=2, metavar=("PREVIOUS", "CURRENT"))
    mode.add_argument("--compare-revisions", type=Path, nargs=3, metavar=("STANDARD", "BEFORE", "AFTER"))
    mode.add_argument("--deduplicate-gallery", type=Path, metavar="REVIEW_ROOT")
    mode.add_argument("--gallery-user-review", type=Path, metavar="REVIEW_ROOT")
    parser.add_argument("--policy", type=Path)
    parser.add_argument("--include-all", action="store_true",
                        help="Include each initial conversion and any failed comparison")
    parser.add_argument("--all-steps", action="store_true", help="Include every recorded comparison step")
    parser.add_argument("--webp", action="store_true", help=argparse.SUPPRESS)
    parser.add_argument("--showcase-webp", action="store_true", help="Write the reentry comparison for each distinct showcase frame")
    parser.add_argument("--scene", help="Filter --formal-visual by scene, or name the --compare-revisions display")
    parser.add_argument("--threshold", type=int, help="Recorded RGB threshold for --compare-revisions")
    parser.add_argument("--image", help="Exact public WebP path relative to the gallery")
    parser.add_argument("--clear-pending", action="store_true", help="Remove the user-review suffix")
    parser.add_argument("--dry-run", action="store_true", help="Preview a gallery change without modifying files")
    parser.add_argument("--output", type=Path)
    args = parser.parse_args()
    if args.gallery_user_review is not None:
        if (not args.image or args.output or args.scene or args.threshold is not None or args.policy or
                args.include_all or args.all_steps or args.webp or args.showcase_webp):
            parser.error("--gallery-user-review requires --image and accepts --clear-pending or --dry-run")
        try:
            result = set_gallery_user_review_pending(args.gallery_user_review, args.image,
                                                     pending=not args.clear_pending, dry_run=args.dry_run)
        except (OSError, ValueError, KeyError, TypeError) as error:
            print(json.dumps({"outcome": "Unavailable", "reason": str(error)}, ensure_ascii=False))
            return 2
        print(json.dumps(result, ensure_ascii=False))
        return 0
    if args.image or args.clear_pending:
        parser.error("--image and --clear-pending require --gallery-user-review")
    if args.deduplicate_gallery is not None:
        if (args.output or args.scene or args.threshold is not None or args.policy or args.include_all or
                args.all_steps or args.webp or args.showcase_webp):
            parser.error("Only --dry-run applies to --deduplicate-gallery")
        root = args.deduplicate_gallery.resolve()
        if not all((root / name).is_file() for name in ("webp-index.json", "webp-251-coverage.json")):
            parser.error("--deduplicate-gallery requires the existing WebP index and scene ledger")
        try:
            result = deduplicate_webp_gallery(root, dry_run=args.dry_run)
        except (ImportError, OSError, ValueError, KeyError) as error:
            print(json.dumps({"outcome": "Unavailable", "reason": str(error)}, ensure_ascii=False))
            return 2
        print(json.dumps(result, ensure_ascii=False))
        return 0
    if args.dry_run or not args.output:
        parser.error("Comparison modes require --output and use the capture records without --dry-run")
    if args.compare_revisions:
        if args.policy or args.include_all or args.all_steps or args.webp or args.showcase_webp:
            parser.error("Formal review options cannot be used with --compare-revisions")
        if not args.scene or args.threshold is None or not 0 <= args.threshold <= 255:
            parser.error("--compare-revisions requires --scene and --threshold in the range 0 to 255")
        try:
            before, after = compare_revisions(*args.compare_revisions, args.scene, args.output, args.threshold)
        except (ImportError, OSError, ValueError) as error:
            print(json.dumps({"outcome": "Unavailable", "reason": str(error)}, ensure_ascii=False))
            return 2
        print(json.dumps({"beforeDifferentPixels": before, "afterDifferentPixels": after}))
        return 0
    if args.threshold is not None or (args.scene is not None and not args.formal_visual):
        parser.error("--threshold requires --compare-revisions, and --scene requires an image mode")
    if args.compare_runs:
        if args.policy or args.include_all or args.all_steps or args.webp or args.showcase_webp:
            parser.error("Image options cannot be used with --compare-runs")
        try:
            result = write_run_comparison(*args.compare_runs, args.output)
        except (OSError, ValueError, KeyError, TypeError) as error:
            print(json.dumps({"outcome": "Unavailable", "reason": str(error)}, ensure_ascii=False))
            return 2
        print(json.dumps({"samples": result["sampleCount"], "previous": result["previous"]["counts"],
                          "current": result["current"]["counts"]}))
        return 0
    if args.formal_visual:
        if not args.policy:
            parser.error("--formal-visual requires the Run's frozen --policy")
        try:
            summary = generate_formal_review(args.formal_visual.resolve(), sample_visual.load_policy(args.policy),
                                             args.output, include_all=args.include_all, all_steps=args.all_steps,
                                             showcase_webp=args.showcase_webp, scene_filter=args.scene)
        except (ImportError, OSError, ValueError, KeyError) as error:
            print(json.dumps({"outcome": "Unavailable", "reason": str(error)}, ensure_ascii=False))
            return 2
        comparison_key = "comparisons" if args.include_all or args.all_steps or args.showcase_webp else "failedComparisons"
        print(json.dumps({"outcome": summary["outcome"], comparison_key: len(summary["pairs"]),
                          "images": sum(pair["image"] is not None for pair in summary["pairs"])}))
        return 0 if all(pair["image"] for pair in summary["pairs"]) else 2
    if args.policy or args.include_all or args.all_steps or args.webp or args.showcase_webp:
        parser.error("--policy, --include-all, --all-steps, --webp and --showcase-webp require --formal-visual")
    try:
        report = generate(workflow.read(args.manifest), args.manifest.resolve().parent, args.output)
    except ModuleNotFoundError as error:
        print(json.dumps({"outcome": "Unavailable", "reason": str(error)}))
        return 2
    print(json.dumps(report["counts"]))
    return 1 if report["counts"]["Failed"] else 2 if report["counts"]["Unavailable"] else 0


if __name__ == "__main__":
    raise SystemExit(main())
