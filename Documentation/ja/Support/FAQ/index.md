---
id: support.faq
status: draft
description: "HDRP やモバイルで使えるか、既存の Material はどうなるか、標準に戻せるか、など、購入前と導入直後によく出る質問と答え。"
---
# よくある質問

購入前と導入直後によく出る質問に、事実だけで答えます。詳しいことは、各答えのリンク先を見てください。症状から原因を探すときは、[トラブルシューティング](../Troubleshooting/index.md)を使います。

## 対応環境

### HDRP で使えますか

使えません。Omni の対象は URP です。HDRP と Built-in Render Pipeline の Shader は対象外で、変換もしません(例外は、Unity 組み込みの一部の Particle の Material だけです。[既存のプロジェクトを移す](../../03_AdvancedGuide/migrate-existing-project.md))。詳しくは[対応表](../Compatibility/index.md)を見てください。

### どの Unity と URP で使えますか

パッケージマニフェストが指定する最低の Unity は `6000.7.1f1` です。開発と検証は Unity `6000.7.1f1`、URP `17.7.0` で行っています。Unity 6.6 以前と Unity 7.0 は未対応です。版の一覧は[対応表](../Compatibility/index.md)を見てください。

### モバイル(Android、iOS)で動きますか

動きません。Radial の Shader は Shader Model 4.5(OpenGL ES 3.1 相当)を必要とします。Android、iOS、tvOS、visionOS は 0.1 では検証しておらず、RadialCamera を含む Scene のビルドは開始時に止まります。詳しくは[ビルドと環境の症状](../Troubleshooting/build-and-platform.md)を見てください。

### Web(WebGL)で動きますか

WebGL 2 では動きません。WebGPU だけに対応します(デモで受入済み)。Player Settings で Auto Graphics API を外し、WebGPU だけを使います。

### Windows 以外では動きますか

主な検証環境は Windows の Editor と Player です。Direct3D 12 が受入済みです。Direct3D 11 は対応の対象外です。macOS(Metal)、Linux、コンソールは未検証です。どれもビルドは止めません。状態は[対応表](../Compatibility/index.md)を見てください。

### Deferred の Renderer は使えますか

使えません。0.1 は Forward と Forward+ だけに対応します。Deferred の Renderer があると、Player Build が止まります。[描画と照明の症状](../Troubleshooting/rendering-and-lighting.md)を見てください。

### 2D(Sprite)や DOTS／Entities Graphics は対数になりますか

なりません。どちらも 0.1 では対数への変換の対象外です。2D は標準のまま残り、DOTS は対数への切替が止まります。[ビルドと環境の症状](../Troubleshooting/build-and-platform.md)を見てください。

## 導入と既存のプロジェクト

### 既存の Material はどうなりますか

Omni Manager で「対数レンダリング」を適用すると、変換できる Shader の Material が対数版へ切り替わります。標準の URP の Shader の対数版は同梱していて、使うときに `Assets/Radial` へ入れます。自作の Shader は変換して作ります。変換できない Shader は、似た Shader へ推測で置き換えず、黄色と黒の斜線の診断表示になります。「標準レンダリング」で戻せます。[表示されない・変わらない](../Troubleshooting/not-visible.md)と[シェーダー変換](../../02_UserGuide/shader-conversion.md)を見てください。

### 標準の描画へ戻せますか

戻せます。Omni Manager で「標準レンダリング」を選んで適用します。

### 既存のプロジェクトへ入れるには、どうしますか

[既存プロジェクトへの導入](../../03_AdvancedGuide/migrate-existing-project.md)を見てください。

### Scene を保存したら、標準に戻りました

Camera に付けた RadialCamera は Scene の変更で、保存しないと失われます。Omni Manager の「RadialCameraを自動で付ける」が入っていれば、Scene を開いたとき、Play、Player Build で自動で付きます。[操作と状態の症状](../Troubleshooting/operation-and-state.md)を見てください。

## 描画と照明

### 標準の URP と何が違いますか

写像の方式と、遠くの物体の扱いが違います。[標準の URP との違い](../../05_TechnicalReference/differences-from-urp.md)を見てください。

### 点光源やスポットライトが当たりません

Renderer が Forward だと、一括描画(Scene BRG)の物体に点光源・スポットライトが当たりません。標準の Unity でも同じです。Forward+ にします。[描画と照明の症状](../Troubleshooting/rendering-and-lighting.md)を見てください。

### 木星級の巨大な球が角ばって見えます

既知の限界で、確立した回避策はありません。[描画と照明の症状](../Troubleshooting/rendering-and-lighting.md)を見てください。

## 不具合が出たとき

### 不具合かどうか分かりません

標準の Unity でも起きる挙動が多くあります。まず[トラブルシューティング](../Troubleshooting/index.md)と[既知の問題](../KnownIssues/index.md)を見てください。

### 不具合を報告するには、どうしますか

[不具合を報告する](../Troubleshooting/report-an-issue.md)を見てください。

## 関連

- [トラブルシューティング](../Troubleshooting/index.md)
- [対応表](../Compatibility/index.md)
- [既知の問題](../KnownIssues/index.md)
- [できないこと](../../00_Overview/limitations.md)
