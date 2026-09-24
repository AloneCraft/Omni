"""EarthToMoon2 の月面の近景レイヤー(テクスチャ配列)を Poly Haven(CC0) の元データから作る。

月面の素材は色のばらつきが小さく(標準偏差 0.3〜1.6%)、質感は法線と高さにある。そのため色は持たず、
「平均 1 の輝度比」だけを持つ。LunarSurfaceLit は遠景の月面画像(LROC)にこの比を掛けるので、遠景と近景の明るさが一致する。

出力(Assets/Omni/Demo/EarthToMoon2/Textures/Moon):
- MoonDetailA.png: 層を縦に並べた 1024x(1024*層数)。R=輝度比/2、G=高さ(層ごとに0-1)、B=AO、A=1。線形。
- MoonDetailN.png: 同じ並び。RG=法線XY(OpenGL, 0.5+0.5*n)、B=0.5、A=1。線形。
  どちらも TextureImporter の flipbook(行=層数)で Texture2DArray として取り込む。
- MoonLayers.json: 層ごとのタイル周期(m)と、元画像の縦横比。
記録: ExternalData/EarthToMoon2/derived.manifest.json
"""
import hashlib
import json
from pathlib import Path

import numpy as np
from PIL import Image

ROOT = Path(__file__).resolve().parents[1]
SOURCE = ROOT / "ExternalData/EarthToMoon2/Originals/PolyHaven"
OUTPUT = ROOT / "Assets/Omni/Demo/EarthToMoon2/Textures/Moon"
MANIFEST = ROOT / "ExternalData/EarthToMoon2/derived.manifest.json"
SCRIPT = "Tools/PrepareEarthToMoon2Moon.py"
SIZE = 1024
LUMA = np.array([0.2126, 0.7152, 0.0722])

# 層の順序はシェーダー(Common/E2LunarSurface.hlsl)の添字と一致させる。
# 名前: (Poly Haven ID, タイル周期m(横))
LAYERS = [
    ("Regolith", "moon_01", 3.0),
    ("Fine", "moon_flat_macro_01", 0.6),
    ("Dusted", "moon_dusted_02", 2.0),
    ("Footprints", "moon_footprints_01", 2.0),
    ("Track", "moon_track_01", 2.0),
]


def unity_guid(relative):
    return hashlib.md5(("EarthToMoon2:" + relative).encode("utf-8")).hexdigest()


def sha256(path):
    digest = hashlib.sha256()
    with open(path, "rb") as stream:
        for chunk in iter(lambda: stream.read(1 << 20), b""):
            digest.update(chunk)
    return digest.hexdigest()


def to_linear(srgb):
    return np.where(srgb <= 0.04045, srgb / 12.92, ((srgb + 0.055) / 1.055) ** 2.4)


def write_array_meta(path, rows):
    """flipbook(rows行x1列)の線形 Texture2DArray として取り込む。既存.metaは上書きしない(GUIDを保つ)。"""
    meta = Path(str(path) + ".meta")
    if meta.exists():
        return
    relative = path.relative_to(ROOT).as_posix()
    lines = [
        "fileFormatVersion: 2", "guid: " + unity_guid(relative), "TextureImporter:",
        "  internalIDToNameTable: []", "  externalObjects: {}", "  serializedVersion: 13",
        "  mipmaps:", "    mipMapMode: 0", "    enableMipMap: 1", "    sRGBTexture: 0",
        "    linearTexture: 0", "    fadeOut: 0", "    borderMipMap: 0", "    mipMapsPreserveCoverage: 0",
        "    alphaTestReferenceValue: 0.5", "    mipMapFadeDistanceStart: 1", "    mipMapFadeDistanceEnd: 3",
        "  bumpmap:", "    convertToNormalMap: 0", "    externalNormalMap: 0", "    heightScale: 0.25",
        "    normalMapFilter: 0", "    flipGreenChannel: 0",
        "  isReadable: 0", "  streamingMipmaps: 0", "  streamingMipmapsPriority: 0", "  vTOnly: 0",
        "  ignoreMipmapLimit: 0", "  grayScaleToAlpha: 0", "  generateCubemap: 6", "  cubemapConvolution: 0",
        "  seamlessCubemap: 0", "  textureFormat: 1", "  maxTextureSize: 8192",
        "  textureSettings:", "    serializedVersion: 2", "    filterMode: 2", "    aniso: 8", "    mipBias: 0",
        "    wrapU: 0", "    wrapV: 0", "    wrapW: 0",
        "  nPOTScale: 1", "  lightmap: 0", "  compressionQuality: 50", "  spriteMode: 0",
        "  alphaUsage: 1", "  alphaIsTransparency: 0",
        "  textureType: 0", "  textureShape: 4", "  singleChannelComponent: 0",
        "  flipbookRows: %d" % rows, "  flipbookColumns: 1",
        "  swizzle: 50462976", "  platformSettings:",
    ]
    for target, size, compression, overridden in (("DefaultTexturePlatform", 8192, 2, 0), ("Standalone", 8192, 2, 1), ("WebGL", 4096, 1, 1)):
        lines += [
            "  - serializedVersion: 4", "    buildTarget: " + target, "    maxTextureSize: %d" % size,
            "    resizeAlgorithm: 0", "    textureFormat: -1", "    textureCompression: %d" % compression,
            "    compressionQuality: 100", "    crunchedCompression: 0", "    allowsAlphaSplitting: 0",
            "    overridden: %d" % overridden, "    ignorePlatformSupport: 0", "    androidETC2FallbackOverride: 0",
            "    forceMaximumCompressionQuality_BC6H_BC7: 0",
        ]
    lines += ["  userData: ", "  assetBundleName: ", "  assetBundleVariant: ", ""]
    meta.write_text("\n".join(lines), encoding="utf-8", newline="\n")


def load(folder, pattern, mode):
    image = Image.open(next(folder.glob(pattern)))
    if mode == "I":
        array = np.asarray(image, dtype=np.float64)
        if array.ndim == 3:
            array = array[..., 0]
        return np.asarray(Image.fromarray(array.astype(np.float32)).resize((SIZE, SIZE), Image.Resampling.LANCZOS), dtype=np.float64)
    return np.asarray(image.convert(mode).resize((SIZE, SIZE), Image.Resampling.LANCZOS), dtype=np.float64) / 255


def layer(source):
    folder = SOURCE / source
    aspect = Image.open(next(folder.glob("*_diff_*"))).size
    luminance = to_linear(load(folder, "*_diff_*", "RGB")) @ LUMA
    ratio = luminance / max(1e-6, float(luminance.mean()))
    height = load(folder, "*_disp_*", "I")
    height = (height - height.min()) / max(1e-6, float(np.ptp(height)))
    normal = load(folder, "*_nor_gl_*", "RGB")
    arm = load(folder, "*_arm_*", "RGB")
    a = np.dstack([np.clip(ratio / 2, 0, 1), height, arm[..., 0], np.ones_like(height)])
    n = np.dstack([normal[..., 0], normal[..., 1], np.full_like(height, 0.5), np.ones_like(height)])
    return a, n, aspect[1] / aspect[0], float(ratio.std())


def main():
    OUTPUT.mkdir(parents=True, exist_ok=True)
    arrays_a, arrays_n, entries = [], [], []
    for name, source, tile in LAYERS:
        a, n, aspect, spread = layer(source)
        arrays_a.append(a)
        arrays_n.append(n)
        entries.append({"name": name, "source": source, "tileMeters": tile, "aspect": round(aspect, 4), "ratioStd": round(spread, 4)})
    path_a = OUTPUT / "MoonDetailA.png"
    path_n = OUTPUT / "MoonDetailN.png"
    # 開いているEditorが先に既定設定で取り込まないよう、.metaを画像より先に書く。
    write_array_meta(path_a, len(LAYERS))
    write_array_meta(path_n, len(LAYERS))
    Image.fromarray(np.uint8(np.round(np.clip(np.vstack(arrays_a), 0, 1) * 255)), "RGBA").save(path_a, optimize=True)
    Image.fromarray(np.uint8(np.round(np.clip(np.vstack(arrays_n), 0, 1) * 255)), "RGBA").save(path_n, optimize=True)
    layers_path = OUTPUT / "MoonLayers.json"
    layers_path.write_text(json.dumps({"layers": entries}, indent=2) + "\n", encoding="utf-8", newline="\n")
    outputs = [
        (path_a, "Texture2DArray flipbook %dx1, %d px, R luminance ratio/2, G height, B AO" % (len(LAYERS), SIZE)),
        (path_n, "Texture2DArray flipbook %dx1, %d px, RG normal (GL)" % (len(LAYERS), SIZE)),
        (layers_path, "layer tile period and aspect"),
    ]
    source = "polyhaven:" + ",".join(l[1] for l in LAYERS)
    records = [{"path": p.relative_to(ROOT).as_posix(), "bytes": p.stat().st_size, "sha256": sha256(p), "source": source,
                "processing": d, "script": SCRIPT} for p, d in outputs]
    manifest = {"schemaVersion": 1, "files": []}
    if MANIFEST.exists():
        manifest = json.loads(MANIFEST.read_text(encoding="utf-8"))
    manifest["files"] = [e for e in manifest.get("files", []) if e.get("script") != SCRIPT] + records
    MANIFEST.write_text(json.dumps(manifest, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")
    for entry in entries:
        print(entry)
    print("bytes", sum(r["bytes"] for r in records))


if __name__ == "__main__":
    main()
