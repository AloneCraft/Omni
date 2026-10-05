# Logical の 192 bit 化（計画）

Logical の座標・長さ（`Scalar`）を 128 bit（Q95.32）から 192 bit（Q95.96）へ広げる計画である。CosmicScale で陽子（約 1.7 fm）と鉄の原子核を置くため（Q95.32 の分解能 2^-32 m = 0.233 nm では置けない）。完了したら、本書の内容は現行の仕様として `Docs/OmniUniversalInvariants.md` などへ移し、本書は消す。

## 決定（2026-10-05 のユーザーの判断）

- 割り振りは Q95.96。範囲は今と同じ ±3.96×10²⁸ m、分解能は 2^-96 m ≈ 1.26×10⁻²⁹ m。
- 保存済みの値: 読み込みは 16 バイト（2 limb）と 24 バイト（3 limb）の両方を読む（配布先の既存資産との互換）。リポジトリの資産はテキストのまま 24 バイトへ一括で書き換え、1 コミットにまとめる（他セッションの未コミットの資産は、コミットを待ってから）。古い raw は下位に 0 の limb を足すだけで同じ値になる: [L0, L1] → [0, L0, L1]（16 進の文字列では先頭に 0 を 16 文字）。
- 回転（`RotationScalar`、クォータニオンの成分 Q1.126）は 128 bit のまま。回転の丸めが位置に与える誤差は「距離 × 約 2×10⁻³⁸」（930 億光年先で約 2×10⁻¹¹ m、原子の約 1/12）で、速さと保存値を優先する。
- 速さ: Galaxy と CosmicScale の Player で、変更前後のフレーム時間（平均・p99）の悪化が 5% 以内なら受け入れ、超えたら最適化してから入れる。5% 以内でも、ある程度は最適化する。

## 設計

- 192 bit の型: 今の名前（`IntRaw` 3 limb、`WideInt` 6 limb、`BitUtility`、`FixedUnsigned`）を 192 bit に広げ、`Scalar` が使う。演算は `Precision` の定数でループする今の作りのまま。
- 128 bit の型: 回転（`RotationScalar`）用に `IntRaw128`・`WideInt256` を持つ（128 bit のコードの写し）。加減乗は 128 bit で行い、除算・平方根・浮動小数点との変換は 192 bit へ広げて 192 bit の演算を使い、範囲を確かめて 128 bit へ戻す（`FixedUnsigned` を複製しない）。
- 単位型（`Duration` Q63.64、`AngularVelocity`・`TimeScale` Q31.96、`UnitInterval` Q1.126 など。`Fixed128Kernel`）は `Scalar` と同じ `IntRaw`（192 bit）へ移し、小数部のビット数は変えない（整数部の余裕が増えるだけで、値と丸めは今と同じ）。128 bit のまま残すと単位型ごとに 128 bit の除算・平方根が要り、`FixedUnsigned` の複製になるため。
- 回転と位置の積（`RotationScalar × Scalar`）は、回転を 192 bit へ広げて 192 bit の積を使う。後で 2×3 limb の専用の積で速くする。
- 保存: `ScalarField.m_Limbs`、`Transform.m_Position*`・`m_Scale*`、`PoseBakeChannel` の位置・距離は 3 limb。回転は 2 limb のまま。

## 手順

1. 型の分離（128 bit のまま）: `IntRaw128`・`WideInt256` を作り、回転を切り替える。動作は変わらないので、既存のテストがそのまま通ることを確かめてコミットする。
2. 192 bit への切り替え: `Precision`（192/96）、`IntRaw`・`WideInt` の limb、定数（π など）、10 進の変換、浮動小数点との変換、保存（両形式の読み込み）、GPU へ渡す変換、`Scalar.Raw` の limb を直接読む箇所、テスト（小数 32 bit を前提にしたもの）。`Tools/LogicalMathCheck`（実ソースを別精度でコンパイルして BigInteger と照合）を 192/96 で通す。
   - Unity 6.6 は limb 配列を 16 進の文字列の末尾に `q` を付けて保存する（例 `m_PositionX: 0000…0000q`）。保存形式の検査（`TransformSceneSerializationTests.AllScenes_TransformUsesCurrentRawLimbContract`）は `q` を受け付けず、手順 1 の前から失敗している。手順 2 で、回転は 2 limb・位置と拡大率は 3 limb の長さと、末尾の `q` を受け付けるように直す（3 の一括変換も `q` の前に足す）。
3. 資産の一括変換（テキスト）と、Unity で読み直して差分が出ないことの確認。
   - 2026-10-05 に手順 2・3 を実施した。変換は Transform の位置・拡大率と ScalarField の m_Limbs（値ごとに 0 の limb を下位へ 1 本）、PoseBake の位置・距離・注視点オフセット（m_SampleCount と長さが合う配列だけ）。追跡中の 135 ファイル・38,981 行がすべてこの形の差分であることを機械的に確かめた。読み込みの互換（2 limb を同じ数値として読む）は残す。
   - 精度に依存していたテストは、意図を保って直した（最小量子で振る舞いを見るテストは値を 2^-64 倍・View Scale の log2 を +64、最小量子未満の例は 2.5e-30、最小量子の表示は 12.6 qm）。量子の値の一括置換で、2^-30 を本当に計算するテストまで書き換えた誤りと、負の値の置換漏れがあり、Phase A（128 bit）でも同じスイートを流して新たな失敗だけを洗い出した（Manager の EditMode: 128 bit で 51 件、192 bit で新たに 13 件 → すべて解消。BRG の resident の回帰は両方で同じ 42 件の既存の失敗）。
   - `DrawTransform` の共通指数は、0 の成分の指数を 0 として最大値に入れていたため、(0, 0, 2^-95) のような値では正規化されず、長さの 2 乗が float の範囲を下回って写像が潰れた。0 の成分は共通指数に入れないよう直した（Q95.32 でも潜在していた）。
   - Logical の演算で作って保存した資産は、精度が変わると実行時の計算と食い違う。CosmicScale では、Q95.32 で丸めていた光年の小数の直径（キャッツアイ星雲 0.4 光年、誤差 約 10^6 m）が変わり、天の川より左の天体がそろって 1.1×10^6 m ずれて、原子からサッカーボールまでの段で主役が消えた。Scene を作り直し、保存した位置と実行時の配置が一致するテストを足した。
4. 速さの計測（変更前の基準を先に取る）と最適化。
5. CosmicScale に陽子と鉄の原子核の段を足す（陽子 1.68 fm → 鉄 56 の原子核 9.18 fm → 鉄原子 0.252 nm）。2026-10-05 に実施した。
   - 原子のスカスカぐあいを表す（2026-10-05 のユーザーの指示）: 原子核も電子も実寸の比で描き、カメラが陽子から後退して原子核を見せ、原子の中を通って外へ出る。電子は大きさが測れないので画面上の小さな光る点。
   - 段の置き方・描き方は `Docs/Plans/CosmicScaleDesign.md` の「陽子から身の回りの物まで」と「描画」。

## 検証

- `Tools/LogicalMathCheck`（192/96）、Manager の EditMode 回帰、`run-logical-projection-regression-test`、`run-brg-resident-regression-tests`、`run-galaxy-interaction-regression-tests`、CosmicScale のテスト。
- 一括変換の前後で、全 Scene を開いて Logical の値（位置・拡大率・near/far）が一致すること。
- Galaxy 総合受入（`Tools/Invoke-OmniGalaxyFull.ps1`）と Player のフレーム時間。
