"""CosmicScale: 星雲の画像の範囲の Gaia DR3 の星の一覧を ESA Gaia Archive（TAP、非同期）から取得します（開発用）。

使い方: python gaia_fetch.py ping            （小さな問い合わせ 1 つ。応答があれば終了コード 0）
        python gaia_fetch.py count           （視野ごとの行数）
        python gaia_fetch.py fetch [名前...]  （GuideSources/Gaia/gaia_<Id>.csv へ保存）
列: source_id, ra, dec, phot_g_mean_mag, bp_rp, parallax, parallax_error と、Bailer-Jones ほか 2021 の幾何距離
（external.gaiaedr3_distance の r_med_geo, r_lo_geo, r_hi_geo）。出典表示は「ESA/Gaia/DPAC」。仲間分けは gaia_members.py。
"""
import math
import os
import sys
import time
import urllib.parse
import urllib.request

TAP = 'https://gea.esac.esa.int/tap-server/tap'
OUT = os.path.join(os.path.dirname(os.path.abspath(__file__)), 'Gaia')


def ra(h, m, s):
    return (h + m / 60 + s / 3600) * 15


def dec(sign, d, m, s):
    return sign * (d + m / 60 + s / 3600)


# 名前: (赤経 度, 赤緯 度, 画像の幅 分角, 高さ 分角)。画像のページの中心と視野（SOURCES.md）。
FIELDS = {
    'Eagle': (ra(18, 18, 48.01), dec(-1, 13, 49, 11.83), 32.08, 32.08),
    'Orion': (ra(5, 35, 9.73), dec(-1, 5, 24, 50.32), 30.03, 30.03),
    'Ring': (ra(18, 53, 35.21), dec(1, 33, 1, 44.13), 2.10, 2.10),
    'Crab': (ra(5, 34, 32.53), dec(1, 22, 0, 54.87), 6.41, 6.41),
    'CatsEye': (ra(17, 58, 33.26), dec(1, 66, 37, 58.15), 1.17, 1.17),
    'Helix': (ra(22, 29, 38.61), dec(-1, 20, 50, 14.00), 37.51, 37.51),
    'Tarantula': (ra(5, 38, 42.61), dec(-1, 69, 6, 3.89), 13.43, 13.70),
}
# G 等級の限界。画像の暗い星の多くを照合できるよう 21 まで取る。タランチュラ（大マゼラン雲）は Gaia の距離を使わず、
# すべての星を仲間とみなすので、位置合わせに足りる 19 まで。
G_LIMITS = {'Tarantula': 19.0}
G_LIMIT = 21.0


def radius(name):
    a, d, w, h = FIELDS[name]
    return math.hypot(w / 2, h / 2) / 60.0 * 1.02


def where(name):
    a, d, w, h = FIELDS[name]
    return ("1 = CONTAINS(POINT('ICRS', g.ra, g.dec), CIRCLE('ICRS', %.6f, %.6f, %.5f)) AND g.phot_g_mean_mag < %.1f"
            % (a, d, radius(name), G_LIMITS.get(name, G_LIMIT)))


def query_rows(name):
    return ("SELECT g.source_id, g.ra, g.dec, g.phot_g_mean_mag, g.bp_rp, g.parallax, g.parallax_error, "
            "d.r_med_geo, d.r_lo_geo, d.r_hi_geo FROM gaiadr3.gaia_source AS g "
            "LEFT OUTER JOIN external.gaiaedr3_distance AS d ON g.source_id = d.source_id WHERE " + where(name))


def query_count(name):
    return "SELECT COUNT(*) FROM gaiadr3.gaia_source AS g WHERE " + where(name)


def run_async(query, timeout=1800):
    data = urllib.parse.urlencode({'REQUEST': 'doQuery', 'LANG': 'ADQL', 'FORMAT': 'csv', 'PHASE': 'RUN', 'QUERY': query}).encode()
    with urllib.request.urlopen(urllib.request.Request(TAP + '/async', data=data), timeout=120) as r:
        job = r.geturl()
    if job.rstrip('/').endswith('/async'):
        raise RuntimeError('no job url')
    start = time.time()
    while True:
        with urllib.request.urlopen(job + '/phase', timeout=60) as r:
            phase = r.read().decode().strip()
        if phase == 'COMPLETED':
            break
        if phase in ('ERROR', 'ABORTED'):
            with urllib.request.urlopen(job, timeout=60) as r:
                raise RuntimeError(phase + ': ' + r.read().decode(errors='replace')[:800])
        if time.time() - start > timeout:
            raise RuntimeError('timeout in phase ' + phase)
        time.sleep(5)
    with urllib.request.urlopen(job + '/results/result', timeout=600) as r:
        return r.read()


def main():
    mode = sys.argv[1] if len(sys.argv) > 1 else 'ping'
    if mode == 'ping':
        body = run_async('SELECT TOP 1 source_id FROM gaiadr3.gaia_source WHERE source_id = 2093614698924563712', timeout=300)
        print(body.decode(errors='replace').strip())
        return
    names = sys.argv[2:] or list(FIELDS)
    if mode == 'count':
        total = 0
        for n in names:
            rows = int(run_async(query_count(n)).decode().split()[-1])
            total += rows
            print('%-10s r=%.4f deg rows=%d' % (n, radius(n), rows), flush=True)
        print('total rows', total)
        return
    if mode == 'fetch':
        os.makedirs(OUT, exist_ok=True)
        for n in names:
            body = run_async(query_rows(n))
            path = os.path.join(OUT, 'gaia_%s.csv' % n)
            with open(path, 'wb') as f:
                f.write(body)
            print('%-10s bytes=%d rows=%d' % (n, len(body), body.count(b'\n') - 1), flush=True)


if __name__ == '__main__':
    main()
