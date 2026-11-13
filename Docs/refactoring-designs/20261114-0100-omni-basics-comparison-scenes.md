# Omni の基礎を見せる比較 Scene（標準描画と対数描画、原点から遠い場所）

## 背景

- 2026-11-13 に、奥行きの改善の歴史（D05）と並べて「Omni の基本の比較 Scene」を提案した。利用者は D05 を先に選び、こちらは後回しにした。作る前に設計書で見せ方を決める約束をしていた。
- 2026-11-14 に利用者が「全部やって」と指示した。この設計書は、その約束の分。

## 現状の観察

- 検証 Scene は機能ごとに分かれている（`Assets/Omni/Core/Verification/README.md` の「機能別Scene」）。Depth（D01〜D06）、Lighting、Decal、VFX、Shaders、RenderingCoverage など。
- 「Omni を使うと何が良くなるか」を、標準の Unity と同じ画面で並べて見せる Scene は無い。各 Scene は不具合の切り分けが目的で、説明は不具合の側から書かれている。
- 画面を分けて同じ配置を同じ視点で比べる部品は、D05・D06 で作った（`OmniVerificationMirrorCamera`、列ごとの説明 `ColumnLabel`、日英の切り替え、編集中の見出し、視点を指定した撮影 `CaptureSplitRoutine`）。
- 標準描画の Camera（RadialCamera なし）と、対数描画の Camera を同じ Scene に置くことはできる（`ForwardLightingPaths` が Omni を通さない比較を持つ）。ただし、安全域（1 万 m）の外の物は標準描画では描かれない（Omni の決まり）。

## 過去設計から引き継ぐ仕様

- 検証 Scene は生成器で作り、作り直しで GUID を変えない（D05・D06 と同じ）。
- 画面の説明は日本語と英語を持ち、編集中にも出す（`OmniVerificationSceneControls`）。
- 安全域外の物は、標準描画では描かず、理由を画面に出す（`ConfigureRadialOffNote`）。
- 合格の証拠に、背景だけが一致する画像を使わない（AGENTS）。

## 目的

1. Omni の基本の効き目を、標準の Unity と並べて、1 つの Scene ごとに 1 つの論点で見せる。
2. 各 Scene に「標準ではどう崩れるか」「Omni ではなぜ崩れないか」を日英で書く。
3. 撮影の命令で、同じ視点の画像を残せるようにする（回帰の確認にも使う）。

## 非目的

- 新しい描画機能を作ること（見せるだけ）。
- 製品の受入の代わりにすること（受入は既存の Gate）。

## 提案設計

画面を左右に分け、左は標準描画（RadialCamera なし、Unity の Transform と通常の投影）、右は対数描画（Logical と Radial）。主 Camera（右）を動かすと左も同じに動く（`OmniVerificationMirrorCamera`）。場所は `Functions/Basics/`。

| Scene | 見せる論点 | 置く物 | 標準の崩れ（左） | Omni（右） |
|---|---|---|---|---|
| B01_NearAndFar | 近い物と遠い物を 1 画面に | 1 cm 先の操縦席のガラスの枠、10 m 先の机、38 万 km 先の月（実寸）、1.5 億 km 先の太陽 | near を小さくすると遠くがちらつき、far を大きくしても月・太陽は far の外で切れる | near 1 cm のまま、月も太陽も実寸・実距離で描ける |
| B02_FarFromOrigin | 原点から遠い場所の頂点の震え | 同じ小部屋（机、コップ、本）を、原点から 10³・10⁶・10⁹ m 離して置き、ゆっくり動かす | 10⁶ m で頂点が数 cm 刻みに震え、10⁹ m で形が崩れる（float の刻み） | Logical の位置で描くので、どの距離でも同じ絵 |
| B03_DepthFighting | 遠い面の奥行きの取り合い | 1 km・100 km 先に、少し離して重ねた 2 枚の板（色違い） | 遠いほど 2 枚が縞になって入り混じる | 対数の奥行きなので、遠くても前後がはっきりする |
| B04_FarPicking | 遠い物を正しく選べるか | 10⁶・10⁹ m 先の小さな物を、Scene ビューでクリックして選ぶ | 標準では描かれない（安全域外）か、選べない | 描いた位置で選べる（Picking の Hit／Miss／Unavailable を画面に出す） |
| B05_FarLighting | 遠い場所の照明と影 | 原点から 3.2×10⁸ m の枠に、板と点光源・Directional の影 | 標準では描かれない | 近くと同じ照明と影（段階 1 の光の置き直し）。far より遠い光は照らさない限界も並べる |

- 各 Scene の配置は、左右の枠に同じものを置く（D05 と同じ）。安全域外の物は左では描かれないので、左には「描かれない理由」を出す（今の `RadialOffNote` を列ごとに出す形へ広げる）。
- 撮影: `capture-basics:<Scene>|<名前>[|x|y|z|pitch|yaw]`（`CaptureSplitRoutine` を使う）。
- 一覧: `FunctionsVerification.unity` と README に足す。

## 影響範囲

- 新規: `Assets/Omni/Core/Verification/Editor/Basics/*SceneBuilder.cs`、生成物 `Generated/Basics/`、Scene `Functions/Basics/B01〜B05`。
- 変更: `OmniVerificationSceneControls`（列ごとの「描かれない理由」）、自動操作のコマンド、README。
- 製品の描画コードは変えない。

## 移行手順

1. 共通の組み立て（左右の枠、鏡の Camera、説明、撮影）を D05・D06 の組み立てから部品として切り出す。
2. B01 → B02 → B03 → B05 → B04 の順に作る（B04 は Scene ビューの実際のクリックで確かめるので最後）。
3. 各 Scene を撮影し、左右の違いが説明どおりかを確かめてから説明の文を確定する。

## テスト計画

- 生成の試験: 各 Scene を作り直しても GUID が変わらず、左右の枠に同じ物があること。
- 撮影: 各 Scene の既定の視点で、右の対数描画に対象が実際に描かれていること（背景だけでない）。
- B04 は、Scene ビューへの実際のクリック（OS の入力）で選べることを確かめる（AGENTS: 直接 API 呼び出しで代えない）。

## リスクと対策

| リスク | 対策 |
|---|---|
| 左の標準描画が、安全域外では何も描かないため、比較にならない | B01〜B03 は安全域内で標準の崩れを見せる配置にする（near/far、float の刻み、奥行きの取り合いは安全域内でも起きる）。安全域外の論点（B04・B05）は、左に理由を出す |
| 実寸の月・太陽が重い | 既存の天体の部品（SolarSystem・CosmicScale）を流用し、新しい地形は作らない |
| 説明が観測と食い違う | 撮影で確かめてから文を確定する（D06 と同じ手順） |

## 未決事項

- [ ] 1. B01 の月・太陽は、どのデモの部品を流用するか（SolarSystem の天体か、CosmicScale か）。
- [ ] 2. B02 の「ゆっくり動かす」を Edit Mode の撮影でどう見せるか（数枚の連続撮影の差で見せる案）。
- [ ] 3. 5 つで足りるか（ほかに見せたい基礎があれば足す）。

## 実装と結果（2026-11-14）

- 利用者の「全部やって」を、作ることへの合意として作った。
- 組み立て: `BasicsComparisonSceneBuilder`（5 つの Scene を 1 つの組み立てで作る）。左の列は Logical を持たない別の根（Logical の子にすると Omni が Logical の物として扱う）と、`RadialSwitchExcludedCamera`（新しい公開の目印。対数への切り替えで RadialCamera を付けない）を付けた普通の Camera。左右は同じ位置に重ね、Layer 30／31 と Culling Mask で分ける。鏡の部品（`OmniVerificationMirrorCamera`）と撮影（`CaptureSplitRoutine`）は、Logical を持たない Camera も動かせるようにした。
- 観測（Edit Mode、対数描画、`Logs/OmniBasics`）:
  - B02（1,000 万 m）: 左は机が 1 m 刻みに崩れ、コップと本が消える。右は正しい。
  - B04（10⁹ m）・B05（3.2×10⁸ m）: 左は何も描けない。右は正しく、B05 は点光源で照らされる。
  - B01・B03: 左も崩れなかった。DX12 の標準の深度（逆 Z の float）は、near 1 cm・far 10¹² m でも、100 km 先の 20 m 差の板でも、前後を正しく分けた。設計の「標準では崩れる」は、この環境では誤りだった。説明は観測どおりに直した。
- B04 の「描いた位置で選べるか」（2026-11-14、利用者の許可を得て実際の OS の入力で確認）: Scene ビューを Omni の Camera の位置に合わせ、オーバーレイが覆わないよう Scene ビューを一時的に最大化（Shift+Space、確認後に戻した）して、`Tools/Invoke-OmniUserQaInput.ps1 -Action click` でクリックした。選択は「なし」→ 小さい箱で `Small target (Omni)`（Hit）→ 大きい箱で `Large target (Omni)`（Hit）→ 何も無い空で「なし」（Miss）→ 小さい箱で再び Hit。画像は `Logs/OmniB04Picking`。この PC の入力スクリプトは到達ログ（`-VerifyDelivery`）の無い古い版だったので、Editor の到達ログ（`pointer-log-start:SceneView` → クリック → `pointer-log-read:<session>|<時刻>|Down:0` → `pointer-log-stop`）を同じ要求の形式で直接送って取り直した。空・小さい箱・大きい箱・空の 4 回とも `Passed`（Scene ビューに左ボタンの押下が 1 件）で、選択は「なし」→ `Small target (Omni)` → `Large target (Omni)` → 「なし」（`Logs/OmniB04Picking/delivery.txt`）。

## 正解の見本の列（2026-11-14）

- 利用者の指示で、一番右に正解の見本の列（CPU の double で描いた本物の見え方）を足し、左・中・右（標準の Unity・Omni・見本）の 3 列にした（`20261114-1400-verification-reference-column.md`）。中と見本の差は 0〜0.5%。

## 照明のサンプル L01〜L03（2026-11-14）

- 利用者の依頼（超巨大で超遠距離のリアルタイム光、Point・Spot・Directional・Area のベイク、スペキュラ、APV、Lightmap、反射プローブ）を受け、見せ方を利用者に選んでもらった（論点ごとに分ける）。同じ組み立て（標準・Omni・正解の見本の 3 列）に L01〜L03 を足した。
- L01 遠いリアルタイム光: Omni は 3 km の点光源と 20 km のスポットで壁を照らす（far に光の範囲を含める修正の後）。1.5×10¹¹ m の「恒星」は far の上限を超えるので照らさない（見本では照らす。限界として見せる）。標準は far 1000 m より先を描かない。
- L02 ベイク: 4 種の焼く光の光・影・間接光が Lightmap に入り、Omni の列は標準とほぼ同じ見え方。最初は焼く光に影の設定が無く、基礎の Camera がリアルタイムの影を描かない設定のままだった（利用者の指摘で直した。B05 の影も同じ原因で出ていなかった）。その後、動く球（Static でない）が影を落とさないと指摘された。Baked だけの光では動く物は影を落とさない（Unity の決まり）ので、Point・Spot・Directional を Mixed（Shadowmask）にし、動く球もシャドウマップで影を落とすようにした（3 列とも影が出る）。Area は Unity の仕様で Baked だけ。
- L03 鏡面と反射プローブ: Omni の列も標準と同じハイライト・影・映り込み。
- APV は専用の URP 資産と焼き方を持つ既存の開発用 Scene（`Assets/Omni/Development/Scenes/Lighting/AdaptiveProbeVolumes.unity`）を使う。L02 は Light Probe Group。
- 見本の列は直接光だけで、間接光・Area・Lightmap・反射プローブは再現しない（列の説明に書いた）。

## 合意状態

- 2026-11-14: 設計を書いた。利用者の「全部やって」を受けて作った。
