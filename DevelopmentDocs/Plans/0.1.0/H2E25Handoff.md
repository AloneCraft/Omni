# Claude への引き継ぎ　Omni H2・E25 と座標処理

2026年12月22日 18時13分ごろ（日本時間）に Codex の週間使用率が 98%（残り 2%）に達し、利用者の指示で開発・測定を停止した。これは作業の区切りで、ゴールは未完了。Claude は利用者からこの引き継ぎによる継続を依頼されたら、以下を実行してください。Codex のゴールは利用者の指示まで再開しないでください。

## Claude への依頼

作業場所は `D:\Unity\6.6.12\Omni`。日本語で報告する。既存の変更・試作・試験データを引き継ぎ、実装、実測、修正、関連回帰、利用者向け文書更新を自律的に続ける。下記の一覧は再開の案内であり、元の要件はすべて有効。

1. まず `G:\AI\Skills\AI_RULES.md`、プロジェクト直下の `AGENTS.md`、そこから参照する共通の背景実行・段階別検証規約を読む。PowerShell は日本語を `Get-Content -Raw -Encoding UTF8 -Path` で読む。
2. [H2E25GoalPrompt.md](H2E25GoalPrompt.md) の **全46項目を全文** 読み、[H2D16Goal.md](H2D16Goal.md)、[H2CameraRelativeGoal.md](H2CameraRelativeGoal.md)、[H2EncodingSpeedGoal.md](H2EncodingSpeedGoal.md) も全文読む。元の最終目標、成果物、対象環境、未解決事項を維持する。座標処理の優先順位は H2CameraRelativeGoal.md の冒頭にある利用者の最新決定に従う。
3. [開発文書の入口](../../README.md)、[不変条件](../../OmniUniversalInvariants.md)、[検証手順](../../Verification.md) と、下記の実測記録、現在の作業ツリーを確認する。未コミット・未追跡ファイルが多数ある。初期化、一括巻き戻し、生成物の一括削除をしない。既存の実験パッチを製品ツリーに適用しない。
4. 正式な受け入れテストは今回は行わない。関連する短い回帰と受入前の誤差計測を行う。Windows の通常の Direct3D は必ず `-force-d3d12` とし、実際の API と描画デバイスをログで確認する。D3D11 は原因特定が必要な切り分けだけに限定。通常試験、性能比較、製品、フォールバックでは使用しない。
5. 新しい開発ツールは C#。Unity Editor 用は `Assets/Developer`、外部集計は既存の `Developer/Omni.Developer.Cli.csproj`。Logical の追加には `Omni.Logical.Transform.AddTo(gameObject)` を使う。既存の明示テストフィルターに該当する試験を追加するときはフィルターも更新し XML で実行を確認する。最新の Tundra 成功、警告、実行時例外、終了時の未解放を調べる。

## 停止時の安全状態

- このターンは規約・ゴールと既存の容量境界試験を読み直したところで停止。新しい Unity 試験は開始していない。自分の活動登録は `ended=true`、専用メールボックス `TestResults/D32Lab/mail` の解除は `ok=true` を確認。実行中の自分のコマンドは 0 件。以前のトークンや排他を引き継がない。
- 前回の隔離実験後、`TestResults/D32Lab/CpuLab` の Backend の Data / Build / Patch、Scalar、試験クラスの 5 ファイルは製品ツリーとハッシュ一致。追加した RelativeWorkerCost.cs とそのメタデータは退避済み。復元時に隔離コピーの Unity ロックは無かった。試験前に現在の状態を再確認する。メインの Editor を閉じたり、他人のプロセス・ロックを操作したりしない。
- 共有規約に従い、新規作業用の MachineMemoryGuard 活動トークンを取得・更新し、監視が有効なことを確認する。メモリ使用率 85% 以上では重い処理を始めない。以前の試験は BGO85 の BackgroundOps、専用メールボックス、隔離プロジェクト・Library・GPU の排他、`memoryPressureCancel=true` を使った。各実行に新しい名前を付け、試験の終了と排他解除を確認する。
- 18時08分の Windows の最終照会では NVIDIA GeForce RTX 4060 Ti が Status Error、ConfigManagerErrorCode 43、ドライバー 32.0.16.1088。復旧しているか最初に確認する。直近の隔離試験は D3D12 の **Microsoft Basic Render Driver**。CPU の計算とバッファの機能確認にのみ使用。実機 GPU の描画性能・E25 の証明には使えない。ドライバー変更や PC 再起動は実施していない。利用者の許可なく行わない。

## 次の実験をここから始める

最優先は CPU の Unity Job System＋Burst。現行 CPU、配列化逐次、Burst 逐次、Job 単独、Job＋Burst、転送最適化を分ける。GPU への 192 bit 絶対位置の常駐を製品統合する案、さらなるキャッシュ複雑化、GPU の階層全面管理、CPU/GPU 自動切替、機種別調整は保留。H2 の符号化最適化は独立に比較する。

**次は混在する常駐物の容量境界と再構築での番号表の検証。未着手。** 前回の混在試験は入替・削除・番号再利用を検証した。容量拡張でバックエンドが交代する条件は別に調べる。

1. [座標処理の研究記録](../../VerificationArtifacts/LargeWorld/H2CoordinateChanges.md) の「Unity 標準の物体と Logical の物体を含む BRG」「複数のバッチにまたがる入替」を読む。`Assets/Developer/Tests/EditMode/OmniRuntime/BatchRendering/RadialSceneBatchRendererServiceTests.cs` の `RegisteredMembershipDelta_FullPageReplacementReusesRemovedSlot` と `DynamicPatch_PageOverflow_AtomicallyRebuildsAndPreservesExistingHandle` が手掛かり。既存のこの 2 件だけで混在時の Job の正しさを証明しない。
2. 隔離コピーで `TestResults/D32Lab/E25/WorkerMixed01/cpu.patch` → [CpuMixedResidents.patch](../../VerificationArtifacts/LargeWorld/CpuMixedResidents.patch) → [CpuMixedBatches.patch](../../VerificationArtifacts/LargeWorld/CpuMixedBatches.patch) の順に適用する。先に各段階で適用可否を確認し、元ファイルを保存する。最初の差分は [CpuRelativeJob.patch](../../VerificationArtifacts/LargeWorld/CpuRelativeJob.patch) の Runtime 4 ファイルから Vulkan の PrepareBrgShader 変更を除いたもの。両方を重ねない。前回の実行ファイルは `TestResults/D32Lab/E25/WorkerMixed02/final/` にも保存した。製品の Scalar.cs は変更しない。
3. 予約番号 0、255 件での同時削除・追加、256 件目での拡張、既存ハンドル維持、新世代の番号再利用を Logical と Unity 標準の混在で確認する。2 カメラの中心を変え、片方の古い領域が使われないこと、GPU バッファの相対位置・指数・面交点用の視点高低、対象外の値、バックエンド世代、旧配列の解放を確認する。Job の 64 件単位、現行 Parallel.For の下限 256 件は Logical の件数であり、全 Transform 数とは異なる。
4. 起動条件、明示フィルターは `TestResults/D32Lab/sWorkerMixed07.json`（-cpuJob）と `sWorkerMixed08.json`（同じ試作環境で現行 CPU 経路）を参照。新試験と結果名を追加して両経路で比較する。Burst 実行印と監査ログを期待値として確認し、異常を非表示にしない。確認後に隔離ファイルを復元する。
5. 続いて全件移動・親子更新・同一平行移動・瞬間移動、複数カメラ、少数から10万件、ワーカー数、バッチ、待機、標準経路との速度とメモリの比較を進める。実機の描画と E25、影、Picking、カリング、復元の根拠を揃えてから製品採否を決める。Static を不動と仮定しない。64 m の製品制限を設けない。Q95.96 の raw を維持し、初期化と差分更新を分ける。転送量ゼロは必須条件ではない。

## 製品と隔離試作の境界、照合結果

- 製品には H2 D16 / D24 / D32、巨大物体での視線判定修正、位置だけが変わるときのワールド基底の再利用等が入っている。形式・経路・API ごとの検証状況は [実シーン研究記録](../../VerificationArtifacts/LargeWorld/H2ProductStudy.md) と [共通 H2](../../VerificationArtifacts/LargeWorld/CommonH2.md) を確認。形式の要求、Unity 選択、実確保、符号化、ステンシル、フォールバックを区別する。D32 と D32＋S8 も別条件。D16 を契機に異形式間の新規変換や専用パスを増やさない。
- **製品の相対位置計算は 2026-12-22 に Job＋Burst へ切り替えた。** `Assets/Omni/Core/Runtime/BatchRendering/RadialSceneBatchBackend.Data.cs` の TryUploadCameraRelativeTransforms / CameraRelativeJob が現行。以下の数値は切り替え前。静止物体もカメラ平行移動で再計算する。従来の sCpu100k01 は 10 万件、静止 26.21 ms、平行移動 70.53 ms、4.8 MB/フレーム。相対位置と視点高低の計 48 B/件、指数も更新すると追加 16 B/件。差の全部を座標演算に帰属させない。待機・収集・転送・カリングの切り分けが必要。
- 以前の試作は全 Transform の番号表を Logical 用に使ったため、混在するとカメラ公開に失敗した。Logical 専用の番号表を追加し、登録時と削除時の末尾入替だけで更新する隔離修正を作成。追加容量 4 B/スロット、カメラ間で共用。sWorkerMixed03 は 3/5、04 は修正後 5/5、05 と 06 は各 6/6。07 と 08 は標準 17 件と Logical 257～259 件の混在を含め各 7/7。各起動で 2 カメラ、少数条件込みの延べ 2,604 件の 4 配列が基準とビット一致。各 .json / .result.json / .log / .xml は `TestResults/D32Lab/`。これは GPU 実機の速度を証明しない。
- [CPU 試験手順](../../../Assets/Developer/Verification/Core/Editor/H2RelativeProbe~/RelativeWorkerCost.md) と同じ場所にある `RelativeWorkerCost.cs.txt` は隔離用。sWorkerFull02 / 03 のワーカー数と SoA/AoS 比較は `TestResults/D32Lab/E25/WorkerSweep02/index.html`。sWorkerLimits03 / 04 は各 45,504 件を照合し、失敗後に有効範囲に戻る 5,944 件も一致。
- 常駐番号を間接参照する sWorkerOrder02 / 03Rev は母集団 10 万、各 24 回、ワーカー設定 27。各試行で更新 6,386,400 件一致、対象外 36,814,032 件が元の値を保持。全件の中央値は昇順 4.066 / 3.936 ms、同じ集合の無作為順 5.115 / 4.960 ms。番号の生成・並べ替え、変更検出、転送、描画を含まない。5% 更新では優劣が逆転した。常時並べ替えは未採用。
- `Developer/RelativeWorkerReport.cs` と `Developer/Program.cs` の `cpu-relative-order` で 3 試行 162 条件を集計した。結果は `TestResults/D32Lab/E25/WorkerOrderReport01/resident-order.csv`。異常入力 11 通りを拒否、正常対照 54 条件を受理。従来の `cpu-relative-workers` は 700 条件と 350 組を再集計、CSV 3 本と HTML が従来とバイト一致。
- 線光源の Persistent 2 件、描画無効時の VirtualGeometry 初期化、土星の氷の共通バッファ 1 個は修正済み。sDxPairedFix01 の土星回帰 4/4、描画画像と動作に関する根拠は座標処理の研究記録の冒頭を参照。最新の混在 07 / 08 はコンパイルエラー、例外、警告、未解放、公開失敗 0。各起動にライセンストークンと動画デコードの環境診断が各 1 件。以前の再コンパイル 01 で CS0618 が 4 箇所各 2 回、UAC0005 が 1 箇所 2 回出た。既存の警告を消したことにはしない。

## 深度・画像・API・ドキュメントの続き

- 主指標は手前先描きと奥先描きの誤表示率の平均が 25% になる E25。固定位置と原則 128 地点の位相統計を分け、E05 / E01、正順・同値・逆転、ちらつき、復元、到達距離も維持。理論値と測定値、測定不能、実測地点と全域を分ける。D16 に 128 個の異なる深度番号を要求しない。D24 も H2 優先で 1 刻み未満の限界を示す。従来対数は現段階の比較用に残す。
- 論理上限 80% 付近の BRG D32 の約 8～9% 差は、巨大物体で視線の二乗がゼロ扱いされる問題を `Assets/Omni/Core/Runtime/Sharders/RadialFacePlane.hlsl` の成分判定で修正した後、128 地点の再測定で両経路の区間が端点で接した。H2 配分式の変更ではない。通常 20261221-101033-936、BRG 20261221-102010-606。固定位置の旧測定は修正前の参考値。4 距離の D24 → D32 の改善幅の平均は通常 5.9695～5.9780 bit、BRG 5.9680～5.9758 bit。最新版は `TestResults/D32Lab/E25/large-six/gain-ray-verified/index.html` と `TestResults/D32Lab/E25/large-six/H2-E25-DepthResolution-ray.zip`。旧 gain-final との混同に注意。
- 50 km での H2 の統計 E25 は D16 約 25.81 m、D24 約 10 cm、D32 約 1.60 mm。製品の基底再利用後も sFinalPhaseR / sFinalPhaseB の実機測定で確認済み。現在の Job 試作で同等と推定しない。速度は `TestResults/D32Lab/E25/large-six/time-ray-final.html` と対応 CSV。8 試行の GPU 時間は有効 51,681、欠測 159。発行フレームで対応付け、欠測は 0 ms にしない。計算式の効果と座標・交点・描画パスの効果を分ける。
- 6 方式のシーン比較は `TestResults/D32Lab/E25/six-verified.html` に 37 条件の PNG 222 枚、比較有効 102/111 組。境界の 23 組 138 ファイルも確認済み。Lit と MixedFOV の元カメラスタックでのフォールバック、Earth2 の標準側の対象面の欠落を成功扱いにしない。各シーンの 4 段階 WebP・機能別の不足を全46項目に照らして追う。
- 実機 GPU 復旧後に、同一条件の通常 Renderer と製品 BRG、全件移動、親子・複数カメラ、Game View / Scene View / Player、影・Picking・面交点・復元・カリング、実 LargeWorld の二枚板で再確認する。D3D12、Vulkan、WebGPU、Metal について実装・コンパイル・実機を分けて記録する。Mac 実機は未確認。H2 符号化の高速候補①～⑦、Early-Z、パス別時間、転送帯域などの未確認項目を残す。実 GPU が使えない間も CPU と証跡の照合を進める。
- [日英 Scene BRG ガイドの日本語版](../../../Documentation/ja/02_UserGuide/scene-brg.md)、[深度解説](../../../Documentation/ja/05_TechnicalReference/depth.md)、[二枚板の操作図](../../../Documentation/Shared/Interactive/largeworld-plate-gap/index.html)、[座標誤差の操作図](../../../Documentation/Shared/Interactive/camera-relative/index.html) は更新済み。二枚板は 22 記録、48 系列、565 点、閾値区間 27、標準 6 条件、到達距離 120 系列を `depth-check-page` で確認。座標誤差の図は 2 言語 × 6 距離 × 129 位置をスクリプトで確認。座標の丸めと深度誤表示、原点からの距離とカメラからの距離を区別する。
- 文書は `node Documentation/Tools/docs.mjs impact --working`、日英の更新と stamp、check、必要時に build。直近の検証は 436 ページ、C# 例 148 件、エラー 0、既存の翻訳警告 7。ローカル閲覧サイトは 438 ページ。既存の Astro 警告は i18n と 404 の 2 件。4 種の操作図は shared と omni/docs/shared の両方で元ファイルと一致。証跡は `TestResults/D32Lab/E25/docs-worker-check11.log` と `docs-worker-site12.log`。外部公開は行っていない。

## 報告方法

元の全46項目と追加目標に照らし、製品反映、隔離試作、実測済み、未検証、環境待ち、採用保留を区別する。試験名・実行条件・証跡のパス・警告やエラーの分類を残す。速度差がばらつき内ならその旨を報告する。正式な受け入れテストは実行しない。
