---
id: "api.type.Omni.Logical.PoseBake"
generated: true
description: "固定の演出の姿勢を、等間隔の時刻のサンプル列として Logical のまま焼いたアセットです。"
---
# PoseBake

<!-- 自動生成(Documentation/Tools/ApiGenerator)。手で直さない。説明は _notes/Omni.Logical.PoseBake.md に書く。 -->

| | |
| --- | --- |
| 種類 | クラス |
| 名前空間 | `Omni.Logical` |
| アセンブリ | `Omni.Sequencer.Runtime` |
| ソース | `Assets/Omni/Core/Runtime/Sequencer/Logical/PoseBake.cs` |
| 継承・実装 | `ScriptableObject` |

```csharp
public sealed class PoseBake : ScriptableObject
```

固定の演出のカメラと光源の姿勢を、等間隔の時刻のサンプル列として Logical のまま焼いた ScriptableObject です。位置などの空間の値は、固定小数点の raw の値のまま保存し、`float` や `double` にしません。`double` を使うのは時刻（最初のサンプルの時刻と間隔）だけです。

- Omni 0.1 には、`PoseBake` を作る Editor の画面やメニューはありません。[PoseBakeChannel](./pose-bake-channel.md) にサンプルを書き、`SetData` で設定して、スクリプトで Asset として保存します。
- 再生は Timeline の [PoseBakeTrack](./pose-bake-track.md) と [LightBakeTrack](./light-bake-track.md) が行います。再生の毎フレーム、`TryValidate` で、そのまま使えるかを確かめます。

作り方と再生の規則は [Sequencer と Pose Bake](../../../../02_UserGuide/sequencer.md) を見てください。

## しくみ

<iframe class="omni-interactive" src="../../../../../Shared/Interactive/api-map/index.html?area=sequencer&amp;type=pose-bake" title="このページが働く場所の図" loading="lazy" height="360"></iframe>

[図を別のタブで開く](../../../../../Shared/Interactive/api-map/index.html?area=sequencer&type=pose-bake)

## Inspector の項目

- **Format Version** (`m_FormatVersion`、`int`)  
  データの形式の版です。`SetData` が `CurrentFormatVersion` を記録します。
- **Total Bits** (`m_TotalBits`、`int`)  
  焼いたときの Logical の固定小数点の総ビット数です。`SetData` が記録します。
- **Fractional Bits** (`m_FractionalBits`、`int`)  
  焼いたときの Logical の固定小数点の小数部のビット数です。`SetData` が記録します。
- **Rotation Fractional Bits** (`m_RotationFractionalBits`、`int`)  
  焼いたときの回転の固定小数点の小数部のビット数です。`SetData` が記録します。
- **Scene Guid** (`m_SceneGuid`、`string`、既定値 `""`)  
  焼いた Scene の Asset の GUID です。
- **Source Guid** (`m_SourceGuid`、`string`、既定値 `""`)  
  焼いたシーケンス（Timeline のアセット）の GUID です。
- **Source Content Hash** (`m_SourceContentHash`、`string`、既定値 `""`)  
  焼いたときのシーケンスの内容と配置のハッシュです。焼いた後の変更を見つけるために使います。
- **Baked Utc** (`m_BakedUtc`、`string`、既定値 `""`)  
  焼いた時刻の文字列です（ISO 8601、UTC を想定）。診断の表示用で、照合には使いません。
- **Start Time Seconds** (`m_StartTimeSeconds`、`double`)  
  最初のサンプルの時刻（秒）です。シーケンスの時刻で表します。
- **Sample Interval Seconds** (`m_SampleIntervalSeconds`、`double`)  
  サンプルの間隔（秒）です。
- **Sample Count** (`m_SampleCount`、`int`)  
  サンプルの数です。すべてのチャンネルが同じ数のサンプルを持ちます。
- **Target Ids** (`m_TargetIds`、`string[]`、既定値 `Array.Empty<string>()`)  
  注視対象の安定した ID の表です。チャンネルの注視対象の索引は、この表を指します。
- **Channels** (`m_Channels`、`Omni.Logical.PoseBakeChannel[]`、既定値 `Array.Empty<Omni.Logical.PoseBakeChannel>()`)  
  焼いたチャンネル（[PoseBakeChannel](./pose-bake-channel.md)）の配列です。

## 定数

### CurrentFormatVersion

```csharp
public const int CurrentFormatVersion =1
```

今の実装が読めるデータの形式の版です（現在 1）。`FormatVersion` がこの値と違うベイクは、`TryValidate` が `FormatVersionMismatch` で使えないと判定します。

## プロパティ

### FormatVersion

```csharp
public int FormatVersion { get; }
```

データの形式の版を返します。

### SceneGuid

```csharp
public string SceneGuid { get; }
```

焼いた Scene の Asset の GUID を返します。

### SourceGuid

```csharp
public string SourceGuid { get; }
```

焼いたシーケンス（Timeline のアセット）の GUID を返します。

### SourceContentHash

```csharp
public string SourceContentHash { get; }
```

焼いたときのシーケンスの内容と配置のハッシュを返します。

### BakedUtc

```csharp
public string BakedUtc { get; }
```

焼いた時刻の文字列を返します。

### StartTimeSeconds

```csharp
public double StartTimeSeconds { get; }
```

最初のサンプルの時刻（秒）を返します。

### SampleIntervalSeconds

```csharp
public double SampleIntervalSeconds { get; }
```

サンプルの間隔（秒）を返します。

### SampleCount

```csharp
public int SampleCount { get; }
```

サンプルの数を返します。

### EndTimeSeconds

```csharp
public double EndTimeSeconds { get; }
```

最後のサンプルの時刻（秒）を返します。`StartTimeSeconds + SampleIntervalSeconds × (SampleCount − 1)` です。サンプルが無いときは `StartTimeSeconds` を返します。

### TargetIds

```csharp
public string[] TargetIds { get; }
```

注視対象の ID の表を返します。返すのは内部の配列そのものです。

### Channels

```csharp
public Omni.Logical.PoseBakeChannel[] Channels { get; }
```

チャンネルの配列を返します。返すのは内部の配列そのものです。

## メソッド

### SetData

```csharp
public void SetData(string sceneGuid, string sourceGuid, string sourceContentHash, string bakedUtc, double startTimeSeconds, double sampleIntervalSeconds, int sampleCount, string[] targetIds, Omni.Logical.PoseBakeChannel[] channels)
```

焼いた結果を設定します。焼く処理から呼びます。照合の情報、時刻、ID の表、チャンネルを設定し、同時に今の形式の版（`CurrentFormatVersion`）と固定小数点の構成（`Precision` の総ビット数、小数部のビット数、回転の小数部のビット数）を記録します。`targetIds` と `channels` が `null` なら空の配列にします。値の検証はしません。

### TryGetChannel

```csharp
public bool TryGetChannel(string targetPath, out Omni.Logical.PoseBakeChannel channel)
```

対象のパス（`PoseBakeChannel.TargetPath`）が一致するチャンネルを探します。比較は大文字小文字を区別します。見つからなければ `false` を返し、`channel` は `null` です。

### TryGetTargetId

```csharp
public bool TryGetTargetId(int index, out string targetId)
```

索引から注視対象の ID を引きます。索引が範囲の外なら `false` を返し、`targetId` は `null` です。

### TryValidate

```csharp
public bool TryValidate(string expectedSceneGuid, string expectedSourceGuid, string expectedContentHash, out Omni.Logical.PoseBakeRejection rejection)
```

このベイクをそのまま使えるかを確かめます。使えないときは `false` を返し、最初に見つかった理由を `rejection` に入れます。確かめる順は、形式の版（`FormatVersionMismatch`）、固定小数点の構成（`PrecisionMismatch`）、Scene（`SceneMismatch`）、シーケンス（`SourceMismatch`）、内容のハッシュ（`ContentHashMismatch`）、サンプル（`EmptySamples`）です。期待する値が空の項目は照合しません。サンプルは、数と間隔が正であることと、すべてのチャンネルのサンプル数が一致し配列の長さが正しいことを確かめます。固定小数点の構成は実行時や設定では変わりませんが、構成の違う Omni の版で焼いたベイクは、焼き直すまで使えません。

---

<small>Omni 0.1.0 のソースから自動で作ったページです。</small>
