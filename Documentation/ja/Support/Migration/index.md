---
id: support.migration
status: draft
description: "Omni の版を上げるとき、Unity と URP の版を上げるときの手順。0.1.0 は最初の版なので、Omni の版の間の移行は該当なし。"
---
# 移行ガイド

このページは、版を上げるときの手順をまとめます。2 つの場合を分けて書きます。

- **Omni の版を上げるとき**: 0.1.0 が最初の版なので、版の間の移行は、**該当なし**です。
- **Unity と URP の版を上げるとき**: 手順があります。

## Omni の版を上げるとき

**該当なし(0.1.0 が最初の版です)。** 0.1.0 から次の版へ上げた実績は、まだありません。移行が要る変更(生成物の作り直しの必要など)が出たら、この節へ、版ごとの手順を書きます。変更の内容は、変更履歴(`CHANGELOG.md`)にも書きます。

次の 3 つは、現在の仕様で、版を上げるときに前提になるものです。

| 前提 | 内容 |
| --- | --- |
| 生成物は、パッケージ本体と分かれている | Omni が、プロジェクトの URP の Shader から作った対数版は、`Assets/Radial` に保存されます。購入したパッケージ本体とは別の場所なので、パッケージを更新しても、上書きされません |
| 生成物の GUID を、マニフェストが保つ | `ProjectSettings/Omni/Generated.manifest.json` が、生成物の GUID と、元の Asset の対応を記録します。Scene が、生成した Material などを参照しているプロジェクトでは、このファイルを、バージョン管理とバックアップに含めてください。生成フォルダを消しても、マニフェストが残っていれば、再生成のときに同じ GUID を復元します。古い `Assets/Radial/Generated.manifest.json` は、最初の移行の読み取り元として残りますが、Omni は、書き換えたり消したりしません |
| 古い生成物は、「要再生成」と表示される | Omni Manager のシェーダータブで、Shader の生成物の状態が、`生成済`、`対応済`、`未生成`、`要再生成` のどれかで表示されます。`要再生成` は、生成物が、現在の生成器の出力と食い違う状態です |

## Unity と URP の版を上げるとき

Omni の変換は、URP の Shader のソースを文字列として書き換えます。URP や Shader Graph、VFX Graph の版が変わると、書き換える位置が合わず、変換が止まることがあります。

### 先に確かめること

1. [対応表](../Compatibility/index.md) で、上げる先の版が、対応範囲に入っているかを確かめます。0.1.0 の対応範囲は、Unity 6000.6 系、URP 17.6.x、Shader Graph 17.6.x、VFX Graph 17.6.x です。パッケージが指定する最低の Unity は 6000.6.0f1 で、開発と検証に使っている版は 6000.6.8f1 です。
2. **Unity 7.0(URP 17.7.0)は、未対応です。** 開発側の確認(Unity 7000.0.0a8 と URP 17.7.0、2026-10-13)では、URP Package Samples の Material 66 件のうち 39 件(Lit 36、Particles Unlit 2、固定機能の 3DText 1)が診断表示になり、SSAO も入りませんでした。
3. 版を上げる前に、作業を、バージョン管理へコミットします。`Assets/Radial` と、`ProjectSettings/Omni/Generated.manifest.json` を含めます。

### 手順

1. Unity の Editor を、上げる先の版へ替えて、プロジェクトを開きます。Unity の版によっては、Library が読めず、Library を作り直す案内が出ることがあります(開発側で、Unity のパッチ版を上げたときに、「Corrupted Library Detected」と出て、Library を作り直した記録があります)。
2. 範囲の外の版なら、Omni が警告します。
   - Editor の起動時に、Console へ `[Omni]` の警告が、同じ版の組み合わせにつき、Editor の起動ごとに 1 回出ます。
   - Omni Manager の通知パネルに、範囲の外である間、警告が出続けます。
   - 対数への切替の直前にも、同じ警告が出ます。
   - **警告は、変換を止めません。** 変換は試され、合わなければ、止まります(Fail Closed)。
3. Omni Manager を開き、シェーダータブで、生成物の状態を確かめます。
   - 変換の保証の段階が、「保証済み」、「検査のみ合格」、「変換不能」のどれかで表示されます([Shader の変換](../../02_UserGuide/shader-conversion.md))。
   - 開発側の記録(2026-11-14)では、保証の行がそのまま合うのは、Unity 6000.6.8f1 だけです。ほかのパッチ版では、「検査のみ合格」の警告が出ますが、描画と Build は止まりません。保証は、Shader の中身の指紋で照合するので、同じ版の文字列でも、パッチ版で中身が変わると、「検査のみ合格」になることがあります。
4. `要再生成` の生成物を、対数への切替(「対数レンダリング」を選び、「変更内容を確認」から適用)で作り直します。
5. Scene BRG を使うときは、Omni Manager の Scene BRG タブの「ロード済みSceneのBRG用Materialを再確認・再生成」を押します。
6. SSAO を使うときは、シェーダータブの「Camera MotionVectors / SSAO」の欄で、SSAO の Omni 版が接続されていることを確かめます。URP の内部の型が変わっていると、接続できず、止まります(Fail Closed)。そのときは、Console の案内に従ってください。
7. 描画経路を、Verification Hub で確かめます([Verification Hub](../../02_UserGuide/verification-hub.md))。
8. Player Build を作り、起動して確かめます。

### 変換が止まったとき

- Console の `[OmniShaderGen]` で、変換の規則が合わなかった箇所を確かめます。
- 変換できない Material は、古い対数版を使わず、診断表示(黄色と黒の斜線に赤い X)になります。Player Build も止まります([表示されない・変わらない](../Troubleshooting/not-visible.md))。
- 対数のまま使い続けられないときは、「標準レンダリング」で、標準の Shader へ戻せます。
- そのうえで、Unity と URP を、対応範囲の版へ戻すか、対応する Omni の版を待ってください。

### 初回の Play が止まるとき

版を上げたあと、最初の Play だけ、「BRG sidecar is stale」または「BRG sidecar is incomplete」で止まることがあります。もう一度 Play してください。繰り返し止まるときは、Scene BRG タブで再生成します([操作と状態の症状](../Troubleshooting/operation-and-state.md))。

## 確かめていないこと

- 複数の Unity のパッチ版を、同時に保証する仕組みは、ありません。保証の行は、検証した版のものです(未対応のパッチ版は、「検査のみ合格」になります)。
- Omni の版を上げる実際の操作(パッケージの入れ替えなど)は、0.1.0 が最初の版なので、確かめていません(未検証)。
- Omni Core と、実験的機能のパッケージ(`com.omni.rendering.experimental`)の版の組み合わせの扱いは、確かめていません(未検証)。

## 関連

- [対応表](../Compatibility/index.md)
- [対応環境](../../00_Overview/requirements.md)
- [Shader の変換](../../02_UserGuide/shader-conversion.md)
- [Omni Manager のシェーダー](../../02_UserGuide/omni-manager-shaders.md)
- [Omni Manager の Scene BRG](../../02_UserGuide/omni-manager-scene-brg.md)
- [ビルド](../../02_UserGuide/build.md)
- [既知の問題](../KnownIssues/index.md)
- [トラブルシューティング](../Troubleshooting/index.md)
