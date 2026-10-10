using System;
using System.Text;
using Omni.Localization;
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
    /// 生成は初回アクセス時のみ（毎フレーム再生成しない）。失敗時は1秒おきに再試行します
    /// （初回コンパイルのタイミング依存の一時的失敗から自動復帰するため）。Domain Reload後は
    /// staticフィールドがリセットされるため、次回アクセスで自動的に再生成されます。
    /// </para>
    /// </summary>
    internal static class OrthoPreviewShaderProvider
    {
        // 生成失敗を永久にキャッシュせず、このクールダウンを空けて再試行する。
        // シェーダーコンパイルがEditorの初回タイミングで一時的に間に合わない場合があり
        // （実機で、対数グリッドを一度も無効化せずOrthographicへ入った直後に描画されず、
        // チェックボックスをOFF→ONし直すと描画される、という再試行依存の症状が確認された）、
        // 永久にnullを返し続けると復帰できない。かといって毎フレーム再試行すると、
        // 本当にシェーダーが壊れている場合にCPUを浪費し続けるため、間隔を空ける。
        private const double RetryCooldownSeconds = 1.0;

        private static Shader s_Shader;
        private static Material s_Material;
        private static bool s_CreationFailed;
        private static double s_LastAttemptTime = double.NegativeInfinity;

        /// <summary>
        /// ワープ後プレビュー用のMaterialを返します。生成に失敗している場合は<c>null</c>
        /// （呼び出し側は描画をスキップしてください）。失敗時は<see cref="RetryCooldownSeconds"/>
        /// おきに再試行します。
        /// </summary>
        internal static Material GetOrCreateMaterial()
        {
            if (s_Material != null)
            {
                return s_Material;
            }

            if (s_CreationFailed)
            {
                double elapsed = EditorApplication.timeSinceStartup - s_LastAttemptTime;
                if (elapsed < RetryCooldownSeconds)
                {
                    return null;
                }
            }

            s_LastAttemptTime = EditorApplication.timeSinceStartup;
            Shader shader = GetOrCreateShader();
            if (shader == null)
            {
                s_CreationFailed = true;
                return null;
            }

            s_CreationFailed = false;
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
                Debug.LogWarning(OmniL10n.Tr(
                    "[Omni] An exception occurred while generating the Orthographic scene preview " +
                    "shader. The post-warp copy will not be rendered: {0}", ex.Message));
                return null;
            }

            if (shader == null)
            {
                Debug.LogWarning(OmniL10n.Tr(
                    "[Omni] Failed to generate the Orthographic scene preview shader " +
                    "(ShaderUtil.CreateShaderAsset returned null). The post-warp copy will not be " +
                    "rendered."));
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
            sb.AppendLine(OmniL10n.Tr(
                "[Omni] Failed to compile the Orthographic scene preview shader. The post-warp copy " +
                "will not be rendered."));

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
