# Earth to Moon 2 デモ設計

## 範囲

Earth to Moon 2 は、Earth to Moon の見た目を作り直す兄弟デモである。赤道の島から軌道エレベーターで宇宙へ上がり、静止軌道で乗り換えて月面へ降りるまでを、Logical 座標と Radial 表示で連続的に扱う。Scene は `Assets/Omni/Demo/EarthToMoon2/EarthToMoon2.unity`。Scene、Runtime/Editor asmdef、テストが現在の実装状態の根拠であり、本書は構造と運用上の制約だけを記載する。

受入が済むまで、製品デモ（Build Settings）は Earth to Moon のままとする。Earth to Moon の見た目と挙動は変えない。

## 構成

- 実装は `Omni.EarthToMoon2.Runtime` / `Omni.EarthToMoon2.Editor` asmdef（namespace `Omni.EarthToMoon2`）に置く。Earth to Moon の Scripts は Assembly-CSharp に属していて asmdef から参照できないため、演出計算（Math、TetherModel、RideModel、Director、HUD など）は fork している。
- `EarthToMoon2TetherModel` と、月側（本編 240 秒以降）の `EarthToMoon2RideModel` は、Earth to Moon と同じ値を保つ。一致は `Omni.EarthToMoon2.Tests` のパリティテストで固定する。地球側は、アンカー経度とパッド標高の分だけ意図的に異なる。
- 倍精度と Logical Scalar の相互変換は `EarthToMoon2ScalarConversion` を使う。Radial.Runtime の同等 API は internal だからで、internal 実装との一致をテストで確認する。
- 地球は PlanetSurface の天体(`EarthToMoon2EarthSurface`、`Configuration/EarthSurface.asset`)として表示する。高さは NASA/GEBCO の陸標高(海面=0、起伏比0)、表示は `Shaders/EarthSurfaceLit.shader`(昼・夜の街明かり・陸海の反射差・雲の被覆)。天体座標(+Z北極、+Y経度0)はアンカー経度を親空間の+Zへ向ける回転で置く。施設パッドは海抜12m(`EarthPadElevation`)で、`EarthPoint` の高さ0はこの面である。
- 月面は Earth to Moon と同じ PlanetSurface の共有資産（`MoonProcedural.asset` / `.mat`、LOLA、SLDEM、`SurfaceDetail.compute`）を参照する。共有 core を拡張するときは opt-in とし、Earth to Moon の出力を変えない。
- 構造物(地上アンカー、テザー、クライマー、軌道施設、輸送船、月面到着施設)は Earth to Moon の Primitive 部品を使わず、`EarthToMoon2MeshKit` のローポリ手続きメッシュで生成する(`EarthToMoon2SceneBuilder.Structures.cs`)。材質は `Tools/PrepareEarthToMoon2Surfaces.py` が Poly Haven(CC0)から生成した PBR テクスチャ(`Textures/Structures`)を使う。地上フレームのキャビン通過域(x=4〜8m)と、冒頭の降下経路・搭乗路(方位270度±12度)は空ける。塔は100m単位の剛体モジュールに分ける。
- Scene 内の Renderer が使う材質は、BRG sidecar 登録済みの Earth to Moon 共有材質か、`EarthToMoon2/Materials` 配下の専用生成物だけとする。`EarthToMoon2Validation` がこれを検査する。

## データと時間

- 地上アンカーは太平洋赤道（緯度 0、経度 -150）の架空の火山島に置く。局所フレーム `EarthPoint` は経度に依存しない。経度が影響するのは、地球テクスチャや太陽との向きの対応だけである。
- 本編は 360 秒、11 章。上昇区間（28〜125 秒）の高度は、節点（床、1 km、30 km、200 km、静止軌道）を log(高度+10) 上の単調 3 次 Hermite でつなぐ。節点ごとに停止せず、雲の層（2 km）は章 2、カーマン線（100 km）は章 3 の中で通過する。
- 上昇中は、水平線の見下ろし角だけ視線を下げる。これで地球の縁と、暗くなっていく空が画面に残る。
- 月側確認区間（85 秒）は、本編の 265〜360 秒を圧縮したもの。

## 照明（意図的な非物理）

地球アンカー（面法線 +Z）と月アンカー（面法線 -Z）は向きが逆なので、一つの太陽で両方を良い角度に照らすことはできない。そこで `EarthToMoon2PhaseLighting` は、島では朝の高度 35 度、月面では高度 12 度に太陽を置き、地球が画面外になる本編 205〜235 秒で方向を補間する。これは演出上の選択であり、天文暦に基づく太陽位置ではない。

Radial 描画では Unity のフォグを使わない。空気遠近は大気合成パスが担う。

## 大気

- `EarthToMoon2Atmosphere`(Main Camera)が、カメラ描画の開始時にそのカメラの Renderer へだけ全画面パスを追加する(共有の URP Renderer 資産は変更しない)。パスは不透明描画の後(`BeforeRenderingTransparents`)に `Shaders/AtmosphereComposite.shader` を描く。
- 深度はカメラの深度アタッチメントを明示的に読み、`OmniRadialScreenToPhysicalCameraRelative` で物理距離へ戻して散乱を積分する(`_CameraDepthTexture` の複製は、このタイミングで束縛されていなかった)。視線方向は写像の前後で同じ。20km 超で地球へ当たる画素は、球との解析交点距離を使う。
- 散乱は Rayleigh・Mie(晴れた海洋性大気)・オゾンの単一散乱と、等方的な多重散乱の近似(km 単位、大気上端 +100km)。高度とともに空が暗くなり、地球の縁が光る表現はこのモデルから出る。
- 透明物(窓ガラス)は大気の後に描かれるため、拡散色を暗くして映り込みだけを残す。

## 資産とライセンス

- 製品デモに含めてよいのは、CC0、NASA/NOAA の公開データ、手続き生成物、リポジトリ内のスクリプトから再生成できる生成物だけである。
- Quixel（Fab）の素材は `Assets/Development/LocalOnly/Fab/` のローカル上書き層にだけ置く。製品パスからは参照しない。`Assets/Omni` は配布パッケージの対象だからである。
- 出典とライセンスは `ExternalData/EarthToMoon2/sources.json`(元データ: URL、ライセンス、帰属、sha256)と `derived.manifest.json`(生成物: 加工条件、sha256)で管理する。元データは `Tools/Get-EarthToMoon2Original.py` で `ExternalData/EarthToMoon2/Originals/`(Git管理外)へ取得・検証し、地球テクスチャは `Tools/PrepareEarthToMoon2Earth.py` で生成する。

## 月面の足元の目標(S8)

ユーザー提供の参照写真を基準とする。目の高さ約1.6m、見下ろし15〜25度で次が見分けられること。

- 足跡: ブーツ長約30cm、靴底の溝の間隔約2〜3cm。縁は崩れる。
- 地面の粒度: 細かいレゴリスに、数cmの土塊と小石が混じる。
- 小クレーター: 直径約1〜2m、同心円状の縁と内側の段差。
- 照明: 低い太陽による長く硬い影。影側はほぼ黒で、照り返しがわずかにある。
- 地平線: 数km先で曲率により切れる。

参照写真の地球は合成で大きく描かれている(視直径約15度)。デモは実寸(約1.9度)を保ち、大きく見せる場合は画角で寄せる。

## 確認

- Editor の操作は `Tools/Invoke-EarthToMoon2.ps1` から `Temp/EarthToMoon2/request.txt` 経由で行う。コマンドは `build`（役割 ID ごとの差分生成、冪等）、`validate`（配線と材質の検査）、`test`（`Omni.EarthToMoon2.Tests` と関連する契約テスト）、`capture:<秒>:<名前>`（Main Camera を 1920x1080 で `Logs/EarthToMoon2/Captures/` へ保存）、`play`、`stop`、`seek:<秒>`。
- Edit Mode の撮影には、Play 開始時に初期化される要素（月面 LOD など）が写らない。受入画像は Play 中に撮る。
- 共通の証拠規則は [Verification](../Verification.md) を参照する。

## 未決定事項

- 島と海の近景、雲の立体表現、月面の近接質感は、段階ごとに実装してから本書へ反映する。大気は単一散乱の直接計算で、LUT化と空の環境光への反映は未実装。
- 製品デモを Earth to Moon 2 へ切り替える時期は、受入後に決める。
