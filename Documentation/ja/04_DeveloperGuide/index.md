---
id: developer.index
status: draft
description: "開発者ガイドの読み方。正式な公開 API の範囲、コード例の約束、実験的な API の扱い、ページの一覧。"
---
# 開発者ガイドの使い方

開発者ガイドは、C# やシェーダーから Omni を使うための手順とコード例を載せます。型やメンバーの正確な仕様は、[API リファレンス](../APIReference/index.md) で確かめてください。

## 正式な公開 API の範囲

この章でいう公開 API は、API リファレンスに載っている型とメンバーだけです。

- C# の `public` が付いていても、内部の都合で公開になっているものは公開 API ではありません。予告なく変わることがあります。
- 載せる基準は次の 3 つのどれかです。利用者向けの文書で API として書かれている。Add Component か Create メニューに出る。公開 API の引数や戻り値として必要。

## コード例の読み方

- コード例は、公開 API を使います。API リファレンスに載っていない型を使う例には、その旨を書きます。
- 型の名前は `Omni.Logical.Transform` のように、名前空間から書きます。
- Logical Transform をコードから足すときは、`AddComponent` を直接呼ばず、`Omni.Logical.Transform.AddTo(gameObject)` を使います。`AddComponent` では、親に Logical Transform が無いとき、Editor が確認の画面を出して止まることがあるためです。`AddTo` は、足りない親を根から順に付けます。

## 実験的な API

- API リファレンスで「実験的な API です」と表示された型は、名前、引数、挙動が変わることがあります。
- 実験的な機能を使うコードは、将来の版で書き直しが必要になることがあります。

## ページの一覧

### C# から使う

- [C# から Omni を制御する](csharp-control.md)
- [Runtime API の使い方](runtime-api.md)
- [Editor API の使い方](editor-api.md)
- [論理座標と描画座標を扱う](logical-and-render-coordinates.md)

### シェーダー

- [独自のシェーダーを対応させる](custom-shaders.md)
- [AI にシェーダーの変換を依頼する](ai-shader-conversion.md)
- [HLSL の関数を使う](hlsl-functions.md)
- [Shader Graph と連携する](shader-graph.md)
- [シェーダーの変換・注入の仕組みを使う](shader-injection.md)

### 描画とほかの仕組みとつなぐ

- [独自の GPU 描画とつなぐ](external-draw-paths.md)
- [既存の描画の仕組みと統合する](renderer-features.md)
- [手続きの地形生成とつなぐ](procedural-terrain.md)(実験的)
- [物理演算と連携する](physics.md)(検証中)
- [ECS(DOTS)と連携する](ecs.md)(未対応)
- [ほかのアセットと連携する](third-party-assets.md)
- [Sequencer をコードから使う](sequencer-api.md)
- [独自の Editor 拡張を作る](editor-extensions.md)(検証中)
