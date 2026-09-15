# Saturn デモ設計

## 範囲

Saturn デモは、決定論的なリング粒子、Logical／Radial 描画、BRG content provider、演出、音声・字幕、計測を一つの Scene で扱う。Scene、ScriptableObject、asset manifest、実装テストが現在の実装状態の根拠であり、本書は現在の構造と運用上の制約を記載する。

## データと時間

- `SaturnShowDefinition` と関連する ScriptableObject がショー、リング、演出、音声、字幕の設定を所有する。
- `SaturnSequenceTime`、`SaturnSequenceEvaluator`、`SaturnOrbitEvaluator` が Mission 時間とシーケンス評価を担当する。
- `SaturnParticleGenerator` は入力定義と seed から同じ粒子状態を再構成できる決定論的な生成を行う。生成済みの表示値を新しい正本にしない。

## リングと描画

- Macro ring と Meso ring は、定義・時間・カメラ条件に従って粒子群を構成する。
- `SaturnRadialBatchContentProvider` は BRG 用の内容を供給する。resident 状態、culling mode、visible packet は Logical／描画キャッシュの所有権を守る。[Omni Render Cache Coherency](OmniRenderCacheCoherencyArchitecture.md) を参照する。
- `SaturnRingResidencyMode` と `SaturnRingCullingMode` は、負荷を下げるための表示条件であり、Logical の正本座標を変更しない。

## 演出と資産

- presentation はカメラ、caption、audio を同一の sequence time へ同期する。
- asset manifest は Scene が必要とする資産とライセンス検証の対象を明示する。第三者のライセンス・帰属・取得根拠はこの設計書へ複製しない。
- Performance benchmark は実行時の観測導線である。固定の過去値を永続的な合格閾値として扱わない。

## 確認

決定論、content provider、presentation、GPU、Play Mode の確認は Saturn の対応テストと `Tools/Invoke-OmniOpenEditorCommand.ps1` の `run-saturn-editmode-tests`、`run-saturn-playmode-tests`、`run-saturn-gpu-tests` を利用する。実行証拠の規則は [Verification](../Verification.md) を参照する。

## 未決定事項

日本語クレジットの表示に必要なフォントとライセンスの選択は [CurrentWork](../CurrentWork.md) の UB-012 を正本とする。
