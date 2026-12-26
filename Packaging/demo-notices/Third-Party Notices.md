# Third-Party Notices

Omniに同梱される第三者提供データとサンプル資産の通知です。

## Unity Technologies

次の資産にはUnity Technologiesが提供するUnityまたはUniversal Render Pipelineのサンプルを利用しています。

- Coreパッケージの `VersionedUrp~` は、Unity TechnologiesのURPから変換したShader、Shader Graph、HLSLを含みます。元のパッケージ版は互換性manifestに、各パッケージのライセンスと第三者表示は同フォルダの `Notices` に収録しています。これらの派生物と、Legacy経路でプロジェクトの `Assets/Radial` に生成する派生物にはUnity Companion Licenseが適用されます。
- `Assets/Omni/Core/Runtime/UI/UnityDefaultRuntimeTheme.tss`

Copyright © Unity Technologies ApS.

これらはUnity依存プロジェクト向けのUnity Companion Licenseに従います。

<https://unity.com/legal/licenses/unity-companion-license>

明示的な定めがある場合を除き、対象ソフトウェアは無保証で提供されます。利用条件の全文は上記ライセンスを確認してください。

## NASA lunar data

`Assets/Omni/Demos/Shared/Moon/Data`・`Assets/Omni/Demos/Shared/Moon/Textures`の月面カラーおよび標高データと、`Assets/Omni/Demos/EarthToMoon/Data`の着陸地点の標高データ（SLDEM2015）は、NASA Scientific Visualization Studio、Lunar Reconnaissance Orbiter Camera（LROC）、Lunar Orbiter Laser Altimeter（LOLA）の公開データを加工したものです。SLDEM2015についてはBarker et al. (2016), *Icarus* 273, 346–355を参照しています。

- NASA SVS source: <https://svs.gsfc.nasa.gov/4720/>
- Planetary Geology, Geophysics and Geochemistry Laboratory product information: <https://pgda.gsfc.nasa.gov/products/54>

同梱データの加工内容、寸法、SHA-256、座標規約はEarthToMoonのデータmanifestに記録されています。NASAの名称や識別標章は、NASAによるOmniの承認を意味しません。

## Earth imagery, GEBCO elevation and Poly Haven textures (Earth to Moon demo)

`Assets/Omni/Demos/EarthToMoon`と`Assets/Omni/Demos/Shared/Earth`（地球の画像と標高。EarthToMoon・SolarSystem・CosmicScaleが共通で使う）の資産は、次の出典を加工したものです。取得元URL、SHA-256、加工条件は`ExternalData/EarthToMoon/sources.json`と`derived.manifest.json`に記録されています（`Tools/Get-EarthToMoonOriginal.py`、`Tools/PrepareEarthToMoonEarth.py`などで再生成できます）。

- 地球の昼の画像: NASA Earth Observatory, Blue Marble: Next Generation with Topography and Bathymetry (Reto Stöckli) — <https://visibleearth.nasa.gov/images/73751>
- 地球の雲の画像: NASA Goddard Space Flight Center, Blue Marble clouds (Reto Stöckli) — <https://visibleearth.nasa.gov/images/57747>
- 地球の夜の画像（街明かり）: NASA Earth Observatory images by Joshua Stevens, using Suomi NPP VIIRS data from Miguel Román, NASA Goddard Space Flight Center (Black Marble 2016) — <https://earthobservatory.nasa.gov/images/144898>
- 地球の陸標高と陸海マスク: NASA Earth Observatory imagery based on data from GEBCO (General Bathymetric Chart of the Oceans, GEBCO_08 grid) — <https://visibleearth.nasa.gov/images/73934>。GEBCOのデータはGEBCOの利用条件（出典の明記）に従います。<https://www.gebco.net/data-products/gridded-bathymetry-data>
- 島・月面・施設の近景の質感、スキャン岩（`moon_01`〜`moon_04`、`moon_dusted_02`/`04`、`moon_macro_01`、`moon_flat_macro_01`、`moon_footprints_01`/`02`、`moon_track_01`、`moon_meteor_01`、`coast_sand_01`、`damp_beach_sand`、`rock_face`、`rocky_gravel`、`dry_ground_01`、`aerial_grass_rock`、`coral_gravel`、`concrete_floor_01`、`metal_plate`、`metal_plate_02`、`blue_metal_plate`、`painted_metal_shutter`、`worn_asphalt`、`moon_rock_01`〜`07`）: Poly Haven（<https://polyhaven.com>）。CC0 1.0（パブリックドメイン相当）で、帰属の表示は不要ですが、出典として記載します。
- アルプスの標高（`Assets/Omni/Demos/Shared/Earth/Data/Alps/AlpsDem30m.bytes`・`AlpsDem90m.bytes`）: Copernicus DEM GLO-30 — <https://registry.opendata.aws/copernicus-dem>。範囲の切り出し、平均、0.1 m刻みの量子化で加工しました。
  - produced using Copernicus WorldDEM-30 © DLR e.V. 2010-2014 and © Airbus Defence and Space GmbH 2014-2018 provided under COPERNICUS by the European Union and ESA; all rights reserved.
  - The organisations in charge of the Copernicus programme by law or by delegation do not incur any liability for any use of the Copernicus WorldDEM-30.
- アルプスの湖（`Assets/Omni/Demos/Shared/Earth/Data/Alps/AlpsLakes.bytes`）: HydroLAKES v1.0（Messager, Lehner, Grill, Nedeva, Schmitt (2016), *Nature Communications* 7, 13603, [doi:10.1038/ncomms13603](https://doi.org/10.1038/ncomms13603)） — <https://www.hydrosheds.org/products/hydrolakes>。[CC BY 4.0](https://creativecommons.org/licenses/by/4.0/)。範囲と重なる湖を切り出し、湖面の高さをCopernicus DEMから付けて、独自の形式へ変えました。
- SolarSystemデモのBGM`Assets/Omni/Demos/SolarSystem/Audio/claimed_by_the_void_loop.mp3`: Vitalezzz, "Claimed by the Void"（ループ版） — <https://opengameart.org/content/claimed-by-the-void>。CC0 1.0（パブリックドメイン相当）で、帰属の表示は不要ですが、出典として記載します。
- 音声`Audio/LunarScore.wav`と`Audio/CabinAmbience.wav`（キャビンの環境音）: AI（生成AI）により生成したものです。第三者の既存の音源やサンプルは含みません。

NASAの名称や識別標章は、NASAによるOmniの承認を意味しません。

## NASA / USGS / ESA imagery and JPL / NAIF data (Solar System demo)

SolarSystem デモは NASA・USGS・ESA の資料を描画用に加工しています。取得元・sha256・加工記録は `ExternalData/SolarSystem/sources.json` と `derived.manifest.json` にあります。デモと派生データは非営利限定で配布し、Core と Samples の商用ライセンスは維持します。デモ ZIP の `LICENSE.md` が専用条件、`CORE-LICENSE.md` が同梱 Core の条件です。各第三者素材の元のライセンスによる独立した権利は保持されます。

- **Mars / 火星**: ESA, J. Carter (Mars Express OMEGA); ESA/Mars Express/OMEGA (PI J.-P. Bibring, IAS); Ody et al. (2012), JGR Planets 117, [doi:10.1029/2012JE004117](https://doi.org/10.1029/2012JE004117)。[ESA Planetary Science Archive](https://psa.esa.int/) / [Mars maps](https://www.cosmos.esa.int/web/psa/mars-maps)、`MEX-M-OMEGA-5-DDR-GLOBAL-MAPS-V1.0`、`ALBEDO_R1080_EQU_MAP.IMG` (1.08 µm)。[ESA Archive Terms](https://www.cosmos.esa.int/web/esdc/terms-and-conditions) と [CC BY-NC 3.0 IGO](https://creativecommons.org/licenses/by-nc/3.0/igo/) ([legal code](https://creativecommons.org/licenses/by-nc/3.0/igo/legalcode.en))。**非営利のみ**。商用利用は ESA (data.licences@esa.int) の事前承認が必要です。球テクスチャと色タイル・pack は、反射率の復号、欠測補間、観測帯の縞の低減、明るさ調整、反射率からの偽色、リサンプリング、JPEG 化、タイル焼成を行った派生物です。OMEGA 由来画像・データの AloneCraft による改変部分も CC BY-NC 3.0 IGO で提供します。出典・ライセンスリンク・改変表示を保持してください。Viking 彩色と VTAD は現在の火星の色の原本ではありません。
- **Mercury / 水星**: NASA/JHUAPL/Carnegie Institution of Washington, MESSENGER MDIS WAC global colour mosaic v3 (750 nm); USGS Astrogeology; Becker et al. (2009), Hawkins et al. (2009)。[USGS 全球カラーモザイク](https://astrogeology.usgs.gov/search/map/mercury_messenger_mdis_global_color_mosaic_665m)。測光補正済み I/F を線形で読み、欠測を補い、表示用の灰褐色を掛けています。PIA15063・形態用 250 m・LOI 166 m は現行色の原本ではありません。
- **Venus / 金星**: NASA/JPL Magellan; Ford & Pettengill (1992), JGR 97; Pettengill et al. (1992); USGS Astrogeology。[Fresnel Reflectivity 4641 m](https://astrogeology.usgs.gov/search/map/venus_magellan_fresnel_reflectivity_global_4641m)。高度計由来の反射率を表示用に変換し、緯度の中央値をそろえ欠測を補間しています。可視光写真や SAR レーダーの陰影画像ではありません。
- **Titan / タイタン**: NASA/JPL-Caltech/Univ. Arizona, Cassini ISS, [PIA22770 “Titan Mosaic: The Surface Under the Haze”](https://science.nasa.gov/photojournal/titan-mosaic-the-surface-under-the-haze/)。938 nm の正規アルベドを経度 0°始まりから共通経度へ巻き、表示用の色へ変換しています。
- **Pluto / Charon**: NASA/JHUAPL/SwRI, New Horizons LORRI; Buratti et al. (2017), Icarus 287。[PDS Small Bodies Node, New Horizons derived data / plutosystem_geophysics/albedo](https://pdssbn.astro.umd.edu/holdings/pds4-nh_derived-v4.0/plutosystem_geophysics/albedo/)。`nh_pluto_bond.img` (5.01 km/画素) と `nh_charon_bond.img` (2.51 km/画素) の Bond アルベドを撮影域の低周波の基準とし、モザイクから陰影を減らした細部を重ねます。未撮影の南側は推定であり実測ではありません。
- **Jupiter / 木星**: NASA/JPL/Space Science Institute, Cassini PIA07782。
- **Sun, Saturn and its rings, Uranus, Neptune, initial satellite textures / shapes**: [NASA VTAD 3D Resources](https://science.nasa.gov/3d-resources/)。Mimas・Phobos・Deimos は形状も使用し、Phobos・Deimos の形状は NASA/JPL-Caltech に基づきます。VTAD は初期画像の出典であり、反射率資料へ差し替えた天体の現行色を表すものではありません。
- **USGS 高解像度モザイク**: USGS Astrogeology Science Center、[planetary maps](https://planetarymaps.usgs.gov/mosaic/)。Io・Europa・Ganymede・Callisto・Iapetus・Rhea・Tethys・Dione・Enceladus・Triton・Pluto・Charon・Ceres などの NASA 探査機画像 (Voyager、Galileo SSI、Cassini ISS、New Horizons、Dawn FC)。陰影除去の適用は Callisto・Ganymede・Europa・Rhea・Dione・Tethys・Enceladus・Iapetus・Triton・Ceres・Ariel・Titania・Pluto・Charon の 14 天体。Umbriel・Oberon・Miranda はしきい値判定で据え置き、Io は含めません。暗い画素の色相は全球平均へ寄せ、高さは単一画像からの推定です。
- **Earth / 地球**: EarthToMoon と共用の NASA Earth Observatory Blue Marble: Next Generation (Reto Stöckli)、Black Marble 2016 (Joshua Stevens, Suomi NPP VIIRS / Miguel Román, NASA GSFC)、GEBCO に基づく陸海マスク。詳細は上記を参照してください。
- **Moon / 月**: NASA/GSFC/ASU, LROC WAC Hapke-normalised colour mosaic、[CGI Moon Kit / SVS 4720](https://svs.gsfc.nasa.gov/4720/)、visualiser Ernie Wright (USRA)。球は 8192 px JPEG、地表色は 16-bit sRGB 16k から生成します。地形は上の NASA lunar data を参照してください。

現行の反射率生成器は `Tools/PrepareSolarSystemAlbedoGlobes.py` (水星・火星)、`PrepareSolarSystemShadingFreeGlobes.py` (タイタン・金星)、`PrepareSolarSystemDeshadedGlobes.py` (上記 14 天体)、地表 pack の前処理は `PrepareSolarSurfaces.py`。以前のテクスチャは git 履歴から取得します。記録中の `PrepareSolarSystemBestMaps.py` は現存せず、そのスクリプトによる再生成はできません。Tools はローカル専用で新規 clone に含まれません。

軌道・自転は JPL Solar System Dynamics (E. M. Standish, Table 1)、NAIF `pck00011.tpc` (IAU WGCCRE 2015, Archinal et al. 2018) と `gm_de440.tpc` (DE440)、[JPL Horizons](https://ssd.jpl.nasa.gov/horizons/) の暦への当てはめに基づきます。土星の環の寸法は NASA NSSDC Saturn Ring Fact Sheet。ケレスと冥王星系重心は Horizons 日心ベクトル、カロンの半長軸 19,596 km は Brozović et al. (2015) を使用します。

これらは科学解析用の元データではありません。NASA・USGS・JPL・ESA と各研究者の名称や識別標章は、それらによる Omni の承認を意味しません。

## Cosmic Scale demo

CosmicScaleデモは新しい外部の画像・動画・テクスチャを含みません。木星から先の天体（ガス惑星、恒星、ブラックホール、星雲、星団、銀河、大規模構造、観測可能な宇宙）と星空は、すべてシェーダーの手続き生成です。形は特定の写真や論文の図をなぞっていない概略です（宇宙マイクロ波背景放射のような殻も手続き生成の揺らぎで、Planckの観測図ではありません）。

- 地球と月の画像は、上の「Earth imagery」と「NASA lunar data」の資産（`Demos/Shared/Earth/Textures/`、`Demos/Shared/Moon/Textures/LrocGlobal4k.png`）を参照で再利用しています。
- 天体の寸法・質量・位置は公表された事実の値で、出典（NASA・ESAの資料と査読論文）を`Assets/Omni/Demos/CosmicScale/Runtime/Catalog/CosmicCatalog.cs`の各段に記録しています。説明文は出典の文章を写さず、独自に書いています。推定の幅が大きい値は画面に「大きさの推定には幅があります」と表示します。
- 日本語の表示はOSのフォントを実行時に使うだけで、フォントを再配布しません。
- BGM`Assets/Omni/Demos/CosmicScale/Audio/cosmic_navigation_loop.ogg`: Synth-thetic, "Cosmic Navigation" — <https://opengameart.org/content/cosmic-navigation>。CC0 1.0（パブリックドメイン相当）で、帰属の表示は不要ですが、出典として記載します。配布元のループ用FLACを、サンプル数を変えずにOGG Vorbisへ変換しました。
- CosmicHierarchy（同じデモの2つ目のScene）のBGM`Assets/Omni/Demos/CosmicScale/Audio/outer_space_loop.ogg`: wipics, "Outer Space Loop" — <https://opengameart.org/content/outer-space-loop>。CC0 1.0（パブリックドメイン相当）で、帰属の表示は不要ですが、出典として記載します。配布元のMP3（`outer_space_2.mp3`）から、エンコーダーが前後に加えた無音（先頭528サンプル、末尾2165サンプル）を除き、OGG Vorbisへ変換しました（ループの継ぎ目に隙間を作らないため）。
- CosmicEvents（同じデモの3つ目のScene）のBGM`Assets/Omni/Demos/CosmicScale/Audio/last_journey_loop.ogg`: Crocdent, "Last Journey" — <https://opengameart.org/content/last-journey>。CC0 1.0（パブリックドメイン相当）で、帰属の表示は不要ですが、出典として記載します。ループ用の素材の終わりの20 msを始めへ重ね、継ぎ目をなくしました。
- `Assets/Omni/Demos/CosmicScale/Audio/outer_space_seamless.ogg`は、上の"Outer Space Loop"（wipics、CC0 1.0）から、継ぎ目なく繰り返せる範囲を切り出したものです。
- ナレーションの声（`Assets/Omni/Demos/CosmicScale/Audio/Voice/`）: VOICEVOX:青山龍星。音声合成ソフトVOICEVOX（<https://voicevox.hiroshiba.jp/>）で作成しました。声の利用には、VOICEVOXの利用規約（<https://voicevox.hiroshiba.jp/term/>）と青山龍星の利用規約が適用されます。声を使う人も、これらの規約を守る必要があります。
- CosmicHierarchyの天体・銀河・銀河団の位置・距離・寸法と座標系の定義は公表された事実の値で、出典を`Assets/Omni/Demos/CosmicScale/Runtime/Hierarchy/CosmicHierarchyCatalog.cs`の各ノードと`CosmicFrames.cs`・`CosmicOrbit.cs`に記録しています。推定で補った位置・形は画面に「推定」と表示します。
- CosmicHierarchyの恒星の点群（`Assets/Omni/Demos/Shared/Sky/Data/HierarchyStars.bytes`）: エール輝星カタログ第5版（Yale Bright Star Catalog, 5th Revised Ed.、Hoffleit & Warren 1991）。NASA HEASARCの`bsc5p`表から取得しました。パブリックドメインです。赤経・赤緯・V等級・B−V・スペクトル型・視差から、位置（一部はスペクトル型からの推定距離）・絶対等級・色を計算した小さなバイナリだけを同梱し、元の表は同梱しません。
- CosmicHierarchyの銀河の点群（`Assets/Omni/Demos/CosmicScale/Data/HierarchyGalaxies.bytes`）: 2MASS Redshift Survey（Huchra et al. 2012, ApJS 199, 26）。NASA HEASARCの`twomassrsc`表から取得しました。赤経・赤緯・視線速度・Ks等級・形態から、位置・絶対等級・形態の区分を計算した小さなバイナリだけを同梱し、元の表は同梱しません。
  - This research has made use of data and/or software provided by the High Energy Astrophysics Science Archive Research Center (HEASARC), which is a service of the Astrophysics Science Division at NASA/GSFC.
  - This publication makes use of data products from the Two Micron All Sky Survey, which is a joint project of the University of Massachusetts and the Infrared Processing and Analysis Center/California Institute of Technology, funded by the National Aeronautics and Space Administration and the National Science Foundation.
- CosmicHierarchyの天の川の円盤の大部分と、2MRSより遠い宇宙の網の点は、公表された密度モデル（指数円盤など）に沿った手続き生成の推定です。いて座A*への突入の場面は、NASA SVS 14576の演出を参考に、シュバルツシルト時空の光線追跡で独自に描いています。NASAの映像・画像は使っていません。

NASA、ESAの名称や識別標章は、それらの機関によるOmniの承認を意味しません。
