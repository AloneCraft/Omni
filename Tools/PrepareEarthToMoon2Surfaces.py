"""EarthToMoon2 の構造物用 PBR テクスチャを、Poly Haven(CC0) の元データと手続き生成から作る。

URP Lit(Radial Lit生成物)の入力形式へ詰め替える。
- Albedo: sRGB。部位の色調へ合わせて彩度・明度を調整する(調整値は下の表に固定)。
- Normal: OpenGL形式(nor_gl)のまま。Unityのノーマルマップとして取り込む。
- Mask: R=金属度, G=AO, B=0, A=滑らかさ(1-粗さ)。_MetallicGlossMap と _OcclusionMap(G)に同じ画像を使う。
記録: ExternalData/EarthToMoon2/derived.manifest.json
"""
import hashlib
import json
from pathlib import Path

import numpy as np
from PIL import Image

ROOT = Path(__file__).resolve().parents[1]
SOURCE = ROOT / "ExternalData/EarthToMoon2/Originals/PolyHaven"
OUTPUT = ROOT / "Assets/Omni/Demo/EarthToMoon2/Textures/Structures"
MANIFEST = ROOT / "ExternalData/EarthToMoon2/derived.manifest.json"
SCRIPT = "Tools/PrepareEarthToMoon2Surfaces.py"

# 名前: (Poly Haven ID, 彩度倍率, 目標平均明度0-255, 色味RGB倍率, 滑らかさ倍率)
MATERIALS = {
    "HullPanel": ("painted_metal_shutter", 0.25, 190, (1.00, 1.00, 1.02), 1.10),
    "StructuralSteel": ("metal_plate_02", 0.20, 120, (0.98, 1.00, 1.03), 1.00),
    "DarkMetal": ("metal_plate", 0.30, 55, (1.00, 1.00, 1.04), 1.00),
    "Concrete": ("concrete_floor_01", 0.45, 150, (1.00, 1.00, 1.00), 0.90),
    "Asphalt": ("worn_asphalt", 0.40, 62, (1.00, 1.00, 1.02), 0.90),
    "AccentBlue": ("blue_metal_plate", 1.10, 70, (1.00, 1.00, 1.00), 1.00),
}


def unity_guid(relative):
    return hashlib.md5(("EarthToMoon2:" + relative).encode("utf-8")).hexdigest()


def sha256(path):
    digest = hashlib.sha256()
    with open(path, "rb") as stream:
        for chunk in iter(lambda: stream.read(1 << 20), b""):
            digest.update(chunk)
    return digest.hexdigest()


def write_meta(path, kind):
    """kind: albedo(sRGB) / normal(ノーマルマップ) / mask(線形)。既存.metaは上書きしない。"""
    meta = Path(str(path) + ".meta")
    if meta.exists():
        return
    relative = path.relative_to(ROOT).as_posix()
    srgb = 1 if kind == "albedo" else 0
    texture_type = 1 if kind == "normal" else 0
    lines = [
        "fileFormatVersion: 2", "guid: " + unity_guid(relative), "TextureImporter:",
        "  internalIDToNameTable: []", "  externalObjects: {}", "  serializedVersion: 13",
        "  mipmaps:", "    mipMapMode: 0", "    enableMipMap: 1", "    sRGBTexture: %d" % srgb,
        "    linearTexture: 0", "    fadeOut: 0", "    borderMipMap: 0", "    mipMapsPreserveCoverage: 0",
        "    alphaTestReferenceValue: 0.5", "    mipMapFadeDistanceStart: 1", "    mipMapFadeDistanceEnd: 3",
        "  bumpmap:", "    convertToNormalMap: 0", "    externalNormalMap: 0", "    heightScale: 0.25",
        "    normalMapFilter: 0", "    flipGreenChannel: 0",
        "  isReadable: 0", "  streamingMipmaps: 1", "  streamingMipmapsPriority: 0", "  vTOnly: 0",
        "  ignoreMipmapLimit: 0", "  grayScaleToAlpha: 0", "  generateCubemap: 6", "  cubemapConvolution: 0",
        "  seamlessCubemap: 0", "  textureFormat: 1", "  maxTextureSize: 2048",
        "  textureSettings:", "    serializedVersion: 2", "    filterMode: 2", "    aniso: 8", "    mipBias: 0",
        "    wrapU: 0", "    wrapV: 0", "    wrapW: 0",
        "  nPOTScale: 1", "  lightmap: 0", "  compressionQuality: 50", "  spriteMode: 0",
        "  alphaUsage: %d" % (1 if kind == "mask" else 0), "  alphaIsTransparency: 0",
        "  textureType: %d" % texture_type, "  textureShape: 1", "  singleChannelComponent: 0",
        "  swizzle: 50462976", "  platformSettings:",
    ]
    for target, size, compression, overridden in (("DefaultTexturePlatform", 2048, 2, 0), ("Standalone", 2048, 2, 1), ("WebGL", 1024, 1, 1)):
        lines += [
            "  - serializedVersion: 4", "    buildTarget: " + target, "    maxTextureSize: %d" % size,
            "    resizeAlgorithm: 0", "    textureFormat: -1", "    textureCompression: %d" % compression,
            "    compressionQuality: 100", "    crunchedCompression: 0", "    allowsAlphaSplitting: 0",
            "    overridden: %d" % overridden, "    ignorePlatformSupport: 0", "    androidETC2FallbackOverride: 0",
            "    forceMaximumCompressionQuality_BC6H_BC7: 0",
        ]
    lines += ["  userData: ", "  assetBundleName: ", "  assetBundleVariant: ", ""]
    meta.write_text("\n".join(lines), encoding="utf-8", newline="\n")


def adjust_albedo(image, saturation, target, tint):
    rgb = np.asarray(image.convert("RGB"), dtype=np.float32)
    luminance = (rgb @ np.array([0.2126, 0.7152, 0.0722], dtype=np.float32))[..., None]
    rgb = luminance + (rgb - luminance) * saturation
    rgb *= target / max(1.0, float(luminance.mean()))
    rgb *= np.array(tint, dtype=np.float32)
    return Image.fromarray(np.uint8(np.clip(rgb, 0, 255)))


def carbon_ribbon(size=1024):
    """一方向炭素繊維テープ。縦(v)方向に走る繊維と、数本ごとの束のむらを持つ決定的な手続き生成。"""
    rng = np.random.default_rng(20260924)
    u = np.arange(size, dtype=np.float32) / size
    fibers = rng.normal(0, 1, size).astype(np.float32)
    kernel = np.exp(-np.linspace(-2, 2, 9) ** 2)
    fibers = np.convolve(np.concatenate([fibers[-8:], fibers, fibers[:8]]), kernel / kernel.sum(), mode="same")[8:-8]
    bundles = 0.5 + 0.5 * np.sin(u * np.pi * 2 * 48 + rng.normal(0, 0.3, size).cumsum() * 0.02)
    profile = 0.6 * fibers / (np.abs(fibers).max() + 1e-6) + 0.4 * (bundles - 0.5)
    height = np.tile(profile[None, :], (size, 1))
    along = rng.normal(0, 1, (size // 16, size)).astype(np.float32)
    along = np.asarray(Image.fromarray(along).resize((size, size), Image.Resampling.BICUBIC))
    height += 0.08 * along
    albedo = 18 + 10 * (height - height.min()) / (np.ptp(height) + 1e-6)
    albedo_rgb = np.stack([albedo * 0.98, albedo, albedo * 1.04], axis=2)
    dx = np.gradient(height, axis=1) * 6.0
    dy = np.gradient(height, axis=0) * 6.0
    length = np.sqrt(dx * dx + dy * dy + 1)
    normal = np.stack([-dx / length, dy / length, 1 / length], axis=2)
    smooth = np.clip(0.62 + 0.15 * (height - height.mean()) / (height.std() + 1e-6), 0, 1)
    mask = np.stack([np.zeros_like(smooth), np.ones_like(smooth), np.zeros_like(smooth), smooth], axis=2)
    return (Image.fromarray(np.uint8(np.clip(albedo_rgb, 0, 255))),
            Image.fromarray(np.uint8(np.clip(normal * 0.5 + 0.5, 0, 1) * 255)),
            Image.fromarray(np.uint8(np.clip(mask * 255, 0, 255)), "RGBA"))


def main():
    OUTPUT.mkdir(parents=True, exist_ok=True)
    outputs = []
    for name, (source, saturation, target, tint, smooth_scale) in MATERIALS.items():
        folder = SOURCE / source
        diff = Image.open(next(folder.glob("*_diff_*")))
        nor = Image.open(next(folder.glob("*_nor_gl_*"))).convert("RGB")
        arm = np.asarray(Image.open(next(folder.glob("*_arm_*"))).convert("RGB"), dtype=np.float32) / 255
        albedo_path = OUTPUT / (name + "_Albedo.jpg")
        adjust_albedo(diff, saturation, target, tint).save(albedo_path, quality=95, subsampling=0)
        normal_path = OUTPUT / (name + "_Normal.png")
        nor.save(normal_path, optimize=True)
        smooth = np.clip((1 - arm[..., 1]) * smooth_scale, 0, 1)
        mask = np.stack([arm[..., 2], arm[..., 0], np.zeros_like(smooth), smooth], axis=2)
        mask_path = OUTPUT / (name + "_Mask.png")
        Image.fromarray(np.uint8(np.round(mask * 255)), "RGBA").save(mask_path, optimize=True)
        for path, kind in ((albedo_path, "albedo"), (normal_path, "normal"), (mask_path, "mask")):
            write_meta(path, kind)
            outputs.append((path, "polyhaven:" + source, "%s; saturation=%s target=%s tint=%s smoothScale=%s" % (kind, saturation, target, tint, smooth_scale)))
    albedo, normal, mask = carbon_ribbon()
    for image, suffix, kind, fmt in ((albedo, "_Albedo.png", "albedo", "PNG"), (normal, "_Normal.png", "normal", "PNG"), (mask, "_Mask.png", "mask", "PNG")):
        path = OUTPUT / ("CarbonRibbon" + suffix)
        image.save(path, optimize=True)
        write_meta(path, kind)
        outputs.append((path, "procedural", "unidirectional carbon tape, seed 20260924, %s" % kind))

    entries = [{"path": p.relative_to(ROOT).as_posix(), "bytes": p.stat().st_size, "sha256": sha256(p), "source": s,
                "processing": d, "script": SCRIPT} for p, s, d in outputs]
    document = {"schemaVersion": 1, "files": []}
    if MANIFEST.exists():
        document = json.loads(MANIFEST.read_text(encoding="utf-8"))
    document["files"] = [e for e in document.get("files", []) if e.get("script") != SCRIPT] + entries
    MANIFEST.write_text(json.dumps(document, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")
    print("files=%d bytes=%d" % (len(entries), sum(e["bytes"] for e in entries)))


if __name__ == "__main__":
    main()
