# Camera投影状態の責務

対象は D:/Unity/6.6/Omni。2026-09-27の追加単位で、Camera投影の保存・適用・復元を RadialCameraProjectionOverrides へ移しました。Radial.Runtime 内の internal static 型で、Componentや新しいassemblyではありません。

## 所有境界

| 所有者 | 責務 |
| --- | --- |
| RadialCameraProjectionOverrides | Camera別の元Near/Far・投影行列・自動投影方針、上書き追跡、authored Near読取り、同期適用、行列だけの適用、個別/一括復元 |
| RadialCamera | authoring値とEffectiveLog2ViewScale。設定Nearは上記所有者から取得し、一時hardware nearをMの入力にしない |
| RadialGlobalRenderSystem | Camera/source解決、Near/Far・投影の計算、適用経路の選択、描画callback・通知順、culling・BRG・bounds・visibility・GPU packetの統括 |

新所有者は独自callbackを購読しません。保存stateはCameraをkeyに保持し、GameObject単位や単一currentCameraへ集約しません。Logical値、数式、閾値、演算順、生成Shader、serialized field、既存GUIDには変更を加えていません。

## 適用と復元の契約

- GetAuthoredNearClipは、nullなら0、保存stateがあれば保存Near、なければCameraの現在Nearを返します。
- 同期適用は最初の上書き前の状態だけを保存します。自動投影はReset→Near/Far、custom投影はNear/Far→行列の順です。
- 自動/custom判定は、元のNear/Far/行列を保存してから行います。SceneViewは現行どおり自動扱いに短絡し、他のCameraはReset後の行列とのbit比較で判定します。customなら同じ元行列を直ちに再適用します。
- 復元は追跡集合からの除去をUnity null判定より先に行います。破棄済みCameraでも保存entryを回収します。未追跡Cameraはno-opです。
- 生存Cameraの復元はNear/Far→自動Resetまたは保存custom行列の順です。
- 行列だけの適用は行列代入と追跡だけを行い、新しい元状態は保存しません。復元時に保存stateがなければResetします。同期適用と統一しません。
- 一括復元はCamera集合をsnapshotして復元し、残る保存辞書をclearします。Globalの他のcleanupとの順序は維持します。
- 描画終了では、Globalが適用済み投影をEffectiveProjectionSinkへ通知してから復元します。通知例外は記録し、投影とcullingの復元を続行します。

useUnityStandardCullingは現行ApplyForCameraでtrueに固定され、同期falseの旧枝はこの入口から到達しません。その枝の削除や仕様変更は本分離に含めません。BuildRadialCullingMatrixは旧診断・回帰用であり、現行Cameraへのculling行列適用経路とは区別します。

## 回帰の入口

run-logical-projection-regression-testはCamera交換・通知例外の追加2件を含みます。追加先は既にfilterに含まれるNearClipCameraStateTestsなので、filter定義の変更は不要です。テストは新所有者のprivateコレクションではなく、元のNear/Far・投影、Camera別M、例外ログと復元結果を確認します。

今回の実行結果、限定GPU比較、保証範囲は [追加単位の検収記録](History/20260927-ProjectionOwnership/Completion.md) に保存しています。実Domain/Scene Reload、可視Scene ViewのOS入力、BRG全経路、Player、性能はこの限定受入から保証しません。
