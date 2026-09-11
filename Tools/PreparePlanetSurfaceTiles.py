"""正距円筒カラーをTexture2DArray向けの決定的なタイルへ変換する。"""
from __future__ import annotations

import argparse
import hashlib
import json
from datetime import datetime, timezone
from pathlib import Path

from PIL import Image


def file_sha256(path: Path) -> str:
    digest = hashlib.sha256()
    with path.open("rb") as stream:
        for block in iter(lambda: stream.read(1024 * 1024), b""):
            digest.update(block)
    return digest.hexdigest()


def wrapped_band(image: Image.Image, x_start: int, width: int, y_start: int, height: int) -> Image.Image:
    """経度をwrapし、緯度を極の画素でclampした領域を返す。"""
    result = Image.new("RGB", (width, height))
    source_y0 = max(0, y_start)
    source_y1 = min(image.height, y_start + height)
    destination_y = source_y0 - y_start

    cursor = 0
    source_x = x_start % image.width
    while cursor < width:
        count = min(width - cursor, image.width - source_x)
        part = image.crop((source_x, source_y0, source_x + count, source_y1))
        result.paste(part, (cursor, destination_y))
        cursor += count
        source_x = 0

    if destination_y > 0:
        north = result.crop((0, destination_y, width, destination_y + 1))
        result.paste(north.resize((width, destination_y)), (0, 0))
    bottom = destination_y + source_y1 - source_y0
    if bottom < height:
        south = result.crop((0, bottom - 1, width, bottom))
        result.paste(south.resize((width, height - bottom)), (0, bottom))
    return result


def build(args: argparse.Namespace) -> dict:
    source = args.input.resolve()
    output = args.output.resolve()
    output.mkdir(parents=True, exist_ok=True)
    inner = args.tile_size - args.gutter * 2
    if inner <= 0:
        raise ValueError("gutterがtile sizeの半分以上です。")
    effective = (args.columns * inner, args.rows * inner)
    source_hash = file_sha256(source)
    expected = {
        "schema": 1,
        "source": str(source),
        "sourceSha256": source_hash,
        "columns": args.columns,
        "rows": args.rows,
        "tileSize": args.tile_size,
        "gutter": args.gutter,
        "innerTileSize": inner,
        "effectiveResolution": list(effective),
        "colorEncoding": "8-bit sRGB RGB; runtime target is block-compressed",
        "rowConvention": "tile y=0 is south; PNG row 0 is north within each tile",
        "namePattern": "tile_y{y:02d}_x{x:02d}.png",
    }
    manifest_path = output / "manifest.json"
    tile_count = args.columns * args.rows
    existing = sorted(output.glob("tile_y*_x*.png"))
    if manifest_path.exists() and len(existing) == tile_count:
        old = json.loads(manifest_path.read_text(encoding="utf-8"))
        if all(old.get(key) == value for key, value in expected.items()):
            expected["createdUtc"] = old.get("createdUtc")
            expected["tileCount"] = tile_count
            expected["totalBytes"] = sum(path.stat().st_size for path in existing)
            return expected

    with Image.open(source) as opened:
        image = opened.convert("RGB")
        if image.size != effective:
            image = image.resize(effective, Image.Resampling.LANCZOS)
        for tile_y in range(args.rows):
            source_y = image.height - (tile_y + 1) * inner
            for tile_x in range(args.columns):
                tile = wrapped_band(
                    image,
                    tile_x * inner - args.gutter,
                    args.tile_size,
                    source_y - args.gutter,
                    args.tile_size,
                )
                destination = output / f"tile_y{tile_y:02d}_x{tile_x:02d}.png"
                tile.save(destination, format="PNG", optimize=False, compress_level=6)

    tiles = sorted(output.glob("tile_y*_x*.png"))
    if len(tiles) != tile_count:
        raise RuntimeError(f"タイル数が不正です: {len(tiles)} / {tile_count}")
    expected["createdUtc"] = datetime.now(timezone.utc).isoformat()
    expected["tileCount"] = tile_count
    expected["totalBytes"] = sum(path.stat().st_size for path in tiles)
    manifest_path.write_text(
        json.dumps(expected, ensure_ascii=False, indent=2),
        encoding="utf-8",
    )
    return expected


def main() -> None:
    parser = argparse.ArgumentParser()
    parser.add_argument("--input", type=Path, required=True)
    parser.add_argument("--output", type=Path, required=True)
    parser.add_argument("--columns", type=int, default=16)
    parser.add_argument("--rows", type=int, default=8)
    parser.add_argument("--tile-size", type=int, default=1024)
    parser.add_argument("--gutter", type=int, default=2)
    result = build(parser.parse_args())
    print(json.dumps(result, ensure_ascii=False))


if __name__ == "__main__":
    main()
