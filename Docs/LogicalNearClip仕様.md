# Logical Near Clip 仕様

対象: `RadialCamera.nearClip` / `Omni.Logical.NearClipMath` / `RadialGlobalRenderSystem` / `OrthoPreviewShaderSource`

関連: [ナノサイズレンダリングでの制限を解消する仕様.md](ナノサイズレンダリングでの制限を解消する仕様.md)（`RadialCamera.NearClip` を「Small Scale 正規化の基準」として導入した元仕様。第9節の「Perspective Near Clip は球ではない」がこの文書の出発点）

---

## 1. 正式な定義

論理カメラ位置 `C`、論理前方単位ベクトル `F`、対象の論理位置 `P`、論理 Near 距離 `N`（= `RadialCamera.nearClip`、単位は論理メートル）に対して

```
logicalViewDepth = dot(P - C, F)
可視条件          = logicalViewDepth >= N
```

- **平面クリップです。** 放射距離 `length(P - C)` による球状クリップではありません。
- **圧縮前の論理カメラ空間で定義します。** 圧縮後の描画座標・view-space Z・深度バッファ値からの逆算はしません。
- 画面中央・画面端・画面四隅のいずれでも同じ平面です。
- Near 平面を横切るメッシュは Renderer 単位で消さず、平面で切断されたように部分描画されます。

`N` は既存のシリアライズ項目 `RadialCamera.nearClip` をそのまま使います。新しいフィールドは追加していないため、既存シーンの移行は不要です。

---

## 2. 名前が似た 5 つの値の責務

| 名称 | 単位 | 数式上の位置 | カメラ固有か | 誰が決めるか |
|---|---|---|---|---|
| `RadialCamera.nearClip` (N) | 論理メートル | **論理 Near 平面の距離**。同時に View Scale の分母 | ○ | ユーザー（Inspector / Omni オーバーレイ） |
| `Camera.nearClipPlane` | 描画単位 | GPU クリップ空間の near。M の分子 | ○ | ユーザー（Camera Inspector）。Omni は書き換えない |
| View Scale (M) | 無次元 | `M = Camera.nearClipPlane / N`。カーブへ渡す**前**の距離に掛かる（M-inside） | ○ | 上の 2 つから自動導出 |
| `RadialCamera.linearRadius` (R) | **描画単位** | ThresholdLinearLog の恒等領域の半径 | ○ | ユーザー |
| `RadialCamera.octaveStep` (S) | **描画単位** | 対数域の 1 オクターブあたりの描画距離 | ○ | ユーザー（`autoRadialScale` なら `R·ln2`） |

**R と S は描画単位です。** したがって恒等領域が表す論理距離は `R/M` で、M に追従します。M を上げる（＝ナノを見る）と論理側の恒等領域も同じ比率で縮むため、「M を上げたら全部が線形域に入って対数圧縮が効かなくなる」ことはありません。

`Camera.nearClipPlane` は **N ではありません**。Inspector の Diagnostics で両方を並べて表示し、`Safe Render Near (internal)` として実際に投影行列へ入る値も出しています。

### 2.1 MとSmoothLinearLogの解釈

Mはシリアライズされた独立パラメータではなく、常に次のNear比から自動導出する無次元倍率です。

```
M       = Camera.nearClipPlane / RadialCamera.nearClip
log2(M) = log2(Camera.nearClipPlane) - log2(RadialCamera.nearClip)
```

S、カメラ間距離、観測するScene Viewの位置、Far ClipはMの算出に含めません。Mは論理距離へカーブを適用する**前**に掛けるM-insideです。

- `ThresholdLinearLog` の恒等な線形域は論理距離で `R/M` です。
- `SmoothLinearLog` は `d' = S·log2(1 + d·M/S)` で、原点近傍の傾きは `M/ln(2)` です。M=1は追加の入力倍率が1というだけで、Smooth曲線自体は恒等変換になりません。
- `RadialCamera.SetIdentityViewScale()` は論理NearをCamera Nearへ合わせてMを1にしますが、Smooth曲線の歪みを無効化するAPIではありません。
- 基準カメラをScene Viewの自由視点から見る外部観察では、Sを増やすと対象の写像半径だけでなく写像後の視点距離も変わります。そのため、画面上の物体サイズはSに対して単調増加せず、小さく見える配置も正常です。

### 2.2 Scene View自己中心と基準カメラの分離

自己中心の「シーンビュー（対数）」はシーン内のRadialCameraを参照せず、`RadialSettings.Default`（`ThresholdLinearLog / S=10 / R=10`）を固定のMode/S/Rとして使います。Mだけは各Scene Viewの描画Nearと論理Nearの比から算出し、論理FarはProject共通のScene View設定を使います。

基準カメラ表示では、ユーザーが明示的に選択したCameraに付くRadialCameraだけを使います。選択カメラが削除・無効化された場合やRadialCameraが無効になった場合、depth順の別カメラへ切り替えず、直ちに自己中心の固定曲線へ戻ります。この分離はGame View／Playerのアクティブカメラ解決には影響しません。

---

## 3. 実現方式と、その根拠（恒等領域定理）

### 3.1 定理

放射写像を `ρ(d)`（方向を厳密に保存し、距離だけを再写像する）とすると、描画空間での view depth は `ρ(d)·cosθ` です。ワープは方向を保存し、かつ描画カメラの目とワープ中心は常に一致する（Observer モードでは `ApplyWorldToCameraOverride` が目をワープ後のワープ中心へ合わせる）ため、論理側と描画側で θ は同一です。したがって

> **ハードウェア Near 平面が論理 Near 平面と厳密に一致する必要十分条件は、可視近傍 `[0, N/cosθ_min]` で ρ が線形（一様倍率 M）であること。**

- ρ が線形なら `ρ(d)cosθ = M·d·cosθ >= M·N ⇔ d·cosθ >= N` が **θ に依らず**成立します。
- ρ が非線形なら `ρ(N/cosθ)·cosθ` は θ に依存するので、単一の平面では表現できません。これは近似の巧拙ではなく原理的な帰結です。

`ThresholdLinearLog` は `d <= R` で恒等なので、**描画単位の条件**

```
Camera.nearClipPlane / cosθ_min <= linearRadius
```

を満たす限り厳密になります。この条件に **N は現れません**。`M·N = Camera.nearClipPlane` が恒等的に成り立つためで、論理スケールを 1m から 1nm へ下げても画面端の扱いは一切変わりません（ナノデモにとって重要な性質）。

既定構成では大きな余裕があります。

| 構成 | `Camera.nearClipPlane` | cosθ_min | 必要な R | 実際の R | 判定 |
|---|---|---|---|---|---|
| Game Camera 既定（FOV 60 / 16:9） | 0.3 | 0.647 | 0.464 | 2〜10 | 厳密 |
| Scene View（Radial モード） | 0.0078125 (2⁻⁷) | 0.647 | 0.0121 | 10 | 厳密 |

### 3.2 安全 render near（過剰クリップの禁止）

厳密にならない構成では、投影行列の near を次の解析解へ差し替えます。

```
safeRenderNear = min over 視野内θ of ρ(N/cosθ)·cosθ
               = map(N / cosθ_min) · cosθ_min          （× 1e-6 の丸め逃げ幅）

cosθ_min(Perspective)  = 1 / sqrt(1 + tan²(fov/2) + (tan(fov/2)·aspect)²)
cosθ_min(Orthographic) = N / sqrt(N² + halfWidth² + halfHeight²)
```

`ρ(x)/x` は本プロジェクトの 2 つのカーブいずれでも単調非増加なので、最小は cosθ が最小の点、すなわち**視錐台の四隅**で取ります。`map` は唯一の正本である `RadialSettings.TryMapDistance` へ委譲します。

**中央方向の `map(N)` だけを使う実装は禁止です。** 四隅で本来残るべきジオメトリが先に切られます。逆に `Camera.nearClipPlane` をそのまま使うと、SmoothLinearLog では設定より手前まで描かれます（第 6 節 D1）。

恒等領域では `safeRenderNear` が `Camera.nearClipPlane` と解析的に一致します。**その場合は投影行列を上書きしません**（計算値の 1〜2ulp のずれで既存シーンの絵が動くことを避けるため）。

### 3.3 CPU カリング

カリング行列は**実（論理）座標空間**で組まれるため、その near 平面はそのまま論理 Near 平面です。可視点は必ず `d >= d·cosθ >= N` を満たすので、near に N をそのまま入れれば保守性が定義から保証されます。丸めは**下方向のみ**行います（小さくすると落とす対象が減るだけで安全、大きくすると可視物を刈る）。

`RadialGlobalRenderSystem.BuildRadialCullingMatrix` が production とテストの唯一の共有点です。

### 3.4 モード別の保証レベル

| 構成 | 保証 | 機構 |
|---|---|---|
| ThresholdLinearLog かつ `near/cosθ_min <= R` | **厳密**（中央・端・四隅すべて同一平面） | ハードウェア Near 平面（投影行列は無変更） |
| ThresholdLinearLog かつ条件違反 | 保守的（過剰クリップなし、過小クリップ量を Inspector に表示） | `safeRenderNear` へ差し替え |
| SmoothLinearLog | 保守的（同上） | `safeRenderNear` へ差し替え |
| Orthographic Game Camera（恒等ワープ） | **厳密** | 投影行列の ortho near = N |
| Orthographic Scene View プレビュー | **厳密**（圧縮前 `dot(rel,F)` を直接使用） | プレビューシェーダーの `clip()` |
| CPU カリング | 厳密かつ保守的 | cullingMatrix の near = N |

---

## 4. 採用しなかった方式と、その理由

いずれもコードベースの実制約に基づく判断です。

### 4.1 頂点シェーダーの `SV_ClipDistance`

意味的には最も素直ですが、頂点出力 struct のメンバである必要があります。現在のワープ注入は `RadialVertexHooks.hlsl` による**関数名マクロ乗っ取り**（`GetVertexPositionInputs` / `TransformObjectToHClip` / `TransformWorldToHClip`）で、いずれも `float4` か `VertexPositionInputs` を返すだけで struct へ書く口がありません。

DepthOnly / DepthNormals / GBuffer / MotionVectors はパッケージのパスファイルを直接 include しているため、struct を触るには `RadialPipelineProfile.PassFileForks` によるサイドカー化が必要です。ところが `HlslSidecarMaterializer` には**プロダクションの呼び出し元が存在せず**（呼んでいるのはテストだけ）、既存の `LitForwardPass.hlsl` サイドカーは `.gitignore` 配下の手動生成物で再生成経路がありません。加えて生成 `Lit.shader` は `#pragma target 2.0` で、`SV_ClipDistance` に必要な SM4.0 に届きません。

土台の新設が要る一方、恒等領域定理により**追加コスト 0 で厳密解が得られる**ため、採用しませんでした。

### 4.2 フラグメントシェーダーの `clip()`（URP パッチ済み経路）

URP Renderer は `m_DepthPrimingMode: 2`（Forced）です（`Assets/Settings/PC/PC_High_Renderer.asset`）。深度プリパスと Forward が `Equal` 比較になるため、**一部のパスにだけ clip を入れると即座に破綻します**。全パスへ均一に入れるには結局 struct とフラグメント関数の書き換えが必要です。加えて `positionWS` は `REQUIRES_WORLD_SPACE_POS_INTERPOLATOR` 依存で常に存在するとは限りません。

なお Orthographic Scene View プレビューは**自前所有の単一パス**で深度プリパスも無いため、そこだけは `clip()` を採用しています（4.5 参照）。

### 4.3 圧縮後 view-space Z / 深度バッファからの逆算

仕様上の禁止事項であり、かつ逆写像は指数関数なので fp32 の丸めが増幅されます（`RadialWarp.hlsl` が `camPosLo` を持っているのと同じ理由）。

### 4.4 放射距離 `length(rel) < N` による球状クリップ

[ナノサイズレンダリングでの制限を解消する仕様.md](ナノサイズレンダリングでの制限を解消する仕様.md) 第9節が明示的に禁止しています。画面端で「近すぎる」と誤判定します。

### 4.5 `Renderer.forceRenderingOff` による Near 実現

Renderer 単位でしか効かないため部分クリップになりません。**Near 平面と交差する Renderer には使いません。** 完全に Near より手前にある Renderer を保守的に除外する最適化としてのみ使用します（`RadialCullingSystem.ApplyShellCulling`）。

---

## 5. シェーダーパスごとの適用・非適用

主機構がカメラの投影行列である以上、そのカメラで描かれる**すべてのパスに自動的に同一の near が効きます**。パスごとに実装を配る必要がないことが、この方式を採った実利上の理由でもあります。

| LightMode / パス | Logical Near Clip | 根拠 |
|---|---|---|
| UniversalForward | **適用** | 観測カメラの投影行列 |
| UniversalGBuffer | **適用** | 同上 |
| DepthOnly | **適用** | 同上。Depth Priming が Forced なので Forward と必ず一致する必要があり、投影行列共有はその要件を自動的に満たす |
| DepthNormals | **適用** | 同上 |
| MotionVectors / XRMotionVectors | **適用** | 同上 |
| Universal2D | **適用** | 同上 |
| ScenePickingPass（Omni が合成） | **適用** | Scene View カメラの投影行列。表示と選択の境界が一致する |
| SceneSelectionPass（Omni が合成） | **適用** | 同上 |
| Alpha Clipping マテリアル | **適用** | 幾何クリップなので `_ALPHATEST_ON` と直交 |
| Transparent マテリアル | **適用** | 同上 |
| **ShadowCaster** | **非適用** | ライト視点で描くパスであり、観測カメラの投影行列を使わない。通常のカメラの Near Plane が影生成ジオメトリを消さないのと同じ意味論。既存の `RadialPipelineProfile.SkipLightModes` と一致 |
| **Meta**（ライトマップベイク） | **非適用** | ベイク用でカメラの概念がない。同上 |

`RadialPipelineProfile.SkipLightModes = { "ShadowCaster", "Meta" }` はワープ注入の除外リストですが、Logical Near Clip の適用範囲もこれと同じ境界になります（ワープ注入されないパスは、そもそも観測カメラからの距離という概念を持たないため）。

---

## 6. 変更前に存在した欠陥と、その是正

| # | 欠陥 | 是正 |
|---|---|---|
| D1 | `SmoothLinearLog` では `nearClip` が実際のクリップ距離とずれる。実クリップ位置は `S(2^(n/S)-1)/M` で、S=1・n=0.3 なら **0.77·N**、S=R·ln2=6.93 なら **0.70·N**。＝ N を 1.3〜1.4 倍過大に申告していた | `safeRenderNear` を適用。四隅で厳密、中央のみ数 % の過小クリップ（量は Inspector の Center Under-clip） |
| D2 | CPU カリング錐台の near が `Clamp(cullNear, 1.0e-9, 1.0e9)` で下から 1e-9 へ**切り上げ**られ、1nm 未満の論理 Near で手前が丸ごと消えていた | `Omni.Logical.NearClipMath.ConservativeCullingNear` で下方向にのみ丸める |
| D3 | 同 near を `unmap(camera.nearClipPlane) × cos(対角半画角)` と逆写像経由で再導出していた（正本があるのに近似を挟み、逆写像失敗時は 1e-9 ハードコードへ落ちる） | 論理 Near を直接使用。`CullingNearSafetyFactor` は削除 |
| D4 | 画面四隅の過剰クリップ保護が CPU カリング側にしか無く、GPU 実クリップ側に無かった | `ResolvePerspectiveSafeRenderNear` を追加し、投影行列の near を四隅基準で決定 |
| D5 | Orthographic Scene View プレビューに near クリップが無かった（`z = dot(rel, camForward)` を計算済みなのに未使用） | `_OrthoWarp_LogicalNear` を追加し、圧縮前の前方成分で `clip()` |
| D6 | `_RadialGlobal_NearClip` が ShaderGraph 経路に注入されるだけで誰も書かず本体でも未使用の死にプロパティ | 本方式では GPU uniform を増やさないため未使用のまま。既存 `.shadergraph` のポート数を壊せないのでシグネチャは削除できない（`RadialWarpNode.hlsl` の注記どおり）。**この文書で「使っていない」ことを明示**する |
| D7 | シェルカリングの near 判定が描画空間 `camera.nearClipPlane` 基準で、論理 Near が正本になっていなかった | `dMax < N` の論理判定へ置換。写像を経由しないぶん厳密かつ保守的 |
| D8 | `Math.Clamp(cullFar, cullNear*1.001, min(logicalFar, MaxCullingFarClip))` は `logicalFar` が小さいと min > max になり `ArgumentException` を投げ得た | 上限を下限で押し上げてから Clamp |

### 既存シーンへの影響

- **ThresholdLinearLog かつ恒等領域内**（既定構成、Scene View、`Scale.unity` / `CameraCombinationVerification.unity` の該当カメラ）: 投影行列を上書きしないため**見え方は 1 ビットも変わりません**。
- **SmoothLinearLog**: 手前がわずかに切られる方向へ変わります（0.70〜0.77·N まで描かれていたものが N 付近で切られる）。これは D1 の是正であり意図的です。両検証シーンの `RadialCamera` の約半数がこのモードです。

---

## 7. 精度（ナノスケール）

判定に使うのは**圧縮前のカメラ相対論理ベクトル**です。巨大な論理絶対座標を double / float へ落としてからカメラ位置を引く経路は使いません。

- 相対化は固定小数点のまま行います（`Omni.Logical.Position3.TryDifference` → `Omni.Logical.RenderPose.TryGetRelative`）。固定Q95.32（128bit）なので、最小量子は 2^-32 m（約2.33e-10 m）です。これ未満のNear値はゼロへ量子化されます。
- `Omni.Logical.NearClipMath.TryGetLogicalViewDepth` は内積の前に除算を挟みません（`1e150` を超える巨大入力のときだけ正規化経路へ切り替えます）。したがってカメラ相対化の時点で保たれていた精度がそのまま判定へ通ります。
- 論理原点が 1e20 m 級でも、Q95.32で表現可能なナノメートル級の相対差を固定小数点のまま保てることをNear Clipテストが固定しています。入力値は保存時に2^-32 m単位へ最近接偶数丸めされるため、判定側は量子化済み値を正本として使います。

---

## 8. 性能と GC

- GPU uniform を増やしていないので、シェーダーバリアントも定数バッファのレイアウトも変わりません。
- Renderer ごとの Material 複製はありません（既存の単一 `MaterialPropertyBlock` 使い回しのまま）。
- 追加される CPU 計算はカメラ 1 台あたり毎フレーム数十 flops（`cosθ_min` と、非厳密構成でのみ `map`/`unmap` を 1 往復）です。オブジェクト単位の追加計算はありません。
- 診断用の記録は既存の `Omni.Logical.OmniCullingDebug` の辞書へ 1 エントリ増やすだけで、構造体は `readonly struct` なのでボックス化しません。

---

## 9. 検証方法と検証済みの範囲

### 実行方法

Editor が起動していない場合はバッチ実行が使えます。**`-nographics` は付けないでください**
（実描画テストが `Assert.Ignore` になります）。

```
Unity.exe -batchmode -projectPath <project> -runTests -testPlatform editmode           -testFilter Omni.Editor.Manager.Tests           -testResults <out>.xml -logFile <out>.log
```

Editor が起動中の場合は、プロジェクト付属のブリッジを使います。

```
Tools\Invoke-OmniOpenEditorCommand.ps1 -Command run-editmode-tests
```

目視・手動確認用の `NearClipVerificationWindow` は内部検証専用で、販売版のUnityメニューには
登録しません。通常の合否判定は上記EditModeテストを使用します。内部検証ウィンドウでは、
手前・境界・奥 × 中央・端・四隅のプローブ生成、Nearを横切る三角形と立方体、
1m〜1nmプリセット、Perspective／Orthographic切替、実値表示を確認できます。

### 機械判定でカバーしている範囲

| テスト | 内容 |
|---|---|
| `Omni.Logical.NearClipMathTests` | 符号付き距離／カメラ回転時の view depth／四隅の cos／安全 render near（**解析解 ≤ θ を 256 分割した全サンプル**で最小性を固定）／恒等領域での `Camera.nearClipPlane` との厳密一致／線形域・対数域・接続境界／N = 1m, 1mm, 1µm, 100nm, 10nm, 1nm／巨大論理原点（1e20 m）+ 1nm 相対差／不正入力／Near-Far 逆転／FOV・aspect 変更 |
| `Omni.Logical.NearClipCullingTests` | カリング錐台の near が論理 N そのもの／**ナノ以下で切り上げが起きない**（D2 回帰）／near 平面が球ではなく平面であること（横方向にずらしても境界が動かない）／Near を跨ぐ Bounds を落とさない／完全に手前の Bounds だけ落とす／論理 Far &lt; Near でも例外を出さない |
| `Omni.Logical.NearClipCameraStateTests` | 恒等領域で投影行列を上書きしない／非恒等で安全 near へ差し替える／同一フレームで 3 台が独立した N を持つ／`RestoreAllCameraOverrides` で完全復元／Perspective↔Orthographic 往復／ドライバ無効化で前の値が残らない／N を毎フレーム変えても 1 フレーム遅延しない |
| `Omni.Logical.NearClipRenderTests` | **実描画**。RenderTexture へ描き、対象の有無の差分ピクセル数で判定。手前・N-eps・N+eps・奥／画面中央と上下左右端と四隅で同一境界／恒等領域外でも四隅が切られない／Near を横切るメッシュの部分描画／平行投影／カメラ回転・移動／対象の回転・拡縮／2 台のカメラが同一フレームで別の N／1µm〜1nm／Alpha Clipping・Transparent／描画後の残留なし |
| `OrthoPreviewShaderProviderTests` | 平行投影プレビューシェーダーが実際にコンパイルできること（実行時生成なので C# コンパイルでも `check-generated-shader-errors` でも検出できない経路） |

### 検証結果（Unity 6000.5.9f1 / DX12 / URP 17.5.0 / Forward+ / Depth Priming Forced）

| 実行 | 合計 | 成功 | 失敗 |
|---|---|---|---|
| ベースライン（本変更を戻した状態） | 353 | 343 | 10 |
| 本変更適用後 | 388 | 378 | 10 |

失敗 10 件はテスト名まで両者で完全に一致します（`Omni.Logical.RenderProxyRegistryTests` 6 件・
`ShaderPatcherCorpusTests`・`SphereLabelRigidAnchorTests`・`UpstreamContractTests`・
`_TempScalarBenchmark`）。いずれも本変更が触っていないファイルのテストで、**本変更による回帰は 0 件**です。

### まだ機械判定していない項目

- SceneView の Picking / Selection のピクセル比較（同じ投影行列を共有するため構造上一致しますが、
  実描画では確認していません。生きた Scene View を駆動する必要があります）
- Depth Texture / DepthNormals の個別のピクセル比較（同上。加えて Depth Priming が Forced なので、
  不一致があれば色の実描画テストで欠落として現れます）
- Floating Origin 切り替え前後、Finite Render Proxy 切り替え前後の実描画
- 既存デモシーン（`Scale.unity` / `CameraCombinationVerification.unity`）を開いた状態での実描画確認

---

## 10. 既知の制約

1. **SmoothLinearLog は厳密にできません。** 単一の平面で表現できないという原理的な帰結です。過剰クリップは起きませんが、画面中央で数 % の過小クリップが残ります。厳密が必要なら `ThresholdLinearLog` を使ってください（既定です）。
2. **Observer（基準カメラ）モードでワープ中心と描画カメラが一致しない場合**、観測カメラの論理 Near は定義できないため適用しません（far 拡張も同様に非適用という既存方針に合わせています）。
3. **剛体アンカーワープ**（ラベル・UI・ギズモ）は、アンカー 1 点の線形化で局所形状を運ぶため、本体とは異なる倍率になります。注釈は Near で切らない方が実用的なため、意図的に本体と同じ扱いにしていません。
4. **`camera.usePhysicalProperties` の Orthographic カメラ**では ortho near を上書きしません（物理カメラのゲート合わせと衝突するため）。
5. **XR** は対象外です（現在サポート範囲外のため、投影行列の per-eye 上書きは行いません）。
