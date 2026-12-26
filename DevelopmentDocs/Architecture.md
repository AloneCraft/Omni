# Omni アーキテクチャ

## 目的と境界

Omni は、Logical 空間の精度を維持したまま、Unity の Transform、Camera、Renderer、GPU が扱える有限値へ投影します。Logical 値が空間の正本であり、Unity の `float` 値、Render Proxy、MaterialPropertyBlock、BRG buffer、生成 Shader は表示・実行のための派生物です。

具体的な不変条件は [OmniUniversalInvariants.md](OmniUniversalInvariants.md) を正本とします。この文書はモジュール間の責務とデータフローだけを扱います。

## フォルダ構成

`Assets/` の直下では、Omni に関わるものを `Assets/Omni/` の下に集め、Omni の外は取り込みテスト用の外部資産です。

| フォルダ | 内容 | 配布 |
| --- | --- | --- |
| `Assets/Omni/Core/` | Logical、Radial、URP 変換と Editor。開発ツリーにある `Runtime/Sequencer` は Omni Timeline に、`Verification` は開発用検証に属する | Core は `com.alonecraft.omni`、Timeline は `com.alonecraft.omni.timeline` |
| `Assets/Omni/Demos/` | EarthToMoon、SolarSystem、CosmicScale、Moon などのデモと共有資産 | 配布方針は UPM または Package Manager の Samples。現行の書き出し形式は `.unitypackage` |
| `Assets/Omni/Experimental/` | `Core/` は再利用可能な実験機能、`Demos/` は Dots、VoidDebris、VoidMegastructure、`Development/Tests/` は開発用試験 | 実験機能と利用例を公開する。開発用試験は内部用。製品化まで API や挙動は変わり得る |
| `Assets/Developer/` | 開発専用。利用者に見せない | しない |
| `Assets/Radial/` | 利用プロジェクトごとに再生成する生成物（git 管理外） | しない |
| `Assets/Scenes/`、`SharedAssets/`、`Tutorials/`、`Tree*` | URP 3D Sample 由来の取り込みテスト用（提供元の構造のまま） | しない |
| `Assets/Samples/`、`Assets/Settings/` | Package Manager の取り込みと URP 設定（動かさない） | しない |

`Assets/Developer/` の中:

| フォルダ | 内容 |
| --- | --- |
| `Tests/EditMode/` | 自動テスト（asmdef: Omni.Manager.Tests、Omni.Runtime.Tests、OmniVerification.Tests、Omni.Demo.Tests） |
| `Tests/Fixtures/` | 生成器が作り、テストが開く Scene（段階 Scene S00〜、E00、TMP、CustomShaders） |
| `Tests/Harness/` | テスト用の補助 |
| `Scenes/` | 人が単独で開く確認用 Scene（Logical、Rendering、Scale、LogDepth、CameraCombination、Lighting（Terminal、APV）、Diagnostics、Decal／FloorUv） |
| `Verification/` | 上の Scene を作る・支えるコード（`Editor`、`Runtime`、`Generated`。asmref で `Core/Verification` の assembly に入る） |
| `Legacy/` | 旧 Saturn、PlanetTour（回帰で使用中。旧 Galaxy は2026-10-13に削除） |
| `Distribution/` | 配布の元（`PackageSamples/QuickStart`、`PackageStandIns`、`UrpPackageSamples`） |
| `DemoAuthoring/` | デモ制作用の素材（CosmicScale のガイド画像） |
| `Tools/`、`Manager/` | 検証自動化、Shader 製造、配布の書き出し |

## モジュール

天体カタログのデータは `Demos/Shared/CelestialCatalog.asset` に置く。SolarSystem と EarthToMoon はシーンの参照を通じて共用し、Core はカタログの型と検証処理を提供する。片方のデモを削除する場合、もう片方が使う共有資産を残す。旧配布物から更新する場合は、同じ版のデモを取り込んでシーンの参照を更新する。

| 領域 | 主な配置 | 責務 |
| --- | --- | --- |
| Logical | `Assets/Omni/Core/Runtime/Logical/` | 高精度の位置、回転、Scale、階層合成、有限Proxyへの同期。 |
| Radial Runtime | `Assets/Omni/Core/Runtime/`、`Runtime/Render/`、`Runtime/Sharders/` | Radial Camera、投影、Camera packet、Renderer分類、Shaderパラメータ配布。 |
| Batch Rendering | `Assets/Omni/Core/Runtime/BatchRendering/`、`Editor/BatchRendering/` | BRG resident、culling、GPU buffer、Camera Component Entity ID単位のpacket。 |
| Editor | `Assets/Omni/Core/Editor/` | Scene View viewport、Overlay、入力、Picking、診断、生成・検証ツール。 |
| Generator | `Assets/Omni/Core/Editor/Manager/` | ShaderLab/HLSL/ShaderGraph変換、sidecar、manifest、Material適用、検証。 |
| Verification | `Assets/Developer/Verification/Core/` | 購入者向けHub、深度fixture、機能別Scene、Playerでの導入確認。外部から取り込んだ資産もデモの資産も含まない（デモの資産を使う検証Sceneは、配布物では本体だけで動く代わりのSceneに差し替える）。 |
| Demos | `Assets/Omni/Demos/` | Earth to Moon、Solar System、Cosmic Scale（大きさの比較、入れ子の階層、宇宙イベント）のデモ。本体の UPM パッケージには入れず、別の unitypackage（`Assets/Samples/Omni/<version>/Demos` へ取り込む）で配る。 |
| Distribution | `Assets/Developer/Editor/ShaderManufacturing/OmniDistributionPackageBuilder.cs`、`Assets/Omni/Samples/`、`Assets/Developer/Distribution/PackageStandIns/` | 現行の書き出し元は、UPM の `.tgz`（`com.alonecraft.omni`）が `Assets/Omni/Core`、デモの `.unitypackage` が `Assets/Omni/Demos`。Samples タブの例と代わりの Scene の元は `Assets/Developer` に置く。詳細は「配布物の書き出しと受入」を参照する。 [Verification](Verification.md) |
| Development | `Assets/Developer/`、`Tools/` | 内部テスト、Shader製造、検証自動化。開発専用の比較 Scene は `Verification/Examples/`、診断・計測 Scene は `Verification/Fixtures/`、月と星空の共用資産は `Verification/Shared/`。Asset Store配布対象外。 |
| VirtualGeometry | `Assets/Omni/Experimental/Core/VirtualGeometry/` | 試験段階（2026-11-17 に Core から分けた）。実行時に cluster を生成して GPU で cull・描画する経路、惑星の Cell の地形と接地、ビルド済みメッシュ（`Omni.VirtualGeometry.*`）。全てのデモが使う。`Streaming/Common` の Streaming（`Omni.Streaming.*`。取得元・カタログ・保存先・展開器を差し替えられる、データのストリーミングの長期ランタイム。純 C# の中核 + `.otp` 形式 + Unity 接続。仕様は `DevelopmentDocs/Plans/0.1.0/StreamingRuntime.md`）は、使うのが VG の Cell の高さの供給（`Omni.VirtualGeometry.Streaming`）と Moon デモだけなので VG の中に置く。VG は本体の `Radial.Runtime` だけを参照する。 |
| VirtualObject | `Assets/Omni/Experimental/Core/VirtualObject/` | 試験段階。物を画面上の大きさで表現の段に切り替える（`Omni.VirtualObject.Runtime`）。VG を参照しない（画面の大きさの式は VG と同じ式の写しを持ち、同じ値になることを試験で守る）。VG の地形の Cell を VO の段にする橋渡しは `Experimental/Core/VirtualGeometry/VirtualObjectBridge`（`Omni.VirtualGeometry.VirtualObjectBridge`。VG と VO の両方を参照する唯一のまとまり）。 |
| Nature | `Assets/Omni/Experimental/Core/Nature/` | 試験段階。木と草を値（ScriptableObject）から手続きで作る（`Omni.ProceduralTree.*`）。メニューは「Omni Experimental」。仕様は [ProceduralTreeDesign](Plans/0.1.0/ProceduralTreeDesign.md)。 |
| Exploration | `Assets/Omni/Experimental/Core/Exploration/` | 探索対象 ID、カタログ、選択履歴、地表 provider の契約を持つ純 C# の共通基盤。SolarSystem が利用する。 [SolarSystemScalableExploration](Plans/0.1.0/SolarSystemScalableExploration.md) |
| 実験デモ | `Assets/Omni/Experimental/Demos/` | `Dots` は DOTS での Radial 描画経路を比較する。`VoidMegastructure` は手続き生成と VirtualObject を組み合わせる。`VoidDebris` はそのコンポーネントとマテリアルを使い、切り出したブロックを DOTS で動かす。入口シーンは各デモ直下に置く。 |
| External templates | `Assets/Scenes/` など各提供物の既定パス | 提供元の構造を変更せず導入する検証用プロジェクト。Asset Store配布対象外。 |
| User Generated | `Assets/Radial/`、`ProjectSettings/Omni/Generated.manifest.json` | 利用プロジェクト固有の変換、Bake、BRG、Shader生成物とGUIDマニフェスト。 |

## 層と配布方針

Core は全体を Package Manager から配布し、デモは UPM パッケージまたは Package Manager の Samples として提供する。Experimental を公開し、利用者がデモを導入して Radial の利用例を確認できるようにする。現行の書き出し手順は上の Distribution 欄を参照する。

| 層 | 参照してよい相手 |
| --- | --- |
| Core | なし（Unity のパッケージだけ） |
| Experimental/Core の各部品 | Core と、明示した Experimental/Core の部品。VirtualGeometry と VirtualObject を接続する部品は `Omni.VirtualGeometry.VirtualObjectBridge` |
| Demos と Experimental/Demos の各デモ | Core、Experimental/Core、`Demos/Shared` |
| Development | どれでも（配布しない） |
| Experimental/Development | 実験機能と実験デモの開発用試験（配布しない） |

- デモの導入時に、必要な実験機能も解決できるようにする。VirtualGeometry の地形を使うデモには、Core とその実験機能が必要になる。
- 製品化した機能は `Experimental/` を除いた同じ相対パスへ統合する。 [Experimental の配置と製品化先](refactoring-designs/20261124-experimental-layout.md)

## データフロー

```text
Logical Position3 / Quaternion / Vector3
    -> hierarchy composition and camera-relative conversion
    -> finite proxy or per-camera Radial packet
    -> Legacy Renderer / BRG / Terrain / VFX shader path
    -> Scene View, Game View, Player, GPU picking and diagnostics
```

Logical 値は必要な境界まで保持します。CameraやViewに依存する結果を共有Transformやauthoring assetへ保存しません。Viewごとの派生状態、描画抑止、GPU resourceは、対応する所有者と寿命に結び付けます。

## 描画経路

- Standard と Radial は同じ論理空間・対象集合・選択契約を満たします。表示方式が異なっても、片方だけの正常表示は全体の正しさを示しません。
- Legacy Renderer はMaterialPropertyBlockと既存Rendererを使います。BRG はresident handle、generation、visible packetを介して同じ対象をGPUへ提出します。
- Scene BRGのカリングは、Radialが無効でRadial Snapshotを持つCamera viewだけがUnityのplaneで除外します。Radialが有効なCamera viewと、Camera以外のview（影・Picking・選択輪郭）は、対数圧縮後の位置をplaneで判定できないため全residentを出します（fail-open）。どのview requestでも、先に常駐boundsの有限性を全件検証します（破損はFatal Fault）。可視判定はBurstで1回だけ求め、件数の集計とdraw commandの書き出しで共有します。計測用の `RadialSceneCullingDiagnosticMode`（自動化コマンド `set-brg-culling-diagnostic`）は比較専用で、製品動作は常に既定値です。
- `RadialBatchRendererRegistry` に明示登録されたRendererへPlay中に割り当てた非永続Material（例: WashiLightControllerの照明ごとの複製）は、正本へ戻さず `RadialBrgRuntimeMaterialCache` が検証済みsidecar shaderの複製へ変換します。複製へは毎フレーム元Materialの値を写します。Play前のEditor検証も同じ規則（`RadialBrgRuntimeMaterialCache.TryResolveShader`）で判定します。未登録の非永続Materialを使うRendererは、そのRendererだけを通常描画へ残します。自動収集したRendererが使う元Materialも、Play中とPlayerでは同じクラスがsidecarの複製を持ち、元Materialの値が変わった時だけ写します（`ResolveShared`）。正本はProviderの `IRadialBatchMaterialDependencyProvider` 申告からsidecar生成対象に入ります。
- Terrain は非保存patch backendを使い、構築に失敗した間はNative Terrain表示を維持します。patchはTerrainの外で描くため、TerrainLitの基本Passが読む制御テクスチャとレイヤーの値（`_Control`、`_Splat0`〜`3`、タイリング等）をTerrainDataから自分でPropertyBlockへ写します（`GetSplatMaterialPropertyBlock` は利用者が設定した値しか返しません）。patchは基本Passの4レイヤーだけを描くので、5レイヤー以上のTerrainはpatchを作らずNative Terrainを表示します。高さの変更（`TerrainCallbacks.heightmapChanged`）と穴の変更（`TerrainCallbacks.textureChanged` の `holes`）は、変更範囲に重なるpatchだけを次の描画で作り直します。穴はそのquadの三角形を出さないことで表します。写像しないCamera（RadialCameraの無いCamera、平行投影など）が描く間は、patchを壊さずにそのCameraの間だけ隠してNative Terrainを描き、描画の後でpatchの表示へ戻します。patchを破棄するのは、Warpの停止、Terrainが対象から外れたとき、Sceneの保存・解放、Play Modeの境界だけです。Scene BRGの半透明の描画コマンドは並べ替え位置を表示インスタンスごと（float3）に持ち、commandの `sortingPosition` は最初の表示インスタンスのfloatオフセットです。commandに入る番兵インスタンスにも同じ位置を書きます（欠けるとUnityが `IsFinite(distanceForSort)` のアサーションを出します）。sidecar Materialは元Materialのcustom render queueを保持します（Shaderを設定するとUnityが既定へ戻すので写し直し、鮮度判定でも比べます）。VFX と ShaderGraph は個別の対応範囲を持つため、Generatorの対応可否を確認します。
- `RadialIdentityWarp` を付けたRenderer／Terrainは、ワープ中のCameraでもRadial Shaderのまま写像を恒等にして描きます。URP本来のShader、Radial恒等、Radial対数を同じCamera・同じフレームで並べて比べるためのものです。恒等の対象は実Transformとnative Boundsで描き（カリングはURPと同じ判定）、FarClipの必要距離にも実座標で入ります。Camera共有packetのfast経路には入れず、RendererごとのMaterialPropertyBlockへ恒等の値を書きます（Play中のruntime Material複製も恒等用を分けます）。Scene BRGにはInstanceごとに恒等へ切り替える仕組みが無いため、Scene BRGの自動所有からは常に外します。Terrainは非保存patchを作らず、Terrain本来の描画へ恒等の値を渡します。
- Radial Lit 経路はPhysical Lighting Dataを正しく受け取れない場合に、もっともらしい照明結果を作りません。
- 論理Near／Farはカメラの性質で、`RadialCamera` が持ちます。写像は目からの距離の関数なので、1台のカメラが見る全対象に同じ曲線をかけます。
- 写像の曲線は Smooth Log ひとつだけです: `F(d) = S·log2(1 + d·M/S)`、S = `RadialSettings.RadialScale` = 1（定数）。曲線・S・線形半径の設定はありません（旧 `ThresholdLinearLog`・`RadialMode`・`octaveStep`・`linearRadius`・`autoRadialScale` は 2026-10-04 に削除）。
  - 理由: 近くが恒等（一様な拡大）になる構成では、写像の扱いの誤りが近景で見えず、描画の不具合を見つけられないため。主カメラの絵と遠景の深度の相対的な精度は S によらず、S で変わるのは曲がり始めの位置だけでした。
  - 調整できるのは View Scale M（`Camera の Near ÷ 論理 Near`）だけで、曲がり始めは論理距離で約 1/M です（`RadialCamera.SetViewScale`）。旧来の「S を小さくして強く圧縮する」構成は、S' = 1・M' = M ÷ S で同じ形の曲線になります。
  - 近距離も傾き1/ln2で圧縮されるので、透視投影のハードウェアNearは論理Nearと一致せず、常に安全側へ倒れます（画面中央はNearよりわずかに手前まで残る。Center Under-clip）。
  - 再発防止: `RadialSettingsTests.ProductHasNoCurveSelection` が、曲線の選択と線形域を製品へ戻すと失敗します。
  - GPU の packet（`_OmniRadialCamera_Curve` と `_RadialGlobal_*`）は x = S（常に 1）、y = 写像の有無（0 = Smooth Log、−1 = 写像しない）、z = 予約（0）、w = log2(M) です。シェーダーは x・z を読みません。
- 照明（Light Probe、APV、Lighting）は、それぞれの空間のComponentを表示Rootへ付けて対数描画に対応させます（`OmniLightProbeSpace`＋`OmniLightProbeSpaceRequirement`、`OmniAdaptiveProbeVolumeSpace`＋`OmniAdaptiveProbeVolumeSpaceRequirement`、`OmniLightingSpace`）。Radial専用の総合Componentは作りません。将来これらを1つのComponentへまとめる余地は残します。写像を持つ `RadialCamera` と、その切替 `RadialCameraToggle` はカメラ側に置きます。

## 品質と対応プラットフォーム

品質と能力は、契約（不変）、能力（ビルド時に自動で決まる）、品質（利用者のURP資産とQuality Settings）、内容（デモ・効果の予算）の4層に分けます。Omniは品質プロファイルや品質のkeywordを持たず、Radialの写像と深度は品質レベルで変わりません。詳細は [ShaderVariantPolicy.md](ShaderVariantPolicy.md) の「品質・能力・内容の分担」を参照してください。

| ビルド対象とGraphics API（0.1） | 扱い |
| --- | --- |
| Windows（Direct3D 12） | ビルド対象。配布候補ごとの正式受入は [配布 Core の受入手順](CoreAcceptance.md) に従う |
| Web（WebGPUだけ） | ビルド対象。Unity 6000.6.8f1／URP 17.6.0 の開発ソース f77f415ce で Chrome WebGPU Smoke の 20 ケースを確認 |
| Windows（Direct3D 11） | [対象外。Direct3D は 12 のみ](OmniUniversalInvariants.md#direct3d-の対象) |
| macOS（Metal）、Linux（Vulkan、OpenGL Core）、コンソール | 未検証（ビルドは止めない） |
| Android、iOS、tvOS、visionOS | 非対応。RadialCameraを含むPlayer buildをFail Closed |
| WebGL 2、OpenGL ES 3.0、macOSのOpenGL | 非対応（Shader Model 4.5未満）。RadialCameraを含むPlayer buildをFail Closed |

ビルド時の検査は `OmniBuildTargetCapabilityValidator`（`OmniForwardRenderingPathValidator` から呼ぶ）です。開発用ホストの2つの品質レベル（Mobile High／PC High、URP 3D Sample由来。Mobile Low と PC Low は 2026-10-01 に削除）は検証用の設定で、製品の品質プロファイルではありません。

## Editor と入力

Scene View操作は、実OS入力またはUnity Editor入力から、viewport、gesture state、Logical camera操作、再描画へ流れます。PickingはGPU・Unity・UI Panelの各観測を使い、`Hit`、`Miss`、`Unavailable`を区別します。操作仕様は [SceneViewNavigation.md](SceneViewNavigation.md)、比較表示は [RadialComparisonDisplay.md](RadialComparisonDisplay.md) を参照してください。

## 名前と生成物

現行のプロジェクト名、namespace、生成契約は `Omni` です。Radial Shaderの公開識別子は `_RadialGlobal_*`、`OmniRadial*`、`OMNI_RADIAL_*` を使用します。配布に必要な固定資産は`Assets/Omni`、利用プロジェクトごとの再生成可能な成果物は`Assets/Radial`（元の相対パスを保って`User`／`Project`／`Packages`等へ振り分け）へ置きます。生成物を直接の設計正本にせず、generator、manifest、変換規約を先に確認します。詳細は [RadialGenerator.md](RadialGenerator.md) を参照してください。

## デモと外部データ

Earth to Moonは惑星表面（地球・月ともVG（Virtual Geometry）の地形）と時系列presentationの対象。分割LOD（旧PlanetSurfaceLod）は2026-10-15に削除し、2026-11-12にPlanetSurfaceを解体した。天体の高さの部品はVGの組（`IPlanetHeightProvider`、重ね書きの層、接地、常駐する粗い層）だけで、月全体の標高はMoonデモのパックを共有し、岩はEarthToMoonが持つ（`DevelopmentDocs/refactoring-designs/20261112-1136-planet-surface-to-vg-heights.md`）。月の基礎データの出典と配置は `ExternalData/Moon/base-data.manifest.json` にあります。各デモ固有の要件を一般アーキテクチャへ重複させません。

## HUD のマウスオーバー説明

実行時の UI Toolkit のパネルは `tooltip` を自動では出さない（Editor のパネルだけ）。ボタンを持つ HUD（画面を覆うデモ、検証用の画面）は、`Assets/Omni/Core/Runtime/UI/OmniHudTooltip.cs` を使う。HUD の root へ `OmniHudTooltip.Attach(root)` を 1 回呼び（同じ root へ何度呼んでもよい）、各ボタンに標準の `button.tooltip = "説明"` を設定するだけで、マウスを乗せて 0.35 秒後に、ボタンの下（収まらなければ上、画面端は内側へ寄せる）へ浮いた板が出る。板はポインタを受けず、レイアウトに影響しない。

- 説明の文言は部品の外で言語を決める（各デモの文言表。SolarSystem は `tip.<ボタンの題の ID>` と `SolarSystemStrings.TooltipFor`、CosmicScale は `tip.*`、EarthToMoon は `T(英, 日)`、Core の部品は `OmniL10n`）。デモの言語規則（Editor は Editor の言語、Player は OS の言語、Web は英語のみ）に従う。
- マウスを自分で読んでいる HUD（CosmicHierarchy・CosmicEvents のシークバー）は、`OmniHudTooltip.Hover(owner)` で持ち主を直接指す。
- 検証用のパネル（`OmniVerificationUiText.AttachHelp`）は、これより前から独自の説明（`PointerEnter` で出す）を持つので、そのまま。
- 検証: テストは `Assets/Developer/Tests/EditMode/OmniRuntime/HudTooltip/OmniHudTooltipTests.cs`（板の部品）と `Assets/Developer/Tests/EditMode/SolarSystem/SolarSystemTooltipTests.cs`（SolarSystem の文言表）の `Omni.HudTooltip.Tests` で、Unity の Test Runner から実行する。`run-editmode-tests:` は Manager のテスト専用で、この名前空間は 0 件になるため使えない（専用の自動化コマンドは今は無い）。実際のホバーは Play と OS 実入力（`Tools/Invoke-OmniUserQaInput.ps1`）で撮影して確かめる。
