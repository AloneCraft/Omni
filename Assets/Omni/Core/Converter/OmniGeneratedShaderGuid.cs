using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Omni.Localization;
using UnityEditor;
using UnityEngine;

namespace Omni.Converter
{
    /// <summary>
    /// 対数用に変換した Shader・Shader Graph・HLSL の GUID を、元の資産の GUID と種類だけから計算します。
    /// 写しと Library を消して作り直しても、元の場所や名前を変えても、同じ GUID になるので、Material の参照が切れません。
    /// </summary>
    internal static class OmniGeneratedShaderGuid
    {
        /// <summary>Shader と Shader Graph の写しの種類です。</summary>
        internal const string ShaderKind = "Shader";
        private const string Name = "omni-shader-copy";
        private const string PackagesPrefix = "Packages/";
        private const string AssetsPrefix = "Assets/";
        // 写しの GUID から元の GUID を引く表です。全シェーダーの GUID から計算できるので、保存しません。
        private static Dictionary<string, string> s_SourceGuids;
        private static uint s_SourceGuidsVersion;

        /// <summary>元の GUID と種類から、写しの GUID を計算します（純関数）。</summary>
        internal static string Compute(string kind, string sourceGuid) =>
            OmniVfxCopyLedger.Hash(Name + "|" + kind + "|" + sourceGuid.ToLowerInvariant());

        /// <summary>
        /// 生成先から、種類と元の資産のパスを求めます（純関数）。パスは元の GUID を引くためだけに使います。
        /// 元の資産と 1 対 1 に対応しない生成物（BRG 用の Shader など）は false です。
        /// </summary>
        internal static bool TryGetSource(string outputPath, out string kind, out string sourcePath)
        {
            kind = ShaderKind;
            sourcePath = null;
            string path = (outputPath ?? string.Empty).Replace('\\', '/');
            if (TryStripRoot(path, OmniGeneratedAssetPaths.PackagesRoot, out string rest))
            {
                sourcePath = PackagesPrefix + rest;
                return true;
            }
            if (TryStripRoot(path, OmniGeneratedAssetPaths.UserShaderRoot, out rest))
            {
                sourcePath = AssetsPrefix + rest;
                return true;
            }
            if (!TryStripRoot(path, OmniGeneratedAssetPaths.UserHlslRoot, out rest)) return false;

            // Hlsl/<元のパス> か、Hlsl/<FacePlane などの種類>/<元のパス> です。
            int start = 0;
            while (!StartsWithAt(rest, start, PackagesPrefix) && !StartsWithAt(rest, start, AssetsPrefix))
            {
                start = rest.IndexOf('/', start) + 1;
                if (start == 0) return false;
            }
            kind = "Hlsl/" + rest.Substring(0, start);
            sourcePath = rest.Substring(start);
            return true;
        }

        /// <summary>対数用シェーダーの元を返します。元の場所や名前が変わっていても、GUID から分かります。</summary>
        internal static bool TryFindSource(Shader copy, out Shader source)
        {
            source = null;
            string path = AssetDatabase.GetAssetPath(copy);
            if (!RadialSourceResolver.IsGeneratedPath(path)) return false;
            string copyGuid = AssetDatabase.AssetPathToGUID(path);
            Shader candidate = null;
            if (TryGetSource(path, out string kind, out string sourcePath) && kind == ShaderKind)
                candidate = AssetDatabase.LoadAssetAtPath<Shader>(sourcePath);
            // 置き場所から求めた元が GUID とも合えば、全シェーダーを調べずに済みます。
            if (candidate != null && string.Equals(
                    Compute(ShaderKind, AssetDatabase.AssetPathToGUID(sourcePath)), copyGuid, StringComparison.OrdinalIgnoreCase))
            {
                source = candidate;
                return true;
            }
            if (TryFindSource(copyGuid, out source)) return true;
            // GUID を計算で決める前に作られた写しは、置き場所だけが手がかりです。
            source = candidate;
            return source != null;
        }

        /// <summary>写しの GUID から元を返します。写しのファイルが消えていても分かります。</summary>
        internal static bool TryFindSource(string copyGuid, out Shader source)
        {
            if (TryLoadSource(copyGuid, out source)) return true;
            uint version = AssetDatabase.GlobalArtifactDependencyVersion;
            if (s_SourceGuids != null && s_SourceGuidsVersion == version) return false;
            var guids = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (string sourceGuid in AssetDatabase.FindAssets("t:Shader")) guids[Compute(ShaderKind, sourceGuid)] = sourceGuid;
            s_SourceGuids = guids;
            s_SourceGuidsVersion = version;
            return TryLoadSource(copyGuid, out source);
        }

        private static bool TryLoadSource(string copyGuid, out Shader source)
        {
            source = null;
            if (s_SourceGuids == null || !s_SourceGuids.TryGetValue(copyGuid ?? string.Empty, out string sourceGuid)) return false;
            source = AssetDatabase.LoadAssetAtPath<Shader>(AssetDatabase.GUIDToAssetPath(sourceGuid));
            return source != null;
        }

        internal static bool TryCompute(string outputPath, out string guid)
        {
            guid = null;
            if (!TryGetSource(outputPath, out string kind, out string sourcePath)) return false;
            string sourceGuid = AssetDatabase.AssetPathToGUID(sourcePath);
            if (string.IsNullOrEmpty(sourceGuid)) return false;
            guid = Compute(kind, sourceGuid);
            return true;
        }

        /// <summary>生成先へ書き出す直前に呼びます。既にある写しの GUID は変えません。</summary>
        internal static void Prepare(string outputPath)
        {
            MoveExistingCopy(outputPath);
            WriteMeta(outputPath);
        }

        /// <summary>元が移動・改名されていれば、前の場所にある写しを、同じ GUID のまま新しい生成先へ動かします。</summary>
        internal static void MoveExistingCopy(string outputPath)
        {
            if (File.Exists(Path.GetFullPath(outputPath)) || !TryCompute(outputPath, out string guid)) return;
            string live = AssetDatabase.GUIDToAssetPath(guid);
            // 消えた資産のパスを、GUIDToAssetPath がしばらく返すことがあるので、ファイルも確かめます。
            if (string.IsNullOrEmpty(live) || string.Equals(live, outputPath, StringComparison.OrdinalIgnoreCase) ||
                !File.Exists(Path.GetFullPath(live)))
                return;
            if (!TryStripRoot(live, OmniGeneratedAssetPaths.GeneratedRoot, out _))
                throw new InvalidOperationException(OmniL10n.Tr(
                    "The GUID of the logarithmic copy {0} is already used by another asset: {1}", outputPath, live));

            OmniGuidManifest.EnsureAssetFolder(outputPath);
            string error = AssetDatabase.MoveAsset(live, outputPath);
            if (!string.IsNullOrEmpty(error)) throw new IOException("Could not move the old copy: " + error);
        }

        /// <summary>
        /// 計算した GUID の <c>.meta</c> を、資産より先に書きます。Unity は取り込みの前にある <c>.meta</c> の GUID を使います。
        /// </summary>
        internal static void WriteMeta(string outputPath)
        {
            string metaPath = Path.GetFullPath(outputPath) + ".meta";
            if (File.Exists(metaPath) || !TryCompute(outputPath, out string guid)) return;
            File.WriteAllText(metaPath, "fileFormatVersion: 2\nguid: " + guid + "\n", new UTF8Encoding(false));
        }

        private static bool TryStripRoot(string path, string root, out string rest)
        {
            bool inside = path.StartsWith(root + "/", StringComparison.OrdinalIgnoreCase);
            rest = inside ? path.Substring(root.Length + 1) : null;
            return inside;
        }

        private static bool StartsWithAt(string text, int start, string prefix) =>
            string.Compare(text, start, prefix, 0, prefix.Length, StringComparison.OrdinalIgnoreCase) == 0;
    }
}
