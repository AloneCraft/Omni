# URP Renderer Shader User Value Samples（コーパス ID: `rsuv`）

## 1. 概要・対象シーン

- **公式プロジェクト**: Unity 公式 URP 17.6.0 `Renderer Shader User Value Samples`（全 2 シーン: `Agora.unity`, `LookDev.unity`）

| コーパス ID | シーンパス | 前回整理 | 現行/追跡の状況 | 備考・対象外理由 |
| --- | --- | --- | --- | --- |
| `rsuv` | `Assets/Samples/Universal Render Pipeline/17.6.0/Renderer Shader User Value Samples/Scenes/Agora.unity` | 判定不能 | 判定保留 | Two Standard launches differ (16.3438%); time-varying or launch-dependent |
| `rsuv` | `Assets/Samples/Universal Render Pipeline/17.6.0/Renderer Shader User Value Samples/Scenes/LookDev.unity` | 判定不能 | 合格 | Two Standard launches differ (3.3902%); time-varying or launch-dependent |

## 2. 再インポート時の注意点・必須手順

- **`Agora.unity` の決定的初期化が必須（非決定性の抑制）**:
  - **症状**: 原本の `Agora` は 100 体のキャラクター（`BodyRSUV`）のアニメーション位相や乱数が起動ごとに揺らぐため、そのまま撮影すると標準同士でも画像が一致せず「判定不能」になります。
  - **必須手順**: `Tools/SampleProjectAcceptance/SampleRsuvInput.cs` の固定シード（`UnityEngine.Random.InitState(SampleRsuvInput.Seed)`）と `SampleRsuvInput.InitializeAgoraBody(body)` により全 100 体の初期状態を固定し、標準 2 回撮影で 100 体の個体状態が一致することを検証してください。
- **既承認の 1 画素許容**: `Agora` の 1 画素について、座標・撮影キー・両 RGB の完全一致条件で目視承認済み。

## 3. 保証できた範囲

- **Editor（Unity 6000.6.8f1 / URP 17.6.0）**:
  - 更新ハーネスで `Agora` の標準 2 回比較が 100 体状態一致・RGB `>16` = 12 画素で安定再現を確認。
  - 既承認 1 画素条件を反映した保存画像再採点で `Agora` の対数 3 工程（56 / 55 / 56 画素）および標準復元（0 画素）が合格。
  - `LookDev.unity` は全工程合格。

## 4. 既知の不具合・限界・未検証

- **髪の自己影・統合候補再測定・Windows Player**: 統合候補での `Agora` 標準 2 回再現・髪の自己影確認・Windows Player 正式受入が未完了。

## 5. 関連証跡

- 全体台帳: `TestResults/SceneParity-20261208/29サンプル.md` / `251シーン受入台帳.csv`
- 外部検証プロジェクト導入契約: [ExternalVerificationProjects.md](../ExternalVerificationProjects.md)
