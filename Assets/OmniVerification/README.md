# Omni 巨大三角形・深度履歴検証

このフォルダーは製品アセット `Assets/Omni` から独立した検証資産です。削除しても製品Runtime、Editor、生成Shader、manifestはコンパイル・動作できなければなりません。公開パッケージにはこのフォルダーを含めません。

## シーン

- `Scenes/D01_HugeTriangleAndCrossing.unity`: 巨大三角形、粗い交差面、前後3層。
- `Scenes/D02_EyePlaneStraddling.unity`: 視点面をまたぐ頂点、指数表現と大きいView Scaleの再現元。
- `Scenes/D03_DepthPrimingPasses.unity`: Forward、DepthOnly、DepthNormalsの不一致を比較。
- `Scenes/D04_HugeFloorLimit.unity`: extent=1200、層間1cm、1/8/32/128分割の限界条件。

各Sceneの `Verification Controller` を選択すると専用Inspectorが開きます。初期状態は現行方式です。Reference CameraのGame Viewでは補助線を除外し、Scene Viewを横へ動かすと次が見えます。

- 水色: 元のメッシュ辺。
- オレンジ: 頂点をワープ後、GPUが直線で結ぶラスタ辺。
- マゼンタ: 元の辺上の点を個別にワープしたサンプル曲線。
- 灰色: 元頂点からワープ後頂点への対応線。

オレンジは「ラスタライズされる辺が直線」であることを示します。マゼンタとの差は、非線形写像で元の辺全体を個別に写像した場合の軌跡です。深度補間は別の計算なので、辺が直線であることを深度値の線形性とは解釈しません。

## 深度段階

1. `VertexWarpRasterDepth`: 頂点ワープ後の通常ラスタ深度。特定コミット全体の復元ではない対照実験。
2. `FragmentDepthRatioBefore53d04f8d`: `53d04f8d`直前の比率補正。D03では旧Depth prepass不一致も再現。
3. `HomogeneousRecovery53d04f8d`: `53d04f8d`の同次補間方式。視点面をまたぐ制限をD02で観察。
4. `PositiveRadialScaleCurrent`: `5bae8336`以降の製品Shaderそのもの。

旧方式Shaderは形状ワープとカメラパケットを現行製品から共有し、深度式だけを履歴から保存しています。当時のUnity、URP、BRG、レンダラー全体の再現ではありません。

## 自動化

Unity Editorが開いている場合:

```powershell
powershell -ExecutionPolicy Bypass -File Assets/OmniVerification/Automation/Invoke-OmniDepthVerification.ps1 -Command build-all
powershell -ExecutionPolicy Bypass -File Assets/OmniVerification/Automation/Invoke-OmniDepthVerification.ps1 -Command run-tests
powershell -ExecutionPolicy Bypass -File Assets/OmniVerification/Automation/Invoke-OmniDepthVerification.ps1 -Command capture-all -TimeoutSeconds 300
```

結果は `TestResults/OmniVerification/<RunId>/` にJSON、基準カメラ画像、側面観察画像、NUnit XMLを保存します。対象画素0は画像一致で合格にせず、D04の現行限界として記録します。

## UI方針

操作はUI Toolkit製Custom Inspectorへ集約しています。販売用コードへデバッグメニューを追加しません。Runtime HUDを採用しない理由は、基準カメラ画像へ診断UIを混入させず、Scene Viewの形状観察とGame Viewの深度結果を分離するためです。

## 次の検証シーン候補

優先度が高い順に、巨大座標の精密な相対運動、複数カメラと更新タイミング、物理照明とワープ位置の分離、Picking一致、巨大Boundsのカリング境界を追加候補とします。極小～巨大スケール移動とShader生成・復元往復はその次です。
