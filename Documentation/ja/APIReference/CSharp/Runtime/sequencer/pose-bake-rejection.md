---
id: "api.type.Omni.Logical.PoseBakeRejection"
generated: true
description: "焼いたサンプルを使えないと判断した理由です。"
---
# PoseBakeRejection

<!-- 自動生成(Documentation/Tools/ApiGenerator)。手で直さない。説明は _notes/Omni.Logical.PoseBakeRejection.md に書く。 -->

| | |
| --- | --- |
| 種類 | 列挙型 |
| 名前空間 | `Omni.Logical` |
| アセンブリ | `Omni.Sequencer.Runtime` |
| ソース | `Assets/Omni/Core/Runtime/Sequencer/Logical/PoseBakeRejection.cs` |

```csharp
public enum PoseBakeRejection
```

焼いたサンプルを使えないと判断した理由です。`PoseBake.TryValidate`、[PoseBakeSampler](./pose-bake-sampler.md)、ベイクの Track が返し、[BakePlaybackController](./bake-playback-controller.md) に集まります。使えないことは正常な動作の一部です（焼いたデータが無くても、利用者の側の代わりの計算で絵を出せます）。そのため、`bool` 1 つではなく、どの前提が崩れたのかを値で返します。

`TargetMoved`、`ObserverEyeRequired`、`UserCameraOverride` は、Omni の Track は自分では返しません。利用者が `BakePlaybackController.ExternalOverride` に設定して、焼いた姿勢の適用を止めるために使います。詳しくは [Sequencer と Pose Bake](../../../../02_UserGuide/sequencer.md) を見てください。

## しくみ

<iframe class="omni-interactive" src="../../../../../Shared/Interactive/api-map/index.html?area=sequencer&amp;type=pose-bake-rejection" title="このページが働く場所の図" loading="lazy" height="360"></iframe>

[図を別のタブで開く](../../../../../Shared/Interactive/api-map/index.html?area=sequencer&type=pose-bake-rejection)

## 値

| 名前 | 値 | 説明 |
| --- | --- | --- |
| `None` | `0` | 使えます。棄却していません。 |
| `MissingAsset` | `1` | Clip に `PoseBake` が設定されていません。サンプラーに `null` を渡したときも返します。 |
| `FormatVersionMismatch` | `2` | データの形式の版が、今の実装（`PoseBake.CurrentFormatVersion`）と違います。 |
| `PrecisionMismatch` | `3` | 焼いたときと今で、固定小数点の構成（総ビット数、小数部のビット数、回転の小数部のビット数）が違います。値の意味が変わるので、詰め直さずに棄却します。 |
| `SceneMismatch` | `4` | 焼いた Scene が、照合する Scene と違います。 |
| `SourceMismatch` | `5` | 焼いたシーケンス（Timeline）が、照合するシーケンスと違います。 |
| `ContentHashMismatch` | `6` | 内容のハッシュが違います。焼いた後に、シーケンスか配置が変わっています。 |
| `EmptySamples` | `7` | サンプルが無い、間隔が 0 以下、またはチャンネルの配列の長さが宣言と合いません。 |
| `TimeOutOfRange` | `8` | Track に、今の時刻で重みを持つ Clip がありません。焼いた範囲の外の時刻はこの理由にならず、端のサンプルで止まります。 |
| `ChannelUnavailable` | `9` | 指定した識別子のチャンネルが `PoseBake` にありません。 |
| `TargetUnresolved` | `10` | Track に書き込み先（`Omni.Logical.Transform` または `Light`）が bind されていません。 |
| `TargetMoved` | `11` | 焼いたときと今で、対象の位置が違います。`ExternalOverride` に設定して使います。 |
| `ObserverEyeRequired` | `12` | 観察の視点の差が必要です。焼いたデータは絶対的な Logical の座標なので使えません。`ExternalOverride` に設定して使います。 |
| `UserCameraOverride` | `13` | 利用者がカメラを操作したので、演出の姿勢で上書きできません。`ExternalOverride` に設定して使います。 |
| `InterpolationFailed` | `14` | Logical の値の復元、補間、または Unity の回転への変換に失敗しました。 |

---

<small>Omni 0.1.0 のソースから自動で作ったページです。</small>
