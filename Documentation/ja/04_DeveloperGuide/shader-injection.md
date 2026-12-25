---
id: developer.shader-injection
status: draft
description: "Omni の変換・注入の仕組みのうち、利用者が使える入口。代わりのシェーダーの登録、確認済みの記録、変換を拒否する文、生成物の置き場と GUID の管理。"
---
# シェーダーの変換・注入の仕組みを使う

Omni は、対数描画へ切り替えるときに、シェーダーと Shader Graph の**写し**を生成します。このページは、その仕組みのうち、利用者が使える入口だけを書きます。変換器の中身は書きません。

利用者が触れる入口は 4 つです。

| 入口 | 目的 |
| --- | --- |
| `OmniRadialShaderSubstitutes`(Create メニュー) | 変換できないシェーダーの代わりを登録する |
| `OmniCustomShaderConversionConfirmations`(Create メニュー) | 自作シェーダーの確認済みと、検出の承認を残す |
| `OmniRadialGraphWarningAcknowledgements`(Create メニュー) | Shader Graph の視線の警告を、確認済みにする |
| 変換を拒否する文と、Pass 単位の診断 | 変換が通らない原因を知る |

仕様の一覧は [Shader Injection API](../APIReference/ShaderInjection/index.md) にあります。

## 検査と生成のどこで変換が止まるか

失敗した Shader を取り上げ、入力の解析、Pass の処理、生成後の検査を順にたどります。代替シェーダーを登録する前に、どの段階の診断かを確かめます。

![検査と生成のどこで変換が止まるか](../../Shared/Diagrams/shader-conversion-pipeline.svg)

## 元と生成物の関係

- 元のシェーダー、Shader Graph、Material、Scene の参照が、**正本**です。
- 生成されたシェーダー、複製した Pass ファイル、生成 Material は**派生物**です。派生物だけを直接直さず、元を直して再生成します。
- 写しは元を書き換えません。標準レンダリングへ戻すと、元のシェーダーへ戻ります。
- 生成物を手で編集すると、出力の指紋が合わなくなり、Omni は上書きを止めます。
- 再生成のあとも、GUID、Scene と Prefab の参照、Material の RenderQueue、Keywords、Pass、Properties は保たれます。保てない変換は成功として扱われません。

### 生成物の置き場

| 内容 | 場所 |
| --- | --- |
| 自作のシェーダー・Shader Graph の写し | `Assets/Radial/User/`(元の `Assets/` か `Packages/` を外した相対パス) |
| Packages 由来の Shader Graph の写し | `Assets/Radial/Packages/<パッケージ名>/` |
| 複製した URP の Pass ファイル | `Assets/Radial/Hlsl/`(元の論理パスを保つ) |
| GUID の台帳 | `ProjectSettings/Omni/Generated.manifest.json` |

変換した Shader と、`Assets/Radial/Hlsl` の写しの GUID は、元の Asset の GUID と、写しの種類だけから計算します。書き出す前に、その GUID で `.meta` を書くので、対数の状態で保存した Material をコミットしても、別のクローンで参照が切れません。足りない Shader は、対数へ切り替えるときと、ビルドの前に、作り直します。

台帳は、生成した Material とベイクの記録の GUID を、パスごとに記録します。**生成した Material を参照する Scene があるときは、`Generated.manifest.json` をバージョン管理へ含めてください。**

`Assets/Radial/` の中身そのものは、再生成できるので、バージョン管理に含めないのが標準です。

## 代わりのシェーダーを登録する(`OmniRadialShaderSubstitutes`)

変換できないシェーダー(色を書く固定機能、Built-in 形式など)の代わりに、同じ見た目の URP HLSL シェーダーを登録します。

1. 代わりのシェーダーを作る。条件は 3 つです。
   - 元のシェーダーの全 Property を、**同じ名前・同じ型**で宣言する(Float と Range は同種として扱う)。
   - 名前を `Hidden/` で始めない。
   - 通常の URP の検証を通る。
2. `Create > Omni > Radial Shader Substitutes` で資産を作り、Entries に元(`source`)と代わり(`substitute`)の組を足す。
3. 対数へ切り替える。Material を切り替えるときだけ、代わりのシェーダーから Radial 版を生成します。元のシェーダーとそのファイルは変わりません。

次の場合は、理由を出して変換しません。

- 表どうしが食い違う(同じ元に、別の代わりが登録されている)。
- 代わりが空、または元そのもの。
- 代わりの名前が `Hidden/` で始まる。
- Property が足りない、または型が違う。

登録が効くのは、`Assets/` か `Packages/` にある自作のシェーダーだけです。Unity 内蔵のシェーダーを使う Material には効きません(内蔵の対応表だけが調べられます)。その場合は、Material 側のシェーダーを、URP HLSL で書いたものへ置き換えます。

## 確認済みの記録

### 自作シェーダー(`OmniCustomShaderConversionConfirmations`)

Omni Manager の Shaders タブで、機械判定に合格した自作シェーダーを「確認済みにする」と、元と生成物の指紋が、この資産に記録されます。Git で共有でき、Undo できます。既定の場所は `Assets/Settings/Omni/OmniCustomShaderConversionConfirmations.asset` です。

- 元、そのシェーダーが届く include、または生成物が変わると、指紋が合わなくなり、「確認済み」から「変換済み・未確認」へ戻ります。
- 「誤検出として承認」は、機械判定の検出 1 件を、検出箇所の指紋で承認します。同じコードにだけ効き、コードが変わると検出が戻ります。
- 確認は、利用者の宣言です。見た目の正しさの証明ではありません。

### Shader Graph の視線の警告(`OmniRadialGraphWarningAcknowledgements`)

直した、または結果で問題ないと確かめた Graph の視線の警告を止める記録です。既定の場所は `Assets/Settings/Omni/OmniRadialGraphWarningAcknowledgements.asset` です。Graph の内容の指紋(改行を LF にそろえた SHA-256)を残し、Graph を編集すると警告が戻ります。解除は、Shaders タブの「確認済みを解除」か、資産の Inspector から行います。

## 変換を拒否する文

変換できないシェーダーは、変換されず、切替のときは診断 Material(診断の表示)になります。主な文は次のとおりです。文は英語の原文で、Editor が日本語のときは、訳のあるものは日本語で出ます。

| 拒否文(要約) | 意味と対処 |
| --- | --- |
| `Built-in Render Pipeline Shader cannot be converted by Omni` | CGPROGRAM や Surface Shader など Built-in 形式。Shader Graph か代わりのシェーダーへ |
| `non-URP render pipeline Shader cannot be converted by Omni` | `RenderPipeline` タグが URP 以外。URP のシェーダーへ |
| `Fixed-function Shader cannot be converted by Omni` | 固定機能の条件を満たさない。理由が続く |
| `Custom inline URP Lit Shader cannot prove Omni physical lighting and depth contracts` | 照明を自分で計算する Pass がある。Pass、関数、ファイルの名前が続く。URP の Pass ファイルを `.shader` で直接 include する形か、Shader Graph の Lit へ |
| `URP Forward pass cannot be converted because its Radial sidecar is unsupported` | URP の Pass ファイルの形が想定と違う。URP の版を確認する |
| `TextMesh Pro ShaderLab shaders … cannot be converted` | TMP_SDF-URP の Lit / Unlit の Graph を使うか、代わりのシェーダーを登録する |
| `Omni does not convert Hidden/ Shaders` | 名前を `Hidden/` 以外へ |

そのほかの拒否文と、Pass 単位の診断は、[Shader Injection API](../APIReference/ShaderInjection/index.md) にまとめています。

Console で探すには、行頭が `[OmniShaderGen]` の行が主な出力先です。`[RadialConverter]` は、Shader Graph の変換の失敗と視線の警告などに付きます。

## 名前の約束

Omni の公開の識別子は、次の形に統一されています。自作のシェーダーで、この形の名前を別の目的で使わないでください。

- グローバル / インスタンス別のプロパティ: `_RadialGlobal_*`
- 関数・型・タグ: `OmniRadial*`
- プリプロセッサのマクロ: `OMNI_RADIAL_*`

古い名前の別名(alias)は足されません。

## 根拠にしたソース

| 内容 | ファイル | 関数・定数 |
| --- | --- | --- |
| 変換の経路、生成物の管理、代わりのシェーダー | `DevelopmentDocs/RadialGenerator.md` | 「生成物の管理」「変換経路」 |
| 代わりのシェーダーの登録 | `Assets/Omni/Core/Converter/OmniRadialShaderSubstitutes.cs` | `TryGetSubstitute`、`Select`、`TryMatchProperties` |
| 確認済みの記録 | `Assets/Omni/Core/Converter/OmniCustomShaderConversionConfirmations.cs` | `Confirm`、`Evaluate`、`ApproveSilentHit`、`DefaultAssetPath` |
| 視線の警告の記録 | `Assets/Omni/Core/Converter/OmniRadialGraphWarningAcknowledgements.cs` | `DefaultAssetPath` |
| GUID の台帳 | `Assets/Omni/Core/Converter/OmniGuidManifest.cs` | `ProjectSettings/Omni/Generated.manifest.json` |
| 拒否文と診断 | `Assets/Omni/Core/Documentation/CustomShaderGuide.md` | 「変換を拒否する文」「Pass単位の診断」 |

## 関連

- [独自のシェーダーを対応させる](custom-shaders.md)
- [Shader Graph と連携する](shader-graph.md)
- [ほかのアセットと連携する](third-party-assets.md)
- [AI にシェーダーの変換を依頼する](ai-shader-conversion.md)
- [Shader Injection API](../APIReference/ShaderInjection/index.md)
- [OmniRadialShaderSubstitutes(API リファレンス)](../APIReference/CSharp/Editor/conversion/omni-radial-shader-substitutes.md)
