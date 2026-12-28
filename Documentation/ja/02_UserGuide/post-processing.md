---
id: guide.post-processing
status: draft
description: "対数描画で、Motion Vectors(物体とカメラ)、深度を読む Motion Blur(OmniMotionBlur)、SSAO がどう動くか。切替で自動に入るもの、手で入れるもの、確かめていない範囲。"
---
# ポストプロセスと Motion Vectors

ポストプロセスは、描いた画面に後から掛ける効果です。このうち、**深度**(画素までの距離)と、**Motion Vectors**(画素が 1 フレームで画面上をどれだけ動いたか)を読む効果は、対数描画(Radial)で、標準の URP と同じ値を読めるように、Omni が差し替えます。このページは、何が自動で入り、何を自分で設定し、何を確かめていないかを説明します。

## 全画面効果の深度入力を試す

距離で色を変える効果は、同じ画素の物理深度を読める必要があります。色だけを読み書きする効果との違いに注目してください。

<iframe class="omni-interactive" src="../../Shared/Interactive/shader-conversion/index.html?shader=Fullscreen" title="全画面効果の深度入力を試す" loading="lazy" height="1100"></iframe>

[図を別のタブで開く](../../Shared/Interactive/shader-conversion/index.html?shader=Fullscreen)

## 目的

- 深度や Motion Vectors を読む効果が、対数描画でも正しく働くようにする。
- 写像後(描画空間)の深度を、そのまま読んで誤った結果になるのを防ぐ。

## 使う場面

- Motion Blur や SSAO(環境遮蔽)を使うとき。
- Motion Vectors を読む自作の効果を作るとき。

## 効果ごとの状態

| 効果 | 対数描画での扱い | 状態 |
| --- | --- | --- |
| Motion Vectors(物体) | 変換した Shader(手書きと、Lit・Unlit の Shader Graph)の MotionVectors Pass が、現在と前フレームの、写像後の位置から作る。前フレームの履歴が無いときは、偽の速度を作らない | 実装で確認。Scene BRG の物体との組み合わせは、下の注意を読んでください |
| Motion Vectors(カメラ) | URP のカメラ Motion Vectors の Shader を、Omni 版へ差し替える。深度を物理の相対位置へ逆写像してから、前フレームへ再投影する。初回や履歴が無いときは、速度 0 にして止まる(Fail Closed) | 対数への切替で自動で入る。実装で確認 |
| OmniMotionBlur(深度を見る Motion Blur) | Volume の設定を、Renderer Feature が読み、Fullscreen の Shader Graph を 1 回の全画面の処理で描く | 実装で確認。下の節を読んでください |
| SSAO(環境遮蔽) | URP の SSAO の Shader を、Omni が生成した対数対応版へ差し替える | 対数への切替で自動で入る。実装で確認 |
| Screen Space Shadows(Renderer Feature) | 同様に、対数対応版へ差し替える | 切替で自動で入る |
| 色だけを読む効果(Bloom、Tonemapping、Color Adjustments など) | 深度を読まないので、写像の影響を受けない作り | 個別の画面確認はしていません(未検証) |
| URP の Motion Blur | Omni が、効果が読む深度を、標準の深度へ戻してから渡す | Unity 6000.7.1f1 の Player で、標準とほぼ同じ絵になることを確認 |
| Depth of Field(被写界深度。Gaussian と Bokeh) | 同様に、標準の深度へ戻してから渡す | 同じ Player で確認 |
| Lens Flare (SRP) の遮蔽 | 同様に、標準の深度へ戻してから渡す | 同じ Player で確認 |
| Screen Space Reflection(画面の反射、Renderer Feature)。Volume の Mode が Opaques Only | 同様に、標準の深度へ戻してから渡す。Renderer Feature の After Opaque は、入れても切ってもよい | 同じ Player で確認 |
| Screen Space Reflection。Volume の Mode が、透明な物も映す設定 | 写像後の深度を、標準の深度として読む。**反射の色が大きくずれます** | 同じ Player で、ずれを確認。対数描画では Opaques Only を使ってください |
| 深度を読む、そのほかの標準の効果 | Omni の専用の対応は、確認できません | 未検証 |

### 標準の効果の対応の範囲

URP の Motion Blur、Depth of Field、Lens Flare、Screen Space Reflection は、次の場合は対応の外です。写像後の深度をそのまま読むので、絵がずれます。

- Scene View の表示。
- 深度を消さずに重ねて、深度を共有するカメラの組。深度を消してから重ねるカメラは、対応しています。

後処理の後に実行する、変換していない自作の Shader では、`_CameraDepthTexture` の値は写像後の深度です。標準の深度の計算式には使えません。

## 操作

### Motion Vectors と SSAO

1. Omni Manager を開き、「対数レンダリング」を選んで適用します([対数レンダリングへ切り替える](../01_QuickStart/switch-to-radial.md))。
2. 対数レンダリングへの切替で、カメラの Motion Vectors と SSAO に Omni のシェーダーが自動で接続されます。標準レンダリングへ戻すと、Omni が接続した SSAO は URP 標準に戻り、カメラの Motion Vectors は現在の接続を保持します。
3. 接続に手動対応が必要な場合は、Omni Manager 上部の通知を確認します。独自シェーダーの通知から設定場所を開けます。Omni の準備や接続が失敗したときは、通知の **不具合を報告する** で診断を確認できます。
4. SSAO を使う Renderer で、Omni 版の SSAO が接続されていないと、Player Build は止まります。Console の案内に従って、導入してください。

### OmniMotionBlur(深度を見る Motion Blur)を使う

URP の標準の Motion Blur は、手前と奥を区別せずに混ぜるので、速く流れる背景が、ほとんど動かない手前の物の色を拾い、縁の外へもやが出ます。OmniMotionBlur は、深度を見て、これを避ける効果です。

1. 描くための Fullscreen の Shader Graph の Material を用意します。見本は、SolarSystem デモの `SolarMotionBlur` です(デモは別配布です)。Graph には、元の色(`_BlitTexture`)、動き(`_MotionVectorTexture`)、深度(`_CameraDepthTexture`)、強さ・上限・標本数(`_BlurSettings`)が渡されます。
2. Renderer 資産に、`OmniMotionBlurFeature` を足し、その Blur Material に、用意した Material を割り当てます。
3. Volume に、**Omni/Motion Blur (Depth Aware)** を足し、Intensity を 0 より大きくします。
4. URP の Motion Blur は、この Volume では併用しません(二重にぼかさないためです)。
5. 対数レンダリングへ切り替えます。Omni が、Material(Renderer Feature が持つものを含む)の Graph を、対数用に変換したものへ差し替えます。

## 設定項目

OmniMotionBlur の Volume の設定です。意味は、URP の Motion Blur と同じです。

| 項目 | 意味 | 既定値 | 範囲 |
| --- | --- | --- | --- |
| Intensity | ぼかす長さ(フレーム間の動きに対する割合。シャッターの開き)。0 なら働かない | 0 | 0 から 1 |
| Clamp | ぼかす全長の上限(画面に対する割合) | 0.05 | 0 から 0.2 |
| Quality | 標本の数(Low 8、Medium 12、High 16) | Low | Low、Medium、High |

## 設定を変えたときの結果

- **Intensity を上げる**: ぼけが長くなります。0 のときは、何も描きません。
- **Clamp を下げる**: 速い動きでも、ぼけの長さが画面の割合で頭打ちになります。
- **Quality を上げる**: 標本が増えて滑らかになりますが、負荷が増えます(数値は測っていません)。

## ほかの機能との関係

- **Depth Fade**: 全画面の Graph が Scene Depth を読む仕組みは、同じです([Depth Fade](depth-fade.md))。
- **Scene BRG**: 一括描画の物体の Motion Vectors は、下の注意を読んでください([Scene BRG](scene-brg.md))。
- **Fog**: 全画面の霧は、Scene Depth を物理の距離へ戻して読みます([Fog](fog.md))。

## 注意

- **Scene BRG の物体の Object Motion Vectors**は、標準の描画(RadialCamera 無効)では修正と GPU 画像での確認を済ませていますが、**RadialCamera を有効にしたときは未検証**です。Motion Blur などで、一括描画の物体の速度が正しいかは、確かめてください([既知の問題](../Support/KnownIssues/index.md))。
- **XR のカメラ Motion Vectors** は、対応範囲に含めません。
- **OmniMotionBlur は、Game のカメラだけ**で働きます。カメラのポストプロセスが有効なときだけです。Material が無いときは、何もしません。
- **OmniMotionBlur の Material の Graph は、自分で用意**します。Core には、Material が入っていません。見本のデモは別配布です。
- **深度の生の値を、色として表示するだけの効果**は、対数描画で見え方が変わります(対象外としています)。
- 負荷は、測っていません。数値の目安は載せません([パフォーマンス](performance.md))。

## 関連

- [Depth Fade(Scene Depth を使う表現)](depth-fade.md)
- [Fog](fog.md)
- [Scene BRG](scene-brg.md)
- [パフォーマンス](performance.md)
- [OmniMotionBlur](../APIReference/CSharp/Runtime/rendering/omni-motion-blur.md)
- [OmniMotionBlurFeature](../APIReference/CSharp/Runtime/rendering/omni-motion-blur-feature.md)
- [Renderer Feature(開発者ガイド)](../04_DeveloperGuide/renderer-features.md)
- [深度バッファと深度の精度](../05_TechnicalReference/depth.md)
