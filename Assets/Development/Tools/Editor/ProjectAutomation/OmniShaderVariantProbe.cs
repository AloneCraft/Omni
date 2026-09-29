using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Rendering;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using Omni.Verification.Editor;

/// <summary>
/// Player build で最終的に残る Shader variant のキーワード集合を記録する、開発専用の実測プローブです。
/// URP の stripper より後（OmniShaderBuildGuard の直前）で <see cref="ShaderCompilerData"/> を読むだけで、
/// variant は変更しません。対象を記録し終えた時点でビルドを打ち切るので、コンパイル段階（数十分）に入りません。
/// 「Compiling shader variants」の数を、キーワード群ごとの残数の積として説明するために使います。
/// </summary>
internal sealed class OmniShaderVariantProbe : IPreprocessShaders
{
    internal const string OutputDirectory = "TestResults/ShaderVariants";

    [Serializable]
    private sealed class Record
    {
        public string shader;
        public string assetPath;
        public string pass;
        public string stage;
        public int count;
        public string buildTarget;
        public string[] urpAssets;
        public string[] variants;
    }

    private static bool s_Active;
    private static HashSet<string> s_Pending;
    private static HashSet<string> s_Targets;
    private static string[] s_UrpAssets = Array.Empty<string>();
    private static string s_BuildTarget = string.Empty;

    /// <summary>対象をすべて記録して打ち切ったか。</summary>
    internal static bool Completed { get; private set; }

    // URP の stripper（10000 前後）より後、OmniShaderBuildGuard（int.MaxValue）の直前。
    public int callbackOrder => int.MaxValue - 1;

    /// <summary>
    /// 対象の組（<paramref name="preset"/>）の ForwardLit を記録して、回帰 Player のビルドを打ち切ります。
    /// <c>tmp</c>（既定）は TMP_SDF-URP Lit、<c>terrain</c> は URP の Terrain/Lit とその Radial fork。
    /// 未使用 Shader の除去は止めます（対象を残すため）。
    /// </summary>
    internal static string Run(string preset = "tmp")
    {
        string[] shaders;
        switch (preset)
        {
            case "tmp":
                shaders = new[] { "TextMeshPro/SRP/TMP_SDF-URP Lit" };
                break;
            case "terrain":
                shaders = new[]
                {
                    "Universal Render Pipeline/Terrain/Lit",
                    "Omni/Radial/com.unity.render-pipelines.universal/Shaders/Terrain/TerrainLit",
                };
                break;
            default:
                throw new ArgumentException("Unknown probe preset: " + preset);
        }

        // GBuffer は対象に入れない。Deferred の Renderer を URP 資産から外したので Pass 自体が出ず、待ち続けてしまう。
        var targets = new List<string>();
        foreach (string shader in shaders)
        {
            targets.Add(shader + "|ForwardLit|Vertex");
            targets.Add(shader + "|ForwardLit|Fragment");
        }

        s_Targets = new HashSet<string>(targets, StringComparer.Ordinal);
        s_Pending = new HashSet<string>(targets, StringComparer.Ordinal);
        s_BuildTarget = EditorUserBuildSettings.activeBuildTarget.ToString();
        s_UrpAssets = DescribeUrpAssets(EditorUserBuildSettings.activeBuildTarget);
        Completed = false;
        Directory.CreateDirectory(OutputDirectory);
        bool previousStrip = RenderingRegressionPlayerBuilder.StripUnusedShaders;
        RenderingRegressionPlayerBuilder.StripUnusedShaders = false;
        s_Active = true;
        try
        {
            RenderingRegressionPlayerBuilder.BuildWindowsD3D12();
        }
        catch (Exception exception) when (Completed)
        {
            // 記録後の意図した打ち切り。
            Debug.Log("[ShaderVariantProbe] build stopped after recording: " + exception.Message);
        }
        finally
        {
            s_Active = false;
            RenderingRegressionPlayerBuilder.StripUnusedShaders = previousStrip;
        }

        if (!Completed)
        {
            throw new InvalidOperationException(
                "Shader variant probe did not reach: " + string.Join(", ", s_Pending));
        }

        return "Shader variants recorded under " + OutputDirectory + " (URP assets: " +
            string.Join(", ", s_UrpAssets) + ").";
    }

    public void OnProcessShader(Shader shader, ShaderSnippetData snippet, IList<ShaderCompilerData> data)
    {
        if (!s_Active || shader == null || data == null || data.Count == 0)
        {
            return;
        }

        string key = shader.name + "|" + snippet.passName + "|" + snippet.shaderType;
        if (!s_Targets.Contains(key))
        {
            // 対象でない Shader はコンパイルしない（実測のためのビルドで、対象に届くまで数十分かかるのを避ける）。
            // URP の stripper より後なので、対象の生き残りには影響しない。記録後はビルドを打ち切る。
            data.Clear();
            return;
        }

        var variants = new string[data.Count];
        var names = new List<string>();
        for (int index = 0; index < data.Count; index++)
        {
            names.Clear();
            foreach (ShaderKeyword keyword in data[index].shaderKeywordSet.GetShaderKeywords())
            {
                names.Add(keyword.name);
            }

            names.Sort(StringComparer.Ordinal);
            variants[index] = string.Join(" ", names);
        }

        string assetPath = AssetDatabase.GetAssetPath(shader);
        var record = new Record
        {
            shader = shader.name,
            assetPath = assetPath,
            pass = snippet.passName,
            stage = snippet.shaderType.ToString(),
            count = data.Count,
            buildTarget = s_BuildTarget,
            urpAssets = s_UrpAssets,
            variants = variants,
        };
        string file = OutputDirectory + "/" + Sanitize(shader.name) + "__" +
            Sanitize(Path.GetFileNameWithoutExtension(assetPath)) + "__" + snippet.passName + "__" +
            snippet.shaderType + ".json";
        File.WriteAllText(file, JsonUtility.ToJson(record, true), new UTF8Encoding(false));
        Debug.Log("[ShaderVariantProbe] recorded " + data.Count + " variants: " + file);
        if (s_Pending.Remove(key) && s_Pending.Count == 0)
        {
            Completed = true;
            throw new BuildFailedException("Shader variant probe complete.");
        }
    }

    private static string[] DescribeUrpAssets(BuildTarget target)
    {
        NamedBuildTarget named = NamedBuildTarget.FromBuildTargetGroup(BuildPipeline.GetBuildTargetGroup(target));
        QualitySettings.GetRenderPipelineAssetsForPlatform(
            named.TargetName, out HashSet<UniversalRenderPipelineAsset> assets, out bool _);
        var result = new List<string>();
        foreach (UniversalRenderPipelineAsset asset in assets)
        {
            if (asset != null)
            {
                result.Add(asset.name);
            }
        }

        return result.ToArray();
    }

    private static string Sanitize(string value)
    {
        var builder = new StringBuilder(value.Length);
        foreach (char character in value)
        {
            builder.Append(char.IsLetterOrDigit(character) || character == '-' ? character : '_');
        }

        return builder.ToString();
    }
}
