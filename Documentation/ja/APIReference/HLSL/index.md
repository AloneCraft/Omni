---
id: api.hlsl
status: draft
description: "公開の include ファイルと HLSL の関数の一覧。"
---
# HLSL API

Omni の公開の include は `Assets/Omni/Core/Runtime/Sharders` にあります(パッケージとして入れた場合は、パッケージの `Runtime/Sharders`)。

関数のシグネチャと定義ファイルは、ソースコードから自動で作っています。座標の空間は、**写像前(論理空間)**と**写像後(描画空間)**を必ず区別して読んでください。2 つを混ぜると、正しい位置や深度になりません。

使い方は、開発者ガイドの [HLSL の関数を使う](../../04_DeveloperGuide/hlsl-functions.md) にあります。

<!-- BEGIN GENERATED:api-index (自動生成。手で直さない) -->
| ページ | 説明 |
| --- | --- |
| [include ファイル](./includes.md) | Packages/com.alonecraft.omni/Runtime/Sharders の公開の include ファイルと、どれをどこで使うかです。 |
| [写像の関数(RadialWarp.hlsl)](./radial-warp.md) | Radial の写像の式を置いた、シェーダーの共通 include(RadialWarp.hlsl)の関数です。 |
<!-- END GENERATED:api-index -->
