"""EarthToMoon2 の島の近景レイヤー(テクスチャ配列)を Poly Haven(CC0) の元データから作る。

出力(Assets/Omni/Demo/EarthToMoon2/Textures/Island):
- IslandDetailAlbedo.png: 層を縦に並べた 1024x(1024*層数)。RGB=アルベド(sRGB)、A=高さ(層ごとに0-1へ正規化)。
- IslandDetailSurface.png: 同じ並び。RG=法線XY(OpenGL, 0.5+0.5*n)、B=AO、A=滑らかさ(1-粗さ)。線形。
  どちらも TextureImporter の flipbook(行=層数)で Texture2DArray として取り込む。
- IslandLayers.json: 層ごとの線形平均アルベド・タイル周期(m)と、外洋の色(地球の昼画像の島付近)。
  シェーダーは近景の色を「平均1.0の輝度比」として島の遠景色へ掛けるため、この平均値が遠景と近景の一致の基準になる。
記録: ExternalData/EarthToMoon2/derived.manifest.json
"""
import hashlib
import json
from pathlib import Path

import numpy as np
from PIL import Image

ROOT = Path(__file__).resolve().parents[1]
SOURCE = ROOT / "ExternalData/EarthToMoon2/Originals/PolyHaven"
OUTPUT = ROOT / "Assets/Omni/Demo/EarthToMoon2/Textures/Island"
MANIFEST = ROOT / "ExternalData/EarthToMoon2/derived.manifest.json"
DAY = ROOT / "Assets/Omni/Demo/EarthToMoon2/Textures/Earth/EarthDay8k.jpg"
SCRIPT = "Tools/PrepareEarthToMoon2Island.py"
SIZE = 1024

# 層の順序はシェーダー(E2IslandSurface.hlsl)の添字と一致させる。
# 名前: (Poly Haven ID, 彩度倍率, 目標線形輝度, 色味RGB倍率, 滑らかさ倍率, タイル周期m)
LAYERS = [
    ("Sand", "coast_sand_01", 0.45, 0.40, (1.03, 1.00, 0.92), 1.0, 2),
    ("WetSand", "damp_beach_sand", 0.50, 0.16, (1.00, 1.00, 0.95), 1.6, 2),
    ("Basalt", "rock_face", 0.12, 0.07, (1.00, 1.00, 1.03), 1.0, 4),
    ("Coral", "coral_gravel", 0.25, 0.26, (1.02, 1.00, 0.94), 1.0, 2),
    ("Grass", "aerial_grass_rock", 1.10, 0.08, (0.45, 1.10, 0.50), 1.0, 4),
    ("Soil", "dry_ground_01", 0.90, 0.11, (1.10, 0.92, 0.78), 1.0, 2),
]
LUMA = np.array([0.2126, 0.7152, 0.0722], dtype=np.float64)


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


def to_srgb(linear):
    linear = np.clip(linear, 0, 1)
    return np.where(linear <= 0.0031308, linear * 12.92, 1.055 * linear ** (1 / 2.4) - 0.055)


def write_array_meta(path, srgb, rows):
    """flipbook(rows行x1列)の Texture2DArray として取り込む。既存.metaは上書きしない(GUIDを保つ)。"""
    meta = Path(str(path) + ".meta")
    if meta.exists():
        return
    relative = path.relative_to(ROOT).as_posix()
    lines = [
        "fileFormatVersion: 2", "guid: " + unity_guid(relative), "TextureImporter:",
        "  internalIDToNameTable: []", "  externalObjects: {}", "  serializedVersion: 13",
        "  mipmaps:", "    mipMapMode: 0", "    enableMipMap: 1", "    sRGBTexture: %d" % (1 if srgb else 0),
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
        array = np.asarray(Image.fromarray(array.astype(np.float32)).resize((SIZE, SIZE), Image.Resampling.LANCZOS), dtype=np.float64)
        return array
    return np.asarray(image.convert(mode).resize((SIZE, SIZE), Image.Resampling.LANCZOS), dtype=np.float64) / 255


def layer(source, saturation, target, tint, smooth_scale):
    folder = SOURCE / source
    linear = to_linear(load(folder, "*_diff_*", "RGB"))
    luminance = (linear @ LUMA)[..., None]
    linear = luminance + (linear - luminance) * saturation
    linear *= np.array(tint)
    linear *= target / max(1e-6, float((linear @ LUMA).mean()))
    linear = np.clip(linear, 0, 1)
    height = load(folder, "*_disp_*", "I")
    height = (height - height.min()) / max(1e-6, float(np.ptp(height)))
    normal = load(folder, "*_nor_gl_*", "RGB")
    arm = load(folder, "*_arm_*", "RGB")
    smooth = np.clip((1 - arm[..., 1]) * smooth_scale, 0, 1)
    albedo = np.dstack([to_srgb(linear), height])
    surface = np.dstack([normal[..., 0], normal[..., 1], arm[..., 0], smooth])
    return albedo, surface, linear.reshape(-1, 3).mean(0)


def ocean_color():
    """地球の昼画像(8k)で島(経度-150、緯度0)の周囲80x40画素の線形平均。外洋の見かけの反射率として使う。"""
    Image.MAX_IMAGE_PIXELS = None
    image = np.asarray(Image.open(DAY).convert("RGB"), dtype=np.float64) / 255
    u, v = int((-150 / 360 + 0.5) * image.shape[1]), image.shape[0] // 2
    return to_linear(image[v - 20:v + 20, u - 40:u + 40]).reshape(-1, 3).mean(0)


def main():
    OUTPUT.mkdir(parents=True, exist_ok=True)
    albedos, surfaces, entries_json = [], [], []
    for name, source, saturation, target, tint, smooth_scale, tile in LAYERS:
        albedo, surface, mean = layer(source, saturation, target, tint, smooth_scale)
        albedos.append(albedo)
        surfaces.append(surface)
        entries_json.append({"name": name, "source": source, "tileMeters": tile, "meanLinear": [round(float(c), 6) for c in mean]})
    # flipbookは上の行から層0になる。
    albedo_path = OUTPUT / "IslandDetailAlbedo.png"
    surface_path = OUTPUT / "IslandDetailSurface.png"
    # 開いているEditorが先に既定設定で取り込まないよう、.metaを画像より先に書く。
    write_array_meta(albedo_path, True, len(LAYERS))
    write_array_meta(surface_path, False, len(LAYERS))
    Image.fromarray(np.uint8(np.round(np.clip(np.vstack(albedos), 0, 1) * 255)), "RGBA").save(albedo_path, optimize=True)
    Image.fromarray(np.uint8(np.round(np.clip(np.vstack(surfaces), 0, 1) * 255)), "RGBA").save(surface_path, optimize=True)
    ocean = ocean_color()
    layers_path = OUTPUT / "IslandLayers.json"
    document = {"layers": entries_json, "oceanLinear": [round(float(c), 6) for c in ocean]}
    layers_path.write_text(json.dumps(document, indent=2) + "\n", encoding="utf-8", newline="\n")
    outputs = [
        (albedo_path, "polyhaven:" + ",".join(l[1] for l in LAYERS), "Texture2DArray flipbook %dx1, %d px, RGB albedo (sRGB, saturation/luminance/tint per LAYERS), A height" % (len(LAYERS), SIZE)),
        (surface_path, "polyhaven:" + ",".join(l[1] for l in LAYERS), "Texture2DArray flipbook %dx1, %d px, RG normal (GL), B AO, A smoothness" % (len(LAYERS), SIZE)),
        (layers_path, "polyhaven+nasa:earth-day-bmng-200407", "layer linear mean albedo and tile period; ocean linear color near lon -150 lat 0"),
    ]
    entries = [{"path": p.relative_to(ROOT).as_posix(), "bytes": p.stat().st_size, "sha256": sha256(p), "source": s,
                "processing": d, "script": SCRIPT} for p, s, d in outputs]
    manifest = {"schemaVersion": 1, "files": []}
    if MANIFEST.exists():
        manifest = json.loads(MANIFEST.read_text(encoding="utf-8"))
    manifest["files"] = [e for e in manifest.get("files", []) if e.get("script") != SCRIPT] + entries
    MANIFEST.write_text(json.dumps(manifest, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")
    for entry in entries_json:
        print(entry["name"], entry["meanLinear"])
    print("ocean", document["oceanLinear"], "bytes", sum(e["bytes"] for e in entries))


if __name__ == "__main__":
    main()
