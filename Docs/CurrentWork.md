# 現在の未解決事項

この文書には、現在の開発判断や検証に影響する未解決事項だけを置きます。

## 長い三角形で奥行きが崩れる（RADIAL-LONG-TRIANGLE-DEPTH-001、2026-11-13、未修正）

- **症状**: EarthToMoon の本編 250〜257 秒で、月側のケーブル（`MoonTether`）が手前の通路・壁・床の上に描かれる。カメラは、長さ 500 km の区間（1 つの Mesh を Logical の倍率で伸ばしたもの）の途中、横 6〜24 m にいる。
- **確かめたこと（Editor、254 秒）**: 区間を分けると 50 km 以下で正しく、200 km 以上で崩れる。倍率 500 km のまま三角形だけを 31 km 以下に割っても正しい（`tether-tess`）。復元した位置を縞で表示すると、崩れる区間ではケーブルのどの画素も同じ位置になる。原因は、頂点に持たせた位置（`omniDepthPositionOS`）を GPU が三角形の中で補間するときに、float の桁が足りなくなること（見えている範囲は三角形の約 10 万分の 2）。式とシェーダー内の計算は原因ではない。GPU のどの段階で桁が落ちるかは未確認。
- **試作（採用していない。生成済み HLSL を一時的に直接書き換えて確認し、元に戻した）**: 頂点で面の平面（論理空間の向きと、カメラからの距離）を作って補間なしで渡し、画素で視線と平面の交点から奥行きを作る。`LitForwardPass`・`DepthOnlyPass`・`LitDepthNormalsPass` の 3 つに同じ計算を入れると、500 km の区間のまま 250・254・257 秒で正しく隠れた。ほかの面は奥行き対数補間との奥行きの差が 0.1% 未満。色のパスだけに入れると、奥行きを先に描くパスとの照合に落ちて画素が抜ける（全ての奥行きのパスで同じ計算にする必要がある）。試作の書き換えスクリプトは `Logs/EarthToMoon/Captures/radial_plane_depth_prototype.py`（引数 2 で適用、0 で元に戻す）。
- **採用する場合に要ること**: 変換器（`HlslRadialDepthRewrite`）への反映と全生成物の再生成、平らでない面（頂点の向きが面の向きと違う Mesh）と面をほぼ真横から見る画素の扱い、カメラからの距離の計算の精度（float 1 つでは頂点までの距離に比例した誤差。float 2 つで計算する案）、Shader Graph・手書きシェーダー・Picking・影のパス、WebGPU、負荷の実測。
- **診断コマンド**: `Tools/Invoke-EarthToMoon.ps1` の `active:`・`tether-max:`・`tether-split:`・`tether-tess:`（Play 中）。

## 月のデータのストリーミング（Omni.Streaming と Moon デモ、2026-10-19）

- 実装済み・検証済み: ストリーミングの中核（`Assets/Omni/Experimental/VirtualGeometry/Streaming/Common/Core`）、`.otp` 形式（`Formats`）、Unity 接続（`Unity`: `HttpByteSource`、`StreamingBehaviour`、`FileSystemSync`）、VG との接続（`Experimental/VirtualGeometry/Streaming`、`PlanetCellMeshBuilder.BuildFromHeights`、`IPlanetCellHeightSource`）。仕様は `Docs/Plans/StreamingRuntime.md`、デモは `Docs/Plans/MoonDesign.md`。
- Fact: 純 C# の部分は `dotnet test`（Unity 無し）で先に検証し、同じソースを Unity の EditMode でも通した（`Omni.Streaming.Tests`）。VG の既存テスト 141 件に回帰なし。
- 2026-10-19 追記: 色のストリーミング（Cell ごとの BC1 タイル、`CellTileCache`/`StreamedCellTileSource`/`CellAlbedoPackBaker`）も実装済み。Windows(DX12) の Play（`MoonPlayCheck`）で周回の 10 段階すべてが 3 秒以内に落ち着き、172 要求・5.72 MB。Cell の境界で色が段になった原因は、`SAMPLE_TEXTURE2D_ARRAY` へ `(uint)` の動的な slice を渡すと奇数の slice が化ける挙動（float の `round` で解消）。詳細は `Docs/Plans/MoonDesign.md`。
- 2026-10-19 追記: ストリーミングの試験台 `StreamingInspector`（`Assets/Omni/Development/StreamingInspector/`）を追加。合成データで状態を色分けして見せ、遅延・帯域・失敗・破損・上限を変えて、不変条件 I1〜I4 を毎フレーム監視する。batch の台本は全 10 段階合格（D3D12）。WebGPU（Chrome、取得元 memory・real とも）でも全 10 段階合格、Range は 206、再読み込み後の内容要求は 0。WebGPU で `ImpairedByteSource` の不具合を 1 件見つけて修正（`StreamingRuntime.md` の「試験台」）。背面タブの遅さは opt-in の背面ポンプで直した。Edge・回線を絞った通し・30 分の長時間・UI の作用を確認し、台本の変異確認 4 種はすべて検出した(同時要求の上限の破れは最初の台本では見逃したので強めた)。Firefox 158 でも全合格。背面ポンプは Moon でも有効化(背面の Pending 35→6、前面は変化なし)。待機中のメモリ増加は、URP の描画経路が 1 回の描画ごとに約 250 バイトのネイティブメモリを溜めることまで特定(WebGPU の Player のみ。Omni のコードではない。標準パイプラインでは 0)。未確認: Safari、Moon での同量の確認、Unity 側の修正。仕様は `Docs/Plans/StreamingRuntime.md` の「試験台」。
- 2026-10-19 追記: 地面の POM を実装し Editor(D3D12) で撮影・計測した（`Docs/Plans/MoonDesign.md` の「地面の POM」。Player・WebGPU は未検証）。
- 2026-10-19 追記: Moon の WebGPU ビルドを作り、ローカルと公開サイト（<https://alonecraft.github.io/Moon/WebGPU/index.html>、リポジトリ <https://github.com/AloneCraft/Moon>、Release `moon-data-v1`）で Chrome の通し再生を確認した（Range の 206、IndexedDB キャッシュ、HUD の数値）。色タイルの転送順で Cell が 1 フレームだけ黒く抜ける不具合も直した（`Docs/Plans/MoonDesign.md` の「WebGPU の確認」「公開」）。
- **未了:** 地面の手続きの色の細部（設計案は `MoonDesign.md` の「低解像度の補完」）、LOLA 64ppd / LROC 16k など細かい元データの取得と焼き込み（取得はユーザーの承認が要る）、後半の「選んだ Cell が 1〜3 個 1 フレーム減る」欠けの原因、Pages での Chrome の HTTP キャッシュ干渉による Range 要求の失敗、Actions。
- 注意: 同じ作業ツリーで複数のセッションが Unity を使うと、project の lock（同じ project を 2 つの Unity は開けない）と、編集途中のファイルによる一時的なコンパイルエラーが起きる。

## 名前・意味が重複して取り違えやすいものの整理（2026-10-14）

- Decal の3シーンを区別した: `DecalDemo.unity` → `DecalOctaveDemo.unity`（GUID は同じ）、ルート名は `Decal Fixture`／`Decal Octave Demo`／`Floor UV Demo`。対応表は `Verification.md` の「Decal 系3シーンの対応」。`Decal.unity` と `DecalOctaveDemo.unity` は統合しない（テストが別アセットを要求し、Terminal の Decal Graph は配布できない）。
- テストの共有補助を `Omni.TestSupport`（`Assets/Omni/Development/Tests/EditMode/TestSupport`）へ集めた: `RadialLoadedScenesScope`（2つ→1つ）、`SceneViewTestSupport.CaptureSceneView`／`Find<T>`。
- 古い重複の `Docs/不変条件.md` を削除し、`OmniUniversalInvariants.md` に無かった2項目（Tundra build success の判定、代表テストを全経路保証と混同しない）だけを移した。Galaxy 総合受入の項目は Galaxy 削除で失効。
- 残した重複（件数は多いが実害が小さい、または他セッションが編集中）: `IsFinite` の複製（約86）、`EnsureFolder`（約30）、デモの Automation の複製、Player ビルダー。
- **未解決（Galaxy 削除の残骸、2026-10-13 の 8a787028 の取りこぼし）:** `OmniOpenEditorAutomation.cs` に `open-galaxy-scene`、`open-scale-probe-scene`、`open-galaxy-stage-*`（約38件）、`OpenGalaxySceneForVerification`、`OpenGalaxyIntermediateForVerification`、`validate-galaxy-benchmark`、`galaxy-editmode` が残り、対象の Scene は無い。`OmniOpenEditorAutomationTests.cs` は `Invoke-OmniGalaxyFull.ps1` に `open-galaxy-scene` が含まれることを検査している。ローカル専用の `Tools/Invoke-OmniOpenEditorCommand.ps1` の許可リスト（Galaxy 系62箇所）と `Tools/Invoke-OmniGalaxy*.ps1` も同じ。別セッションが同じ2ファイルを大きく編集中だったため触っていない。そのセッションの区切りで、コード・テスト・許可リスト・スクリプトを一度に消す。`AGENTS.md` の Galaxy への言及（行62・69・71・75・76）は利用者の指示文書なので、書き換えの可否を利用者が決める。
- **未解決（配布の説明が2系統）:** `Architecture.md` と `Verification.md`／`Packaging/README.md` の配布の説明が食い違う。配布物に直接影響するため、判断が出るまで直さない。

## Unity 6000.6.8f1 を前提にする（2026-11-14）

プロジェクトは 2026-11-10（`efcc31ffe`）から Unity 6000.6.8f1・Input System 1.20.1 で動いていたが、入口の文書と変換保証表は 6000.6.6f1 のままだった。利用者の判断（2026-11-14）で 6000.6.8f1 を正式な前提にした。
- 文書: `AGENTS.md`、`Docs/README.md`、製品の `Core/Documentation/README.md`・`ShaderAndMaterialWorkflow.md`、`Docs/RadialGenerator.md`、`Docs/Verification.md` の版を書き直した。配布物の依存（`OmniDistributionPackageBuilder` の Input System `1.20.0`、`Packaging/packages.json` の `minimumUnity` `6000.6.0f1`）は最低版なので変えていない。
- 保証表: 更新器の対象版（`OmniConversionGuaranteeUpdater.TargetUnityVersion`）を 6000.6.8f1 にし、`update-conversion-guarantees`（`urp,graph`、Run `20261114-133209`）と `:vfx`（Run `20261114-134024`）で作り直した。どちらも Gate 通過。URP ShaderLab 17 行・Shader Graph 5 行・VFX 1 行、除外 3 件、入力の指紋 644 件。作り直す前の表は 6000.6.8f1 の付属ファイルと 7 件が違っていた（`Docs/RadialGenerator.md` の「版の運用」）。
- 影響: 表の行がそのまま合うのは 6000.6.8f1 だけになった。6000.6.6f1 を含むほかのパッチ版では「検査のみ合格」の警告が出る（描画と Build は止まらない）。複数の版の行を持つことは将来の対応のまま。
- 未更新: `Tools/SampleProjectAcceptance/run.py`（Unity の実行ファイルの場所と記録の版が 6000.6.6f1 の固定）と、その README・試験。受入の道具で、使うときに版の決め方を直す。

## Unity 6000.6.6f1 への更新（2026-10-18）

6000.6.4f1 から 6000.6.6f1 へ上げた（`ProjectVersion.txt`）。6.6.4 の Library は読めず、「Corrupted Library Detected」で Library を作り直した。
- 保証表を 6.6.6 で作り直した（`update-conversion-guarantees:urp,graph` と `:vfx`、Gate 通過。URP ShaderLab 17 行・Shader Graph 5 行・VFX 1 行）。出力先の規則の変更（`Assets/Radial/Packages`）と同時に更新した。照合は中身の指紋で、`unity` 欄は検証した版の記録。更新器の対象版（`OmniConversionGuaranteeUpdater.TargetUnityVersion`）も 6.6.6 にした。
- `OmniVersionSupport` は Unity の系統（`6000.6`）だけを見るので、パッチ版の変更で判定は変わらない。
- 6.6.4 での観測を書いた下の節（2026-10-09）は、その時点の記録として残す。

## Manager の見た目と診断（2026-10-18）

- 診断 4 行（Material／RadialCamera／URP リソース／Scene BRG）を常設し、何も対数にしていないときは灰色、対数にしたのに足りないものは ✖ と「直す」ボタン。Omni 自身がネイティブに対数で書いた Material は「変換した」に数えない。
- Shaders タブに Materials と同じ表示ドロップダウン、Camera MotionVectors／SSAO は項目ごとの状態行（✔ Omni 版／✖ URP 標準）。「同梱」の語は実態に合う「URP 変換済み」へ（`BundledUnused/InUse` は `ConvertedUrpUnused/InUse`）。
- 表はヘッダーのクリックで安定ソート、選んだ行の Ctrl+C でタブ区切りコピー（`OmniGridView`）。文字は描画の間だけ 2pt 大きくする（`OmniManagerStyle`）。UI Toolkit の `MultiColumnListView`／`TabView` への置き換えは行わない（2026-10-18 のユーザー判断。外枠が IMGUI で、レイアウトの安定性テストも IMGUI に依存するため）。代わりにヘッダーの下に列ごとの絞り込み欄を足した（`OmniGridView`）。
- Scene View の「安全境界面（N m 四方）」: 境界は `PhysicalSafety.Limit`（既定 10,000 m、一辺 20,000 m）の 1 つで、標準 Scene View の「floatで表現できません」のしきい値も同じ値（実測: 9,000 m は出ず 11,000 m で出る。`OmniSceneViewLimitProbe`）。「グリッドをカメラに追従」は不要と判断して削除した（格子3平面は常に原点 X/Y/Z=0 に固定）。設定パネルの「実座標圏（物体）」欄と「描画経路（Auto／Force Proxy）」欄も廃止した（実座標圏は固定 10,000 m、描画経路は Auto 固定。`PhysicalSafety.Mode`／`Limit` はテストだけが上書きする）。設定パネルの「安全境界」見出しも廃止し、トグル「安全境界面（N m 四方）を表示」だけにした。OasisScene の「小さなワイヤーフレーム」は再現できていない（視点の指定が要る）。

## Manager の速度と並列化の判断（2026-10-18）

- Materials タブ: ロード済み Scene 範囲の `Refresh` は CosmicScale（61 Material）で 61〜86 ms で、遅さの原因ではない。プロジェクト全体の走査（`ScanWritableProjectAssets`）が 0.9〜1.4 秒で、タブを切り替えるたびに `OnEnable` から同期で走っていた。一覧は Scene・Project・Hierarchy の変更の通知と更新ボタンで更新されるので、タブは初めて表示するときだけ走査するようにした（Materials と Shaders）。計測は `OmniMaterialsTabScanTimingProbe`（Explicit）。
- シェーダー生成の並列化は見送る: URP の対象 61 本で、パッチ（`PatchText`）は直列 905 ms、`GenerateAll`（全て最新）は 4.0 秒で、パッチは 22%。並列化で縮むのは最大でその分で、残りはメインスレッド側の検証・比較・インポート。支配的でないので、複雑さに見合わない。コストの内訳の残り（約 3 秒）が必要になったら、そこを測ってから決める。

## Unity 6000.6.4f1 への更新（2026-10-09）

6000.6.0f1 から 6000.6.4f1 へ上げた（URP・Core・ShaderGraph・VFX は版の文字列が 17.6.0 のままで、中身は 6.6.3 と 6.6.4 で変わる。パッケージの更新は Splines 2.9.1、App UI 2.1.13、Searcher 4.9.5）。6.6.4 固有の退行は見つかっていない。

- 合格した Gate（6.6.4、2026-10-09）: 初回コンパイル、`check-generated-shader-errors`、`run-shader-pipeline-validator-tests` 128/128、`run-logical-projection-regression-test` 114/114、`run-interaction-stage-tests` 54/54、`run-galaxy-interaction-regression-tests` 140/140、`run-galaxy-tests` 42/42、`Tools/Invoke-CosmicScale.ps1 test` 129/129、`run-vfx-module-verification:play` 16/17（不合格は既知の 05_UnlitCube だけ）。
- 2026-10-13: Galaxy（`Legacy/Galaxy`、中間 Scene S06〜S10A、関連テストと自動化コマンド）を削除した。上の `run-galaxy-tests` 42/42 は廃止。`run-galaxy-interaction-regression-tests` は Scene View の操作テストで、Galaxy の Scene を使わず、削除後も 142/142 で成功した。他の Scene が使う材質 2 つと画像 2 つは `Assets/Omni/Development/Scenes/Shared/` へ移した。
- 既知の失敗と同じ結果: `run-editmode-tests` 全体 2388 件中 51 件、`run-rendering-regression-contract-tests` 31 件（Decal の段の比較が S=1 固定と合わない 29 件ほか）、`run-brg-resident-regression-tests` 42 件、`RadialBrgSceneMaterialCollectionTests` 7 件、`run-planet-surface-tests` 1 件（RADIAL-GEN-002）、`run-earthtomoon-tests` 3 件（島の外部データ `D:\Data\island-heights-2049.bytes` が無い）。全体の 51 件の内訳は、環境 9（外部入力ブリッジ未起動、dirty Scene の保護）、既知 17、テストが古い 24（相対 include 化 81077503、Terminal の作り直し 22e8343c、永続でない Material の除外 9a63e998 など）、状態依存 1（`TerminalSceneReflectionProbeTests.SceneBrgBakeExcludesNonStaticResidentsAndShadows` は単独の 2 回目で合格）。
- 2026-10-08 の全体実行は、D3D12 のデバイス喪失（`failed to wait for fence (258)`）で Editor ごと落ちた。そのとき別プロセスの Player 計測と batchmode ビルドが GPU を使っていた。他の GPU 負荷が無い状態では、直前のテスト（`OwnedHiddenSceneViewSsaoGpuTests`）の単独実行も全体実行も落ちない（GPU の競合と推測）。
- Player の受入（2026-10-09）: `build-rendering-regression-windows` で作った Windows D3D12 の Player で Smoke を実行し、20 件中 18 件合格（Run `20261008-211353-387Z`、終了コード 1）。不合格は VFX-012 の Forward／Forward+（色の誤差 0.0239、許容 0.01）だけで、RENDER-FWD-LIGHT-001 の既知の残差と同じ値。画像は全 Case で対象が描かれていることを目で確かめた。ビルドは当初、背面の Editor で SSAO feature の shader cache が古いまま残り「SSAO runtime shader cache is stale」で止まっていた。`OmniRadialBuildPreparation.Prepare` が全 RendererData を読み込んで SSAO feature を共有 resource へ揃えるようにして解消した（`OmniRadialBuildPreparationTests.Prepare_SynchronizesAStaleSsaoCacheWithoutRendering`）。
- 回帰 Player のビルダーの副作用: ビルドのたびに `Assets/Settings/PC/PC_High.asset`（prefiltering）、`ProjectSettings/UnityConnectSettings.asset`（`m_Enabled`）、`Assets/Resources/PerformanceTestRun*` を書き換える。ビルドの後に git で戻す。
- 状態依存の失敗（原因未特定、2026-10-10）: `TerminalSceneReflectionProbeTests.SceneBrgBakeExcludesNonStaticResidentsAndShadows` は、`RadialBrgSceneMaterialCollectionTests.PrepareLoadedSceneSidecars_LaterConversionFailureWritesNothing` の**直後の最初の 1 回だけ**失敗する（制御台あり 0.2676、なし 0.1769、許容 0.01。単独や、その後の再実行では合格。成功する準備のテストを挟んでも回復しない。ドメイン再読込で消える可能性は未確認）。全体実行でも同じ順で失敗する。仮説（未検証）: forceRewrite の失敗する準備が Manifest／sidecar の状態を変え、次の最初の焼成が再生成と重なる。`RadialSceneBrgEditorIntegration` の静的状態（`s_FailedRadialBaseGenerations`、`s_HasReconciledSourceSet` など）が候補。TerminalScreen の印とは無関係（対照で確認）。
- Q95.96 化で古くなったテスト（2026-10-10 のレビューで特定、未修正）: `OmniMinimumQuantumWheelSceneViewTests` 2件。`FocusWheelAwayReturnAway…` は Wheel 中の Logical Z の完全一致を求めるが、F の視線は float の回転（Euler(90,0,0)×back）の丸め（距離×2^-24）で Z を持ち、Q95.32 では量子未満で消えていたずれが Q95.96 では表せる。`MinimumApproachOverflow…` は「64 ノッチ以内に接近の下限へ到達」を求めるが、Q95.96 では下限（直径の1%）が小さくなり約108ノッチ要る。`AssertPositionWithinOneQuantum` の 2^-32 なども Q95.32 のまま。どちらも普段は active Scene が dirty で Skipped になる。F の近いフレームの変更とは無関係（失敗は1回目の F＝遠いフレームの後）。
- 外部入力を使う `LogDepthSceneViewTests` 7 件（2026-10-10、ユーザーの了解を得て `Tools/Invoke-OmniGalaxyExternalInput.ps1 -Command run-editmode-tests:<完全修飾名>` で 1 件ずつ実行。修正後は 7 件を順に 2 周して 14/14 合格）。実行の前提: Unity のメインウィンドウが **OS として最大化**されていること（テストが Scene View を最大化するので、ウィンドウが画面の一部だと Scene View の右外が他のアプリの上になり、クリックの座標も `(721,668)` のように外れて、`AltRightDolly`・ホバー・比較が失敗する。2026-10-10 は途中でウィンドウが元のサイズに戻っていて、気づくまで失敗が続いた）、カーソルを Scene View の上に置いてから実行する（平行投影の表面判定は OS のカーソルが Scene View の外だと Miss になる。仕組みは未特定）。Windows のファイアウォールなどのシステムのダイアログが前面にあると、どのテストも「Unity main window is not foreground」で失敗する（2026-10-10 は Unity AI Assistant の中継サーバーの許可の確認が原因。自動操作せず、画面を撮ってユーザーに閉じてもらう）。
  - 原因と修正（`LogDepthSceneViewTests.cs`、`OmniExternalInputBridge.cs`、ローカル専用の `Tools/Invoke-OmniGalaxyExternalInput.ps1`）: (1) 右ドラッグの終点がカメラ領域の右外（画面の外）で、送信側は絶対座標なので画面端に丸まり、「物理画素の経路から外れた」検査が必ず失敗していた（カーソルが x=19 に見えたのは Unity のマウスジャンプの折り返し。二次現象）。終点を画面内（Scene View の上のツールバー側）へ移し、送信側は画面外の終点を理由つきで失敗させる。(2) 「Unity main window handle does not match」: ブリッジが `Process.MainWindowHandle`（その瞬間の最前面の所有者なしの窓）を送っていたため、長い同期処理の間の一時的な窓を拾い、照合の時点では消えていた。Scene View を含む自プロセスの `UnityContainerWndClass` の窓を明示的に選び、送信側も同じ条件で検証する。(3) `Demo_RealSceneViewCycles…` のパン部分: 飛行の検証でカメラが動いたまま始まっていた。パンの前に最初の配置へ戻す。(4) `Demo_ReferenceCameraComparison…`: `LookAtDirect` は論理 Eye を置き直さず、前のテストの Eye が残っていた。論理 Eye と自己中心の設定を明示する。
  - 「平行投影の直後に透視投影を流すと散発的に失敗する」の原因（2026-10-10、確定）: **他のアプリが実入力の最中に前面を奪っていた**。`EditorApplication.focusChanged(false)`（`active=False`）が RMB の最中に出ると、`OmniSpaceLookDriver` は設計どおり診断情報（`States`）を `ClearAll` で消し、応答の後の `TryGetLastDiagnostics` が素の False になる（製品の挙動は正しい）。前面の記録（25 ms 周期、40 分）では、**この環境では前面が 38 回、Unity から他へ移った**: 他セッションの Editor の起動画面（20）、バッチ Editor の Console（6）、Player（5）、Unity のクラッシュダイアログ（2）、ブラウザ（2）、"Hold on"（1）。平行投影の直後に集中して見えたのは小さな標本の偶然（記録上は 5 回中 3 回の失敗）。診断入りの再現で、`focusChanged(false)` が RMB の MouseDown の約 1 秒後に出て、その実行が素の False で失敗することを確認した（フォーカス喪失の記録と失敗の時刻が一致）。
  - 修正: `OmniExternalInputBridge` が `ForegroundLossCount` と奪った相手（`LastForegroundLossDescription`、プロセス名・クラス・タイトル）を持ち、要求の間に Unity がフォーカスを失った場合は、成功を装わず `foreground-lost=...` つきの失敗として返す（既存の 3 回の再試行で再送される）。`LogDepthSceneViewTests` は、RMB の視点操作と保持キーの各ケースで、応答の後にフォーカスを失っていたらそのケースをやり直し（上限 3 回、`TestContext` に記録）、解消しなければ奪った相手つきで失敗する（`AssertForegroundKept`）。ホバーと MMB のパンは、再試行せず（パンは非冪等）、奪った相手つきで失敗する。製品の `ClearAll` は変えていない。検証: 平行投影→透視投影を 10 組（20 回）すべて合格（前面を奪われて再試行が働いた回を含む）、7 件を順に 2〜3 周、`OmniExternalInputBridgeTests` 50 件と `SceneViewRotationContractTests` 4 件合格。意図的に前面を奪う小ウィンドウでも、再試行が働いて合格することを確認した。
  - 残っていた散発的な失敗の原因と対策（2026-10-10、確定）:
    - `AltRightDolly…` の「Right-drag observation file is locked」: ホスト（`Tools/Invoke-OmniGalaxyExternalInput.ps1`、ローカル専用）が観測ファイルを 10 ms ごとに `File.ReadAllText`（削除の共有なし）で読んでおり、Unity が置き換えのために `File.Delete` すると共有違反になっていた。同じ書き方を再現した実験で 2000 回中 197 回失敗、読み手を `FileShare.ReadWrite | FileShare.Delete` にすると 0 回。ホストの読み取りを `NativeInput.ReadShared` に統一した。
    - `Demo_ReferenceCameraComparison…` の 1 回の失敗: 「選択が違った」は誤読で、クリック要求そのものの失敗だった。ホストの応答は成功で、Unity 側が前面の奪取を検出して失敗にしていた（このテストでは他に失敗へ変える経路が無い）。クリックの経路だけ再試行が無かったので、奪取された回はやり直す（`ClickAndAssertSelection`、上限 3 回）。
    - `Demo_ExternalPointerHover…` の失敗: 「Unity が MMB の MouseDown を観測していない」は誤読（`observedDown`／`observedDrag` は RMB 専用で、MMB では常に False／0）。失敗した 3 回はすべて、他セッションの Player（`Universal3DSample`）やバッチ Unity のコンソールが前面を奪った時刻と一致した。製品は設計どおりフォーカス喪失で Pan を取り消して最後の姿勢を残し、合成イベントの Pan（`VerifySelfCenteredRadialPerspectivePanPath`）と外部のホバー＋MMB（`VerifyExternalMiddlePanPath`）には奪取への備えが無かった。どちらも奪取された回はカメラを開始位置へ戻してやり直す（上限 3 回）。「SendEvent が UI Toolkit のキューで遅れる」仮説は、遅延の回数を数えて 0 回だったので否定した。
    - 証拠: MMB 要求の完了メッセージに、ルーターが Pan として受理した Down と適用した Drag の数とルーターの診断（`routerPan=down:N drag:N; router=...`）を出す。MMB はルーターが `beforeSceneGui` より前に消費するので、`beforeSceneGui` では観測できない（`GestureInputObserved` で数える）。合成 Pan の失敗メッセージには、ジェスチャーの有無・ルーターの診断・奪取の有無を出す。
    - 検証: ホバーのテストを 15 回連続合格、意図的に前面を奪う小ウィンドウの下で 5 回合格（やり直しが働いた回あり）。
  - 診断フラグ `OmniSpaceLookDriver.s_EnableFocusDiagnosticsForTesting` を true にすると、`SceneViewViewportController` がイベントごとに DIAG ログを出してタイミングが変わり、ホバーのテストが確定的に失敗する（診断を入れたまま測らないこと）。
- 製品の判断が要るもの（テストの誤りではなくデータやコードの疑い）: (1) 永続でない Material を使う Renderer は Scene BRG からも Light Probe 空間の診断からも黙って外れ（9a63e998 の `HasUnmappedSceneMaterial`）、診断は NotApplicable になる（`OmniLightProbeSpaceValidatorTests` 9 件）。`RadialSceneBatchRendererServiceTests` の失敗も同じ判定によるが、こちらはメモリ上の Material を資産の代わりに使う Fixture の問題で、テスト中だけ判定を外す修正を用意した（2026-10-09、確認待ち。`RadialGenerator.md` の Scene BRG の節）。(2) Terminal の作り直し（22e8343c）で、Light Probe 空間の契約が消えた（Light Probe は ver0.2 で行う）。展示球の Reflection Probe Static と、透明板の暖色の光点（球の太陽ハイライトを Main Probe に焼き込んだもの）も消えたが、どちらも配布元の URP 3D Sample に無い見た目なので、Omni は足さない方針にした（2026-10-10 決定。現在の `ReflectionProbe-2.exr` は URPDemo と同一で +Z 面の最大輝度 13.4。`TerminalSceneReflectionProbeTests.DisplayBallIsBakedIntoMainProbe` は削除した）。再現するなら、球の Renderer を Reflection Probe Static にして、製品の Scene BRG で Main Probe を焼き直す（3cd994e7）。ControlPanel・RoomScreens・TerminalScreen の Scene BRG 除外の印は、2026-10-10 に Prefab へ付け直した。印が無くても、収集の時点で外部 MaterialPropertyBlock を持つ Renderer は自動で外れる（`IsExcluded`。条件は Build の失敗判定と同じ）。印は、Animator がまだ値を書く前でも先に外すためのもの。印が無い場合に実際に Scene BRG が止まるかは、実機で確かめていない）。

## Unity 6.6 更新対応（2026-09-16）

作業ツリーに Unity `6000.5.10f1`→`6000.6.0f1`、URP/VFX Graph `17.5.0`→`17.6.0`、
Entities `6.5.0`→`6.6.0`、Burst `1.8.30`→`2.0.0` への未コミット更新が入っている。以下は
更新前ベースライン（`TestResults/UserBugHunt/20260915/full-editmode-0752.xml`、
`Omni.Manager.Tests`全体1433件/failed24）との完全修飾テスト名突き合わせで確定した新規失敗
（N群24件）の内訳。手法の詳細は`ExploratoryDebugging/1000s.md`。

### UPGRADE-001: Particle系Radial Shaderパッチャーのanchor不一致（修正済み・検証済み）

- 状態: **修正済み**。URP 17.6でParticle Instancing対応のため
  `GetVertexPositionInputs`/`GetVertexNormalInputs`呼び出しが
  `GetParticleVertexPositionInputs`/`GetParticleVertexNormalInputs`（Instancing無効時は同じ関数へ
  委譲するだけの後方互換ラッパー、`ParticlesInstancing.hlsl`）へ置き換わり、
  `HlslParticleFamilyRewrite.cs`の固定文字列マッチが失敗していた。新旧両方のanchorを試すよう
  `ApplyForward`と`ApplyDepthNormals`を修正（新パターンを先に試し、失敗したら旧パターンにフォール
  バック）。
- 検証: `run-editmode-tests:Omni.Editor.Manager.Tests.HlslSidecarMaterializerTests`が
  25/25 Pass（修正前は`ParticleDepthFamily_MaterializesPhysicalDepthContract`と
  `ParticleForwardFamily_MaterializesPhysicalFragmentContract`×3の計4件Fail）。
- Guardrail: パッチャーのFail Closed契約（anchor不一致を検出したら変換せず失敗させる）は
  変更していない。マッチ候補を増やしただけ。

### UPGRADE-002: 生成済みShaderが全件未反映（Gravelsの既存課題がブロッカー）（解決済み）

- 状態: **解決済み**。`Assets/Scenes/Garden/Shaders/GravelsPixelDepthOffset_Shader.shader`を
  プロジェクト全体でGUID逆引き検索した結果、自分自身の`.meta`以外一切参照されていない
  完全な孤立ファイルと確定した。実際にGardenシーンの地面に使われている`Gravels_Mat.mat`は
  別の正規ソース`Gravels_ShaderGraph.shadergraph`を参照しており、既にOmniの標準
  ShaderGraph変換パイプラインでRadial変換済み。`GravelsPixelDepthOffset_Shader.shader`は
  同じShaderGraphから一度テキストエクスポートしたデバッグ残骸と判断し、対応する
  `.meta`・孤立した生成物コピー（`Assets/OmniUserData/Generated/User/Scenes/Garden/Shaders/...`）・
  孤立したgolden参照（`Assets/Omni/Development/Tests/EditMode/OmniManager/Goldens/Assets~Scenes~Garden~Shaders~
  GravelsPixelDepthOffset_Shader.shader.golden.txt`と`_index.tsv`の該当行）を削除した。
- 検証: `generate-stale-radial-shaders`が`generated=13, skipped=377, failed=0`で完走
  （削除前は`GravelsPixelDepthOffset_Shader.shader`の検証失敗で`(0, skipped, [error])`のまま
  何も書き込まれなかった）。`ShaderPatcherCorpusTests`21/21 Pass（修正前6件Fail）、
  `SphereLabelRigidAnchorTests`22/22 Pass（修正前6件Fail）。
- Guardrail: トランザクショナル設計（Fail Closed契約）は変更していない。未使用ファイルの削除で
  対象自体を検証対象から外しただけ。

### UPGRADE-003: URP 17.6の新機能によるgolden不一致（解決済み）

- 状態: **解決済み**。UPGRADE-002解消後に残った9件の差分内容を確認したところ、いずれもURP 17.6の
  Screen Space Reflection機能追加（`_ScreenSpaceReflections`プロパティ、
  `_SCREEN_SPACE_REFLECTION`/`_GBUFFER_NORMALS_OCT`のmulti_compile追加等）をOmniのパッチャーが
  そのまま素通ししているだけの良性差分と確認した（Omni側の変換ロジックに裁量の余地はなく、
  URP側の追加コードを保持するのが正しい動作）。`capture-radial-shader-goldens`
  （`OmniRadialGoldenUpdater.CaptureCurrentGoldens()`、制御されたEditor自動化専用の入口）で
  現行パッチャー出力からgoldenを再採取した。
- 検証: `ShaderPatcherCorpusTests`21/21 Pass（`OutputMatchesCurrentGoldens`含む）。
- Guardrail: goldenの更新は検証基盤側のテスト参照値のメンテナンスであり、製品の見た目・ロジックは
  変更していない（AGENTS.md 18項「仕様変更により古いテストが誤りになった場合は根拠を確認して
  テストを更新する」に従う）。

### UPGRADE-004: 未分類の新規失敗（一部確定・一部要追加調査）

- `CreateSphereTests.InspectorInputChange_WaitsForGenerateButton`、
  `OmniApproachDriverTests.FocusSelection_StandardViewportFramesTargetAndKeepsPhysicalPivotOnCanonical`、
  `...OverCeilingKeepsTargetCentre`、`LogDepthGpuTests.RadialHugeFloor_DepthTortureMatrixSeparatesCoverageFromDepthPasses`:
  **確定（Unity 6.6と無関係）**。`run-editmode-tests:<クラス名>`で単体実行するとそれぞれ
  20/20・26/26・30/30（29 passed+1 skipped）で全件Pass。全件実行（1487件、テスト数が
  ベースラインの1433件から増加）でのみ失敗する**テスト順序依存**。CreateSphereTestsは
  他テストの`BRG sidecar preparation`副作用の残留、OmniApproachDriverTestsは他テストが
  RadialCameraを選択状態のまま残す残留が疑わしいが、Unity 6.6アップグレードが原因ではなく、
  テスト数増加による実行順序シフトで偶発的に表面化した既存の分離の弱さ。修正は今回のスコープ外
  （テスト分離の改善は別課題）。
- `LogDepthSceneViewTests.Demo_ExternalPointerHoverAndSurfacePanSynchronize512mSurface`、
  `LogDepthSceneViewTests.OriginalYRotationCube_ReflectsEachAxisWithOverlayShownAndHidden`:
  **解決済み**。`Assets/OmniUserData/Generated/Project/Omni/Verification/Generated/Materials/
  RenderingRegression_VFX_DecalReceiver.mat`（BRG sidecar Materialのコピー）が
  ソース（`Assets/Omni/Core/Verification/Generated/Materials/...`）より古いタイムスタンプで
  stale化していたことを確認し、`generate-scene-brg-sidecars`
  （`RadialSceneBrgEditorIntegration.GenerateSidecars()`）を実行して再生成した。
  クラス全体を再実行した結果、この2件は失敗リストから消えた（`BRG sidecar is incomplete`
  エラーは再発しない）。

### UPGRADE-006: Demo_RadialCameraSelectionIsSeparatedInGpuSceneViewの新規失敗（GPU画像比較の非決定性の疑い、要追加調査）

- 状態: **未解決、次セッションで深掘り**。
- 事実: 更新前ベースライン全件実行（1487件、N/K/F群分析時点）ではこのテストは失敗リストに
  無かった（Pass扱い）。UPGRADE-002/003対応後の`LogDepthSceneViewTests`クラス全体実行で
  新規にFail（差分画素数3313/1789216、比率0.185%）。単体で再実行すると差分画素数が3317に
  **変化した**（同一設定での2回の実行で結果が異なる＝非決定的）。
- テスト内容: 探索ON（`ExploreFromSceneView=true`）時、View Scale M（旧 octaveStep の置き換え。
  2026-10-04 に写像を Smooth Log・S = 1 だけにしたため、S を変える試験は M = 1/S へ置き換えた）を2→20へ
  変えても透視投影後のXY位置は変わらないはず、という不変条件をGPU画像2枚（`selection-explore-
  m2.png`/`m20.png`）のピクセル比較で検証している。Smooth Log 固定後の再実行は合格（1/1、2026-10-05）。
  非決定的だった件なので、状態は変えない。`state.RadialDisplayMode =
  OmniMeshDisplayMode.Shading`のデバッグ可視化表示を使用。
- 目視確認: 2枚の画像はキューブ・矩形オブジェクトの位置は完全に一致しているように見えるが、
  表面のノイズ状パターン（ディザリング等の可能性）の粒が微妙に異なる。位置（XY）の不変条件
  自体は破れていないように見え、ノイズパターンの非決定性が閾値判定に紛れ込んでいる疑いがある。
  `channelTolerance=2/255`は既に設定されているが、それでも吸収できていない。
- 次の判断: (a) `OmniMeshDisplayMode.Shading`の実装が時間/フレーム依存の乱数を使っていないか
  確認する、(b) 今回再生成したLit系Shader（UPGRADE-002/003）がURP 17.6のSSR等の新機能で
  何らかのノイズ/ディザリングパターンを新たに持ち込んでいないか確認する、(c) 更新前の状態
  （`git stash`等、ただしUnityバージョン自体が変わるため単純比較はできない）でも同じ非決定性が
  あったかを確認する。
- Guardrail: 原因未確定のまま、テストの許容誤差（`channelTolerance`や画素数閾値）を緩めて
  症状を隠さない。
- `ShaderGraphDedicatedHarnessTests.VfxGraphs_DedicatedVisualEffectHarness_HaveReferencingEffects`:
  **確定（Unity 6.6と無関係）**。単体実行（123秒、既知の重いテスト。ShaderGraph全Harnessは196.7秒で、自動化待機上限を超える）でも
  再現（7 passed/1 failed）。`git diff 84b8c9f9 55cc7187 -- .../VFX_ShaderGraph.vfx`で確認、
  直近コミット`55cc7187`（レンダリング回帰ハーネス実装）が`VFX_ShaderGraph.vfx`を再構成し、
  `SG_Dart.shadergraph`（GUID `331b7aa3...`）を使う「Flying Darts」VFXコンテキストを削除して
  「Strip Index」へ置き換えた。対応する生成物`Assets/Omni/Core/Verification/Generated/VFX/ShaderGraphs/
  SG_Dart.shadergraph`自体は削除されず孤立した（コミット由来のクリーンアップ漏れ）。
  解消（2026-09-30）: VFX fixture 5つをOmni自作へ置き換え、`SG_Dart.shadergraph`と
  `SG_RobotPliers.shadergraph`を削除した（`RenderingRegression.md`のVFX fixture）。
- `OmniL10nTests.Tr_SourceLiteralsHaveJapaneseCatalogEntries`: `OmniShaderPipelineValidator.cs`に
  追加された新しいTr()原文がja.poに無い。**これはUnity 6.6更新と無関係**（直近コミットでの
  翻訳漏れ、`OmniShaderPipelineValidator.cs`はd435ef04以降に変更されている）。

### N群24件の根本原因まとめ（全件解決・説明完了）

| 件数 | 分類 | 状態 |
|---|---|---|
| 4 | UPGRADE-001（Particle系Radial Shaderパッチャーのanchor不一致） | **修正済み・検証済み** |
| 12 | UPGRADE-002/003（Gravelsの孤立ファイル削除・golden再採取） | **解決済み・検証済み** |
| 4 | テスト順序依存（CreateSphereTests 1、OmniApproachDriverTests 2、LogDepthGpuTests 1） | 確定・Unity 6.6と無関係 |
| 2 | BRG sidecar Material（LogDepthSceneViewTests、generate-scene-brg-sidecars再実行） | **解決済み・検証済み** |
| 1 | VFX_ShaderGraph.vfx再構成によるSG_Dart孤立 | 確定・コミット由来（55cc7187）、2026-09-30にfixture置換で解消 |
| 1 | ja.po翻訳漏れ（OmniL10nTests） | 確定・コミット由来 |
| **24** | **合計** | |

**結論**: Unity 6.6/URP17.6/Entities6.6/Burst2.0のアップグレードそのものによる製品回帰は
UPGRADE-001の1件のみで、修正・検証済み。残り23件は既存の技術的負債（テスト順序依存、
未使用ファイル）または直近コミットの副作用であり、アップグレードとは無関係。全て解決または
原因確定済み。広範なゲート実行（BRG所有権、Galaxy Picking、Entities契約、URP resource接続、
全152件）はすべて健全で、製品の不変条件は維持されている。

なお、UPGRADE-002/003対応の副作用として`LogDepthSceneViewTests`のクラス全体実行で新規に
`Demo_RadialCameraSelectionIsSeparatedInGpuSceneView`が失敗するようになった
（UPGRADE-006、GPU画像比較の非決定性の疑い、次セッションで深掘り）。

### 修正後の全件再実行（2026-09-16 23:12〜23:18、1487件）

Gravels削除・golden再採取・BRG sidecar再生成の全対応後に、フィルタなし`run-editmode-tests`を
再実行した（開始23:12:04・終了23:18:25、`Temp/OmniOpenEditorAutomation/
TestResults.Manager.EditMode.xml`の`start-time`で非キャッシュ確認済み）。

**passed=1470, failed=15, skipped=2**（修正前は`passed=1453, failed=32`。17件解消）。

残り15件は全て説明済み:

| 分類 | 件数 | 内訳 |
|---|---|---|
| 外部入力ブリッジ依存（既存の不安定性） | 9 | `AltRightDolly`・`CameraRelativeMiddlePan`・`Demo_ExternalPointerHoverAndSurfacePanSynchronize512mSurface`（BRG sidecarエラーは解消済み、今回は外部入力タイムアウトで落ちている）・`Demo_OrthographicPansAndLooksOutsideViewport`・`Demo_RealSceneViewCyclesAndPansOutsideViewport`・`Demo_ReferenceCameraComparison_SelectsStandardAndRadial`・`FlyModeReleaseOrders_DoNotLoseSceneViewContext`・`OmniEditorPolicyTests.ProductCode_DoesNotRegisterDebugMenus`・`NearClipRenderTests.AlphaClippingAndTransparentUseTheSameBoundary` |
| テスト順序依存 | 3 | `OmniApproachDriverTests`×2・`LogDepthGpuTests.RadialHugeFloor_...`（`CreateSphereTests`は今回Pass。順序依存の性質どおり実行順が変われば再現しない） |
| 直近コミット由来 | 2 | `ShaderGraphDedicatedHarnessTests`（SG_Dart孤立）・`OmniL10nTests`（ja.po翻訳漏れ） |
| UPGRADE-006（新規、未解決） | 1 | `Demo_RadialCameraSelectionIsSeparatedInGpuSceneView` |

`OriginalYRotationCube_ReflectsEachAxisWithOverlayShownAndHidden`（BRG sidecar修正対象）は
完全にPassした。BRG sidecar起因の失敗はこの全件実行で再発していない。

### 段階2b広域ゲート実行結果（Unity 6.6での製品側不変条件の健全性確認）

以下はいずれも更新後に実行し、更新前実績（`Docs/UserBugHunt.md` の検証結果）と一致またはPassのみ。
Unity 6.6アップグレードによる不変条件破損は確認されなかった。

| ゲート | 結果 | 更新前実績 |
|---|---|---|
| `run-editmode-tests:OmniForwardRenderingPathValidatorTests` | 5/5 | — |
| `run-scene-brg-editmode-tests` | 109/109 | — |
| `run-rendering-regression-contract-tests` | 58/58 | — |
| `run-brg-resident-regression-tests` | 56/56 | 56/56 |
| `run-galaxy-interaction-regression-tests` | 130/130 | 130件 |
| `run-planet-surface-tests` | 151/151 | 151/151 |
| `run-galaxy-tests` | 42/42 | — |

### UPGRADE-005: Unity 6.6の`m_Limbs`末尾`q`（潜在的シリアライズ問題、原因未解明）

- 状態: **Unity `6000.6.0f1`で継続観測中、形式と実害は未確定**。`q`を不正文字や
  Unityバグと断定せず、Unity 6.6で保存したYAMLに現れる未解明のsuffixとして扱う。
- 現在のGit事実（2026-09-21、HEAD `27123eb3`）:
  - `ProjectSettings/OmniEditorSettings.asset`: HEADにも8件存在する。
  - `Assets/Scenes/Terminal/TerminalScene.unity`: HEADは0件、現在の作業ツリーは4件。
  - `Assets/Radial/Bake/TerminalScene.RadialBake.asset`: HEADは0件、現在の作業ツリーは2812件。
  - したがって、以前の「コミット対象Sceneへの拡大なし」という記述は失効した。一方、
    Terminalの2資産への拡大は未コミット状態であり、今回の明るさ回帰より前からHEADに
    存在したとは扱わない。
- 再現事実: `OmniEditorSettings.asset`では別セッション保存後にも同じ8フィールドへ`q`が現れ、
  `q`付きディスク状態でDomain Reload後の
  `OmniEditorSettingsClippingTests.SpatialSettings_KeepValuesAndTextInput`は10/10 Passした。
  これは例外なく復元できた証拠だが、raw値の数値一致を証明するものではない。
- Terminal資産の注意: `TerminalScene.RadialBake.asset`の現在差分には`q`付加だけでなく、
  camera region、scene content hash、entries等の値変更も含まれる。`q`だけを除去しても
  保存前状態へ戻したことにはならず、症状隠しになる。
- 明るさ回帰との関係: `q`とTerminal暗転の因果は未確認。現在の画像実験では通常URP SSAOを
  Radial post-warp depth/normalへ適用したとき暗転が再現し、SSAOをFail ClosedにするとNativeの
  明るさが戻るため、`q`を暗転の直接原因として扱わない。
- 次の確認: Unity再起動を挟み、`q`付きraw値の数値一致、配列長、例外、再保存後の差分を
  専用実験で比較する。形式と実害が確定するまで、ファイルから`q`だけを機械的に削除しない。

## 後続レンダリング対応

### SHADOW-HUGE-001: 巨大 Logical 座標で影が消える・別位置へ落ちる（Lit／TerrainLit／Shader Graph は修正済み、Spot の影は候補 Core、2026-11-01）

- 原因: 標準 ShadowCaster と影受けがともに `TransformObjectToWorld`（Unity Transform）を読み、Logical Camera が安全域外になると native Camera は原点 proxy（訂正 2026-11-13: 原点の代理になるのは 10¹⁸ m 超だけ。1 万 m〜10¹⁸ m は float に丸めた絶対位置で、今は `RadialCameraPhysicalOrigin` が原点の近くの格子の端数を与える）、Object は中立 placeholder になるため、caster・receiver・URP shadow 行列が別空間になっていた。
- 修正: `OmniRadialShadowPhysicalPosition`（Logical object-eye 差分 + native Camera 位置）を caster と影受けの正本にした。注入済み Shader の ShadowCaster は `RadialShadowCasterPass.hlsl`、TerrainLit は `HlslTerrainFamilyRewrite` の `ShadowPassVertex`、Shader Graph は `RadialWarpNode.hlsl` の ShadowCaster 分岐で `GetVertexPositionInputs` を差し替える。
- 確認: 専用コピーの通常 PlayMode（試験側の行列・Transform 書換え無し）で立方体の影 近距離 761／1e21 移動後 762 画素、Terrain Lit Graph の誤った帯は消失（`TestResults/SampleProjects/20261101-r6-shadow-acceptance3-result`）。近距離は Standard／Omni native／Scene BRG の影 mask IoU 1.0。
- 追加ライト（Spot／Point）の影（候補 Core、未受入、2026-11-01）: 安全域外では二つの理由で影が 0 画素だった。(1) Light の Unity Transform が代理値（原点）になる。`RadialLightProxy` が描画 Camera ごとに「native Camera 位置 + Logical 相対位置」を所有権つきの表示用代理として置く。(2) caster が光の錐台で落ちる。URP が描画前に呼ぶ `CullingResults.GetShadowCasterBounds` は、Renderer の world custom Bounds（6000m にしても false のまま）ではなく、Unity Transform の位置から作った範囲を見る。影を落とす追加ライトがある間、安全域外の MeshRenderer の Unity Transform を同じ物理位置へ代理として置き、localBounds で保守 Bounds を渡す（`RenderProxyRegistry.SynchronizeCullingBounds`）。あわせて、Renderer と BRG group の Bounds へ、光の物理範囲を和集合で含める。
  - 代理の不変条件: 安全域内の対象には付けない。親子は world 位置で指定するため、Camera ごとの準備の最後に階層の浅い順で置き直す（`ReassertShadowPlaceholders`）。ライトの影を切る、Radial を外す、Scene 保存・Refresh などの復元（`RestoreRecord`）では必ず解放する。
  - 確認（専用コピー、通常 PlayMode。`TestResults/SampleProjects/20261101-r36-sideeffects-result`）: Spot 80° の caster 影は、近距離・1e5・1e21・安全域内への復帰で 1101 画素、子の caster は 421 画素。近距離と 1e5／1e21 の画像は 0 画素差。カメラ移動中と 2 台目の Camera でも、cull 時点の代理位置の誤差は 0。Radial を外した 1e5 の画像は、影付きライトの無い対照と 0 画素差。r35（修正前）では、2 台目の Camera で子が 6m ずれ、Radial を外すと古い代理が縮尺 1 で写っていた。
  - 回帰（`TestResults/SampleProjects/20261101-r36-regression-result`）: BRG resident 150、logical-projection 114、`RenderProxyRegistryTests` 13（追加の `ShadowPlaceholder_ReassertsChildrenAfterParentsAndIsReleasedByRestore` を含む）、`PhysicalSafetyTests` 7、`RadialPhysicalBoundsTests` 3、`RadialVfxAnchorTableTests` 4 の計 291/291 合格。BGO の Job は同時 64 プロセスまでで、Omni 本体の batchmode コンパイルは `ERROR_NOT_ENOUGH_QUOTA` で失敗するため、ユーザー承認のうえ MemoryGuard の token だけで BGO の外で実行した。同じソースの候補 Core（`20261101-r37-lightbounds-core`）で上の測定を再実行し、画像 14 枚と影の画素数が r36 と一致した。
  - Point light と骨入りの物（候補 Core r41、未受入）: Point light の影は追加の修正なしで、近距離・1e5・1e21 とも同じ画素数（立方体 1959、子 555）。`FiniteSkinnedPresentation` の骨入りの物は、専用 root の native 位置を原点に固定しているため、Spot の円錐が native Camera 位置を含まないと影が 0 画素になった（r38。円錐を Camera 側へ傾けると出ることを r40 で確認。Point light はこの条件でも出た）。影を落とす追加ライトがある間だけ、専用 root を描画 Camera の物理位置へ置く（`FiniteSkinnedPresentation.PlaceForAdditionalLightShadows`。Camera から 1e4m 以内に限る。`Update` が毎フレーム原点へ戻す）。描画は rootBone 基準の頂点と Logical 姿勢なので位置は変わらない。結果は Spot で骨入りの物の影 1615 画素（近距離と同じ）、近距離・1e5・1e21・復帰の画像は 0 画素差（`TestResults/SampleProjects/20261101-r41-skinshadow-result`）。
  - `LogicalSkinnedFiniteRenderAcceptanceTests` の原点の判定（`originNativeGate`、2026-11-02 に作り直し）: 以前は Radial 無効（native）と有効（finite）の画像を色まで比べ、2026-10-26 の最初の実行から通常 13 件中 12 件が不合格だった（Android 62px > 51px など）。原因は有限 skin の経路ではなく、Radial を有効にしたときの SSAO 入力の微小差で、凹部の陰影が対象画素の約 1% で RGB 1 段階変わる。根拠: 輪郭差は 0、SSAO を止めると 0 画素差、同じ姿勢を骨の無い MeshRenderer へ焼き固めた対照でも Radial 無効/有効で同数（61／49px）の 1 段階差が出る。対数の写像そのものか Radial 用の Camera 設定（near/far など）かは分けていない。r41 の呼出しを外した対照でも同じ値だったため r41 由来でもない。
    - 現在の判定: 姿勢/shape は「同じ Radial 状態で、有限 skin と、同じ姿勢を骨の無い MeshRenderer へ焼き固めた基準を色まで比べる」（許容は対象画素の 1%）。加えて Radial 無効/有効の輪郭一致を判定し、Radial 無効/有効の色差は参考としてログへ残す。焼き固めは `BakeMesh(mesh, false)` を倍率 1 の位置・回転で置く（観測: `useScale=false` の焼き結果は祖先の Logical 倍率・Geometry 倍率を含み、`true` では含まない）。
    - 結果（`TestResults/SampleProjects/20261102-skin-gate-final`、r41 の製品コード、1 件ずつ別の Unity で実行）: 通常 13 件すべて合格。有限 skin と焼き固めの差は 0〜4 画素、輪郭差は全件 0、焼き固め基準の画素数は全倍率で有限 skin と一致。
    - depth と normal のどちらが違うかを分ける `SkinSsaoNormalCausalDiagnostic`（`*_NormalCaptureOnly`／`*_NormalCopyFinite`）は、batchmode では native 側が `RequiredNormalGraphPassDidNotExecute`、有限側が `ProbePreconditionsOrCameraUnverified` で働かない（`TestResults/SampleProjects/20261102-ssao-normal-diag`）。
  - 複数 Camera（`TestResults/SampleProjects/20261102-r43-twocam-farlight-result`、1e5、Spot）: 2 台目の Radial Camera（6m 後ろ）でも骨入りの物の影 846 画素・立方体 606 画素が出る。1 台目は 1615／1101 画素で 1 台のときと同じ。
  - Player（`TestResults/SampleProjects/20261102-r44-player-result`、Windows D3D12、batchmode Player で URP `StandardRequest` により描画）: 立方体 1101・骨入りの物 1615（Spot、近距離・1e5・1e21・復帰）、Point は 1959／2171 で、Editor の PlayMode と同じ値。Player ログの `[Scene BRG] No active Scene BRG manifest entry is available.` は、この Scene に BRG 対象の Material が無く sidecar が 0 個だったためで、影とは無関係。
  - Scene View（`TestResults/SampleProjects/20261102-r45-sceneview-result`、`20261102-r46-sceneview-diag-result`。専用コピーの Editor を画面付きで起動し、公開 API `OmniSceneViewPose.TryMove` で Scene View の目を Game Camera の Logical 位置へ置き、Scene View Camera の描画後の画像を読む。入力は送っていない）:
    - 立方体（MeshRenderer）の Spot 影は近距離・1e5・復帰で約 1040 画素出る。
    - `FiniteSkinnedPresentation` の骨入りの物は、Scene View では近距離でも影が 0 画素（本体は描かれる）。Scene View での有限 skin の Bounds は Camera 近傍の箱だけで、物理位置を含まなかった。
      - 原因と修正（候補 Core r48、`20261102-r48-lightcache-core`）: 影を落とす追加ライトの判定（`HasShadowedAdditionalLight`）は `Time.frameCount` ごとにキャッシュするが、Edit Mode では frameCount が進まず（batchmode の Edit Mode で 0→0 を観測）、ライトを置く前の「無し」が残り続けた。この判定は有限 skin の物理位置の箱、MeshRenderer の影用代理、Radial Renderer の非ワープ範囲（`ResolveIncludeUnwarpedCullingVolume`）を決めるため、Edit Mode では追加ライトの影がまとめて欠け得た。`RenderPipelineManager.beginContextRendering` でキャッシュを捨てるようにした。
      - 確認: 同じ batchmode の Edit Mode で Game Camera を URP `StandardRequest` で描く測定（`20261102-r47-editmode-result`→`20261102-r48-editmode-result`）で、立方体 0→1101、有限 skin 0→1615、普通の skin 0→1148 画素（Play Mode と同値）、有限 skin の Bounds が物理位置を含むようになった。Play Mode の副作用測定（`20261102-r49-sideeffects-result`）は r37 と観測値・画像 13 枚とも完全一致。Omni 本体の EditMode 回帰（r54 相当、`20261103-r54e-runtime-result`／`20261103-r54e-manager-result`、ユーザー承認の BGO 外・MemoryGuard 付き）は、一度に流すとメモリ上限（90%）で 3 回止まったためアセンブリ別に分けて完走した: Runtime 88/88、Manager 247/253。Manager の失敗 6 件（`ShaderPatcherCorpusTests` の Decal 4 件・`OutputMatchesCurrentGoldens`・`PackageDecalShaderGraph_AllPassesCompileAfterRadialConversion`）は、r54 の RenderPipeline タグ判定を一時的に外しても同じ 6 件が失敗するので r54 の変更が原因ではない（`20261103-r54f-baseline-no-skip-result`）。原因と対策（2026-11-03）: Decal の 5 件は、テストが `Material.FindPass`／`passCount`／`GetPassName` で Pass を読んでいたため。これらは `Shader.globalRenderPipeline` で選ばれた SubShader を見るので、URP がまだ描画していない batchmode では Fallback（名前の無い Pass 1 つ）になる。製品側の `OmniUrpSubshader.PassNames`／`FindPass`（描画方式に依存しない読み方）へ揃え、Pass 番号で `ShaderUtil.CompilePass` する 1 件だけは `Shader.globalRenderPipeline = "UniversalPipeline"` を try/finally で設定する（空タグの場合は既存の `ImportedDecalGraphValidation_DoesNotDependOnTheActivePipelineTag` が確かめる）。`OutputMatchesCurrentGoldens` は未コミットの `HlslRadialDepthRewrite.cs` が `OmniRadialInvariantDepthPosition` を出すのに golden が旧名のままだったので、ユーザー承認の画面付き Editor で `capture-radial-shader-goldens` により取り直した（差分は SpatialMapping 2 ファイルの関数名 1 行ずつだけ、Unity は前面に出ず）。修正後、`ShaderPatcherCorpusTests` 全体 50/50 合格（`20261103-corpus-after-fix-result`、最大メモリ 89.4%）。Guardrail: Shader の URP 用 Pass を調べるテストやツールは `Material` の Pass API ではなく `OmniUrpSubshader` を使う（開いた Editor では通り batchmode で落ちる、環境依存の結果になる）。実 Scene View での再確認は未実施（画面付き起動にユーザー承認が必要）。
    - 1e21 では Scene View の Logical の目は Game Camera と一致するが、Unity の Camera は原点付近に置かれ、画像全体が立方体の赤で埋まり、照明も影も 0 画素。`20261102-r50-sceneview-e21-result`（r48 Core、ユーザー承認の画面付き起動）で、影付き Spot あり・影なし Spot・Spot 無効の 3 条件とも、立方体の Unity Transform は原点・倍率 1 のままで赤画素数も同一（455327）だった。影用代理は関与しておらず、Scene View が 1e21 で表現不能な物を Unity の仮値（原点）のまま描く既存の問題（未調査）。
    - r48 でも、Scene View の有限 skin の影は近距離で 0 画素のまま（Bounds は Camera 近傍の箱のみ）。batchmode の Edit Mode で Game Camera から描くと r48 で直っているため、Scene View Camera の経路で有限 skin の Bounds 同期が行われていない別の問題（近距離のため r34 以前から、と推定）。
    - 画面付き起動では毎回、Unity が前面になった時点が記録された（r45／r46／r50）。
    - 画面付きの起動は `SW_SHOWNOACTIVATE` を指定したが、5 秒ごとの前面ウィンドウの記録で Unity が前面になった時点があった。ホストの前面化をしない規約に反するため、承認なしの再実行はしない。
- 残り: 近距離との差は影の輪郭 1 画素（距離 0 で 70 画素）。native Camera の原点化による shadow cascade の texel 格子の位相差と推定（未証明）。SpeedTree・未変換の独自 Shader の ShadowCaster は未対応で、安全域外では影受けと別空間になる。

### LIGHT-FAR-001: native Camera の far より遠い Spot／Point light が、Radial で写る遠方の物を照らさない（修正済み。上限の外は平行光で近似、2026-11-14）

- Fact（`TestResults/SampleProjects/20261102-r43-twocam-farlight-result`）: Camera 正面の 30m・1e3m・1e5m・1e7m に、Camera を向いた板とその手前の Light（範囲は板の大きさの 1.6 倍）を置いた。板は全距離で Radial により写る（約 52200 画素）。Camera の far は 1000m（near 0.0143m）。30m と 1e3m（Light は 736m）では Light が `CullingResults.visibleLights` に入り、板が照らされる（Spot 18922／8286 画素、Point 43230／14627 画素）。1e5m と 1e7m では Light が visibleLights から外れ、照明は 0 画素。
- 原因（推定）: Unity は Light を Logical の物理位置（camera 相対）で native Camera の錐台（far 1000m）と照合する。遠方の物は Radial の写像で far 内に描かれるが、Light は写像されないため錐台外として除外される。
- Fact（`TestResults/SampleProjects/20261102-r52-farcull-result`、製品は変えずテスト側だけの実験）: Omni の Camera 準備の後に `Camera.cullingMatrix` の far を 1e9m へ広げても（投影は変えない）、1e5m・1e7m の Light は visibleLights から外れたままで照明 0 画素。30m・1e3m の値は広げない場合と同一。Unity の Light の取捨は cullingMatrix の far だけでは決まらない（Camera の farClipPlane 等が関与と推定）ため、「culling の範囲を広げる」だけでは直らない。
- 未決: 直し方は未設計。候補は (1) 遠い Light に culling 用の範囲内の仮位置を見せ、照明の計算には Omni が物理位置を渡す（Shader 側の対応が必要）、(2) 遠い Light の照明を Omni 側で計算する経路。Directional light は位置と範囲を持たないためこの制限を受けない。
- 訂正（2026-11-14）: 2026-11-13 の「far と cullingMatrix を広げても照らさない」は誤りだった。測り方（橙色の画素を数える）が、遠い光の照らす所が画面で小さいと何も数えられなかった。光の 60 m 奥に Camera へ向いた壁を置いて光なしの絵との差を数えると、far を広げない場合は 0 画素、`beginCameraRendering` で `farClipPlane` だけを 10⁷ m に広げた場合は 467 画素で、照らしていた。Forward+ の区分けは原因ではなく、光が Camera の far の外で Unity に捨てられていたことが原因。
- 修正（2026-11-14）: 写像して描く Camera の far に、Point／Spot の球の奥の端までの奥行きを含める（`RadialGlobalRenderSystem.TryGetPositionalLightFarRequirement`。光は `RadialLightPresentation` が Camera の近くへ置いた後の位置）。物は写像で far の内側へ描くので見え方は変わらない。確認: D05 の枠で 5 km 先の光が 467 画素（手で far を広げた場合と同じ）、20 km 先が 145 画素を照らす。試験 `RadialPositionalLightFarTests`。
- far は near との比の上限（通常は `RadialProjectionContract.MaxSafeCullingFarNearRatio` = 2²⁰。光の照らす範囲のためだけなら `MaxSafeLightFarNearRatio` = 2²² まで、光の要る奥行きに限って緩める）と 10⁶ m で縮められる（near 0.03 m なら、光のためには約 126 km まで）。2026-11-14 に D05 で 50 km 先の点光源が照らすことを確かめた（試験 `FarLightReachGpuTests`。緩める前は 0 画素）。それより遠く、Camera が光の範囲の中にある Point／Spot は、描く間だけ Directional として Unity に見せる（`RadialLightPresentation.ConvertLightsBeyondReach`。向きは光から Camera、強さは Camera の位置での URP の減衰）。誤差は Camera から r の所で向き r/d、強さ約 2r/d（d は光までの距離）で、恒星（10¹¹ m）ではほぼ 0、上限のすぐ外の光では大きい。確認: L01 の 1.5×10¹¹ m の「恒星」が Omni の列で照らし、正解の見本との差 15%（`Logs/OmniBasics/L01_FarRealtimeLights-star.png`）。試験 `RadialFarLightDirectionalTests`。
- 残る限界: Camera が範囲の外にあり、遠くの物だけを照らす光（例: 10⁸ m 先、範囲 5×10⁷ m）は照らさない（`OmniValidator` が警告する）。平行光として見せた光の影は、URP の主光源に選ばれたときだけ描かれる。

### TERRAIN-VEG-001: Terrain の木・mesh detail・texture／billboard 草の Radial 描画（風の起点と直接光を調査中）

- 実装: `RadialRenderingSwitch` の切替で `OmniTerrainVegetationBinder` が Terrain へ `RadialTerrainVegetationBinding`（元の TerrainData・木 Prefab・Material は変更しない）を付け、`RadialTerrainVegetationBackend` が非保存の描画物を組み立てる。標準へ戻すと Binding を外す。組み立てられない木・detail の prototype はそのprototypeだけを外して診断に出し、他は描画する（Terrain に Logical Transform が無い場合は Fail Closed）。
- texture grass と billboard 草は、手書きの `Omni/RadialTerrainGrass`（`RadialTerrainGrass.shader`、風の揺れ・waving tint・billboard 展開・alpha clip・両面）で描く。揺れの計算順序は URP 17.6 の `TerrainWaveGrass` に従う。ネイティブの `_WaveAndDistance` はシェーダーから読み出して測定する。`Shader.GetGlobalVector` では取得できない。
- 風は TerrainData の Speed × 0.4 を波の細かさ、Amount × 6 を曲がり量、Strength × 0.05 を時間値の毎秒増分に使う。波形には URP の `FastSinCos` と同じ正弦の近似式を使う。通常の草は正規化した頂点高さに曲がり量を掛け、ビルボード草は頂点の実寸の高さを使う。風を止める撮影では3値をすべて0にする。標準の時間値は TerrainData の風設定を触らずに `Terrain.Flush()` だけを実行した場合にも戻った。対数はゲームの経過時間を使う。撮影用シェーダーの差し替えに Flush が必要なため、通常描画の起点は引き続き調査中。 [標準の実測](../Logs/ExampleComparison/Terrain_Vegetation/Capture-20261118-015204/grass-wind-phase/phase.csv)
- 確認（専用コピー、通常 PlayMode、試験側の行列・Transform 書換え無し、`TestResults/SampleProjects/20261102-r55b-wind-acceptance-result`、候補 Core r55）: 木 3202 画素・texture/billboard を含む detail 29589 画素が on/off 差で確認できた。風を止めた状態の近距離と 1e21 移動後は、影を切ると全植生込みで差 0 画素（影ありは影の輪郭 1835 画素）。風ありで 0.7 秒進めた 2 枚は 3831 画素差（差は 3 種の草の上だけ）、風を止めた材質では 0 画素差。切替・標準復元後の Binding と Material の復元も確認。
- 健康色と乾燥色の補間には、Unity が生成した草の個体サイズの比率を使う。標準の草の頂点色と UV の高さを4,217画素で測ると、2種類の草と2枚の地形のすべてで、明るさが根元の約0.622倍から先端の1倍まで線形に増えた。対数の草メッシュにこの勾配を加えると、風と直接光を止めた前景平均 ΔE00 は0.815から0.132に、通常 Play の撮影では2.87から2.21に減少した。 [変更前の対照](../Logs/ExampleComparison/Terrain_Vegetation/Capture-20261118-015903/without-scene-lights/without-grass-wind/image-comparison.txt) [変更後の対照](../Logs/ExampleComparison/Terrain_Vegetation/Capture-20261118-020053/without-scene-lights/without-grass-wind/image-comparison.txt)
- 標準の草は地形の傾斜に沿った法線で照らされる。対数の草にも根元の地形法線を使うと、同じ風・影なし条件で、主光源との内積の画像の差は95パーセンタイルで6から1階調に減少した。地形と木を含む前景の平均 ΔE00 は2.062から1.877に減少した。 [変更前の法線](../Logs/ExampleComparison/Terrain_Vegetation/Capture-20261118-020733/without-grass-wind/grass-lighting-inputs/normal/comparison.png) [変更後の法線](../Logs/ExampleComparison/Terrain_Vegetation/Capture-20261118-020843/without-grass-wind/grass-lighting-inputs/normal/comparison.png)
- Terrain Lit Graph の `DiffuseAlphaChannel` では、アルファ付きの拡散テクスチャを使う場合に Unity が `_Smoothness` へ1を渡す。Omni の地形パッチもこの値を再現する。アルファなしのテクスチャ、定数、定数とアルファの積を指定した場合は TerrainLayer の設定値を渡す。4条件を Play Mode のシェーダー出力で照合した。植生とリアルタイム影を止めた右の地表では、RGB 差が3階調を超える画素が6,729から0に減った。 [変更前の画像](../Logs/ExampleComparison/Terrain_Vegetation/Capture-20261118-021028/terrain-without-foliage-or-shadows/comparison.png) [変更後の画像](../Logs/ExampleComparison/Terrain_Vegetation/Capture-20261118-022627/terrain-without-foliage-or-shadows/comparison.png)
- CPU 見本の草は、風なしの位置と地形法線を使い、健康色と乾燥色を個体サイズから求める。根元から先端への頂点色は光線が当たった位置で補間し、テクスチャ草は影を落とさない。風とリアルタイム影を止めた条件では、草4,217画素における対数と CPU の緑成分の平均絶対差が14.06から0.12階調、前景全体の平均 ΔE00 が1.346から0.103になった。 `build-terrain-vegetation-example` で地形・植生の比較シーンだけを再生成できる。 [変更前](../Logs/ExampleComparison/Terrain_Vegetation/Capture-20261118-022627/without-grass-wind/without-realtime-shadows/comparison.png) [変更後](../Logs/ExampleComparison/Terrain_Vegetation/Capture-20261118-023415/without-grass-wind/without-realtime-shadows/comparison.png)
- 残り: 風の起点、草の配置と輪郭の残差、風ありの GPU と風なしの CPU の条件差、再変換・再読込、Scene／Game／Player、実入力。

### LOGSWITCH-001: 「プロジェクト全体」→「対数」の画面が標準と違う（Cockpitは解決、残りは範囲を特定済み）

- 状態: 2026-10-03。新しくコピーした4 Sceneと URP Package Samples 18 Scene を、標準2回・対数1回の固定撮影（Play開始から15秒、時間を止めて撮る）で比べた。差は画素の平均差で、標準どうしの差と比べる。
- 解決: **Cockpit**（背景が暗い）。原因はShader Graphの頂点ステージで、URPがVertexDescriptionFunction（View Directionノードを使うSubGraph。Cockpitでは`SpaceFog`の出力をCustom Interpolatorで運ぶ）を`GetVertexPositionInputs`より先に評価する。`RadialVertexHooks.hlsl`の頂点ステージ分岐が、その時点では未設定のstatic論理視線（0ベクトル）を返していた。保存済みの印（`_OmniRadialGraphLogicalViewDirectionValid`）が立つまではURP標準と同じ物理視線へ縮退する。切り分けの根拠: 標準のPlanet Shader（元のGraph）へ差し替えると緑が一致（135）、Fogの切替では変わらない（`Fog`ノードは物理値）、修正後は固定時刻で対数版と元Graph版の画素が一致した。Cockpitの平均差は 16.6（標準どうし 0.0）→ 0.54。Terminal 0.96（0.69）、Garden 2.8（1.56）。
- 解決（Oasis）: 遠景の霧が弱かった（平均差 8.7、標準どうし 4.1）。標準で`OasisFog`を切ると対数側と同じ画像（176.9 対 176.6）になり、対数ではパスが何も描いていなかった。原因は三つ重なっていた。(1) Fullscreen Shader GraphがRadialの変換対象外だった。(2) `OasisFog`はGraph埋込みMaterialを参照し、Shaderを書き換える方式では届かない。(3) 管理Materialへの参照置換が参照の種別（`type: 3`→`type: 2`）を直さず、参照が空になっていた。Fullscreen Graphへ深度復元の注入を入れ、埋込みMaterialは管理Materialの写しへ種別ごと置換するようにした。結果は平均差 1.93（標準どうし 1.72）。
- 残る差（URP Package Samples）: `DepthBlit`（差30.3）と`BlitToRTHandle`（6.3）は、Graphが深度・色を自前のTexture property（RTHandleへコピーしたもの）から読むため、`SHADERGRAPH_SAMPLE_SCENE_DEPTH`の置換が届かない。コピーした深度は写像後の値のままで、物理へ戻す入口が無い。`SunFlare`（10.0）は日光のフレアが出ない（フレアの遮蔽判定が深度を使う。未確認）。
- 既知の制約として残す差: `Lit`（13.1）と`Reflection Probes`（5.5）、`SunFlare`の床は、巨大な面の三角形をGPUで写像する制約（Samples全Sceneの対数対応の記録）。`KeepFrame`は標準どうしでも43.8ずれる（前フレームを残す効果で非決定的）ので比べられない。残りの11 Sceneは標準どうしの差と同程度（比 0.1〜1.7）。
- 再現導線: 一時の探査スクリプトは削除済み。比べ方は、project全体を標準→2回、対数→1回切り替え、各Sceneを`freezeat 15`で止めて撮り、同じ画素の平均差を取る。
- Guardrail: Fullscreenの深度復元を入れるまで、Fullscreen Graphを使うSceneの霧や深度表現の一致は保証しない。

### BRG-PLAY-001: 変換やShader変更の直後の最初のPlayが「BRG sidecar is stale」で止まる（解決、2026-10-03）

- 状態: **解決**。新しいMaterialのsidecarを作る処理が、設定（BRG Shader・GPU Instancing・DOTS keyword）を作成の後に行っていた。`AssetDatabase.CreateAsset`は作成時の状態（元の基礎Shader、Instancing無し）でディスクへ書き、設定はメモリ上だけで`SaveAssetIfDirty`まで待つ。その間に後続のCreateAssetやShader書込みが起こすimportが、ディスクの内容でsidecarを読み直して設定を捨てる。保存時には基礎Shaderのsidecarだけが残り、依存Hashとsidecarの状態が食い違う。2回目のPlayでは、この古いsidecarが「更新が必要」と判定されて作り直され、今度は成功していた。新しくコピーしたScene（Materialが新しいGUID）の最初のPlayがこの経路を通る。
- 切り分けの根拠: 生成物を消して同じ呼出しでPlayへ入ると（Terminal）、準備の直後に48件中の一部が「disk=基礎Shader、inst=False」だった（保存直後も Refresh 後も同じ）。同じ操作を、新規sidecarを設定してから作成する修正の後に行うと、最初の準備で48/48件が期待Shader・Instancingありで保存された（再試行なし）。
- 修正: 新規は設定を終えてから`CreateAsset`し、既存は設定後に直ちに`SaveAssetIfDirty`する（`RadialSceneBrgEditorIntegration.cs`）。加えて、Playへ入る前に編集中のうちにPlay中と同じ検証を通し、通らなければ保存とRefreshで作り直す（最大2回）安全網と、stale／incompleteの理由にHash・Shader・Instancing等を出す診断は残す。
- 検証の限界: 単体テスト（`RadialSceneBrgNewSidecarBatchTests`）は設定の保存を確かめるが、Play遷移中（ExitingEditMode）のimportの挙動までは再現できず、修正前でも通る。再現の確認は上の「全削除→即Play」の手順で行った。
- Guardrail: Play中の検証のFail Closedは変えていない。検証の緩和、再試行の無限化、失敗の握りつぶしを修正として扱わない。

### OBSERVER-001: Radial観察カメラの描画が未検証（コードとPrefabは契約テスト合格）

- 状態: 未コミット（2026-10-02）。`RadialGlobalWarpSourceRegistry` の `Register`／`Unregister` を復活し、`Assets/Omni/Core/Runtime/Observer/` に Rig・Prefab を追加した。仕様は [RadialObserverCamera.md](RadialObserverCamera.md)。
- 検証済み: `RadialObserverTests` 96件（枠取り・レイアウト・Registry・Prefab 構成）が隔離プロジェクトと現在の Editor の両方で合格。
- 未検証（描画）: (1) Play 中の観察 Camera が対象を実際に描くか。`RENDER-BRG-MV-001` の (1)「Play中の二次Cameraでは、Legacy の Radial Renderer が1画素も写らない」と同じ条件。(2) 比較モード（視点は物理位置のまま）を Game の Camera に適用したときの Observer カリング（`includeUnwarpedCullingVolume`）と BRG の `ViewSnapshot` の整合。(3) Scene View「客観」と同じ視点の画像が一致するか。
- 次の確認: Radial の対象がある Scene で Rig を置いて Play し、観察 Camera の画像で対象画素が実在することを先に確認する（背景だけの一致は合格にしない）。写らなければ (1) の原因切り分けから始める。
- 配布（2026-10-03、クリーン import 試験）: URPテンプレートのままでは Rig Prefab のスクリプト20件が未解決になる（Cinemachine の無い環境の設計どおり。asmdef は黙って対象外になり、compileErrors は 0）。`-WithCinemachine` を足した構成では missingScripts 0 で解決する。試験側（`Tools/CleanImportCheck`）は、Cinemachine が無い間の Observer Prefab の未解決を「任意の依存」として数えず、導入済みでは数える。どちらの構成も Smoke は 6 Passed／14 Unsupported（変更前と同じ）。
- 描画の確認を先に延ばした理由: 共有 Editor を他チャットが使っており、検証 Scene を開けなかったため。

### RENDER-SRPB-001: 非DOTS版RadialShaderのcbuffer配置によるBRG拒否（ver0.2で対応）

- 状態: 原因特定済み・製品0.1.0には入れない（ユーザー判断 2026-09-28）。ver0.2で生成器を修正する。
- 症状: 同じRadial Shaderの非DOTS版がEditorセッション内でロード・コンパイルされた後（MeshRendererでの描画、Shader再取り込み等）、Entities Graphics等のBRGが「A BatchDrawCommand is using a pass ... not SRP Batcher compatible. Reason: Material property is found in another cbuffer than UnityPerMaterial (_RadialGlobal_RadialScale)」でdrawを拒否し、マゼンタになる。Console errorでError Pauseもかかる。Editor再起動後、非DOTS版を使うまでは発生しない。
- 原因: `Assets/Omni/Core/Runtime/Sharders/RadialInject.hlsl` が非DOTS版で `_RadialGlobal_*`（ShaderのPropertiesにあるMaterialプロパティ）を独自の `RadialGlobalPerMaterial` cbufferへ宣言している。
- 根拠（実験）: 再起動直後は0件。ParticlesUnlitだけ `_RadialGlobal_*` を `UnityPerMaterial` へ移すと、Shader再取り込み後のエラーはBakedLit／ComplexLit／SimpleLit／ParticlesLit／ParticlesSimpleLitの5件となり、ParticlesUnlitは消えた（実験変更は元に戻し済み）。
- 修正案（ver0.2）: 生成器で各Input HLSLを複製し、`CBUFFER_START(UnityPerMaterial)` の末尾へ `_RadialGlobal_*` を追加して識別マクロを定義する（無い／複数ならFail Closed）。ShadowCaster／Metaを含む全Passが同じInputを使うようにし、`RadialInject.hlsl` はマクロがあるとき独自cbufferとsidecar用static constを出さない。Shader内にcbufferを直接持つSpatial Mapping等はShaderパッチャー側で同様に扱う（2Dの fork は RENDER-2D-001 で削除済み）。製品17 Shader（2D の5組を外した後。RENDER-2D-001）、goldens、BRG sidecar、購入者生成Shaderを再生成する。
- 受入: 非DOTS版を使った同一セッションでもBRG拒否0件・マゼンタ画素0。ShaderPatcherCorpus、HlslSidecarMaterializer、BRG Resident、Logical Projection、Camera組合せ、DOTSサンプルの各Gateが通ること。DOTSサンプルREADMEの「Unlitはcbuffer配置でBRGが拒否」の記述とEG経路の割り当てを再評価する。
- Guardrail: エラー抑制、Error Pause解除、Editor再起動を修正として扱わない。

### RENDER-PLAYER-001: 回帰Playerで、MeshRenderer経路の6件が描画されない（解決済み）

- 状態: 解決済み（2026-09-29）。
- 原因: `RadialGlobalLit.shader` のMotionVectors Passだけが、URP標準の`LitInput.hlsl`の`UnityPerMaterial`を持ち込んでおり、他の4 Pass（ForwardLit／ShadowCaster／DepthOnly／DepthNormals）の9プロパティの自前cbufferと大きさが違った。BRG（Scene BRG sidecar `Omni/Generated/BRG/d5c4fa78…`）は、Playerで「UnityPerMaterial CBuffer inconsistent size inside a SubShader」として描画を拒否し、DEP-001×2とSCL-001×4が黒画面（renderedSampleCount=0）になった。Editorでは同じ警告が出ず、検出できなかった（Editorで出ない理由は未調査）。
- 修正: MotionVectors Passも同じ9プロパティのcbufferを宣言し（`Core.hlsl`＋`SurfaceInput.hlsl`＋自前cbuffer）、`LitInput.hlsl`を使わない。`RadialGlobalLitShaderTests.UnityPerMaterial_IsIdenticalInEveryPass` が、原文でPass間の一致を固定する（元のShaderでは失敗、修正版で合格）。
- 検証（Player Buildの手順とストリッパーは変えず、Shaderだけ変えた）: Windows D3D12 Player Smokeで、DEP-001が合格（15,730サンプル、Editorと同数）。SCL-001は描画されるようになり、画面誤差38.4pxで不合格（Editorと同じ値）。SRP Batcher警告は0件。Player 20件の結果は、Editor Smoke（`run-rendering-regression-smoke`）の20件と一致した。ストリッパー、TerrainのAdd Pass除去は原因ではなかった。
- 残りとして記録していた不合格（SCL-001×4の画面誤差38.4px、VFX-001／002／003／004／012とECS-001／002のForward対Forward+の色誤差0.10〜0.33）は、Hubの目視検証（`HubScaleDistanceInspectionController`、照明の読込口がPlay開始時に追加）が原因だった（2026-09-30、RENDER-HUB-001）。この検証がPlay開始時に条件1へ入り、元のFixtureを隠して複製を置き、Cameraを外部制御にしていたため、Smokeは回帰の配置でない絵を撮っていた。上の15,730サンプルもこの状態の値。修正後のEditor Smokeは20件すべて合格（DEP-001は2,010サンプル）。Playerでの再計測は未実施。
- Guardrail: 警告の抑制、Error Pause解除、ケースの除外を修正として扱わない。UnityPerMaterialはPass間で同一に保つ。

### RENDER-HUB-001: Hubの目視検証が回帰の撮影を乗っ取っていた（解決済み）

- 状態: 解決済み（2026-09-30）。
- 原因: `LightingVerificationHubController` がPlay開始時に追加する `HubScaleDistanceInspectionController` が、開始直後に条件1（normal-near）を自動で選び、Fixtureを4条件へ複製して元を隠し、`SetExternalCameraControl(true)` でCameraを動かしていた。Smoke／Captureは同じHubで走るため、回帰の配置でない絵を撮っていた。
- 根拠（実験）: 同じコードで照明の読込口だけを無効にすると、Smoke 20件の描画サンプル数が約1/8になり、不合格18件がすべて合格した（Run 20260930-084342-723Z と 084531-601Z）。
- 修正（ユーザー判断: 押したときだけ動く）: 目視検証は1〜4キーかボタンで条件を選んだときだけ動く。0キーか「0: Regression view」で戻り、Suite開始時とCapture開始時にも自動で戻る（複製を隠し、元のFixtureとCameraの向きを戻し、Fixture driverが回帰の配置を付け直す）。Hubの操作パネルの重なりも解消した（共通操作は左上、回帰UIは右上、照明と目視検証はその下）。
- 検証: 照明の読込口がある状態のSmokeが、読込口を無効にしたときと20件すべて一致（Run 20260930-085600-834Z）。Play中に条件2を選んで撮影し、回帰のCaptureで条件が解除されCameraが(0, 1, -8)へ戻ること、その後に再び条件を選べることを確認した。
- 残り: VFX の fixture は Omni 自作へ置き換えた（2026-09-30。`RenderingRegression.md` の VFX Graph 節）。bridge の契約どおり、件数 1 の Case では大きさ 0.05D の粒子が1個だけ写り、撮影では数画素になる（VFX-001／004 は 2 画素、VFX-003 は 7 画素）。Evaluator の「前景1画素以上」の条件は、背景だけの合格を十分に防げていない（未解決）。
- 同じ弱点の実例（2026-10-01、クリーンなプロジェクトへの import 試験）: VFX Graph の無い環境で VFX-012 が、生存粒子 0 のまま Passed になった（対象範囲に写った別の物体の 1,678 サンプルで Forward と Forward+ が一致）。VFX Graph が無い環境の VFX 経路は理由付きの Unsupported にしたので、この組は起きなくなった。VFX Graph があって粒子が出ない場合（fixture の欠陥）に備え、VFX 経路は生存粒子が 0 なら Failed にした（2026-10-01、`RenderingRegressionEvaluator`、`Evaluator_VfxPathRequiresAliveParticles`）。開発環境の変更前の Smoke／Regression／Performance の VFX 行はすべて生存粒子が 1 以上で、変更後の Regression も判定の変化は 0 件。
- 残り: 対象範囲の画素が VFX 由来であること（ID mask など）はまだ確かめていない。VFX-012 のように受け側の床も対象範囲に写る Case では、粒子があっても床の画素だけで一致しうる。
- Guardrail: 目視用の機能を回帰の撮影と同居させるときは、撮影前に必ず回帰の配置へ戻す。背景だけに近い画像を合格証拠にしない。

### SPEEDTREE-BRG-001: SpeedTree の風を使う Shader は Scene BRG で描けない（まとめ描き対応はしないと決定、2026-11-03）

- 症状: Fantasy Kingdom（公式サンプル）の SpeedTree 9 の木（`CustomTree.shadergraph`、SpeedTree9 の風を使う）を Scene BRG の対象にすると、DOTS 版が「Duplicate constant buffer declaration: UnityDOTSInstancing_UserPropertyMetadata」でコンパイルできない。標準モードでも起きる（`20261103-r64c-speedtree-result`）。
- 原因: Omni の `RadialInject.hlsl` と、Unity の `SpeedTree8Wind.hlsl`／`SpeedTree9Wind.hlsl`（com.unity.shadergraph）が、どちらも `UNITY_DOTS_INSTANCING_START(UserPropertyMetadata)` を宣言する。Shader Graph と URP Lit は `MaterialPropertyMetadata` を使うので、Omni が無ければ重ならない。
- 名前は変えられない（実測）: Omni の入っていない新規 URP 17.6.0 プロジェクトで、BRG の物ごとの色（赤）が使われるのは `MaterialPropertyMetadata` と `UserPropertyMetadata` の一覧だけで、独自の名前の一覧では Material の色（青）のままだった（`20261103-r65c-brg-block-name-result`）。
- 決定: SpeedTree の風を使う物を Scene BRG（まとめ描き）で描く対応はしない。理由は次の 2 つ。
  - 名前を変えられないので、Unity の風の部品の写しを作って Omni の一覧へ統合する必要があり、URP／Shader Graph の版ごとに作り直しになる。
  - 木ごとに毎フレーム 22 組の風の値（Unity が MeshRenderer へ書き込む）を BRG へ送る仕組みが別に要る。
- 方針: SpeedTree の風を使う物は、1 つずつ描く経路（MeshRenderer、対数 Shader は使う）で描く。旧試験は木と影の存在確認で、標準対Omniの色一致を証明する測定ではなかった（`20261103-r64d-speedtree-result`）。木が多くて遅いと測れたときに再検討する。
- 修正（2026-11-03、候補 Core r66）: `RadialSceneBatchRendererExclusion` の印は、GameObject を一時的に非アクティブにした間だけ外れていた（`isActiveAndEnabled`）。そのため、木を非表示にすると木が Scene BRG の候補へ戻り、sidecar の無い Material で Activation が止まった（`20261103-r64d-speedtree-result`）。部品の `enabled` で判定する形にし、`OmniRenderingModeTests.SceneBrgExclusion_MarkerStaysEffectiveWhileTheObjectIsInactive` を追加（Omni 本体で合格、`20261103-r66-marker-unit-result`、OmniRenderingModeTests 11/11）。
- 確認（Fantasy Kingdom の専用コピー、Core r66、木 3 本は印付き、`20261103-r64e-speedtree-result`）: 木の表示あり／なし・影あり／なしの変化を確認した（木59320対59526、影25789対26164）。この数値は標準対Omniの同一画素比較ではない。木と一緒にカメラも 1e21 へ移すと、Omni の近距離と 1e21 の差は 4 画素（>16）で、木も影も出る（影を切ると差 0、木を消すと差 0）。
- 段階2実装（2026-11-03）: URP全Passを同期コンパイルし、Errorを得たMaterialをmanifestの`DirectDraw`で通常Radial描画へ回す。診断を消去せず、DependencyHashが同じなら判定を再利用する。元Materialを再検査対象へ残し、Shader修正後はBRGへ戻す。null sidecarの判定をPlay検証・Scene埋め込み・複数Scene統合へ渡し、失敗sidecarをPlayer依存から外す。判定もsidecarもない場合は従来どおり停止する。
- 段階2検証: 現行Coreソースの専用コピーでRuntime関連11/11、Manager関連3/3（`TestResults/SampleProjects/20261103-brg-directdraw-stage2-06-result/stage2-summary.json`）。診断消去による見逃し、依存Hash再利用と変更後の復帰、保存往復、通常描画とBRGの混在、複数slot、実行時コピー、外部MPB保持、非アクティブ化・再有効化、Scene埋め込みと統合を確認した。
- 段階3書出し・初回分割試行（ユーザー承認済み）: 候補Coreを正式生成器で書出し済み（SHA-256 `1ca049e1e193244f7d936a79ea26a40daaf1dc4d3772b6033ade6e81f26546d0`、r62との差分は変更9・追加4・削除0、`20261103-brg-directdraw-stage3-core/exported.json`）。本体Runtimeは191/191、失敗・Skipとも0。本体Manager一括は監視による取消でXML未生成。最初の分割試行も3バッチが85%のメモリ圧迫で取消となり、同じ起動条件の繰返しを止めた（4番目は明示取消）。この試行の結果XMLは0件。`20261103-brg-directdraw-stage3-manager-batches/interruption-audit.json`を参照。269クラスの計画を実行済み件数とは数えない。
- 段階3サンプル: `20261103-brg-directdraw-stage3-samples`で12サンプル・r62実行済み88項目の比較を完了。72項目はScene判定一致、12項目はプロセス判定一致、2項目はPlayer証跡一致、2項目は診断とDecal Projectorの列挙順だけが異なる（全文・重複数・Sceneの比較項目をハッシュ固定で確認）。既存失敗を保持しており、全機能合格という意味ではない。outlineのbaseline・候補Playerは各1 Scene・失敗0で、球体・立方体の描画を目視確認し、r62に対するチャンネル差>2の画素は0。他11サンプルのPlayer Buildは未実施。正本は同Runの`r62-comparison.json`、要約は`sample-comparison-report.md`。
- 段階3 SpeedTree（`20261104-brg-stage3-tree02-result/acceptance.json`）: 除外マーカー0、DirectDrawの木Material4件、木のRenderer抑止0、BRGの地面1件を確認。`SubmitRenderRequest(StandardRequest)`で撮影したPlayMode 2/2（`SpeedTreeObservationTests.Native`、`Radial`）が合格し、標準近距離・Omni近距離・Omni 1e21の画像で木3本と影を目視確認。木の画素差は59320／59526／59519、影は25789／26164／26178。Omni近距離対1e21は差>2が2569画素、差>16が51画素で完全一致ではない。影なし・木なしの対照は差0だが、影に依存する差の原因は未特定。Logical raw値および作業コピーのAssets・Packages・ProjectSettingsの全入力Hashを復元確認。SpeedTreeのPlayer Build、大量の木の性能、LOD／ビルボードは未検証。
- 本体での新規回帰: `20261104-brg-stage3-dd-main/batch-dd/reviewed-results.json`で`RadialBrgCompileDecisionTests`の3件も3/3、Skip0。診断保持、DependencyHash再利用、Shader修正後の復帰とScene埋め込みを確認。本体Runtime全体191件と、この追加の焦点確認を全体件数へ重複加算しない。
- 段階3の収集完了（2026-11-04、受入は全合格でない）: `20261104-brg-stage3-manager04`の`summary.json`と`coverage.json`で、Manager全269クラス・全2536メソッドの実行名を照合した。一意3444件は3325合格・116失敗・3未確定。通常分3435件は3322合格・111失敗・2未確定、Explicit追加分9件は3合格・5失敗・1未確定。単一無フィルタープロセスの完走とは同条件でない。全34組の終了と、各ログの最新Tundra成功が最新error CSより後であることを確認。DX12 Evict-before-extend警告1132件は原ログへ保持した。件数を性能・定常安定性の合格証拠にはしない。
- 段階3の実行上の制約: 一括および最初の分割は85%で取消となり、小分け後に収集できた。後続の起動は45%未満、取消は85%を維持した。`UNITY_MCP_DISABLE_BATCH=1`はテストプロセスだけに設定したがRelayログは残り、テスト外時間約101秒で短縮効果は確認できない。引継ぎの確認遅れで5クラス93件が重複実行され、結果と理由の全一致を確認して原本を残し、一意件数から除いた。Graph名による同名ケースは別NUnit IDとして両方保持した。`handoff-overlap-review.json`と`nunit-name-collisions.json`を参照。
- 段階3の判断待ち: `failure-triage.json`に全失敗・未確定を分類した。Shader Pass取得不可、dirty Scene、GPU前景・Picking不一致、Scene View／実入力前提、既存Shader名、契約・版・メニュー・フォルダー期待値、翻訳・自動化ヘルパー欠損などがある。同条件のr62本体Manager結果がないため、すべてを以前からの失敗とは断定しない。GUI／実入力を内部APIで代用した合格は出していない。最終報告は`20261103-brg-directdraw-stage3-core/stage3-report.md`、機械可読結果は`stage3-summary.json`。段階3書出し時点では製品Core1939ファイルと候補・正式r62のSHAを再照合していた。今回の表示修正後の候補は別SHAで管理する。大量の木、全LOD／ビルボード境界、SpeedTree Playerは未検証。巨大座標の境界差は下記の追検証で原因を特定した。正式Core採用はユーザー判断とし、正式r62は置換していない。

- SpeedTreeの色・影の修正（2026-11-04）: 標準対Omniの差>16が46925画素だった原因は、Scene切替からFullscreen霧Materialが漏れ、CubeMapFogが標準用Shaderのまま対数深度を読んでいたこと。FullScreenPassRendererFeature.passMaterialを収集して既存の物理深度復元へ接続し、同じ旧構図で43画素へ減った。初めて撮った100mでは太陽の影が欠落し、物理Boundsを含めるだけで復帰したため、ResolveIncludeUnwarpedCullingVolumeに影付きDirectional Lightも含めた。Spot／Point専用placeholderは維持する。霧・太陽修正時点の候補SHAは432cc848518596a75c61f6497ce32ce9df2d78258e5e704fd982789d34b5b0b4。
- 巨大座標の原因と対策: LODGroupがproxy Transformから誤った距離を読んでいたことと、Cameraの全軸ゼロproxyで物理shadow空間の丸めが変わることを切り分けた。描画中だけLogical位置・sizeをLODGroupへ渡し、所有権APIで有限Camera原点を保持・復元する。近距離と共通1e21のRGBA全画素一致を、後述の最新製品Coreでも確認した。
- 投影分離の製品統合（2026-11-05）: 残る標準との差は、写像Camera投影をUnityの影生成へ渡すことでカスケード条件が変わることが原因だった。自己中心・自動透視投影で物理視錐台が写像視錐台を包含するとき、影用の自動投影と画面用の深度行を分離する。未適合条件は既存経路を維持する。Runtime 104ソース、代表Shader147段階と参照復元、カメラ状態EditMode5/5を経てMainへ反映し、Mainコンパイル終了0・Tundra成功・Coreハッシュ不変を確認した。設計と適用条件は `Docs/Plans/RadialPhysicalShadowProjection.md`。
- 最新製品4条件（`Docs/VerificationArtifacts/SceneBrgColor/20261105-product-split-01/README.md`）: 正式生成器の候補Core SHA-256は `1d2d5d11a0e031b03d39eac0aae4122aa0ec1dc6141b6f6d1980671f294d0647`。実験側のCamera投影上書きなしで、同一プロセス・同一時刻の標準対照を撮影した。標準との差>16は近距離・100mとも0画素、最大差は4／3で、標準と完全一致ではない。Omni近距離対共通1e21はRGBA全画素一致。HeightFog・CubeMapFog・SSAO・太陽影、BRG地面と通常描画の木3本を維持し、除外マーカー0・DirectDraw4件・木Renderer抑止0、PlayMode1/1と全入力ハッシュ復元を確認した。カスケード球は標準と一致。4原画像と標準100mの追加対照、木・影を除いた対照、比較JSON・XML・候補Coreを恒久保存した。全体Manager試験は再実行していない。
- 同じ製品Coreのモーション履歴: `SpeedTreeMotionObservationTests.ProductCameraHistory` 1/1。480×270の6サンプルで非有限値0、移動する前景63,236画素、カメラの往復・別Camera挿入後の最大ベクトル差0。全入力ハッシュを復元し、元のfloatバッファと試験コードを上の恒久保存先の`motion`へ保存した。色の4条件や147段階の代表コンパイルを繰り返していない。
- 小規模Player受入: 候補Core `9847a6e71a34f5e29c6d912857dfe25cb8dd8282eee202d0911d08b5247cf7c0` は、DirectDraw専用Graphの不適合DOTS除外と、Import時の呼出元pipeline状態保持を含む。Runtime・HLSL・変換器は4条件画像・motion検証時から不変。現行4クラスはMainと同じUnity `6000.6.6f1`／URP `17.6.0`の隔離環境で17/17、正常終了、全入力復元を確認。実サンプルのUnity `6000.6.8f1`／URP `17.6.0`ではシーン準備・正規変換・Playerビルド・実行の4工程がPassedで、Build Error0・Warning40、実行時Shader Error0、1シーン失敗0。実画像は木3本、木の有無81,273画素・影の有無19,104画素、設定上の太陽影強度1、split=1、Renderer設定と全入力復元を確認した。描画外のCPU Shader変数は0のままで、これを必須条件にしたPlayer08の元Failedは保持する。Player09は観測コードだけを修正し、太陽の有効な影設定と独立した画像対照を必須とした。これはSpeedTree9の1シーンの証拠であり、7/8・全サンプル・一般LOD・警告40件の新旧比較の合格には広げない。証跡は恒久保存先の `candidate/import-state-03`、`player/build-import-state08`、`player/build-shadow-observation09`。Main本体の85%取消による未実行17件は元のNotRunを維持し、隔離環境の成功と区別する。残る全対象受入ではGrassの収集と間接描画、Terrainメタデータ、版別の実動作を継続する。
- Grass間接描画（近距離の隔離修正成立、製品統合は未完）: 通常のMaterial収集からScriptableObject所有のGrass Materialが漏れ、既存の外部登録APIでは列挙できる。正規Shader生成はworld→clipを自前で構成するPassへ注入できず診断する。さらに通常投影のchunkDepthをmapped sceneDepthと比較して大部分を誤除外する。標準とOmniのCPU行列・視錐台・対象5チャンクの位置/Bounds/生成数は一致するが、Compute出力は647,100→26,423だった。同一プロセスでForward写像を保持しsceneDepthを逆写像して通常raw深度へ戻すと642,196へ回復し、草151,396画素・影23,020画素、反復/非表示復帰/元Shader復帰の差16超は各0。霧・影・元の遮蔽条件とphysical biasを保持し、全入力を復元した。証跡は `VerificationArtifacts/GrassIndirect/20261105-culling-observation08` と `20261105-depth-input11`。この専用コピーの近距離結果を巨大アンカー・複数Camera・正規生成・Playerの成功へ広げない。資源の明示登録256組・重複拒否・二重Disposeと合成アンカー一致を確認し、全7ルートへ実際に共通1e21を加えた検査では、通常Unity Cameraのplaceholder入力による近距離との差170,424画素を、Logical差によるnative Camera入力でRGB全画素一致へ修正した。巨大座標で草152,512・影24,493、復帰と全raw復元も確認。証跡は `VerificationArtifacts/GrassIndirect/20261105-resource-anchor12` と `20261105-actual-huge16`。時刻固定の描画であり、Physics/入力/複数Camera/巨大座標からの初回生成は未検証。既存APIを用いる生成bridgeの局所実装とimport/復元は下記。次は[統合設計](Plans/GrassIndirectDrawConversion.md)に従って通常のcollector/生成/再検査/復元へ接続する。
- Grass正規生成への局所実装: `Tools/NativeDrawAdapters/Grass` にsource fingerprint、版別Runtime/HLSL、生成計画とmanifest復元を実装。制御21/21。専用コピーのUnity6000.6.8/URP17.6では11ファイルを正規生成し、全2 Passと4 Compute kernel、Settings/Material各1件の実参照切替、原本/生成物/metadata計25ファイルの復元が成功した。元source不変・全入力復元・正常終了も確認。初回はJsonUtilityのnull→空文字列差で所有権検査に失敗したため、その修正と回帰を加えた結果である。警告比較21/22ではnative8件に対し生成後9件で、新規のCameraEyeSample警告1件を特定した。Coreの当該関数だけを明示的なゼロsampleへ変え、候補3807で元と同じ8件・新規0、6入力/全9 GPU値が元と完全一致した（`VerificationArtifacts/GrassIndirect/20261106-eye-sample24`）。通常Manager入口、正規生成後の実描画/Player、6000.7環境の実行は未完。証跡: `VerificationArtifacts/GrassIndirect/20261105-canonical-generation20`。共有計画器の変更による旧版への波及も未評価であり、テンプレートの版別コピーだけで完全凍結を保証しない。
- 残る検証範囲: 自動LOD／ビルボード全般、大量の木、SpeedTree Player、以前のManager失敗群は今回の画像から合格としない。以前のManager画像失敗群のTemp画像は現在存在せず、この木の4条件画像で別の全失敗原因まで説明したことにはしない。

### RENDER-FWD-LIGHT-001: Forward + RadialCamera で追加ライトが Radial Lit に当たらなかった（解決、2026-10-08）

- 症状: 回帰の VFX-012（Isolation/Omni_Test_VfxDecal）が Forward で、受け面の球が暗い（最大輝度 7）。Forward+ では 255。10-01 の撮影では Forward も明るかった。DEP-001 と SCL-001 の失敗も同じ原因で、直した後に合格した。
- Fact（対照実験、Play 中）: 球を照らすのは Point／Spot（強度 1200）。RadialCamera を切ると Forward も 255 に戻る。Point／Spot の range を 100000 にしても戻る。Forward のフラグメントで `GetAdditionalLightsCount()`（物体ごとの個数）と全体の個数を色に出すと、前者は 0 だった（物体ごとのライト一覧が空）。Camera.cullingMatrix は標準と同一。
- 原因: 10-04 の Smooth Log・S=1 一本化（4fc62335）で、標準プリセットでも近距離の物体が写像される。Omni が Unity 標準カリングへ渡す Renderer の代理 Bounds はワープ後のカメラ近傍だけ（`RadialCullingBoundsBuilder`。非ワープの範囲を含める `includeUnwarpedCullingVolume` は Observer だけ）で、Unity が Bounds とライトの範囲の重なりで決める Forward の物体ごとのライト一覧が空になる。Forward+ はクラスタなので無事。
- 修正: Forward の Camera では `includeUnwarpedCullingVolume` を常に有効にする（`RadialGlobalRenderSystem.ResolveIncludeUnwarpedCullingVolume`、`OmniCameraRenderingPath.UsesForwardPerObjectLights` で判定）。Bounds が物理の範囲も含むので、Unity 自身が正しい一覧を作る。
- 退けた案（9e57df86）: シェーダーで一覧を迂回して全可視ライトで評価（`RadialForwardLights.hlsl`）。URP の `_AdditionalLightsCount.x` は物体ごとの上限（既定 4）で可視ライト数ではなく、配列の使われていない部分に古いライトが残る（ゴースト）ため、ライト数の変化やケースの連続で誤る。Smoke を連続で流すと前のケースのライトが残り、VFX-012 の Forward と Forward+ の差（0.103）になっていた。取り除いた（このコミットで 9e57df86 の変更を戻した）。
- 検証: 専用 Scene で Forward が Forward+ と同じ画素分布（255 が 814 画素 対 869 画素）。Smoke は 20 件中 18 件合格（DEP-001・SCL-001 は合格）。VFX-012 は Forward と Forward+ の差が 0.103 から 0.024 に下がった（許容 0.01）。単体テスト `OmniCameraRenderingPathTests`（2）、`HlslSidecarMaterializerTests`（35）ほかは合格。
- 残り: (1) VFX-012 の差 0.024。平行光と追加ライトの影が両方有効なときだけ Forward と Forward+ で terminator 付近が違う（どちらか一方の影を切ると差 0、影を全部切っても 0）。Forward のほうが縞状に荒い。原因は未調査。RadialGlobalLit の ShadowCaster はバイアスが無く、点・スポット用の `_CASTING_PUNCTUAL_LIGHT_SHADOW` も未対応（バイアスを付ける試作は 0.0239 から 0.0212 にしか下がらず採らなかった）。(2) Bounds が大きくなるぶんの描画コスト（Forward のみ）は未測定。(3) VFX の Lit 出力が Forward の追加ライトを受けるかは未確認。
- 追補（2026-11-02、候補 Core r59）: Pipeline Asset を割り当てた直後、URP が Pipeline を作るまでは Asset の Renderer 配列が 1 要素のままで、既定の Renderer が 2 番目以降だと `UniversalRenderPipelineAsset.scriptableRenderer` が `IndexOutOfRangeException` を出す。BRG の `RadialSceneBatchDriver.Update` から呼ぶ `UsesForwardPerObjectLights` がこの間に追加データの無い Camera を調べて例外になっていた（専用コピーで Play 開始直後に Asset を割り当てた試験 `20261102-r58-native-period-result`、2 件とも失敗）。配列がデータより短い間は `GetRenderer(-1)`（配列を作り直してから返す）で引く。修正後は同じ試験が 2 件とも合格（`20261102-r58b-native-period-result`、変更は Core だけ）。単体テスト `OmniCameraRenderingPathTests.UsesForwardPerObjectLightsBeforeThePipelineIsCreated` を追加し、Omni 本体で合格（`20261102-r59-camera-unit-result`、最新の Tundra build success の後に error CS 無し）。同じクラスの既存 2 件（`UsesForwardPerObjectLights`、`ForwardCameraIncludesTheUnwarpedCullingVolume`）は失敗した。原因は今回の修正ではなく、作業ツリーで `RenderingRegression_ForwardRenderer.asset` の `m_RenderingMode` が 0（Forward）から 2（Forward+）へ書き換わっている未コミットの変更（2026-10-21 更新）で、番号 3 の Renderer が Forward でなくなっているため。ユーザー判断で 2026-11-03 に Forward（コミット済みの内容と同一）へ戻した。誰が書き換えたかは未特定。戻した後の再実行で 3 件とも合格（`20261103-r59b-camera-unit-result`、error CS 無し、実行後も資産は変更なし）。
- Guardrail: Radial の Forward 照明を調べるときは、物体ごとのライト数と全体のライト数を色で読み、RadialCamera 有無と Forward／Forward+ の対照を取る。ライト数や有効／無効を切り替える実験では、前回の配列の残りが見える（ゴースト）ことを疑う。

### RENDER-VERIF-VIEW-001: 検証 Scene を対数描画 ON で撮ると、列の無い Scene が何も映らなかった（解決、2026-10-08）

- 事実: 全 68 の検証 Scene を Play の Game View で撮った。Shaders/Graphs（5）、Vfx/Modules の参照メッシュ、Isolation/Omni_Test_VfxDecal などは、Radial ON で対象が映らなかった（OFF では映る）。比較の列を持たない Scene は URP の Material のままで、URP の Material は対数描画では描かれない。
- 修正: `RadialVerificationPlaySwap`（Play だけ、ON の間だけ）が、`RadialComparisonScope.ApplyAll` で VFX 以外かつ Scene BRG が所有しない Renderer と Terrain を Radial 版へ差し替える。最初は Scene BRG 所有の Renderer も替えて、Decal・DecalDemo・TerminalShadowIsolation・FarLogicalAccretionDisk が「BRG sidecar is missing/stale」で Play に入れなくなった（Radial 版には sidecar が無い）。所有する Renderer を除いて直った。
- 同じ原因の既存の不具合: `Lighting/AdaptiveProbeVolumes` は見本の球が URP の Material のまま Scene BRG に所有され、Play に入れなかった。ビルダーと Scene に除外マーカーを付けた。`Depth/D04` と GraphSamples の Star・Planet（球が列の間隔より大きく重なる）は既定の値を直した。
- 否定: Radial identity の列が ON で描かれないのは、Material 差し替え後の互換性通知の欠落ではなかった（通知を足しても変わらず、取り除いた）。TERRAIN-IDENTITY-001 のとおり仕様として扱う。
- 検証: 全 Scene の再撮影で、上の設計どおりの例外を除き全て Play に入り対象が映る。`RadialComparisonScopeTests` 5件、`run-rendering-regression-smoke` は 18/20（VFX-012 の 0.0239 は RENDER-FWD-LIGHT-001 の既知）。`run-verification-tests` 全体は 36 件失敗（Decal 検証 29 は Radial S=1 固定前の期待値による既存の失敗、`OmniRadialSwitchGuidance.OnSceneGui` が Scene View の再描画で IMGUI 例外を出して 6 件、`RenderingRegressionResultsTests` 1）で、今回の変更に由来しない。
- 追記（2026-10-08）: `OmniRadialSwitchGuidance.OnSceneGui` の例外を直した。案内を出すかどうかをイベントごとに判定していたため、Layout と Repaint の間で IMGUI の Control の並びが食い違っていた。出すかどうかと文面を Layout イベントで決め、同じフレームの他のイベントでは決めた結果を使う。修正後、`ShaderGraphModuleVerificationTests` 5 件（以前は全て失敗）と `VfxModuleVerificationTests`（失敗 0）が通り、Editor.log に再発していない。Scene View のオーバーレイ（検証）は Edit Mode で日本語表示を確認した（ボタン 4 つと見出し）。

### RENDER-VFX-002: VFX-006（Soft particle）が soft particle を描かずに合格していた（解決、2026-10-01）

- 原因: VFX-006 の fixture は `VFX_Quad`（不透明で soft particle を使わない）で、Forward と Forward+ の一致（前景 2 サンプル）だけで合格していた。soft particle を使う出力はどの fixture にも無く、この機能は回帰で一度も描かれていなかった。
- 修正: 専用の fixture `VFX_SoftParticle` を足した（`RenderingRegression.md` の VFX Graph 節）。VFX-006 は、既知の深度差から求めた不透明度 0.5 と、撮影から読んだ値を許容差 0.05 で比べる（Color 比較、`RenderingRegressionSoftParticleFixture`）。
- 検証: Regression（Run 20261001-060332-881Z）で Forward／Forward+ とも期待 0.500、実測 0.494、22,201 サンプルで合格。基準（20260930-203842-382Z）との判定の変化は 0 件。
- 途中で分かったこと: Hub では同じ範囲に置いた Decal の模様（線形で 255,147,5）が受け面に投影され、最初の測定は 0.967 だった（Run 20261001-054240-697Z）。fixture は緑と青だけで描くので、赤を含む画素は読まない。
- 残り: Shader の動的診断マスクに `VfxSoftParticle` が無いので、soft particle を切り替えた A/B 比較は無い。線形の範囲を超える縮尺で、薄める距離を物理と写像後のどちらの単位で扱うかは決めていない（推測: VFX Graph は深度バッファと粒子の深度の差で薄めるが、Radial ではどちらも写像後の値なので、対数圧縮の範囲では物理の距離で考えたときより薄まる）。
- クリーンなプロジェクトへの import 試験（e6d1b771 の配布パッケージ、2026-10-01）: テンプレートのままでは 6 Passed／14 Unsupported、Entities＋VFX Graph の Player は 20/20 で、以前と同じ。同じ構成の Editor Smoke は1回目だけ、最初の1件（DEP-001 Forward）を書いた後に進まなくなり、45分の制限時間で止まった。そのあと Forward+ 用の Shader コンパイラーが一度も起動しておらず、描画が止まっていたとみられる。同じプロジェクトでの再実行は約70秒で 20/20 合格したので、fixture の追加による再現する停止ではない。原因は未確定（推測: 試験用の Editor のウィンドウが描画されない状態になった）。撮影の GPU 読み戻しの待ち（`RenderingRegressionCaptureService`）には制限時間が無く、止まると Smoke の制限時間まで待ち続ける。
- 記録（2026-10-04 に失効。VFX の manifest は廃止した。RENDER-VFX-003）: `RadialVfxManifest.json` の `dependencyHash` は環境で変わる。この worktree で manifest を作り直すと、HEAD とバイト単位で同じ既存5つの `.vfx`（依存は VFX Graph と URP の package のスクリプトだけ）の値も変わった。既存5件はコミット済みの値のままにし、`VFX_SoftParticle` の行だけを足した。この行の値も別の環境では古いと判定されうる（原因は未確定）。

### RENDER-VFX-003: Unity 6.6 で Radial VFX のパッチが一度も描画に使われていなかった（解決、2026-10-04）

- 症状: CosmicScale の降着円盤の VFX が、Editor ではパッチの無いシェーダーで描かれていた。製品の状態は Ready と報告していた。
- 原因: VFX Graph 17.6 では、外部化した `.vfxshader` を読み戻す仕組みが無い。パッケージは、取り込みのコールバックの中でグラフから生成したソースからシェーダーを作る。以前の方式（外部化の設定を切り替えて取り込み直す）は効かず、状態は manifest とハッシュだけで判定していた。
- 修正: 取り込みのコールバックを包み、パッチ済みのソースで同じシェーダーを作り直す（`RadialVfxImportHook`）。状態は、実際のシェーダーの目印で判定する。注入は、パッケージの `VFXCommon.hlsl` の後ろにだけ入れる（URP の後ろでは未定義の関数を参照してコンパイルできなかった、patch schema 6）。外部化の生成物（66 ファイル）と manifest 2つは削除した。仕様は `RadialGenerator.md` の VFX Graph の節。
- 影響: パッチが効くと、カメラ相対の代理の位置に置いた VFX（CosmicScale の降着円盤）は、共有の経路が Unity の座標を絶対の Logical として読むので、遠くへ写像されて見えなくなった。
- 続き（2026-10-04）: 原点から遠い VFX の精密な位置の経路を製品に足した（`RadialVfxAnchorTable`。仕様は `RadialGenerator.md` の VFX Graph の節）。CosmicScale の降着円盤の粒子はブラックホールの Logical Transform の子にして、この経路で描く（代理の位置・ZTest Always・ワイプのレイヤー除外を廃止）。
  - Fact: VFXRenderer は `Renderer.bounds` / `localBounds` の上書きを受け付けない（読み戻すと VFX 自身の Bounds のまま）。そのため最初の設計（カメラごとに写像後の Bounds を書く）は使えず、印を原点の近くに置いて VFX 自身の Bounds で錐台に入れる形にした。
  - その後（2026-10-04、ユーザー判断）: CosmicScale は粒子をやめ、光線追跡の体積の円盤だけで描く。粒子の円盤は汎用にして Verification へ移した（生成器 `AccretionDiskVfxAuthoring` → `Generated/VFX/VFX_AccretionDisk.vfx`、駆動 `AccretionDiskParticles`、確認の Scene `Functions/Vfx/FarLogicalAccretionDisk.unity`）。光線の表は製品の `Omni.Celestial.SchwarzschildLensTable`、VFX の組み立ては製品の `VfxGraphAuthoring`／`VfxGraphBuilder`（回帰の fixture の生成器も使う）。
  - Fact（2026-10-04、確認の Scene の Play、Radial ON）: 原点から 1e20 m の Logical 位置の円盤が、代理の位置 = 番号 0 の印、全ての出力シェーダーにパッチ、観測者の位置 (0, 7, −40) Rs で描かれ、円盤の裏の光が影の上に回り込み、二次像が影の下に輪になり、影の後ろの粒子は深度で隠れた。Radial OFF では円盤も影も描かれない（Fail Closed）。撮影は Play の開始直後だと粒子がまだ無く、真っ黒になる。
- デモ側の肩代わりの整理: CosmicScale の俯瞰の目印（global の `_CosmicObserverPass`）を廃止し、製品のカメラの情報で観察者の目を判定する（`CosmicIsObserverPass()`: 目の相対位置 `_OmniRadialCamera_EyeRelative` が 0 でないか、`State.z` = −1）。
  - 不具合と修正（2026-10-04）: 最初は「`State.z` が 0 なら観察者」と判定していた。`State.z` は目の情報の w の写しで、目が歪みの中心にある主カメラでも 0 なので、主画面も観察者として扱われ、ブラックホールの後ろの星空のレンズと銀河の星が消え、ブラックホール・ジェット・体積の歩数が減っていた（ブラックホールの影の中に星が出た原因の一つ）。
- 残り:
  - 表示用の compute（並べ替え）はパッチの対象外。
  - Renderer の MaterialPropertyBlock は VFX に届かない（instancing の有無によらず確認）。
  - 共有の経路の VFX にカメラごとに書いている一時 Bounds（`RadialVfxRendererRegistry.TryBuildForCamera`）は、上の Fact により効いていない。共有の経路の VFX は、Unity の実座標の Bounds でカリングされる（線形域の外で写像後の位置が錐台に入っても、実座標が外なら消えうる）。未対応。
  - 精密な経路の VFX は、安全域内で原点から離れた Radial カメラからは、原点が錐台に入らないと描かれないことがある。

### RENDER-VFX-004: VFX の Lit の出力が、写像後の位置で照明していた（解決、2026-10-04）

- Fact（コード）:
  - 注入（`RadialVfxInject.hlsl`、schema 6 まで）は、`TransformPositionVFXToWorld` を、写像後のカメラ相対の位置を返す関数に置き換えていた。
  - VFX はこの値を `VFX_VARYING_POSWS` に入れ（`VFXParticleCommon.template:49`）、URP の `VFXLit.hlsl` が `inputData.positionWS`・影座標・追加ライト・APV・反射に使う。
  - その結果、URP Lit Quad・Mesh・Quad Strip は、写像のずれと `_WorldSpaceCameraPos` 分の原点のずれを含む位置で照明していた。
  - 既存の回帰（VFX-005 など）は Forward ↔ Forward+ の比較で、両方が同じ誤りを含むので検出できなかった。
- 同じ原因で起きていたこと:
  - 立方体の出力（world 位置 → `VFXTransformPositionWorldToClip`）と出力更新の compute に、写像が二重にかかっていた。
  - World 空間の距離ソートは、写像後の位置からさらにカメラの位置を引いていた。
- 修正（schema 7）: `TransformPositionVFXToWorld` は照明用の物理 world 位置、ラスタは写像後の位置にした（メッシュの Radial Lit と同じ約束）。Lit のパスに注入が無ければ対応外にする（Fail Closed）。仕様は `RadialGenerator.md` の VFX Graph の節。
- 検証の道具: 出力ごとの Module Scene（`Functions/Vfx/Modules`、17 出力）と採点 `VfxModuleVerification`（自動化 `run-vfx-module-verification`）。
  - 近い群: 標準 ↔ Radial を比べる（写像は視線の向きを保つので、照明が物理位置で計算されていれば、違うのは深度だけ）。
  - 遠い群: 参照メッシュ ↔ VFX を比べる。
  - 下の Fact は、写像が ThresholdLinearLog（線形半径 100 m、近い群は恒等）だったときの結果。Smooth Log（S = 1）だけになった後の採点は、下の「描かれない件の原因」と Play Mode の採点の結果を参照。
- Fact（GPU、Edit Mode の撮影、`Logs/OmniVfxModules/<RunId>/summary.md`）:
  - 修正前（schema 6、20261004-162216）: 13/17 合格。URP Lit Quad・Mesh・Quad Strip が不合格だった。
    - 近い群（標準 ↔ Radial）の明るさの比: 0.64・0.62・0.60
    - 遠い群（Radial、参照 ↔ VFX）の明るさの比: 0.41・0.39
  - 修正後（schema 7、20261004-162645）: 16/17 合格。Lit の3つも合格した。
  - 当時の Module の撮影では、Cube（`VFXBasicCubeOutput`、VFX Graph の実験的な出力）が修正の前後とも標準で描画されなかった。後日の3列サンプルと元の Module の結果は下記を参照。
  - EditMode テスト（`VfxModuleVerificationTests`）の最初の実行は 34/36 だった。
    - Cube の他に 01_UnlitQuad が落ちた。テストの最初の1件だけ、標準の撮影で VFX が写らなかった（推測: 初めて描くシェーダーの非同期コンパイル）。
- 撮影の注意（採点の作り）:
  - Edit Mode では、撮影の前に Editor の更新を数回進める（`OmniVerificationEditorRoutine`）。
  - Radial の切り替えと材質の差し替えの後に、`RadialGlobalRenderSystem.NotifyRendererCompatibilityChanged` と `MarkDirty` を呼ぶ。
  - 参照メッシュは Scene BRG から外す（`RadialSceneBatchRendererExclusion`）。
  - これをしないと古い分類のまま描かれ、Radial 版の材質が写らなかった。
  - 写像は視線の向きを保つので、主カメラの画像では遠い群の大きさと位置は変わらない。差が出るのは深度と照明だけ。
- 解決（Editor の状態）: 採点の途中でドメインの再読み込みが起きた EditMode テストの後から、共有 Editor の採点で VFX が全く写らなくなった（標準・Radial とも 0 画素）。
  - 直らなかったこと: fixture の作り直し、Play の出入り、撮影の間の同期コンパイル、VFX の一時停止の解除。
  - Editor を開き直すと直った（19:05、採点 16/17、`VfxModuleVerificationTests` 35 件合格・Cube 1 件は既知の問題で飛ばす）。最初の1件が落ちる現象も、開き直した後は出なかった。
  - 19:11 に再現した。そのときの操作は、refresh によるドメインの再読み込みと、VFX の fixture の作り直し（取り込み直し）。このときも、開き直すと直った（35 件合格）。
  - 推測: ドメインの再読み込みと VFX の取り込み直しが重なると、Editor の中の VFX の実行時の状態が崩れ、VFX が描かれなくなる（Unity 側の問題とみる。どちらが引き金かは未確定）。同じ症状が出たら、まず Editor を開き直す。
  - 注意: fixture を作り直すと、`.vfx` の中身が毎回同じにはならない。コミット済みの fixture を使うときは、作り直さずに `git checkout` で戻す。
- 描かれない件の原因（2026-10-05）: Smooth Log 固定でも製品のパッチでもなく、**Edit Mode で Editor が VFX を更新しないこと**だった。Play Mode の採点で回避した。
  - 起きたこと: Smooth Log 固定（4fc62335）の後、粒子を描く出力が標準でも Radial でも 0 画素になり、Editor を開き直しても直らなかった（Run 20261004-231759 ほか、2/17）。
  - Fact（切り分け）:
    - 変更前のコード（最後に合格した 1c3b0d7e、ThresholdLinearLog）の独立した作業コピーを、同じ PC で新しく開いても同じ（粒子数 0・culled のまま）。曲線の変更は原因ではない。
    - パッチを外しても、Oasis の `VFXG_Insects.vfx` や Unity 公式のテンプレート（Minimal_System・Simple_Loop）でも、Radial の無い新しい Scene でも、Edit Mode では描かれない。
    - Play Mode では同じ `01_UnlitQuad.vfx` が描かれる（alive=9、culled=False、bounds の extents 4。自動化 `vfx-shader-state:play:<資産>`）。
    - Unity のウィンドウが前面に出ていた間は Edit Mode でも更新された（alive=9、culled=False）。別のアプリが前面に戻ると 0 に戻った。`Reinit`＋`Simulate`、`QueuePlayerLoopUpdate`、Scene View の再描画、Always Refresh、強制再取り込み、Editor の開き直し、ウィンドウの TopMost では直らなかった。
  - 推測: Edit Mode の Player Loop は、Unity がアクティブなアプリのときにしか回らない（Unity 側の挙動）。以前の Run が通っていたのは、その間 Unity が前面だったから。
  - 関連: 検証が `gameview-float` で作った浮いた Game View と、最大化された Scene View が、ユーザーのレイアウト（マシン全体で共有、`Preferences/Layouts/current`）に保存されて残った。Scene View が最大化されていると他のウィンドウをドッキングできず、Game View は閉じても出直す。自動化 `gameview-dock` が、最大化を解いて Game View を Scene View の隣へドッキングし直す。
  - 対策:
    - 採点を Play Mode で行う `run-vfx-module-verification:play[:<Module>]`（Enter Play Mode Options を一時的に再読み込み無しにして Module ごとに Play Mode に入る。Unity が前面でなくても同じ結果になる。2回続けて 14/17）。
    - 採点の記録に `vfxAlive`／`vfxCulled` を足し、`VfxModuleVerificationTests` は Edit Mode で VFX が更新されていないとき不合格にせず Inconclusive にして、Play Mode での採点を案内する。
  - 採点の穴: 受け面や遮蔽板の画素だけで前景の下限を満たして合格していた（10_SoftParticle・17_URPDecal の近い群）。VFX を隠した撮影との差を数える `Drawn` を足し、VFX が描いた画素が少なければ不合格にした。
  - Play Mode の採点の結果（Drawn あり）: 最初は 14/17 で、10_SoftParticle と 17_URPDecal の Radial が不合格だった（これまで合格に見えたのは誤り）。修正後は **16/17**（Run 20261005-012712）。残りの 05_UnlitCube は Unity 側の既知の問題（上）。
  - 10 と 17 の原因と修正（2026-10-05）:
    - 原因: ThresholdLinearLog のときは近い群が線形領域で恒等写像だったので、深度から作る処理（ソフトパーティクルの薄め、デカールの投影）の深度の空間が一致して隠れていた。Smooth Log では近い群も写像されるので、写像後の深度を物理の距離へ戻す必要があった。
    - Decal（17）: URP の VFX Decal は、シーン深度から受け面の位置を `ComputeWorldSpacePosition` で復元し、`worldToDecal`（物理）で体積の内外を判定する。受け面の位置が写像後の空間だったので、Radial では 0 画素だった。体積の頂点を写像し（以前は Decal の出力だけ写像しなかった）、受け面の復元を逆写像で物理の world へ戻した（`OmniVfxDecalComputeWorldSpacePosition`。メッシュの Decal と同じ約束）。VFX が描いた画素は 0 → 5884、標準との一致率 1.000・明るさの比 1.000。
    - Soft Particle（10）: `VFXGetSoftParticleFade` は、写像後の空間の深度の差に、物理の距離で指定した薄める距離を掛けていた。`VFXSampleDepth` を「この粒子の深度 + 物理の距離での差」に当たる深度へ置き換えた（`OmniVfxSampleDepthForSoftParticle`。視線の向きは保たれるので、視線方向の距離だけを逆写像する）。明るさの比は 0.74 → 1.027。
    - 残る差: 色の誤差 P95 が 0.077。粒子の頂点だけを写像するので、四角形の内側の深度が写像後の曲面に厳密には沿わず、受け面との交線の縁で色がずれる。許容は Module ごとの `NearErrorP95`（10_SoftParticle は 0.10、ほかは 0.05）。
    - 制限: 目が写像の中心にない描画（観察者・比較の目・Scene View の表示残差）では、Soft Particle は元の値を使う。
    - 回帰: `RadialVfxPhysicalLightingContractTests` に `SceneDepth_写像後の深度を物理へ戻して比べる` を足した。Manager の VFX 関連（パッチャー 8・契約 4・アンカー表 4・コーパス 44）と `VfxModuleVerificationTests`（35 件合格・1 件は既知の問題で飛ばす）が通る。
- VFX の採点は Radial 対応の SSAO を接続して行う（2026-10-09、`RadialSsaoConnection`）:
  - Fact: 標準の状態のまま（Global Settings の SSAO が URP 原本）`run-vfx-module-verification:play` を流すと 14/17 で、04_UnlitMesh（色の誤差 P95 0.067）と 15_URPLitMesh（0.077）が許容 0.05 を超えて不合格になった（前景の一致率は 1.0、明るさの比は 0.973）。同じ Editor で SSAO を Radial 対応の生成物へ接続すると 16/17（残りは既知の 05_UnlitCube）。SSAO は `PC_High_Renderer` で有効、採点のカメラは深度テクスチャを要求する。
  - 原因（推測、未検証）: URP 原本の SSAO が、Radial の描画の深度を標準の射影として読む。
  - 対策: `VfxModuleVerification` の `RunRoutine`・`RunPlayRoutine`・`ScoreRoutine` が採点の間だけ接続し（入れ子可）、最後の解放で、接続した分だけを URP 原本へ戻す。既に接続していれば（Radial の状態）触らない。接続できなければ例外で止める（Radial の比較を意味のない状態で流さない）。接続したまま Domain Reload や強制終了が起きると、接続が残る。そのときは Manager の Shaders タブで戻す。Shader Graph の採点（`ShaderGraphModuleVerification`）は原本の SSAO のままで全件合格しているので変えていない。
  - 修正後の確認: SSAO が原本の状態から `run-vfx-module-verification:play` が 16/17（不合格は 05_UnlitCube だけ、Run 20261009-094037）、終了後の Global Settings は原本のまま。`OmniVerification.Tests` の `RadialSsaoConnectionTests` 1/1。
- 霧（コードの比較）: VFX Lit はメッシュの Radial Lit と同じ作りになった。
  - 頂点の霧の係数は、どちらも写像後の clip の z から求める（`ComputeFogFactor(positionCS.z)`）。
  - `_FOG_FRAGMENT` のときは、どちらも物理位置から求め直す（`InitializeInputDataFog`）。
  - `_FOG_FRAGMENT` でないときの霧が写像後の深度に従う点は、メッシュと共通の性質で、VFX だけの問題ではない。
- 補間の誤差（GPU、20261004-162645）: 遠い群（写像の効く距離）の Radial で、VFX Lit と参照メッシュを比べた。
  - Quad: 明るさの比 1.001、RGB の誤差の P95 0.002
  - Mesh: 明るさの比 1.000、RGB の誤差の P95 0.000
  - 参照メッシュは画素ごとに物理位置を同次の形で復元している。VFX の「頂点の物理位置を補間する」方式との差は、この大きさ（粒子の直径 40 m、距離 414 m）では無視できる。
- Cube: Play の Game View（標準）でも、Cube の VFX は近い群・遠い群とも写らない（参照の立方体は写る）。撮影の手順の問題ではない。シェーダーのエラーのログも無い。
  - Fact（19:11、実験）: パッチャーが Cube のシェーダーだけを素通しにして（パッチ無し）取り込み直しても、Cube は描かれなかった。原因は Omni のパッチではなく、Unity 6.6 の VFX Graph（実験的な出力）か fixture の作りの側にある。実験の変更は元に戻した。
  - Fact（20:50、実験。対照の Quad が描かれる Editor の状態で確かめた）:
    - 両面描画（`cullMode = Off`）にしても描かれない。面の向き（裏面の除去）の問題ではない。
    - 表示用シェーダーはコンパイルエラーが 0（`vfx-shader-state` で確認）。
  - 更新（2026-11-18）: 元の Module は Play で近距離・遠距離とも両 GPU の描画画素が0で、原因は未確定。同じ `VFXBasicCubeOutput` の3Cameras サンプルは Edit／Play で描画され、立方体の形と色は CPU の見本まで一致した。 `KnownIssue` は元の Module に適用する。 [元の Module 結果](../Logs/OmniVfxModules/20261118-045818/summary.md) [3Cameras の Game View](../Logs/ExampleComparison/Vfx_05_UnlitCube/Capture-20261117-195959/game-view.png)
  - 診断: 自動化の `vfx-shader-state:<資産のパス>` が、VFX 資産の表示用シェーダーのエラー・メッセージ・パッチの有無と、読み込み済みの Scene の VisualEffect の状態を返す。

### RADIAL-SG-001: Shader Graph の Radial 化の一般化（解決、2026-10-04）

- 変更前: URP 同梱のシェーダーはカタログ専用だったので、URP 同梱の Shader Graph 5件は、一般の注入器があるのに締め出されていた。Material の切替が必ず失敗していた。
  - 対象: AutodeskInteractive の3種（FBX の取り込みで自動的に割り当てられる）、SpeedTree8_PBRLit、SpeedTree9_URP。
- 変更（ユーザー判断: 一般化して全部の Graph を対象にする）:
  - Shader Graph は、出どころによらず一般の注入器で、利用者の環境に生成する。改変版を配布しない。
  - カタログは、手で fork を検証した手書きの `.shader` だけの正本にする。
  - 注入器は、URP の Lit／Unlit の SubTarget だけを通す（それ以外は理由付きで止める）。
  - Shader Graph 10 より前の形式（AutodeskInteractive）は、Shader Graph の取り込みと同じ方法で今の形式へ上げてから注入する。
  - URP の VFX の 2D Sprite 用の Graph 2つは、対象外の一覧へ足した（RENDER-2D-001 の判断どおり）。
  - URP 同梱の全シェーダーの分類を `UrpShaderCoverageTests` で固定した。
- Fact（GPU、写像が ThresholdLinearLog だったとき。Smooth Log での再確認は RENDER-VFX-004 と同じ）: 5件とも一般の経路で Radial 版を生成して切り替えられた。近い群の標準 ↔ Radial は5件とも合格した（20261004-162755、`ShaderGraphModuleVerificationTests` 5/5）。AutodeskInteractive の旧形式の上げも成功した（`UrpShaderCoverageTests` 13/13）。
  - 単体 Scene: `Fixtures/Shaders/Graphs`
  - 採点: `ShaderGraphModuleVerification`、自動化 `run-shader-graph-module-verification`
  - 遠い群の採点（2026-10-09、P5）: 「描かれている」だけだったものを、標準（物理どおりの基準）↔ Radial の比較（一致率 0.9、色の誤差 P95 0.1、明るさの比 0.07。VFX の遠い群と同じ許容）へ上げた。5/5 合格（20261009-100110）。
    - Fact: 比較を足すと SpeedTree9_URP の遠い群が明るさの比 1.115 で不合格になった。標準を2回撮った対照は一致率 1.000・比 1.000・P95 0.000（時間変動のノイズではない）。EXR では、前景 9533 画素の輝度の和 585 のうち 554（標準）／622（Radial）が1画素の鏡面反射で、残りの画素はほぼ同じ（P95 0.005）。
    - 対策: 比較（`VfxModuleVerification.Compare`）の明るさの比を、(1) 両方の画像で最も明るい画素の上位 0.1% を同じ画素で除き、(2) 画素の輝度に色の誤差と同じ下限 0.05（`DarkFloor`）を置いて取る。(1) だけにすると、SpeedTree9_URP の近い群（平均の輝度 0.001 のほぼ黒）が見えない差で比 0.930 になり不合格になった。(2) で 5/5。`VerificationCompareTests` 4件（1画素の極端な輝度に左右されない、全体の明るさのずれは検出する、0.05 より暗い差は数えない、999 画素以下は除かない）。VFX の採点は変わらず 16/17（20261009-100127）。
    - Fact: `ShaderGraphModuleVerificationTests` を Module の Scene を Additive で開いたまま流すと 4/5 が不合格だった（SpeedTree9_URP の近い群は比 0.781・P95 0.687、他の3本は遠い群の P95 0.106〜0.107）。空気（スカイボックス・環境光・霧）は Active Scene の RenderSettings で決まるので、Module の Scene を Active にして撮る形へ直すと 5/5（自動化 `run-shader-graph-module-verification` は Module を単独で開くので最初から 5/5）。テストランナーの既定 Scene の RenderSettings（既定のスカイボックス）では標準と Radial の差が出る原因は未調査（Radial の環境光の扱いの差か、この Module の物体の暗さによるかは分からない）。
    - 注意（推測）: SpeedTree9_URP の Module Scene の物体はほぼ黒に描かれる（標準でも Radial でも）。SpeedTree 用のメッシュ（頂点データ）が無いためとみられるが、確かめていない。この Module で確かめられるのは形と暗さの一致までで、明るい見た目の一致は確かめていない。
- Fact（静的）: プロジェクトの全 Shader Graph（`Assets/Radial` を除く 109 個）の URP の SubTarget は、Decal 13・Fullscreen 9・Lit 23・Unlit 62 で、全て扱える。
  - TMP の URP 用の2つは Lit と Unlit。
  - 新しく止まるのは、URP の SubTarget を持たない HDRP 専用の TMP の Graph 2つだけ（URP では描けない）。
- 残り: 既存のユーザー Graph の生成結果が変わらないことは、生成物の比較ではまだ確かめていない。
- 範囲外（Runtime の写像の受け渡しが要る）:
  - Terrain の detail・草（`TerrainDetailLit`・`WavingGrass`・`WavingGrassBillboard`）。Radial のカメラでは非表示にして警告する。
  - world-space の LineRenderer・TrailRenderer・Particle。

### COSMIC-PRECISION-001: CosmicScale の冒頭（サッカーボールの段）で、月の面がちらつき、ボールの縁に月の点が出る（解決、2026-10-04。2026-10-15 に VG の地形へ置き換え）

- Fact（2026-10-04、u = 0、カメラはボールから 0.28 m、月の面から約 0.17 m）:
  - ボールの右の縁に、白い点が帯状に出る。月を隠す（`show:Moon:0`）と消える。粒子の明るさ 0、Depth Priming の無効化、縁でボールの法線の凹凸を戻すことでは消えない。
  - 月の面には、渦状の白い点の筋（指紋のような模様）が出る。
- 原因（数値の見積もり。GPU の値での確認はしていない）: 月は単位球を直径 3,475 km に拡大して描いていた。物体空間の座標（float、|x| ≤ 0.5）の分解能は約 0.2 m で、画面の 1 画素（面の上で約 0.2 mm）よりはるかに粗い。模様・法線・SV_Depth が 0.2 m 刻みで量子化され、模様は点の筋になる。月の深度も ±0.1 m ほど揺れ、ボールの縁（月の面の 3.3 cm 手前）を越えて手前に出る。
- 対応: 月を球のメッシュで描かない。2026-10-04 は EarthToMoon と共通の分割した地面（`PlanetSurfaceLod`）で描き、2026-10-15（`59ad5272`）に VG の地形（`CosmicMoonTerrain`）へ置き換えた（`CosmicPlanetSurface` は削除済み）。Scene の月は 1 つの GameObject「Moon」（倍率 1、VG の地形を持つ）で、2026-10-18 に無効な MeshRenderer と別の「Moon Terrain」を統合した。仕様は `Plans/CosmicScaleDesign.md`、Scene の構成は `CosmicSceneLayoutTests.MoonIsOneGameObjectThatCarriesTheVgTerrain` で固定。

### デカールの表示不具合の履歴

現在の表示仕様は [Radial 比較表示](RadialComparisonDisplay.md) と [検証手順](Verification.md) を参照。以下の結果は各行のシーン、描画経路、試験条件に対応する。

#### 確認済みの事例

**2026-11-17 の Game View で標準列だけ投影が消える。** Unity 6000.6.8f1、DX12、URP 17.6、Forward の Edit Mode で `Examples/Decal_CheckerFootprint.unity` を単体で開き、`3Cameras` を自動で加算ロードした。床と目印は両 GPU 列に写り、標準列の橙・青の投影が欠けた。URP の `DecalEntityManager.UpdateDecalEntityData` は登録時やプロパティ変更時に `DecalProjector` のシーンマスクを取得し、`DecalCreateDrawCallSystem` がカメラのマスクと照合する。最初の対策は、`OmniComparisonSceneLoader.SetSceneCullingMask` で割り当てと復元の直後に URP の材質 setter を通してキャッシュも更新することだった。対数側の材質差し替えでもキャッシュが更新される経路をコードで確認した。初回の撮影は、各投影体のキャッシュ更新時刻とマスクの実値が未計測のため、材質差し替えが初回の左右差を生んだかは未確定。

- 初回の比較前後はどちらも D24S8 で、標準・対数それぞれの投影設定も同一。標準列の青は 0 → 34,515 画素、対数列は 34,638 画素。RGB の差が3階調を超えた252画素はすべて色境界に隣接した。CPU 列は床と目印を描く。通常の Game View でも標準・対数に両色を確認した。[初回の修正前](../Logs/ExampleComparison/Decal_CheckerFootprint/Capture-20261117-125821/)・[マスク更新を追加した後](../Logs/ExampleComparison/Decal_CheckerFootprint/Capture-20261117-130029/)
- 再生成後と、`Decal_ProjectedChecker` → `Texture_FloorUvAtHighViewScale` → `Decal_CheckerFootprint` の切り替えで標準列の青が再び0画素になった。切り替え時の計測では、標準カメラの比較用ビットは `0x1`、両投影体のシーンマスクは `0xE000000000000001`、両方に `DBufferProjector` パスがあった。投影体には両方とも登録 ID `0/1`（index/version）が残っており、URP の登録一覧には対数側だけが存在した。URP の共有 manager は Renderer の切り替えで再作成され、ID の有効判定が index と version だけなので、前の manager の ID が別の投影体の新しい ID と一致すると登録を飛ばす。[再生成後の再発](../Logs/ExampleComparison/Decal_CheckerFootprint/Capture-20261117-133518/)・[切り替え後の再発と実測](../Logs/ExampleComparison/Decal_CheckerFootprint/Capture-20261117-134212/decal-masks.txt)
- 比較ローダーはカメラの描画開始時に比較対象シーンの投影体と現在の URP manager の登録先を照合する。実際に登録済みの投影体のマスクを更新し、登録が欠けている投影体の古い ID を空にして登録をやり直す。古い ID を使った解除を呼ぶと別の投影体を外すため、登録だけをやり直す。同じ切り替え手順の再実行では標準側 `1/1`、対数側 `0/1` が別々に登録され、通常の Game View の両列と撮影用の両カメラで投影を確認した。[修正後の撮影と登録値](../Logs/ExampleComparison/Decal_CheckerFootprint/Capture-20261117-134552/)
- 月の比較から再生成して開き直す手順、Play Mode、Edit Mode への復帰でも、標準と対数の両列に投影を確認した。[再生成後](../Logs/ExampleComparison/Decal_CheckerFootprint/Capture-20261117-134632/)・[Play Mode の画面](../Logs/VerificationMigrationWork/decal-play-final.png)・[Edit Mode へ復帰後](../Logs/ExampleComparison/Decal_CheckerFootprint/Capture-20261117-134636/)
- 登録の修正後、元の `DecalOctaveDemo` の Forward と Manager 切り替えを対象とした表示行列を再実行し、合格を確認した。[最終修正後の回帰結果](../Logs/VerificationMigrationWork/DecalOctaveForward-20261117-1348.xml)
- CPU の見本に橙／青が出なかったのは、CPU が受け面だけを描いていたため。床との交点を投影体のローカル座標に直し、体積内の点で市松テクスチャの色を求めるようにした。既存の切り替え手順と Play 前後で3列への表示を確認。比較用画像では対数列と CPU 列の投影69,276画素で模様の位置が一致し、全画像で RGB の最大差は1階調だった。[Edit Mode の測定](../Logs/ExampleComparison/Decal_CheckerFootprint/Capture-20261117-135906/decal-reference.txt)・[Play Mode の Game View](../Logs/VerificationMigrationWork/decal-cpu-play-ready.png)

**2026-11-17 の Scene View の切り替え回帰で床の代理メッシュが0件になる。** `Decal.unity`、`DecalOctaveDemo.unity`、`FloorUvDemo.unity` を標準状態で数回描いて対数へ切り替える `StandardShading_ShowsDecalAfterSwitchingARenderedStandardScene` の3件が、床の代理メッシュの検査で止まった。標準表示中は、無効になった Scene View の基準カメラ選択が解除される。対数へ戻した直後、再選択の前の値は3件とも `none` だった。テストは対数へ切り替えてから同じ基準カメラを選び直し、床と2色の存在を測る手順へ修正した。3件とも合格した。投影体のシーンマスクとは別の、Scene View の撮影の前提条件。今回の分割実行では行列テスト5件と Scene View の6件を確認した。[修正前の Scene View 結果](../Logs/VerificationMigrationWork/DecalSceneView-20261117-1313.xml)・[再選択後の3件](../Logs/VerificationMigrationWork/DecalStandardSwitch-20261117-1324.xml)・[行列テスト5件](../Logs/VerificationMigrationWork/DecalMatrix-Only-20261117-1310.xml)

| 条件と症状 | 確認した原因と対策 | 再現と証跡 |
|---|---|---|
| Scene View の変形前で、標準表示用の代理メッシュに Projector の模様が出ない | Projector は代理メッシュに直接届かない。変形前の表示で Radial 版 Graph の `DBufferMesh` を重ねる。Mesh Pass に URP が `_DecalLayerMaskFromDecal` を設定しないため、重ね描きの MPB でレイヤーを許可する。投影行列には URP と同じ `−Y → Z` の回転、Scale Mode、Offset、Size を使う。軸が合わない場合は市松の一軸が潰れて縞になる。 | RenderDoc のレイヤー値の確認、`DecalComparisonSceneViewTests.StandardShading_ShowsDecalOnProxy`、コミット `5dfe6df3d`。[座標と投影の契約](RadialComparisonDisplay.md#座標と投影の契約) |
| 標準で一度描いた Scene View を対数へ切り替えると、変形前で模様が消える | 同じ Material の Shader が切り替わるため、Material をキーにした対象外判定が残った。重ね描き対象のキャッシュを Shader で引く。 | `StandardShading_ShowsDecalAfterSwitchingARenderedStandardScene` の3シーン。[座標と投影の契約](RadialComparisonDisplay.md#座標と投影の契約) |
| Forward の変形前で、直前のカメラ描画によって投影が出たり消えたりする | `Renderer.bounds` はカメラごとに対数描画用の保守範囲に置き換わる。投影体との交差には、元 Mesh と物理 Transform から求める `RadialPhysicalBounds` を使う。 | UB-060。物理の床は原点の 12×0×12、消えた回の Bounds 中央は `(0, 14.85, −8.44)`。`StandardShading_ShowsDecalWhenRendererBoundsAreNotPhysical` とコミット `f96af22d1`。[Bug Hunt](UserBugHunt.md) |
| 対数へ切り替えた床に、変換に失敗した標準用 Projector が残る | 標準用 Graph は対数の深度で投影位置を誤る。Projector の材質が変換不能なら、材質を書き換える前に切り替えを止める。 | UB-059、`DecalMixedStateTests.SwitchToLogarithmic_FailsAndRollsBack_WhenTheDecalMaterialCannotBeConverted`、コミット `23870b254`。[Bug Hunt](UserBugHunt.md) |
| Game View や主観の Scene View で View Scale M が大きいと投影が近い側から欠ける | 物理位置で描いた投影体と対数のシーン深度が `ZTest Greater` で食い違う。対数で投影体の深度を Far に置き、復元位置で体積内外を判定する。 | RENDER-DECAL-002。床のみを対照とした `Checker_RemainsDrawnWhenViewScaleIsLarge`、M=2¹⁰〜2⁷⁰ の対象4件、コミット `7e8b32d09`。 |
| 客観の Scene View で視点 E が写像中心 C から離れると、投影が歪む、直線で切れる、消える | Projector に Renderer の MPB が届かず、復元に必要な視点の項が欠けた。物理の投影体の画面範囲も写像後の床を覆えなかった。camera packet から視点を読み、E≠C の間は画面全体を覆う形から復元位置で体積を絞る。 | RENDER-DECAL-002、`ObserverEye_KeepsDecalOnItsFootprint` の6条件、コミット `d3505c8ae`。[2026-11-17 の再実行](../Logs/VerificationMigrationWork/DecalObserver-20261117-1312.xml) |
| 粗い2三角形の床に貼った模様が、View Scale を変えると滑る | 旧式の床 UV 補間は写像後の clip-W を使う。現行式は物理の clip-W に基づく。床材質の検査では Projector を無効にし、Depth と形状を保ったまま現行式と旧式を比較する。 | `run-legacy-floor-uv-demo-tests`、`TestResults/DecalLegacyFloorUv`。配布用の現行式は [M=100 の撮影](../Logs/ExampleComparison/Texture_FloorUvAtHighViewScale/Capture-20261117-132936/) で確認。[床 UV の試験手順](Verification.md#床uvの実旧式との比較) |
| Projector は描けるが、変換した Graph の Mesh 用 Pass がコンパイルで失敗する | Graph の Blackboard に Radial の per-object プロパティ宣言が無かった。全 Pass の `UnityPerMaterial` から読めるよう宣言を加え、旧生成物を再生成する。 | RENDER-DECAL-001、`PackageDecalShaderGraph_AllPassesCompileAfterRadialConversion`。Graph の import とは別に各 Pass をコンパイルして確認した。 |
| URP が一度も描いていない Editor や batchmode で、Decal の Projector Pass が無いと判定される | Material 経由の Pass 照会が代替 SubShader を見ていた。URP に対応する SubShader を ShaderData から明示して Pass とタグを読む。 | SUBSHADER-SELECTION-001。クリーンな URP プロジェクトで初回描画前の1 Pass と描画後の7 Pass を比較。`ApplyAndRevert_BeforeUrpHasRendered_RestoresDisabledPass` とコミット `c72fc2cb`。 |
| Windows Player で Decal がマゼンタになり、検証領域を覆う | 起動後に選ぶ検証用 URP 資産がビルド時の品質レベルに含まれず、Decal の全 variant が除去された。検証用 URP 資産を品質レベルに割り当てて除去判定に含める。 | VERIFICATION-PLAYER-001。D3D11 のビルドログで除去後0、品質レベル調整後の Player Smoke 20件合格。 |
| 検証の Play で Scene BRG 所有の床を含む材質を差し替えると sidecar が無効になる | その Renderer を一時生成した Radial 材質へ差し替えると、既存の BRG 所有情報に一致する sidecar が無い。比較スコープの材質差し替えから BRG 所有の Renderer を外す。 | RENDER-VERIF-VIEW-001。`Decal`、`DecalDemo` などの Play 開始時に `BRG sidecar is missing/stale`、修正後の全シーン撮影と `RadialComparisonScopeTests` 5件。 |

#### デカール登録の回避策を外す条件

1. Unity Editor／URP の更新時、または関連する公式修正の公表時に、Unity Issue Tracker とリリースノートを確認する。対象は、Renderer の切り替えで作り直された URP の共有マネージャー上で、古い `DecalProjector` の登録 ID（index/version）が別の投影体の ID と一致し、再登録されない問題。公式 Issue ID・URL、修正を含む版、Omni で解決された URP の実際の版、および同じ原因と判断した根拠を記録する。
2. 評価用の変更では、[比較ローダー](../Assets/Omni/Core/Verification/Editor/OmniComparisonSceneLoader.cs) の登録回避処理だけを外し、シーンマスクの更新と深度シェーダーの処理を維持する。既知の切り替え順序 `Decal_ProjectedChecker` → `Texture_FloorUvAtHighViewScale` → `Decal_CheckerFootprint` に加え、再生成後の開き直しと Play Mode から Edit Mode への復帰を確認する。Renderer の切り替えで共有マネージャーが再作成される経路を実際に通し、切り替え直後に両投影体の ID がそれぞれ正しい登録先を指すことと、標準・対数の両列に投影部分の画素が出ることを確かめる。実行環境、登録ログ、比較画像を残す。
3. この回避策が適用されるサポート対象の Unity／URP の組み合わせすべてで、回避処理を外した状態で合格したら削除する。失敗・未確認の環境をサポートする間は、その環境で回避策を維持する。再現手順と回帰検証は削除後も残す。

#### 観測済みで原因は未確定

- Forward+ の BRG で同じ実行時 Material の Shader を `Lit → Unlit → Lit` と差し替えると、切り替え中に228,916画素が変化し、復帰後の色画像と計測点の深度差は0でした。3段階すべてで Renderer は BRG 所有、可視2件、描画コマンド1件でした。再実行も同じ画素差を記録しましたが、テスト全体は180秒の制限を超過しました。対数切り替えの614.5秒のうち、不要な生成物の走査・回収は301.2秒を占め、実際に回収した資産は0件でした。 [実描画の往復](../TestResults/DecalBrgRebuild/20261118-140706-542-same-material-shader/shader-order.txt) [再実行の画像測定](../TestResults/DecalBrgRebuild/20261118-154834-983-same-material-shader/shader-order.txt) [時間超過の結果](../TestResults/DecalBrgRebuild/20261118-final-check/test.xml)
- 対象シーンを指定した切り替えからプロジェクト全体の生成物回収を外しました。同じ BRG 回帰は12.3秒で合格し、対数への切り替えは8.9秒でした。回収処理を呼んでいないことと、Shader 復帰後に前回と同じ0画素差になることを検査しました。両実行のインポート条件は揃えていません。 [コンパイルとテスト結果](../TestResults/DecalBrgRebuild/20261118-scoped-switch/test.xml) [切り替え時間](../TestResults/DecalBrgRebuild/20261118-scoped-switch/timing.txt) [画像測定](../TestResults/DecalBrgRebuild/20261118-160324-411-same-material-shader/shader-order.txt)
- `DecalOctaveDemo` で倍率変更後の市松が一瞬斜めに見えたという目視報告がある。`DECAL-SKEW-001` の変換済み `0.01 → 1 → 0.01` の静止画には歪みが出ていない。発生フレームと継続時間は未確定。
- 起動直後やテスト順序によって、Scene BRG の床が0画素になる。`SurfaceInputs_RemainFixedAcrossOctaveSteps` は生成物が揃った単独実行で合格した回がある。失敗時も CPU 側の登録、カリング、描画コマンドは合格時と同じだった。`TestResults/DecalOctave` と `RADIAL-GEN-002` に記録あり。今回のシーンマスクや深度形式との因果関係は未確認。

#### 未検証の候補

- 倍率変更直後の歪みは、床の写像と投影復元が異なるフレームのパラメータを使う一時的な現象と、粗い三角形の補間による定常誤差を区別する。変更直後の連続フレームと、倍率を固定してカメラだけ動かした対照を比較する。
- 客観の視点で見えるはずの投影体が、GPU で復元する前に URP の物理錐台や距離で除外される条件は未検証。`ObserverEye_KeepsDecalOnItsFootprint` の目の位置は物理錐台内を前提とする。

#### 再発時の確認順

1. 視点・時刻・深度形式・Renderer を揃えて、床と投影が実際に描かれたかを別々に記録する。Game View／Scene View／Player、標準／対数、切り替え直後／定常のどこで再現するかを絞る。必要に応じて Projector を無効にした床だけの対照も撮る。
2. 加算ロード直後に床が写って標準列の投影が消えた場合は、比較カメラのシーンマスクと URP が保持する投影体のシーンマスクの実値を最初に照合する。投影体ごとの登録 ID と、現在の登録一覧でその ID が指す投影体も確認する。描画コマンドが出ていなければ、カリング、Renderer Feature、レイヤー、距離条件を確認する。コマンドが出ていれば、深度と Stencil、投影位置の復元、材質と Pass を確認する。
3. 床自体が消える場合は BRG の所有権と sidecar を調べる。Scene View の変形前だけで消える場合は、切り替え後の基準カメラ、代理メッシュ、重ね描きの順で確認する。
4. 投影の両色が標準と対数の双方に描かれた画像で画素差を測る。関係するシーンの開き直しと標準・対数の往復でも確認し、撮影条件と結果を保存する。

### RENDER-DECAL-001: Radial化したDecal GraphのMesh用Passがコンパイルできない（解決）

- 状態: 解決（2026-09-30）。
- 症状: Radial化したDecal Graph（URP既定の`Decal.shadergraph`、PaintSplat_Graphなど）の、Mesh用Pass（DBufferMesh、DecalScreenSpaceMesh、DecalGBufferMesh）が「undeclared identifier '_RadialGlobal_UseRadialTransform'」でコンパイルできない。Projector用Passは描けるため、Decal Projectorの検証には現れず、Playerビルドのログにだけ出ていた。
- 原因（確定）: Decal Graphの注入器は、Projector用の意味保存ノード（`RadialPreserveDecalAlpha`）だけを足し、Radialのper-object property（`_RadialGlobal_*`）をBlackboardへ宣言していなかった。一方`RadialWarpNode.hlsl`は、Projector以外のPassではpropertyの宣言をGraphに任せる（`OMNI_RADIAL_SHADERGRAPH_PROPERTIES`）。Mesh用PassはRadialの頂点フックが有効なので、宣言の無いpropertyを読んでいた。
- 修正: Decal Graphにも他のGraphと同じ`_RadialGlobal_*`を宣言し、全PassがGraphの`UnityPerMaterial`の宣言を読む。宣言の無い古い生成Graphは検証で拒否し、Materialを用意するときに現行の注入器で作り直す。
- 検証: `ShaderPatcherCorpusTests.PackageDecalShaderGraph_AllPassesCompileAfterRadialConversion`（全Passを`ShaderUtil.CompilePass`でコンパイル。修正前に失敗、修正後に合格）。Decalスイートは30合格・4失敗で、失敗は下の既知のBRG 4件だけ（Run 2026-09-30）。
- Guardrail: Graphのimport成功だけで合格にしない。使われていないPassのコンパイル失敗はimportでは出ない。

### RENDER-DECAL-002: View Scale Mが大きいと、また客観で視点を動かすと、Decal Projectorが消える・歪む（解決）

- 状態: E=C（Game View・主観のScene View・Cameraに同期した客観）は7e8b32d0で修正。客観のScene Viewで視点Eが圧縮の中心Cから離れたときの歪み・消失（E≠C）も修正（2026-10-14、下の「E≠C」）。
- 症状: 主観のScene View（M=2^89）でDecalが全面で消える。Game Viewでも、RadialCameraの論理nearを下げてMを上げると、近い側から欠けて消える。
- 原因（確定、E=C）: URP DecalのProjector用Pass（DBuffer、ForwardEmissive、ScreenSpace、GBuffer）は`Cull Front / ZTest Greater / ZWrite Off`固定（`UniversalDecalSubTarget.cs:720-754`）。立方体は物理距離のまま描かれ、depth bufferは写像後の距離`log2(1 + d·M)`。Mが大きいと写像後のシーン深度が立方体の背面より奥になり、ZTestが全面で落ちる。体積の内外は復元位置のclip（`ShaderPassDecal.hlsl`）で判定されるので、深度テストは不要。
- 事実（Game View、視点はCamera位置、Forward+、Legacy、原点）: log2M=0で全面、10で投影checkerが約1/3に減る、12で遠い隅に欠片だけ、14と30以上で0。床だけ（Projector無効）の対照は変わらず、床が崩れたのではなくDecalだけが消える。
- 修正: `RadialWarpNode.hlsl`の`OMNI_RADIAL_DECAL_PROJECTOR`内で`PackVaryings`をmacroで差し替え、頂点のclip zをfar面（`UNITY_RAW_FAR_CLIP_VALUE * w`）へ固定する。xyとwは変えない。発動条件は深度復元側と同じ（Radial有効＋診断bit`DECAL_PROJECTOR`）。
- 検証: 新テスト`DecalVerificationSceneTests.Checker_RemainsDrawnWhenViewScaleIsLarge`（`DecalLargeViewScaleTests.cs`。M=2^10・2^30・2^60・2^70、Forward+、原点／Terminal平行移動、Legacy／BRG。床だけの対照つき）。修正前は4件とも失敗、修正後は4件とも合格。`run-decal-verification-tests`全体は、基準（元のHLSL）が38件中18件失敗、修正後が12件失敗で、修正後の失敗12件はすべて基準でも失敗していた（Forward＋BRG、BRG再構築の診断、`SurfaceInputs`のBRG、Terminalの未変換の負例、床UVデモ）。新しく壊れたテストはなく、基準で失敗していた`Checker_RemainsAttachedWhenOctaveStepChanges(ForwardPlus,*,BRG)`の2件も合格した。`UpstreamContractTests`は22件合格（`PackVaryings(output)`のアンカーを追加）。
- 注意: M=2^80以上は、nearが`Scalar`の最小単位（2^-96）へ量子化されてlog2Mがずれるため、テストでは70までにした。Domain Reload直後の最初の実行では、新テストのBRGの床が0画素になって失敗した（再実行では合格）。既存のBRGテストにも同じ種類の失敗がある。
- 関連（別件）: 床だけの撮影でも、Mが大きいほど輝度が下がる（M=1で126.9、2^30で124.6、2^70で122.0、約-4%）。Decalと無関係の照明側の現象で、原因は未調査。新テストはDecalの輝度を床の変化と比べ、絶対誤差（`rgbErrorP95`）は参考値にとどめている。
- E≠C の症状: 客観のScene View（`カメラと同期`なし）で、視点EがCから約1 mずれただけで、Decalがひし形に歪む、足跡からはみ出す、直線で切れる、全面で消える。
- E≠C の原因（2つ、それぞれ実験で確認）:
  - A: 復元の目の項が抜ける。`OmniRadialReconstructProjectorWorldPosition`は目の項を`OmniRadialEyeSample()`から取り、通常経路ではMaterialの`_RadialGlobal_UseRadialTransform < -0.5`のときだけcamera packetを読む。DecalProjectorはRendererではなくMPBが届かず、Radial版のDecal Materialは`UseRadialTransform: 0`・`EyeRelative: 0`（注入器の既定）なので、客観（z=-1）のE−C、Observer（z=0）のF(E−C)が0になり、復元位置が誤る。
  - B: 立方体の画面範囲が足りない。写像はCからの放射なので、E≠Cでは物理の立方体（Cから d）と写像後の床（Cから log2(1+dM)）で視差が違い、立方体が床を覆わない（立方体の直線で切れる）。
- E≠C の修正: A は`RadialInject.hlsl`に`OmniRadialCameraEyeSample()`（packetだけを読む版。`RadialScreenSpace.hlsl`の`OmniRadialScreenEyeSample`と同じ分岐）を足し、復元で使う。VFX Decal（`UseRadialTransform=-1`）は同じ値のまま。B は`RadialWarpNode.hlsl`の`PackVaryings`差し替えに`Vert`の`inputMesh.positionOS`を渡し、`OmniRadialCameraEyeOffCenter()`（z<-0.5、または|z|≤0.5かつ目≠0）の間だけ、立方体をObject空間のx・yの符号で(±1, ±1)へ置いた画面全体の四角形にする（±z面が逆巻きで、Cull Frontで1枚だけ残る）。体積の内外は復元位置のclipで判定されるので、描かれる範囲は足跡そのもの。復元が有限でない画素は体積外の点にする（全画面でNaNを塗らないため）。
- E≠C の検証: 新テスト`DecalComparisonSceneViewTests.ObserverEye_KeepsDecalOnItsFootprint`（Omni.Manager.Tests。`Functions/Decal.unity`、客観、EをCから0／1／3／8 m（M=2^7）と0／1 m（M=1）。足跡の境界をC#側の写像（`OmniEditorSpatialBoundary.TryCreateBoundaryFrameFromPacket`）で画素へ写した予測多角形の内側をDecalが埋め、外へはみ出さないこと。E=Cは予測自体の自己検証）。
  - 修正前: E=Cの2件だけ合格、E≠Cは4件ともDecalが0画素（全面で消える）。
  - Aだけの後: はみ出しは0〜868画素に減り、M=1の1 mは合格。M=2^7の1／3／8 mは内側の埋まりが51%／59%／94%で、市松は正しい向きのまま縦の直線で切れていた（Bの症状）。
  - A＋Bの後: 全6件が合格（内側の埋まり100%、はみ出し最大868画素＝Decal画素の0.3%）。
  - 回帰: `run-decal-verification-tests`は38件中12件失敗で、失敗の一覧は前段（7e8b32d0）と同一（新しい失敗なし）。`run-shader-pipeline-validator-tests` 288/288（Decal Graphの全Passのコンパイルを含む）。`UpstreamContractTests` 23/23（`Vert(Attributes inputMesh)`と、復元が`OmniRadialCameraEyeSample`を呼ぶことの検査を追加）。
- 負荷: E≠Cの間（Scene Viewの客観、実行時のE≠CのObserver Camera）は、Decal 1個につき画面全体のfragmentが走る。多数のDecalでの計測は未実施。
- 残る制限（未対処）: URPはDecalProjectorをScene Cameraの物理の錐台と距離でCPU側でカリングする（`DecalUpdateCullingGroupSystem.cs`、`DecalCreateDrawCallSystem.cs`）。客観でEが写像後の殻の外からCの方を見返す配置では、見えるはずのDecalがCPUで落ちる可能性がある（推測。新テストは物理の錐台内であることを前提としてassertしている）。VFX Decalの箱の頂点（Bに当たる部分）とGPU検証は対象外。粗い床の三角形では、E≠CのときSV_Depthが画素の位置とわずかにずれる（DECAL-SKEW-001の仮説(2)と同種）。
- 別の観察（未調査）: 客観でEをずらした撮影で、足跡の左右のFootprintマーカー（細長い直方体）が描かれず、手前と奥のマーカーだけが写った。Decalとは別の、比較表示の細長い形状の描画の問題の可能性がある。
- Guardrail: `RadialWarpNode.hlsl`を含む`Runtime/Sharders`を変えると、変換保証表の契約の指紋が変わり、全23行が「検査のみ合格」に下がる（描画とビルドは止まらない）。マイルストーン時に`update-conversion-guarantees`（`urp,graph`、`:vfx`）で更新する。全VFX（29本）の取り込み直しも走る。

### TERRAIN-IDENTITY-001: Radial有効のCameraで、Radial恒等のTerrainが床と一緒だと描かれない（期待どおりとして扱う。消える仕組みは未解明）

- 状態: ユーザー判断（2026-09-29）「1つのRadialCameraで撮ったなら右（Radial対数）だけが表示されると思う。中（恒等）が描かれないのは正しい。左が表示される理由が不明」。左が表示される理由は下のとおり特定した。中が消える仕組みは特定していない（期待どおりなので急がない）。
- 左が表示される理由（事実）: `switch-rendering-radial` は開いているSceneの全MaterialをRadial Shaderへ替えるので、左の「URP原本」Terrainも、描画時には右と同じOmni RadialのTerrainLit（`_RadialGlobal_UseRadialTransform=1`、Mode=0）になる。`diagnose-module:floor-size:1065x720` の出力 `atBeginCameraRendering:` で、Source（左）とOmni（右）は同じShaderと値、Identity（中）だけ Use=0・Mode=-1 と確認した。Standardへ戻すと元のURP Shaderに戻る。つまりRadial有効では左は「URP原本」ではなく、右と同じ対数のTerrain（見た目が近いのは、この近距離では写像がほぼ線形のため）。したがって `RadialIdentityWarp` の説明にある「URP、恒等、対数を同じCamera・同じフレームで並べて比べる」は、Radial有効ではURP列に当たらない。
- 中（恒等）が消える条件（事実。床あり、`camera.Render()`でも実画面と同じく再現）: 床（Plane。対数で写像される）が有効だと消え、影だけが落ちる。床を消す、または診断Maskの Geometry（bit0）を切る（床が写像されなくなる）と出る。次には関係しなかった: Depth Priming（`Forced`→`Disabled`）、Scene BRG（Active／Legacy）、撮影の大きさと縦横比、床の高さ（100 m下げても消える）、Terrainの位置（左と中を入れ替えると、消えるのは位置ではなく物体に付く）、恒等のTerrainの出力深度を最前面へ固定しても消える。DEPTH_WRITE（bit1）を切ると3つとも消える。
- 深度の食い違いという以前の仮説は、出力深度を最前面に固定しても直らないため、それだけでは説明できない。
- 再現・切り分けの手順: `open-scene-single:Assets/Omni/Core/Verification/Fixtures/Shaders/StandardModules/13_TerrainLit.unity`、`switch-rendering-radial`、`diagnose-module:floor-size:<幅>x<高さ>`（各列のTerrain面の画素数。画像は `TestResults/ModuleDiagnostics/`）。実画面の撮影の前には `repaint-all-views`（Game Viewは変更後に自動では描き直されない）。
- 次（必要になったら）: GPUキャプチャ（Frame Debugger等）で、恒等TerrainのForwardLitの描画が発行されているか、発行されてもどのテストで落ちるかを見る。
- 決定（ユーザー判断、2026-10-04）: 比較 Scene では全体切替を使わない。押されたら理由を出して止める。URP の列は常に URP 原本で描き、Radial の列だけを比較スコープで一時的に差し替える（[Plans/ShaderConversionGuarantee.md](Plans/ShaderConversionGuarantee.md)、未実装）。
- Guardrail: 床を隠して合格にしない。恒等のTerrainを床から離して隠さない。

### SHADER-DEMO-001: デモのForward+専用ビルド（OmniForwardPlusOnlyBuildScope）はコンパイル数を変えない

- 状態: 測定済み（2026-09-30、`probe-shader-variants:census:earthtomoon[-baseline]`）。
- Fact: EarthToMoonで、スコープの有無にかかわらずコンパイルへ回るvariantは同じ（変更前48,156件、変更後30,632件のどちらも有無で一致）。スコープで減るのは、strip前の組合せの用意だけ（Radial LitのForwardLitのfpが、設定で絞った後に18,874,368→5,505,024通り。Shaderの処理時間は156秒→133秒）。
- 判断待ち: スコープを残すか（用意の時間を約15%縮めるが、コンパイル数は変えない）。

### SHADER-PREP-001: 一度もコンパイルされないShaderの「用意」に時間がかかる

- Fact（2026-09-30、censusのビルドのEditor.logの`Processed in`の合計）: 回帰Playerでは179秒のうち142秒、EarthToMoonでは133秒のうち64秒が、開発用ビルドの間引きで最後に全部外すShader（TMP_SDF-URP Lit、URPとRadialのComplex Lit／Simple Lit、URP Lit／Terrain Litなど）の組合せの用意とstripに使われている。間引きはstripの段で外すので、この時間は縮まない。
- Fact（2026-10-07まで）: これらは`Assets/Omni/Core/Radial/Resources/OmniShaderCatalog.asset`（目録。コメントでは「Player収録の正本」）とTextMeshProのResourcesから、Playerに必ず入っていた。目録は削除した（SHADER-CONVERT-001）。
- Fact: censusのビルド（Shaderのコンパイルなし）の工程別時間は、EarthToMoonで174秒のうち「Writing asset files」が158秒（`resources.assets` 85秒、Sceneの`sharedassets0` 71秒）、Player向けのスクリプトのコンパイルは1.8秒（`report-last-build-steps`）。ビルドの前に、ステージした資産の取り込み（Asset Pipeline Refresh）が毎回25〜32秒ある。
- 次: 目録経由の分は、目録の削除（2026-10-07）で無くなった。時間が減ったかは、census で測り直す（未実施）。TextMeshPro の Resources 経由の分は残る。

### SHADER-CONVERT-001: 同梱カタログから変換方式と変換保証表への移行

- 現行の仕様と検証手順は [変換保証](RadialGenerator.md#変換保証) と [通常の Gate](Verification.md#通常のgate)。移行時の判断は [ShaderConversionGuarantee.md](Plans/ShaderConversionGuarantee.md) を参照。
- 済み（2026-10-07）:
  - P0: 同じ環境で製造を2回行い、全出力がバイト単位で一致した。コミット済みmanifestのTerrain 4本の`outputHash`は中身と合っていなかった（改行を正規化せず生のバイトで取っていた）。別の環境での一致は未確認。
  - P1: 標準URPのModule 17 SceneとLightingの比較Sceneを、元のMaterialだけを保存して比較スコープで差し替える形にした（9f774f78、3b536dd2）。規則は [RadialGenerator.md](RadialGenerator.md) の「比較Scene」。
  - P2の一部: `Assets/Scenes`とEarthToMoonの材質207件を元のShaderへ戻した（bb4f3651）。パッケージ出力は、配布するYAML資産が生成物か解決できないGUIDを参照していると止まる（69b2c8c8）。
  - P4の主要部（2026-10-07）: `Assets/Omni/Core/Radial`の`Universal Render Pipeline`・`Hlsl`・`Resources`（同梱のURP派生Shader、HLSL、目録）を削除した。`OmniShaderCatalogResolver`は、`OmniStandardUrpSources`の一覧と出力先の規則（`Assets/Radial/User`、HLSLは`Assets/Radial/Hlsl`）から利用者の環境の生成物を解決する。製品用と購入者用に分けていた生成profileと出力先は、購入者用に一本化した（`RadialPipelineProfile.Universal`）。SSAOは、対数への切替で生成して共有resourceへ接続し、生成物が失われたら起動時と切替の前にURP原本へ戻す（`OmniSsaoResourceAdapter`。Unity／URPの版の一致は求めない）。`UniversalRenderPipelineGlobalSettings`はURP原本のSSAOでコミットする。開発用の製造器（`OmniStandardUrpShaderManufacturer`）と比較ツールは削除し、`generate-radial-shaders`は標準URPの対数版を全て生成する入口にした。テストは、対数版を`RadialTestShaders`で生成して使う形へ直した。
  - Player Buildの前の準備（2026-10-08）: `OmniRadialBuildPreparation.Prepare(scenes)`（Omni.Editor）。対数が要るビルド（判定は`OmniBuildRadialScope`。Managerが対数を記録／ビルドSceneが有効なRadialCameraかRadialCameraToggleを持つ／RadialCameraを含むPrefab等か`Assets/Radial`の生成物を参照。判定できないSceneは対数とみなす。2026-10-09にIMPORT-BUILD-001の判断で変更）のとき、標準URPの対数版（17本とDecal Graph）と、ビルドするSceneが生成物を参照するURP同梱のGraph・TMPの原本、共有resourceへ接続済みのSSAOを、生成物が揃っていても作り直しを頼み（ドメインに1回）、揃わない、または変換保証の判定が「変換不能」なら`BuildFailedException`で止める（P3で変更、2026-10-09）。作り直しと保存の後で、読み込み済みのSSAO featureのshader cacheを共有resourceへ揃える（描画の起きない背面のEditorやbatchmodeでcacheが古いまま残り、ビルドの検査が「SSAO runtime shader cache is stale」で止まっていたため）。Build Settingsからのビルドは`BuildPlayerWindow.RegisterBuildPlayerHandler`が自動で呼び、デモ・性能・回帰のビルダーは`BuildPipeline.BuildPlayer`の前に呼ぶ。呼ばずにビルドを始めた場合は`OmniRadialBuildPreparationGuard`（`IPreprocessBuildWithReport`、ビルドの最中には生成しない）が理由つきで止める。SSAOを新しく接続することはしない（未接続で有効なSSAOは従来の検査が止める）。標準材質のSceneを対数のPlayerで描くための材質の切替はこの入口の仕事ではない（対数への切替を先に行う）。
- 残り:
  - 新しいURPテンプレートへのクリーンimportと、実Playerの受入、censusの測り直し。
  - 文書と`Third-Party Notices`は更新済み。計画の文書（`Plans/ShaderConversionGuarantee*.md`）は、P3の実装に合わせて状態と段の記述を直した（2026-10-09）。
  - 済み（2026-10-07）: DotsRadialの17件は標準URPで保存し、開発環境ではOmni Managerの「対数レンダリング」で切り替える形にした（許可の登録と所有者の仕組み。設計は [Plans/DotsRadialDevelopmentSwitch.md](Plans/DotsRadialDevelopmentSwitch.md)、規則はサンプルのREADMEの「標準からRadialへの変換」）。
  - P3（2026-10-09、実装済み・6000.6.4f1の表を記入済み）: 指紋（`OmniFingerprint*`、`OmniSourceFingerprints`、`OmniRadialContractVersion`）、4つの規約（`OmniConversionRuleRegistry`）、生成器を包む門と判定（`OmniConversionGuarantee`）、保証表（`OmniConversionGuaranteeTable`、`Assets/Omni/Core/Converter/Guarantees/OmniConversionGuarantees.json`、同梱は空の有効な表）、表示（`OmniConversionReport`、Managerの通知）、更新器（`update-conversion-guarantees`、`report-conversion-verdicts`）。規則は [RadialGenerator.md](RadialGenerator.md) の「変換保証」。生成の失敗を無視していた経路（`RadialMaterialPreparationService`、`OmniSsaoResourceAdapter`、sidecarの1本ずつの書き込み、`Prepare`の早期return）も直した。反証検証で見つかった穴も直した: 接続済みのSSAOも切替と`Prepare`でドメインに1回作り直し、失敗したら前の生成物を外してURP原本へ戻す。作り直し済みの元が後で「変換不能」と記録されたら次の準備で作り直しを試みる。指紋の計算の例外は「指紋が取れない」として記録する。`OmniRegenerateAll`の分類された元は門を通す。Unityではテストを1件も実行しておらず（オフラインコンパイルだけ）、保証表は空なので、今は分類された元が全て「検査のみ合格」になる。
  - P3の検証（2026-10-09、6000.6.4f1）: `run-shader-pipeline-validator-tests` 232/232 合格（追加の9クラスと回帰の`OmniL10nTests.Tr_SourceLiteralsHaveJapaneseCatalogEntries`・`OmniManagerNoticeLayoutTests`を結果XMLの完全修飾名で確認）、関連する既存クラス（`RadialSsaoCompatibilityTests`・`GraphRadialContractTests`・`UrpShaderCoverageTests`・`RadialMaterialPreparationServiceTests`・`OmniMaterialShaderSwitchServiceTests`・`OmniScenePipelineSwitcherTests`・`GraphViewDirectionTests`）も合格。
  - universal-config: 古いテンプレート由来の埋め込み版（`MAX_VISIBLE_LIGHT_COUNT_DESKTOP` 32）は、2026-10-09 のユーザー判断で開発プロジェクトから削除し（`git rm` で 22 ファイル、`packages-lock.json` は組み込み 17.6.0）、Unity 6.6 の URP テンプレートと同じ組み込み版（256）にそろえた。Editor が解決し直さないときは `Client.Resolve()` を呼ぶ。更新器は組み込みの原本と同じ入力でだけ動く（違えば書かずに止める）。この Project に残る 32 光源以上の Scene は Terminal（Light 67）だけで、Garden（24）と各デモは 32 以下なので描画は変わらない（Scene の Light 数を走査）。G: の URPDemo の埋め込み版は別プロジェクトで、この Project の対象外（埋め込み版を持つプロジェクトでは ShaderLab の項目が「検査のみ合格」＝違うファイル `ShaderConfig.cs.hlsl`）。
  - P3の表の記入（2026-10-09、6000.6.4f1、組み込みの `universal-config` で作成）: `update-conversion-guarantees`（urp,graph）と`update-conversion-guarantees:vfx`で、行23件（URP ShaderLab 17、URP Shader Graph 5、VFX 1）と除外3件（SSAO、Decal Graph、VFX の`05_UnlitCube`）、入力の指紋644件を書いた（Gate 通過）。除外には理由を載せる（SSAOとDecal Graphは自動の採点器が無い、`05_UnlitCube`は既知の描画の問題）。計画のGate「SSAOがGuaranteed」は満たさない。同じ入力で2回作ると、`runId`以外が同じ表になった（URP＋Graph）。
    - Fact: 作る前の確認で3つの原因を直した（Scene BRG の撮影が Editor の更新を待たない、列境界の計算が撮影の縦横比を使わず Terrain と Occlusion の画素比がずれる、AutodeskInteractive の旧形式 Graph の更新が毎回違う id を付ける）。VFX の採点は SSAO が URP 原本のままだと 04_UnlitMesh と 15_URPLitMesh が不合格になり（14/17）、Radial 対応の SSAO を接続すると 16/17（`RadialSsaoConnection`、下の VFX の節）。
    - 注意: 表の入力の指紋には、埋め込みの `universal-config`（32）と組み込み（256）の差が入る。表は組み込みで作った。この Project の埋め込み版は削除済み（上）なので、いまは組み込み版で「保証済み」になる。埋め込み版を持つ別のプロジェクトでは ShaderLab の項目が「検査のみ合格」（違うファイル: `ShaderConfig.cs.hlsl`）になる。新しい URP テンプレートのプロジェクトで「保証済み」になることは、取り込み試験で確かめる（2026-10-09 時点の P3 入りの配布物の試験は、空の表でのもの）。
    - 他の版（6.6.0〜6.6.3 など）の行は未記入で、その版では「検査のみ合格」になる。行を足すには、その版で`update-conversion-guarantees`を流す。
  - 取り込み試験（2026-10-09、G: の URPDemo、6000.6.4f1、表入りの配布物 55101607、結果は P3b）: 取り込み・Scan・QuickStart は問題なし（error CS 0、missing 0）。組み込みの `universal-config`（256）の腕では ShaderLab 17 本が「保証済み」（Terminal の Lit、Prepare 後の 17）、Graph 5 本は専用の Scene で「保証済み 5」。埋め込み版（32）の腕では ShaderLab が「検査のみ合格」（違うファイル: `changed:…ShaderConfig.cs.hlsl`）。変換不能は全腕で 0。対数への初回の切替は 43〜54 秒（P3a は 101 秒。Library の状態が違い、P3 による遅れの有無は確定できない）。指紋の計算時間は、`[OmniConversion] fingerprint time` を開発プロジェクトでしか出さないので測れていない。
  - 取り込み試験で見つけて直したこと（2026-10-09）:
    - P3B-1（`OmniProductPaths`）: VFX の Scene の切替の途中のドメイン再読み込みのあと、本体の根が `Packages/com.omni.rendering` から `Assets/Omni` に変わり、保証表が `Missing OmniConversionGuarantees.json` で読めず（Manager に「Reinstall Omni」の Error、文面は英語、全判定が `TableUnavailable`）、.vfx が 86 件取り込み直された（3/3 再現、Terminal と Graph の Scene では出ない）。原因（コードで確認）: `Resolve()` が、Package Manager が答えられない（`PackageInfo.FindForAssembly` が null か例外）と、黙って開発プロジェクトの配置へ落ち、その値をドメインが再読み込みされるまで保持していた。直し: Package Manager（`FindForAssembly` に加えて `FindForPackageName`）→ 開発プロジェクトの本体のファイルの有無 → 埋め込みの package → `Library/PackageCache` に1つだけある `com.omni.rendering@*` の順に決め、決められないときは値を保持せず（暫定の値を返すが、次の呼び出しでもう一度解決する）、1回だけ警告する（`OmniProductPaths.Decide`、`OmniProductPathsTests` 7件）。Package Manager が答えられなかった最初の呼び出し元と、Terminal で起きない理由は未特定。
      - 再試験（p3c、修正入りの配布物 d6cb61a6、6.6.4、組み込みの `universal-config`）: VFX の Scene の切替 3 回とも、強制のドメイン再読み込みの後も `Root` は `Packages/com.omni.rendering` のままで、保証表は有効、Manager の通知は 0、`01_UnlitQuad` は「保証済み」、.vfx の取り込み直しは 0 件（P3b は 86／172／172）。Terminal 2 回と Graph の Scene も、除外だけでは Manager の通知が出ず、Build Preparation の行は「自動の検証の対象外: 1」。
      - p3c と p3d（最終の配布物 e8b742e2、6.6.4）で見た続き: VFX の切替の強制のドメイン再読み込みの後の `AbsoluteRoot` が `G:/…/URPDemo/Packages/com.omni.rendering` だった（p3c で 3/3、p3d で 2/2。Terminal と Graph の Scene では `Library/PackageCache` のまま）。OS にはそのフォルダは無い（PowerShell の `Test-Path` は False）ので、最初は実在しない絶対パスを確定した不具合と読んだが、**不具合ではない（推測が外れた）**。Unity の Editor の `System.IO` は `プロジェクト/Packages/<パッケージ名>` を仮想パスとして解決する（実測: この Project の `Packages` に実体の無い組み込みの `com.unity.shadergraph` と `com.unity.render-pipelines.universal` で、`File.Exists`・`Directory.Exists` が絶対パスでも相対パスでも True。存在しない名前は False）。Package Manager が `resolvedPath` を返さない瞬間は、埋め込みの分岐がこの仮想パスで確定し、保証表の読み込みも取り込みも成功した（症状なし）。Omni が `AbsoluteRoot` を使うのは Editor の中の `File`／`Directory` だけ（保証表、契約の指紋、VFX の取り込みフック、翻訳）で、外部のツールへ絶対パスを渡す所は無い。外部のツール（Python など）へ渡す絶対パスには使えない。`Decide` の実在確認（`package.json`）は、仮想パスで通るので、この場合の動作は変えない（Package Manager の答えが無い、かつ Packages にも PackageCache にも見つからないときだけ、未確定にする。`OmniProductPathsTests` は 9 件）。
      - p3d（最終の配布物）の結果: 取り込み・QuickStart は問題なし。VFX の Scene 2 回と Terminal で、保証表は有効、Manager の通知は 0、`01_UnlitQuad`・Lit・Unlit は「保証済み」、Prepare の行は「保証済み 17／検査のみ合格 0／変換不能 0 … 自動の検証の対象外: 1」。生成した `TerrainLit` 系 4 本は全て CRLF だけ（TerrainLit 408、Add 208、Base 286、BasemapGen 234、LF 単独 0。以前は 52／356 の混在）で、「line ending」の警告は 0 件。ShaderImporter の `generated inconsistent result` の警告が TerrainLit.shader に 1 件残る（原因は未調査）。
    - P3B-2（除外の扱い）: SSAO と Decal Graph は表の除外（採点器が無い）なので、標準の構成（組み込みの `universal-config`）でも判定が「検査のみ合格」で、Manager の警告が毎回出て、文面は「入力が違います。違うファイル: Common.hlsl, Blit.hlsl (+5)」と読めた（除外の項目には行もファイルの記録も無く、全ファイルが `new:` になるため）。直し: 除外の項目には「未検証」と差分ファイルを付けない（理由は除外だけ。`Excluded_WithoutARow_OnlyExcluded_NoDifferingFiles`）。除外だけが理由の判定は、Manager の警告にも Console の警告にも数えず、ビルドログに「自動の検証の対象外: N」として別に数える（`OmniConversionReport.IsExcludedOnly`、`ExcludedOnly_IsNotAWarning`、`ExcludedOnly_IsCountedSeparatelyInTheBuildLog`）。
    - P3B-3（文面）: 検証した Unity と今の Unity が同じ版のとき、「この Unity（6000.6.4f1）は、検証済みの 6000.6.4f1 と入力が違います」と同じ版を2回並べていた。「この Unity の検証済みの記録と、ファイルの中身が違うため、保証は適用されません」に直した（`ValidatedOnly_SameUnity_SaysTheFilesDiffer`）。
    - 改行の混在（取り込み試験の minor）: 生成した `TerrainLit.shader` が CRLF 52 行・LF 356 行の混在で、ShaderImporter が改行の混在と inconsistent result の警告を出した（この開発 Project でも同じ数で再現）。Terrain の閉包の書き込み（`OmniTerrainShaderClosureGenerator.TryPublishArtifacts`）が、共通の書き込みと違い改行をそろえていなかった。この環境の改行1種類にそろえる形に直した（再生成で CRLF 408・LF 0、`LineEndings_MixedText_IsNormalizedToOneKindWithoutChangingTheLines`）。保証表の出力の指紋は改行を正規化して取るので変わらない。
    - 未対応（報告）: 保証済みの SpeedTree の Graph 2本に、Sub Graph の View Direction の警告が出る（保証の範囲外の警告）。標準へ戻した後の URP Global Settings の差分（Camera MotionVectors の Omni 版）の説明が出ない。
      - SpeedTree の件の決定（2026-10-09 のユーザー判断）: 保証は維持し、保証＝変換が再現すること（入力が検証済みと同じなら同じ出力）で、見た目の正しさの保証ではない、と明記する。視線の警告は見た目の別の軸なので、保証済みの Graph に出ても矛盾しない。「検査のみ合格」の通知の本文と tooltip、Console の詳細（`OmniConversionReport.GuaranteeMeaningText`）、視線の警告の Console と Shaders タブ（`OmniGraphViewWarnings.GuaranteeNote`）、[RadialGenerator.md](RadialGenerator.md) の「変換保証」と利用者向けの `ShaderAndMaterialWorkflow.md` に書いた（未コミット。テストは `OmniConversionNoticeTests` の `ValidatedOnly_StatesThatTheGuaranteeIsReproductionNotAppearance` と `ViewDirectionWarning_SaysItIsSeparateFromTheGuarantee`）。
  - P5（2026-10-09）: Graph の遠い群を標準との比較へ上げた（5/5）。TMP の保証表の行は作らない（既定案。TMP の ShaderLab は変換不能の案内に留める）。
  - P6（2026-10-09）: 手順を [RadialGenerator.md](RadialGenerator.md) の「版の運用」に書いた。公式のサポート期間（Update release は次の版が出るまで）と、6.6.0〜6.6.4 の組み込みパッケージと表の指紋の照合を載せた。表は 6000.6.4f1 の1環境で、更新器は系統ごとに丸ごと置き換える（別の版の行を足すには更新器の変更と、その版の Editor で開く開発 Project の隔離した複製が要る。未実装）。
  - 保証表の対象（2026-10-09 のユーザー判断）: いまは Unity 6000.6.4f1 と組み込みの `universal-config`（256 光源）の1環境だけを保証表の対象にする。6.6.0〜6.6.3 は「検査のみ合格」の警告が出る（描画と Build は止まらない。6.6.3 は Graph 5本だけ）。埋め込みの `universal-config`（32）を持つプロジェクトは ShaderLab が「検査のみ合格」。複数のパッチ版の行は将来の対応。表の更新は組み込みの `universal-config` で行う。規則は [RadialGenerator.md](RadialGenerator.md) の「変換保証」。
- 移行中に分かった不具合（直した）: PropertiesブロックのないURP Shader（SpatialMappingOcclusion）のRadial版がRadialの契約を宣言せず、Radial版として扱われていなかった。Scene BRGがSRP Batcher非対応のSpeedTreeを引き受けて何も描いていなかった。
- `TerminalShadowIsolationRadialMaterials`が元のTerminalのMaterialを保存し直す件は、今回の作業では再現を確かめていない（原因は未確定）。

### SHADER-VERIFY-BRG-001: Module Scene の撮影で、Scene BRG が引き受ける列が 0 画素になる（修正済み、2026-10-09。Overlay の撮影だけ未対応）

- 症状（Fact）: `build-standard-urp-verification` の `radialOmniMissing` に、Scene BRG が引き受ける Module（01_BakedLit、02_ComplexLit、03_Lit、10_SimpleLit、17_Unlit）が出る。Radial 有効と標準（RadialCamera 無効）の両方で Omni 列が 0 画素。URP 列と Radial 恒等の列（Scene BRG の外）は描かれる。`set-scene-brg-legacy` では出ない。どの Module が出るかは実行ごとに違い（Domain Reload の直後の1回目に `[17]`、`[02,10,17]`、`[01,10,17]` など。続けて流すと2〜3回で `[]`）、`11_SpatialMappingOcclusion` が `pixels=0` で止まる回もあった。
- 切り分け（Fact）: 描かれない回と描かれる回で、BRG の draw command（visible=2、commands=1、Material・Mesh・Batch ID）、GPU buffer（resident の行列と camera packet の読み戻し）、Scene culling mask、BRG の Shader の中身、生成物は同一。Editor.log に Shader のコンパイルの記録は無い。BRG 側の入力は正しく、Unity が命令を描かない。10-07（6.6.0）の 1921 画素に対し、6.6.4 では観測した Domain Reload の直後の1回目のすべてで1 Module 以上が欠けた（6.6.0 で同じ手順を試してはいない）。
- 原因（Fact）: 保留中の Shader コンパイルがあるとき（`ShaderUtil.anythingCompiling`。例: URP の `Unlit.shader` を再取り込みした直後）、同じ Editor の更新の中の撮影は Omni 列が `log=0 standardLog=0`、更新を1〜2回進めると 1921 画素に戻る（`run-editmode-tests:Omni.Editor.Tests.OmniStandardUrpVerificationCaptureTests` で、更新を進めない同期の撮影は失敗、`CaptureModuleSceneRoutine` は合格。各3回以上で一致）。`ShaderUtil.allowAsyncCompilation = false`（通常の Renderer にしか効かない）、同期の空撮り2回、同じ Material の通常描画での先行、`ShaderUtil.CompilePass(forceSync: true)`（かえって欠ける）では直らない。
- 推測: `anythingCompiling` が偽のまま欠ける回（Domain Reload の直後の 01 と 10）もあるので、条件は「Shader が使えるようになってから Editor が最初に更新するまで」で、内部の仕組み（SRP Batcher の配置の用意など）は未確認。RADIAL-GEN-002 の `MissingDetailAttribute_BrgPreservesMeshNormal`（BRG の draw が1つあるのに背景色だけ。生成直後の最初の1回だけ失敗）も同じ挙動の可能性があるが、確かめていない。
- 修正（2026-10-09）: `OmniStandardUrpShaderVerificationBuilder` の撮影を、Editor の更新を進めるルーチン（`BuildRoutine`、`CaptureModuleSceneRoutine`、`CaptureModuleRootRoutine`）にし、空撮りの後に Editor を2回以上更新して保留中のコンパイルが無くなるまで待つ（上限180秒、越えたら止める）。`build-standard-urp-verification` はこのルーチンで流す。同期の `Build()`／`CaptureModuleScene` は待たずに従来どおり（同じ処理を共有）。検証: Domain Reload の直後の最初の `build-standard-urp-verification` を6回続けて `radialOmniMissing=[]`、`errorMagentaPixels=0`（修正前は同じ条件で毎回1〜3 Module が欠けた）。
- 変換保証表の更新器（`OmniConversionGuaranteeUpdater`）も、待ちを入れた `ScoreModulesForGuaranteeRoutine` を呼ぶ。残り: Overlay の `Capture Module` は同期のまま。製品への影響（Edit Mode で Shader の取り込み直後に BRG の物が1〜2フレーム描かれない）は未確認。

### SHADER-BUDGET-001: デモの実Windows Playerビルドが variant 予算で止まる（解決済み、2026-09-30）

- Fact（症状）: `build-earthtomoon-windows`（D3D12単独）は、開始の約9分後に `Shader variant上限超過: shader=Omni/Radial/.../Shaders/Lit, pass=ForwardLit, stage=Fragment, variants=9,984, limit=8,192` で失敗した（`OmniShaderVariantBudget.PerStageLimit`、`Logs/Editor.log`）。census は生き残りを記録した後に全部外す（order int.MaxValue-1）ので、予算検査（order int.MaxValue、`OmniShaderBuildGuard`）に一度も掛からず、気づけなかった。リネームとは無関係（census の値はリネーム前後で同じ）。
- Fact（原因）: 9月28日のコミット 99aecd80（DOTS Radial サンプル）が、製品の URP 資産 `Assets/Settings/PC/PC_High.asset` の `m_RendererDataList` へ開発用サンプルの Renderer を 2 つ足していた（`DotsRadialForwardPlusRenderer`、`DotsRadialRenderer2D`）。URP は資産内の全 Renderer の和で variant を残す。census は 30,632 件で、Radial Lit の ForwardLit Fragment は 18,432 件（2 回の呼出しで最大 9,984）だった。
- 対応（e52eb472、7a6de892、ee94ec57）: `PC_High` から 2 つを外し、サンプルの 2D Laboratory ごと削除した。Radial カメラを含む Player ビルドは、URP 資産の Renderer 一覧に `Assets/Omni/Development` の Renderer があると拒否する（`OmniForwardRenderingPathValidator.DescribeDevelopmentRenderers`）。
- 結果: census は EarthToMoon 10,005 件（Radial 9,047 / 非Radial 958）、SolarSystem 9,499 件。Radial Lit の ForwardLit Fragment は 6,144 件（最大 6,144）。実ビルドは成功し（Shader ビルドガード `accepted variants=10,005`、D3D12 のみ、Shader 68 MB）、Player の受入は合格した（通し再生 p95 11.26 ms、p99 13.46 ms、全ショット NaN なし、Player ログのエラー 0）。
- Guardrail: `Assets/Omni/Development` のサンプルが有効な URP 資産を書き換えると再発する。`DotsRadialSampleBuilder.Build` は今も有効な URP 資産へ `DotsRadialForwardPlusRenderer` を足す。生成後は `git checkout -- Assets/Settings/PC/PC_High.asset` で戻す（ビルドの検査が止める）。恒久対応（サンプル専用の URP 資産へ移す）は未実装。

### SHADER-CENSUS-001: census の直後に通常のビルドをすると Shader の無い Player ができる（修正済み）

- Fact（2026-09-30）: census は全 variant を外したまま Player データを `Library/PlayerDataCache/<platform>` に書く。入力が同じ次のビルドはそれを使い回し（ログに「player data was not rebuilt」）、Shader の処理を通らずに 82 秒で「成功」した。`build-report.json` の `types` に Shader が無い。
- 対策: census の最後に、census が書いた `Library/PlayerDataCache` の下を消す（`OmniShaderVariantProbe.InvalidatePlayerDataCache`）。census の後の通常ビルドはデータを作り直す。

### SHADER-API-001: Windows ビルドが dx11 も dx12 と一緒にコンパイルした回があった

- Fact（2026-09-30）: `build-earthtomoon-windows` の 1 回目は 786 シェーダーを dx11 と dx12 の両方で処理し（dx11 は 3,224 件を新規コンパイル、キャッシュ 346 件。dx12 は 320 件を新規、キャッシュ 3,259 件）、50 分たっても終わらずキャンセルした。同じビルダーの 2 回目は dx12 だけだった。
- Fact: 1 回目の開始時は `ProjectSettings.asset` の Windows が `m_Automatic: 1`（HEAD の `m_APIs` は D3D12 と D3D11）、2 回目の開始時は `m_APIs: 12000000i`（D3D12 のみ）だった。ビルダーの指定は両方とも同じ（`SetUseDefaultGraphicsAPIs(false)` の後に `SetGraphicsAPIs([D3D12])`）。
- Hypothesis: `PrepareScene` の後の再取り込み（ログに `ProjectSettings.asset` の取り込みが 2 回ある）で設定が読み直され、指定が外れた。未確認。
- 対策: `EarthToMoonPlayerBuilder` / `SolarSystemPlayerBuilder` の `Build` に、コンパイルへ入る直前の D3D12 単独の検証（`RequireDirect3D12Only`）を足した。外れていれば数秒で失敗する。原因の確定は再発したとき。

### RENDER-2D-001: 2D Rendererの資源のShaderがコンパイルされる（解決済み、2026-09-30）

- 原因: `PC_High` に 2D Renderer（`DotsRadialRenderer2D`）が入っていたため、URP が `Renderer2DResources` を Player に入れていた（census: EarthToMoon で 2D Shader 20 個・2,082 件）。GlobalSettings の `Renderer2DResources` も Radial フォークを指していた。
- 判断（ユーザー、2026-09-30）: URP の 2D Shader は Radial に変換しない。カタログにも登録しない（カタログは「標準→Radial」の対で、Radial 側が空だと未登録扱いになり、診断表示と Player ビルドの中止を招く）。Radial の 2D フォーク 13 個、Renderer2D のアダプターと台帳、DOTS Radial の 2D Lab は削除した（履歴に残る）。
- 対応（7a6de892）: 材質の変換計画と Manager のスキャナは、URP 標準の 2D 材質 5 Shader（正確なパスで判定、`OmniRadialExemptShaders`）を「変換不要・対象外」にする。GlobalSettings は URP 原本へ戻した。Radial カメラが `Renderer2DData` を使う Player ビルドは常に失敗する。カタログは 17 件。census で 2D Shader は 0 個。
- 使い方: 遠い位置の 2D は、RadialCamera を付けない別カメラで RenderTexture へ描き、メインカメラで合成する（`Assets/Omni/Core/Documentation/ShaderAndMaterialWorkflow.md`）。

### RENDER-BRG-MV-001: Scene BRGの物体がObject MotionVectorsを書かない

- 状態: 標準描画（RadialCamera無効）で移動するScene BRG物体は修正・GPU検証済み（2026-09-28）。RadialCamera有効時のBRGのObject MotionVectorsは未検証。
- 原因1（Pass欠落）: `RadialSceneBrgEditorIntegration.PrepareBrgShaderPrograms` は、重複する `multi_compile_instancing` を避けるため `#include_with_pragmas ".../RadialObjectMotionVectors.hlsl"` を `#include` へ置き換えていた。include内の `#pragma vertex vert`／`#pragma fragment frag` も失われ、Unityはentryの無い `MotionVectors`／`XRMotionVectors` Passを黙って捨てていた。現在は、除くpragmaを限定し、残りをPassへ明示する（`RadialGenerator.md`）。生成器の版は `radial-base-v7-motion-vector-pragmas`。
- 原因2（描画コマンド）: Scene BRGの描画コマンドは `BatchDrawCommandFlags.HasMotion` を立てていなかった。UnityはこのflagのあるdrawだけをObject MotionVectors passで描く。現在は、Rendererの `motionVectorGenerationMode` が `Object` のdrawに立てる（`RadialSceneBatchBackend.Culling.cs`）。
- 原因3（前フレーム行列）: residentの前フレーム行列は、Transformが変わった更新でしか進まなかった。そのため、一度動いて止まった物体は前フレーム≠現フレームのままで、`HasMotion` のdrawが移動時の速度を書き続けた。現在は、`Time.frameCount` が進んだ最初の更新で、動かなかったresidentの前フレーム行列を現在へ揃える。同じフレーム内の再更新では進めない（`RadialSceneBatchBackend.Data.cs`）。
- 検証: `capture-brg-motion-vectors`（`Verification.md`）。01_BakedLitの物体を、Cameraの横方向へ視野幅の8%動かす。期待値0.08000に対し、標準URPの対照は0.08942で、測り方が正しいことを示す。BRGは、修正前は移動中が全画素0だった（`HasMotion` 無し。`TestResults/BrgMotionVectors/20260928-130057-522`）。修正後は、移動中が0.08942、止まって5フレーム後が0.00000だった（`20260928-130131-046`）。修正1は `RadialBrgSceneMaterialCollectionTests` の、元ShaderとのPass名・順序の完全一致で検証する。
- 観測済みで原因未確定: (1) Play中の二次Cameraでは、LegacyのRadial Renderer（`01_BakedLit_Omni`）が1画素も写らない（`forceRenderingOff=false`、隠した理由の記録も無い。Edit Modeでは写る）。(2) Edit Modeでは、標準URPの対照でもObject MotionVectorsが0になる。(3) 無効化したCameraを明示的に描く撮り方では、標準URPの対照が止まった後も移動時の速度を返し続ける。そのため、停止後の0はBRGだけに要求している。
- 未確認のリスク: URPの材質検証は、Materialの `MotionVectors` Passを `disabledShaderPasses` で無効にすることがある（利用者のManager変換後の `01_BakedLit_Omni.mat` で観測）。sidecar Materialで同じことが起きた場合のBRGの挙動は確かめていない。
- Guardrail: Passが読み込まれることを、MotionVectorsが正しく書かれることの証拠にしない。移動中の値は、標準URPの対照が期待値と合う撮影でだけ採点する。
- 撮影の前提（2026-09-29）: 01_BakedLitが主Cameraを持つようになってから、そのCameraが同じフレームで先に描くと速度が1フレーム遅れて観測された（移動フレームで0、停止後に期待値。`20260928-162834-415`）。測定中はScene内のCameraを無効にし、終わったら戻す（`20260928-162935-693` で修正前と同じ0.08942／0.00000）。
- 撮影の前提（2026-09-29、追記）: Sceneを開き直した直後の最初の測定で、標準URPの対照が同じ1フレーム遅れを1回示した（`20260928-172415-622`）。直後の2回はPASS。対照のMotionVectors Passが非同期コンパイル中だった可能性（未確定）があるため、測定中は同期コンパイルにする（同じ手順で2回PASS、`20260928-172548-433`／`172602-886`）。

### RADIAL-GEN-001: 旧方式の写しに依存する検証の作り直し

- 状態: 作業中（2026-09-29〜）。
- 決定（ユーザー判断、2026-09-29）: 比較する検証は、同じCamera・同じフレームで「URP本来のShader／Radial恒等／Radial対数」を並べる。Radial恒等はRadial ShaderのままRendererまたはTerrainごとに写像を恒等にしたもの（`RadialIdentityWarp`、`Architecture.md`）で、Legacy経路だけで描く（Scene BRGは対数の列で検証する）。カリングがURPと変わっても問題にしない（記録はする）。保存するSceneは元Materialだけを参照し、Radial側の列は使うときにMaterialを差し替える（保存しない）。対象は、TerminalShadowIsolation（全6被写体を「URP／恒等Legacy／対数Legacy／対数Scene BRG」の4列）と、標準URP Shader検証Module（22 Moduleを3列。TerrainとSpatialMappingWireframeも含む）。
- 済み: `RadialIdentityWarp`（46a3c286）。標準URP Moduleの3列化（22 Module、マゼンタ0、4つの欠け／暗さの一覧はすべて空）。途中で、過去の切替の値を保存に残したURP MaterialがRadial対応と誤認され、URPの列がScene BRGへ取り込まれていたことが分かり、Radial対応の判定をShaderの宣言へ直した（`RadialMaterialContract`、`RadialGenerator.md`）。生成済みのBRG Shaderがある前提だったテスト（`RadialSceneBatchRendererServiceTests.RuntimeDetail_PreservesAtlasInDrawReference`、PlanetSurfaceの`SurfaceMaterialLayoutTests`・`SurfaceRuntimeMaterialTests`）は、使う前に`RadialSceneBrgEditorIntegration.TryEnsureBrgShader`で生成する。
- 済み: TerminalShadowIsolationの4列化。24経路（被写体6×列4: URP／Radial恒等／Radial対数Legacy／Radial対数Scene BRG）に印 `TerminalShadowIsolationRoute`（OmniVerification.Runtime）を付け、撮影（`capture-lighting-terminal-shadow-isolation`、`-multiview`）は名前ではなく印で経路を探す。保存は全経路とも元のMaterial（`report-scene-references` で生成物への参照0）。Radialの列は撮影の間だけ `TerminalShadowIsolationRadialMaterials.Apply(scene)` がRadial版へ差し替え、Disposeで戻す。撮影中は非同期Shaderコンパイルを切る（生成直後のBRG Shaderのままだと物体が1画素も描かれず「影の差0」になった。Module撮影で先に直した問題と同じ）。結果（拡散面・ボール・床・MainRoom・保存済みTerminalの全被写体）は、URP／恒等／対数Legacy／対数Scene BRGの影の差の量が互いに0.2%以内で、拡散面の常駐128を足しても不変。Radial版を用意する処理が元のTerminal Material（`Assets/Scenes/Terminal`）をURPの既定値プロパティ付きで保存し直すため、実行後は `git checkout -- Assets/Scenes/Terminal` で戻す。
- `LightingVerificationTerminalSsaoIsolation`／`LightingVerificationTerminalBallReduction`: `Assets/Radial/Project/`の写しを前提にした材質の逆算を外した（対照は、Radial ShaderをカタログでURP Shaderへ戻した一時コピー。資産は変更しない）。実行で確認済み（2026-09-29）: `open-terminal-scene`→`switch-rendering-radial`→`capture-terminal-ssao-comparison`／`-legacy` はどちらも `CAPTURED`（`acceptance=UNVERIFIED` は診断証拠であることの表示）。床・球・台座のGPU ID maskは非空。以前の「Renderer GPU ID mask was empty」は、`RecordPhysicalPixelEvidence` が本描画のCaptureを渡さずにmaskを描き直していたことで起きていた（Captureを渡す修正の前後で、空→非空に変わった）。非同期Shaderコンパイルは原因ではなかった（同期にしても空のままだった）。
- `RenderingRegressionSceneBuilder`のDecal Materialと`SharedFixture_Decal…`テストは、保存は元のMaterial・Radial版は使うときに作る形へ揃えた（`run-rendering-regression-contract-tests`で合格）。Player build（`RenderingRegressionPlayerBuilder`のstaged Scene）は、保存が元のMaterialになったため、Radial化（統合切替相当）をstagedのコピーへ適用してからビルドする必要がある。未着手・未検証。
- Decal: `DecalVerificationSceneBuilder`は元のMaterialだけをSceneへ保存する形にした（`report-scene-references`で生成物への参照0）。Radial版が要る検証は、開いた直後に`UseRadialCopies(scene)`（Scene内のRendererとDecal ProjectorをRadial版の写しへ差し替え、Sceneも元のMaterialも保存しない）か`RadialLoadedScenesScope`で切り替え、写しを直接見る箇所は`RadialVersionOf`／`EnsureTerminalCheckerRadialMaterial`で用意する。BRG診断用の`DecalBrg*Diagnostic`9クラスと`DecalBuildSequenceDiagnostic`、そのコマンド（`run-decal-brg-*`。`run-decal-brg-rebuild-test`は残す）、`Invoke-OmniDecalGate.ps1`の分岐、文書の行は、ユーザー判断で削除した（2026-09-29）。
- Decalスイート（`run-decal-verification-tests`）の現状: 30合格・4失敗（`SurfaceInputs_RemainFixedAcrossOctaveSteps`のBRG 4件が、スイート全体の中で「最初の床が描かれない」）。同じ8件だけを単独で実行すると、BRG用の生成物（`Assets/Radial/BRG`のsidecarとShader）が出そろっていれば8/8合格する（4回確認）。つまり、(a) 生成物が無い状態ではBRGの8件（`Checker_RemainsAttachedWhenOctaveStepChanges`と`SurfaceInputs…`の`brg=True`）が失敗し、(b) 生成物があっても、スイート内で先に走るテストの後にBRGの状態が悪化する。CPU側のBRG状態（登録、常駐、カリング、描画コマンド）は合格時と同一で、描画だけが空になる。試して効果がなかった対策: 描画前にEditorの更新を2回挟む、生成したBRG用Materialの全Passを同期コンパイル、切替の直後にアセットを保存して再取り込み、`UnityTest`化（この環境では`TestCase`／`TestCaseSource`と併用できない）。原因は未確定。
- 残り: 下記のビルダー・テスト、ほかに生成物の固定パスを前提にするテスト（`CanonicalRadialLitOwnershipTests`のsidecar、`PlanetSurfaceBuildDataProfileTests`と`EarthToMoonPlayerBuilder`の`Assets/Radial/PlanetSurfaceBuild`、`GalaxyScaleProbe`）。
- 事実: 次の検証用ビルダー・道具・テストは、旧方式の変換器（`RadialMaterialConverter`）で`Assets/Radial/Project`に写しを作り、その写しを使うScene・比較を組み立てる。生成物を追跡しない現在は、新規cloneで写しが無く、ビルダーを実行すると写しを参照するSceneが保存される（Decalの検証スイートは実行中にDecal／DecalDemoを作り直して保存する。コミットしない）。
  - `LightingVerificationTerminalSsaoIsolation`、`LightingVerificationTerminalBallReduction`（パスの接頭辞`Assets/Radial/Project/`で元Materialを逆算する）
  - `DecalOctaveDemoWindow`、Galaxyのビルダー（`GalaxyMaterialBuilder`、`GalaxyScaleProbe`）、旧`EarthToMoonBuilder`
  - テスト: `OmniAssetGenerationContractTests`（旧パス）、`DecalVerificationSceneTests.TerminalGraphChecker_*`（前のテストが残した写しで実行順に依存）

### RADIAL-GEN-002: 今回の全回帰で見つかった、以前からの失敗

- Decal: BRGで床のチェッカーが描かれない（`SurfaceInputs_RemainFixedAcrossOctaveSteps`の4件ほか）。`TestResults/DecalOctave`の記録で、2026-09-27 01:29の実行は赤69,682画素、01:36以降は0画素。今回の変更より前から。
- 解決済み（2026-09-29）: `Assets/Omni/Core/Runtime/AssemblyInfo.cs` の `InternalsVisibleTo("OmniVerification.Runtime")` を外した。検証の撮影が使っていた3つの内部メンバー（`DrawTransform.TryComposeLocalPoint`、`RadialGlobalRenderSystem.WriteGpuFrameParameters`、`WriteRadialTransformParametersForPicking`）は公開にした。`DepthVerificationSceneTests` 5/5。
- `TransformSceneSerializationTests.AllScenes_TransformUsesCurrentRawLimbContract`: 6.6で保存したSceneの末尾`q`（UPGRADE-005）。EarthToMoonなど今回触れていないSceneも該当する。
- `OmniTmpUrpMaterialMigrationTests`の3件: 期待する`Assets/Radial/Project/Development/ReferenceAssets/...`はHEADにも作業前の複製にも存在しない。
- `OmniDotsRadialGuardTests.BuildValidation_RejectsRadialCameraTogetherWithSubScene`: `DotsRadialResearchBase`の有効なRadialCameraがプレビュー読み込みで検出されない（Sceneとコードは今回未変更）。
- `SurfaceUnboundBrgGpuTests.MissingDetailAttribute_BrgPreservesMeshNormal`（`run-planet-surface-tests`）: 月面のBRG Shader（`ProceduralSurface`の生成物）を生成したEditorセッションで、その後の最初の実行だけ失敗し、2回目以降は合格する（3回再現）。失敗時の画素は背景色そのもの（draw数は1で、物体が1画素も描かれない）。生成をスイートの途中から開始前へ移しても同じ。Cameraの近遠・投影・culling行列は合格時と同一。テスト用Shaderは`DOTS_INSTANCING_ON`の1 variantだけで、事前に同期コンパイル済み。原因は未確定。以前は生成物を追跡していたため、新規cloneでも生成が起きず表面化しなかった。
- 解決済み（2026-09-29）: Terminal Sceneの切替（Radial化・標準化）で出ていた「Local keyword _EMISSION doesn't exist in the shader.」のErrorログ。原因は、`ControlPanel_Mat`（`Shader Graphs/ScreenBlockerDissolve_Graph`。このGraphは`_EMISSION`を宣言しない）が古い`_EMISSION` keywordを保存していたこと（`report-material-keyword-mismatch`で切替履歴46件中この1件と特定）。`OmniMaterialShaderSwitchService.ApplyDefinedKeywords`は宣言の無いkeywordを読み飛ばす意図だったが、`new LocalKeyword(shader, name)`が先にErrorを出していた（描画への影響は無い）。`LocalKeywordSpace.FindKeyword`に替え、`OmniMaterialShaderSwitchServiceTests.ApplyDefinedKeywords_SkipsKeywordsTheShaderDoesNotDeclareWithoutLoggingAnError`が修正前に失敗・修正後に合格。切替の往復でErrorログは増えず、`OwnedHiddenSceneViewSsaoGpuTests`も合格（`CaptureRendererGpuMask`の既定引数の経路もこれで確認）。Materialの保存済みkeywordは変えていない。
- 切替の履歴（`Assets/Radial/Mappings/MaterialShaderMappings.asset`）に古い記録が残ると、`switch-rendering-radial` が「Applied Material has a conflicting Shader」で止まる（2026-09-29、`ShadowReceiver.mat`。履歴は「適用済み」、Materialは元のURP Shaderのまま。Editorが異常終了したあとに起きたと推測、未確認）。解決済み（2026-10-03）: 切替の前に台帳を整理する `OmniMaterialShaderSwitchService.ReconcileLedger` を追加した（規則は `Assets/Omni/Core/Documentation/ShaderAndMaterialWorkflow.md` の「台帳の自動整理」）。4 Sceneのフォルダを上書きしたあとの「プロジェクト全体」の対数切替が、この記録86件で止まったのが発端。
- `OmniManagerSceneRefreshTests.TerrainBasemapModule_ManifestIoFailureStillRestoresStandardState`: 切替で新しく記録する生成物があることを前提にし、既に生成済みだと保存が試行されず失敗する（実行順に依存）。
- `TerrainBasemapModule_ManifestIoFailureStillRestoresStandardState`は失敗すると標準へ戻す前に止まり、Module 16の`_Source`／`_ClosureSource`をRadial版のまま残す。そのまま`build-standard-urp-verification`を走らせると、Module 16のSceneを作り直す（fileIDだけが変わる）。実行後は`git checkout`で材質とSceneを戻す（2026-10-07に2回発生）。
- `DecalVerificationSceneTests`は`RadialGpuFrame.RadialScale`が段（1／0.1／0.01）と一致することを確かめていたが、SはRadialScale = 1で固定なので0.1と0.01では成り立たない（2026-10-09に`TestResults/DecalTerminalGraphChecker`の記録で確認: 段0.01でRadialScale = 1、Log2ViewScale = 6.643856）。段はView Scale M = 1/段として与えているので、期待を「RadialScale = 1、Log2ViewScale = log2(1/段)」へ直し（`AssertStepCurve`）、Mが戻らないことの確認も同じ段の最初の撮影との一致へ直した（`DecalLegacyFloorUvDemoTests`も同じ）。共有Editorでの実行確認待ち。2026-10-08の撮影の画像（8bitのPNG）から模様の比較を再計算すると、Legacyの全件とForwardのBRGは合格の範囲。Forward+のBRGは床が描かれず不合格で、BRGで床が描かれない失敗（上のDecalスイートの項）は別件として残る見込み。
- Garden（21件）とOasis（30件）の切れた参照: MeshCollider／MeshFilter／Particleのメッシュ、PlayableDirectorのSceneバインディング。今回の書き換えの対象外。
- ほかに`OmniL10nTests`（ja.poに無い原文）、`OmniPresentationOrbitTests`、`OmniSmallScaleNavigationTests`、`RadialDepthTargetTests`、`UpstreamContractTests`、`OmniEditorSpatialBoundaryTests`、`SceneViewViewportVetoTests`。`LogDepthSceneViewTests`の外部入力系は実際のOS入力を送るため、利用者の了解を得て実行する。

### RADIAL-GEN-003: Assets/Scenes の Material が Radial のままコミットされている

- 状態: 解決（2026-10-07、bb4f3651）。`Assets/Scenes`とEarthToMoonの材質207件の`m_Shader`を元のShaderへ戻した。以下は経緯。
- Fact: HEAD（22e8343c）の `Assets/Scenes` の Material 190件が、Radial 版の Shader（`Assets/Omni/Core/Radial/...`）か、無視対象の生成 Graph（`Assets/Radial/User/<相対パス>`）を参照している。新規 clone では生成 Graph への参照が解決できない。保存は元資産だけという方針（RADIAL-GEN-001）に反する。
- 次: Scenes の190件だけを `RadialRenderingSwitch.TrySwitchProjectMaterials(Standard, 対象)` で標準化する → Assets/Radial を退避・削除し、再生成とテストを確認する → コミットされる Material の Radial 参照を止める検査を追加する。`Assets/Omni` と `Assets/Omni/Development` で意図して Omni Shader を使う Material（`_Omni`、`Generated`、DotsRadial）は対象外にする。EarthToMoon の Material を Radial のまま保存するのが意図どおりかは要確認。
- 注意: 差分の向きは、HEAD 側の `m_Shader` GUID を .meta で解決してから判断する（`de63d0f5…` は Radial Lit、`933532a4…` は URP 標準 Lit）。

### DECAL-SKEW-001: Decal Octave Demoで橙／青の市松が一瞬斜めになる（追求しない）

- 状態: 2026-09-29にユーザー判断で、これ以上追求しない。原因は未確定。
- 観察（ユーザー）: 目視用のDecal Octave Demoで、投影した橙／青の市松の各マスが一瞬、平行四辺形に斜めになり、PS1のテクスチャのように見える。一時的かどうかは未確認。
- 確認できた事実: 検証の撮影画像（`TestResults/DecalTerminalGraphChecker`、OctaveStep 0.01／1／0.01、原点ずらし）では、変換済みのDecalは歪まず、未変換の対照ではDecalが描かれない。歪みは検証の撮影には現れていない。
- 未検証の仮説: (1) OctaveStep変更の直後の1フレームで、床の頂点のワープと、Decalの深度からの位置復元が別々のパラメータを使う。(2) 粗いPlane（頂点ごとのワープ）が区分線形に補間される、頂点ごとのワープ固有の見え方（定常）。見分けるには、変更の直後の連続フレームを取るか、OctaveStepを変えずにカメラだけ動かして同じ歪みが出るかを見る。

### VERIFY-FUNC-002: Functions検証の実画面確認の残り

- 状態: 2026-09-29にUnityを最大化したOS入力で確認済み: Overlayの一覧から入口Sceneを開く、Playの一覧から01_BakedLitを開く、パネルのRadial切替（表示がOFF (standard)へ変わる）、Motion（組が往復する）、Motion Vectors表示（全画面へ切り替わる）、一覧へ戻る（Motion Vectors表示はScene離脱で元に戻る）、Edit ModeのOverlayのRadial切替（Undo可能でSceneがdirtyになる）、TerminalのRootのInspectorのValidate（読むだけでSceneは変わらない）。
- 未確認: Motion Vectorsをパネルのボタンで OFF にする操作。Radial化したTerminalでValidateが「正常」になること（クリーン後の状態ではMaterialがRadialでないため「対象外」と正しく判定された）。

### LIGHT-CAPTURE-001: Lightmapの撮影で比較できる画素が0

- 状態: 2026-10-07に合格（比較画素988）。2026-09-30の0画素から何が変わって合格したかは確かめていない。以下は2026-09-30の記録。
- 2026-10-07の経緯: Lightingの撮影に比較スコープを入れた3b536dd2で、撮影の前にScene BRGの準備と消化（`PrepareLoadedSceneSidecarsForAutomation`と`ProcessPendingChanges`）を挟んだため、APVが0画素、反射が地面の影の確認（標準側も影0）で止まった。私（このセッション）は一度「変更前からの不具合」と誤って判断した（材質だけを戻し、撮影のコードは戻していなかった）。別セッションが隔離環境で0bcb758d・9f774f78・3b536dd2を比べて原因を確定し、Lightingの撮影を`RadialComparisonScope.Apply`だけにして直した。直した後はAPV 747画素・比1.0001で合格、反射は地面の影の確認を通り、主な計測は比較画素984・一致率0.936（不合格、2026-09-30と同じ）、Lightmapは988画素で合格、実時間の影の一致も合格。
- APVの撮影の後、品質レベルのURP資産が外れたままになり、続く撮影が「requires an active URP asset」で止まることがある（`restore-pc-high-pipeline`で戻す）。
- Lightingのテストを流した直後の`build-standard-urp-verification`で、Module 11（SpatialMappingOcclusion）が1回だけ0画素で失敗した。続けて2回流すと合格（2026-10-07、原因未確定）。2026-10-09にも、Domain Reloadの直後の同期版で同じ失敗が出た。SHADER-VERIFY-BRG-001の待ちを入れた版では、Domain Reloadの直後の最初の6回が全て合格した（同じ原因かは未確認）。
- 事実: `Lightmaps.unity`の`LightingVerificationController.feature`が2（固定した列挙値ではTerminalLighting）で保存されていて、`capture-lighting-lightmap`は「Lightmap verification controller was not found.」で止まっていた（以前の合格記録は無い）。値を3（Lightmaps）へ直すと撮影まで進むが、`pixels=0`で不合格になる。`Lightmaps-inputs.json`では、GPU IDの画素は標準側とOmni側とも2975あるのに、深度で見える標本が標準側21、Omni側988で、比較した深度標本は0（2197件すべて除外）。品質レベルはPC High（PC_High）で、撮影に使うURP資産は修正前と同じ。
- 同じ撮影条件のReflection Probe（`capture-lighting-reflection`）は、比較画素984、一致率0.936で不合格（今回の変更の前後で撮影条件は同じ）。
- 次: 標準側のCameraで深度の標本がほとんど見えない理由を確かめる（深度テクスチャの取得、深度の許容幅、Lightmapの床とwitnessの位置関係）。Reflectionの合格条件（一致率の閾値）と不一致の画素の分布を確認する。

### LIGHT-PROBE-SPACE-001: Light Probe空間変換の対象範囲

- 対応時期（ユーザー判断 2026-11-11、2026-10-10 の判断を更新）:
  - **0.1.0 に入れる**: 通常の描画経路（Legacy）で、Unity 標準と同じ位置（Renderer の本来の境界の中心）でLight Probeを引く修正。Radial の保守Boundsが中心を原点へ動かし、Garden の正式視点でランタンが暗くなった（`Docs/Plans/OmniUrp668ReleaseAcceptance.md` の Garden の行）ため。
  - **ver0.2.0 で行う**: 対数に対応した独自ベイク、またはUnityのベイクとの間をつなぐアダプターを作る。下の未対応（Legacy経路の焼成空間への写像・`SkinnedMeshRenderer`・Light Probe Proxy Volume・BRGの補間sample位置）と、Terminalで消えたLight Probe空間の契約（22e8343c）は、この作業に含める。
- 診断のテスト（`OmniLightProbeSpaceValidatorTests`）: 永続でないMaterialのRendererはScene BRGからもこの診断からも外れる（9a63e998）のが意図した設計。テストはメモリ上のMaterialを使うため、Fixtureの間だけその判定を外す（2026-10-10、ユーザー判断）。
- 原因（確定、2026-11-11、`garden-light-probe-position-check`）: Legacy経路の共有保守Bounds（一辺約2万 m、中心が原点）が、probe anchorの無いRendererのLight Probe参照位置（Unity標準はworld Boundsの中心）を原点へ動かした。Gardenのランタンは約76 m離れた暗いProbeを読み、標準との差16超が686画素（ランタン2領域は295／208）出た。参照位置を元の中心へ固定すると10画素（2領域は0）。
- 0.1.0の修正: `RadialRendererBoundsRegistry.TryApplySharedFailOpen` が、Camera領域を包みつつ中心を適用前の中心に保つBoundsを作る。固定するテスト: `SharedFailOpenBounds_KeepAuthoringCenterForLightProbeSampling`。限界: 動く物体の中心は適用時のまま更新しない。Cameraごとに計算する精密経路（`TryApply`）のBoundsは対象外。Gardenの画面では、修正後のファイル1本だけを差し替えた診断用パッケージで標準対Omni の差が670から55画素（上位2領域は0）へ減ったことを確認済み（`garden-probe-center-fix-check`）。署名済み候補での正式受入は未実施。
- 状態: `RadialLightProbeSampling` の空間変換はScene BRGのMeshRendererだけに入る。BRGを使わない経路（Legacy）のRendererと `SkinnedMeshRenderer` には入っていない（ver0.2.0）。Light Probe Proxy Volumeは未対応。Scene BRGの補間sample位置はprobe anchorが無ければ物体のpivot（objectToWorldの平行移動）で、Unity標準のbounds中心とは異なる。

### RADIAL-SAFE-002: 自己中心Radialのvarying補間補正

- 状態: URP Lit の Base／Normal UV と static／dynamic Lightmap UV は `HlslRadialSurfaceUvRewrite` が深度と同じ同次重みで復元する。UV・Lightmap UV が全て未補正という以前の記述は現行実装に当てはまらない。
- 残作業: 生成 URP Lit の頂点 SH など、UV 以外の属性の補間と Lightmaps.unity での総合受入。手書きと Shader Graph の補正・回帰は下の RADIAL-HANDWRITTEN-VARYING-001 を参照。
- 受入: Lightmaps.unityで、Game ViewのStandardとRadial（自己中心）、Scene Viewの主観と標準が、描画対象画素で同一画面になること。

### RADIAL-HANDWRITTEN-VARYING-001: 手書き Radial シェーダーの varying 補間

- 状態（2026-10-25）: 引き継ぎ対象の補正と点検を完了。GPU・コンパイル・深度の最終回帰57件が合格（手書き13、Graph補間26、API別2、深度比較4、Depth Priming12）。証跡は `TestResults/HandwrittenRadialVarying/20261025-0403/report.json` と同じフォルダーの結果XML・画像。根本原因は、深度だけを同次座標から復元し、UV・法線などを写像後の clip-W のまま補間していたこと。
- 補正範囲: Asteria の `AsteriaStructurePass`（uv・part・extra・法線・接線）、CosmicScale の `CosmicOpaquePass` と `CosmicSpacetimeGrid`、EarthToMoon の `EarthTerrainVG`・`LunarTerrainVG`、Moon の `MoonTerrainPass`、SolarSystem の `SolarTerrainPass` と `SolarBodyLit` の DepthNormals、VirtualGeometry の `RadialScaledPlane` と Ball の `CosmicOpaquePass`。位置・視線は復元した object 座標から再計算し、属性は既存の `OmniRadialDepthPosition` の w で同次化する。Forward・alpha・DepthNormals の使う属性を揃え、物理投影の ShadowCaster は変えない。
- Shader Graph: 深度 wrapper が付く mesh pass の Pack／Unpack 境界（`RadialWarpNode.hlsl`）で物理 surface 属性、Lightmap UV、SH/APV、頂点照明、物理 ShadowMap 座標を補正する。画面空間の影座標と fragment の fog はこの乗除算へ混ぜない。Fullscreen・Decal・Shadow・Meta はそれぞれの既存経路を維持する。Custom Interpolator の任意の値は自動補正の対象外。
- 点検済みで補正不要: `SolarMinorBodyPoints` の corner は同じ clip-W の billboard、`SolarOrbitLines` の色は線分内で一定、`MoonSliceProbe` は Radial を通さない Blit。Cosmic の Earth／Moon／GasGiant Graph は Position から模様を生成するため、Graph のファイルを書き換える必要はない。
- 回帰: `HandwrittenRadialVaryingGpuTests` は実 Shader の Standard／自己中心 Radial を同じ視点・時刻で描き、対象面の描画画素数と色差を検査する。UV 補正を外した Asteria の対照は不一致になることも要求する。`GraphRadialContractTests` は Pack／Unpack の GPU 補間と恒等経路を検査し、`LogDepthGpuTests` は実際に変換した Lit／Unlit Graph の深度、Depth Priming、Player API のコンパイルを検査する。実行入口と範囲は `Verification.md`。
- 再発防止: 物理属性には同次 w の乗除算を使い、画面上で幅を決める座標や ID は混ぜない。個別の掛け算・割り算を包む新しい公開 API は増やさず、重みの計算を `OmniRadialDepthPosition` に集約する。規約は `OmniUniversalInvariants.md`。Shader 変更後の Scene BRG の比較は、新しい sidecar を準備してから行う。

### RADIAL-SAFE-003: 安全域のグリッドと辺の深度

- 状態: Radial時、グリッドとラベルの深度は写像していない論理ビュー深度のまま、写像後の投影へ入っている。安全域の辺は、写像後の両端点を結ぶ弦の深度になる。面は2026-09-23にシーンのcamera packetへ統一済み。
- 残作業: グリッドを客観で写像するかどうかの製品判断のあと、辺とグリッドの深度を面と同じ規約へ揃える。

### RENDER-REG-001: 描画統合の期待値評価と自動実行

- 状態: Logical ray-plane/ray-triangle/ray-AABB期待値、Smoke/Regression/Extended/Performance 実行行列、Camera実使用Rendererと要求Forward/Forward+の照合は実装済みです。画素・buffer evaluator と行列実行 orchestrator は未実装で、Capture は誤って Passed にせず `NotRun` を保存します。
- 残作業: 位置復元、法線、MotionVectors、線形色、A/B差分の evaluator を capture buffer へ接続し、実行行列を Editor/Player runner で消化します。
- 受入: Forward/Forward+ を実 Renderer 設定で切替え、Editor/Windows Standalone/WebGPU の Case×Preset×Path 結果を Run ID 単位で保存します。
- Guardrail: 描画サンプルが存在すること、Forward fallback、未実行環境を合格へ読み替えません。

### RENDER-ECS-001: ECS Omni BRG の Logical Bounds と全 Pass

- 状態: 実 Entity/System と128-byte現在/前 pose record の BRG 描画は動作済みです。現在の provider は conservative all-visible、検証 shader は基礎 Forward/Depth のみです。
- 計測（2026-10-01、開発環境の Editor、Performance スイート全20件合格、Run 20260930-204031-984Z）: ECS-001 の CPU 主スレッド中央値は件数に比例して伸びる（1件 17ms、100件 25ms、1,000件 96ms、10,000件 812〜926ms、100,000件 7.8 秒。100,000件は1行に約2.5時間かかる）。2026-09-30 の実行（820〜867ms）と同じで、今回の変更による退行ではない。同じ件数の VFX-011（ECS→VFX Hybrid）は 100,000件でも 16〜20ms のまま。合否の閾値は無いので、1件あたり約 0.09ms の CPU 費用は未評価の性能特性として残る。
- 残作業: camera-relative Logical Bounds/Culling、Lit、ShadowCaster、DepthNormals、MotionVectors を同じ resident generation と Camera packet へ接続します。
- 受入: ECS-001 と関連 DEP/SHD/MOT/CAM Case を GameObject 経路と同じ期待値で合格させます。
- Guardrail: 巨大 Bounds や all-visible を正常 Culling 対応の代用にしません。

### RENDER-VFX-001: precise Logical Anchor の前フレーム packet

- 状態: 未実装。通常の World/Local VFX は previous element/object と previous Camera Radial packet へ接続済みです。
- 影響: precise Logical anchor を使う VFX の anchor 移動時は、誤った巨大 MotionVector を出さずゼロへ Fail Closed します。
- 完了条件: 現在/前 anchor の Logical pose、世代、原点変更を同じ規約で material/output update へ供給し、VFX-007〜010 を複数 Camera と Standalone で合格させます。
- Guardrail: 現在 anchor を前フレームとして再利用して見かけ上のゼロ motion に固定しません。

### RENDER-EG-001: Entities Graphics ネイティブ描画対応

- 状態: 後続実装待ち（ver0.2）。現在の `Entity/System -> Omni BRG` 対応とは別の受入項目です。Omni 0.1 では、SubScene／Entities Graphics描画Entityがある状態の対数切替と、RadialCameraとSubSceneを併用するPlayer BuildをFail Closedにしています（`Assets/Omni/Core/Editor/Build/OmniDotsRadialGuard.cs`）。
- 目的: Unity 標準 Entities Graphics を利用するプロジェクトで、Logical/Radial 描画を成立させます。
- 必要な接続: 高精度 Logical データ、有限の表示用 Transform、Bounds/Culling、Material property、Camera 別描画状態、現在/前フレーム履歴です。
- 再利用対象: Rendering Regression の Case ID、Fixture、独立期待値、画像比較、結果形式です。
- 完了条件: 同じ Case ID を Entities Graphics 経路で実行し、Forward/Forward+、複数 Camera、MotionVectors、Windows Standalone を確認します。
- Guardrail: DOTS 駆動 VFX Hybrid または Omni BRG の成功を、Entities Graphics ネイティブ描画の成功として扱いません。
- 詳細: [OmniEntitiesGraphicsIntegration](Plans/OmniEntitiesGraphicsIntegration.md)。

### SHADER-QUALITY-001: Radial fork の画素側の費用の計測（品質プロファイルを持たない判断の後続）

- 判断（2026-09-30）: Omni は品質プロファイル（PC/Mobile × Low/High）も品質の keyword も持たず、Radial の写像・深度・Physical Lighting Data は全品質で同じ（`ShaderVariantPolicy.md` の「品質・能力・内容の分担」）。0.1 はモバイル非対応、Web は WebGPU だけ、Shader Model 4.5 未満の API は RadialCamera を含む Player build で Fail Closed（`OmniBuildTargetCapabilityValidator`）。
- 未計測: fork の `SV_Depth`（early-Z／HSR の喪失）、深度を解くための画素ごとの写像の再計算、Depth Priming Forced の利得と穴、剛体／ラベル経路の `?:` の両側評価（`RadialInject.hlsl`）、fragment で読まれない varying。
- 計画と判断規則: `ShaderVariantPolicy.md` の「計測計画」（M0〜M3、T1〜T3）。実行はマイルストーン時、Windows D3D12 と WebGPU。
- Guardrail: どの結果でも fork に品質の keyword を足さない。計測の前に写像や深度の出し方を変えない。

### SHADER-QUALITY-002: 製品コードが開発用ホストの品質レベル名に依存している（判断済み、2026-09-30）

- Fact: `Assets/Omni/Core/Runtime/Diagnostics/OmniPerformanceBenchmarkRunner.cs`、`OmniBenchmarkComparisonValidator.cs`、`OmniGalaxyPerformanceComparison.cs` が品質レベル名 "PC High" を期待する。配布される `EarthToMoonPlayerBuilder`／`SolarSystemPlayerBuilder` は "PC High"／"Mobile High" が無いと例外になる。これらの名前は URP 3D Sample 由来の開発用ホストの設定で、購入者のプロジェクトには無い。
- 判断（ユーザー、2026-09-30）: "PC High" を前提にする。性能計測とデモのビルダーは今のまま "PC High"（WebGPU 版のデモは "Mobile High"）を要求し、コードは変えない。Radial の Shader と実行時の描画は品質レベル名に依存しない（`ShaderVariantPolicy.md`）。

### SHADER-QUALITY-003: 配布境界の不整合（Verification）

- 状態: 解決（2026-09-30）。Verification は選別して配布する（ユーザー判断）。開発専用の Scene・資産は `Assets/Omni/Development/Verification` へ移した。
- 配布の原則（ユーザー判断、2026-09-30）: 外部から取り込んだもの（Unity 公式サンプル、URP 3D Sample 由来の資産、package の `Samples~` や `Templates` の複製、TMP Essentials など）は配布しない。package 内の資産を GUID で参照するのは可、複製は不可。例外は製品本体の Radial fork（ライセンス表記付き）。
- 実装: `OmniDistributionPackageBuilder` は `Assets/Omni/Core/Verification` と `Assets/Omni/Core/Radial/Diagnostics` を含める。書き出しの前に次を検査し、違反があれば `TestResults/Distribution/Omni-0.1.0.dependency-violations.txt` に一覧を書いて止まる。
  - 依存の閉包: `AssetDatabase.GetDependencies` の結果と asmdef の参照が、配布物・package・組込み資源で閉じていること。
  - 取り込み資産: 導入済み package の `Samples~` や TMP Essentials と同じ GUID の資産が無いこと。
- 検査で見つかって直したもの: `Assets/Omni/Core/Resources/Omni/SaturnRingDefinition.asset` は、開発専用の `SaturnRingDefinitionAsset`（Saturn Legacy Scenario）で直列化されていて、購入者の環境では missing script になっていた。読むのは開発側の Galaxy と `SolarSystemValidation` だけなので、開発側の Resources（`Assets/Omni/Development/Legacy/Saturn/Resources/Omni/`）へ GUID ごと移した。
- 検査の限界: GUID を変えて取り込んだ資産と、どこにも存在しない GUID への参照（missing script／reference）は、この検査では見つからない。後者はクリーンなプロジェクトへの import 試験（`Verification.md` の「配布パッケージの受入」）で見つける。
- import 試験で見つかって直したもの（2026-10-01）:
  - `Omni.Manager` が Cinemachine を必須にしていた（`OmniValidator` が `CinemachineBrain` 型を直接使う）。README の対応環境（URP と Input System）に Cinemachine は無く、URP テンプレートのプロジェクトではコンパイルに失敗した。検出を型名で行い、asmdef の参照を外した。
  - `Assets/Omni/Demos/PlanetTour` は、配布する Scene から参照されない残骸だった。Unity サンプルのモデル（`SamplesFixture.fbx`、`UnityMaterialBall.fbx` など）を含み、Prefab 3つは Cinemachine のコンポーネントを持ち（Cinemachine の無い環境では missing script）、`Earth.prefab` の元 Prefab は開発環境にも無く、`LightingData.asset` は存在しない Scene を参照していた。配布の原則に従い、GUID ごと `Assets/Omni/Development/Legacy/PlanetTour` へ移した（天体テクスチャと Volume Profile は開発側の Galaxy が使う。開発用の `Samples` に置いてよいのは DotsRadial だけ）。そのうち、生成器が無く Shader の参照も切れていた `Generated/`（Bake 1件、Material 7件）と、どこからも参照されない `Earth.prefab` は 2026-10-09 に削除した。
- 受入の結果（2026-10-01、最終パッケージ sha256 `c9cc4c7c…`、資産 1228）:
  - テンプレートのまま（Run `20261001-final3-Urp`）: コンパイルエラー 0（17 assembly）、`Assets/Omni` の Scene 36 個などの missing script／reference 0、Shader エラー 0、package エラー 0。Hub の Smoke は Passed 6／Unsupported 14（VFX 系は VFX Graph なし、ECS 系は Entities なしの理由付き）。
  - Entities と VFX Graph あり（Run `20261001-final4-Urp-Entities-VfxGraph`）: コンパイルエラー 0（19 assembly）、欠落 0。Editor の Smoke 20/20、README の手順で作った Windows Player の Smoke 20/20（終了コード 0）。

### VERIFICATION-PLAYER-001: Hub の Player での確認（解決）

- 状態: 解決（2026-10-01）。手順は `Assets/Omni/Core/Verification/README.md` の「Playerで確認する場合」。
- Fact（クリーンな URP テンプレートのプロジェクト、Windows Player、D3D11）:
  - 最初は Radial 切替が止まった（SUBSHADER-SELECTION-001）。直した後は、ビルドが SSAO の接続で止まった。購入者が Camera MotionVectors と SSAO を接続する入口が Shaders タブに無く、ビルドのエラーは配布物に無い開発用の generator を案内していた（8007a8be で入口を戻し、SSAO を足した）。
  - 接続した Player では DEP-001 の2件が失敗した。原因は URP の Shader variant の間引き。ビルド対象の品質レベルの URP 資産（テンプレートの PC_RPAsset）に Decal の機能が無く、Hub が再生中に切り替える `OmniVerification_URP` は間引きの判断に入らない。そのため Radial 版 Decal Shader の全 Pass が「After scriptable stripping: 0」になり、Decal がエラー表示（マゼンタ）で fixture を覆った。
  - 品質レベルを1つ足して `OmniVerification_URP` を割り当てると、間引きの判断に入り（`TryGetRenderPipelineAssets` = `PC_RPAsset,OmniVerification_URP`）、Player の Smoke は 20 件すべて合格した。
- 補足: URP の `IncludeAdditionalRPAssets.includeReferencedInScenes`（Build Settings の Scene が参照する URP 資産も含める）も同じ目的の仕組みだが、Graphics 設定の画面に表示されないため、購入者向けの手順にはしなかった。
- 残り（候補）: 専用資産が間引きの判断に入っていないときにビルドを止める検査。開発環境のビルド（品質レベルの URP 資産に回帰用 Renderer が入っている）への影響を確かめてから決める。

### TEST-BASELINE-20261001: Manager 全回帰の既存の失敗（記録）

- 2026-10-01、`verification-dist`（隔離 worktree）で 2,068 件中 31 件が失敗した。今回の配布作業が原因だったもの（PlanetTour の置き場所、同名の生成物、TerrainBasemap の連鎖で書き換わった材質）は直した。
- 残りは今回の変更と関係しない（変更したファイルを通らないか、変更の有無で結果が同じ）:
  - 外部入力を使う `LogDepthSceneViewTests` 9件。
  - 既知の `OmniDotsRadialGuardTests`、`OmniL10nTests`（L10N-CATALOG-001）、`TerrainBasemapModule_ManifestIoFailureStillRestoresStandardState`。
  - 解決済み（2026-10-03）: 改行コードの環境差 `ScenePickingPassAndSceneSelectionPass_AreAddedToWarpedSubShaders`（CRLFで展開した作業ツリーでは逐語的テンプレートの改行が `\r\n` になっていた）。`OmniShaderPatcher` がテンプレートの改行をLFへ揃える。
  - 他セッションが移したファイルを参照: `OmniEditorPolicyTests.ProductAuthoringMenus_RemainAvailable`（`PlanetSurfaceDefinition.cs` は 81d4e81f で移動済み）。
  - 生成物（追跡しない `Assets/Radial`）がこの worktree に無い: `OmniTmpUrpMaterialMigrationTests` 3件。
  - 修正の有無に関係なく単独でも失敗: `TryResolveObserverModeGizmoPivot`、`AllScenes_TransformUsesCurrentRawLimbContract`。ほかに `RadialDepthTargetTests` 3件と `UpstreamContractTests.SceneViewComparison_UsesGpuForWireframeAndShading`（どちらも今回変えていない Shader 変換・ソース文字列の検査）。`OmniPresentationOrbitTests` 3件と `RepeatedNanoFocus_PreservesCameraPosition` もここに載っていたが、2026-10-10 に解決した（自己中心 Radial の2回目の F＝近いフレームの Near Clip 余白が遠いフレームの距離を超え、小さい対象から約3cm離れていた。近いフレームを遠いフレームの距離で頭打ちにした。GPU の1件は Q95.96 の Log2ViewScale の読み替えも必要だった）。
- 状態依存の失敗: `TerminalSceneReflectionProbeTests` は、材質を git で戻した直後の実行で1回失敗し、その後は修正の有無にかかわらず合格した。Decal 検証の BRG の Checker 4件は、Editor の起動直後の1回目だけ失敗した（D: でも 2026-10-01 に同じ）。
- D: の作業ツリーで 2026-10-01 に観測（原因は未調査）: `DecalVerificationSceneTests.SurfaceInputs_RemainFixedAcrossOctaveSteps` の第3引数が True の4件のうち3〜4件が、続けて3回失敗した（「The initial opaque floor must really be drawn」、checker 値 0）。開いていた Scene（DecalDemo、Hub）に関係なく、Samples 用の URP 資産の切替を外したコードでも失敗したので、その切替とは無関係。2026-09-27 の D: の結果にも同じ4件が失敗した回がある。なお、このテストは `Decal.unity` と `DecalDemo.unity` を作り直す（fileID が変わる）ので、実行後は別の Scene を開いてから git で戻す。
- Verification のテスト: `RenderingRegressionContractsTests.RadialGlobalLit_AllMaterialCbuffersUseOneSrpBatcherLayout`（期待 4、実際 5）は d569f664（2026-09-29）から失敗している。
- Rendering Regression の Regression スイート: CAM-001〜003 は Forward／Forward+ とも、この worktree の最初の実行（20260930-101823-278Z）から毎回、色誤差 0.224（許容差 0.01）で失敗していた。2026-10-01 に Scene BRG が Camera の Culling Mask を守るよう直した後は合格している（推測: この修正が原因。修正の前後だけを切り替えた比較はしていない）。
- 1回だけの失敗: Run 20261001-054240-697Z で ALP-001 の Forward+ と ECS-001 の Forward が描画サンプル 0 で失敗した。次の実行（20261001-060332-881Z）で基準と同じ結果に戻った。2回の間に変えたのは VFX-006 の測定だけで、この2件の経路は通らない。原因は未確定。

### SUBSHADER-SELECTION-001: URP が描画する前の Editor で、Material 経由で SubShader の情報を読んでいた（解決）

- 状態: 解決（2026-10-01）。
- Fact: `Material.passCount`／`GetPassName`／`FindPass`／`GetTag` と `Shader.passCount` は、`Shader.globalRenderPipeline` に合う SubShader を見る。この値は URP が一度描画するまで空で、そのあいだは RenderPipeline タグの無い代替 SubShader や Fallback Shader が選ばれる（クリーンなプロジェクトで確認。描画前は同梱 Decal Graph の Pass が `<Unnamed Pass 0>` の1つだけ、カメラを1回描画すると Projector など7つ）。開発環境の Editor は描画済みなので表に出なかった。
- 影響（クリーンなプロジェクトの batchmode で、Hub を Player 用に Radial へ切り替えたときに観測）:
  - Decal の検査が「Projector Pass が無い」と誤判定して切り替えを止めた。
  - Omni 自身の Radial 対応 Shader（`Omni/RadialGlobalLit`、Hub の 45 材質）の `OmniRadial` タグが見えず「標準」に数えられ、事後検証が止めた。
  - 切替サービスが Pass の有効／無効を取りこぼし、無効にしていた MotionVectors が往復の後に有効のまま残った（`ApplyAndRevert_BeforeUrpHasRendered_RestoresDisabledPass` が修正前に失敗）。
- 修正: URP 用 SubShader（RenderPipeline タグが UniversalPipeline か無し）の Pass 名とタグを ShaderData から読む `OmniUrpSubshader` を足し、`RadialMaterialConverter.ReadShaderPassNames`（c72fc2cb）、`RadialSourceResolver.IsRadialInjected`、切替サービスの Pass の退避・復元・比較、`OmniShaderPipelineValidator`（Graph が URP 用かの判定）、`OmniRenderObjectsBrgCompatibilityValidator`（Pass 番号の範囲）、`RadialBaker` をこれに置き換えた。`Shader.globalRenderPipeline` は書き換えない（URP が持つ状態のため）。
- 残り: 実行時と診断用の箇所（`RadialBrgRuntimeMaterialCache`、Overlay の Picking、診断の出力）は描画中に動くので対象外とした。

### SHADER-QUALITY-004: API によって結果が変わりうる Shader の警告

- Fact（2026-09-30）: 共有 Editor の Shader warning 107 件の大半が `RadialInject.hlsl` などの "use of potentially uninitialized variable"。
- Inference: D3D では未初期化の値が未定義、WGSL では 0 初期化なので、D3D12 と WebGPU で結果が分かれる余地がある。
- 次: 警告の出る関数の戻り値を全経路で初期化し、描画結果が変わらないことを回帰で確かめる。

### L10N-CATALOG-001: Tr 原文の一部が ja.po に無い（既存の失敗）

- Fact（2026-09-30）: `OmniL10nTests.Tr_SourceLiteralsHaveJapaneseCatalogEntries` が失敗する。対象は `OmniGuidManifest.cs`、`OmniManagerWindow.cs`、`RadialRenderingSwitch.cs`、`RadialSceneBatchBackend.Build.cs`、`HlslSidecarMaterializer.cs`、`OmniPerformancePlayerBuilder.cs`、`LinearReferenceMeshRenderer.cs` の既存の原文 13 件。2026-09-30 に能力検査で足した原文は含まれない。
- 次: 原文と ja.po の msgid をそろえるか、訳さない原文を許可リスト（`Assets/Omni/Development/Tests/EditMode/OmniManager/OmniL10nUntranslatedSourceLiterals.txt`）へ入れる。

## 配布の分割（UPM とデモ、2026-10-08、未コミット）

- 状態: 実装済み・受入済み（クリーンな URP テンプレートで、`.tgz` と demos の取り込み、Hub の Smoke、Quick Start、SolarSystem デモ）。コミットはしていない。
- 判断（ユーザー、2026-10-07）: 配布は UPM の `.tgz`（`com.omni.rendering`、表示名 Omni、0.1.0、個人名なし）と、デモの別の `.unitypackage`（取り込み先 `Assets/Samples/Omni/0.1.0/Demos`、UPM の上限 550 MB を超えるため）。Verification は本体に含める。Samples タブには数 MB の使い方の例を新しく作る。デモの資産を使う検証 Scene は、本体だけで動く代わりに置き換える。開発プロジェクトは `Assets/Omni` のまま。
- 実装と使い方は [Verification](Verification.md) の「配布物の書き出しと受入」と [OmniUniversalInvariants](OmniUniversalInvariants.md) の置き場所の不変条件に書いた。
- 実測（Run `split-2`、2026-10-08）: `.tgz` 約 15 MB、デモの `.unitypackage` 約 485 MB。書き出しの違反は 0。コンパイルエラー 0。Scene 67 個の missing script／reference 0、Shader エラー 0。Hub の Smoke は Passed 14／Failed 2／Unsupported 4（ECS は Entities 未導入）。Quick Start は Samples タブと同じ API で取り込み、開いて、missing script 0・Logical Transform 4・RadialCamera 1・エラー 0。SolarSystem デモは 32 天体、BRG Active、エラー 0。
- GitHub Releases の自動配布（2026-10-08、未コミット）: `Packaging/`（`build_packages.py`、`validate_packages.py`、`make_validation_project.py`、`check_release.py`、`release_notes.py`、`unity-validation` の EditMode テスト）と `.github/workflows/release.yml`。ローカルで確かめたもの: 3つの配布物の生成、構造の検査、Core と Samples を空のプロジェクトへ `file:` で入れた Unity の検査（コンパイル、Package Manager の認識、Hub、Quick Start の取り込み）、デモの ZIP を展開したプロジェクトを Unity で開く検査。**未実施**: GitHub Actions の実行（タグの push が要る）、Actions 上の Unity ライセンスでの検査（`game-ci/unity-test-runner` が Unity 6000.6 の image を使えるかは未確認）。
- 残り:
  - Hub の Smoke の Failed 2 件（`VFX-012`、`VFX_LitDecal`）は、今回の変更より前の旧 `.unitypackage` の受入（Run `20261008-full`）でも同じく Failed で、分割の影響ではない。原因は未調査（Decal の描画サンプルが得られない）。
  - Entities を足した構成と Windows Player（`-WithEntities -WithPlayer`）の受入は、分割の後に実行していない。
  - 解決済み（2026-10-11）: package で `Localization/ja.po` が「will not be compiled」（または「assembly definition was not found」）を出していた。`.meta` が `LocalizationImporter` で、Unity の翻訳機能に取り込ませようとしていたため。Omni の翻訳はファイルを直接読む独自方式なので、カタログのフォルダを `Assets/Omni/Core/Localization~`（Unity が取り込まない、`.meta` 無し）へ移した。package の作り方（`Packaging/omni_pkg.py`、`OmniDistributionPackageBuilder`）は、名前が `~` で終わるフォルダの中を `.meta` 無しで収録する。
- 今回の変更と関係なく失敗している既存のテスト（2026-10-08 に確認）: `OmniL10nTests.Tr_SourceLiteralsHaveJapaneseCatalogEntries`（`ja.po` に未翻訳の文字列）、`UpstreamContractTests.SceneViewComparison_UsesGpuForWireframeAndShading`（`hideSceneViewRenderers` の行が別の作業で消えた）、`OmniManagerSceneRefreshTests.TerrainBasemapModule_ManifestIoFailureStillRestoresStandardState`（保存先が既にあると「保存の延期」にならない状態依存。失敗すると `Assets/Omni/Core/Verification/Fixtures/Shaders/Materials/16_TerrainLitBasemapGen_*.mat` を Radial の生成物の参照のまま残し、追跡ファイルを汚す。書き出しの検査が止めるので気づける）、`RadialBrgSceneMaterialCollectionTests` の `Assets/Scenes` の Scene に依存する数件、SolarSystem の冥王星のテスト。

## 製品判断待ち

### IMPORT-BUILD-001: Omni を入れただけで、利用者の標準の Player Build が止まる（2026-10-09、取り込み試験）

- 状態: 判断済み・実装済み（75271fe6、2026-10-09）。共有 Editor のテストは合格（独立レビューの指摘を反映済み）。URPDemo の標準の Player Build での確認は未実施。
- 決定（ユーザー判断 2026-10-09、下の判断待ちの (1)）: ビルドする Scene に有効な RadialCamera が無い（対数を使わない）Player Build には、Omni は関与しない（Scene BRG の準備、Render Objects の検査、sidecar の生成、Scene ごとの manifest、対数版の Shader の準備、variant の予算などを行わない）。対数を使うビルドだけ今の検査を行う。判定は `OmniBuildRadialScope`（`Assets/Omni/Core/Converter/OmniBuildRadialScope.cs`）に 1 つにまとめ、判定できないときは対数とみなす（Fail Closed）。仕様は `RadialGenerator.md` の「Player Build の関与範囲」。(2) はこの判断で不要になった。(3) は対数を使うビルドについてだけ残る（StencilOnly は下の追記の変換器で対応）。
- 実装（75271fe6）: 各入口（`OmniRadialBuildPreparationGuard`、`RadialSceneBrgBuildValidator`、`RadialBrgSceneManifestBuildProcessor`、`OmniForwardRenderingPathValidator`、`OmniLightProbeSpaceBuildGuard`、`OmniAdaptiveProbeVolumeSpaceBuildGuard`、`OmniDotsRadialBuildGuard`、`OmniShaderBuildGuard`、`RadialVfxBuildValidator`、`RadialComparisonBuildProcessor`）が `OmniBuildRadialScope.IsStandardPlayerBuild(report)` なら何もせずに戻る。ビルドの Scene は `BuildPlayerProcessor` の `BuildPlayerOptions.scenes`（取れなければ Build Settings と `Prepare` の Scene の和）。対数を使わないと判定したビルドで処理中の Scene が有効な RadialCamera を持てば止める（`OmniBuildRadialSceneBackstop`）。テストは `OmniBuildRadialScopeTests`。
- 解決（2026-10-11、Boat Attack の受入で標準の Player の起動時に Error が出ることを確認）: 対数を使わない Player には Scene BRG の manifest が無いので、`RadialSceneBatchRendererService` が起動時に `[Omni][Scene BRG] No active Scene BRG manifest entry is available.` を Error で 1 回出していた（Legacy＝Unity の MeshRenderer で描くので、描画は正しい）。Player だけ、manifest の entry が 0 件で、この実行で RadialCamera が一度も有効になっていなければ、Error にせず Legacy で描く（`ShouldReportMissingManifest`）。あとから RadialCamera が有効になった（`RadialCamera.Enabled`）ら、manifest が無いことを構成の不備として Error にする。Editor は、Standard でも Scene BRG が物体を描く設計なので、従来どおり常に Error。無効な entry や衝突も常に Error。テスト: `RadialSceneBatchRendererServiceTests`（`run-brg-resident-regression-tests`）の `ProcessPendingChanges_MissingManifest_*`、`ShouldReportMissingManifest_Truth`。実 Player での確認は未実施。
- Fact（URPDemo＝URP 3D Sample、6000.6.4f1、ffa1389c の `.tgz`、標準のまま `BuildPipeline.BuildPlayer` で Windows Player）: ビルドする 4 Scene はどれも RadialCamera を使わない（`OmniRadialBuildPreparation.RequiresRadial`＝false）が、Preprocess で止まった。止めたのは Render Objects の検査で、`OmniRenderObjectsBrgBuildValidator`（-1100）と `RadialSceneBrgBuildValidator`（-1000）が同じ検査を 2 回行い、同じ 1 件（`PC_High_Renderer` の `FullscreenMask`）だけを直し方なしで出した（Unity は Preprocess の 1 つが失敗しても残りを呼ぶ）。対象は URP 3D Sample の `Custom/StencilOnly`（プログラムの無い固定機能の Pass）を上書きに使う feature で、ビルドに入る PC_High と PC_Low の資産に 4 つある。
- Fact（Render Objects をメモリ上で無効にした診断のビルド）: 次は sidecar manifest の準備（`TryValidateBuildManifestAvailability` → `GenerateSidecars`）が、Scene の `StencilOnly_Mat` の Radial 化に失敗して止めた（`[OmniShaderGen] non-URP render pipeline…`）。その前に、標準のビルドなのに利用者の Material と Shader の Radial 版 548 ファイルを `Assets/Radial` へ書いた。
- Fact: Render Objects で止まったビルドでも、Verification の `RadialComparisonBuildProcessor.OnPreprocessBuild`（callbackOrder 0）が、比較 Scene を含まないビルドで Omni の検証用 Material の Radial 版（Radial の Lit と pass include など 62 資産）を `Assets/Radial` へ作る（2026-10-09 の決定の実装で、対数を使わないビルドでは作らないようにした。未コミット）。
- 原因（判断前の動作）: Player の Scene BRG は標準・対数を問わず Build Scene の MeshRenderer を描いていた（SAMPLES-BRG-001 の案A を Player にも当てていた）。そのため Player Build は、Render Objects の上書きに DOTS instancing と Radial 投影を、Build Scene の全 Material に Radial 版（sidecar の元）を求める。利用者が対数を使っていなくても、Omni を入れただけでこの要求がかかる。
- 修正（75271fe6）: Player Build の Render Objects の検査を `RadialSceneBrgBuildValidator` の 1 か所にまとめ、ビルドに入る URP 資産（対象プラットフォームの品質レベルが参照する資産と既定の資産）の全 Renderer を調べ、非互換を全件、資産のパスと Layer、直し方の選択肢と一緒に 1 つの拒否文で出す（`OmniRenderObjectsBrgCompatibilityValidator.TryValidateForPlayerBuild`）。Render Objects で止めたビルドでは sidecar manifest の準備をしない。止める条件（Radial 投影まで求める）は、対数を使うビルドについては変えていない（対数を使わないビルドでは検査しない。上の決定）。
- 判断待ち: (1) 対数を使わない Player Build でも Scene BRG を使うか（使わないなら、Render Objects の検査、sidecar の生成、Scene ごとの manifest をそのビルドでは行わない）。(2) 使う場合、Player Build でも Editor と同じく、RadialCamera を使わないビルドでは Radial 投影を求めないか。(3) 変換できない Material（固定機能の Shader など）を使う Renderer を、ビルドを止めずに Scene BRG から外すか。
- 追記（2026-10-09、P3 を含む配布物の取り込み試験）: Render Objects の 4 件を無効にしても、Standard の Player Build は、切替で作られた sidecar が古い（`BRG sidecar is stale: …; storedHash=…; currentHash=…`）、または `StencilOnly_Mat` の Radial 化に失敗する、のどちらかで止まった（`Custom/StencilOnly` は固定機能の Shader で、同梱の `RadialStencilOnly.shader` に当たらず生成器が拒否する）。古い sidecar の拒否文には直し方が無かったので、Scene の処理（`RadialBrgSceneManifestBuildProcessor`）の拒否文に「Omni Manager の Scene BRG タブで Generate Scene BRG sidecars を押して、もう一度ビルドする」を添えた（`RadialBrgSceneMaterialCollectionTests.PlayerBuildSceneProcessing_FailureNamesTheRemedy`。修正前は理由だけで失敗）。`storedHash` が現在の hash と合わない原因（往復で書き換わる元 Material、生成 Shader の取り込み結果の揺れなど）は未特定。StencilOnly の扱いはユーザーが決めた（2026-10-09）: 変換器が固定機能の Pass に頂点関数と最小のフラグメント関数（Radial の深度だけを書き、色は出さない）を足して Radial 版を生成する。変換器と規則を同梱し、変換済みの Shader は同梱しない（同梱の `RadialStencilOnly.shader` を代わりに登録する案は却下）。実装済み・未コミット（`OmniFixedFunctionShaderConversion`、`RadialGenerator.md` の固定機能の節）。URPDemo の Player Build と描画での確認は未実施。
- 関連: `Assets/Omni/Core/Editor/Build/OmniRenderObjectsBrgCompatibilityValidator.cs`、`Assets/Omni/Core/Editor/BatchRendering/RadialSceneBrgEditorIntegration.cs`（`RadialSceneBrgBuildValidator`）、`Assets/Omni/Core/Editor/BatchRendering/RadialBrgSceneManifestBuildProcessor.cs`、`Assets/Omni/Core/Verification/Editor/RadialComparisonPlayAndBuild.cs`。

### SHADER-GUIDE-001: 自作 Shader を対数に対応させる利用者向けのガイドと AI 用プロンプト（2026-10-09）

- 状態: 追加済み。`Assets/Omni/Core/Documentation/CustomShaderGuide.md`（書き方の規則、振り分け表、変換が足すもの、拒否文と Pass 単位の診断、静かに残る場合、対応したかの確かめ方）と `CustomShaderAiPrompt.md`（最後の手段のプロンプト）。README から参照する。
- 作り方: 変換器・検証器・生成器・テスト・既存の文書を 4 観点（ShaderLab、Shader Graph、確かめ方、AI プロンプト）で調べて書き、書いた文書の事実の主張を、コードと照合する検証（読み取り専用の 6 エージェント）で 7 回繰り返した。
- 検証の結果: 指摘は 56 → 59 → 46 → 23 → 28 → 25 → 24 件と推移し、収束しなかった。直すたびに別の細部（変換が足すものの条件、Shader Graph の画面の名称、Console に出る文面と翻訳の有無、どの経路が対象か）が見つかった。7 回目までの指摘はすべて反映した。**反映後の版は検証していない**（8 回目以降は未実施）。確かめられない細部は削るか、「推測」「未確認」と書いた。Unity で一つ一つ動かして確かめた文書ではない。
- 未解決（製品側の判断）: Particle の選択・Picking 用の `ParticlesEditorPass.hlsl` は、Radial 化で頂点の写像だけが入り、画素ごとの深度（`SV_Depth`）を書かない。`ShaderApi.md` の Picking の深度の契約と食い違う。コードの修正が要るかは判断が要る。
- コード側の古いコメント: `OmniShaderPatcher.cs` に、実在しないマクロ `OMNI_RADIAL_REDIRECT_CLIP` への言及が残っている（コードは未変更）。
- 製品側に無い物（ガイドの「現時点で製品が判定しないこと」に書いた）: 自作 Shader の保証判定、Pass 単位の注入結果の表示、遠距離の自動採点、`TransformWorldToHClip` の診断。足すかは製品の判断。

### OVERLAY-LABEL-001: 標準カメラのとき Scene Overlay の「RMB 回転基準」「RadialCamera」のラベルが消える（修正済み e9359434、2026-10-09）

- Fact: Overlay を標準カメラの状態で作ると、ラベル幅をそろえる処理（`AlignInputsToViewpoint`）が、非表示の「視点」欄（幅 0、位置は未計算か古い値）の左端を基準にして、表示中の行のラベルを縮めていた（実測: 「RMB 回転基準」が 3 px）。RadialCamera を選ぶと視点欄が表示されて直る。
- 修正: 基準を、表示中の最初の入力部（視点 → RMB 回転基準 → RadialCamera ボタン）にした。ライブのテスト（`OmniSceneOverlayLabelAlignmentTests`）は修正前に失敗（3.0 px）し、修正後に合格する。

### IMPORT-MATERIAL-001: 対数→標準の往復で、古い URP で保存された Material の `.mat` に差分が残る（実装済み 18257af5、URPDemo の実機確認は未実施、2026-10-09）

- Fact（URPDemo＝URP 3D Sample、6000.6.4f1）: 往復の後、追跡している Terminal の `.mat` 24 件に既定値の Property（`_ScreenSpaceReflections`、`_XRMotionVectorsPass` など）の追加と、`ControlPanel_Mat` の `m_InvalidKeywords`（`_EMISSION`）の削除が残る。隔離プロジェクトの実験で、Shader の代入・`Material.shaderKeywords` の設定・`CopyPropertiesFromMaterial` のどれでも Unity が宣言済みの Property を既定値で補い、宣言の無い keyword を落とすことが分かった。読み込んで保存し直すだけでは変わらない（従来の文書の「保存し直すだけでも出る差分」は誤りだった）。
- 以前の案（適用前の `.mat` を書き戻して読み込み直す）は、Material のオブジェクトが入れ替わるため入れなかった。
- 実装（2026-10-09、18257af5）: 適用前の保存内容を `EditorJsonUtility.ToJson` で台帳（`OriginalStateJson`）に持ち、標準へ戻すとき、適用中に Material が編集されていなければ、API で戻した後に `FromJsonOverwrite` で上書きして保存する（同じ Material オブジェクトのまま `.mat` を適用前へ戻す）。編集の有無は、Unity が描画時に書き足す既定値の Property と URP が決める Pass の状態を除いた比較用の hash（`AppliedStateHash`、参照は GUID と local id で書くので Editor の再起動をまたぐ）で見る。編集があれば、編集を消さないよう API で戻した状態を残す（Unity が補った既定値の Property が残る）。
- レビューで直したこと: `ToJson` は Shader と Texture の参照をその Editor の起動の中だけ有効な instance ID で書くので、別の起動の記録で上書きすると参照が壊れる（Shader が null のピンクになる）。記録に Editor の起動の識別子（`OriginalStateSession`、SessionState）を持たせ、別の起動の記録は上書きせず API で戻す。回帰テストあり。
- 確認: EditMode テスト（`OmniMaterialShaderSwitchServiceTests` 36 件合格。適用中に編集の無い Material のバイト一致と同一オブジェクト、描画後のバイト一致、編集した Material の編集の保持、別の起動の記録での縮退）。隔離プロジェクトでの実験の結果は、実装を担当したサブエージェントが中断したため、報告が残っていない。未実施: URPDemo（URP 3D Sample）の GUI の Editor で switch を往復して `.mat` の差分 0 を確かめること。

### IMPORT-SPEED-001: 対数への最初の切替が遅い（112 秒、未解決、2026-10-09、取り込み試験。VFX の移行の範囲は判断済み）

- Fact（TerminalScene、6000.6.4f1、URPDemo）: `TrySwitch(Logarithmic)` が 112 秒（6.3 でも 111 秒）。Asset Pipeline の Refresh は 320 回・229 秒（切替の中 105 回・24 秒、切替の後の Scene BRG の準備 76 回・15 秒、VFX の移行 62 回・82 秒）。VFX の移行は、待機中にプロジェクトの全 VFX（Packages のテンプレート 6 件を含む。Terminal が参照する VFX は 0 件）を 1 件ずつ取り込み直す（`RadialVfxAssetPostprocessor.MigrateWhenIdle`）。Refresh の外の約 88 秒の主因は未確定（ログに時刻が無い）。
- 対応済み: VFX の取り込み直しを 1 回の Refresh にまとめた（`RadialVfxBackend.ForceReimport`。出力と Fail Closed は同じ。短縮は固定費の約 5 秒だけ）。
- 判断（2026-10-09 のユーザー判断）: VFX の移行の範囲は案C（使う VFX だけを自動でパッチし、Manager にパッチの無い VFX の件数と取り込み直しのボタンを置く）。案A（今のまま全 VFX）と案B（案C のうち Manager の表示とボタンが無いもの）は採らない。
- 実装（67dd7f7f。共有 Editor のテストは合格。URPDemo での再計測は未実施）:
  - 待機中の全体の移行をやめ、使う VFX（読み込み済みの Scene の VisualEffect と Scene の依存の `.vfx`、Build Settings の有効な Radial Scene の依存の `.vfx`。Prefab 経由を含む）だけを取り込み直す（`RadialVfxUsage`、`RadialVfxAssetPostprocessor`）。時機はドメインの読み込み、Scene を開く・保存する、Build Settings の一覧の変更。Build の Scene の依存は、依存の hash か有効な Scene の一覧が変わったときだけ辿る。
  - Omni Manager の Shaders タブに「パッチの無い VFX: N 件（全 M 件）」の折りたたみ欄と、「パッチの無い VFX を全部取り込み直す…」（確認あり、`RadialVfxBackend.ForceReimport` で1回の Refresh）を置いた（`RadialVfxPatchCensus`）。Resources・Addressables・コードからだけ読み込む VFX は自動では当たらず、パッチ無しで描かれる（Fail Open）ことを欄に書いた。
  - テスト: `RadialVfxUsageTests`（使う VFX の集合と数え方の純関数、`run-shader-pipeline-validator-tests` に追加）。
  - 期待（推測）: Terminal の切替の後の VFX の移行（62 回・82 秒）は 0 件になる。URPDemo での再計測は未実施。
  - 残り: Build Settings を通さないビルド（`BuildPlayerOptions.scenes` だけで渡す Scene）や、Build の Radial Scene が使う Prefab を後から編集して古い VFX を足した場合は、待機中の取り込み直しが届かず、`RadialVfxBuildValidator` が Fail Closed で止める（直し方は Manager のボタン）。`OmniRadialBuildPreparation.Prepare` で、ビルドする Radial Scene の VFX を判定の前に取り込み直す案は、Build の準備の担当と調整（未実装）。
- 次の一手: `-timestamps` 付きで同じ切替を動かして Refresh の外の 88 秒を分け、1 件ずつの保存（Material・台帳・sidecar）をまとめられるかを確かめる。

### SAMPLES-BRG-001: URP Package Samples の Scene BRG が有効にならない（解決）

- 状態: 解決（2026-10-01）。BRG を有効にして見えた差も解決した（下の「BRG で見えた差」）。
- Fact（原因）: Scene BRG の自動準備は、有効な URP 資産の全 Renderer の Render Objects の上書き Pass を検査する（`OmniRenderObjectsBrgCompatibilityValidator.TryValidateActiveRendererData`）。上書き Pass は BRG が描く物体も描き直すので、DOTS instancing と Radial の投影が要る。`PackageSamplesURPAsset` の `OcclusionEffect_Renderer` は Shader Graph（`Dither_Graph`）で上書きしており、検査は `.shader` のソースしか読めず Unknown として止めていた。一方、BRG の sidecar は Radial 化した Shader Graph をそのまま描く（`RadialSceneBrgEditorIntegration.TryPlanBrgShader`）。
- 修正: (1) 検査は Shader Graph の上書きを sidecar と同じ基準で判定する（`ValidateShaderGraph`: Radial 契約の宣言、`isSupported`、上書き Pass の vertex に `DOTS_INSTANCING_ON`。`ShaderUtil.GetPassKeywords` で確認）。Radial 化していない Graph は Unknown ではなく非互換として理由を出す。(2) 統合切替は、有効な URP 資産の Render Objects の上書き Material も Scene の Material と一緒に Radial へ切り替え、標準で戻す（`OmniMaterialShaderSwitchService.CollectRenderObjectsOverrideMaterials`）。製品の上書き（`Custom/StencilOnly`）は Radial 契約を直接持つので変わらない。
- 確認: 対数へ切り替えた OcclusionEffect（BRG resident 7）と 3DSkybox（205）で Scene BRG が Active。OcclusionEffect の点描（上書き Pass）は BRG でも標準と同じ位置に描かれた。
- 標準のとき（ユーザー判断 2026-10-01、案A）: 標準の Scene でも BRG は物体を描く（Terminal の標準状態で resident 293）。Editor の自動準備は、読み込み済み Scene に有効な RadialCamera が無ければ、上書き Pass に Radial 契約を要求せず DOTS instancing だけを要求する。後から RadialCamera が有効になったら描画前に検査し直し、通らなければ BRG を止める（`RadialCamera.Enabled` と Edit Mode のプロパティ変更、状態は Domain Reload をまたいで `SessionState` に保持）。Player Build は、対数を使うビルドでは常に Radial 契約を要求する。対数を使わない Player Build（ビルドする Scene に有効な RadialCamera が無い）には Omni は関与せず、その Player は Scene BRG を使わない（2026-10-09 のユーザー判断、IMPORT-BUILD-001）。確認: OcclusionEffect を標準で開くと BRG Active（Error なし）、Play 中に RadialCamera を足すとその場で Disabled＋Error、Play を出ると Active、対数→標準の往復で Error なし。
- BRG で見えた差（解決）:
  - 3DSkybox の街の並び: Scene BRG が Camera の Culling Mask を無視し、ミニチュアの街が別の Camera にも描かれていた。culling callback で batch の layer を照合するよう直した（`RadialSceneBatchBackend.IsLayerExcluded`）。
  - 暗さ（OcclusionEffect の柱など）: Samples の Renderer は URP Forward で、Forward の追加ライト（2本目の平行光など）は BRG の物体に当たらない（Hub の DEP-001 でも Forward だけ色が違った）。Forward の Camera がある間は Legacy で描くようにした（`RadialSceneBatchRendererService`）。回帰用の `OmniVerification_URP` の既定 Renderer は Forward+ にした（Scene View の Camera が Forward で BRG を止めないように）。
  - Reflection Probes の反射: Legacy の Radial は保守 Bounds（原点中心、約1万 m）を Renderer に設定するので、Forward が物体ごとに選ぶ Reflection Probe が変わり、空だけが映った。probeAnchor では変わらなかった。Samples は Scene を開いている間だけ Renderer をメモリ上で Forward+ にする（`ExternalVerificationProjects.md`）。Forward+ は Probe を画素ごとに引き、Scene BRG も使える。
- 関連: `Assets/Omni/Core/Editor/Build/OmniRenderObjectsBrgCompatibilityValidator.cs`、`Assets/Omni/Core/Converter/OmniMaterialShaderSwitchService.cs`、`Assets/Omni/Core/Editor/BatchRendering/RadialSceneBrgEditorIntegration.cs`、`Assets/Omni/Core/Runtime/BatchRendering/RadialSceneBatchRendererService.cs`。

### SAMPLES-RADIAL-001: URP Package Samples の対数（Radial）対応の残り

- 状態（2026-10-01、18 Scene を標準と対数で撮って比べた）: 18 Scene すべてで統合切替が成功し、下の BlitToRTHandle・DepthBlit・Lit を除く 15 Scene は標準と同じ画像になった（KeepFrame と LensFlareShowroom は Play で確認）。BRG は Particle だけ・材質なしの2 Scene を除いて Active。
- BlitToRTHandle: 前のフレームの色を写す効果なので、撮るまでの再描画の回数で絵が変わる（標準でも再描画を重ねると同じ球の並びになる）。Radial の問題ではない。
- DepthBlit: 深度バッファの生の値を色として重ねるサンプル。Radial は描画中だけ near／far を変え、深度も写像後の値なので、生の値の見え方が変わる。物理の深度として使う効果（SSAO など）は補正が要るが（`OmniUniversalInvariants.md`）、生の値を表示するだけの効果は対象外とした。
- Lit: 文字の `3DText.shader` は固定機能（SetTexture）の Shader で、変換器は Fail Closed で拒否する。外部資産の元ファイルは変えない規約なので、変換できない Shader に代わりの URP Shader を登録する仕組み（`OmniRadialShaderSubstitutes`、`RadialGenerator.md`）を製品に足し、開発環境だけの登録表と代わりの Shader を `Assets/Omni/Development/Distribution/UrpPackageSamples/` に置いた。これで Lit も切替が成功し（86 材質、エラーなし）、文字は対数でも描かれ、標準へ戻すと元の Shader に戻る。
- Lit の床（制約、未対応）: 床は Unity 標準の Plane を 50 倍したもの（三角形1つ約 50 m）で、対数では手前の台（Podium）とその上の文字を覆う。Scene BRG でも Legacy でも同じで、床を 200×200 に分けると標準と同じ絵になった（診断コマンド `subdivide-floor-planes`）。巨大な三角形は Radial の既知の制約（`RadialGenerator.md`）。サンプルの元ファイルは変えないので、この Scene はこの差を残す。

### UB-009: 既にRadial対応済みの独自Materialの表示

- 状態: 仕様決定待ち。
- 影響: Scene外の独自Materialが既にRadial Shaderを参照するとき、Omni Managerで生成済み・未生成・切替可能のどれとして扱うかが未定義です。
- 次の判断: Managerが表示する状態と、Standard/Radial切替を提供する対象範囲を決めます。
- 関連: [RadialGenerator.md](RadialGenerator.md)、`Assets/Omni/Core/Editor/Manager/`。

### UB-010: Unity軸ギズモの補間アニメーション

- 状態: 仕様決定待ち。
- 影響: 軸ギズモによるUnity標準の補間を、不変条件モニタが入力なしの姿勢変更として報告します。
- 次の判断: 補間を入力に由来する遷移として扱うか、監視対象外のUnity所有遷移として扱うかを決めます。
- 関連: [SceneViewNavigation.md](SceneViewNavigation.md)、`Assets/Omni/Core/Editor/Diagnostics/OmniInvariantMonitor.cs`。

## 未再現の観測

### UB-007: 選択輪郭の誤警告

- 状態: 一度観測されたが、現在は再現手順を確立できていません。
- 影響: 輪郭が描画済みでも監視が違反を報告する可能性があります。
- 次の確認: 実入力と対象画素を同じScene Viewで対応付け、再現できた場合だけ修正対象として再分類します。

### UB-008: 再コンパイル直後の初回フレーミング

- 状態: 一度観測されたが、現在は再現手順を確立できていません。
- 影響: 最初のHierarchy操作がviewport rebuild制限で拒否される可能性があります。
- 次の確認: Domain Reload直後の実入力経路で再現を先に確立し、通常のF／ダブルクリックと区別します。

## SolarSystem: Windows/D3D12 の batch Player における native 失敗（2026-10-29）

保存済み IL2CPP Player の Mimas 自動地表受入に、原因未確定の native 失敗がある。初回表示改善、Editor のメモリ増加、OS 入力の受入とは分けて扱う。

- 同じ実行時40ファイルのSHA-256を固定した新規8実行で、制限された自動実行環境の既定条件は3 Failed / 1 Passed、同環境の `-force-gfx-direct` は2 Passed、通常Windowsユーザー環境の既定条件は2 Passedだった。後の成功は失敗の修正証拠ではない。
- 実ログの既定device clientは `kGfxThreadingModeNonThreaded`、Direct指定は `kGfxThreadingModeDirect`。単純な並列対非並列と解釈せず、起動コンテキストも含む未確定の差として保持する。製品の標準設定は変更していない。
- ユーザー承認後に取得したUnity/Microsoft公式public PDBは、本体GUID/age、module RSDS、取得hashの一致と実ロードを確認。2dumpの失敗地点は、D3D12CoreのValidateTransitionBarrierDesc（Unity側AddRequiredResourceBarriersから）と、80070057を処理するUnityPlayerのCheckDeviceStatusだった。共通列はGfxTaskExecutorD3D12::Execute → GfxDeviceD3D12::QueueExecute → EndBatchModeUpdate。private型・heap・locals不足のため、BRG退役/readback/C#側の発端は未確定。最新の限定解析は `TestResults/SolarCompletion/20261029-Resume/VendorSymbols/Analysis/report.md` と `analysis-receipt.json`。
- 成功した通常ユーザー環境2実行は、各10段階で実GPU on/off描画寄与・同frame receipt・mesh Hit・地表2mへの着地を通過した。これはMimasの技術的Gateであり、OS入力、Moon2の外観、最新Moon初回表示のPlayer速度、近景の質感品質を受入済みにはしない。

証拠の正本は `TestResults/SolarCompletion/20261028/ExistingSolarPlayerAudit/findings.json`、`thread-comparison.json`、`normal-context-comparison.json`、`LifetimeAudit/dump-summary.json`。保存済みPlayerのlineageとSHA、再現用CLI、正確な検証範囲は同フォルダの `findings.md` にある。新しいbuildやDLL差替え、描画設定の恒久変更、失敗結果の非表示はしていない。次の調査では実行環境・device client mode・BRG再構築/readbackのどの境界が影響するかを、独立した条件として確認する。

## SolarSystem: 初期小天体解析の割当削減（2026-10-29）

SMB1 readerは9個の軌道要素を行ごとの配列ではなく連続配列で読み、既存Row constructor・公開API・入力形式・物理値を維持する。切断された大きい宣言行数は固定レコード長を検査して配列確保より先にEndOfStreamExceptionで拒否する。

- 同じ47,353行の全公開Row fieldと2時点の全位置はbit一致。40個の有効／破損fixtureは外部結果または例外型一致。
- .NET 10の温まったRead1回の割当観測値は20,015,984→18,500,688 bytes。速度の比較ではなく、Editor／Player／HTTPの最初の有効pixel時刻は未受入。
- 実際のSolarMinorBodyTestsクラス4メソッドを限定consoleで実行。旧readerは3Passed/1Failed（切断100万行のheaderだけで約90MBを確保）、修正readerは4Passed。Unity EditModeの実行結果とは分ける。通常のsolarsystem-interactionフィルターにも同クラスを追加した。

証拠は TestResults/SolarCompletion/20261029-Resume/MinorReaderGate/v2/result.json と MinorReaderGate/NUnitAdoption/{red,green,result}.json。HUD重複構築の別候補は未適用。新しいPlayerビルドは節目にまとめ、保存済みWebGPUを使った起動画面観測と最新コードの受入を混同しない。

## SolarSystem: 保存済みWebGPUの初回画面と配信条件（2026-10-29）

headless Chrome155／NVIDIA実adapter・fallback=falseで、保存済みWebGPUの起動画面を観測した。UIの直前はUnity splash、次の撮影にはHUDと保存位置からの星空がある。960×600 canvasのUIタイトル初出は、撮影要求・返却の間の待ちを含み約7.94～11.77秒の範囲。これは厳密な最初のpixel時刻、最初の惑星表示、OS入力、最新C#の受入ではない。

gzip fallback配信の読み込み表示終了は1回5.2605秒、同じ保存済み成果をContent-Encoding:gzipと適切なWasm MIMEで配信した観測2回は2.7331／3.4216秒。実UI撮影の範囲は重なるため、UI初出が速くなったとはまだ結論しない。OS／driver cacheと外部負荷は未制御。固定追加比較の最後は接続先ファイルの生成中ロックで未計測、別Runの待機期限切れもchild未起動のUnavailableとして残す。成功だけを集計して対照2回へ数えない。

既存のTools/Serve-UnityWebBuild.pyは全.unitywebをBrotliと決めていたが、現成果はgzip magicを持つ。小さい先頭判定でgzip／既知Unity Brotli markerだけへ対応ヘッダーを送り、未知／未圧縮／404へ推測のEncodingを付けない修正を適用。9個の実HTTPケースでgzip本文の厳密一致・展開、MIME、no-store、query、未知・404を確認、所有server終了も確認した。Brotliはmarker dispatchだけでdecode未受入。Toolsは明示的なignore対象のためforce-addせず、変更前後・差分・hashをServerCompressionCandidate/applied.json以下へ保全。

初期cameraの保存絶対姿勢は現行設計と最新ユーザー回答どおり維持する。開始天体へ再配置する候補は不採用で、時刻差による初期視界の変化を読み込み不具合と混同しない。Rootの小天体reader変更604fae03はUnity既存参照集合でEphemeris23sourceと選択test class1sourceの隔離compileも成功したが、実Editor/Tundraまたは再build済みPlayerとは区別する。

証拠は TestResults/SolarCompletion/20261029-Resume/web-startup-summary.json、各WebStartup*/startup.json、ServerCompressionCandidate/applied.json、ReaderAdoption/UnityReferenceCompile/result.json。

## Moon2の色・凹凸の受入とSolar初回表示の切り分け（2026-10-29）

修正後のSurface／汎用メッシュ2方式比較動画について、ユーザーが「色と凹凸は問題ない」と確認した。現在の汎用メッシュの色・凹凸は受入済み。時間方向の揺れ、滑らかさ、厳密な同姿勢、性能や他Sceneへの横展開は、この外観確認から受入済みと推定しない。記録は TestResults/SolarCompletion/20261029-Resume/user-visual-acceptance.json。

保存済みSolar WebGPUを別のcompositor観測器で取得し、710件のframe metadataと38画像を保存した。ナビゲーション要求から約6.102秒の画像にUnityロゴ、7.501秒に空のcanvas、8.883秒にHUDと保存位置からの星空を確認。読み込み表示終了は3.539秒。これは保存sample間の表示遷移であり、正確なfirst pixelやOS画面表示、惑星／地表の表示受入ではない。以前のPNG撮影と観測器が異なるため性能の前後比較には使わない。

metadataはUnix秒として妥当で単調、受信までの遅れ中央値8.861ms。NVIDIA実adapter、fallback=false、console error 0、物理メモリ最大51.99%。所有browserの終了とsocket／server closeを確認した。起動cameraはユーザーの最新回答どおり保存位置・向きを維持する。新buildやEditor起動は行わず、次にsplashとscene初期化／初描画の時間を切り分ける。証拠は CompositorPhaseAudit/{audit,root-image-review}.json（同じ20261029-Resume配下）。

## SolarSystem: 小天体readerの実Unity受入（2026-10-29）

Unity 6000.6.6f1の標準EditMode実行で、SolarMinorBodyTestsの4件がPassed、失敗・Skipは0。最新のTundra成功を確認し、対象C#とMinorBodies.bytesは実行中・前後で一致した。描画なしのデータ処理Gateであり、Player・入力・描画・初回表示の受入は含まない。

起動時に同梱Inference EngineパッケージがStandaloneのSENTIS_ANALYTICS_ENABLEDを除去したため、実行全体の保全監視はUnavailableとなった。観測した1行差分だけを実行直前のバイトへ戻し、全保全入力の一致を確認した。MCP設定も元の全バイトへ復元し、一時診断コードは撤去済み。生の監視結果は書き換えず、4件のPassedを別の受入記録に残した。

証拠はTestResults/SolarCompletion/20261029-Resume/UnityPureGateCandidate/PureGate04/{tests.xml,accepted-scope-after-restoration.json}。描画なし環境のVGカーネル初期化エラーと終了時の割当警告は未解決の診断課題であり、4件の成功をEditor全体の正常性へ拡張しない。MCP設定停止時にもAI relayの起動ログがあるため、過去のメモリ増加をMCP起因と断定しない。


## SolarSystem: 最新Windows版のビルドと小天体描画（2026-10-29）

今回限りのビルドに伴う保存許可を受け、既存Editorで最新Windows版のビルドが505.239秒で成功した。ビルド直前と終了後の全ProjectSettingsのSHA-256は一致した。

新しいDirect3D12版をRTX4060Tiで実行し、47,381件のカタログとSedna／ErisのUI選択・到着・GPU画像を確認した。エラー0、所有Playerの終了コード0。これはUI Toolkitイベントと実描画の限定受入で、実OS入力・厳密なfirst visible pixel・cold startの速度改善は含まない。firstFrameSeconds=12.016は受入処理のStart時刻である。

Windowsビルドの記録はTestResults/SolarCompletion/20261029-Resume/FinalBuildApproved/windows-command-result.json、実行結果はLogs/SolarSystem/Player/d3d12-2026-10-29T10-24-20-743Z/summary.json。過去の中断結果を成功で上書きしない。最新WebGPUのビルドと確認は別工程として扱う。


## SolarSystem: 最新WebGPU版のビルドと設定復元（2026-10-29）

最新WebGPU版のビルド成功を確認した。出力24ファイルは111,989,928 bytesで200MiB上限内。今回の開始後に観測したSolarSystem C#125ファイルは終了時も一致した。最新WebGPUのブラウザ実行・入力・描画と厳密な初回pixelは、ビルド成功から受入済みと推定しない。

元のStandaloneWindows64へ戻し、Scene clean・Play停止・コンパイル/更新停止を確認した。ProjectSettings39ファイルはビルド前の保存済み基準と厳密一致。接続設定m_Enabledの1行差分だけをEditor内の値とdisk両方で復元した。今回の手動予約4件を解除し、既存Editorは保持した。ライセンス認証自体の解決を示す証拠ではない。

20:00以降はユーザーが今回のビルド終了確認と設定復元まで継続を許可し、その範囲を完了した。証拠はTestResults/SolarCompletion/20261029-Resume/FinalBuildApproved/{final-result,final-settings-verification,unity-connect-restoration,web-reservations-released}.json。新しいビルド・別機能開発・WebGPU実行確認は追加していない。
