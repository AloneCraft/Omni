# RadialGenerator v3 — 正規表現から構文解析へ

`v1` / `v2` の続き。v3 で変わったのは<b>パッチの当て方</b>だけで、
「元シェーダーを複製して最小限だけパッチする」という v2 の基本方針は変えていません。

---

## 何が問題だったか

v2 は ShaderLab の構造を正規表現と素の文字列検索で推測していました。実害が出ていました。

| 症状 | 原因 |
|---|---|
| 生成済み 26 本のうち **12 本がワープ未適用** | 挿入位置の目印が `*Input.hlsl` という URP の命名習慣頼み。2D/Sprite 系や手書き URP シェーダーはその名前を持たないので、目印が見つからず素通しされていた |
| ShaderGraph 書き出しの `.shader` で **ShadowCaster / Meta がワープされる** | `text.LastIndexOf("Pass", programIndex)` が、ShaderGraph が吐く `// Pass` というバナーコメントに着地。`header` に `"LightMode"` が入らず、スキップ判定が効かなかった |
| 失敗しても気づけない | 位置を外しても `#ifdef UNIVERSAL_PIPELINE_CORE_INCLUDED` により<b>コンパイルは通り、ワープだけが黙って無効</b>になる |
| `Stencil { Pass Replace }` が地雷 | `Pass` の素の文字列検索。`Name "ScenePickingPass"` や `UsePass` も同様 |
| `HLSLINCLUDE` が見えない | 走査の正規表現が `(HLSLPROGRAM\|CGPROGRAM)` しか拾わない。`Sprite-Mask.shader` は `Core.hlsl` をシェーダースコープの `HLSLINCLUDE` に置くため、有効な挿入位置が原理的に見つからなかった |

「たまたま動いていた」経路もありました。ShaderGraph 書き出しが正しく動いていたのは、
`ShaderLibrary/Input.hlsl` が偶然 `*Input.hlsl` に一致したからで、設計上の保証はありません。

---

## 解析レベルの選定と、その根拠

変換が答えるべき問いは 6 つだけで、**HLSL の文法を要するものは 1 つもありません**。

| # | 問い | 必要な解析レベル |
|---|---|---|
| 1 | `Shader "名前"` トークンはどこか | ShaderLab トークン |
| 2 | Properties の閉じ括弧はどこか | ShaderLab トークン（コメント／文字列認識） |
| 3 | 各 SubShader の Tags はどこか | ShaderLab CST |
| 4 | 各プログラムの所属 Pass と LightMode | ShaderLab CST |
| 5 | `#include` をどこへ挿すか | **include グラフの到達可能性** |
| 6 | どの include が相対パスか | プリプロセッサ行トークン |

問い 5 が要点です。これは「HLSL をどう書き換えるか」ではなく
「どの include がガードを確定させ、どの include が乗っ取り対象を呼ぶか」という
**2 つの真偽値**の問題です。`RadialVertexHooks.hlsl` は頂点関数の本体を書き換えず、
プリプロセッサで関数名ごと差し替えるため、HLSL の式・型・関数本体を解釈する必要が
一度も生じません。

### 採用しなかった案

| 案 | 却下理由 |
|---|---|
| **DXC** | ShaderLab を読めない。コンパイラなので出力は DXIL/SPIR-V で、挿入位置へ戻す source mapping が無い。プリプロセスすら Unity のマクロ環境（`SHADER_API_*`、`#pragma multi_compile` の全 variant）が要り組合せ爆発。`dxcompiler.dll` は 1 OS あたり数十 MB のネイティブ DLL で、Win/macOS(Intel+ARM)/Linux 分を抱える必要がある。Unity 同梱 DXC とのバージョン競合もある |
| **Slang** | DXC と同じ問題に加え、言語が別物。ShaderLab ラッパーも Unity 固有 pragma も扱えない |
| **既存 C# HLSL パーサ**（HLSL Tools / ShaderTools 等） | マネージドで MIT なので DXC よりは近いが、AST の 95% を捨てることになる。依存（`System.Collections.Immutable` 等）が Unity 同梱アセンブリと衝突しやすい。現在このリポジトリに `.dll` は 1 つも無く `Assets/Plugins` すら存在しない。そして**問い 5 に答えられない**ため include グラフは結局自作になる |
| **自前レキサ＋CST＋include グラフ（採用）** | 依存ゼロ、DLL ゼロ、ライセンス／配布サイズ／ネイティブ依存の問題なし、全 Editor OS で同一挙動。上記 6 問に 1 対 1 対応。`UnityEditor` 非依存の純関数に保てるため Unity を起動せずに全件検証できる |

### この前提が崩れる条件

これは「HLSL パーサーが**原理的に**不要」という一般論では**ありません**。
**今回のマクロ乗っ取り方式と、URP に限定した対応範囲においては不要**、という限定つきの判断です。
次のいずれかが起きたら、その時点で HLSL AST / DXC を再評価してください。

1. **頂点関数の本体を書き換える要件が出たとき。** マクロ置換は「名前の差し替え」しかできません。
2. **乗っ取り対象が既定引数またはオーバーロードを持つ関数へ変わったとき。**
   関数形式マクロは引数個数が一致しないと展開されず、静かに失敗します
   （`SpaceTransforms.hlsl` には `TransformObjectToWorldDir(float3, bool doNormalize = true)` の実例あり）。
   `UpstreamContractTests` が arity を主張しているのはこのためです。
3. **`#if` の評価結果に依存して注入可否を決めたくなったとき。**

---

## プリプロセッサを評価しない理由

`#pragma multi_compile` により、1 つの `HLSLPROGRAM` は**複数の define 環境へ同時に**
コンパイルされます。「この Pass の define 環境」という単一の物は存在せず、
評価しようとすれば全 variant の組合せ爆発に踏み込みます。

代わりに、同じグラフへ**向きの違う 2 つの保守的な閉包**を掛けます。

- `DefinesGuard` … **無条件辺のみ**（早まって「ガードが立っている」と主張しない）
- `ReferencesHook` … **全分岐の和**（呼び出し元を取りこぼさない）

両方向とも安全側に倒れるので、`#if` の評価は不要です。
ガード判定が無条件辺しか辿らない以上、**注入した箇所ではどの variant でもガードが立っています**。

特例が 2 つあります。

1. **ヘッダガード定型** `#ifndef X / #define X` は無条件の define として扱う。
   さもないと `Core.hlsl:1-2` が登録されず仕組み全体が機能しません。
2. **解決できない条件付き include は不完全扱いにしない。**
   URP の `Common.hlsl` は `#if defined(SHADER_API_PSSL)` の中で
   `Packages/com.unity.render-pipelines.ps5/…` を include しており、
   PS5 パッケージを入れていない環境では当然解決できません。
   これを不完全扱いにすると URP のほぼ全シェーダーが注入対象から外れます。

---

## 「呼び出し」と「定義」を分ける

実装中に踏んだ落とし穴です。素朴に
「乗っ取り対象の識別子が現れる最初の要素」を `firstRef` にすると**動きません**。

ガードを確定させる include は、その閉包に `Core.hlsl` を含む＝乗っ取り対象の**定義**を含みます。
さらに `GetVertexPositionInputs` の本体は `TransformWorldToHClip` を呼んでいるので、
識別子の出現だけを見ると「ガードを立てる include が同時に最初の呼び出し元」になり、
挿入可能な位置が原理的に存在しなくなります。

正しい区別は「パイプラインのコアライブラリ内部の呼び出し」と「パスコードの呼び出し」です。
前者は乗っ取っては**いけません**（`GetVertexPositionInputs` の中を乗っ取ると二重ワープ）。
この 2 つは位置で分けられます。

1. ガードが**最初に**確定する要素 `g` を求める（ここまでがコアライブラリ）
2. 呼び出しの探索は `g` より**後ろ**だけで行う（ここからがパスコード）

---

## 挿入位置の決定手順

`OmniShaderPatcher.DecidePass` の規則。上から順に評価します。

- **P0** 各プログラムの**実効 prelude** を作る = シェーダー／SubShader／Pass スコープの
  `HLSLINCLUDE` / `CGINCLUDE` を、本体の前に並ぶ仮想要素として扱う。
- **R1** prelude 自体には注入しない（共有なので LightMode 判定を飛び越える）
- **R2** `LightMode` が `ShadowCaster` / `Meta` → `SkippedByLightMode`
- **R3** 既に注入済み → `SkippedAlreadyInjected`
- **R4** 要素列 `E` = prelude ++ 本体（include と乗っ取り対象の呼び出しを出現順に混ぜる）
- **R5** `guardFirst` を求め、`firstRef` は `guardFirst` より後ろだけで探す
- **R5a** 乗っ取り対象の `#define` / `#undef` が閉包にある → `ConflictingHookRedefinition`（LogError、注入中止）
- **R8a** 閉包が URP へ到達しない → `NotUrpPass`（無言）
- **R8a′** 閉包がフルスクリーン描画の目印へ到達 → `SkippedFullscreenPass`（無言）
- **R6** `lastGuard` = `[guardFirst, firstRef)` で最後の「無条件かつガードを定義する」include
- **R5b** URP なのに `firstRef` が無い → `UnsupportedNoHookCallSite`（LogWarning）
- **R8b/R8c** `lastGuard` 無し → `FailedIncompleteIncludeGraph`（LogError）/ `FailedNoGuardReached`（LogWarning）
- **R7** 挿入。prelude 側が `lastGuard` なら本体の先頭へ（`R7-prelude`）、そうでなければ該当 include 行の直後へ
- **R9** プログラムを持たない `Pass{}` → `SkippedNoProgram`（無言）

### R6 のクランプが load-bearing

`GBufferOutputFormat.hlsl` → `GBufferCommon.hlsl` → `Core.hlsl` はガードを定義しますが、
`Lit.shader:326` ではパスファイルの**後ろ**に居ます。`firstRef` でクランプしないと
挿入位置がそこへ移動し、ワープが黙って死にます。

---

## 黙って壊れないための仕掛け

注入時に `#define OMNI_RADIAL_EXPECT_ACTIVE 1` を添え、`RadialVertexInject.hlsl` 側で

```hlsl
#if defined(OMNI_RADIAL_EXPECT_ACTIVE) && !defined(UNIVERSAL_PIPELINE_CORE_INCLUDED)
    #error "..."
#endif
```

としています。これで「コンパイルは通るがワープが効かない」という故障モード全体が、
既存の `OmniShaderErrorChecker`（`ShaderUtil.ShaderHasError`）で機械的に検出できます。

---

## ShaderGraph 経路の統一

以前は `.shadergraph` だけ別方式でした。`RadialWarpToObject` ノードが
**オブジェクト空間の頂点位置そのもの**を書き換えていたため、その後 URP が
「動かした位置」で `GetVertexPositionInputs` を呼び、positionWS までワープ後になって
反射プローブ・追加ライト減衰・Forward+ の z スライスが実在しない位置で評価されていました。

v3 では両経路が `RadialVertexHooks.hlsl` という**同一の実装**を使います。
頂点位置は動かさず、positionCS / positionVS だけをワープします。

### 位置が正しいことの根拠

Custom Function（File モード）の include は URP の `ShaderPass.template` の
`$splice(GraphIncludes)` へ出ます。テンプレート上の順序は

```
$splice(PreGraphIncludes)   ← Core.hlsl（ガードが立つ）
$splice(GraphProperties)    ← _RadialGlobal_* が宣言される
$splice(GraphIncludes)      ← ★ RadialWarpNode.hlsl
$splice(PostGraphIncludes)  ← Varyings.hlsl（乗っ取り対象を呼ぶ）
```

なので要件を満たします。実物（`GravelsPixelDepthOffset_Shader.shader` の書き出し）でも
Core.hlsl が 153 行目、Graph 側 include が 486 行目、Varyings.hlsl が 792 行目でした。

`RadialWarpNode.hlsl` が `RadialInject.hlsl` を include しないのは、ShaderGraph が
同名の `_RadialGlobal_*` を `UnityPerMaterial` に宣言済みで、二重定義になるためです。

---

## ファイル構成

```
Assets/Omni/Editor/Manager/
  ShaderLab/   ShaderLabSyntax.cs / ShaderLabLexer.cs / ShaderLabParser.cs
  Hlsl/        HlslDirectiveScanner.cs / HlslIncludeResolver.cs / HlslIncludeGraph.cs
               IShaderFileSystem.cs
  Radial/      RadialPipelineProfile.cs / OmniShaderPatcher.cs
  UnityShaderFileSystem.cs      IShaderFileSystem の Editor 実装
  OmniShaderGenerator.cs        公開 API は Generate / IsHiddenShader の 2 つのみ（不変）
  Tests/       Omni.Manager.Tests.asmdef / UpstreamContractTests.cs
               ShaderPatcherCorpusTests.cs / Goldens/

Assets/Omni/Runtime/Sharders/
  RadialVertexHooks.hlsl    乗っ取りの実装本体（両経路で共有）
  RadialVertexInject.hlsl   手書き .shader 経路の入口 + 位置アサーション
  RadialWarpNode.hlsl       ShaderGraph 経路の入口（Custom Function）
  RadialInject.hlsl         手書き経路の _RadialGlobal_* 宣言
  RadialWarp.hlsl           ワープの数式（uniform 非依存、CPU/GPU 共用）
```

`ShaderLab/` `Hlsl/` `Radial/` は `UnityEditor` にも `UnityEngine` にも依存しません。
この制約のおかげで Unity を起動せずに全件検証できます。

---

## 対応範囲と制限

| 項目 | 状態 |
|---|---|
| URP 手書きシェーダー（Lit / Unlit / Particles / SpeedTree / Terrain / 2D） | 対応 |
| ユーザー定義 ShaderLab | 対応（`Core.hlsl` を include し、乗っ取り対象を呼ぶ限り） |
| ShaderGraph 書き出しの ShaderLab | 対応 |
| `.shadergraph` | 対応（手書き経路と同一実装） |
| **HDRP** | **対象外。** 本プロジェクトに未インストールで検証できない。既定でカメラ相対レンダリングのため `RadialWarp` の前提から組み替えが要る。継ぎ目は `RadialPipelineProfile` に用意済み |
| **ビルトインパイプライン（`CGPROGRAM` / `UnityCG.cginc`）** | **対象外。** TMP 系 13 本は `NotUrpPass` として無言スキップ。乗っ取り対象が `UnityObjectToClipPos` 系に変わる |
| フルスクリーン描画（ポストプロセス・Blit） | ワープ対象外として明示的にスキップ |
| `UsePass` / `Fallback` / `Dependency` の参照先 | **未ワープのまま。** 複製＋パッチ方式の原理的な穴。例: `TerrainLit` の `Dependency` は `Hidden/` シェーダーを指すため、5 レイヤー以上の地形は未ワープ。Info で報告のみ |
| `#define` されたパスの `#include` | 解決不能 → `FailedIncompleteIncludeGraph` で fail-closed（現リポジトリに実例 0 件） |

---

## 対応できないシェーダーが出たときの手順

`OmniShaderPatcher` の冒頭コメントに同じ内容があります。要点だけ:

1. まず `InjectionOutcome` を確認する（ShadersTab の行、またはコンソール）。
   **結果コードごとに原因が違うので、正規表現を足す前に必ずここを見ること。**
2. `NotUrpPass` / `SkippedFullscreenPass` → 対応範囲外。直す対象ではない。
3. `FailedIncompleteIncludeGraph` → `HlslIncludeResolver` に足りない解決経路を追加。
4. `FailedNoGuardReached` → そのシェーダーだけ手書きフォークを作るのが安全。
   保守ポリシーを緩めるのは最後の手段（緩めると全 variant での安全性が壊れる）。
5. `UnsupportedNoHookCallSite` → シェーダーが自前でクリップ変換している。
   `TransformObjectToHClip` 経由へ書き換えてもらうか手書きフォーク。
6. `ConflictingHookRedefinition` → 誰かが既に同じシンボルを乗っ取っている
   （`RadialInject.hlsl` の `SCALESPACE_RADIAL_REDIRECT_CLIP` が代表例）。どちらか片方を外す。
7. `FailedParse` → シェーダー名だけ差し替えた複製が出る（マゼンタにはならない）。
   最小の再現ケースをテストへ足してから `ShaderLabParser` を直す。

**いずれの場合も新しい正規表現を足して個別対応してはいけません。**
それが v2 を壊した経路です。フィクスチャを 1 つ足し、規則を 1 つ直す形に落としてください。

---

## テスト

| 種類 | 場所 | 内容 |
|---|---|---|
| 規則の単体テスト | ヘッドレス harness | レキサ／パーサ／include グラフ／R1〜R9 を合成フィクスチャで。Unity 不要 |
| 差分テスト | 両方 | 旧正規表現方式のゴールデンと突き合わせ。意図した差分だけを許可リストに理由つきで列挙 |
| 上流契約テスト | Unity EditMode | インストール済みパッケージに対する主張。関数の **arity**、ガードマクロ、ShaderGraph の呼び出し経路 |
| 結果表テスト | Unity EditMode | 「シェーダー → 注入パス数」の期待値。上流が経路を変えると必ず落ちる |
| コンパイル検証 | Unity | `.\Tools\Invoke-OmniOpenEditorCommand.ps1 -Command check-generated-shader-errors` |

ゴールデンは `Assets/Omni/Editor/Manager/Tests/Goldens/` にあります。
**旧方式のコードは削除済みなので、これが移行前の挙動を示す唯一の記録です。**

`TMP_SDF-Mobile.shader` はビルトイン方言であり、旧TMP本文を保持するlegacy golden比較ではなく、
`NotUrpPass=1`・注入数0・相対includeを正規化したCGPROGRAM本文の一致で保護する。旧goldenは移行前記録として保持する。
