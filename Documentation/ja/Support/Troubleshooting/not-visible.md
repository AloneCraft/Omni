---
id: support.troubleshooting-not-visible
status: draft
description: "デモを開いても何も映らない、黄色と黒の斜線が出る、SpeedTree が一括描画に載らない、Material を変えても変わらない、の原因と直し方。"
---
# 表示されない・変わらない

何も映らない、診断の表示が出る、変えたのに変わらない、という症状を扱います。

## 見えない物体の Material を探す

最初に対象の Material を選びます。状態が診断表示なら変換の詳細へ、標準ならその Scene に対数への切替が適用されているかへ進みます。

![見えない物体の Material を探す](../../../Shared/Images/materials-tab.png)

## デモを開いたのに、何も映らない

- **症状**: デモの Scene を開くと、Game View や Play で何も映りません。
- **原因**: デモは標準レンダリングの状態で配布しています。Scene には RadialCamera が有効なまま保存してあります。Material が標準のままだと、Logical Transform の下の物体は Radial の画面に表示されません。非対応の Material を持つ物体は、安全のため隠します。
- **確かめ方**: Scene を開くと、Scene View に案内が出ます。
- **直し方**: Scene View の Omni Overlay から Omni Manager を開きます。「対数レンダリングへ切り替える」を押し、確認の画面で「対数レンダリングを適用」を押すと、Material が対数版に切り替わります。標準へは「標準レンダリングへ戻す」で、同じ手順で戻せます。
- **標準の Unity では**: 標準にはない、Omni 固有の挙動です。

## 変換できない Material が、黄色と黒の斜線に赤い X で出る

- **症状**: Manager に「変換エラー・診断表示中」と出て、一部の Material が黄色と黒の斜線に赤い X で描かれます。マゼンタではありません。
- **原因**: 変換の対応表にない Shader は、似た Shader へ推測で置き換えません。誤った見た目を出さないためです。TextMesh Pro の特別な Shader(Overlay、Bitmap など)や、`SetTexture` などで色を作る固定機能の Shader は変換できません。
- **確かめ方**: Manager に、どの Material がなぜ変換できないかが出ます。該当の Material は、専用の診断 Material に置き換わっています。自動では元に戻りません。
- **直し方**: 「標準レンダリング」で戻せます。直すときは、[シェーダー変換](../../02_UserGuide/shader-conversion.md)と[自作シェーダーの対応](../../04_DeveloperGuide/custom-shaders.md)を見てください。TextMesh Pro の既定の 3D の文字は自動で替わります。特別な Shader は、TMP_SDF-URP Lit／Unlit の Shader Graph を使うか、代わりの Shader を登録します。
- **標準の Unity では**: マゼンタは、Unity が Shader を見つけられないときの表示で、別のものです。斜線は Omni の診断用です。

## SpeedTree が一括描画(Scene BRG)に載らない

- **症状**: SpeedTree の見た目は正常ですが、一括描画ではなく通常の描画になります。
- **原因**: URP の SpeedTree の Shader は、Material の値の置き場が SRP Batcher の規則から外れており、BatchRendererGroup が描画を拒否します。
- **確かめ方**: Omni は、Shader 名の完全一致で SpeedTree を判定し、Scene BRG から外して通常の Radial の描画で描きます。
- **直し方**: 何もしなくて構いません。大量に置いたときの負荷だけ気にしてください。
- **標準の Unity では**: SRP Batcher に対応しないことは、標準でも同じです。

## Material を変えたのに、見た目が変わらない

- **症状**: Material の値を書き換えたのに画面が変わりません。スクリプトで `sharedMaterial` を差し替えても反映されません。
- **原因**: Scene BRG は、元の Material ごとに複製(BRG 用 Material)を作って描きます。保存されていない変更は複製に反映されません。Renderer の Material をスクリプトで差し替えたことも検知しません。
- **確かめ方**: Material のプロパティを書き換えるだけなら反映されます。保存前の変更か、Renderer の差し替えかを切り分けます。
- **直し方**: Omni Manager の「一括描画(BRG)」タブにある「開いているシーンを確かめ、必要なら一括描画用の Material を作り直す」を押します。スクリプトで差し替えたときは、`RadialSceneBatchRendererService.RequestRebuild()` を呼びます。
- **標準の Unity では**: 標準の Renderer では起きません。Scene BRG の仕組みによる Omni 固有の挙動です。

## 関連

- [トラブルシューティング](index.md)
- [描画と照明の症状](rendering-and-lighting.md)
- [Scene BRG](../../02_UserGuide/scene-brg.md)
- [Material](../../02_UserGuide/materials.md)
- [不具合を報告する](report-an-issue.md)
