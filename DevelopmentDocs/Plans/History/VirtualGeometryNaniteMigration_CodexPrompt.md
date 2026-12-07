# Codex への引き継ぎプロンプト(VG の Nanite 方式への移行と、階層の境目の geomorph)

以下を、そのまま Codex の最初のメッセージとして貼る。作成: 2026-10-25(Claude Code のセッションが途中で止まったため)。

---

あなたは Unity プロジェクト `G:\Unity\6.6\Omni`(Unity 6000.6.6f1、URP 17.6、WebGPU 対応、ブランチ `0.1.0`)で、VG(`Assets/Omni/Core/VirtualGeometry`)の作業を引き継ぎます。応答・文書・コメントは日本語。最初に `G:\AI\Skills\AI_RULES.md` と、リポジトリ直下の `AGENTS.md` を実ファイルから読み、従ってください。事実・仮説・決定を分けて書き、症状隠しで終わらせないこと。**コミット・push・公開はしない**(ユーザー指示)。

## 背景と正本
- 目的: VG の地形(惑星・平面の Cell、64×64 quad)を、Nanite 方式(クラスタ 8×8 quad 単位で階層を選ぶ)へ移す。TargetPixels を 1 px 前後まで下げても WebGPU で欠けず、描く三角形・メモリ・生成の CPU を減らす。
- 設計の正本: `DevelopmentDocs/Plans/0.1.0/VirtualGeometryNaniteMigration.md`(段階 0〜7、§2.3.1〜2.3.4 に実測、§13 にユーザーの決定)。先に全部読むこと。用語は `DevelopmentDocs/README.md` の「用語の使い分け(移行中)」(VG = 今の方式、Nanite = UE5 の Nanite)。
- 関連: `DevelopmentDocs/VirtualGeometryUsage.md`、`Assets/Omni/Core/VirtualGeometry/README.md`、`DevelopmentDocs/Plans/0.1.0/MoonDesign.md`。コードと文書は同じ変更で更新する。

## ユーザーの決定(§13。変えない)
- E2(誤差に sqrt(視線と地面の角の正弦、下限 0.1)を掛ける)を既定にした。E3(幾何誤差)は Moon では E1 より細かくなる試算なので実装しない。
- 接地の領域の Cell は、GPU 生成にしても CPU 生成のまま残す。旧経路(Cell 単位)は段階 5 の後に削除してよい(それまでは Layer ごとの切り替え)。
- 適応は「閾値・式」「地形に応じた細かさ」「予算の倍率」までやる。表現の形の切り替えとアルゴリズムの切り替えはやらない。
- 切り替え 3 方式(暗黙・明示・反応型)の優先順位は 1 → 3 → 2。区画の目印は直方体のトリガーボックス(中心 = プローブの見る位置)。
- **geomorph を主軸に進めてよい。ただし Moon は moon-vg と調整が済むまで off。他セッションの未コミット差分は、最小の追記だけにする。**
- Moon の材質(`MoonTerrainPass.hlsl`)を段階 3 で触る前は、必ずユーザー(または親セッション)に連絡し、他のセッションを止めてもらう。

## 実装済み(未コミット。作業ツリーにある)
1. 誤差の定義 E1/E2: `PlanetCellSelector.ErrorMetric`・`MinimumGrazingSine`、`PlanetLayerSource.ErrorMetric`(既定 `ProjectedArea`、起動引数 `-vgErrorMetric quad|area`)。テスト: `PlanetCellSelectorErrorMetricTests`、`PlanetCellSelectorInvariantTests`(被覆・生成の遅れ・上限・2:1)、測定専用 `ClusterGranularityMeasurement`(環境変数 `OMNI_VG_GRANULARITY=1`)。
2. 周回カメラが経由点で止まる件の修正: `Assets/Omni/Demos/Moon/Runtime/MoonOrbitTour.cs` の `MoonTourMath.Evaluate` を、速度が連続する単調な 3 次エルミート補間に変更(原因: 区間ごとの smoothstep で全経由点の速度が 0)。テスト `Assets/Omni/Development/Tests/EditMode/Moon/MoonRouteSmoothnessTests.cs`(16 件全通。複製の Editor)。Web 版の実機確認は未了。`MoonDesign.md` に記録済み。
3. geomorph(階層の境目で頂点を親の面へ連続的に寄せる。既定 off、起動引数 `-vgGeomorph on|off`):
   - `Runtime/World/PlanetCellMorph.cs`(寄せる割合 `Amount`、隅の強制 `CornerAmounts`、親の頂点への対応 `ParentReference`)
   - `Runtime/World/PlanetLayerSource.Morph.cs`(partial。`PrepareMorph`・`WriteMorph`。`PlanetLayerSource.cs` を `partial` にし、`CollectDrawables` に 2 行追記)、`PlanetCellSelector.OriginFromCamera`
   - `Shaders/PlanetMorph.hlsl`、`Shaders/VirtualGeometryVertexInput.hlsl`(実行時生成 Cell の頂点を読む所で `PlanetMorphVertex` を呼ぶ。`_PlanetMorphInfo.w` が 0 なら何もしない)
   - テスト `Tests/World/PlanetCellMorphTests.cs`。複製の Editor では、被覆・2:1・誤差の定義・親の面への対応(4 つの子 × 3 つの面)を含む 40 件中 39 件が通り、失敗 1 件は `Amount` の境界(split の直前で 0.91)だった。その後 `Amount` の full を `T×(1+ヒステリシス)` に直したが、**直した後の再実行はまだ**。

## 未完了(次にやること。この順)
1. 再実行: `PlanetCellMorphTests`・`PlanetCellSelectorErrorMetricTests`・`PlanetCellSelectorInvariantTests`(`Omni.Development.VirtualGeometry.Tests`)と、VG の EditMode 全体(GPU あり、D3D12。2026-10-24 の最後の全体実行は 342 件中 338 件。失敗 3 件は `PlanarTerrainMeshPathTests` のコミット済みでも失敗する既存の不具合)。
2. **GPU で geomorph を確認する(最優先)**: CosmicScale の `shot:7.55` を、{E1, E2} × {geomorph off, on} の 4 構成で、落ち着いた状態(同じ shot を間隔 20 秒で 8 回撮り、最後の 1 枚)で撮る。段の大きさ = 画像上半分(1920×540 だけが描かれる撮影の癖)の 24 px ブロックの Laplacian エネルギーの、隣り合うブロックの対数比(p90・p99・最大)を off と on で比べる。目標(暫定): 縁の比 5〜16 倍 → 2 倍以下。同時に、洋紅の背景で割れ(穴)0、地形が実際に描かれていること(背景だけの一致は合格にしない)、Depth/DepthNormals/Forward で位置が一致すること、固定姿勢と移動中のフレーム差分で pop が増えないことを確認する。
3. 不足なら: 親頂点読みのまま、ヒステリシス・隅の強制・角の階層差 2(`Balance` は辺の隣だけ)の頻度を測る。sidecar(+8 B/頂点)への切り替えは、頂点処理の悪化か親が取れない Cell が多い場合だけ。
4. 他の消費者(SolarSystem・EarthToMoon・Asteria)で off → on を 1 つずつ画像確認。Moon は moon-vg が `_PlanetCellQuad.x` の補償を `quad·2^m` へ変えるまで off のまま。
5. 結果を設計書(§2.3.4、§13)・`VirtualGeometryUsage.md`・README に反映。geomorph の既定を on にするかは、動画(固定姿勢と移動)でユーザーが判断する。
6. その後は設計書の段階 3(GPU 駆動の描画)以降。段階 3 の前に、必ずユーザーへ確認(Moon の材質の差し替えを含む)。

## 事実として分かっていること(再調査しない)
- 階層の境目の段は E2 が作ったものではない。E1 でも同じ縁の段があり、地面の約 88% は E1 と E2 でピクセルが一致する。原因は、Cell の階層ごとに高さ(`BandWeight`)と頂点法線(2 quad 幅の中心差分)が帯域制限され、CosmicScale の shader が階層に依存する値を受けず補償しないこと。Moon だけが `_PlanetCellQuad.x` で落とした octave を画素ごとに戻す。
- クラスタ化(8×8)だけでは描く三角形は 1.2〜1.8 倍しか減らない。大きいのは誤差の定義(E2 で 6〜8 倍)。実機 stand8 の選ぶ Cell: 4px 611 → 346、2px 1,795 → 660、1px 5,853 → 1,717(pool 16,384)。
- CosmicScale の `shot` は Cell の生成が終わる前に撮る(撮影直後に pending 1,100 超)。同じ shot でも画像が約 2% 変わる。
- CPU の選択は 1 node あたり約 3.5〜10 µs。N=8 の 4px(約 1.7 万 node)で 120 ms。WebGPU の 4 ms の予算には GPU の選択が要る(node が 6.5 万を超えると `FrameCacheLimit = 1<<16` のため跳ぶ)。
- 試算スクリプト: `DevelopmentDocs/Plans/VirtualGeometryNaniteMigration_sim.py`(平面近似。実測と 1% 以内で一致)。

## 環境の注意(落とし穴)
- メモリ使用率 80% 以上で Editor を起動しない。90% で停止・解放。Editor を同時に 2 つ以上立ち上げない。共有 Editor(`G:\Unity\6.6\Omni` を開いたもの)はユーザーのもの。閉じていることが多い(ユーザーが誤って閉じたことがある)。
- 共有 Editor が開いているときは、同じプロジェクトを batchmode で開けない(終了コード 1)。`-nographics` では GPU のテストが失敗する。Editor 経由のテスト実行 `Tools/Invoke-OmniOpenEditorCommand.ps1`(PowerShell ツールから実行)は、`run-editmode-tests:<名前>` が `Omni.Manager.Tests` 系だけで、VG のテストには使えない(`run-virtual-geometry-tests` は全体)。
- Moon の確認用の複製 `G:\Unity\6.6\OmniMoon` は他のセッションも使う。使う前に `Unity.exe` が複製を開いていないか確認する(`Get-CimInstance Win32_Process -Filter "Name='Unity.exe'"` の `-projectPath`)。同期は `robocopy`(`Assets`・`Packages`・`ProjectSettings`、`StreamingAssets` を除く)。過去のセッションのスクリプト `C:\Users\kazuh\AppData\Local\Temp\claude\G--Unity-6-6-Omni\df00a1cc-277a-4ff4-93da-6a97793106c3\scratchpad\Run-MoonClone.ps1`(`-WorkingTreeVg -Method 'tests:<アセンブリ>|<フィルター>' -LogName <名>` でテスト、`-Method Omni.Moon.Editor.MoonPlayCheck.RunCommandLine` で Moon の撮影)が参考になる(消えている可能性あり)。CosmicScale・EarthToMoon の撮影は、複製で Editor を対話起動し、`Tools/Invoke-CosmicScale.ps1`・`Invoke-EarthToMoon.ps1` に `open` → `play` → `status` で Play に入ったのを確かめてから `shot:7.55`(EarthToMoon は `shot:S8`)を送る。複製は起動に 4〜5 分かかる。
- **他セッションの作業中のファイルにコンパイルエラーがあると、複製の Editor が起動しない**(2026-10-25 の例: `Assets/Omni/Development/Tests/EditMode/SolarSystem/SolarSurfaceTests.cs` の CS1009)。複製の中だけ、そのファイルを `git show HEAD:<path>` の版に差し替える(メインのツリーは触らない)。
- 他セッションの未コミット差分(Moon の `MoonPom*`・`MoonStreamingSetup`・`MoonDefinition`、`Moon.unity`、SolarSystem、`PlanetNoiseLattice`・`PlanetGradientNoise.hlsl` など)は書き換えない。`vg-subpixel` の修正はコミット `dc3c2303`(`PlanetCellDrawBudget`、描画の容量の連動)で確定済み。`PlanetCellSelector`/`ErrorMetric` を変えるとき、`PlanetCellDrawBudget.MaximumSelectableCells`(上限 × 1.25 + 4 + 接地の領域)が選択の最大数であることを保つ(保たないと穴が再発する。被覆テストと `PlanetCellDrawBudgetTests` が検査)。
- C# を外部から複数ファイル変えるときは、Unity のコンパイル成功を「最新の `Tundra build success` が最新の `error CS` より後」で判定する(`isCompiling == false` だけで判定しない)。

## 完了条件(各段階)
問題を再現または原因を説明でき、修正後に症状が解消し、関連テストが通り、回帰確認を行い、新しい警告・エラーを増やさず、古くなった仮説・コメント・文書を整理し、現在の仕様・コード・テストが矛盾しないこと。最終報告は、発見した問題・根本原因・変更内容・実施したテスト・残る不確実性・ユーザー判断が要る事項を簡潔に。写真・動画を撮ったら、パスをユーザーに伝える。
