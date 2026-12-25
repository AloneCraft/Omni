using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Omni.Localization;
using UnityEditor;
using UnityEditor.Rendering;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.VFX;

namespace Omni.Converter
{
    /// <summary>
    /// 取り込んだ写しが、対数で描ける形になったかを調べます。シェーダーの誤りが 0 でも粒子が消えることがあるので、
    /// 描画のパスの数と名前を元の VFX と比べ、対数の処理が全部のパスに入っていることも確かめます。
    /// </summary>
    internal static class OmniVfxCopyInspector
    {
        /// <summary>写しのブロックが読み込む HLSL の名前です。対数の処理が入ったパスには、必ずこの名前が出ます。</summary>
        private const string BlockInclude = "OmniVfxCopyBlock";

        /// <summary>シェーダー 1 つを調べた結果です。</summary>
        internal readonly struct PassRecord
        {
            public readonly string Name;
            public readonly bool HasBlock;

            public PassRecord(string name, bool hasBlock)
            {
                Name = name;
                HasBlock = hasBlock;
            }
        }

        // 検査に通った写しの印です（写しの GUID ごとに 1 行）。取り込みの結果と同じ Library に置くので、Library を消すと検査し直します。
        // ファイルの中身が同じでも、使っている Shader Graph が無い間に取り込まれると壊れた結果になります。取り込みの hash も一緒に見ます。
        private const string VerifiedPath = "Library/OmniVfxCopyVerified.txt";
        private static Dictionary<string, string> s_Verified;
        // 検査に落ちて取り込み直したものです。取り込みは次の検査を呼ぶので、同じ状態では 1 回だけにします。
        private static readonly HashSet<string> s_Retried = new HashSet<string>(StringComparer.Ordinal);

        /// <summary>今の中身と版の写しが、検査に通っているか。</summary>
        internal static bool IsVerified(OmniVfxCopyBuilder.Unit unit) =>
            LoadVerified().TryGetValue(OmniVfxCopyLedger.GetCopyGuid(unit.Stamp.SourceGuid), out string verified) &&
            verified == DescribeImport(unit);

        private static string DescribeImport(OmniVfxCopyBuilder.Unit unit) =>
            unit.Stamp + ";" + AssetDatabase.GetAssetDependencyHash(unit.CopyPath);

        private static Dictionary<string, string> LoadVerified()
        {
            if (s_Verified != null) return s_Verified;
            s_Verified = new Dictionary<string, string>(StringComparer.Ordinal);
            if (!File.Exists(VerifiedPath)) return s_Verified;
            foreach (string line in File.ReadAllLines(VerifiedPath))
            {
                int separator = line.IndexOf(' ');
                if (separator > 0) s_Verified[line.Substring(0, separator)] = line.Substring(separator + 1);
            }

            return s_Verified;
        }

        private static void MarkVerified(OmniVfxCopyBuilder.Unit unit)
        {
            LoadVerified()[OmniVfxCopyLedger.GetCopyGuid(unit.Stamp.SourceGuid)] = DescribeImport(unit);
            File.WriteAllLines(VerifiedPath, s_Verified.OrderBy(pair => pair.Key, StringComparer.Ordinal)
                .Select(pair => pair.Key + " " + pair.Value));
        }

        /// <summary>写し 1 つを検査し、通れば印を残します。</summary>
        /// <param name="everyPass">
        /// true なら全部のパスをコンパイルします。初めてのコンパイルは 1 パスに 1 秒ほどかかるので（VFX 1 個で 10 秒から 90 秒）、
        /// ふだんは、出力ごとに実際に描くパスだけを調べます。
        /// </param>
        internal static bool TryInspect(OmniVfxCopyBuilder.Unit unit, out string error, bool everyPass = false)
        {
            if (!TryInspectCore(unit, everyPass, out error)) return false;
            MarkVerified(unit);
            return true;
        }

        /// <summary>
        /// ファイルは正しいのに、取り込みの結果だけが壊れていることがあります（使っている Shader Graph が無い間に取り込まれたときなど）。
        /// 検査に落ちたら 1 回だけ取り込み直して、もう一度調べます。
        /// </summary>
        internal static bool TryInspectOrReimport(OmniVfxCopyBuilder.Unit unit, out string error)
        {
            if (TryInspect(unit, out error)) return true;
            if (!s_Retried.Add(DescribeImport(unit))) return false;
            RadialVfxBackend.ForceReimport(new[] { unit.CopyPath });
            if (TryInspect(unit, out error)) return true;
            s_Retried.Add(DescribeImport(unit));
            return false;
        }

        private static bool TryInspectCore(OmniVfxCopyBuilder.Unit unit, bool everyPass, out string error)
        {
            error = null;
            string expectedGuid = OmniVfxCopyLedger.GetCopyGuid(unit.Stamp.SourceGuid);
            if (!string.Equals(AssetDatabase.AssetPathToGUID(unit.CopyPath), expectedGuid, StringComparison.Ordinal))
                return Fail(unit, OmniL10n.Tr("It was not imported with its own GUID"), out error);

            UnityEngine.Object[] assets = AssetDatabase.LoadAllAssetsAtPath(unit.CopyPath);
            string shaderError = FirstError(assets);
            if (shaderError != null) return Fail(unit, shaderError, out error);
            if (!RadialVfxUsage.IsVfxPath(unit.CopyPath))
                return assets.Length > 0 || Fail(unit, OmniL10n.Tr("It could not be imported"), out error);
            if (!assets.OfType<VisualEffectAsset>().Any()) return Fail(unit, OmniL10n.Tr("It could not be imported"), out error);

            string problem = Compare(ReadPasses(AssetDatabase.LoadAllAssetsAtPath(unit.SourcePath)), ReadPasses(assets));
            if (problem != null) return Fail(unit, problem, out error);
            string compileError = CompilePasses(assets, everyPass);
            if (compileError != null) return Fail(unit, compileError, out error);

            var dependencies = new HashSet<string>(AssetDatabase.GetDependencies(unit.CopyPath, false), StringComparer.OrdinalIgnoreCase);
            foreach (string shader in unit.MeshShaders)
                if (!dependencies.Contains(shader)) return Fail(unit, OmniL10n.Tr("Output Single Mesh does not use the logarithmic shader: {0}", shader), out error);
            return true;
        }

        /// <summary>元と写しのパスを比べ、違いがあれば説明を返します（純関数）。順番の違いは数えません。</summary>
        internal static string Compare(IReadOnlyCollection<PassRecord> source, IReadOnlyCollection<PassRecord> copy)
        {
            string expected = Describe(source), actual = Describe(copy);
            if (!string.Equals(expected, actual, StringComparison.Ordinal))
                return OmniL10n.Tr("The render passes differ from the original. Original=[{0}], Copy=[{1}]", expected, actual);
            string missing = string.Join(", ", copy.Where(pass => !pass.HasBlock).Select(pass => pass.Name).Distinct());
            return missing.Length == 0 ? null : OmniL10n.Tr("Logarithmic processing is missing in these render passes: {0}", missing);
        }

        private static string Describe(IEnumerable<PassRecord> passes) =>
            string.Join(",", passes.Select(pass => pass.Name).OrderBy(name => name, StringComparer.Ordinal));

        internal static List<PassRecord> ReadPasses(IEnumerable<UnityEngine.Object> assets)
        {
            var result = new List<PassRecord>();
            foreach (Shader shader in assets.OfType<Shader>())
            {
                ShaderData data = ShaderUtil.GetShaderData(shader);
                foreach (ShaderData.Pass pass in EnumeratePasses(data))
                    result.Add(new PassRecord(pass.Name,
                        pass.SourceCode != null && pass.SourceCode.IndexOf(BlockInclude, StringComparison.Ordinal) >= 0));
            }

            return result;
        }

        /// <summary>
        /// シェーダー自身のパスです。Shader Graph の出力には、使えない環境のための代わりの SubShader（Fallback）が後ろに付くので、
        /// <see cref="ShaderData.SubshaderCount"/> ではなく、ファイルに書かれた SubShader だけを見ます。
        /// </summary>
        private static IEnumerable<ShaderData.Pass> EnumeratePasses(ShaderData data)
        {
            for (int subshader = 0; subshader < data.SerializedSubshaderCount; subshader++)
            {
                ShaderData.Subshader block = data.GetSerializedSubshader(subshader);
                for (int index = 0; index < block.PassCount; index++) yield return block.GetPass(index);
            }
        }

        /// <summary>
        /// パスを 1 通りずつ実際にコンパイルし、最初の誤りを返します。取り込みだけでは、描くまでコンパイルされないパスの誤りが見えません。
        /// </summary>
        private static string CompilePasses(IEnumerable<UnityEngine.Object> assets, bool everyPass)
        {
            // Omni が対応する描画の API は Direct3D 12 だけです。ほかの環境で開いているときは、取り込みの誤りだけを見ます。
            if (SystemInfo.graphicsDeviceType != GraphicsDeviceType.Direct3D12) return null;
            foreach (Shader shader in assets.OfType<Shader>())
            {
                List<ShaderData.Pass> passes = EnumeratePasses(ShaderUtil.GetShaderData(shader)).ToList();
                if (!everyPass && passes.Count > 1) passes = new List<ShaderData.Pass> { passes[FindDrawPass(shader, passes.Count)] };
                foreach (ShaderData.Pass pass in passes)
                {
                    foreach (ShaderType stage in new[] { ShaderType.Vertex, ShaderType.Fragment })
                    {
                        if (!pass.HasShaderStage(stage)) continue;
                        ShaderData.VariantCompileInfo info = pass.CompileVariant(
                            stage, Array.Empty<string>(), ShaderCompilerPlatform.D3D12, BuildTarget.StandaloneWindows64);
                        if (info.Success) continue;
                        ShaderMessage message = info.Messages.FirstOrDefault(item => item.severity == ShaderCompilerMessageSeverity.Error);
                        return shader.name + " / " + pass.Name + " (" + stage + "): " + message.message + " (" + message.file + ":" + message.line + ")";
                    }
                }
            }

            return null;
        }

        /// <summary>カメラの絵を描くパスの番号です。見つからなければ（デカールなど）最初のパスです。</summary>
        private static int FindDrawPass(Shader shader, int count)
        {
            for (int index = 0; index < count && index < shader.passCount; index++)
            {
                string lightMode = shader.FindPassTagValue(index, new ShaderTagId("LightMode")).name;
                if (lightMode == "UniversalForward" || lightMode == "UniversalForwardOnly") return index;
            }

            return 0;
        }

        private static string FirstError(IEnumerable<UnityEngine.Object> assets)
        {
            foreach (UnityEngine.Object asset in assets)
            {
                ShaderMessage[] messages = asset is Shader shader ? ShaderUtil.GetShaderMessages(shader)
                    : asset is ComputeShader compute ? ShaderUtil.GetComputeShaderMessages(compute) : null;
                if (messages == null) continue;
                foreach (ShaderMessage message in messages)
                    if (message.severity == ShaderCompilerMessageSeverity.Error)
                        return asset.name + ": " + message.message + " (" + message.file + ":" + message.line + ")";
            }

            return null;
        }

        private static bool Fail(OmniVfxCopyBuilder.Unit unit, string reason, out string error)
        {
            error = OmniL10n.Tr("The logarithmic copy {0} failed the check: {1}", unit.CopyPath, reason);
            return false;
        }
    }
}
