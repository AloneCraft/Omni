---
id: support.migration
status: draft
description: "既存の Timeline 資産を引き継ぐ手順と Unity・URP を更新するときの確認事項。"
---
# 移行ガイド

## Omni の版を上げるとき

旧本体に含まれていた Timeline トラックを使う場合、更新時に同じ版の Omni Timeline を追加します。[導入手順](../../01_QuickStart/install.md) に従い、Core と連携を一緒に解決してください。次の表は生成シェーダーを更新するときの確認項目です。

版を上げる前に、標準レンダリングへ戻して保存し、上げた後で、もう一度対数へ切り替えることをすすめます。前の版が作った対数用の Shader を使ったままだと、[URP プロファイル](../../05_TechnicalReference/shader-conversion.md)への切り替えが止まることがあります。止まったときは、使っている物の名前が出ます。

| 前提 | 内容 |
| --- | --- |
| 生成物は、パッケージ本体と分かれている | 標準の URP の Shader の同梱の対数版と、自作の Shader から作った対数版は、使うときに `Assets/Radial` に保存されます。購入したパッケージ本体とは別の場所なので、パッケージを更新しても、上書きされません |
| 生成物の GUID は、計算で決まる | 変換した Shader、Material の複製、ベイクのデータの GUID は、元の Asset や Scene の GUID から計算します。`Assets/Radial` を消して作り直しても、同じ GUID になります。Scene の名前が付いた前からのベイクのデータは、GUID を変えずにそのまま使います |
| 古い生成物は、「対数版の更新が必要」と表示される | Omni Manager のシェーダータブで、Shader の生成物の状態が、`対数版あり`、`対応済`、`切り替え時に作成`、`対数版の更新が必要` のどれかで表示されます。`対数版の更新が必要` は、生成物が、現在の生成器の出力と食い違う状態です |

### GitHub で公開した以前の 0.1.0 から移るとき

以前 GitHub で公開した 0.1.0 は、パッケージの名前が `com.omni.rendering` で、Unity 6000.6 用でした。今の `com.alonecraft.omni` は別の名前なので、自動では入れ替わりません。

1. 元の Unity で、「対象」に「プロジェクト全体」を選び、標準レンダリングを適用して保存します。以前の版で対数に切り替えたプロジェクトでは、この手順が必要です。
2. プロジェクトを、バージョン管理かバックアップへ入れます。
3. Package Manager で `com.omni.rendering` を外します。
4. 対応する Unity で開き、[導入手順](../../01_QuickStart/install.md)に従って今の版を入れます。
5. もう一度、対数レンダリングへ切り替えます。

この移行を通しで行う確認は、していません(未検証)。必ず、複製かバックアップのあるプロジェクトで行ってください。

## Unity と URP の版を上げるとき

Omni の変換は、URP の Shader のソースを文字列として書き換えます。URP や Shader Graph、VFX Graph の版が変わると、書き換える位置が合わず、変換が止まることがあります。

### 先に確かめること

1. [対応表](../Compatibility/index.md) で、上げる先の版が、対応範囲に入っているかを確かめます。0.1.0 の対応範囲は、Unity 6000.7 系、URP 17.7.x、Shader Graph 17.7.x、VFX Graph 17.7.x です。パッケージが指定する最低の Unity は 6000.7.1f1 で、開発と検証に使っている版も 6000.7.1f1 です。対数へ切り替えるには、Unity と URP の版と中身が、同梱の変換器と一致する必要があります。今の変換器は 6000.7.1f1 と URP 17.7.0 の組だけです。
2. **Unity 7.0 は、未対応です。** 開発側の確認(Unity 7000.0.0a8 と URP 17.7.0、2026-10-13)では、URP Package Samples の Material 66 件のうち 39 件(Lit 36、Particles Unlit 2、固定機能の 3DText 1)が診断表示になり、SSAO も入りませんでした。
3. 版を上げる前に、作業を、バージョン管理へコミットします。`Assets/Radial` を含めます。

### 手順

1. Unity の Editor を、上げる先の版へ替えて、プロジェクトを開きます。Unity の版によっては、Library が読めず、Library を作り直す案内が出ることがあります(開発側で、Unity のパッチ版を上げたときに、「Corrupted Library Detected」と出て、Library を作り直した記録があります)。
2. 範囲の外の版なら、Omni が警告します。
   - Editor の起動時に、Console へ `[Omni]` の警告が、同じ版の組み合わせにつき、Editor の起動ごとに 1 回出ます。
   - Omni Manager の通知パネルに、範囲の外である間、警告が出続けます。
   - 対数への切替の直前にも、同じ警告が出ます。
   - **一致する変換器が無い版では、対数への切り替えも、対数を使うビルドも始まりません。** 今の Omni が持つ変換器は、Unity 6000.7.1f1 と URP 17.7.0 の組だけです。標準レンダリングはそのまま使えます。
3. Omni Manager を開き、シェーダータブで、生成物の状態を確かめます。
   - 変換の保証の段階が、「保証済み」、「検査のみ合格」、「変換不能」のどれかで、上部の通知と Console の `[OmniConversion]` に出ます([Shader の変換](../../02_UserGuide/shader-conversion.md))。
   - 保証の行を作った環境は、Unity 6000.7.1f1 と URP 17.7.0 だけです(2026-12-28)。保証は、Shader の中身の指紋で照合します。一致する変換器がある環境でも、中身が検証した物と違う項目は「検査のみ合格」になります。その場合、描画とビルドは止まりません。
4. `対数版の更新が必要` の生成物を、対数への切替(「切り替え先」で「対数レンダリング」を選んで「適用」を押し、確認の画面から適用)で作り直します。
5. Scene BRG を使うときは、Omni Manager の一括描画(BRG)のタブの「開いているシーンを確かめ、必要なら一括描画用の Material を作り直す」を押します。
6. SSAO を使うときは、対数への切り替えで Omni 版が自動で接続されます。対応が必要なら、Omni Manager 上部の通知を確認します。
7. [Quick Start の Scene](../../01_QuickStart/sample-scene.md)と、自分の Scene で、標準と対数の表示を見比べます。
8. Player Build を作り、起動して確かめます。

### 変換が止まったとき

- Console の `[OmniShaderGen]` で、変換の規則が合わなかった箇所を確かめます。
- 変換できない Material は、古い対数版を使わず、診断表示(黄色と黒の斜線に赤い X)になります。Player Build も止まります([表示されない・変わらない](../Troubleshooting/not-visible.md))。
- 対数のまま使い続けられないときは、「標準レンダリング」で、標準の Shader へ戻せます。
- そのうえで、Unity と URP を、対応範囲の版へ戻すか、対応する Omni の版を待ってください。

### 初回の Play が止まるとき

版を上げたあと、最初の Play だけ、「BRG sidecar is stale」または「BRG sidecar is incomplete」で止まることがあります。もう一度 Play してください。繰り返し止まるときは、一括描画(BRG)のタブで再生成します([操作と状態の症状](../Troubleshooting/operation-and-state.md))。

## 確かめていないこと

- 複数の Unity のパッチ版を、同時に保証する仕組みは、ありません。保証の行は、検証した版のものです(一致する変換器が無いパッチ版では、対数への切り替えが始まりません)。
- Omni の版を上げる実際の操作(パッケージの入れ替えなど)は、確かめていません(未検証)。
- Omni Core と、実験的機能のパッケージ(`com.alonecraft.omni.experimental`)の版の組み合わせの扱いは、確かめていません(未検証)。

## 関連

- [対応表](../Compatibility/index.md)
- [対応環境](../../00_Overview/requirements.md)
- [Shader の変換](../../02_UserGuide/shader-conversion.md)
- [Omni Manager のシェーダー](../../02_UserGuide/omni-manager-shaders.md)
- [Omni Manager の Scene BRG](../../02_UserGuide/omni-manager-scene-brg.md)
- [ビルド](../../02_UserGuide/build.md)
- [既知の問題](../KnownIssues/index.md)
- [トラブルシューティング](../Troubleshooting/index.md)
