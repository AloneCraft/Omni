# Cosmic Scale デモ設計

## 範囲

Cosmic Scale は、月から観測可能な宇宙まで、カメラがほぼ真後ろへ後退し続けて天体の大きさの違いを見せるデモである。Scene は `Assets/Omni/Demo/CosmicScale/CosmicScale.unity`。Omni を知らない Unity 開発者に「cm の細部から 10²⁷ m までを、ひとつの Logical 空間と 1 台の RadialCamera で途切れずに描ける」ことを一目で伝えるのが目的である。Scene、Runtime/Editor asmdef、テストが実装状態の根拠であり、本書は構造と運用上の制約だけを記載する。

2026-10-02 のユーザー判断:

- SolarSystem とは独立したデモにする（SolarSystem のコードに依存しない）。地球と月の画像だけ既存の共有資産を GUID 参照で再利用する。
- 梯子は各段の直径比 2〜10 倍で、実在の天体を可能な限り並べ、超巨大ブラックホールを含め、観測可能な宇宙で終える。
- 銀河までは「比較のための横並び」、超銀河団から先だけ天の川銀河を中心にした実際の位置（入れ子）にする。
- 表示は日英切替（既定は OS の言語、デスクトップは OS の日本語フォント）。Web（WebGPU）版は英語だけで、フォントを同梱しない（Unity の Web プレイヤーは OS・ブラウザのフォントを読めない）。

製品デモとして同梱し（`OmniProductDemo.CosmicScaleScenePath`）、Build Settings には登録しない。

## 構成

- asmdef は 2 つ。`Omni.CosmicScale.Runtime`（`Runtime`）、`Omni.CosmicScale.Editor`（`Editor`）。テストは `Assets/Development/Tests/EditMode/CosmicScale`（`Omni.CosmicScale.Tests`）。他のデモのコードは参照しない（Scalar と倍精度の変換、深度一致の include、球メッシュの生成は SolarSystem の複製）。
- Scene は `CosmicScaleSceneBuilder.Build()` が役割 ID（`CosmicScaleGeneratedRole`）ごとの差分で生成・更新する（GUID を保つ。MenuItem は持たない）。`LogicalWorld`（原点 = 天の川銀河の中心）の直下に 34 段（単位直径の球 + 種類ごとのシェーダー、恒星は子にコロナの殻）と `Main Camera`。ルートに `CosmicScale Director`、`CosmicScale HUD`、`Post Process`、`CosmicScale Music`、`RadialObserverRig`。URP のライトは使わない。
- 物理データ（寸法・出典・位置）は `CosmicCatalog`、見た目（材質の定数）は `CosmicScaleLooks`（Editor）、配置は `CosmicLayout`（純関数）、カメラは `CosmicShot`（再生位置 u の純関数）に分ける。天体の Logical 姿勢は保存した配置のまま変えず、自転や流れはシェーダーが時間で描く。

## データ

- 梯子（34 段）: 月、地球、海王星、木星、太陽、ポルックス、いて座A*、アルデバラン、デネブ、ベテルギウス、Stephenson 2-18、はくちょう座A のブラックホール、M87*、OJ 287 主ブラックホール、TON 618、キャッツアイ星雲（中心部）、環状星雲、らせん星雲、かに星雲、オリオン大星雲、わし星雲、オメガ星団、タランチュラ星雲、バーナード銀河、大マゼラン雲、天の川銀河、マリン1、IC 1101、アルキオネウス、局所超銀河団、ラニアケア超銀河団、スローン・グレートウォール、ヘルクレス座・かんむり座グレートウォール、観測可能な宇宙。隣どうしの直径比はすべて 2〜10 倍（テストで固定）。
- 寸法は十進文字列と単位（メートル、光年、太陽半径、太陽質量）で持ち、`Scalar.TryParse` で浮動小数点を経由せず Logical へ読む。ブラックホールの直径は事象の地平面 4GM/c²（太陽の GM = 1.32712440018e20 m³/s²）。
- 出典は各段に記録する（NASA の Fact Sheet、IAU の公称値、NASA・ESA の解説ページ、査読論文）。推定の幅が大きい段（Deneb、Betelgeuse、Stephenson 2-18、はくちょう座A、OJ 287、TON 618、タランチュラ星雲、マリン1、IC 1101、アルキオネウス、超銀河団とグレートウォール）は `Uncertain` にして画面に明示する。説明文は出典を写さず独自に書く。
- 入れ子の段の中心は赤経・赤緯・距離（局所超銀河団 = おとめ座銀河団 5380 万光年、ラニアケア = じょうぎ座銀河団 2.2 億光年、スローン・グレートウォール 10 億光年、ヘルクレス座・かんむり座グレートウォール 共動距離 160 億光年、観測可能な宇宙 = 原点）。ラベルだけの目印（アンドロメダ銀河、おとめ座銀河団、グレートアトラクター、かみのけ座銀河団、マリン1、IC 1101）も同じ規約で置く。

## 配置

- 比較の並び（銀河まで）: 下端（天体の半径）を共通の基準線に揃え、左（−X）から小さい順に、見た目の半径（ブラックホールは境界の球 10 Rs、恒星はコロナの一部）の和の 1.15 倍の間隔で、平面 Z = 0 に並べる。カメラは −Z 側にいるので互いに重ならない（テストで固定）。中心の間隔は倍精度で求め、Logical で順に足す（各段の差は自分の大きさ程度なので倍精度で十分、絶対位置は固定小数点で誤差なく積み上がる）。天の川銀河が原点なので、最初の月は原点から約 9e20 m にある（float32 なら位置の誤差は約 3.5e13 m）。
- 入れ子（超銀河団から先）: 赤道座標を、おとめ座銀河団の方向を X、おとめ座銀河団とグレートアトラクターが張る面の法線を Z とする座標系へ回して置く。局所超銀河団・ラニアケア・観測可能な宇宙は天の川銀河を含む（テストで固定）。

## カメラ

- 再生位置 u の純関数（`CosmicShot.Evaluate`）。u = i で i 段目を、見た目の枠取り半径が画面の高さの半分の 42%（最初の月だけ 92%）を占める距離から見る。距離はそれまでの段の最大値をとり、カメラは常に後退する（ブラックホールの円盤のように前の段の見た目が大きいときも前へ戻らない）。
- 段と段の間は距離の対数を補間し（見かけの縮小速度が一定）、注視点を距離の増え方に比例して次の段へ移す。横移動量が距離に比例するので画面上は一定の緩やかな流れになり、次の天体は画面の右端から現れる（テストで固定）。段の中の緩急は `f − 0.72/(2π)·sin(2πf)`。
- 向きはピッチ 7°（斜め上から）、ヨー 7° で、入れ子の段階だけヨーを最大 23° まで増やす。視野角 50°。
- 並びの最後（アルキオネウス）から入れ子へ移る区間で、並びの天体（天の川銀河を除く）を消し、構造を 1 つずつ出す。構造はカメラがその外へ出てから現れる（中から見た構造が画面を覆わないように）。
- 自動再生: 1 段 6 秒、最初に 3 秒、最後に 10 秒止まって最初へ戻る。Space 一時停止、←→ 前後の段へ移動、ホイール 0.1 段、Home 最初から、L 言語、M 音楽、O ワイプ、H UI 非表示、F3 技術情報。
- BGM: `Audio/cosmic_navigation_loop.ogg`（Synth-thetic「Cosmic Navigation」、CC0、OpenGameArt。配布元のループ用 FLAC をサンプル数を変えずに OGG へ変換）を `CosmicScaleMusic` がループ再生する。Windows は起動から、Web はブラウザの自動再生制限のため最初の入力から鳴らす。`cosmic-music=0` で無効。圧縮したままメモリに置く。
- ワイプ: 右下（画面の 28%）に製品の `RadialObserverRig`（Prefab のインスタンス、OrbitWipe）を置き、Radial で奥行きを対数で圧縮した世界を外から周回して見せる。ワイプの Camera は星空で消去し、ポスト処理と深度テクスチャ（ブラックホールのレンズの空の判定）を有効にする。HUD がワイプの枠と見出しを描き、対数の物差しはワイプと重ならないよう画面の上側（高さの 8〜66%）に置く。Rig の Prefab は Cinemachine を使う（このプロジェクトには入っている）。起動引数・URL クエリ `cosmic-u=`、`cosmic-autoplay=0`、`cosmic-lang=ja|en`。
- `RadialCamera` は SolarSystem と同じ（ThresholdLinearLog、線形半径 100 m、自動の Radial スケール、論理 near 3 cm、far = `Scalar.MaxValue`）。Game View の Radial（自己中心）は視線方向を保つので、見かけの大きさは実寸の透視と同じで、遠くの小さな天体は 1 画素未満になる。HUD は 1 段前までを個別のラベル、それより前の 1 画素未満の段を「月 … 木星」のように束ねたラベルで示す。

## 描画

- シェーダーは keyword なしで 7 本。天体は Radial 契約（`"OmniRadial"="True"`、全 `_RadialGlobal_*` の宣言、`RadialInject.hlsl`、深度を書くパスの `precise` 一致、`RadialPickingPass.hlsl`、全パス同一の `UnityPerMaterial`、頂点関数 1 引数、構造体に最初から `UNITY_VERTEX_INPUT_INSTANCE_ID`）。
  - `CosmicPlanetLit`（月・地球。既存画像、自転と雲の流れ）、`CosmicGasGiant`（木星・海王星）、`CosmicStarSurface`（恒星の表面）: 不透明。頂点・深度は `Common/CosmicOpaquePass.hlsl`。
  - `CosmicStarCorona`（加算の殻）、`CosmicBlackHole`、`CosmicVolume`（体積）: 半透明。`Common/CosmicShellPass.hlsl` がフラグメントで物体空間の視線を復元する（表面の点 = `OmniRadialDepthPosition` の同次除算、カメラ位置 = `OmniRadialLogicalEyePosition` の「中心 − 視点」を基底の逆で戻した値。`_WorldSpaceCameraPos` は 1e18 m を超えると仮置きになるので使わない）。`ZWrite Off` のまま殻の面の `SV_Depth` を書く。体積は `Cull Front` でカメラが内側でも描ける。
  - `CosmicSky`（スカイボックス、Radial 外）: 方向の格子のハッシュで画面の解像度の星を描く。天の川の中 → 銀河の外（遠方の銀河の場）→ 宇宙地図（黒）へ global で切り替える。
- 天体ごとに変わる値は材質へ書かない（BRG は材質の複製を一度だけ作るので、実行中の変更が届かない）。材質は段の番号だけを持ち、表示の重み・発光の倍率は global 配列 `_CosmicState[64]`、時間は `_CosmicTime`（周期 3600 秒で畳んだ秒）、主光源は `_CosmicKeyLight`、空は `_CosmicSky` で渡す。半透明の前後は Unity のソートが効かない（仮置きの Transform）ので材質の renderQueue で固定する（入れ子は外側ほど小さい値）。
- ノイズ: 不透明の天体は整数ハッシュ（pcg3d）の勾配ノイズと動く Worley を画素ごとに計算し、画素の大きさ（物体空間の座標の画面微分）より細かいオクターブを平均へ溶かす（近くでは細部、遠くでは大構造だけが残り、ちらつかない）。体積とブラックホールの円盤は、起動時に C# で決定論的に作る周期的な 3 次元テクスチャ `_CosmicNoise3D`（64³、RGBAHalf、資産として保存しない、`CosmicNoiseVolume`）を、画素の大きさから選んだミップマップの段で引く（光線の積分の中でハッシュから計算すると全画面で 100 ms を超えたため）。

### 動きの表現

- 木星（`CosmicGasGiantSurface.hlsl`）: 本体の自転（表示周期 120 秒）とは別に、緯度ごとの風速で標本化点を極軸まわりに回す（帯ごとに違う速さの流れ）。無限に溜まるせん断は 2 位相の周期リセット（30 秒、クロスフェード）で防ぐ。帯の境界の乱流はドメインワープの強さを風速の緯度微分に比例させる。大赤斑は局所の回転軸まわりに中心ほど速く回る楕円の渦で、経度方向に漂流する。寿命のある白い小渦 8 個が出現・成熟・消滅を繰り返す。実際の帯の相対流は自転の約 1% で見えないので、演出として 5〜10% に強めている。海王星は同じシェーダーで、赤道が逆行する風、大暗斑、明るい筋雲。
- 恒星（`CosmicStarSurfaceShading.hlsl`）: 粒状斑（動く Worley、2 世代のクロスフェード）、超粒状斑の網目（白色光では弱く）、差動回転、活動帯の黒点と周縁で明るい白斑、シードで決まるフレア、温度に応じた周縁減光と縁の赤み。温度・セルの数・コントラスト・活動度・時間の倍率・シードで個性を作り、大きな恒星ほどセルが大きく少なく、明暗が強く、ゆっくり変化する（太陽を拡大しただけに見せない）。色は温度から黒体の色を求めて最大の成分で正規化する。太陽だけは写真の印象に合わせて表示上の色温度を 4300 K にしている（演出）。
- コロナ（`CosmicStarCoronaShading.hlsl`）: 視線と中心の最接近距離から縁の外へ指数的に減る光と、方向ごとのノイズの筋をゆっくり回す。
- ブラックホール（`CosmicBlackHoleShading.hlsl`）: 境界の球（15 Rs、配置の広がり 10 Rs の 1.5 倍）の中で光線を逆にたどり、加速度 −(3/2)h²x/|x|⁵ で曲げる（シュバルツシルトのヌル測地線の空間への射影）。影、円盤の上下の像、ケプラー回転のドップラー効果と重力赤方偏移（強度 ∝ g⁴、色温度 ∝ g）。形は薄い円盤（はくちょう座A、OJ 287、TON 618）と、EHT の画像のような光子リングの近くの光学的に薄いガス（いて座A*、M87*）。実際の曲がりは弱い場で 2Rs/b と遠くまで続くので、どこで打ち切っても縁で急に歪みが始まる。そこで中心から 6 Rs までは厳密に曲げ、その外は加速度に 1 − smoothstep(6 Rs, 15 Rs, r) を掛けて境界でゼロへ滑らかに弱める（外側ほど歪みが柔らかくなる近似）。境界を 30 Rs にすると、主役の位置のカメラや隣のブラックホールが球の中に入り、後から描いたレンズの星空が主役の像を上書きしたため 15 Rs にした。描画順は大きいブラックホールから（renderQueue 3010〜3014）。曲げるのは星空だけ（CosmicSky の関数）で、置き換えるのは深度テクスチャで何も描かれていない（空の）画素だけ（このカメラだけ深度テクスチャを有効にする）。球の中に入った隣の天体を星空で塗りつぶさないため。不透明度は光の曲がりの大きさで決める（曲がりが小さい所は透明にして、後ろの本物の景色をそのまま見せる）。影と円盤はブラックホールの中心の深度を SV_Depth に書いて ZTest し、球の中でも中心より手前の天体は上書きしない。画面内の天体を不透明テクスチャから引いて曲げる方式は、隣の段の境界の球が画面を覆う区間で手前の恒星のずれた二重像を出したため使わない（2026-10-03、BRG でだけ見えたのは Legacy の描画順の違いによる）。
- 体積（`CosmicVolumeShading.hlsl`）: 環状・双極の惑星状星雲、超新星残骸の繊維、HII 領域（不規則な外形、塵の柱）、球状星団（視線に垂直な面の Plummer 分布の星）、円盤銀河（腕は剛体回転する密度波、星と塵は差動回転を 2 位相リセット、薄い板の中だけを積分）、楕円銀河、電波銀河（偽色）、宇宙の網（Worley の壁の 2 段、結節点が銀河団）、観測可能な宇宙（網と CMB を連想させる殻）。
- 体積の3次元密度（`CosmicVolumeAtlas`、`Shaders/CosmicVolumeBake.compute`）: 星雲・電波銀河のローブ（128³ × 8 スラブ）と円盤銀河（256×256×32 × 4 スラブ）を、起動時に compute shader で GPU に焼く（資産として保存しない。Web は解像度を半分）。材質は `_CosmicBody.w` にスラブの番号だけを持ち、テクスチャは global（BRG に材質の変更が届かないため）。値は平方根で 8 bit に入れ、シェーダーが 2 乗して戻す。ミップは画素の大きさで選び、スラブの奥行きは 2 の冪で境界がミップの区切りと揃うので隣と混ざらない。テクスチャより細かい模様は実行時の3次元ノイズで足す。compute shader が使えない環境は `_CosmicVolumeBaked = 0` で従来の解析的な形に戻る。
- 画像のガイド（開発用プロジェクトだけ）: `Assets/Development/CosmicScale/Resources/CosmicScaleGuides/<Id>.png` があれば、その星雲は手続き生成の形の代わりに画像から再構成する（`BakeGuided`）。ガイドは公式画像（ESO・ESA/Hubble、CC BY 4.0）から `GuideSources/make_guides.py`（`make_all.sh`）が作る、星を除いた 256×256 の RGBA（RGB = 線形の色、A = 塵、平方根で符号化）。再構成は、各画素の明るさを奥行きのガウス分布（球に近い厚さ、明るい所ほど厚い）へ配り、塵は手前の薄い吸収層にする。ガイドは主役のときのカメラの位置から画像の面へ透視投影して読むので、主役の視点では画像どおりに見え、奥行き方向の筋が出ない（真っすぐ奥へ押し出すと斜めの視線で筋になった）。ガイドの星雲は奥行きの層が薄いので歩数を 2 倍にする。出典の表示（`<Id>Credit.txt`）が無いガイドは使わず、使っている間は画面に出典とライセンスを出す（CC BY 4.0 の表示義務）。元画像とガイドは配布パッケージ（`Assets/Omni`）に含めない。出典の一覧は `Assets/Development/CosmicScale/GuideSources/SOURCES.md`。

## 照明と露出（演出）

- 惑星は演出用の主光源（`CosmicScaleDirector.KeyLightDirection`、カメラ側の左上から、全天体共通）で照らす。比較の並びは実際の位置ではないので、物理的な太陽の位置による照明ではない。URP の Lit 経路は使わない（Physical Lighting Data の Fail Closed の対象外）。
- 光を反射して見えるのは惑星だけ。恒星・ブラックホール・星雲・銀河は自ら光る放射（と塵の吸収）だけで、主光源の影響を受けない。照らされた球の鏡面反射に見える表現（恒星の白い丸いフレア、影に重なるジェットの根元）は使わない。反射星雲は扱わない。
- 小さい恒星の発光は、自分より大きい恒星が主役になる区間で 0.5 倍に抑える（大きさの比較を見やすくする演出で、「小さい星ほど暗い」という物理則ではない。`CosmicShot.ComparedStarEmission`）。
- 露出は再生位置 u の決定論的な関数（段の種類ごとの EV を補間）で、Volume の postExposure へ書く。ACES と Bloom（しきい値 1、強度 0.4）。

## 確認コマンド

- Editor（`Tools/Invoke-CosmicScale.ps1`、`Temp/CosmicScale/request.txt`）: `build`、`test`（`Omni.CosmicScale.Tests` と `OmniProductSceneLayoutTests`、結果 XML は `Logs/CosmicScale/Tests/last.xml`）、`open`、`play`、`stop`、`status`、`seek:<u>`、`pause`、`resume`、`shots`（各段の主役と、次の段が入ってくる途中の 67 枚。NaN/Inf が 0 で、主役の投影位置のまわりに描画があること。背景だけの画像は不合格）、`shot:<u>`、`grab:<名前>`（カメラだけ）、`screen:<名前>`（HUD を含む Game View）、`timing:<u>:<フレーム数>`、`gameview-float`（Game View を 1920x1080 の固定解像度にし、余分な Game View を閉じる。検証用 Editor 専用）、`gameview-rect`。

## 受入の結果（2026-10-03、隔離した Editor）

値は現時点の検証例で、恒久的な閾値ではない。

- EditMode: `Omni.CosmicScale.Tests` 16 件すべて成功。`OmniProductSceneLayoutTests` は 7 件中 6 件成功（`DevelopmentHasNoAcceptanceOrRelocatedReferenceScenes_AndOnlyApprovedSample` は `Assets/Development/Samples/UrpPackageSamples` の既存の状態で失敗し、本デモとは無関係）。
- Editor の Play、1920x1080 の Game View: shots 67/67（NaN/Inf 0）。
- Windows（D3D12）Player、1920x1080 のウィンドウ、垂直同期なし、RTX 4060 Ti（`build-windows` で 271.5 MB、`-cosmic-acceptance`、Player ログの例外 0）: 通し再生（23,808 フレーム）の平均 8.3 ms、p95 15.4 ms、p99 28.6 ms、最大 48.5 ms。各段の主役で止めた平均は 4〜18 ms が大半で、重いのは HII 領域と球状星団が画面を大きく覆う区間（オリオン大星雲・わし星雲・タランチュラ星雲・オメガ星団で 14〜30 ms、2 回の計測で大きくぶれた）と、いて座A* の光子リング（18 ms）。

## 既知の制限

- Scene View の Observer／比較表示では物体空間の視線の復元が近似になる（体積・ブラックホールは Game View／Player を正とする）。
- ブラックホールの重力レンズは星空だけを曲げ、境界の球（15 Rs）の外は曲げない（6 Rs から外は弱めた近似）。ほかの天体はレンズで曲がらない。
- 標準表示（Radial を切った描画）では描けない。天の川銀河（原点、直径 9.5e20 m）など巨大な Unity Transform が "Invalid worldAABB" と "IsFinite(distanceForSort)" の警告を出す（Radial の Play では出ないことを確認）。
- 体積の中の不透明な天体で光線を止めない（並びでは重ならない配置にしている）。
- 体積の前後は renderQueue の固定なので、入れ子以外で体積どうしが画面上で重なると順序が正しくない場合がある。
- 体積（特に HII 領域）は画面を大きく覆うと 1 フレーム 30 ms 近くかかることがある（解像度を下げた描画などの最適化は未実施）。
- 画像のガイドから作った星雲は、主役の位置から大きく外れた斜めの視線（隣の段の主役のとき画面の端に入る場合など）では、奥行き方向の筋が見える。
- 未実施: WebGPU の Player（ビルダーは Windows だけ）、配布物のクリーン import。
