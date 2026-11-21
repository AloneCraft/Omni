using System;
using System.Collections.Generic;
using System.Text;
using Omni.Localization;
using Omni.Editor.Manager.Radial;

namespace Omni.Editor.Manager.Hlsl
{
    /// <summary>
    /// 指定した論理パスの HLSL ファイルを、自身が持つ相対 <c>#include</c> を絶対パスへ
    /// 書き換えた上でテキストとして返します（Phase 3: サイドカー生成・恒等書き換え）。
    /// <para>
    /// マクロ乗っ取り（<c>RadialVertexInject.hlsl</c>）は関数名の差し替えしかできず、
    /// <c>struct Varyings</c> へのフィールド追加や、同名呼び出しの1箇所だけを狙った
    /// 書き換えには原理的に届きません。そのコードが読み取り専用のパッケージファイル
    /// （例: <c>Packages/.../Shaders/LitForwardPass.hlsl</c>）の中にある場合、
    /// このファイルをプロジェクトへ複製してから書き換える以外に方法がありません。
    /// </para>
    /// <para>
    /// 通常の <see cref="Materialize"/> は相対includeの絶対化だけを行います。
    /// 対応するForward系passは <see cref="MaterializeRadialLighting"/> を通すことで、
    /// MappedラスタとPhysicalライティングを分離する厳格なrewriteを適用します。
    /// アンカーが一致しない場合は部分的な生成物を返さず失敗します。
    /// </para>
    /// <para>
    /// <c>OmniShaderPatcher</c> と同じ設計方針で、<b>ファイルI/Oを一切行いません</b>
    /// （<see cref="IShaderFileSystem"/> 越しに読み、テキストを返すだけ）。実際にディスクへ
    /// 書き出す・生成シェーダー側の include を差し替える判断は呼び出し元
    /// （<c>OmniShaderGenerator</c>）の責務です。
    /// </para>
    /// </summary>
    internal static class HlslSidecarMaterializer
    {
        internal sealed class MaterializeResult
        {
            internal string Text;
            internal bool Failed;
            internal string FailureReason;
        }

        private static readonly string[] EmptyHookSymbols = Array.Empty<string>();

        /// <summary>
        /// <paramref name="logicalPath"/> を読み込み、相対 include を絶対パスへ書き換えた
        /// テキストを返します。
        /// </summary>
        internal static MaterializeResult Materialize(string logicalPath, IShaderFileSystem fs)
        {
            return Materialize(logicalPath, fs, RadialPipelineProfile.Universal);
        }

        internal static MaterializeResult Materialize(
            string logicalPath,
            IShaderFileSystem fs,
            RadialPipelineProfile profile)
        {
            string source = fs.ReadAllText(logicalPath);
            if (source == null)
            {
                return new MaterializeResult
                {
                    Failed = true,
                    FailureReason = OmniL10n.Tr("Could not read: {0}", logicalPath),
                };
            }

            string sourceDir = HlslIncludeResolver.DirectoryOf(logicalPath);
            // guardMacro/hookSymbols は include 抽出にしか使わないので渡す必要が無い。
            HlslScanResult scan = HlslDirectiveScanner.Scan(source, 0, source.Length, null, EmptyHookSymbols);

            var edits = new List<(int Start, int End, string Text)>();
            foreach (HlslInclude inc in scan.Includes)
            {
                IncludeKind kind = HlslIncludeResolver.Resolve(inc.RawPath, sourceDir, fs, out string resolved);
                string replacement = kind == IncludeKind.Relative ? resolved : null;
                string logical = kind == IncludeKind.Relative
                    ? resolved
                    : (inc.RawPath ?? string.Empty).Replace('\\', '/');
                if (profile.PassFileForks.TryGetValue(
                        logical, out string sidecar))
                {
                    replacement = sidecar;
                }

                if (replacement == null ||
                    string.Equals(replacement, inc.RawPath, StringComparison.Ordinal))
                    continue;

                int q = source.IndexOf('"', inc.LineStart);
                if (q < 0 || q >= inc.LineEnd) continue;
                int q2 = source.IndexOf('"', q + 1);
                if (q2 < 0 || q2 >= inc.LineEnd) continue;

                edits.Add((q + 1, q2, replacement));
            }

            return new MaterializeResult { Text = ApplyEdits(source, edits) };
        }

        /// <summary>
        /// 相対includeの絶対化に加え、対応する標準mesh、Particle、SpeedTree、Terrainへ
        /// MappedラスタとPhysicalライティング空間を分離する構造rewriteを適用します。対象外は
        /// 通常のMaterializeと同じ内容を返します。
        /// </summary>
        internal static MaterializeResult MaterializeRadialLighting(
            string logicalPath, IShaderFileSystem fs)
        {
            return MaterializeRadialLighting(
                logicalPath, fs, RadialPipelineProfile.Universal);
        }

        internal static MaterializeResult MaterializeRadialLighting(
            string logicalPath,
            IShaderFileSystem fs,
            RadialPipelineProfile profile)
        {
            MaterializeResult materialized = Materialize(logicalPath, fs, profile);
            if (materialized.Failed)
                return materialized;

            string normalized = (logicalPath ?? string.Empty).Replace('\\', '/');
            HlslRewriteRules.RuleResult lighting;
            if (string.Equals(
                    normalized,
                    "Packages/com.unity.render-pipelines.universal/Shaders/LitForwardPass.hlsl",
                    System.StringComparison.OrdinalIgnoreCase))
            {
                lighting = HlslRewriteRules.ApplyAllRadialLightingSpaceRules(
                    materialized.Text);
            }
            else
            {
                lighting = HlslForwardFamilyRewrite.Apply(normalized, materialized.Text);
            }
            if (lighting.Failed)
            {
                return new MaterializeResult
                {
                    Failed = true,
                    FailureReason = OmniL10n.Tr(
                        "Could not apply the physical lighting space contract to {0}: {1}",
                        logicalPath, lighting.FailureReason),
                };
            }

            HlslRewriteRules.RuleResult particle =
                HlslParticleFamilyRewrite.Apply(normalized, lighting.Text);
            if (particle.Failed)
            {
                return new MaterializeResult
                {
                    Failed = true,
                    FailureReason = OmniL10n.Tr(
                        "Could not apply the Particle Radial contract to {0}: {1}",
                        logicalPath, particle.FailureReason),
                };
            }

            HlslRewriteRules.RuleResult speedTree =
                HlslSpeedTreeFamilyRewrite.Apply(normalized, particle.Text);
            if (speedTree.Failed)
            {
                return new MaterializeResult
                {
                    Failed = true,
                    FailureReason = OmniL10n.Tr(
                        "Could not apply the SpeedTree Radial contract to {0}: {1}",
                        logicalPath, speedTree.FailureReason),
                };
            }

            HlslRewriteRules.RuleResult terrain =
                HlslTerrainFamilyRewrite.Apply(normalized, speedTree.Text);
            if (terrain.Failed)
            {
                return new MaterializeResult
                {
                    Failed = true,
                    FailureReason = OmniL10n.Tr(
                        "Could not apply the Terrain Radial contract to {0}: {1}",
                        logicalPath, terrain.FailureReason),
                };
            }

            MaterializeResult depth = HlslRadialDepthRewrite.Apply(terrain.Text, normalized);
            if (depth.Failed)
                return depth;

            MaterializeResult surface = HlslRadialSurfaceUvRewrite.Apply(depth.Text, normalized);
            if (surface.Failed)
                return surface;
            return HlslRadialSurfaceNormalRewrite.Apply(surface.Text, normalized);
        }

        /// <summary>
        /// URP SSAOのfullscreen depth reconstructionへcamera packet専用のRadial契約を
        /// 適用します。対象外のHLSLは通常のMaterialize結果を返します。
        /// </summary>
        internal static MaterializeResult MaterializeRadialSsao(
            string logicalPath,
            IShaderFileSystem fs)
        {
            MaterializeResult materialized = Materialize(
                logicalPath, fs, RadialPipelineProfile.Universal);
            if (materialized.Failed)
                return materialized;

            HlslRewriteRules.RuleResult rewritten =
                HlslSsaoFamilyRewrite.Apply(logicalPath, materialized.Text);
            if (rewritten.Failed)
            {
                return new MaterializeResult
                {
                    Failed = true,
                    FailureReason = OmniL10n.Tr(
                        "Could not apply the Radial SSAO reconstruction contract to {0}: {1}",
                        logicalPath, rewritten.FailureReason),
                };
            }

            string output = rewritten.Text;
            string include = HlslSsaoFamilyRewrite.CommonInclude;
            if (rewritten.MatchCount > 0 && HlslSsaoFamilyRewrite.UsesModernGtao(materialized.Text))
            {
                if (!output.Contains(include, StringComparison.Ordinal))
                {
                    return new MaterializeResult
                    {
                        Failed = true,
                        FailureReason = OmniL10n.Tr("Could not find the GTAO shared include in {0}", logicalPath),
                    };
                }
                MaterializeResult common = Materialize(HlslSsaoFamilyRewrite.CommonSourcePath, fs);
                if (common.Failed)
                    return common;
                HlslRewriteRules.RuleResult gtao = HlslSsaoFamilyRewrite.ApplyModernCommon(common.Text);
                if (gtao.Failed)
                    return new MaterializeResult { Failed = true, FailureReason = gtao.FailureReason };
                // このfragmentだけが物理空間の共通実装を使う。パッケージ原本は保持する。
                output = output.Replace(include, gtao.Text);
            }
            return new MaterializeResult { Text = output };
        }

        /// <summary>
        /// 生成先の論理パスを、元の論理パスから決定的に導出します。同じ入力からは常に
        /// 同じ出力パスになります（<c>Packages/</c> と <c>Assets/</c> の両方を、元の
        /// プレフィックスごと <c>Assets/Radial/Hlsl/</c> 配下へ鏡映するため、
        /// 異なる由来のファイル同士が衝突することもありません）。
        /// </summary>
        internal static string DestinationPathFor(string logicalPath) =>
            DestinationPathFor(
                logicalPath,
                Omni.Converter.OmniGeneratedAssetPaths.UserHlslRoot);

        internal static string DestinationPathFor(string logicalPath, string ownerRoot)
        {
            string normalized = (logicalPath ?? string.Empty).Replace((char)92, '/').TrimStart('/');
            return ownerRoot.TrimEnd('/') + "/" + normalized;
        }

        private static string ApplyEdits(string source, List<(int Start, int End, string Text)> edits)
        {
            if (edits.Count == 0) return source;

            edits.Sort((a, b) => b.Start.CompareTo(a.Start));

            var sb = new StringBuilder(source.Length + 256);
            sb.Append(source);
            foreach ((int start, int end, string text) in edits)
            {
                sb.Remove(start, end - start);
                sb.Insert(start, text);
            }
            return sb.ToString();
        }
    }
}
