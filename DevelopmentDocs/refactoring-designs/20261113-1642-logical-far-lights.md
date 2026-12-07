# 原点から遠い場所の点光源・スポットを正しく照らす

## 背景

- 検証 Scene `Depth/D05_LongTriangleBrg`（原点から約 32 万 km）で、点光源の明かりが横一本の帯になり、置き場所によっては照らさない（2026-11-13。観測は `20261113-1500-radial-face-plane-depth.md` の「別の不具合」）。
- 利用者は、別の AI が書いた光源システムの設計依頼（独自ライトの基底クラス、Unity 互換の部品、APV・Lightmap・Surface Cache GI との連携、Omni Manager による移行）を示し、「今回不要なものは外し、価値のあるものを取り入れる」「Omni 全体・互換性・後方互換性を考える」よう指示した。
- 利用者の質問: Omni 独自の部品を Unity の版ごとのフォルダに分けて置くべきか（今の URP の変換器は版別フォルダ）。

## 現状の観察

コードの根拠（2026-11-13 に確認）:

- 光の位置の正本は Unity の `Light` の Transform（float）。Omni のシェーダーは URP の main light と追加ライトのデータをそのまま使い、光の位置を書き換えない（`_AdditionalLightsPosition` などへの書き込みは Core に 0 件）。
- Omni が直しているのは照らされる側と影を落とす側の位置だけ。
  - 照らされる側: `RadialInject.hlsl` の `OmniRadialShadowPhysicalPosition` = Logical のカメラ相対位置 + `_WorldSpaceCameraPos`。
  - 影を落とす側: `RenderProxyRegistry.SynchronizeCullingBounds`。影を落とす追加ライトがあるとき、安全域外の MeshRenderer の Unity Transform を「Camera の位置 + Logical の差」へ代理として置く。浅い順の置き直しは `ReassertShadowPlaceholders`。
- `Logical.Transform.SyncUnityTransform`:
  - 安全域（`PhysicalSafety.Limit` = 1 万 m）〜10¹⁸ m の対象は、float へ丸めた絶対位置を Unity の Transform へ書く。
  - 原点の代理（0）になるのは 10¹⁸ m 超だけ。
  - Radial Camera は `localPosition = 0` にする（762 行）。親が遠いと、world は親と同じ遠い位置になる。
- `RadialCameraPhysicalOrigin.Prepare` は、Camera の Unity Transform が代理（10¹⁸ m 超）のときだけ、2¹⁶ m 格子の端数を「元の位置」にする。
- `RadialLightProxy` は光を「Camera の元の位置 + Logical の差」へ置く部品だが、付ける処理が無く、Scene にも Prefab にも付いていない。光に `Logical.Transform` が無いと働かない。
- D05 の観測:
  - Camera も点光源も Unity の座標が 3.19×10⁸ m（float の刻み 32 m）。照明の位置が 32 m 刻みに丸まり、明かりが帯になる。
  - 範囲 6 m の点光源は置き場所により照らさない。範囲 60 m では照らす（Unity の光の範囲判定も同じ桁の誤差を持つためと推定。判定結果そのものは未観測）。
- LIGHT-FAR-001（`DevelopmentDocs/CurrentWork.md`、未修正）: Camera の far（1000 m）より遠い Point／Spot は `visibleLights` から外れて照らさない。`cullingMatrix` の far を広げても直らない。
- デモは遠い Point／Spot を使っていない。
  - SolarSystem、CosmicScale、Galaxy は Light を使わず、独自のシェーダーへ太陽の向きを渡す。
  - EarthToMoon は Directional 1 灯。
- 実行時に Light を書き換えるコードは 2 か所（`EarthToMoonPhaseLighting`、`LightBakeMixerBehaviour`）。どちらも Directional の回転・色・強さ・影の設定。
- APV・Light Probe の受け取りは対応済み（`OmniLightingSpace`、`OmniAdaptiveProbeVolumeSpace` の `worldOffset`、`RadialLightProbeSampling`）。Lightmap は UV に焼くので、表示する位置に依存しない。
- Logical の型:
  - `Scalar` は Q95.96（範囲 約 ±4×10²⁸ m、刻み 約 1.3×10⁻²⁹ m）。
  - float との変換は `Try…` だけで、暗黙の変換は無い（黙って丸めない設計）。
  - 角度の型と三角関数は無い。
- 版: Unity 6000.6.8f1、URP 17.6.0、Entities Graphics 6.6.0。

## 過去設計から引き継ぐ仕様

- 影の caster と receiver は同じ物理位置を使う（`DevelopmentDocs/OmniUniversalInvariants.md` 14 行）。代理は所有権つきで、安全域内には付けず、culling 前に浅い順で確定し、Radial の解除や復元で必ず解放する（同 67 行、SHADOW-HUGE-001）。
- Physical Lighting Data を注入できない Lit 経路は Fail Closed（同 22 行）。
- 安全域内の画像は Standard と同一（同 43 行）。
- Forward の物体ごとの光の一覧をシェーダーで迂回する案は採らない（RENDER-FWD-LIGHT-001）。
- `Logical.Transform` は Unity Transform の唯一の書き手。代理は `TryAcquirePresentationPlaceholder` の所有権で管理する。

## 目的

- 原点から遠い Logical の場所にある Point／Spot が、原点の近くと同じ形・明るさで照らす。
- 光の置き場所、Camera の移動、複数の Camera で、同じ論理世界の照明が変わらない。
- 既存の Scene・Prefab・スクリプト・材質を変えずに、遠い場所でも動くようにする。

## 非目的（今回は作らない。理由つき）

| 項目 | 理由 |
|---|---|
| `UnityEngine.Light` を使わない独自の光（`OmniLight`／`OmniPointLight`／`OmniSpotLight`／`OmniAreaLight`） | URP は `UnityEngine.Light` からしか照明・影・Forward+ の区分け・ベイクを作らない。使わないなら全シェーダー（生成物、Shader Graph、VFX）の照明・影・区分けを作り直すことになり、Unity の更新のたびに壊れる。精度の問題は「置く位置」で解ける |
| Unity の Light に似せた互換の部品、`using Light = …`、`type` の実行時切り替え | `UnityEngine.Light` をそのまま使うので、既存のコード・Animation・Timeline・Prefab は変更なしで動く。互換の層が要らない |
| Logical の型への float との暗黙の変換 | 「黙って丸めない」設計を崩し、Omni 全体の式の意味が変わる |
| 範囲・角度を Logical で持つ、Logical の三角関数 | float で桁は足りる（下の精度の表）。Unity のスポット角は 1°〜179° なので、それより細い巨大スポットは `UnityEngine.Light` では作れない。使う場面が出たら別に設計する |
| リアルタイムのエリアライト | URP に無い（ベイク専用） |
| Surface Cache GI | Unity 6000.7 の機能（今は 6000.6.8f1）。接続点は未確認 |
| Omni Manager による Light の変換・移行、DOTS との光の共用 | 資産を変えないので移行が無い。DOTS のサンプルの光は GameObject なので、同じ仕組みで動く |
| 恒星の大きさによる半影・日食 | SolarSystem が独自の計算を持つ。将来の拡張 |

## 提案設計

### 決まり（1 つ）

Radial Camera が描く間、Unity の座標は「その Camera の Logical 位置の近くが Unity の原点」とする。光と Camera（とその祖先の Logical の節）は、Camera との Logical の差を float にした位置へ置く。照らされる側はすでにこの決まりで計算している（`OmniRadialShadowPhysicalPosition`）。光の側をこれに合わせる。

### 精度（float に戻した後の誤差）

照明の計算はすべて「Camera からの相対位置」で行うので、誤差は Camera からの距離 R に比例する（float の相対誤差 約 6×10⁻⁸）。Camera が原点から遠くても誤差は増えない。

| 光・照らされる物までの距離 R | 誤差 | その距離での 1 画素の幅（縦 60°、1080 画素） |
|---|---|---|
| 10 m | 0.6 µm | 1 cm |
| 1 万 m | 0.6 mm | 11 m |
| 38 万 km（月） | 23 m | 410 km |
| 1.5 億 km（太陽） | 9 km | 1600 万 km |

誤差はどの距離でも 1 画素より 4 桁小さい。そのため、GPU へ Logical の値（仮数と指数）で光の位置を渡す仕組みは作らない。光の明るさは float の範囲（最大 3.4×10³⁸）に収まる。太陽を距離 1.5×10¹¹ m の点光源にするときの値の扱いは、段階 2 の実験で確かめる。

### 段階 1: Camera の近くの光（今回の本体）

1. Camera の元の位置を、親によらず原点の近くにする。
   - `RadialCameraPhysicalOrigin.Prepare` の条件を「Unity の Transform が代理（10¹⁸ m 超）」から「安全域の外（`IsPoseNeutralizedForFiniteProxy`）」へ広げる。
   - 元の位置は既存の 2¹⁶ m 格子の端数（`TryResolveOrigin`）。2¹⁶ m 以内なら float の刻みは 4 mm 以下で、`_WorldSpaceCameraPos` に足しても精度を失わない。
   - 描き終わったら解放する（既存の `EndContext`）。
2. 光を Camera の近くへ置く（新しい内部クラス `RadialLightPresentation`、`RadialCameraPhysicalOrigin` と同じ形）。
   - 対象: 有効な Point／Spot のうち、`RenderPose.TryResolve` が `PrecisionGuaranteed`（Logical の祖先を持つ）で、安全域の外にあるもの。影の有無は問わない。
   - 光の一覧は、今の `HasShadowedAdditionalLight`（フレームに 1 回の走査）を広げて共用し、走査を増やさない。
   - 置き方: 光から上へたどり、安全域の外にある `Logical.Transform` の節を浅い順に、`TryAcquirePresentationPlaceholder` で「Camera の元の位置 + Logical の差」へ置く。光自身が `Logical.Transform` を持たなくても、祖先を置けば子の小さな相対位置で正しい位置になる（D05 の点光源、Prefab の子の電球）。
   - 影の caster の代理（`s_ShadowPlaceholderOwner`）と同じ節を扱う場合: どちらも同じ式（Camera の位置 + Logical の差）で同じ位置を求める。先に所有した側を優先し、置かれた位置が目的と一致していれば成功とみなす。
   - 順番: Camera の元の位置 → 光とその祖先 → 影の caster の置き直し（`ReassertShadowPlaceholders`）→ culling。
   - 描き終わったら解放する。Radial の解除、`RenderProxyRegistry` の復元、Domain Reload の時も解放する。
3. `RadialLightProxy` は残す（公開クラス）。新しい仕組みと同じ光を扱うときは、先に所有している側を優先する。
4. 安全域の内側の光と Scene には何もしない。
5. Directional は位置を持たないので対象外（今のまま）。

### 段階 2: Camera の far より遠い光（LIGHT-FAR-001）と、恒星の点光源

製品を変えずに実験し、結果で作りを決める。

- E1: 段階 1 の後、far より内側の大きな範囲（例: 中心 900 m、範囲 1 万 m）の Point が、far より遠い Radial の物を照らすか。
- E2: `Camera.farClipPlane` を広げる（投影は Omni のまま）と、遠い光が `visibleLights` に残るか。Forward+ の奥行きの区分けへの影響。
- E3: E2 で足りない場合だけ、「区分けは縮めた空間、明るさは論理の空間」の作りを設計する（シェーダーの光の読み出しを変えるので、変換器と全生成物の作り直し、配布 Core の受入が要る）。

### 段階 3: 診断と文書

- `OmniValidator` に診断を足す。
  - 安全域の外にあるのに Logical の祖先を持たない Point／Spot。
  - far より遠い光（段階 2 が済むまで）。
- 文書を直す。
  - `DevelopmentDocs/OmniUniversalInvariants.md` 67 行を一般化する（影のある光だけ → すべての Point／Spot）。
  - `DevelopmentDocs/CurrentWork.md` の SHADOW-HUGE-001 を訂正する（「原点の代理」は 10¹⁸ m 超だけ）。
  - ベイクは原点の近くで焼く手順を書く。

### 版ごとのフォルダ分け（利用者の質問への答え）

- 光の機能全体を版ごとに分けない。同じ処理の写しが増え、直し漏れが出る。
- 分けるのは「URP や Unity の中身に触る所」だけ（今の変換器 `Assets/Omni/Core/Editor/Manager/Radial/6.6.8f1/`）。
- 段階 1 は公開 API（Transform、Light、`RenderPipelineManager`）だけなので共通の場所に置く。段階 2 の E3 を採る場合のシェーダーの書き換えだけ、変換器の版別フォルダへ入れる。
- 今後の機能も同じ決まりにする。版で変わる部分を小さな境界（インターフェースか版別の 1 クラス）へ出し、残りは共通にする。

## 影響範囲

- 変える: `RadialCameraPhysicalOrigin.cs`、`RadialGlobalRenderSystem.cs`（呼び出しと光の一覧）、新規 `RadialLightPresentation.cs`、`RadialLightProxy.cs`（二重に動かさない）、D05 の生成器（枠の並びを元へ戻す）、試験、文書。
- 変えない: シェーダー、変換器、生成物、`Logical` の型、公開 API、既存の Scene・Prefab・材質。
- 描画中だけ動く Unity の Transform: 遠い Camera、遠い光の祖先の Logical の節。描画の前後で元に戻る。同じ節の子の Collider・UI・物理への影響は未決事項 2。

## 移行手順

既存の資産の変換は無い。利用者に求めるのは「遠い場所の光は、Logical の祖先（`Logical.Transform` を持つ枠）の子に置く」ことだけで、段階 3 の診断で知らせる。

## テスト計画

- 修正前に失敗する GPU の試験（新規 `RadialLightPresentationTests`）:
  - 板と点光源を、原点の近く・3.19×10⁸ m・10¹² m・10²¹ m の枠に同じ配置で置き、照らされた画素の形と明るさが原点の近くと一致する（許容差つき）。
  - 修正前は 3.19×10⁸ m で帯になる、または消える。
- 状態の試験:
  - Camera が遠い枠の子でも、元の位置が原点の近くになる。
  - 光が `Logical.Transform` を持たない子でも正しい位置になる。
  - 2 台の Camera（別の枠）で、それぞれ正しい。
  - 影の caster の代理と同じ節を共有しても位置が一致する。
  - 描画後・Radial の解除後・復元後に、Unity の Transform が元の値へ戻る。
- 安全域の内側だけの Scene は、修正前後で画像が一致する（`ForwardLightingPaths`、`RealtimeShadows`）。
- 既存の回帰（変更に近い順）: `RenderProxyRegistryTests`、`LightingVerificationSceneTests`、`ForwardLightingPathsSceneTests`、`run-radial-depth-unification-tests`、`run-brg-resident-regression-tests`、`run-logical-projection-regression-test`、`Invoke-EarthToMoon.ps1 -Command test`。
- 画面: D05 の枠の並びを元へ戻して撮影し、3 つの画面とも丸い明かりになることを確かめる。

## リスクと対策

| リスク | 対策 |
|---|---|
| 祖先の節を Camera ごとに動かすと、その子の Collider・UI・物理が描画の間だけずれる | 描画の前後で戻す（物理の更新は描画の外）。負荷と影響を試験で測る（未決事項 2） |
| 影の caster の代理と所有権がぶつかる | 同じ式で同じ位置を求めるので、所有者が違っても位置の一致で判定する。試験で確かめる |
| Camera の元の位置を変えると、霧・影の行列・Picking が変わる | 既存の 10¹⁸ m 超の経路と同じ処理を広げるだけ。`run-logical-projection-regression-test` と Picking の試験で確かめる |
| 祖先の倍率が 1 でない（代理は world の倍率を 1 にする） | `Logical.Transform` を持たない子の光の位置がずれる。未決事項 1 |

## 未決事項

- [ ] 1. 祖先の Logical の節の倍率が 1 でないとき、`Logical.Transform` を持たない子の光の位置をどう合わせるか。候補: その場合だけ光の Transform を直接置き、描いた後に戻す。
- [ ] 2. 祖先を Camera ごとに置き直す負荷（子が多い枠）と、子の Collider・物理への影響。
- [ ] 3. 段階 2 の作り（E1〜E3 の結果しだい）。
- [x] 4. 光の球がカメラに届かず、届く far（near との比の上限 1,048,576 倍、near 0.03 m で約 31 km。上限 10⁶ m）より遠くだけを照らす Point／Spot をどう扱うか。→ 2026-11-14 に A の変形を採った（下の「採った作り」）。選択肢:
  - A. 光の取捨の範囲（`Camera.cullingMatrix`）だけを、投影と切り離して光の球の奥まで広げる。シェーダーは変えない。ただし今の決まり（`RadialGlobalRenderSystem.cs` の「`Camera.cullingMatrix` を拡張せず、Unity 標準のカリングへ候補を渡すのが唯一の通常経路」）を変える。Forward+ の区分けは far の外の光と画素を一番奥の区分けに寄せるので、照らせる見込みはある（未実験）。
  - B. 光の代理: far の内側にカメラの近くの仮の位置で光を見せ、照明の計算には Omni が渡す物理の位置を使う。変換器（版別フォルダ）と全生成物の作り直し、配布 Core の受入が要る。
  - C. 今のまま（警告だけ）。このような光を使う場面が出るまで作らない。
  - A の実験（2026-11-14。一時的な試験で数え、終わった後に消した）: D05 の今の製品の枠で、Camera の正面に点光源（範囲 3 km、強さ 4×10⁷）を置き、その 2 km 奥に壁を置いて、光なしとの差の画素を数えた。この Camera の届く far（`MaxPositionalLightFar`）は 44.6 km。

    | 光の距離 | 今の製品 | `cullingMatrix` だけを光の球の奥まで広げる | `farClipPlane` も同じだけ広げる |
    |---|---|---|---|
    | 5 km | 31,931 画素 | 31,931 | 31,931 |
    | 50 km | 0 | 0 | 1,107 |

    - 光の取捨の範囲（`cullingMatrix`）だけを広げても照らさない。`farClipPlane` も広げると照らした。差の画素は照らされた所だけで、ほかの画素は崩れなかった（この Scene・この視点で）。
    - つまり照らすには、far を near との比の上限（`RadialProjectionContract.MaxSafeCullingFarNearRatio`）より広げる必要がある。A は、この上限の約束を光のある時だけ緩める変更になる。上限を決めた理由（精度）を確かめてから決める。
    - 上限の理由（`RadialProjectionContract` のコメント）: float32 の `Matrix4x4.Perspective` は、far/near の比が極端に大きいと m22（`-(far+near)/(far-near)`）がちょうど -1 に丸まり、far の面の法線が 0 になって NaN が出る（near 0.01 m / far 10⁶ m、比 10⁸ で実測）。2²⁰ はそれを避ける保守的な値で、越えた直後に壊れる境界ではない。m22 が -1 に丸まるのは、比がおよそ 2²⁴〜2²⁵（約 1.7×10⁷〜3.4×10⁷）を越えた所と見込まれる（推測。実測していない）。上の実験は比 約 3.5×10⁶ で、壊れなかった。
    - A を採る場合の案: 上限を 2²⁰ のまま全体に保ち、遠い光が要る時だけ、退化の見込みより十分小さい値（例 2²³）まで緩める。比 2²³ と near 0.03 m なら far 約 250 km まで照らせる。その先は今の平行光への置き換え（Camera が光の範囲の中にある時）か警告のまま。
  - 採った作り（2026-11-14。利用者の「全部やって」を受け、承認済みの計画の段階 2「実験で作りを決める」の範囲で決めた）: 通常の比の上限 2²⁰ は変えない。写像して描く Camera の far が、Point／Spot の照らす範囲のためだけに足りない時だけ、比の上限を 2²²（`RadialProjectionContract.MaxSafeLightFarNearRatio`）まで緩め、far は光の要る奥行きまでに抑える（`RadialGlobalRenderSystem` の投影の far を決める所）。2²³ は m22 の丸めの余裕が 2 単位しかないので採らなかった。`MaxPositionalLightFar`（診断と平行光への置き換えの境）も 2²² で求める。cullingMatrix は広げない（今の決まりのまま）。
  - 確かめ: `FarLightReachGpuTests`（D05、5 km と 50 km の点光源が壁を照らす。緩める前の実験では 50 km は 0 画素）、`RadialProjectionContractTests`（13 件。比 3.5×10⁶ を残し、2²² を越える分だけ縮め、m22 が -1 にならない）、`RadialPositionalLightFarTests`・`RadialFarLightDirectionalTests`・`OmniFarLightValidatorTests`、奥行きの Gate 310 件が合格。基礎の撮影は変わらない（L01 14.8%、L03 8.3%、B02 0.02%、D05 5.04%）。
  - 残る限界: 比 2²² と 10⁶ m より遠くだけを照らす光は、Camera が光の範囲の中なら平行光として見せ、そうでなければ警告だけ（B は作らない）。

## 進み具合

### 段階 1（2026-11-13）

- 実装: `RadialLightPresentation`（新規、`Assets/Omni/Core/Runtime/Render/`）。`RadialGlobalRenderSystem` が Camera ごとの準備で `RadialCameraPhysicalOrigin.Prepare` の後に呼ぶ。光の一覧は影の判定と同じ走査で集める（`PositionalLights`）。`RadialCameraPhysicalOrigin.Prepare` は、安全域の外にあって Unity の world 位置が 2¹⁶ m より遠い Camera（遠い枠の子）にも元の位置を与える。
- 試験: `RadialLightPresentationTests`（5 件合格）と `RadialCameraPhysicalOriginTests`（1 件合格）。
  - 3.19×10⁸ m と 10¹² m の枠で、Camera が原点の近くに来て、光が Camera から Logical の差どおり（誤差 1 mm 未満）の位置に来る。描き終わると元の位置へ戻る。
  - 別々の遠い枠の 2 台の Camera が、それぞれ自分の光を正しく見る。
  - 安全域の内側は書き換えない。
  - Radial でない Camera では、置いた位置を外す。
- 画面: D05 の枠を基準の前後（3.19×10⁸・3.2×10⁸・3.21×10⁸ m）へ戻した。修正前は左が照らさず、中と右が横の帯になっていた（`Logs/OmniLongTriangleDepth/light-before.png`）。修正後は 3 つとも丸い明かりになった（`light-after.png`）。Scene ビュー（Raster の Camera に合わせた主観）でも丸い明かりになった。
- 既存の回帰:
  - `run-logical-projection-regression-test` は 106 合格・8 失敗、`run-brg-resident-regression-tests` は 141 合格・8 失敗。
  - logical-projection の 8 件（near の同期）は、今回の変更を外しても同じ 8 件が失敗した。
  - BRG の 8 件は、Shader のコンパイル判定の 3 件と、試験が `SharedCameraPacket` の 8 引数の構築子をリフレクションで探して NullReference になる 5 件。どちらも今回の変更と関係しない箇所（ほかのセッションの未コミットの変更か、前からの失敗）。
  - `run-radial-depth-unification-tests` は時間切れで結果なし。
- 未確認・残り:
  - 利用者の指摘（2026-11-13）: Scene ビューで、今の製品（交点方式）の柱が地面の下まで縞になって描かれる視点がある。
  - 利用者の指摘（2026-11-13）: Scene ビューでは旧方式 1 の柱が 2 本見える（Game ビューは 1 本）。D05 の説明の「手前の面 3 cm」は Game の Camera の値で、Scene ビューの手前の面は別の値と考えられる（未確認）。
  - 段階 2・3。

### 段階 2 の実験（2026-11-13、製品は変えずに一時的な実験用スクリプトで確認）

- 条件: D05 の今の製品の枠（原点から 3.21×10⁸ m）。地面は奥へ 100 km。主 Camera の far は 1000 m。Edit Mode、PC_High（Forward+）。橙色の Point を足し、橙色の画素を数えた（光なしの基準は 8,044 画素。チェッカーの赤い線）。
- E0: 5 km 先（範囲 400 m）の Point は照らさない（8,044 画素。LIGHT-FAR-001 の再現）。比較: 200 m 先（同じ範囲）は 101,472 画素。
- E1: far の内側（900 m）に範囲 1 万 m の Point を置くと、far より遠い地面も照らす（100,828 画素）。ただし光の位置が本当の位置と違うので、照明の形は正しくない。製品の対処には使えない。
- E2: Omni は描画の間 near と far を自分で設定し直す（`RadialCameraProjectionOverrides`）。その後（同じ Camera の `beginCameraRendering` の後ろ）で `farClipPlane` を 10⁷ m に広げても、さらに `cullingMatrix` を far 10⁷ m の錐台にしても、5 km 先の Point は照らさない（どちらも 8,044 画素）。
- 結論: 光の取捨（far と culling）を広げるだけでは直らない。Forward+ の奥行きの区分け（光は物理の奥行きで振り分ける。Omni の描画では物の奥行きが縮められている）が合っていないと考える（推測。区分けの値は読んでいない）。設計書の E3 が要る。

### 段階 2 の E3 の設計案（未合意）

- 決まり: 光の「どの区分けに入れるか」は、画素の物理の位置（Omni が照明に使う位置）から求める。光の範囲も物理の位置で比べる。
- 作り:
  1. 光の取捨: Omni が描画の間に使う culling を、物理の位置で光の球と比べる形にする（遠い光も `visibleLights` に入れる）。Unity の公開 API で足りるかを先に確かめる。足りなければ、遠い光をカメラの近くの仮の位置で Unity に見せ、照明の計算には Omni が渡す物理の位置を使う（CurrentWork の候補 1）。
  2. Forward+ の区分け: URP が作る区分け（`_ZBinBuffer` と区分けの係数）を、画素の物理の奥行きで引くように、変換器のシェーダーの書き換えに足す。光の位置は Omni が物理の位置で渡す。
- 影響: 変換器（版別フォルダ）、全生成物の作り直し、BRG の写し、配布 Core の受入。Forward（物ごとの光の一覧）は、物の代理 Bounds に物理の範囲を含める別の対処が要る。
- 確かめ方: E0 の条件で照らすこと。安全域の内側の Scene は画像が変わらないこと。
- URP 17.6 のコードで分かったこと（2026-11-14。読んだだけで、実験はまだ）:
  - 画素の側: `ShaderLibrary/Clustering.hlsl` は、照明に渡された `positionWS` と Camera の位置から奥行き `viewZ` を求め、`log2(viewZ) * URP_FP_ZBIN_SCALE + URP_FP_ZBIN_OFFSET` で区分けを引く。範囲を超えた奥行きは一番奥の区分けに寄せる（範囲外でも光の一覧が空になるとは限らない）。
  - CPU の側: `Runtime/ForwardLights.cs` は、区分けの係数を `cameraData.camera.nearClipPlane`・`farClipPlane` から作り、光ごとの奥行きの範囲を区分けへ書く。
  - したがって、区分けが合うには、(1) 画素の `positionWS`（Omni が照明に渡す位置）と光の位置が同じ空間（物理）であること、(2) 区分けを作る時点の near・far が、その空間で光と画素を含むこと、の 2 つが要る。E2 で far を広げても照らなかったので、(1) が満たされていないか、far を広げた時点が区分けを作る時点より後だった可能性がある。次の実験は、区分けを作る時点の near・far と、画素の `viewZ` を読んで、どちらかを決めること。
- 進め方の判断（2026-11-14）: E3 は変換器・全生成物・配布 Core の受入に及ぶので、上の実験で原因を決めてから、利用者の合意を得て作る。

### 段階 2 の結論（2026-11-14）: E3 は要らない

- 実験（一時スクリプト。終わった後に消した）: D05 の今の製品の枠で、光の 60 m 奥に Camera へ向いた白い壁（幅・高さは距離の 0.4 倍）を置き、光なしの絵との差（色の差 10 超）を数えた。5 km 先・範囲 400 m の Point: far を広げない 0 画素、`farClipPlane` を 10⁷ m に広げる 467 画素、さらに cullingMatrix も広げる 467 画素。描画中の Camera の near・far は 0.03・1000 m（Omni は D05 では far を変えていなかった）。
- 2026-11-13 の E2 の「照らさない」は、測り方の誤り（橙色の画素の数え方が、遠い小さな照らされた所を数えられなかった）だった。原因は区分けではなく、光が far の外で Unity の culling に捨てられていたこと。
- 修正: 写像して描く Camera の far に、Point／Spot の球の奥の端までの奥行きを含める（`RadialGlobalRenderSystem.ResolveProjectionFarRequirement` → `TryGetPositionalLightFarRequirement`）。修正後、far を手で広げずに 5 km 先が 467 画素（同じ）、20 km 先が 145 画素を照らした。シェーダー・変換器は変えていない。
- 限界: far は near との比の上限（1,048,576 倍。2026-11-14 から、光のためだけなら 2²² 倍）と 10⁶ m で縮められる。`OmniValidator` は、この上限（`MaxPositionalLightFar`）より遠くだけを照らす光を警告するように直した（試験 `OmniFarLightValidatorTests` 4 件）。恒星のような遠い点光源は、2026-11-14 に、描く間だけ平行光として見せる作りで照らすようにした（`RadialLightPresentation.ConvertLightsBeyondReach`。シェーダーは変えない。遠いほど正確で、恒星の距離では誤差はほぼ 0）。

### 段階 3（2026-11-13）

- 診断: `OmniValidator.ValidateFarPositionalLights`（試験から呼べる入口 `AppendFarPositionalLightIssues`）。安全域の外にあって Logical の祖先を持たない Point／Spot と、有効な RadialCamera の far（光の範囲を引いた距離）より遠い Point／Spot を、警告として出す。訳は ja.po。試験 `OmniFarLightValidatorTests`（3 件合格）。
- 文書: `DevelopmentDocs/OmniUniversalInvariants.md`（安全域外の Point／Spot を影の有無によらず Camera の近くへ置く決まり）、`DevelopmentDocs/CurrentWork.md` の SHADOW-HUGE-001（原点の代理は 10¹⁸ m 超だけ、の訂正）、`KnownBehaviours.md` の 3（ベイクは原点の近くで焼く）。
- あわせて、ja.po に訳の無かった原文 27 個（別の作業で増えたものと、段階 2 の交点方式の写しの 2 つ）に訳を足した（`OmniL10nTests` 12 件合格）。

## 合意状態

- 2026-11-13: 利用者が計画（取捨選択、段階 0〜3、後方互換の約束、版別フォルダの決まり）を承認し、この設計書の内容で段階 1 に進むことに合意（「進めて」）。
