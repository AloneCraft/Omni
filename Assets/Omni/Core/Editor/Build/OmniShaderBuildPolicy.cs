using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Omni.Converter;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEditor.Rendering;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace Omni.Editor.Build
{
    /// <summary>Player Buildで必須となるURP Shader stripping設定を検証します。</summary>
    internal static class OmniShaderBuildPolicy
    {
        private const string EntitiesGraphicsPackageName = "com.unity.entities.graphics";

        /// <summary>未使用variantのStrip設定値をBuild可否へ変換します。</summary>
        internal static bool TryValidateStripSetting(bool stripUnusedVariants, out string reason)
        {
            reason = string.Empty;
            if (stripUnusedVariants)
            {
                return true;
            }

            reason =
                "URP Global Settings の Strip Unused Variants が無効です。" +
                "大量のShader variantをコンパイルしないようPlayer Buildを中止しました。";
            return false;
        }

        /// <summary>現在のURP Global Settingsを公開APIから取得して検証します。</summary>
        internal static bool TryValidateCurrentSettings(out string reason)
        {
            URPShaderStrippingSetting settings =
                GraphicsSettings.GetRenderPipelineSettings<URPShaderStrippingSetting>();
            if (settings == null)
            {
                reason = "URP Shader Stripping Settingsが見つかりません。";
                return false;
            }

            return TryValidateStripSetting(settings.stripUnusedVariants, out reason);
        }

        /// <summary>
        /// BatchRendererGroup Variantsの設定値をBuild可否へ変換します。Scene BRGのsidecar Shaderは
        /// DOTS_INSTANCING_ONのvariantを使うので、除かれる設定のままではPlayerで物体が描かれません。
        /// </summary>
        internal static bool TryValidateBrgStrippingSetting(
            BatchRendererGroupStrippingMode mode,
            bool entitiesGraphicsInstalled,
            out string reason)
        {
            reason = string.Empty;
            if (mode == BatchRendererGroupStrippingMode.KeepAll)
            {
                return true;
            }
            if (mode == BatchRendererGroupStrippingMode.KeepIfEntitiesGraphics && entitiesGraphicsInstalled)
            {
                return true;
            }

            reason =
                $"Graphics 設定の BatchRendererGroup Variants が「{mode}」で、BRG の variant が Player から除かれます。" +
                "Scene BRG の Shader（DOTS_INSTANCING_ON の variant）が空になり、Forward+ で物体が描かれないため" +
                "Player Build を中止しました。" +
                "Project Settings > Graphics の BatchRendererGroup Variants を「Keep All」にしてください。";
            return false;
        }

        /// <summary>現在のBatchRendererGroup Variants設定とEntities Graphicsの有無を取得して検証します。</summary>
        internal static bool TryValidateCurrentBrgStripping(out string reason)
        {
            bool entitiesGraphicsInstalled = false;
            foreach (UnityEditor.PackageManager.PackageInfo package in
                UnityEditor.PackageManager.PackageInfo.GetAllRegisteredPackages())
            {
                if (package.name == EntitiesGraphicsPackageName)
                {
                    entitiesGraphicsInstalled = true;
                    break;
                }
            }

            return TryValidateBrgStrippingSetting(
                EditorGraphicsSettings.batchRendererGroupShaderStrippingMode,
                entitiesGraphicsInstalled,
                out reason);
        }

        internal static bool TryValidateNoDiagnosticState(out string reason)
        {
            var diagnostics=new List<string>();
            var seen=new HashSet<string>();
            foreach(OmniMaterialCopies.Copy copy in OmniMaterialCopies.Enumerate(OmniMaterialCopies.Kind.Diagnostic))
            {
                OmniMaterialShaderSwitchService.TryGetDiagnosticReplacement(
                    copy.Material,out Material original,out Shader originalShader,out string failureReason);
                diagnostics.Add(
                    $"元Shader={(originalShader!=null?originalShader.name:"<missing>")}; "+
                    $"理由={failureReason}; Material="+(original!=null
                        ?AssetDatabase.GetAssetPath(original)+" ("+original.name+")"
                        :AssetDatabase.GetAssetPath(copy.Material)));
                seen.Add(AssetDatabase.GetAssetPath(copy.Material));
            }

            foreach(EditorBuildSettingsScene scene in EditorBuildSettings.scenes)
            {
                if(!scene.enabled||string.IsNullOrEmpty(scene.path))
                    continue;
                string[] dependencies=AssetDatabase.GetDependencies(scene.path,true);
                for(int index=0;index<dependencies.Length;index++)
                {
                    Material material=AssetDatabase.LoadAssetAtPath<Material>(dependencies[index]);
                    if(material==null||material.shader==null||
                        material.shader.name!=OmniMaterialShaderSwitchService.DiagnosticShaderName||
                        !seen.Add(dependencies[index]))
                        continue;
                    diagnostics.Add(
                        $"Build Scene診断Material={dependencies[index]}; "+
                        "元Shader=<不明>; 理由=未復元の診断Shader参照");
                }
            }

            if(diagnostics.Count==0)
            {
                reason=string.Empty;
                return true;
            }
            var builder=new StringBuilder(
                "変換エラーの診断表示が未復元のためPlayer Buildを中止しました。"+
                "「標準レンダリング」で元に戻してください。\n");
            for(int index=0;index<diagnostics.Count;index++)
                builder.Append("  ・").AppendLine(diagnostics[index]);
            reason=builder.ToString();
            return false;
        }
    }

    /// <summary>URP stripping後のShader variant数をBuild単位で集計します。</summary>
    internal sealed class OmniShaderVariantBudget
    {
        // 実測: 球6個の場面で13,824件・累計65,399件、URPの見本4場面で23,040件・累計148,668件（URP 17.7、D3D12）。
        // 普通の設定では止めず、設定の誤りで桁が変わるほど増えたときだけ止めます。
        internal const int PerStageLimit = 65536;
        internal const int TotalLimit = 500000;

        internal int TotalVariantCount { get; private set; }

        /// <summary>新しいBuild開始時に累計を破棄します。</summary>
        internal void Reset()
        {
            TotalVariantCount = 0;
        }

        /// <summary>一つのShader/Pass/Stageを累計へ追加できるか検証します。</summary>
        internal bool TryAdd(
            string shaderName,
            string passName,
            string stageName,
            int variantCount,
            BuildTarget target,
            out string reason)
        {
            reason = string.Empty;
            string count = variantCount.ToString("N0", CultureInfo.InvariantCulture);
            if (variantCount > PerStageLimit)
            {
                reason =
                    $"Shader variant上限超過: shader={shaderName}, pass={passName}, " +
                    $"stage={stageName}, variants={count}, limit={PerStageLimit:N0}, " +
                    $"target={target}.";
                return false;
            }

            long total = (long)TotalVariantCount + variantCount;
            if (total > TotalLimit)
            {
                reason =
                    $"Shader variant累計上限超過: shader={shaderName}, pass={passName}, " +
                    $"stage={stageName}, total={total.ToString("N0", CultureInfo.InvariantCulture)}, " +
                    $"limit={TotalLimit:N0}, target={target}.";
                return false;
            }

            TotalVariantCount = (int)total;
            return true;
        }
    }

    /// <summary>
    /// 対数描画または標準描画で Scene BRG を選んだビルドの Strip 設定と variant 予算を検証します。
    /// Scene BRG を含まない標準 Player では検証も集計もしません。
    /// </summary>
    internal sealed class OmniShaderBuildGuard :
        IPreprocessBuildWithReport,
        IPostprocessBuildWithReport,
        IPreprocessShaders
    {
        private static readonly OmniShaderVariantBudget Budget = new();
        private static bool s_BuildActive;
        private static bool s_BuildInScope;
        private static BuildTarget s_BuildTarget;
        private static OmniBrgDirectDrawShaderPolicy s_DirectDrawPolicy;
        private static int s_DirectDrawVariantsRemoved;

        // URPのShader stripperより後で、最終的に残ったvariantだけを数えます。
        public int callbackOrder => int.MaxValue;

        /// <summary>Shader列挙前に必須設定を検証して集計を初期化します。</summary>
        public void OnPreprocessBuild(BuildReport report)
        {
            Budget.Reset();
            s_DirectDrawPolicy = null;
            s_DirectDrawVariantsRemoved = 0;
            s_BuildActive = false;
            s_BuildInScope = false;
            s_BuildTarget = report.summary.platform;
            if (Omni.Editor.State.OmniEditorSettings.SkipSceneBrgBuild(report))
            {
                return;
            }

            s_BuildInScope = true;
            if (!OmniShaderBuildPolicy.TryValidateCurrentSettings(out string reason))
            {
                throw new BuildFailedException(reason);
            }
            if(!OmniShaderBuildPolicy.TryValidateNoDiagnosticState(out reason))
            {
                throw new BuildFailedException(reason);
            }
            if (!OmniShaderBuildPolicy.TryValidateCurrentBrgStripping(out reason))
            {
                throw new BuildFailedException(reason);
            }

            var manifest = AssetDatabase.LoadAssetAtPath<Omni.BatchRendering.RadialBrgMaterialManifest>(
                "Assets/Radial/BRG/Editor/RadialBrgMaterialManifest.asset");
            s_DirectDrawPolicy = OmniBrgDirectDrawShaderPolicy.FromEntries(manifest != null ? manifest.Entries : null);
            s_DirectDrawPolicy.ReimportKnownFailures();
            s_BuildActive = true;
        }

        /// <summary>Build終了時に次回へ状態を持ち越さないよう解除します。</summary>
        public void OnPostprocessBuild(BuildReport report)
        {
            s_BuildActive = false;
            s_DirectDrawPolicy = null;
            if (!s_BuildInScope)
            {
                return;
            }

            s_BuildInScope = false;
            Debug.Log(
                $"[Omni][Shader Build Guard] accepted variants={Budget.TotalVariantCount:N0}, " +
                $"target={report.summary.platform}, DirectDraw DOTS excluded={s_DirectDrawVariantsRemoved:N0}.");
        }

        /// <summary>URP stripping後の各Shader snippetを上限と照合します。</summary>
        public void OnProcessShader(
            Shader shader,
            ShaderSnippetData snippet,
            IList<ShaderCompilerData> data)
        {
            if (!s_BuildActive || !BuildPipeline.isBuildingPlayer)
            {
                return;
            }

            s_DirectDrawVariantsRemoved += s_DirectDrawPolicy?.Strip(shader, data) ?? 0;
            string shaderName = shader != null ? shader.name : "<null>";
            string passName = string.IsNullOrEmpty(snippet.passName)
                ? snippet.passType.ToString()
                : snippet.passName;
            if (!Budget.TryAdd(
                    shaderName,
                    passName,
                    snippet.shaderType.ToString(),
                    data?.Count ?? 0,
                    s_BuildTarget,
                    out string reason))
            {
                s_BuildActive = false;
                throw new BuildFailedException(reason);
            }
        }
    }
}
