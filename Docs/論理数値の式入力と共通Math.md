# 論理数値の式入力と共通Math

Runtimeの公開名は `Omni.Logical.Math`。数値表現は従来の `Omni.Logical.Scalar` を維持する。
`using LogicMath = Omni.Logical.Math;` で `System.Math` との衝突を避けられる。

## 入力

`Omni.Logical.ScalarFieldDrawer` を使うInspector欄は `1/1024`、`2^-30`、`(1+3)/8`、
`sqrt(2)`、`abs(-1e-9)`、`min(1e-9,1/1024)`、`clamp(2^-30,1e-12,1)`、
`pi/180`、`floor(3.5)` を受け付ける。名前は大文字小文字を区別しない。
`^` は右結合。`-2^2=-4`、`(-2)^2=4`。指数は整数に限る。

定数は `pi` / `tau` / `e` / `phi` / `sqrt2`、関数は
`abs` / `sqrt` / `floor` / `ceil` / `ceiling` / `round` / `min` / `max` / `clamp` / `lerp`。
`min` / `max` は2引数、`clamp` / `lerp` は3引数。下限と上限の逆転、ゼロ除算、
負数の平方根、`0^0`、ゼロの負数乗、表現範囲外はエラーとする。
上限は4096文字・512トークン・再帰深度64・整数指数の絶対値100万。

Enterまたはフォーカス移動で評価し、成功時は数値表示に戻す。Escは取消。
不正な式は保存値を変更せず入力文字列と理由を表示する。
保存するのは評価後のRaw値だけで、式の実行時再評価は行わない。
編集状態は対象Objectの安定ID列とProperty Pathへ結び付けるため、Inspector再生成、複数Inspector、
複数選択の選択順変更で衝突しない。
既存のLogicalTransform独自InspectorとOverlay独自入力には自動適用されない。

## Runtime数値契約

- `Abs` / `Min` / `Max` / `Clamp` は固定小数点で処理する。最小負数の `Abs` は失敗する。
- `Floor` / `Ceiling` は整数への上下丸め、`Round` は最近接偶数丸め。
- `DivideRounded` は拡張整数の商・余りから最近接偶数へ丸め、誤差は最大半量子。
- `Sqrt` は固定長整数Newton法と根の中点比較で最近接偶数へ丸める。0は成功する。
- `PowInteger` は符号付き `long` 指数の二分累乗。負指数では最初に逆数を最近接偶数へ丸める。
  各乗算は既存 `Omni.Logical.Scalar.TryMultiply` の丸めを使うため、合成結果に半量子保証はない。
  `long.MinValue` を符号付き反転せず扱い、中間オーバーフローは失敗する。
- `Lerp` は既存 `Omni.Logical.Scalar.TryLerp` の契約を使う。補間率は0〜1。
- 定数はEditorコード生成時に96 guard bitsを加えた整数計算から現在のQ形式へ最近接偶数丸めする。
  Playerは生成済みRaw limbを構築するだけで、定数計算も `float` / `double` 変換も行わない。

Runtimeから `System.Numerics.BigInteger` を除去した。除算、平方根、対数補間、decimalの数値変換は
`uint` limbの固定長カーネルと `stackalloc Span<T>` を使う。公開Math算術入口はmanaged/Burstとも
1呼出し0 Bを契約とする。`ToString` は戻り値の文字列を生成するため、この割当契約には含めない。
`BigInteger` はEditorの定数コード生成と、実装から独立した.NET参照値検証だけで使う。

### 「一時精度が約4倍幅」の意味

旧対数補間はRaw値を `FractionalBits + 8` bit左シフトしてから2値を乗算していた。
たとえば512bit Raw・小数部509bitでは各オペランドが最大約1028bit、積は最大約2056bitとなり、
Rawの約4倍のbit幅を `BigInteger` が暗黙に確保していた。これは値を4倍する意味ではなく、
途中の下位bitを失わないための整数格納幅である。

固定長版は `RawWordCount * 4 + 8` 個の32bit wordを作業領域に取り、同じ種類の中間値を
ヒープなしで保持する。最終結果は従来どおり現在のRaw幅へ丸めて収める。

## 移行

接近倍率の整数べき乗、`OmniApproachDriver` / `Omni.Logical.RenderPose` の単純Abs、
`Omni.Logical.AffineMath` の平方根、境界グリッドの丸め除算・平方根を共通化した。
接近倍率の正数制約とグリッド境界内へ収める補正は呼出側に残す。
Runtime側の精度要件検証クラスはEditorへ移し、Player assemblyから不要なEditor検証依存を除いた。

64×64→128bit積はBurst時に `Unity.Burst.Intrinsics.Common.umul128` を使い、
managed fallbackはportable分割乗算を使う。CPU種類をOS用 `#if` で推測せず、Burst AOTが対象slice向けに生成する。

## 検証結果

`Tools/LogicalMathCheck/Run.ps1` はAssetsの精度設定を変えず、Tempの生成型で実装をコンパイルする。
64/32、128/64、192/96、256/128、320/160、384/173、448/224、512/256、
512/508、512/509の10構成が成功した。各構成で2,117〜2,242件を独立BigInteger参照値と比較し、
managed core演算100回の割当は全構成0 byteだった。

Unity Editor回帰はMath、式入力、Omni.Logical.Scalar、行列分解、描画姿勢、接近操作、境界グリッド、
境界Shader契約を合わせて223件成功、失敗0、skip 0。
Burst function pointerの100回中央値は除算約0.330 ms、平方根約1.155 ms、割当0 byte。
旧BigInteger基準の除算約0.8 ms、平方根約2.2 msを下回った。

AndroidはProject SettingsでIL2CPP + ARM64、macOSはStandalone architecture 2（Universal）に設定した。
このWindows環境にはAndroid/macOS Build Support moduleがないため、Android ARM64 Playerと
macOS x86_64/arm64成果物のAOT実行確認は未実施。Windows x86_64 EditorではBurstとmanagedのRaw一致を確認済み。

Inspectorの式状態、複数選択、Undo/Redo、シリアライズ往復は自動テスト済み。
実OS入力による `InitialDiameter` の手入力は、別アプリがUnityからフォーカスを奪う環境問題のため未確定。
