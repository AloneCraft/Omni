import hashlib
import json
from pathlib import Path
import struct
import tempfile
import unittest
import zlib

from validate_recording import validate


def chunk(kind, payload):
    return (struct.pack(">I", len(payload)) + kind + payload +
            struct.pack(">I", zlib.crc32(kind + payload)))


def png(width=2):
    return (b"\x89PNG\r\n\x1a\n" +
            chunk(b"IHDR", struct.pack(">IIBBBBB", width, 1, 8, 2, 0, 0, 0)) +
            chunk(b"IDAT", zlib.compress(b"\x00" * (1 + width * 3))) + chunk(b"IEND", b""))


class RecordingTests(unittest.TestCase):
    def setUp(self):
        temporary = tempfile.TemporaryDirectory()
        self.addCleanup(temporary.cleanup)
        self.root = Path(temporary.name)
        self.standard = self.write_lane("standard")
        self.radial = self.write_lane("radial")

    def write_lane(self, name):
        lane = self.root / name
        lane.mkdir()
        payload = png()
        frames = []
        for tick in range(4, 7):
            original = lane / f"{tick}.png"
            original.write_bytes(payload)
            frames.append({"tick": tick, "png": original.name,
                           "pngSha256": hashlib.sha256(payload).hexdigest(),
                           "simulationSha256": f"{tick:064x}", "cameraSha256": f"{tick + 1:064x}"})
        data = {"schemaVersion": 1, "lane": name, "state": "complete",
                "coreSha256": "3" * 64, "frames": frames,
                "contract": {"firstTick": 4, "lastTick": 6, "width": 2, "height": 1,
                             "fixedDeltaSeconds": 0.02, "warmupTicks": 3, "seed": 7,
                             "replaySha256": "0" * 64, "inputSha256": "1" * 64,
                             "unityRevision": "6000.6.8f1 (237b6593792b)", "urpSha256": "2" * 64,
                             "route": "paired-projects"}}
        path = lane / "recording.json"
        path.write_text(json.dumps(data), encoding="utf-8")
        return path

    def modify(self, manifest, change):
        data = json.loads(manifest.read_text(encoding="utf-8"))
        change(data)
        manifest.write_text(json.dumps(data), encoding="utf-8")

    def require_unavailable(self, reason):
        result = validate(self.standard, self.radial)
        self.assertEqual(result["status"], "Unavailable")
        self.assertIn(reason, result["reason"])

    def test_complete_pair_is_comparable_without_a_pixel_verdict(self):
        result = validate(self.standard, self.radial)
        self.assertEqual(result["status"], "Comparable")
        self.assertEqual(result["pixelVerdict"], "NotRun")

    def test_tick_missing_on_both_sides_is_unavailable(self):
        for manifest in (self.standard, self.radial):
            self.modify(manifest, lambda lane: lane["frames"].pop(1))
        self.require_unavailable("missing or extra frames")

    def test_duplicate_tick_is_unavailable(self):
        self.modify(self.radial, lambda lane: lane["frames"][1].update(tick=4))
        self.require_unavailable("missing, duplicate or out-of-order")

    def test_camera_or_state_mismatch_is_unavailable(self):
        for field in ("cameraSha256", "simulationSha256"):
            with self.subTest(field=field):
                original = self.radial.read_bytes()
                self.modify(self.radial, lambda lane: lane["frames"][1].update({field: "0" * 64}))
                self.require_unavailable("differs at tick 5")
                self.radial.write_bytes(original)

    def test_resolution_mismatch_is_unavailable(self):
        (self.radial.parent / "5.png").write_bytes(png(width=3))
        self.require_unavailable("resolution mismatch")

    def test_aborted_recording_is_unavailable(self):
        self.modify(self.radial, lambda lane: lane.update(state="aborted"))
        self.require_unavailable("recording is incomplete")

    def test_partial_png_is_unavailable_even_if_hash_matches(self):
        payload = png()[:-12]
        (self.radial.parent / "5.png").write_bytes(payload)
        self.modify(self.radial, lambda lane: lane["frames"][1].update(
            pngSha256=hashlib.sha256(payload).hexdigest()))
        self.require_unavailable("invalid PNG")

    def test_reused_image_path_is_unavailable(self):
        self.modify(self.radial, lambda lane: lane["frames"][1].update(png="4.png"))
        self.require_unavailable("image escapes recording or is reused")


if __name__ == "__main__":
    unittest.main()
