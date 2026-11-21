using Omni.Converter;
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using UnityEditor;

namespace Omni.ActiveGraph
{
    /// <summary>
    /// Fullscreen Graph の Custom Function(File)を、RadialWarpNode.hlsl を先に読み込む小さな複製(包むファイル)へ付け替えます。
    /// <para>
    /// Shader Graph は関数の定義を上流のノードから順に並べるので、注入した恒等のノード(出力の直前)が展開する RadialWarpNode.hlsl は、
    /// 利用者の Custom Function の HLSL より後ろに置かれます。そのままでは、利用者の HLSL の中の SampleSceneDepth と
    /// _ZBufferParams が置き換わらず、Scene Depth ノード(物理の深度)と目盛りが食い違います(SolarSystem のモーションブラーの
    /// Graph で確認、2026-11-12)。包むファイルは「RadialWarpNode.hlsl → 元の HLSL」の順に読み込むだけで、元の HLSL の中の
    /// 相対の include は元の場所のまま解決されます。RadialWarpNode.hlsl は二重の読み込みを防いでいます。
    /// </para>
    /// <para>
    /// 注入(<see cref="CreateInjectedGraphBytes"/>)は副作用を持たず、GUID の付け替えだけを行います。包むファイルを書くのは、
    /// Graph を書き出す変換(<see cref="WriteFullscreenFunctionWrappers"/>)です。
    /// </para>
    /// </summary>
    public static partial class OmniShaderGraphInjector
    {
        /// <summary>包むファイルの置き場所。ファイル名は元の HLSL の GUID。</summary>
        internal const string FullscreenFunctionWrapperFolder = OmniGeneratedAssetPaths.UserHlslRoot + "/GraphFunctions";

        /// <summary>元の HLSL の GUID から決まる、包むファイルの GUID(同じ元なら毎回同じ)。</summary>
        internal static string FullscreenFunctionWrapperGuid(string sourceGuid) =>
            StableObjectId("fullscreen-function-wrapper|" + sourceGuid);

        internal static string FullscreenFunctionWrapperPath(string sourceGuid) =>
            FullscreenFunctionWrapperFolder + "/" + sourceGuid + ".hlsl";

        private static readonly Regex s_FunctionSourcePattern = new Regex(
            "\"m_FunctionSource\"\\s*:\\s*\"([0-9a-fA-F]{32})\"", RegexOptions.CultureInvariant);
        private static readonly Regex s_FileSourceTypePattern = new Regex(
            "\"m_SourceType\"\\s*:\\s*0\\b", RegexOptions.CultureInvariant);

        /// <summary>利用者の Custom Function(File)が読む HLSL の GUID。Omni が注入したノード(RadialWarpNode.hlsl)は除きます。</summary>
        private static bool TryGetUserFunctionSource(string json, out string sourceGuid)
        {
            sourceGuid = null;
            if (!HasFieldValue(json, "m_Type", "UnityEditor.ShaderGraph.CustomFunctionNode") ||
                !s_FileSourceTypePattern.IsMatch(json))
                return false;
            Match match = s_FunctionSourcePattern.Match(json);
            if (!match.Success || string.Equals(match.Groups[1].Value, WARP_NODE_GUID, StringComparison.OrdinalIgnoreCase))
                return false;
            sourceGuid = match.Groups[1].Value.ToLowerInvariant();
            return true;
        }

        /// <summary>注入の中で、利用者の Custom Function(File)を包むファイルの GUID へ付け替えます。</summary>
        private static void WrapFullscreenUserFunctions(List<JsonObject> objects)
        {
            foreach (JsonObject item in objects)
            {
                if (!TryGetUserFunctionSource(item.json, out string sourceGuid))
                    continue;
                string wrapperGuid = FullscreenFunctionWrapperGuid(sourceGuid);
                item.json = s_FunctionSourcePattern.Replace(item.json,
                    "\"m_FunctionSource\":\"" + wrapperGuid + "\"", 1);
            }
        }

        /// <summary>
        /// 元の Fullscreen Graph が使う Custom Function(File)の、包むファイルを書きます(同じ内容なら書き直しません)。
        /// Graph を書き出す前に呼び、付け替えた GUID がその時点で解決できるようにします。Fullscreen 以外の Graph では何もしません。
        /// </summary>
        internal static void WriteFullscreenFunctionWrappers(byte[] sourceBytes)
        {
            string text = Encoding.UTF8.GetString(sourceBytes);
            if (text.IndexOf("UnityEditor.Rendering.Universal.ShaderGraph.UniversalFullscreenSubTarget", StringComparison.Ordinal) < 0)
                return;
            string warpPath = AssetDatabase.GUIDToAssetPath(WARP_NODE_GUID);
            if (string.IsNullOrEmpty(warpPath))
                throw new FileNotFoundException("RadialWarpNode.hlsl was not found (GUID " + WARP_NODE_GUID + ").");
            foreach (JsonObject item in ParseObjects(text))
            {
                if (!TryGetUserFunctionSource(item.json, out string sourceGuid))
                    continue;
                string sourcePath = AssetDatabase.GUIDToAssetPath(sourceGuid);
                if (string.IsNullOrEmpty(sourcePath))
                    throw new FileNotFoundException("Custom Function HLSL of a Fullscreen Shader Graph was not found (GUID " + sourceGuid + ").");
                WriteWrapper(sourceGuid, sourcePath, warpPath);
            }
        }

        private static void WriteWrapper(string sourceGuid, string sourcePath, string warpPath)
        {
            string path = FullscreenFunctionWrapperPath(sourceGuid);
            string content =
                "// Omni が生成(編集しない)。Fullscreen Shader Graph の Custom Function を、RadialWarpNode.hlsl の後で読み込むための包むファイル。\n" +
                "// 元: " + sourcePath + "\n" +
                "#include \"" + warpPath + "\"\n" +
                "#include \"" + sourcePath + "\"\n";
            string meta =
                "fileFormatVersion: 2\n" +
                "guid: " + FullscreenFunctionWrapperGuid(sourceGuid) + "\n" +
                "ShaderIncludeImporter:\n" +
                "  externalObjects: {}\n" +
                "  userData: \n" +
                "  assetBundleName: \n" +
                "  assetBundleVariant: \n";
            string fullPath = Path.GetFullPath(path);
            string fullMeta = fullPath + ".meta";
            bool same = File.Exists(fullPath) && File.Exists(fullMeta) &&
                File.ReadAllText(fullPath) == content && File.ReadAllText(fullMeta) == meta;
            if (same)
                return;
            Directory.CreateDirectory(Path.GetDirectoryName(fullPath));
            var utf8 = new UTF8Encoding(false);
            File.WriteAllText(fullMeta, meta, utf8);
            File.WriteAllText(fullPath, content, utf8);
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport | ImportAssetOptions.ForceUpdate);
        }
    }
}
