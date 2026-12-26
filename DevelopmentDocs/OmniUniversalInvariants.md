# Omni の普遍条件

この文書は、Omni の座標、描画、入力、生成物、ライフサイクルを変更するときに守る共通契約である。作業の入口は [README](README.md)、検証方法は [Verification](Verification.md) を参照する。

## 座標と有限値への変換

- `Logical` の `Scalar`、`Position3`、`Quaternion` と `Transform` の raw 値が位置・姿勢の正本である。Unity `Transform` は有限な表示 Proxy であり、正本ではない。
- `Logical.Transform` を新規作成するときは Unity のローカル姿勢で初期化する。以降は Component や GameObject を再有効化しても論理位置・回転・スケールの raw 値を保持する。単精度で表現できない間隔や安全域外の姿勢を、表示 Proxy から読み戻して上書きしない。
- `Logical.Transform` の派生キャッシュはデシリアライズ後に必ず無効化する。Hot Reloadでprivateな有効フラグだけが復元されても、復元されないworld位置・基底を安全域判定に使わない。serialization callbackでは有効性だけを落とし、Unity APIや変更通知を呼ばない。
- `Scalar` は Q95.96 の固定小数点（192 bit、3 limb）である。範囲は ±3.96×10²⁸ m、分解能は 2^-96 m ≈ 1.26×10⁻²⁹ m。回転の成分（`RotationScalar`）は Q1.126（128 bit、2 limb）である。保存値は位置・長さを 3 limb、回転を 2 limb で書き、位置・長さの 2 limb（旧 Q95.32）は同じ数値として読む。単位型（`Duration` など）も `Scalar` と同じ 192 bit の raw を使い、小数部のビット数は型ごとに固定する。
- 巨大な絶対座標や精度を要する値を早期に `float` へ狭小化しない。Logical 空間で差分を求め、カメラ基準へ正規化した描画・Proxy・GPU 境界でだけ有限値へ変換する。
- `Logical` の演算の丸め・範囲外・失敗条件は、各 API の XML コメントが実装と一致していなければならない。食い違いを見つけたら、実装が正しい場合は挙動を変えずに XML を直し、呼び出し元が守る契約は `Omni.Logical.LogicalAssert`（`UNITY_ASSERTIONS` が定義された Editor と Development Build でだけ検査し、リリースでは呼び出しごと除去される）で検出する。検査は違反をアサーションログで知らせるだけで、例外を投げず、戻り値と制御フローを変えない（検査の有無で結果が変わらない）。`Logical` の数学のソースは、Unity の外の `Tools/LogicalMathCheck`（Unity の管理アセンブリを参照するが Unity のエンジンは無く、`UNITY_ASSERTIONS` を定義しない）でもそのままコンパイルできる状態を保つ。
- Camera／View ごとの投影、Near、比較表示、キャッシュ状態は分離する。View A の処理後に View B を処理しても、A を再描画した結果は A 自身の状態だけから復元できる。
- Standard と Radial の座標変換、深度、Culling、Shadow、Picking は同じ空間契約を満たす。ある描画経路だけが正しく見えることは、全経路の正しさを示さない。
- 影の caster と receiver は同じ物理位置 `OmniRadialShadowPhysicalPosition`（Logical の object-eye 差分 + native Camera 位置）を使う。Logical Camera が安全域外で Unity Transform が proxy になっても、片側だけが proxy 値を読む構成を作らない。巨大移動前後で影の画素数が一致することを、影 on/off の対照で確認する。
- 自動透視投影の Game Camera で、保存済みの Far が描画用 Far より遠く、主光源の影距離が描画用 Far に収まる場合、Unity の方向光の影を計算するときは保存済み Far をカメラ属性に使う。GPU の対数深度行は保持する。通常は元のカリング行列を使い、Unity の Terrain を物理位置で描く条件を満たした場合だけ、影処理が設定したカリングを解除して保存済み Far の範囲を収集する。描画後はカメラとカリングを元に戻す。

- 自動カリングの判定では、変更する Near または Far に Unity のカリング行列が追従することを確認する。投影行列とビュー行列の積は、積和の丸め方で Unity 内部と 1 ULP 異なる場合がある。再計算値との一致や許容差で所有者を決めない。追従しない行列は設定者の値を保ち、クリップ面の変更も戻す。

## Direct3D の対象

- Omni の Direct3D 対応は Direct3D 12（D3D12）に限定する。Direct3D 11（D3D11）は対応対象外とし、製品実装、通常ビルド、定例の開発試験・性能比較、正式受入、代替経路に含めない。唯一の例外として、不具合の原因特定に必要な切り分け試験では D3D11 を使用できる。その結果は原因調査の証跡として扱い、対応実績や合格判定には使わない。
- 通常の Windows の Direct3D 試験では起動時に `-force-d3d12` を指定し、ログで D3D12 を確認する。利用できない場合は未実施の理由を記録し、D3D11 へ切り替えない。
- この制約は Direct3D のバージョン選択に適用する。WebGPU、Vulkan、Metal の扱いは別に定める。

## 描画と照明

- 透明物のソートでは VFX と通常 Mesh の中心を同じ空間で扱う。VFX が一時的な world Bounds を受け付けない場合、自己中心の単眼透視 Game Camera の共有描画で Logical が無効なら、安全域、カリング距離、Near と Far の内側に箱全体が入る共有 Mesh だけ元の物理 Bounds に戻す。中心だけの移動、描画順の固定、外部が設定し直した範囲の上書きはしない。安全域外の precise 対象は標準カメラに切り替えた時点で復元を確認する。
- Terrain を地表パッチへ分割しても、各パッチは元の Terrain の焼き込みライトマップ番号と UV の拡縮・オフセットを使う。地表全体の UV を保持し、再割り当てや解除も次の有効化で同期する。
- Unity の自動透視投影でインスタンス描画する対数 Terrain Graph は、対応条件を満たす間、Unity Terrain に地表と LOD の決定を任せる。遠景の BaseMap パスが参照する物理投影は論理 Far 以内に収める。変換済みパスが使う対数深度の投影行と主光源の影距離を維持し、描画後に保存済みの Near／Far と自動投影へ戻す。ネイティブ描画の境界は、同じ Far を設定した標準 Terrain の実描画と近傍の物理距離を両方確認する。

- 同じシーン・カメラ条件で対数描画へ変換する場合、変換元の標準描画が実際に示す挙動を互換性の基準とする。標準に既知の不具合があっても、その再現に必要な入力・判定規則を対数側へ引き継ぐ。元の不具合を直す変更は別件として記録し、標準の比較画像を差し替えて互換性の改善と判定しない。対数側で意図して拡張する表示範囲は、標準範囲との互換性とは別に確認する。

- 透視カメラの変換済み Fullscreen Shader Graph では、World／Absolute World の Position が深度のクリア値を読んだとき、元の Unity Camera Far 上の位置を使う。面の深度を書いた画素では、その面の物理位置を使う。Scene Depth ノードと描画範囲には論理 Far を使う。

- 暗黙の Light Probe を使う Renderer（`BlendProbes`、明示 `probeAnchor` なし、有効な静的 lightmap なし）の保守的な world Bounds は、適用前の中心を維持したまま必要な描画範囲を包む。再適用による範囲拡張でも同じ中心を使う。Unity が境界中心で評価する Probe が切り替わると、Oasis の Shadowmask に画素差が出る。適用条件と対照は [6.6.8 の測定記録](Plans/History/UnityPatchInvestigationInventory.md#描画復元実操作) にある（実装 `59e772cfd`）。

- object位置からのfragment深度はCoreの `OmniRadialResolveFragmentDepth` に集約する。2引数APIは通常clip、3引数APIは明示的なConservative opt-inを受ける。`OmniRadialRasterClip` と同じopt-inを全対象passへ渡し、同じpreciseなprojected値で真near/farと深度を求める。頂点clipと同次object位置は `OmniRadialInvariantLogicalClip` / `OmniRadialInvariantObjectClip` / `OmniRadialInvariantDepthPosition` を通す。デモの旧helperは互換委譲で、深度の別実装を持たない。POM・raymarch・点中心の入力位置、および既存深度のコピー・履歴・scene depth復元は用途を維持する（[深度統合](Plans/0.1.0/RadialDepthUnification.md)、[監査](Plans/0.1.0/RadialDepthAudit.md)）。

- Legacy Renderer、BRG、Terrain、VFX、Scene View、Game View、Player は、それぞれの責務を保ったまま同じ Logical／Radial 空間規約へ接続する。
- 製品対応済みの URP Renderer は `Forward` と `Forward+` に限定する。`Deferred`、`Deferred+`、独自 Renderer は対応済みとして扱わず、Radial Camera を含む Player build では生成前に Fail Closed とする。この検証は、カメラが使う Renderer だけでなく、ビルド対象の品質レベルが参照する URP 資産の全 Renderer に及ぶ（URP は 1 つでも Deferred の Renderer があると、使わなくても全 Shader の GBuffer パスを Player に入れ、Shader variant のコンパイルを増やすため。`OmniForwardRenderingPathValidator.TryValidateBuildTargetRenderers`）。2D Rendererは、RadialCameraのカメラが使うPlayer buildをFail Closedとする（URPの2D ShaderはRadial変換の対象外で、Radial版もアダプターも持たない。別カメラで描いて合成する）。同じ検証は、ビルド対象のURP資産のRenderer一覧に`Assets/Developer`のRendererが入っていることも拒否する（開発用サンプルが製品のURP資産を書き換えると、URPが全Rendererの和でShader variantを残し、ビルドが大きく長くなり、variantの上限も超えるため。`OmniForwardRenderingPathValidator.DescribeDevelopmentRenderers`）。
- Physical Lighting Data を正しく注入できない Lit 経路は Fail Closed とする。根拠のない照明結果を表示してはならない。
- Forward+ で反射プローブのブレンドとアトラスを有効にした対数透視カメラで描画用 Far を短縮するときは、元のカリング錐台に入り、短縮した Far より影響範囲全体が遠くなる有効な Reflection Probe を補う。短縮した Far に届くプローブは追加の延長を要求しない。影響範囲を物理奥行きで評価し、元の Far と既存の投影精度制約を適用する。表示範囲の正本は論理 Far とする。
- Radial の写像、深度（`SV_Depth`）、Physical Lighting Data は、品質レベルやビルド対象によって変えない。品質は利用者の URP 資産と Quality Settings が持ち、Omni は品質プロファイルも品質の keyword も持たない（`ShaderVariantPolicy.md` の「品質・能力・内容の分担」）。
- Radial の Shader は Shader Model 4.5（OpenGL ES 3.1 相当）を必要とする。RadialCamera を含む Player build は、Shader Model 4.5 未満の Graphics API（WebGL 2、OpenGL ES 3.0、macOS の OpenGL）を含むとき、Web で WebGPU だけになっていないとき、0.1 で対応外のモバイル（Android、iOS、tvOS、visionOS）のときに Fail Closed とする（`OmniBuildTargetCapabilityValidator`）。Player には Material を URP 原本へ戻す仕組みが無いので、実行時に Radial を止めても表示は直らない。
- Omni 0.1 は DOTS／Entities Graphics の描画を対数レンダリングの対象にしない。SubScene や Entities Graphics の描画 Entity を検出したら、対数切替と Player Build（RadialCamera と SubScene の併用）を変更前に Fail Closed とする。対応は ver0.2 で扱う（`CurrentWork.md` の RENDER-EG-001、RENDER-SRPB-001）。
- Radial 対応 URP Lit の Base／Normal／Lightmap UV は、mapped clip-W ではなく物理 clip-W に基づく透視補間を維持する。View Scale M の変更で同一物理面の模様が滑ってはならず、Forward と Alpha／DepthNormals の UV 規約も一致させる。Decal Projector の投影 UV は別経路として検証する。
- 間接描画の Grass は、自己中心の透視投影で Unity のカメラと草の座標系が一致する場合、物理 clip-W で葉の頂点を渡して論理 Near で切る。頂点の物理投影は変換元の Grass と同じ演算条件を使う。カメラ相対位置を透視補間し、描く画素の対数深度と遠端判定に使う。ShadowCaster はライトの物理投影で描く。
- ネイティブ `BillboardRenderer` の対応判定は `BillboardAsset.material` を読む。SpeedTree 7 Billboard の Forward・DepthOnly・DepthNormals では、透過判定と色に使う UV を物理空間の透視補間で揃える。
- 手書き Radial シェーダー（`RadialInject.hlsl` の `OmniRadialCameraRelativeToHClip` 等で頂点を写像し、`OmniRadialDepthPosition`／`OmniRadialResolveFragmentDepth` で深度を戻すもの。各デモの `*DepthInvariance.hlsl` を使うものを含む）は、自己中心の透視投影で、位置・深度・視線だけでなく、**fragment で模様や陰影に使う物理 varying もすべて**同じ物理 clip-W の補間へ戻す。具体的には、頂点で `OmniRadialDepthPosition` の同次 w を varying へ掛けて渡し（`uv * w`）、fragment で同じ w で割る（`uv / w`）。UV、頂点で補間する長さ・高さ・色の座標（`extra` など）、法線・接線のように面の上で変化する値が対象で、面の内で一定の値は掛けても割っても変わらない。画面上で幅を決める billboard の corner、Screen Position、instance/stereo ID は物理属性と区別する。正投影・客観表示・剛体アンカーで同次 w が 1 の経路は既存の写像を維持する。戻さないと、写像後の clip-W による補間のまま、三角形の中で模様が視点によって滑る（輪郭と深度は正しいので、形は崩れず、目地・窓・帯の線が折れて見える）。この歪みは M が大きいほど、また頂点ごとのカメラ距離の比が大きい三角形（長い壁・天井）ほど大きく、カメラを上下左右に動かすと現れる。URP Lit 系の UV は生成器（`HlslRadialSurfaceUvRewrite`）が、Shader Graph の対応 mesh pass の物理 surface 属性は `RadialWarpNode.hlsl` の Pack／Unpack wrapper が補正する。手書きシェーダーは書く側でこの契約へ接続する。任意の Custom Interpolator は意味を判定できないため自動補正に混ぜない。新しい手書き Radial シェーダーは、模様のある面を持つなら、追加時に「カメラを上下に動かして目地・格子が直線のままか」を同じ視点の前後比較で確認する（2026-10-24、Asteria の壁・天井で再現。`CurrentWork.md` の RADIAL-HANDWRITTEN-VARYING-001）。
- Radial が有効な間の `Renderer.bounds` は、描画するカメラごとに書き換わる保守 Bounds で、物理の範囲ではない（`RadialRendererBoundsRegistry`）。物理の位置関係（交差、包含、距離）の判定には、元 Mesh の bounds を Transform で変換した物理の Bounds を使う。`Renderer.bounds` を使うと、直前に描いたカメラ次第で結果が変わる。
- Decal は「変換前／変換後の標準表示／変換後の対数表示」×「Scene View の変形前／変形後／標準カメラ」の全てで表示する。状態の切替は Decal Projector の Material も含め、変換前と変換後の Decal Shader を混在させない（`DecalMatrixTests`、`RadialComparisonDisplay.md`）。変換できない Material は通常「診断表示」にして切替を続けるが、Decal Projector の Material が変換できないときは、変換前の Decal が対数の深度で位置のずれた絵を出すため、Scene を変える前に切替を失敗にする（`RadialRenderingSwitch.DescribeUnconvertibleDecalMaterials`、`DecalMixedStateTests`）。
- Scene BRG の Light Probe 補間は表示用world座標ではなく、Probeが焼かれた有限空間の物理点を使う。通常world空間と焼成空間が一致するSceneへ不要な変換を追加せず、別空間を明示するRootは `OmniLightProbeSpaceRequirement` と `OmniLightProbeSpace` の一致をPlayer Build前にFail Closedで検証する。
- 焼成 Reflection Probe（Baked、Dynamic Objects なしの Custom）には Reflection Probe Static の Renderer だけを写し、影も static な caster だけから作る。Scene BRG も、焼成する Probe の位置に置かれた Reflection Camera の Camera view と、その描画中の Light view では Reflection Probe Static の resident だけを描く。Realtime／Dynamic Objects ありの Probe と Play 中は全 resident を写す。
- Legacy backend は Unity 標準の Light Probe 補間のままで、`OmniLightProbeSpace` による焼成空間への写像を行わない。表示 Root を移動した Scene では Light Probe で照らす物体の照明が変わるため、Reflection Probe は製品の Scene BRG backend で焼く。
- URP APV の焼成座標と表示座標が異なるRootは、公式 `ProbeVolumesOptions.worldOffset` によって平行移動だけを対応付ける。Rootと焼成Rootの回転・scaleが異なる場合、または同時に複数の有効なAPV対応がある場合は適用せず、明示した `OmniAdaptiveProbeVolumeSpaceRequirement` をPlayer Build前に検証する。Volumeの共有Profile assetは変更しない。
- 通常 URP の Screen Space Ambient Occlusion は post-warp depth／normal を物理 view depth として解釈するため、Radial Cameraへ未補正の標準SSAOを適用しない。生成済みRadial対応SSAOを接続する際は、共有resourceだけでなく実行中Featureのshader cacheとAAO PassのMaterialまで一致を検証する。未知のURP内部形状や別所有者のshaderは書き換えずFail Closedとする。Terminalの特定Camera／backendでの成功を、Scene View、Player、他の尺度・描画経路の受入へ一般化しない。
- 通常 URP の Screen Space Shadows Renderer Feature は、深度からワールド位置を復元して物理座標のシャドウマップを引くため、Radial の深度では影が黙って消える。Feature が持つ Shader の参照（Renderer 資産の保存済み参照）を、生成した Radial 対応版へ差し替えて接続し、接続しない有効な Feature がある Radial の Player ビルドは Fail Closed にする。URP 側の形（Shader の置換の目印、Feature の型と field）が違えば何も書かずに止める。別の所有者の Shader は上書きしない。版ごとの懸念事項は [URPUpgrade/UrpVersionNotes.md](URPUpgrade/UrpVersionNotes.md)。
- URP の共有 Camera MotionVectors Shader には Omni 対応 Shader を設定し、Camera packet の有無で Standard と Radial を分岐する。Camera ごとに共有 Shader 参照を書き換えない。XR 用 Camera MotionVectors は別リソースであり、現時点の対応範囲へ含めない。
- URP は Camera MotionVectors を深度の前処理（prepass／depth copy）の直後に描く。それより後の注入点で深度を書く描画（VirtualGeometry の地形など）の画素は、その時点では空（無限遠）として扱われ、カメラの回転だけの動きになる（SolarSystem の金星の近景で、周回すると地表が背景と同じ向きに流れて縁の外へぼけた。2026-11-11）。後から深度を書く描画は、深度を Camera Depth Texture へ同期した後に、同じ Shader の `Camera Motion Vectors Late Depth` パス（ZTest Less）で、motion vector の深度より手前になった画素だけを描き直す（`VirtualGeometryRenderFeature`）。物体の MotionVectors パスが書いた画素は上書きしない。確認は SolarSystem の `blur-probe:<天体>:<dx>:<dy>:mv`（天体の表面の点の実際の動きと書かれた動きの差）。
- URP の Motion Blur は各画素を自分の動きの向きに沿って混ぜるだけで手前と奥を区別せず、速く流れる背景がほとんど動かない手前の物の色を拾って縁の外へもやを出す。動きが正しくても消えない。奥行きを見る Motion Blur が要る Scene は `OmniMotionBlur`（Volume）と `OmniMotionBlurFeature`（Renderer）を使い、URP の Motion Blur を併用しない。回る天体のように表面は動くが輪郭は動かない物では、輪郭の外へ色を出しても、輪郭の内側へ奥の色を入れてもならない。`OmniMotionBlurFeature` は Core に Shader を持たず、マテリアルの欄に付けた Fullscreen の Shader Graph（URP 標準の深度の書き方）を 1 回の全画面処理で描く（元の色は `_BlitTexture`、動きは `_MotionVectorTexture`、強さ・上限・標本数は `_BlurSettings`）。マテリアルが無ければ何もしない。Radial では Omni の切り替え（Renderer Feature が持つマテリアルも対象）が変換した Graph へ差し替える。SolarSystem は `SolarMotionBlur` の Graph を使う。Graph は次で輪郭を守る。色を広げるのは、その点が通った線分（Motion Vector が示す前回の位置から今の位置まで）の上だけにする。球の表面の点は前のフレームでも円盤の内側に映るので、線分は輪郭を出ない。動きを先へ延長したり、動きの長さだけを見て向きを見ない重みを使ったりしない（速く回すと縁の画素にも大きな動きが書かれ、縁の外へにじむ）。奥の色を手前の物へは混ぜない（Graph からは前のフレームの深度を読めず、今の画像だけでは回る球と平行に動く物を区別できない）。画面上で物がずれるとき（視点を振るなど）は、ずれた分だけ縁がぼける。VirtualGeometry の互換 Renderer Feature の一覧に `OmniMotionBlurFeature` を入れてある（無いと VG が描画をやめる）。
- 標準 Mesh（Lit／SimpleLit／BakedLit／Unlit）、標準 Particle、SpeedTree 7／8、Terrain surface、Spatial Mapping は、それぞれ専用 rewrite または sidecar の深度・物理照明契約を通す。手書き inline URP Lit を頂点ワープだけで成功扱いにしない。
- Terrain の tree/detail foliage は Terrain surface と別の配置・所有経路であるため、Shader 変換だけで対応済みとみなさない。
- Near の論理条件、Unity projection の clip plane、CPU culling 条件は別の責務である。[LogicalNearClip仕様](LogicalNearClip仕様.md) を正本とする。
- View Scaleの入力MはCameraに設定されたNearとLogical Nearから求め、描画スコープで同期したhardware nearを再入力しない。CPU設定・GPU packet・安全なprojection nearは同じ写像（S = 1 固定）から導出する。
- 自己中心Radial（Scene Viewの主観、Game View）では、写像が視線方向を保つため、安全域内の画像はStandardと同一画面でなければならない（位置・遮蔽・照明・影・Lightmap）。安全域外はStandardで表示できないため、Radial描画だけで表示する。
- Scene Viewの補助描画（安全域の面・辺）は、同じRepaintでシーン描画が実際に使ったcamera packet（写像中心、eye marker、曲線とM）と深度補間の規約だけから座標系を作る。設定元RadialCameraから曲線や視点を組み直さない。packetが得られない回は描かない。面のラスタのクリップは、隅を含むfarまで広げた専用の投影（`_BoundaryClipVP`）で行い、シーンのfarやfar/near比の契約に依存させない。深度（SV_Depth）だけはシーンと同じ確定投影（`_BoundaryVP`）で出す。通常編集は境界線だけを表示し、シーンを覆う塗りつぶし面はScene View単位の明示設定でのみ表示する。
- Renderer収集外の描画経路も独自のcamera packet writerを追加せず、`RadialGlobalRenderSystem`のCamera別packetへ要件登録する。Omniの外のパッケージは公開入口`ExternalDrawPaths.Register`を使い、BRG用camera-relative instance dataは要求できない。Shader globalの必要性、Scene Viewへ実ジオメトリを提出する事実、BRG用camera-relative instance dataは別の要件として合成し、一方の存在から他方を推論しない。
- Renderer 収集外の描画経路（`ExternalDrawPaths` に登録する独自の描画）も、Scene View ごとの表示の指示に従う。Omni は Renderer・Terrain・BRG を自分で隠せるが、外部経路の描画は止められない。そのため外部経路は、カメラごとの指示（比較表示で実物を隠す `ExternalDrawPaths.SuppressesComparisonTargets` など）を自分で読み、描かない（2026-11-23、Earth2 の地表が「変形後 None」でも出続けた）。Omni が新しい表示の指示を足すときは、外部経路が読める公開の入口も同時に用意し、配布物のリファレンス（`Assets/Omni/Core/Documentation/ShaderApi.md` の「外部描画経路」）へ書く。シェーダーが対数かどうかは問わない。
- 有効化した安全域の面は、ベイク・Probe・照明の入力にはならない。視線が箱へ入る側の面も描き、外側から見たとき境界の物体に半透明の色を乗せる（面より奥にある物体には色が乗り、面より手前の物体には乗らない。安全域の内側の物体の表面にも色が乗る）。境界面のGPU診断は実行中だけ面を有効化し、完了時に元のScene View設定へ復元する。

## Picking と入力

- Picking の結果は `Hit`、`Miss`、`Unavailable` を区別する。GPU または Unity の Picking 結果だけから空クリックを断定しない。
- ホバー表示とMMB表面アンカーは、ポインター先端の同じGPU ID画素、投影、深度契約から対象を決める。周辺画素へ吸着せず、Colliderや選択中心を表面取得の正本にしない。
- ホバー輪郭は選択を書き換えず、対象単体だけを描いたIDマスクの外形をGPUで合成する（手前の遮蔽物は輪郭に影響しない）。静止中の再描画では有効なScene View単位マスクを再利用し、画面全体のマスクをCPUへ読み戻さない。
- MMBパンは開始時の表面点、視点、投影、ポインター位置から毎回絶対計算する。透視では開始時の表面奥行き、正投影では投影サイズに空間移動量を従わせ、物体のLogical配置を変更しない。
- 実入力を検証する前に、UI Toolkit Overlay、Toolbar、他の Panel が入力点を覆っていないことを確認する。
- 実入力の検証で、入力の後に Unity が受けた期待どおりの入力イベントが 0 件なら、その観測は `Unavailable`（`InputNotDelivered`）である。記録は入力を消費も変更もしない。観測の間に他の自動化の要求やテスト実行があった記録は、届いた入力の証拠にしない。
- ユーザー操作の回帰確認は、直接 API 呼出し、`Selection.activeGameObject` の設定、内部状態の書換えで代替しない。該当する OS／Editor／Player 入力経路を使う。
- Editorの選択状態はUnityのグローバルSelectionを正本とする。Entity選択は`EntitySelectionProxy`を維持し、選択用GameObjectや展示物専用のCPU Pickingへ置き換えない。AdapterはLogicalナビゲーション、標準Hierarchy表示、輪郭所有権だけを補完し、対象の生存確認に失敗した場合はFail Closedする。
- 選択輪郭は選択全体に対して単一の所有経路を使う。Omniが完全に扱えるGameObject／Componentだけはカスタム輪郭、Entity Proxy・非GameObject・混合選択はUnity標準輪郭とし、両方を同時に描かない。Unity標準輪郭の元のユーザー設定を強制的に有効化しない。

## BRG とキャッシュ

- BRG の状態は Camera GameObject ではなく Camera Component Entity ID ごとに扱う。backend generation と culling sequence を組にして評価する。
- Scene BRG の group-level bounds は Camera 依存の頂点変形を通すための有限な view 近傍 Proxy とし、宇宙全体を包む固定 Bounds を使わない。実 instance の可視性は culling callback で判定し、Directional Shadow の caster 範囲を巨大な Bounds で汚染しない。
- Unity は BRG の描画命令を Camera の Culling Mask で絞らない。Scene BRG の culling callback が、batch の layer を `cullingLayerMask` と照合して外す（`RadialSceneBatchBackend.IsLayerExcluded`）。
- 対数 Player のビルドでは、BRG 対象が0件の Scene にも検証済みのマニフェストを埋め込む。項目が0件の場合、読み込み済みの全 Scene が検証済みなら通常描画を続け、未準備の Scene があれば構成不備を報告する。無効な項目や衝突も引き続き構成不備として扱う。
- Forward（Forward+ ではない）の Camera では、Unity 標準カリングへ渡す Renderer Bounds に非ワープ（物理）の範囲も和集合で含める（`RadialGlobalRenderSystem.ResolveIncludeUnwarpedCullingVolume`）。Forward の追加ライトは、Unity が Bounds とライトの範囲の重なりで決める物体ごとの一覧で渡るため、ワープ後の Bounds だけだと物理位置のライトと重ならず一覧が空になり、追加ライトが当たらない（RENDER-FWD-LIGHT-001）。シェーダー側で一覧を迂回する案（`_AdditionalLightsCount.x` は物体ごとの上限で可視ライト数ではなく、配列の使われていない部分に古いライトが残る）は採らない。
- URP Forward（Forward+ ではない）は追加ライトを物体ごとの一覧で渡し、BRG の物体はそれを読めない。Forward の Renderer で描く Game／Scene View の Camera がある間は Scene BRG を使わず Legacy で描く（Fail Closed。`RadialSceneBatchRendererService` の Forward 判定、描画直前にも確認する）。自己中心の単眼透視 Camera では、標準の描画距離に収まる通常 Mesh の物理 Bounds を Forward 描画中に使い、物体ごとの Reflection Probe・追加ライト・影の選択を保つ。通常の骨格で全材質が不透明な共有経路の SkinnedMeshRenderer も、同じ条件ではカリング前に一時 Bounds を解放する。これにより、離れた Reflection Probe を保守範囲の重なりだけで選ぶことを防ぎ、骨の動きに追従する Unity の Bounds または外部指定の Bounds を使う。透明な材質を含む骨格はソート用の写像中心を保つ。視線の横方向は写像で変わらないため、画面外の投影物にも適用する。物理の near／far やレイヤーの描画距離で欠落し得る物体、Observer・ステレオ等の非対応経路は保守 Bounds を使うため、Forward の Probe 選択が標準と異なる場合がある。持続的な保守 Bounds を使う MeshRenderer の Light Probe は、probe anchor の無い物体を Unity が world Bounds の中心で引くため、保守 Bounds の中心を物体の元の Bounds の中心に保つ（`RadialRendererBoundsRegistry.TryApplySharedFailOpen`、`SharedFailOpenBounds_KeepAuthoringCenterForLightProbeSampling` が固定する。保守 Bounds の中心を原点にすると、Garden のランタンが約76 m離れた暗い位置の Probe を読んだ）。この持続的な範囲の中心は適用時の値を保持する。焼成空間への写像（`OmniLightProbeSpace`）は Legacy 経路には入っておらず、ver0.2.0 で行う（`CurrentWork.md` の LIGHT-PROBE-SPACE-001）。
- 追加ライト（Spot／Point）の影の caster は、URP が Unity Transform の位置で錐台判定する（world custom Bounds は見ない）。影を落とす追加ライトがある間だけ、安全域外の MeshRenderer と Light の Unity Transform を、描画 Camera ごとの「native Camera 位置 + Logical 相対位置」へ所有権つきの表示用代理として置く。代理は Logical の正本を変えず、安全域内の対象には付けず、culling 前に親から順に確定させ、ライトの影の解除・Radial の解除・`RenderProxyRegistry` の復元で必ず解放する。`FiniteSkinnedPresentation` の専用 root は所有者自身が同じ物理位置へ置き、毎フレーム原点へ戻す（SHADOW-HUGE-001）。
- 安全域外の Point／Spot は、影の有無によらず、描画 Camera ごとに「Camera の元の位置 + Logical の差」へ置く（`RadialLightPresentation`。光とその安全域外の Logical の祖先を、所有権つきの表示用代理として置く）。Camera の元の位置は、安全域外で Unity の world 位置が原点から 2¹⁶ m より遠い Camera にも、原点の近くの格子の端数として与える（`RadialCameraPhysicalOrigin`）。Logical の祖先を持たない安全域外の光は置き直せないので、`OmniValidator` が知らせる。写像して描く Camera の far は、Point／Spot の照らす範囲まで広げる（物は写像で far の内側に描くので見え方は変わらない）。far は near との比の上限で縮められるので、それより遠く Camera が範囲の中にある光は、描く間だけ平行光（Camera の位置での減衰を掛けた強さ）として見せ、描き終わったら戻す。Camera が範囲の外で遠くの物だけを照らす光は照らさない（LIGHT-FAR-001、`OmniValidator` が知らせる）。
- Renderer 抑止、BRG 所有、visible packet、GPU 画像は別の観測点である。画像比較の前に対象が実際に描画されていることを確認する。
- fragment深度を全対象passで書くshaderだけが、能力Tagと既定offの `_OmniRadialConservativeDepth` で保守的raster深度へopt-inできる。真のnear/far範囲とdepthはfragmentで判定し、可視・Depth・DepthNormals・両Picking経路へ同じ実効material/MPB値を渡す。Shadow等の非対応passへ無条件適用しない。詳細は [SolarMeshConservativeRasterDepth](Plans/0.1.0/SolarMeshConservativeRasterDepth.md)。
- Play中とPlayerでは、Scene BRGが自動収集したRendererと元のMaterialへの変更を、`RadialSceneBatchRendererService.ApplySourceChanges` が毎フレームの `LateUpdate` の最後（実行順31000）に見つけて反映する。`enabled` は表示だけを切り替える。batchの分け方や描く物が変わる設定（影、Layer、Mesh、Material、外部MPB、元MaterialのRender QueueとShader）は、そのRendererだけを通常描画へ戻し、次の再構築で条件を満たせば戻す。元Materialの値は、実行時だけの複製へ写し、BRG用Materialの資産を書き換えない。変更を記録や通知に頼らず、residentを作った時の値との比較だけで見つける。編集中の変更は、Editorの準備が扱う。
- 明示登録したRendererの変更は見比べない。登録の持ち主が既存handleの `MarkDirty` で知らせる（毎回Meshを替える月面岩などを通常描画へ落とさないため）。`enabled` と破棄だけは、明示登録でも見つける。通知だけのために登録・解除して所有権や自動収集の扱いを変えない。
- Play中とPlayerでBRG用Materialが無いMaterialを使うRendererは、そのRendererだけを通常描画へ残し、Scene全体のBRGを止めない。編集中と明示登録では、不足を構成不備として報告する。
- 自動収集したRendererのMaterialがSubmeshより多いときは、そのRendererを通常描画へ残す（UnityはSubmeshより多いMaterialを最後のSubmeshへ重ねて描くが、BRGはSubmeshごとに1つだけ描くため）。静的バッチは材料スロットの数だけ描くので対象外。Editorの準備は、この条件でMaterialを減らさない。
- Submeshより少ないMaterialしか無いRendererでは、BRGもMaterialの数だけ描く。Unityと同じく、Materialの無いSubmeshを別のMaterialで補わない。明示登録も同じ。
- Play中とPlayerの通常描画でLogical姿勢のRendererへ割り当てるMaterialの複製（`RadialRuntimeMaterialCopies`）は、元Materialの変わった値だけを写す。複製へ直接書かれた値と、Omniがカメラごとに書く値を消さない。元Materialの資産は書き換えない。
- キャッシュの正本、version stamp、lease、resident slot と generation、復元条件は [OmniRenderCacheCoherencyArchitecture](Plans/0.1.0/OmniRenderCacheCoherencyArchitecture.md) を正本とする。

## 負荷の上限

- 上限（予算・件数の打ち切り）は、守る負荷の種類（CPU の頂点処理、描画ごとの定数、GPU の塗り）ごとに持ち、その負荷を生む処理だけに掛ける。処理の置き場所が変わったら（CPU から GPU へ移すなど）、掛けている上限を同じ変更で見直す。別の負荷の上限に達したことを理由に、関係の無い表示まで止めない（2026-11-23、CPU 時代の頂点上限が GPU で描く対応点の線とワイヤーフレームにも掛かり、EarthToMoon で線が 1 本も出なかった）。
- 上限は注記に書いた単位（物の数、頂点の数）で数え、効果の無いもの（画面で 1 画素に満たない線など）には消費させない。打ち切る順番は、その機能が見せたいものが残る順にする（近い順に配ると、変形の中心の近くの「長さ 0 の線」で使い切った）。
- 打ち切った件数は利用者に見える形で報告し、受入の確認では、上限に当たる規模の Scene（頂点の多い物と遠い物を含む）で、機能の出力が実際に出ることを数で確かめる。

## 生成物

- Shader、Material、VFX、Shader Graph の生成物は生成元、manifest、変換規約から再生成できる状態を維持する。対数シェーダーの不具合調査では、[Radial Shader Generator の手順](RadialGenerator.md#正本と生成物)に従って一時編集で仮説を検証し、恒久修正を変換器に反映する。
- 再生成後も GUID、Scene／Material 参照、RenderQueue、Keywords、Pass、Properties を保持する。変換経路と命名は [RadialGenerator](RadialGenerator.md) を正本とする。
- 生成元から再生成できるもの（Radial 変換の出力、録画・動画、package sample の取り込み、ログ、テスト結果、ビルド出力）は git で管理せず、`.gitignore` に入れる。
- Radial 変換の出力（`Assets/Radial`）は追跡しないが、GUID 台帳（`ProjectSettings/Omni/Generated.manifest.json`）は追跡する。変換した Shader・Graph・HLSL の GUID は、元の資産の GUID と種類だけから計算し、記録しない（`OmniGeneratedShaderGuid`）。追跡中の `.mat`／`.unity` が生成物を GUID で参照してよいのは、Shader なら計算した GUID のとき、Material とベイクの記録なら台帳に載っているときだけ（`GeneratedShaderReferenceTests`）。出力先は元の根を写す（Assets 由来は `Assets/Radial/User`・`Project`、Packages 由来は `Assets/Radial/Packages`。`RadialMaterialConverter.GetOmniOutputPath`）。
- 例外として管理するのは次のものに限る。(1) 追跡中の Scene、Prefab、設定、配布物から GUID で参照されるもの（生成器は既存の `.meta` が無いと GUID を保てない）。(2) 実行時や Player ビルドに必須で、自動生成の工程が無いもの。(3) 再生成が重い、または環境に依存するもの（ライトのベイクなど）。
- 現在の例外は `Assets/Omni/Core/Generated/StandardUrp`、`Assets/Developer/Verification/Core/Generated`、`Assets/Developer/Verification/Integration/Generated`、`Assets/Omni/Experimental/Demos/Dots/Generated`、EarthToMoon のカメラの Timeline ベイク（`Timeline/*PoseBake.asset`）である。自動生成と GUID 固定の工程ができたものから、追跡を外す。例外の生成物は、生成元の変更と同時に再生成してコミットする（値の形式だけを変換で済ませない。変換した値は生成器の出力と一致しない）。
- EarthToMoon の乗り物のベイク（`Timeline/JourneyRides.asset`・`LunarGateRides.asset`、2026-10-09 から）は追跡せず、`.meta` も管理しない。GUID はコードの定数（`EarthToMoonRideBakeAssets`）が正本で、Editor が無いときに固定 GUID で作り直す（起動・ドメイン再読み込みの後、`EarthToMoonSceneBuilder.Build()` と `EarthToMoonPlayerBuilder` の前、Player ビルドの前処理）。同じ生成器から作るカメラのベイクと揃っていなければならない。
- URP 更新で include、関数、Pass、resource フィールドの anchor が変わった場合は、部分変換を継続せず生成または build を失敗させる。対象 Unity／URP 版で sidecar、Camera MotionVectors resource、Shader compile、Forward／Forward+ の回帰を再確認してから対応版とする。

- Editor の検査・変換は、URP がすでに描画したかどうかで結果を変えない。SubShader の Pass やタグは `Material`／`Shader.passCount` からではなく、URP 用 SubShader から読む（`OmniUrpSubshader`）。`Shader.globalRenderPipeline` は URP が初めて描画するまで空で、そのあいだ Material は代替 SubShader を見るため、起動直後の自動処理、batchmode、CI で判定が変わる。
- 本体の置き場所に依存しない。本体は開発プロジェクトでは `Assets/Omni/Core`、利用者のプロジェクトでは UPM の `Packages/com.alonecraft.omni`（Core）に置かれる。Quick Start は Asset Store 向け Core に同梱し、GitHub Releases では別の `com.alonecraft.omni.samples` も使用できる。Asset Store の大型デモは別配布の `Omni-Demos-<version>.unitypackage` で、同じ版の `com.alonecraft.omni.experimental` を導入した利用者プロジェクトの `Assets/Samples/Omni/<version>/Demos` に取り込む。本体の C# とシェーダーに `Assets/Omni/Core/...` を直書きしない（C# は `OmniProductPaths`、シェーダーの include は相対パス、生成するシェーダーの include は `OmniProductPaths.Combine`）。本体はデモに依存しない（依存は配布の書き出しが止める）。
- 配布物（`OmniDistributionPackageBuilder` の製品 root）は、外部から取り込んだ資産（Unity 公式サンプル、package の `Samples~` や Templates の複製、TMP Essentials など）を含まない。package の資産は GUID で参照し、複製しない（例外はライセンス表記付きの Radial fork）。依存の閉包は配布物・package・組込み資源で閉じ、配布ビルダーが書き出しの前に検査して、違反があれば止まる。

## Reload と状態復元

- Scene Reload、Domain Reload、複数 Scene View、F フォーカス、明示的な Camera 置換では、View Entity ID と Scene 世代ごとに状態を分離する。
- 一時的な表示切替や Still Capture から戻るときは、必要な `SetActive` を先に完了し、最後に親から子の順で Logical raw 値を復元する。見た目だけでは精度の復元を証明できない。
- 収束しない更新を無期限待機や再試行で隠さない。有限の更新で成立しない場合は、原因を可観測な失敗として扱う。

## 観測の有効性

- 撮影・テスト・計測の結果は `Passed`、`Failed`、`Unavailable` の 3 値である。`Unavailable` は観測そのものが無効だったことを表し、合格でも不合格でもない非成功である。外部ランナーの終了コードは 0／1／2。
- 前提（読み込まれている Scene の集合、Play・コンパイル・更新・他のテスト実行、Editor の前面、遮蔽、観測窓の前進、実行されたテストの件数と名前、対象画素、対照、実入力の到達）が崩れた観測は、計測が合格でも `Passed` にしない。前提が満たされたときだけ、計測の合否が `Passed`／`Failed` になる。
- `Unavailable` にするには、前提が崩れたことの観測された証拠（理由）が要る。証拠の無い不合格を、原因が製品以外に見えるという推測だけで `Unavailable` にしない（例: 撮り直しても画像が baseline と違うだけでは遮蔽と見なさない。遮蔽物（baseline と同じ位置に写る静止したものも、その撮影だけに現れたものも）は、その外にも広がる変化の理由にしない。ある測定の領域の遮蔽を、遮られていない別の測定の不合格の理由にしない。撮影が 1 枚も無い終了で、遮蔽を理由にしない。Scene View がある状態で論理の視点を読めない、段の fixture の対象（Moon、RadialCamera）を解決できないなど、製品や fixture の経路の失敗を前提の崩れにしない）。
- 観測の後始末（Editor の状態の復元）の失敗と、前提を評価できなかった終了は、観測の外の基盤の失敗なので、前提が崩れていても `Failed` にする（崩れた前提の理由は併記する）。前提の報告として読めないもの（理由の無い `Unavailable`、理由のある `Passed`）は成功側へ倒さない。
- 撮影や表示の状態を読む前に、対象の View の描画が設定の後に進んでいることを前提にする。進まないまま読んだ画像や状態は `Unavailable`。BRG の経路で描画が進んだのに BRG の culling が進まなかったことと、BRG が有効にならないことは製品の失敗で、前提の崩れではない（`Failed`）。
- 比較型の観測で、比較の参照（期待画像）の対象画素が 0 または背景だけなら `Unavailable`。実際の画像だけで対象が背景になった（描画されない）のは計測の結果なので `Failed`。対象が見えること自体を検査する観測では、画素 0 は `Failed`。
- 観測の手段が、確かめたい層を写すことを先に確かめる。`capture-sceneview` は Scene View の重ね描き（比較表示、対応点の線、Wireframe）を写さないので、その有無を画像の差分で判定しない（差 0 でも「描かれていない」の証拠にならない）。写らない層は、描いた数・長さなどの数で確かめる（`comparison-status`、`verify-comparison-connection`）。機能を有効にするだけで、出力が出たことを確かめない試験は、その機能の受入に数えない。
- テスト実行は独立した観測の集まりとして扱う。実行されたテストに不合格があれば、他に無効の理由があっても `Failed`（理由は併記する）。
- `Unavailable` を自動再試行で `Passed` に変えない。同じ Run ID の中で再実行しない。
- 独立した複数の観測の集計は、`Failed` が 1 件でもあれば `Failed`、無ければ `Unavailable` が 1 件でもあれば `Unavailable`、全件 `Passed` のときだけ `Passed`。0 件の集計は `Unavailable`。
- 判定の正本は `Omni.Editor.Diagnostics.OmniObservationPreconditions`（入力が値だけの純粋関数）である。

## Unity・URP の版によって描画誤差が変わるとき

- 版による誤差の変化は、版別変換の漏れや共通の計算式の誤りを疑う手掛かりになる。差の大小だけで原因を Unity、URP、Omni のいずれかに決めない。両版で同じ誤差が出ても、共通の計算が正しいとは限らない。
- 各版で同じ場面の標準描画と対数描画を一組ずつ撮る。Unity の完全版、解決した URP、変換器、元と生成後の Shader、描画経路、GPU と Graphics API を記録する。カメラ、内部解像度、時刻、乱数、ジッタと履歴、素材とアトラスを揃え、揃わない条件を明記する。
- 各版内で許容適用前の差を測り、標準同士、対数同士も比べる。同じ面・画素を対応付けられる場合は、同じ色空間での符号付き RGB 差（対数 − 標準）が版間でどう変わったかを調べる。標準側の変化も記録し、画素数や最大 ΔE00 だけで判断しない。
- 片方の版だけで差が増えた場合は、元 Shader の変更、変換規則の適用、実際に選ばれた Pass・キーワードを先に照合する。次に投影、透視補間、深度、照明、後処理の順で最初に差が生じる段階と差が増幅する段階を分ける。深度の符号化が異なる場合は、同じ空間に戻した距離や面の前後関係を比べる。
- 計算の正しさは幾何学的な交点や物理投影の補間式などの独立した基準でも検証する。原因候補を一つずつ変えて復元し、両版で再現性と新たな誤差を確認する。標準との互換性と物理的な妥当性は別々に記録し、版差だけを根拠に許容条件を緩めない。

## 変更時の確認

仕様、実装状態、検証済みの事実は別の情報種別である。コードに存在するだけの挙動を承認済み仕様へ昇格させず、過去の実行記録を現在の検証結果として扱わない。証拠の種類と Gate の選び方は [Verification](Verification.md) を参照する。

- Unity のコンパイル成功を `isCompiling == false` や `scriptCompilationFailed == false` だけで判定しない。変更後の最新の `Tundra build success` が、最新の `error CS` より後に記録されていることを確認する。
- 代表 Scene や一部 Shader の成功を、全 Shader、全 Camera、全投影、全 Player 構成の成功と混同しない。検証範囲の外は「未検証」と明示する。
