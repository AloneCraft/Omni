---
id: developer.ecs
status: draft
description: "ECS(DOTS)と Entities Graphics は、Omni 0.1 では対数描画に未対応で、切替と Player Build が止まる。研究用のデモと、0.2.0 の計画を、実装と計画に分けて書く。"
---
# ECS(DOTS)と連携する

**Omni 0.1 は、DOTS と Entities Graphics で描く物体の対数描画に対応していません。** SubScene や Entities Graphics の描画があるプロジェクトで対数への切替を行うと、切替が理由を示して止まります。Player Build も、対数を使うカメラと SubScene が同じビルドにあると止まります。

標準の Unity では、DOTS と Entities Graphics は、普通に使えます。止まるのは、Omni の対数描画だけです。

## 0.1 の挙動

| 場面 | 結果 |
| --- | --- |
| 対数への切替で、Scene に SubScene や Entities Graphics の描画がある | 切替が止まる。Camera、Material、VFX には触れない |
| Player Build で、対数を使うカメラと SubScene が同じビルドにある | ビルドが止まる |
| DOTS の物体を別の Scene に分ける | その Scene は対数の対象にならない。標準の描画のまま使える |

あなたがすること: DOTS の物体は、別の Scene に分けるか、0.1 の対象外として扱います。Entities のパッケージが入っていない環境では、この検査は常に通過します。

状態は[既知の問題](../Support/KnownIssues/index.md)でも案内します。

## 0.1 で DOTS と一緒に使える経路

Omni の中には、Entity と System から Omni の一括描画(BatchRendererGroup、BRG)へ物体を渡す経路があります。これは ECS の経路ですが、**Entities Graphics の描画経路ではありません**(0.2.0 の計画書の記述)。この経路を利用者が使うための公開の手順は、0.1 にはありません。

Omni が集める Renderer の外で描く経路(GPU 駆動の独自の描画など)は、`ExternalDrawPaths` でつなげます。実験的機能の VoidDebris デモは、DOTS(Entities と Unity Physics)で飛ばすブロックを、この経路から描いています。このデモは Entities Graphics を使いません。0.1 が、DOTS で描く物体の対数描画を止めるためです。手順は[独自の GPU 描画とつなぐ](external-draw-paths.md)を見てください。

## 研究用のデモ(実験的機能)

実験的機能に、DOTS で描いた物体を対数描画できるかを試す**研究用のデモ**があります。**正式にはサポートしません**([実験的機能](../02_UserGuide/experimental-features.md))。

- `DotsRadialResearchBase.unity`: 標準 URP の 3D シェーダー 17 種の対数版を、DOTS の描画データで並べます。追加する Entity の数(0、4,096、16,384、65,536)と、毎フレーム動かす割合(0、1、10、100%)を、画面のボタンで替えます。
- `DotsRadialRouteComparison.unity`: 同じ物を、GameObject で描いた場合と DOTS で描いた場合で比べます。

使うには、Package Manager で `com.unity.entities` と `com.unity.entities.graphics` を足し、サンプルの「DOTS Radial Research」を取り込みます。入っていないプロジェクトでは、この部分はコンパイルされません(エラーは出ず、動かないだけです)。

デモの制限:

- Player と Web での動作は未確認です。
- 同じ対数シェーダーの DOTS でない版を、同じ Editor のセッションで使うと、DOTS の展示がマゼンタになります。Editor を起動し直すと戻ります。
- デモの Scene を作り直すメニューは、開発者用で、配布物には出ません。

## 0.2.0 の計画(計画であり、実装ではありません)

0.2.0 以降の作業として、Unity 標準の Entities Graphics を Omni の Logical / Radial 描画へ接続する計画があります。**このページの内容は、計画の概要です。0.1 には含まれず、実装済みとは限りません。** 日程や内容は変わることがあります。

計画の接続点:

- Entity の Logical の位置・向き・スケールを正本にし、巨大な絶対値を `LocalToWorld` の float へ早期に変換しない。
- Entities Graphics が使う有限の Transform と、シェーダーが使うカメラ相対の Logical / Radial のデータを分ける。
- 境界(RenderBounds、chunk や world の bounds、CPU / GPU のカリング)が、Radial の可視範囲と一致する接続点を特定する。
- Material のプロパティと、カメラごとの Radial のデータを、同じフレームと版で供給する。
- 物体とカメラの、現在と前フレームの Logical の状態を、Motion Vectors へ渡す。

計画の受入条件(予定):

- Forward と Forward+ の両方で、GameObject と Omni BRG の経路と同じ Case を実行する。
- 通常のカメラ、複数の Omni カメラ、カメラの順序入れ替えで、状態が漏れない。
- Depth、DepthNormals、Shadow、Motion Vectors の実際の Pass を検証する。
- Editor の Play Mode と Windows Standalone(Direct3D 12)で実行する。未対応のプラットフォームは、未実行か未対応として記録する。

Entity から VisualEffect へ渡す VFX の経路は、Hybrid と表示し、Entities Graphics のネイティブ描画へ集約しない計画です。

## 根拠にしたソース

| 内容 | ファイル | 関数・定数 |
| --- | --- | --- |
| 0.1 の停止の検査 | `Assets/Omni/Core/Editor/Build/OmniDotsRadialGuard.cs` | `OmniDotsRadialGuard`、`IDetector` |
| 既知の挙動の説明 | `Assets/Omni/Core/Documentation/KnownBehaviours.md` | 「DOTS／Entities Graphics を使うと切替が止まる」 |
| 研究用のデモ、VoidDebris | `Assets/Omni/Core/Documentation/ExperimentalFeatures.md` | 「DOTS Radial 研究デモ」「VoidDebris デモ」 |
| 0.2.0 の計画 | `DevelopmentDocs/Plans/0.2.0/OmniEntitiesGraphicsIntegration.md` | 「必要な接続」「受入条件」 |

## 関連

- [独自の GPU 描画とつなぐ](external-draw-paths.md)
- [実験的機能](../02_UserGuide/experimental-features.md)
- [既知の問題](../Support/KnownIssues/index.md)
- [制限](../02_UserGuide/limitations.md)
