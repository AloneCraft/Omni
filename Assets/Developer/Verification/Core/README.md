# Omni Verification

## 利用者向けの比較シーン

[Distance_FarSurfaceSeparation.unity](Examples/Distance_FarSurfaceSeparation.unity) を Project ウィンドウでダブルクリックすると、[3Cameras.unity](SharedScenes/3Cameras.unity) が追加で開きます。Play 前の Game View に標準 Unity、Omni 対数、CPU の見本を同じ視点で表示します。上段は 50 km 先の 472 m 離れた二面です。青い面の内側に奥の緑が出るかを見ます。下段は 12 m 先の近距離の対照です。

必要なシーンはサンプルの `Comparison Sample` を選び、Inspector の `Omni Comparison Sample > 共通シーン` で指定できます。開いている共通シーンは再利用します。依存が欠けているときは Console にサンプル名と不足しているアセット名を表示します。

3列の撮影は、3通りの組み合わせを `image-comparison.txt` に記録します。輪郭は背景と前景の境界で、相手側の最寄りの輪郭までの距離を両方向で測り、95パーセンタイルの大きい方と最大を px で表示します。色差は両方で前景となり、どちらの輪郭からも 1 px を超えて離れた画素を対象に、CIEDE2000 の平均と ΔE₀₀ が 5 以上の面積（画素数と対象内の割合）を出します。色差 5 は診断表示のしきい値です。従来の RGB 差分数とシーンごとの合否判定も使用します。

| シーン | 見るポイント |
|---|---|
| [Precision_FarFromOrigin.unity](Examples/Precision_FarFromOrigin.unity) | 原点から1,000万 mで、机・コップ・本の形を見比べます。 |
| [Depth_DistantOverlappingSurfaces.unity](Examples/Depth_DistantOverlappingSurfaces.unity) | 1 km・100 km先で重なる板の前後を見比べます。 |
| [Rendering_NearLitParity.unity](Examples/Rendering_NearLitParity.unity) | 約1.3 m先の机・コップ・本を斜めから見て、標準と対数で小物の上面と側面の陰影を比べます。 |
| [Distance_NearFrameToSun.unity](Examples/Distance_NearFrameToSun.unity) | 2 cm 先の窓枠、机の紙、月、太陽の見え方を比べます。 |
| [Precision_SmallTargetsFarFromOrigin.unity](Examples/Precision_SmallTargetsFarFromOrigin.unity) | 原点から10億 m にある、10 cm と40 cm の箱の輪郭を見比べます。 |
| [Lighting_PointLightFarFromOrigin.unity](Examples/Lighting_PointLightFarFromOrigin.unity) | 原点から3億2,000万 m で、箱の形と床に当たる点光源の光を見比べます。 |
| [Lighting_DistantPointAndSpot.unity](Examples/Lighting_DistantPointAndSpot.unity) | 3 km 先の点光源と20 km 先のスポットライトで、壁の色と光の当たり方を比べます。カメラには物理 Near 100 m、Far 100 km と24ビット深度＋8ビットステンシルを使います。 |
| [Lighting_DistantStarlight.unity](Examples/Lighting_DistantStarlight.unity) | カメラ範囲の外にある恒星の暖色の光が、どの列で壁と地面を照らすかを見ます。 |
| [Scale_MillimetresAndMetres.unity](Examples/Scale_MillimetresAndMetres.unity) | 約1 mm と1 mの形を、同じカメラで見比べます。 |
| [Scale_EightMetresToPlanetSize.unity](Examples/Scale_EightMetresToPlanetSize.unity) | 直径8 m、4,096 m、16,777,216 m の球の輪郭を見比べます。 |
| [LargeObject_NearPatch.unity](Examples/LargeObject_NearPatch.unity) | 10億 m の柱のうち、カメラのすぐ近くを通る部分の輪郭を見比べます。 |
| [Decal_ProjectedChecker.unity](Examples/Decal_ProjectedChecker.unity) | 標準と対数で、市松模様の投影範囲を見比べます。CPU の見本は床の形を表示します。 |
| [Decal_CheckerFootprint.unity](Examples/Decal_CheckerFootprint.unity) | 黄の目印に対する橙と青の投影範囲を3列で見比べます。CPU も床の座標から模様を計算します。 |
| [Vfx_01_UnlitQuad.unity](Examples/Vfx_01_UnlitQuad.unity) | 手前と奥の粒子の位置と輪郭を見比べます。各群は9粒です。 |

机の2本は同じ Lit 材質と平行光を使います。この比較ではスクリーンスペース AO と環境反射を外し、両 GPU 列は MeshRenderer を使います。CPU の見本で形と照明の差を別々に確認します。重なった板のシーンは前後関係が分かるよう Unlit 材質を使います。

Scene View には Omni 対数用の面を表示します。比較を開いている間、Unity の可視性がリセットされても標準側の面と CPU 表示板を再び非表示にします。対数カメラを設定元に選ぶと、位置同期の状態にかかわらず比較用の論理 Near と透視投影の Near/Far を使います。「位置を同期」で目の位置を追従させ、「向きを合わせる」で向きと縦画角を揃えます。

`Examples` の標準と対数は、`3Cameras` の共通設定で24ビット深度＋8ビットステンシルを使います。実際の深度形式は Game View の下に表示します。標準の Near/Far は各サンプルで設定できます。対数列の Unity Camera は 3 cm〜100 m で、RadialCamera の論理 Near/Far はサンプルで個別に指定できます。RadialCamera は描画中だけ対象に合わせて投影を更新します。

Unity `6000.6.8f1` の Direct3D 12 では、距離サンプルの標準側の上段に奥の色の細い縞が出ます。対数側は青い面の前後関係が CPU の見本と揃います。

## 統合回帰の Hub

`Hub.unity`は、Omniを導入したプロジェクトで描画、深度、尺度、VFX、ECS/BRG、Cameraの状態を同じ操作系で確認する入口です。

## 必要な環境

- Hubは描画にOmniの専用URP資産（`Settings/OmniVerification_URP.asset`、Renderer は`Generated/Rendering`の回帰用ForwardとForward+の2つ）を使います。Play中だけ有効なURP資産をこれに切り替え、Playを終えると元へ戻します。プロジェクトの設定（Quality／Graphics）は書き換えません。
- ECS系の実行経路（`ECS`系列、ECS/Omni BRG、ECS/VFX hybrid）には`com.unity.entities`が必要です。無い環境でもコンパイルでき、これらの経路は理由付きの`Unsupported`になります。
- VFXを描く実行経路（VFX、ECS/VFX hybrid）には`com.unity.visualeffectgraph`が必要です。無い環境ではfixtureの`.vfx`を読み込めないので、これらの経路は理由付きの`Unsupported`になります。

## Hubの使い方

1. `Assets/Developer/Verification/Core/Hub.unity`を開いてPlay Modeへ入ります。パッケージ（`Packages/com.alonecraft.omni`）のSceneは読み取り専用で、開くときに確認のダイアログが出ます。そのまま開いてPlay Modeへ入れます（Sceneを変更して保存したいときは、Assetsへ複製してから開きます）。
2. `Case`で確認対象を選びます。`DEP`、`SHD`、`DEC`、`BUF`、`MOT`、`ALP`、`LIT`、`SCL`、`VFX`、`ECS`、`CAM`、`ED`の各系列があります。
3. `Preset`で尺度、距離、Camera条件、固定時間刻みを切り替えます。
4. `Execution Path`でGameObject、ECS/Omni BRG、VFX経路を切り替えます。
5. `Renderer Request`でForwardとForward+を比較します。画面の状態表示には要求値と実際に選択されたRendererが別々に表示されます。
6. `Play`、`Pause`、`Rewind`、`Step`で決定的な時計を操作します。
7. `A`は必要機能をすべて有効にし、`B`は選択中の診断機能だけを無効にします。
8. `Capture`で現在の画像と結果JSONを保存します。

Editorでは結果をプロジェクトの`Logs/OmniRenderingRegression`へ、Playerでは`Application.persistentDataPath/OmniRenderingRegression`へ保存します。画像だけで判断せず、`status`、`reason`、要求Renderer、実効Renderer、描画サンプル数も確認してください。

## Playerで確認する場合

HubをPlayerへ入れるときは、ビルドの前に次を行います。

1. Omni ManagerでRadial（対数）描画へ切り替えます。
2. Camera MotionVectorsとSSAOのShaderがOmni版へ接続されていることを、Omni ManagerのShadersタブの「Camera MotionVectors / SSAO」欄で確認します。手順1の切替が自動で接続します。URP標準以外の値を他者が設定していた場合は上書きしないので、Manager上部の警告を確認し、欄内の「Omni Shaderを導入」を押します。接続していないと、RadialCameraを含むSceneのビルドは理由を示して止まります。
3. Project Settings > Qualityで品質レベルを1つ追加し、Render Pipeline Assetに`Settings/OmniVerification_URP.asset`を設定します。URPはビルド対象の品質レベルのURP資産だけを見てShader variantを間引きます。これが無いと、Hubが再生中に切り替える専用資産の機能（Decalなど）のvariantが間引かれ、PlayerでDecalがエラー表示（マゼンタ）になります。
4. Build Settingsに`Hub.unity`を入れてビルドします。

Playerでは画面左上のパネルから操作します。結果は`Application.persistentDataPath/OmniRenderingRegression`に保存されます。

## プロファイル

Smoke、Regression、Stress、PerformanceはSceneの複製ではなく、Case、Preset、Renderer、Execution Path、インスタンス数の組み合わせです。同じfixtureと判定契約を使うため、プロファイルごとに内容がずれることを防ぎます。

## 機能別Scene

`Functions` と `Fixtures` には、Hubの結果を小さい構成へ切り分けるためのSceneを置いています。入口は `Fixtures/FunctionsVerification.unity` の一覧で、各Sceneは単独で開いてScene ViewとPlayの両方で確認できます。

| フォルダ | 用途 |
| --- | --- |
| `Fixtures/RenderingCoverage/Decal.unity`（Hierarchyのルート名は `Decal Fixture`） | checker DecalのView Scale変更時の位置固定と原点依存性 |
| [WaterSSR.unity](Fixtures/RenderingCoverage/WaterSSR/WaterSSR.unity) と [WaterSSR_Distance.unity](Fixtures/RenderingCoverage/WaterSSR/WaterSSR_Distance.unity) | Oasis と同じ Water Shader Graph で、赤と青の箱の反射、遮蔽、画面外のフォールバックを確認します。距離版は配置の寸法とカメラの距離を6倍にしています。 |
| `Fixtures/Basics` | Omni の基礎を標準の Unity と並べて見せる 5 つの Scene（B01 近い物と遠い物、B02 原点から遠い場所、B03 遠い面の奥行き、B04 遠い物の選択、B05 遠い場所の照明）。左は標準の Unity（Logical を持たない普通の Transform と、`RadialSwitchExcludedCamera` を付けて対数への切り替えから外した Camera）、中は Omni（最新）、右は正解の見本（下の「正解の見本の列」）。作り直しは `build-basics:<名前>` か `build-basics:all`、撮影は `capture-basics:<名前>[|撮影名|x|y|z|pitch|yaw]`（`Logs/OmniBasics`）。2026-11-14 の撮影では、B02・B04・B05 で左が崩れ、B01・B03 は DX12 の標準の深度（逆 Z の float）で左も崩れなかった。中と見本の差は 0〜0.5%。照明のサンプル（同じ 3 列）: L01 遠いリアルタイム光（原点の枠。3 km 先の壁を照らす巨大な点光源、20 km 先の壁を照らすスポット、1.5×10¹¹ m 先の「恒星」の点光源、弱い Directional。標準は far 1000 m より先を描かず、Omni は 3 km と 20 km を照らし、far の上限（near との比。光のためには約 126 km）を超える恒星は描く間だけ平行光として見せて照らす。見本とほぼ同じ見え方）、L02 ベイク（Point・Spot・Directional は Mixed（Shadowmask）、Area は Baked。間接光と Static の物の影を Lightmap と Shadowmask に焼き、動く球は Light Probe Group で照らしてシャドウマップで影を落とす。Baked だけの光では動く物は影を落とさない（Unity の決まり）。Omni の列は焼くとき重ならないよう 1000 m 横に置く）、L03 鏡面と反射プローブ（なめらかさの違う金属・非金属の球、リアルタイムの点光源と太陽のハイライトと影、焼いた反射プローブ（箱の投影）の映り込み）。L02・L03 は作り直しのときに焼く。見本の列は直接光だけで、間接光・Area・Lightmap・反射プローブは再現しない。APV のサンプルは開発用の `Assets/Developer/Verification/Integration/Fixtures/Lighting/AdaptiveProbeVolumes.unity`（専用の URP 資産で焼く。`open-lighting-apv`・`bake-lighting-apv`） |
| `Fixtures/Depth` | eye plane、depth priming、巨大床の境界確認。`D05_LongTriangleBrg.unity` は長い三角形（1 km〜100 万 km の柱）の奥行きを、奥行きの作り方の歴史（奥行き線形補間・奥行き対数補間・交点方式）で Scene BRG で並べて比べる。`D06_FacePlanePrecisionLimit.unity` は交点方式（面と視線の交点）の精度の限界を、破綻する大きさまで並べる |
| `Fixtures/Isolation` | VFX Decal、Scale Projection、Render Buffer、ECS/VFX履歴の分離確認 |
| `Fixtures/Diagnostics` | Scene View専用の確認（Selection、Picking、Gizmo、複数View） |
| `Fixtures/FunctionsVerification.unity` | Fixtures の検証 Scene 一覧（1つずつ開く入口） |
| `Fixtures/Lighting` | Reflection Probe、Realtime Shadow、Lightmapの確認。`ForwardLightingPaths.unity`は、URP の Forward と Forward+ で、通常の Renderer と素の BatchRendererGroup（Omni を通さない標準の URP/Lit）に追加ライトと影が当たるかを比べます。Forward では BRG の物体にメインライトだけが当たり、点光源・スポットライトとその影は出ません。Forward+ では通常の Renderer と同じに当たります（標準の URP の制限で、Omni 固有ではありません。[詳しくは](../../../Omni/Core/Documentation/KnownBehaviours.md)）。Scene 上の「撮影して採点」で結果を `Logs/OmniForwardLightingPaths` に保存します。Playerへ入れるときは、Graphics設定の BRG の Shader 間引きを「Keep All」にします（間引かれると BRG の列が描かれません） |
| `Fixtures/Shaders/StandardModules` | 対数版を生成する標準URPの手書きShader 17種（`OmniStandardUrpSources`）を1 Shaderずつ分離した単体Scene。変換拒否の確認は `Fixtures/Shaders/Modules/90_UnsupportedShaderConversion.unity`、URP 既定の Decal Graph は `Fixtures/RenderingCoverage/Decal.unity` を開きます。 |
| `Fixtures/Shaders/Graphs` | URP同梱のShader Graph（AutodeskInteractive 3種、SpeedTree8_PBRLit、SpeedTree9_URP）を一般の注入器でRadial化したものを1つずつ確認。Radial版は利用者の環境で生成する（Sceneは元のMaterialだけを保存）。近い群で標準とRadialが一致すること（写像は視線の向きを保つので、照明が物理位置で計算されていれば画像は同じ）を「撮影して採点」（結果は `Logs/OmniShaderGraphModules`）で確かめる |
| `Fixtures/Shaders/GraphSamples` | 自分の効果をShader Graphで作るときの見本（ブラックホールの重力レンズ、環状星雲、恒星の表面、月、全画面で深度を書く光線追跡）。物体の見本は「Shader Graph（URP）／Radial恒等／Radial対数／手書き（CosmicScale）」の4列で、Graph版の深度の制限を画面と文書（`Documentation/ShaderGraphSamples.html`、操作の「文書を開く」）に示す。Radialの列は開いたときに利用者の環境で生成する（Sceneは元のMaterialだけを保存）。「撮影」でRadialと標準を撮る（結果は `Logs/OmniShaderGraphSamples`）。手書きの列はCosmicScaleのデモの資産を使う |
| `Fixtures/Shaders/EarthToMoonStandardComparison.unity` | EarthToMoon用材質の標準Renderer比較 |
| `Fixtures/Vfx/FarLogicalAccretionDisk.unity` | 原点から遠い（1e20 m）Logical位置のVFX（粒子の降着円盤）の位置・深度・レンズの像。Radialを切ると描かれない（Fail Closed）。VFX Graphが必要 |
| `Fixtures/Vfx/Modules` | VFXの出力（Unlit・Lit・Shader Graph・Strip・Line・Point・Cube・Static Mesh・Decal）を1つずつ分離したScene。近い群で標準とRadialが一致すること（写像は視線の向きを保つので、照明が物理位置で計算されていれば画像は同じ）、遠い群で同じ場所の参照メッシュと形・明るさが一致することを、Scene上の「撮影して採点」（結果は `Logs/OmniVfxModules`）で確かめる。この版に無い出力（Six-way、Sphere）は `Generated/VFX/Modules/modules.json` に理由を残す。VFX Graphが必要 |

機能別Sceneは原因の切り分けに使います。総合的な導入確認はHubから開始してください。

`WaterSSR.unity` は `Reflection Camera` が深度テクスチャと不透明色テクスチャを要求します。Game View の視点を固定し、Omni Manager で標準と対数を切り替えて水面を比較します。`Reflection blocker` の Renderer の表示を切り替えると遮蔽を、`Red reflection target` を左へ移すと画面外に出たときの反射を比較できます。

### 共通操作

各Sceneの主Cameraには共通操作（`OmniVerificationSceneControls`）があります。

- Edit Mode: Scene Viewの「Omni Verification」OverlayとInspectorで、Radial（対数）と標準描画を切り替えます。BakeやCaptureなどScene固有の操作も同じ場所に出ます（メニューには置きません）。
- Play: 画面左端のパネルで、Radial／標準の切替、Motion（比較対象の往復）、Motion Vectors（URP Rendering Debuggerの全画面表示）、一覧へ戻る、を操作します。自由飛行は右ドラッグです。パネルは普段は左上の「≡ 操作」タブに畳まれていて、マウスを乗せると開き、離れると畳みます（「固定」で開いたまま）。各操作の意味は、マウスを乗せると出ます。H キーで全てのUIを隠す／出す、Home キー（または「視点を戻す」）で右ドラッグの自由飛行で動かした視点を Play 開始時へ戻します。Edit Mode の Scene View のオーバーレイも、表示言語（日本語／英語）に従います。Motion Vectors の全面の黄色は「動きが無い」ことを表します（URP の表示。赤み＝右へ、暗い赤＝左へ、緑み＝上へ、暗い緑＝下へ。1コマで画面の1%動くと振り切り）。
- 見本の横の見出し: 比べる見本の上に、見出しと「何を見るか」の説明を出します。日本語と英語を持ち、パネルの「English に切り替え／日本語に切り替え」で切り替えます（Edit Mode の Scene View の見出しも同じ言語）。見出しは Play 中だけでなく、Edit Mode の Game View にも出ます（`OmniVerificationSceneControls.OnGUI`。Play 中と同じ位置・大きさ）。見出しの幅は `ColumnLabel.width` で変えられます（既定 320、1280x720 基準）。原点から遠く標準描画では何も描かれない Scene は、`ConfigureRadialOffNote` で、対数描画を OFF にしたとき画面の中央に理由を出します。原点から遠い Logical の Scene でもずれないよう、位置は Logical の座標の差から投影します。生成器は `OmniVerificationSceneControls.ColumnLabel` の英語と説明の欄を埋めます。既存の Scene は、作り直すと英語と説明が入ります。

HubのDecal fixtureは、URPのDecal Graph（package内の資産をGUIDで参照）へOmniが生成した模様（中央の円だけ不透明）を割り当てた`Generated/Materials/RenderingRegression_Decal.mat`を使います。URP既定の`Decal.mat`は投影範囲の全面を白く塗り、同じ範囲に置いたVFXなど他のFixtureの色を上書きするため使いません。Radialへ切り替えると、同梱カタログのDecal Graph（`Assets/Omni/Core/Radial/Universal Render Pipeline/Shaders/Decal.shadergraph`）を使うRadial版のMaterialが`Assets/Radial`配下にその場で作られます。

`Fixtures/RenderingCoverage/Decal.unity`は、不透明なcyan／magentaの64×64投影checkerと、赤／緑の64×64床checkerを別々に確かめる専用Sceneです。checker textureとMaterialは`Generated`にあり、MaterialのShaderはURP既定のDecal Graph（package内の資産をGUIDで参照）です。Radialへ切り替えると、Radial版のMaterialが既存の変換器を通して`Assets/Radial`に作られ、Shaderには同梱カタログのDecal Graphを使います。View Scale Mを`1 / 10 / 100`と変えても、床と投影の模様の位置が変わらないことを確認します。

各Module Sceneは、左がURP元Shader、中央がRadial恒等、右がRadial対数の3列です。保存しているのは3列とも元のURPのMaterialで、中央と右の列は、Sceneを開いている間（Edit ModeとPlay）と撮影の間だけRadial版へ差し替えます（下の「比較Sceneと標準／対数の切替」）。各列の見出しとSceneの説明は、Play中は画面上に、Edit ModeではGame View・Scene View・Overlayに出ます。Playで「Motion」をONにすると組が往復し、「Motion Vectors」で速度を確認できます。Particle系はPlay ModeでParticle Systemも確認してください。

## 比較Sceneと標準／対数の切替

URPとRadialを並べて見比べるScene（比較Scene）は、全ての列で元のURPのMaterialを保存し、Radialの列は比較スコープ（`RadialComparisonScope`）が使う間だけRadial版へ差し替えます。Radial版は`Assets/Radial`に作る生成物です。比較Sceneは`Fixtures/Shaders/StandardModules`の17 Module（列の印`RadialComparisonColumn`を持つ）と、`Fixtures/Lighting`のLightmap、Reflection Probe、Realtime Shadowです。LightingのSceneの対数側の見本（`Generated/Lighting/Materials/Omni*.mat`）は、元のURP Litで保存したRadial版の候補です。

現時点の制限:

- Edit Modeでは、比較Sceneを開いた次のEditor更新でRadialの列を差し替えます。Sceneは未保存の変更にしません。保存の直前、閉じる時、スクリプトの再コンパイル（Domain Reload）の前、Playへ入る前に元のMaterialへ戻し、保存の後とEdit Modeへ戻った後に差し替え直します。差し替えている間にRadialの列のRendererのMaterialを手で替えても、保存では元のMaterialが書かれます（Radialの列のMaterialを変えるときは、元のURPのMaterialを編集してください）。
- Playの開始時とPlay中に読み込まれた比較Scene（HubがLightingのSceneを追加で読み込む場合を含む）では、Radial版へ差し替えます。PlayのSceneは終了で捨てられるので、元のSceneは変わりません。
- Player Buildでは、Buildの前にRadial版を`Assets/Radial`へ作り、Build用のSceneの写しだけを差し替えます。Radial版を用意できなければBuildを止めます（Fail Closed）。
- 比較Sceneがロードされている間は、Omni Manager上部の「対数レンダリング」（ロード済みScene範囲）は理由を出して止まります。比較Sceneを閉じてから切り替えてください。
- 「プロジェクト全体」の切替は、比較用のMaterial（`Fixtures/Shaders/Materials`のうち`Unsupported`以外と、`Generated/Lighting/Materials`）を「変換不要・対象外」にして書き換えません。変換できないShaderの負例（`90_UnsupportedShaderConversion`）は、全体の切替で診断表示になることを確かめるSceneなので、比較Sceneではありません。

## 対数描画（Radial）の ON／OFF と見え方

Play の共通操作で「対数描画（Radial）」を切り替えたときの見え方は、Scene の種類で決まります（2026-10-08 に全 Scene を ON で撮って確認）。

- 比較の列（URP／Radial identity／Radial log）がある Scene: ON は Radial log の列だけが描かれ、URP と Radial identity の列は描かれません（URP の Material は対数描画では描かない契約、identity はユーザー判断で描かない: `CurrentWork.md` の TERRAIN-IDENTITY-001）。OFF にすると全ての列が見えます。この説明は「対数描画」ボタンのホバー説明にも出ます。
- 比較の列を持たない検証 Scene（Vfx/Modules、Shaders/Graphs、Isolation など）: 保存は URP の Material のままで、Play で対数描画が ON の間だけ `RadialVerificationPlaySwap` が Scene BRG の所有でない Renderer を Radial 版へ差し替え、OFF で元へ戻します。Scene BRG が所有する Renderer（URP の Material の sidecar で描くもの）は差し替えません（Radial 版には sidecar が無く、Play 開始の検証が止まるため）。
- 次は設計どおりで、既定の視点では対象が見えません。`Vfx/Modules/05_UnlitCube`（Unity 6.6 の VFX Graph の立方体出力が描かれない既知の問題。参照メッシュだけ映る）、`Vfx/Modules/09_UnlitPoint` と `08_UnlitLineStrip`（点・線は1画素幅）、`Fixtures/Depth/D02_EyePlaneStraddling`（板が目の面をまたぐので既定の視点では辺が見えない。飛行カメラで動かして見る）、`Shaders/EarthToMoonStandardComparison`（標準の float 精度の悪さを見せる比較で、月が面の粗い巨大な球として映る）。
- `Fixtures/Shaders/Modules/90_UnsupportedShaderConversion` は変換できない Shader の負例で、Play の準備が Fail Closed で止まります（Play に入れないのが正しい）。
- `Fixtures/Depth/D05_LongTriangleBrg` は、画面を横に 4 つに分け（一番右は正解の見本）、同じ配置（チェッカーの地面を貫く、左から 1 km・100 km・1 万 km・100 万 km の四角い柱と、奥の球・円柱、点光源）を方式ごとに同じ位置・向きの Camera で映します。主 Camera（中央）を動かすと、ほかの 2 台（`OmniVerificationMirrorCamera`）も同じに動きます。柱の色で方式を見分けます。柱の上には長さを、画面の下には方式ごとに「柱ごとの見え方とその理由（表示されない理由を含む）」をまとめて出します（操作パネルと重ならない位置）。対数描画を OFF にすると、標準描画では何も描かれない理由（原点から約 32 万 km で、安全域 1 万 m の外は対数描画だけで描く Omni の決まり）を画面の中央に出します。すべて原点から約 32 万 km の Logical の位置で Scene BRG が描きます。画面は左から、奥行き線形補間（オレンジ。写像後の頂点の Z をラスタが補間したまま使う。SV_Depth を書かない。`Hidden/OmniVerification/DepthHistoryRasterLit`）、奥行き対数補間（緑。頂点の位置を補間して画素で写像し直し SV_Depth に書く。段階 2 の前の製品。`Hidden/OmniVerification/DepthHistoryInterpolatedLit`）、交点方式（青。製品の URP Lit。DX12 では面と視線の交点から奥行き・照明の位置・模様を作る）、正解の見本。奥行き線形補間と奥行き対数補間は変換器を通さない固定の写しで、不具合が出るまま改善の歴史として残します（`Assets/Developer/Verification/Core/Shaders/DepthHistoryBrg`、作り直しは `Tools/Make-DepthHistoryVerificationShaders.py --force`）。正しい見え方は、柱が地面との交わりから上だけ見え、手前の柱が奥の柱を隠すことです。2026-11-13 の撮影では、奥行き線形補間は 1 km の柱が地面を突き抜けて描かれ、ほかの 3 本が消えます。奥行き対数補間は 100 万 km の柱が地面を突き抜けます。交点方式は 4 本とも正しい（設計は `DevelopmentDocs/refactoring-designs/20261113-1500-radial-face-plane-depth.md`）。作り直しは自動操作の `build-long-triangle-depth`、Edit Mode での撮影は `capture-long-triangle-depth:<名前>`（`Logs/OmniLongTriangleDepth`）。
- `Fixtures/Depth/D06_FacePlanePrecisionLimit` は、画面を 3 つに分け（一番右は正解の見本）、面までの距離の測り方を比べます。左は段階 B の前（視点に最も近い頂点の Logical の相対位置から測る。固定の検証用シェーダー `Hidden/OmniVerification/FacePlaneNearestVertexLit`、作り直しは `Tools/Make-FacePlaneNearestVertexShader.py --force`）、中は製品（Mesh の座標で測る交点方式）。手前の段 1 は小さな Mesh を Logical の倍率で伸ばした柱（10⁶〜10²⁷ m）、中の段 2 は頂点を 10⁴〜10¹⁰ m ずらした Mesh、奥の段 3 は段 1 の柱を 30° 奥へ傾けたもの。2026-11-13 の撮影では、段 1 は左が 10²¹ m で崩れ右は正しい。左右とも 10²⁴ m 以上、段 2 の 10⁸ m 以上が崩れます。段 3 は、2026-11-14 に正解の見本と比べて、10¹² m 以上が既定の視点でも描かれないことが分かり、視点の近くの長い三角形を CPU で小さな Mesh に作り直す `OmniNearPatch` で直しました（見本との差は既定の視点で 17% → 6.1%、4 m 先の 10⁹ m で 38% → 8.8%、10¹² m で 29% → 9.2%。最初は Geometry Shader で覆っていたが外した。barycentrics の無い WebGPU・Metal では奥行き対数補間で、理由を画面に出す。近い所の対策は `DevelopmentDocs/refactoring-designs/20261114-0400-cpu-near-patch-long-triangles.md`。設計は `DevelopmentDocs/refactoring-designs/20261113-2000-face-plane-mesh-space-precision.md`）。作り直しは `build-face-plane-precision-limit`、撮影は `capture-face-plane-precision-limit:<名前>[|x|y|z|pitch|yaw]`（`Logs/OmniFacePlanePrecisionLimit`）。D05 の撮影も同じ「名前|x|y|z|pitch|yaw」で視点を指定できます。
- 正解の見本の列（D05・D06・基礎 B01〜B05 の一番右）: 最新の列と同じ視点・画角・画素数から、GPU を使わず CPU の double で描いた本物の見え方です（`OmniReferenceView`、`Runtime/Reference`）。光線は物体ごとに Mesh の座標へ直して交わりを求めるので、原点から遠い枠でも、10¹⁸ m の柱でも正確です。形・前後・影は正確、陰影は URP Lit の式に合わせた近似です（反射プローブ・霧・後処理・法線の Texture は再現しない。使っていれば画面と撮影の結果に出す）。最新の列との違いが、方式の限界や近似による劣化です。編集中は Camera が動くと、粗い絵から全画素の絵へ描き直します。撮影は見本を描き終えてから撮り、最新の列との差（色の差が 0.1 を超える画素の割合と平均）を結果に出し、`<名前>-diff.png` を保存します。見本の板は Layer 29 に置き、ほかの Camera は Layer 29 を映しません。
- 比べる Scene の文字は、検証の絵を隠さないよう画面の上端に出します（列の見出しは上端の中央、柱などの名前は上端の 2・3 行目で物の真上の横位置。列の外の物の名前は出さない）。長い説明は既定では出さず、パネルの「説明を出す」か N キー（編集中は Game View の右下のボタン）で出すと、列の下端に出ます（`ColumnLabel.placement`、`OmniVerificationUiVisibility.DetailsShown`）。H キーはすべての UI を隠します。設計は `DevelopmentDocs/refactoring-designs/20261114-1400-verification-reference-column.md`。
- `Fixtures/Depth/D04_HugeFloorLimit` の既定の分割は 128×128 です。1×1 の巨大な2三角形は、対数描画では頂点の写像で崩れて何も映りません（既知の制約）。撮影は全ての分割値を順に調べます。

## 判定上の注意

- `Passed`は、そのCaseで定義された独立測定が許容差内にあることを示します。
- `Unsupported`は、選択したRendererまたはExecution Pathを現在の環境で確認できない状態です。
- `Failed`は、fixture、描画サンプル、Renderer選択、測定値のいずれかが契約を満たさない状態です。
- 背景だけの画像一致は合格根拠にしません。`renderedSampleCount`と対象物の存在を先に確認してください。

`Fixtures/Lighting` のLightmapとReflection ProbeのSceneは、専用のURP資産へ切り替えず、プロジェクトで有効なURP資産で描きます。Lightmapの確認にはLight Probe Systemが「Light Probe Groups」でMixed Lightingが有効なURP資産、Reflection Probeの確認にはReflection ProbeのBlendingとBox Projectionが有効なURP資産が必要です。足りない設定はSceneを開いたときにConsoleへ警告し、撮影はその理由を返して止まります。
