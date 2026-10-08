# Third-Party Notices

Omniに同梱される第三者提供データとサンプル資産の通知です。

## Unity Technologies

次の資産にはUnity Technologiesが提供するUnityまたはUniversal Render Pipelineのサンプルを利用しています。

- URPのShaderの派生物は同梱しません。対数レンダリングへの切替で、お使いのプロジェクトのURP（`com.unity.render-pipelines.universal`）のShader・Shader Graph・HLSLから、そのプロジェクトの`Assets/Radial`（追跡しない）へ生成します。生成物はURPのソースファイルの派生物で、同じUnity Companion Licenseに従います。
- `Assets/Omni/Runtime/UI/UnityDefaultRuntimeTheme.tss`

Copyright © Unity Technologies ApS.

これらはUnity依存プロジェクト向けのUnity Companion Licenseに従います。

<https://unity.com/legal/licenses/unity-companion-license>

明示的な定めがある場合を除き、対象ソフトウェアは無保証で提供されます。利用条件の全文は上記ライセンスを確認してください。

## NASA lunar data

`Assets/Omni/Demo/PlanetSurface/Data`と`Assets/Omni/Demo/PlanetSurface/Textures`の月面カラーおよび標高データは、NASA Scientific Visualization Studio、Lunar Reconnaissance Orbiter Camera（LROC）、Lunar Orbiter Laser Altimeter（LOLA）の公開データを加工したものです。SLDEM2015についてはBarker et al. (2016), *Icarus* 273, 346–355を参照しています。

- NASA SVS source: <https://svs.gsfc.nasa.gov/4720/>
- Planetary Geology, Geophysics and Geochemistry Laboratory product information: <https://pgda.gsfc.nasa.gov/products/54>

同梱データの加工内容、寸法、SHA-256、座標規約はEarthToMoonのデータmanifestに記録されています。NASAの名称や識別標章は、NASAによるOmniの承認を意味しません。

## Earth imagery, GEBCO elevation, Poly Haven textures and Noto Sans JP (Earth to Moon demo)

`Assets/Omni/Demo/EarthToMoon`（と、これを読むSolarSystemデモの地球）の資産は、次の出典を加工したものです。取得元URL、SHA-256、加工条件は`ExternalData/EarthToMoon/sources.json`と`derived.manifest.json`に記録されています（`Tools/Get-EarthToMoonOriginal.py`、`Tools/PrepareEarthToMoonEarth.py`などで再生成できます）。

- 地球の昼の画像: NASA Earth Observatory, Blue Marble: Next Generation with Topography and Bathymetry (Reto Stöckli) — <https://visibleearth.nasa.gov/images/73751>
- 地球の雲の画像: NASA Goddard Space Flight Center, Blue Marble clouds (Reto Stöckli) — <https://visibleearth.nasa.gov/images/57747>
- 地球の夜の画像（街明かり）: NASA Earth Observatory images by Joshua Stevens, using Suomi NPP VIIRS data from Miguel Román, NASA Goddard Space Flight Center (Black Marble 2016) — <https://earthobservatory.nasa.gov/images/144898>
- 地球の陸標高と陸海マスク: NASA Earth Observatory imagery based on data from GEBCO (General Bathymetric Chart of the Oceans, GEBCO_08 grid) — <https://visibleearth.nasa.gov/images/73934>。GEBCOのデータはGEBCOの利用条件（出典の明記）に従います。<https://www.gebco.net/data-products/gridded-bathymetry-data>
- 島・月面・施設の近景の質感、スキャン岩（`moon_01`〜`moon_04`、`moon_dusted_02`/`04`、`moon_macro_01`、`moon_flat_macro_01`、`moon_footprints_01`/`02`、`moon_track_01`、`moon_meteor_01`、`coast_sand_01`、`damp_beach_sand`、`rock_face`、`rocky_gravel`、`dry_ground_01`、`aerial_grass_rock`、`coral_gravel`、`concrete_floor_01`、`metal_plate`、`metal_plate_02`、`blue_metal_plate`、`painted_metal_shutter`、`worn_asphalt`、`moon_rock_01`〜`07`）: Poly Haven（<https://polyhaven.com>）。CC0 1.0（パブリックドメイン相当）で、帰属の表示は不要ですが、出典として記載します。
- SolarSystemデモのBGM`Assets/Omni/Demo/SolarSystem/Audio/claimed_by_the_void_loop.mp3`: Vitalezzz, "Claimed by the Void"（ループ版） — <https://opengameart.org/content/claimed-by-the-void>。CC0 1.0（パブリックドメイン相当）で、帰属の表示は不要ですが、出典として記載します。
- 音声`Audio/LunarScore.wav`と`Audio/CabinAmbience.wav`（キャビンの環境音）: AI（生成AI）により生成したものです。第三者の既存の音源やサンプルは含みません。
- HUDの日本語フォント`UI/Fonts/EarthToMoonHudJP.ttf`: Noto Sans JP（weight 400）の部分集合。SIL Open Font License 1.1、ライセンス全文は`Assets/Omni/Demo/EarthToMoon/UI/Fonts/OFL.txt`です。

NASAの名称や識別標章は、NASAによるOmniの承認を意味しません。

## NASA planetary imagery, models and JPL / NAIF data (Solar System demo)

SolarSystemデモの天体画像と形状は、次のNASAの公開資料を加工したものです。取得元URL、SHA-256、加工内容と検証値は`ExternalData/SolarSystem/sources.json`と`ExternalData/SolarSystem/derived.manifest.json`に記録されています（`Tools/Get-SolarSystemOriginal.py`、`Tools/PrepareSolarSystemTextures.py`、`Tools/PrepareSolarSystemSatellites.py`で再生成できます）。

- Sun, Saturn and Saturn's rings, Uranus, Neptune, Jupiter, Mars and 19 satellites (Phobos, Deimos, Io, Europa, Ganymede, Callisto, Mimas, Enceladus, Tethys, Dione, Rhea, Titan, Iapetus, Miranda, Ariel, Umbriel, Titania, Oberon, Triton): NASA Visualization Technology Applications and Development (VTAD) 3D models（<https://science.nasa.gov/3d-resources/>）。Mimas、Phobos、Deimosは形状も使います。Phobos、Deimosの形状はNASA/JPL-Caltechの資料に基づきます。
- Mercury: NASA/Johns Hopkins University Applied Physics Laboratory/Carnegie Institution of Washington (MESSENGER, PIA15063)
- Venus: NASA/JPL-Caltech, Magellan radar mosaic (NASA 3D Resources)
- Jupiter: NASA/JPL/Space Science Institute (Cassini, PIA07782)
- Earth（EarthToMoonデモの資産を共用）: NASA Earth Observatory, Blue Marble: Next Generation (Reto Stöckli)の昼・雲の画像、NASA Earth Observatory images by Joshua Stevens, using Suomi NPP VIIRS data from Miguel Román, NASA's Goddard Space Flight Center（Black Marble 2016）の夜の画像、およびGEBCO（General Bathymetric Chart of the Oceans）に基づく陸海マスク
- Io, Europa, Ganymede, Callisto, Iapetus, Rhea, Tethys, Dione, Enceladus, Triton, Mercury, Mars, Pluto, Charon, Ceres（高解像度化したテクスチャ）: USGS Astrogeology Science Center（Astropedia、<https://planetarymaps.usgs.gov/mosaic/>）が公開するNASAの探査機画像のグローバルモザイク（Voyager、Galileo SSI、Cassini ISS、MESSENGER MDIS、Viking Orbiter、New Horizons LORRI/MVIC、Dawn Framing Camera）。米国政府の著作物です。8192 px幅のJPEG（ケレスは元の7383 px）に加工し（色の元画像がない天体は白黒のまま。冥王星・カロン・ケレスは白黒の地図へ想定のアルベド色を掛け、冥王星とカロンの撮影されていない南側は推定で埋めています）、正確な元ファイル、SHA-256、加工内容は`ExternalData/SolarSystem/sources.json`と`derived.manifest.json`にあります（`Tools/PrepareSolarSystemBestMaps.py`）。
- Moon: NASA/Goddard Space Flight Center/Arizona State University, LROC WAC color mosaic（CGI Moon Kit、SVS 4720、<https://svs.gsfc.nasa.gov/4720/>）の16384 px版を8192 px幅のJPEGにしたもの（`Textures/Moon.jpg`、PlanetSurfaceの4k版と同じ向き）。Moonの形状・地形データは上の「NASA lunar data」を参照

軌道と自転の計算には、次の値を使っています。

- JPL Solar System DynamicsのKeplerian Elements for Approximate Positions of the Major Planets（E. M. Standish、Table 1）
- NAIF generic PCK `pck00011.tpc`（IAU WGCCRE 2015、Archinal et al. 2018）と`gm_de440.tpc`（質量のGM値、DE440）
- 月と19衛星の位置は、JPL Horizons System（<https://ssd.jpl.nasa.gov/horizons/>）の暦に当てた三角級数と歳差楕円（`Tools/FitSolarSystemMoonSeries.py`、`Tools/FitSolarSystemSatelliteElements.py`）です。精度は設計書（`Docs/Plans/SolarSystemDesign.md`）に記録しています。
- 土星の環の寸法: NASA NSSDC Planetary Fact Sheet（Saturn Ring Fact Sheet）
- 冥王星系の重心とケレスの日心位置は、JPL Horizons System（<https://ssd.jpl.nasa.gov/horizons/>）の太陽中心ベクトル（冥王星系の重心 = 9、ケレス = 2000001）に1年ごとの窓で当てた歳差つきケプラー楕円です（`Tools/FitSolarSystemDwarfElements.py`）。カロンは冥王星の赤道面の円軌道（半長軸19,596 km、Brozović et al. 2015）で、同期自転の向きは冥王星の経度0°です。冥王星・カロン・ケレスの自転と半径はNAIF `pck00011.tpc`、GMは`gm_de440.tpc`です。

これらの画像とデータは描画用に加工したもので、科学的な解析には元のデータを使ってください。NASA、JPLの名称や識別標章は、NASAによるOmniの承認を意味しません。

## Cosmic Scale demo

CosmicScaleデモは新しい外部の画像・動画・テクスチャを含みません。木星から先の天体（ガス惑星、恒星、ブラックホール、星雲、星団、銀河、大規模構造、観測可能な宇宙）と星空は、すべてシェーダーの手続き生成です。形は特定の写真や論文の図をなぞっていない概略です（宇宙マイクロ波背景放射のような殻も手続き生成の揺らぎで、Planckの観測図ではありません）。

- 地球と月の画像は、上の「Earth imagery」と「NASA lunar data」の資産（`Demo/EarthToMoon/Textures/Earth/`、`Demo/PlanetSurface/Textures/LrocGlobal4k.png`）を参照で再利用しています。
- 天体の寸法・質量・位置は公表された事実の値で、出典（NASA・ESAの資料と査読論文）を`Assets/Omni/Demo/CosmicScale/Runtime/Catalog/CosmicCatalog.cs`の各段に記録しています。説明文は出典の文章を写さず、独自に書いています。推定の幅が大きい値は画面に「大きさの推定には幅があります」と表示します。
- 日本語の表示はOSのフォントを実行時に使うだけで、フォントを再配布しません。
- BGM`Assets/Omni/Demo/CosmicScale/Audio/cosmic_navigation_loop.ogg`: Synth-thetic, "Cosmic Navigation" — <https://opengameart.org/content/cosmic-navigation>。CC0 1.0（パブリックドメイン相当）で、帰属の表示は不要ですが、出典として記載します。配布元のループ用FLACを、サンプル数を変えずにOGG Vorbisへ変換しました。
- CosmicHierarchy（同じデモの2つ目のScene）のBGM`Assets/Omni/Demo/CosmicScale/Audio/outer_space_loop.ogg`: wipics, "Outer Space Loop" — <https://opengameart.org/content/outer-space-loop>。CC0 1.0（パブリックドメイン相当）で、帰属の表示は不要ですが、出典として記載します。配布元のMP3（`outer_space_2.mp3`）から、エンコーダーが前後に加えた無音（先頭528サンプル、末尾2165サンプル）を除き、OGG Vorbisへ変換しました（ループの継ぎ目に隙間を作らないため）。
- CosmicHierarchyの天体・銀河・銀河団の位置・距離・寸法と座標系の定義は公表された事実の値で、出典を`Assets/Omni/Demo/CosmicScale/Runtime/Hierarchy/CosmicHierarchyCatalog.cs`の各ノードと`CosmicFrames.cs`・`CosmicOrbit.cs`に記録しています。推定で補った位置・形は画面に「推定」と表示します。
- CosmicHierarchyの恒星の点群（`Assets/Omni/Demo/CosmicScale/Data/HierarchyStars.bytes`）: エール輝星カタログ第5版（Yale Bright Star Catalog, 5th Revised Ed.、Hoffleit & Warren 1991）。NASA HEASARCの`bsc5p`表から取得しました。パブリックドメインです。赤経・赤緯・V等級・B−V・スペクトル型・視差から、位置（一部はスペクトル型からの推定距離）・絶対等級・色を計算した小さなバイナリだけを同梱し、元の表は同梱しません。
- CosmicHierarchyの銀河の点群（`Assets/Omni/Demo/CosmicScale/Data/HierarchyGalaxies.bytes`）: 2MASS Redshift Survey（Huchra et al. 2012, ApJS 199, 26）。NASA HEASARCの`twomassrsc`表から取得しました。赤経・赤緯・視線速度・Ks等級・形態から、位置・絶対等級・形態の区分を計算した小さなバイナリだけを同梱し、元の表は同梱しません。
  - This research has made use of data and/or software provided by the High Energy Astrophysics Science Archive Research Center (HEASARC), which is a service of the Astrophysics Science Division at NASA/GSFC.
  - This publication makes use of data products from the Two Micron All Sky Survey, which is a joint project of the University of Massachusetts and the Infrared Processing and Analysis Center/California Institute of Technology, funded by the National Aeronautics and Space Administration and the National Science Foundation.
- CosmicHierarchyの天の川の円盤の大部分と、2MRSより遠い宇宙の網の点は、公表された密度モデル（指数円盤など）に沿った手続き生成の推定です。いて座A*への突入の場面は、NASA SVS 14576の演出を参考に、シュバルツシルト時空の光線追跡で独自に描いています。NASAの映像・画像は使っていません。

NASA、ESAの名称や識別標章は、それらの機関によるOmniの承認を意味しません。

## Noto Sans JP (Solar System demo, WebGL)

`Assets/Omni/Demo/SolarSystem/Resources/SolarSystem/HudFont.ttf`は、Noto Sans JP（weight 400）の部分集合です（`Tools/Build-SolarSystemHudFont.py`が文言表の文字だけを取り出して作ります）。WebGLはOSのフォントを使えないためだけに同梱しており、デスクトップ版はOSの日本語フォントを使います。

© 2014-2021 Adobe (http://www.adobe.com/), with Reserved Font Name 'Source'.

SIL Open Font License, Version 1.1（<https://openfontlicense.org>）に従います。ライセンス全文は`Assets/Omni/Documentation/Licenses/NotoSansJP-OFL.txt`です。
