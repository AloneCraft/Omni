"""NASA月面データを上限付きで取得し、0N/0Eの試作データと来歴を保存する。"""
import hashlib
import json
import math
import os
from datetime import datetime, timezone
from pathlib import Path
from urllib.request import Request, urlopen

import numpy as np
from PIL import Image

ROOT = Path(__file__).resolve().parents[1]
BASE = ROOT / "ExternalData/EarthToMoon/NASA"
ORIGINAL = BASE / "Originals"
PREPARED = BASE / "Prepared"
for directory in (ORIGINAL, PREPARED):
    directory.mkdir(parents=True, exist_ok=True)
records = []


def file_sha256(path):
    """巨大なNASA原本をメモリへ全量展開せずに検証する。"""
    digest = hashlib.sha256()
    with path.open("rb") as source:
        while chunk := source.read(4 * 1024 * 1024):
            digest.update(chunk)
    return digest.hexdigest()


def acquire(url, filename, limit, byte_range=None):
    destination = ORIGINAL / filename
    headers = {"User-Agent": "Omni-Lunar-Prototype/0.1"}
    if byte_range is not None:
        headers["Range"] = f"bytes={byte_range[0]}-{byte_range[1]}"
    expected = None
    if byte_range is not None:
        expected = byte_range[1] - byte_range[0] + 1
    if not destination.exists():
        print(f"Downloading {filename}", flush=True)
        with urlopen(Request(url, headers=headers), timeout=120) as response:
            if byte_range is not None:
                content_range = response.headers.get("Content-Range", "")
                required = f"bytes {byte_range[0]}-{byte_range[1]}/1415577600"
                if response.status != 206 or content_range != required:
                    raise RuntimeError(f"Range rejected: {response.status} {content_range}")
            length = int(response.headers.get("Content-Length", "0"))
            if length > limit:
                raise RuntimeError(f"Download exceeds announced bound: {length}")
            temporary = destination.with_suffix(destination.suffix + ".part")
            total = 0
            with temporary.open("wb") as output:
                while True:
                    chunk = response.read(1024 * 1024)
                    if not chunk:
                        break
                    total += len(chunk)
                    if total > limit:
                        raise RuntimeError("Streaming download exceeds bound")
                    output.write(chunk)
            if (length and total != length) or (expected and total != expected):
                raise RuntimeError("Incomplete download")
            temporary.replace(destination)
    size = destination.stat().st_size
    if size > limit or (expected and size != expected):
        raise RuntimeError(f"Invalid cached size: {destination}")
    digest = file_sha256(destination)
    record = dict(url=url, path=str(destination.relative_to(ROOT)), bytes=size,
                  sha256=digest, acquiredUtc=datetime.fromtimestamp(destination.stat().st_mtime, timezone.utc).isoformat(),
                  rangeBytes=byte_range)
    records.append(record)
    return destination


svs = "https://svs.gsfc.nasa.gov/vis/a000000/a004700/a004720/"
color = acquire(svs + "lroc_color_16bit_srgb_8k.tif", "lroc_color_16bit_srgb_8k.tif", 250_000_000)
height = acquire(svs + "ldem_16.tif", "ldem_16.tif", 70_000_000)
high_resolution = os.environ.get("OMNI_LUNAR_HIGH_RES", "1") != "0"
high_color = None
high_height = None
if high_resolution:
    high_color = acquire(
        svs + "lroc_color_16bit_srgb_16k.tif",
        "lroc_color_16bit_srgb_16k.tif",
        960_000_000)
    # uint版は0.5m刻み・+10000mオフセットで、float版の半分の容量です。
    high_height = acquire(
        svs + "ldem_64_uint.tif",
        "ldem_64_uint.tif",
        540_000_000)
tile_base = "https://imbrium.mit.edu/DATA/SLDEM2015/TILES/FLOAT_IMG/"
bands = {}
rows, columns, count = 15360, 23040, 172
record_bytes = columns * 4
for hemisphere, latitude in (("N", "00N_30N"), ("S", "30S_00S")):
    for side, longitude in (("E", "000_045"), ("W", "315_360")):
        product = f"SLDEM2015_512_{latitude}_{longitude}_FLOAT"
        acquire(tile_base + product + ".LBL", product + ".LBL", 100_000)
        start = 0
        if hemisphere == "N":
            start = (rows - count) * record_bytes
        byte_range = (start, start + count * record_bytes - 1)
        path = acquire(tile_base + product + ".IMG", product + ".equator-band.bin", count * record_bytes, byte_range)
        band = np.fromfile(path, dtype="<f4").reshape(count, columns)
        if side == "W":
            bands[hemisphere + side] = band[:, -count:]
        else:
            bands[hemisphere + side] = band[:, :count]
regional = np.block([[bands["NW"], bands["NE"]], [bands["SW"], bands["SE"]]]) * 1000.0
if not np.isfinite(regional).all() or np.abs(regional).max() > 20_000:
    raise RuntimeError("Invalid SLDEM values or units")
regional.astype("<f4").tofile(PREPARED / "sldem-0n-0e-344x344-meters.raw")
global_height = np.asarray(Image.open(height), dtype=np.float32) * 1000.0
if global_height.shape != (2880, 5760) or not np.isfinite(global_height).all():
    raise RuntimeError("Unexpected global elevation data")
global_height.astype("<f4").tofile(PREPARED / "lola-5760x2880-meters.raw")
Image.open(color).convert("RGB").save(PREPARED / "lroc-color-8k.png", optimize=True)
anchor = float(regional[count-1:count+1, count-1:count+1].mean(dtype=np.float64))
manifest = dict(createdUtc=datetime.now(timezone.utc).isoformat(), anchorLatitude=0,
    anchorLongitude=0, referenceRadiusMeters=1737400, anchorElevationMeters=anchor,
    regionalDimensions=[344, 344], regionalPixelsPerDegree=512,
    regionalSampleSpacingMeters=1737400 * math.pi / 180 / 512,
    regionalExtentMeters=344 * 1737400 * math.pi / 180 / 512,
    regionalRows="north to south", regionalColumns="west to east; longitude wrap at zero",
    pixelRegistration="centers: longitude=(column-172+0.5)/512; latitude=(172-0.5-row)/512",
    elevationUnits="meters above 1737400 m reference sphere; source kilometer floats multiplied by 1000",
    colorProcessing="NASA 2025 CGI adjusted sRGB composite; 16K source is resampled to a 16x8, 2px-gutter, 8-bit sRGB tile set and packed into one block-compressed Unity Texture2DArray",
    highResolution=dict(enabled=high_resolution,
        color="lroc_color_16bit_srgb_16k.tif" if high_color else None,
        globalElevation="ldem_64_uint.tif" if high_height else None,
        elevationEncoding="unsigned 16-bit; meters = sample * 0.5 - 10000" if high_height else None,
        runtimePolicy="16K color uses the prepared Texture2DArray; 64 ppd elevation must use tiled loading and an LRU cache before runtime activation"),
    limits="SLDEM approximately 60m samples, typical vertical accuracy 3-4m; no measured microgeometry; no NAC/Quixel included",
    credit="NASA Scientific Visualization Studio / LROC / LOLA; SLDEM2015 Barker et al. (2016), Icarus 273, 346-355",
    sources=records,
    documentation=["https://svs.gsfc.nasa.gov/4720/", "https://svs.gsfc.nasa.gov/help/", "https://pgda.gsfc.nasa.gov/products/54"],
    rights="NASA SVS public domain unless individually noted; scientific attribution preserved; no third-party assets included")
(BASE / "manifest.json").write_text(json.dumps(manifest, ensure_ascii=False, indent=2), encoding="utf-8")
print(json.dumps({"downloadedBytes": sum(r["bytes"] for r in records), "anchorElevationMeters": anchor,
                  "regionalMinMaxMeters": [float(regional.min()), float(regional.max())]}, indent=2), flush=True)
