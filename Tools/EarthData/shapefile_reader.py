"""標準ライブラリだけで、zip の中の Shapefile（.shp と .dbf）を展開せずに流し読みする。

- 折れ線 (3, 13, 23) と多角形 (5, 15, 25) を読む。Z／M の値は捨てる。
- 境界箱が範囲と重ならないレコードは、点列を解釈せずに飛ばす。
- .dbf は範囲内のレコードの番号だけを取り出す。
"""
import struct
import zipfile

_POLY_TYPES = (3, 5, 13, 15, 23, 25)


def find_member(zf, suffix):
    for n in zf.namelist():
        if n.lower().endswith(suffix):
            return n
    raise KeyError(suffix)


def _read_exact(f, n):
    b = f.read(n)
    while len(b) < n:
        more = f.read(n - len(b))
        if not more:
            break
        b += more
    return b


def iter_shp(zf, member, bbox=None):
    """(レコード番号 0 始まり, 境界箱, 部品ごとの点列の一覧) を順に返す。

    bbox = (経度最小, 緯度最小, 経度最大, 緯度最大)。重ならないレコードは返さない。
    点列は [(lon, lat), ...] のリスト。
    """
    with zf.open(member) as f:
        head = _read_exact(f, 100)
        code, = struct.unpack('>i', head[:4])
        if code != 9994:
            raise ValueError('Shapefile ではない')
        idx = -1
        while True:
            rh = _read_exact(f, 8)
            if len(rh) < 8:
                break
            _num, words = struct.unpack('>ii', rh)
            body = _read_exact(f, words * 2)
            idx += 1
            if len(body) < 4:
                continue
            st, = struct.unpack('<i', body[:4])
            if st not in _POLY_TYPES:
                continue
            xmin, ymin, xmax, ymax = struct.unpack('<4d', body[4:36])
            if bbox is not None and (xmax < bbox[0] or xmin > bbox[2] or ymax < bbox[1] or ymin > bbox[3]):
                continue
            nparts, npts = struct.unpack('<ii', body[36:44])
            parts = struct.unpack('<%di' % nparts, body[44:44 + 4 * nparts])
            p0 = 44 + 4 * nparts
            flat = struct.unpack('<%dd' % (2 * npts), body[p0:p0 + 16 * npts])
            pts = list(zip(flat[0::2], flat[1::2]))
            ends = list(parts[1:]) + [npts]
            yield idx, (xmin, ymin, xmax, ymax), [pts[a:b] for a, b in zip(parts, ends)]


def read_dbf_rows(zf, member, wanted, encoding='utf-8'):
    """wanted（レコード番号の集合）の行だけを {番号: {項目名: 値}} で返す。

    項目名の一覧は戻り値の 2 番目。削除印のついた行も読む（番号をずらさないため）。
    """
    wanted = sorted(set(wanted))
    out = {}
    with zf.open(member) as f:
        h = _read_exact(f, 32)
        nrec, hlen, rlen = struct.unpack('<IHH', h[4:12])
        nfields = (hlen - 33) // 32
        fields = []
        for _ in range(nfields):
            d = _read_exact(f, 32)
            name = d[:11].split(b'\x00')[0].decode('ascii', 'replace')
            fields.append((name, chr(d[11]), d[16], d[17]))
        _read_exact(f, hlen - 32 - 32 * nfields)  # 終端 0x0D などを読み飛ばす
        pos = 0
        for w in wanted:
            skip = (w - pos) * rlen
            while skip > 0:
                got = f.read(min(skip, 1 << 22))
                if not got:
                    break
                skip -= len(got)
            rec = _read_exact(f, rlen)
            pos = w + 1
            row, o = {}, 1  # 先頭 1 バイトは削除印
            for name, ty, ln, dec in fields:
                raw = rec[o:o + ln]
                o += ln
                s = raw.decode(encoding, 'replace').strip('\x00 ')
                if ty in 'NF':
                    try:
                        row[name] = float(s) if (dec or ty == 'F' or '.' in s) else int(s)
                    except ValueError:
                        row[name] = None
                else:
                    row[name] = s
            out[w] = row
    return out, [x[0] for x in fields]


def open_zip(path):
    return zipfile.ZipFile(path)
