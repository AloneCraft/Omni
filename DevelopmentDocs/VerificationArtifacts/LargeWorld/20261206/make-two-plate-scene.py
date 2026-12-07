"""Create a two-plate scene from the original, unconverted LargeWorld scene."""

import argparse
from pathlib import Path
import re


KEEP = {
    'Main Camera', 'Directional Light', 'PrecisionProbe',
    'Red_5e4_1e-6', 'Blue_5e4_1e-6',
}
DOCUMENT = re.compile(r'(?m)^--- !u!(\d+) &(-?\d+)\b')
LOCAL_REFERENCE = re.compile(r'\{fileID: (-?\d+)\}')
CHILD_OR_ROOT = re.compile(r'(?m)^  - \{fileID: (-?\d+)\}\n')


def reduce_scene(text):
    matches = list(DOCUMENT.finditer(text))
    if not matches:
        raise ValueError('Expected a Unity text scene')
    if re.search(r'(?m)^  m_Name: RadialBakeBinding$', text):
        raise ValueError('Use the unconverted scene so Omni can bake the reduced hierarchy')
    docs = {
        match[2]: (match[1], text[match.start():matches[i + 1].start() if i + 1 < len(matches) else len(text)])
        for i, match in enumerate(matches)
    }
    selected = set()
    found = set()
    for file_id, (kind, body) in docs.items():
        if kind != '1':
            continue
        name = re.search(r'(?m)^  m_Name: (.+)$', body)
        if not name or name[1] not in KEEP:
            continue
        if name[1] in found:
            raise ValueError(f'Duplicate object: {name[1]}')
        found.add(name[1])
        selected.add(file_id)
        components = re.findall(r'component: \{fileID: (-?\d+)\}', body)
        selected.update(components)
    if found != KEEP:
        raise ValueError(f'Missing scene objects: {sorted(KEEP - found)}')
    selected.update(file_id for file_id, (kind, _) in docs.items() if kind in {'29', '104', '157', '196', '1660057539'})
    output = [text[:matches[0].start()]]
    for file_id, (kind, body) in docs.items():
        if file_id not in selected:
            continue
        if kind in {'4', '1660057539'}:
            body = CHILD_OR_ROOT.sub(lambda item: item[0] if item[1] in selected else '', body)
            body = re.sub(r'(?m)^  m_Children:\n(?!  - )', '  m_Children: []\n', body)
        missing = set(LOCAL_REFERENCE.findall(body)) - selected - {'0'}
        if missing:
            raise ValueError(f'Dangling local references in {file_id}: {sorted(missing)}')
        output.append(body)
    return ''.join(output)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('source', type=Path)
    parser.add_argument('destination', type=Path)
    args = parser.parse_args()
    reduced = reduce_scene(args.source.read_text(encoding='utf-8-sig'))
    with args.destination.open('x', encoding='utf-8', newline='\n') as stream:
        stream.write(reduced)


if __name__ == '__main__':
    main()
