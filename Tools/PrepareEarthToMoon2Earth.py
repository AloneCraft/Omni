"""EarthToMoon2 の地球表示用テクスチャと低周波標高を、NASA 元データから決定的に生成する。

入力: ExternalData/EarthToMoon2/Originals/NASA/（Tools/Get-EarthToMoon2Original.py で取得・検証）
出力: Assets/Omni/Demo/EarthToMoon2/Textures/Earth/ と Data/
記録: ExternalData/EarthToMoon2/derived.manifest.json（sha256・寸法・加工条件）

座標は全て正距円筒（x=0 が経度-180、y=0 が北緯90、画素中心登録）で、PlanetSurface の
lon=((x+0.5)/width-0.5)*2π, lat=(0.5-(y+0.5)/height)*π と一致する。
"""
import hashlib
import json
from pathlib import Path

import numpy as np
from PIL import Image

Image.MAX_IMAGE_PIXELS = None
ROOT = Path(__file__).resolve().parents[1]
SOURCE = ROOT / "ExternalData/EarthToMoon2/Originals/NASA"
TEXTURES = ROOT / "Assets/Omni/Demo/EarthToMoon2/Textures/Earth"
DATA = ROOT / "Assets/Omni/Demo/EarthToMoon2/Data"
MANIFEST = ROOT / "ExternalData/EarthToMoon2/derived.manifest.json"
WIDTH, HEIGHT = 8192, 4096
HEIGHT_WIDTH, HEIGHT_ROWS = 2880, 1440
# NASA Earth Observatory の GEBCO 8bit 陸標高画像は 0〜6400m を 0〜255 へ線形に割り当てた表示用データとして扱う。
# 海面下は 0。地球の表面LODでは陸の起伏(軌道からの陰影)にだけ使い、海岸線は陸マスクで決める。
ELEVATION_METERS_PER_STEP = 6400.0 / 255.0


def sha256(path):
    digest = hashlib.sha256()
    with open(path, "rb") as stream:
        for chunk in iter(lambda: stream.read(1 << 20), b""):
            digest.update(chunk)
    return digest.hexdigest()


def resize(image, size):
    return image.resize(size, Image.Resampling.LANCZOS)


def unity_guid(relative):
    """アセットパスから決定的なGUIDを作り、再生成してもScene参照が切れないようにする。"""
    return hashlib.md5(("EarthToMoon2:" + relative).encode("utf-8")).hexdigest()


def write_texture_meta(path, srgb, single_channel, standalone_max, webgl_max):
    """TextureImporterの.metaを未作成時だけ書く。既存.metaはGUIDと手動調整を保つため上書きしない。"""
    meta = Path(str(path) + ".meta")
    if meta.exists():
        return
    relative = path.relative_to(ROOT).as_posix()
    texture_type = 10 if single_channel else 0
    lines = [
        "fileFormatVersion: 2",
        "guid: " + unity_guid(relative),
        "TextureImporter:",
        "  internalIDToNameTable: []",
        "  externalObjects: {}",
        "  serializedVersion: 13",
        "  mipmaps:",
        "    mipMapMode: 0",
        "    enableMipMap: 1",
        "    sRGBTexture: %d" % (1 if srgb else 0),
        "    linearTexture: 0",
        "    fadeOut: 0",
        "    borderMipMap: 0",
        "    mipMapsPreserveCoverage: 0",
        "    alphaTestReferenceValue: 0.5",
        "    mipMapFadeDistanceStart: 1",
        "    mipMapFadeDistanceEnd: 3",
        "  bumpmap:",
        "    convertToNormalMap: 0",
        "    externalNormalMap: 0",
        "    heightScale: 0.25",
        "    normalMapFilter: 0",
        "    flipGreenChannel: 0",
        "  isReadable: 0",
        "  streamingMipmaps: 1",
        "  streamingMipmapsPriority: 0",
        "  vTOnly: 0",
        "  ignoreMipmapLimit: 0",
        "  grayScaleToAlpha: 0",
        "  generateCubemap: 6",
        "  cubemapConvolution: 0",
        "  seamlessCubemap: 0",
        "  textureFormat: 1",
        "  maxTextureSize: 2048",
        "  textureSettings:",
        "    serializedVersion: 2",
        "    filterMode: 2",
        "    aniso: 8",
        "    mipBias: 0",
        "    wrapU: 0",
        "    wrapV: 1",
        "    wrapW: 1",
        "  nPOTScale: 1",
        "  lightmap: 0",
        "  compressionQuality: 50",
        "  spriteMode: 0",
        "  alphaUsage: 0",
        "  alphaIsTransparency: 0",
        "  textureType: %d" % texture_type,
        "  textureShape: 1",
        "  singleChannelComponent: 1",
        "  swizzle: 50462976",
        "  platformSettings:",
    ]
    for target, size, compression, overridden in (("DefaultTexturePlatform", standalone_max, 2, 0), ("Standalone", standalone_max, 2, 1), ("WebGL", webgl_max, 1, 1)):
        lines += [
            "  - serializedVersion: 4",
            "    buildTarget: " + target,
            "    maxTextureSize: %d" % size,
            "    resizeAlgorithm: 0",
            "    textureFormat: -1",
            "    textureCompression: %d" % compression,
            "    compressionQuality: 100",
            "    crunchedCompression: 0",
            "    allowsAlphaSplitting: 0",
            "    overridden: %d" % overridden,
            "    ignorePlatformSupport: 0",
            "    androidETC2FallbackOverride: 0",
            "    forceMaximumCompressionQuality_BC6H_BC7: 0",
        ]
    lines += ["  userData: ", "  assetBundleName: ", "  assetBundleVariant: ", ""]
    meta.write_text("\n".join(lines), encoding="utf-8", newline="\n")


def write_text_meta(path):
    meta = Path(str(path) + ".meta")
    if meta.exists():
        return
    relative = path.relative_to(ROOT).as_posix()
    body = "fileFormatVersion: 2\nguid: %s\nTextScriptImporter:\n  externalObjects: {}\n  userData: \n  assetBundleName: \n  assetBundleVariant: \n" % unity_guid(relative)
    meta.write_text(body, encoding="utf-8", newline="\n")


def main():
    TEXTURES.mkdir(parents=True, exist_ok=True)
    DATA.mkdir(parents=True, exist_ok=True)
    outputs = []

    day = resize(Image.open(SOURCE / "world.topo.bathy.200407.3x21600x10800.jpg").convert("RGB"), (WIDTH, HEIGHT))
    path = TEXTURES / "EarthDay8k.jpg"
    day.save(path, quality=95, subsampling=0)
    write_texture_meta(path, True, False, 8192, 2048)
    outputs.append((path, "earth-day-bmng-200407", "Lanczos 21600x10800 -> 8192x4096, JPEG q95 4:4:4, sRGB"))

    night = resize(Image.open(SOURCE / "BlackMarble_2016_3km.jpg").convert("RGB"), (WIDTH, HEIGHT))
    path = TEXTURES / "EarthNight8k.jpg"
    night.save(path, quality=95, subsampling=0)
    write_texture_meta(path, True, False, 8192, 2048)
    outputs.append((path, "earth-night-blackmarble-2016", "Lanczos 13500x6750 -> 8192x4096, JPEG q95 4:4:4, sRGB emission"))

    clouds = Image.open(SOURCE / "cloud_combined_8192.tif").convert("L")
    if clouds.size != (WIDTH, HEIGHT):
        clouds = resize(clouds, (WIDTH, HEIGHT))
    path = TEXTURES / "EarthClouds8k.png"
    clouds.save(path, optimize=True)
    write_texture_meta(path, False, True, 8192, 2048)
    outputs.append((path, "earth-clouds-bm", "RGB -> luminance coverage 8192x4096, PNG L8 linear coverage"))

    elevation = Image.open(SOURCE / "gebco_08_rev_elev_21600x10800.png").convert("L")
    raw = np.asarray(elevation, dtype=np.uint8)
    land = (raw > 0).astype(np.float32)
    # 陸マスクは面積平均で縮小し、海岸線の画素を0〜1の被覆率として残す。
    mask = Image.fromarray(np.uint8(np.round(land * 255))).resize((WIDTH, HEIGHT), Image.Resampling.BOX)
    path = TEXTURES / "EarthLandMask8k.png"
    mask.save(path, optimize=True)
    write_texture_meta(path, False, True, 8192, 2048)
    outputs.append((path, "earth-elevation-gebco08", "land = elevation step > 0; BOX area coverage 21600x10800 -> 8192x4096, PNG L8 linear"))

    meters = Image.fromarray(raw.astype(np.float32) * ELEVATION_METERS_PER_STEP).resize((HEIGHT_WIDTH, HEIGHT_ROWS), Image.Resampling.BOX)
    heights = np.asarray(meters, dtype="<f4")
    path = DATA / "earth-gebco08-2880x1440-meters.bytes"
    heights.tofile(path)
    write_text_meta(path)
    outputs.append((path, "earth-elevation-gebco08", "meters = step * 6400/255 (sea = 0); BOX 21600x10800 -> 2880x1440; little-endian float32, rows north to south"))

    # 地上アンカー(緯度0・経度-150)が外洋であることを生成時に確認する。
    x = int((-150 + 180) / 360 * WIDTH)
    y = HEIGHT // 2
    window = np.asarray(mask)[y - 64:y + 64, x - 64:x + 64]
    if window.max() != 0:
        raise SystemExit("anchor window contains land; island placement assumption broken")

    entries = []
    for path, source, processing in outputs:
        entries.append({
            "path": path.relative_to(ROOT).as_posix(),
            "bytes": path.stat().st_size,
            "sha256": sha256(path),
            "source": source,
            "processing": processing,
            "script": "Tools/PrepareEarthToMoon2Earth.py",
        })
    document = {"schemaVersion": 1, "generatedBy": "Tools/PrepareEarthToMoon2Earth.py", "files": entries}
    if MANIFEST.exists():
        previous = json.loads(MANIFEST.read_text(encoding="utf-8"))
        keep = [e for e in previous.get("files", []) if e["script"] != "Tools/PrepareEarthToMoon2Earth.py"]
        document["files"] = keep + entries
    MANIFEST.write_text(json.dumps(document, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")
    for entry in entries:
        print("%-70s %10d" % (entry["path"], entry["bytes"]))


if __name__ == "__main__":
    main()
