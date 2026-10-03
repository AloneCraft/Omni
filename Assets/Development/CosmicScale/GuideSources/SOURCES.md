# CosmicScale の画像のガイドの出典（開発用・配布物には含めない）

CosmicScale の星雲は、公式の天体画像から作った低解像度の「ガイド」（星を除いた 256×256 の RGBA）を元に、起動時に GPU で
3次元の密度へ再構成します（`Assets/Omni/Demo/CosmicScale/Shaders/CosmicVolumeBake.compute` の `BakeGuided`）。
元画像とガイドは開発用プロジェクトだけに置き、配布パッケージ（`Assets/Omni`）には含めません。ガイドが無い環境では手続き生成の形になります。
ガイドを使った星雲を表示している間は、画面に出典とライセンスを表示します（`Resources/CosmicScaleGuides/<Id>Credit.txt`）。

ガイドの作り直し（プロジェクトのルートで。出典の表示とライセンスの `<Id>Credit.txt` も書きます）:

```
bash Assets/Development/CosmicScale/GuideSources/make_all.sh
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
