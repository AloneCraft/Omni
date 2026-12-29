"""Compare each sample's Omni captures with its own Standard captures without starting Unity.

Standard (installed) is the reference. Omni steps (convert, repeat, reenter) and the
Standard restore must stay within the policy tolerance of it. The baseline capture
(Standard before Core install, separate launch) is the determinism control: a scene
whose two Standard captures disagree cannot be judged and is never counted as passed.
Agreements may only explain Unavailable rows (nondeterministic, no subject, no
capture); a Failed comparison can never be agreed away here.
Focused VFX silhouette analysis and review image export use Pillow.
"""
import argparse
import hashlib
import json
from collections import Counter
from functools import lru_cache
import math
from pathlib import Path
import struct
import zlib

from work_plan import EDITOR_SCENE_STEPS, UNSUPPORTED_SAMPLE_SCENES

HERE = Path(__file__).resolve().parent
POLICY = HERE / "visual-policy.json"
OMNI_STEPS = ("convert", "repeat", "reenter")
COMPARED_STEPS = (*OMNI_STEPS, "restore")
UNAVAILABLE_CATEGORIES = ("nondeterministic", "noSubject", "noCapture")
WATER_SCENE = "Assets/Samples/URP Water System/3.0.0/Water Effects Buffers/WaterEffectBuffers.unity"
GRASS_SCENE = "Assets/GrassInstancer/Scenes/SampleScene.unity"
LOD_SCENE = "Assets/ThirdParty/ShadingRateDemo/Scenes/LOD.unity"
MDI_SCENE = "Assets/ThirdParty/ShadingRateDemo/Scenes/MDI-Demo.unity"
VFX_LEARNING_SCENE = "Assets/Samples/Visual Effect Graph/17.6.0/VFXLearningTemplates/Scenes/URP_VFX_Learning_Templates.unity"
VFX_COLLISION_HAND_TARGET = "GlobalObjectId_V1-2-84154a0bc034cba4faed1a9772976246-4258907342077694151-0"
VFX_COLLISION_HAND_ROI = (244, 30, 380, 158)
SHIP_SETUP_SCENE = "Assets/Scenes/Cockpit/Scenes/ShipSetup.unity"
MIRROR_SCENE = "Assets/Samples/Unity Toon Shader/0.16.1-preview/URP/Scenes/Mirror/MirrorTest.unity"
FANTASY_LOADER_SCENE = "Assets/ThirdParty/FantasyKingdom/Scenes/Loader.unity"
FANTASY_DEMO_SCENE = "Assets/ThirdParty/FantasyKingdom/Scenes/Demo.unity"
FANTASY_ORIGINAL_PROJECT = "FantasyKingdomInUnity6URP"
FANTASY_LOADER_BY_SAMPLE = {
    "fantasy": FANTASY_LOADER_SCENE,
    FANTASY_ORIGINAL_PROJECT: "Assets/Scenes/Loader.unity",
}
FANTASY_DEMO_BY_SAMPLE = {
    "fantasy": FANTASY_DEMO_SCENE,
    FANTASY_ORIGINAL_PROJECT: "Assets/Scenes/Demo.unity",
}
FANTASY_VFX_TEST_SCENE = "Assets/ThirdParty/FantasyKingdom/Art/FX/VFX_Files/VFXTestScene.unity"
FANTASY_ORIGINAL_VFX_TEST_SCENE = "Assets/Art/FX/VFX_Files/VFXTestScene.unity"
FANTASY_VFX_TEST_SCENES = frozenset((FANTASY_VFX_TEST_SCENE, FANTASY_ORIGINAL_VFX_TEST_SCENE))
TERMINAL_SCENE = "Assets/Scenes/Terminal/TerminalScene.unity"
LARGE_WORLD_SCENE = "Assets/ConversionTests/Scenes/LargeWorld.unity"
SUBJECT_CONTROLS = {
    "base": ("shipSetupWorm", SHIP_SETUP_SCENE, "worm", "ShipSetup Worm"),
    "water": ("waterSurface", WATER_SCENE, "water", "Water surface"),
    "shadingrate": ("lodGrass", LOD_SCENE, "lod", "LOD grass"),
    "vfx": ("vfxParticles", VFX_LEARNING_SCENE, "vfx", "VFX particles"),
    "toon": ("mirrorReflection", MIRROR_SCENE, "mirror", "Mirror reflection"),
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


PERCEPTUAL_BANDS = (1, 2, 5)
PERCEPTUAL_FIELDS = (*(f"fractionAtLeast{band}" for band in PERCEPTUAL_BANDS), "mean", "maximum")


def linear_srgb(code):
    value = code / 255
    return value / 12.92 if value <= 0.04045 else ((value + 0.055) / 1.055) ** 2.4


LINEAR_SRGB = tuple(map(linear_srgb, range(256)))


@lru_cache(maxsize=65536)
def capture_lab(color):
    r, g, b = map(LINEAR_SRGB.__getitem__, color)
    delta = 6 / 29

    def curve(value):
        return value ** (1 / 3) if value > delta ** 3 else value / (3 * delta ** 2) + 4 / 29

    x = curve((0.4124564 * r + 0.3575761 * g + 0.1804375 * b) / 0.95047)
    y = curve(0.2126729 * r + 0.7151522 * g + 0.0721750 * b)
    z = curve((0.0193339 * r + 0.1191920 * g + 0.9503041 * b) / 1.08883)
    return 116 * y - 16, 500 * (x - y), 200 * (y - z)


def ciede2000(first, second):
    # Sharma, Wu and Dalal. Parametric factors kL, kC and kH are all 1.
    l1, a1, b1 = first
    l2, a2, b2 = second

    def correction(chroma):
        power = chroma ** 7
        return math.sqrt(power / (power + 25 ** 7))

    def cos(degrees):
        return math.cos(math.radians(degrees))

    mean_chroma = (math.hypot(a1, b1) + math.hypot(a2, b2)) / 2
    gain = 1 + (1 - correction(mean_chroma)) / 2
    a1, a2 = a1 * gain, a2 * gain
    c1, c2 = math.hypot(a1, b1), math.hypot(a2, b2)
    h1 = math.degrees(math.atan2(b1, a1)) % 360
    h2 = math.degrees(math.atan2(b2, a2)) % 360
    hue_delta, hue_mean = h2 - h1, (h1 + h2) / 2
    if c1 * c2 == 0:
        hue_delta, hue_mean = 0, h1 + h2
    elif abs(hue_delta) > 180 + 1e-12:
        hue_delta += -360 if hue_delta > 0 else 360
        hue_mean += 180 if hue_mean < 180 else -180

    mean_chroma = (c1 + c2) / 2
    lightness_offset = ((l1 + l2) / 2 - 50) ** 2
    hue_weight = (1 - 0.17 * cos(hue_mean - 30) + 0.24 * cos(2 * hue_mean)
                  + 0.32 * cos(3 * hue_mean + 6) - 0.20 * cos(4 * hue_mean - 63))
    rotation = -2 * correction(mean_chroma) * math.sin(math.radians(
        60 * math.exp(-((hue_mean - 275) / 25) ** 2)))
    lightness = (l2 - l1) / (1 + 0.015 * lightness_offset / math.sqrt(20 + lightness_offset))
    chroma = (c2 - c1) / (1 + 0.045 * mean_chroma)
    hue = (2 * math.sqrt(c1 * c2) * math.sin(math.radians(hue_delta / 2))
           / (1 + 0.015 * mean_chroma * hue_weight))
    return math.sqrt(max(0, lightness ** 2 + chroma ** 2 + hue ** 2 + rotation * chroma * hue))


@lru_cache(maxsize=65536)
def capture_delta(first, second):
    return ciede2000(capture_lab(first), capture_lab(second))


def perceptual_comparison(standard, observed, limits, *, maximum_allowance=()):
    if standard[:2] != observed[:2]:
        raise ValueError("Resolution mismatch")
    a, b = standard[2], observed[2]
    distances = [0.0] * (len(a) // 3)
    if a != b:
        for pixel, start in enumerate(range(0, len(a), 3)):
            left, right = a[start:start + 3], b[start:start + 3]
            if left != right:
                distances[pixel] = capture_delta(left, right)
    counts = {f"fractionAtLeast{band}": sum(value >= band for value in distances) for band in PERCEPTUAL_BANDS}
    total = len(distances)
    values = {key: count / total for key, count in counts.items()}
    raw_maximum = max(distances)
    values.update(mean=math.fsum(distances) / total, maximum=raw_maximum)
    applied = {index for index in maximum_allowance if distances[index] > limits["maximum"]}
    if applied:
        values["maximum"] = max((value for index, value in enumerate(distances) if index not in applied), default=0.0)
    exceeded = {key: values[key] - limits[key] for key in limits if values[key] > limits[key]}
    result = {"metric": "CIEDE2000", "values": values, "limits": limits, "counts": counts,
              "totalPixels": total, "exceeded": exceeded, "passed": not exceeded}
    if applied:
        width = standard[0]
        result["maximumAllowance"] = {"rawMaximum": raw_maximum,
                                      "appliedPixels": [[i % width, i // width] for i in sorted(applied)]}
    return result, distances


def editor_receipts_match(directory, step, environment, scene, key):
    if directory is None or step not in OMNI_STEPS:
        return False
    for phase in ("installed", step):
        path = Path(directory) / (phase + ".json")
        if not path.is_file():
            return False
        receipt = json.loads(path.read_text(encoding="utf-8-sig"))
        if receipt.get("step") != phase or any(receipt.get(k) != environment[k] for k in ("unity", "urp")):
            return False
        if "scenePipeline" in environment:
            records = [r for r in receipt.get("scenes", []) if r.get("path") == scene]
            if len(records) != 1 or records[0].get("scenePipeline") != environment["scenePipeline"]:
                return False
            cameras = [c.get("camera") for c in records[0].get("fixedTimeCaptures", [])
                       if c.get("stage") == phase and c.get("file") == key + ".png"]
            if cameras != [environment["camera"]]:
                return False
    return True


def approved_perceptual_pixels(policy, sample, scene, key, standard, observed, *, directory=None, step=None):
    if standard[:2] != observed[:2]:
        return ()
    width, height = standard[:2]
    matched = []
    for approval in policy.get("perceptualMaximumAllowances", []):
        if sample not in approval["samples"] or approval["resolution"] != [width, height]:
            continue
        for capture in approval["captures"]:
            if capture["scene"] != scene or capture["capture"] != key:
                continue
            if "editorEnvironment" in approval and not editor_receipts_match(
                    directory, step, approval["editorEnvironment"], scene, key):
                continue
            if "rgbSha256" in capture:
                if capture["rgbSha256"] == [hashlib.sha256(image[2]).hexdigest() for image in (standard, observed)]:
                    return range(width * height)
                continue
            for pixel in capture["pixels"]:
                x, y = pixel["xy"]
                index = y * width + x
                start = index * 3
                if (standard[2][start:start + 3] == bytes(pixel["standardRgb"])
                        and observed[2][start:start + 3] == bytes(pixel["logRgb"])):
                    matched.append(index)
    return matched


def large_world_order_only_pixel_indices(standard, observed, red_only, blue_only, hidden, threshold):
    """Locate red/blue flips where the verified plate pairs demonstrably overlap."""
    if any(image[:2] != standard[:2] for image in (observed, red_only, blue_only, hidden)):
        raise ValueError("LargeWorld thin plate control resolution mismatch")
    a, b, red, blue, background = (image[2] for image in (standard, observed, red_only, blue_only, hidden))

    def matches(image, reference, i):
        return all(abs(image[i + channel] - reference[i + channel]) <= threshold for channel in range(3))

    flips = []
    for i in range(0, len(a), 3):
        if matches(a, b, i) or matches(red, blue, i):
            continue
        if any(matches(image, background, i) for image in (red, blue, a, b)):
            continue
        # The controls identify the authored plates even when a Renderer Feature tints the frame.
        a_red, a_blue = matches(a, red, i), matches(a, blue, i)
        b_red, b_blue = matches(b, red, i), matches(b, blue, i)
        if a_red != a_blue and b_red != b_blue and a_red != b_red:
            flips.append(i // 3)
    return flips


def verified_large_world_fixture(directory, policy):
    expected = policy.get("largeWorldThinPlateSceneSha256")
    if not expected or not (directory / "baseline.json").is_file():
        return False
    baseline = json.loads((directory / "baseline.json").read_text(encoding="utf-8-sig"))
    records = [record for record in baseline["scenes"] if record["path"] == LARGE_WORLD_SCENE]
    return len(records) == 1 and records[0].get("largeWorldSceneSha256") == expected


def large_world_comparison(directory, policy, step, filename, standard, observed, raw_fraction):
    """Account for every LargeWorld pixel and retain the usable control identities."""
    pixels = standard[0] * standard[1]
    raw = round(raw_fraction * pixels)
    result = {"totalPixels": pixels, "differentPixels": raw, "scoredDifferentPixels": raw,
              "scoredDifferent": raw_fraction, "thinPlateOrderOnlyPixels": 0}
    if step not in OMNI_STEPS:
        return {**result, "thinPlateControls": "NotApplicable"}, ()
    if not verified_large_world_fixture(directory, policy):
        return {**result, "thinPlateControls": "UnverifiedScene"}, ()
    controls = {colour: directory / "captures" / f"{step}-large-world-{colour}" / filename
                for colour in ("red", "blue", "hidden")}
    if any(not path.is_file() for path in controls.values()):
        return {**result, "thinPlateControls": "Missing"}, ()
    identities = {colour: sha(path) for colour, path in controls.items()}
    try:
        indices = large_world_order_only_pixel_indices(
            standard, observed, *(decode_png(path) for path in controls.values()), policy["channelThreshold"])
    except ValueError as error:
        return {**result, "thinPlateControls": "Invalid", "thinPlateControlError": str(error),
                "thinPlateControlSha256": identities}, ()
    excluded = len(indices)
    return {**result, "scoredDifferentPixels": raw - excluded, "scoredDifferent": (raw - excluded) / pixels,
            "thinPlateOrderOnlyPixels": excluded, "thinPlateControls": "Verified",
            "thinPlateControlSha256": identities}, indices


def subject_fraction(image, threshold):
    """Fraction of pixels that differ from the most common colour (a background-only image is ~0)."""
    pixels = image[2]
    colours = Counter(pixels[i:i + 3] for i in range(0, len(pixels), 3))
    mode = colours.most_common(1)[0][0]
    count = sum(n for colour, n in colours.items()
                if max(abs(colour[0] - mode[0]), abs(colour[1] - mode[1]), abs(colour[2] - mode[2])) > threshold)
    return count / (image[0] * image[1])


OUTLINE_SCENE = "Assets/ThirdParty/PerObjectOutlineRenderGraph/Scenes/SampleScene.unity"
GLITCH_SCENE = "Assets/Samples/Universal RP/17.6.0/URP Package Samples/RendererFeatures/GlitchEffect/GlitchEffect.unity"
DISTORT_TUNNEL_SCENE = "Assets/Samples/Universal RP/17.6.0/URP Package Samples/RendererFeatures/DistortTunnel/DistortTunnel.unity"
GLITCH_SCENES = {GLITCH_SCENE, GLITCH_SCENE.replace("/17.6.0/", "/17.7.0/")}
DISTORT_TUNNEL_SCENES = {DISTORT_TUNNEL_SCENE, DISTORT_TUNNEL_SCENE.replace("/17.6.0/", "/17.7.0/")}
FIXED_CLOCK_SCENES = GLITCH_SCENES | {TERMINAL_SCENE}
URP_FOG_SAMPLE_SCENE = "Assets/URPFog/Scenes/SampleScene.unity"
VOLUMETRIC_FOG_SCENES = ("Assets/VolumetricTests/Scenes/VolumetricFog_Perspective.unity",
                         "Assets/VolumetricTests/Scenes/VolumetricFog_Orthographic.unity")
EFFECT_CONTROLS = {**dict.fromkeys(GLITCH_SCENES, ("glitch", "Render Glitch Objects")),
                   **dict.fromkeys(DISTORT_TUNNEL_SCENES, ("trails", "DistortTunnel Trails")),
                   OUTLINE_SCENE: ("outline-feature", "Outline renderer feature"),
                   **dict.fromkeys(VOLUMETRIC_FOG_SCENES, ("volumetric-fog", "Volumetric fog"))}
OUTLINE_POINTS = (
    ("sphereInterior", 320, 210, (125, 119, 117)),
    ("cubeInterior", 460, 92, (141, 134, 131)),
    ("adjacentCubeInterior", 459, 92, (140, 134, 132)),
    ("outerOutline", 320, 305, (29, 200, 197)),
    ("background", 550, 170, (190, 203, 205)),
    ("occlusion", 435, 198, (72, 197, 193)),
)


def outline_points(image, threshold, standard=None):
    """Check the authored 640 × 360 camera at the recorded surface and outline pixels."""
    if image[:2] != (640, 360) or (standard is not None and standard[:2] != image[:2]):
        raise ValueError("Expected the authored 640 x 360 outline capture")
    points = []
    for role, x, y, expected in OUTLINE_POINTS:
        offset = (y * image[0] + x) * 3
        rgb = tuple(image[2][offset:offset + 3])
        if standard is not None:
            expected = tuple(standard[2][offset:offset + 3])
        delta = max(abs(actual - target) for actual, target in zip(rgb, expected, strict=True))
        points.append({"role": role, "pixel": [x, y], "rgb": rgb, "expected": expected,
                       "maxChannelDelta": delta, "passed": delta <= threshold})
    return {"passed": all(point["passed"] for point in points), "points": points}


def effect_contribution(shown, hidden, threshold, limit, standard=None):
    fraction = differing_fraction(shown, hidden, threshold)
    passed = fraction > limit and (standard is None or abs(fraction - standard) <= limit)
    return {"different": fraction, "passed": passed}


def effect_control(directory, step, effect, picture, shown, threshold, limit, standard=None):
    # The Outline control uses "outline" in the capture directories. Keep its
    # result distinct from the separate per-point "outline" check.
    capture_effect = "outline" if effect == "outline-feature" else effect
    off = directory / "captures" / f"{step}-{capture_effect}-off" / picture.name
    if not off.is_file():
        raise ValueError(f"Missing {capture_effect}-off capture for {step}")
    result = effect_contribution(shown, decode_png(off), threshold, limit, standard)
    if effect in ("volumetric-fog", "outline-feature"):
        restored = directory / "captures" / f"{step}-{capture_effect}-restored" / picture.name
        if not restored.is_file():
            raise ValueError(f"Missing {capture_effect}-restored capture for {step}")
        difference = differing_fraction(shown, decode_png(restored), threshold)
        result.update(restoredDifferent=difference, restoredSha256=sha(restored),
                      passed=result["passed"] and difference <= limit)
    return {**result, "featureOff": str(off), "featureOffSha256": sha(off)}


def history_scene(scene):
    if scene.startswith("Assets/Samples/Universal RP/"):
        for name in ("KeepFrame", "TrailEffect"):
            if scene.endswith(f"/URP Package Samples/RendererFeatures/{name}/{name}.unity"):
                return name
    return None


def history_control(directory, step, picture, shown, threshold, limit, name, standard=None):
    def check(visible_path, visible, prefix, reference):
        hidden_path = directory / "captures" / f"{step}-{prefix}-off" / picture.name
        repeat_path = directory / "captures" / f"{step}-{prefix}-repeat" / picture.name
        hidden = decode_png(hidden_path)
        repeat = differing_fraction(visible, decode_png(repeat_path), threshold)
        effect = effect_contribution(visible, hidden, threshold, limit,
                                     None if reference is None else reference["different"])
        tolerance = 0 if step == "restore" else limit
        parity = {} if reference is None else {
            "visibleParity": differing_fraction(decode_png(Path(reference["visible"])), visible, threshold),
            "hiddenParity": differing_fraction(decode_png(Path(reference["hidden"])), hidden, threshold),
        }
        return {**effect, "repeat": repeat, **parity,
                "passed": effect["passed"] and repeat <= limit and all(value <= tolerance for value in parity.values()),
                "visible": str(visible_path), "visibleSha256": sha(visible_path),
                "hidden": str(hidden_path), "hiddenSha256": sha(hidden_path), "repeatSha256": sha(repeat_path)}

    screen = check(picture, shown, "history", None if standard is None else standard["screen"])
    result = {"passed": screen["passed"], "screen": screen}
    if name == "TrailEffect":
        trail_map = directory / "captures" / f"{step}-history-map" / picture.name
        observed = check(trail_map, decode_png(trail_map), "history-map", None if standard is None else standard["map"])
        result.update({"map": observed, "passed": result["passed"] and observed["passed"]})
    return result


def urp_fog_horizon_comparison(policy, sample, scene, step, standard, observed, fraction):
    allowance = policy.get("urpFogHorizonAllowance")
    if (not allowance or sample != "urpfog" or scene != URP_FOG_SAMPLE_SCENE or step not in OMNI_STEPS
            or standard[:2] != (640, 360) or observed[:2] != (640, 360)):
        return {}
    width, height = standard[:2]
    start = allowance["row"] * width * 3
    end = start + width * 3
    source, target = standard[2][start:end], observed[2][start:end]
    deltas = [max(abs(source[pixel + c] - target[pixel + c]) for c in range(3)) for pixel in range(0, width * 3, 3)]
    count = sum(delta > policy["channelThreshold"] for delta in deltas)
    maximum = max(deltas)
    accepted = count <= allowance["maxPixels"] and maximum <= allowance["maxChannelDelta"]
    pixels = round(fraction * width * height)
    return {"urpFogHorizon": {"row": allowance["row"], "differentPixels": count,
                              "maxChannelDelta": maximum, "withinAllowance": accepted},
            "scoredDifferent": (pixels - count) / (width * height) if accepted else fraction}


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
    if "perceptualLimits" in policy:
        limits = policy["perceptualLimits"]
        if (not isinstance(limits, dict) or limits.keys() != set(PERCEPTUAL_FIELDS)
                or any(type(value) not in (int, float) or not math.isfinite(value) or value < 0
                       for value in limits.values())
                or not 1 >= limits["fractionAtLeast1"] >= limits["fractionAtLeast2"] >= limits["fractionAtLeast5"]
                or limits["mean"] > limits["maximum"]):
            raise ValueError("Invalid perceptualLimits")
    approvals = policy.get("perceptualMaximumAllowances", [])
    if not isinstance(approvals, list) or (approvals and "perceptualLimits" not in policy):
        raise ValueError("Invalid perceptualMaximumAllowances")
    reviewed_captures = set()
    for approval in approvals:
        if not isinstance(approval, dict) or not all(isinstance(approval.get(name), str) and approval[name].strip()
                for name in ("agreedBy", "agreedAt", "reason", "evidence")):
            raise ValueError("Perceptual maximum allowance requires approval evidence")
        if "editorEnvironment" in approval:
            env = approval["editorEnvironment"]
            if (not isinstance(env, dict) or set(env) not in ({"unity", "urp"}, {"unity", "urp", "scenePipeline", "camera"})
                    or not all(isinstance(value, str) and value.strip() for value in env.values())):
                raise ValueError("Invalid Editor environment for perceptual maximum allowance")
        samples, resolution, captures = (approval.get(name) for name in ("samples", "resolution", "captures"))
        if (not isinstance(samples, list) or not samples or any(not isinstance(s, str) or not s for s in samples)
                or not isinstance(resolution, list) or len(resolution) != 2
                or any(type(v) is not int or v <= 0 for v in resolution)
                or not isinstance(captures, list) or not captures):
            raise ValueError("Invalid perceptual maximum allowance scope")
        for capture in captures:
            if (not isinstance(capture, dict) or not all(isinstance(capture.get(name), str) and capture[name].strip()
                    for name in ("scene", "capture")) or ("pixels" in capture) == ("rgbSha256" in capture)):
                raise ValueError("Invalid perceptual maximum allowance capture")
            environment = tuple(sorted(approval.get("editorEnvironment", {}).items()))
            scopes = {(s, capture["scene"], capture["capture"], *resolution, environment) for s in samples}
            if scopes & reviewed_captures:
                raise ValueError("Duplicate perceptual maximum allowance capture")
            reviewed_captures.update(scopes)
            if "rgbSha256" in capture:
                hashes = capture["rgbSha256"]
                if (not isinstance(hashes, list) or len(hashes) != 2 or any(
                        not isinstance(value, str) or len(value) != 64
                        or any(ch not in "0123456789abcdef" for ch in value) for value in hashes)):
                    raise ValueError("Invalid perceptual maximum allowance RGB image hashes")
                continue
            if not isinstance(capture["pixels"], list) or not capture["pixels"]:
                raise ValueError("Invalid perceptual maximum allowance pixels")
            # One edge pixel may take several reviewed colours when Standard itself varies between launches.
            reviewed_pixels = set()
            for pixel in capture["pixels"]:
                xy = pixel.get("xy") if isinstance(pixel, dict) else None
                if (not isinstance(xy, list) or len(xy) != 2
                        or any(type(v) is not int or not 0 <= v < size for v, size in zip(xy, resolution))
                        or any(not isinstance(pixel.get(name), list) or len(pixel[name]) != 3
                               or any(type(v) is not int or not 0 <= v <= 255 for v in pixel[name])
                               for name in ("standardRgb", "logRgb"))):
                    raise ValueError("Invalid perceptual maximum allowance pixel")
                reviewed = (*xy, *pixel["standardRgb"], *pixel["logRgb"])
                if reviewed in reviewed_pixels:
                    raise ValueError("Duplicate perceptual maximum allowance pixel")
                reviewed_pixels.add(reviewed)
    large_world_sha = policy.get("largeWorldThinPlateSceneSha256")
    if large_world_sha is not None and (not isinstance(large_world_sha, str)
            or len(large_world_sha) != 64 or any(c not in "0123456789abcdef" for c in large_world_sha)):
        raise ValueError("Invalid LargeWorld fixture SHA-256")
    horizon = policy.get("urpFogHorizonAllowance")
    if horizon is not None and (not isinstance(horizon, dict)
            or type(horizon.get("row")) is not int or not 0 <= horizon["row"] < 360
            or type(horizon.get("maxPixels")) is not int or not 0 < horizon["maxPixels"] <= 640
            or type(horizon.get("maxChannelDelta")) is not int or not threshold < horizon["maxChannelDelta"] <= 255
            or not all(isinstance(horizon.get(key), str) and horizon[key].strip()
                       for key in ("reason", "agreedBy", "agreedAt"))):
        raise ValueError("Invalid URP Fog horizon allowance")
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


def confirmed_scene_exclusions(directory, uncaptured):
    exclusions = {scene: UNSUPPORTED_SAMPLE_SCENES[scene] for scene in uncaptured
                  if scene in UNSUPPORTED_SAMPLE_SCENES}
    for step in EDITOR_SCENE_STEPS:
        if not exclusions:
            break
        try:
            records = json.loads((Path(directory) / f"{step}.json").read_text(encoding="utf-8-sig"))["scenes"]
        except (OSError, ValueError, KeyError):
            return {}
        for scene, reason in tuple(exclusions.items()):
            matching = [record for record in records if record["path"] == scene]
            if len(matching) != 1 or matching[0].get("exclusion") != reason or matching[0].get("captures"):
                del exclusions[scene]
    return exclusions


MULTI_TIME_SCENES = {
    FANTASY_DEMO_SCENE, "Assets/Scenes/Cockpit/CockpitScene.unity", "Assets/Scenes/Oasis/OasisScene.unity",
    "Assets/Samples/Shader Graph/17.6.0/FeatureExamples/Scenes/URPFeatureExamplesScene.unity",
    "Assets/Samples/Shader Graph/17.6.0/ProductionReady/Scenes/URPProductionReadyShaders.unity",
}


def validate_capture_clock(entry, seconds, submissions):
    delta = 1 / 60

    def near(value, expected):
        return type(value) in (int, float) and math.isclose(value, expected, rel_tol=0, abs_tol=1e-6)

    if (not near(entry["seconds"], seconds) or not near(entry["previousSeconds"], seconds - delta)
            or not near(entry["deltaSeconds"], delta)
            or any(type(entry[key]) is not int or entry[key] != submissions
                   for key in ("beforeShadows", "afterShadows"))):
        raise ValueError("requested shader times or render pass executions differ")


def required_capture_clocks(scene, names, step, *, sample=None):
    history = history_scene(scene)
    count = len(names)
    submissions = 1 if history or scene in (VFX_LEARNING_SCENE, WATER_SCENE) else 2
    if scene in GLITCH_SCENES:
        times = (0.13, 0.41)
    elif scene in DISTORT_TUNNEL_SCENES:
        times = (1.0, 2.0, 1.0, 2.0)
    elif (scene in MULTI_TIME_SCENES or scene == FANTASY_DEMO_BY_SAMPLE.get(sample)
          or all("-showcase-" in name for name in names)):
        if count % 2:
            raise ValueError("two time samples are required per camera")
        times = (1.0, 2.0) * (count // 2)
    else:
        times = ({"TrailEffect": 1.7, "KeepFrame": 2.0}.get(history, 1.0),) * count
    expected = {(step, name): (seconds, submissions) for name, seconds in zip(names, times, strict=True)}
    if scene in GLITCH_SCENES or scene in DISTORT_TUNNEL_SCENES:
        control = "-glitch-off" if scene in GLITCH_SCENES else "-trails-off"
        expected.update({(step + control, name): (seconds, submissions)
                         for name, seconds in zip(names, times, strict=True)})
    return expected


def fixed_clock_problems(directory, scenes, *, all_scenes=False, sample=None,
                         steps=("installed", "baseline", *COMPARED_STEPS), vfx_frames=None):
    problems = {}
    if not scenes:
        return problems
    installed_names = {}
    installed_cameras = {}
    for step in steps:
        try:
            document = json.loads((directory / f"{step}.json").read_text(encoding="utf-8-sig"))
        except (OSError, ValueError) as error:
            for scene in scenes:
                problems.setdefault(scene, f"{step}: fixed clock receipt unavailable: {error}")
            continue
        for scene in scenes - problems.keys():
            try:
                record, = (entry for entry in document["scenes"] if entry["path"] == scene)
                names = tuple(Path(path).name for path in record["captures"])
                if not names or len(set(names)) != len(names) or (not all_scenes and len(names) != 2):
                    raise ValueError("missing or duplicated capture names")
                if step == "installed":
                    installed_names[scene] = names
                if names != installed_names[scene]:
                    raise ValueError("capture names or order changed")
                cameras = {}
                if vfx_frames is not None:
                    suffixes = ("", "-vfx-shown-repeat", "-vfx-hidden", "-vfx-hidden-repeat",
                                "-vfx-restored-transition", "-vfx-restored")
                    expected = {(step + suffix, name): (vfx_frames / 60, 1)
                                for suffix in suffixes for name in names}
                elif all_scenes:
                    expected = required_capture_clocks(scene, names, step, sample=sample)
                elif scene in GLITCH_SCENES:
                    expected = {(stage, name): (seconds, 2)
                                for stage in (step, step + "-glitch-off")
                                for name, seconds in zip(names, (0.13, 0.41), strict=True)}
                    cameras = dict.fromkeys(expected, "Main Camera")
                else:
                    expected = {(step, names[1]): (1.0, 2)}
                    cameras = dict.fromkeys(expected, "MainCamera")
                seen = {}
                for entry in record["fixedTimeCaptures"]:
                    key = (entry["stage"], entry["file"])
                    if key in seen:
                        raise ValueError("duplicate clock entry")
                    seen[key] = entry
                if not expected.keys() <= seen.keys() or (not all_scenes and seen.keys() != expected.keys()):
                    raise ValueError("clock entries do not match the documented captures")
                if (all_scenes and vfx_frames is None
                        and (scene in MULTI_TIME_SCENES or scene == FANTASY_DEMO_BY_SAMPLE.get(sample))):
                    for first, second in zip(names[::2], names[1::2], strict=True):
                        if seen[step, first]["camera"] != seen[step, second]["camera"]:
                            raise ValueError("the two time samples used different cameras")
                for key, (seconds, submissions) in expected.items():
                    entry = seen[key]
                    camera = entry["camera"]
                    identity = (scene, key[0][len(step):], key[1])
                    if step == "installed":
                        installed_cameras[identity] = camera
                    if (not isinstance(camera, str) or not camera.strip()
                            or camera != (installed_cameras[identity] if all_scenes else cameras[key])):
                        raise ValueError(f"{key[0]} / {key[1]} used a different camera")
                    try:
                        validate_capture_clock(entry, seconds, submissions)
                    except (KeyError, ValueError) as error:
                        raise ValueError(f"{key[0]} / {key[1]}: {error}") from error
            except (KeyError, TypeError, ValueError) as error:
                problems[scene] = f"{step}: invalid fixed clock evidence: {error}"
    return problems


WATER_CONTROLS = ("shown", "hidden", "restored", "objects", "objects-only", "objects-restored")


def compare_water_controls(reference_paths, observed_paths, policy):
    reference = {key: decode_png(reference_paths[key]) for key in WATER_CONTROLS}
    observed = {key: decode_png(observed_paths[key]) for key in WATER_CONTROLS}
    threshold = policy["channelThreshold"]
    limit = policy["maxDifferentFraction"]
    parity = {key: differing_fraction(reference[key], observed[key], threshold) for key in WATER_CONTROLS}
    controls = []
    for frames in (reference, observed):
        def difference(a, b):
            return differing_fraction(frames[a], frames[b], threshold)
        controls.append({"water": difference("shown", "hidden"), "objects": difference("objects", "shown"),
                         "waterWithObjects": difference("objects", "objects-only"),
                         "restored": difference("shown", "restored"),
                         "objectsRestored": difference("objects", "objects-restored")})
    passed = max(parity.values()) <= limit and all(
        min(row["water"], row["objects"], row["waterWithObjects"]) >= policy["minSubjectFraction"] and
        max(row["restored"], row["objectsRestored"]) <= limit for row in controls)
    return {"outcome": "Passed" if passed else "Failed", "differentFractions": parity, "controls": controls,
            "reason": "Water controls match" if passed else "Water parity or subject visibility failed"}


def subject_requirements(sample):
    if sample in SUBJECT_CONTROLS:
        yield SUBJECT_CONTROLS[sample]
    if sample == "shadingrate":
        yield "mdiGrass", MDI_SCENE, "mdi-grass", "MDI grass"
        yield "mdiTractor", MDI_SCENE, "mdi-tractor", "MDI tractor"


def vfx_camera_view(view):
    if not isinstance(view, dict) or type(view.get("orthographic")) is not bool:
        raise ValueError("A focused VFX frame is missing its camera pose or projection mode")
    fields = [view.get(name) for name in ("logicalNear", "authoredNear", "fieldOfView", "orthographicSize")]
    render_near = view.get("near")
    if type(render_near) not in (int, float) or not math.isfinite(render_near) or render_near <= 0:
        raise ValueError("A focused VFX frame has an invalid render Near")
    for name, axes in (("position", "xyz"), ("lensShift", "xy"), ("rotation", "xyzw")):
        vector = view.get(name)
        if not isinstance(vector, dict):
            raise ValueError(f"A focused VFX frame is missing camera {name}")
        fields.extend(vector.get(axis) for axis in axes)
    if not all(type(value) in (int, float) and math.isfinite(value) for value in fields):
        raise ValueError("A focused VFX frame has invalid camera values")
    return view["orthographic"], fields[:-4], fields[-4:]


def same_vfx_camera_view(first, second):
    first_mode, first_view, first_rotation = first
    second_mode, second_view, second_rotation = second
    sign = -1 if sum(a * b for a, b in zip(first_rotation, second_rotation, strict=True)) < 0 else 1
    return first_mode == second_mode and all(
        math.isclose(a, b, rel_tol=0, abs_tol=1e-4)
        for a, b in zip(first_view + first_rotation, second_view + [sign * n for n in second_rotation], strict=True)
    )


def subject_presence(directory, sample, policy, control=None, *,
                     steps=("baseline", "installed", *COMPARED_STEPS), vfx_target=None, vfx_frames=60):
    _, scene_path, subject, label = control or SUBJECT_CONTROLS[sample]
    directory = Path(directory)
    threshold = policy["channelThreshold"]
    min_subject = policy["minSubjectFraction"]
    max_repeat = policy["maxDifferentFraction"]
    rows = []
    target_seed = None
    target_uses_taa = None
    target_camera = None
    target_view = None
    target_pose = None
    target_system_counts = None
    target_clock = None
    hand_reference = None
    check_hand = (scene_path, vfx_target, vfx_frames) == (VFX_LEARNING_SCENE, VFX_COLLISION_HAND_TARGET, 60)
    for phase in steps:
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
            if subject == "vfx":
                receipt = directory / f"{phase}-vfx.json"
                evidence = json.loads(receipt.read_text(encoding="utf-8-sig"))
                expected_radial = phase in OMNI_STEPS
                if ((evidence.get("targetId") or None) != vfx_target
                        or evidence.get("simulationFrames", 60) != vfx_frames):
                    raise ValueError("VFX receipt does not identify the requested effect and simulation frame")
                if vfx_target is not None:
                    seed = evidence.get("targetSeed")
                    uses_taa = evidence.get("usesTemporalAntialiasing")
                    camera = evidence.get("camera")
                    views = evidence.get("frameViews")
                    if (evidence.get("graphCount") != 1 or type(seed) is not int or seed < 0
                            or target_seed not in (None, seed) or type(uses_taa) is not bool
                            or target_uses_taa not in (None, uses_taa) or not isinstance(camera, str)
                            or not camera or target_camera not in (None, camera)):
                        raise ValueError("The selected VFX graph, seed or camera antialiasing differs across captures")
                    if not isinstance(views, list) or len(views) != 6:
                        raise ValueError("The focused VFX receipt does not contain six camera views")
                    views = [vfx_camera_view(view) for view in views]
                    if evidence.get("display"):
                        viewpoint = vfx_camera_view(evidence.get("authoredView"))
                        if not all(same_vfx_camera_view(viewpoint, view) for view in views):
                            raise ValueError("The camera drifted from the authored VFX viewpoint")
                    target_view = target_view or views[0]
                    if not all(same_vfx_camera_view(target_view, view) for view in views):
                        raise ValueError("The camera pose or lens changed during the focused VFX comparison")
                    target_camera = camera
                    target_seed = seed
                    target_uses_taa = uses_taa
                expect_history_reset = target_uses_taa is not False
                seconds = evidence.get("simulationSeconds")
                particles = evidence.get("aliveParticles")
                if (evidence.get("scene") != scene_path or type(seconds) not in (int, float)
                        or not math.isclose(seconds, vfx_frames / 60, rel_tol=0, abs_tol=1e-5)
                        or type(evidence.get("graphCount")) is not int or evidence["graphCount"] <= 0
                        or type(particles) is not int or particles < 0
                        or evidence.get("capturedCameraFrames") != 6
                        or evidence.get("frameParticleCounts") != [evidence["aliveParticles"]] * 6
                        or evidence.get("taaHistoryReset") is not expect_history_reset
                        or evidence.get("radial") is not expected_radial):
                    raise ValueError("VFX receipt does not identify six camera frames at fixed simulation and TAA phase")
                row.update(simulation=evidence, simulationSha256=sha(receipt))
                if vfx_target is not None and ("frozenSceneClock" in evidence or target_clock is not None):
                    frozen = evidence.get("frozenSceneClock")
                    animators = evidence.get("sampledAnimators")
                    poses = evidence.get("animatorPoseHashes") or []
                    if (type(frozen) is not bool or type(animators) is not int or animators < 0
                            or (animators > 0 and (not frozen or len(poses) != 6))
                            or target_clock not in (None, (frozen, animators))):
                        row.update(outcome="Unavailable", category="invalidCaptureClock",
                                   reason="The scene clock or sampled Animator set differs across captures")
                        continue
                    target_clock = frozen, animators
                if poses := evidence.get("animatorPoseHashes"):
                    if (len(poses) != 6 or not isinstance(poses[0], str) or not poses[0]
                            or any(pose != poses[0] for pose in poses) or target_pose not in (None, poses[0])):
                        raise ValueError("VFX animation pose was not fixed across captures")
                    target_pose = poses[0]
                elif target_pose is not None:
                    raise ValueError("Missing animation pose for the previously observed VFX target")
                if system_names := evidence.get("particleSystemNames"):
                    system_frames = evidence.get("particleSystemFrames") or []
                    if (len(system_frames) != 6 or len(set(system_names)) != len(system_names)
                            or any(not isinstance(name, str) or not name for name in system_names)):
                        raise ValueError("The VFX particle-system frame receipt is incomplete")
                    alive = system_frames[0].get("alive", [])
                    if (len(alive) != len(system_names) or any(type(count) is not int or count < 0 for count in alive)
                            or any(frame.get("alive") != alive for frame in system_frames)):
                        raise ValueError("VFX particle systems did not reach a stable simulation frame")
                    systems = dict(zip(system_names, alive, strict=True))
                    target_system_counts = target_system_counts or systems
                    if target_system_counts.keys() != systems.keys():
                        raise ValueError("VFX particle system names changed across captures")
                    if systems != target_system_counts:
                        disappeared = [name for name, count in target_system_counts.items() if count > 0 and systems[name] == 0]
                        if expected_radial and disappeared:
                            row.update(outcome="Failed", reason="VFX particle systems disappeared in radial playback",
                                       missingParticleSystems=disappeared)
                            continue
                        raise ValueError("VFX particle system state differs at the requested simulation frame")
                elif target_system_counts is not None:
                    raise ValueError("Missing VFX particle systems for the previously observed target")
                control_paths = {name: directory / "captures" / f"{phase}-vfx-{name}" / (key + ".png")
                                 for name in ("shown-repeat", "hidden-repeat", "restored-transition")}
                shown_repeat, hidden_repeat, transition = (decode_png(path) for path in control_paths.values())
                if transition[:2] != original[:2]:
                    raise ValueError("VFX visibility transition has a different capture resolution")
                repeat_differences = {"shown": differing_fraction(original, shown_repeat, threshold),
                                      "hidden": differing_fraction(hidden, hidden_repeat, threshold)}
                row.update(repeatDifferences=repeat_differences,
                           visibilityControlHashes={name: sha(path) for name, path in control_paths.items()})
                if max(repeat_differences.values()) > max_repeat:
                    row.update(outcome="Unavailable", reason="VFX consecutive camera frames did not stabilize")
                    continue
                if particles == 0:
                    row.update(outcome="Failed", reason=f"{label} produced no live particles")
                    continue
                if check_hand:
                    shown_hand, restored_hand = (collision_hand_mask(image, hidden, threshold)
                                                for image in (original, restored))
                    if phase == "baseline":
                        hand_reference = shown_hand
                    reference = hand_reference or set()
                    row["collisionHand"] = {
                        **compare_collision_hand_masks(reference, shown_hand),
                        "restored": compare_collision_hand_masks(reference, restored_hand),
                    }
                    missing = max(row["collisionHand"]["missingBeyondOnePixel"],
                                  row["collisionHand"]["restored"]["missingBeyondOnePixel"])
                    if not reference or missing or not shown_hand or not restored_hand:
                        failed = phase in COMPARED_STEPS and bool(reference)
                        row.update(outcome="Failed" if failed else "Unavailable",
                                   reason="The Collision Advanced hand is missing or does not match the Standard silhouette")
                        continue
            if sample == "water":
                receipt = directory / (phase + ".json")
                scenes = json.loads(receipt.read_text(encoding="utf-8-sig"))["scenes"]
                matching = [scene for scene in scenes if scene["path"] == scene_path]
                observed = matching[0].get("enabledRadialCameras") if len(matching) == 1 else None
                expected = int(phase in ("convert", "repeat", "reenter"))
                row.update(enabledRadialCameras=observed, expectedRadialCameras=expected)
                if type(observed) is not int or observed < 0:
                    raise ValueError("Water camera rendering mode is missing from the capture receipt")
                if observed != expected:
                    row.update(outcome="Failed", reason="The water capture used the wrong camera rendering mode")
                    continue
                def water_paths(stage):
                    return {name: directory / "captures" / (stage if name == "shown" else f"{stage}-water-{name}") /
                            (key + ".png") for name in WATER_CONTROLS}
                checked = compare_water_controls(water_paths("installed"), water_paths(phase), policy)
                row["waterControls"] = checked
                if checked["outcome"] != "Passed":
                    row.update(outcome=checked["outcome"], reason=checked["reason"])
                    continue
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


def fantasy_loader_editor_ready(directory, loader=FANTASY_LOADER_SCENE):
    try:
        for step in ("baseline", "installed", *COMPARED_STEPS):
            report = json.loads((Path(directory) / (step + ".json")).read_text(encoding="utf-8-sig"))
            scenes = [scene for scene in report["scenes"] if scene["path"] == loader]
            if len(scenes) != 1:
                return False
            scene = scenes[0]
            if (scene.get("bootstrapOverlay") is not True or scene.get("cameras") != 0
                    or scene.get("captures") != [] or scene.get("exclusion")):
                return False
            if step in ("convert", "repeat", "reenter") and scene.get("noSwitchTargetsObserved") is not True:
                return False
    except (OSError, ValueError, TypeError, KeyError):
        return False
    return True


def rsuv_state_problems(directory, scenes, *, steps=("baseline", "installed", *COMPARED_STEPS)):
    states = {scene: {} for scene in scenes}
    problems = {}
    for step in steps:
        try:
            document = json.loads((directory / f"{step}.json").read_text(encoding="utf-8-sig"))
        except (OSError, ValueError) as error:
            return dict.fromkeys(scenes, f"{step}: missing RSUV capture state: {error}")
        for scene in scenes - problems.keys():
            try:
                record, = (entry for entry in document["scenes"] if entry["path"] == scene)
                bodies = record["rsuvBodies"]
                indexed = {body["objectId"]: body for body in bodies}
                if not indexed or len(indexed) != len(bodies) or not all(indexed):
                    raise ValueError("missing or duplicate BodyRSUV object IDs")
                for body in indexed.values():
                    for field in ("appearanceBits", "seed", "localScale", "fpsOffset", "timeOffsetSeconds",
                                  "renderedFrame", "transitionStep", "animationFrom", "animationTo"):
                        if field not in body:
                            raise ValueError(f"BodyRSUV record has no {field}")
                if step == "baseline":
                    states[scene] = indexed
                elif indexed != states[scene]:
                    different = set(indexed).symmetric_difference(states[scene]) | {
                        key for key in indexed.keys() & states[scene].keys() if indexed[key] != states[scene][key]
                    }
                    raise ValueError(f"{len(different)} characters do not match the Standard capture state")
            except (KeyError, TypeError, ValueError) as error:
                problems[scene] = f"{step}: {error}"
    return problems


def inspect(directory, sample, policy, *, scene_paths=None, defer_fantasy_loader=False, write_review=False,
            review_unity=None,
            require_all_clocks=False, vfx_frames=None, compared_steps=COMPARED_STEPS):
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
    if scene_paths is not None:
        installed = {key: info for key, info in installed.items() if info[0] in scene_paths}
        uncaptured = [scene for scene in uncaptured if scene in scene_paths]
    exclusions = confirmed_scene_exclusions(directory, uncaptured)
    photographed_scenes = {scene for scene, _ in installed.values()}
    clock_problems = {}
    if require_all_clocks:
        clock_problems = fixed_clock_problems(directory, photographed_scenes, all_scenes=True, sample=sample, vfx_frames=vfx_frames,
                                              steps=("installed", "baseline", *compared_steps))
    elif policy.get("requireFixedClock"):
        clock_problems = fixed_clock_problems(directory, FIXED_CLOCK_SCENES & photographed_scenes)
    rsuv_problems = rsuv_state_problems(directory, {scene for scene, _ in installed.values()}) \
        if sample == "rsuv" and policy.get("requireRsuvState") else {}
    distort_views = {}
    for distort_scene in sorted(DISTORT_TUNNEL_SCENES & photographed_scenes):
        distort_frames = [(key, path) for key, (scene, path) in installed.items() if scene == distort_scene]
        if len(distort_frames) != 4:
            unavailable(distort_scene, distort_scene, "noCapture",
                        "DistortTunnel requires two Standard frames at each camera distance")
        elif all(path.is_file() for _, path in distort_frames):
            normal_frames = distort_frames[:2]
            near_frames = distort_frames[2:]
            try:
                view_differences = [differing_fraction(decode_png(normal), decode_png(near), threshold)
                                    for (_, normal), (_, near) in zip(normal_frames, near_frames, strict=True)]
            except (OSError, ValueError) as error:
                unavailable(distort_scene, distort_scene, "noCapture", str(error))
            else:
                if min(view_differences) <= limit:
                    unavailable(distort_scene, distort_scene, "noCapture",
                                "DistortTunnel near Standard frames must differ from the authored view")
                for view, frames in (("authored", normal_frames), ("near", near_frames)):
                    for seconds, (key, _) in enumerate(frames, 1):
                        distort_views[key] = {"view": view, "seconds": seconds}
    for scene in uncaptured:
        if scene in exclusions:
            continue
        if (defer_fantasy_loader and scene == FANTASY_LOADER_BY_SAMPLE.get(sample)
                and fantasy_loader_editor_ready(directory, scene)):
            rows.append({"key": scene, "scene": scene, "outcome": "DeferredToPlayer",
                         "reason": "The authored loader and overlay were observed in the Editor; additive loading requires Player evidence"})
            continue
        unavailable(scene, scene, "noCapture", "Standard has no capturable Game camera")
    others = {}
    for step in ("baseline", *compared_steps):
        result = step_captures(directory, step)
        others[step] = result[0] if result else None
        if result and scene_paths is not None:
            others[step] = {key: info for key, info in result[0].items() if info[0] in scene_paths}
    for step in compared_steps:
        if others[step] is None:
            rows.append({"key": "*", "scene": "*", "step": step, "outcome": "Failed",
                         "reason": f"{step} receipt is missing"})
            continue
        for key in sorted(set(others[step]) - set(installed)):
            rows.append({"key": key, "scene": others[step][key][0], "step": step, "outcome": "Failed",
                         "reason": f"{step} produced a capture Standard did not"})
    for key in sorted(installed):
        scene, path = installed[key]
        if scene in clock_problems:
            unavailable(key, scene, "invalidCaptureClock", clock_problems[scene])
            continue
        if scene in rsuv_problems:
            unavailable(key, scene, "nondeterministic", rsuv_problems[scene])
            continue
        if not path.is_file():
            rows.append({"key": key, "scene": scene, "outcome": "Failed", "reason": "Standard capture file is missing"})
            continue
        standard = decode_png(path)
        baseline = (others["baseline"] or {}).get(key)
        if baseline is None or not baseline[1].is_file():
            unavailable(key, scene, "nondeterministic", "Baseline control capture is missing")
            continue
        baseline_image = decode_png(baseline[1])
        control = differing_fraction(baseline_image, standard, threshold)
        standard_control = ({
            "different": control, "differentPixels": round(control * standard[0] * standard[1]),
            "sha256": sha(baseline[1]),
        } if scene == LARGE_WORLD_SCENE else None)
        if control > limit:
            unavailable(key, scene, "nondeterministic",
                        f"Two Standard launches differ ({control:.4%}); time-varying or launch-dependent")
            if standard_control:
                rows[-1]["standardControl"] = standard_control
            continue
        presence = subject_fraction(standard, threshold)
        if presence < policy["minSubjectFraction"]:
            unavailable(key, scene, "noSubject", f"Standard image is near-uniform ({presence:.4%} non-background)")
            continue
        effect = EFFECT_CONTROLS.get(scene)
        if effect:
            effect_key, effect_name = effect
            try:
                effect_baseline = effect_control(directory, "baseline", effect_key, baseline[1], baseline_image,
                                                 threshold, limit)
                effect_standard = effect_control(directory, "installed", effect_key, path, standard, threshold,
                                                 limit, effect_baseline["different"])
            except (OSError, ValueError) as error:
                unavailable(key, scene, "noCapture", str(error))
                continue
            if not effect_baseline["passed"] or not effect_standard["passed"]:
                unavailable(key, scene, "noSubject", f"{effect_name} has no repeatable Standard contribution")
                rows[-1][effect_key + "Standards"] = {"baseline": effect_baseline, "installed": effect_standard}
                continue
        history = history_scene(scene)
        if history:
            try:
                history_baseline = history_control(directory, "baseline", baseline[1], baseline_image, threshold, limit, history)
                history_standard = history_control(directory, "installed", path, standard, threshold, limit, history,
                                                   history_baseline)
            except (OSError, ValueError) as error:
                unavailable(key, scene, "noCapture", f"Missing or invalid history captures: {error}")
                continue
            if not history_baseline["passed"] or not history_standard["passed"]:
                unavailable(key, scene, "noSubject", f"{history} has no repeatable Standard history")
                rows[-1]["historyStandards"] = {"baseline": history_baseline, "installed": history_standard}
                continue
        outline = sample == "outline" and scene == OUTLINE_SCENE
        if outline:
            try:
                outline_standard = outline_points(standard, threshold)
            except ValueError as error:
                unavailable(key, scene, "noSubject", str(error))
                continue
            if not outline_standard["passed"]:
                unavailable(key, scene, "noSubject", "Authored outline control pixels did not match Standard")
                rows[-1]["outlineStandard"] = outline_standard
                continue
        row = {"key": key, "scene": scene, "outcome": "Passed", "control": control, "subject": presence,
               "standardSha256": sha(path), "steps": {}}
        if key in distort_views:
            row["distortView"] = distort_views[key]
        if outline:
            row["outlineStandard"] = outline_standard
        if effect:
            row[effect_key + "Standards"] = {"baseline": effect_baseline, "installed": effect_standard}
        if history:
            row["historyStandards"] = {"baseline": history_baseline, "installed": history_standard}
        if standard_control:
            row["standardControl"] = standard_control
        for step in compared_steps:
            entry = (others[step] or {}).get(key)
            if entry is None or not entry[1].is_file():
                row["steps"][step] = {"outcome": "Failed", "reason": "Capture missing"}
                row["outcome"] = "Failed"
                continue
            try:
                observed = decode_png(entry[1])
                restore_outline = outline and step == "restore"
                restore_distort = scene in DISTORT_TUNNEL_SCENES and step == "restore"
                fraction = differing_fraction(standard, observed, 0 if restore_outline else threshold)
                outline_control = outline_points(observed, threshold, standard) if outline else None
                effect_observed = (effect_control(directory, step, effect_key, entry[1], observed, threshold,
                                                  limit, effect_standard["different"]) if effect else None)
                history_observed = (history_control(directory, step, entry[1], observed, threshold, limit,
                                                    history, history_standard) if history else None)
                thin_plate, thin_plate_indices = (large_world_comparison(directory, policy, step, entry[1].name,
                                                                         standard, observed, fraction)
                                                  if scene == LARGE_WORLD_SCENE else ({}, ()))
                horizon = urp_fog_horizon_comparison(policy, sample, scene, step, standard, observed, fraction)
                perceptual = None
                if step in OMNI_STEPS and "perceptualLimits" in policy:
                    scored_observed = observed
                    horizon_review = horizon.get("urpFogHorizon")
                    exclude_horizon = horizon_review and horizon_review["withinAllowance"]
                    if exclude_horizon or thin_plate_indices:
                        pixels = bytearray(observed[2])
                        if exclude_horizon:
                            stride = observed[0] * 3
                            start = horizon_review["row"] * stride
                            end = start + stride
                            pixels[start:end] = standard[2][start:end]
                        for index in thin_plate_indices:
                            start = index * 3
                            pixels[start:start + 3] = standard[2][start:start + 3]
                        scored_observed = (observed[0], observed[1], bytes(pixels))
                    allowed = approved_perceptual_pixels(policy, sample, scene, key, standard, scored_observed,
                                                         directory=directory, step=step)
                    perceptual, _ = perceptual_comparison(standard, scored_observed, policy["perceptualLimits"],
                                                                  maximum_allowance=allowed)
                    if scored_observed is not observed:
                        perceptual["rawValues"] = perceptual_comparison(standard, observed, policy["perceptualLimits"])[0]["values"]
            except (OSError, ValueError) as error:
                row["steps"][step] = {"outcome": "Failed", "reason": str(error)}
                row["outcome"] = "Failed"
                continue
            comparison = {**thin_plate, **horizon}
            rgb_passed = comparison.get("scoredDifferent", fraction) <= (0 if restore_outline or restore_distort else limit)
            passed = rgb_passed and (perceptual is None or perceptual["passed"])
            if outline_control is not None:
                passed = passed and outline_control["passed"]
            if effect_observed is not None:
                passed = passed and effect_observed["passed"]
            if history_observed is not None:
                passed = passed and history_observed["passed"]
            row["steps"][step] = {"outcome": "Passed" if passed else "Failed", "different": fraction,
                                  "differentPixels": round(fraction * standard[0] * standard[1]),
                                  "sha256": sha(entry[1]), **comparison}
            if not rgb_passed:
                row["steps"][step]["reason"] = "RGB difference exceeds allowed fraction"
            if perceptual is not None:
                row["steps"][step]["perceptual"] = perceptual
                if rgb_passed and not perceptual["passed"]:
                    row["steps"][step]["reason"] = "Perceptual limits exceeded; review required"
            if write_review and not passed:
                from comparison_animation import comparison_filename, write_rgb_pair

                review = Path("perceptual-review") / comparison_filename(f"{len(rows) + 1:04d}-{step}", "Failed")
                if review_unity:
                    scene_name = "".join(char if char.isalnum() or char in "_-" else "_"
                                         for char in Path(scene).stem)[:50]
                    review = review.with_name(
                        f"{review_unity}__{scene_name}__{review.stem}.webp")
                try:
                    write_rgb_pair(Path(directory) / review, standard, observed,
                                   0 if restore_outline else threshold, "Failed",
                                   comparison.get("scoredDifferent", fraction), perceptual=perceptual,
                                   observed_label="復元標準" if step == "restore" else "対数")
                except (ImportError, OSError, ValueError) as error:
                    row["steps"][step]["comparisonImageError"] = str(error)
                else:
                    row["steps"][step]["comparisonImage"] = review.as_posix()
            if outline_control is not None:
                row["steps"][step]["outline"] = outline_control
                row["steps"][step]["channelThreshold"] = 0 if restore_outline else threshold
            if effect_observed is not None:
                row["steps"][step][effect_key] = effect_observed
            if history_observed is not None:
                row["steps"][step]["history"] = history_observed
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
    if exclusions:
        result["excludedScenes"] = exclusions
    if require_all_clocks:
        result["fixedClockCoverage"] = "all"
        fantasy_demo = FANTASY_DEMO_BY_SAMPLE.get(sample, FANTASY_DEMO_SCENE)
        if vfx_frames is None and fantasy_demo not in clock_problems:
            demo_keys = [key for key, (scene, _) in installed.items() if scene == fantasy_demo]
            changes = []
            for step, captures in (("installed", installed), *others.items()):
                if not captures:
                    continue
                for first, second in zip(demo_keys[::2], demo_keys[1::2], strict=True):
                    try:
                        start, end = (decode_png(captures[key][1]) for key in (first, second))
                        pixels = round(differing_fraction(start, end, threshold) * start[0] * start[1])
                    except (KeyError, OSError, ValueError):
                        continue
                    changes.append({"step": step, "captureAt1Second": first, "captureAt2Seconds": second,
                                    "differentPixels": pixels})
            if changes:
                result["fantasyTimeComparison"] = changes
    if scene_paths is None:
        for control in subject_requirements(sample):
            key, _, _, label = control
            observed = subject_presence(directory, sample, policy, control)
            result[key] = observed
            if observed["outcome"] != "Passed":
                if result["outcome"] != "Failed":
                    result["outcome"] = observed["outcome"]
                result["reason"] += f". {label} presence is {observed['outcome']}"
    return result


def write_report(directory, sample, policy, **options):
    result = inspect(directory, sample, policy, write_review=True, **options)
    (Path(directory) / "visual-parity.json").write_text(json.dumps(result, ensure_ascii=False, indent=2),
                                                        encoding="utf-8")
    return result


def vfx_subject_boundaries(standard, radial, standard_hidden, radial_hidden, threshold):
    from PIL import Image, ImageChops, ImageFilter

    if not all(image[:2] == standard[:2] for image in (radial, standard_hidden, radial_hidden)):
        raise ValueError("VFX subjects were captured at different resolutions")

    def subject_mask(shown, hidden):
        shown_rgb, hidden_rgb = (Image.frombytes("RGB", image[:2], image[2]) for image in (shown, hidden))
        red, green, blue = ImageChops.difference(shown_rgb, hidden_rgb).split()
        return ImageChops.lighter(ImageChops.lighter(red, green), blue).point(
            [255 if value > threshold else 0 for value in range(256)])

    reference = subject_mask(standard, standard_hidden)
    observed = subject_mask(radial, radial_hidden)
    missing = ImageChops.subtract(reference, observed)
    added = ImageChops.subtract(observed, reference)
    boundary_missing = ImageChops.darker(missing, observed.filter(ImageFilter.MaxFilter(3)))
    boundary_added = ImageChops.darker(added, reference.filter(ImageFilter.MaxFilter(3)))
    one_pixel_boundary = ImageChops.lighter(boundary_missing, boundary_added)
    unmatched_missing = ImageChops.subtract(missing, boundary_missing)
    unmatched_added = ImageChops.subtract(added, boundary_added)
    corrected = Image.frombytes("RGB", radial[:2], radial[2])
    corrected.paste(Image.frombytes("RGB", standard[:2], standard[2]), mask=one_pixel_boundary)
    return {"standardSubjectPixels": reference.histogram()[255], "radialSubjectPixels": observed.histogram()[255],
            "onePixelBoundaryPixels": one_pixel_boundary.histogram()[255],
            "missingBeyondOnePixel": unmatched_missing.histogram()[255],
            "addedBeyondOnePixel": unmatched_added.histogram()[255]}, (*radial[:2], corrected.tobytes())


def vfx_perceptual_comparison(standard, observed, policy, maximum_allowance=()):
    limits = policy["perceptualLimits"]
    result, distances = perceptual_comparison(standard, observed, limits, maximum_allowance=maximum_allowance)
    if result["exceeded"].keys() != {"maximum"}:
        return result
    width = standard[0]
    local = {index for index, delta in enumerate(distances) if delta > limits["maximum"]}
    local.difference_update(maximum_allowance)
    has_color_patch = any(index % width < width - 1 and
                          all(pixel in local for pixel in (index + 1, index + width, index + width + 1))
                          for index in local)
    count = len(local)
    within_budget = count / len(distances) <= policy["maxDifferentFraction"]
    result["localizedColorDifference"] = {"pixels": count, "hasTwoByTwoPatch": has_color_patch,
                                          "withinPixelBudget": within_budget}
    if within_budget and not has_color_patch:
        result["passed"] = True
        result["exceeded"] = {}
    return result


def collision_hand_mask(shown, hidden, threshold):
    width, height, colours = shown
    if (width, height) != (640, 360) or hidden[:2] != shown[:2]:
        raise ValueError("The Collision Advanced hand measurement needs its fixed 640×360 view")
    left, top, right, bottom = VFX_COLLISION_HAND_ROI
    pixels = set()
    # The authored hand is pale and above the sand heap. Ignore yellow particles and the shadow.
    for y in range(top, bottom):
        for x in range(left, right):
            offset = (y * width + x) * 3
            rgb = colours[offset:offset + 3]
            background = hidden[2][offset:offset + 3]
            if (min(rgb) >= 120 and max(rgb) - min(rgb) <= 25 and
                    max(abs(a - b) for a, b in zip(rgb, background, strict=True)) > threshold):
                pixels.add((x, y))
    return pixels


def compare_collision_hand_masks(reference, observed):
    missing = sum(not any((x + dx, y + dy) in observed for dx in (-1, 0, 1) for dy in (-1, 0, 1))
                  for x, y in reference - observed)
    return {"roi": list(VFX_COLLISION_HAND_ROI), "standardPixels": len(reference),
            "radialPixels": len(observed), "overlapPixels": len(reference & observed),
            "missingBeyondOnePixel": missing}


def collision_hand_coverage(standard, radial, threshold):
    masks = [collision_hand_mask(*(decode_png(path) for path in pair), threshold)
             for pair in (standard, radial)]
    return compare_collision_hand_masks(*masks)


def particle_showcase_presence(directory, policy):
    phases = ("baseline", "installed", *COMPARED_STEPS)
    threshold = policy["channelThreshold"]
    minimum = policy["minSubjectFraction"]
    repeat_limit = policy["maxDifferentFraction"]
    rows = {}
    for phase in phases:
        capture_report = json.loads((directory / f"{phase}.json").read_text(encoding="utf-8-sig"))
        scene, = capture_report["scenes"]
        shown = [directory / "captures" / phase / Path(path).name for path in scene["captures"]]
        if len(shown) != 12 or len(set(shown)) != 12:
            return {"outcome": "Unavailable", "reason": f"{phase}: expected 6 exhibits with two captures each",
                    "rows": list(rows.values())}
        clocks = {(entry["stage"], entry["file"]): entry for entry in scene["fixedTimeCaptures"]}
        for index, original in enumerate(shown):
            seconds = 1 + index % 2
            name = original.name
            row = rows.setdefault(name, {"key": original.stem, "seconds": seconds, "stages": {}})
            observation = row["stages"][phase] = {}
            try:
                names = [phase, phase + "-particles-hidden", phase + "-particles-restored"]
                clock_entries = [clocks[stage, name] for stage in names]
                if len({entry["camera"] for entry in clock_entries}) != 1:
                    raise ValueError("the particle visibility controls changed camera")
                for entry in clock_entries:
                    validate_capture_clock(entry, seconds, 2)
                paths = [directory / "captures" / stage / name for stage in names]
                image, hidden, restored = (decode_png(path) for path in paths)
                first = differing_fraction(image, hidden, threshold)
                returned = differing_fraction(restored, hidden, threshold)
                repeat = differing_fraction(image, restored, threshold)
                observation.update(shownContribution=first, restoredContribution=returned,
                                   restoredDifference=repeat, sha256=[sha(path) for path in paths])
                if repeat > repeat_limit:
                    observation.update(outcome="Unavailable", reason="particle visibility could not be restored consistently")
                elif min(first, returned) < minimum:
                    standard = row["stages"].get("installed", {}).get("outcome")
                    observation.update(outcome="Failed" if phase in OMNI_STEPS and standard == "Passed" else "Unavailable",
                                       reason="particle drawing did not contribute enough pixels")
                else:
                    observation["outcome"] = "Passed"
            except (OSError, KeyError, ValueError) as error:
                observation.update(outcome="Unavailable", reason=str(error))
    if len(rows) != 12:
        return {"outcome": "Unavailable", "reason": "The particle showcase capture keys changed between stages",
                "rows": list(rows.values())}
    outcomes = {stage["outcome"] for row in rows.values() for stage in row["stages"].values()}
    return {"outcome": "Failed" if "Failed" in outcomes else "Unavailable" if "Unavailable" in outcomes else "Passed",
            "rows": list(rows.values())}


def inspect_vfx_target(directory, scene, target, frames, policy, *, write_review=False,
                       sample=None, compared_steps=COMPARED_STEPS):
    sample = sample or directory.name
    result = inspect(directory, sample, policy, scene_paths={scene}, require_all_clocks=True,
                     vfx_frames=frames, write_review=write_review, compared_steps=compared_steps)
    presence = subject_presence(directory, sample, policy, ("vfxParticles", scene, "vfx", "VFX particles"),
                                vfx_target=target, vfx_frames=frames,
                                steps=("baseline", "installed", *compared_steps))
    result["vfxParticles"] = presence
    if presence["outcome"] != "Passed":
        if result["outcome"] != "Failed":
            result["outcome"] = presence["outcome"]
        result["reason"] += f". Selected VFX presence is {presence['outcome']}"
    if target is not None and compared_steps:
        assess_vfx_subjects(Path(directory), result, policy, sample)
    return result


def assess_vfx_subjects(directory, result, policy, sample):
    threshold = policy["channelThreshold"]
    limit = policy["maxDifferentFraction"]
    presence = {entry["phase"]: entry for entry in result["vfxParticles"]["rows"]}
    for row in result["rows"]:
        if not row.get("steps"):
            continue
        key = row["key"]
        scene = row["scene"]
        name = key + ".png"
        reference = presence["installed"]
        standard_valid = reference["outcome"] == "Passed" and presence["baseline"]["outcome"] == "Passed"
        for step, score in row["steps"].items():
            if step not in OMNI_STEPS:
                continue
            score["rawImageOutcome"] = score["outcome"]
            drawing = presence[step]
            if not standard_valid or drawing["outcome"] != "Passed":
                score["outcome"] = drawing["outcome"] if standard_valid else "Unavailable"
                score["reason"] = drawing.get("reason") if standard_valid else "Standard VFX drawing is unverified"
                continue
            if "different" not in score:
                continue
            try:
                images = [decode_png(directory / "captures" / phase / name)
                          for phase in ("installed", step, "installed-vfx-hidden", step + "-vfx-hidden")]
                geometry, corrected = vfx_subject_boundaries(*images, threshold)
            except (ImportError, OSError, ValueError) as error:
                score.update(outcome="Unavailable", reason=f"Cannot measure the VFX subject boundary: {error}")
                continue
            standard, observed = images[:2]
            geometry["differentFraction"] = (geometry["missingBeyondOnePixel"] + geometry["addedBeyondOnePixel"]) / math.prod(standard[:2])
            score["vfxSubjectGeometry"] = geometry
            if geometry["differentFraction"] > limit:
                score.update(outcome="Failed", reason="VFX subject shape differs beyond the one-pixel boundary")
                continue
            if score["outcome"] == "Passed":
                continue
            scored = differing_fraction(standard, corrected, threshold)
            score["scoredDifferent"] = scored
            color_passed = scored <= limit
            if "perceptualLimits" in policy:
                allowed = approved_perceptual_pixels(policy, sample, scene, key, standard, corrected)
                perceptual = vfx_perceptual_comparison(standard, corrected, policy, maximum_allowance=allowed)
                perceptual["rawValues"] = score["perceptual"]["values"]
                score["perceptual"] = perceptual
                color_passed = color_passed and perceptual["passed"]
            if color_passed:
                score.update(outcome="Passed", reason="The silhouette and localized color difference are within limits")
        outcomes = {score["outcome"] for score in row["steps"].values()}
        row["outcome"] = next((state for state in ("Failed", "Unavailable") if state in outcomes), "Passed")
    counts = Counter(row["outcome"] for row in result["rows"])
    result["counts"] = dict(counts)
    if counts["Failed"]:
        result.update(outcome="Failed", reason=f"{counts['Failed']} focused VFX capture(s) failed the visibility, silhouette or color check")
    elif counts["Unavailable"] or not counts["Passed"]:
        result.update(outcome="Unavailable", reason="Focused VFX playback or drawing could not be verified")
    else:
        result.update(outcome="Passed", reason=f"{counts['Passed']} focused VFX capture(s) match Standard")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("results", type=Path, help="samples-*/results folder, or one sample folder")
    parser.add_argument("--policy", type=Path, default=POLICY)
    parser.add_argument("--write", action="store_true", help="write visual-parity.json into each sample folder")
    parser.add_argument("--require-all-clocks", action="store_true", help="require time records for all captured scenes")
    parser.add_argument("--vfx-scene", help="score a focused VFX capture in one sample results folder")
    parser.add_argument("--vfx-target", help="the graph component GlobalObjectId from the capture receipt")
    parser.add_argument("--vfx-frames", type=int, default=60, help="number of authored simulation frames at 60 Hz")
    parser.add_argument("--vfx-reviewed-images", action="store_true", help="rescore the pinned VFX review pairs in the review directory")
    args = parser.parse_args()
    policy = load_policy(args.policy)
    if args.vfx_reviewed_images:
        from accept import score_vfx_review_images

        result = score_vfx_review_images(args.results, policy)
        if args.write:
            (args.results / "vfx-mechanical-review.json").write_text(json.dumps(result, ensure_ascii=False, indent=2), encoding="utf-8")
        print(json.dumps({key: value for key, value in result.items() if key != "rows"}, ensure_ascii=False, indent=2))
        return 1 if result["reviewedCounts"].get("Failed") else 2 if result["reviewedCounts"].get("Unavailable") else 0
    if args.vfx_scene or args.vfx_target or args.vfx_frames != 60:
        if not (args.vfx_scene and args.vfx_target and args.vfx_frames > 0 and (args.results / "installed.json").is_file()):
            parser.error("focused VFX scoring requires a sample folder, --vfx-scene, --vfx-target and positive --vfx-frames")
        result = inspect_vfx_target(args.results, args.vfx_scene, args.vfx_target, args.vfx_frames,
                                    policy, write_review=args.write)
        payload = json.dumps(result, ensure_ascii=False, indent=2)
        if args.write:
            (args.results / "vfx-target-parity.json").write_text(payload, encoding="utf-8")
        print(payload)
        return {"Passed": 0, "Failed": 1, "Unavailable": 2}[result["outcome"]]
    folders = [args.results] if (args.results / "installed.json").is_file() else sorted(
        path for path in args.results.iterdir() if (path / "installed.json").is_file())
    summary = {}
    for folder in folders:
        previous = folder / "visual-parity.json"
        saved = json.loads(previous.read_text(encoding="utf-8-sig")) if previous.is_file() else {}
        require_all_clocks = args.require_all_clocks or saved.get("fixedClockCoverage") == "all"
        check = write_report if args.write else inspect
        result = check(folder, folder.name, policy, require_all_clocks=require_all_clocks)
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
