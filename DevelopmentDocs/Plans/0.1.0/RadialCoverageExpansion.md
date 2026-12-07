# Radial 描画経路の追加対応設計

## 背景

2026-10-31 のユーザー追加指示で、色・発光を変えない Decal、Terrain の木・草・Detail、Terrain Lit Shader Graph、Six-Way Shader Graph、Canvas／UI Shader Graph、URP 2D Renderer と Sprite／Mesh2D／Sprite Mask の対数変換と実描画シーン検証を実装範囲へ追加した。従来の SampleProjects 探索的デバッグも継続する。

## 着手時の観察（固定パッケージ f953）

- `OmniShaderGraphInjector.ValidateDecalAlphaContract` は通常 Alpha を要求する。URP 17.6.0 の `UniversalDecalSubTarget.GetActiveBlocks` は、BaseColor／Emission が無効でも、MAOSAlpha、Occlusion、NormalTS、構成に応じた NormalAlpha を生成する。Shading Rate の AO Decal は、この通常 Alpha 必須条件で Scene 変更前に停止する。
- 一般 Shader Graph は `SupportedGeneralSubTargets` が Lit／Unlit のみを許可する。Terrain／Six-Way／Canvas／Sprite は単純な許可リスト追加では物理照明、深度、使用コンテキストの契約を満たせない。
- `OmniRadialExemptShaders` は標準 URP の Sprite／Mesh2D／Sprite Mask と VFX Sprite Graph をパスで一律除外する。`OmniForwardRenderingPathValidator` は Renderer2D を拒否する。
- `RadialTerrainPatchRegistry` は地形面の経路を持つが、Tree／Detail を変更しないことを報告する。専用 Terrain harness の Material 参照一致だけでは木・草・照明・実描画を証明できない。
- 現行凍結 Core は SHA256 `f95377e12027d9d3667f69dca5087bfe500d4cbc63f27c9b574bb90f3a3dcf43`。既存の MAX_PATH、VFX pass macro、Shader Graph の importer 所有 Material 永続化の修正と証跡を保護する。
- Shading Rate の Player では新しいトラクター面の模様を観測した。LOD Scene の別の ParticleShader には非 SRP Batcher BRG 警告がある。両者の因果関係は現在も未確定。旧パッケージの専用対照は取り消し、新しい実装の段階検証後に必要な対照を再開する。

## 現在の受入範囲

Decal の有効 fragment 出力への接続を実装した。通常 Alpha、MAOSAlpha、NormalAlpha、NormalTS の式・既定値・参照を維持し、未接続 NormalMaterialSlot は数値へ置き換えず入力型と座標空間を引き継ぐ。固定 f953 の Unity 9件は3成功・6失敗、修正後の正式 EAEC パッケージは同じ9件すべて成功し、実 Graph と拒否条件を含む軽量回帰13件も成功した。

4種類の元 Graph・元 Material を参照するシーンを生成し、Standard、Radial、再実行、Standard 復元、再変換、再読込の実 Editor Camera.Render を比較した。View Scale 1 と16の効果の有無を測り、88画像・12種類の内容で対象の床と投影範囲を直接確認した。標準との最大色成分差は8bitの2段階で、このシーン条件に限った観測例である。再生成では16メタファイルを維持した。

Six-Way は SubTarget の接続、front-face 引数の受渡し、3組の diffuse GI varying の物理 clip W 補間を実装した。実 GPU の修正前7件は2成功・5失敗、修正後は境界回帰を含む8件すべて成功した。実シーンで表裏のローブ、赤・青・緑の光源、消灯、Forward／Forward+、M1／M16 を確認した。標準画像との差はローブ部分が最大1階調だが、床の Directional Light の影の縁に16画素の2階調超の差があり、最大36階調である。この差を未解決として、影あり・光源の影なし・投影物の影なしの対照で共通描画経路を切り分ける。

実 Editor の実行済み段階は8件で、再読込・最終復元まで完了した。PC 全体のメモリ91.2%を観測して再読込前に新たな Unity 起動を停止した。ユーザーの再開指示を受け、監視正常・使用率80%未満を各起動前に確認して未実行分だけを再開する。成功済み段階は繰り返さない。

生成終了時の一時 allocator 警告は、同一生成処理の対照で、成功後の即時 `EditorApplication.Exit(0)` では発生し、メソッドを復帰して CLI の終了へ渡すと発生しなかった。新しい検証 helper の生成成功経路を通常復帰へ直し、元の実験入力と診断併用時の終了クラッシュは証跡として保持した。Core の Scene Builder は通常復帰する実装であり、この対応で製品 Shader の警告を抑制していない。

Player、対話的 Scene View／Game View と入力、Terrain／Six-Way／World Space UI／Renderer2D の全体受入は未完了。以前の MDI トラクター面の異常も未解決で、AO 対応で解消したとは扱わない。現時点の実行結果と残作業は `TestResults/SampleProjects/current-state.json` と個別結果を参照する。

## 過去設計から引き継ぐ仕様

`DevelopmentDocs/OmniUniversalInvariants.md`、`DevelopmentDocs/RadialGenerator.md`、`DevelopmentDocs/URPUpgrade/RadialLitLightingContract.md` と、地形関連の `DevelopmentDocs/Plans/0.1.0/VirtualGeometryTerrainMigration.md` の座標・描画契約を引き継ぐ。

- Logical の Scalar／Position3／Quaternion と raw 精度を正本とする。巨大な絶対位置を早期に Unity float へ落とさず、表示境界で有限の相対値へ変換する。
- Camera ごとの既存 packet へ必要な描画経路を登録する。Renderer 外の経路は既存の `ExternalDrawPaths.Register` の契約を使い、独立した Shader global writer を増やさない。
- Radial ラスタ位置と物理 Lighting Data を分離し、深度・影・カリング・Scene View／Game／Player の空間規約を揃える。
- GUID、元 Scene・Prefab の参照、Material の queue／keywords／passes／properties を保持し、Standard 復元・再変換・再読込を検証する。
- BRG の抑止・所有・Camera packet・実画像は別々に観測する。非 SRP Batcher Shader を生成成功だけで描画可能と扱わない。既知文書にある ShaderUtil SRP 互換性 Reflection の Editor クラッシュ経路を検証に使用しない。
- 関係しない既存ソース変更、原本 SampleProjects、既存 `omni_*`、他チャットの Editor／batch を保護する。バックグラウンド実行と共有資源排他を維持する。

過去の「これらの経路は対象外」という製品判断は、今回の追加指示で対応対象へ変更する。実装前に単に停止条件を削除したり、通常表示のまま成功を返したりしない。

## 目的

6 経路をそれぞれ正しい出力・座標・照明・マスク規約で実装し、実物と効果が描画される保存済み検証シーンで受け入れる。既存の失敗が同じ未対応経路に由来するかを前後比較し、実際に解消した範囲を示す。

## 非目的

- 今回の追加だけで既存の Forward／Forward+ アプリすべての互換性を保証すること。
- 検証の正常終了、空のテスト集合、Material 代入だけ、背景一致だけを描画の合格証拠にすること。
- 既存 SampleProjects 原本を修正したり、古い凍結パッケージの結果を新パッケージの成功へ読み替えること。
- GPU 間接描画専用 Shader を、構造や per-draw data の確認なく Scene BRG へ強制対応させること。

## 提案設計

### 1. Decal の有効な fragment 出力を使う

Decal の fragment 接続契約を、通常 Alpha に固定した判定から、URP が当該構成で実際に生成する出力の判定へ拡張する。通常 Alpha がある場合は既存経路を維持し、MAOS 構成では MAOSAlpha などの有効な scalar、Normal 構成では有効な NormalAlpha または NormalTS の型に合う恒等 CFN を用いる。元の式と既定値、Albedo／Emission／MAOS／Normal の有効設定を維持する。

CFN の目的は既存の Decal 専用 HLSL の include と深度復元・投影規約を正しい pass へ接続すること。色・発光を有効にして見かけだけ通す方法は採らない。既存 Alpha Graph の idempotency と旧生成物の再生成互換性を維持する。

### 2. Terrain の面と植生を同じ Logical 空間で扱う

地形面の既存 patch／物理 Lighting Data 経路を拡張し、Terrain Lit Graph の地形入力・layer・normal・basemap／shadow の契約を専用に検証する。Tree／Detail は TerrainData の正本を維持したまま、prototype と instance の相対配置、LOD、色、照明・影を取得する描画 adapter を設ける。Unity が提供する instance transform の取得 API と既存 terrain／external draw 登録を先に調べ、再現性を保つ。

Radial Camera に対して担当する描画だけを切り替え、Standard Camera と復元後は元の地形・植生描画を維持する。有限 bounds と Camera ごとのカリングを使い、巨大な固定 bounds や木・草を消しての成功判定を避ける。

### 3. Six-Way の物理照明を維持する

実際の URP／VFX Six-Way SubTarget と生成 pass を特定し、各ローブの方向、法線・接線、光源と物理位置、影・吸収に必要な値を専用経路で接続する。一般 Lit の頂点注入だけを流用して対応済みにしない。光源方向と色を変えたときに対象の反応が変わるシーンを対照とする。

### 4. UI は使用コンテキストで分ける

World Space Canvas／Graphic は世界内の対数空間へ接続する。画面固定 Canvas の HUD・メニューは通常描画を維持する。同じ元 Material を双方が共有しても、world 側の変換で HUD を変更しないよう、使用箇所ごとの managed material／binding を使う。Stencil、RectMask2D、Mask、頂点色、clip rect、生成 UI mesh と layout の規約を維持する。

入力は描画と同じ投影で位置を特定する。既存の Logical 投影・ray／picking と EventSystem の入口を調べ、World Space の raycast と実際のボタン等の入力を検証する。直接 click handler 呼出しをユーザー入力の合格証拠にしない。

### 5. Renderer2D／Sprite／Mesh2D／Mask は専用 pass を接続する

標準 Shader、対応する Shader Graph SubTarget、2D lighting／normal／shadow、Sprite Mask の stencil／sorting、必要な mesh データを実際の URP 17.6.0 実装で確認してから adapter と生成器を実装する。world 内 Sprite の位置と周囲の 3D／UI の位置を同じ空間契約に揃える。Renderer2D 検出自体は保持し、機能別に確認した検証対象へビルド validator と closure を更新する。

### 6. 検証シーンと証拠を実装の一部にする

`Assets/Developer/Verification/Core/Fixtures/RenderingCoverage/` を新規シーンの候補配置とし、既存の Decal／Terrain シーンを拡張できる場合は builder を正本として更新する。生成資産は `Verification/Generated/RenderingCoverage/` へ置く。最終配置は既存 builder とメニュー構成を調査して統一する。

各シーンは対象を識別できる witness、効果の on/off／Standard 対照、実画像内の対象確認を持つ。World Space UI と world Sprite は近傍と安全域外の Logical 配置を検証し、HUD は固定位置の対照とする。GPU 画像に対象がない場合は Unavailable とする。

## 影響範囲

- `Core/Converter` の Shader Graph 注入、Shader 分類、Material のコンテキスト別計画と永続参照。
- `Core/Runtime/Sharders` の Decal・Terrain・Six-Way・UI／2D 専用接続。
- Terrain／外部描画／Logical bindings、必要な UI raycast adapter。
- Editor の走査、再生成、2D pipeline 検証、Build closure と stripper。
- Verification builder、生成シーン／資産、Development の EditMode／PlayMode／GPU 回帰と明示フィルター。
- 現在の仕様文書と対応範囲。Package の生成物のみを直接修正しない。

## 移行手順

1. 現行 f953 の進行中検証と対照画像・警告・停止理由を保存する。新しいスコープを canonical checkpoint へ記録する。
2. Decal の AO／MAOS／Normal を最初の独立した段階として、修正前に失敗するテスト、型・有効 port に合う注入、既存 Alpha 回帰、実効果シーンを実装する。
3. Terrain surface Graph と Tree／Detail の正本・描画 adapter を段階実装し、地形面と植生それぞれの実画像・影・culling を確認する。
4. Six-Way の照明契約を実装し、複数の実光源で比較する。
5. UI の world／screen context と入力・mask を実装する。
6. Renderer2D と Sprite／Mesh2D／Mask の生成・runtime・build 経路を実装する。
7. 各段階で関係する短い Gate とその段階のシーンを実行する。フィルター追加とテスト追加を同時に行い、実行件数・XML の test name を確認する。
8. 6 経路の統合と Scene／Game／Player を受け入れ、新 Core を正式 exporter で出力する。影響した SampleProjects を同じ条件で再実行し、旧 f953 の結果と区別する。

## テスト計画

| 経路 | 最小の対象 | 必要な観測 |
|---|---|---|
| Decal | BaseColor の既存例、AO-only／MAOS、Normal-only、NormalBlend off、alpha の式／既定値 | 色・発光不変、AO／normal 効果、投影 volume、受け面、depth・light・shadow、再生成同一性 |
| Terrain | 凹凸・複数 layer、木、mesh grass、billboard/detail | 各対象可視、配置・LOD・風・影・照明、カリング、Standard Camera と Radial Camera、復元 |
| Terrain Lit Graph | 対応 SubTarget の実地形と terrain inputs | surface の有効 property／layer／normal、depth・shadow・照明、地形面が映ること |
| Six-Way | テクスチャを持つ対象と方向・色が異なる実光源 | 光の変更への応答、物理方向、遮蔽・深度、影と透過の関係 |
| Canvas／UI | World Space の Graphic・Graph・mask・button、固定 HUD | 世界配置・遮蔽・clip・stencil、HUD 固定、同じ元 Material の両 context、入力位置と結果 |
| 2D | Renderer2D、Sprite Lit／Unlit、Mesh2D、Sprite Mask、2D light／shadow | 対象と effect 可視、sorting・mask 内外・depth・照明、Scene／Game／Player、世界内の位置 |

全段階で Standard→Radial→再実行→Standard→再変換→再読込を確認する。必要なカメラ交換・複数カメラ・複数 instance・scene 世代・保存復元も経路に応じて追加する。入力は配信された実イベントを記録し、未対応 background adapter や入力未到達は Unavailable として、描画・API の結果と混同しない。

## リスクと対策

- Graph の port 名と型、ActiveBlocks は URP に依存する。ローカルの 17.6.0 の一次実装と実生成 HLSL で確認し、単なる許可リスト拡張を避ける。
- world UI と HUD の共有 Material、Sprite の mask material、importer 所有 Material は参照と永続化を壊しやすい。使用 context を記録し、元資産を保持する管理参照と復元テストを使う。
- Terrain 植生は地形面とは別の描画・culling・LOD 経路である。消して成功とせず、それぞれを画像と instance／packet で観測する。
- 2D／Six-Way も物理 Lighting Data が要る。実光源と mask／shadow の対照を置く。
- GPU ビルドは高コストなので、段階ごとの最小 Gate を優先し、全体 Player と SampleProjects の再受入は節目に行う。現在の f953 証跡を再ラベルしない。

## 未決事項

外部の製品意図を待つ事項は現時点ではない。具体的な adapter 型、Terrain instance API、Six-Way／2D の pass 接続は実装の調査対象であり、仮説として検証する。技術的に複数の同等案が残り UX の選択が必要になった場合だけ、根拠と影響を示して質問する。

## 合意状態

ユーザーが 2026-10-31 の追加指示で、上記 6 項目の実装、実描画シーンの追加／作成、既存再現との比較、復元と再変換・再読込・関係する回帰まで進めることを明示した。範囲と不変条件はこの指示に基づく。本書の内部手法は作業上の設計案であり、未検証の手法を合意済みの製品仕様や実装済み事実とは扱わない。小さい段階で実装・検証し、重要な変更は本書を更新する。
