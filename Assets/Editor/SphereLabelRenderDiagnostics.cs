#if UNITY_EDITOR
using System.Collections.Generic;
using System.Text;
using TMPro;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// 球ラベル(SphereLabelBillboard + TextMeshPro)が描画されない原因を切り分けるための、
/// 実行時状態のダンプ専用の一時的な診断ツールです。原因が判明したら削除してください。
/// </summary>
/// <remarks>
/// シェーダーのコンパイルメッセージ・実効マテリアル・実効パス・メッシュ頂点データ
/// (特に uv0.w = SDFスケール)・MaterialPropertyBlock の中身・Renderer の可視性フラグを
/// 一度に出力します。「何も描画されない」ときはこれらのどこかが必ず壊れているため、
/// 推測せずに実データで特定するのが目的です。
/// </remarks>
public static class SphereLabelRenderDiagnostics
{
    private const string MenuPath = "Omni/Debug/球ラベルの描画状態をダンプ";
    private const string ShaderPath = "Assets/Omni/Runtime/Sharders/RadialTMPSDF.shader";
    private const string Missing = "<なし>";

    // スクリプトのコンパイル直後に一度だけ自動実行します。ユーザーがメニューを
    // 探して押す手間を省くためで、診断が済んだらこのクラスごと削除します。
    [InitializeOnLoadMethod]
    private static void AutoRunOnce()
    {
        EditorApplication.delayCall += Dump;
    }

    [MenuItem(MenuPath)]
    private static void Dump()
    {
        var report = new StringBuilder();
        report.AppendLine("=== [OmniDiag] 球ラベル描画状態ダンプ 開始 (rev4) ===");

        DumpTmpSettings(report);
        bool probeSucceeded = ProbeFreshTextMeshPro(report);
        DumpShader(report);
        DumpLabels(report);

        if (probeSucceeded)
        {
            RepairLabels(report);
            report.AppendLine("--- 修復後の再ダンプ ---");
            DumpLabels(report);
        }
        else
        {
            report.AppendLine("[修復] 新規TMPの初期化プローブが失敗したため、修復は行いません。");
        }

        report.AppendLine("=== [OmniDiag] 球ラベル描画状態ダンプ 終了 ===");
        Debug.Log(report.ToString());
    }

    /// <summary>
    /// 使い捨ての GameObject に TextMeshPro を新規追加し、Awake() が正常に通って
    /// MeshFilter とジオメトリが作られるかを検証します。既存ラベルが壊れているのが
    /// 「作成当時の環境不備の後遺症」なのか「今も再現する問題」なのかを切り分けます。
    /// </summary>
    private static bool ProbeFreshTextMeshPro(StringBuilder report)
    {
        var probe = new GameObject("__OmniDiagProbe");
        probe.hideFlags = HideFlags.HideAndDontSave;
        try
        {
            var text = probe.AddComponent<TextMeshPro>();
            text.text = "probe";
            //text.textWrappingMode = TextWrappingModes.NoWrap;
            bool hasMeshFilter = probe.GetComponent<MeshFilter>() != null;
            report.AppendLine($"[Probe] 新規TMP: MeshFilter={hasMeshFilter} fontSize={text.fontSize} font='{DescribeFont(text)}'");

            text.ForceMeshUpdate(true, true);
            int characterCount = 0;
            if (text.textInfo != null)
            {
                characterCount = text.textInfo.characterCount;
            }
            report.AppendLine($"[Probe] ForceMeshUpdate後: characterCount={characterCount} bounds={text.bounds}");

            bool ok = hasMeshFilter && characterCount > 0;
            report.AppendLine($"[Probe] 判定={ok}");
            return ok;
        }
        finally
        {
            Object.DestroyImmediate(probe);
        }
    }

    /// <summary>
    /// 既存の壊れた Label 子オブジェクトを削除し、生成器に作り直させます。
    /// </summary>
    /// <remarks>
    /// TextMeshPro の Awake() は TMP_Settings が無い環境では早期リターンして
    /// MeshFilter を作らないため、その環境下で作られたコンポーネントは以後どうやっても
    /// 初期化されません(OnEnable も ForceMeshUpdate も m_isAwake==false で弾かれる)。
    /// コンポーネントを作り直す以外に復旧手段が無いので、Label ごと削除して再生成します。
    /// </remarks>
    private static void RepairLabels(StringBuilder report)
    {
        SphereLabelBillboard[] billboards =
            Object.FindObjectsByType<SphereLabelBillboard>(FindObjectsInactive.Include, FindObjectsSortMode.None);
        report.AppendLine($"[修復] 既存Labelを{billboards.Length}件削除します。");
        for (int i = 0; i < billboards.Length; i++)
        {
            if (billboards[i] != null)
            {
                Object.DestroyImmediate(billboards[i].gameObject);
            }
        }

        CreateSphereBehaviour[] generators =
            Object.FindObjectsByType<CreateSphereBehaviour>(FindObjectsInactive.Include, FindObjectsSortMode.None);
        report.AppendLine($"[修復] 生成器{generators.Length}件を再生成します(enabledをOFF→ONしてOnEnableを発火)。");
        for (int i = 0; i < generators.Length; i++)
        {
            CreateSphereBehaviour generator = generators[i];
            if (generator == null || !generator.enabled)
            {
                continue;
            }

            generator.enabled = false;
            generator.enabled = true;
        }
    }

    /// <summary>
    /// TMP_Settings がロードできているかを確認します。ここが null だと
    /// TextMeshPro.Awake() が早期リターンし、MeshFilter もメッシュも作られないため、
    /// シェーダーが何であろうと文字は一切描画されません。
    /// </summary>
    private static void DumpTmpSettings(StringBuilder report)
    {
        // TMP 本体と同じ方法（名前にスペースを含む）でロードできるかを確認します。
        var byExpectedName = Resources.Load<TMP_Settings>("TMP Settings");
        report.AppendLine($"[TMPSettings] Resources.Load(\"TMP Settings\")={DescribeObjectName(byExpectedName)}");
        report.AppendLine($"[TMPSettings] TMP_Settings.instance={DescribeObjectName(TMP_Settings.instance)}");
        report.AppendLine($"[TMPSettings] defaultFontSize={TMP_Settings.defaultFontSize} defaultFontAsset={DescribeObjectName(TMP_Settings.defaultFontAsset)}");
    }

    private static void DumpShader(StringBuilder report)
    {
        var shader = AssetDatabase.LoadAssetAtPath<Shader>(ShaderPath);
        if (shader == null)
        {
            report.AppendLine($"[Shader] {ShaderPath} をロードできません。");
            return;
        }

        report.AppendLine($"[Shader] name={shader.name} isSupported={shader.isSupported} subshaderCount={shader.subshaderCount}");

        int messageCount = ShaderUtil.GetShaderMessageCount(shader);
        report.AppendLine($"[Shader] コンパイルメッセージ数={messageCount}");
        if (messageCount > 0)
        {
            ShaderMessage[] messages = ShaderUtil.GetShaderMessages(shader);
            for (int i = 0; i < messages.Length; i++)
            {
                ShaderMessage m = messages[i];
                report.AppendLine($"[Shader]   #{i} severity={m.severity} platform={m.platform} line={m.line}");
                report.AppendLine($"[Shader]      {m.message}");
            }
        }

        for (int i = 0; i < shader.subshaderCount; i++)
        {
            string renderPipeline = shader.FindSubshaderTagValue(i, new ShaderTagId("RenderPipeline")).name;
            string radial = shader.FindSubshaderTagValue(i, new ShaderTagId("ScaleSpaceRadial")).name;
            report.AppendLine($"[Shader] SubShader#{i} passCount={shader.GetPassCountInSubshader(i)} RenderPipeline='{renderPipeline}' ScaleSpaceRadial='{radial}'");
        }
    }

    private static void DumpLabels(StringBuilder report)
    {
        SphereLabelBillboard[] billboards =
            Object.FindObjectsByType<SphereLabelBillboard>(FindObjectsInactive.Include, FindObjectsSortMode.None);
        report.AppendLine($"[Label] SphereLabelBillboard の総数={billboards.Length}");

        // 全部出すとログが溢れるので先頭3件だけ詳細に見ます。
        int limit = Mathf.Min(3, billboards.Length);
        for (int i = 0; i < limit; i++)
        {
            DumpLabel(report, i, billboards[i]);
        }
    }

    private static void DumpLabel(StringBuilder report, int index, SphereLabelBillboard billboard)
    {
        Transform t = billboard.transform;
        report.AppendLine($"--- [Label #{index}] path={GetPath(t)} ---");
        report.AppendLine($"[{index}] activeInHierarchy={billboard.gameObject.activeInHierarchy} localPos={t.localPosition} worldPos={t.position} lossyScale={t.lossyScale}");

        Transform parent = t.parent;
        if (parent != null)
        {
            report.AppendLine($"[{index}] parent='{parent.name}' parentWorldPos={parent.position} parentLossyScale={parent.lossyScale}");
        }

        DumpTextComponent(report, index, billboard);
        DumpRenderer(report, index, billboard);
        DumpMesh(report, index, billboard);
    }

    private static void DumpTextComponent(StringBuilder report, int index, SphereLabelBillboard billboard)
    {
        var text = billboard.GetComponent<TextMeshPro>();
        if (text == null)
        {
            report.AppendLine($"[{index}] TextMeshPro コンポーネントがありません。");
            return;
        }

        report.AppendLine($"[{index}] TMP enabled={text.enabled} text='{DescribeText(text.text)}'");
        report.AppendLine($"[{index}] TMP fontSize={text.fontSize} autoSizing={text.enableAutoSizing} min={text.fontSizeMin} max={text.fontSizeMax}");
        report.AppendLine($"[{index}] TMP font='{DescribeFont(text)}' atlas='{DescribeAtlasName(text)}' atlasId={DescribeAtlasId(text)}");
        report.AppendLine($"[{index}] TMP fontSharedMaterial='{DescribeObjectName(text.fontSharedMaterial)}' rectSize={text.rectTransform.rect.size} bounds={text.bounds}");
        report.AppendLine($"[{index}] TMP characterCount={DescribeCharacterCount(text)}");
    }

    private static void DumpRenderer(StringBuilder report, int index, SphereLabelBillboard billboard)
    {
        var renderer = billboard.GetComponent<MeshRenderer>();
        if (renderer == null)
        {
            report.AppendLine($"[{index}] MeshRenderer がありません。");
            return;
        }

        report.AppendLine($"[{index}] Renderer enabled={renderer.enabled} forceRenderingOff={renderer.forceRenderingOff} isVisible={renderer.isVisible} shadowCasting={renderer.shadowCastingMode}");
        report.AppendLine($"[{index}] Renderer bounds={renderer.bounds}");

        Material material = renderer.sharedMaterial;
        if (material == null)
        {
            report.AppendLine($"[{index}] sharedMaterial が null です。");
            return;
        }

        report.AppendLine($"[{index}] Material name='{material.name}' shader='{DescribeShaderName(material)}' renderQueue={material.renderQueue} passCount={material.passCount}");
        for (int i = 0; i < material.passCount; i++)
        {
            string passName = material.GetPassName(i);
            report.AppendLine($"[{index}]   Pass#{i} name='{passName}' enabled={material.GetShaderPassEnabled(passName)}");
        }

        report.AppendLine($"[{index}] Material _MainTex='{DescribeTextureName(material, "_MainTex")}' id={DescribeTextureId(material, "_MainTex")}");
        report.AppendLine($"[{index}] Material floats: {DescribeFloats(material)}");
        report.AppendLine($"[{index}] Material _FaceColor={DescribeColor(material, "_FaceColor")} _RadialGlobal_CameraPos={DescribeVector(material, "_RadialGlobal_CameraPos")}");

        // MaterialPropertyBlock が届いているか。届いていないと _RadialGlobal_* が
        // マテリアル既定値(Mode=2/中心=原点)のまま使われ、遠方で画角外へ飛びます。
        var block = new MaterialPropertyBlock();
        renderer.GetPropertyBlock(block);
        report.AppendLine($"[{index}] PropertyBlock isEmpty={block.isEmpty} Mode={DescribeBlockFloat(block, "_RadialGlobal_Mode")} CameraPos={DescribeBlockVector(block, "_RadialGlobal_CameraPos")} Log2ViewScale={DescribeBlockFloat(block, "_RadialGlobal_Log2ViewScale")} UseObjectRelative={DescribeBlockFloat(block, "_RadialGlobal_UseObjectRelative")}");
    }

    private static void DumpMesh(StringBuilder report, int index, SphereLabelBillboard billboard)
    {
        var filter = billboard.GetComponent<MeshFilter>();
        if (filter == null)
        {
            report.AppendLine($"[{index}] MeshFilter がありません。");
            return;
        }

        Mesh mesh = filter.sharedMesh;
        if (mesh == null)
        {
            report.AppendLine($"[{index}] sharedMesh が null です。");
            return;
        }

        report.AppendLine($"[{index}] Mesh name='{mesh.name}' vertexCount={mesh.vertexCount} subMeshCount={mesh.subMeshCount} bounds={mesh.bounds}");
        if (mesh.vertexCount == 0)
        {
            report.AppendLine($"[{index}] メッシュに頂点がありません(TMPがジオメトリを生成していない)。");
            return;
        }

        // ★ 最重要: uv0 は Vector4 で、w が SDF スケール(負値=bold)。
        // ここが 0 だとスケールが失われてグリフが成立しません。
        var uv0 = new List<Vector4>();
        mesh.GetUVs(0, uv0);
        report.AppendLine($"[{index}] uv0 count={uv0.Count} (w成分がSDFスケール)");
        int uvLimit = Mathf.Min(4, uv0.Count);
        for (int i = 0; i < uvLimit; i++)
        {
            report.AppendLine($"[{index}]   uv0[{i}]={uv0[i]} ← w={uv0[i].w}");
        }

        var uv2 = new List<Vector2>();
        mesh.GetUVs(1, uv2);
        report.AppendLine($"[{index}] uv2 count={uv2.Count} 先頭={DescribeFirstVector2(uv2)}");

        Vector3[] vertices = mesh.vertices;
        int vertexLimit = Mathf.Min(4, vertices.Length);
        for (int i = 0; i < vertexLimit; i++)
        {
            report.AppendLine($"[{index}]   vertex[{i}] local={vertices[i]} world={billboard.transform.TransformPoint(vertices[i])}");
        }

        Color32[] colors = mesh.colors32;
        report.AppendLine($"[{index}] colors32 count={colors.Length} 先頭={DescribeFirstColor(colors)}");
        report.AppendLine($"[{index}] triangles count={mesh.triangles.Length}");
    }

    private static string DescribeFloats(Material material)
    {
        string[] names =
        {
            "_GradientScale", "_ScaleRatioA", "_ScaleX", "_ScaleY", "_WeightNormal", "_WeightBold",
            "_FaceDilate", "_OutlineWidth", "_OutlineSoftness", "_Sharpness", "_PerspectiveFilter",
            "_VertexOffsetX", "_VertexOffsetY", "_CullMode", "_ColorMask",
            "_RadialGlobal_Mode", "_RadialGlobal_RadialScale", "_RadialGlobal_LinearRadius",
            "_RadialGlobal_Log2ViewScale", "_RadialGlobal_UseObjectRelative",
        };

        var builder = new StringBuilder();
        for (int i = 0; i < names.Length; i++)
        {
            string name = names[i];
            builder.Append(name).Append('=');
            if (material.HasProperty(name))
            {
                builder.Append(material.GetFloat(name).ToString("R"));
            }
            else
            {
                builder.Append(Missing);
            }
            builder.Append(' ');
        }
        return builder.ToString();
    }

    private static string DescribeText(string value)
    {
        if (value == null)
        {
            return Missing;
        }
        return value.Replace("\n", "\\n");
    }

    private static string DescribeFont(TextMeshPro text)
    {
        if (text.font == null)
        {
            return Missing;
        }
        return text.font.name;
    }

    private static string DescribeAtlasName(TextMeshPro text)
    {
        if (text.font == null || text.font.atlasTexture == null)
        {
            return Missing;
        }
        return text.font.atlasTexture.name;
    }

    private static string DescribeAtlasId(TextMeshPro text)
    {
        if (text.font == null || text.font.atlasTexture == null)
        {
            return Missing;
        }
        return text.font.atlasTexture.GetEntityId().ToString();
    }

    private static string DescribeCharacterCount(TextMeshPro text)
    {
        if (text.textInfo == null)
        {
            return Missing;
        }
        return text.textInfo.characterCount.ToString();
    }

    private static string DescribeObjectName(Object value)
    {
        if (value == null)
        {
            return Missing;
        }
        return value.name;
    }

    private static string DescribeShaderName(Material material)
    {
        if (material.shader == null)
        {
            return Missing;
        }
        return material.shader.name;
    }

    private static string DescribeTextureName(Material material, string property)
    {
        if (!material.HasProperty(property))
        {
            return Missing;
        }
        Texture texture = material.GetTexture(property);
        if (texture == null)
        {
            return "<null>";
        }
        return texture.name;
    }

    private static string DescribeTextureId(Material material, string property)
    {
        if (!material.HasProperty(property))
        {
            return Missing;
        }
        Texture texture = material.GetTexture(property);
        if (texture == null)
        {
            return "0";
        }
        return texture.GetEntityId().ToString();
    }

    private static string DescribeColor(Material material, string property)
    {
        if (!material.HasProperty(property))
        {
            return Missing;
        }
        return material.GetColor(property).ToString();
    }

    private static string DescribeVector(Material material, string property)
    {
        if (!material.HasProperty(property))
        {
            return Missing;
        }
        return material.GetVector(property).ToString();
    }

    private static string DescribeBlockFloat(MaterialPropertyBlock block, string property)
    {
        if (!block.HasFloat(property))
        {
            return "<未設定>";
        }
        return block.GetFloat(property).ToString("R");
    }

    private static string DescribeBlockVector(MaterialPropertyBlock block, string property)
    {
        if (!block.HasVector(property))
        {
            return "<未設定>";
        }
        return block.GetVector(property).ToString();
    }

    private static string DescribeFirstVector2(List<Vector2> values)
    {
        if (values.Count == 0)
        {
            return Missing;
        }
        return values[0].ToString();
    }

    private static string DescribeFirstColor(Color32[] values)
    {
        if (values.Length == 0)
        {
            return Missing;
        }
        return values[0].ToString();
    }

    private static string GetPath(Transform t)
    {
        var builder = new StringBuilder(t.name);
        Transform current = t.parent;
        while (current != null)
        {
            builder.Insert(0, current.name + "/");
            current = current.parent;
        }
        return builder.ToString();
    }
}
#endif
