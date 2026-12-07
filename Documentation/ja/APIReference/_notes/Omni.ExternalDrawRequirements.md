---
description: "外部の描画経路が、Omni のカメラの準備に求めることを表すフラグです。"
---
[ExternalDrawPaths.Register](api:Omni.ExternalDrawPaths) に渡す関数が返す値です。`[Flags]` なので、値は組み合わせられます。`SceneViewContent` は `CameraPacket` の内容も含みます。使い方は [独自の GPU 描画とつなぐ](doc:developer.external-draw-paths) を見てください。

| やりたいこと | 関数が返す値 |
| --- | --- |
| カメラの描画データを用意する | `CameraPacket` |
| Scene Viewの描画内容も用意する | `SceneViewContent`（CameraPacketの準備を含む） |

<!-- members -->

### None

このカメラでは何も求めません。Omni は、外部の経路のための準備をしません。

### CameraPacket

カメラごとの値(シェーダーの `_OmniRadialCamera_*`)を有効にします。外部の経路の物体が、対数の写像に必要なカメラの値を読むために求めます。

### SceneViewContent

Scene View へ実際の形(ジオメトリ)を出すことを宣言します。Omni の Renderer が無い Scene View でも、外部の経路の描画が有効になります。`CameraPacket` も同時に有効になります。
