#!/usr/bin/env bash
# CosmicScale の画像のガイドと、ガイドから除いた星の一覧（<Id>Stars.csv）をすべて作り直します（プロジェクトのルートで実行。Python 3 + numpy + Pillow）。
# 星の一覧の z 列（主な星の奥行き）は key_stars.py、gaia 列（星雲の仲間か）は gaia_members.py が書く（Gaia の一覧は Developer CLI の materials gaia fetch で取得）。
# 出典とライセンスは SOURCES.md。6番目の引数は空の明るさとして引く分位点（背景が広がった画像だけ）。--dust は塵の強さ（暗黒帯のある散光星雲は 1、繊維の隙間を塵と見誤りやすいものは小さく）。
set -euo pipefail
G=Assets/Developer/DemoAuthoring/CosmicScale/GuideSources
R=Assets/Developer/DemoAuthoring/CosmicScale/Guides
mkdir -p "$R"
run(){ python "$G/make_guides.py" "$G/$1.jpg" "$R/$2.png" --dust "$3" --credit "$4" --url "$5" --stars "$R/$2Stars.csv" ${6:+--floor $6}; }
run eso0926a Eagle 1.0 "ESO" https://www.eso.org/public/images/eso0926a/
run heic0601a Orion 1.0 "NASA, ESA, M. Robberto (Space Telescope Science Institute/ESA) and the Hubble Space Telescope Orion Treasury Project Team" https://esahubble.org/images/heic0601a/
run heic1310a Ring 0.3 "NASA, ESA, and C. Robert O'Dell (Vanderbilt University)" https://esahubble.org/images/heic1310a/
run heic0515a Crab 0.0 "NASA, ESA and Allison Loll/Jeff Hester (Arizona State University). Acknowledgement: Davide De Martin (ESA/Hubble)" https://esahubble.org/images/heic0515a/
run heic0414a CatsEye 0.0 "ESA, NASA, HEIC and The Hubble Heritage Team (STScI/AURA)" https://esahubble.org/images/heic0414a/
run eso1205a Helix 0.2 "ESO/VISTA/J. Emerson. Acknowledgment: Cambridge Astronomical Survey Unit" https://www.eso.org/public/images/eso1205a/ 60
run tarantula Tarantula 0.4 "ESO/IDA/Danish 1.5 m/R. Gendler, C. C. Thöne, C. Féron, and J.-E. Ovaldsen" https://www.eso.org/public/images/tarantula/
python "$G/key_stars.py" "$R"
python "$G/gaia_members.py" "$R" --report "$G/Gaia/members.json"
