# Omni 0.2.0 計画

Omni 0.2.0で製品化する計画項目を、このフォルダーに集約します。
受入済みの0.1.0内容や長期の未確定案は、このフォルダーへ混ぜません。

## 0.2.0対象

| ID | 内容 | 設計・作業書 |
| --- | --- | --- |
| CONV-VERSION-001 | Unity／URPの版別変換器の独立化と安全停止 | [VersionedConverterIsolation.md](VersionedConverterIsolation.md) |
| RENDER-EG-001 | Entities Graphicsネイティブ描画への接続 | [OmniEntitiesGraphicsIntegration.md](OmniEntitiesGraphicsIntegration.md) |
| RENDER-SRPB-001 | 非DOTS Radial ShaderのSRP Batcher互換 cbuffer配置 | [SRPBatcherCbuffer.md](SRPBatcherCbuffer.md) |
| LIGHT-PROBE-SPACE-001 | Radial対応の焼成空間とLight Probeの統合 | [LightProbeSpace.md](LightProbeSpace.md) |
| DOTS開発環境切替 | 開発環境でDOTSの対数切替とPlayer Buildを許可する設計 | [DotsRadialDevelopmentSwitch.md](DotsRadialDevelopmentSwitch.md) |
| Burst移行の準備 | 重い計算を値だけの核に分け、将来Burst・DOTSへ移せる形にそろえる規約と対象 | [BurstReadyCores.md](BurstReadyCores.md) |
| Earth2(設計済み・未実装) | 宇宙から地上まで切れ目なく 60 fps で飛べる、高さの式で描く別の地球の場面 | [Earth2Design.md](Earth2Design.md) |

## 完了条件

- 各項目の実装、テスト、実機受入、既知制限を分けて記録する。
- 受入できていない項目を実装済み、合格済みに変更しない。
- 0.2.0の公開項目は合格した証跡と対応環境へ結び付ける。
- 完了項目は [../../../CHANGELOG.md](../../../CHANGELOG.md)へリリース変更として移す。

## 現在の入口

- 未解決事項は [../../CurrentWork.md](../../CurrentWork.md)に残し、0.2.0の項目はこのフォルダーへリンクする。
- 共通の不変条件は [../../OmniUniversalInvariants.md](../../OmniUniversalInvariants.md)を参照する。
- 検証手順は [../../Verification.md](../../Verification.md)を参照する。
