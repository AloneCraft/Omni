"""SolarSystem デモの暦・自転モデルの C# 表を、JPL / NAIF の一次資料から生成する。

入力（Tools/Get-SolarSystemOriginal.py で取得、ExternalData/SolarSystem/sources.json が正本）:
- JPL/approx_pos.html   Standish「Keplerian Elements for Approximate Positions of the Major Planets」Table 1
- JPL/sats_elem.html    JPL Planetary Satellite Mean Elements（地球の月、黄道基準）
- NAIF/pck00011.tpc     IAU WGCCRE 2015 の自転モデルと三軸半径
出力: Assets/Omni/Demo/SolarSystem/Runtime/Ephemeris/*.g.cs（手で編集しない）

表の値は解析後に既知の範囲で検査し、形式が変わっていたら生成を止める（Fail Closed）。
"""
import hashlib
import html
import json
import os
import re
import sys

PROJECT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
EXTERNAL = os.path.join(PROJECT, "ExternalData", "SolarSystem")
OUTPUT = os.path.join(PROJECT, "Assets", "Omni", "Demo", "SolarSystem", "Runtime", "Ephemeris")
SCRIPT = "Tools/GenerateSolarSystemModelData.py"

STANDISH_ROWS = ["Mercury", "Venus", "EM Bary", "Mars", "Jupiter", "Saturn", "Uranus", "Neptune"]
# NAIF の天体 ID と、位相角（NUT_PREC_ANGLES）の系の ID。
IAU_BODIES = [
    ("Sun", 10, None), ("Mercury", 199, 1), ("Venus", 299, None), ("Earth", 399, None), ("Moon", 301, 3),
    ("Mars", 499, 4), ("Jupiter", 599, 5), ("Saturn", 699, 6), ("Uranus", 799, 7), ("Neptune", 899, 8),
]


def load_sources():
    return json.load(open(os.path.join(EXTERNAL, "sources.json"), encoding="utf-8"))


def source(sources, source_id):
    entry = next(entry for entry in sources["files"] if entry["id"] == source_id)
    path = os.path.join(PROJECT, sources["root"], entry["path"])
    data = open(path, "rb").read()
    return entry, data.decode("utf-8"), hashlib.sha256(data).hexdigest()


def fail(message):
    raise SystemExit("GenerateSolarSystemModelData: " + message)


def number(text):
    return float(text.replace("D", "E").replace("d", "e"))


def literal(value):
    text = repr(float(value))
    if "e" in text or "E" in text:
        mantissa, exponent = text.lower().split("e")
        text = "%sE%d" % (mantissa, int(exponent))
    return text + "d" if "E" not in text else text


# ---- Standish Table 1 ------------------------------------------------------------------------

def parse_standish(text):
    plain = text.replace("&nbsp;", " ")
    marker = plain.find("valid for the time-interval 1800 AD - 2050 AD")
    text = plain
    if marker < 0:
        fail("Table 1 heading (1800 AD - 2050 AD) not found in approx_pos.html")
    start = text.find("<pre", marker)
    end = text.find("</pre>", start)
    block = html.unescape(re.sub(r"<[^>]+>", "", text[text.find(">", start) + 1:end]))
    lines = [line for line in block.splitlines() if line.strip()]
    rows = {}
    for index, line in enumerate(lines):
        for name in STANDISH_ROWS:
            if re.match(re.escape(name) + r"\s+-?\d", line):
                values = [float(v) for v in line[len(name):].split()]
                rates = [float(v) for v in lines[index + 1].split()]
                if len(values) != 6 or len(rates) != 6:
                    fail("unexpected column count for %s" % name)
                rows[name] = values + rates
    if list(rows) != STANDISH_ROWS:
        fail("Table 1 rows mismatch: %s" % list(rows))
    # 既知の範囲で検査する（軌道長半径 AU、離心率）。
    expected_a = {"Mercury": 0.387, "Venus": 0.723, "EM Bary": 1.0, "Mars": 1.524, "Jupiter": 5.203,
                  "Saturn": 9.537, "Uranus": 19.19, "Neptune": 30.07}
    for name, values in rows.items():
        if abs(values[0] - expected_a[name]) > 0.01 * expected_a[name] or not 0 <= values[1] < 0.25:
            fail("Table 1 sanity check failed for %s: %s" % (name, values[:2]))
    return rows


# ---- JPL satellite mean elements (Moon) -------------------------------------------------------

def parse_moon(text):
    match = re.search(r"<td>\s*Moon\s*</td>\s*<td>\s*301\s*</td>(.*?)</tr>", text, re.S)
    if not match:
        fail("Moon row not found in sats_elem.html")
    cells = [html.unescape(re.sub(r"<[^>]+>", "", cell)).strip()
             for cell in re.findall(r"<td[^>]*>(.*?)</td>", match.group(1), re.S)]
    # 列: ephemeris, frame, epoch, a(km), e, w, M, i, node, P(d), Papsis(yr), Pnode(yr), ...
    if cells[1] != "ecliptic" or cells[2] != "2000-01-01.5":
        fail("unexpected Moon frame/epoch: %s" % cells[:3])
    keys = ["a", "e", "w", "M", "i", "node", "P", "Papsis", "Pnode"]
    values = dict(zip(keys, (float(cell) for cell in cells[3:12])))
    if abs(values["a"] - 384400) > 100 or abs(values["P"] - 27.322) > 0.01:
        fail("Moon sanity check failed: %s" % values)
    return values


# ---- NAIF PCK --------------------------------------------------------------------------------

def parse_pck(text):
    variables = {}
    in_data = False
    buffer = []
    for line in text.splitlines():
        stripped = line.strip()
        if stripped == "\\begindata":
            in_data = True
            continue
        if stripped == "\\begintext":
            in_data = False
            continue
        if in_data:
            buffer.append(line)
    body = "\n".join(buffer)
    for match in re.finditer(r"([A-Z0-9_]+)\s*(\+?=)\s*(\([^)]*\)|[^\s]+)", body):
        name, operator, value = match.groups()
        value = value.strip("()")
        tokens = [token for token in value.replace(",", " ").split() if token]
        values = []
        for token in tokens:
            try:
                values.append(number(token))
            except ValueError:
                values.append(token.strip("'"))
        if operator == "+=":
            variables.setdefault(name, []).extend(values)
        else:
            variables[name] = values
    return variables


def rotation_model(variables, name, naif, system):
    def get(key, default=None):
        value = variables.get("BODY%d_%s" % (naif, key))
        if value is None:
            if default is None:
                fail("missing BODY%d_%s" % (naif, key))
            return default
        return value

    ra = get("POLE_RA")
    dec = get("POLE_DEC")
    pm = get("PM")
    radii = get("RADII")
    for series in (ra, dec, pm):
        while len(series) < 3:
            series.append(0.0)
    angles = []
    degree = 1
    if system is not None:
        degree = int(variables.get("BODY%d_MAX_PHASE_DEGREE" % system, [1])[0])
        flat = variables.get("BODY%d_NUT_PREC_ANGLES" % system)
        if flat is None:
            fail("missing BODY%d_NUT_PREC_ANGLES" % system)
        width = degree + 1
        if len(flat) % width:
            fail("BODY%d_NUT_PREC_ANGLES length %d is not a multiple of %d" % (system, len(flat), width))
        for index in range(0, len(flat), width):
            term = flat[index:index + width] + [0.0] * (3 - width)
            angles.append(term)
    nut = {}
    for key in ("NUT_PREC_RA", "NUT_PREC_DEC", "NUT_PREC_PM"):
        values = get(key, [])
        if len(values) > len(angles):
            fail("%s BODY%d_%s has %d terms but only %d angles" % (name, naif, key, len(values), len(angles)))
        nut[key] = values + [0.0] * (len(angles) - len(values))
    if len(radii) != 3:
        fail("%s radii must have 3 values" % name)
    return {"name": name, "naif": naif, "ra": ra[:3], "dec": dec[:3], "pm": pm[:3], "angles": angles,
            "nutRa": nut["NUT_PREC_RA"], "nutDec": nut["NUT_PREC_DEC"], "nutPm": nut["NUT_PREC_PM"],
            "radiiKm": radii}


# ---- C# 出力 ---------------------------------------------------------------------------------

HEADER = """// <auto-generated>
// {script} が生成しました。手で編集しないでください。
// 出典: {url}
// 元ファイル sha256: {sha}
// </auto-generated>
"""


def array(values):
    return "new double[]{" + ",".join(literal(v) for v in values) + "}"


def write(name, content):
    os.makedirs(OUTPUT, exist_ok=True)
    path = os.path.join(OUTPUT, name)
    with open(path, "w", encoding="utf-8", newline="\n") as stream:
        stream.write(content)
    print("wrote", os.path.relpath(path, PROJECT).replace("\\", "/"))


def emit_standish(entry, sha, rows):
    lines = [HEADER.format(script=SCRIPT, url=entry["url"], sha=sha),
             "namespace Omni.SolarSystem.Ephemeris{",
             "    /// <summary>",
             "    /// Standish の近似暦 Table 1（J2000 の平均黄道・春分点基準、1800〜2050 年で有効）。",
             "    /// 各行は a[AU], e, I[deg], L[deg], ϖ[deg], Ω[deg] とそれぞれのユリウス世紀あたりの変化率。",
             "    /// 並びは <see cref=\"StandishBody\"/> の順（地球の行は地球月系の重心 EM Bary）。",
             "    /// </summary>",
             "    internal static class StandishTable1{",
             "        public const string SourceUrl=\"%s\";" % entry["url"],
             "        public const double ValidFromYear=1800,ValidToYear=2050;",
             "        public static readonly double[][] Rows={"]
    for name in STANDISH_ROWS:
        lines.append("            %s, // %s" % (array(rows[name]), name))
    lines += ["        };", "    }", "}", ""]
    write("StandishTable1.g.cs", "\n".join(lines))


def emit_moon(entry, sha, moon):
    lines = [HEADER.format(script=SCRIPT, url=entry["url"], sha=sha),
             "namespace Omni.SolarSystem.Ephemeris{",
             "    /// <summary>",
             "    /// JPL の衛星平均要素（地球の月、黄道基準、元期 2000-01-01.5 TDB）。歳差する楕円の最小二乗近似で、",
             "    /// 摂動（出差・二均差・年差など）は含まない。",
             "    /// </summary>",
             "    internal static class MoonMeanElementsTable{",
             "        public const string SourceUrl=\"%s\";" % entry["url"],
             "        public const double SemiMajorAxisKm=%s;" % literal(moon["a"]),
             "        public const double Eccentricity=%s;" % literal(moon["e"]),
             "        public const double ArgumentOfPeriapsisDeg=%s;" % literal(moon["w"]),
             "        public const double MeanAnomalyDeg=%s;" % literal(moon["M"]),
             "        public const double InclinationDeg=%s;" % literal(moon["i"]),
             "        public const double AscendingNodeDeg=%s;" % literal(moon["node"]),
             "        public const double SiderealPeriodDays=%s;" % literal(moon["P"]),
             "        public const double ApsisPeriodYears=%s;" % literal(moon["Papsis"]),
             "        public const double NodePeriodYears=%s;" % literal(moon["Pnode"]),
             "    }", "}", ""]
    write("MoonMeanElementsTable.g.cs", "\n".join(lines))


def emit_iau(entry, sha, models):
    lines = [HEADER.format(script=SCRIPT, url=entry["url"], sha=sha),
             "namespace Omni.SolarSystem.Ephemeris{",
             "    /// <summary>",
             "    /// IAU WGCCRE 2015（NAIF pck00011）の自転モデルと三軸半径。並びは <see cref=\"SolarBody\"/> の順。",
             "    /// 極 RA/Dec[deg] と自転角 W[deg] は定数・1次・2次の係数（RA/Dec はユリウス世紀、W は日）。",
             "    /// 位相角は [定数, 1次, 2次]（度、ユリウス世紀）の組で、周期項の係数はその位相角に対応する。",
             "    /// </summary>",
             "    internal static class IauRotationTable{",
             "        public const string SourceUrl=\"%s\";" % entry["url"],
             "        public static readonly IauRotationModel[] Models={"]
    for model in models:
        angles = "new double[][]{" + ",".join(array(term) for term in model["angles"]) + "}"
        lines.append("            new IauRotationModel(\"%s\",%d,%s,%s,%s,%s,%s,%s,%s,%s)," % (
            model["name"], model["naif"], array(model["ra"]), array(model["dec"]), array(model["pm"]),
            angles, array(model["nutRa"]), array(model["nutDec"]), array(model["nutPm"]), array(model["radiiKm"])))
    lines += ["        };", "    }", "}", ""]
    write("IauRotationTable.g.cs", "\n".join(lines))


def main():
    sources = load_sources()
    standish_entry, standish_text, standish_sha = source(sources, "jpl-approx-pos")
    moon_entry, moon_text, moon_sha = source(sources, "jpl-sat-mean-elements")
    pck_entry, pck_text, pck_sha = source(sources, "naif-pck00011")
    rows = parse_standish(standish_text)
    moon = parse_moon(moon_text)
    variables = parse_pck(pck_text)
    models = [rotation_model(variables, name, naif, system) for name, naif, system in IAU_BODIES]
    emit_standish(standish_entry, standish_sha, rows)
    emit_moon(moon_entry, moon_sha, moon)
    emit_iau(pck_entry, pck_sha, models)
    for model in models:
        print("%-8s angles=%2d radii=%s" % (model["name"], len(model["angles"]), model["radiiKm"]))
    return 0


if __name__ == "__main__":
    sys.exit(main())
