---
id: technical.shader-conversion
status: draft
description: "Omni がシェーダーを解析し、規則を選び、写像と深度と照明の処理を注入し、検査して生成物を作る流れと、変換保証の判定(保証済み・検査のみ合格・変換不能)、版ごとの変換器、生成物と GUID の管理。"
---
# シェーダーの解析・変換・注入

Omni は、URP のシェーダーを**利用者のプロジェクトの中で**対数描画用に変換します。このページは、変換の流れ、変換の対象、保証の判定、生成物と GUID の扱いを定義します。

操作の手順は [シェーダーの変換(ユーザーガイド)](../02_UserGuide/shader-conversion.md) を、自作シェーダーの書き方は [自作シェーダー](../04_DeveloperGuide/custom-shaders.md) を読んでください。

## 使っているシェーダーの変換を見る

まず **Lit → 照明** で、カメラだけを後退させてください。球とライトの間隔は固定です。「ただ縮めた場合」で球が暗くなったら、「照明に渡す位置」を押して生成コードを開きます。Omni に切り替えると、同じ点の光源距離が元に戻ります。自分の材質を調べるにはシェーダー名を入力し、下の「入力と生成結果」で Pass を選んでください。

<iframe class="omni-interactive" src="../../Shared/Interactive/shader-conversion/index.html?shader=Lit" title="使っているシェーダーの変換を見る" loading="lazy" height="830"></iframe>

[シェーダー索引を単独で開く](../../Shared/Interactive/shader-conversion/index.html?shader=Lit)

**実際の点光源配置を図に適用** を押すと、図の球・カメラ・点光源が撮影時の相対配置に戻ります。「Unity で撮った画面」で球と床の陰影を見てからカメラを動かし、図の減衰値を確かめてください。交差する面をカメラからも見たいときは[大きな三角形の実験](../../Shared/Interactive/long-triangle/index.html)、光源そのものを動かしたいときは[照明空間の実験](../../Shared/Interactive/lighting-space/index.html)を開けます。
## 要点

- 変換は、対数レンダリングへ切り替えるときと、対数を使う Player Build の前に行います。インポートのときや Editor の起動のときには先に作りません。
- 流れは「解析 → 規則の選択 → 書き換え・注入 → 検査 → 生成物」です。どこかで合わなければ、その元のシェーダーは変換しません(部分的に変換したものを成功に混ぜません)。
- 保証は**変換が再現すること**(入力が検証済みと同じなら、出力も検証済みと同じになること)です。見た目の正しさの保証ではありません。

## 記号

| 記号・名前 | 意味 |
| --- | --- |
| 元 | 変換の入力。元のシェーダー(`.shader`)、Shader Graph(`.shadergraph`)、VFX Graph(`.vfx`)と、それが読み込む include の全体 |
| 規約 | 変換の規則の版。系統ごとにあり、`Urp.17_7`(URP の ShaderLab)、`UrpGraph.17_7`(URP の Shader Graph)、`Vfx.17_7`(VFX Graph)、`Tmp.Ugui2_7`(TextMesh Pro)。公開した規約は書き換えず、直すときは新しい規約を足す |
| 指紋 | ファイルの中身の SHA-256。改行と BOM をそろえてから計算する |
| 約束の版 | Omni 側の HLSL(`Assets/Omni/Core/Runtime/Sharders` の下)の版。変わると保証表の行が合わなくなる |
| 保証表 | `Assets/Omni/Core/Converter/Guarantees/OmniConversionGuarantees.json`。検証済みの(元の指紋、規約、約束の版)と、期待する出力の指紋の組 |

## 定義

### 変換の流れ

![.shader、.shadergraph、.vfx から 1〜5 の段を通り、6 で指紋を照合して ✓、!、✕ の 3 つの判定に分かれる図。2 と 4 から ✕ と、黄色と黒の斜線に赤い × の印へ点線がある。](../../Shared/Diagrams/shader-conversion-pipeline.svg)

| 段 | すること | 合わないとき |
| --- | --- | --- |
| 1 解析 | 元を ShaderLab か Shader Graph に分け、SubShader、Pass、頂点・fragment の入口、include、Property を構文の境界で調べる | 変換しない |
| 2 規則の選択 | 入っているパッケージの版で規約を選ぶ。例: `Urp.17_7` は URP 17.7.0 以上 17.8.0 未満 | 引退した規約しか合わない、または規約が無いときは変換不能 |
| 3 書き換え・注入 | 頂点の写像、画素ごとの深度、物理の照明データ、選択用の Pass を入れる(下の「書き換える内容」) | 置き換える目印(アンカー)が見つからなければ変換不能 |
| 4 検査 | 生成物が必要な Pass、Property、タグ、深度と照明の約束を持つかを調べる | 変換不能 |
| 5 生成物 | `Assets/Radial` の下へ書く。GUID は元の Asset の GUID から計算する(下の「生成物と GUID」) | — |
| 6 照合 | 元と出力の指紋、約束の版を保証表の行と比べて判定を付ける | — |

変換不能の Material は、似たシェーダーへ推測で置き換えません。黄色と黒の斜線に赤い × の**診断表示**にして、どの Material がなぜ変換できないかを Omni Manager に出します([Fail Closed の方針](fail-closed.md))。

### 変換の対象

| 種類 | 扱い | 主な限界 |
| --- | --- | --- |
| URP の標準シェーダー(手書きの 17 本。Terrain Lit を含む) | Unity と URP の版の組ごとに、変換済みのシェーダーを同梱する(下の「版ごとの変換器」) | — |
| Shader Graph の Lit・Unlit・Six-Way・Terrain Lit | 一般の注入。生成する写しの Graph の中で、視線のノードを論理の視線へ差し替える | 接空間の View Direction、View Vector、Parallax 系、Sub Graph の中の視線は差し替えられず、警告を出す([Shader Graph](../04_DeveloperGuide/shader-graph.md)) |
| Shader Graph の Fullscreen と Decal | 専用の経路 | Fullscreen は頂点を変換しない。Scene Depth を物理の深度へ戻す |
| 旧形式(Master Node)の Graph | 注入しない | 理由と直し方(保存し直し)を出して止まる |
| Canvas・UI・2D の Sprite の SubTarget、URP 以外の Target だけの Graph | 変換しない | 理由を出して止まる |
| VFX Graph | 対数用の写しを作り、描画の出力ごとに Custom HLSL ブロックを足す | 並べ替えなどの compute は対象外([VFX Graph](../02_UserGuide/vfx-graph.md)) |
| TextMesh Pro | TMP の Shader Graph(TMP_SDF-URP Lit／Unlit)を変換する。既定の 3D の文字は変換せず、同じ計算を持つ同梱の Shader(`Omni/Radial/TextMeshPro/Distance Field`)の写しへ替える | ほかの ShaderLab の TMP のシェーダーは変換しない |
| 色を書かない固定機能のシェーダー(Stencil だけを書くものなど) | 各 Pass の末尾にプログラムを足して変換する | 色を計算する固定機能(`SetTexture` など)は理由を出して拒否する |
| URP の 2D のシェーダー | 変換しない(対象外) | — |
| 変換できないシェーダー | 登録表 [OmniRadialShaderSubstitutes](../APIReference/CSharp/Editor/conversion/omni-radial-shader-substitutes.md) で代わりの URP シェーダーを指定できる | 代わりのシェーダーは元の全 Property を同じ名前と型で持つ必要がある |
| 自作のシェーダーと Graph | 変換保証の対象外。代わりに機械判定を出す(下の「自作シェーダーの機械判定」) | — |

開いているシーンを切り替えると、Omni は MonoBehaviour のシリアライズされた参照も調べます。Fullscreen Shader Graph に埋め込まれたマテリアルをその参照が使っていれば、対数描画用のマテリアルに差し替え、標準レンダリングへ戻すと元の参照を復元します。

### 書き換える内容

| 対象 | 内容 |
| --- | --- |
| 頂点 | Object 空間からカメラ相対の写像後のクリップ空間へ移す処理を、URP の頂点の入口へつなぐ(`RadialVertexHooks.hlsl`) |
| 深度 | Forward・DepthOnly・DepthNormals と選択・Picking の Pass で、画素ごとに求めた深度を `SV_Depth` に書く。深度を書くすべての Pass が同じ深度を書く([深度バッファと深度の精度](depth.md)) |
| 照明 | 照明に使う位置と法線を、写像前の物理の値にする。物理の照明データを注入できない Lit の経路は変換しない |
| 影と Meta | ShadowCaster と Meta の Pass は写像せず、物理の空間のまま描く([シャドウの処理](shadows.md)) |
| 面の模様 | UV など面の上で変わる値を、物理の透視補間へ戻す |
| 選択 | `ScenePickingPass` と `SceneSelectionPass` を足す([Picking と選択](picking.md)) |
| 長い三角形 | Lit・SimpleLit・BakedLit・Unlit は、交点方式の SubShader を先頭に、奥行き対数補間の SubShader を後に持つ。交点方式は DXC と barycentrics が要り、使えない環境(WebGPU など)では Unity が後の SubShader を選ぶ([頂点変換と大きな三角形](vertex-transform.md)) |

変換は、元の Pass(番号と名前)、Property、描画の状態、RenderQueue、keyword の集合を保ちます。keyword の集合は、Pass と stage ごとに元と同じです。Omni が足すのは、契約の Property、`OmniRadial` のタグ、選択用の Pass だけです。

## 実装の式

### 判定

判定は、生成器を通した変換にだけ付きます。対象は URP の標準シェーダー、Decal Graph、SSAO、URP 同梱の Graph、TMP の元の Graph、VFX の出力です。

| 判定 | 条件 | 表示 | 描画とビルド |
| --- | --- | --- | --- |
| 保証済み | 元と出力の指紋、約束の版が保証表の行と一致する | なし | 続ける |
| 検査のみ合格 | アンカーと契約の検査はすべて通ったが、指紋が保証表と違う(Unity やパッケージの版が違う、ファイルが書き換えられている、規約の範囲より新しい版、保証表を読めない、など) | Omni Manager の上部の警告、Console の `[OmniConversion]`、ビルドログ。違うファイルを示す | 続ける。描画を目で確かめる |
| 変換不能 | アンカーが合わない、契約の検査に落ちた、引退した規約しか合わない | Omni Manager の上部のエラー、Console のエラー | 切替では診断表示。対数を使う Player Build は止まる |

- 規約の範囲より新しい版のパッケージに出会ったときは、いちばん新しい規約で試します。アンカーと検査が全部通れば「検査のみ合格」です。
- 保証表が壊れているときは、表全体を使わず、保証済みを 1 つも出しません。
- 変換不能の元には、前に作った古い生成物も使いません。
- 保証表は、このページを書いた時点で Unity 6000.7.1f1 と組み込みの URP の設定(`com.unity.render-pipelines.universal-config`)の 1 環境分だけです。一致する変換器が無いパッチ版では、判定の前に切り替えが止まります。一致する変換器があっても、中身の違う行は「検査のみ合格」になります。

### 版ごとの変換器(URP プロファイル)

Unity の完全な版と URP の版の組ごとに、検証した変換器と変換済みの URP シェーダーを 1 組にしたものを、**URP プロファイル**と呼びます。同梱する組は、パッケージの `VersionedUrp~/Compatibility` の JSON に載っています(このページを書いた時点では `6000.7.1f1-URP17.7.0` の 1 組)。

Omni Manager の描画切替では、検出した Unity とプロジェクトの URP を使い、検証済みの適合候補を一意に選びます。初回と環境・候補が変わったときは、変換器の準備と描画の変更内容を確認します。

「シェーダー」タブの「判定の詳細」にある「開発者向け：Omni の変換器を手動で選ぶ」では、詳細な候補を確認して手動で有効にできます。候補は次の順に並びます。

| 順 | 表示 | 意味 |
| --- | --- | --- |
| 1 | 完全一致・描画確認済み | Unity の版、依存の版と内容が一致し、この環境で描画を確かめた記録がある |
| 2 | この環境で描画確認済み | この環境で描画を確かめた記録がある |
| 3 | 依存の内容が一致・描画未検証 | 依存のパッケージの内容は一致するが、描画を確かめていない |
| 4 | 互換性の根拠あり | 違いについての根拠の記録がある |
| 5 | バージョンの近さから提案 | 版が近い |
| 6 | 詳細候補・試用向け | 系列が違う |
| — | 利用不可 | 選べない(理由を表示する) |

- 自動で選ぶのは、手で選んだ記録が無く、「完全一致・描画確認済み」の候補がちょうど 1 つのときだけです。0 個や 2 個以上なら、自動では選びません。
- 手動で有効にするときは「選択したプロファイルを有効化」を押します。描画を確かめていない候補では、確認を 1 回出します。
- 「前のプロファイルに戻す」で、変換器とシェーダーを前の状態へ戻せます。Material の参照は、描画方式の切替で戻します。
- プロファイルを有効にすると、先に `Assets/Radial` へ変換したシェーダーは、控えを取ってから、プロファイルのシェーダーに入れ替わります。手で書き換えた写しも、同じように入れ替わります。
- 入れ替えで GUID が変わるシェーダーを Material などがまだ使っているときは、何も変えずに止まり、使っている物の名前を示します。標準レンダリングへ戻して保存してから、もう一度対数へ切り替えてください。

### 生成物と GUID

| 物 | 置き場所 | バージョン管理 |
| --- | --- | --- |
| 変換したシェーダーと Graph(Assets 由来) | `Assets/Radial/User/...` | 入れる |
| 変換したシェーダーと Graph(Packages 由来) | `Assets/Radial/Packages/<パッケージ名>/...` | 入れる |
| Scene BRG 用の Material とシェーダー | `Assets/Radial/BRG/...` | 入れる |
| Omni の Material の複製 | `Assets/Radial/ManagedBuiltInMaterials/...`、`Assets/Radial/DiagnosticMaterials/...` | 入れる |
| ベイクのデータ | `Assets/Radial/Bake/...` | 入れる |

- `Assets/Radial` は、`.meta` を含めて丸ごとバージョン管理に入れます。変換したシェーダーは作り直せますが、丸ごと入れておくと、別の PC で開いてすぐに同じ見た目になります。
- 変換したシェーダーと Graph、`Assets/Radial/Hlsl` の写しの GUID は、元の Asset の GUID と、写しの種類だけから計算します。元のパスは使わないので、元のファイルを移動しても変わりません。書き出す前に、その GUID で `.meta` を書きます。すでにある写しの GUID は変えません。
- 対数のまま保存した Material が使うシェーダーが無いときは、対数への切替と、ビルドの前の準備で、同じ計算から元のシェーダーを探して作り直します。
- Material の複製とベイクのデータの GUID も、元の Material と Scene の GUID から計算します。どの生成物にどの GUID を付けたかを書いた記録は、ありません。作り直しても、Scene の参照は切れません。
- 対数へ切り替えて書き換わった `.mat` と `.unity` は、そのままコミットできます。別の環境でも、同じ計算で同じ GUID の生成物を作るので、参照を解決できます。
- 生成した `.shader` は、切替の準備で今の規約の出力と比べ、違えば作り直します。自作の `.shadergraph` は、対数版が残っていれば作り直しません。同梱の対数版は、作り直さずに使います。
- 対数を使う Player Build の前の準備は、生成物がそろっていても、Editor のドメインにつき 1 回、確認と作り直しを頼み(同梱の対数版は、確かめてそのまま使います)、系統ごとの判定をビルドログに出します。変換不能があればビルドを止めます。ビルドスクリプトからは [OmniRadialBuildPreparation](../APIReference/CSharp/Editor/build/omni-radial-build-preparation.md) の `Prepare` を呼びます。
- 標準へ戻すときは、対数用シェーダーの GUID から元のシェーダーを計算で見つけ、Material のシェーダーの欄だけを戻します。Material ごとの記録は作らないので、Git で元へ戻しても食い違いません。Omni の複製に置き換えた Material も、記録を作りません。複製のファイル名にある元の GUID から、元の Material を見つけます。

### 自作シェーダーの機械判定

利用者が編集できる自作のシェーダーと Graph には、変換保証の代わりに機械判定が付き、Omni Manager の「シェーダー」タブに状態のアイコンが出ます。

| 種類 | 調べること |
| --- | --- |
| ShaderLab | 対応する Render Pipeline のタグ、Pass ごとの注入の診断、写像を通らない投影(`UnityObjectToClipPos` など)の検出、生成、生成物と変換結果の一致、全 Pass のコンパイル |
| Shader Graph | 形の検査、注入、視線の使い方の警告、コンパイル、Custom Function の HLSL がカメラの位置を直接読むことの警告 |

判定に通らない自作シェーダーは、AI に変換を頼む手順があります([AI でシェーダーを変換する](../04_DeveloperGuide/ai-shader-conversion.md))。

### 間接描画の草

Shading Rate サンプルの草は、バッファから組み立てたワールド位置を投影します。変換器が原文全体を照合できる 2 種類のシェーダーで、透視補間に使う W を補正します。画面位置と W の違いが丸め誤差の範囲に収まるときは、通常の投影の X、Y、W を使い、対数投影の深度を保ちます。透明な部分を除いた後、補間した物理位置から画素の深度を求めます。

この処理は、同じ名前のバッファを使う別のシェーダーには自動で適用されません。明示的な深度出力により、GPU の早期深度テストが制限されることがあります。

## 限界

- 手書きの Pass の深度の書き換えは、普通の URP の書き方だけを対象にします。頂点で位置をずらしてから投影する、ワールド位置から投影する、テッセレーションやジオメトリシェーダーを使う、などの形は書き換えず、診断を出します。
- Shader Graph の任意の Custom Interpolator は、意味を判定できないので、物理の補間へ戻す対象に入れません。
- 保証は見た目を保証しません。Shader Graph の視線の警告は、保証済みの Graph にも出ることがあります。
- 対数への最初の切替にかかる生成の時間は、条件をそろえて測った値がありません([性能の特性とベンチマーク](performance.md))。
- URP を更新して include、関数、Pass の目印が変わったときは、部分的に変換せず、変換不能にします。

## 根拠にしたソース

| 内容 | ファイル | 関数・定数 |
| --- | --- | --- |
| 変換の流れ、対象、深度と照明の書き換え、生成物の置き場所 | `DevelopmentDocs/RadialGenerator.md` | 「変換経路」「Shader Graph の変換できる範囲」「描画・深度・照明」 |
| 判定の種類と理由 | `Assets/Omni/Core/Converter/Guarantees/OmniConversionTypes.cs` | `OmniConversionVerdictKind`、`OmniVerdictReason` |
| 規約の id と範囲 | `Assets/Omni/Core/Converter/Guarantees/OmniConversionRules.cs` | `UrpRuleId`、`GraphRuleId`、`VfxRuleId`、`TmpRuleId` |
| 保証の意味の文 | `Assets/Omni/Core/Converter/Guarantees/OmniConversionReport.cs` | `GuaranteeMeaningText` |
| 保証表 | `Assets/Omni/Core/Converter/Guarantees/OmniConversionGuarantees.json` | — |
| URP プロファイルの順位と自動選択 | `Assets/Omni/Core/Editor/VersionedConversion/UrpProfileCompatibility.cs` | `Rank`、`SelectAutomatically`、`Reason` |
| 変換器の選び方(Editor の版と revision、依存の版と内容の一致) | `Assets/Omni/Core/Editor/VersionedConversion/VersionedConverterSelection.cs` | `TrySelect` |
| Pass ごとの変換の結果 | `Assets/Omni/Core/Editor/VersionedConversion/ShaderConversionContract.cs` | `ShaderPassOutcome` |
| シェーダーの写しの GUID の計算 | `Assets/Omni/Core/Converter/OmniGeneratedShaderGuid.cs` | `Compute` |
| 足りないシェーダーの作り直し | `Assets/Omni/Core/Converter/OmniMissingShaderCopies.cs` | `Restore` |
| Material の複製の GUID の計算 | `Assets/Omni/Core/Converter/OmniMaterialCopies.cs` | `ComputeGuid` |
| ベイクのデータの GUID の計算 | `Assets/Omni/Core/Editor/Manager/RadialBaker.cs` | `ComputeBakeGuid` |
| 代わりのシェーダーの登録 | `Assets/Omni/Core/Converter/OmniRadialShaderSubstitutes.cs` | `TryGetSubstitute` |
| 保証の考え方 | `DevelopmentDocs/Plans/0.1.0/ShaderConversionGuarantee.md` | 「決定」「設計」 |
| 画面の言葉 | `Assets/Omni/Core/Localization~/ja.po` | 「開発者向け：Omni の変換器を手動で選ぶ」「選択したプロファイルを有効化」など |

## 関連

- [シェーダーの変換(ユーザーガイド)](../02_UserGuide/shader-conversion.md): 切替の操作
- [Omni Manager のシェーダー タブ](../02_UserGuide/omni-manager-shaders.md): 判定と警告の見方
- [シェーダーの注入(開発者ガイド)](../04_DeveloperGuide/shader-injection.md): 注入の入口
- [include ファイル](../APIReference/HLSL/includes.md): 公開の include
- [Fail Closed の方針](fail-closed.md): 変換不能のときの止まり方
