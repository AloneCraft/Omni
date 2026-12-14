# Volumetric Fog Tests（コーパス ID: `volumetric`）

## 1. 概要・対象シーン

- **サンプル概要**: URP ボリューメトリック霧検証プロジェクト（全 2 シーン: `VolumetricFog_Orthographic.unity`, `VolumetricFog_Perspective.unity`）

| コーパス ID | シーンパス | 前回整理 | 現行/追跡の状況 | 備考・対象外理由 |
| --- | --- | --- | --- | --- |
| `volumetric` | `Assets/VolumetricTests/Scenes/VolumetricFog_Orthographic.unity` | 合格 | 合格 |  |
| `volumetric` | `Assets/VolumetricTests/Scenes/VolumetricFog_Perspective.unity` | 不合格 | 合格 | 標準との画像比較で許容画素数を超過した |

## 2. 再インポート時の注意点・必須手順

- **再インポート時の原本修正**: 不要。
- **霧の実描画寄与の確認**: 霧の有無で画面が変わらない誤合格を防ぐため、対数化後に霧だけを無効化→再表示する対照（透視 181,373 px / 正投影 177,915 px 変化、再表示で全 RGB 一致）を必須とします。

## 3. 保証できた範囲

- **Editor（署名済み候補 `877d7f5d...`、6 工程）**:
  - `VolumetricFog_Orthographic`・`VolumetricFog_Perspective` ともに標準との RGB `>16` = **0 画素**（透視は前回 75,023 画素から 0 画素へ改善、全画面最大成分差は透視 8 / 正投影 2）。
  - 霧無効化→再表示の往復で実描画寄与と完全復帰を確認済み。

## 4. 既知の不具合・限界・未検証

- **Windows Player**: 正式 Windows Player での霧あり・無効・復帰対照は未完了。

## 5. 関連証跡

- 全体台帳: `TestResults/SceneParity-20261208/29サンプル.md` / `251シーン受入台帳.csv`
- 外部検証プロジェクト導入契約: [ExternalVerificationProjects.md](../ExternalVerificationProjects.md)
