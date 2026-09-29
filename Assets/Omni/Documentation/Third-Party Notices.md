# Third-Party Notices

Omniに同梱される第三者提供データとサンプル資産の通知です。

## Unity Technologies

次の資産にはUnity Technologiesが提供するUnityまたはUniversal Render Pipelineのサンプルを利用しています。

- `Assets/Omni/Radial/Universal Render Pipeline`内のMaterial用22 Shader、Renderer2D内部用8 Shader、および`Assets/Omni/Radial/Hlsl`内の変更済み依存HLSL（URP `17.6.0`由来。ファイル単位の元論理パス・入力SHA-256・出力SHA-256・変換理由・分類は`StandardUrp.manifest.json`に記録）
- `Assets/Samples/Universal Render Pipeline/17.5.0/URP Package Samples/Decals/PaintSplat/PaintSplat_Graph.shadergraph`
- `Assets/Samples/Universal Render Pipeline/17.5.0/URP Package Samples/Decals/PaintSplat/PaintSplat_Mat.mat`
- `Assets/Omni/Runtime/UI/UnityDefaultRuntimeTheme.tss`
- `Assets/Omni/Demo/PlanetTour`内のUnityサンプル由来のモデル、マテリアル、照明資産

Copyright © Unity Technologies ApS.

これらはUnity依存プロジェクト向けのUnity Companion Licenseに従います。

<https://unity.com/legal/licenses/unity-companion-license>

明示的な定めがある場合を除き、対象ソフトウェアは無保証で提供されます。利用条件の全文は上記ライセンスを確認してください。

## NASA lunar data

`Assets/Omni/Demo/PlanetSurface/Data`と`Assets/Omni/Demo/PlanetSurface/Textures`の月面カラーおよび標高データは、NASA Scientific Visualization Studio、Lunar Reconnaissance Orbiter Camera（LROC）、Lunar Orbiter Laser Altimeter（LOLA）の公開データを加工したものです。SLDEM2015についてはBarker et al. (2016), *Icarus* 273, 346–355を参照しています。

- NASA SVS source: <https://svs.gsfc.nasa.gov/4720/>
- Planetary Geology, Geophysics and Geochemistry Laboratory product information: <https://pgda.gsfc.nasa.gov/products/54>

同梱データの加工内容、寸法、SHA-256、座標規約はEarthToMoonのデータmanifestに記録されています。NASAの名称や識別標章は、NASAによるOmniの承認を意味しません。

## NASA planetary imagery and JPL / NAIF model data (Solar System demo)

`Assets/Omni/Demo/SolarSystem/Textures`の天体画像は、次のNASAの公開資料を正距円筒図へ加工したものです。取得元URL、SHA-256、加工内容と検証値は`ExternalData/SolarSystem/sources.json`と`ExternalData/SolarSystem/derived.manifest.json`に記録されています（`Tools/Get-SolarSystemOriginal.py`、`Tools/PrepareSolarSystemTextures.py`で再生成できます）。

- Earth: NASA Earth Observatory, Blue Marble: Next Generation (Reto Stöckli) — <https://science.nasa.gov/earth/earth-observatory/blue-marble-next-generation/base-topography-bathymetry>
- Moon: NASA's Scientific Visualization Studio, CGI Moon Kit (LRO / LROC) — <https://svs.gsfc.nasa.gov/4720>
- Mercury: NASA/Johns Hopkins University Applied Physics Laboratory/Carnegie Institution of Washington (MESSENGER, PIA15063)
- Venus: NASA/JPL-Caltech, Magellan radar mosaic (NASA 3D Resources)
- Jupiter: NASA/JPL/Space Science Institute (Cassini, PIA07782)
- Sun, Saturn and Saturn's rings, Uranus, Neptune: NASA Visualization Technology Applications and Development (VTAD) 3D models
- Mars: NASA/JPL-Caltech, Mars 3D model

軌道と自転の計算には、JPL Solar System DynamicsのKeplerian Elements for Approximate Positions of the Major Planets（E. M. Standish、Table 1）、JPL Planetary Satellite Mean Elements、NAIF generic PCK `pck00011.tpc`（IAU WGCCRE 2015、Archinal et al. 2018）の値を使っています。これらの画像とデータは描画用に加工したもので、科学的な解析には元のデータを使ってください。
