---
description: "手前と奥を区別して動きのぼかしをかける、Volume の設定です。"
---
`OmniMotionBlur` は、[OmniMotionBlurFeature](api:Omni.Rendering.OmniMotionBlurFeature) が読む Volume の設定で、Volume のメニューでは「Omni/Motion Blur (Depth Aware)」です。URP の Motion Blur は手前と奥を区別せずに混ぜるので、速く流れる背景の色を、ほとんど動かない手前の物が拾い、縁の外へもやが出ます。この設定は奥行きを見てそれを避けます。

URP の Motion Blur と併用しないでください(二重にぼかします)。強さ・上限・品質の意味は URP の Motion Blur と同じです。この Volume は URP のパイプライン(`UniversalRenderPipelineAsset`)だけが対象です。

<!-- members -->

### intensity

ぼかす長さです。1 フレームの間の動きに対する割合(シャッターの開き)で、0 から 1、既定は 0 です。0 のあいだは、このぼかしは働きません。

### clamp

ぼかす全体の長さの上限です。画面の大きさに対する割合(UV)で、0 から 0.2、既定は 0.05(画面の 5%)です。

### quality

標本の数です。Low は 8、Medium は 12、High は 16 で、既定は Low です。多いほどなめらかですが、重くなります。

### IsActive

`intensity` が 0 より大きいなら `true` です。`false` のとき、[OmniMotionBlurFeature](api:Omni.Rendering.OmniMotionBlurFeature) は何も描きません。
