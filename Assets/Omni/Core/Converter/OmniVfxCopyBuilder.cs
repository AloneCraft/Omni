using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Omni.Localization;
using UnityEditor;
using UnityEngine;

namespace Omni.Converter
{
    /// <summary>
    /// 対数で描くための VFX の写しを作ります。<c>.vfx</c> を文字として読み、描画の出力ごとに、公開の Custom HLSL ブロック
    /// （<c>OmniVfxCopyBlock.hlsl</c>）を 1 つ足します。元の VFX は変えません。VFX Graph の非公開 API もリフレクションも使いません。
    /// <para>
    /// 写しは、必要なら次も写します。画面の奥行きを Eye で読む Shader Graph と副グラフ、別の <c>.vfx</c> を丸ごと入れる Subgraph。
    /// 静的な Mesh の出力（Output Single Mesh）にはブロックを置けないので、シェーダーの参照を対数版へ向けます。
    /// </para>
    /// <para>知らない形の出力やノードがあれば、写しを作らずに理由を返します（Fail Closed）。</para>
    /// </summary>
    internal static class OmniVfxCopyBuilder
    {
        /// <summary>写しの作り方の版です。出来上がる中身の作り方を変えたら上げます。</summary>
        internal const int Version = 1;

        // VFX Graph のスクリプトの GUID です（17.6 と 17.7 で同じ）。使う前に、その GUID が今もその型かを確かめます。
        private const string CustomHlslGuid = "833c3541f2af4b28b080abc2cd1a804d";
        private const string BoolSlotGuid = "b4c11ff25089a324daf359f4b0629b33";
        private const string BooleanType = "System.Boolean, mscorlib, Version=4.0.0.0, Culture=neutral, PublicKeyToken=b77a5c561934e089";
        private const string StaticMeshOutput = "VFXStaticMeshOutput";
        private const string StaticMeshData = "VFXDataMesh";
        private const string SubgraphContext = "VFXSubgraphContext";
        private const string DecalOutput = "VFXDecalURPOutput";

        /// <summary>ブロックを足す描画の出力です。絵を確かめた種類だけを書きます（VFX Graph の作成メニューにある種類は全部です）。</summary>
        private static readonly HashSet<string> s_BlockOutputs = new HashSet<string>(StringComparer.Ordinal)
        {
            "VFXBasicCubeOutput", "VFXComposedParticleOutput", "VFXComposedParticleStripOutput", "VFXLineOutput", "VFXLineStripOutput",
            "VFXMeshOutput", "VFXPlanarPrimitiveOutput", "VFXPointOutput", "VFXQuadStripOutput", "VFXURPLitMeshOutput",
            "VFXURPLitPlanarPrimitiveOutput", "VFXURPLitQuadStripOutput", DecalOutput,
        };

        /// <summary>何も描かないコンテキストです。</summary>
        private static readonly HashSet<string> s_NonRenderContexts = new HashSet<string>(StringComparer.Ordinal)
        {
            "VFXBasicEvent", "VFXBasicSpawner", "VFXBasicInitialize", "VFXBasicUpdate", "VFXBasicGPUEvent", "VFXOutputEvent",
        };

        private static readonly Regex s_Document = new Regex("(?m)(?=^--- !u!)", RegexOptions.CultureInvariant);
        private static readonly Regex s_DocumentId = new Regex("^--- !u!\\d+ &(-?\\d+)", RegexOptions.CultureInvariant);
        private static readonly Regex s_Script = new Regex("m_Script: \\{fileID: 11500000, guid: (\\w+)", RegexOptions.CultureInvariant);
        private static readonly Regex s_Children = new Regex("  m_Children:\\n(?:  - \\{fileID: -?\\d+\\}\\n)+", RegexOptions.CultureInvariant);
        private static readonly Regex s_AssetReference = new Regex(
            "\\{fileID: (-?\\d+), guid: ([0-9a-f]{32}), type: (\\d+)\\}", RegexOptions.CultureInvariant);
        private static readonly Regex s_MeshShader = new Regex(
            "(?m)^(  m_Shader: )\\{fileID: (-?\\d+), guid: ([0-9a-f]{32}), type: \\d+\\}$", RegexOptions.CultureInvariant);

        /// <summary>作る写し 1 つです。</summary>
        internal sealed class Unit
        {
            public string SourcePath, CopyPath, Text;
            public OmniVfxCopyLedger.Stamp Stamp;
            /// <summary>取り込む順です。0 が最初です。</summary>
            public int Level;
            /// <summary>ブロックを足した出力の数です。</summary>
            public int Blocks;
            /// <summary>静的な Mesh の出力が使う、対数版のシェーダーのパスです。</summary>
            public readonly List<string> MeshShaders = new List<string>();
        }

        /// <summary>
        /// 写しの中身を、書かずに作ります。依存するものを含み、取り込む順に並べます（最後が <paramref name="sourcePath"/> の写し）。
        /// </summary>
        /// <param name="convertMeshShaders">true なら、静的な Mesh の出力が使うシェーダーを対数版へ変換します（生成物を書きます）。</param>
        internal static bool TryPlan(string sourcePath, bool convertMeshShaders, out List<Unit> units, out string error)
        {
            units = null;
            try
            {
                var planner = new Planner(convertMeshShaders);
                planner.AddVfx(sourcePath);
                units = planner.Units.OrderBy(unit => unit.Level).ToList();
                error = null;
                return true;
            }
            catch (Exception exception) when (exception is NotSupportedException || exception is IOException ||
                exception is InvalidDataException || exception is ArgumentException || exception is InvalidOperationException ||
                exception is UnauthorizedAccessException)
            {
                error = exception.Message;
                return false;
            }
        }

        /// <summary>写しと、写しが使う Shader Graph などの写しを合わせた状態です。何も書きません。</summary>
        internal static OmniVfxCopyState Evaluate(string sourcePath, out string reason)
        {
            if (!TryPlan(sourcePath, false, out List<Unit> units, out reason)) return OmniVfxCopyState.Unsupported;
            Unit root = units[units.Count - 1];
            OmniVfxCopyState result = OmniVfxCopyState.Current;
            foreach (Unit unit in units)
            {
                OmniVfxCopyState state = Judge(unit);
                if (state == OmniVfxCopyState.Current) continue;
                if (IsBlocked(state))
                {
                    reason = DescribeBlocked(unit, state);
                    return state;
                }

                // 使っている Graph の写しだけが無いときは、頼まれた VFX の写しが古いとみなします。
                if (unit != root && state == OmniVfxCopyState.Missing) state = OmniVfxCopyState.Stale;
                if (state == OmniVfxCopyState.Missing) return state;
                if (result != OmniVfxCopyState.Stale) result = state;
            }

            return result;
        }

        /// <summary>
        /// 指定した VFX の写しを、無いか古いときだけ作り直し、取り込み、検査します。失敗は元の VFX のパスごとに理由を返します。
        /// </summary>
        internal static bool TryBuild(IEnumerable<string> sourcePaths, out Dictionary<string, string> failures)
        {
            try { return TryBuildCore(sourcePaths, out failures); }
            finally { if (!Application.isBatchMode) EditorUtility.ClearProgressBar(); }
        }

        private static void ShowProgress(string path, float progress)
        {
            if (!Application.isBatchMode)
                EditorUtility.DisplayProgressBar("Omni", OmniL10n.Tr("Updating the logarithmic copies of VFX: {0}", path), progress);
        }

        private static bool TryBuildCore(IEnumerable<string> sourcePaths, out Dictionary<string, string> failures)
        {
            failures = new Dictionary<string, string>(StringComparer.Ordinal);
            var plans = new List<KeyValuePair<string, List<Unit>>>();
            var pending = new Dictionary<string, Unit>(StringComparer.OrdinalIgnoreCase);
            // 中身は合っていても、使っている写しを作り直すときは取り込み直すものです。
            var reimported = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string sourcePath in sourcePaths.Distinct(StringComparer.Ordinal))
            {
                if (!TryPlan(sourcePath, true, out List<Unit> units, out string error))
                {
                    failures.Add(sourcePath, error);
                    continue;
                }

                Unit blocked = units.Find(unit => IsBlocked(Judge(unit)));
                if (blocked != null)
                {
                    failures.Add(sourcePath, DescribeBlocked(blocked, Judge(blocked)));
                    continue;
                }

                plans.Add(new KeyValuePair<string, List<Unit>>(sourcePath, units));
                // 使っている写しが無い間に取り込まれた写しは、壊れた結果のまま残ります。Unity は後から取り込み直さないので、
                // 先の段（Shader Graph など）を作り直すときは、後の段も取り込み直します。
                int firstLevel = int.MaxValue;
                foreach (Unit unit in units)
                {
                    OmniVfxCopyState state = Judge(unit);
                    bool write = state != OmniVfxCopyState.Current && state != OmniVfxCopyState.Unverified;
                    if (write) firstLevel = Math.Min(firstLevel, unit.Level);
                    if (!write && unit.Level <= firstLevel) continue;
                    pending[unit.CopyPath] = unit;
                    if (!write) reimported.Add(unit.CopyPath);
                }
            }

            var unwritable = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (IGrouping<int, Unit> level in pending.Values.GroupBy(unit => unit.Level).OrderBy(group => group.Key))
            {
                var paths = new List<string>();
                foreach (Unit unit in level)
                {
                    try
                    {
                        if (!reimported.Contains(unit.CopyPath)) Write(unit);
                        paths.Add(unit.CopyPath);
                    }
                    catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException ||
                        exception is InvalidOperationException || exception is InvalidDataException)
                    {
                        unwritable[unit.CopyPath] = exception.Message;
                    }
                }

                // Shader Graph の写しを先に取り込み終えてから、それを使う VFX の写しを取り込みます。
                if (paths.Count > 0) ShowProgress(paths[0], 0.1f);
                RadialVfxBackend.ForceReimport(paths);
            }

            for (int index = 0; index < plans.Count; index++)
            {
                KeyValuePair<string, List<Unit>> plan = plans[index];
                Unit failed = plan.Value.Find(unit => unwritable.ContainsKey(unit.CopyPath));
                if (failed != null)
                {
                    failures.Add(plan.Key, unwritable[failed.CopyPath]);
                    continue;
                }

                foreach (Unit unit in plan.Value)
                {
                    if (!reimported.Contains(unit.CopyPath) && OmniVfxCopyInspector.IsVerified(unit)) continue;
                    ShowProgress(unit.SourcePath, 0.2f + 0.8f * index / plans.Count);
                    if (OmniVfxCopyInspector.TryInspectOrReimport(unit, out string error)) continue;
                    failures.Add(plan.Key, error);
                    break;
                }
            }

            return failures.Count == 0;
        }

        private static bool IsBlocked(OmniVfxCopyState state) =>
            state == OmniVfxCopyState.Edited || state == OmniVfxCopyState.Foreign;

        private static string DescribeBlocked(Unit unit, OmniVfxCopyState state) => state == OmniVfxCopyState.Edited
            ? OmniL10n.Tr(
                "The logarithmic copy was edited directly, so Omni does not overwrite it: {0}. Make the change in the original {1}, then delete the copy.",
                unit.CopyPath, unit.SourcePath)
            : OmniL10n.Tr(
                "A file that Omni did not create is in the place of the logarithmic copy: {0}. Move or delete it.", unit.CopyPath);

        private static OmniVfxCopyState Judge(Unit unit)
        {
            string text = OmniVfxCopyLedger.ReadText(OmniVfxCopyLedger.IoPath(unit.CopyPath));
            bool stamped = OmniVfxCopyLedger.TryReadStamp(unit.CopyPath, out OmniVfxCopyLedger.Stamp stamp);
            OmniVfxCopyState state = OmniVfxCopyLedger.Judge(text, stamped, stamp, unit.Text, unit.Stamp.Environment);
            return state == OmniVfxCopyState.Current && !OmniVfxCopyInspector.IsVerified(unit) ? OmniVfxCopyState.Unverified : state;
        }

        private static void Write(Unit unit)
        {
            string guid = OmniVfxCopyLedger.GetCopyGuid(unit.Stamp.SourceGuid);
            string live = AssetDatabase.GUIDToAssetPath(guid);
            if (!string.IsNullOrEmpty(live) && !string.Equals(live, unit.CopyPath, StringComparison.OrdinalIgnoreCase) &&
                File.Exists(OmniVfxCopyLedger.IoPath(live)))
            {
                // 元が移動・改名されました。写しも同じ GUID のまま動かします。
                if (!OmniVfxCopyLedger.IsCopyPath(live))
                {
                    throw new InvalidOperationException(OmniL10n.Tr(
                        "The GUID of the logarithmic copy {0} is already used by another asset: {1}", unit.CopyPath, live));
                }

                string liveText = OmniVfxCopyLedger.ReadText(OmniVfxCopyLedger.IoPath(live));
                if (!OmniVfxCopyLedger.TryReadStamp(live, out OmniVfxCopyLedger.Stamp stamp) || stamp.Output != OmniVfxCopyLedger.Hash(liveText))
                {
                    unit.CopyPath = live;
                    throw new InvalidOperationException(DescribeBlocked(unit, OmniVfxCopyState.Edited));
                }

                OmniGuidManifest.EnsureAssetFolder(unit.CopyPath);
                string moveError = AssetDatabase.MoveAsset(live, unit.CopyPath);
                if (!string.IsNullOrEmpty(moveError)) throw new IOException("Could not move the old copy: " + moveError);
            }

            string file = OmniVfxCopyLedger.IoPath(unit.CopyPath);
            OmniGuidManifest.EnsureAssetFolder(unit.CopyPath);
            string sourceMeta = File.ReadAllText(UnityAssetPathResolver.GetFullPath(unit.SourcePath) + ".meta");
            // 中身を先に書きます。印を書く前に止まっても、中身が合っているので作り直せます（OmniVfxCopyLedger.Judge）。
            string copyMeta = File.Exists(file + ".meta") ? File.ReadAllText(file + ".meta") : null;
            File.WriteAllText(file, unit.Text, new UTF8Encoding(false));
            File.WriteAllText(file + ".meta", OmniVfxCopyLedger.CreateMeta(sourceMeta, guid, unit.Stamp, copyMeta), new UTF8Encoding(false));
        }

        private sealed class Planner
        {
            private readonly bool m_ConvertMeshShaders;
            private readonly Dictionary<string, Unit> m_Units = new Dictionary<string, Unit>(StringComparer.OrdinalIgnoreCase);
            private readonly HashSet<string> m_Visiting = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            private readonly HashSet<string> m_PlainGraphs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            public Planner(bool convertMeshShaders)
            {
                m_ConvertMeshShaders = convertMeshShaders;
            }

            public IEnumerable<Unit> Units => m_Units.Values;

            public Unit AddVfx(string sourcePath)
            {
                sourcePath = sourcePath.Replace('\\', '/');
                if (m_Units.TryGetValue(sourcePath, out Unit known)) return known;
                if (OmniVfxCopyLedger.IsCopyPath(sourcePath)) throw new InvalidOperationException("Already a logarithmic copy: " + sourcePath);
                Enter(sourcePath);
                string[] documents = s_Document.Split(ReadSource(sourcePath));
                if (!documents[0].StartsWith("%YAML", StringComparison.Ordinal))
                    throw Unsupported(sourcePath, OmniL10n.Tr("It is not saved as text"));

                var ids = new HashSet<long>();
                foreach (string document in documents)
                {
                    Match id = s_DocumentId.Match(document);
                    if (id.Success) ids.Add(long.Parse(id.Groups[1].Value, CultureInfo.InvariantCulture));
                }

                long next = 1000000;
                long NextId()
                {
                    while (!ids.Add(next)) next++;
                    return next;
                }

                var unit = new Unit { SourcePath = sourcePath };
                var added = new StringBuilder();
                for (int index = 0; index < documents.Length; index++)
                {
                    string kind = ReadScriptName(documents[index]);
                    if (kind == StaticMeshData)
                    {
                        documents[index] = RedirectMeshShader(sourcePath, documents[index], unit);
                        continue;
                    }

                    if (documents[index].IndexOf("\n  m_InputFlowSlot:", StringComparison.Ordinal) < 0 ||
                        s_NonRenderContexts.Contains(kind) || kind == StaticMeshOutput) continue;
                    if (kind == SubgraphContext)
                    {
                        documents[index] = Redirect(documents[index], path => RadialVfxUsage.IsVfxPath(path) ? AddVfx(path) : null, unit);
                        continue;
                    }

                    // プロジェクトに無い種類です（URP の環境で見た HDRP の出力など）。VFX Graph も読み込まずに外すので、元の VFX も描きません。
                    if (kind.Length == 0) continue;
                    if (!s_BlockOutputs.Contains(kind))
                        throw Unsupported(sourcePath, OmniL10n.Tr("It uses an output that Omni does not support: {0}", kind));
                    documents[index] = Redirect(documents[index],
                        path => path.EndsWith(".shadergraph", StringComparison.OrdinalIgnoreCase) ? AddGraph(path) : null, unit);
                    documents[index] = AddBlock(sourcePath, documents[index], kind == DecalOutput, NextId(), NextId(), added);
                    unit.Blocks++;
                }

                string text = string.Concat(documents);
                if (!text.EndsWith("\n", StringComparison.Ordinal)) text += "\n";
                return Leave(unit, text + added);
            }

            /// <summary>画面の奥行きを Eye で読む Graph（か副グラフ）だけを写します。読まないなら null です。</summary>
            private Unit AddGraph(string sourcePath)
            {
                if (m_Units.TryGetValue(sourcePath, out Unit known)) return known;
                if (m_PlainGraphs.Contains(sourcePath)) return null;
                Enter(sourcePath);
                string text = ReadSource(sourcePath);
                var unit = new Unit { SourcePath = sourcePath };
                var copies = new Dictionary<string, string>(StringComparer.Ordinal);
                foreach (string guid in OmniShaderGraphInjector.EnumerateSerializedGuids(text))
                {
                    string path = AssetDatabase.GUIDToAssetPath(guid);
                    if (!path.EndsWith(".shadersubgraph", StringComparison.OrdinalIgnoreCase)) continue;
                    Unit child = AddGraph(path);
                    if (child == null) continue;
                    copies.Add(guid, OmniVfxCopyLedger.GetCopyGuid(child.Stamp.SourceGuid));
                    unit.Level = Math.Max(unit.Level, child.Level + 1);
                }

                if (OmniShaderGraphInjector.HasUnsupportedVfxSceneDepth(text))
                    throw Unsupported(sourcePath, OmniL10n.Tr("The Scene Depth Difference node cannot be used in a Shader Graph for VFX. Use the Scene Depth node"));
                bool readsEye = OmniShaderGraphInjector.ReadsSceneEyeDepth(text);
                if (!readsEye && copies.Count == 0)
                {
                    m_Visiting.Remove(sourcePath);
                    m_PlainGraphs.Add(sourcePath);
                    return null;
                }

                if (OmniShaderGraphLegacyUpgrader.IsLegacyFormat(text) &&
                    !OmniShaderGraphLegacyUpgrader.TryUpgrade(text, string.Empty, out text, out string reason))
                    throw Unsupported(sourcePath, reason);
                return Leave(unit, OmniShaderGraphInjector.CreateVfxSceneDepthCopy(
                    text, sourcePath, copies, ReadGuid(HlslPath("OmniVfxSceneEye.hlsl")), out _));
            }

            private static string HlslPath(string name) => OmniProductPaths.Combine("Runtime/Sharders/" + name);

            private void Enter(string sourcePath)
            {
                if (!m_Visiting.Add(sourcePath)) throw Unsupported(sourcePath, OmniL10n.Tr("The subgraphs refer to each other"));
            }

            private Unit Leave(Unit unit, string text)
            {
                m_Visiting.Remove(unit.SourcePath);
                unit.CopyPath = OmniVfxCopyLedger.GetCopyPath(unit.SourcePath);
                unit.Text = text;
                unit.Stamp = new OmniVfxCopyLedger.Stamp(
                    ReadGuid(unit.SourcePath), OmniVfxCopyLedger.Environment, OmniVfxCopyLedger.Hash(text));
                m_Units.Add(unit.SourcePath, unit);
                return unit;
            }

            private string RedirectMeshShader(string sourcePath, string document, Unit unit) => s_MeshShader.Replace(document, match =>
            {
                string path = AssetDatabase.GUIDToAssetPath(match.Groups[3].Value);
                if (string.IsNullOrEmpty(path) || RadialMaterialConverter.ShouldSkip(path)) return match.Value;
                Shader radial;
                string reason = null;
                if (RadialVfxBackend.IsStaticMeshShaderGraphSource(path))
                {
                    string generated = m_ConvertMeshShaders
                        ? RadialMaterialConverter.ConvertShaderGraph(path)
                        : RadialMaterialConverter.GetOmniOutputPath(path);
                    radial = string.IsNullOrEmpty(generated) ? null : AssetDatabase.LoadAssetAtPath<Shader>(generated);
                    // 調べるだけのときに変換物が無ければ、古い写しと同じ扱いにするため、元の参照のまま返します。
                    if (radial == null && !m_ConvertMeshShaders) return match.Value;
                }
                else if (!RadialMaterialPreparationService.TryResolveCurrentRadialShader(
                    AssetDatabase.LoadAssetAtPath<Shader>(path), m_ConvertMeshShaders, out radial, out reason) && !m_ConvertMeshShaders)
                {
                    // 標準 URP と利用者の .shader です。対数版が無いか古ければ、作るときはここで作り、調べるだけのときは元の参照のまま返します。
                    return match.Value;
                }

                if (radial == null || ShaderUtil.ShaderHasError(radial) ||
                    !AssetDatabase.TryGetGUIDAndLocalFileIdentifier(radial, out string guid, out long fileId))
                    throw Unsupported(sourcePath, OmniL10n.Tr("Output Single Mesh uses a shader that has no valid logarithmic version: {0}", path) +
                        (string.IsNullOrEmpty(reason) ? string.Empty : " " + reason));
                unit.MeshShaders.Add(AssetDatabase.GetAssetPath(radial));
                return match.Groups[1].Value + "{fileID: " + fileId.ToString(CultureInfo.InvariantCulture) + ", guid: " + guid + ", type: 3}";
            });

            /// <summary>資産への参照のうち、写しがあるものだけを写しの GUID へ替えます。</summary>
            private static string Redirect(string document, Func<string, Unit> copyOf, Unit unit) => s_AssetReference.Replace(document, match =>
            {
                string sourceGuid = match.Groups[2].Value;
                string path = AssetDatabase.GUIDToAssetPath(sourceGuid);
                Unit copy = string.IsNullOrEmpty(path) ? null : copyOf(path);
                if (copy == null) return match.Value;
                unit.Level = Math.Max(unit.Level, copy.Level + 1);
                return match.Value.Replace(sourceGuid, OmniVfxCopyLedger.GetCopyGuid(copy.Stamp.SourceGuid));
            });

            private static string AddBlock(string sourcePath, string document, bool decal, long blockId, long slotId, StringBuilder added)
            {
                RequireScript(CustomHlslGuid, "CustomHLSL");
                RequireScript(BoolSlotGuid, "VFXSlotBool");
                string hlslPath = HlslPath(decal ? "OmniVfxCopyBlockDecal.hlsl" : "OmniVfxCopyBlock.hlsl");
                var include = AssetDatabase.LoadAssetAtPath<ShaderInclude>(hlslPath);
                if (include == null || !AssetDatabase.TryGetGUIDAndLocalFileIdentifier(include, out string hlslGuid, out long hlslId))
                    throw new InvalidOperationException("The shader include is missing: " + hlslPath);

                string outputId = s_DocumentId.Match(document).Groups[1].Value;
                string child = "  - {fileID: " + blockId.ToString(CultureInfo.InvariantCulture) + "}\n";
                const string empty = "  m_Children: []\n";
                int emptyIndex = document.IndexOf(empty, StringComparison.Ordinal);
                Match children = s_Children.Match(document);
                if (emptyIndex >= 0)
                    document = document.Substring(0, emptyIndex) + "  m_Children:\n" + child + document.Substring(emptyIndex + empty.Length);
                else if (children.Success)
                    document = document.Insert(children.Index + children.Length, child);
                else
                    throw Unsupported(sourcePath, OmniL10n.Tr("An output has an unexpected format"));

                added.Append(Header(blockId, CustomHlslGuid, "UnityEditor.VFX.Block.CustomHLSL", outputId, false))
                    .Append("  m_InputSlots: []\n  m_OutputSlots: []\n  m_Disabled: 0\n  m_ActivationSlot: {fileID: ").Append(slotId)
                    .Append("}\n  m_BlockName: Omni Radial\n  m_HLSLCode: \n  m_ShaderFile: {fileID: ").Append(hlslId)
                    .Append(", guid: ").Append(hlslGuid).Append(", type: 3}\n  m_AvailableFunction:\n    selection: ")
                    .Append(decal ? "OmniRadialVfxDecal" : "OmniRadialVfx").Append("\n    selectedIndex: 0\n");
                added.Append(Header(slotId, BoolSlotGuid, "UnityEditor.VFX.VFXSlotBool", "0", true))
                    .Append("  m_MasterSlot: {fileID: ").Append(slotId).Append("}\n  m_MasterData:\n    m_Owner: {fileID: ").Append(blockId)
                    .Append("}\n    m_Value:\n      m_Type:\n        m_SerializableType: ").Append(BooleanType)
                    .Append("\n      m_SerializableObject: True\n    m_Space: -1\n  m_Property:\n    name: _vfx_enabled\n")
                    .Append("    m_serializedType:\n      m_SerializableType: ").Append(BooleanType)
                    .Append("\n  m_Direction: 0\n  m_LinkedSlots: []\n");
                return document;
            }

            private static string Header(long id, string scriptGuid, string type, string parentId, bool collapsed) =>
                "--- !u!114 &" + id.ToString(CultureInfo.InvariantCulture) + "\nMonoBehaviour:\n  m_ObjectHideFlags: 0\n" +
                "  m_CorrespondingSourceObject: {fileID: 0}\n  m_PrefabInstance: {fileID: 0}\n  m_PrefabAsset: {fileID: 0}\n" +
                "  m_GameObject: {fileID: 0}\n  m_Enabled: 1\n  m_EditorHideFlags: 0\n  m_Script: {fileID: 11500000, guid: " + scriptGuid +
                ", type: 3}\n  m_Name: \n  m_EditorClassIdentifier: Unity.VisualEffectGraph.Editor::" + type +
                "\n  m_UIIgnoredErrors: []\n  m_Parent: {fileID: " + parentId + "}\n  m_Children: []\n  m_UIPosition: {x: 0, y: 0}\n" +
                "  m_UICollapsed: " + (collapsed ? "1" : "0") + "\n  m_UISuperCollapsed: 0\n";

            // 古い形式の VFX には型の名前が書かれていないので、スクリプトの GUID からファイル名を引きます。
            private static string ReadScriptName(string document)
            {
                Match script = s_Script.Match(document);
                return script.Success ? ScriptName(script.Groups[1].Value) : string.Empty;
            }

            private static string ScriptName(string guid) => Path.GetFileNameWithoutExtension(AssetDatabase.GUIDToAssetPath(guid)) ?? string.Empty;

            private static void RequireScript(string guid, string name)
            {
                if (ScriptName(guid) != name)
                    throw new NotSupportedException(OmniL10n.Tr("This version of VFX Graph is not supported: {0} was not found.", name));
            }

            private static string ReadSource(string sourcePath) =>
                OmniVfxCopyLedger.ReadText(UnityAssetPathResolver.GetIoPath(UnityAssetPathResolver.GetFullPath(sourcePath))) ??
                throw new FileNotFoundException("The source asset was not found: " + sourcePath);

            private static string ReadGuid(string path)
            {
                string guid = AssetDatabase.AssetPathToGUID(path);
                return string.IsNullOrEmpty(guid) ? throw new FileNotFoundException("The asset has no GUID: " + path) : guid;
            }

            private static NotSupportedException Unsupported(string path, string reason) => new NotSupportedException(
                OmniL10n.Tr("Omni cannot make a logarithmic copy of {0}: {1}", path, reason));
        }
    }
}
