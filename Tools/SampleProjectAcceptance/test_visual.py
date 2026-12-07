"""Control tests for the Standard-parity visual gate (no Unity, no Pillow)."""
import json
from pathlib import Path
import struct
import tempfile
import unittest
import zlib

import accept
import image_report
import sample_visual as visual

W, H = 40, 25  # 1000 pixels: 0.1% is exactly one pixel


def encode(path, pixels, filters=(0,)):
    """Write an RGB PNG, cycling through the given row filters so the decoder sees each type."""
    stride, raw, previous = W * 3, bytearray(), bytes(W * 3)
    for y in range(H):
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
    path.write_bytes(b"\x89PNG\r\n\x1a\n" + chunk(b"IHDR", struct.pack(">IIBBBBB", W, H, 8, 2, 0, 0, 0))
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

    def test_distort_tunnel_requires_visible_trails_and_zero_restore_difference(self):
        scene = visual.DISTORT_TUNNEL_SCENE
        key = "DistortTunnel-0"
        normal = scene_image()
        hidden = scene_image(uniform=True)
        self.sample.write({step: {key: normal} for step in STEPS}, scenes=(scene,))
        self.assertEqual(visual.inspect(self.sample.root, "urp", POLICY)["outcome"], "Unavailable")

        for step in STEPS:
            encode(self.sample.root / "captures" / (step + "-trails-off") / (key + ".png"), hidden)
        self.assertEqual(visual.inspect(self.sample.root, "urp", POLICY)["outcome"], "Passed")

        self.sample.write({"restore": {key: scene_image(changed=1)}}, scenes=(scene,))
        row = visual.inspect(self.sample.root, "urp", POLICY)["rows"][0]
        self.assertEqual(row["steps"]["restore"]["outcome"], "Failed")
        self.assertEqual(row["steps"]["restore"]["different"], 0.001)

    def test_formal_image_review_uses_failed_pairs_and_checks_capture_hash(self):
        report = self.judge({"convert": {"A-0": scene_image(changed=2)}})
        receipt = self.sample.root / "visual-parity.json"
        receipt.write_text(json.dumps(report), encoding="utf-8")
        target = self.sample.root / "review"
        result = image_report.generate_formal_review(receipt, POLICY, target)
        self.assertEqual(len(result["pairs"]), 1)
        entry = result["pairs"][0]
        self.assertEqual((entry["step"], entry["rawDifferentPixels"]), ("convert", 2))
        self.assertEqual(visual.decode_png(target / entry["image"])[:2], (W * 3 + 8, H))
        self.assertEqual(entry["differenceRegions"]["children"], [{"bounds": [0, 0, 20, 25], "differentPixels": 2}])

        encode(self.sample.root / "captures/convert/A-0.png", scene_image(changed=3))
        target = self.sample.root / "tampered"
        result = image_report.generate_formal_review(receipt, POLICY, target)
        self.assertIsNone(result["pairs"][0]["image"])
        self.assertIn("fingerprint", result["pairs"][0]["reason"])

    def test_difference_search_keeps_nonempty_regions_on_both_sides(self):
        result = image_report.bisect_differences([(0, 0), (39, 24)], (0, 0, W, H))
        self.assertEqual(result["splitPixel"], 20)
        self.assertEqual(result["children"], [{"bounds": [0, 0, 20, 25], "differentPixels": 1},
                                              {"bounds": [20, 0, 20, 25], "differentPixels": 1}])

    def test_large_world_excludes_only_verified_thin_plate_flips_from_omni_steps(self):
        fixture = "a" * 64
        policy = dict(POLICY, largeWorldThinPlateSceneSha256=fixture)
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
        self.assertEqual(visual.large_world_order_only_pixels(standard, converted, red_only, blue_only, hidden, 16), 1)

    def test_water_evidence_requires_a_visible_surface_in_all_phases(self):
        key = "WaterEffectBuffers-0"
        image = scene_image()
        hidden = scene_image(uniform=True)
        self.sample.write({phase: {key: image} for phase in STEPS}, scenes=(visual.WATER_SCENE,))
        path = self.sample.root
        self.assertEqual(visual.inspect(path, "water", POLICY)["outcome"], "Unavailable")
        for phase in STEPS:
            encode(path / "captures" / (phase + "-water-hidden") / (key + ".png"), hidden)
            encode(path / "captures" / (phase + "-water-restored") / (key + ".png"), image)
        report = visual.inspect(path, "water", POLICY)
        self.assertEqual(report["outcome"], "Passed")
        self.assertEqual(report["waterSurface"]["outcome"], "Passed")
        encode(path / "captures/reenter-water-hidden" / (key + ".png"), image)
        report = visual.inspect(path, "water", POLICY)
        self.assertEqual(report["outcome"], "Failed")
        self.assertEqual(next(row["phase"] for row in report["waterSurface"]["rows"]
                              if row["outcome"] == "Failed"), "reenter")

    def test_shading_rate_background_cannot_pass_for_the_lod_grass(self):
        key = "LOD-0"
        image = scene_image()
        self.sample.write({phase: {key: image} for phase in STEPS}, scenes=(visual.LOD_SCENE,))
        path = self.sample.root
        self.assertEqual(visual.inspect(path, "shadingrate", POLICY)["outcome"], "Unavailable")
        for phase in STEPS:
            encode(path / "captures" / (phase + "-lod-hidden") / (key + ".png"), image)
            encode(path / "captures" / (phase + "-lod-restored") / (key + ".png"), image)
        report = visual.inspect(path, "shadingrate", POLICY)
        self.assertEqual(report["outcome"], "Failed")
        self.assertEqual(report["lodGrass"]["outcome"], "Failed")
        for phase in STEPS:
            encode(path / "captures" / (phase + "-lod-hidden") / (key + ".png"), scene_image(uniform=True))
        self.assertEqual(visual.inspect(path, "shadingrate", POLICY)["outcome"], "Passed")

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
