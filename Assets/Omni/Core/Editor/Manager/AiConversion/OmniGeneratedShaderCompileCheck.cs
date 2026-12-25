using System;
using System.Collections.Generic;
using Omni.Converter;
using UnityEditor;
using UnityEditor.Rendering;
using UnityEngine;
using UnityEngine.Rendering;

namespace Omni.Editor.Manager.AiConversion
{
    /// <summary>
    /// 生成した Shader がコンパイルできるかを2段で確かめます（機械判定の J6／G4）。
    /// <list type="number">
    /// <item>1段目: Unity が取り込んだ結果（<see cref="ShaderUtil.ShaderHasError"/> と <see cref="ShaderUtil.GetShaderMessages"/>）。
    /// <see cref="OmniShaderErrorChecker"/> と同じ見方です。</item>
    /// <item>2段目: 1段目を通ったとき、URP が使う SubShader の全 Pass を、既定の keyword（指定なし）で頂点・フラグメントの両段を
    /// コンパイルします（<see cref="ShaderData.Pass.CompileVariant"/>）。取り込みだけでは見えない、Pass 単位のエラーを拾います。</item>
    /// </list>
    /// 内部 API の反射は使いません。大きな Shader では数十秒かかり得るため、中断できる進捗バーを出します。
    /// <b>GUI の描画中に呼んではいけません。</b>呼び出し側は結果を覚えて使い回してください。
    /// </summary>
    internal static class OmniGeneratedShaderCompileCheck
    {
        internal enum Outcome
        {
            Passed,
            Failed,

            /// <summary>利用者が進捗バーで中断した。合否は不明なので、失敗として保存しないでください。</summary>
            Cancelled,
        }

        internal sealed class Result
        {
            internal Outcome Outcome;
            internal readonly List<OmniJudgeCompileMessage> Messages = new List<OmniJudgeCompileMessage>();

            /// <summary>2段目でコンパイルした（Pass, 段）の数。</summary>
            internal int CompiledStages;

            internal bool Passed => Outcome == Outcome.Passed;
            internal bool Cancelled => Outcome == Outcome.Cancelled;
        }

        /// <summary>
        /// Shader をコンパイルします。
        /// </summary>
        /// <param name="shader">生成した Shader（元の Shader ではありません）。</param>
        /// <param name="showProgress">中断できる進捗バーを出すか。バッチモードでは出しません。</param>
        /// <param name="isCancelled">各段の前に呼び、真なら中断します（進捗バーの中断と同じ扱い）。null なら使いません。</param>
        internal static Result Run(Shader shader, bool showProgress = true, string title = null, Func<bool> isCancelled = null)
        {
            var result = new Result { Outcome = Outcome.Passed };
            if (shader == null)
            {
                Fail(result, string.Empty, "import", "Shader として読み込めません。", 0);
                return result;
            }

            // 1段目: 取り込み結果。
            if (ShaderUtil.ShaderHasError(shader))
            {
                bool added = false;
                ShaderMessage[] messages = ShaderUtil.GetShaderMessages(shader);
                for (int i = 0; i < messages.Length; i++)
                {
                    if (messages[i].severity != ShaderCompilerMessageSeverity.Error) continue;
                    Fail(result, string.Empty, "import", messages[i].message, messages[i].line);
                    added = true;
                }

                if (!added) Fail(result, string.Empty, "import", "コンパイルエラーがあります（詳細なメッセージはありません）。", 0);
                return result;
            }

            if (!shader.isSupported)
            {
                Fail(result, string.Empty, "import", "この環境では使えない Shader です（isSupported が偽）。", 0);
                return result;
            }

            // 2段目: URP の SubShader の全 Pass。
            if (!OmniUrpSubshader.TryGetIndex(shader, out int subshaderIndex))
            {
                Fail(result, string.Empty, "subshader", "URP が使う SubShader が見つかりません。", 0);
                return result;
            }

            ShaderData data = ShaderUtil.GetShaderData(shader);
            ShaderData.Subshader subshader = data.GetSubshader(subshaderIndex);
            ShaderCompilerPlatform platform = ToCompilerPlatform(SystemInfo.graphicsDeviceType, out BuildTarget target);
            bool progress = showProgress && !Application.isBatchMode;
            string barTitle = string.IsNullOrEmpty(title) ? "Omni: Shader のコンパイル検査" : title;
            ShaderType[] stages = { ShaderType.Vertex, ShaderType.Fragment };
            int total = subshader.PassCount * stages.Length;
            int done = 0;
            try
            {
                for (int passIndex = 0; passIndex < subshader.PassCount; passIndex++)
                {
                    ShaderData.Pass pass = subshader.GetPass(passIndex);
                    foreach (ShaderType stage in stages)
                    {
                        bool cancelled = isCancelled != null && isCancelled();
                        if (!cancelled && progress)
                        {
                            cancelled = EditorUtility.DisplayCancelableProgressBar(
                                barTitle, shader.name + " / " + pass.Name + " (" + stage + ")",
                                total == 0 ? 1f : (float)done / total);
                        }

                        if (cancelled)
                        {
                            result.Outcome = Outcome.Cancelled;
                            result.Messages.Clear();
                            return result;
                        }

                        done++;
                        if (!pass.HasShaderStage(stage)) continue;
                        ShaderData.VariantCompileInfo info = pass.CompileVariant(stage, new string[0], platform, target);
                        result.CompiledStages++;
                        if (info.Success) continue;
                        bool added = false;
                        foreach (ShaderMessage message in info.Messages)
                        {
                            if (message.severity != ShaderCompilerMessageSeverity.Error) continue;
                            Fail(result, pass.Name, stage.ToString(), message.message, message.line);
                            added = true;
                        }

                        if (!added) Fail(result, pass.Name, stage.ToString(), "コンパイルに失敗しました（詳細なメッセージはありません）。", 0);
                    }
                }
            }
            finally
            {
                if (progress) EditorUtility.ClearProgressBar();
            }

            return result;
        }

        private static void Fail(Result result, string pass, string stage, string message, int line)
        {
            result.Outcome = Outcome.Failed;
            result.Messages.Add(new OmniJudgeCompileMessage { pass = pass, stage = stage, message = message, line = line });
        }

        /// <summary>現在のグラフィックス API に合うコンパイラのプラットフォームとビルドターゲットです。</summary>
        internal static ShaderCompilerPlatform ToCompilerPlatform(GraphicsDeviceType device, out BuildTarget target)
        {
            switch (device)
            {
                case GraphicsDeviceType.Vulkan:
                    target = EditorUserBuildSettings.activeBuildTarget;
                    return ShaderCompilerPlatform.Vulkan;
                case GraphicsDeviceType.Metal:
                    target = BuildTarget.StandaloneOSX;
                    return ShaderCompilerPlatform.Metal;
                case GraphicsDeviceType.OpenGLCore:
                    target = EditorUserBuildSettings.activeBuildTarget;
                    return ShaderCompilerPlatform.OpenGLCore;
                case GraphicsDeviceType.Direct3D11:
                    target = BuildTarget.StandaloneWindows64;
                    return ShaderCompilerPlatform.D3D11;
                default:
                    // ShaderCompilerPlatform.D3D は Direct3D 11 用です。Direct3D 12 の Editor で使うと、
                    // 正しい Shader でも、メッセージなしで失敗することがあります（Unity 6000.7.1f1）。
                    target = BuildTarget.StandaloneWindows64;
                    return ShaderCompilerPlatform.D3D12;
            }
        }
    }
}
