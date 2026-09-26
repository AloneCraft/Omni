"""SolarSystem デモの暦テスト用の正解値を JPL Horizons API から取得して JSON に固定する。

出力: Assets/Development/Tests/EditMode/SolarSystem/Data/horizons-reference.json
- vectors: 日心（月は地心）の J2000 黄道直交座標 [km]、TDB のユリウス日。
  Horizons の REF_PLANE=ECLIPTIC は J2000 の黄道（傾斜角 84381.448"）で、Standish の表と同じ基準面。
- subSolar: 太陽から見た天体の円盤中心の測地経緯度（Horizons の QUANTITIES=15、光行時間込み）。
  経度の正の向きは天体ごとにヘッダーの記載（East/West）を記録する。TT のユリウス日。
一度取得したら再取得しない（テストの正解値は固定する）。更新する場合は --refresh を付ける。
"""
import argparse
import datetime
import json
import os
import re
import sys
import time
import urllib.parse
import urllib.request

PROJECT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
OUTPUT = os.path.join(PROJECT, "Assets", "Development", "Tests", "EditMode", "SolarSystem", "Data",
                      "horizons-reference.json")
API = "https://ssd.jpl.nasa.gov/api/horizons.api"

PLANETS = [("Mercury", "199"), ("Venus", "299"), ("EarthMoonBarycenter", "3"), ("Earth", "399"),
           ("Mars", "499"), ("Jupiter", "599"), ("Saturn", "699"), ("Uranus", "799"), ("Neptune", "899")]
ROTATING = [("Mercury", "199"), ("Venus", "299"), ("Earth", "399"), ("Moon", "301"), ("Mars", "499"),
            ("Jupiter", "599"), ("Saturn", "699"), ("Uranus", "799"), ("Neptune", "899")]


def julian_day(year, month, day, hour=0.0):
    date = datetime.datetime(year, month, day) + datetime.timedelta(hours=hour)
    return 2451545.0 + (date - datetime.datetime(2000, 1, 1, 12)).total_seconds() / 86400.0


PLANET_EPOCHS = [julian_day(1850, 1, 1), julian_day(1900, 1, 1), julian_day(1950, 1, 1), 2451545.0,
                 julian_day(2026, 9, 26), julian_day(2050, 12, 31)]
MOON_EPOCHS = [julian_day(year, month, 1) for year in range(2016, 2027) for month in range(1, 13)]
ROTATION_EPOCHS = [2451545.0, julian_day(2026, 9, 26), julian_day(2040, 6, 1, 6.0)]


def query(parameters):
    values = {"format": "json", "OBJ_DATA": "'NO'", "MAKE_EPHEM": "'YES'", "CSV_FORMAT": "'YES'"}
    values.update(parameters)
    url = API + "?" + urllib.parse.urlencode(values)
    for attempt in range(3):
        try:
            with urllib.request.urlopen(urllib.request.Request(url, headers={"User-Agent": "Omni-SolarSystem/1"}),
                                        timeout=120) as response:
                document = json.load(response)
            if "error" in document:
                raise RuntimeError(document["error"])
            return document["result"]
        except Exception as error:  # 一時的な失敗だけ再試行する
            if attempt == 2:
                raise
            print("retry", error, flush=True)
            time.sleep(3)


def table_rows(result):
    start = result.find("$$SOE")
    end = result.find("$$EOE")
    if start < 0 or end < 0:
        raise RuntimeError("no ephemeris rows:\n" + result[:2000])
    return [line for line in result[start + 5:end].splitlines() if line.strip()]


def tlist(epochs):
    return "'" + " ".join("%.6f" % epoch for epoch in epochs) + "'"


def vectors(command, center, epochs):
    if len(epochs) > 30:
        # TLIST が長いと API が 502 を返すので分割する。
        return [row for index in range(0, len(epochs), 30) for row in vectors(command, center, epochs[index:index + 30])]
    result = query({"COMMAND": "'%s'" % command, "EPHEM_TYPE": "'VECTORS'", "CENTER": "'%s'" % center,
                    "REF_PLANE": "'ECLIPTIC'", "REF_SYSTEM": "'ICRF'", "TLIST": tlist(epochs),
                    "TIME_TYPE": "'TDB'", "OUT_UNITS": "'KM-S'", "VEC_TABLE": "'1'"})
    rows = []
    for line in table_rows(result):
        cells = [cell.strip() for cell in line.split(",")]
        rows.append({"jdTdb": float(cells[0]), "positionKm": [float(cells[2]), float(cells[3]), float(cells[4])]})
    if len(rows) != len(epochs):
        raise RuntimeError("expected %d rows for %s, got %d" % (len(epochs), command, len(rows)))
    return rows


def sub_solar(command, epochs):
    result = query({"COMMAND": "'%s'" % command, "EPHEM_TYPE": "'OBSERVER'", "CENTER": "'500@10'",
                    "TLIST": tlist(epochs), "TIME_TYPE": "'TT'", "QUANTITIES": "'15'", "ANG_FORMAT": "'DEG'"})
    match = re.search(r"Target pole/equ\s*:[^{\n]*\{(East|West)-longitude positive\}", result)
    if not match:
        raise RuntimeError("longitude convention not found for %s" % command)
    radii = re.search(r"Target radii\s*:\s*([0-9.]+),\s*([0-9.]+),\s*([0-9.]+)\s*km", result)
    rows = []
    for index, line in enumerate(table_rows(result)):
        cells = [cell.strip() for cell in line.split(",")]
        numbers = [cell for cell in cells[1:] if re.match(r"^-?[0-9.]+$", cell)]
        rows.append({"jdTt": epochs[index], "lonDeg": float(numbers[0]), "latDeg": float(numbers[1])})
    return {"longitudePositive": match.group(1),
            "radiiKm": [float(radii.group(i)) for i in (1, 2, 3)] if radii else None, "rows": rows}


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--refresh", action="store_true")
    args = parser.parse_args()
    if os.path.exists(OUTPUT) and not args.refresh:
        print("exists (use --refresh to re-query):", os.path.relpath(OUTPUT, PROJECT))
        return 0
    document = {
        "source": API,
        "retrievedUtc": datetime.datetime.now(datetime.timezone.utc).isoformat(timespec="seconds"),
        "notes": "vectors: heliocentric (Moon: geocentric) J2000 ecliptic, km, TDB. subSolar: Horizons "
                 "QUANTITIES=15 from the Sun (500@10), planetodetic, light time included, TT.",
        "vectors": [], "subSolar": [],
    }
    for name, command in PLANETS:
        print("vectors", name, flush=True)
        for row in vectors(command, "500@10", PLANET_EPOCHS):
            document["vectors"].append(dict(target=name, center="Sun", **row))
    for name, command, center in (("Moon", "301", "500@399"), ("EarthMoonBarycenter", "3", "500@10"),
                                  ("Earth", "399", "500@10")):
        print("vectors monthly", name, flush=True)
        for row in vectors(command, center, MOON_EPOCHS):
            document["vectors"].append(dict(target=name, center="Earth" if name == "Moon" else "Sun",
                                            monthly=True, **row))
    for name, command in ROTATING:
        print("subSolar", name, flush=True)
        entry = sub_solar(command, ROTATION_EPOCHS)
        entry["target"] = name
        document["subSolar"].append(entry)
    os.makedirs(os.path.dirname(OUTPUT), exist_ok=True)
    with open(OUTPUT, "w", encoding="utf-8", newline="\n") as stream:
        json.dump(document, stream, indent=1)
        stream.write("\n")
    print("wrote", os.path.relpath(OUTPUT, PROJECT), len(document["vectors"]), "vectors")
    return 0


if __name__ == "__main__":
    sys.exit(main())
