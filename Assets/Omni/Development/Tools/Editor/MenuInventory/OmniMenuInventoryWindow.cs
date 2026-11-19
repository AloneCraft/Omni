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
    /// <summary>Omni の Window メニューと、移動した開発ツールを探すための一覧です。</summary>
    internal sealed class OmniMenuInventoryWindow : EditorWindow
    {
        private const string DevelopmentPrefix = "Window/Omni Development/";
        private const string ProductPrefix = "Window/Omni/";
        private const string MenuPath = DevelopmentPrefix + "Menu Inventory";
        private const string QuickStartRoot = "Assets/Omni/Development/Distribution/PackageSamples/QuickStart/";
        private static readonly Entry[] Moved =
        {
            new Entry(ProductPrefix + "Solar Catalog/Show", "編集中の太陽系で天体を探す",
                "SolarSystem の Scene View チュートリアル"),
            new Entry(ProductPrefix + "Solar Catalog/Status", "カタログの状態を Console に出力する",
                "Menu Inventory", () => Debug.Log(SolarCatalogSceneViewCommands.Status()),
                title: "太陽系カタログ：状態を Console に出力"),
            new Entry(ProductPrefix + "SolarSystem/Author Mars Dust", "火星の粉塵素材と Scene 参照を更新する",
                "Menu Inventory > Author Mars Dust", SolarMarsDustAuthoring.AuthorMenu,
                "Graph・テクスチャを生成し、SolarSystem の Scene 参照を更新します。",
                title: "火星の粉塵：素材生成"),
            new Entry(ProductPrefix + "SolarSystem/Capture Dust Scale Comparison", "粉塵のスケール差を撮影する",
                "Menu Inventory > Capture Dust Scale Comparison", SolarDustScaleCapture.CaptureMenu,
                "一時的に Play に入り、撮影結果を TestResults に保存します。",
                title: "火星の粉塵：縮尺別に撮影"),
        };

        private static readonly Entry[] Integrated =
        {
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
                outputs: new[] { "Assets/Omni/Development/ParallaxMeasure/ParallaxMeasure.unity",
                    "Assets/Omni/Development/ParallaxMeasure/Materials/ParallaxGround.mat",
                    "Assets/Omni/Development/ParallaxMeasure/Meshes/ParallaxGround.asset" }),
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
                "Omni.Moon.Editor.MoonGenericSceneBuilder", "Build",
                "月面：初期状態に戻す", "保存済みの OldMoon.unity(Surface 版)を元に、汎用メッシュ描画の Moon.unity を作り直します。",
                outputs: new[] { "Assets/Omni/Demos/Moon/" + "Moon.unity" }),
            Tool(DevelopmentPrefix + "Moon/Build Height Packs",
                "Omni.Moon.Editor.MoonPackBuilder", "BuildFromMenu",
                "月面 標高パック：生成", "ストリーミング用に月面の標高データをパックします。"),
            Tool(DevelopmentPrefix + "Moon/Build POM Height",
                "Omni.Moon.Editor.MoonPomHeightBuilder", "Build",
                "月面 視差高さ：生成", "月面の視差遮蔽マッピングに使う高さテクスチャを作ります。"),
            Tool(DevelopmentPrefix + "Moon/Build POM Height (fine layers)",
                "Omni.Moon.Editor.MoonPomHeightBuilder", "BuildFineLayers",
                "月面 視差高さ(細層)：生成", "月面の細かい起伏を表現する追加の高さテクスチャを作ります。"),
            Tool(DevelopmentPrefix + "Moon/Build OldMoon Scene",
                "Omni.Moon.Editor.MoonSceneBuilder", "BuildFromMenu",
                "月面 Surface 版：初期状態に戻す", "比べる相手の OldMoon.unity(Surface 版)を作り直し、月面のマテリアルとパネル設定を更新します。ストリーミング設定がなければ作成します。",
                outputs: new[] { "Assets/Omni/Demos/Moon/" + "OldMoon.unity", "Assets/Omni/Demos/Moon/" + "Materials/MoonTerrain.mat", "Assets/Omni/Demos/Moon/" + "Configuration/MoonPanel.asset", "Assets/Omni/Demos/Shared/Moon/" + "Configuration/MoonStreamingSettings.asset" }),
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
                outputs: new[] { "Assets/Omni/Core/Verification/Functions/Lighting/ForwardLightingPaths.unity",
                    "Assets/Omni/Core/Verification/Generated/Lighting/Materials/ForwardPathsSurface.mat" }),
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
            Tool(DevelopmentPrefix + "Observer/Rebuild Radial Observer Prefab",
                "Omni.Observer.Editor.RadialObserverRigBuilder", "RebuildPrefab",
                "Radial Observer：Prefab 再生成", "オブザーバーカメラを追加するときに使う Prefab を更新します。"),
        };

        private Entry[] m_Entries;
        private ToolbarSearchField m_Search;
        private DropdownField m_Filter;
        private ScrollView m_Rows;

#if OMNI_DEVELOPMENT
        [MenuItem(MenuPath)]
#endif
        private static void Open() => GetWindow<OmniMenuInventoryWindow>("Omni Menu Inventory");

        public void CreateGUI()
        {
            this.m_Entries = ReadCurrentMenus().Concat(Moved).Concat(Integrated).ToArray();
            this.rootVisualElement.Clear();
            this.m_Search = new ToolbarSearchField();
            this.m_Filter = new DropdownField("表示",
                new List<string> { "すべて", "現行メニュー", "統合済み", "シーン初期化" }, 0);
            this.m_Rows = new ScrollView();
            this.rootVisualElement.Add(this.m_Search);
            this.rootVisualElement.Add(this.m_Filter);
            this.rootVisualElement.Add(this.m_Rows);
            this.m_Search.RegisterValueChangedCallback(_ => this.Rebuild());
            this.m_Filter.RegisterValueChangedCallback(_ => this.Rebuild());
            this.Rebuild();
        }

        private static IEnumerable<Entry> ReadCurrentMenus()
        {
            return TypeCache.GetMethodsWithAttribute<MenuItem>()
                .SelectMany(method => method.GetCustomAttributes<MenuItem>(false))
                .Where(attribute => !attribute.validate &&
                    (attribute.menuItem.StartsWith(DevelopmentPrefix, StringComparison.Ordinal) ||
                    attribute.menuItem.StartsWith(ProductPrefix, StringComparison.Ordinal)))
                .Select(attribute => attribute.menuItem)
                .Distinct(StringComparer.Ordinal)
                .OrderBy(path => path, StringComparer.Ordinal)
                .Select(path => new Entry(path, DescribeCurrentMenu(path)));
        }

        private static string DescribeCurrentMenu(string path)
        {
            int start = path.StartsWith(DevelopmentPrefix, StringComparison.Ordinal)
                ? DevelopmentPrefix.Length : ProductPrefix.Length;
            string section = path.Substring(start).Split('/')[0];
            if (section.StartsWith("Export ", StringComparison.Ordinal) || section == "Packaging")
                return "配布・パッケージ";
            if (section == "Verification" || section == "Render Comparison")
                return "検証・比較";
            return section == "Debug" ? "メンテナンス" : section;
        }

        private void Rebuild()
        {
            this.m_Rows.Clear();
            foreach (Entry entry in this.m_Entries)
            {
                bool moved = entry.Destination != null;
                if ((this.m_Filter.index == 1 && moved) || (this.m_Filter.index == 2 && !moved) ||
                    (this.m_Filter.index == 3 && entry.Outputs == null) ||
                    !entry.Matches(this.m_Search.value.Trim()))
                    continue;

                var row = new VisualElement();
                row.style.marginBottom = 2;
                if (entry.Run != null)
                {
                    // 題名と短い説明を、ボタン名の1行に収める。詳しい説明は吹き出しと確認画面に出す。
                    var button = new Button(() => Execute(entry)) { text = entry.Title, tooltip = entry.Purpose };
                    button.style.unityTextAlign = TextAnchor.MiddleLeft;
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

            if (this.m_Rows.childCount == 0)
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
                entry.Run();
            }
            catch (Exception exception)
            {
                Debug.LogException(exception);
                EditorUtility.DisplayDialog("実行に失敗しました", exception.Message, "閉じる");
            }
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
            return new Entry(path, purpose, "Menu Inventory", () => InvokeTool(type, method), confirmation,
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
