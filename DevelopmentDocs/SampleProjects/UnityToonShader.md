# Unity Toon Shader 0.15.1-preview (URP)（コーパス ID: `toon`）

## 1. 概要・対象シーン

- **公式プロジェクト**: Unity 公式 `com.unity.toonshader` 0.15.1-preview URP サンプル（全 18 シーン: `AngelRing`, `KageBall`, `MirrorTest`, `UnityChan` 系等）

| コーパス ID | シーンパス | 前回整理 | 現行/追跡の状況 | 備考・対象外理由 |
| --- | --- | --- | --- | --- |
| `toon` | `Assets/Samples/Unity Toon Shader/0.15.1-preview/URP/Scenes/AngelRing/AngelRing.unity` | 未実行 | 初回計測済み・後続未実行 | MirrorTest の初回変換エラーで後続の画像判定が停止した |
| `toon` | `Assets/Samples/Unity Toon Shader/0.15.1-preview/URP/Scenes/BoxProjection/BoxProjection.unity` | 未実行 | 初回計測済み・後続未実行 | MirrorTest の初回変換エラーで後続の画像判定が停止した |
| `toon` | `Assets/Samples/Unity Toon Shader/0.15.1-preview/URP/Scenes/Cube_HardEdge/Cube_HardEdge.unity` | 未実行 | 初回計測済み・後続未実行 | MirrorTest の初回変換エラーで後続の画像判定が停止した |
| `toon` | `Assets/Samples/Unity Toon Shader/0.15.1-preview/URP/Scenes/EmissiveAnimation/EmissiveAnimation.unity` | 未実行 | 初回計測済み・後続未実行 | MirrorTest の初回変換エラーで後続の画像判定が停止した |
| `toon` | `Assets/Samples/Unity Toon Shader/0.15.1-preview/URP/Scenes/KageBall/KageBall.unity` | 未実行 | 初回計測済み・後続未実行 | MirrorTest の初回変換エラーで後続の画像判定が停止した |
| `toon` | `Assets/Samples/Unity Toon Shader/0.15.1-preview/URP/Scenes/LightAndShadows/LightAndShadows.unity` | 未実行 | 初回計測済み・後続未実行 | MirrorTest の初回変換エラーで後続の画像判定が停止した |
| `toon` | `Assets/Samples/Unity Toon Shader/0.15.1-preview/URP/Scenes/LightAndShadows_BakedLight/LightAndShadows_BakedLight.unity` | 未実行 | 初回計測済み・後続未実行 | MirrorTest の初回変換エラーで後続の画像判定が停止した |
| `toon` | `Assets/Samples/Unity Toon Shader/0.15.1-preview/URP/Scenes/MatCapMask/MatCapMask.unity` | 未実行 | 初回計測済み・後続未実行 | MirrorTest の初回変換エラーで後続の画像判定が停止した |
| `toon` | `Assets/Samples/Unity Toon Shader/0.15.1-preview/URP/Scenes/Mirror/MirrorTest.unity` | 未実行 | 不合格（初回変換） | MirrorTest の初回変換エラーで後続の画像判定が停止した |
| `toon` | `Assets/Samples/Unity Toon Shader/0.15.1-preview/URP/Scenes/NormalMap/NormalMap.unity` | 未実行 | 初回計測済み・後続未実行 | MirrorTest の初回変換エラーで後続の画像判定が停止した |
| `toon` | `Assets/Samples/Unity Toon Shader/0.15.1-preview/URP/Scenes/PointLightTest/PointLightTest.unity` | 未実行 | 初回計測済み・後続未実行 | MirrorTest の初回変換エラーで後続の画像判定が停止した |
| `toon` | `Assets/Samples/Unity Toon Shader/0.15.1-preview/URP/Scenes/SceneLights Hi-Cut_Filter Test/SceneLights Hi-Cut_Filter Test.unity` | 未実行 | 初回計測済み・後続未実行 | MirrorTest の初回変換エラーで後続の画像判定が停止した |
| `toon` | `Assets/Samples/Unity Toon Shader/0.15.1-preview/URP/Scenes/ShaderBall/ShaderBall.unity` | 未実行 | 初回計測済み・後続未実行 | MirrorTest の初回変換エラーで後続の画像判定が停止した |
| `toon` | `Assets/Samples/Unity Toon Shader/0.15.1-preview/URP/Scenes/UnityChan/UnityChan.unity` | 未実行 | 初回計測済み・後続未実行 | MirrorTest の初回変換エラーで後続の画像判定が停止した |
| `toon` | `Assets/Samples/Unity Toon Shader/0.15.1-preview/URP/Scenes/UnityChan_CelLook/UnityChan_CelLook.unity` | 未実行 | 初回計測済み・後続未実行 | MirrorTest の初回変換エラーで後続の画像判定が停止した |
| `toon` | `Assets/Samples/Unity Toon Shader/0.15.1-preview/URP/Scenes/UnityChan_Emissive/UnityChan_Emissive.unity` | 未実行 | 初回計測済み・後続未実行 | MirrorTest の初回変換エラーで後続の画像判定が停止した |
| `toon` | `Assets/Samples/Unity Toon Shader/0.15.1-preview/URP/Scenes/UnityChan_Firefly/UnityChan_Firefly.unity` | 未実行 | 初回計測済み・後続未実行 | MirrorTest の初回変換エラーで後続の画像判定が停止した |
| `toon` | `Assets/Samples/Unity Toon Shader/0.15.1-preview/URP/Scenes/UnityChan_LightCulling/UnityChan_LightCulling.unity` | 未実行 | 初回計測済み・後続未実行 | MirrorTest の初回変換エラーで後続の画像判定が停止した |

## 2. 再インポート時の注意点・必須手順

- **再インポート時の原本修正**: 不要（公式パッケージサンプルを既定パスへ導入）。
- **変換上の注意点**: Toon Shader は独自の頂点投影（輪郭押し出し）と鏡面反射 UV 参照（`MirrorTest`）を持つため、正規変換器に `KageBall` 輪郭投影と `Mirror` 鏡面参照座標の修正が含まれていることを確認して変換します。

## 3. 保証できた範囲

- **個別隔離検証**:
  - `KageBall`: 押し出し輪郭頂点を球本体と同じ投影へ揃える修正により、球下側・床・全画面すべて **0 画素差** を確認。
  - `MirrorTest`: 鏡面の参照座標を修正した隔離対照で **1,445 → 48 画素**、標準復元 **0 画素差** を確認。
  - 残り 17 シーンは初回変換 `Completed` と初回撮影を記録済み。

## 4. 既知の不具合・限界・未検証

- **`MirrorTest` の初回変換停止**: 旧候補の正式一括実行では `MirrorTest` が変換エラーで停止し、後続（再変換・標準復元・再適用・18 シーンの正式画像判定・Windows Player）が未完了のまま残っています。統合した正規変換器での全 18 シーン再測定が必要です。

## 5. 関連証跡

- 全体台帳: `TestResults/SceneParity-20261208/29サンプル.md` / `251シーン受入台帳.csv`
- 外部検証プロジェクト導入契約: [ExternalVerificationProjects.md](../ExternalVerificationProjects.md)
