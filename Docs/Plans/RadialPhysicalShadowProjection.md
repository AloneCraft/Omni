# 物理投影で影を生成し、Radial のクリップと深度を維持する候補

## 観測

Fantasy Kingdom の同一カメラ・同一時刻の標準近距離と通常 Radial を比べると、RGB の最大チャンネル差が16を超えた画素は518,400画素中44だった。標準の自動投影と一様な写像単位換算を組み合わせた診断26では0画素、最大チャンネル差は53から4へ減った。標準とカスケード球・半径は一致し、影行列には微差が残った。Height Fog、Cubemap Fog、SSAO、太陽の影を維持した。診断を解除した Radial は診断前とRGBA全画素一致し、PlayMode 2件と作業コピーの入力復元が成功した。

診断26の証跡は `TestResults/SampleProjects/20261104-tree-edge-26-mapped-unit-control-retry01-result/mapped-unit-comparison.json`。診断24と25も合わせると、Unity が影を作る際の自動投影状態が、このサンプルで残っていた差の主因と判断できる。

## 次の候補

診断26の倍率 `g = authoredNear / mappedNear` は透視カメラの画面上の方向と近クリップ境界を保つ。自動投影の遠面が `F` のとき、従来の写像空間では遠面が `F/g` へ動く。通常のシェーダーパスは頂点のハードウェアクリップに依存するため、一様倍率のまま製品に移すと遠方の可視性が変わる。

標準の自動投影を Unity に渡し、Radial の描画には従来の確定済み GPU 投影 `Pmap` と逆行列をカメラごとに保持する案を先に検証する。標準投影を `Pphysical` とすると、`Pphysical⁻¹ × Pmap` は従来の写像位置を標準投影で同じ同次クリップ値にする変換になる。GPU の各パスでは `Pmap` を直接使えば追加の除算を避けられる。物理 shadow caster、ライト、影のカスケード計算には従来どおり物理座標を渡す。

Native の可視判定が新たに Renderer を落とさないことは別に検証する。標準投影と従来投影の視錐台をそのまま等しいと仮定しない。通常 Renderer の代理 Bounds と BRG の view culling を確認し、必要なら native 視錐台に対する保守的な代理範囲と、Radial の既存最終判定を組み合わせる。物理照明・影のための非ワープ範囲も既存どおり候補に含める。有限な代理範囲を保証できない条件では、従来の投影経路で描く。

深度テクスチャには従来の Radial 深度を符号化する。全画面の復元処理は同じ Radial 逆投影で読む必要がある。標準の逆投影を暗黙に使う URP の Renderer Feature やモーションベクトル履歴については、それぞれ同じ深度契約に接続できる条件を確認する。標準投影だけを使うパスが残る場合は、その構成を新経路の適用条件から外す。任意のカスタム投影、正投影、中心の異なる Observer、XR やカメラスタックを、単一の自己中心カメラの試験結果で受け入れない。

診断28のraw深度を物理投影のraw値へ換算してから逆投影する方法は、撮影条件の分離用に使った。float32の参照計算では、通常Zで物理とRadialの近・遠比が異なると、変換時に異なる深度が同じ値へ丸まった。4組の近・遠面を通常Zと逆Zで各1,025点ずつ比較したところ、変換後に物理投影で復元する経路の最大相対誤差は約5.55%、Radial投影から直接復元する経路は約0.0000101%だった。計測の基準は同じ量子化済みraw値からの倍精度復元。GPUによる深度の量子化誤差とは区別する。詳細は `TestResults/SampleProjects/20261104-product-acceptance/split-projection-depth-precision.json`。

製品候補では、実際に描画へ使うRadial投影と対応する深度の復元をCamera Componentごとの描画状態へまとめる。描画先のY反転やGPUのNDC規約を既存の投影と揃える。頂点とfragment深度は `RadialInject` と `RadialDepthEncoding` の共通入口を使用し、Fullscreen Graph・Decal・SSAO・Screen Space Shadows・VFXは同じraw値を同じ投影で復元する。Fullscreen Graphの物理Eye深度を読み書きする処理と、Radialの深度バッファを読み書きする処理は、それぞれの投影パラメーターを使う。BRG粒子の投影とモーションベクトルの現在・前回状態も別に監査する。新方式を有効にする前に、A→B→Aで描画と深度が戻ること、影用の投影が画面用パスへ漏れないことを実機で確認する。

URP 17.6の同梱ソースでは、Fullscreen Graph、SSAO、VFXの `VFXSampleDepth` が深度テクスチャのraw値を読む。Decal ProjectorとScreen Space Shadowsの `ComputeWorldSpacePosition` 呼び出しは、通常Zの経路でNDCへ変換済みの深度を渡す。候補32では入口ごとに規約を明示し、共通のRadial深度復元へ渡す。Soft Particleはsceneと粒子自身の深度をRadial投影で読んで物理距離差を計算し、URPの後段が読む調整済み深度は後段の物理投影規約で符号化する。

VFX Decalは生成されるパスを確認する。URPの `ComputeWorldSpacePosition` を呼ぶ経路に加えて、VFX Graph 17.6の `ParticleDecals/Pass.template` には `UNITY_MATRIX_I_VP` を直接乗算する形があり、関数マクロだけではその経路へ届かない。対象グラフの変換済みソースで実際の形を確認し、直接乗算経路が出力される場合は変換器側でも接続する。候補32の静的差分からこれらのGPU合格は推定しない。

カメラのモーションベクトルは、Radialが書き込んだ深度から現在のカメラ相対位置を復元し、逆写像した位置を前回の中心・カメラへ移して求める。投影分離を使う場合、ここでも共通のRadial深度復元を通し、視点の回転だけを適用して現在のカメラ相対位置を得る。現行どおりraw深度を出力し、通常のカメラの計算も維持する。候補33では通常Zと逆Zで5深度ずつ、横移動時の前回画面座標を数値比較し、物理投影で直接復元する対照との差を確認した。実際のモーションベクトル画像、Object Motion、VFX、履歴の切り替えは実機で確認する。

## 検証順

1. 専用コピーで標準の自動投影下でも、従来の Radial 投影を渡した Forward、Depth、DepthNormals の同次クリップ、書き込んだ深度、深度復元を揃えられるか確かめる。近・遠面の内外、視錐台の隅、面をまたぐ三角形を使う。
2. 物理影と写像後の可視性を別々に確認する。通常 Renderer と BRG、A→B→A のカメラ切替、標準への復帰、Fog・SSAO の描画を対象とする。
3. 製品候補で標準近距離、Omni近距離、Omni 100m、Omniの共通巨大座標 `1e21` を撮り、木・影・霧の存在と画像差を保存する。全経路の整合と適用条件の確認を経て採否を決める。

## 現在の検証結果

- 診断27はDirect3D 12の専用RenderTextureで8条件を検証した。近・遠クリップの内外と横断、画面隅、GPU深度とその逆投影、DepthOnly／DepthNormals後のEqual描画が従来のRadialと一致した。物理投影だけを使う対照では、クリップ面外の三角形まで描かれ、誤った逆投影では2.0の深度が約2.20へずれた。
- 診断28の初回F移行後、モデルPrefabの名前と位置の上書きが試験シーンに保存されず、木の認識と配置が以前の試験と異なった。3本を識別できるようにした再試行では、木が同じ原点に重なる配置で標準との差を41画素から0画素へ減らし、最大チャンネル差は37から2、Omni近距離と巨大座標はRGBA全画素一致だった。PlayModeは2件合格し、入力は完全に復元された。以前の配置との比較には、3本の上書きを明示的に保存し、再読込後の座標とPlayModeのLogical値を検査する。
- 3本の配置を復元した診断28の再撮影でも、標準近距離との差は44画素から0画素、最大チャンネル差は53から4へ減った。Omni近距離と巨大座標のRGBAは全画素一致し、霧・影・SSAOを保った4条件を `Docs/VerificationArtifacts/SceneBrgColor/20261104-edge28` に保存した。PlayModeは2件合格し、入力を復元した。一般のカリングや深度を利用する機能の受入は次の検証に残る。

## 画面用と影用のカリング

通常Rendererは `ApplyConservativeRadialCullingBounds` が写像後の範囲をUnityへ渡す。物理カメラの視錐台が同じ視線方向でRadialの近・遠面を包含するときは、視錐台テストで候補が新たに落ちることはない。一方、物理カメラの近面が奥、または遠面が手前にある場合は、従来の代理範囲だけでは画面内の物体がCPUで落ちる。側面が一致する自己中心の透視投影に限定して、この問題を別に検証する。

代理範囲を補う場合は、従来の保守的な写像後Boundsをカメラ空間の軸平行箱で包み、Radialの近・遠面で深さ方向を切り詰める。その箱の各頂点について、視線方向と逆深度の比率を保ったまま物理カメラの近・遠面へ対応づける。奥行きが `z`、Radial範囲が `[Nm,Fm]`、物理範囲が `[Np,Fp]` なら `q=(1/z−1/Fm)/(1/Nm−1/Fm)`、変換後の深さは `1/(q/Np+(1−q)/Fp)`。xとyは新旧の深さの比で換算する。切り詰めた箱では分母が正なので、各軸の範囲は8頂点で包める。最終のUnity座標へ丸める際は外側へ余裕を取る。既存の物理照明・影用Boundsも和集合に含める。この補助Boundsは可視候補を残すためだけに使い、GPUへ渡す位置や深度は変えない。

`RadialSceneBatchBackend.Culling` は通常のRadialカメラとLight viewではインスタンスをUnityの平面で絞らない。ただしUnityがコールバック前に見るBRG全体のBoundsは `SetSharedCameraPacket` で更新され、当該カメラの近面に依存する。物理の近面が確定した後に、同じCamera Componentのpacketと有限な全体Boundsを公開する。Light viewでは既存の物理影の入力を保ち、カメラ用の補助Boundsを宇宙全体へ広げない。

倍精度の参照計算では、物理側の近面を奥にし遠面を手前にした対照で、Radial空間の深さ0.4と950が既存Boundsだけでは外れることを確認した。代理範囲の換算後は、4種類の近・遠面の組み合わせ、866箱、10,392点で視線・範囲の検査が通った。次の実描画では、通常RendererとBRGそれぞれについて近面側・遠面側の内外、面をまたぐ形状、カメラA→B→A、地面への影を確認する。Unityの実カリングやオクルージョン、Forwardの物体別ライト一覧が変わる影響はこの計算から推定しない。

## Pickingの投影

URP 17.6のShader GraphのScene選択とPickingは、`SHADERPASS_DEPTHONLY` と共通の `BuildVaryings` を使う。この経路では画面描画と同じ頂点フックが使える。Omniのクリック用GPU Pickerは別のコマンドで、カメラ投影にクリック範囲の切り出しを掛ける。アルファ切り抜きは元MaterialのScenePickingPassを使い、BRG所有と不透明の経路は専用Pickerシェーダーを使う。

切り出しはclip空間のX・Yだけを拡大し、Wに比例したオフセットを加える。Z・Wは変えない。同一Camera Componentの描画状態を取得し、物理投影とRadial投影に同じ切り出しを適用する。Radialの深度を書き込むパスには、その描画状態から得たRadial深度を渡す。クリック時に現在の物理カメラ投影だけを読み直すと、画面描画とPickingの近・遠面が分かれる。

中央・偏心・対角の4種類の切り出しで、物理とRadialのX・Yの写り方が一致し、両方のZ・Wが切り出し前の値を保つことをC#参照計算で確認した。通常Zと逆Z、背面バッファとRenderTextureの向きも検査した。実GPUでは、描画とSelection IDのマスクをアルファ切り抜きとBRGで比較し、近・遠境界とCamera A→B→Aを確認する。Scene Viewの実入力は別に検証する。

## 製品側の適用条件と残る受入

製品経路は、Radialが有効な自己中心の単眼透視カメラで、Unityの自動投影を所有でき、物理視錐台が既存の写像視錐台を包含する場合に投影を分離する。画面のX/Y/Wが同じであることと、GPU投影のZ行が描画先の向きによらないことを実際の行列から検査する。独自投影、正投影、XR、中心の異なるObserver、包含関係を満たさない組合せは既存の写像カメラ経路を維持する。代理Boundsの拡張候補を、未検証の生産経路へ暗黙に採用しない。

物理影には作者のnearと自動投影を渡す。画面・深度のZ行は `_RadialGlobal_SplitProjection` のzwに、分離とGraphの物理ラスタの有効状態はxyにまとめ、既存のCamera Component別packetから順序付きで公開する。前回packet、無効化、復元でも同じ所有権を維持する。カメラ状態の保存・解除は `RadialCameraProjectionOverrides`、行列対の検査は `RadialSplitProjectionContract` が担当する。

Runtimeの104ソースのC#コンパイル、Terrain・SpeedTree 7/8・BakedLit・粒子・SSAO/GTAOの147段階の生成・コンパイルとMaterial参照復元、5件のカメラ状態EditMode試験を経て製品ソースへ反映した。Mainのコンパイルは終了コード0、変更後のTundra成功2回、C#エラー0、Core入力ハッシュ不変を確認した。正式生成器で書き出した候補CoreのSHA-256は `1d2d5d11a0e031b03d39eac0aae4122aa0ec1dc6141b6f6d1980671f294d0647`。正式版の置き換えはしていない。

製品packetを使う4条件も、Unity `6000.6.6f1`／URP `17.6.0`／Direct3D12で確認した。実験側からCamera投影や分離状態を書き換えず、`SubmitRenderRequest(StandardRequest)`で同一プロセス・同一時刻の標準近距離と標準100mを対照に撮影した。標準とのRGB最大差>16は近距離・100mとも0画素、最大差は4と3。近距離と共通`1e21`のRGBAは全画素一致した。カスケード球は標準と一致し、影行列の最大差は近距離`8.94e-8`、100m`5.96e-8`。HeightFog、CubeMapFog、SSAO、太陽影を維持し、3本の木を目視と非表示対照で確認した。標準との最大4の微差を完全一致とは扱わない。

原画像、対照画像、比較JSON、XML、候補CoreとSHAは [製品4条件の証跡](../VerificationArtifacts/SceneBrgColor/20261105-product-split-01/README.md) に恒久保存した。PlayMode `SpeedTreeObservationTests.Radial` は1/1、専用コピーの全入力ハッシュは復元済み。元の実行証跡は `TestResults/SampleProjects/20261105-tree-product-split-01-result`、Mainは `20261105-main-split-compile-result`。これらはPlayer、任意のRenderer Feature、XR、全対象サンプルの受入を代替しない。包含しない条件の代理Bounds拡張は未採用のままとする。

同じ製品Coreで `SpeedTreeMotionObservationTests.ProductCameraHistory` も1/1成功した。480×270の6サンプルで深度・モーションの非有限値0、移動する前景63,236画素を得て、往復時と異なるCameraを挟んだ場合のベクトル最大差は0だった。Shaderグローバル値やCamera投影の実験的な介入はなく、異なる作者レンズ値を持つ実Camera Componentを使った。証跡は上の恒久保存先の `motion` と `TestResults/SampleProjects/20261105-tree-product-motion-history-01-result`。全入力ハッシュは復元済み。全物体の変形モーションやXRの受入とは分ける。

小規模Player受入は、Runtime・HLSL・変換器が同一の新候補 `9847a6e71a34f5e29c6d912857dfe25cb8dd8282eee202d0911d08b5247cf7c0` で成功した。Unity `6000.6.8f1`／URP `17.6.0`で、準備・変換・ビルド・1シーンの実行を通過し、Build Error0・Warning40、実行時Shader Error0、木3本と独立した影の対照を確認した。DirectDraw4件、設定・入力・元サンプルの復元も確認。描画外のCPU Shader変数を必須とした旧Player08はFailedのまま保存し、Player09で観測方法だけを修正した。初期のDOTSビルド失敗と依存hashの原因・修正証跡は同じ恒久保存先の `player/build03`、`player/import-hash05`、`player/import-state-ab06`、成功結果は `player/build-shadow-observation09`。この小規模試験をSpeedTree7/8、任意Featureや全サンプルの受入へ広げない。

## 100 m の葉の輪郭を切り分けた対照

2026-11-04 の Fantasy Kingdom の専用コピーで、Unity 6000.6.6f1／URP 17.6.0／D3D12、960×540 の画像を比較した。物理影投影を分離した診断31（候補 SHA-256 `ae67be06dd809363f28b68db35bba56e2ca6fafc6a44f82997e58eb9231a9935`）では、標準100 mとのRGB差が16を超える画素は4、最大差は97だった。自己中心の透視描画で葉の頂点のラスタ位置と透視補間も物理側へ切り替えた診断34（候補 SHA-256 `ce1f799a116f95bd91299528c9ee82cc24e6d06cb2807bf3f8170bd0803220f1`）では、同じ比較で0画素、最大差3だった。両診断の標準100 m画像は同じSHA-256だった。 当時の代表画像と同じSHA-256の収録先は、[標準100 m](../VerificationArtifacts/SceneBrgColor/20261105-product-split-01/05-standard-100m-reference.png)、[診断31のOmni 100 m](../VerificationArtifacts/SceneBrgColor/20261104-edge28/03-omni-far-100m.png)、[診断34のOmni 100 m](../VerificationArtifacts/SceneBrgColor/20261105-product-split-01/03-omni-100m.png)。

元の画像、比較JSON、実行記録はローカルの `Docs/VerificationArtifacts/SceneBrgColor/20261104-edge31` と `20261104-edge34` に保管する。この対照の範囲は当時の候補とシーンに限る。
