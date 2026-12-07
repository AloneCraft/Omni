"""Recompute the 450-pixel comparison chain from the preserved original PNGs."""
from argparse import ArgumentParser
import hashlib
import json
from pathlib import Path
from PIL import Image

parser = ArgumentParser(description=__doc__)
parser.add_argument("output", type=Path, help="New JSON output file")
args = parser.parse_args()
repo = Path(__file__).resolve().parents[4]
summary = json.loads(Path(__file__).with_name("summary.json").read_text(encoding="utf-8"))
paths = {name: repo / image["path"] for name, image in summary["images"].items()}
hashes = {name: hashlib.sha256(path.read_bytes()).hexdigest() for name, path in paths.items()}
for name, expected in summary["images"].items():
    if hashes[name] != expected["sha256"]:
        raise ValueError(f"Unexpected SHA-256 for {name}: {paths[name]}")

images = {name: Image.open(path).convert('RGBA') for name, path in paths.items()}
if any(im.size != (960, 540) for im in images.values()):
    raise ValueError('Unexpected original image dimensions')

def compare(a, b):
    over16 = different = maximum = 0
    for x, y in zip(images[a].getdata(), images[b].getdata()):
        delta = max(abs(x[i] - y[i]) for i in range(3))
        over16 += delta > 16
        different += x != y
        maximum = max(maximum, delta)
    return {'rgb_over_16': over16, 'max_rgb_difference': maximum, 'rgba_different': different}

pairs = [
    ('original_standard_near', 'original_omni_huge'),
    ('original_omni_near', 'original_omni_huge'),
    ('candidate13_omni_near', 'candidate13_omni_huge'),
    ('original_standard_near', 'product_standard_near'),
    ('product_standard_near', 'product_omni_near'),
    ('product_standard_near', 'product_omni_huge'),
    ('product_omni_near', 'product_omni_huge'),
]
result = {
    'scope': 'Recalculation of existing original PNGs; no Unity execution or new product acceptance.',
    'images': {name: {'path': summary['images'][name]['path'], 'sha256': hashes[name]}
               for name in paths},
    'comparisons': {a + '__' + b: compare(a, b) for a, b in pairs},
    'limitations': ['Separate process/time for original and candidate13 standard captures.',
                    'One Fantasy Kingdom scene; not SpeedTree 7/8, all sample scenes, or general LOD/billboard performance.'],
}
with args.output.open('x', encoding='utf-8') as stream:
    json.dump(result, stream, ensure_ascii=False, indent=2)
print(json.dumps(result['comparisons'], indent=2))
