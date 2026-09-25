"""EarthToMoon2のWebGPU版のHUDで使う日本語フォントを作る。

ブラウザにはOSのフォントがないため、WebGPU版のHUD(日本語字幕)は同梱したフォントで描く。
手元のNoto Sans JP(可変フォント、SIL Open Font License 1.1)から太さ400(Regular)の静的フォントを作り、
HUDに出うる文字(ASCII、かな、全角記号と、EarthToMoon2の実行時コード・設定・Timelineに現れる文字)だけに絞る。
使い方: python Tools/Build-EarthToMoon2HudFont.py [--source <NotoSansJP-VF.ttf>]
必要: fonttools(pip install fonttools)
出力: Assets/Omni/Demo/EarthToMoon2/UI/Fonts/EarthToMoon2HudJP.ttf と、同じフォルダーのOFL.txt(ライセンス)。
"""
import argparse
import glob
import hashlib
import json
import os
import re
import sys

from fontTools import subset
from fontTools.ttLib import TTFont
from fontTools.varLib import instancer

PROJECT = os.path.abspath(os.path.join(os.path.dirname(__file__), '..'))
DEMO = os.path.join(PROJECT, 'Assets', 'Omni', 'Demo', 'EarthToMoon2')
OUTPUT = os.path.join(DEMO, 'UI', 'Fonts', 'EarthToMoon2HudJP.ttf')
UNICODE_ESCAPE = re.compile(r'\\u([0-9a-fA-F]{4})')
STRING_LITERAL = re.compile(r'"((?:[^"\\]|\\.)*)"')


def collect_characters():
    """HUDに出うる文字を集める。コードは文字列リテラルだけ、資産は全文(YAMLの\\uXXXXを戻す)から拾う。"""
    characters = set(chr(code) for code in range(0x20, 0x7F))
    # かなと全角の記号・数字・英字は、文言を後で変えても欠けないよう丸ごと入れる。
    for low, high in ((0x3000, 0x30FF), (0xFF01, 0xFF5E)):
        characters.update(chr(code) for code in range(low, high + 1))
    characters.update('·×÷°±→←↑↓…“”‘’')
    for path in glob.glob(os.path.join(DEMO, 'Runtime', '**', '*.cs'), recursive=True):
        with open(path, encoding='utf-8') as handle:
            for literal in STRING_LITERAL.findall(handle.read()):
                characters.update(literal)
    patterns = [os.path.join(DEMO, 'Configuration', '*.asset'), os.path.join(DEMO, 'Timeline', '*.playable')]
    for pattern in patterns:
        for path in glob.glob(pattern):
            with open(path, encoding='utf-8', errors='replace') as handle:
                text = UNICODE_ESCAPE.sub(lambda match: chr(int(match.group(1), 16)), handle.read())
            characters.update(ch for ch in text if ord(ch) > 0x7F)
    characters.discard('\ufffd')
    return characters


def name_record(font, name_id):
    record = font['name'].getName(name_id, 3, 1, 0x409)
    return str(record) if record is not None else ''


def write_license(font, folder):
    copyright_notice = name_record(font, 0)
    with open(os.path.join(os.path.dirname(__file__), 'EarthToMoon2HudFont.OFL.txt'), encoding='utf-8') as handle:
        license_text = handle.read()
    with open(os.path.join(folder, 'OFL.txt'), 'w', encoding='utf-8', newline='\n') as handle:
        handle.write('EarthToMoon2HudJP.ttf is a subset of Noto Sans JP (weight 400 instance).\n')
        handle.write(copyright_notice + '\n\n')
        handle.write(license_text)


def record_manifest(source, version, characters):
    """生成物の台帳(ExternalData/EarthToMoon2/derived.manifest.json)の、このスクリプトの行だけを書き換える。"""
    manifest = os.path.join(PROJECT, 'ExternalData', 'EarthToMoon2', 'derived.manifest.json')
    script = 'Tools/Build-EarthToMoon2HudFont.py'
    digest = hashlib.sha256()
    with open(OUTPUT, 'rb') as handle:
        digest.update(handle.read())
    entry = {
        'path': os.path.relpath(OUTPUT, PROJECT).replace(os.sep, '/'),
        'bytes': os.path.getsize(OUTPUT),
        'sha256': digest.hexdigest(),
        'source': 'Noto Sans JP ({}, SIL Open Font License 1.1) from {}'.format(version, os.path.basename(source)),
        'processing': 'variable font instanced at wght=400, subset to {} HUD characters'.format(characters),
        'script': script,
    }
    document = {'schemaVersion': 1, 'generatedBy': script, 'files': [entry]}
    if os.path.exists(manifest):
        with open(manifest, encoding='utf-8') as handle:
            previous = json.load(handle)
        document['files'] = [item for item in previous.get('files', []) if item['script'] != script] + [entry]
    with open(manifest, 'w', encoding='utf-8', newline='\n') as handle:
        handle.write(json.dumps(document, ensure_ascii=False, indent=2) + '\n')


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument('--source', default=r'C:\Windows\Fonts\NotoSansJP-VF.ttf')
    arguments = parser.parse_args()
    font = TTFont(arguments.source)
    if 'SIL Open Font License' not in name_record(font, 13):
        sys.exit('[EarthToMoon2フォント] 元のフォントがSIL Open Font Licenseではありません: ' + arguments.source)
    if 'fvar' in font:
        font = instancer.instantiateVariableFont(font, {'wght': 400})
    # 保存時刻をheadへ書き込まない(同じ入力から同じファイルを作り、台帳のsha256で変化を見分けるため)。
    font.recalcTimestamp = False
    characters = collect_characters()
    cmap = font.getBestCmap()
    missing = sorted(ch for ch in characters if ord(ch) not in cmap and not ch.isspace())
    options = subset.Options()
    options.layout_features = ['*']
    options.name_IDs = ['*']
    options.notdef_outline = True
    subsetter = subset.Subsetter(options)
    subsetter.populate(text=''.join(sorted(characters)))
    subsetter.subset(font)
    os.makedirs(os.path.dirname(OUTPUT), exist_ok=True)
    font.save(OUTPUT)
    write_license(font, os.path.dirname(OUTPUT))
    size = os.path.getsize(OUTPUT)
    record_manifest(arguments.source, name_record(TTFont(arguments.source), 5), len(characters))
    print('[EarthToMoon2フォント] 文字{}個、グリフ{}個、{:.0f}KBを書きました: {}'.format(
        len(characters), len(font.getGlyphOrder()), size / 1024, OUTPUT))
    if missing:
        print('[EarthToMoon2フォント] 元のフォントにない文字: ' + ''.join(missing))


if __name__ == '__main__':
    main()
