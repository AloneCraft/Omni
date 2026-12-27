using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.ExceptionServices;
using Omni.SolarSystem.Editor;
using UnityEditor;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UIElements;

namespace Omni.Development.MenuInventory
{
    /// <summary>Omni の開発プロジェクトで、生成・検証・配布を操作するウィンドウです。</summary>
    internal sealed class OmniMenuInventoryWindow : EditorWindow
    {
        private const string DevelopmentPrefix = "Window/Omni Development/";
        private const string ProductPrefix = "Window/Omni/";
        private const string MenuPath = "Window/Omni Developer";
        private const string QuickStartRoot = "Assets/Omni/Samples/QuickStart/";
        private static readonly Entry[] Moved =
        {
            new Entry(ProductPrefix + "Solar Catalog/Show", "編集中の太陽系で天体を探す",
                "SolarSystem の Scene View チュートリアル"),
            new Entry(ProductPrefix + "Solar Catalog/Status", "カタログの状態を Console に出力する",
                "Omni Developer", () => Debug.Log(SolarCatalogSceneViewCommands.Status()),
                title: "太陽系カタログ：状態を Console に出力"),
            new Entry(ProductPrefix + "SolarSystem/Author Mars Dust", "火星の粉塵素材と Scene 参照を更新する",
                "Omni Developer", SolarMarsDustAuthoring.AuthorMenu,
                "Graph・テクスチャを生成し、SolarSystem の Scene 参照を更新します。",
                title: "火星の粉塵：素材生成"),
            new Entry(ProductPrefix + "SolarSystem/Capture Dust Scale Comparison", "粉塵のスケール差を撮影する",
                "Omni Developer", SolarDustScaleCapture.CaptureMenu,
                "一時的に Play に入り、撮影結果を TestResults に保存します。",
                title: "火星の粉塵：縮尺別に撮影"),
        };

        private static readonly Entry[] Integrated =
        {
            Tool(DevelopmentPrefix + "対数レンダリングの描画確認",
                "Omni.Development.ShaderManufacturing.OmniLocalUrpQualificationMenu", "Run",
                "このプロジェクトで代表シェーダーの描画を確認する", "開いている Unity と URP の組み合わせを隔離コピーで確認します。"),
            Tool(DevelopmentPrefix + "Restore Previous URP Profile",
                "Omni.VersionedConversion.UrpProfileActivation", "RestorePrevious",
                "このプロジェクトのシェーダーと変換器を前回のものに戻す", "このプロジェクトで展開したシェーダーと変換器を復元します。"),
            Tool(DevelopmentPrefix + "3カメ比較テスト",
                "Omni.Verification.Editor.AxisTests.ComparisonAxisWindow", "Open",
                "3カメ比較テスト", "比較軸を選び、代表ケースを実行します。", opensWindow: true),
            Tool(DevelopmentPrefix + "Build Comparison Axis Scenes",
                "Omni.Verification.Editor.AxisTests.ComparisonAxisAuthoring", "Build",
                "3カメ比較：軸シーンを生成", "既定の軸とシーンを生成します。"),
            Tool(DevelopmentPrefix + "Build APV Comparison Axis Scene",
                "Omni.Verification.Editor.AxisTests.ComparisonAxisAuthoring", "BuildApv",
                "3カメ比較：APV 軸シーンを生成", "焼成済みの元シーンから APV 軸シーンを生成します。"),
            Tool(DevelopmentPrefix + "Build Distance Comparison",
                "Omni.Verification.Editor.DistanceComparisonSceneBuilder", "Build",
                "距離比較：シーンを再生成", "既存の GUID を保持して比較シーンを再生成します。"),
            Tool(DevelopmentPrefix + "Export Omni Package (UPM + Demos)",
                "Omni.Editor.Manager.OmniDistributionPackageBuilder", "ExportMenu",
                "Omni 本体とデモを書き出す", "署名付きの Omni 本体（.tgz）と、デモシーン（.unitypackage）を書き出します。", opensWindow: true),
            Tool(DevelopmentPrefix + "Export Omni Core (Signed UPM)",
                "Omni.Editor.Manager.OmniDistributionPackageBuilder", "ExportCoreMenu",
                "Omni 本体のみを書き出す", "署名付きの Omni 本体（.tgz）を書き出します。", opensWindow: true),
            Tool("Omni/PcgWfc/見本: 虚空の巨大構造物の Scene を作る",
                "Omni.PcgWfc.VirtualObject.Editor.VoidMegastructureAutomation", "Build",
                "虚空の巨大構造物：シーンを生成", "見本シーンと関連マテリアルを更新します。"),
            Tool(DevelopmentPrefix + "SolarSystem/モーションブラーを強調 (確認用)",
                "Omni.SolarSystem.Editor.SolarMotionBlurDebugMenu", "Toggle",
                "太陽系：モーションブラーの強調を切り替える", "確認用の強調をオン・オフします。", opensWindow: true),
            Tool(DevelopmentPrefix + "DOTS Radial/Build Sample",
                "Omni.Development.DotsRadial.Editor.DotsRadialSampleBuilder", "BuildMenu",
                "DOTS Radial サンプル：標準/対数比較を再生成", "DOTS の標準・対数比較用シーンと関連資産を更新します。"),
            Tool(DevelopmentPrefix + "DOTS Radial/Open 3D Research Base",
                "Omni.Development.DotsRadial.Editor.DotsRadialSampleBuilder", "OpenThreeDimensionalMenu",
                "DOTS Radial 3D研究：シーンを開く", "既存の3D研究シーンを開きます。", switchesScene: true),
            Tool(DevelopmentPrefix + "Virtual Geometry/Build Moon Contact Precision Scene",
                "VirtualGeometry.Omni.Editor.MoonContactSceneBuilder", "BuildFromMenu",
                "月面接触精度：シーン再生成", "MoonContactPrecision.unity と比較用マテリアルなどを更新します。"),
            Tool(DevelopmentPrefix + "Virtual Geometry/Build Plane Precision Scene",
                "VirtualGeometry.Omni.Editor.PlanePrecisionSceneBuilder", "BuildFromMenu",
                "平面精度：シーン再生成", "PlanePrecision.unity と比較用メッシュ・マテリアルなどを更新します。"),
            Tool(DevelopmentPrefix + "Virtual Geometry/Build Scale Comparison Scene",
                "VirtualGeometry.Omni.Editor.ScaleComparisonSceneBuilder", "BuildFromMenu",
                "縮尺比較：シーン再生成", "ScaleComparison.unity と比較用マテリアル・描画設定を更新します。"),
            Tool(DevelopmentPrefix + "Virtual Geometry/Build Virtual Object Ladder Scene",
                "VirtualGeometry.Omni.Editor.VirtualObjectLadderSceneBuilder", "BuildFromMenu",
                "仮想オブジェクト距離：シーン再生成", "VirtualObjectLadder.unity と検証用マテリアルなどを更新します。"),
            Tool(DevelopmentPrefix + "Verification/Author Accretion Disk VFX",
                "Omni.Verification.Editor.AccretionDiskVfxAuthoring", "AuthorMenu",
                "降着円盤 VFX：生成", "降着円盤の VFX Graph と関連資産を作り直します。"),
            Tool(DevelopmentPrefix + "Verification/Author CosmicScale Shader Graphs",
                "Omni.Verification.Editor.CosmicDemoGraphAuthoring", "AuthorMenu",
                "CosmicScale Shader Graph：生成", "CosmicScale で使う Shader Graph と関連資産を作り直します。"),
            Tool(DevelopmentPrefix + "Verification/Decal Octave Demo",
                "Omni.Verification.Editor.DecalOctaveDemoWindow", "OpenWindow",
                "デカール距離差：デモを開く", "検証用ウィンドウを開き、距離スケールごとのデカール表示を確認できます。", opensWindow: true),
            Tool(DevelopmentPrefix + "Verification/Author Shader Graph Samples",
                "Omni.Verification.Editor.GraphSampleAuthoring", "AuthorMenu",
                "Shader Graph 見本：生成", "Shader Graph の見本と関連資産を作り直します。"),
            Tool(DevelopmentPrefix + "Verification/Build Terminal Shadow Isolation",
                "Omni.Verification.Editor.LightingVerificationSceneBuilder", "BuildTerminalShadowIsolation",
                "Terminal 影の切り分け：シーン再生成", "影の描画経路を切り分ける Terminal 検証シーンを作り直します。"),
            Tool(DevelopmentPrefix + "Verification/Build Terminal Lighting Regression",
                "Omni.Verification.Editor.LightingVerificationSceneBuilder", "BuildTerminalLightingRegression",
                "Terminal 照明回帰：シーン再生成", "Terminal の照明を比較する検証シーンを作り直します。"),
            Tool(DevelopmentPrefix + "Verification/Install Shared APV and Light Probe Fixture",
                "Omni.Verification.Editor.LightingVerificationSceneBuilder", "InstallSharedAdaptiveProbeFixture",
                "APV/ライトプローブ：比較条件を設定", "APV 検証シーンに共通の比較条件を設定して保存します。"),
            Tool(DevelopmentPrefix + "Verification/Build Terminal Ball Isolation Scene",
                "Omni.Verification.Editor.LightingVerificationSceneBuilder", "BuildTerminalBallIsolationScene",
                "Terminal 球体比較：シーン生成", "既存の Terminal を元に、球体の影を切り分ける専用シーンを作ります。"),
            Tool(DevelopmentPrefix + "Render Comparison",
                "Omni.Verification.Editor.RenderComparisonWindow", "Open",
                "標準/対数の同一フレーム：比較を開く", "一時カメラで標準・対数の画像を撮影して並べます。シーンの上書き保存はありません。撮影は Play Mode で行います。", opensWindow: true),
            Tool(DevelopmentPrefix + "Verification/Author Rendering Regression VFX Fixtures",
                "Omni.Verification.Editor.RenderingRegressionVfxFixtureAuthoring", "AuthorMenu",
                "描画回帰 VFX：生成", "描画回帰に使う VFX Graph と検証用資産を作り直します。"),
            Tool(DevelopmentPrefix + "Verification/Author VFX Module Fixtures",
                "Omni.Verification.Editor.VfxModuleFixtureAuthoring", "AuthorMenu",
                "VFX 機能検証：素材生成", "VFX の各機能を個別に確認する検証用資産を作り直します。"),
            Tool(DevelopmentPrefix + "Verification/Build Shader Graph Sample Scenes",
                "Omni.Verification.Editor.GraphSampleSceneBuilder", "BuildMenu",
                "Shader Graph 見本：シーン再生成", "Shader Graph の見本を表示するシーンと関連資産を作り直します。"),
            Tool(DevelopmentPrefix + "Packaging/Build Package Sample Scenes",
                "Omni.Development.OmniPackageSampleBuilder", "BuildMenu",
                "Quick Start：初期状態に戻す", "QuickStart.unity を作り直して保存し、関連マテリアルと README も更新します。",
                outputs: new[] { QuickStartRoot + "QuickStart.unity", QuickStartRoot + "Materials/Cube_10_m.mat", QuickStartRoot + "Materials/Hill_10_km.mat", QuickStartRoot + "Materials/Moon_sized_1_million_km.mat", QuickStartRoot + "Materials/Star_sized_1_light_year.mat", QuickStartRoot + "README.md" }),
            Tool(DevelopmentPrefix + "Debug/Clean Project to Pre-Omni State…",
                "Omni.Development.ProjectMaintenance.OmniProjectCleanerWindow", "Open",
                "Omni 導入前に戻す：確認画面を開く", "変更・削除の対象を確認する専用画面を開きます。実行すると生成物を削除し、Editor を終了します。", opensWindow: true),
            Tool(DevelopmentPrefix + "Verification/Build Standard URP Shader Verification",
                "Omni.Editor.Manager.OmniStandardUrpShaderVerificationBuilder", "BuildMenu",
                "標準 URP シェーダー：検証シーン生成", "標準 URP のシェーダーごとに比較用シーンと関連資産を作ります。"),
            Tool(DevelopmentPrefix + "StreamingSpike/Create Scene",
                "Omni.StreamingSpike.Editor.StreamingSpikeBuilder", "CreateScene",
                "StreamingSpike：初期状態に戻す", "StreamingSpike.unity を作り直して保存します。",
                outputs: new[] { "Assets/StreamingSpike_Generated/" + "StreamingSpike.unity" }),
            Tool(DevelopmentPrefix + "Streaming Inspector/Build Scene and Packs",
                "Omni.StreamingInspector.Editor.StreamingInspectorSceneBuilder", "BuildFromMenu",
                "Streaming Inspector：シーンとパック生成", "検証用シーンと読み込み対象のパックを作り直します。"),
            Tool(DevelopmentPrefix + "Pom Spike/Run",
                "PomSpike.Editor.PomSpikeRunner", "Start",
                "POM 計測：実行", "視差遮蔽マッピングとメッシュの比較計測を実行します。"),
            Tool(DevelopmentPrefix + "Pom Spike/Build Scene",
                "PomSpike.Editor.PomSpikeSceneBuilder", "BuildScene",
                "POM 比較：シーン再生成", "PomSpike.unity と比較用の高さデータ、メッシュ、マテリアルを更新します。"),
            Tool(DevelopmentPrefix + "Parallax Measure/Build Scene",
                "ParallaxMeasure.Editor.ParallaxMeasureSceneBuilder", "BuildFromMenu",
                "視差計測：初期状態に戻す", "ParallaxMeasure.unity を作り直し、地面のマテリアルを更新します。メッシュがなければ作成します。",
                outputs: new[] { "Assets/Developer/Prototypes/ParallaxMeasure/ParallaxMeasure.unity",
                    "Assets/Developer/Prototypes/ParallaxMeasure/Materials/ParallaxGround.mat",
                    "Assets/Developer/Prototypes/ParallaxMeasure/Meshes/ParallaxGround.asset" }),
            Tool(DevelopmentPrefix + "Lighting/Build Lightmap Cell Parity Scene",
                "Omni.Development.Lighting.Editor.OmniLightmapCellSceneBuilder", "BuildParity",
                "ライトマップセル比較：生成・ベイク", "分割したセルのライトマップ比較シーンを作り直してベイクします。"),
            Tool(DevelopmentPrefix + "Lighting/Build Lightmap Cell Huge Bake Scene",
                "Omni.Development.Lighting.Editor.OmniLightmapCellSceneBuilder", "BuildHuge",
                "巨大座標ライトマップ：生成・ベイク", "巨大座標のライトマップ検証シーンを作り直してベイクします。"),
            Tool("Tools/Asteria/Bake Colony Ship",
                "Omni.Asteria.Editor.AsteriaShipBaker", "Bake",
                "Asteria 移民船：ベイク", "移民船のモデルから制作向けのメッシュやマテリアルを作ります。"),
            Tool("Tools/Asteria/Update Colony Ship Materials",
                "Omni.Asteria.Editor.AsteriaShipBaker", "UpdateMaterials",
                "Asteria 移民船：マテリアル更新", "移民船用のマテリアルを再生成して保存します。"),
            Tool("Asteria/Street Actors/Build Actor Assets (Preview Scene)",
                "Omni.Asteria.Editor.AsteriaStreetActorAssetBuilder", "BuildActorAssets",
                "Asteria 街路キャラ：生成", "プレビュー用のキャラクター資産を作ります。"),
            Tool("Asteria/Street Actors/Prepare Radial Material Variants",
                "Omni.Asteria.Editor.AsteriaStreetActorAssetBuilder", "PrepareRadialMaterialVariants",
                "Asteria 街路キャラ：対数描画用素材", "街路キャラクターの対数描画用マテリアルを準備します。"),
            Tool("Asteria/Street Actors/Upgrade Scene Lighting In Place",
                "Omni.Asteria.Editor.AsteriaStreetActorAssetBuilder", "UpgradeActorSceneLightingInPlace",
                "Asteria 街路キャラ：照明更新", "Asteria シーンの街路キャラクターを既存の光源に接続します。シーンは自動保存しません。"),
            Tool("Omni/Development/Asteria/Content/Build Bundles",
                "Omni.Asteria.Editor.AsteriaContent", "BuildBundlesMenu",
                "Asteria 配信バンドル：生成", "Asteria の配信対象を AssetBundle にまとめます。"),
            Tool("Omni/Asteria/Kit/Rebuild Catalog",
                "Omni.Asteria.Editor.AsteriaKitCatalogBuilder", "RebuildMenu",
                "Asteria キット一覧：再生成", "構造物キットの型とバリエーションをカタログにまとめます。"),
            Tool("Omni/Solar System/Build Legacy VG Gas Clouds",
                "Omni.SolarSystem.Editor.SolarGasGiantAuthoring", "BuildLegacy",
                "太陽系 旧方式ガス雲：生成", "旧 Virtual Geometry 方式のガス惑星用の雲データを作ります。"),
            Tool("Omni/Solar System/Build Gas Giant Clouds",
                "Omni.SolarSystem.Editor.SolarGasGiantAuthoring", "Build",
                "太陽系 ガス雲：生成", "ガス惑星用のノイズと雲のプロファイルを作ります。"),
            Tool("Omni/Solar System/Build HUD Font",
                "Omni.SolarSystem.Editor.SolarSystemHudFontBuilder", "Build",
                "太陽系 HUD：フォント生成", "太陽系の HUD で使うフォント資産を作ります。"),
            Tool(DevelopmentPrefix + "Moon/Build Albedo Packs",
                "Omni.Moon.Editor.MoonAlbedoPackBuilder", "BuildFromMenu",
                "月面 色パック：生成", "ストリーミング用に月面の色データをパックします。"),
            Tool(DevelopmentPrefix + "Moon/Build Moon Scene",
                "Omni.Moon.Editor.MoonSceneBuilder", "BuildFromMenu",
                "月面：初期状態に戻す", "Moon.unity を作り直します(月はデモ共通の月の Prefab の写し)。月面のパネル設定とストリーミング設定がなければ作成します。",
                outputs: new[] { "Assets/Omni/Demos/Moon/" + "Moon.unity", "Assets/Omni/Demos/Moon/" + "Configuration/MoonPanel.asset", "Assets/Omni/Demos/Shared/Moon/" + "Configuration/MoonStreamingSettings.asset" }),
            Tool(DevelopmentPrefix + "Moon/Build Height Packs",
                "Omni.Moon.Editor.MoonPackBuilder", "BuildFromMenu",
                "月面 標高パック：生成", "ストリーミング用に月面の標高データをパックします。"),
            Tool(DevelopmentPrefix + "Moon/Build POM Height",
                "Omni.Moon.Editor.MoonPomHeightBuilder", "Build",
                "月面 視差高さ：生成", "月面の視差遮蔽マッピングに使う高さテクスチャを作ります。"),
            Tool(DevelopmentPrefix + "CosmicScale/Edit Mode Animation",
                "Omni.CosmicScale.Editor.CosmicEditModeAnimation", "ToggleEnabled",
                "CosmicScale 編集時アニメ：切り替え", "Edit Mode のアニメーション再生をオン／オフします。", opensWindow: true),
            Tool(DevelopmentPrefix + "Verification/Build Decal Verification",
                "Omni.Verification.Editor.DecalVerificationSceneBuilder", "BuildMenu",
                "デカール検証：シーン再生成", "デカールの投影と描画を比較する検証シーンと関連資産を作り直します。"),
            Tool(DevelopmentPrefix + "Verification/Build Far Logical VFX Verification",
                "Omni.Verification.Editor.FarLogicalVfxVerificationSceneBuilder", "BuildMenu",
                "遠方 VFX 検証：シーン再生成", "遠方の論理座標に置いた VFX を確認する検証シーンを作り直します。"),
            Tool(DevelopmentPrefix + "Verification/Build Forward Lighting Paths",
                "Omni.Verification.Editor.ForwardLightingPathsVerification", "Build",
                "Forward/Forward+ 照明比較：初期状態に戻す", "ForwardLightingPaths.unity と比較用のマテリアルを更新します。",
                outputs: new[] { "Assets/Developer/Verification/Core/Fixtures/Lighting/ForwardLightingPaths.unity",
                    "Assets/Developer/Verification/Core/Generated/Lighting/Materials/ForwardPathsSurface.mat" }),
            Tool(DevelopmentPrefix + "Verification/Build Functions Verification List",
                "Omni.Verification.Editor.FunctionsVerificationLauncherBuilder", "BuildMenu",
                "機能検証一覧：シーン再生成", "機能別の検証シーンを選ぶ一覧を作り直します。"),
            Tool(DevelopmentPrefix + "Verification/Build Lighting Verification",
                "Omni.Verification.Editor.LightingVerificationSceneBuilder", "BuildAll",
                "照明検証：一括再生成", "反射、影、ライトマップなどの検証シーンと関連資産を作り直します。"),
            Tool(DevelopmentPrefix + "Verification/Build Realtime Shadow Verification",
                "Omni.Verification.Editor.LightingVerificationSceneBuilder", "BuildRealtimeShadows",
                "リアルタイム影：検証シーン再生成", "リアルタイム影の比較シーンを作り直します。"),
            Tool(DevelopmentPrefix + "Verification/Bake Lighting Verification",
                "Omni.Verification.Editor.LightingVerificationSceneBuilder", "BakeAll",
                "照明検証：ベイク", "指定の照明検証シーンを開き、プローブやライトマップをベイクして保存します。"),
            Tool(DevelopmentPrefix + "Verification/Install Verification Scene Controls",
                "Omni.Verification.Editor.OmniVerificationFlyCameraSceneInstaller", "InstallMenu",
                "検証シーン：操作カメラ設定", "対象一覧の検証シーンに操作用カメラの設定を追加して保存します。"),
            Tool(DevelopmentPrefix + "Verification/Build Rendering Regression",
                "Omni.Verification.Editor.RenderingRegressionSceneBuilder", "BuildAll",
                "描画回帰：一括再生成", "描画回帰用のシーン、Hub、関連資産を作り直します。"),
            Tool(DevelopmentPrefix + "Verification/Build Shader Graph Module Verification",
                "Omni.Verification.Editor.ShaderGraphModuleVerification", "BuildMenu",
                "Shader Graph 機能検証：シーン再生成", "Shader Graph の機能を個別に確認する検証シーンを作り直します。"),
            Tool(DevelopmentPrefix + "Verification/Build VFX Module Verification",
                "Omni.Verification.Editor.VfxModuleVerificationSceneBuilder", "BuildMenu",
                "VFX 機能検証：シーン再生成", "VFX の機能を個別に確認する検証シーンを作り直します。"),
            Tool(DevelopmentPrefix + "Verification/LargeWorld Depth Resolution",
                "Omni.Editor.Manager.Tests.H2PlateWindow", "Open",
                "LargeWorld：深度の分解能を表示", "保存済みの測定結果を別ウィンドウで表示します。", opensWindow: true),
            Tool(DevelopmentPrefix + "Verification/LargeWorld Depth Resolution in Game View",
                "Omni.Editor.Manager.Tests.H2PlateWindow", "ToggleGameOverlay",
                "LargeWorld：Game View の結果表示を切り替える", "最新の測定結果を Game View に重ねて表示します。もう一度押すと消えます。", opensWindow: true),
            Tool(DevelopmentPrefix + "Verification/Capture D24S8 Stencil Window",
                "Omni.Editor.Manager.Tests.RadialD24StencilWindowTests", "CaptureWindow",
                "D24S8 ステンシルの窓を撮影する", "撮影結果を TestResults/D24StencilWindow に保存します。"),
            Tool(DevelopmentPrefix + "Observer/Rebuild Radial Observer Prefab",
                "Omni.Observer.Editor.RadialObserverRigBuilder", "RebuildPrefab",
                "Radial Observer：Prefab 再生成", "オブザーバーカメラを追加するときに使う Prefab を更新します。"),
        };

        private enum Section { Urp, Verification, Distribution, Tools }

        [SerializeField] private Section m_Section;
        private Entry[] m_Entries;
        private ToolbarSearchField m_Search;
        private VisualElement m_Commands;
        private VisualElement m_Rows;

#if OMNI_DEVELOPMENT
        [MenuItem(MenuPath)]
#endif
        private static void Open() => GetWindow<OmniMenuInventoryWindow>("Omni Developer");

        public void CreateGUI()
        {
            this.m_Entries = Moved.Concat(Integrated).ToArray();
            this.rootVisualElement.Clear();
            var tabs = new Toolbar();
            var sections = new[] { "同梱用シェーダー", "配布前のテスト", "配布", "開発ツール" };
            var toggles = new List<ToolbarToggle>();
            for (int i = 0; i < sections.Length; i++)
            {
                var section = (Section)i;
                var tab = new ToolbarToggle { text = sections[i], value = section == this.m_Section };
                toggles.Add(tab);
                tab.RegisterValueChangedCallback(_ =>
                {
                    this.m_Section = section;
                    for (int index = 0; index < toggles.Count; index++)
                        toggles[index].SetValueWithoutNotify(index == (int)section);
                    this.ShowSection();
                });
                tabs.Add(tab);
            }
            this.rootVisualElement.Add(tabs);
            this.m_Commands = new VisualElement();
            this.m_Search = new ToolbarSearchField();
            this.m_Rows = new VisualElement();
            var scroll = new ScrollView();
            scroll.Add(this.m_Commands);
            scroll.Add(this.m_Search);
            scroll.Add(this.m_Rows);
            this.rootVisualElement.Add(scroll);
            this.m_Search.RegisterValueChangedCallback(_ => this.Rebuild());
            this.ShowSection();
        }

        private void ShowSection()
        {
            this.m_Commands.Clear();
            if (this.m_Section == Section.Urp && Application.platform == RuntimePlatform.WindowsEditor)
                this.m_Commands.Add(OmniDeveloperCommands.CreateUrpPanel());
            else if (this.m_Section == Section.Verification && Application.platform == RuntimePlatform.WindowsEditor)
                this.m_Commands.Add(OmniDeveloperCommands.CreateAcceptancePanel());
            else if (this.m_Section == Section.Distribution)
            {
                const string builder = "Omni.Editor.Manager.OmniDistributionPackageBuilder";
                var status = new Label { name = "distribution-status" };
                status.style.whiteSpace = WhiteSpace.Normal;
                var description = new Label(
                    "本体は署名付きの .tgz で書き出します。「本体とデモ」ではデモシーンの .unitypackage が加わります。\n出力先  TestResults/Distribution");
                description.style.whiteSpace = WhiteSpace.Normal;
                var readStatus = ResolveTool(builder, "ReadInteractiveExportStatus");
                void RefreshExportStatus() => status.text = readStatus?.Invoke(null, null) as string ?? "書き出しツールを読み込めません。";
                this.m_Commands.Add(description);
                this.m_Commands.Add(status);
                RefreshExportStatus();
                status.schedule.Execute(RefreshExportStatus).Every(300);
                this.m_Commands.Add(new Button(() => InvokeTool(builder, "ShowDistributionFolder")) { text = "出力先を開く" });
            }
            if (this.m_Section == Section.Urp)
            {
                var urp = UnityEditor.PackageManager.PackageInfo.GetAllRegisteredPackages()
                    .FirstOrDefault(package => package.name == "com.unity.render-pipelines.universal");
                var heading = new Label($"今開いているプロジェクトで行う操作\nUnity {Application.unityVersion} ／ URP {urp?.version ?? "未導入"}");
                heading.style.marginTop = 12;
                this.m_Commands.Add(heading);
            }
            bool searchable = this.m_Section == Section.Tools || this.m_Section == Section.Verification;
            this.m_Search.style.display = searchable ? DisplayStyle.Flex : DisplayStyle.None;
            this.m_Search.SetValueWithoutNotify("");
            this.Rebuild();
        }

        private static Section GetSection(string path)
        {
            if (path == DevelopmentPrefix + "対数レンダリングの描画確認" ||
                path == DevelopmentPrefix + "Restore Previous URP Profile")
                return Section.Urp;
            if (path.StartsWith(DevelopmentPrefix + "Export ", StringComparison.Ordinal))
                return Section.Distribution;
            if (path.StartsWith(DevelopmentPrefix + "Verification/", StringComparison.Ordinal) ||
                path == DevelopmentPrefix + "3カメ比較テスト" ||
                path == DevelopmentPrefix + "Build Comparison Axis Scenes" ||
                path == DevelopmentPrefix + "Build APV Comparison Axis Scene" ||
                path == DevelopmentPrefix + "Build Distance Comparison" ||
                path == DevelopmentPrefix + "Render Comparison")
                return Section.Verification;
            return Section.Tools;
        }

        private void Rebuild()
        {
            this.m_Rows.Clear();
            bool found = false;
            foreach (Entry entry in this.m_Entries)
            {
                bool moved = entry.Destination != null;
                if (GetSection(entry.Path) != this.m_Section || !entry.Matches(this.m_Search.value.Trim()) ||
                    (entry.TargetType == "Omni.Development.ShaderManufacturing.OmniLocalUrpQualificationMenu" &&
                        Application.platform != RuntimePlatform.WindowsEditor))
                    continue;

                found = true;
                var row = new VisualElement();
                row.style.marginBottom = 2;
                if (entry.Run != null)
                {
                    // 題名と短い説明を、ボタン名の1行に収める。詳しい説明は吹き出しと確認画面に出す。
                    var button = new Button(() => Execute(entry)) { text = entry.Title, tooltip = entry.Purpose };
                    button.style.unityTextAlign = TextAnchor.MiddleLeft;
                    button.style.whiteSpace = WhiteSpace.Normal;
                    row.Add(button);
                }
                else
                {
                    var title = new Label(entry.Title) { tooltip = entry.Purpose };
                    title.style.unityFontStyleAndWeight = FontStyle.Bold;
                    row.Add(title);
                    var purpose = new Label(moved ? entry.Purpose + "（移動先　" + entry.Destination + "）" : entry.Purpose);
                    purpose.style.whiteSpace = WhiteSpace.Normal;
                    row.Add(purpose);
                }
                this.m_Rows.Add(row);
            }

            if (!found)
                this.m_Rows.Add(new Label("一致する項目がありません。"));
        }

        private static void Execute(Entry entry)
        {
            string blocked = BlockReason(entry.Confirmation != null, entry.AllowPlayMode);
            if (blocked != null)
            {
                EditorUtility.DisplayDialog("実行できません", blocked, "閉じる");
                return;
            }
            if (entry.Confirmation != null &&
                !EditorUtility.DisplayDialog(entry.Title, entry.Confirmation,
                    entry.Outputs == null ? "実行" : "初期状態に戻す", "キャンセル"))
                return;

            try
            {
                blocked = BlockReason(entry.Confirmation != null, entry.AllowPlayMode);
                if (blocked != null)
                {
                    EditorUtility.DisplayDialog("実行できません", blocked, "閉じる");
                    return;
                }
                if (entry.Path == DevelopmentPrefix + "Restore Previous URP Profile" && !ConfirmRestore())
                    return;
                entry.Run();
            }
            catch (Exception exception)
            {
                Debug.LogException(exception);
                EditorUtility.DisplayDialog("実行に失敗しました", exception.Message, "閉じる");
            }
        }

        private static bool ConfirmRestore()
        {
            const string type = "Omni.VersionedConversion.UrpProfileActivation";
            var deployment = ResolveTool(type, "Open").Invoke(null, null);
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
            var state = deployment.GetType().GetMethod("ReadState", flags).Invoke(deployment, null);
            string Field(object obj, string name) => (string)obj.GetType().GetField(name).GetValue(obj);
            string journalId = Field(state, "phase") == "recovery-failed"
                ? Field(state, "pendingJournal") : Field(state, "previousJournal");
            if (string.IsNullOrEmpty(journalId) ||
                (Field(state, "phase") != "recovery-failed" && !string.IsNullOrEmpty(Field(state, "pendingJournal"))))
            {
                EditorUtility.DisplayDialog("前回の一式に戻す", string.IsNullOrEmpty(Field(state, "pendingJournal"))
                    ? "このプロジェクトには復元できる記録がありません。" : "切り替えが完了してから実行してください。", "閉じる");
                return false;
            }
            var journal = deployment.GetType().GetMethod("LoadJournal", flags).Invoke(deployment, new object[] { journalId });
            string previous = Field(journal, "previousProfile");
            var converter = deployment.GetType().GetMethod("ConverterProfileFor", BindingFlags.Static | BindingFlags.NonPublic);
            string previousConverter = (string)converter.Invoke(null, new object[] { Field(journal, "previousConverterProfile"),
                previous, journal.GetType().GetField("previousFiles").GetValue(journal) });
            string Pair(string shader, string tool) =>
                $"シェーダー  {shader ?? "切替前の状態"}\n変換器  {(string.IsNullOrEmpty(tool) ? "有効な一式なし" : tool)}";
            string currentConverter = (string)state.GetType().GetProperty("ConverterProfile", flags).GetValue(state);
            return EditorUtility.DisplayDialog("このプロジェクトのシェーダーと変換器を戻す",
                "現在使用中\n" + Pair(Field(state, "activeProfile"), currentConverter) +
                "\n\n戻した後\n" + Pair(previous, previousConverter), "前回のものに戻す", "キャンセル");
        }

        private static string BlockReason(bool requiresSavedScenes, bool allowPlayMode)
        {
            if (EditorApplication.isCompiling || EditorApplication.isUpdating)
                return "コンパイル、インポートが終わってから実行してください。";
            if (!allowPlayMode && EditorApplication.isPlayingOrWillChangePlaymode)
                return "Play Mode を終了してから実行してください。";
            if (requiresSavedScenes)
            {
                for (int i = 0; i < SceneManager.sceneCount; i++)
                {
                    Scene scene = SceneManager.GetSceneAt(i);
                    if (scene.isLoaded && (scene.isDirty || string.IsNullOrEmpty(scene.path)))
                        return "未保存のシーンがあります。保存してから実行してください。\n" +
                            (string.IsNullOrEmpty(scene.path) ? scene.name : scene.path);
                }
            }
            return null;
        }

        // 複数の開発用アセンブリにある既存の入口を、依存の追加なしで呼ぶ。
        private static MethodInfo ResolveTool(string typeName, string methodName)
        {
            foreach (Assembly assembly in UnityEngine.Assemblies.CurrentAssemblies.GetLoadedAssemblies())
            {
                Type type = assembly.GetType(typeName, false);
                if (type != null)
                    return type.GetMethod(methodName, BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic,
                        null, Type.EmptyTypes, null);
            }
            return null;
        }

        private static void InvokeTool(string typeName, string methodName)
        {
            MethodInfo method = ResolveTool(typeName, methodName) ??
                throw new InvalidOperationException("開発ツールの入口が見つかりません。 " + typeName + "." + methodName);
            try
            {
                if (method.Invoke(null, null) is string report)
                    Debug.Log(report);
            }
            catch (TargetInvocationException exception) when (exception.InnerException != null)
            {
                ExceptionDispatchInfo.Capture(exception.InnerException).Throw();
            }
        }

        private static Entry Tool(string path, string type, string method, string title, string purpose,
            bool opensWindow = false, string[] outputs = null, bool switchesScene = false)
        {
            string confirmation = opensWindow ? null : purpose;
            if (outputs != null)
            {
                confirmation += "\n\n対象シーン\n" + outputs[0] +
                    "\n\n作成・上書きの対象ファイル\n" + string.Join("\n", outputs) +
                    "\n\n対象シーンに保存済みの手編集は置き換わります。";
            }
            else if (switchesScene)
            {
                confirmation += "\n\n開いているシーンが切り替わります。";
            }
            return new Entry(path, purpose, "Omni Developer", () => InvokeTool(type, method), confirmation,
                title, opensWindow, outputs, type, method);
        }

        /// <summary>棚卸しに表示する項目と、明示的に許可した実行経路です。</summary>
        private sealed class Entry
        {
            internal Entry(string path, string purpose, string destination = null, Action run = null,
                string confirmation = null, string title = null, bool allowPlayMode = false,
                string[] outputs = null, string targetType = null, string targetMethod = null)
            {
                this.Path = path;
                this.Purpose = purpose;
                this.Destination = destination;
                this.Run = run;
                this.Confirmation = confirmation;
                this.Title = title ?? path;
                this.AllowPlayMode = allowPlayMode;
                this.Outputs = outputs;
                this.TargetType = targetType;
                this.TargetMethod = targetMethod;
            }

            internal string Path { get; }
            internal string Purpose { get; }
            internal string Destination { get; }
            internal Action Run { get; }
            internal string Confirmation { get; }
            internal string Title { get; }
            internal bool AllowPlayMode { get; }
            internal string[] Outputs { get; }
            internal string TargetType { get; }
            internal string TargetMethod { get; }

            internal bool Matches(string query) =>
                this.Path.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0 ||
                this.Title.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0 ||
                this.Purpose.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0 ||
                this.Outputs?.Any(path => path.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0) == true ||
                this.Destination?.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0;
        }
    }
}
