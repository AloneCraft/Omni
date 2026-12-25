# Shader 変換保証（同梱カタログの廃止）

- 状態: 一部実装（2026-10-07）。同梱カタログの廃止と、利用者の環境での生成は実装した。変換保証表（指紋・規約の版・判定、P3）は実装し、6000.6.4f1 の表を記入しました（2026-10-09）。TMPの保証の拡張（P5）は作らないと決めました（Graphの遠い群の比較は実装済み。Player Buildの前の準備も実装済み）。版の運用（P6）の手順は [RadialGenerator.md](../../RadialGenerator.md) の「版の運用」にあります。判断は 2026-10-04 のユーザー判断で確定しています。
- 現行の仕様は [RadialGenerator.md](../../RadialGenerator.md) と [ShaderAndMaterialWorkflow.md](../../../Assets/Omni/Core/Documentation/ShaderAndMaterialWorkflow.md) のままです。実装したら、そちらを更新してこの文書の該当部分を消します。

## 目的

URP 標準 Shader の Radial 版を「変換済みの写し（カタログ）」として同梱するのをやめます。代わりに、変換器と「変換保証表」を同梱し、利用者の環境で変換します。

- Shader Graph・TMP・VFX は、すでに利用者の環境で変換しています。同梱と変換の二本立てをやめ、運用を一本にします。
- 保証は、版の文字列ではなく入力の指紋で表します。エディタのパッチで対象のファイルが変わらなければ、保証はそのまま続きます。
- 保証の意味（2026-10-09 のユーザー判断）: 保証は変換が再現すること（変換の入力が検証済みのものと同じなら、同じ出力になること）で、見た目の正しさの保証ではありません。Shader Graph の視線の警告は見た目についての別の軸なので、保証済みの Graph（URP 同梱の SpeedTree の Graph）に出ても矛盾しません。保証表の対象は、いまは Unity 6000.6.4f1 と組み込みの `universal-config` の1環境だけです。現行の規則は [RadialGenerator.md](../../RadialGenerator.md) の「変換保証」にあります。

## 現状（Fact、2026-10-04）

- カタログは `Assets/Omni/Core/Radial` にあります。手書き Shader 17本、Decal Graph、SSAO、変更した HLSL 28本、`OmniShaderCatalog.asset`（Resources）です。
- 作っているのは開発専用の `OmniStandardUrpShaderManufacturer` です。中で呼ぶ変換器（`OmniShaderGenerator`、`OmniShaderPatcher`、`HlslRadialDepthRewrite`）は製品の `Assets/Omni/Core/Editor` にあります。同梱と変換の違いは、どこで実行するかと、検証済みかどうかだけです。
- fork は版が固まっていません。凍結した 17.6.0 の HLSL（`Assets/Omni/Core/Radial/Hlsl`）と、利用者の環境の `Packages/.../ShaderLibrary` を混ぜて include しています。
- 版の検査が場所ごとに違います。
  - `OmniBuildShaderClosure` は、版が合わなくても警告して続けます。
  - `OmniSsaoResourceAdapter` は `6000.6.0f1`／`17.6.0` との完全一致を求めます。
- 目録が Resources にあるので、目録の Shader は全部 Player に入ります（`CurrentWork.md` の SHADER-PREP-001）。
- 系統ごとの版:
  - URP、Shader Graph、VFX Graph はいずれも 17.6.0 で、エディタに固定されます。
  - TMP の Shader は、ugui 2.6.0 が配る `TMP Essential Resources.unitypackage` を利用者が Assets へ取り込んだ写しです。取り込んだ時点で版が止まります。
- 追跡済みの資産に、カタログの Shader を参照するものが 159 件あります。
  - `Assets/Scenes` 87、`Assets/Developer/Verification/Core` 29、`Assets/Developer` 25、`Assets/Omni/Demos` 17
  - `Assets/Settings/UniversalRenderPipelineGlobalSettings.asset` 1（SSAO）
- 比較の根拠となる Scene:
  - 手書き Shader: `Fixtures/Shaders/StandardModules`
  - URP 同梱の Graph 5本: `Fixtures/Shaders/Graphs`（近い群のみ）
  - VFX の出力: `Fixtures/Vfx/Modules`
  - TMP にはありません。

## 決定（2026-10-04）

1. 同梱するのは、変換器、系統ごとの版つき変換規約、変換保証表です。変換済みの Shader は同梱しません。
2. 指紋が合わなくても、アンカーと契約検査が全部通るものは、警告を出して使わせます。
3. 生成は、対数レンダリングへの切替時だけです。インポート時や起動時に先に作りません。
4. デモの資産は標準状態で保存します。開いた直後は「対数への切替が必要」と案内し、自動では切り替えません。
5. `Assets/Developer` の Scene と Material、`Assets/Developer/Verification/Core` の比較列も、既定は標準状態（元の Material）で保存します。
6. （2026-10-18 に「追跡済み資産の Radial 生成物への参照は 0 件」から置き換え）追跡済み資産が Radial の生成物を参照してよいのは、参照先の GUID が、別の clone でも同じになるときだけです。Shader は元の Shader の GUID から計算した GUID（2026-12-26 から。`OmniGeneratedShaderGuid`）、Material とベイクの記録は追跡された GUID 台帳（`ProjectSettings/Omni/Generated.manifest.json`）に載っている GUID です。
   - 対数へ切り替えて書き換わった `.mat` と `.unity` は、コミットしてかまいません。台帳も同じコミットに含めます。
   - Shader は計算で、Material は台帳で（`OmniGuidManifest.PinGuidIfKnown`）、別の clone でも再生成した物に同じ GUID が与えられ、参照は切れません。生成した Shader 自体は追跡しません。
   - どちらでもない生成物への参照と、解決できない参照は、`GeneratedShaderReferenceTests` が止めます。
   - 比較 Scene の URP 列は、引き続き常に元の Material です（下の「不変条件」）。
7. 利用者向けに「変換しない Material」や「写像しない Renderer」を指定する手段は作りません。標準と Radial の比較は、検証 Scene の中でできればよいとします。
8. 比較 Scene で上部の全体切替が押されたら、理由を出して止め、比較スコープを使うよう案内します。
9. URP GlobalSettings の SSAO:
   - URP 原本の状態でコミットします。
   - 対数への切替時に生成して接続し、標準へ戻すときに外します（今の「標準へ戻しても外さない」を改めます）。
   - 自己修復を入れます。
10. カタログ入りの Omni は未配布です。そのため、カタログ時代の生成物の移行処理は作りません。ただし、出力先の規則を変えた（2026-10-18。Packages 由来の Shader は `Assets/Radial/User/<パッケージ名>` から `Assets/Radial/Packages/<パッケージ名>` へ）ときの旧配置の移行は、既に変換した環境の参照を保つために作りました（`OmniRadialOutputMigration`）。
11. 保証表に載せる範囲:
    - URP の手書き Shader 17本、Decal Graph、SSAO
    - URP 同梱の Graph 5本
    - TMP の原本の Shader
    - VFX の出力
12. URP、VFX、TMP は、別々のライフサイクルを持つ系統として扱います。Omni を更新しても、過去の版向けの変換規約を残します。
13. 対応する Unity エディタは、Unity 公式のサポート期間（LTS と短期の版）に合わせます。期間が切れた版の URP と VFX の規約は引退させます。正確な期間は、文書にする前に公式の情報で確かめます。
14. TMP の規約は、その TMP を配った ugui の版が、サポート中のどのエディタにも入っていなければ引退させます。
15. 規約の範囲より新しい版に出会ったら、一番新しい規約で試します。アンカーと契約検査が全部通れば、警告を出して使わせます。

## 設計

### 変換規約（系統と版）

- 規約は系統ごとに分けます。系統は URP の ShaderLab、URP の Shader Graph、VFX、TMP の4つです。
- 規約には版を付けます。例: `Urp.17_6`、`Vfx.17_6`、`Tmp.Ugui2_6`。
- 各規約は、扱える元の範囲（指紋の集合とパッケージの版の範囲）、アンカー、出力の形式の版を宣言します。
- 公開した規約は凍結し、書き換えません。
  - 不具合を直すときは、改訂した規約を足します。
  - その系統の保証は、検証し直すまで「検査のみ合格」に下がります。
- 古い版にしか無い API や、新しい版にしか無い API（VFX と Shader Graph の internal）は、asmdef の Version Defines か反射の境界の中に閉じ込めます。どのサポート中のエディタでもコンパイルが通るようにするためです。

### 変換保証表

- 1行の鍵は（元の指紋、規約の版、Omni 側の約束の版）の組です。
  - 元の指紋は、include の閉包を含めて取ります。
  - Omni 側の約束の版には、`Assets/Omni/Core/Runtime/Sharders` の HLSL を含めます。
- 各行の値は、期待する出力の指紋、検証した Unity とパッケージの版、検証の Run ID です。
- 指紋は改行などを正規化してから取ります。
- 再生成しても同じ GUID を保つのは `ProjectSettings/Omni/Generated.manifest.json`（追跡する）の役目です。生成物のパスをキーに GUID を記録し、生成の前に `.meta` を書いて GUID を固定します。出力先の規則を変えたときは、旧パスの記録を新パスへ付け替えます（`OmniRadialOutputMigration`）。
- 系統ごとに、指紋を取る対象を決めます。
  - VFX はパッチを当てる方式で、生成したファイルを残しません。指紋の対象は、VFX パッケージの Shader の雛形と、patcher の schema です。利用者の個々の Graph ではありません。
  - 利用者が書き換えた TMP の Shader は、利用者の自作 Shader と同じ扱いです。保証は無く、警告も出しません。

### 判定

| 条件 | 判定 | 表示 |
|---|---|---|
| 元と出力の指紋が保証表と一致する（変換が再現する。見た目の正しさの保証ではない） | 保証済み | なし |
| 指紋は合わないが、版の範囲に合う規約がある。または範囲より新しい版を一番新しい規約で変換した。そのうえでアンカーと契約検査が全部通る | 検査のみ合格 | 警告（Manager 上部、Console、ビルドログ）。Unity と各パッケージの版、使った規約、指紋が違うファイルを示す |
| アンカーが合わない、契約検査に落ちる、引退した規約しか合わない | 変換不能 | 診断表示（今と同じ Fail Closed）。引退した TMP では、TMP Essential Resources の取り込み直しを案内する |

保証表に載っていない Shader（利用者の自作 Shader と Graph）には、今と同じく保証の段がありません。

### 生成とビルド

- 対数への切替時に、必要な物だけを `Assets/Radial`（追跡しない）へ生成します。
- Player ビルドの前に、生成物が揃っていても作り直しを頼みます（ドメインに1回）。clean clone や CI では `Assets/Radial` が空で、揃っていても古い変換器の出力かもしれないからです。判定は生成の門の中でだけ付きます。
- `OmniShaderCatalog` の Resources での同梱をやめます。Player へは使う物だけを入れます。`OmniBuildShaderClosure` の目録への依存と、Runtime の `OmniShaderCatalog` の役割を見直します。
- 開発専用の製造器は、保証表を更新する道具に変えます。新しい版で変換し、比較 Scene で検証し、合格したら指紋と Run ID を保証表へ追記します。
- 同梱を受け入れる検査（`OmniDistributionPackageBuilder`）からは、`Assets/Omni/Core/Radial` の Shader と HLSL を外します。

### 追跡済み資産の規則

- 追跡済みの資産（Scene、Prefab、Material、ScriptableObject、Settings）が Radial の生成物を参照してよいのは、その GUID が、計算した GUID（Shader）か、追跡された GUID 台帳に載っている GUID（Material とベイクの記録）のときだけです（決定 6）。
  - 検査は `GeneratedShaderReferenceTests` が全資産を走査して行います。どちらでもない参照は、どの clone でも解決できないので止めます。
- デモの 4 Scene は RadialCamera を有効にして標準状態のまま保存します。Material が標準の間は対象が非表示になるので、開いた直後の案内で切替を促します。

### URP GlobalSettings の SSAO

- コミットするときは URP 原本の SSAO を指します。
- 対数への切替時に、SSAO も他と同じく生成し、接続します。標準へ戻すときに URP 原本へ戻します。
- 自己修復: エディタの起動時と切替の前に、SSAO が存在しない生成物を指していないかを確かめます。指していれば URP 原本へ戻し、理由を Console に出します。Material の台帳の自動整理（`ReconcileLedger`）と同じ考え方です。
- 他者が URP 標準以外の値にしている場合は、上書きせずに警告します（今の規則を維持します）。
- Camera MotionVectors の `RadialCameraMotionVectors.shader` は、Omni が自分で書いた Shader で、追跡したまま残します。この規則の対象外です。

### 比較 Scene（列の印と比較スコープ）

- 列の印 `RadialComparisonColumn`:
  - `TerminalShadowIsolationRoute` から、列の種類だけを取り出して汎用にしたものです。
  - 列の種類は `Urp`、`RadialIdentity`、`RadialLog`、`RadialLogBrg` の4つです。Terminal 固有の項目は Terminal 側の別の Component に残します。
  - 撮影と採点は、名前ではなくこの印で列を探します。
- 保存する状態:
  - 全ての列が元の Material を参照します。
  - Module の `_Omni.mat` は削除し、`_Source.mat` へまとめます。
  - 恒等の列には `RadialIdentityWarp` を付けます。
- 比較スコープ `RadialComparisonScope`（Editor、`IDisposable`）:
  - Radial の列の Renderer だけを、利用者と同じ変換器で作った Radial 版へ一時的に差し替えます。
  - Radial 版の Material は `Assets/Radial/Verification/<元GUID>.mat` に作ります。Scene BRG の sidecar に GUID が要るので、追跡しない生成資産にします。元の `.mat` は書き換えません。
  - 比較の Camera に、保存しない RadialCamera を付けます。
  - 撮影中は Shader を同期でコンパイルします。
  - Dispose で全てを元に戻します。
  - URP の列には触れません。
- 保証表を更新するときは、各比較 Scene をこのスコープで撮影し、GPU で採点します。対象の画素があることを確かめ、背景だけの一致は合格にしません。

## 不変条件と Guardrail

- 追跡済みの資産は、GUID 台帳に載っていない Radial の生成物を参照しません。
- URP の列は、常に URP 原本で描きます。全体切替で、比較 Scene の URP 列を Radial にしてはいけません。
- 部分変換をしません。アンカーが合わない物は、成功に混ぜずに止めます。
- 保証表の「保証済み」は、利用者と同じ変換器が出した出力にだけ付けます。開発専用の別の経路で作った物には付けません。
- 比較スコープの前後で、Scene が未保存の状態にならないこと、元の `.mat` のバイト列が変わらないことを守ります。

## 現行の仕様と検証手順

現行の変換・版管理の手順は [Radial Shader Generator](../../RadialGenerator.md#変換保証)、保証表の更新と検証は [Verification](../../Verification.md#通常のgate) を参照します。

## 未確定

- 初回の切替にかかる生成時間は測っていません。
- Omni 側の HLSL を変えるたびに、残している全ての版で検証し直す必要があります。その費用は見積もっていません。Unity Editor は同時に1つまでなので、検証は直列で行います。
- エディタのパッチで URP のパッチ番号が上がるかは、6.6 では確かめていません。
- URP 由来の改変コードを配布しなくなることでライセンスの扱いが簡単になる、というのは推測です。法的な判断ではありません。

## 解消する見込みの既存課題（`CurrentWork.md`）

- SHADER-PREP-001: 目録経由で Player に必ず入る Shader の分です。TMP の Resources 経由の分は残ります。
- TERRAIN-IDENTITY-001 の「比較 Scene の列の意味」: 決定 6 と決定 8、比較スコープで答えが出ます。
