# Radial の奥行き・照明位置・模様を「面と視線の交点」から作る

## 背景

- EarthToMoon の本編 250〜257 秒で、月側のケーブル（`MoonTether`、1 区間 500 km）が手前の通路・壁・床の上に描かれる（`DevelopmentDocs/CurrentWork.md` の RADIAL-LONG-TRIANGLE-DEPTH-001）。
- 既知の制約「とても大きな 1 枚の面が、近くの物体を覆う」（`Assets/Omni/Core/Documentation/KnownBehaviours.md` の 4、検証 Scene `Depth/D04_HugeFloorLimit`）と同じ系統。今の対応は「利用者が細かく分割する」。
- 利用者の判断（2026-11-13）: 分割で避けるのは長さに比例して本数が増えるので採らない。DX12 を前提にしてよい。交点方式と奥行き対数補間を検証 Scene で見比べられるようにする。

## 現状の観察

- 奥行き対数補間: 頂点で `OmniRadialDepthPosition`（物体座標 × 重み、重み）を varying `omniDepthPositionOS` に入れ、GPU が三角形の中を補間する。画素で `xyz / w` して物体座標へ戻し、`OmniRadialResolveFragmentDepth` が写像・投影して `SV_Depth` へ書く。照明の位置（`OmniRadialReconstructPhysicalWorldPosition`）と模様（`uv * w` → `uv / w`）も同じ補間に頼る。
- 式は三角形の長さによらず正しい。崩れるのは GPU の補間の桁（Editor、254 秒で確認）。
  - 区間を分けると 50 km 以下で正しく、200 km 以上で崩れる。
  - 倍率 500 km のまま三角形だけ 31 km 以下に割ると正しい（`tether-tess`）。
  - 復元した位置を縞で表示すると、崩れる区間ではケーブルのどの画素も同じ位置になる。
- 試作（生成済み HLSL を一時的に書き換え、元に戻した）: 頂点の法線から面の平面を作り、補間なし（`nointerpolation`）で渡して、画素で視線との交点から奥行きを作る。500 km の区間のまま 250・254・257 秒で正しく隠れた。ほかの面は奥行き対数補間との奥行きの差が 0.1% 未満。色のパスだけに入れると、奥行きを先に描くパスとの照合に落ちる（全パスで同じ計算が要る。これは奥行き対数補間も同じ決まり）。
- DX12 の Editor（Unity 6000.6.8f1）では、`#pragma use_dxc` と `#pragma require barycentrics` を付けると、画素シェーダーが 3 頂点それぞれの値（`GetAttributeAtVertex`）と重心座標（`SV_Barycentrics`）を受け取れる（`PerVertexAttributeProbeTests`、実際に描いて確認）。指定が無いと `ps_6_0` 向けになり拒否される。
- 今の生成済み Radial シェーダーは DXC を使っていない（`use_dxc` の指定は 0 件）。
- 崩れは BRG（Scene BRG のまとめ描き）の経路で起きる（2026-11-13）。EarthToMoon で BRG を止めると、ケーブルを含め何も描かれない（Unity の座標が大きすぎて通常の経路では描けない）。単独の GPU 試験（`RadialFacePlaneDepthTests`、通常の経路で `DrawMesh`）では、生成済みの Lit・`Omni/RadialGlobalLit` とも、長さ 500 km〜5 万 km、Logical の近接面、写像の強さ、位置の指数 0〜27 のどれでも崩れが再現しない（生成済みの Lit は正しく描き、`Omni/RadialGlobalLit` は長い帯を近い面で切って描かない）。
- 検証用シェーダー `Hidden/OmniVerification/RadialFacePlaneLit`（通常の経路）は、長さ 1 km〜5 万 km と位置の指数 27 で、手前の板を正しく残す（同じ試験）。
- 奥行きの検証 Scene（`Depth/D01`〜`D04`、`DepthVerificationSceneBuilder`）には、過去の実装と今の実装を切り替えて比べる仕組み（`DepthVerificationStage`、過去分は `Hidden/OmniVerification/DepthHistory`）がある。
- 検証 Scene の操作パネルは日本語・英語の文言を持つ（`OmniVerificationUiText`、実行環境の言語で決まる）。見本の横の説明文字と、言語を手で切り替える操作は無い。

## 過去設計から引き継ぐ仕様

- 全ての奥行きのパス（色、DepthOnly、DepthNormals、Picking、影）は同じ演算順で同じ値を書く（`precise`、`RadialInject.hlsl` の共有関数）。
- 視点が写像の中心に無い表示（俯瞰）、正射影、剛体アンカーは今の経路を維持する（`OmniRadialDepthPosition` の早期 return と同じ条件）。
- Logical の近接面の切り取り（`_RadialGlobal_LogicalNearClip`）と保守的な深度（`OmniRadialConservativeDepthActive`）の契約を変えない。
- 生成済み資産を直接直さず、変換器（`HlslRadialDepthRewrite` ほか）へ反映して再生成する（AGENTS.md）。

## 目的

1. 三角形の長さによらず、奥行きが正しい（分割を利用者に求めない）。
2. 照明に使う位置を、同じ交点から作る。
3. 模様（UV）を、交点の重心座標から作る。
4. 交点方式と奥行き対数補間を、検証 Scene で切り替えて見比べられる（長い物、巨大な床、丸い形、真横から見る面、照明、模様）。
5. 見本の横に、何を見るかの説明文字を置く。日本語と英語を切り替えられる。ほかの検証 Scene にも入れる。

## 非目的

- WebGPU での交点方式（DX12 を前提にする。WebGPU は奥行き対数補間のまま）。
- 写像が大きく曲がる範囲で、三角形の輪郭そのものが本来の形とずれる問題（頂点ごとの写像の限界。視点が写像の中心にある通常表示では、輪郭は視線方向を保つので正しい）。
- Shader Graph・VFX・手書きシェーダーへの展開（まず URP の Lit 系で確かめ、結果を見て別に決める）。

## 提案設計

### 計算（画素ごと）

1. 頂点シェーダーは、各頂点の「物体座標」と「カメラからの相対位置（Logical、仮数と指数）」を補間なしで渡す。
2. 画素シェーダーは 3 頂点の値を読む（`GetAttributeAtVertex`）。
3. 面の向きは、物体座標の 3 点の外積を法線の基底（`OmniRadialNormalBasis`）で写して作る（物体座標は小さい数なので桁落ちしない。頂点の法線は使わないので、丸い形でも面そのものの平面になる）。
4. 平面までの距離は、向きと 1 頂点の相対位置の内積。
5. 画素の視線（`SV_Position` と投影行列から作る。写像は視線方向を保つ）と平面の交点 X を求める。
6. 奥行き: X を写像して投影し、`SV_Depth` へ書く（写像以降は奥行き対数補間と同じ関数）。
7. 照明の位置: X から作る。
8. 模様: X の、3 頂点に対する重心座標を求め、3 頂点の UV を重み付けする。

真横から見る面でも奥行き対数補間へ戻さない（戻す先が長い三角形で壊れているため）。交点が作れない画素（視線が平面と平行、または交点が後ろ）は描かない。

### 精度

- 4 と 8 は、遠い頂点の相対位置（例: 375 km）から近くの値（例: 12 m）を出す。float 1 つだと頂点までの距離 × 約 1e-7 の誤差（375 km で約 3 cm）。
- 第 1 段階は float 1 つで作り、検証 Scene に「長さを 10 倍ずつ伸ばした見本」を置いて、どの長さで崩れるかを測る。崩れる長さが製品の範囲に入るなら、4 の内積だけを float 2 つ（上位と下位）で計算する（頂点シェーダーではなく画素シェーダー側の内積になるため、負荷を測ってから決める）。

### 段階

- **段階 1（検証用シェーダーだけ）**: `Hidden/OmniVerification/DepthFacePlane` を新しく作り、`DepthVerificationStage` に「面と視線の交点」を足す。製品の変換器・生成物には触らない。検証 Scene `Depth/D05_LongTriangle` を足す。
- **段階 2（製品）**: 段階 1 の結果を利用者と確認してから、変換器へ入れる。DXC への切り替えの影響（コンパイル時間、既存の受入）をここで測る。

### 検証 Scene `Depth/D05_LongTriangle`

見本（それぞれ、奥行き対数補間と交点方式を切り替えて見る）:

| 見本 | 見るもの |
|---|---|
| 長い帯（1 km・100 km・1 万 km・100 万 km）と手前の枠 | 帯が枠に正しく隠れるか。長さの限界 |
| 巨大な床 1 枚（D04 の 1×1 と同じ）と上の箱 | 床が箱を覆わないか |
| 帯をほぼ真横から見る視点 | 抜け・段差が出ないか |
| 円柱・球（滑らかな法線） | 面の境目に段差やちらつきが出ないか |
| 長い帯に格子の模様 | 模様が流れず、等間隔か |
| 長い帯に点光源・影 | 照明の当たる位置が正しいか |

説明文字: 見本の横に置く。日本語・英語の両方を持ち、操作パネルの切り替えで表示を替える。同じ部品をほかの検証 Scene（`Depth/D02`〜`D04`、`Lighting/*`、`Decal` など）にも足す。

## 影響範囲

- 段階 1: `Assets/Omni/Core/Verification/`（Shader、Runtime、Editor の builder、README）、`Assets/Omni/Development/Tests/`（試験）。製品の描画は変わらない。
- 段階 2: `Assets/Omni/Core/Editor/Manager/Hlsl/`（変換器）、`Assets/Omni/Core/Runtime/Sharders/RadialInject.hlsl`、生成物（`Assets/Radial`）全て、Picking、影のパス、受入一式。

## 移行手順

1. 段階 1 を実装し、EditMode の GPU 試験と検証 Scene の撮影で確かめる。
2. 利用者が検証 Scene で新旧を見比べる。
3. 段階 2 の変換器の変更を別の設計の追補として書き、合意してから着手する。
4. 段階 2 の後、`KnownBehaviours.md` の 4 と `CurrentWork.md` の該当項目を更新する。EarthToMoon の 250〜257 秒を同じ手順で確かめる。

## テスト計画

- `PerVertexAttributeProbeTests`（追加済み）: 3 頂点の読み出しと重心座標が DX12 で使えること。
- 段階 1 の GPU 試験（`LogDepthGpuTests` と同じ作り）: 長い帯の手前に置いた板が、奥行き対数補間では隠れず（修正前に失敗する証拠）、交点方式では隠れること。短い三角形で、新旧の奥行きが一致すること。丸い形で面の境目の奥行きが連続すること。模様の位置が解析値と一致すること。
- 検証 Scene の撮影: 見本ごとに新旧を撮って並べる。
- 段階 2: `Tools/Invoke-OmniAcceptance.ps1 -Profile OmniRelease` の段階別検証（変更に近い短い Gate から）。

## リスクと対策

| リスク | 対策 |
|---|---|
| DXC へ替えると、既存のシェーダーの結果やコンパイル時間が変わる | 段階 1 は検証用シェーダーだけ。段階 2 で実測し、問題があれば「交点方式を使う材質だけ別の変種にする」案へ切り替える |
| 1 つの頂点を複数の三角形が共有するとき、3 頂点の並びが三角形ごとに違う | 平面・重心座標は並びによらない式にする（外積の向きだけ、表裏で符号をそろえる） |
| 遠くの小さい三角形で、相対位置の差から作る値が粗い | 面の向きは物体座標から作る（相対位置の差を使わない）。重心座標の誤差は三角形の大きさ以下に収まることを試験で確かめる |
| 交点が作れない画素を描かないことで、真横の面に抜けが出る | 検証 Scene の真横の見本で確かめる。抜けが目立つ場合は、最も近い有効な交点へ寄せる |
| varying の枠（DX12 は 32） | 交点方式は補間しない値が中心で、奥行き対数補間の `omniDepthPositionOS` を置き換える。段階 2 で数える |

## 未決事項

- [ ] 段階 2 で、全 Radial シェーダーを DXC にするか、交点方式の変種だけにするか（段階 1 の実測後）。
- [ ] float 2 つの内積が要る長さか（段階 1 の「長さの限界」の見本で測る）。
- [ ] 説明文字をほかのどの検証 Scene まで入れるか（まず `Depth/D02`〜`D05`。残りは段階 1 の部品ができてから一覧で確認する）。

## 進み具合（2026-11-13）

- 段階 1 は実装済み。
  - 通常の経路の検証用シェーダー `Hidden/OmniVerification/RadialFacePlaneLit`（GPU 試験 `RadialFacePlaneDepthTests`）。
  - BRG で描く検証用シェーダー `Hidden/OmniVerification/FacePlaneLit`: Radial 用 Lit の写しで、色・DepthOnly・DepthNormals の HLSL（`Assets/Omni/Core/Verification/Shaders/FacePlaneBrg`）を交点方式に書き換えたもの。BRG 用の版は BRG の生成器が自動で作る（BRG 用の生成材質の Shader だけを替えると、BRG は古い生成物とみなして描画を止める）。作り直しは `Tools/Make-FacePlaneVerificationShaders.py`。
  - 検証 Scene `Depth/D05_LongTriangleBrg`（奥行き対数補間と交点方式を Scene BRG で並べる。見本の横に日英の見出しと説明）。
- 確かめたこと: EarthToMoon で構造物の材質を交点方式にして BRG で描くと、250・254・257 秒でケーブルが正しく隠れた（ほかの構造物の見た目はほぼ同じ）。D05 では、奥行き対数補間は長さ 1 万 km・100 万 km の柱が地面の上に線として描かれ（カメラが柱の真ん中にいると崩れにくく、下端から 4 分の 3 の高さで再現）、交点方式は 4 本とも正しい。
- 未確認: 負荷の実測、丸い形での新旧の差の詳しい比較（D05 の画像では違いは見えない）、WebGPU（対象外）、Shader Graph・手書きシェーダー・Picking・影のパス、段階 2（変換器への組み込みと全生成物の再生成）。
- 今の設計との違い: D05 は D01〜D04 の仕組み（通常の経路）ではなく、Logical の遠い枠と Scene BRG で作った（崩れが BRG の経路でだけ起きるため）。奥行き対数補間と交点方式は切り替えではなく、左右に並べた。

## 段階 2 の追補（2026-11-13）

### 目的

製品の変換器（`OmniShaderPatcher` と `Hlsl*Rewrite`）が作る Radial 用の URP シェーダーで、奥行き・照明の位置・模様を「面と視線の交点」から作る。EarthToMoon のケーブル（250〜257 秒）が、材質を替えずに正しく隠れること。

### 対象（第 1 弾）

- 生成済み HLSL の写し（`Assets/Radial/Hlsl/Packages/com.unity.render-pipelines.universal/Shaders`）のうち、上の階層の 10 個: `LitForwardPass`・`SimpleLitForwardPass`・`BakedLitForwardPass`・`UnlitForwardPass`・`DepthOnlyPass`・`DepthNormalsPass`・`LitDepthNormalsPass`・`SimpleLitDepthNormalsPass`・`BakedLitDepthNormalsPass`・`UnlitDepthNormalsPass`。
- 対象外（第 2 弾以降）: 下の階層の 12 個（Terrain・Particles・SpeedTree など）、Shader Graph、手書きの Radial シェーダー、VG。選択（Picking）は、対象の 10 個を使う生成シェーダーでは交点方式に合わせた（下の「実装した結果」）。影を落とすパス（ShadowCaster）は物理の座標で描くので変えない。

### 作り方

1. 共通の計算 `RadialFacePlane.hlsl` を、検証用の場所から製品の `Assets/Omni/Core/Runtime/Sharders` へ移す（検証用シェーダーもこちらを読む）。
2. **SubShader を 2 つにする**（変換器が Radial 用のシェーダーを作るとき）。
   - 1 つ目: 交点方式。対象のパスに `#pragma use_dxc` と `#pragma require barycentrics` を付け、交点方式の HLSL を読む。
   - 2 つ目: 奥行き対数補間（今の生成物そのまま）。
   - Unity は、動かせる最初の SubShader を選ぶ。3 頂点の値を読めない環境（WebGPU、古い GPU）では 1 つ目が使えないので、自動で 2 つ目（奥行き対数補間）になる。WebGPU の Player は今と同じ見え方のまま。
3. 交点方式の HLSL は、変換器が今の生成物から作る。（実装の場所: `HlslSidecarMaterializer.MaterializeRadialLighting` が今の写しを作った後に、対象の 10 個だけ `HlslRadialFacePlaneRewrite` で交点方式の写しを別のパスへ作る。古い写しの検出（`OmniShaderGenerator.IsPassFileSidecarStale`）も交点方式の写しを見る。SubShader の複製は `OmniShaderPatcher.Patch` の最後に行う。書き換えの目印は、深度の書き換えが自分で入れた行（`omniDepthPositionOS` の宣言・代入・`OmniRadialResolveFragmentDepth`）なので、元の URP の書き方に依存しない）。（段階 1 の `Tools/Make-FacePlaneVerificationShaders.py` で手で書いた書き換えを、`HlslRadialDepthRewrite` の規則として一般化する）。
   - 頂点: 物体座標、Logical のカメラ相対位置、UV、法線、接線を補間なしで渡す。ラスタの奥行きを 0.5w に固定する（近い面で切らない）。
   - 画素: 3 頂点の値から面と視線の交点を求め、奥行き（SV_Depth）、照明の位置、視線、UV、法線、接線を作る。交点が作れない画素は描かない。
4. BRG 用の版: BRG の生成器が Radial 用のシェーダーから作るので、2 つの SubShader を持つ元から正しく写せるかを確かめる（写せない場合は生成器を直す）。
5. 変換器の版の番号を上げて、全生成物を作り直す。

### 確かめ方

- 変換器の EditMode 試験（生成物に 2 つの SubShader と交点方式の行が入ること、2 つ目が今の生成物と同じであること）。
- GPU 試験（`RadialFacePlaneDepthTests` を、生成した製品の Lit でも流す）。
- `Depth/D05`: 左（奥行き対数補間の材質）でも、交点方式で描かれて崩れが消えること（奥行き対数補間の見本は、製品の Lit が交点方式になったら比べる相手が無くなるので、D05 の左を「奥行き対数補間に固定した検証用の材質」に替える）。
- EarthToMoon の 250〜257 秒（材質を替えずに）。
- 受入の短い工程（`Tools/Invoke-OmniAcceptance.ps1 -Profile OmniRelease` の、変更に近い Gate から）と、WebGPU の Player で 2 つ目の SubShader が選ばれること。
- 負荷（Windows Player の EarthToMoon の通し再生と、シェーダーのコンパイル時間）。

### 実装した結果（2026-11-13）

- 実装の場所: `Assets/Omni/Core/Editor/Manager/Hlsl/HlslRadialFacePlaneRewrite.cs`（写しの書き換えと SubShader の複製）、`OmniShaderGenerator`（交点方式の写しの生成と古さの検出）、`OmniShaderPatcher`（6.6.8f1。複製を深度のインライン書き換えの前に行う）。交点方式の写しは `Assets/Radial/Hlsl/FacePlane/` の下。交点方式の SubShader には目印のタグ `"OmniRadialDepth" = "FacePlane"` を付ける。
- 選択（Picking・SceneSelection）: 生成シェーダーの選択の Pass は、交点方式の SubShader の中では `OMNI_FACE_PLANE_PICKING` で交点から奥行きを作る（`RadialPickingPass.hlsl`）。Omni の GPU ピッカーは、材質のシェーダーの先頭の SubShader に目印のタグがあるときだけ、交点方式のピッカー `Hidden/Omni/RadialGpuPickerFacePlane`（交点方式と奥行き対数補間の 2 つの SubShader）を使い、それ以外は今のピッカー `Hidden/Omni/RadialGpuPicker` のまま（`OmniSelfCenteredRadialGpuPicker.UsesFacePlaneDepth`）。今のピッカーそのものを交点方式にすると、奥行き対数補間で描く材質（Shader Graph、手書き）と選択の奥行きがずれ、深度の試験が 13 件失敗した（表示と選択は同じ方式にする）。ピッカーは自分の描画先へ描くので、画素の位置を画面の -1〜1 へ直す大きさ（`_ScaledScreenParams`）をピッカーの描画先の大きさにする。
- 確かめたこと: 変換器の試験（`RadialFacePlaneRewriteTests` 5 件）、GPU ピッカーの試験（`OmniSelfCenteredRadialGpuPickerTests` 21 件。生成 Lit が交点方式のピッカーを選ぶ試験を含む）、深度の関門 `run-radial-depth-unification-tests`（307 合格、失敗 3 件は前からある `GraphRadialContractTests`）、EarthToMoon の試験 95 件、生成シェーダーのコンパイル誤り 0。EarthToMoon の 250・254・257 秒で、材質を替えずにケーブルが正しく隠れた。
- 未確認: 負荷、受入の短い工程。WebGPU で選ばれた SubShader は直接確かめた（下の 2026-11-14 の 2 つ目の記録）。
- 負荷の目安（2026-11-13、Editor の Edit Mode、D05 の 1920×1080、各 Camera を 60 回描いて GPU の完了まで待った時間、3 回）: 今の製品（交点方式）7.3・10.6・9.1 ms、旧方式 2（奥行き対数補間と同じ作り）9.6・8.2・10.8 ms。回ごとのばらつき（約 ±2 ms）より差が小さく、見分けられない。GPU の時間だけを分けた計測ではないので、Player の通し再生での計測は残す。
- WebGPU（2026-11-13）: `ShaderData.Pass.CompileVariant` で 1 つ目の SubShader を WebGPU 向けにコンパイルすると失敗した。ただし DX12（D3D）向けでも同じく失敗し、メッセージも無かった（実際の DX12 では描ける）。この方法は証拠にならない。WebGPU の Player で確かめる必要がある（未実施。ビルド先の切り替えで共有 Editor を長く止めるため、複製のプロジェクトで行う）。
- WebGPU の Player（2026-11-14）: 複製のプロジェクト（`OmniAsteriaWebVfx`、Unity 6000.6.8f1）で Asteria の WebGPU 版をビルドした（成功、91.8 MB）。アプリ内のブラウザ（WebGPU 1.0 の adapter あり）で開くと、起動して宇宙の場面（船・星・字幕）が描かれた。コンソールの誤りは既知の SSAO の資源の 6 件だけ（`DevelopmentDocs/Plans/0.1.0/CosmicScaleDesign.md` に記録済み。描画に影響なし）で、シェーダーのコンパイルの誤りは無かった。交点方式の SubShader を持つシェーダーでも WebGPU で動く SubShader が選ばれている、という間接の証拠。どちらの SubShader が選ばれたかを直接見る手段（フレームの解析）は使っていない。
- WebGPU の Player で選ばれた SubShader を直接見た（2026-11-14）: `RadialCamera` が有効になった時に、変換済みの URP のシェーダー（`Omni/Radial/.../Shaders/Lit` など）で仮の材質を作り、`Material.GetTag("OmniRadialDepth")`（選ばれた SubShader の札）を Console に 1 回出すようにした（`OmniFacePlaneCapability.LogActiveSubShaderOnce`）。Asteria の Scene はこのシェーダーを使わないので、複製のプロジェクトだけに、これを使う材質を `Resources` へ 1 つ置いてビルドした（本体は変えていない）。結果: `奥行き対数補間 (api=WebGPU, geometryShaders=False, shader=Omni/Radial/com.unity.render-pipelines.universal/Shaders/Lit)`。交点方式の SubShader が使えない環境で、自動で奥行き対数補間が選ばれることを直接確かめた。あわせて、使えない理由（Geometry Shader が無い）も Console に 1 回出ている。

### 旧方式の見本（2026-11-13）

利用者の指示: 旧方式は変換されるのではなく、不具合が出る手書きの方式として、対数変換とそれに伴う不具合の改善の歴史を見られるように残す。SV_Depth を使わない Z バッファの補間（最初の方式）も加える。

- `Depth/D05_LongTriangleBrg` を 3 列にした。左から 旧方式 1（`Hidden/OmniVerification/DepthHistoryRasterLit`: 写像後の頂点の Z をラスタが補間したまま使い、SV_Depth を書かない。`DepthHistory` の `VertexWarpRasterDepth` と同じ考え）、旧方式 2（`Hidden/OmniVerification/DepthHistoryInterpolatedLit`: 段階 2 の前の製品）、今の製品（URP Lit）。
- 旧方式の 2 つは `Tools/Make-DepthHistoryVerificationShaders.py` が段階 2 の生成物の奥行き対数補間の SubShader から一度だけ作り、以後は固定（`--force` でだけ作り直す）。変換器が変わっても追従しない。
- 見せ方（利用者の指摘: 柱が多く左右対称でないので分かりにくい、真ん中が比べにくい）: 画面を横に 3 つに分け、同じ配置を方式ごとの別の枠（横に 1000 km 離す）に置いて、同じ位置・向きの Camera で映す。柱は 4 本を左右対称に並べ、方式ごとに色を変える（旧方式 1 オレンジ、旧方式 2 緑、今の製品 青）。主 Camera の動きは `OmniVerificationMirrorCamera` がほかの 2 台へ写す。見出しは `ColumnLabel.camera` で各画面の Camera から置く。
- 撮影（`Logs/OmniLongTriangleDepth/split.png`）: 旧方式 1 は 1 km の柱が地面を突き抜けて描かれ、ほかの 3 本は消える。旧方式 2 は 100 万 km の柱が地面を突き抜ける。今の製品は 4 本とも正しい。今の製品は画面の右 3 分の 1（rect の位置がずれた描画）でも正しく描けた。
- 別の不具合（調査中、2026-11-13）: 枠を 3.19×10⁸ m に置くと、その枠の点光源（範囲 6 m）が地面を照らさなかった。3.2×10⁸〜3.22×10⁸ m では照らす。シェーダーにも描く順にも依らない（入れ替えて確認）。D05 は枠を基準から +X へ並べて避けた。
  - 観測: D05 の点光源は Logical の位置を持たない普通の Light で、Unity の座標は (3.19×10⁸, 0.8, 8)。Camera も Logical の安全域の外だが、Unity の位置は親の枠と同じ 3.19×10⁸（`Transform.SyncUnityTransform` は Radial Camera の「原点の代理」を localPosition = 0 で作るので、親が遠いと原点にならない）。地面の bounds も 3 つの枠で同じ形。
  - 範囲を 60 m にすると左も照らすが、3 つとも明かりが左右方向に減らない横の帯になる。float の刻みが 3×10⁸ m で 32 m なので、画素の照明の位置（Logical の相対位置 + `_WorldSpaceCameraPos`）の x が 32 m 刻みに丸まる。範囲 6 m で左だけ消えるのは、Unity の光の範囲判定も同じ桁の誤差を持つためと考える（推測。判定の結果そのものは見ていない）。
  - 原因の見立て: 安全域の外にある光と Camera を、Unity の座標（float）のまま照明に使っている。Omni の約束は「光は Logical の位置を持ち、`RadialLightProxy` が描く Camera ごとに native Camera の位置 + Logical の相対位置へ置く」「native Camera は原点」。D05 は光に Logical の位置が無く、Camera の native 位置も原点になっていない。

### 未決事項

- [x] ほかのセッションの未コミットの `HlslRadialDepthRewrite.cs` の変更: 枝 `claude/dazzling-shirley-975c39`（2 件コミット済み、試験合格）の写しだったので、2026-11-13 に取り込んだ（ca027037d）。交点方式の規則は、別のファイル `HlslRadialFacePlaneRewrite.cs` に書く。
- [ ] 第 1 弾の対象（上の 10 個）でよいか。

## 合意状態

- 2026-11-13: 利用者が「進め方の案のとおり」「DX12 前提」「見本の横に文字」「新旧を比較できるように」と指示。設計を読んだうえで「実装して」、比べ方は「BRG で新旧を比べる」、柱は「チェッカーの板に貫通させ、陰影で距離と立体感を出す」と指示。その後「段階 2 に進む」「実装を始める」と指示（段階 2 の実装は上の「実装した結果」）。

## 追記（2026-11-14）

- 交点方式の SubShader に足していた Geometry Shader（とても長い三角形の視点の近くの覆い）は外した。視点の近くの被覆は CPU の `OmniNearPatch` が補う（`20261114-0400-cpu-near-patch-long-triangles.md`）。交点方式が要るのは barycentrics（Direct3D 12・Vulkan）だけになった（`OmniFacePlaneCapability`）。
- 訂正（2026-11-14）: 上の「WebGPU の Player で選ばれた SubShader を直接見た」は誤り。その Asteria の WebGPU 版では交点方式（この文書の「交点方式」）の variant がビルドの取り除きで消えていて、奥行き対数補間（「奥行き対数補間」）しか無かった。交点方式が入った WebGPU 版（D07）では交点方式が選ばれて真っ黒になった。今は、ビルドの時に Direct3D・Vulkan 以外向けの交点方式の SubShader を取り除く（`OmniFacePlaneShaderStripper`。`20261114-0400-cpu-near-patch-long-triangles.md`）。
