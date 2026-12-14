# Visual Effect Graph 17.6.0 Learning Templates（コーパス ID: `vfx`）

## 1. 概要・対象シーン

- **公式プロジェクト**: Unity 公式 `com.unity.visualeffectgraph` 17.6.0 Learning Templates（全 2 シーン: URP 1 / HDRP 1）

| コーパス ID | シーンパス | 前回整理 | 現行/追跡の状況 | 備考・対象外理由 |
| --- | --- | --- | --- | --- |
| `vfx` | `Assets/Samples/Visual Effect Graph/17.6.0/VFXLearningTemplates/Scenes/HDRP_VFX_Learning_Templates.unity` | 未実行 | 対象外 | HDRP sample outside URP support |
| `vfx` | `Assets/Samples/Visual Effect Graph/17.6.0/VFXLearningTemplates/Scenes/URP_VFX_Learning_Templates.unity` | 未実行 | 判定不能（標準撮影） | 標準工程が停止したため画像判定を実行できなかった |

## 2. 再インポート時の注意点・必須手順

- **HDRP シーンの除外**: `HDRP_VFX_Learning_Templates.unity` は HDRP 専用で欠落スクリプト 10 件が出るため、URP 対象外として除外します。
- **Play Mode 遷移タイムアウトと TAA 履歴の固定**:
  - Omni Core 導入直後の Play Mode 遷移が最大約 142.7 秒（導入前 4.6 秒）へ延び、旧 75 秒期限でタイムアウトした事例があります。受入ハーネスでは「Play Mode 開始後」から 75 秒を計測するよう更新済みです。
  - `URP_VFX_Learning_Templates.unity` は TAA 履歴と位相を揃えて撮影する必要があります（表示寄与 8,128 画素を確認）。

## 3. 保証できた範囲

- **標準撮影（URP 1 シーン）**: 正式ハーネスの 6 フレームで標準再現性・表示寄与（8,128 画素）・非表示→再表示の完全一致を確認済み。
- **関連 VFX 検証（別試験）**: `DecalParticles`（2.5 秒・150 フレーム）では初回・再変換・標準復元・再適用すべて機械合格（RGB `>16` = 19 / 40 / 0 / 40 px、生存粒子 201 一致）。また Fantasy の Six-Way Smoke 競合修正（`OMNIVFXPHYSICALDEPTH0`/`OMNIVFXDEPTHEXPONENT0`, schema 12）は C# 20 試験合格済み。

## 4. 既知の不具合・限界・未検証

- **`URP_VFX_Learning_Templates.unity` の対数化・復元・Windows Player**: 更新済みハーネスおよび最新統合候補での対数 4 工程と Windows Player 正式採点は未完了（台帳上は「判定不能（標準撮影）」）。
- **Core 導入後の Play Mode 遷移遅延（142.7 秒）**: 直接原因は未確定。

## 5. 関連証跡

- 全体台帳: `TestResults/SceneParity-20261208/29サンプル.md` / `251シーン受入台帳.csv`
- 外部検証プロジェクト導入契約: [ExternalVerificationProjects.md](../ExternalVerificationProjects.md)
