# Scene Viewノイズの原因調査と修正（2026-09-08）

## 修正結果

生成URP Litのカメラ深度パスに残っていた低い `#pragma target` を4.5へ引き上げた。
Depth PrimingはForcedを維持し、論理座標・対数圧縮・SV_Depthの式は変更していない。
比較シーンのCube配置、未保存シーン、カメラ姿勢も変更していない。

最終構成の青Cube単体では、Priming ON/OFFの651×915画像をRGBA各成分2/255の基準で
比較して差分0/595,665画素。関連45テスト成功、生成シェーダーのコンパイルエラー0件。

## 原因

URPのForced Depth Primingは、前段の深度に対して本描画をEqual比較する。
OmniはForward・DepthOnly・DepthNormalsで同じ論理位置復元と対数深度計算を使うが、
同じ関数を呼ぶだけでは、異なるコンパイル条件でビット一致する保証になっていなかった。

具体的には、URPの `RenderingLayers.hlsl` は `_WRITE_RENDERING_LAYERS` のfragment
バリアントに `#pragma target 4.5 _WRITE_RENDERING_LAYERS` を指定する。
DepthNormalsのRendering Layers出力が有効な前段と、無効なForwardでこの条件が異なる。
生成側は従来、元の `#pragma target 2.0` を残して末尾に3.5を追記していた。
この構成で深度の不一致が発生し、Equalに落ちた画素から背景が見えていた。

GPU回帰テストにRendering LayersのON（DepthNormals）→OFF（Forward）を追加すると、
修正前は595,665画素中175,118画素が欠落した。全ての低いtarget宣言を4.5へ置換すると
同じ条件で欠落0になった。コンパイラのどの命令で何ULP違うかまでは測定していないが、
問題を発生させるコンパイル条件と、その条件を統一する修正はGPUで再現・確認できた。

## 以前は目立たなかった理由

履歴上、Forced Depth Primingは以前から設定されていた。一方、コミット53d04f8dでは
Forward/DepthOnly/DepthNormalsへ、復元した位置からSV_Depthを再計算する処理が導入された。
この処理によって、従来のラスタ深度では露呈しなかったコンパイル条件差がEqual比較へ
影響する構成になったと考えられる。式入力や球の生成数を直接原因とする証拠はない。
履歴の旧コミットを丸ごと実行して二分探索したわけではないため、発生時期の説明は
コード履歴と現在の再現実験に基づくものとして区別する。

## 実施した修正

- `HlslDirectiveScanner`：コメントを除外し、pragma targetの数値と位置を取得する。
- `OmniShaderPatcher.AddPassFileForkEdits`：サイドカーを使用するプログラムの既存の低い
  targetを4.5へ更新し、無条件の最低targetも一度だけ追加する。5.0など上位の指定は保持する。
- URP Litを再生成。BRG側も生成状態と4.5の指定を確認した。
- `LogDepthGpuTests`：固定した再現Cubeの位置・基底・M=2^166・投影を使用し、
  DepthOnly/DepthNormals、Rendering Layers、24/32bit深度でEqual比較を検証する。
  前段のMを意図的に変えた負の対照では、Equalが全対象画素を拒否することも確認する。
- `RadialDepthTargetTests`：低い指定の更新、上位指定の保持、コメント除外、3パスの生成契約を検証する。

診断で試したprecise指定、明示的なnoperspective補間、深度の置換、target textureの32bit化は
最終修正から除去した。Runtimeの数式や描画順序への変更は残していない。

## 検証記録

| 検証 | 結果 |
| --- | --- |
| 青Cube単体、影OFF・BRG Legacy | 修正前の欠けが残る |
| 他Gameカメラ・グリッド・Gizmoを各々停止 | 修正前の欠けが残る |
| 背景色を紫へ変更 | 欠けた画素が紫になり、背景露出を確認 |
| Rendering Layersのpragmaだけを除外 | 修正前の欠けが消える |
| Fog/DOTS/Probe Volume/Foveatedのpragmaを各々除外 | 修正前の欠けが残る |
| 最終修正、Forced、青Cube単体 | 欠けなし |
| 最終修正、ForcedとDisabledの実画像比較 | 差分0、651×915、各成分許容差2/255 |
| LogDepthGpuTests / RadialDepthTargetTests / LogDepthRegressionTests / HlslSidecarMaterializerTests | 45成功、0失敗、0スキップ |
| 全生成シェーダーのエラーチェック | 0件 |
| Editor最終状態 | コンパイル成功、BRG Active、元シーン未保存状態を維持 |

画像・結果：
- `Logs/SceneNoise/before-priming-on.png`：修正前の単体Cube。
- `Logs/SceneNoise/before-target-fix-tests.xml`：Rendering Layers付き再現テストの失敗。
- `Logs/SceneNoise/final-priming-on.png` / `final-priming-off.png`：最終修正の実画像。
- `Logs/SceneNoise/final-full-brg.png`：比較オブジェクト全体の通常表示。
- `Logs/SmallScaleNavigation/results.xml`：関連45テストの結果。

## 残る別問題とリスク

比較列のCubeは原点で重なり、ほぼ共面の色違いの面がZ-fightingする。
これはPrimingを無効にしても残り、全体のBRG画像にも色の干渉がある。
今回直した「Cube単体でも背景へ欠ける問題」とは分けて扱う。比較配置は維持している。

対象の生成パスの最低targetは3.5から4.5へ上がる。現在のWindows/DX12では検証済みだが、
4.5を満たさないGPU/API向けに使う場合は別途対応が必要。Metal/Vulkan/モバイル/XRでの
実機検証やGPU時間の定量比較は行っていない。CPUの高頻度処理への追加演算・割当はなく、
既存の照明、Rendering Layers出力、対数深度の数式は維持している。

## 再現用入口

`Tools/Invoke-OmniOpenEditorCommand.ps1 -Command 'scene-noise:2~cube'`
で列2のCubeを撮影する。列の分離はBRGの独立描画を除くためLegacyで実施し、検証後に
元の描画方式へ復元する。`~nopriming` は検証中だけPrimingを無効化し、完了時に復元する。
新規C#追加後は `editor-state` で `isCompiling=False`、`scriptCompilationFailed=False` を
確認してから実行する。GPUキャプチャはScene ViewのIMGUI Overlayを含まない。