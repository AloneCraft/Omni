using System;
using System.IO;
using Omni.Converter.Guarantees;
using Omni.Localization;
using UnityEditor;
using UnityEngine;

namespace Omni.Converter
{
    /// <summary>
    /// 元MaterialからRadial ShaderとRadial Materialを確保する共通Editorサービスです。
    /// Manager UIとScene BRGの双方が同じ生成順序を利用し、検証だけの呼び出しとは分離します。
    /// </summary>
    public static class RadialMaterialPreparationService
    {
        private static Func<string, string> s_ShaderGenerator;
        private static Func<string, bool> s_ShaderPatchExclusion;
        private static Func<string, bool> s_ShaderStaleness;

        /// <summary>全描画Passが変換不要であることを解析する上位パッチャの判定を登録します。</summary>
        public static void RegisterShaderPatchExclusion(Func<string, bool> exclusion)
        {
            s_ShaderPatchExclusion = exclusion;
        }

        /// <summary>元の.shaderのパスを受け、対数版が今の元と合っていなければtrueを返す判定を登録します。</summary>
        public static void RegisterShaderStaleness(Func<string, bool> staleness)
        {
            s_ShaderStaleness = staleness;
        }

        /// <summary>名前ではなく、登録済みのPass解析が変換不要を証明した場合だけtrueです。</summary>
        public static bool IsShaderPatchExcluded(Shader shader)
        {
            return shader != null && s_ShaderPatchExclusion != null &&
                s_ShaderPatchExclusion(AssetDatabase.GetAssetPath(shader));
        }
        // 現在の変換規則で作り直した、保証表の対象の元の資産パス。Editorのセッション（ドメイン）ごとに1回だけ行い、
        // 生成に成功したときだけ足します（失敗した元を作り直し済みと数えると、古い生成物がそのまま使われるため）。
        private static readonly System.Collections.Generic.HashSet<string> s_RefreshedStandardSources =
            new System.Collections.Generic.HashSet<string>(StringComparer.Ordinal);

        /// <summary>
        /// 上位のShaderパッチャを登録します。ConverterからManager assemblyを参照しないための
        /// 依存性逆転境界で、Unity domain reloadごとにManagerが登録します。
        /// </summary>
        /// <param name="generator">元ShaderのAsset pathを受け、生成先pathを返す関数です。</param>
        public static void RegisterShaderGenerator(Func<string, string> generator)
        {
            s_ShaderGenerator = generator;
        }

        // 生成器が直前に失敗したときの元のパスと理由です（生成器の戻り値はパスだけなので、理由はここで受け取ります）。
        private static string s_FailedGenerationSource;
        private static string s_FailedGenerationReason;
        internal static event Action<string, string> ShaderGenerationFailed;

        /// <summary>
        /// 生成器が、元の Shader を変換できなかった理由を知らせます（Console の <c>[OmniShaderGen]</c> と同じ理由）。
        /// 直後の「生成に失敗」の理由に付け、切替の結果と Omni Manager に原因と直し方を出すために使います。
        /// </summary>
        internal static void RecordShaderGenerationFailure(string shaderPath, string reason)
        {
            s_FailedGenerationSource = shaderPath;
            s_FailedGenerationReason = reason;
        }

        /// <summary>直前の生成の失敗の記録を消します（自作 Shader の機械判定が、生成の直前に呼びます）。</summary>
        internal static void ClearShaderGenerationFailure()
        {
            s_FailedGenerationSource = null;
            s_FailedGenerationReason = null;
        }

        /// <summary>
        /// 直前の生成が、この元の Shader で失敗していたときの理由を返します
        /// （自作 Shader の機械判定が、生成の失敗の理由を結果に残すために読みます）。記録が無ければ false です。
        /// </summary>
        internal static bool TryGetShaderGenerationFailure(string shaderPath, out string reason)
        {
            reason = null;
            if (!string.Equals(s_FailedGenerationSource, shaderPath, StringComparison.Ordinal) ||
                string.IsNullOrEmpty(s_FailedGenerationReason))
                return false;
            reason = s_FailedGenerationReason;
            return true;
        }

        // 生成器を呼んで、失敗したら理由つきの文を返します（成功なら生成先のパス、reason は空）。
        private static string Generate(string shaderPath, out string reason)
        {
            s_FailedGenerationSource = null;
            s_FailedGenerationReason = null;
            string generated = s_ShaderGenerator(shaderPath);
            if (!string.IsNullOrEmpty(generated))
            {
                reason = string.Empty;
                return generated;
            }

            // 1行に収めます（Scene BRG の通知などは理由の最初の行だけを出すため）。
            reason = "Radial Shader generation failed: " + shaderPath;
            if (string.Equals(s_FailedGenerationSource, shaderPath, StringComparison.Ordinal) &&
                !string.IsNullOrEmpty(s_FailedGenerationReason))
            {
                reason += " — " + s_FailedGenerationReason.Replace("\r", string.Empty).Replace('\n', ' ');
            }
            else if (IsRecordedUnconvertible(shaderPath, out string unconvertible))
            {
                reason += " — " + unconvertible.Replace("\r", string.Empty).Replace('\n', ' ');
            }
            else
            {
                reason += " " + OmniL10n.Tr("(see the Console for the cause)");
            }

            ShaderGenerationFailed?.Invoke(shaderPath, reason);
            return null;
        }

        /// <summary>
        /// 元Materialに対応するRadial Materialを、Shader生成後に確保します。
        /// </summary>
        /// <param name="source">SceneまたはManagerが保持する永続元Materialです。</param>
        /// <param name="regenerateShader">既存Shaderも現在のパッチャで更新する場合はtrueです。</param>
        /// <param name="generated">確保済みRadial Materialです。元からRadialの場合はsource自身です。</param>
        /// <param name="changed">生成物の作成、移行、または再生成を行った場合はtrueです。</param>
        /// <param name="reason">失敗時の一次原因です。</param>
        /// <returns>Radial契約を満たすMaterialを確保できた場合はtrueです。</returns>
        public static bool TryEnsure(
            Material source,
            bool regenerateShader,
            out Material generated,
            out bool changed,
            out string reason)
        {
            generated = null;
            changed = false;
            reason = string.Empty;
            if (source == null || source.shader == null)
            {
                reason = "Source Material or Shader is missing.";
                return false;
            }

            bool sourceIsRadialDecal = IsGeneratedRadialDecal(source.shader, out reason);
            if (!string.IsNullOrEmpty(reason))
            {
                return false;
            }

            if (OmniShaderCatalogResolver.TryResolveSource(
                    source.shader,out _,out _))
            {
                generated = source;
                return true;
            }

            if (OmniShaderCatalogResolver.TryResolveConflictingOmniName(
                    source.shader,out _,out Shader expectedOmniShader))
            {
                reason = "Material references a non-canonical Shader with a shipped Omni name: " +
                    AssetDatabase.GetAssetPath(source.shader) + " (expected " +
                    AssetDatabase.GetAssetPath(expectedOmniShader) + ").";
                return false;
            }

            if (RadialMaterialContract.DeclaresRadialTransform(source) ||
                sourceIsRadialDecal)
            {
                generated = source;
                return true;
            }

            string sourcePath = AssetDatabase.GetAssetPath(source);
            string shaderPath = AssetDatabase.GetAssetPath(source.shader);
            if (!EditorUtility.IsPersistent(source) ||
                string.IsNullOrEmpty(sourcePath) ||
                string.IsNullOrEmpty(shaderPath))
            {
                reason = $"Radial generation requires persistent source assets: {source.name}";
                return false;
            }

            string destination =
                RadialMaterialConverter.GetOmniMaterialOutputPath(source);
            if (string.IsNullOrEmpty(destination))
            {
                reason = $"Radial Material output path is unavailable: {sourcePath}";
                return false;
            }

            Material existingDestination =
                AssetDatabase.LoadAssetAtPath<Material>(destination);
            bool destinationExisted = existingDestination != null;
            if (!OmniGuidManifest.TryPrepareGeneratedPathForSource(
                    destination,
                    source,
                    out bool migrated,
                    out reason))
            {
                return false;
            }
            changed |= migrated;

            if (!TryResolveRadialShaderInternal(
                    source.shader,true,regenerateShader,out Shader radialShader,
                    out bool shaderChanged,out _,out reason))
            {
                return false;
            }
            changed|=shaderChanged;

            bool destinationShaderChanged =
                existingDestination != null && existingDestination.shader != radialShader;
            generated = RadialMaterialConverter.ConvertMaterial(source, radialShader);
            bool generatedIsRadialDecal = IsGeneratedRadialDecal(
                generated != null ? generated.shader : null, out reason);
            if (generated == null || generated.shader == null ||
                generated.shader != radialShader ||
                !generated.shader.isSupported ||
                !string.IsNullOrEmpty(reason) ||
                (!RadialMaterialContract.DeclaresRadialTransform(generated) &&
                 !generatedIsRadialDecal))
            {
                if (string.IsNullOrEmpty(reason))
                    reason = $"Generated Radial Material is invalid: {destination}";
                generated = null;
                return false;
            }

            changed |= !destinationExisted || destinationShaderChanged;
            return true;
        }

        /// <summary>
        /// 元Materialを描くRadial Shaderだけを確保します。Radial Materialの写し（<c>Assets/Radial/Project</c> など）は作りません。
        /// <para>
        /// Scene BRGのsidecarは元Materialの値を写し、ShaderだけをRadial ShaderのBRG版にするので、写しを使いません。
        /// 以前のScene BRGは<see cref="TryEnsure"/>で写しを作り、そのShaderを読んでいました。対数への切替は元Materialの
        /// Shaderを直接差し替えるので写しを作らず、標準へ戻した直後の自動準備だけが全Materialの写しを1件ずつ作って
        /// 取り込んでいました（URP 3DサンプルのTerminalでRefresh 71回、34.6秒）。
        /// </para>
        /// </summary>
        /// <param name="source">SceneまたはManagerが保持する永続元Materialです。</param>
        /// <param name="radialShader">元MaterialのRadial Shaderです。元からRadialならそのShaderです。</param>
        /// <param name="changed">Shaderを生成した場合はtrueです。</param>
        /// <param name="generationFailed">
        /// 生成器を呼んで出力が無かった場合はtrueです。同じ元Shaderと同じ変換器では同じ結果になります
        /// （生成器はそのたびにConsoleへ理由を出すので、自動の呼出し側が同じ入力で繰り返さないための印です）。
        /// </param>
        /// <param name="reason">失敗時の一次原因です。</param>
        /// <returns>Radial契約を満たすShaderを確保できた場合はtrueです。</returns>
        public static bool TryEnsureRadialShader(
            Material source,
            out Shader radialShader,
            out bool changed,
            out bool generationFailed,
            out string reason)
        {
            radialShader = null;
            changed = false;
            generationFailed = false;
            reason = string.Empty;
            if (source == null || source.shader == null)
            {
                reason = "Source Material or Shader is missing.";
                return false;
            }

            // 判定の順序と条件は TryEnsure と同じです（写しを作るかどうかだけが違います）。
            bool sourceIsRadialDecal = IsGeneratedRadialDecal(source.shader, out reason);
            if (!string.IsNullOrEmpty(reason))
            {
                return false;
            }

            if (OmniShaderCatalogResolver.TryResolveSource(
                    source.shader,out _,out _))
            {
                radialShader = source.shader;
                return true;
            }

            if (OmniShaderCatalogResolver.TryResolveConflictingOmniName(
                    source.shader,out _,out Shader expectedOmniShader))
            {
                reason = "Material references a non-canonical Shader with a shipped Omni name: " +
                    AssetDatabase.GetAssetPath(source.shader) + " (expected " +
                    AssetDatabase.GetAssetPath(expectedOmniShader) + ").";
                return false;
            }

            if (RadialMaterialContract.DeclaresRadialTransform(source) ||
                sourceIsRadialDecal)
            {
                radialShader = source.shader;
                return true;
            }

            string sourcePath = AssetDatabase.GetAssetPath(source);
            string shaderPath = AssetDatabase.GetAssetPath(source.shader);
            if (!EditorUtility.IsPersistent(source) ||
                string.IsNullOrEmpty(sourcePath) ||
                string.IsNullOrEmpty(shaderPath))
            {
                reason = $"Radial generation requires persistent source assets: {source.name}";
                return false;
            }

            if (!TryResolveRadialShaderInternal(
                    source.shader,true,false,out radialShader,
                    out changed,out generationFailed,out reason))
            {
                radialShader = null;
                return false;
            }

            bool radialIsDecal = IsGeneratedRadialDecal(radialShader, out reason);
            if (radialShader == null ||
                !radialShader.isSupported ||
                !string.IsNullOrEmpty(reason) ||
                (!RadialMaterialContract.DeclaresRadialTransform(radialShader) && !radialIsDecal))
            {
                if (string.IsNullOrEmpty(reason))
                    reason = "Generated Radial Shader is invalid: " +
                        (radialShader != null ? AssetDatabase.GetAssetPath(radialShader) : "<missing>") +
                        " (source " + shaderPath + ")";
                radialShader = null;
                return false;
            }

            return true;
        }

        /// <summary>
        /// 標準URPのShader（手書き、Terrainの閉包、Decal Graph）は、利用者の環境に生成した対数版（OmniShaderCatalogResolver）から、
        /// それ以外（Shader Graph、ユーザーShader）は明示的な生成器から、置換先を解決します。生成は<paramref name="allowUserGeneration"/>が
        /// trueのとき（対数への切替の準備の段）だけ行います。
        /// </summary>
        public static bool TryResolveRadialShader(
            Shader source,bool allowUserGeneration,out Shader radialShader,
            out bool changed,out string reason)
        {
            return TryResolveRadialShaderInternal(
                source,allowUserGeneration,false,out radialShader,out changed,out _,out reason);
        }

        /// <summary>
        /// <see cref="TryResolveRadialShader"/> と同じ解決ですが、利用者の.shaderの対数版が古ければ使いません。<paramref name="allowGeneration"/>
        /// なら作り直し、そうでなければfalseを返します（何も書きません）。標準URPのShaderと保証表の対象は、上の解決が作り直すので調べません。
        /// </summary>
        internal static bool TryResolveCurrentRadialShader(
            Shader source,bool allowGeneration,out Shader radialShader,out string reason)
        {
            bool stale=false;
            if(source!=null&&s_ShaderStaleness!=null&&
               !OmniShaderCatalogResolver.TryGetRegisteredSourcePath(source,out _))
            {
                Shader conversionSource=
                    OmniRadialShaderSubstitutes.TryGetSubstitute(source,out Shader substitute,out _)?substitute:source;
                string path=AssetDatabase.GetAssetPath(conversionSource);
                stale=!OmniConversionRuleRegistry.TryClassify(path,out _)&&s_ShaderStaleness(path);
            }

            if(stale&&!allowGeneration)
            {
                radialShader=null;
                reason="Generated Radial Shader is missing or out of date: "+AssetDatabase.GetAssetPath(source);
                return false;
            }

            return TryResolveRadialShaderInternal(
                source,allowGeneration,stale,out radialShader,out _,out _,out reason);
        }

        /// <param name="generationFailed">生成器を呼んで出力が無かったときtrueです。</param>
        private static bool TryResolveRadialShaderInternal(
            Shader source,bool allowUserGeneration,bool regenerateUserShader,
            out Shader radialShader,out bool changed,out bool generationFailed,out string reason)
        {
            radialShader=null;
            changed=false;
            generationFailed=false;
            reason=string.Empty;
            if(source==null)
            {
                reason="Source Shader is missing.";
                return false;
            }

            // 標準URP Shaderの生成物は、利用者の環境で作った追跡しないファイルなので、Omniの更新（変換規則の変更）の後に
            // 古いまま残ります。対数への切替の準備の段では、現在の変換規則で作り直します（内容が同じなら書き込みません）。
            // 作り直しに失敗したら、古い生成物では描かずに止めます（Fail Closed）。
            if(allowUserGeneration&&s_ShaderGenerator!=null&&
               OmniShaderCatalogResolver.TryGetRegisteredSourcePath(source,out string registeredSourcePath)&&
               NeedsRefresh(registeredSourcePath))
            {
                if(string.IsNullOrEmpty(Generate(registeredSourcePath,out string refreshFailure)))
                {
                    s_RefreshedStandardSources.Remove(registeredSourcePath);
                    // 単位（TerrainLitの閉包の4本）の仲間も外します（成功したときに全員を数えるのと対称にする）。
                    if(OmniConversionRuleRegistry.TryClassify(registeredSourcePath,out OmniConversionItem failedUnit))
                    {
                        foreach(string member in failedUnit.UnitSources)
                        {
                            s_RefreshedStandardSources.Remove(member);
                        }
                    }
                    generationFailed=true;
                    reason=refreshFailure;
                    return false;
                }
                s_RefreshedStandardSources.Add(registeredSourcePath);
                // TerrainLitの閉包は、どの1本から生成しても4本とも作り直し、門も4本ぶんの判定を記録します。残りの3本も
                // 作り直し済みと数えます（Player Buildの準備は17本を順に解決するので、数えないと同じ生成と指紋の計算を4回繰り返します）。
                if(OmniConversionRuleRegistry.TryClassify(registeredSourcePath,out OmniConversionItem unit))
                {
                    foreach(string member in unit.UnitSources)
                    {
                        s_RefreshedStandardSources.Add(member);
                    }
                }
            }

            if(OmniShaderCatalogResolver.TryResolve(source,out radialShader,out _))
            {
                if(IsRecordedUnconvertible(AssetDatabase.GetAssetPath(source),out reason))
                {
                    radialShader=null;
                    return false;
                }
                IsGeneratedRadialDecal(radialShader, out reason);
                if (!string.IsNullOrEmpty(reason))
                {
                    radialShader = null;
                    return false;
                }
                return true;
            }

            // 変換できないShaderに利用者が代わりのURP Shaderを登録していれば、そこからRadial版を作ります。
            // 元のShaderは検証を通さないまま残り、Materialを戻すときは元のShaderへ戻ります。
            Shader conversionSource=source;
            if(OmniRadialShaderSubstitutes.TryGetSubstitute(source,out Shader substitute,out string substituteReason))
            {
                conversionSource=substitute;
            }
            else if(!string.IsNullOrEmpty(substituteReason))
            {
                reason=substituteReason;
                return false;
            }
            else if(OmniTextMeshProText.IsSource(source))
            {
                // TextMesh Proの文字のShaderは変換せず、同じ計算を持つ同梱の対数用Shaderを使います。
                return OmniTextMeshProText.TryGetRadialShader(out radialShader,out reason);
            }

            string shaderPath=AssetDatabase.GetAssetPath(conversionSource);
            // 同梱カタログに無いShaderは、出どころ（プロジェクト・URP・ほかのパッケージ）によらず、
            // 対数への切替の準備の段（allowUserGeneration）でだけ利用者の環境に生成します。URPの手書きShaderは
            // 同梱カタログの製造と同じ変換規則で、HLSLのルートだけが利用者の環境になります（TerrainLitは4本の閉包）。

            string radialShaderPath=RadialMaterialConverter.GetOmniOutputPath(shaderPath);
            radialShader=LoadShader(radialShaderPath);
            // UPMの削除中に再importされたGraphは、同じGUIDのHLSLが復帰しても
            // 無効なShaderを返すことがあります。既存出力の照合でも、無効なままのGraphは使いません。
            bool invalidImportedGraph = radialShader != null &&
                radialShaderPath.EndsWith(".shadergraph", StringComparison.OrdinalIgnoreCase) &&
                !RadialMaterialConverter.TryValidateImportedShaderGraph(radialShaderPath, false, out _);
            // 旧い注入規約で生成されたDecal Graph（Radialのper-object propertyを宣言しない等）は
            // そのまま使わず、現行の注入器で作り直す。
            bool outdatedDecal=radialShader!=null&&
                (IsOutdatedGeneratedDecalGraph(radialShader)||IsOutdatedGeneratedFullscreenGraph(radialShader));
            // 保証表の対象の元（URP同梱のGraph 5本、TMPの原本）は、生成物があってもドメインに1回は現在の変換器で作り直し、
            // 判定を記録します（生成物があるだけでは、どの変換器で作ったかが分からないため）。
            bool classified=allowUserGeneration&&OmniConversionRuleRegistry.TryClassify(shaderPath,out _);
            bool refreshClassified=classified&&NeedsRefresh(shaderPath);
            if(regenerateUserShader||radialShader==null||invalidImportedGraph||outdatedDecal||refreshClassified)
            {
                if(!allowUserGeneration)
                {
                    reason="User Shader requires explicit generation before Material apply: "+
                        shaderPath;
                    return false;
                }
                if(s_ShaderGenerator==null)
                {
                    reason="User Shader generator is not registered: "+shaderPath;
                    return false;
                }

                string generatedShaderPath=Generate(shaderPath,out string generationFailure);
                if(string.IsNullOrEmpty(generatedShaderPath))
                {
                    s_RefreshedStandardSources.Remove(shaderPath);
                    generationFailed=true;
                    reason=generationFailure;
                    return false;
                }
                if(classified)
                {
                    s_RefreshedStandardSources.Add(shaderPath);
                }

                // ShaderGraph の通常生成器は、変更があった場合だけ同期 Import まで完了する。
                // ここで同じ Graph を ForceUpdate すると、内容不変でも BRG 描画中の
                // GPU 側 Shader 状態を破棄し得る。手書き Shader の既存契約は維持する。
                if (!generatedShaderPath.EndsWith(".shadergraph", StringComparison.OrdinalIgnoreCase))
                    AssetDatabase.ImportAsset(
                        generatedShaderPath,
                        ImportAssetOptions.ForceSynchronousImport|ImportAssetOptions.ForceUpdate);
                radialShader=LoadShader(generatedShaderPath);
                changed=true;
            }

            if(IsRecordedUnconvertible(shaderPath,out reason))
            {
                radialShader=null;
                return false;
            }

            if(radialShader==null)
            {
                reason="Generated Radial Shader is unavailable: "+radialShaderPath;
                return false;
            }

            IsGeneratedRadialDecal(radialShader, out reason);
            if (!string.IsNullOrEmpty(reason))
            {
                radialShader = null;
                return false;
            }

            return true;
        }

        /// <summary>
        /// このドメインで変換不能と判定した元なら、古い生成物を使わないよう理由を返します（生成しない経路でも同じ）。
        /// </summary>
        private static bool IsRecordedUnconvertible(string sourcePath,out string reason)
        {
            reason=string.Empty;
            if(string.IsNullOrEmpty(sourcePath)||
               !OmniConversionGuarantee.TryGetVerdict(sourcePath,out OmniConversionVerdict verdict)||
               verdict.kind!=OmniConversionVerdictKind.Unconvertible)
            {
                return false;
            }

            reason=OmniL10n.Tr(
                "{0} was recorded as unconvertible to logarithmic rendering; the previously generated Shader is not used. {1}",
                sourcePath,verdict.detail??string.Empty).TrimEnd();
            return true;
        }

        /// <summary>
        /// このドメインで、まだ現在の変換器で作り直していない（または作り直した後に、ShadersTab などの別の入口の生成で
        /// 変換不能と記録された）元なら true です。変換不能の記録があるときは、次の準備でも作り直しを試みます
        /// （作り直し済みの記録だけで止めたままにすると、ドメインを読み直すまで直せないため）。
        /// </summary>
        private static bool NeedsRefresh(string sourcePath)
        {
            return !s_RefreshedStandardSources.Contains(sourcePath)||IsRecordedUnconvertible(sourcePath,out _);
        }

        /// <summary>テストが、ドメインに1回の作り直しの記録を空にします。</summary>
        internal static void ResetRefreshedSourcesForTests()
        {
            s_RefreshedStandardSources.Clear();
        }

        /// <summary>
        /// Decal Projectorは通常Meshのper-object頂点warpを使わず、scene depthを
        /// camera packetで逆変換し、cubeのclip zはfar面へ固定する。そのため通常のMaterial property契約ではなく、
        /// 生成先ShaderGraphの有効なAlphaへ専用Custom Functionが接続済みであることを契約とする。
        /// 元ShaderGraphを誤って合格させないよう、Generated配下と同梱カタログのGraphだけを対象にする。
        /// </summary>
        internal static bool IsGeneratedRadialDecal(Shader shader, out string reason)
        {
            reason = string.Empty;
            if (shader == null)
            {
                return false;
            }

            string shaderPath = AssetDatabase.GetAssetPath(shader);
            if ((!RadialSourceResolver.IsGeneratedPath(shaderPath) &&
                 !OmniShaderCatalogResolver.IsBundledOmniShader(shader)) ||
                !shaderPath.EndsWith(".shadergraph", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            try
            {
                string fullPath = Path.GetFullPath(shaderPath);
                if (!File.Exists(fullPath)) return false;
                string text = File.ReadAllText(fullPath);
                if (text.IndexOf("UniversalDecalSubTarget", StringComparison.Ordinal) < 0 &&
                    text.IndexOf("RadialPreserveDecalAlpha", StringComparison.Ordinal) < 0)
                    return false;
                if (OmniShaderGraphInjector.TryValidateDecalProjectorGraph(text, out reason) &&
                    RadialMaterialConverter.TryValidateImportedShaderGraph(shaderPath, true, out reason))
                    return true;
                reason = $"Generated Radial Decal is invalid: {shaderPath}. {reason}";
                return false;
            }
            catch (Exception exception) when (
                exception is ArgumentException ||
                exception is IOException ||
                exception is UnauthorizedAccessException)
            {
                reason = $"Cannot validate generated ShaderGraph: {shaderPath}. {exception.Message}";
                return false;
            }
        }

        /// <summary>
        /// 深度復元の注入（Radialのproperty宣言と恒等Alphaノード）が入る前に生成されたFullscreen Graphは、
        /// そのまま使わず現行の注入器で作り直します（霧などが写像後の深度を物理と取り違える）。
        /// </summary>
        private static bool IsOutdatedGeneratedFullscreenGraph(Shader shader)
        {
            string shaderPath=AssetDatabase.GetAssetPath(shader);
            if(!RadialSourceResolver.IsGeneratedPath(shaderPath)||
                !shaderPath.EndsWith(".shadergraph",StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
            try
            {
                string fullPath=Path.GetFullPath(shaderPath);
                if(!File.Exists(fullPath))
                {
                    return false;
                }
                string text=File.ReadAllText(fullPath);
                return text.IndexOf("UniversalFullscreenSubTarget",StringComparison.Ordinal)>=0&&
                    text.IndexOf("RadialPreserveFullscreenColor",StringComparison.Ordinal)<0;
            }
            catch(Exception exception) when(
                exception is ArgumentException||
                exception is IOException||
                exception is UnauthorizedAccessException)
            {
                return false;
            }
        }

        private static bool IsOutdatedGeneratedDecalGraph(Shader shader)
        {
            string shaderPath = AssetDatabase.GetAssetPath(shader);
            if (!RadialSourceResolver.IsGeneratedPath(shaderPath) ||
                !shaderPath.EndsWith(".shadergraph", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            try
            {
                string fullPath = Path.GetFullPath(shaderPath);
                if (!File.Exists(fullPath)) return false;
                string text = File.ReadAllText(fullPath);
                return text.IndexOf("UniversalDecalSubTarget", StringComparison.Ordinal) >= 0 &&
                    !OmniShaderGraphInjector.TryValidateDecalProjectorGraph(text, out _);
            }
            catch (Exception exception) when (
                exception is ArgumentException ||
                exception is IOException ||
                exception is UnauthorizedAccessException)
            {
                return false;
            }
        }

        private static Shader LoadShader(string path)
        {
            if (string.IsNullOrEmpty(path))
            {
                return null;
            }

            Shader shader = AssetDatabase.LoadAssetAtPath<Shader>(path);
            if (shader != null)
            {
                return shader;
            }

            foreach (UnityEngine.Object asset in AssetDatabase.LoadAllAssetsAtPath(path))
            {
                if (asset is Shader subAsset)
                {
                    return subAsset;
                }
            }

            return null;
        }
    }
}
