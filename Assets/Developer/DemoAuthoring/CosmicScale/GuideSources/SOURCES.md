# CosmicScale の画像のガイドの出典（開発用・配布物には含めない）

CosmicScale の星雲は、公式の天体画像から作った「ガイド」（星を除いた 1024×1024 の RGBA）と、ガイドから除いた星の一覧（`<Id>Stars.csv`）を元に描きます。
ガイドの光は星雲ごとの形の模型の体積と曲面に置き（`Assets/Omni/Demos/CosmicScale/Shaders/Common/CosmicVolumeShading.hlsl` の `CosmicGuidedNebula`）、
星は 1 つずつ点で描きます（`CosmicNebulaStars.shader`）。設計は `DevelopmentDocs/Plans/0.1.0/CosmicNebula3D.md`。
元画像とガイドは開発用プロジェクトだけに置き、配布パッケージ（`Assets/Omni`）には含めません。ガイドが無い環境では手続き生成の形になります。
ガイドを使った星雲を表示している間は、画面に出典とライセンスを表示します（`Guides/<Id>Credit.txt`）。

ガイドの作り直し（プロジェクトのルートで。出典の表示とライセンスの `<Id>Credit.txt` と星の一覧の `<Id>Stars.csv` も書きます）:

```
bash Assets/Developer/DemoAuthoring/CosmicScale/GuideSources/make_all.sh
```

| 天体 | 元画像 | 出典 | ライセンス | 取得日 |
|---|---|---|---|---|
| わし星雲（Eagle） | `eso0926a.jpg` | ESO — <https://www.eso.org/public/images/eso0926a/> | CC BY 4.0 | 2026-10-03 |
| オリオン大星雲（Orion） | `heic0601a.jpg` | NASA, ESA, M. Robberto (Space Telescope Science Institute/ESA) and the Hubble Space Telescope Orion Treasury Project Team — <https://esahubble.org/images/heic0601a/> | CC BY 4.0 | 2026-10-03 |
| 環状星雲（Ring） | `heic1310a.jpg` | NASA, ESA, and C. Robert O'Dell (Vanderbilt University) — <https://esahubble.org/images/heic1310a/> | CC BY 4.0 | 2026-10-03 |
| かに星雲（Crab） | `heic0515a.jpg` | NASA, ESA and Allison Loll/Jeff Hester (Arizona State University). Acknowledgement: Davide De Martin (ESA/Hubble) — <https://esahubble.org/images/heic0515a/> | CC BY 4.0 | 2026-10-03 |
| キャッツアイ星雲（CatsEye） | `heic0414a.jpg` | ESA, NASA, HEIC and The Hubble Heritage Team (STScI/AURA) — <https://esahubble.org/images/heic0414a/> | CC BY 4.0 | 2026-10-03 |
| らせん星雲（Helix） | `eso1205a.jpg` | ESO/VISTA/J. Emerson. Acknowledgment: Cambridge Astronomical Survey Unit — <https://www.eso.org/public/images/eso1205a/> | CC BY 4.0 | 2026-10-03 |
| タランチュラ星雲（Tarantula） | `tarantula.jpg` | ESO/IDA/Danish 1.5 m/R. Gendler, C. C. Thöne, C. Féron, and J.-E. Ovaldsen — <https://www.eso.org/public/images/tarantula/> | CC BY 4.0 | 2026-10-03 |

元画像はどれも各機関の公開ページの「Screensize JPEG」（1280 画素前後）。ESO・ESA/Hubble の画像は CC BY 4.0 で、改変（星の除去・縮小・3次元への再構成）が認められ、クレジットを変えずに見える形で示す必要がある。

## Gaia（星雲の星の仲間分け）

画像の星が星雲の仲間か（Gaia の距離で明らかに手前・奥か）を決めるため、各画像の範囲の Gaia DR3 の星の一覧を `Gaia/gaia_<Id>.csv` に置く。
描くときに使うのは仲間分けの結果（星の一覧の `gaia` 列）だけで、Gaia の値そのものは画面に出さない。

| データ | 出典 | 取得 | 取得日 |
|---|---|---|---|
| `gaiadr3.gaia_source`（位置・G 等級・BP−RP・視差） | ESA/Gaia/DPAC（Gaia Collaboration, Vallenari ほか 2023, A&A 674, A1） | ESA Gaia Archive の TAP（`materials gaia`）。画像の外接円、G < 21（タランチュラは G < 19） | 2026-10-05 |
| `external.gaiaedr3_distance`（幾何距離 `r_med_geo`・`r_lo_geo`・`r_hi_geo`） | Bailer-Jones ほか 2021（AJ 161, 147） | 同上（`source_id` で結合） | 2026-10-05 |

作り直し（プロジェクトのルートで）: `dotnet run --project Developer/Omni.Developer.Cli.csproj -- materials gaia fetch` で一覧を取り直し、`make_all.sh` を実行する
（最後に Developer CLI の `materials nebula-stars` が星の一覧へ `z` と `gaia` 列を書き、照合の記録を `Gaia/members.json` に残す）。
