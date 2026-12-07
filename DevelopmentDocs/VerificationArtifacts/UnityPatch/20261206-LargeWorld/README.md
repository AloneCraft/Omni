# LargeWorld の薄板の描画順と原点移動

Unity 6000.6.8f1（237b6593792b）、URP 17.6.0、640 × 360 の Editor 撮影。対象は `Assets/ConversionTests/Scenes/LargeWorld.unity`。11月11日の「周回1」では標準同士で約3.3%の画素が異なり、四角が赤から青へ切り替わった。12月の対照では、**原点移動前に重なった7組の描画順だけで、旧正式 Run の差分マスクと両側の RGB 画像を再現できた**。[周回1の記録](../../../Plans/0.1.0/OmniUrp668ReleaseAcceptance.md#周回1-release-d1-36fb34d3-signed-pipe012026-11-11日本時間)

## 同じカメラで比較する

| 入力と操作 | 観測 | 判定の範囲 |
| --- | --- | --- |
| 署名済み Core、原点移動を呼ばない旧撮影。導入直後の標準を基準に、変換・再変換・復元・再適用を比較（`20261205-668-full-d48e8f02`） | 前3工程は convdecal・convfplus とも各7,590画素。再適用は順に98・7,590画素。導入前と直後の標準は閾値超0。作業ボリュームを変えた `1206largeworld01` でも両サンプルが同じ画像で不合格 | 全件 Run は代表3工程と5サンプル合格、2サンプル不合格を記録した後、メモリ保護で取消。途中の対象別判定は `sample-attempts.json` に残る。再現 Run の Player は NotRun |
| Omni 未導入の convfplus（`1206depthorder01`）。同じカメラ、時刻1秒で標準を2回撮る。赤青のワールド位置・回転・スケールが完全一致する組だけ、一方の Material を複製し Queue を Geometry + 1 にする。赤後・青後を撮り、元の Material に戻す | 色の違う7,590画素は左上原点の x=370–501、y=25–334。青後は旧基準、赤後は旧復元とそれぞれ RGB 全画素一致。標準反復と Material を戻した対照は各0画素（閾値超） | この順序差だけで画像を説明できる。通常の切替操作のどこで内部の提出順が変わったかは未確定 |
| Omni 未導入の同じシーン（`1206authoredshift01`）。移動前、サンプルの `CreateLargeWorldTest.Verify()` による移動後、その反復を撮る | 移動前後は98画素差。移動後の反復は RGB 全画素一致。赤青10組の中心すべてで手前の赤が優勢。シーン資産の SHA-256 は前後一致 | Play の初回 LateUpdate が行う原点移動を Edit Mode の描画要求にも適用する根拠 |
| 同じ署名済み Core の convfplus（`1206shiftlifecycle01`）。各撮影の直前だけ `FloatingOriginShift.ShiftIfNeeded()` を呼び、カメラの原点到達を確認。撮影後に全ルートの位置とシーン資産のバイト列を照合 | 標準と導入後は同一。変換・再変換・再適用は各65画素（0.02821%）。復元は RGB 全画素一致。6工程すべてで10組の中心が赤優勢。導入直後と復元で Material 5件、割当95件が一致 | 既存閾値で当該サンプルの**診断**は Passed。正式ハーネスへの反映はローカルコミット `9435db599`。正式全件・Player の判定には対応する Run が必要 |

各画素の RGB 最大チャンネル差が **16を超えた**ものを数え、230,400画素の **0.1%以下**を一致とする。元 YAML は5版（6.6.8〜6.6.12）×11サンプルで同一 SHA-256。親の X=999980 を float32 で足すと、100万付近の間隔は0.0625で、10組中7組の赤青の X が一致する。YAML と投影矩形は原因候補を絞る計算であり、描画の確認は上記の6.6.8の画像による。

## 保存した対照

| 青を後に描画 | 赤を後に描画 |
| --- | --- |
| ![青を後に描いた標準 URP](blue-last.png) | ![赤を後に描いた標準 URP](red-last.png) |

この2枚は元の PNG で、既存の `Tools/SampleProjectAcceptance/sample_visual.py` の `decode_png` と `differing_fraction(a,b,16)` で再集計できる。署名済みアーカイブ、各工程の PNG、入力シーン、診断コードと結果の SHA-256 は [画素比較と証跡一覧](comparison.json) に記載した。元 Run はリポジトリ相対の `TestResults/UnityPatchAcceptance-20261204/formal-results-d48e8f02a5b4/` 配下。対象機で元データがなくても上表の順序対照を追試できる。

convdecal 内の `Decals.unity` は再現 Run で Passed。標準列の投影と床が実際に欠落したときの観測点は [デカール欠落の記録](../../DecalHypotheses.md#実行記録) にある。
