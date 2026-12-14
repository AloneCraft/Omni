# Keijiro Duotone（コーパス ID: `duotone`）

## 1. 概要・対象シーン

- **外部プロジェクト**: Keijiro Takahashi 氏 `Duotone`（URP / Shader Graph / VFX Graph による二色シェーディングデモ、全 4 シーン: `Basic.unity`, `Color.unity`, `Statue.unity`, `VFX.unity`）
- **依存外部パッケージ**: `jp.keijiro.danish-statues`, `jp.keijiro.klak.lineargradient`, `jp.keijiro.klak.motion`, `jp.keijiro.metatex`, `jp.keijiro.noiseshader`, `jp.keijiro.shadergraphassets`, `jp.keijiro.vfxgraphassets`

| コーパス ID | シーンパス | 前回整理 | 現行/追跡の状況 | 備考・対象外理由 |
| --- | --- | --- | --- | --- |
| `duotone` | `Assets/Duotone/Basic.unity` | 合格 | 合格（人間確認） |  |
| `duotone` | `Assets/Duotone/Color.unity` | 合格 | 合格（人間確認） |  |
| `duotone` | `Assets/Duotone/Statue.unity` | 合格 | 合格（人間確認） |  |
| `duotone` | `Assets/Duotone/VFX.unity` | 合格 | 合格 |  |

## 2. 再インポート時の注意点・必須手順

- **再インポート時の注意点**: `Packages/manifest.json` に上記 `jp.keijiro.*` スコープ付きレジストリ依存が含まれていることを確認してください。スクリプトやシーン原本の改変は不要です。

## 3. 保証できた範囲

- **Editor（Unity 6000.6.8f1 / URP 17.6.0）**:
  - 前回正式および追跡計測の両方で **全 4/4 シーン合格**（追跡計測: 機械合格 1 + 人間確認合格 3）。
  - 標準復元・再変換・再適用で問題なしを確認。

## 4. 既知の不具合・限界・未検証

- **Windows Player**: 最新統合候補での正式 Windows Player 受入は未完了。

## 5. 関連証跡

- 全体台帳: `TestResults/SceneParity-20261208/29サンプル.md` / `251シーン受入台帳.csv`
- 外部検証プロジェクト導入契約: [ExternalVerificationProjects.md](../ExternalVerificationProjects.md)
