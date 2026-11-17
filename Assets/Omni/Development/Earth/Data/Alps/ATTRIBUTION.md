# アルプスの地域データの出典と使用条件

このフォルダーの `.bytes` は、次の公開データから `Tools/EarthData/alps_bake.py` で範囲を切り出し、独自の形式へ焼き直したもの（加工したデータ）です。範囲は北緯 45〜48 度・東経 6〜12 度。元のデータは同梱していません。

## 標高（AlpsDem30m.bytes・AlpsDem90m.bytes）

Copernicus DEM GLO-30（Copernicus WorldDEM-30）。取得元: https://registry.opendata.aws/copernicus-dem （2026-11-16 に取得）。

使用条件の義務（ライセンス第 6 条）により、配布・公開するときは次を表記する:

> produced using Copernicus WorldDEM-30 © DLR e.V. 2010-2014 and © Airbus Defence and Space GmbH 2014-2018 provided under COPERNICUS by the European Union and ESA; all rights reserved.

> The organisations in charge of the Copernicus programme by law or by delegation do not incur any liability for any use of the Copernicus WorldDEM-30.

公式に推薦されているような印象を与えてはならない。

## 川（AlpsRivers.bytes）

HydroRIVERS v1.0（HydroSHEDS）。取得元: https://www.hydrosheds.org/products/hydrorivers （2026-11-16 に取得）。

HydroSHEDS v1 の使用条件（技術文書 v1.4 の付録 A）: 派生物に組み込んで最終利用者へ配布できる。データを単独の品として配ってはならない。製品の利用規約を同程度に保護的にし、逆解析を禁じる。必要な表記（Exhibit B）:

> This product [製品名] incorporates data from the HydroSHEDS version 1 database which is © World Wildlife Fund, Inc. (2006-2022) and has been used herein under license. WWF has not evaluated the data as altered and incorporated within [製品名], and therefore gives no warranty regarding its accuracy, completeness, currency or suitability for any particular purpose. Portions of the HydroSHEDS v1 database incorporate data which are the intellectual property rights of © USGS (2006-2008), NASA (2000-2005), ESRI (1992-1998), CIAT (2004-2006), UNEP-WCMC (1993), WWF (2004), Commonwealth of Australia (2007), and Her Royal Majesty and the British Crown and are used under license. The HydroSHEDS v1 database and more information are available at https://www.hydrosheds.org.

未確認: HydroRIVERS が付録 A の一覧（River network）と同じ条件に入るか。製品へ同梱する前に確かめる。

## 湖（AlpsLakes.bytes）

HydroLAKES v1.0。取得元: https://www.hydrosheds.org/products/hydrolakes （2026-11-16 に取得）。使用条件: CC BY 4.0（公式ページの記載。原文の全文は未確認）。表記と、加工した旨の明記が必要。

## 加工の内容

- 標高: 1 秒角の格子（北緯 46〜47・東経 9〜10）はそのまま、3 秒角の格子（範囲全体）は 3×3 の平均。0.1 m 刻みに量子化。
- 川: 範囲と重なる区間。点を足して細かくし、流れに直角な ±200 m の最も低い点へ寄せてなめらかにし、水面の高さを下流へ向かって増えないようにした。
- 湖: 範囲と重なる湖。湖面の高さは、内側の標高の中央値。
