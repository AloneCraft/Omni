---
id: technical.fail-closed
status: draft
description: "正しく描けると確かめられない経路では、もっともらしい絵を出さずに止まる Omni の方針と、止まる条件の一覧(Player Build、対数への切替、描画、Picking)。"
---
# Fail Closed の方針

Omni は、**正しく描けると確かめられない経路では、もっともらしい絵を出さずに止まります**。これを Fail Closed と呼びます。止まるときは理由を出し、元の状態を残します。このページは、止まる条件を段階ごとに一覧にします。

## 選択を変えてよいのはいつか

物体を選択した状態で、空クリックが確定した場合と、判定材料が足りない場合を切り替えます。どちらも画面上に新しいヒットはありませんが、現在の選択を解除できる条件が違います。

<iframe class="omni-interactive" src="../../Shared/Interactive/rendering-examples/index.html?case=pick" title="選択を変えてよいのはいつか" loading="lazy" height="585"></iframe>

[図を別のタブで開く](../../Shared/Interactive/rendering-examples/index.html?case=pick)

## 要点

- 見た目が正しそうでも、深度、照明、カリング、Picking のどれかが空間の約束を破っていることがあります。Omni は、そうした状態を成功として見せません。
- 止まる段階は 4 つです。Player Build、対数レンダリングへの切替、描画、Picking と入力。
- 逆に、描く量を減らすだけの判断(カリングなど)では、正しさを確かめられないときに**すべて描く側**へ倒します(Fail Open)。見えるべき物を消さないためです。

## 記号

| 用語 | 意味 |
| --- | --- |
| Fail Closed | 確かめられないときに、止める・描かない・成功にしない側へ倒すこと |
| Fail Open | 確かめられないときに、すべて通す側へ倒すこと。Omni では描く量を減らす処理(カリング)と、ハードウェアの Near だけで使う |
| 対数を使うビルド | Omni Manager が対数を記録しているビルド、または、ビルドする Scene のどれかが、有効な RadialCamera、RadialCameraToggle、RadialCamera を含む Prefab などの参照、`Assets/Radial` の生成物の参照を持つビルド |

## 定義

### Player Build で止まるもの

次の検査は、対数描画のビルドで行います。標準描画の Windows x64 Player に Scene BRG を組み込むときも、BRG の互換性と Shader variant を検査します。対数を使うかどうかを判定できないとき(Scene がテキストで保存されていない、など)は、対数を使うものとみなして検査します。

#### ビルド対象と Graphics API

Radial のシェーダーは Shader Model 4.5(OpenGL ES 3.1 相当)を必要とします。Player には Material を URP の元のシェーダーへ戻す仕組みが無く、実行時に Radial を止めても表示は直らないので、ビルドの時点で止めます。

| 条件 | 直し方 |
| --- | --- |
| Android、iOS、tvOS、visionOS | Windows、macOS、Linux、または WebGPU の Web でビルドする |
| Web で Auto Graphics API が有効、または WebGPU 以外の API がある | Player Settings > Web > Other Settings で Auto Graphics API を外し、WebGPU だけを残す |
| Graphics API の一覧に OpenGL ES 3.0 がある | 一覧から外す |
| macOS で OpenGL Core を使う | Metal を使う |

対応の状態は [対応環境](../00_Overview/requirements.md) にあります。

#### URP の設定

| 条件 | 直し方 |
| --- | --- |
| 現在の Render Pipeline が URP でない | Graphics の設定で URP の資産を使う |
| ビルド対象の品質レベルが参照する URP 資産のどれかに、Deferred または Deferred+ の Renderer がある(使っていなくても止まる) | その Renderer を Forward+ か Forward にする。またはその品質レベルをビルド対象から外す |
| URP 資産の Renderer の一覧に、`Assets/Developer` か `Assets/Omni/Experimental` の Renderer がある | 一覧から外す |
| RadialCamera のカメラの Renderer を解決できない、2D Renderer である、Universal Renderer でない | Forward か Forward+ の Universal Renderer を使う。2D は RadialCamera の無い別のカメラで描く |
| 有効な SSAO があり、Omni 版の SSAO につながっていない | Omni Manager で対数レンダリングを適用する。対応が必要なら上部の通知を確認する |
| Screen Space Shadows の Renderer Feature が有効で、Omni 版につながっていない | 同じく接続する |
| Camera MotionVectors の共有シェーダーが Omni 版でない | Omni Manager で対数レンダリングを適用する。対応が必要なら上部の通知を確認する |
| Render Objects の上書きの Material やシェーダーが Scene BRG と両立しない | エラーの理由に従って上書きを直す |
| URP Global Settings の Strip Unused Variants が無効 | 有効にする |
| BatchRendererGroup Variants を Keep All にできない(Omni はScene BRG を含むビルドの間だけ Keep All にして、後で戻す) | Project Settings > Graphics の BatchRendererGroup Variants を Keep All にする |
| 1 つのシェーダーの Pass・stage の variant が 65,536 を超える、またはビルド全体の合計が 500,000 を超える | 品質レベルの間で、variant に効く設定をそろえる([性能の特性とベンチマーク](performance.md)) |

Camera MotionVectors と SSAO は、対数への切替が自動でつなぎます。URP の標準でない値が設定されていた場合は上書きしないので、手でつなぎます。

#### シェーダーと Scene

| 条件 | 直し方 |
| --- | --- |
| 変換エラーの診断表示が元に戻されていない | Omni Manager で「標準レンダリング」を選んで元に戻す |
| ビルド前の準備で、変換保証の判定が「変換不能」の系統がある | Console の `[OmniShaderGen]` で外れた目印を見て、パッケージを規約の範囲の版にする([シェーダーの解析・変換・注入](shader-conversion.md)) |
| ビルドする Scene か Resources が、無くなった対数版の Shader か、Omni が作る Material の複製を参照している | Build Settings からビルドし直す。同じ GUID で作り直される。`BuildPipeline.BuildPlayer` を直接呼ぶときは、その前に `OmniRadialBuildPreparation.Prepare()` を呼ぶ。それでも止まるときは、元の Material が無いので、別の Material を割り当てる |
| ビルドする Scene か Resources の VFX の対数用の写しが無い、古い、または検査に落ちた | Console の理由を見て元の VFX を直し、Build Settings からビルドし直す。`BuildPipeline.BuildPlayer` を直接呼ぶときは、その前に `OmniRadialBuildPreparation.Prepare()` を呼ぶ([VFX Graph](../02_UserGuide/vfx-graph.md)) |
| 有効な RadialCamera を含む Scene と、DOTS の SubScene を含む Scene を同じ Player に入れる | 別の Player に分ける。0.1 は DOTS／Entities Graphics の描画を対数の対象にしない |
| `OmniLightProbeSpaceRequirement` を置いた Root で、Light Probe の空間の約束が満たされない | Root の Omni Light Probe Space を確かめ直す([Light Probe](../02_UserGuide/light-probes.md)) |
| `OmniAdaptiveProbeVolumeSpaceRequirement` を置いた Root で、APV の空間の約束が満たされない | Root の APV の空間の部品を確かめる |
| 対数を使わないと判定したビルドで、処理した Scene が有効な RadialCamera を持っていた | Scene の RadialCamera を確かめる。判定の外の Scene は改めて判定して止める |

### 対数レンダリングへの切替で止まるもの

| 種類 | 例 | 結果 |
| --- | --- | --- |
| DOTS／Entities Graphics | 読み込んだ Scene に SubScene、または Entities Graphics の描画 Entity がある | Scene・Material・Camera に触れる前に止まる |
| 比較用の Scene | 比較用の Scene が開いている | 触れる前に止まる。閉じてから適用する |
| VFX の準備の失敗 | VFX の対数用の写しを用意できない | Scene を変える前に止まる |
| Material の準備が通らない | 生成やコンパイルの失敗で、準備の計画が成り立たない | Camera と Material を変える前に止まる |
| Decal Projector の Material を変換できない | 変換前の Decal は、Omni の深度では位置のずれた絵を出す | Scene を変える前に止まる |
| ほかの Material を変換できない | 対数のシェーダーが無い、生成やコンパイルに失敗した | そのスロットだけを診断表示にして、切替は「変換エラー・診断表示中」で完了する |

診断表示は、黄色と黒の斜めの縞に赤い × の模様です。元の Material の参照は残り、「標準レンダリング」で元に戻せます。物理の照明データを注入できない Lit の経路は、変換の失敗として扱います。

### 描画で描かないもの

| 対象 | 描かない条件 | 表示 |
| --- | --- | --- |
| Logical Transform の下の Renderer | 写像するカメラで、Material が Radial に対応しない | 描かない。Omni Manager で生成・適用する |
| Logical Transform の下の 2D の Renderer | RadialCamera が有効なカメラ | そのカメラでだけ描かない |
| 原点から遠い VFX | Radial でないカメラ、影、Decal の出力 | 描かない |
| Camera MotionVectors | 最初のフレーム、または前のフレームの情報が無い | 速度を 0 にする |
| Scene BRG | Forward の Renderer で描くカメラがある | Scene BRG を使わず、通常の Renderer で描く |
| Scene BRG | BRG 用の Material の準備に失敗した | 成功するまで Renderer を引き受けない |
| Scene BRG | 常駐する物の Bounds が有限でない | 描画を止める(内部の故障として扱う) |
| 原点から遠い Point／Spot Light | カメラが光の範囲の外にあり、遠くの物だけを照らす | 照らさない。検査で知らせる |

### Picking と入力

Scene View の Picking は、結果を `Hit`、`Miss`、`Unavailable` の 3 つに分けます([Picking と選択](picking.md))。

- 選択の解除を求めるのは、修飾キーの無い実際の `Miss` だけです。
- `Unavailable`、UI の上の入力、修飾キー付きの `Miss` では、選択を解除しません。
- ホバーの表示を作れなかったときは `Unavailable` として、輪郭を出しません。
- 中ボタンのドラッグは、`Unavailable` では始めません。

### すべて描く側へ倒すもの(Fail Open)

- 写像するカメラの描画、影、Picking、選択の輪郭では、Scene BRG はカリングの平面で物を外しません。写像後の位置を平面で判定できないためです。写像しないカメラだけが、Unity の平面で外します。
- ハードウェアの Near は、論理 Near より奥を切らない側へ倒します([View Scale と Near・Far](view-scale-and-clipping.md))。
- 2 つの論理の殻(距離の範囲)の比べ方が計算の失敗で決まらないときは、見える側として扱います。
- 写像するカメラで物理 Bounds を使うと表示が欠けるおそれがある場合は、写像後の位置を含む保守的な箱を使います。Forward で物理範囲を使える条件は[Renderer の Bounds](rendering-pipeline.md)を参照してください。

## 実装の式

該当なし。このページは方針と条件の一覧で、式を持ちません。

## 限界

- 対応の対象外の Windows の Direct3D 11 と、対応を確かめていない環境(macOS の Metal、Linux の Vulkan など)では、ビルドは止めません。描画が正しいことは確かめていません([対応環境](../00_Overview/requirements.md))。
- Fail Closed は、確かめられる条件だけを止めます。検査をすべて通っても、すべての Scene で見た目が正しいことの証明にはなりません。
- 止まった理由は、ビルドのエラー、Console、Omni Manager の上部に出ます。Scene View で選べない理由は、今は画面に出ません。

## 根拠にしたソース

| 内容 | ファイル | 関数・定数 |
| --- | --- | --- |
| ビルド対象と Graphics API の検査 | `Assets/Omni/Core/Editor/Build/OmniBuildTargetCapabilityValidator.cs` | `TryValidate` |
| URP の必須、Deferred、開発用 Renderer、2D Renderer、SSAO、Screen Space Shadows、Camera MotionVectors、Render Objects の検査 | `Assets/Omni/Core/Editor/Build/OmniForwardRenderingPathValidator.cs` | `OnProcessScene`、`TryValidateBuildTargetRenderers`、`DescribeDevelopmentRenderers`、`ValidateCamera` |
| Strip Unused Variants、診断表示、BatchRendererGroup Variants、variant の上限 | `Assets/Omni/Core/Editor/Build/OmniShaderBuildPolicy.cs` | `TryValidateStripSetting`、`TryValidateNoDiagnosticState`、`TryValidateBrgStrippingSetting`、`PerStageLimit`(65536)、`TotalLimit`(500000) |
| 対数を使うビルドの判定 | `Assets/Omni/Core/Converter/OmniBuildRadialScope.cs` | `IsStandardPlayerBuild` |
| ビルド前の準備と「変換不能」での停止 | `Assets/Omni/Core/Editor/Build/OmniRadialBuildPreparation.cs` | `Prepare` |
| DOTS の検査 | `Assets/Omni/Core/Editor/Build/OmniDotsRadialGuard.cs` | `TryValidateLoadedScenesForRadial` |
| VFX の写しの検査 | `Assets/Omni/Core/Converter/RadialVfxBuildValidator.cs`、`OmniVfxCopyInspector.cs` | — |
| 切替の前の検査、診断表示での完了 | `Assets/Omni/Core/Editor/Manager/RadialRenderingSwitch.cs` | `TrySwitchToRadial`、`SwitchOutcome.CompletedWithConversionErrors`、`DescribeUnconvertibleDecalMaterials` |
| Scene BRG のカリングと故障 | `Assets/Omni/Core/Runtime/BatchRendering/RadialSceneBatchBackend.Culling.cs` | `ShouldFailOpenCullingView`、`EnterFatalFault` |
| 論理の殻の比べ方 | `Assets/Omni/Core/Runtime/Render/RadialShellPolicy.cs` | `RadialShellRelation` |
| Light Probe・APV、Screen Space Shadows、Motion Vectors、遠い光の約束 | `DevelopmentDocs/OmniUniversalInvariants.md` | 「描画と照明」「BRG とキャッシュ」 |
| 利用者から見える症状と対処 | `Assets/Omni/Core/Documentation/KnownBehaviours.md` | 項目 1、2、6、7、14〜16 |

## 関連

- [ビルド(ユーザーガイド)](../02_UserGuide/build.md): ビルドの手順
- [ビルドと対応環境のトラブルシューティング](../Support/Troubleshooting/build-and-platform.md): 止まったときの直し方
- [表示されないときのトラブルシューティング](../Support/Troubleshooting/not-visible.md): 描かれない物の調べ方
- [数値と幾何の限界](limits.md): 止まらないが崩れる場合の限界
