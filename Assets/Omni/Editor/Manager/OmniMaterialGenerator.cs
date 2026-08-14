using Omni.Converter;
using UnityEditor;
using UnityEngine;

namespace Omni.Editor.Manager
{
    /// <summary>
    /// Omni マテリアルの生成を管理します。<see cref="RadialMaterialConverter"/> のラッパーです。
    /// </summary>
    public static class OmniMaterialGenerator
    {
        /// <summary>
        /// 指定された元マテリアルから Omni 版を生成します。
        /// </summary>
        /// <returns>生成されたマテリアル。失敗またはスキップ時は null。</returns>
        public static Material Generate(Material source)
        {
            if (source == null) return null;
            string shaderPath = AssetDatabase.GetAssetPath(source.shader);
            if (!string.IsNullOrEmpty(shaderPath))
            {
                OmniShaderGenerator.Generate(shaderPath);
            }

            return RadialMaterialConverter.ConvertMaterial(source);
        }

        /// <summary>
        /// 指定パスの ShaderGraph から Omni 版を生成します。
        /// </summary>
        /// <returns>生成されたアセットパス。失敗時は null。</returns>
        public static string GenerateShaderGraph(string shaderGraphPath)
        {
            return OmniShaderGenerator.Generate(shaderGraphPath);
        }

        /// <summary>
        /// 既に Omni 版が存在するかどうかを返します。
        /// </summary>
        public static bool Exists(Material source)
        {
            if (source == null) return false;
            string srcPath = AssetDatabase.GetAssetPath(source);
            if (string.IsNullOrEmpty(srcPath)) return false;

            // source が既に生成済みパス（Assets/Omni/Generated/**）を指している場合、
            // source 自身が Omni 版です。ここで GetOmniOutputPath をさらに掛けると
            // パスが二重化し、常に存在しないアセットを探すことになります
            // （OmniSceneScanner.CollectSummary で実際に踏んだのと同じバグ）。
            if (RadialSourceResolver.IsGeneratedPath(srcPath))
            {
                return true;
            }

            // サブアセット（埋め込みマテリアル等）にも対応した Material 版オーバーロードを
            // 使う（パス版はコンテナの出力先を返すため、埋め込みマテリアルでは常に
            // 見つからない）。
            string omniPath = RadialMaterialConverter.GetOmniMaterialOutputPath(source);
            return !string.IsNullOrEmpty(omniPath) &&
                AssetDatabase.LoadAssetAtPath<Material>(omniPath) != null;
        }

        /// <summary>
        /// 既存の Omni 版を削除して再生成します。
        /// </summary>
        public static Material Regenerate(Material source)
        {
            if (source == null) return null;
            // ConvertMaterial が既存ファイルの上書き更新（GUID維持）を行うため、
            // 事前削除は不要（削除するとシーン参照が切れる）
            string shaderPath = AssetDatabase.GetAssetPath(source.shader);
            if (!string.IsNullOrEmpty(shaderPath))
            {
                OmniShaderGenerator.Generate(shaderPath);
            }

            return RadialMaterialConverter.ConvertMaterial(source);
        }
    }
}
