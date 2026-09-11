"""512m試作の表示用カラーと、観測形状ではない決定的な法線を生成する。"""
import json
from pathlib import Path
import numpy as np
from PIL import Image

root = Path(__file__).resolve().parents[1]
source = root / "ExternalData/EarthToMoon/NASA/Prepared"
output = root / "Assets/Scenes/Demo/Earth to Moon/SurfaceTrial/Textures"
output.mkdir(parents=True, exist_ok=True)
Image.open(source / "lroc-color-8k.png").resize((4096, 2048), Image.Resampling.LANCZOS).save(output / "LrocGlobal4k.png")
size = 4096
axis = (np.arange(size, dtype=np.float32) + .5) / size * 512 - 256
global_color = np.asarray(Image.open(output / "LrocGlobal4k.png"), dtype=np.float32)
# NASA画像の画素中心を合わせて、同じ0度子午線から双線形補間する。
lon = axis / 1737400 * 180 / np.pi
lat = -lon
u = (lon / 360 + .5) * 4096 - .5
v = (.5 - lat / 180) * 2048 - .5
ix = np.floor(u).astype(int); iy = np.floor(v).astype(int)
fx = (u - ix)[None, :, None]; fy = (v - iy)[:, None, None]
color = ((1-fy) * ((1-fx)*global_color[iy[:,None], ix] + fx*global_color[iy[:,None], ix+1])
         + fy * ((1-fx)*global_color[(iy+1)[:,None], ix] + fx*global_color[(iy+1)[:,None], ix+1]))
Image.fromarray(np.uint8(np.clip(color, 0, 255))).save(output / "LandingColor.png")
del color, global_color
rng = np.random.default_rng(20260911)
height = np.zeros((size, size), dtype=np.float32)
for samples, amplitude in ((64,.09),(256,.035),(1024,.012),(4096,.003)):
    noise = rng.normal(0, 1, (samples, samples)).astype(np.float32)
    enlarged = np.asarray(Image.fromarray(noise).resize((size,size), Image.Resampling.BICUBIC))
    height += enlarged * amplitude
# 512m外周の法線は平坦へ戻し、周辺の粗い全球表示へ接続する。
fade = np.clip((256-np.maximum(np.abs(axis[:,None]),np.abs(axis[None,:]))) / 32, 0, 1)
height *= fade * fade * (3-2*fade)
dy, dx = np.gradient(height, 512/size)
length = np.sqrt(dx*dx + dy*dy + 1)
normal = np.stack((-dx/length, dy/length, 1/length), axis=2)
Image.fromarray(np.uint8(np.clip(normal*.5+.5,0,1)*255)).save(output / "LandingSyntheticNormal.png")
report = dict(sizeMeters=512, normalResolution=size, normalTexelMeters=512/size, seed=20260911,
              description="Synthetic multiscale normal only; not observed NAC topography; fixed 0N/0E coordinates",
              globalRuntimeResolution=[4096,2048], edgeFadeMeters=32, globalHeightApplied=False,
              absoluteElevationApplied=False, elevationDecision="Gate C: -718.4874m anchor offset pending; prototype uses relative SLDEM and explicit facility/edge blends")
(source.parent / "surface-trial.json").write_text(json.dumps(report,indent=2),encoding="utf-8")
print(json.dumps(report), flush=True)
