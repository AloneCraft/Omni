using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Omni;
using Omni.Verification;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

/// <summary>
/// 標準URP Module Sceneの描画を切り分ける開発用の診断です。Sceneを保存せず、変更した状態は必ず戻します。
/// </summary>
internal static class OmniModuleRenderDiagnostics
{
    private const int Width = 640;
    private const int Height = 360;

    // 撮影の大きさと形式。既定は上の定数とARGB32で、floor-game-size／floor-hdr の変種の間だけ変える。
    private static int s_Width = Width;
    private static int s_Height = Height;
    private static RenderTextureFormat s_Format = RenderTextureFormat.ARGB32;
    private static readonly Color s_Background = new Color(0.5f, 0.5f, 0.5f, 1f);

    /// <summary>
    /// 開いているModule SceneのOmni側（画像右半分）を、指定した条件で撮って平均輝度と入力を報告します。
    /// variant: baseline / albedo（URP Rendering DebuggerでAlbedoだけ）/ no-shadow（主光源の影なし）/
    /// source-shader（Omni Terrainのpatchを元URPのShaderで描く）/ standard（RadialCamera無効）。
    /// floor / floor-no-priming は、床（Plane）を残したままTerrainが画面に寄与する画素数を列ごとに数える
    /// （Terrainを無効にした撮影との差）。floor-no-priming は加えてDepth Primingを無効にする。
    /// </summary>
    /// <summary>Module Sceneの列（左からURP、Radial恒等、Radial対数）の名前です。</summary>
    private static readonly string[] ColumnNames = { "urp", "identity", "log" };

    /// <summary>
    /// 列の境界（画素）です。撮影ごとに <see cref="UpdateColumnBoundaries"/> で決めます。
    /// </summary>
    private static readonly int[] s_ColumnBoundaries = { Width / 3, Width * 2 / 3 };

    private static int ColumnOf(int x)
    {
        if (x >= s_ColumnBoundaries[1])
        {
            return 2;
        }
        return x >= s_ColumnBoundaries[0] ? 1 : 0;
    }

    /// <summary>
    /// 3列の固定位置（名前が「Source - 」「Identity - 」「Omni - 」のFixture）をCameraへ投影し、隣どうしの中点を
    /// 列の境界にします。見つからなければ画像を3等分します（Module Builderの撮影と同じ規則）。
    /// </summary>
    private static void UpdateColumnBoundaries(Scene scene, Camera camera)
    {
        string[] prefixes = { "Source - ", "Identity - ", "Omni - " };
        Transform[] transforms = scene.GetRootGameObjects()
            .SelectMany(root => root.GetComponentsInChildren<Transform>(true))
            .ToArray();
        var centers = new float[prefixes.Length];
        for (int column = 0; column < prefixes.Length; column++)
        {
            Transform anchor = transforms.FirstOrDefault(item =>
                item.name.StartsWith(prefixes[column], StringComparison.Ordinal));
            if (anchor == null)
            {
                s_ColumnBoundaries[0] = s_Width / 3;
                s_ColumnBoundaries[1] = s_Width * 2 / 3;
                return;
            }
            centers[column] = camera.WorldToViewportPoint(anchor.position).x;
        }
        s_ColumnBoundaries[0] = Mathf.RoundToInt((centers[0] + centers[1]) * 0.5f * s_Width);
        s_ColumnBoundaries[1] = Mathf.RoundToInt((centers[1] + centers[2]) * 0.5f * s_Width);
    }

    /// <summary>
    /// 比較スコープでRadialの列を差し替えた状態の、列ごとのRendererとScene BRGの状態を報告します（差し替えは戻します）。
    /// </summary>
    private static string DiagnoseComparisonScopeState(Scene scene, Camera camera)
    {
        var builder = new StringBuilder();
        using (Omni.Verification.Editor.RadialComparisonScope scope =
               Omni.Verification.Editor.RadialComparisonScope.Apply(scene))
        {
            string preparation = Omni.Editor.BatchRendering.RadialSceneBrgEditorIntegration
                .PrepareLoadedSceneSidecarsForAutomation();
            Omni.BatchRendering.RadialSceneBatchRendererService.ProcessPendingChanges();
            RadialGlobalRenderSystem.MarkDirty();
            for (int warmup = 0; warmup < 2; warmup++)
            {
                RadialGlobalRenderSystem.ApplyForCamera(camera);
                camera.Render();
            }

            builder.Append("replacedRenderers=").Append(scope.ReplacedRendererCount)
                .Append("; preparation=").Append(preparation)
                .Append("; backend=").Append(Omni.BatchRendering.RadialBatchRendererRegistry.Mode)
                .Append("; serviceState=").Append(Omni.BatchRendering.RadialSceneBatchRendererService.BackendState)
                .Append("; residents=").Append(Omni.BatchRendering.RadialSceneBatchRendererService.ResidentInstanceCount)
                .Append("; lastFailure=").Append(Omni.BatchRendering.RadialSceneBatchRendererService.LastFailureReason)
                .AppendLine();
            foreach (RadialComparisonColumn column in scene.GetRootGameObjects()
                         .SelectMany(root => root.GetComponentsInChildren<RadialComparisonColumn>(true)))
            {
                foreach (Renderer renderer in column.GetComponentsInChildren<Renderer>(true))
                {
                    Material material = renderer.sharedMaterial;
                    builder.Append(column.Kind).Append(" | ").Append(renderer.name)
                        .Append(" | enabled=").Append(renderer.enabled)
                        .Append(" active=").Append(renderer.gameObject.activeInHierarchy)
                        .Append(" forceOff=").Append(renderer.forceRenderingOff)
                        .Append(" visible=").Append(renderer.isVisible)
                        .Append(" shader=").Append(material != null && material.shader != null ? material.shader.name : "<null>")
                        .Append(" radialContract=").Append(RadialMaterialContract.DeclaresRadialTransform(material))
                        .Append(" material=").Append(material != null ? UnityEditor.AssetDatabase.GetAssetPath(material) : "<null>")
                        .AppendLine();
                }
            }
        }

        return builder.ToString();
    }

    internal static string DiagnoseModule(string variant)
    {
        Scene scene = SceneManager.GetActiveScene();
        Camera camera = scene.GetRootGameObjects()
            .SelectMany(root => root.GetComponentsInChildren<Camera>(true))
            .FirstOrDefault(item => item.GetComponent<OmniVerificationSceneControls>() != null);
        if (camera == null)
        {
            throw new InvalidOperationException("The active scene has no verification main camera: " + scene.path);
        }

        if (variant == "scope-state")
        {
            return DiagnoseComparisonScopeState(scene, camera);
        }

        RadialCamera radial = camera.GetComponent<RadialCamera>();
        Light[] lights = Object.FindObjectsByType<Light>(FindObjectsInactive.Exclude);
        GameObject[] labelsAndFloor = scene.GetRootGameObjects()
            .SelectMany(root => root.GetComponentsInChildren<Transform>(true))
            .Select(item => item.gameObject)
            .Where(item => item.name == "Plane" || item.GetComponent<TMPro.TextMeshPro>() != null)
            .ToArray();
        bool[] activeStates = labelsAndFloor.Select(item => item.activeSelf).ToArray();
        bool radialEnabled = radial != null && radial.enabled;
        bool keepFloor = variant.StartsWith("floor", StringComparison.Ordinal);
        int previousDiagnosticEnabled = Shader.GetGlobalInteger("_OmniRadialDiagnosticEnabled");
        int previousDiagnosticMask = Shader.GetGlobalInteger("_OmniRadialDiagnosticMask");
        Transform swapA = null;
        Transform swapB = null;
        Vector3 swapPositionA = Vector3.zero;
        Vector3 swapPositionB = Vector3.zero;
        Transform movedFloor = null;
        Vector3 originalFloorPosition = Vector3.zero;
        UniversalRendererData primingRenderer = null;
        DepthPrimingMode originalPriming = DepthPrimingMode.Disabled;
        LightShadows[] shadows = lights.Select(light => light.shadows).ToArray();
        var debug = UniversalRenderPipelineDebugDisplaySettings.Instance;
        DebugMaterialMode materialMode = debug.materialSettings.materialDebugMode;
        Color background = camera.backgroundColor;
        bool asyncCompilation = ShaderUtil.allowAsyncCompilation;
        var swappedMaterials = new List<(Renderer Renderer, Material Material)>();
        var terrainRestores = new List<(Terrain Terrain, TerrainData Data, TerrainData Copy)>();
        var report = new StringBuilder();
        report.Append("variant=").Append(variant).Append(", scene=").Append(scene.name);
        try
        {
            ShaderUtil.allowAsyncCompilation = false;
            camera.backgroundColor = s_Background;
            foreach (GameObject item in labelsAndFloor)
            {
                if (keepFloor && item.name == "Plane")
                {
                    continue;
                }
                item.SetActive(false);
            }

            switch (variant)
            {
                case "baseline":
                case "floor":
                    break;
                case "floor-game-size":
                    // 実画面（Game View）に近い大きさ。撮影の大きさで結果が変わるかを見る。
                    s_Width = 1065;
                    s_Height = 700;
                    break;
                case "floor-hdr":
                    s_Format = RenderTextureFormat.ARGBHalf;
                    break;
                case "floor-no-priming":
                    primingRenderer = FindCameraRendererData(camera);
                    originalPriming = primingRenderer.depthPrimingMode;
                    report.Append(", depthPriming=").Append(originalPriming).Append("->Disabled");
                    primingRenderer.depthPrimingMode = DepthPrimingMode.Disabled;
                    break;
                case "albedo":
                    debug.materialSettings.materialDebugMode = DebugMaterialMode.Albedo;
                    break;
                case "no-shadow":
                    foreach (Light light in lights)
                    {
                        light.shadows = LightShadows.None;
                    }
                    break;
                case "standard":
                    if (radial != null)
                    {
                        radial.enabled = false;
                    }
                    break;
                case "source-shader":
                    break;
                case "four-layers":
                    // 共有のTerrainData資産は変更しません（レイヤーを減らすとalphamapの配合が失われるため）。
                    // Omni側のTerrainだけに、4レイヤーの一時的な複製を割り当てます。
                    foreach (Terrain terrain in scene.GetRootGameObjects().SelectMany(root => root.GetComponentsInChildren<Terrain>(true)))
                    {
                        if (terrain.terrainData == null || terrain.materialTemplate == null ||
                            !terrain.materialTemplate.shader.name.StartsWith("Omni/", StringComparison.Ordinal) ||
                            terrain.terrainData.terrainLayers.Length <= 4)
                        {
                            continue;
                        }
                        TerrainData copy = Object.Instantiate(terrain.terrainData);
                        copy.hideFlags = HideFlags.DontSave;
                        copy.terrainLayers = terrain.terrainData.terrainLayers.Take(4).ToArray();
                        terrainRestores.Add((terrain, terrain.terrainData, copy));
                        terrain.terrainData = copy;
                    }
                    break;
                default:
                    if (variant == "floor-swap")
                    {
                        // URP原本のTerrainと恒等のTerrainの位置を入れ替える。見え方が位置で決まるか、Shaderで決まるかを分ける。
                        Terrain[] all = scene.GetRootGameObjects()
                            .SelectMany(root => root.GetComponentsInChildren<Terrain>(false)).ToArray();
                        swapA = all.First(t => t.name.StartsWith("Source Terrain", StringComparison.Ordinal)).transform;
                        swapB = all.First(t => t.name.StartsWith("Identity Terrain", StringComparison.Ordinal)).transform;
                        swapPositionA = swapA.position;
                        swapPositionB = swapB.position;
                        swapA.position = swapPositionB;
                        swapB.position = swapPositionA;
                        s_Width = 1065;
                        s_Height = 720;
                        break;
                    }
                    if (variant.StartsWith("floor-diag:", StringComparison.Ordinal))
                    {
                        // 例: floor-diag:262141。Shaderの診断Mask（RenderingRegressionFeature）を一時的に指定する。
                        int mask = int.Parse(variant.Substring("floor-diag:".Length));
                        Shader.SetGlobalInteger("_OmniRadialDiagnosticEnabled", 1);
                        Shader.SetGlobalInteger("_OmniRadialDiagnosticMask", mask);
                        s_Width = 1065;
                        s_Height = 720;
                        break;
                    }
                    if (variant.StartsWith("floor-offset:", StringComparison.Ordinal))
                    {
                        // 例: floor-offset:-5。床（Plane）を上下にずらして、Terrainとの深度の関係で結果が変わるかを見る。
                        movedFloor = labelsAndFloor.First(item => item.name == "Plane").transform;
                        originalFloorPosition = movedFloor.position;
                        float dy = float.Parse(variant.Substring("floor-offset:".Length),
                            System.Globalization.CultureInfo.InvariantCulture);
                        movedFloor.position = originalFloorPosition + new Vector3(0f, dy, 0f);
                        s_Width = 1065;
                        s_Height = 720;
                        break;
                    }
                    if (variant.StartsWith("floor-size:", StringComparison.Ordinal))
                    {
                        // 例: floor-size:1065x720。撮影の大きさ（縦横比）で結果が変わるかを見る。
                        string[] size = variant.Substring("floor-size:".Length).Split('x');
                        s_Width = int.Parse(size[0]);
                        s_Height = int.Parse(size[1]);
                        break;
                    }
                    throw new ArgumentException("Unknown module diagnostic variant: " + variant);
            }

            RadialGlobalRenderSystem.MarkDirty();
            RadialGlobalRenderSystem.ApplyForCamera(camera);
            DescribeTerrains(scene, report, variant == "source-shader", swappedMaterials);
            RadialGlobalRenderSystem.ApplyForCamera(camera);
            Measure(camera, report);
            if (keepFloor)
            {
                MeasureTerrainContribution(scene, camera, report);
            }
        }
        finally
        {
            if (swapA != null && swapB != null)
            {
                swapA.position = swapPositionA;
                swapB.position = swapPositionB;
            }
            Shader.SetGlobalInteger("_OmniRadialDiagnosticEnabled", previousDiagnosticEnabled);
            Shader.SetGlobalInteger("_OmniRadialDiagnosticMask", previousDiagnosticMask);
            if (movedFloor != null)
            {
                movedFloor.position = originalFloorPosition;
            }
            s_Width = Width;
            s_Height = Height;
            s_Format = RenderTextureFormat.ARGB32;
            if (primingRenderer != null)
            {
                primingRenderer.depthPrimingMode = originalPriming;
            }
            foreach ((Renderer renderer, Material material) in swappedMaterials)
            {
                if (renderer != null)
                {
                    renderer.sharedMaterial = material;
                }
            }
            foreach ((Terrain terrain, TerrainData data, TerrainData copy) in terrainRestores)
            {
                if (terrain != null)
                {
                    terrain.terrainData = data;
                }
                RadialTerrainPatchRegistry.Release(terrain);
                Object.DestroyImmediate(copy);
            }
            debug.materialSettings.materialDebugMode = materialMode;
            for (int index = 0; index < lights.Length; index++)
            {
                lights[index].shadows = shadows[index];
            }
            if (radial != null)
            {
                radial.enabled = radialEnabled;
            }
            for (int index = 0; index < labelsAndFloor.Length; index++)
            {
                labelsAndFloor[index].SetActive(activeStates[index]);
            }
            camera.backgroundColor = background;
            ShaderUtil.allowAsyncCompilation = asyncCompilation;
        }

        return report.ToString();
    }

    /// <summary>カメラが使うURP Rendererの資産です。カメラ指定が無ければ資産の既定を使います。</summary>
    private static UniversalRendererData FindCameraRendererData(Camera camera)
    {
        var asset = UnityEngine.Rendering.GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset;
        if (asset == null)
        {
            throw new InvalidOperationException("The active render pipeline is not URP.");
        }

        int index = -1;
        UniversalAdditionalCameraData additional = camera.GetComponent<UniversalAdditionalCameraData>();
        if (additional != null)
        {
            SerializedProperty property = new SerializedObject(additional).FindProperty("m_RendererIndex");
            index = property != null ? property.intValue : -1;
        }

        ReadOnlySpan<ScriptableRendererData> list = asset.rendererDataList;
        if (index < 0 || index >= list.Length)
        {
            SerializedProperty defaultIndex = new SerializedObject(asset).FindProperty("m_DefaultRendererIndex");
            index = defaultIndex != null ? defaultIndex.intValue : 0;
        }

        if (index < 0 || index >= list.Length || !(list[index] is UniversalRendererData data))
        {
            throw new InvalidOperationException("The camera renderer is not a UniversalRendererData.");
        }

        return data;
    }

    /// <summary>
    /// 全Terrainを有効にした撮影と無効にした撮影の差（Terrainが画面に寄与する画素）を、列ごとに数えます。
    /// 床を残した条件では、床がどの列にも写るので、非背景の画素数ではTerrainの有無が分かりません。
    /// </summary>
    private static void MeasureTerrainContribution(Scene scene, Camera camera, StringBuilder report)
    {
        UpdateColumnBoundaries(scene, camera);
        Terrain[] terrains = scene.GetRootGameObjects()
            .SelectMany(root => root.GetComponentsInChildren<Terrain>(false)).ToArray();
        // 描画の直前（Radialの処理のあと）に、Terrainごとの表示状態とMPBの値を記録する。
        var atBegin = new StringBuilder();
        void RecordBegin(UnityEngine.Rendering.ScriptableRenderContext context, Camera rendered)
        {
            if (rendered != camera)
            {
                return;
            }

            var block = new MaterialPropertyBlock();
            foreach (Terrain terrain in terrains)
            {
                terrain.GetSplatMaterialPropertyBlock(block);
                atBegin.Append(" | ").Append(terrain.name.Split(' ')[0])
                    .Append(" enabled=").Append(terrain.enabled)
                    .Append(" drawHeightmap=").Append(terrain.drawHeightmap)
                    .Append(" use=").Append(block.GetFloat("_RadialGlobal_UseRadialTransform").ToString("F1"))
                    .Append(" mode=").Append(block.GetFloat("_RadialGlobal_Mode").ToString("F1"))
                    .Append(" shader=").Append(terrain.materialTemplate != null ? terrain.materialTemplate.shader.name : "null")
                    .Append(" materialType=").Append(terrain.materialType)
                    .Append(" instanced=").Append(terrain.drawInstanced)
                    .Append(" bounds=").Append(terrain.terrainData != null ? terrain.terrainData.bounds.size.ToString("F1") : "none");
            }
        }
        UnityEngine.Rendering.RenderPipelineManager.beginCameraRendering += RecordBegin;
        Color32[] withTerrain;
        try
        {
            withTerrain = RenderPixels(camera);
        }
        finally
        {
            UnityEngine.Rendering.RenderPipelineManager.beginCameraRendering -= RecordBegin;
        }
        report.Append(" | atBeginCameraRendering:").Append(atBegin);
        Color32[] withoutTerrain;
        try
        {
            foreach (Terrain terrain in terrains)
            {
                terrain.enabled = false;
            }
            RadialGlobalRenderSystem.MarkDirty();
            RadialGlobalRenderSystem.ApplyForCamera(camera);
            withoutTerrain = RenderPixels(camera);
        }
        finally
        {
            foreach (Terrain terrain in terrains)
            {
                terrain.enabled = true;
            }
            RadialGlobalRenderSystem.MarkDirty();
            RadialGlobalRenderSystem.ApplyForCamera(camera);
        }

        int[] contribution = new int[ColumnNames.Length];
        int[] surface = new int[ColumnNames.Length];
        int[] exactBackground = new int[ColumnNames.Length];
        Color32 background = s_Background;
        for (int index = 0; index < withTerrain.Length; index++)
        {
            Color32 a = withTerrain[index];
            Color32 b = withoutTerrain[index];
            int side = ColumnOf(index % s_Width);
            int distance = Math.Abs(a.r - b.r) + Math.Abs(a.g - b.g) + Math.Abs(a.b - b.b);
            if (distance > 15)
            {
                contribution[side]++;
            }
            // 影は床を暗くするだけなので、Terrainを外した撮影より明るくなった画素だけをTerrainの面とみなす。
            if (Luma(a) - Luma(b) > 20)
            {
                surface[side]++;
            }
            if (a.r == background.r && a.g == background.g && a.b == background.b)
            {
                exactBackground[side]++;
            }
        }

        for (int side = 0; side < ColumnNames.Length; side++)
        {
            report.Append(" | ").Append(ColumnNames[side])
                .Append(" terrainSurfacePixels=").Append(surface[side])
                .Append(" terrainOrShadowPixels=").Append(contribution[side])
                .Append(" exactBackgroundPixels=").Append(exactBackground[side]);
        }

        // 目で確かめる用: 床ありの撮影と、Terrainの寄与（差のある画素）を白にした画像。
        Directory.CreateDirectory(OutputDirectory);
        string stem = OutputDirectory + "/floor-" + s_Width + "x" + s_Height;
        WritePng(withTerrain, stem + "-full.png");
        var mask = new Color32[withTerrain.Length];
        for (int index = 0; index < mask.Length; index++)
        {
            Color32 a = withTerrain[index];
            Color32 b = withoutTerrain[index];
            bool differs = Math.Abs(a.r - b.r) + Math.Abs(a.g - b.g) + Math.Abs(a.b - b.b) > 15;
            mask[index] = differs ? new Color32(255, 255, 255, 255) : new Color32(0, 0, 0, 255);
        }
        WritePng(mask, stem + "-terrain.png");
        report.Append(" | images=").Append(stem).Append("-{full,terrain}.png");
    }

    private const string OutputDirectory = "TestResults/ModuleDiagnostics";

    private static void WritePng(Color32[] pixels, string path)
    {
        var texture = new Texture2D(s_Width, s_Height, TextureFormat.RGBA32, false, false);
        try
        {
            // RenderPixels は上を0にして返すので、PNG（下から上）へ合わせて上下を戻す。
            var flipped = new Color32[pixels.Length];
            for (int y = 0; y < s_Height; y++)
            {
                Array.Copy(pixels, (s_Height - 1 - y) * s_Width, flipped, y * s_Width, s_Width);
            }
            texture.SetPixels32(flipped);
            texture.Apply(false, false);
            File.WriteAllBytes(path, texture.EncodeToPNG());
        }
        finally
        {
            Object.DestroyImmediate(texture);
        }
    }

    private static void DescribeTerrains(
        Scene scene, StringBuilder report, bool useSourceShader, List<(Renderer, Material)> swapped)
    {
        var patches = new List<MeshRenderer>();
        var block = new MaterialPropertyBlock();
        foreach (Terrain terrain in scene.GetRootGameObjects().SelectMany(root => root.GetComponentsInChildren<Terrain>(true)))
        {
            report.Append(" | terrain=").Append(terrain.name)
                .Append(" material=").Append(terrain.materialTemplate != null ? terrain.materialTemplate.shader.name : "null")
                .Append(" drawHeightmap=").Append(terrain.drawHeightmap);
            if (RadialTerrainPatchRegistry.TryGetDiagnostics(terrain, out RadialTerrainPatchDiagnostics diagnostics))
            {
                report.Append(" state=").Append(diagnostics.State)
                    .Append(" patches=").Append(diagnostics.PatchCount)
                    .Append(" suppressed=").Append(diagnostics.NativeHeightmapSuppressed)
                    .Append(" fault=").Append(diagnostics.FaultReason ?? "none");
            }
            else
            {
                report.Append(" state=unregistered");
            }

            patches.Clear();
            if (!RadialTerrainPatchRegistry.TryGetPatchRenderers(terrain, patches) || patches.Count == 0)
            {
                continue;
            }

            MeshRenderer first = patches[0];
            first.GetPropertyBlock(block);
            report.Append(" patchMaterial=").Append(first.sharedMaterial != null ? first.sharedMaterial.shader.name : "null")
                .Append(" patchEnabled=").Append(first.enabled)
                .Append(" keywords=[").Append(first.sharedMaterial != null
                    ? string.Join(",", first.sharedMaterial.shaderKeywords)
                    : string.Empty).Append("]");
            foreach (string property in new[] { "_Control", "_Splat0", "_Splat1", "_Splat2", "_Splat3", "_TerrainHeightmapTexture", "_TerrainNormalmapTexture" })
            {
                Texture texture = block.GetTexture(property);
                report.Append(' ').Append(property).Append('=').Append(texture != null ? texture.name : "null");
            }
            report.Append(" _RadialGlobal_UseRadialTransform=")
                .Append(block.GetFloat("_RadialGlobal_UseRadialTransform").ToString("F1"));

            if (useSourceShader && terrain.materialTemplate != null &&
                terrain.materialTemplate.shader.name.StartsWith("Omni/", StringComparison.Ordinal))
            {
                Shader source = Shader.Find("Universal Render Pipeline/Terrain/Lit");
                var material = new Material(terrain.materialTemplate) { shader = source, hideFlags = HideFlags.DontSave };
                foreach (MeshRenderer patch in patches)
                {
                    swapped.Add((patch, patch.sharedMaterial));
                    patch.sharedMaterial = material;
                }
                report.Append(" swapped=").Append(patches.Count);
            }
        }
    }

    private static void Measure(Camera camera, StringBuilder report)
    {
        UpdateColumnBoundaries(camera.gameObject.scene, camera);
        var target = new RenderTexture(s_Width, s_Height, 24, s_Format);
        var texture = new Texture2D(s_Width, s_Height, TextureFormat.RGBA32, false, false);
        RenderTexture previousTarget = camera.targetTexture;
        RenderTexture previousActive = RenderTexture.active;
        try
        {
            camera.targetTexture = target;
            camera.Render();
            RenderTexture.active = target;
            texture.ReadPixels(new Rect(0, 0, s_Width, s_Height), 0, 0, false);
            texture.Apply(false, false);
            Color32[] pixels = texture.GetPixels32();
            Color32 background = s_Background;
            double[] luma = new double[ColumnNames.Length];
            int[] count = new int[ColumnNames.Length];
            double[] rgb = new double[ColumnNames.Length * 3];
            for (int index = 0; index < pixels.Length; index++)
            {
                Color32 pixel = pixels[index];
                int distance = Math.Abs(pixel.r - background.r) + Math.Abs(pixel.g - background.g) +
                    Math.Abs(pixel.b - background.b);
                if (distance <= 15)
                {
                    continue;
                }
                int side = ColumnOf(index % s_Width);
                count[side]++;
                luma[side] += (0.2126 * pixel.r + 0.7152 * pixel.g + 0.0722 * pixel.b) / 255.0;
                rgb[side * 3] += pixel.r / 255.0;
                rgb[side * 3 + 1] += pixel.g / 255.0;
                rgb[side * 3 + 2] += pixel.b / 255.0;
            }
            for (int side = 0; side < ColumnNames.Length; side++)
            {
                double n = Math.Max(1, count[side]);
                report.Append(" | ").Append(ColumnNames[side])
                    .Append(" pixels=").Append(count[side])
                    .Append(" luma=").Append((luma[side] / n).ToString("F3"))
                    .Append(" rgb=(").Append((rgb[side * 3] / n).ToString("F2")).Append(',')
                    .Append((rgb[side * 3 + 1] / n).ToString("F2")).Append(',')
                    .Append((rgb[side * 3 + 2] / n).ToString("F2")).Append(')');
            }
        }
        finally
        {
            camera.targetTexture = previousTarget;
            RenderTexture.active = previousActive;
            Object.DestroyImmediate(texture);
            Object.DestroyImmediate(target);
        }
    }

    /// <summary>
    /// Play中に、指定した物を無効にしてから一定フレームのUnityアサーション（IsFinite(distance…)）を数えます。
    /// target: none / radial-off / GameObject名（部分一致、Scene内の全階層）。各Rendererのboundsも報告します。
    /// </summary>
    internal static IEnumerator CountAssertions(string target, Action<string> complete)
    {
        if (!EditorApplication.isPlaying)
        {
            throw new InvalidOperationException("diagnose-assertions requires Play Mode.");
        }

        Scene scene = SceneManager.GetActiveScene();
        var disabled = new List<GameObject>();
        RadialCamera radial = Object.FindAnyObjectByType<RadialCamera>();
        bool radialEnabled = radial != null && radial.enabled;
        int count = 0;
        var samples = new List<string>();
        var report = new StringBuilder();
        report.Append("target=").Append(target).Append(", scene=").Append(scene.name);
        try
        {
            if (target == "radial-off")
            {
                if (radial != null)
                {
                    radial.enabled = false;
                }
            }
            else if (target != "none")
            {
                foreach (Transform item in scene.GetRootGameObjects().SelectMany(root => root.GetComponentsInChildren<Transform>(false)))
                {
                    if (item.name.IndexOf(target, StringComparison.Ordinal) >= 0 && item.gameObject.activeSelf)
                    {
                        disabled.Add(item.gameObject);
                    }
                }
                foreach (GameObject item in disabled)
                {
                    item.SetActive(false);
                }
                report.Append(" disabled=").Append(disabled.Count);
            }

            // 変更が反映されるまで数フレーム待ってから数え始めます。
            for (int wait = 0; wait < 10; wait++)
            {
                int frame = Time.frameCount;
                while (Time.frameCount == frame)
                {
                    yield return null;
                }
            }

            // ネイティブのアサーションはApplication.logMessageReceivedへ届かないため、Editorログの増分を数えます。
            string logPath = System.IO.Path.GetFullPath("Logs/Editor.log");
            long startLength = new System.IO.FileInfo(logPath).Length;
            int startFrame = Time.frameCount;
            while (Time.frameCount < startFrame + 120)
            {
                yield return null;
            }
            count = CountInLogTail(logPath, startLength, "IsFinite(distance");
            report.Append(" frames=").Append(Time.frameCount - startFrame).Append(" assertions=").Append(count);

            Camera camera = Camera.main;
            Vector3 eye = camera != null ? camera.transform.position : Vector3.zero;
            foreach (Renderer renderer in scene.GetRootGameObjects()
                .SelectMany(root => root.GetComponentsInChildren<Renderer>(false)))
            {
                Bounds bounds = renderer.bounds;
                float distance = Vector3.Distance(eye, bounds.center);
                report.Append(" | ").Append(renderer.name)
                    .Append(" center=").Append(bounds.center.ToString("G4"))
                    .Append(" extents=").Append(bounds.extents.ToString("G4"))
                    .Append(" distance=").Append(distance.ToString("G4"));
                if (renderer.GetComponent<TMPro.TextMeshPro>() != null)
                {
                    Transform t = renderer.transform;
                    Material material = renderer.sharedMaterial;
                    report.Append(" position=").Append(t.position.ToString("G6"))
                        .Append(" rotation=").Append(t.rotation.ToString("G6"))
                        .Append(" lossyScale=").Append(t.lossyScale.ToString("G6"))
                        .Append(" localBounds=").Append(renderer.localBounds.ToString("G6"))
                        .Append(" material=").Append(material != null ? material.name + "/" + material.shader.name : "null")
                        .Append(" queue=").Append(material != null ? material.renderQueue : -1)
                        .Append(" sortingFudge=").Append(renderer is MeshRenderer ? "mesh" : renderer.GetType().Name);
                    MeshFilter filter = renderer.GetComponent<MeshFilter>();
                    Mesh mesh = filter != null ? filter.sharedMesh : null;
                    if (mesh != null)
                    {
                        Vector3[] vertices = mesh.vertices;
                        int nonFinite = vertices.Count(v => !float.IsFinite(v.x) || !float.IsFinite(v.y) || !float.IsFinite(v.z));
                        report.Append(" meshVertices=").Append(vertices.Length).Append(" nonFinite=").Append(nonFinite)
                            .Append(" meshBounds=").Append(mesh.bounds.ToString("G6"));
                    }
                    var block = new MaterialPropertyBlock();
                    renderer.GetPropertyBlock(block);
                    report.Append(" mpbEmpty=").Append(block.isEmpty)
                        .Append(" forceRenderingOff=").Append(renderer.forceRenderingOff)
                        .Append(' ').Append(DescribeBrgResident(renderer));
                }
            }
        }
        finally
        {
            foreach (GameObject item in disabled)
            {
                if (item != null)
                {
                    item.SetActive(true);
                }
            }
            if (radial != null)
            {
                radial.enabled = radialEnabled;
            }
        }

        complete(report.ToString());
    }

    private static int CountInLogTail(string path, long offset, string token)
    {
        using var stream = new System.IO.FileStream(
            path, System.IO.FileMode.Open, System.IO.FileAccess.Read, System.IO.FileShare.ReadWrite | System.IO.FileShare.Delete);
        if (offset > stream.Length)
        {
            offset = 0;
        }
        stream.Seek(offset, System.IO.SeekOrigin.Begin);
        using var reader = new System.IO.StreamReader(stream);
        string text = reader.ReadToEnd();
        int count = 0;
        for (int index = text.IndexOf(token, StringComparison.Ordinal); index >= 0;
             index = text.IndexOf(token, index + token.Length, StringComparison.Ordinal))
        {
            count++;
        }
        return count;
    }

    /// <summary>Scene BRGの常駐データ（Center／Extents）をリフレクションで読みます。開発用の読み取りだけです。</summary>
    private static string DescribeBrgResident(Renderer renderer)
    {
        const System.Reflection.BindingFlags Flags =
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static |
            System.Reflection.BindingFlags.Instance;
        Type service = Type.GetType("Omni.BatchRendering.RadialSceneBatchRendererService, Omni.BatchRendering.Runtime");
        object backend = service?.GetField("s_Backend", Flags)?.GetValue(null);
        if (backend == null)
        {
            return "brg=<no backend>";
        }
        var renderers = backend.GetType().GetField("m_RendererByResident", Flags)?.GetValue(backend) as MeshRenderer[];
        object instances = backend.GetType().GetField("m_Instances", Flags)?.GetValue(backend);
        if (renderers == null || instances == null)
        {
            return "brg=<fields missing>";
        }
        int resident = Array.IndexOf(renderers, renderer as MeshRenderer);
        if (resident <= 0)
        {
            return "brg=<not resident>";
        }
        object item = instances.GetType().GetProperty("Item")?.GetValue(instances, new object[] { resident });
        object center = item?.GetType().GetField("Center")?.GetValue(item);
        object extents = item?.GetType().GetField("Extents")?.GetValue(item);
        return "brgResident=" + resident + " center=" + center + " extents=" + extents;
    }

    /// <summary>
    /// 床に落ちる影の位置を3列（URP／Radial恒等／Radial対数）で比べます。床と影あり、床と影なし（Lightの影を切る）、
    /// 床なし（灰色の背景）の3枚を撮り、影の領域（影を切ると明るくなる床の画素）と物体の領域（床なしで背景と
    /// 異なる画素）の重心を画面座標（左上が原点）で返します。Renderer側は触らないのでBRGでもLegacyでも同じに測れます。
    /// mode: radial（保存どおり）/ standard（RadialCamera無効）。末尾に「-swap」を付けると両端（URPとRadial対数）の物体の材質を入れ替え、
    /// 差が画面上の位置（遠近）に付くのか、材質（Shaderの影Pass）に付くのかを区別します。
    /// </summary>
    internal static string DiagnoseShadowOffset(string mode)
    {
        bool swap = mode.EndsWith("-swap", StringComparison.Ordinal);
        if (swap)
        {
            mode = mode.Substring(0, mode.Length - "-swap".Length);
        }
        Scene scene = SceneManager.GetActiveScene();
        Camera camera = scene.GetRootGameObjects()
            .SelectMany(root => root.GetComponentsInChildren<Camera>(true))
            .FirstOrDefault(item => item.GetComponent<OmniVerificationSceneControls>() != null);
        if (camera == null)
        {
            throw new InvalidOperationException("The active scene has no verification main camera: " + scene.path);
        }
        RadialCamera radial = camera.GetComponent<RadialCamera>();
        bool radialEnabled = radial != null && radial.enabled;
        Light[] lights = Object.FindObjectsByType<Light>(FindObjectsInactive.Exclude);
        LightShadows[] shadows = lights.Select(light => light.shadows).ToArray();
        GameObject[] labels = scene.GetRootGameObjects()
            .SelectMany(root => root.GetComponentsInChildren<TMPro.TextMeshPro>(true))
            .Select(item => item.gameObject).ToArray();
        bool[] labelStates = labels.Select(item => item.activeSelf).ToArray();
        GameObject[] floors = scene.GetRootGameObjects()
            .SelectMany(root => root.GetComponentsInChildren<Transform>(true))
            .Select(item => item.gameObject)
            .Where(item => item.name == "Plane")
            .ToArray();
        bool[] floorStates = floors.Select(item => item.activeSelf).ToArray();
        Color background = camera.backgroundColor;
        bool asyncCompilation = ShaderUtil.allowAsyncCompilation;
        Renderer[] pair = scene.GetRootGameObjects()
            .SelectMany(root => root.GetComponentsInChildren<Renderer>(true))
            .Where(item => item.name != "Plane" && item.GetComponent<TMPro.TextMeshPro>() == null)
            .OrderBy(item => item.transform.position.x)
            .ToArray();
        Material[][] pairMaterials = pair.Select(item => item.sharedMaterials).ToArray();
        var report = new StringBuilder("mode=" + mode + (swap ? "-swap" : "") + ", scene=" + scene.name + ", floors=" + floors.Length);
        try
        {
            ShaderUtil.allowAsyncCompilation = false;
            camera.backgroundColor = s_Background;
            foreach (GameObject label in labels)
            {
                label.SetActive(false);
            }
            if (mode == "standard" && radial != null)
            {
                radial.enabled = false;
            }
            if (swap)
            {
                if (pair.Length != ColumnNames.Length)
                {
                    throw new InvalidOperationException("材質の入れ替えには3列のRendererが必要です（現在" + pair.Length + "）。");
                }
                int last = pair.Length - 1;
                pair[0].sharedMaterials = pairMaterials[last];
                pair[last].sharedMaterials = pairMaterials[0];
                report.Append(", swapped=").Append(pair[0].name).Append("<->").Append(pair[last].name);
            }

            RadialGlobalRenderSystem.MarkDirty();
            RadialGlobalRenderSystem.ApplyForCamera(camera);
            Color32[] withShadow = RenderPixels(camera);
            foreach (Light light in lights)
            {
                light.shadows = LightShadows.None;
            }
            RadialGlobalRenderSystem.ApplyForCamera(camera);
            Color32[] withoutShadow = RenderPixels(camera);
            for (int index = 0; index < lights.Length; index++)
            {
                lights[index].shadows = shadows[index];
            }
            foreach (GameObject floor in floors)
            {
                floor.SetActive(false);
            }
            RadialGlobalRenderSystem.MarkDirty();
            RadialGlobalRenderSystem.ApplyForCamera(camera);
            Color32[] withoutFloor = RenderPixels(camera);

            UpdateColumnBoundaries(scene, camera);
            Color32 grey = s_Background;
            for (int side = 0; side < ColumnNames.Length; side++)
            {
                double shadowX = 0.0, shadowY = 0.0, objectX = 0.0, objectY = 0.0, objectLuma = 0.0;
                int shadowCount = 0, objectCount = 0;
                for (int index = 0; index < withShadow.Length; index++)
                {
                    int x = index % Width;
                    if (ColumnOf(x) != side)
                    {
                        continue;
                    }
                    int y = index / Width;
                    Color32 bare = withoutFloor[index];
                    bool isObject = Math.Abs(bare.r - grey.r) + Math.Abs(bare.g - grey.g) + Math.Abs(bare.b - grey.b) > 15;
                    if (isObject)
                    {
                        objectX += x;
                        objectY += y;
                        objectLuma += Luma(bare);
                        objectCount++;
                    }
                    else if (Luma(withoutShadow[index]) - Luma(withShadow[index]) > 8)
                    {
                        shadowX += x;
                        shadowY += y;
                        shadowCount++;
                    }
                }
                report.Append(" | ").Append(ColumnNames[side])
                    .Append(" object=").Append(objectCount).Append(" shadow=").Append(shadowCount);
                if (objectCount > 0)
                {
                    report.Append(" objectLuma=").Append((objectLuma / objectCount).ToString("F1"));
                }
                if (objectCount > 0 && shadowCount > 0)
                {
                    double ox = objectX / objectCount, oy = objectY / objectCount;
                    double sx = shadowX / shadowCount, sy = shadowY / shadowCount;
                    report.Append(" objectCenter=(").Append(ox.ToString("F1")).Append(',').Append(oy.ToString("F1")).Append(')')
                        .Append(" shadowCenter=(").Append(sx.ToString("F1")).Append(',').Append(sy.ToString("F1")).Append(')')
                        .Append(" offset=(").Append((sx - ox).ToString("F1")).Append(',').Append((sy - oy).ToString("F1")).Append(')');
                }
            }
        }
        finally
        {
            for (int index = 0; index < pair.Length; index++)
            {
                pair[index].sharedMaterials = pairMaterials[index];
            }
            for (int index = 0; index < lights.Length; index++)
            {
                if (lights[index] != null)
                {
                    lights[index].shadows = shadows[index];
                }
            }
            for (int index = 0; index < floors.Length; index++)
            {
                floors[index].SetActive(floorStates[index]);
            }
            for (int index = 0; index < labels.Length; index++)
            {
                labels[index].SetActive(labelStates[index]);
            }
            if (radial != null)
            {
                radial.enabled = radialEnabled;
            }
            camera.backgroundColor = background;
            ShaderUtil.allowAsyncCompilation = asyncCompilation;
            RadialGlobalRenderSystem.MarkDirty();
        }
        return report.ToString();
    }

    private static int Luma(Color32 pixel)
    {
        return (2126 * pixel.r + 7152 * pixel.g + 722 * pixel.b) / 10000;
    }

    private static Color32[] RenderPixels(Camera camera)
    {
        var target = new RenderTexture(s_Width, s_Height, 24, s_Format);
        var texture = new Texture2D(s_Width, s_Height, TextureFormat.RGBA32, false, false);
        RenderTexture previousTarget = camera.targetTexture;
        RenderTexture previousActive = RenderTexture.active;
        try
        {
            camera.targetTexture = target;
            camera.Render();
            RenderTexture.active = target;
            texture.ReadPixels(new Rect(0, 0, s_Width, s_Height), 0, 0, false);
            texture.Apply(false, false);
            Color32[] pixels = texture.GetPixels32();
            // ReadPixelsは下から上の順なので、画面座標（上が0）へ合わせて上下を反転します。
            var flipped = new Color32[pixels.Length];
            for (int y = 0; y < s_Height; y++)
            {
                Array.Copy(pixels, (s_Height - 1 - y) * s_Width, flipped, y * s_Width, s_Width);
            }
            return flipped;
        }
        finally
        {
            camera.targetTexture = previousTarget;
            RenderTexture.active = previousActive;
            Object.DestroyImmediate(texture);
            Object.DestroyImmediate(target);
        }
    }
}
