# Unity URP 3D Sample Template（コーパス ID: `base`）

## 1. 概要・対象シーン

- **公式プロジェクト**: Unity 公式 URP 3D Sample Template（`Assets/Scenes/{Cockpit,Garden,Oasis,Terminal}`）
- **導入パッケージ**: URP 17.6.0、Cinemachine、Input System、Splines、VFX Graph、IET Framework
- **開発リポジトリでの位置づけ**: 開発用 Omni プロジェクトにも既定パスへ直接導入済み（配布パッケージ対象外、[ExternalVerificationProjects.md](../ExternalVerificationProjects.md) 参照）。

| コーパス ID | シーンパス | 前回整理 | 現行/追跡の状況 | 備考・対象外理由 |
| --- | --- | --- | --- | --- |
| `base` | `Assets/Scenes/Cockpit/CockpitScene.unity` | 合格 | 合格 |  |
| `base` | `Assets/Scenes/Cockpit/Scenes/ShipSetup.unity` | 合格 | 合格 |  |
| `base` | `Assets/Scenes/Garden/GardenScene.unity` | 合格 | 合格 |  |
| `base` | `Assets/Scenes/Oasis/OasisScene.unity` | 不合格 | 合格 | 標準との画像比較で許容画素数を超過した |
| `base` | `Assets/Scenes/Terminal/TerminalScene.unity` | 合格 | 不合格 |  |

## 2. 再インポート時の注意点・必須手順

- **既定パスの維持**: `Assets/Scenes/{Cockpit,Garden,Oasis,Terminal}`、`Assets/SharedAssets`、`Assets/Settings`、`Assets/Tree_Textures`、`Assets/Tutorials`、`Assets/Tree.prefab` は移動せず既定パスと GUID を維持します。
- **OpenGL 用品質レベル参照（元ファイル未変更）**: テンプレート付属の `Assets/SharedAssets/Scripts/Runtime/QualityInitialization.cs` は OpenGL 時に品質レベル `"PC Low"` へ切り替えますが、Omni 開発環境では `"PC Low"` を削除済みであり OpenGL も対象外です（外部元ファイルのため変更しません）。
- **固定時刻での撮影**: `TerminalScene` は時刻差で画面が変動するため、受入ハーネスではシェーダー時刻 1 秒を固定して `ScreenCamera` / `MainCamera` を撮影します。

## 3. 保証できた範囲

- **Editor（Unity 6000.6.8f1 / URP 17.6.0、640×360）**:
  - `CockpitScene` / `ShipSetup` / `GardenScene` / `OasisScene` の 4 シーンが直接隔離の正式試行（`s668-877d7f5d4f-direct`）で合格。
  - `OasisScene` は署名済み候補 `877d7f5d...` の 6 工程で 1 秒 41 画素 / 2 秒 47 画素、水面・右奥 0 画素、標準復元 0 画素を確認。
  - `TerminalScene` はシェーダー時刻 1 秒固定の個別対照で `ScreenCamera` 0 画素 / `MainCamera` 1 画素（最大 ΔE00 = 7.06 ≤ 12.79）、標準復元 0 画素を確認。
- **標準復元・再変換・再適用**: 全 5 シーンで復元一致を確認済み。

## 4. 既知の不具合・限界・未検証

- **`TerminalScene` の正式再測定**: 固定時刻ハーネス適用後の統合・署名済み最終候補での正式再測定および Windows Player 正式受入は未完了。
- **反射プローブ Far 拡張による `Oasis` 回帰注意**: 反射プローブ Far を広げた試作候補（`74c92419...`）では `Oasis` の左側領域が `41 → 417 px` / `47 → 429 px` へ悪化した履歴があるため、Reflection Probe の Far・投影変更時は `OasisScene` の回帰確認が必須です。

## 5. 関連証跡

- 全体台帳: `TestResults/SceneParity-20261208/29サンプル.md` / `251シーン受入台帳.csv`
- 外部検証プロジェクト導入契約: [ExternalVerificationProjects.md](../ExternalVerificationProjects.md)
