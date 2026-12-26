---
id: quickstart.index
status: draft
description: "Omni を入れてから、標準の描画と対数レンダリングを同じ Scene で見比べ、自分の物体を置くまでの流れ。"
---
# クイックスタートの流れ

このクイックスタートでは、Omni を入れ、サンプルの Scene を対数レンダリングへ切り替え、自分の物体を 1 光年先に置きます。最後に、近くの物体と遠くの天体が同じ画面に見えます。書かれた順に操作すれば、同じ結果になります。

## 流れ

| 手順 | ページ | すること |
| --- | --- | --- |
| 1 | [動作環境を確かめる](check-environment.md) | Unity、URP、Graphics API の版と設定を、Editor で確かめる |
| 2 | [インストール](install.md) | Package Manager で Omni 本体とサンプルを入れる |
| 3 | [初期設定](initial-setup.md) | URP の Renderer を Forward+ にする(推奨) |
| 4 | [サンプルの Scene を開く](sample-scene.md) | Quick Start を取り込み、`QuickStart.unity` を開く |
| 5 | [Omni Manager を開く](omni-manager.md) | Scene View の Omni の Overlay から Omni Manager を開く |
| 6 | [対数レンダリングへ切り替える](switch-to-radial.md) | 切り替えのボタンを押し、変更内容を確認して適用する |
| 7 | [対応シェーダーを確かめる](supported-shaders.md) | 変換できなかった Material がないかを見る |
| 8 | [カメラを設定する](camera.md) | `RadialCamera` の論理 Near と論理 Far を見る |
| 9 | [物体を置く](place-objects.md) | 球に Logical Transform を付け、1 光年先へ置く |
| 10 | [結果を確かめる](check-result.md) | Play して、近くと遠くが同時に見えることを確かめる |

所要時間は、機種と、変換が必要な Shader の数で変わります。最初の切り替えでは、Omni がプロジェクトの URP の Shader から対数版を作るので、2 回目以降より長くかかります。このページでは、時間の数字は約束しません。

## 最後に得られる画面

- 2 m の球、10 km 先の丘、100 万 km 先の天体、1 光年先の天体が、Game View に同時に映ります。
- 標準の描画では、遠い天体は正しく描かれません。対数レンダリングでは、本来の距離と見かけの大きさで描かれます。
- 自分で置いた球も、1 光年先に映ります。

## 始める前に

- Unity 6.7(`6000.7.1f1` 以上)で、URP(Universal Render Pipeline)のプロジェクトを用意します。
- 配布物は GitHub Releases にあります。本体の `Omni-<version>.tgz` に Quick Start が入っています。

EarthToMoon、SolarSystem、CosmicScale は、追加の Samples の `.unitypackage` に収録しています。必要な連携と導入順は[大型デモ](install.md#大型デモ)を参照してください。

## つまずいたとき

- 手順の途中で画面が違うときは、そのページの「うまくいかないとき」を読みます。
- 描画が期待と違うときは、[トラブルシューティング](../Support/Troubleshooting/index.md)へ進みます。

## 関連

- [Omni とは](../00_Overview/index.md)
- [対応環境](../00_Overview/requirements.md)
- [ユーザーガイド](../02_UserGuide/index.md)
