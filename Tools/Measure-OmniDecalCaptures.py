"""保存済みUnity EXR/PNGを読み、床内部と境界のOctaveStep差を分離する。Editorは使用しない。"""
from __future__ import annotations

import argparse
import hashlib
import json
from pathlib import Path
import struct

import numpy as np
from PIL import Image


def read_uncompressed_exr(path: Path) -> np.ndarray:
    """Unity OutputAsFloatの非圧縮scanline EXRだけを厳格に読み、RGBA/top-left配列を返す。"""
    data = path.read_bytes()
    magic, version = struct.unpack_from("<II", data)
    if magic != 20000630 or version != 2:
        raise ValueError(f"Unsupported EXR version: {path}")
    position, header = 8, {}
    while data[position]:
        end = data.index(0, position)
        name, position = data[position:end].decode(), end + 1
        end = data.index(0, position)
        kind, position = data[position:end].decode(), end + 1
        size = struct.unpack_from("<I", data, position)[0]
        position += 4
        header[name] = (kind, data[position:position + size])
        position += size
    if header["compression"][1] != b"\x00":
        raise ValueError(f"Only uncompressed EXR is supported: {path}")
    x0, y0, x1, y1 = struct.unpack("<4i", header["dataWindow"][1])
    if x0 != 0 or y0 != 0:
        raise ValueError(f"Unsupported dataWindow origin: {path}")
    width, height = x1 + 1, y1 + 1
    channel_data, channel_position, channels = header["channels"][1], 0, []
    while channel_data[channel_position]:
        end = channel_data.index(0, channel_position)
        name = channel_data[channel_position:end].decode()
        channel_position = end + 1
        pixel_type, linear, reserved, xs, ys = struct.unpack_from("<iB3sii", channel_data, channel_position)
        channel_position += 16
        if pixel_type != 2 or xs != 1 or ys != 1:
            raise ValueError(f"Unsupported EXR channel format: {path}")
        channels.append(name)
    if set(channels) != {"R", "G", "B", "A"}:
        raise ValueError(f"RGBA channels required: {path}")
    result = np.empty((height, width, 4), dtype=np.float32)
    seen = set()
    for offset in struct.unpack_from("<" + "Q" * height, data, position + 1):
        y, size = struct.unpack_from("<iI", data, offset)
        if y < 0 or y >= height or y in seen or size != width * 16:
            raise ValueError(f"Invalid scanline: {path}")
        seen.add(y)
        scanline = np.frombuffer(data, dtype="<f4", count=width * 4, offset=offset + 8).reshape(4, width)
        result[y] = scanline[[channels.index(name) for name in "RGBA"]].T
    if not np.isfinite(result).all():
        raise ValueError(f"Nonfinite image: {path}")
    return result


def erode(mask: np.ndarray, radius: int) -> np.ndarray:
    result = mask.copy()
    height, width = mask.shape
    for dy in range(-radius, radius + 1):
        for dx in range(-radius, radius + 1):
            shifted = np.zeros_like(mask)
            shifted[max(0, dy):min(height, height + dy), max(0, dx):min(width, width + dx)] = \
                mask[max(0, -dy):min(height, height - dy), max(0, -dx):min(width, width - dx)]
            result &= shifted
    return result


def metrics(first: np.ndarray, second: np.ndarray, mask: np.ndarray) -> dict:
    error = np.abs(first[:, :, :3] - second[:, :, :3])
    values = error.max(axis=2)[mask]
    if values.size == 0:
        raise ValueError("Empty comparison mask")
    return dict(samples=int(values.size), mean_rgb=float(error[mask].mean()),
                p99_max_channel=float(np.quantile(values, .99)), maximum=float(values.max()),
                pixels_gt_0p002=int((values > .002).sum()),
                pixels_gt_3_over_255=int((values > 3 / 255).sum()))


def analyze(directory: Path) -> dict:
    evidence_paths = []

    def load(name: str) -> np.ndarray:
        path = directory / name
        evidence_paths.append(path)
        return read_uncompressed_exr(path)

    def changed_region(mask: np.ndarray) -> dict:
        # PNGと同じ左上原点。範囲を記録するだけで物体や原因の分類はしない。
        ys, xs = np.nonzero(mask)
        return dict(pixels=int(xs.size), bounds_inclusive=None if xs.size == 0 else
                    dict(left=int(xs.min()), top=int(ys.min()), right=int(xs.max()), bottom=int(ys.max())))

    first = load("projectors-on-step-0.exr")
    second = load("projectors-on-step-1.exr")
    returned = load("projectors-on-step-2.exr")
    normals_a = load("projectors-on-step-0-normal-input.exr")[:, :, :3] * 2 - 1
    normals_b = load("projectors-on-step-1-normal-input.exr")[:, :, :3] * 2 - 1
    evidence_paths.append(directory / "projectors-on-step-0.png")
    png = np.asarray(Image.open(directory / "projectors-on-step-0.png").convert("RGB")) / 255
    tone = first[:, :, :3] / (1 + np.maximum(0, first[:, :, :3]))
    same_orientation = float(np.abs(tone - png).mean())
    flipped_orientation = float(np.abs(tone[::-1] - png).mean())
    if same_orientation >= .003 or same_orientation >= flipped_orientation:
        raise ValueError("EXR/PNG orientation or preview transform changed; do not reuse the ROI")
    lower = np.zeros(first.shape[:2], dtype=bool)
    lower[round(first.shape[0] * .59):] = True
    horizontal = lower & (normals_a[:, :, 1] > .99) & (normals_b[:, :, 1] > .99)
    interior = erode(horizontal, 4)
    if interior.sum() < 10000:
        raise ValueError("Horizontal surface is not visible")
    result = dict(directory=str(directory.resolve()),
                  scope="Offline normal-based horizontal-surface mask; not an object-ID/physical-depth acceptance proof.",
                  orientation_mae=same_orientation, flipped_orientation_mae=flipped_orientation,
                  lower_frame=metrics(first, second, lower),
                  horizontal_surface=metrics(first, second, horizontal),
                  horizontal_interior=metrics(first, second, interior),
                  horizontal_interior_return=metrics(first, returned, interior))
    main_depth = load("projectors-on-step-0-depth-input.exr")[:, :, 1]
    half_error = np.abs(main_depth - main_depth.astype(np.float16).astype(np.float32))[interior]
    result["depth_color_half_quantization"] = dict(median=float(np.median(half_error)),
        maximum=float(half_error.max()), fraction_gt_1e_minus5=float((half_error > 1e-5).mean()))
    off_first = load("projectors-off-step-0.exr")
    off_second = load("projectors-off-step-1.exr")
    off_returned = load("projectors-off-step-2.exr")
    off_normals_a = load("projectors-off-step-0-normal-input.exr")[:, :, :3] * 2 - 1
    off_normals_b = load("projectors-off-step-1-normal-input.exr")[:, :, :3] * 2 - 1
    common_interior = erode(horizontal & (off_normals_a[:, :, 1] > .99) &
                            (off_normals_b[:, :, 1] > .99), 4)
    on_changed = common_interior & (np.abs(first[:, :, :3] - second[:, :, :3]).max(axis=2) > 3 / 255)
    off_changed = common_interior & (np.abs(off_first[:, :, :3] - off_second[:, :, :3]).max(axis=2) > 3 / 255)
    result["projector_isolation"] = dict(
        scope="Identical normal-based ROI in on/off images. Residual overlap is evidence, not a cause classification.",
        on=metrics(first, second, common_interior), off=metrics(off_first, off_second, common_interior),
        off_return=metrics(off_first, off_returned, common_interior),
        on_large_difference=changed_region(on_changed), off_large_difference=changed_region(off_changed),
        overlap=changed_region(on_changed & off_changed), on_only=changed_region(on_changed & ~off_changed),
        off_only=changed_region(off_changed & ~on_changed))
    evidence_paths.append(directory / "metrics.txt")
    result["source_sha256"] = {path.name: hashlib.sha256(path.read_bytes()).hexdigest()
                               for path in evidence_paths}
    return result


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("directories", nargs="+", type=Path)
    parser.add_argument("--output", type=Path)
    args = parser.parse_args()
    results = [analyze(directory) for directory in args.directories]
    text = json.dumps(results, indent=2, ensure_ascii=False)
    if args.output:
        args.output.parent.mkdir(parents=True, exist_ok=True)
        args.output.write_text(text + "\n", encoding="utf-8")
    print(text)
