---
id: api.shader-injection
status: draft
description: "Omni の変換器が解釈する指示(変換を拒否する文、Pass 単位の診断、フックを無効にする define など)と、登録用の資産の仕様。"
---
# Shader Injection API

シェーダーの変換・注入に関わる、利用者が触れる仕様の一覧です。使い方は[シェーダーの変換・注入の仕組みを使う](../../04_DeveloperGuide/shader-injection.md)を、規則は[独自のシェーダーを対応させる](../../04_DeveloperGuide/custom-shaders.md)を見てください。

## 元の資産と生成物を対応付ける

登録資産のフィールドを調べる前に、どちらが再生成される側かを確認します。作者が編集するのは元の Shader や Graph です。

![元の資産と生成物を対応付ける](../../../Shared/Diagrams/shader-conversion-before-after.svg)

## 登録用の資産

Create メニューから作る資産です。型の詳しい項目は、生成された API リファレンスにあります。

| 資産 | Create メニュー | 役目 | 既定の場所 | 型のページ |
| --- | --- | --- | --- | --- |
| `OmniRadialShaderSubstitutes` | `Omni/Radial Shader Substitutes` | 変換できないシェーダーの代わりを登録する | 作った場所 | [型のページ](../CSharp/Editor/conversion/omni-radial-shader-substitutes.md) |
| `OmniCustomShaderConversionConfirmations` | `Omni/Custom Shader Conversion Confirmations` | 自作シェーダーの確認済みと、検出の承認を残す | `Assets/Settings/Omni/` | [型のページ](../CSharp/Editor/conversion/omni-custom-shader-conversion-confirmations.md) |
| `OmniRadialGraphWarningAcknowledgements` | `Omni/Radial Graph Warning Acknowledgements` | Shader Graph の視線の警告を確認済みにする | `Assets/Settings/Omni/` | [型のページ](../CSharp/Editor/conversion/omni-radial-graph-warning-acknowledgements.md) |

### `OmniRadialShaderSubstitutes` の条件

| 条件 | 満たさないときの結果 |
| --- | --- |
| 元(`source`)に対して、代わり(`substitute`)が 1 つに決まる | 表どうしが食い違うと、理由を出して変換しない |
| 代わりが空でなく、元そのものでもない | 理由を出して変換しない |
| 代わりの名前が `Hidden/` で始まらない | 理由を出して変換しない |
| 元の全 Property を、代わりが同じ名前・同じ型で宣言している(Float と Range は同種) | 足りないものを理由に出して変換しない |
| 代わりが URP のシェーダーとして通常の検証を通る | 変換しない |

効く範囲は、`Assets/` か `Packages/` にある自作のシェーダーだけです。Unity 内蔵のシェーダーを使う Material には効きません。

## シェーダーのプリプロセッサ

| 名前 | 空間・役目 | 注意 |
| --- | --- | --- |
| `OMNI_RADIAL_MODE_SMOOTHLOG` | 写像する(値は 0.0) | `RadialWarp.hlsl` の関数の `mode` に渡す |
| `OMNI_RADIAL_MODE_IDENTITY` | 写像しない(値は -1.0) | Radial でない描画に Omni が配るセンチネル |
| `OMNI_RADIAL_HOOKS_DISABLED` | 定義された Pass では、頂点フック(URP の関数の差し替え)が有効にならない | `ShadowCaster`、`Meta`、Decal の Projector の Pass、Fullscreen の Graph では、Omni が自動で定義する。利用者が自分で定義する使い方は、文書化していない |
| `OMNI_RADIAL_EXPECT_ACTIVE` | このシェーダーは変換器が頂点フックを入れる、という印 | 定義されていて Core.hlsl が先に読まれていないと、`RadialVertexInject.hlsl` がエラーにする。変換器が入れるので、自分で書く必要はない |

名前の約束: グローバル / インスタンス別のプロパティは `_RadialGlobal_*`、関数・型・タグは `OmniRadial*`、マクロは `OMNI_RADIAL_*` です。

## 変換器が見る指示

変換器が頂点関数として数える名前は、`GetVertexPositionInputs`、`TransformObjectToHClip`、`TransformWorldToHClip` です。この 3 つを `#define` / `#undef` してはいけません。

| 指示 | 変換器の扱い |
| --- | --- |
| Shader 名が `Hidden/` で始まる | 変換しない |
| Shader 名が `Omni/Radial/` で始まる、または Omni 同梱のシェーダーと同じ | 生成物や同梱物として、対象外。同じ内部名で別の GUID を参照する Material は、切替で拒否される |
| `RenderPipeline` タグが URP | 変換の対象 |
| `RenderPipeline` タグが URP 以外 | 拒否する |
| `RenderPipeline` タグが無い | URP または core のパッケージのファイルに届く include があれば、URP として扱う。届かなければ拒否する |
| `LightMode` が `UniversalGBuffer`(手書きの ShaderLab) | `OmniRadialUnsupportedGBuffer` へ改名される(Deferred は対象外) |
| `LightMode` が `ShadowCaster`、`Meta` | 写像されず、そのまま残る |
| `Properties` に `_RadialGlobal_UseRadialTransform` がある | Radial の契約を自前で実装したシェーダーとして扱う。AI 変換の判定は出ない |

## 変換を拒否する文

変換されないシェーダーは、切替のときは診断 Material(診断の表示)になります。文は英語の原文で、日本語の Editor では訳のあるものだけが日本語で出ます。

| 拒否文(要約) | 意味と対処 |
| --- | --- |
| `Built-in Render Pipeline Shader cannot be converted by Omni` | CGPROGRAM や Surface Shader など。Shader Graph か、代わりのシェーダーへ |
| `non-URP render pipeline Shader cannot be converted by Omni` | `RenderPipeline` タグが URP 以外。タグが無いときは、URP にも core にも届かない HLSL |
| `Built-in Render Pipeline or non-source Shader is not supported by Omni conversion.` | アセットのパスが空、または `.shader` / `.shadergraph` でない(Unity 内蔵のシェーダーなど) |
| `Fixed-function Shader cannot be converted by Omni` | 固定機能の条件を満たさない。理由が続く(色を書く、`Offset`、`LightMode`、命令など) |
| `Custom inline URP Lit Shader cannot prove Omni physical lighting and depth contracts` | 照明を自分で計算する Pass がある。Pass、関数、ファイルの名前が続く。URP の Pass ファイルを `.shader` で直接 include する形か、Shader Graph の Lit へ |
| `URP Forward pass cannot be converted because its Radial sidecar is unsupported` | URP の Pass ファイルの形が想定と違う。URP の版を確認する |
| `TextMesh Pro ShaderLab shaders … cannot be converted` | TMP_SDF-URP の Lit / Unlit の Graph を使うか、代わりのシェーダーを登録する |
| `Omni does not convert Hidden/ Shaders` | 名前を `Hidden/` 以外へ。切替の結果の診断 Material の理由に出る(Console には出ない) |
| `Omni does not convert this Shader: it is an Omni-generated or bundled Omni Shader, or an asset owned by another tool.` | Omni の生成物・同梱のシェーダー、他ツールの資産は、変換の対象外 |
| `URP Lit physical lighting contract is unavailable; conversion is aborted` | Deferred 専用(`UniversalGBuffer` だけ)、または GBuffer Pass の `LightMode` を特定できない |
| `ShaderLab could not be validated before Omni conversion` | ShaderLab の構文を読めない |
| `ShaderGraph is not a URP Shader and cannot be converted by Omni` | URP 以外の Graph |
| `ShaderGraph uses a URP SubTarget whose Radial lighting contract is not verified (<名前>)` | Canvas・UI、2D の Sprite の SubTarget |
| `ShaderGraph has no URP SubTarget that Omni can make Radial` | HDRP、Built-in、VFX だけの Target |
| `[OmniShaderGen] Radial Lit sidecar generation failed for …` | URP の Pass ファイルの複製を作れなかった(Console のエラー) |
| `[OmniShaderGen] Wrapper generation failed:` | 生成中に例外が出た(Console のエラー) |

出力先:

- 行頭が `[OmniShaderGen]` の行が、切替でシェーダーを生成したときの主な出力先です。
- `[RadialConverter]` は、Shader Graph の変換の失敗と視線の警告、Material の複製・生成の失敗などに付きます。
- 診断ウィンドウの見出し `[Omni] Conversion aborted before writing assets because unsupported Shader inputs were found:` は、Shaders タブの「診断情報(Diagnostics)」ボタンで、単一のシェーダーを検査したときに出ます(Console には出ません)。

## Pass 単位の診断

次は拒否ではありません。シェーダーは生成されますが、そのPassだけが写像されません。Console には 1 つのシェーダーの診断が、まとめて 1 件で出ます。

| 診断(結果コード) | レベル | 条件 |
| --- | --- | --- |
| `Unresolvable #include`(`FailedIncompleteIncludeGraph`) | Error | `Core.hlsl` など、ガードを無条件で確定させる include が無く(または `#if` の中だけにあり)、解決できない無条件の include があり、ほかの include が URP や core のファイルに届いている |
| `A #define / #undef of the hijack target already exists`(`ConflictingHookRedefinition`) | Error | 頂点関数の名前を `#define` / `#undef` している |
| `Writes its own clip transform` / `There is no call to any hijack target`(`UnsupportedNoHookCallSite`) | Warning | `Core.hlsl` の後に、頂点関数の名前を含むものが 1 つも無い |
| `No #include unconditionally establishing … was found`(`FailedNoGuardReached`) | Warning | `Core.hlsl` を無条件に include していない。core のファイルだけに届く Pass もこれになる |
| `UnsupportedInlineDepthUnverified` | 診断 | 手書きの inline Pass の深度を、安全に判断できない形(マクロ、条件分岐、既存の `SV_Depth` など)。この診断は、その Pass の描画が正しいことを示さない |

注入された Pass が **1 つも無い**シェーダーは、`_RadialGlobal_UseRadialTransform` が足されないため、Radial の契約を満たさず、Material の準備と Scene BRG の検証で失敗します。1 つ以上の Pass が注入されても、**注入されなかった Pass だけ**が写像なしで描かれます。

### 診断が出ないまま、写像されない場合

次の場合は、**エラーも警告も出ません**。Console が静かでも、安心できません。

- 頂点を `TransformWorldToHClip(TransformObjectToWorld(…))` で作る Pass。
- 頂点を自前の行列(`mul(UNITY_MATRIX_VP, …)` など)で作り、同じ Pass の別の場所で上の 3 つの頂点関数を別の目的で呼んでいる Pass。
- include 先が、URP のパッケージにも core のパッケージにも届かない Pass。
- `LightMode` が `ShadowCaster` か `Meta` の Pass。
- URP のポスト用ヘッダに届く全画面の Pass。
- プログラムを持たない固定機能の Pass が、プログラムを持つ Pass と同じシェーダーにある場合。
- `UsePass` で別のシェーダーの Pass を借りている場合(借り先が対数版でないとき)。

## 生成物

| 内容 | 場所 |
| --- | --- |
| 自作のシェーダー・Shader Graph の写し | `Assets/Radial/User/` |
| Packages 由来の Shader Graph の写し | `Assets/Radial/Packages/<パッケージ名>/` |
| 複製した URP の Pass ファイル | `Assets/Radial/Hlsl/` |
| GUID の台帳 | `ProjectSettings/Omni/Generated.manifest.json` |

変換した Shader と HLSL の写しの GUID は、元の Asset の GUID から計算し、書き出す前に `.meta` へ書きます。台帳は、生成した Material とベイクの記録の GUID を、パスごとに記録します。生成物を手で編集すると、出力の指紋が合わなくなり、上書きが止まります。

## 根拠にしたソース

| 内容 | ファイル | 関数・定数 |
| --- | --- | --- |
| 代わりのシェーダーの検査 | `Assets/Omni/Core/Converter/OmniRadialShaderSubstitutes.cs` | `Select`、`TryMatchProperties` |
| 確認済みの記録 | `Assets/Omni/Core/Converter/OmniCustomShaderConversionConfirmations.cs` | `DefaultAssetPath` |
| 視線の警告の記録 | `Assets/Omni/Core/Converter/OmniRadialGraphWarningAcknowledgements.cs` | `DefaultAssetPath` |
| 拒否文と診断 | `Assets/Omni/Core/Documentation/CustomShaderGuide.md` | 「変換を拒否する文」「Pass単位の診断」「静かに残る場合」 |
| 変換の経路と生成物 | `DevelopmentDocs/RadialGenerator.md` | 「生成物の管理」「変換経路」 |
| define | `Assets/Omni/Core/Runtime/Sharders/RadialVertexInject.hlsl`、`RadialWarpNode.hlsl`、`RadialWarp.hlsl` | `OMNI_RADIAL_HOOKS_DISABLED`、`OMNI_RADIAL_EXPECT_ACTIVE`、`OMNI_RADIAL_MODE_*` |

## 関連

- [シェーダーの変換・注入の仕組みを使う](../../04_DeveloperGuide/shader-injection.md)
- [独自のシェーダーを対応させる](../../04_DeveloperGuide/custom-shaders.md)
- [公開の define](../ShaderKeywords/defines.md)
- [include ファイル](../HLSL/includes.md)
