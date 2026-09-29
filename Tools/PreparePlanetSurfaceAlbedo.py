"""月面カラーの全球テクスチャ（LrocGlobal4k.png）を、NASA LROC画像から作る。

入力: ExternalData/EarthToMoon/NASA/Prepared/lroc-color-8k.png（Tools/PrepareEarthToMoonData.py が作る）
出力: Assets/Omni/Demo/PlanetSurface/Textures/LrocGlobal4k.png（PlanetSurfaceの月面基礎データ）
"""
from pathlib import Path
from PIL import Image

root = Path(__file__).resolve().parents[1]
source = root / "ExternalData/EarthToMoon/NASA/Prepared"
output = root / "Assets/Omni/Demo/PlanetSurface/Textures"
output.mkdir(parents=True, exist_ok=True)
Image.open(source / "lroc-color-8k.png").resize((4096, 2048), Image.Resampling.LANCZOS).save(output / "LrocGlobal4k.png")
print("wrote", output / "LrocGlobal4k.png", flush=True)
