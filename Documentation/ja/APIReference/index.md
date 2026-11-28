---
id: api.index
status: draft
description: "API リファレンスの範囲(何が正式な公開 API か)、ページの読み方、分類の一覧。"
---
# API リファレンスの読み方

API リファレンスは、Omni の公開インターフェースの正確な仕様を確かめるためのものです。使い方を学ぶには [開発者ガイド](../04_DeveloperGuide/index.md) を読んでください。

## 公開 API の範囲

**ここに載っている型とメンバーだけが、Omni の正式な公開 API です。**

Omni のソースには、C# の `public` が付いていても、内部の都合でそうなっているだけの型とメンバーがあります。それらは公開 API ではなく、予告なく変わります。載せる基準は次のとおりです。

1. 利用者向けの文書に、API として書かれている
2. Add Component か Create メニューに出る(利用者が直接さわる部品)
3. 上の API の引数・戻り値として必要

型の一部だけが公開 API の場合、そのページに「一部のメンバーだけが正式な公開 API です」と表示します。

## ページの作られ方

- 型、メンバー、シグネチャ、属性、既定値、定義ファイルは、ソースコードから自動で作っています。手では直しません。
- 説明の文は、別に書いたものをページへ組み込んでいます。説明がまだ無いメンバーには「(説明はまだありません)」と表示します。
- 「実験的な API です」と表示された型は、名前・引数・挙動が変わることがあります。

## 分類

| 分類 | 内容 |
| --- | --- |
| [C# Runtime API](CSharp/Runtime/index.md) | 実行時の型(コンポーネント、Logical の型、単位、描画の接続など) |
| [C# Editor API](CSharp/Editor/index.md) | Editor の型(ビルド、設定、シェーダーの変換、不具合の報告) |
| [HLSL API](HLSL/index.md) | 公開の include と関数 |
| [Shader Properties](ShaderProperties/index.md) | グローバルのプロパティと、Omni のシェーダーのプロパティ |
| [Shader Keywords と define](ShaderKeywords/index.md) | キーワードと公開の define |
| [Shader Graph API](ShaderGraph/index.md) | Custom Function の入口 |
| [Shader Injection API](ShaderInjection/index.md) | 変換器が解釈する指示と、登録用の資産 |
| [イベントとコールバック](Events/index.md) | 公開 API のイベントとコールバックの一覧 |
| [設定リファレンス](Configuration/index.md) | Inspector の項目、プロジェクトに作られるファイル、メニュー |
