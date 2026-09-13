# 惑星表面基盤 — 現行実装と検証

更新: 2026-09-13 JST

この文書は現在有効な実装、契約、検証手順だけを記録する。途中で否定された仮説、失敗実験、古い性能値は合格根拠にしない。

## 正本と責務

惑星表面の正本は次の組み合わせである。

- `PlanetSurfaceDefinition` の天体ID、平均半径、基礎標高、基礎反射色。
- `SurfaceGenerationSettings` の固定seed、生成アルゴリズム版、最大細部スケール、振幅比、帯域数。
- `SurfaceRockSettings` の固定岩分布。
- 局所実測標高と施設造成は、自然地形から分離した明示的上書きレイヤー。

共通ランタイム型の既定値にはMoon ID、月半径、月seed、月データ寸法を埋め込まない。Moon固有値は `Assets/_Project/ScriptableObjects/PlanetSurface/MoonProcedural.asset` とMoon用Editor生成器が保持する。

`SphericalHeightGrid` は元画素中心を通り、隣接セルで接線を共有する連続補間を行う。経度は周期化し、極は全経度から同じ値と勾配へ収束する。

`ConstrainedSurfaceEvaluator` は各生成帯域へ次の制約を適用する。

```text
最終標高(p) = 基準補間(p) + P(p) - I(S(P))(p)
```

これにより元標高サンプル位置では生成変位が相殺される。カメラ位置、評価順、LOD、品質プロファイルは特徴位置へ入れない。低周波保持とサンプル一致は別の検査とする。

## 描画とLOD

`PlanetSurfaceLod` はCube-sphere四分木を視点へ追従させる。天体中心との差はLogical座標で求め、double差分を取った後だけfloatへ変換する。

- 画面誤差と地表からの実高度で分割・統合する。
- 隣接LOD差を制限し、共有辺、skirt、親子geomorphを同期する。
- 親子遷移バッファは固定workspaceから再利用し、歩行中の管理対象確保を抑える。容量は
  `maxVisiblePatches + 4` とし、将来の全leafと退役中の最大4 childを同時に保持する。
- メッシュには輪郭・接地へ必要な帯域、GPU法線にはその下の帯域、粗さにはさらに細かい帯域を割り当て、二重加算しない。
- GPU法線・粗さatlasはhalo込みで評価し、面境界・タイル端の照明筋を防ぐ。
- GPU生成は通常Graphics queueを使い、Async Compute、GPU Int64、同期GPU readbackへ依存しない。
- 岩のID・位置・寸法は天体座標と固定seedで決まり、品質設定は表示距離と描画数だけを変える。
- 地表接地問い合わせは描画と同じ合成標高を使う。

## 品質プロファイル

| 項目 | Windows標準 | WebGPU標準 |
| --- | ---: | ---: |
| 最小メッシュ間隔 | 0.25m | 0.5m |
| 法線タイル | 256×256 | 128×128 |
| 表示パッチ上限 | 2,048 | 512 |
| CPU予算 | 256MiB | 128MiB |
| GPU予算 | 512MiB | 128MiB |
| 更新予算 | 2ms/frame | 2ms/frame |
| 性能目標 | 1920×1080・60fps | 1920×1080・30fps |

WebGPUビルドでは高さを2880×1440、反射色を2048×1024へビルド時生成し、Moonの天体ID、半径、seed、生成版、岩分布はWindowsプロファイルと共有する。staging Sceneは `webGpuBudget=true` を保持し、WebGL Player側にもWebGPUプロファイルを選ぶ二重ガードがある。実BuildReportで選択外プロファイルの混入を拒否する。

## 基礎データ

登録簿は `ExternalData/PlanetSurface/base-data.manifest.json`。URL、SHA-256、実ファイル容量、座標規約、単位、変換手順を保持する。

- Moonの採用データ: 78,275,188 bytes。
- manifest込み: 78,280,566 bytes / Moon上限100,000,000 bytes。
- 全天体合計: 78,280,566 bytes / 1,000,000,000 bytes。
- Git LFS pointerはpointerサイズでなく実体容量を数える。
- 高解像度原本は開発用除外領域へ必要時だけ取得し、配布基礎データへ含めない。
- 旧カラータイル／Texture2DArrayは移行入力として保持しても、現行EarthToMoon Sceneと選択済みビルドプロファイルの通常依存には含めない。

## 現在の検証

- Unity EditMode `Omni.PlanetSurface.Tests`: 143成功、0失敗、0 skipped、0 inconclusive。証跡は
  `Logs/PlanetSurface/Tests/20260913-low-sun-final/EditMode.xml`。サンプル1mm、低周波残差、
  経度・極・Cube面境界、CPU/GPU一致、キャッシュ再生成、LOD balance、geomorph、法線atlas、
  岩、接地、メモリ、EarthToMoon Scene移行、ビルドprofileに加え、Windows 2,048 patch /
  WebGPU 512 patchの遷移workspace容量を含む。
- データ予算の負例: hash改変、サイズ改変、パス逸脱、重複天体、LFS実容量超過を含む7件が成功。
- ブラウザ判定: EarthToMoon起動判定3件、惑星表面受入判定6件、GPU texture probe 2件の
  合計11件が成功。解像度不足、画像未変化、月面初期化ログ不足、岩／時刻ログ不足、受入欠落、
  fps／更新／メモリ超過をfail closedにする。
- Windows検証Player: `Logs/PlanetSurface/Windows/20260913-1528-current-head`。
  Direct3D12、1920×1080、1000 frames、平均59.401fps、最大更新1.4394ms、2ms超過0、
  CPU 170,108,516 / 268,435,456 bytes、GPU 163,014,159 / 536,870,912 bytes。
  静的最悪値はCPU 251,081,736 bytes、GPU 272,507,507 bytesで両方予算内。
  9高度／時刻画像は9種類、対象製品例外0。
- WebGPU検証Player: Chrome／EdgeともWebGPU、1920×1080、1000 frames、平均30.00fps、
  2ms超過0、128MiB CPU/GPU予算内、9画像すべて異なる状態で合格。
  - Chrome headless: `Logs/PlanetSurface/WebGpu/chrome-2026-09-13T07-04-56-230Z`、
    最大1.825ms、CPU 62,759,908 bytes、GPU 62,998,735 bytes。
  - Edge headless: `Logs/PlanetSurface/WebGpu/edge-2026-09-13T07-08-00-986Z`、
    最大1.540ms、CPU 62,989,804 bytes、GPU 63,309,943 bytes。
- EarthToMoon Windows本編: `Logs/EarthToMoon/SurfaceProbe-20260913-low-sun-settled`。
  施設造成外100mの自然地形で地表clearance 1.69981m、LOD 20/20の遷移完了状態を一度以上観測し、
  336 leaves、446 renderers、741 rocks、35 detail patches、メモリ予算内、画像取得、対象製品例外0でPASS。
  着地点0N/0Eの接平面から高度12度・方位35度へ主光を置き、Hard Shadowを有効化した。旧画像の
  中央標本dynamic range 19.0に対して27.1となり、前景クレーターの内壁・縁、遠景起伏、岩の陰影を確認した。
- EarthToMoon WebGPU本編: 294,291,583 bytesの`Build/EarthToMoonWebGpu`を
  ChromeとEdgeの専用ゲストprofileで起動した。両方でWebGPU、1920×1080 Canvas、
  ロード完了、時刻付き`[EarthToMoonSurface]`初期化ログ、4種類の実描画画像、
  browser/runtime error 0を確認した。証跡は
  `Logs/EarthToMoon/WebGpu/chrome-2026-09-13T10-26-29-880Z` と
  `Logs/EarthToMoon/WebGpu/edge-2026-09-13T10-27-43-764Z`。
- 共有BRG回帰: Interaction Stage 44件、Galaxy interaction 128件がともに成功。
- EarthToMoon Editor受入: 360秒本編と85秒月面確認、章境界、逆順seek、Bake、
  単一カメラwriter、自由カメラ排他、ドック、視界、クリアランスがPASS。
  保存済みSceneの`surface-validate`もPASS。

## 完了条件監査

- 標高保持: 元サンプル1mm以内と採用LOLA実データの層別照合がPASS。
- 低周波保持: 低周波残差、C1補間、極収束、経度wrapがPASS。
- 再現性: cache退避、再訪、逆順、profile順、岩の容量・選択順を変えても特徴が不変。
- LODと境界: Cube全6面、面角、極、経度seam、粗密隣接、split/merge、geomorph、法線haloがPASS。
- 外観: 全球・低空・地上1.7mを自動撮影し、NASA反射色、大域標高、生成クレーター、岩、法線を目視確認。
  地上画像は局所高度12度の斜光とHard Shadowで、真上に近い照明による平坦化を避ける。
- 容量と性能: Moon 78,280,566 bytes、全天体1GB以内。Windows 59.401fps、WebGPU 30fps以上。
- 汎用性: 共通定義にMoon固有既定値を持たず、天体ID・半径・基礎データ・生成設定を定義へ集約。

## 実行コマンド

```powershell
Tools/Invoke-OmniOpenEditorCommand.ps1 -Command run-planet-surface-tests -TimeoutSeconds 900
Tools/Test-PlanetSurfaceDataBudget.Tests.ps1
Tools/Test-PlanetSurfaceDataBudget.ps1
Tools/Invoke-PlanetSurfaceVerification.ps1 -Command build-windows -TimeoutSeconds 1800
Tools/Invoke-PlanetSurfaceVerification.ps1 -Command build-webgpu -TimeoutSeconds 1800
Tools/Invoke-PlanetSurfaceVerification.ps1 -Command build-earth-webgpu -TimeoutSeconds 1800
node --test Tools/Test-EarthToMoonBrowserEvidence.mjs Tools/Test-PlanetSurfaceBrowserEvidence.mjs Tools/Test-PlanetSurfaceTextureProbe.mjs
node Tools/Invoke-PlanetSurfaceBrowser.mjs chrome
node Tools/Invoke-PlanetSurfaceBrowser.mjs edge
node Tools/Invoke-PlanetSurfaceBrowser.mjs chrome --earth-to-moon
node Tools/Invoke-PlanetSurfaceBrowser.mjs edge --earth-to-moon
```

## 外観の範囲

現行結果はNASAの低周波標高・反射色を維持し、生成メッシュ変位、クレーター縁、GPU法線、粗さ、微細色変化、固定seed岩を加える。科学的な未観測微地形の復元ではなく、同じseedの月らしい細部を生成する。

宇宙飛行士、着陸船、足跡、人工物固有の接触影は惑星表面基盤の範囲外である。Apollo写真全体を4種類の地形mapだけで再現したとは扱わない。

## 接写解像度の境界

1920×1080、垂直FOV 55度、地面を正面から見る条件では、1画素が表す長さは視距離1mあたり約0.964mmである。現在の最深LODにおける面中央の目安は次のとおり。

- Windows標準: メッシュ間隔約0.207m、生成法線テクセル約0.0129m。法線テクセルが画面上で1pxを超える境界は視距離約13.4mで、視距離1.7mでは約7.9pxに相当する。
- WebGPU標準: メッシュ間隔約0.414m、生成法線テクセル約0.0518m。法線テクセルが画面上で1pxを超える境界は視距離約53.7mで、視距離1.7mでは約31.6pxに相当する。

現行プロファイルの地上1〜2m受入は、メッシュ変位、補間された法線、粗さ、色変化による自然な外観を対象とし、1px単位の完全解像を意味しない。視野角、出力解像度、斜視、異方性フィルタ、Mip、TAAにより実画像の境界は変わる。1px以内の接写を別要件にする場合は、Windowsで約8倍、WebGPUで約32倍の線形法線解像度、または視点近傍だけを追加細分化する別プロファイルが必要になる。
