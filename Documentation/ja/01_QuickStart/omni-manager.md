---
id: quickstart.omni-manager
status: draft
description: "Scene View の Omni の Overlay から Omni Manager を開く手順と、Overlay が見えないときの出し方。"
---
# Omni Manager を開く

Omni Manager は、Omni の設定を 1 か所にまとめたウィンドウです。対数レンダリングへの切り替えも、ここで行います。メニューからは開けません。Scene View の Omni の Overlay にあるチェックボックスで開きます。

## 手順

### 1. 案内の枠から Overlay の場所を知る

`QuickStart.unity` を開いていると、Scene View の左下に案内の枠が出ています。

1. 枠の「Omni Overlay の場所を示す」を押します。
2. Scene View の中で、Omni の Overlay が枠で示されます。

### 2. Omni Manager を開く

1. Scene View の Omni の Overlay を見つけます。Overlay の題は `Omni` です。
2. Overlay の `Omni Manager` のチェックボックスを入れます。
3. `Omni Manager` のウィンドウが開きます。

チェックボックスとウィンドウの表示は連動します。ウィンドウを閉じると、チェックも外れます。

![Scene View の Omni の Overlay。上から RMB 回転基準、RadialCamera の欄(標準レンダリングで表示している旨の文と、プロジェクト全体を対数レンダリングへ切り替えるボタン)、Omni Manager のチェックボックス、位置と角度の欄が並んでいる。](../../Shared/Images/scene-view-omni-overlay.png)

## Overlay が見えないとき

1. Scene View の `Overlays` メニューを開きます。
2. `Show Overlays` を入れます。
3. 一覧の `Omni` を入れます。

案内の枠を閉じた後も、同じ `Overlays` メニューから `Omni` を表示できます。

## 開いた直後の画面

![QuickStart を開いたOmni Manager。左上に「対数レンダリングへ切り替える」と「標準レンダリングへ戻す」のボタンが並び、右上に通知がある。マテリアルのタブには標準の4つのMaterialが表示される。](../../Shared/Images/omni-manager-first-open.png)

Unity 6000.6.8f1・URP 17.6.0での撮影例です。撮影用の環境には確認の記録がないため、画像では切り替えボタンが無効です。自分の環境での状態は「今できること」と通知で確かめます。

ウィンドウの上部に、描画方式の切り替えがあります。

| 項目 | 意味 |
| --- | --- |
| 描画方式の切り替え | 切り替えの欄の見出し |
| 今できること | このプロジェクトで、対数レンダリングへ切り替えられるかの結論。`もう一度調べる` で調べ直す |
| 開いているシーン | 対象の範囲の今の状態。`標準`、`対数`、`対数(警告 N件)`、`混在(一部だけ切り替わっています)` のどれか。対象をプロジェクト全体にすると、行の名前も変わる |
| Omni が変えたアセット | Omni が切り替えで変えたアセット。プロジェクト全体で何件残っているか。Git の差分の件数ではない。`一覧を見る` で一覧を開く |
| 対象 | 切り替える範囲。`開いているシーン` と `プロジェクト全体(書換可能なAssets)` から選ぶ |
| 対数レンダリングへ切り替える／標準レンダリングへ戻す | 押すと、変更内容を確認する画面が開く。押せないときは、すぐ下の行に理由が出る |

- 上部の右側または下に、`通知 (N)` の欄があります。警告や、切り替えの結果が出ます。対数レンダリングへ切り替えられない理由も、ここに詳しく出ます。
- 下には、タブが並びます。`マテリアル`、`シェーダー`、`事前計算(ベイク)`、`一括描画(BRG)` です。
- このクイックスタートで使うのは、上部の切り替えと、`マテリアル` のタブだけです。ほかのタブは、[Omni Manager](../02_UserGuide/omni-manager.md)で説明しています。

`QuickStart.unity` は標準の描画の状態で保存されています。対象は `開いているシーン` のままで構いません。

## うまくいかないとき

- `Omni Manager` のチェックボックスを入れても何も開かないときは、Console にエラーが出ていないかを見ます。
- Omni Manager は、Play 中は切り替えを受け付けません。Play を止めてから使います。

## 関連

- [対数レンダリングへ切り替える](switch-to-radial.md)
- [Omni Manager](../02_UserGuide/omni-manager.md)
- [Scene View の操作](../02_UserGuide/scene-view.md)
