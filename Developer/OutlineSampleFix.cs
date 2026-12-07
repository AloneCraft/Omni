using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Omni.Developer;

internal static class OutlineSampleFix
{
    private const string Workspaces = @"D:\CodexTemp\OmniSampleAcceptance";
    private const string Source = "Assets/ThirdParty/PerObjectOutlineRenderGraph/BlurredBufferMultiObjectOutline/OutlineColorAndStencil.shader";
    private const string SourceId = "c4f17eb9239a68045a995537d1de7423";
    private static readonly JsonSerializerOptions ResultOptions = new() { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    internal static int Run(string requestedProject, TextWriter? receipt)
    {
        if (!OperatingSystem.IsWindows()) throw new InvalidOperationException("Windows の隔離サンプルで実行してください。");
        string project = RecordingValidation.ResolvePath(requestedProject);
        string root = RecordingValidation.ResolvePath(Workspaces);
        if (!IsChild(root, project)) throw new InvalidDataException("隔離実行用に複製したサンプルプロジェクトを指定してください。");
        string request = ResolveProjectPath(project, $"UserSettings/Omni/AiConversion/{SourceId}/request.json");
        string source = ResolveProjectPath(project, Source);
        string result = ResolveProjectPath(project, $"UserSettings/Omni/AiConversion/{SourceId}/result.json");
        byte[] requested = File.ReadAllBytes(request);
        var settings = JsonNode.Parse(Decode(requested))?.AsObject() ?? throw new InvalidDataException("AI 変換の依頼記録がありません。");
        if ((string?)settings["source"] != Source || settings["watchedPaths"] is not JsonArray watched || !watched.Any(item => (string?)item == Source))
            throw new InvalidDataException("この依頼記録では対象のアウトライン用シェーダーが編集対象に指定されていません。");
        JsonNode attempt = settings["attempt"] ?? throw new InvalidDataException("依頼記録の試行番号がありません。");

        byte[] original = File.ReadAllBytes(source);
        string text = Decode(original);
        string newline = text.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        text = ReplaceOnce(text, "Shader \"Hidden/Outline Color And Stencil\"", "Shader \"Omni Sample/Outline Color And Stencil\"");
        text = ReplaceOnce(text, "\"RenderPipeline\" = \"UniversalRenderPipeline\"", "\"RenderPipeline\" = \"UniversalPipeline\"");
        text = ReplaceOnce(text, "#pragma vertex vert", "#pragma target 4.5" + newline + "            #pragma vertex vert");
        byte[] replacement = Encoding.UTF8.GetBytes(text);
        byte[] confirmation = Encoding.UTF8.GetBytes(SerializeResult(attempt).ReplaceLineEndings(Environment.NewLine));
        Publish(request, requested, source, original, replacement, result, confirmation);
        string message = JsonSerializer.Serialize(new { source, attempt, result });
        Console.WriteLine(message);
        receipt?.WriteLine(message);
        return 0;
    }

    private static string SerializeResult(JsonNode attempt)
    {
        string[] reasons =
        [
            "Hidden/を外し、専用のOmni Sample名へ変更。",
            "元のHLSLPROGRAMを維持し、CGPROGRAMやSurface Shaderはない。",
            "URPの正規タグUniversalPipelineへ修正。",
            "元のCore.hlslの論理includeを維持。",
            "頂点は元のTransformObjectToHClipのまま。禁止される行列積や関数はない。",
            "変換用のUnity関数をdefine/undefしていない。",
            "唯一のPropertyである_BaseColorはUnityPerMaterial内にある。",
            "target 4.5を追加。入力structはPass内で、vertexは1引数の形。",
            "自作includeはなく、既存のPackages論理パスを維持。",
            "定色Unlitで照明関数を呼ばない。",
            "Pass順、LightMode未指定、Stencil、ZTest等の描画状態を変更していない。",
            "UsePass、Dependency、固定機能命令はない。",
            "GetVertexPositionInputsや物理positionWSの利用はない。",
            "keywordは追加していない。利用元は独自のDrawRendererで、URP Render Objectsではない。"
        ];
        var record = new
        {
            schema = "omni.ai-conversion-result/1", source = Source, attempt,
            route = "A", routeReason = "URPの単一の定色mesh/stencil Pass。名前とタグを正規化し、推奨のSM4.5を明示する。",
            action = "modified", modifiedFiles = new[] { Source },
            rules = reasons.Select((reason, index) => new { id = index + 1, result = index + 1 is 10 or 13 ? "N/A" : "PASS", reason }),
            humanDecisions = new[] { new { kind = "visual", location = "Multi-Object Outliner Renderer Feature",
                detail = "生成後の機械判定と、Project-wide適用後のStandard/Logarithmic描画比較が必要。" } },
            unverified = new[] { "生成Shaderの全Passコンパイルは取り込み後に製品の判定へ渡す。",
                "実描画、遠距離、BRG、Playerの同等性はこのソース修正だけでは判定しない。" },
            graph = new { mode = "", customFunctionFiles = Array.Empty<string>(), steps = Array.Empty<string>() },
            experimental = false
        };
        return JsonSerializer.Serialize(record, ResultOptions);
    }

    private static string ReplaceOnce(string text, string before, string after)
    {
        int first = text.IndexOf(before, StringComparison.Ordinal);
        if (first < 0 || text.IndexOf(before, first + before.Length, StringComparison.Ordinal) >= 0)
            throw new InvalidDataException($"想定したシェーダーの記述が1箇所に特定できません。{before}");
        return string.Concat(text.AsSpan(0, first), after, text.AsSpan(first + before.Length));
    }

    private static void Publish(string request, byte[] baseline, string source, byte[] original, byte[] replacement,
        string result, byte[] confirmation)
    {
        string pendingSource = source + "." + Guid.NewGuid().ToString("N") + ".tmp", pendingResult = result + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllBytes(pendingSource, replacement);
            File.WriteAllBytes(pendingResult, confirmation);
            if (!File.ReadAllBytes(request).AsSpan().SequenceEqual(baseline) || !File.ReadAllBytes(source).AsSpan().SequenceEqual(original))
                throw new InvalidDataException("AI 変換の依頼またはシェーダーが編集されたため、処理を停止しました。");
            File.Move(pendingSource, source, overwrite: true);
            try { File.Move(pendingResult, result, overwrite: true); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                if (File.ReadAllBytes(source).AsSpan().SequenceEqual(replacement))
                {
                    File.WriteAllBytes(pendingSource, original);
                    File.Move(pendingSource, source, overwrite: true);
                }
                throw;
            }
        }
        finally { File.Delete(pendingSource); File.Delete(pendingResult); }
    }

    private static string Decode(byte[] bytes) => new UTF8Encoding(false, throwOnInvalidBytes: true).GetString(bytes).TrimStart('\uFEFF');

    private static string ResolveProjectPath(string project, string relative)
    {
        string path = Path.GetFullPath(relative, project);
        if (!RecordingValidation.PathComparer.Equals(path, RecordingValidation.ResolvePath(path)))
            throw new InvalidDataException($"リンクを経由するファイルは編集できません。{path}");
        return path;
    }

    private static bool IsChild(string root, string path)
    {
        string relative = Path.GetRelativePath(root, path);
        return relative is not ("." or "..") && !Path.IsPathRooted(relative) &&
            !relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal);
    }
}
