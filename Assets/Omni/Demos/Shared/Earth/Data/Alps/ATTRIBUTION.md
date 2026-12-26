# アルプスの地域データの出典と使用条件

このフォルダーの `.bytes` は、次の公開データから `Tools/EarthData/alps_bake.py` で範囲を切り出し、独自の形式へ焼き直したもの（加工したデータ）です。範囲は北緯 45〜48 度・東経 6〜12 度。元のデータは同梱していません。

## 標高（AlpsDem30m.bytes・AlpsDem90m.bytes）

Copernicus DEM GLO-30（Copernicus WorldDEM-30）。取得元: https://registry.opendata.aws/copernicus-dem （2026-11-16 に取得）。

使用条件の義務（ライセンス第 6 条）により、配布・公開するときは次を表記する:

> produced using Copernicus WorldDEM-30 © DLR e.V. 2010-2014 and © Airbus Defence and Space GmbH 2014-2018 provided under COPERNICUS by the European Union and ESA; all rights reserved.

> The organisations in charge of the Copernicus programme by law or by delegation do not incur any liability for any use of the Copernicus WorldDEM-30.

公式に推薦されているような印象を与えてはならない。

## 川（同梱しない）

HydroRIVERS v1.0 は HydroSHEDS v1 と同じ使用条件（HydroRIVERS 技術文書 4.1）。最終利用者からの再配布を想定せず、渡した相手の記録も求めるので、デモの配り方と合わない。2026-12-26 に外した。

## 湖（AlpsLakes.bytes）

HydroLAKES v1.0。取得元: https://www.hydrosheds.org/products/hydrolakes （2026-11-16 に取得）。使用条件: CC BY 4.0（HydroLAKES 技術文書 4.1）。表記と、加工した旨の明記が必要。

## 加工の内容

- 標高: 1 秒角の格子（北緯 46〜47・東経 9〜10）はそのまま、3 秒角の格子（範囲全体）は 3×3 の平均。0.1 m 刻みに量子化。
- 湖: 範囲と重なる湖。湖面の高さは、内側の標高の中央値。
