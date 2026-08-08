using System;
using System.Text;
using UnityEditor;
using UnityEditor.Rendering;
using UnityEngine;

namespace Omni.Editor.SceneViewOrtho
{
    /// <summary>
    /// <see cref="OrthoPreviewShaderSource"/>のShaderLabソースから、Editor実行中にのみ存在する
    /// Shader/Materialを生成・キャッシュします。<c>Assets/</c>へは一切保存しません
    /// （ScaleView_Plan E-3節）。
    /// <para>
    /// 生成は初回アクセス時のみ（毎フレーム再生成しない）。Domain Reload後はstaticフィールドが
    /// リセットされるため、次回アクセスで自動的に再生成されます。
    /// </para>
    /// </summary>
    internal static class OrthoPreviewShaderProvider
    {
        private static Shader s_Shader;
        private static Material s_Material;
        private static bool s_CreationFailed;

        /// <summary>
        /// ワープ後プレビュー用のMaterialを返します。生成に失敗している場合は<c>null</c>
        /// （呼び出し側は描画をスキップしてください）。
        /// </summary>
        internal static Material GetOrCreateMaterial()
        {
            if (s_Material != null)
            {
                return s_Material;
            }

            if (s_CreationFailed)
            {
                return null;
            }

            Shader shader = GetOrCreateShader();
            if (shader == null)
            {
                s_CreationFailed = true;
                return null;
            }

            s_Material = new Material(shader)
            {
                hideFlags = HideFlags.HideAndDontSave,
            };
            return s_Material;
        }

        private static Shader GetOrCreateShader()
        {
            if (s_Shader != null)
            {
                return s_Shader;
            }

            Shader shader;
            try
            {
                // AssetImportContext不要の単純オーバーロード。ディスクへ.shaderとして
                // 書き出さない、メモリ上のみのShaderオブジェクトを返す
                // （VFXGraphのプレビュー生成で実際に使われているのと同じ用法）。
                shader = ShaderUtil.CreateShaderAsset(OrthoPreviewShaderSource.Source);
            }
            catch (Exception ex)
            {
                Debug.LogWarning(
                    "[Omni] Orthographicシーンプレビュー用シェーダーの生成中に例外が発生しました。" +
                    $"ワープ後コピーの描画はスキップされます: {ex.Message}");
                return null;
            }

            if (shader == null)
            {
                Debug.LogWarning(
                    "[Omni] Orthographicシーンプレビュー用シェーダーの生成に失敗しました" +
                    "（ShaderUtil.CreateShaderAssetがnullを返しました）。ワープ後コピーの" +
                    "描画はスキップされます。");
                return null;
            }

            shader.hideFlags = HideFlags.HideAndDontSave;

            if (ShaderUtil.ShaderHasError(shader))
            {
                LogCompileErrors(shader);
                return null;
            }

            s_Shader = shader;
            return s_Shader;
        }

        private static void LogCompileErrors(Shader shader)
        {
            var sb = new StringBuilder();
            sb.AppendLine(
                "[Omni] Orthographicシーンプレビュー用シェーダーのコンパイルに失敗しました。" +
                "ワープ後コピーの描画はスキップされます。");

            ShaderMessage[] messages = ShaderUtil.GetShaderMessages(shader);
            for (int i = 0; i < messages.Length; i++)
            {
                if (messages[i].severity != ShaderCompilerMessageSeverity.Error)
                {
                    continue;
                }

                sb.AppendLine($"  L{messages[i].line}: {messages[i].message}");
            }

            Debug.LogWarning(sb.ToString());
        }
    }
}
