---
spec_id: OMNI-SEP-53
parent_id: OMNI-SEP-05
content_status: 提案
implementation_status: 未着手
verification_status: 未実施
---

# 変換器、Manager、周辺機能の分割

[Omni 分離案](../README.md)　／　上位　[既存の Unity シーンへ対数描画を導入する](概要.md)

[変換器と変換済みシェーダーの版別管理](04_変換器とシェーダーの版別管理.md) が版別の基準と製造経路を定める。Terrain と SpeedTree は Radial の対応機能。VFX は任意で、[版別変換と差分の検証](../08_テスト/06_版別変換と影響範囲.md) では未導入時の基本変換も確認する。

## 収録先の案

| 現行 | 置き場と作業 |
|---|---|
| Omni.VersionedConversion、Omni.Converter、Omni.ActiveShaderConverter | R の Editor。版別選択、生成元、復元に必要な共通処理を残す。URP 版の候補が 0 または複数なら変更前に停止し案内 |
| Omni.Editor、Omni.Manager | L Inspector、R 変換・復元、LR の Gizmo／入力連携へ分割。BRG 専用の検査・画面は BRG 拡張へ移す。共通画面の各セクションは拡張が自分で登録し、Manager から全機能を直接参照しない |
| VFX、Shader Graph | R の VFX 変換と O の VFX 表現を別拡張にする。Graph の標準対応は R に維持。VFX 固有のメニュー、検査、Inspector、テンプレートも一緒に移す |
| Observer、Toggle | 基本観察と切替は BRG と同じ P2 付属の Radial.Extensions に別 asmdef で収録。P1 から Manager の直接参照を外し、L を使うリグだけ LR 側へ |
| Cinemachine 連携 | Radial の任意拡張。Unity Cinemachine と基本 Observer に依存。専用デモは Samples。Input System 固有操作も切り分け、Experimental を要求しない |
| Omni.Sequencer.Runtime、Celestial.Core、Units | 精密キー再生を L ＋ Timeline へ。旧 ID の扱いは [旧 Core、Experimental、Timeline を壊さない移行](../07_配布と移行/02_既存資産と復旧.md)。天体計算の値部分は N を使う独立候補。天体の表示と操作は使用する製品側へ |
| Omni.Editor.Entities、DOTS | 現行の検出と拒否を維持。将来の配置は [ハンドラ、Jobs、GPU の実行境界](../06_空間と表現/03_新VGVO/02_データとDOTS.md)。テストやサンプルを同梱しただけで対応済みにしない |

## 変換と復元を通す順番

1. 対象 Unity、解決済み URP、品質別 Renderer、Graphics API、機能、元の所有者を事前検査。[現行の対応制限](../../../DevelopmentDocs/OmniUniversalInvariants.md)を保持する。未対応の Renderer、Shader Model、他人の生成物には変更を加えない。
2. 生成元、include、変換器、`ProjectSettings/Omni/Generated.manifest.json`、アセットの GUID と fileID を記録して変換。パッケージは読み取り専用を前提とし、出力を利用側の所定位置へ置く。
3. 再実行、復元、再変換で GUID、Scene 参照、RenderQueue、Keywords、Pass、プロパティ、元 Shader、Renderer Feature を照合する。途中失敗時は自分が変更した分だけ復元。別の所有者の差分は停止・報告。
4. 拡張未導入の検査と、拡張ありの変換を別々に試す。VFX などの変換済み資産が残る状態での拡張削除は、先に復元対象を表示する。Editor での復元と Player の描画切替を区別する。
