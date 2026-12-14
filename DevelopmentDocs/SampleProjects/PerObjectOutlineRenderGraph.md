# Per-Object Outline RenderGraph（コーパス ID: `outline`）

## 1. 概要・対象シーン

- **サンプル概要**: URP RenderGraph を用いたオブジェクト単位アウトライン描画サンプル（`Assets/ThirdParty/PerObjectOutlineRenderGraph/Scenes/SampleScene.unity`、1 シーン）

| コーパス ID | シーンパス | 前回整理 | 現行/追跡の状況 | 備考・対象外理由 |
| --- | --- | --- | --- | --- |
| `outline` | `Assets/ThirdParty/PerObjectOutlineRenderGraph/Scenes/SampleScene.unity` | 不合格 | 合格（人間確認） | 標準との画像比較で許容画素数を超過した |

## 2. 再インポート時の注意点・必須手順

- **再インポート時の原本修正**: 不要。
- **検証手順の注意点**: 輪郭 Renderer Feature の「表示 → 非表示 → 再表示」対照（標準 37,220 px / 対数 37,219 px 作用、再表示で全 RGB 一致）を含め、球・立方体の内部漏れ、外周、手前物体による遮蔽をすべて確認します。

## 3. 保証できた範囲

- **Editor（Unity 6000.6.8f1 / URP 17.6.0）**:
  - 不透明面と独自マスクの深度計算を統一した正規再生成により、RGB `>16` が **27,420 → 101 画素**（上限 230 画素以内）へ改善。変換・再変換・再適用が各 101 画素、標準復元は **0 画素**。
  - 残った 101 画素でも標準とステンシル値が一致することを確認済み。

## 4. 既知の不具合・限界・未検証

- **境界 6 画素の `max ΔE00` 超過**: 輪郭をオフにしても同じ座標で 118 画素が残り、球と背後物体の重なり付近の 6 画素が `max ΔE00 = 18.60`（上限 12.79 超過）。輪郭合成前の形状／深度境界に起因する残差。
- **統合候補での正式再測定・Windows Player**: 未完了。

## 5. 関連証跡

- 全体台帳: `TestResults/SceneParity-20261208/29サンプル.md` / `251シーン受入台帳.csv`
- 外部検証プロジェクト導入契約: [ExternalVerificationProjects.md](../ExternalVerificationProjects.md)
