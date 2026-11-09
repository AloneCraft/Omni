# URP 更新時の Radial Lit 照明契約

この文書は、URP を更新するときに Omni Radial の Lit、反射、SSAO、影、URP Renderer 設定を維持するための現行契約である。対象の基準版は Unity `6000.6.0f1`、URP `17.6.0` である。

URP 標準 Shader の生成結果だけを修正して対応してはならない。Radial の見た目が一時的に正しくなっても、再生成または次回の URP 更新で失われるためである。修正は再現可能な変換ルールまたは明示的に保守する設定・検証 fixture に加え、生成物を再生成して確認する。

関連する変換の全体像は [Radial Shader Generator](../RadialGenerator.md)、共通制約は [Omni Universal Invariants](../OmniUniversalInvariants.md)、実行コマンドと証拠の扱いは [Verification](../Verification.md) を正本とする。

## 正本と派生物

| 区分 | 正本 | 派生物または確認対象 | 保守ルール |
| --- | --- | --- | --- |
| 生成ルール | `Assets/Omni/Core/Editor/Manager/Hlsl/HlslRewriteRules.cs`、`HlslRadialDepthRewrite.cs`、`HlslSidecarMaterializer.cs` | `Assets/Radial/Hlsl/Packages/.../LitForwardPass.hlsl`、`Assets/Radial/User/...` | URP の構造変更にはこの規則を更新し、anchor 不一致は Fail Closed にする。 |
| 共通 HLSL 注入 | `Assets/Omni/Core/Runtime/Sharders/RadialInject.hlsl` | 生成 Lit pass に含まれる `OmniRadial*` 関数 | 物理位置、Logical 方向、深度の変換規約はここを正本とする。 |
| 直接保守する設定 | `ProjectSettings/QualitySettings.asset`、`Assets/Settings/PC/PC_High.asset`、`Assets/Settings/PC/PC_High_Renderer.asset` | 実行時に Camera が選ぶ URP Renderer | Quality level の URP Asset 参照を空にしない。設定復旧を生成処理で代替しない。 |
| 直接保守する検証 fixture | `Assets/Omni/Core/Verification/Editor/LightingVerificationSceneBuilder.cs`、`Assets/Omni/Core/Verification/Runtime/LightingVerificationCaptureService.cs` | Lighting Verification Scene、capture PNG、metrics | テスト fixture の変更は製品描画の修正と混同せず、何を観測するかを維持する。 |

`Assets/Radial/Hlsl/Packages/com.unity.render-pipelines.universal/Shaders/LitForwardPass.hlsl`（`OmniGeneratedAssetPaths.UserHlslRoot` の下。追跡しない生成物）は、URP 標準 source に生成ルールを適用した結果である。照明不具合の仮説検証では、この生成 HLSL など、症状が出ている生成物を一時的に直接編集する。変換器への反映と再生成後の再検証は [Radial Shader Generator](../RadialGenerator.md#正本と生成物) の手順に従う。

## 維持する照明契約

### 反射と tangent space view direction

Radial 描画では、頂点で正規化した `input.omniLogicalViewDirectionWS` を曲面上のフラグメントへ補間した値を、反射や tangent space view direction の入力に使わない。warp 後の clip 座標では補間中にベクトルの長さと方向が変わるため、金属反射、parallax、Adaptive Probe Volumes の view bias に誤った方向を渡すおそれがある。

Lit fragment は、物理面上の homogeneous object position である `input.omniDepthPositionOS` から、各画素で次の方向を再構成する。

```hlsl
half3 viewDirWS = (half3)OmniRadialReconstructLogicalViewDirection(
    input.omniDepthPositionOS);
```

`OmniRadialReconstructLogicalViewDirection` は `RadialInject.hlsl` にあり、homogeneous 座標を object position に戻してから `OmniRadialObjectToLogicalViewDirection` を呼ぶ。これが Radial Lit の反射方向の正本である。

生成ルールは `LitForwardPass.hlsl` の少なくとも次の二箇所で同じ契約を維持する。

- `InitializeInputData` の `viewDirWS`。
- `REQUIRES_TANGENT_SPACE_VIEW_DIR_INTERPOLATOR` が無効なときの tangent-space view direction の元になる `viewDirWS`。

URP 更新後にこの二箇所の制御構造・変数名・関数シグネチャが変わり、規則が対象を一意に特定できない場合は、部分的な置換を続行しない。`HlslRewriteRules` が失敗を返す状態を保ち、新しい URP source に対する規則とテストを更新する。

### SSAO と物理深度

Radial のラスタ位置と、SSAO・照明が必要とする物理位置・物理深度を混在させない。SSAO の深度再構成は、画面に warp された見かけの位置ではなく、Radial inject が保持・再構成する物理面の位置から行う。

この契約は `HlslRadialDepthRewrite.cs` と `RadialInject.hlsl` の組で実装する。URP 更新時は、Lit Forward pass の深度入力、DepthOnly、DepthNormals、および SSAO が読む depth/normals の経路を別々に確認する。反射が正しく見えること、または Shader compile が通ることだけで SSAO の正しさを判定しない。

### 影の物理空間と可視検証

ShadowCaster と Meta は表示カメラの Radial 投影で変形せず、物理空間のまま扱う。Radial 対応経路の caster と receiver は同じ物理座標規約を使い、`OmniRadialShadowPhysicalPosition` は Logical の object-eye 差分に native Camera 位置を加える。詳細と比較条件は[共通不変条件](../OmniUniversalInvariants.md)を参照する。物理投影を分離した候補の観測と適用範囲は[物理影投影の設計・検証記録](../Plans/RadialPhysicalShadowProjection.md)に記録する。Lighting Verification の Reflection Probes fixture は、Standard と Omni の各 ground-shadow receiver/caster について、caster の影を有効・無効にした HDR capture を比較する。

この fixture では、反射用の天井を可視のまま残しつつ、ground-shadow 専用 fixture に光が届くよう天井の shadow casting を無効化する。これは製品の影を無効化する変更ではなく、影の有無を検出できる検証条件である。URP 更新後も「影が存在する」ことを、画像だけでなく receiver の物理 bounds 内の darkening metrics で確認する。

## 重要な変更と維持理由

| 領域 | 維持する変更 | 正本 | URP 更新時の確認 |
| --- | --- | --- | --- |
| Reflection | `input.omniDepthPositionOS` から fragment ごとに Logical view direction を再構成する。補間済み view direction を反射入力に戻さない。 | `RadialInject.hlsl`、`HlslRewriteRules.cs` | 生成 Lit pass の二箇所が再構成関数を使うこと。金属材質でカメラ移動時の環境反射の方向を確認する。 |
| SSAO | 物理面の位置・深度から AO を再構成する。Radial の表示座標を AO の物理深度として扱わない。 | `HlslRadialDepthRewrite.cs`、`RadialInject.hlsl` | SSAO 有効・無効の両方を Standard/Radial で capture し、depth input diagnostics と併せて確認する。 |
| Ground shadow | ShadowCaster と receiver を同じ物理座標規約で扱い、Lighting Verification で影の有無を shadow on/off 比較で測る。 | `LightingVerificationSceneBuilder.cs`、`LightingVerificationCaptureService.cs` | Standard と Omni の双方で、対象 receiver の mask 内に有意な darkening があること。 |
| マゼンタ表示 | PC High Quality level が `PC_High.asset` を URP Asset として参照し、その既定 renderer が `PC_High_Renderer.asset` であること。 | `QualitySettings.asset`、`PC_High.asset` | `customRenderPipeline` が空でないこと。Legacy、BRG、Scene View の各 capture で shader unsupported のマゼンタがないこと。 |
| URP 17.6 の Particle anchor | URP が Particle vertex input を wrapper 関数へ変更しても、新旧の明示的な anchor 候補だけを受け入れる。 | `HlslParticleFamilyRewrite.cs` | 新 URP source で expected anchor が一意に一致すること。未知の形は変換せず失敗すること。 |
| URP 17.6 の SSR 追加 | URP 本体が追加した SSR properties/keywords を、Omni の変換が不必要に削除・書換えない。 | generator と shader golden | 差分が URP 本体由来であることを確認してから golden を再採取する。golden 更新だけで表示回帰を解決済みとしない。 |

上表の Reflection、SSAO、Ground shadow はいずれも照明に関係するが、同一の原因として扱わない。反射方向、深度再構成、ShadowCaster の空間、URP Asset 未設定は別々の境界であり、観測・修正・回帰確認を分ける。

## URP 更新の手順

1. 更新前に Unity/URP package version、`ProjectSettings/ProjectVersion.txt`、`Packages/manifest.json`、作業ツリーの dirty 状態、生成 Shader の compile 結果を記録する。
2. 新旧 URP の Lit Forward、DepthOnly、DepthNormals、SSAO、Particle Forward の HLSL 差分を確認する。特に view direction、physical position、vertex input、pass/keyword/resource の anchor を確認する。
3. `HlslRewriteRules.cs`、`HlslRadialDepthRewrite.cs`、必要な family rewrite、`RadialInject.hlsl` を更新する。生成済みの `LitForwardPass.hlsl` を直接直さない。
4. 既存の生成導線で sidecar と stale Radial Shader を再生成する。anchor が見つからない・複数見つかる場合は対応版と認定せず、生成を失敗させる。
5. `check-generated-shader-errors`、shader pipeline validator、関連する HLSL sidecar/materializer tests を実行する。テストが生成した正しい Shader を対象にしていることを、結果 XML の完全修飾名または実行件数で確認する。
6. Lighting Verification の Reflection Probes で Standard と Omni の両方を capture する。金属反射、SSAO on/off、ground shadow、depth input diagnostics を別々の証拠として確認する。
7. QualitySettings の PC High URP Asset 参照と実カメラの Renderer 選択を確認する。`GraphicsSettings.currentRenderPipeline` だけを見て、カメラ固有または Quality level の renderer を推測しない。
8. Legacy Renderer、BRG、Game View、Scene View、必要なら Player を同じ空間契約で確認する。背景だけの画像一致や、単一 Camera の成功を全経路の合格根拠にしない。

## 合格と不合格の判断

次のいずれかが起きた場合、対応は未完了である。

- 変換 rule が URP source の anchor を一意に特定できない。
- 生成 Shader compile が失敗する、または生成結果が古いままである。
- Reflection は見えるが、金属材質でカメラ移動時の反射方向が物理シーンと一致しない。
- SSAO の on/off 比較で depth input が正しい物理位置から来ていることを示せない。
- Standard または Omni の ground-shadow metrics が不合格である。
- Quality level の URP Asset が未設定で、URP/Omni Shader がマゼンタになる。
- Legacy、BRG、Scene View、Player のうち一経路だけを確認して全体対応と判断している。

この文書は「生成ルールがあるから安全」とは主張しない。生成ルールは再現性のある正本であり、対応版の根拠には再生成、compile、物理照明契約、各表示経路の観測が必要である。
