"""Validate the pairing and original PNGs of a standard/radial recording."""

import argparse
import hashlib
import json
import math
from pathlib import Path
import re
import struct
import zlib


SHA256 = re.compile(r"[0-9a-f]{64}")
PNG_HEADER = b"\x89PNG\r\n\x1a\n\x00\x00\x00\x0dIHDR"
CONTRACT_FIELDS = ("firstTick", "lastTick", "width", "height", "fixedDeltaSeconds",
                   "warmupTicks", "seed", "replaySha256", "inputSha256",
                   "unityRevision", "urpSha256", "route")


def require(condition, message):
    if not condition:
        raise ValueError(message)


def is_hash(value):
    return isinstance(value, str) and SHA256.fullmatch(value) is not None


def valid_png(data, width, height):
    if len(data) < 45 or not data.startswith(PNG_HEADER):
        return False
    if struct.unpack_from(">II", data, 16) != (width, height):
        return False
    offset = 8
    has_image_data = False
    while offset + 12 <= len(data):
        length, kind = struct.unpack_from(">I4s", data, offset)
        end = offset + 8 + length
        if end + 4 > len(data):
            return False
        if zlib.crc32(data[offset + 4:end]) != struct.unpack_from(">I", data, end)[0]:
            return False
        if kind == b"IEND":
            return length == 0 and has_image_data and end + 4 == len(data)
        has_image_data |= kind == b"IDAT" and length > 0
        offset = end + 4
    return False


def load_lane(manifest, expected_lane):
    with manifest.open(encoding="utf-8-sig") as stream:
        lane = json.load(stream)
    require(type(lane["schemaVersion"]) is int and lane["schemaVersion"] == 1,
            "Unsupported recording schema.")
    require(lane["lane"] == expected_lane, f"Expected {expected_lane} recording.")
    require(lane["state"] == "complete", f"{expected_lane} recording is incomplete.")
    contract = lane["contract"]
    require(set(contract) == set(CONTRACT_FIELDS), "Recording contract fields differ.")
    for field in ("firstTick", "lastTick", "width", "height", "warmupTicks", "seed"):
        require(type(contract[field]) is int, f"{field} must be an integer.")
    require(0 <= contract["firstTick"] <= contract["lastTick"] and contract["warmupTicks"] >= 0,
            "Invalid tick interval or warmup.")
    require(contract["width"] > 0 and contract["height"] > 0, "Invalid resolution.")
    step = contract["fixedDeltaSeconds"]
    require(type(step) in (int, float) and step > 0 and math.isfinite(step),
            "Fixed time step must be positive and finite.")
    for field in ("replaySha256", "inputSha256", "urpSha256"):
        require(is_hash(contract[field]), f"Invalid {field}.")
    require(isinstance(contract["unityRevision"], str) and contract["unityRevision"].strip(),
            "Unity revision is missing.")
    require(contract["route"] in ("same-editor-mesh", "paired-projects"),
            "Unrecognized capture route.")
    if expected_lane == "radial":
        require(is_hash(lane["coreSha256"]), "Candidate Core SHA-256 is missing.")
    return lane


def verified_frames(lane, manifest):
    contract = lane["contract"]
    root = manifest.parent.resolve()
    first, last = contract["firstTick"], contract["lastTick"]
    width, height = contract["width"], contract["height"]
    frames = lane["frames"]
    require(isinstance(frames, list) and len(frames) == last - first + 1,
            f"{lane['lane']}: missing or extra frames in ticks {first}..{last}.")
    seen = set()
    for tick, frame in enumerate(frames, first):
        require(type(frame["tick"]) is int and frame["tick"] == tick,
                f"{lane['lane']}: missing, duplicate or out-of-order tick {tick}.")
        require(is_hash(frame["simulationSha256"]) and is_hash(frame["cameraSha256"]),
                f"{lane['lane']}: missing synchronization evidence at tick {tick}.")
        relative = Path(frame["png"])
        require(not relative.is_absolute() and relative.suffix.lower() == ".png",
                f"{lane['lane']}: invalid original image path at tick {tick}.")
        path = (root / relative).resolve()
        require(path.is_relative_to(root) and path not in seen,
                f"{lane['lane']}: image escapes recording or is reused at tick {tick}.")
        seen.add(path)
        data = path.read_bytes()
        require(valid_png(data, width, height),
                f"{lane['lane']}: invalid PNG or resolution mismatch at tick {tick}.")
        require(hashlib.sha256(data).hexdigest() == frame["pngSha256"],
                f"{lane['lane']}: original PNG hash differs at tick {tick}.")
        yield (frame["simulationSha256"], frame["cameraSha256"]), path


def validate(standard_manifest, radial_manifest):
    try:
        standard = load_lane(standard_manifest, "standard")
        radial = load_lane(radial_manifest, "radial")
        contract = standard["contract"]
        require(contract == radial["contract"], "The recording contracts differ.")
        standard_frames = verified_frames(standard, standard_manifest)
        radial_frames = verified_frames(radial, radial_manifest)
        for tick, (left, right) in enumerate(zip(standard_frames, radial_frames, strict=True),
                                             contract["firstTick"]):
            require(left[0] == right[0], f"Simulation state or camera differs at tick {tick}.")
            require(left[1] != right[1], f"Both lanes refer to the same original at tick {tick}.")
        return {"status": "Comparable", "firstTick": contract["firstTick"],
                "lastTick": contract["lastTick"], "route": contract["route"],
                "coreSha256": radial["coreSha256"], "pixelVerdict": "NotRun"}
    except (KeyError, TypeError, ValueError, OverflowError, OSError) as error:
        return {"status": "Unavailable", "reason": str(error)}


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("standard", type=Path)
    parser.add_argument("radial", type=Path)
    args = parser.parse_args()
    result = validate(args.standard, args.radial)
    print(json.dumps(result, ensure_ascii=False, indent=2))
    raise SystemExit(0 if result["status"] == "Comparable" else 2)
