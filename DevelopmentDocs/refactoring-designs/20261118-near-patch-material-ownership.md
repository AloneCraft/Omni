# Decal と共通する描画状態の所有者と順序回帰

## 背景と正本

Decal の履歴から、値の所有者と、描画時にその値を使える範囲を整理した。

| 経路 | 所有者と入力 | 有効範囲と更新 |
| --- | --- | --- |
| Scene View の Decal 対象判定 | Projector の現在の Material が指す Shader。生成済み Decal Graph かを判定する | `LinearReferenceMeshRenderer` は Shader 単位で結果を保持し、描画準備で現在の Shader を選ぶ |
| 客観視点の Projector | 描画カメラの packet が視点と写像中心を持つ。深度と目の項から物理座標を復元する | `RadialWarpNode.hlsl` の Projector Pass がその描画の packet を使う。Renderer の MPB は届かない |
| 変形前の代理床 | 元の Mesh・Transform と Projector の材質。代理 Renderer にも Mesh Decal Pass とレイヤーマスクが必要 | `LinearReferenceMeshRenderer` が Scene View の変形前表示の間、代理床の overlay を所有する |
| 投影体と受け手の交差 | 元 Mesh のローカル Bounds と Transform から物理 Bounds を求める | `RadialPhysicalBounds.Transform` と受け手選別を使用。カリング Bounds はカメラごとに `RadialRendererBoundsRegistry` が管理する |

URP 共有マネージャー再生成時の登録 ID 衝突は別の所有権境界にある。再登録の対策と既存の回帰を引き継ぐ。

実装は [Scene View の代理床と投影体の収集](../../Assets/Omni/Core/Editor/Overlay/Logical/LinearReferenceMeshRenderer.cs) の `CollectFrameDecals`・`SynchronizeStandardDecalOverlays` と、[Projector の深度復元](../../Assets/Omni/Core/Runtime/Sharders/RadialWarpNode.hlsl) にある。

## 近傍パッチの設計と検証

[近傍切り出しの設計](20261114-0400-cpu-near-patch-long-triangles.md) に従い、形状は各カメラの Logical 視点から作る。色、Shader、スロットの順序、影の指定は元の Renderer とその Material が所有する。描画時に変換が必要なスロットだけ対応する対数 Shader の材質を使用する。所有した複製は利用するパッチの寿命内で再利用し、外部の Material は破棄しない。

仮説は、同じ Material の Shader・プロパティを変更した場合と、先頭以外のスロットを変更した場合に、代理 Renderer に古い材質が残ること。現在の材質で初めて準備した場合を対照に、一度に一入力を変えて実際の代理 Renderer を確認する。視点 A → B → A では切り出した面が存在することと A の復元も確認する。既存 Decal の床と投影は専用の画像回帰で別に確認する。

### 加算ロード中の所属シーン

月面サンプルを開いたまま、通常材質と APV の各3配置を加算ロードして撮影すると、対数列に月面サンプルの近傍パッチが混ざった。Legacy に切り替えても再現した。代理メッシュを作成した時点のアクティブシーンが、その代理メッシュの所属先になっていた。代理メッシュを作成時と描画準備時に元オブジェクトのシーンにそろえる。これにより既存のカメラ別 Scene Culling Mask が代理メッシュにも効く。修正後は6ケースすべて合格し、APV の輪郭で許容範囲外だった65,082画素は0になった。[修正前](../../TestResults/ComparisonAxes/20261118-141324-4efaad1a/results.json) · [Legacy の対照](../../TestResults/ComparisonAxes/20261118-141446-1c2f1e47/results.json) · [修正後](../../TestResults/ComparisonAxes/20261118-141630-2a29f313/results.json)

元オブジェクトを別のプレビューシーンへ移しても代理メッシュが追従する回帰を追加した。近傍パッチの12試験と通常材質・APV の再撮影6ケースはすべて合格した。[近傍パッチの試験](../../TestResults/DecalStateOwnership/20261118-near-patch/near-patch-scene-final.txt) · [再撮影](../../TestResults/ComparisonAxes/20261118-141815-6febb2e9/results.json)

## BRG の動的材質

Unity で、Shader・Instancing・manifest の対応登録を別々に変えた。初めて照合したときは3件とも対応なし、同じ入力を以前のキャッシュで照合すると3件とも対応ありだった。適合性の正本を既存の `TryResolveShader` に一本化する。エントリーは、元 Material・現在の Shader・解決した sidecar Shader の組に対する描画用複製を所有する。再バインド時には現在の manifest で照合し、旧組の複製は BRG の登録解除後の `Prune` または backend の破棄で解放する。構造変更の通知には既存の `RadialBatchRendererRegistry.MarkDirty(…, GeometryOrMaterial)` を使用する。フレームごとの材質値の同期で manifest を全走査しない。

### 影方式を続けて比較したときの BRG

カスケード → 仮想シャドウマップ、仮想シャドウマップ → カスケードの両順序で、先のケースは描かれ、後のケースは両 GPU 列で対象が消えた。BRG を Legacy に変えた対照では同じ順序の2件が合格した。BRG の失敗時には4 resident と各カメラの draw command があり、Renderer は抑止されていた。カメラのマスクは `0x1`、同じ時点の対象のマスクは `0xE000000000000001`、BRG が登録した4つのマスクは `0xE000000000000000` だった。[順序比較](../../TestResults/ComparisonAxes/20261118-142332-61b40ffd/results.json) · [逆順](../../TestResults/ComparisonAxes/20261118-142344-a44baaba/results.json) · [Legacy 対照](../../TestResults/ComparisonAxes/20261118-142720-da3a0979/results.json) · [BRG 登録](../../TestResults/ComparisonAxes/20261118-143124-e2d168ae)

Depth Priming を比較中だけ Forced → Disabled → Forced と変更しても、後のカスケードケースの両 GPU 列で対象の前景は0画素だった。単独で仮想シャドウマップを再生すると両列30ページだった。[深度の対照](../../TestResults/ComparisonAxes/20261118-142931-59fd0bca) · [単独再生](../../TestResults/ComparisonAxes/20261118-142142-6259dee6/results.json)

比較シーンのカリングビットを材質の準備前に確定し、比較カメラ接続後に BRG の保留更新を処理した。BRG は Editor のシーンマスクを登録時に読み、比較側が変更した際は再登録する。修正後は両順序の計4描画すべてで BRG が有効、4 resident の登録マスクに `0x1` が入り、VSM は両 GPU 列で30ページを使用した。[カスケード先行](../../TestResults/ComparisonAxes/20261118-143516-a2632ed7) · [VSM 先行](../../TestResults/ComparisonAxes/20261118-143531-289d264c)

## CPU 見本の Legacy Light Probe

ベイク済みの異なる2点を使い、Mesh と Transform を固定したまま Renderer のカリング Bounds を第2の点に移すと、CPU 見本の間接光がその点の値に変わった。方向別照度 RGB の最大差は 0.810188、物理位置に明示したアンカーの差は 0。明示アンカーがある場合はその Transform を、既定の場合は受け手の元 Mesh と Transform から得る `RadialPhysicalBounds` の中心を補間位置にする。補間と照度評価には既存の Unity Light Probes と CPU 見本の実装を使う。

## 実測と回帰の入口

Unity 6000.6.8f1、URP 17.6.0、DX12 の既存 Editor で確認した。

| 回帰 | 測定結果 |
| --- | --- |
| `OmniNearPatchDetectionTests` | Shader、色、第2スロット、影の変更が各々失敗していた。赤から緑への変更と、最初から緑の対照との実カメラ画像差は 3,072 → 0 画素。修正後は視点 A と B が 3,712 画素異なり、A に戻すと 0 画素差。Edit と Play の各 128×128 撮影で確認 |
| `RuntimeMaterialCache_WarmBindingAgreesWithFreshResolution` | 同一 Material の Shader、Instancing、manifest 登録の各変更後、キャッシュの有無で異なった3つの適合判定が一致。別の sidecar に変更したとき、以前の複製は登録解除まで生存 |
| `LegacyProbeLightIgnoresCameraCullingBounds` | 暖色・寒色などの色合わせによる近似を使わず、実ベイクの方向別照度を計測。明示した2点の照明差 0.810188 を保ち、物理位置を動かさずカリング Bounds を上書きしたときの差は 0.810188 → 0 |
| `SameProjectorAndCamera_ReturnToTheSameFloorAndDecal` | 960×540。投影を止めた床は赤・緑 228,916 画素、投影色 0。投影を戻した標準・対数は各 89,548 画素。初回と再切り替え後で、床・市松の色別マスクの差は両モード 0。シーン単位の切り替えでは資産の再取り込みがあるため、Material の参照を固定する試験は近傍パッチと BRG で別に行う |

[Unity の試験結果と比較画像](../../TestResults/DecalStateOwnership/20261118-near-patch) · [Decal の同一視点の撮影](../../TestResults/DecalMatrix/20261118-132544-174-order)

Forward／Forward+、原点／移動後、通常 Renderer／BRG を含む既存の6構成で、床のみと投影ありを別々に実行し、各6件が合格した。移動後の Forward+／BRG は倍率を 1 → 0.1、1 → 0.01 に変えても比較対象の投影が 89,548 画素あり、RGB 誤差の95パーセンタイルは両方0。過去の0画素の失敗記録は引き続き [Decal の調査履歴](../VerificationArtifacts/DecalHypotheses.md) にある。[Forward+／BRG の投影測定](../../TestResults/DecalOctave/20261118-133108-903-ForwardPlus-translated-brg/result.json)

共有カメラ情報を使う描画の回帰29件は合格。BRG 常駐回帰は152件合格し、追加した3条件の実行を XML で確認した。APV の20件は、試験側が未保存のアクティブシーンを保護したためスキップされた。[共有カメラ情報の結果](../../TestResults/DecalStateOwnership/20261118-near-patch/shared-packet-final.xml) · [BRG 常駐回帰の結果](../../TestResults/DecalStateOwnership/20261118-near-patch/resident-final.xml)

カメラ固有の値は `RadialGlobalRenderSystem.TryGetSharedCameraPacket` が Camera Component の Entity ID で照合する。透明物の一時 Bounds は次のカメラの入力を読む前にも復元する。仮想影の動的 caster は `TryGetWorldBox` が Logical 姿勢から範囲を求める。近傍パッチの Picking は形状から元オブジェクトへの対応を既存の回帰で確認した。仮想影のページ画像、実マウス入力、単体 Player の確認は今回の証跡には含まれない。CPU 見本の結果は Legacy Light Probes の補間点についての検証であり、APV や URP の全シェーディングの正解を与えるものではない。
