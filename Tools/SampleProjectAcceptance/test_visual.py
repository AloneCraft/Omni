"""Control tests for the Standard-parity visual gate (no Unity)."""
import hashlib
import json
from pathlib import Path
import struct
import tempfile
import unittest
import zlib

from PIL import Image, ImageChops, ImageDraw

import accept
import image_report
import sample_visual as visual
import verdict

W, H = 40, 25  # 1000 pixels: 0.1% is exactly one pixel


def encode(path, pixels, filters=(0,), *, size=(W, H)):
    """Write an RGB PNG, cycling through the given row filters so the decoder sees each type."""
    width, height = size
    stride, raw, previous = width * 3, bytearray(), bytes(width * 3)
    for y in range(height):
        line = pixels[y * stride:(y + 1) * stride]
        kind = filters[y % len(filters)]
        out = bytearray()
        for i in range(stride):
            a = line[i - 3] if i >= 3 else 0
            b = previous[i]
            c = previous[i - 3] if i >= 3 else 0
            p = a + b - c
            pa, pb, pc = abs(p - a), abs(p - b), abs(p - c)
            predictor = (0, a, b, (a + b) >> 1, a if pa <= pb and pa <= pc else b if pb <= pc else c)[kind]
            out.append((line[i] - predictor) & 255)
        raw += bytes([kind]) + out
        previous = line

    def chunk(kind, body):
        return struct.pack(">I", len(body)) + kind + body + struct.pack(">I", zlib.crc32(kind + body))
    path.parent.mkdir(parents=True, exist_ok=True)
    path.write_bytes(b"\x89PNG\r\n\x1a\n" + chunk(b"IHDR", struct.pack(">IIBBBBB", width, height, 8, 2, 0, 0, 0))
                     + chunk(b"IDAT", zlib.compress(bytes(raw))) + chunk(b"IEND", b""))


def scene_image(changed=0, uniform=False, colour=(200, 40, 40)):
    """Grey background with a coloured block (the subject); `changed` pixels are flipped to white."""
    pixels = bytearray(bytes((90, 90, 90)) * (W * H))
    if not uniform:
        for y in range(5, 20):
            for x in range(10, 30):
                pixels[(y * W + x) * 3:(y * W + x) * 3 + 3] = bytes(colour)
    for index in range(changed):
        pixels[index * 3:index * 3 + 3] = b"\xff\xff\xff"
    return bytes(pixels)


class Sample:
    def __init__(self, root):
        self.root = Path(root)

    def write(self, images, scenes=("Assets/A.unity",), uncaptured=()):
        """images: {step: {key: pixels or None}}; None leaves the file out but keeps the receipt entry."""
        for step, captures in images.items():
            rows = []
            for scene in scenes:
                keys = [key for key in captures if key.startswith(Path(scene).stem)]
                rows.append({"path": scene, "captures": [str(self.root / "elsewhere" / (k + ".png")) for k in keys]})
                for key in keys:
                    if captures[key] is not None:
                        encode(self.root / "captures" / step / (key + ".png"), captures[key])
            rows += [{"path": scene, "captures": []} for scene in uncaptured]
            (self.root / (step + ".json")).write_text(json.dumps({"scenes": rows}), encoding="utf-8")


POLICY = {"channelThreshold": 16, "maxDifferentFraction": 0.001, "minSubjectFraction": 0.01,
          "agreements": [], "sha256": "test"}
STEPS = ("baseline", "installed", "convert", "repeat", "restore", "reenter")


class ParityTests(unittest.TestCase):
    def setUp(self):
        self.folder = tempfile.TemporaryDirectory()
        self.sample = Sample(self.folder.name)

    def tearDown(self):
        self.folder.cleanup()

    def judge(self, overrides=None, policy=POLICY, **kwargs):
        images = {step: {"A-0": scene_image()} for step in STEPS}
        for step, value in (overrides or {}).items():
            images[step] = value
        self.sample.write(images, **kwargs)
        return visual.inspect(self.sample.root, "s", policy)

    def test_particle_showcase_requires_visible_particles_and_matching_clock(self):
        keys = [f"A-{slot}-showcase-{slot // 2:02}" for slot in range(12)]
        normal, hidden = scene_image(), scene_image(uniform=True)
        self.sample.write({step: dict.fromkeys(keys, normal) for step in STEPS})
        for step in STEPS:
            report_path = self.sample.root / f"{step}.json"
            report = json.loads(report_path.read_text(encoding="utf-8"))
            clocks = report["scenes"][0]["fixedTimeCaptures"] = []
            for index, key in enumerate(keys):
                seconds = 1 + index % 2
                for suffix, pixels in (("", normal), ("-particles-hidden", hidden), ("-particles-restored", normal)):
                    stage = step + suffix
                    clocks.append({"stage": stage, "file": key + ".png", "camera": "GameCamera",
                                   "seconds": seconds, "previousSeconds": seconds - 1 / 60, "deltaSeconds": 1 / 60,
                                   "beforeShadows": 2, "afterShadows": 2})
                    if suffix:
                        encode(self.sample.root / "captures" / stage / (key + ".png"), pixels)
            report_path.write_text(json.dumps(report), encoding="utf-8")
        self.assertEqual(visual.particle_showcase_presence(self.sample.root, POLICY)["outcome"], "Passed")
        for phase in ("convert", "convert-particles-restored"):
            encode(self.sample.root / "captures" / phase / (keys[0] + ".png"), hidden)
        self.assertEqual(visual.particle_showcase_presence(self.sample.root, POLICY)["outcome"], "Failed")
        for phase in ("installed", "installed-particles-restored"):
            encode(self.sample.root / "captures" / phase / (keys[0] + ".png"), hidden)
        self.assertEqual(visual.particle_showcase_presence(self.sample.root, POLICY)["outcome"], "Unavailable")

    def test_vfx_boundary_tolerates_one_pixel_but_preserves_missing_geometry_and_color(self):
        hidden = Image.new("RGB", (W, H), (40, 40, 40))
        standard = hidden.copy()
        draw = ImageDraw.Draw(standard)
        draw.rectangle((7, 6, 20, 17), fill=(180, 180, 180))
        draw.rectangle((27, 6, 30, 10), fill=(200, 200, 200))

        def assess(observed):
            def pixels(image):
                return (*image.size, image.tobytes())
            return visual.vfx_subject_boundaries(pixels(standard), pixels(observed), pixels(hidden), pixels(hidden), 16)

        moved = ImageChops.offset(standard, 1, 0)
        shape, corrected = assess(moved)
        self.assertGreater(shape["onePixelBoundaryPixels"], 0)
        self.assertEqual(shape["missingBeyondOnePixel"] + shape["addedBeyondOnePixel"], 0)
        self.assertEqual(corrected[2], standard.tobytes())

        missing = standard.copy()
        ImageDraw.Draw(missing).rectangle((27, 6, 30, 10), fill=(40, 40, 40))
        shape, _ = assess(missing)
        self.assertEqual(shape["missingBeyondOnePixel"], 20)
        changed_color = standard.copy()
        ImageDraw.Draw(changed_color).rectangle((10, 10, 16, 14), fill=(190, 80, 90))
        shape, corrected = assess(changed_color)
        self.assertEqual(shape["onePixelBoundaryPixels"], 0)
        self.assertEqual(corrected[2], changed_color.tobytes())

    def test_vfx_color_outliers_can_be_sparse_but_cannot_form_a_patch(self):
        policy = {**POLICY, "maxDifferentFraction": 0.01,
                  "perceptualLimits": {"fractionAtLeast1": 0.1, "fractionAtLeast2": 0.1,
                                       "fractionAtLeast5": 0.1, "mean": 1, "maximum": 13}}
        standard = Image.new("RGB", (W, H), (90, 90, 90))
        observed = standard.copy()
        observed.putpixel((12, 9), (230, 110, 30))
        reference = (*standard.size, standard.tobytes())
        sparse = visual.vfx_perceptual_comparison(reference, (*observed.size, observed.tobytes()), policy)
        self.assertTrue(sparse["passed"])
        self.assertEqual(sparse["localizedColorDifference"]["pixels"], 1)
        ImageDraw.Draw(observed).rectangle((12, 9, 13, 10), fill=(230, 110, 30))
        patch = visual.vfx_perceptual_comparison(reference, (*observed.size, observed.tobytes()), policy)
        self.assertFalse(patch["passed"])
        self.assertTrue(patch["localizedColorDifference"]["hasTwoByTwoPatch"])

    def test_perceptual_limit_is_inclusive_and_writes_review_for_overage(self):
        policy = visual.load_policy()
        policy["maxDifferentFraction"] = 0.002
        policy["perceptualLimits"] = {"fractionAtLeast1": 0.001, "fractionAtLeast2": 0.001,
                                      "fractionAtLeast5": 0.001, "mean": 1.0, "maximum": 100.0}
        for changed, expected in ((1, "Passed"), (2, "Failed")):
            self.judge({"convert": {"A-0": scene_image(changed=changed)}}, policy)
            report = visual.write_report(self.sample.root, "s", policy)
            step = report["rows"][0]["steps"]["convert"]
            self.assertEqual(step["outcome"], expected)
            self.assertLessEqual(step["different"], policy["maxDifferentFraction"])
            self.assertEqual(step["perceptual"]["values"]["fractionAtLeast5"], changed / (W * H))
            if changed == 2:
                path = self.sample.root / step["comparisonImage"]
                self.assertTrue(path.name.endswith("-不合格.webp"))
                with Image.open(path) as animation:
                    self.assertEqual(animation.n_frames, 6)
                    self.assertEqual(animation.info["loop"], 0)
                    animation.seek(5)
                    self.assertEqual(animation.convert("RGB").getpixel((0, 0)), (255, 127, 127))

    def test_rgb_parity_fails_even_when_perceptual_comparison_passes(self):
        policy = visual.load_policy()
        changed = bytes((110, 110, 110)) * 2 + scene_image()[6:]
        report = self.judge({"convert": {"A-0": changed}, "restore": {"A-0": changed}}, policy)
        steps = report["rows"][0]["steps"]
        self.assertGreater(steps["convert"]["different"], policy["maxDifferentFraction"])
        self.assertTrue(steps["convert"]["perceptual"]["passed"])
        self.assertEqual(steps["convert"]["outcome"], "Failed")
        self.assertEqual(steps["restore"]["outcome"], "Failed")

    def test_reviewed_maximum_exempts_only_matching_pixels_in_the_reviewed_capture(self):
        policy = visual.load_policy()
        policy["maxDifferentFraction"] = 0.002
        policy["perceptualMaximumAllowances"] = [{
            "samples": ["s"],
            "resolution": [W, H],
            "agreedBy": "reviewer",
            "agreedAt": "2026-12-09",
            "reason": "Reviewed boundary coverage",
            "evidence": "comparison.png",
            "captures": [{
                "scene": "Assets/A.unity",
                "capture": "A-0",
                "pixels": [{"xy": [0, 0], "standardRgb": [90, 90, 90], "logRgb": [255, 255, 255]}],
            }],
        }]
        policy_path = self.sample.root / "policy.json"
        policy_path.write_text(json.dumps(policy), encoding="utf-8")
        policy = visual.load_policy(policy_path)
        expected = scene_image(changed=1)
        report = self.judge({"convert": {"A-0": expected}}, policy)
        conversion = report["rows"][0]["steps"]["convert"]
        self.assertEqual(conversion["outcome"], "Passed")
        self.assertEqual(conversion["different"], 1 / (W * H))
        color = conversion["perceptual"]
        self.assertEqual(color["maximumAllowance"]["appliedPixels"], [[0, 0]])
        self.assertGreater(color["maximumAllowance"]["rawMaximum"], policy["perceptualLimits"]["maximum"])
        self.assertEqual(color["values"]["maximum"], 0)
        self.assertGreater(color["values"]["mean"], 0)
        self.assertEqual(color["counts"]["fractionAtLeast5"], 1)
        self.assertEqual(visual.inspect(self.sample.root, "other", policy)["outcome"], "Failed")
        for changed in (bytes((254, 255, 255)) + expected[3:], scene_image(changed=2)):
            self.assertEqual(self.judge({"convert": {"A-0": changed}}, policy)["outcome"], "Failed")

    def test_reviewed_pixel_may_list_several_colours_but_not_the_same_pair_twice(self):
        policy = json.loads(visual.POLICY.read_text(encoding="utf-8-sig"))
        approval = policy["perceptualMaximumAllowances"][0]
        pixels = approval["captures"][0]["pixels"]
        path = self.sample.root / "policy.json"

        def load():
            path.write_text(json.dumps(policy), encoding="utf-8")
            return visual.load_policy(path)

        pixels.append({**pixels[0], "logRgb": [1, 2, 3]})
        load()
        pixels.append(dict(pixels[0]))
        with self.assertRaisesRegex(ValueError, "Duplicate perceptual maximum allowance pixel"):
            load()
        pixels.pop()
        policy["perceptualMaximumAllowances"].append(
            {**approval, "editorEnvironment": {"unity": "6000.7.1f1", "urp": "17.7.0"}})
        load()
        policy["perceptualMaximumAllowances"].append(approval)
        with self.assertRaisesRegex(ValueError, "Duplicate perceptual maximum allowance capture"):
            load()

    def test_lit_177_requires_matching_editor_receipts_and_exact_colors(self):
        policy = visual.load_policy()
        scene = "Assets/Samples/Universal RP/17.7.0/URP Package Samples/Shaders/Lit/Lit.unity"
        key = "9acd9e0559b154c41b9864a33e171300-0"
        index = 357 * 640 + 33
        a = bytearray(640 * 360 * 3)
        b = a.copy()
        a[index * 3:index * 3 + 3] = bytes((170, 84, 20))
        b[index * 3:index * 3 + 3] = bytes((202, 207, 214))

        def receipt(phase, unity="6000.7.0f1", urp="17.7.0"):
            (self.sample.root / (phase + ".json")).write_text(
                json.dumps(dict(step=phase, unity=unity, urp=urp)), encoding="utf-8")

        def approved(sample="convdecal", phase="convert"):
            return visual.approved_perceptual_pixels(policy, sample, scene, key, (640, 360, a), (640, 360, b),
                                                      directory=self.sample.root, step=phase)

        receipt("convert")
        self.assertFalse(approved())
        receipt("installed", unity="6000.6.12f1")
        self.assertFalse(approved())
        receipt("installed")
        self.assertEqual(approved(), [index])
        self.assertFalse(approved("convssao"))
        self.assertFalse(approved(phase="player"))
        receipt("convert", urp="17.6.0")
        self.assertFalse(approved())
        receipt("convert")
        b[index * 3] += 1
        self.assertFalse(approved())
        b[index * 3] -= 1
        a[index * 3] += 1
        self.assertFalse(approved())

    def test_terminal_allowance_requires_pc_high_main_camera_in_both_receipts(self):
        policy = visual.load_policy()
        scene = "Assets/Scenes/Terminal/TerminalScene.unity"
        key = "4496a3dbb8d263043a4460bac5382ac5-1"
        index = 203 * 640 + 271
        a = bytearray(640 * 360 * 3)
        b = a.copy()
        a[index * 3:index * 3 + 3] = bytes((99, 97, 98))
        b[index * 3:index * 3 + 3] = bytes((139, 139, 138))

        def receipt(phase, pipeline="Assets/Settings/PC/PC_High.asset", camera="MainCamera"):
            frame = dict(stage=phase, camera=camera, file=key + ".png")
            row = dict(path=scene, scenePipeline=pipeline, fixedTimeCaptures=[frame])
            record = dict(step=phase, unity="6000.6.12f1", urp="17.6.0", scenes=[row])
            (self.sample.root / (phase + ".json")).write_text(json.dumps(record), encoding="utf-8")

        def approved():
            return visual.approved_perceptual_pixels(policy, "Universal3Dsample", scene, key,
                (640, 360, a), (640, 360, b), directory=self.sample.root, step="repeat")

        receipt("installed")
        receipt("repeat")
        self.assertEqual(approved(), [index])
        for phase in ("installed", "repeat"):
            receipt(phase, pipeline="Assets/Settings/Mobile/Mobile_High.asset")
            self.assertFalse(approved())
            receipt(phase, camera="ScreenCamera")
            self.assertFalse(approved())
            receipt(phase)
        b[index * 3 + 2] += 1
        self.assertFalse(approved())

    def test_reviewed_agora_hair_pixel_is_scoped_to_the_approved_capture(self):
        policy = visual.load_policy()
        scene = ("Assets/Samples/Universal Render Pipeline/17.6.0/"
                 "Renderer Shader User Value Samples/Scenes/Agora.unity")
        capture = "4760627bc6393c1438677399c6690f99-0"
        width, height = 640, 360
        pixel = 230 * width + 162
        standard = bytearray(width * height * 3)
        observed = standard.copy()
        standard[pixel * 3:pixel * 3 + 6] = bytes((113, 111, 109)) * 2
        observed[pixel * 3:pixel * 3 + 6] = bytes((65, 64, 63)) * 2

        def approved(sample, scene_path, key):
            return visual.approved_perceptual_pixels(
                policy, sample, scene_path, key, (width, height, standard), (width, height, observed))

        self.assertEqual(approved("rsuv", scene, capture), [pixel])
        self.assertFalse(approved("urp", scene, capture))
        self.assertFalse(approved("rsuv", scene.replace("Agora", "LookDev"), capture))
        self.assertFalse(approved("rsuv", scene, capture[:-1] + "1"))
        observed[pixel * 3] = 66
        self.assertFalse(approved("rsuv", scene, capture))

    def test_reviewed_rgb_pair_loses_the_maximum_allowance_if_another_pixel_changes(self):
        policy = visual.load_policy()
        standard, observed = scene_image(), scene_image(changed=1)
        policy["perceptualMaximumAllowances"] = [{
            "samples": ["s"],
            "resolution": [W, H],
            "agreedBy": "reviewer",
            "agreedAt": "2026-12-12",
            "reason": "Reviewed the exact image pair",
            "evidence": "review.json",
            "captures": [{
                "scene": "Assets/A.unity",
                "capture": "A-0",
                "rgbSha256": [hashlib.sha256(image).hexdigest() for image in (standard, observed)],
            }],
        }]
        policy_path = self.sample.root / "policy.json"
        policy_path.write_text(json.dumps(policy), encoding="utf-8")
        policy = visual.load_policy(policy_path)

        report = self.judge({"reenter": {"A-0": observed}}, policy)
        self.assertEqual(report["outcome"], "Passed")
        result = report["rows"][0]["steps"]["reenter"]["perceptual"]
        self.assertEqual(result["maximumAllowance"]["appliedPixels"], [[0, 0]])
        changed = observed[:3] + bytes([observed[3] + 1]) + observed[4:]
        report = self.judge({"reenter": {"A-0": changed}}, policy)
        step = report["rows"][0]["steps"]["reenter"]
        self.assertLessEqual(step["different"], policy["maxDifferentFraction"])
        self.assertEqual(step["outcome"], "Failed")

    def test_approved_fog_horizon_counts_only_the_reviewed_line_and_delta(self):
        width, height = 640, 360
        standard = (width, height, bytes(width * height * 3))
        policy = visual.load_policy()
        allowance = policy["urpFogHorizonAllowance"]
        row = allowance["row"]
        pixels = bytearray(standard[2])
        start = row * width * 3
        count = allowance["maxPixels"]
        maximum = allowance["maxChannelDelta"]
        pixels[start:start + count * 3:3] = bytes([maximum]) * count
        pixels[0] = maximum  # One changed pixel outside the approved line stays in the score.

        def compare(sample="urpfog", scene=visual.URP_FOG_SAMPLE_SCENE, step="convert"):
            rendered = (width, height, bytes(pixels))
            fraction = visual.differing_fraction(standard, rendered, policy["channelThreshold"])
            return visual.urp_fog_horizon_comparison(policy, sample, scene, step, standard, rendered, fraction)

        self.assertEqual(compare()["scoredDifferent"], 1 / (width * height))
        self.assertEqual(compare(step="restore"), {})
        self.assertEqual(compare(scene="Assets/URPFog/Scenes/TransparentScene.unity"), {})
        self.assertEqual(compare(sample="grass"), {})
        pixels[start] = maximum + 1
        self.assertFalse(compare()["urpFogHorizon"]["withinAllowance"])
        pixels[start] = maximum
        pixels[start + count * 3] = maximum
        self.assertFalse(compare()["urpFogHorizon"]["withinAllowance"])

    def test_approved_horizon_is_used_by_both_active_gates(self):
        size = (640, 360)
        width, height = size
        policy = visual.load_policy()
        allowance = policy["urpFogHorizonAllowance"]
        start = allowance["row"] * width * 3
        end = start + allowance["maxPixels"] * 3
        reference = bytes((92, 92, 92)) * (width * height // 2) + bytes((10, 110, 190)) * (width * height // 2)
        edge_colour = bytes((115, 69, 115))
        rendered = reference[:start] + edge_colour * allowance["maxPixels"] + reference[end:]
        key = "SampleScene-0"
        for step in STEPS:
            capture = self.sample.root / "captures" / step / (key + ".png")
            encode(capture, rendered if step == "convert" else reference, size=size)
            receipt = {"scenes": [{"path": visual.URP_FOG_SAMPLE_SCENE, "captures": [str(capture)]}]}
            (self.sample.root / (step + ".json")).write_text(json.dumps(receipt), encoding="utf-8")
        outcome = visual.inspect(self.sample.root, "urpfog", policy)["rows"][0]["steps"]["convert"]
        self.assertEqual(outcome["outcome"], "Passed")
        self.assertGreater(outcome["different"], policy["maxDifferentFraction"])
        self.assertGreater(outcome["perceptual"]["rawValues"]["maximum"], policy["perceptualLimits"]["maximum"])
        self.assertEqual(outcome["perceptual"]["values"]["maximum"], 0)

        capture = self.sample.root / "captures" / "convert" / (key + ".png")
        encode(capture, edge_colour + rendered[3:], size=size)
        outcome = visual.inspect(self.sample.root, "urpfog", policy)["rows"][0]["steps"]["convert"]
        self.assertEqual(outcome["outcome"], "Failed")
        self.assertTrue(outcome["urpFogHorizon"]["withinAllowance"])
        self.assertEqual(outcome["scoredDifferent"], 1 / (width * height))
        self.assertGreater(outcome["perceptual"]["values"]["maximum"], policy["perceptualLimits"]["maximum"])

    def test_distort_tunnel_requires_visible_trails_and_zero_restore_difference(self):
        scene = visual.DISTORT_TUNNEL_SCENE
        keys = [f"DistortTunnel-{index}" for index in range(4)]
        normal = scene_image()
        near = scene_image(changed=3)
        hidden = scene_image(uniform=True)
        self.sample.write({step: dict.fromkeys(keys[:2], normal) for step in STEPS}, scenes=(scene,))
        self.assertEqual(visual.inspect(self.sample.root, "urp", POLICY)["outcome"], "Unavailable")

        for step in STEPS:
            for key in keys:
                encode(self.sample.root / "captures" / (step + "-trails-off") / (key + ".png"), hidden)
        self.assertEqual(visual.inspect(self.sample.root, "urp", POLICY)["outcome"], "Unavailable")

        self.sample.write({step: dict.fromkeys(keys, normal) for step in STEPS}, scenes=(scene,))
        self.assertEqual(visual.inspect(self.sample.root, "urp", POLICY)["outcome"], "Unavailable")
        frames = dict(zip(keys, (normal, normal, near, near)))
        self.sample.write({step: frames for step in STEPS}, scenes=(scene,))
        self.assertEqual(visual.inspect(self.sample.root, "urp", POLICY)["outcome"], "Passed")

        self.sample.write({"restore": {**frames, keys[2]: scene_image(changed=4)}}, scenes=(scene,))
        row = next(row for row in visual.inspect(self.sample.root, "urp", POLICY)["rows"] if row["key"] == keys[2])
        self.assertEqual(row["steps"]["restore"]["outcome"], "Failed")
        self.assertEqual(row["steps"]["restore"]["different"], 0.001)

    def test_volumetric_fog_requires_on_off_and_restored_evidence_in_both_projections(self):
        for projection in ("Perspective", "Orthographic"):
            with self.subTest(projection=projection):
                scene = f"Assets/VolumetricTests/Scenes/VolumetricFog_{projection}.unity"
                key = f"VolumetricFog_{projection}-0"
                shown, hidden = scene_image(), scene_image(uniform=True)
                self.sample.write({step: {key: shown} for step in STEPS}, scenes=(scene,))
                def inspect():
                    return visual.inspect(self.sample.root, "volumetric", POLICY)["outcome"]
                self.assertEqual(inspect(), "Unavailable")
                captures = self.sample.root / "captures"
                for step in STEPS:
                    encode(captures / (step + "-volumetric-fog-off") / (key + ".png"), hidden)
                    encode(captures / (step + "-volumetric-fog-restored") / (key + ".png"), shown)
                self.assertEqual(inspect(), "Passed")
                encode(captures / "convert-volumetric-fog-off" / (key + ".png"), shown)
                self.assertEqual(inspect(), "Failed")
                encode(captures / "convert-volumetric-fog-off" / (key + ".png"), hidden)
                encode(captures / "reenter-volumetric-fog-restored" / (key + ".png"), hidden)
                self.assertEqual(inspect(), "Failed")

    def test_keep_frame_requires_visible_and_repeatable_history_in_every_stage(self):
        scene = "Assets/Samples/Universal RP/17.6.0/URP Package Samples/RendererFeatures/KeepFrame/KeepFrame.unity"
        name = "KeepFrame-0.png"
        shown, hidden = scene_image(), scene_image(uniform=True)
        self.sample.write({step: {Path(name).stem: shown} for step in STEPS}, scenes=(scene,))
        root = self.sample.root / "captures"

        def outcome():
            return visual.inspect(self.sample.root, "urp", POLICY)["outcome"]

        self.assertEqual(outcome(), "Unavailable")
        for step in STEPS:
            encode(root / (step + "-history-off") / name, hidden)
            encode(root / (step + "-history-repeat") / name, shown)
        self.assertEqual(outcome(), "Passed")
        repeat = root / "repeat-history-repeat" / name
        encode(repeat, scene_image(changed=2))
        self.assertEqual(outcome(), "Failed")
        encode(repeat, shown)
        (root / "restore-history-off" / name).unlink()
        self.assertEqual(outcome(), "Failed")

    def test_trail_effect_requires_matching_history_map_even_when_the_screen_matches(self):
        scene = "Assets/Samples/Universal RP/17.6.0/URP Package Samples/RendererFeatures/TrailEffect/TrailEffect.unity"
        name = "TrailEffect-0.png"
        shown, hidden = scene_image(), scene_image(uniform=True)
        self.sample.write({step: {Path(name).stem: shown} for step in STEPS}, scenes=(scene,))
        root = self.sample.root / "captures"
        for step in STEPS:
            for suffix, pixels in (("history-off", hidden), ("history-repeat", shown), ("history-map", shown),
                                   ("history-map-off", hidden), ("history-map-repeat", shown)):
                encode(root / f"{step}-{suffix}" / name, pixels)

        def outcome():
            return visual.inspect(self.sample.root, "urp", POLICY)["outcome"]

        self.assertEqual(outcome(), "Passed")
        for suffix in ("history-map", "history-map-repeat"):
            encode(root / f"convert-{suffix}" / name, scene_image(colour=(40, 40, 200)))
        self.assertEqual(outcome(), "Failed")

    def test_release_rechecks_raw_history_even_when_the_saved_verdict_says_passed(self):
        scene = "Assets/Samples/Universal RP/17.6.0/URP Package Samples/RendererFeatures/KeepFrame/KeepFrame.unity"
        run = self.sample.root
        proof = run / "results/urp"
        proof.mkdir(parents=True)
        sample = Sample(proof)
        shown, hidden = scene_image(), scene_image(uniform=True)
        sample.write({step: {"KeepFrame-0": shown} for step in STEPS}, scenes=(scene,))
        (proof / "visual-parity.json").write_text(json.dumps({"outcome": "Passed"}), encoding="utf-8")

        def problems():
            return verdict.editor_evidence_problems(run, run, ["urp"], {"urp": [scene]})[1]

        self.assertTrue(problems())
        for step in STEPS:
            encode(proof / "captures" / (step + "-history-off") / "KeepFrame-0.png", hidden)
            encode(proof / "captures" / (step + "-history-repeat") / "KeepFrame-0.png", shown)
        self.assertEqual(problems(), [])
        (proof / "captures/reenter-history-repeat/KeepFrame-0.png").unlink()
        self.assertTrue(problems())

    def test_formal_image_review_uses_failed_pairs_and_checks_capture_hash(self):
        report = self.judge({"convert": {"A-0": scene_image(changed=2)}})
        receipt = self.sample.root / "visual-parity.json"
        receipt.write_text(json.dumps(report), encoding="utf-8")
        for step in ("installed", "convert"):
            capture = self.sample.root / f"{step}.json"
            document = json.loads(capture.read_text(encoding="utf-8"))
            document["scenes"][0]["captureNotes"] = ["StandardRequest: Main Camera; shaderTimeSeconds=0.13"]
            capture.write_text(json.dumps(document), encoding="utf-8")
        target = self.sample.root / "review"
        result = image_report.generate_formal_review(receipt, POLICY, target)
        self.assertEqual(len(result["pairs"]), 1)
        entry = result["pairs"][0]
        self.assertEqual((entry["step"], entry["rawDifferentPixels"]), ("convert", 2))
        self.assertTrue(entry["image"].endswith("-不合格.webp"))
        self.assertIn("0.13秒", entry["image"])
        with Image.open(target / entry["image"]) as animation:
            self.assertEqual(animation.format, "WEBP")
            self.assertEqual(animation.n_frames, 6)
            self.assertGreater(animation.height, H)
            animation.seek(5)
            self.assertEqual(animation.convert("RGB").getpixel((0, 0)), (255, 127, 127))
        self.assertEqual(entry["differenceRegions"]["children"], [{"bounds": [0, 0, 20, 25], "differentPixels": 2}])
        comparison = (target / "review.md").read_text(encoding="utf-8")
        for label in ("初回対数化", "Main Camera", "0.13 秒", "2画素", entry["image"]):
            self.assertIn(label, comparison)

        capture = self.sample.root / "convert.json"
        document = json.loads(capture.read_text(encoding="utf-8"))
        document["scenes"][0]["captureNotes"] = ["StandardRequest: Main Camera; shaderTimeSeconds=0.41"]
        capture.write_text(json.dumps(document), encoding="utf-8")
        mismatched = image_report.generate_formal_review(receipt, POLICY, self.sample.root / "mismatched")
        self.assertIsNone(mismatched["pairs"][0]["image"])
        self.assertIn("shader times differ", mismatched["pairs"][0]["reason"])

        encode(self.sample.root / "captures/convert/A-0.png", scene_image(changed=3))
        target = self.sample.root / "tampered"
        result = image_report.generate_formal_review(receipt, POLICY, target)
        self.assertIsNone(result["pairs"][0]["image"])
        self.assertIn("fingerprint", result["pairs"][0]["reason"])

    def test_kage_ball_review_counts_ball_and_floor_separately_at_the_authored_view(self):
        root = self.sample.root
        scene, key = image_report.KAGE_BALL_SCENE, image_report.KAGE_BALL_CAPTURE
        reference = Image.new("RGB", (640, 360), (90, 90, 90))
        observed = reference.copy()
        for point, red in [((0, 0), 150), ((80, 252), 109), ((200, 300), 92), ((201, 300), 114)]:
            observed.putpixel(point, (red, 90, 90))
        hashes = {}
        for phase, image in (("installed", reference), ("convert", observed)):
            capture = root / "captures" / phase / f"{key}.png"
            encode(capture, image.tobytes(), size=image.size)
            hashes[phase] = visual.sha(capture)
            (root / f"{phase}.json").write_text(json.dumps({"scenes": [{
                "path": scene, "captures": [capture.name],
                "captureNotes": ["StandardRequest: Main Camera"],
            }]}), encoding="utf-8")
        receipt = root / "visual-parity.json"
        receipt.write_text(json.dumps({"outcome": "Passed", "policySha256": POLICY["sha256"], "rows": [{
            "scene": scene, "key": key, "outcome": "Passed", "standardSha256": hashes["installed"],
            "steps": {"convert": {"outcome": "Passed", "sha256": hashes["convert"], "different": 3 / (640 * 360)}},
        }]}), encoding="utf-8")

        target = root / "review"
        pair, = image_report.generate_formal_review(receipt, POLICY, target, include_all=True)["pairs"]
        self.assertEqual((pair["outcome"], pair["rawDifferentPixels"]), ("Passed", 3))
        detail = pair["kageBallDetail"]
        self.assertEqual(detail["bounds"], [29, 250, 452, 327])
        self.assertEqual([(row["differentPixels"], row["maximum"]) for row in detail["regions"]], [(1, 19), (1, 24)])
        with Image.open(target / detail["image"]) as animation:
            self.assertEqual((animation.format, animation.n_frames), ("WEBP", 3))
            animation.seek(1)
            self.assertEqual(animation.convert("RGB").getpixel((51, 2)), (109, 90, 90))
        self.assertIn(detail["image"], (target / "review.md").read_text(encoding="utf-8"))

        for phase in ("installed", "convert"):
            meta = root / f"{phase}.json"
            meta.write_text(meta.read_text(encoding="utf-8").replace("Main Camera", "Other Camera"), encoding="utf-8")
        pair, = image_report.generate_formal_review(receipt, POLICY, root / "other-camera", include_all=True)["pairs"]
        self.assertTrue(pair["image"])
        self.assertNotIn("kageBallDetail", pair)

    def test_release_rechecks_glitch_when_the_saved_verdict_says_passed(self):
        run = self.sample.root
        proof = run / "results/convdecal"
        proof.mkdir(parents=True)
        scene = visual.GLITCH_SCENE
        sample = Sample(proof)
        captures = {"GlitchEffect-0": scene_image(), "GlitchEffect-1": scene_image(colour=(40, 40, 200))}
        sample.write({step: captures for step in STEPS}, scenes=(scene,))
        (proof / "visual-parity.json").write_text(json.dumps({"outcome": "Passed"}), encoding="utf-8")
        for step in STEPS:
            for key in captures:
                encode(proof / "captures" / (step + "-glitch-off") / (key + ".png"), scene_image(uniform=True))
            self.write_glitch_clock(proof, step)

        def problems():
            return verdict.editor_evidence_problems(run, run, ["convdecal"], {"convdecal": [scene]})[1]

        self.assertEqual(problems(), [])
        encode(proof / "captures/reenter-glitch-off/GlitchEffect-1.png", captures["GlitchEffect-1"])
        self.assertTrue(problems())

    @staticmethod
    def write_glitch_clock(proof, step):
        path = proof / (step + ".json")
        data = json.loads(path.read_text(encoding="utf-8"))
        data["scenes"][0]["fixedTimeCaptures"] = [
            {"stage": stage, "file": f"GlitchEffect-{index}.png", "camera": "Main Camera",
             "seconds": time, "previousSeconds": time - 1 / 60, "deltaSeconds": 1 / 60,
             "beforeShadows": 2, "afterShadows": 2}
            for stage in (step, step + "-glitch-off") for index, time in enumerate((0.13, 0.41))
        ]
        path.write_text(json.dumps(data), encoding="utf-8")

    def test_glitch_wrong_time_or_missing_clock_pass_cannot_be_scored(self):
        root = self.sample.root
        captures = {"GlitchEffect-0": scene_image(), "GlitchEffect-1": scene_image(colour=(40, 40, 200))}
        self.sample.write({step: captures for step in STEPS}, scenes=(visual.GLITCH_SCENE,))
        for step in STEPS:
            for key in captures:
                encode(root / "captures" / (step + "-glitch-off") / (key + ".png"), scene_image(uniform=True))
            self.write_glitch_clock(root, step)
        policy = {**POLICY, "requireFixedClock": True}
        self.assertEqual(visual.inspect(root, "convdecal", policy)["outcome"], "Passed")
        path = root / "repeat.json"
        original = json.loads(path.read_text(encoding="utf-8"))
        for index, field, value in ((0, "seconds", 0.41), (2, "previousSeconds", 0.13), (3, "afterShadows", 0)):
            with self.subTest(field=field):
                receipt = json.loads(json.dumps(original))
                receipt["scenes"][0]["fixedTimeCaptures"][index][field] = value
                path.write_text(json.dumps(receipt), encoding="utf-8")
                result = visual.inspect(root, "convdecal", policy)
                self.assertEqual(result["outcome"], "Unavailable")
                self.assertTrue(any("clock" in row["reason"].lower() for row in result["rows"] if "reason" in row))

    def test_urp_177_effect_scenes_require_authored_clock_and_effect_controls(self):
        root = self.sample.root
        glitch = visual.GLITCH_SCENE.replace("/17.6.0/", "/17.7.0/")
        distort = visual.DISTORT_TUNNEL_SCENE.replace("/17.6.0/", "/17.7.0/")
        normal, near, off = scene_image(), scene_image(changed=3), scene_image(uniform=True)
        frames = {f"GlitchEffect-{index}": normal for index in range(2)}
        frames.update({f"DistortTunnel-{index}": image for index, image in enumerate((normal, normal, near, near))})
        self.sample.write({step: frames for step in STEPS}, scenes=(glitch, distort))
        for step in STEPS:
            self.write_glitch_clock(root, step)
            report_path = root / f"{step}.json"
            report = json.loads(report_path.read_text(encoding="utf-8"))
            report["scenes"][1]["fixedTimeCaptures"] = [
                {"stage": stage, "file": f"DistortTunnel-{index}.png", "camera": "Main Camera",
                 "seconds": time, "previousSeconds": time - 1 / 60, "deltaSeconds": 1 / 60,
                 "beforeShadows": 2, "afterShadows": 2}
                for stage in (step, step + "-trails-off") for index, time in enumerate((1, 2, 1, 2))
            ]
            report_path.write_text(json.dumps(report), encoding="utf-8")
            for key in frames:
                suffix = "-glitch-off" if key.startswith("GlitchEffect") else "-trails-off"
                encode(root / "captures" / (step + suffix) / (key + ".png"), off)

        def inspect():
            return visual.inspect(root, "convdecal", POLICY, require_all_clocks=True)

        result = inspect()
        self.assertEqual(result["outcome"], "Passed")
        self.assertEqual({row["scene"] for row in result["rows"]}, {glitch, distort})
        self.assertEqual([row["distortView"]["view"] for row in result["rows"] if row["scene"] == distort],
                         ["authored", "authored", "near", "near"])
        encode(root / "captures/convert-glitch-off/GlitchEffect-0.png", normal)
        self.assertEqual(inspect()["outcome"], "Failed")
        encode(root / "captures/convert-glitch-off/GlitchEffect-0.png", off)
        encode(root / "captures/restore/DistortTunnel-2.png", scene_image(changed=4))
        self.assertEqual(inspect()["outcome"], "Failed")
        encode(root / "captures/restore/DistortTunnel-2.png", near)
        (root / "captures/reenter-trails-off/DistortTunnel-0.png").unlink()
        self.assertEqual(inspect()["outcome"], "Failed")

    def test_terminal_requires_clock_on_main_camera_capture(self):
        root = self.sample.root
        captures = {"TerminalScene-0": scene_image(), "TerminalScene-1": scene_image(colour=(40, 40, 200))}
        self.sample.write({step: captures for step in STEPS}, scenes=(visual.TERMINAL_SCENE,))
        policy = {**POLICY, "requireFixedClock": True}
        def outcome():
            return visual.inspect(root, "base", policy, scene_paths={visual.TERMINAL_SCENE})["outcome"]

        self.assertEqual(outcome(), "Unavailable")
        for stage in STEPS:
            receipt = root / (stage + ".json")
            data = json.loads(receipt.read_text(encoding="utf-8"))
            data["scenes"][0]["fixedTimeCaptures"] = [
                {"stage": stage, "file": "TerminalScene-1.png", "camera": "MainCamera",
                 "seconds": 1, "previousSeconds": 1 - 1 / 60, "deltaSeconds": 1 / 60,
                 "beforeShadows": 2, "afterShadows": 2}
            ]
            receipt.write_text(json.dumps(data), encoding="utf-8")
        self.assertEqual(outcome(), "Passed")
        path = root / "reenter.json"
        record = json.loads(path.read_text(encoding="utf-8"))
        record["scenes"][0]["fixedTimeCaptures"][0]["file"] = "TerminalScene-0.png"
        path.write_text(json.dumps(record), encoding="utf-8")
        self.assertEqual(outcome(), "Unavailable")

    def test_all_capture_clock_checks_default_and_fantasy_times_even_when_pixels_match(self):
        root = self.sample.root
        for scene, times in (("Assets/Normal.unity", (1.0,)), (visual.FANTASY_DEMO_SCENE, (1.0, 2.0))):
            with self.subTest(scene=scene):
                prefix = Path(scene).stem
                captures = {f"{prefix}-{index}": scene_image(changed=index) for index in range(len(times))}
                self.sample.write({step: captures for step in STEPS}, scenes=(scene,))

                def inspect():
                    return visual.inspect(root, "fantasy", POLICY, scene_paths={scene}, require_all_clocks=True)

                self.assertEqual(inspect()["outcome"], "Unavailable")
                for step in STEPS:
                    path = root / f"{step}.json"
                    report = json.loads(path.read_text(encoding="utf-8"))
                    report["scenes"][0]["fixedTimeCaptures"] = [
                        {"stage": step, "file": f"{prefix}-{index}.png", "camera": "Main Camera",
                         "seconds": seconds, "previousSeconds": seconds - 1 / 60, "deltaSeconds": 1 / 60,
                         "beforeShadows": 2, "afterShadows": 2}
                        for index, seconds in enumerate(times)
                    ]
                    path.write_text(json.dumps(report), encoding="utf-8")
                result = inspect()
                self.assertEqual(result["outcome"], "Passed", result["rows"])
                self.assertEqual(result["fixedClockCoverage"], "all")
                if scene == visual.FANTASY_DEMO_SCENE:
                    self.assertEqual({entry["step"] for entry in result["fantasyTimeComparison"]}, set(STEPS))
                    self.assertEqual({entry["differentPixels"] for entry in result["fantasyTimeComparison"]}, {1})
                path = root / "reenter.json"
                saved = json.loads(path.read_text(encoding="utf-8"))
                for field, value in (("seconds", 0.5), ("camera", "Different Camera"), ("beforeShadows", 0)):
                    with self.subTest(field=field):
                        report = json.loads(json.dumps(saved))
                        report["scenes"][0]["fixedTimeCaptures"][-1][field] = value
                        path.write_text(json.dumps(report), encoding="utf-8")
                        result = inspect()
                        self.assertEqual(result["outcome"], "Unavailable")
                        self.assertTrue(all(row["category"] == "invalidCaptureClock" for row in result["rows"]))

    def test_rsuv_requires_identical_per_character_inputs(self):
        root = self.sample.root
        scene = "Assets/Scenes/Agora.unity"
        captures = {"Agora-0": scene_image()}
        self.sample.write({step: captures for step in STEPS}, scenes=(scene,))
        policy = {**POLICY, "requireRsuvState": True}
        self.assertEqual(visual.inspect(root, "rsuv", policy)["outcome"], "Unavailable")
        body = {"objectId": "agora-character", "appearanceBits": 19, "seed": 27,
                "localScale": {"x": 1, "y": 1, "z": 1}, "fpsOffset": 2, "timeOffsetSeconds": 0.2,
                "renderedFrame": 31, "transitionStep": 7, "animationFrom": 0, "animationTo": 0}
        for stage in STEPS:
            path = root / (stage + ".json")
            receipt = json.loads(path.read_text(encoding="utf-8"))
            receipt["scenes"][0]["rsuvBodies"] = [body]
            path.write_text(json.dumps(receipt), encoding="utf-8")
        self.assertEqual(visual.inspect(root, "rsuv", policy)["outcome"], "Passed")
        path = root / "repeat.json"
        receipt = json.loads(path.read_text(encoding="utf-8"))
        for field, value in (("appearanceBits", 20), ("renderedFrame", 32)):
            with self.subTest(field=field):
                receipt["scenes"][0]["rsuvBodies"] = [{**body, field: value}]
                path.write_text(json.dumps(receipt), encoding="utf-8")
                report = visual.inspect(root, "rsuv", policy)
                self.assertEqual(report["outcome"], "Unavailable")
                self.assertIn("1 characters", report["rows"][0]["reason"])

    def test_review_all_includes_passing_first_conversion_and_later_failures(self):
        passing, failed = scene_image(), scene_image(changed=2)
        scene = "Assets/A.unity"
        self.sample.write({step: {"A-0": failed if step == "repeat" else passing} for step in STEPS},
                          scenes=(scene,))
        receipt = self.sample.root / "visual-parity.json"
        receipt.write_text(json.dumps(visual.inspect(self.sample.root, "sample", POLICY)), encoding="utf-8")
        result = image_report.generate_formal_review(receipt, POLICY, self.sample.root / "all", include_all=True)
        self.assertEqual([(pair["step"], pair["outcome"], pair["rawDifferentPixels"]) for pair in result["pairs"]],
                         [("convert", "Passed", 0), ("repeat", "Failed", 2)])
        self.assertTrue(result["pairs"][0]["image"].endswith(".webp"))
        self.assertTrue(result["pairs"][1]["image"].endswith("-不合格.webp"))

    def test_all_steps_review_writes_one_animation_per_comparable_step(self):
        standard, changed = scene_image(), scene_image(changed=2)
        self.sample.write({step: {"A-0": changed if step == "convert" else standard} for step in STEPS})
        receipt = self.sample.root / "visual-parity.json"
        receipt.write_text(json.dumps(visual.inspect(self.sample.root, "sample", POLICY)), encoding="utf-8")
        output = self.sample.root / "images"
        review = image_report.generate_formal_review(receipt, POLICY, output, all_steps=True)
        pairs = review["pairs"]
        self.assertEqual({pair["step"] for pair in pairs}, set(visual.COMPARED_STEPS))
        self.assertEqual(len(list(output.glob("*.webp"))), len(pairs))
        self.assertEqual(list(output.glob("*.gif")), [])
        self.assertEqual(list(output.glob("*.png")), [])
        self.assertTrue(next(pair for pair in pairs if pair["step"] == "convert")["image"].endswith("-不合格.webp"))
        self.assertEqual(len(list(output.iterdir())), len(pairs) + 2)
        for pair in pairs:
            with Image.open(output / pair["image"]) as animation:
                self.assertEqual((animation.format, animation.n_frames), ("WEBP", 6))

        private = self.sample.root / "source-evidence"
        evidence = image_report.generate_formal_review(receipt, POLICY, private, keep_source_evidence=True)
        pair, = evidence["pairs"]
        self.assertEqual(visual.sha(private / pair["files"]["standard"]), pair["referenceSha256"])
        self.assertEqual(visual.sha(private / pair["files"]["observed"]), pair["actualSha256"])
        with Image.open(private / pair["image"]) as animation, Image.open(private / pair["files"]["difference"]) as difference:
            animation.seek(4)
            self.assertEqual(animation.convert("RGB").crop((0, 0, W, H)).tobytes(), difference.tobytes())

    def test_review_has_a_threshold_frame_even_when_all_differences_are_at_threshold(self):
        from comparison_animation import write_rgb_pair

        standard = (1, 1, bytes((140, 96, 64)))
        observed = (1, 1, bytes((156, 96, 64)))
        path = self.sample.root / "review.webp"
        write_rgb_pair(path, standard, observed, 16, None, None)
        with Image.open(path) as animation:
            self.assertEqual(animation.n_frames, 6)
            for index, expected in enumerate((standard, observed)):
                animation.seek(index)
                self.assertEqual(animation.convert("RGB").getpixel((0, 0)), tuple(expected[2]))
            animation.seek(4)
            self.assertEqual(animation.convert("RGB").getpixel((0, 0)), (70, 48, 32))
            animation.seek(5)
            self.assertEqual(animation.convert("RGB").getpixel((0, 0)), (255, 127, 127))

    def test_showcase_review_keeps_distinct_animation_frames_and_collapses_identical_pairs(self):
        standard, moving = scene_image(), scene_image(changed=2)
        captures = {"A-0-showcase-00-Static": standard, "A-1-showcase-00-Static": standard,
                    "A-2-showcase-01-Moving": standard, "A-3-showcase-01-Moving": moving,
                    "A-4": standard}
        self.sample.write({step: captures for step in STEPS})
        receipt = self.sample.root / "visual-parity.json"
        receipt.write_text(json.dumps(visual.inspect(self.sample.root, "sample", POLICY)), encoding="utf-8")
        output = self.sample.root / "showcases"
        report = image_report.generate_formal_review(receipt, POLICY, output, showcase_webp=True)
        self.assertEqual([pair["capture"] for pair in report["pairs"]], list(captures)[0:1] + list(captures)[2:4])
        self.assertEqual(len(list(output.glob("*.webp"))), 3)
        self.assertTrue(all(pair["step"] == "reenter" and pair["image"] for pair in report["pairs"]))
        self.assertEqual(report["identicalExhibitCaptures"], [{
            "scene": "Assets/A.unity", "capture": "A-1-showcase-00-Static",
            "representative": "A-0-showcase-00-Static",
        }])

    def test_showcase_filename_marks_a_failure_in_an_earlier_stage(self):
        key = "A-0-showcase-00-Static"
        self.sample.write({step: {key: scene_image(changed=2 if step == "restore" else 0)} for step in STEPS})
        receipt = self.sample.root / "visual-parity.json"
        receipt.write_text(json.dumps(visual.inspect(self.sample.root, "sample", POLICY)), encoding="utf-8")
        report = image_report.generate_formal_review(receipt, POLICY, self.sample.root / "review", showcase_webp=True)
        pair, = report["pairs"]
        self.assertEqual((pair["outcome"], pair["overallOutcome"]), ("Passed", "Failed"))
        self.assertEqual(pair["failedSteps"], ["restore"])
        self.assertTrue(pair["image"].endswith("-不合格.webp"))

    def test_difference_search_keeps_nonempty_regions_on_both_sides(self):
        result = image_report.bisect_differences([(0, 0), (39, 24)], (0, 0, W, H))
        self.assertEqual(result["splitPixel"], 20)
        self.assertEqual(result["children"], [{"bounds": [0, 0, 20, 25], "differentPixels": 1},
                                              {"bounds": [20, 0, 20, 25], "differentPixels": 1}])

    def test_large_world_excludes_only_verified_thin_plate_flips_from_omni_steps(self):
        fixture = "a" * 64
        policy = dict(POLICY, largeWorldThinPlateSceneSha256=fixture,
                      perceptualLimits=visual.load_policy()["perceptualLimits"])
        key = "LargeWorld-0"
        red = scene_image()
        blue = scene_image(colour=(40, 40, 200))
        images = {step: {key: red} for step in STEPS}
        images["convert"][key] = blue
        self.sample.write(images, scenes=(visual.LARGE_WORLD_SCENE,))
        path = self.sample.root
        baseline_path = path / "baseline.json"
        baseline = json.loads(baseline_path.read_text(encoding="utf-8"))
        baseline["scenes"][0]["largeWorldSceneSha256"] = fixture
        baseline_path.write_text(json.dumps(baseline), encoding="utf-8")
        for name, image in (("red", red), ("blue", blue), ("hidden", scene_image(uniform=True))):
            encode(path / "captures" / ("convert-large-world-" + name) / (key + ".png"), image)

        result = visual.inspect(path, "convsss", policy)
        conversion = result["rows"][0]["steps"]["convert"]
        self.assertEqual(result["outcome"], "Passed")
        self.assertEqual(conversion["differentPixels"], 300)
        self.assertEqual(conversion["thinPlateOrderOnlyPixels"], 300)
        self.assertEqual(conversion["scoredDifferentPixels"], 0)
        self.assertEqual(conversion["scoredDifferent"], 0.0)
        self.assertEqual(conversion["perceptual"]["values"]["maximum"], 0)
        self.assertGreater(conversion["perceptual"]["rawValues"]["maximum"], policy["perceptualLimits"]["maximum"])
        self.assertEqual(set(conversion["thinPlateControlSha256"]), {"red", "blue", "hidden"})
        self.assertEqual(result["rows"][0]["steps"]["repeat"]["thinPlateControls"], "Missing")
        self.assertEqual(visual.inspect(path, "convsss", POLICY)["outcome"], "Failed")

        off_colour = bytearray(blue)
        for x in (10, 11):
            green = (5 * W + x) * 3 + 1
            off_colour[green] = 180
        encode(path / "captures/convert" / (key + ".png"), off_colour)
        comparison = visual.inspect(path, "convsss", policy)["rows"][0]["steps"]["convert"]
        self.assertEqual(comparison["outcome"], "Failed")
        self.assertEqual(comparison["thinPlateOrderOnlyPixels"], 298)
        self.assertEqual(comparison["scoredDifferentPixels"], 2)
        self.assertGreater(comparison["perceptual"]["values"]["maximum"], policy["perceptualLimits"]["maximum"])

        encode(path / "captures/convert" / (key + ".png"), red)
        comparison = visual.inspect(path, "convsss", policy)["rows"][0]["steps"]["convert"]
        self.assertEqual(comparison["thinPlateControls"], "Verified")
        self.assertEqual(comparison["differentPixels"], 0)

        encode(path / "captures/convert" / (key + ".png"), scene_image(changed=2, colour=(40, 40, 200)))
        self.assertEqual(visual.inspect(path, "convsss", policy)["outcome"], "Failed")
        encode(path / "captures/convert" / (key + ".png"), blue)
        encode(path / "captures/restore" / (key + ".png"), blue)
        restoration = visual.inspect(path, "convsss", policy)["rows"][0]["steps"]["restore"]
        self.assertEqual(restoration["outcome"], "Failed")
        self.assertEqual(restoration["thinPlateControls"], "NotApplicable")
        self.assertEqual(restoration["scoredDifferentPixels"], 300)

        encode(path / "captures/baseline" / (key + ".png"), scene_image(changed=2))
        standard = visual.inspect(path, "convsss", policy)["rows"][0]
        self.assertEqual(standard["outcome"], "Unavailable")
        self.assertEqual(standard["standardControl"]["differentPixels"], 2)

    def test_large_world_allows_tint_only_where_both_plates_have_distinct_controls(self):
        red, blue = (120, 8, 4), (20, 8, 57)
        tinted_background = (105, 56, 32)
        close_red, close_blue = (120, 8, 4), (90, 8, 4)
        def pixels(*colours):
            return len(colours), 1, bytes(component for colour in colours for component in colour)

        standard = pixels(red, red, tinted_background, red, (106, 8, 4))
        converted = pixels(blue, blue, blue, (20, 42, 57), close_blue)
        red_only = pixels(red, tinted_background, red, red, close_red)
        blue_only = pixels(blue, blue, blue, blue, close_blue)
        hidden = pixels(*([tinted_background] * 5))
        # Only the first pixel has two distinct, visible controls and a unique flip.
        self.assertEqual(visual.large_world_order_only_pixel_indices(standard, converted, red_only, blue_only, hidden, 16), [0])

    def test_water_evidence_requires_a_visible_surface_in_all_phases(self):
        key = "WaterEffectBuffers-0"
        image = scene_image()
        hidden = scene_image(uniform=True)
        self.sample.write({phase: {key: image} for phase in STEPS}, scenes=(visual.WATER_SCENE,))
        path = self.sample.root
        self.assertEqual(visual.inspect(path, "water", POLICY)["outcome"], "Unavailable")
        for phase in STEPS:
            receipt = path / (phase + ".json")
            document = json.loads(receipt.read_text(encoding="utf-8"))
            document["scenes"][0]["enabledRadialCameras"] = int(phase in ("convert", "repeat", "reenter"))
            receipt.write_text(json.dumps(document), encoding="utf-8")
            encode(path / "captures" / (phase + "-water-hidden") / (key + ".png"), hidden)
            encode(path / "captures" / (phase + "-water-restored") / (key + ".png"), image)
            for control, pixels in (("objects", hidden), ("objects-only", image), ("objects-restored", hidden)):
                encode(path / "captures" / (phase + "-water-" + control) / (key + ".png"), pixels)
        report = visual.inspect(path, "water", POLICY)
        self.assertEqual(report["outcome"], "Passed")
        self.assertEqual(report["waterSurface"]["outcome"], "Passed")
        encode(path / "captures/reenter-water-objects" / (key + ".png"), image)
        self.assertEqual(visual.inspect(path, "water", POLICY)["outcome"], "Failed")
        encode(path / "captures/reenter-water-objects" / (key + ".png"), hidden)
        encode(path / "captures/reenter-water-hidden" / (key + ".png"), image)
        report = visual.inspect(path, "water", POLICY)
        self.assertEqual(report["outcome"], "Failed")
        self.assertEqual(next(row["phase"] for row in report["waterSurface"]["rows"]
                              if row["outcome"] == "Failed"), "reenter")
        encode(path / "captures/reenter-water-hidden" / (key + ".png"), hidden)
        receipt = path / "convert.json"
        document = json.loads(receipt.read_text(encoding="utf-8"))
        document["scenes"][0]["enabledRadialCameras"] = 0
        receipt.write_text(json.dumps(document), encoding="utf-8")
        report = visual.inspect(path, "water", POLICY)
        self.assertEqual(report["outcome"], "Failed")
        converted = next(row for row in report["waterSurface"]["rows"] if row["phase"] == "convert")
        self.assertEqual(converted["outcome"], "Failed")
        self.assertEqual((converted["enabledRadialCameras"], converted["expectedRadialCameras"]), (0, 1))
        document["scenes"][0].pop("enabledRadialCameras")
        receipt.write_text(json.dumps(document), encoding="utf-8")
        self.assertEqual(visual.inspect(path, "water", POLICY)["outcome"], "Unavailable")

    def test_shading_rate_background_cannot_pass_for_the_lod_grass(self):
        key = "LOD-0"
        mdi_key = "MDI-Demo-0"
        image = scene_image()
        background = scene_image(uniform=True)
        self.sample.write({phase: {key: image, mdi_key: image} for phase in STEPS},
                          scenes=(visual.LOD_SCENE, visual.MDI_SCENE))
        path = self.sample.root
        self.assertEqual(visual.inspect(path, "shadingrate", POLICY)["outcome"], "Unavailable")
        for phase in STEPS:
            encode(path / "captures" / (phase + "-lod-hidden") / (key + ".png"), image)
            encode(path / "captures" / (phase + "-lod-restored") / (key + ".png"), image)
        report = visual.inspect(path, "shadingrate", POLICY)
        self.assertEqual(report["outcome"], "Failed")
        self.assertEqual(report["lodGrass"]["outcome"], "Failed")
        for phase in STEPS:
            encode(path / "captures" / (phase + "-lod-hidden") / (key + ".png"), background)
            for subject in ("mdi-grass", "mdi-tractor"):
                encode(path / "captures" / f"{phase}-{subject}-hidden" / (mdi_key + ".png"), background)
                encode(path / "captures" / f"{phase}-{subject}-restored" / (mdi_key + ".png"), image)
        self.assertEqual(visual.inspect(path, "shadingrate", POLICY)["outcome"], "Passed")
        for subject, result_key in (("mdi-grass", "mdiGrass"), ("mdi-tractor", "mdiTractor")):
            hidden = path / "captures" / f"convert-{subject}-hidden" / (mdi_key + ".png")
            encode(hidden, image)
            report = visual.inspect(path, "shadingrate", POLICY)
            self.assertEqual(report["outcome"], "Failed")
            self.assertEqual(report[result_key]["outcome"], "Failed")
            encode(hidden, background)

    def test_outline_feature_requires_visible_contribution_and_restoration(self):
        path = self.sample.root
        picture = path / "captures/installed/outline.png"
        hidden = path / "captures/installed-outline-off/outline.png"
        restored = path / "captures/installed-outline-restored/outline.png"
        encode(picture, scene_image())
        encode(hidden, scene_image(uniform=True))
        shown = visual.decode_png(picture)
        with self.assertRaisesRegex(ValueError, "outline-restored"):
            visual.effect_control(path, "installed", "outline-feature", picture, shown, 16, .001)
        encode(restored, scene_image(changed=2))
        self.assertFalse(visual.effect_control(path, "installed", "outline-feature", picture, shown, 16, .001)["passed"])
        encode(restored, scene_image())
        self.assertTrue(visual.effect_control(path, "installed", "outline-feature", picture, shown, 16, .001)["passed"])
        encode(hidden, scene_image())
        self.assertFalse(visual.effect_control(path, "installed", "outline-feature", picture, shown, 16, .001)["passed"])

    def test_vfx_requires_live_particles_and_visible_contribution_in_each_phase(self):
        scene = visual.VFX_LEARNING_SCENE
        key = Path(scene).stem + "-0"
        image = scene_image()
        self.sample.write({phase: {key: image} for phase in STEPS}, scenes=(scene,))
        path = self.sample.root
        self.assertEqual(visual.inspect(path, "vfx", POLICY)["outcome"], "Unavailable")
        for phase in STEPS:
            for control in ("hidden", "hidden-repeat", "restored-transition"):
                encode(path / "captures" / f"{phase}-vfx-{control}" / (key + ".png"), scene_image(uniform=True))
            for control in ("shown-repeat", "restored"):
                encode(path / "captures" / f"{phase}-vfx-{control}" / (key + ".png"), image)
            receipt = {"scene": scene, "simulationSeconds": 1, "graphCount": 3, "aliveParticles": 100, "capturedCameraFrames": 6,
                       "frameParticleCounts": [100] * 6, "taaHistoryReset": True,
                       "radial": phase in visual.OMNI_STEPS}
            (path / f"{phase}-vfx.json").write_text(json.dumps(receipt), encoding="utf-8")
        self.assertEqual(visual.inspect(path, "vfx", POLICY)["outcome"], "Passed")
        receipt_path = path / "repeat-vfx.json"
        receipt = json.loads(receipt_path.read_text(encoding="utf-8"))
        target = "GlobalObjectId_V1-test-particles"
        view = {"position": dict(x=0, y=2, z=-3), "rotation": dict(x=0, y=0, z=0, w=1),
                "lensShift": dict(x=0, y=0), "near": .3, "logicalNear": .3, "authoredNear": .3, "fieldOfView": 60, "orthographicSize": 5,
                "orthographic": False}
        focused = {**receipt, "targetId": target, "targetSeed": 172770, "usesTemporalAntialiasing": True,
                   "graphCount": 1, "simulationFrames": 30, "simulationSeconds": .5,
                   "camera": "ParticleCamera", "frameViews": [view] * 6}
        receipt_path.write_text(json.dumps(focused), encoding="utf-8")
        self.assertEqual(visual.subject_presence(path, "vfx", POLICY, steps=("repeat",))["outcome"], "Unavailable")
        self.assertEqual(visual.subject_presence(path, "vfx", POLICY, steps=("repeat",),
                                                vfx_target=target, vfx_frames=30)["outcome"], "Passed")
        self.assertEqual(visual.subject_presence(path, "vfx", POLICY, steps=("repeat",),
                                                vfx_target="different-effect", vfx_frames=30)["outcome"], "Unavailable")
        self.assertEqual(visual.subject_presence(path, "vfx", POLICY, steps=("repeat",),
                                                vfx_target=target, vfx_frames=60)["outcome"], "Unavailable")
        installed_path = path / "installed-vfx.json"
        installed = json.loads(installed_path.read_text(encoding="utf-8"))
        installed_path.write_text(json.dumps({**focused, "radial": False, "targetSeed": 172771}), encoding="utf-8")
        self.assertEqual(visual.subject_presence(path, "vfx", POLICY, steps=("installed", "repeat"),
                                                vfx_target=target, vfx_frames=30)["outcome"], "Unavailable")
        installed_path.write_text(json.dumps(installed), encoding="utf-8")
        for invalid in ({"aliveParticles": 0}, {"radial": False}, {"capturedCameraFrames": 0},
                        {"taaHistoryReset": False}, {"frameParticleCounts": [100, 100, 100, 99, 100, 100]}):
            receipt_path.write_text(json.dumps({**receipt, **invalid}), encoding="utf-8")
            self.assertEqual(visual.inspect(path, "vfx", POLICY)["outcome"], "Unavailable")
        receipt_path.write_text(json.dumps(receipt), encoding="utf-8")
        repeat_path = path / "captures/repeat-vfx-shown-repeat" / (key + ".png")
        encode(repeat_path, scene_image(uniform=True))
        self.assertEqual(visual.inspect(path, "vfx", POLICY)["outcome"], "Unavailable")
        encode(repeat_path, image)
        for subfolder in ("repeat-vfx-hidden", "repeat-vfx-hidden-repeat"):
            encode(path / "captures" / subfolder / (key + ".png"), image)
        self.assertEqual(visual.inspect(path, "vfx", POLICY)["outcome"], "Failed")

    def test_focused_vfx_checks_clock_and_visibility_in_another_sample(self):
        scene = "Assets/Scenes/AdditionalEffects.unity"
        key = Path(scene).stem + "-0"
        image = scene_image()
        hidden = scene_image(uniform=True)
        self.sample.write({phase: {key: image} for phase in STEPS}, scenes=(scene,))
        path = self.sample.root
        target = "GlobalObjectId_V1-test-particles"
        suffixes = ("", "-vfx-shown-repeat", "-vfx-hidden", "-vfx-hidden-repeat",
                    "-vfx-restored-transition", "-vfx-restored")
        view = {"position": dict(x=0, y=2, z=-3), "rotation": dict(x=0, y=0, z=0, w=1),
                "lensShift": dict(x=0, y=0), "near": .3, "logicalNear": .3, "authoredNear": .3, "fieldOfView": 60, "orthographicSize": 5,
                "orthographic": False}
        for phase in STEPS:
            for suffix, pixels in zip(suffixes[1:], (image, hidden, hidden, hidden, image), strict=True):
                encode(path / "captures" / (phase + suffix) / (key + ".png"), pixels)
            receipt = {"scene": scene, "targetId": target, "targetSeed": 172769,
                       "simulationFrames": 30, "simulationSeconds": .5, "graphCount": 1,
                       "aliveParticles": 12, "frameParticleCounts": [12] * 6,
                       "camera": "ParticleCamera", "frameViews": [view] * 6,
                       "capturedCameraFrames": 6, "taaHistoryReset": False, "usesTemporalAntialiasing": False,
                       "particleSystemNames": ["Primary", "Secondary"], "particleSystemFrames": [{"alive": [10, 2]}] * 6,
                       "animatorPoseHashes": ["fixed-pose"] * 6,
                       "radial": phase in visual.OMNI_STEPS}
            (path / f"{phase}-vfx.json").write_text(json.dumps(receipt), encoding="utf-8")
            report_path = path / f"{phase}.json"
            report = json.loads(report_path.read_text(encoding="utf-8"))
            report["scenes"][0]["fixedTimeCaptures"] = [
                {"stage": phase + suffix, "file": key + ".png", "camera": "ParticleCamera",
                 "seconds": .5, "previousSeconds": .5 - 1 / 60, "deltaSeconds": 1 / 60,
                 "beforeShadows": 1, "afterShadows": 1}
                for suffix in suffixes
            ]
            report_path.write_text(json.dumps(report), encoding="utf-8")
        result = visual.inspect_vfx_target(path, scene, target, 30, POLICY)
        self.assertEqual(result["outcome"], "Passed", str(result))
        self.assertTrue(visual.same_vfx_camera_view(visual.vfx_camera_view(view),
                        visual.vfx_camera_view({**view, "near": .29})))
        self.assertFalse(visual.same_vfx_camera_view(visual.vfx_camera_view(view),
                         visual.vfx_camera_view({**view, "logicalNear": .29})))
        receipt_path = path / f"{phase}-vfx.json"
        clock = {"frozenSceneClock": True, "sampledAnimators": 1}
        for step in STEPS:
            (path / f"{step}-vfx.json").write_text(json.dumps({**receipt, **clock, "radial": step in visual.OMNI_STEPS}),
                                                 encoding="utf-8")
        receipt_path.write_text(json.dumps({**receipt, **clock, "frozenSceneClock": False}), encoding="utf-8")
        mismatch = visual.inspect_vfx_target(path, scene, target, 30, POLICY)
        self.assertEqual(mismatch["outcome"], "Unavailable")
        timing = next(row for row in mismatch["vfxParticles"]["rows"] if row["phase"] == phase)
        self.assertEqual(timing["category"], "invalidCaptureClock")
        receipt.update(clock)
        for alive, verdict in (([9, 3], "Unavailable"), ([12, 0], "Failed")):
            receipt_path.write_text(json.dumps({**receipt, "particleSystemFrames": [{"alive": alive}] * 6}), encoding="utf-8")
            observed = visual.inspect_vfx_target(path, scene, target, 30, POLICY)
            self.assertEqual(observed["outcome"], verdict)
        receipt_path.write_text(json.dumps({**receipt, "animatorPoseHashes": ["other-pose"] * 6}), encoding="utf-8")
        self.assertEqual(visual.inspect_vfx_target(path, scene, target, 30, POLICY)["outcome"], "Unavailable")
        receipt["frameViews"] = [view] * 2 + [{**view, "position": dict(x=.1, y=2, z=-3)}] + [view] * 3
        receipt_path.write_text(json.dumps(receipt), encoding="utf-8")
        changed = visual.inspect_vfx_target(path, scene, target, 30, POLICY)
        self.assertEqual(changed["outcome"], "Unavailable")
        self.assertIn("camera pose or lens changed", str(changed["vfxParticles"]))
        receipt["frameViews"] = [view] * 6
        receipt_path.write_text(json.dumps(receipt), encoding="utf-8")
        report["scenes"][0]["fixedTimeCaptures"][2]["seconds"] = .6
        report_path.write_text(json.dumps(report), encoding="utf-8")
        self.assertEqual(visual.inspect_vfx_target(path, scene, target, 30, POLICY)["outcome"], "Unavailable")

    def test_focused_vfx_scores_first_conversion_before_later_stage_receipts(self):
        scene = "Assets/Scenes/Exhibit.unity"
        key = Path(scene).stem + "-0"
        stages = ("baseline", "installed", "convert")
        shown, hidden = scene_image(), scene_image(uniform=True)
        self.sample.write({stage: {key: shown} for stage in stages}, scenes=(scene,))
        path = self.sample.root
        target = "GlobalObjectId_V1-test-exhibit"
        view = {"position": dict(x=0, y=2, z=-3), "rotation": dict(x=0, y=0, z=0, w=1),
                "lensShift": dict(x=0, y=0), "near": .3, "logicalNear": .3, "authoredNear": .3,
                "fieldOfView": 60, "orthographicSize": 5, "orthographic": False}
        controls = {"": shown, "-vfx-shown-repeat": shown, "-vfx-hidden": hidden,
                    "-vfx-hidden-repeat": hidden, "-vfx-restored-transition": hidden, "-vfx-restored": shown}
        for stage in stages:
            for suffix, frame in controls.items():
                encode(path / "captures" / (stage + suffix) / (key + ".png"), frame)
            receipt = {"scene": scene, "targetId": target, "targetSeed": 172768, "simulationFrames": 60,
                       "simulationSeconds": 1, "graphCount": 1, "aliveParticles": 12, "frameParticleCounts": [12] * 6,
                       "camera": "ExhibitCamera", "display": "Exhibit", "authoredView": view, "frameViews": [view] * 6,
                       "capturedCameraFrames": 6, "taaHistoryReset": False, "usesTemporalAntialiasing": False,
                       "radial": stage == "convert"}
            (path / f"{stage}-vfx.json").write_text(json.dumps(receipt), encoding="utf-8")
            report_path = path / f"{stage}.json"
            report = json.loads(report_path.read_text(encoding="utf-8"))
            report["scenes"][0]["fixedTimeCaptures"] = [
                {"stage": stage + suffix, "file": key + ".png", "camera": "ExhibitCamera", "seconds": 1,
                 "previousSeconds": 1 - 1 / 60, "deltaSeconds": 1 / 60, "beforeShadows": 1, "afterShadows": 1}
                for suffix in controls]
            report_path.write_text(json.dumps(report), encoding="utf-8")

        def score():
            return visual.inspect_vfx_target(path, scene, target, 60, POLICY, sample="vfx", compared_steps=("convert",))

        first = score()
        self.assertEqual(first["outcome"], "Passed", str(first))
        receipt.update(aliveParticles=0, frameParticleCounts=[0] * 6)
        (path / "convert-vfx.json").write_text(json.dumps(receipt), encoding="utf-8")
        self.assertEqual(score()["outcome"], "Failed")

    def test_collision_hand_is_measured_independently_of_particles_and_one_pixel_boundary(self):
        width, height = 640, 360
        blank = bytes(width * height * 3)
        colours = bytearray(blank)
        for y in range(70, 74):
            for x in range(270, 274):
                offset = (y * width + x) * 3
                colours[offset:offset + 3] = bytes([185, 186, 185])
        particle = (70 * width + 280) * 3
        colours[particle:particle + 3] = bytes([225, 200, 65])
        reference = visual.collision_hand_mask((width, height, colours), (width, height, blank), 16)
        self.assertEqual(len(reference), 16)
        shifted = {(x + 1, y) for x, y in reference}
        self.assertEqual(visual.compare_collision_hand_masks(reference, shifted)["missingBeyondOnePixel"], 0)
        self.assertEqual(visual.compare_collision_hand_masks(reference, set())["missingBeyondOnePixel"], 16)

    def test_toon_mirror_requires_reflection_in_the_composited_frame(self):
        scene = visual.MIRROR_SCENE
        key = "MirrorTest-0"
        image = scene_image()
        self.sample.write({phase: {key: image} for phase in STEPS}, scenes=(scene,))
        path = self.sample.root
        self.assertEqual(visual.inspect(path, "toon", POLICY)["outcome"], "Unavailable")
        for phase in STEPS:
            encode(path / "captures" / (phase + "-mirror-hidden") / (key + ".png"), scene_image(uniform=True))
            encode(path / "captures" / (phase + "-mirror-restored") / (key + ".png"), image)
        self.assertEqual(visual.inspect(path, "toon", POLICY)["outcome"], "Passed")
        encode(path / "captures/reenter-mirror-hidden" / (key + ".png"), image)
        result = visual.inspect(path, "toon", POLICY)
        self.assertEqual(result["outcome"], "Failed")
        row = next(item for item in result["mirrorReflection"]["rows"] if item["phase"] == "reenter")
        self.assertEqual(row["firstContribution"], 0.0)
        self.assertEqual(row["outcome"], "Failed")

    def test_base_ship_setup_requires_visible_worm_after_restoring_visibility(self):
        key = "ShipSetup-0"
        image = scene_image()
        self.sample.write({phase: {key: image} for phase in STEPS}, scenes=(visual.SHIP_SETUP_SCENE,))
        path = self.sample.root
        self.assertEqual(visual.inspect(path, "base", POLICY)["outcome"], "Unavailable")
        for phase in STEPS:
            encode(path / "captures" / (phase + "-worm-hidden") / (key + ".png"), scene_image(uniform=True))
            encode(path / "captures" / (phase + "-worm-restored") / (key + ".png"), image)
        self.assertEqual(visual.inspect(path, "base", POLICY)["shipSetupWorm"]["outcome"], "Passed")
        encode(path / "captures/reenter-worm-hidden" / (key + ".png"), image)
        self.assertEqual(visual.inspect(path, "base", POLICY)["outcome"], "Failed")

    def test_identical_images_pass(self):
        self.assertEqual(self.judge()["outcome"], "Passed")

    def test_one_pixel_is_within_tolerance_and_two_are_not(self):
        self.assertEqual(self.judge({"convert": {"A-0": scene_image(changed=1)}})["outcome"], "Passed")
        result = self.judge({"reenter": {"A-0": scene_image(changed=2)}})
        self.assertEqual(result["outcome"], "Failed")
        self.assertEqual(result["rows"][0]["steps"]["reenter"]["outcome"], "Failed")

    def test_small_channel_noise_is_ignored_but_wrong_colour_is_not(self):
        self.assertEqual(self.judge({"repeat": {"A-0": scene_image(colour=(210, 50, 30))}})["outcome"], "Passed")
        self.assertEqual(self.judge({"repeat": {"A-0": scene_image(colour=(40, 200, 40))}})["outcome"], "Failed")

    def test_restore_must_match_standard(self):
        self.assertEqual(self.judge({"restore": {"A-0": scene_image(changed=50)}})["outcome"], "Failed")

    def test_standard_that_varies_between_launches_is_unavailable_not_passed(self):
        result = self.judge({"baseline": {"A-0": scene_image(changed=50)}})
        self.assertEqual(result["outcome"], "Unavailable")
        self.assertEqual(result["rows"][0]["category"], "nondeterministic")

    def test_background_only_standard_is_unavailable(self):
        flat = {step: {"A-0": scene_image(uniform=True)} for step in STEPS}
        result = self.judge(flat)
        self.assertEqual((result["outcome"], result["rows"][0]["category"]), ("Unavailable", "noSubject"))

    def test_missing_or_extra_omni_capture_fails(self):
        self.assertEqual(self.judge({"convert": {"A-0": None}})["outcome"], "Failed")
        extra = {"A-0": scene_image(), "A-1": scene_image()}
        self.assertEqual(self.judge({"convert": extra})["outcome"], "Failed")

    def test_missing_step_receipt_fails(self):
        self.sample.write({step: {"A-0": scene_image()} for step in STEPS if step != "reenter"})
        self.assertEqual(visual.inspect(self.sample.root, "s", POLICY)["outcome"], "Failed")

    def test_scene_without_camera_needs_agreement_and_cannot_pass_alone(self):
        result = self.judge(uncaptured=("Assets/Loader.unity",))
        self.assertEqual(result["outcome"], "Unavailable")
        agreed = dict(POLICY, agreements=[{"sample": "s", "key": "Assets/Loader.unity", "category": "noCapture"}])
        self.assertEqual(self.judge(policy=agreed, uncaptured=("Assets/Loader.unity",))["outcome"], "Passed")
        alone = {step: {} for step in STEPS}
        self.assertEqual(self.judge(alone, policy=agreed, scenes=(), uncaptured=("Assets/Loader.unity",))["outcome"],
                         "Unavailable")

    def test_expected_pipeline_exclusion_requires_matching_receipts_in_all_steps(self):
        scene, reason = next(iter(visual.UNSUPPORTED_SAMPLE_SCENES.items()))
        self.sample.write({step: {"A-0": scene_image()} for step in STEPS}, uncaptured=(scene,))
        for step in STEPS:
            path = self.sample.root / f"{step}.json"
            receipt = json.loads(path.read_text(encoding="utf-8"))
            receipt["scenes"][1]["exclusion"] = reason
            path.write_text(json.dumps(receipt), encoding="utf-8")
        result = visual.inspect(self.sample.root, "shadergraph", POLICY)
        self.assertEqual(result["outcome"], "Passed")
        self.assertEqual(result["excludedScenes"], {scene: reason})
        path = self.sample.root / "restore.json"
        receipt = json.loads(path.read_text(encoding="utf-8"))
        receipt["scenes"][1].pop("exclusion")
        path.write_text(json.dumps(receipt), encoding="utf-8")
        result = visual.inspect(self.sample.root, "shadergraph", POLICY)
        self.assertEqual(result["outcome"], "Unavailable")
        self.assertNotIn("excludedScenes", result)

    def test_fantasy_loader_defers_only_verified_editor_bootstrap_to_player(self):
        for sample, loader in visual.FANTASY_LOADER_BY_SAMPLE.items():
            with self.subTest(sample=sample):
                self.sample.write({step: {"A-0": scene_image()} for step in STEPS}, uncaptured=(loader,))
                for step in STEPS:
                    path = self.sample.root / (step + ".json")
                    report = json.loads(path.read_text(encoding="utf-8"))
                    next(row for row in report["scenes"] if row["path"] == loader).update(
                        bootstrapOverlay=True, cameras=0, noSwitchTargetsObserved=step in ("convert", "repeat", "reenter"))
                    path.write_text(json.dumps(report), encoding="utf-8")
                self.assertEqual(visual.inspect(self.sample.root, sample, POLICY)["outcome"], "Unavailable")
                result = visual.inspect(self.sample.root, sample, POLICY, defer_fantasy_loader=True)
                self.assertEqual(result["outcome"], "Passed")
                self.assertEqual(next(row for row in result["rows"] if row["scene"] == loader)["outcome"], "DeferredToPlayer")
                path = self.sample.root / "reenter.json"
                report = json.loads(path.read_text(encoding="utf-8"))
                next(row for row in report["scenes"] if row["path"] == loader)["noSwitchTargetsObserved"] = False
                path.write_text(json.dumps(report), encoding="utf-8")
                self.assertEqual(visual.inspect(self.sample.root, sample, POLICY, defer_fantasy_loader=True)["outcome"], "Unavailable")

    def test_agreement_of_wrong_category_does_not_apply(self):
        agreed = dict(POLICY, agreements=[{"sample": "s", "key": "A-0", "category": "noSubject"}])
        self.assertEqual(self.judge({"baseline": {"A-0": scene_image(changed=50)}}, policy=agreed)["outcome"],
                         "Unavailable")

    def test_policy_rejects_agreeing_away_a_failure(self):
        path = Path(self.folder.name) / "policy.json"
        base = {"channelThreshold": 16, "maxDifferentFraction": 0.001, "minSubjectFraction": 0.01}
        item = {"sample": "s", "key": "A-0", "reason": "r", "agreedBy": "u", "agreedAt": "2026-11-07"}
        path.write_text(json.dumps(dict(base, agreements=[dict(item, category="different")])), encoding="utf-8")
        with self.assertRaises(ValueError):
            visual.load_policy(path)
        path.write_text(json.dumps(dict(base, agreements=[dict(item, category="noCapture", reason="")])), encoding="utf-8")
        with self.assertRaises(ValueError):
            visual.load_policy(path)

    def test_checked_in_policy_loads(self):
        policy = visual.load_policy()
        self.assertEqual((policy["channelThreshold"], policy["maxDifferentFraction"]), (16, 0.001))


class DecoderTests(unittest.TestCase):
    def test_all_row_filters_round_trip(self):
        pixels = bytes((x * 7 + y * 13) % 256 for y in range(H) for x in range(W * 3))
        with tempfile.TemporaryDirectory() as folder:
            path = Path(folder) / "f.png"
            encode(path, pixels, filters=(0, 1, 2, 3, 4))
            self.assertEqual(visual.decode_png(path), (W, H, pixels))

    def test_resolution_mismatch_is_an_error(self):
        with self.assertRaises(ValueError):
            visual.differing_fraction((2, 1, b"\0" * 6), (1, 2, b"\0" * 6), 16)


class CombineTests(unittest.TestCase):
    def test_effect_requires_visible_pixels_and_retains_standard_coverage(self):
        shown = (W, H, bytes((100, 120, 140)) * (W * H))
        off = (W, H, b"\0" * (W * H * 3))
        weaker = (W, H, shown[2][:6] + off[2][6:])
        self.assertTrue(visual.effect_contribution(shown, off, 16, 0.001)["passed"])
        self.assertFalse(visual.effect_contribution(off, off, 16, 0.001)["passed"])
        self.assertTrue(visual.effect_contribution(weaker, off, 16, 0.001)["passed"])
        self.assertFalse(visual.effect_contribution(weaker, off, 16, 0.001, 1.0)["passed"])

    def test_outline_detects_interior_leak_and_missing_outer_outline(self):
        pixels = bytearray(640 * 360 * 3)

        def paint(x, y, colour):
            offset = (y * 640 + x) * 3
            pixels[offset:offset + 3] = bytes(colour)

        paint(320, 210, (125, 119, 117))
        paint(460, 92, (141, 134, 131))
        paint(459, 92, (140, 134, 132))
        paint(320, 305, (29, 200, 197))
        paint(550, 170, (190, 203, 205))
        paint(435, 198, (72, 197, 193))
        standard = (640, 360, bytes(pixels))
        self.assertTrue(visual.outline_points(standard, 16)["passed"])
        paint(320, 210, (20, 210, 207))
        paint(320, 305, (125, 119, 117))
        changed = (640, 360, bytes(pixels))
        failed = visual.outline_points(changed, 16, standard)
        self.assertFalse(failed["passed"])
        self.assertEqual([p["role"] for p in failed["points"] if not p["passed"]],
                         ["sphereInterior", "outerOutline"])

    def test_fixture_and_parity_must_both_pass(self):
        ok, bad, unknown = ({"outcome": state, "reason": state} for state in ("Passed", "Failed", "Unavailable"))
        self.assertEqual(accept.combine_visual(None, ok)["outcome"], "Passed")
        self.assertEqual(accept.combine_visual(ok, unknown)["outcome"], "Unavailable")
        self.assertEqual(accept.combine_visual(bad, ok)["outcome"], "Failed")
        self.assertEqual(accept.combine_visual(unknown, bad)["outcome"], "Failed")

    def test_cyan_outline_rule_matches_corpus_decision(self):
        cyan, grey = scene_image(colour=(20, 220, 220)), scene_image(colour=(120, 120, 120))
        with tempfile.TemporaryDirectory() as folder:
            sample = Sample(folder)
            sample.write({step: {"A-0": cyan} for step in STEPS})
            self.assertEqual(visual.cyan_outline_presence(folder)["outcome"], "Passed")
            sample.write({step: {"A-0": grey if step == "restore" else cyan} for step in STEPS})
            self.assertEqual(visual.cyan_outline_presence(folder)["outcome"], "Failed")


if __name__ == "__main__":
    unittest.main()
