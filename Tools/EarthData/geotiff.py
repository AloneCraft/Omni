"""標準ライブラリだけで GeoTIFF（タイル／ストリップ、非圧縮・Deflate、predictor 1/2/3）を読む。

Copernicus GLO-30 の COG（float32、Deflate、predictor 3、1024 四方のタイル）を想定する。
BigTIFF は未対応（classic TIFF のみ）。
"""
import struct
import zlib
from array import array
from itertools import accumulate

# TIFF のデータ型 -> (バイト数, struct の書式)
_TYPES = {1: (1, 'B'), 2: (1, 's'), 3: (2, 'H'), 4: (4, 'I'), 5: (8, 'II'), 6: (1, 'b'),
          7: (1, 'B'), 8: (2, 'h'), 9: (4, 'i'), 10: (8, 'ii'), 11: (4, 'f'), 12: (8, 'd'),
          16: (8, 'Q'), 17: (8, 'q')}

COMPRESSION_NAMES = {1: '非圧縮', 5: 'LZW', 7: 'JPEG', 8: 'Deflate(zlib)', 32946: 'Deflate(旧)',
                     34925: 'LZMA', 50000: 'ZSTD'}


class GeoTiff:
    """最初の IFD（原寸画像）だけを扱う。"""

    def __init__(self, path):
        self.path = path
        self._f = open(path, 'rb')
        head = self._f.read(8)
        if head[:2] == b'II':
            self.bo = '<'
        elif head[:2] == b'MM':
            self.bo = '>'
        else:
            raise ValueError('TIFF ではない: ' + path)
        magic, off = struct.unpack(self.bo + 'HI', head[2:8])
        if magic != 42:
            raise ValueError('classic TIFF 以外は未対応 (magic=%d)' % magic)
        self.tags = self._read_ifd(off)
        t = self.tags
        self.width = t[256][0]
        self.height = t[257][0]
        self.bits = t[258][0]
        self.compression = t.get(259, [1])[0]
        self.predictor = t.get(317, [1])[0]
        self.spp = t.get(277, [1])[0]
        self.sample_format = t.get(339, [1])[0]
        self.is_tiled = 322 in t
        if self.is_tiled:
            self.tw, self.th = t[322][0], t[323][0]
            self.offsets, self.counts = t[324], t[325]
        else:
            self.tw, self.th = self.width, t.get(278, [self.height])[0]
            self.offsets, self.counts = t[273], t[279]
        self.tiles_x = (self.width + self.tw - 1) // self.tw
        self.tiles_y = (self.height + self.th - 1) // self.th
        nd = t.get(42113)
        self.nodata = float(nd.strip('\x00 \n')) if nd else None
        self._geo()
        if self.spp != 1:
            raise ValueError('1 バンド以外は未対応')
        self.typecode = {(32, 3): 'f', (64, 3): 'd', (16, 2): 'h', (16, 1): 'H',
                         (32, 2): 'i', (32, 1): 'I', (8, 1): 'B'}.get((self.bits, self.sample_format))
        if self.typecode is None:
            raise ValueError('未対応の型 bits=%d fmt=%d' % (self.bits, self.sample_format))

    def close(self):
        self._f.close()

    def _read_ifd(self, off):
        f, bo = self._f, self.bo
        f.seek(off)
        n = struct.unpack(bo + 'H', f.read(2))[0]
        raw = f.read(12 * n)
        tags = {}
        for i in range(n):
            tag, ty, cnt, val = struct.unpack(bo + 'HHI4s', raw[12 * i:12 * i + 12])
            size, fmt = _TYPES.get(ty, (1, 'B'))
            total = size * cnt
            if total <= 4:
                data = val[:total]
            else:
                f.seek(struct.unpack(bo + 'I', val)[0])
                data = f.read(total)
            if ty == 2:
                tags[tag] = data.decode('latin-1')
            else:
                tags[tag] = list(struct.unpack(bo + fmt * cnt, data))
        return tags

    def _geo(self):
        """左上の経緯度（画素の角基準）と 1 画素の度数を求める。"""
        t = self.tags
        self.geo_ok = 33550 in t and 33922 in t
        self.pixel_is_point = False
        if 34735 in t:
            k = t[34735]
            for i in range(4, len(k), 4):
                if k[i] == 1025:  # GTRasterTypeGeoKey: 1=Area, 2=Point
                    self.pixel_is_point = (k[i + 3] == 2)
        if self.geo_ok:
            sx, sy = t[33550][0], t[33550][1]
            i, j, _, x, y, _ = t[33922][:6]
            self.dx, self.dy = sx, sy
            self.lon0 = x - i * sx  # 左端の画素の「角」
            self.lat0 = y + j * sy  # 上端の画素の「角」
            if self.pixel_is_point:
                self.lon0 -= sx / 2
                self.lat0 += sy / 2

    def describe(self):
        """タグの要約行を返す。"""
        L = ['大きさ: %d x %d 画素' % (self.width, self.height)]
        if self.is_tiled:
            L.append('タイル: %d x %d 画素、%d x %d 枚 (計 %d)' %
                     (self.tw, self.th, self.tiles_x, self.tiles_y, len(self.offsets)))
        else:
            L.append('ストリップ: %d 行ずつ' % self.th)
        L.append('圧縮: %d = %s' % (self.compression, COMPRESSION_NAMES.get(self.compression, '不明')))
        L.append('predictor: %d (%s)' % (self.predictor, {1: 'なし', 2: '横差分', 3: '浮動小数点'}.get(self.predictor, '不明')))
        L.append('型: %d bit, SampleFormat=%d (array 型 %s), バンド数 %d' % (self.bits, self.sample_format, self.typecode, self.spp))
        L.append('nodata: %s' % (self.nodata,))
        if self.geo_ok:
            L.append('地理参照: 左上の角 lon=%.8f lat=%.8f, 画素 %.10f x %.10f 度, %s基準' %
                     (self.lon0, self.lat0, self.dx, self.dy, '点' if self.pixel_is_point else '面'))
        else:
            L.append('地理参照: なし')
        if 34737 in self.tags:
            L.append('GeoAscii: ' + self.tags[34737].strip('\x00'))
        return L

    def read_tile(self, tx, ty):
        """タイル 1 枚を、行優先の array（th*tw 個）として返す。"""
        idx = ty * self.tiles_x + tx
        self._f.seek(self.offsets[idx])
        raw = self._f.read(self.counts[idx])
        if self.compression in (8, 32946):
            raw = zlib.decompress(raw)
        elif self.compression != 1:
            raise ValueError('未対応の圧縮 %d' % self.compression)
        w, h = self.tw, self.th
        bps = self.bits // 8
        rowb = w * bps
        if len(raw) < rowb * h:
            raise ValueError('展開後のサイズが足りない')
        if self.predictor == 3:
            raw = _undo_float_predictor(raw, w, h, bps, self.bo == '<')
            arr = array(self.typecode)
            arr.frombytes(raw)
            return arr
        arr = array(self.typecode)
        arr.frombytes(raw[:rowb * h])
        if self.bo == '>' and bps > 1:
            arr.byteswap()
        if self.predictor == 2:
            unsigned = self.typecode in 'BHI'
            mask = (1 << self.bits) - 1
            for r in range(h):
                row = arr[r * w:(r + 1) * w]
                arr[r * w:(r + 1) * w] = array(
                    self.typecode, ((v & mask) if unsigned else v for v in accumulate(row)))
        elif self.predictor != 1:
            raise ValueError('未対応の predictor %d' % self.predictor)
        return arr


def _undo_float_predictor(raw, w, h, bps, little):
    """TIFF predictor 3（浮動小数点）を戻す。

    各行は「バイト面ごとに並べ替え（最上位バイトの面が先頭）、さらに行全体をバイト単位で差分化」されている。
    戻し方: 行全体を 256 を法とする累積和 → 面を画素ごとに交互に並べ直す。
    """
    rowb = w * bps
    out = bytearray(rowb * h)
    low8 = (255).__and__
    for r in range(h):
        row = bytes(map(low8, accumulate(raw[r * rowb:(r + 1) * rowb])))
        o = bytearray(rowb)
        for k in range(bps):
            plane = row[k * w:(k + 1) * w]  # k=0 が最上位バイト
            pos = (bps - 1 - k) if little else k
            o[pos::bps] = plane
        out[r * rowb:(r + 1) * rowb] = o
    return bytes(out)
