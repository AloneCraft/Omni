using System;
using System.Collections;
using System.Collections.Generic;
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
    private static readonly Color s_Background = new Color(0.5f, 0.5f, 0.5f, 1f);

    /// <summary>
    /// 開いているModule SceneのOmni側（画像右半分）を、指定した条件で撮って平均輝度と入力を報告します。
    /// variant: baseline / albedo（URP Rendering DebuggerでAlbedoだけ）/ no-shadow（主光源の影なし）/
    /// source-shader（Omni Terrainのpatchを元URPのShaderで描く）/ standard（RadialCamera無効）。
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
                s_ColumnBoundaries[0] = Width / 3;
                s_ColumnBoundaries[1] = Width * 2 / 3;
                return;
            }
            centers[column] = camera.WorldToViewportPoint(anchor.position).x;
        }
        s_ColumnBoundaries[0] = Mathf.RoundToInt((centers[0] + centers[1]) * 0.5f * Width);
        s_ColumnBoundaries[1] = Mathf.RoundToInt((centers[1] + centers[2]) * 0.5f * Width);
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

        RadialCamera radial = camera.GetComponent<RadialCamera>();
        Light[] lights = Object.FindObjectsByType<Light>(FindObjectsInactive.Exclude);
        GameObject[] labelsAndFloor = scene.GetRootGameObjects()
            .SelectMany(root => root.GetComponentsInChildren<Transform>(true))
            .Select(item => item.gameObject)
            .Where(item => item.name == "Plane" || item.GetComponent<TMPro.TextMeshPro>() != null)
            .ToArray();
        bool[] activeStates = labelsAndFloor.Select(item => item.activeSelf).ToArray();
        bool radialEnabled = radial != null && radial.enabled;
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
                item.SetActive(false);
            }

            switch (variant)
            {
                case "baseline":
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
                    throw new ArgumentException("Unknown module diagnostic variant: " + variant);
            }

            RadialGlobalRenderSystem.MarkDirty();
            RadialGlobalRenderSystem.ApplyForCamera(camera);
            DescribeTerrains(scene, report, variant == "source-shader", swappedMaterials);
            RadialGlobalRenderSystem.ApplyForCamera(camera);
            Measure(camera, report);
        }
        finally
        {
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
        var target = new RenderTexture(Width, Height, 24, RenderTextureFormat.ARGB32);
        var texture = new Texture2D(Width, Height, TextureFormat.RGBA32, false, false);
        RenderTexture previousTarget = camera.targetTexture;
        RenderTexture previousActive = RenderTexture.active;
        try
        {
            camera.targetTexture = target;
            camera.Render();
            RenderTexture.active = target;
            texture.ReadPixels(new Rect(0, 0, Width, Height), 0, 0, false);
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
                int side = ColumnOf(index % Width);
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
        var target = new RenderTexture(Width, Height, 24, RenderTextureFormat.ARGB32);
        var texture = new Texture2D(Width, Height, TextureFormat.RGBA32, false, false);
        RenderTexture previousTarget = camera.targetTexture;
        RenderTexture previousActive = RenderTexture.active;
        try
        {
            camera.targetTexture = target;
            camera.Render();
            RenderTexture.active = target;
            texture.ReadPixels(new Rect(0, 0, Width, Height), 0, 0, false);
            texture.Apply(false, false);
            Color32[] pixels = texture.GetPixels32();
            // ReadPixelsは下から上の順なので、画面座標（上が0）へ合わせて上下を反転します。
            var flipped = new Color32[pixels.Length];
            for (int y = 0; y < Height; y++)
            {
                Array.Copy(pixels, (Height - 1 - y) * Width, flipped, y * Width, Width);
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
