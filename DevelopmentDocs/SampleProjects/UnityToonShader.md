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

### UnityChan と UnityChan_Firefly の初回対数化

Unity 6000.6.12f1、URP 17.6.0、Direct3D 12、640 × 360 の開発用隔離試験。上表の旧候補での一括実行とは別に、同じシーンを標準と初回対数化で撮影します。サンプルのシーンとマテリアルは変更しません。

- 通常のゲームカメラに自動追加するときだけ元の Far を継承します。両シーンでは 10 m です。床の交点は写像前の視線方向の奥行きで切り取ります。
- Forward と Forward+ では追加ライトを列挙する順に、2 段の陰影境界へそれぞれ `_StepOffset` を足し、各回で 0〜1 に収めます。標準の描画で観測した値です。Firefly の本体の第 1 境界は 0.703 から始まり、0.106 ずつ増えて 0.809、0.915、1、1 になります。対数側で毎回 0.809 に戻ると、2 灯目から明暗が逆転する画素が出ます。両 Toon 方式で正・負・ゼロを確認します。Forward+ でも標準の描画は同じように境界を引き継ぎます(0.16.1-preview で実測)。
- 通常の透視投影で深度が `A+B/z` のとき、輪郭の元のクリップ Z 補正は `A+B(1+bias)/z` に相当します。逆 Z では `bias = -0.01 * _Offset_Z` です。視線上で奥行きが `z/(1+bias)` の点を先に求めて写像します。法線などの透視補間はクリップ座標の全成分に同じ倍率を掛け、元の W を使います。どちらも通常の Unity Transform を使う自己中心の透視経路が対象です。

| シーン | 最大 ΔE00 の基準を超えた画素数 | 最大 ΔE00 | RGB が異なる画素数 |
|---|---:|---:|---:|
| UnityChan | 6,234 → 0 | 90.777 → 1.377 | 9,358 → 1,312 |
| UnityChan_Firefly | 1,846 → 0 | 92.125 → 5.300 | 18,587 → 1,280 |

比較元は `pr1216toon6a`、修正後は `pr1216toon6p`。標準同士の RGB は一致します。製造時には変更した変換器から版別の配布物を再生成して確認します。署名済み Core、別の Unity 版、全 18 シーンの受入結果はこの比較に含みません。

### 0.16.1-preview の全 18 シーン

Unity 6000.7.1f1、URP 17.7.0、Direct3D 12、Forward+、640 × 360 の開発用の写しで、同じシーンを標準と対数で撮って比べました。深度の先書き(Depth Priming)の「無効」と「強制」の両方で、全シーンの変換が完了し、シェーダーのエラーは 0 件です。正式な受入テスト、Windows Player、`LogicalTransform` を付けた物は、この比較に含みません。

- 輪郭は、色と同じ交点の深度を画素ごとに書きます。交点の深度を使わない予備の SubShader では、色も輪郭もラスタの深度のままです。
- 0〜255 の値の差の平均は、`KageBall` を除いて 0.43 以下です。残る差は主に影の縁です。
- `KageBall` の差の平均は、先書き「無効」で 0.57、「強制」で 3.05 です。「強制」では、不透明の順番で描く半透明の板の後ろに、標準ではカメラの背景色、対数では先に描いた空が見えます。
- Forward の `UnityChan_Firefly` には 0.40 の差が残ります。灯の並び順の違いが原因と推測していますが、確かめていません。

## 4. 既知の不具合・限界・未検証

- **`MirrorTest` の初回変換停止**: 旧候補の正式一括実行では `MirrorTest` が変換エラーで停止し、後続（再変換・標準復元・再適用・18 シーンの正式画像判定・Windows Player）が未完了のまま残っています。統合した正規変換器での全 18 シーン再測定が必要です。

## 5. 関連証跡

- 全体台帳: `TestResults/SceneParity-20261208/29サンプル.md` / `251シーン受入台帳.csv`
- 外部検証プロジェクト導入契約: [ExternalVerificationProjects.md](../ExternalVerificationProjects.md)
