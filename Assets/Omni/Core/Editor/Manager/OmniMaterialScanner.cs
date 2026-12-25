using System;
using System.Collections.Generic;
using System.IO;
using Omni.Converter;
using Omni.Editor.Manager.Radial;
using Omni.Localization;
using Omni.VersionedConversion;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering.Universal;

namespace Omni.Editor.Manager
{
    /// <summary>旧UIとの互換性を保つMaterial生成状態です。</summary>
    public enum MaterialStatus
    {
        NotGenerated,
        Generated,
        UpToDate,
        SourceChanged,
        UserModified,
        MissingSource,
        MissingOmni,
        UnsupportedShader,
        Conflict,
        Skipped,
        NotWarped,
    }

    /// <summary>現在Materialへ割り当てられているShaderの区分です。</summary>
    public enum MaterialShaderUsageKind
    {
        UrpStandard,
        UrpRadial,
        BuiltInStandard,
        DiagnosticRadial,
        CustomStandard,
        CustomRadial,
        Excluded,
        Missing,
    }

    /// <summary>Omni Manager上部のMaterial切替で使用する走査範囲です。</summary>
    public enum MaterialScanScope
    {
        LoadedScenes,
        ProjectAssets,
    }

    /// <summary>Project走査から除外した読取専用または埋込みMaterialです。</summary>
    public sealed class MaterialScanExclusion
    {
        public string AssetPath;
        public string Reason;
    }

    /// <summary>書換え可能なProject Materialと、除外理由を分離した走査結果です。</summary>
    public sealed class ProjectMaterialScanResult
    {
        public readonly List<MaterialEntry> Entries=new List<MaterialEntry>();
        public readonly List<MaterialScanExclusion> Exclusions=
            new List<MaterialScanExclusion>();
    }

    /// <summary>
    /// 選択範囲内の一意なMaterialへ現在設定されているShaderの構成です。
    /// Camera、VFX、Renderer準備状態は切替検証の責務であり、この表示状態へ混ぜません。
    /// </summary>
    public readonly struct MaterialRenderingComposition
    {
        public MaterialRenderingComposition(
            int standardMaterials,int radialMaterials,int diagnosticMaterials,
            int unresolvedMaterials,int excludedMaterials,bool reliable,
            int nativeMaterials=0)
        {
            StandardMaterials=standardMaterials;
            RadialMaterials=radialMaterials;
            DiagnosticMaterials=diagnosticMaterials;
            UnresolvedMaterials=unresolvedMaterials;
            ExcludedMaterials=excludedMaterials;
            Reliable=reliable;
            NativeMaterials=nativeMaterials;
        }

        public int StandardMaterials { get; }
        public int RadialMaterials { get; }

        /// <summary>
        /// 最初からRadialのMaterial数です（<see cref="RadialMaterials"/> の一部）。対数として数えますが、
        /// 標準へ戻す先が無いため、標準への切替の判定（<see cref="IsFullyStandard"/>）からは外します（UB-009）。
        /// </summary>
        public int NativeMaterials { get; }
        public int DiagnosticMaterials { get; }
        public int UnresolvedMaterials { get; }
        public int ExcludedMaterials { get; }
        public bool Reliable { get; }
        public int SwitchTargetMaterials=>StandardMaterials+RadialMaterials+
            DiagnosticMaterials+UnresolvedMaterials;
        public int TotalMaterials=>SwitchTargetMaterials+ExcludedMaterials;
        /// <summary>
        /// 標準へ戻せるMaterialがすべて標準の状態です。最初からRadialのMaterialは戻す先が無いので、
        /// 数に入れません。ネイティブだけのSceneは「標準」にならず、「対数」だけが選ばれます。
        /// </summary>
        public bool IsFullyStandard=>Reliable&&
            SwitchTargetMaterials-NativeMaterials>0&&
            StandardMaterials==SwitchTargetMaterials-NativeMaterials;
        public bool IsFullyRadial=>Reliable&&SwitchTargetMaterials>0&&
            RadialMaterials==SwitchTargetMaterials;
        /// <summary>
        /// 変換できたMaterialはすべて対数で、残りは変換できず診断表示になっている状態です。
        /// 切替は完了扱い（警告付き）で、診断表示が変換できない箇所を画面上で示します。
        /// </summary>
        public bool IsRadialWithWarnings=>Reliable&&DiagnosticMaterials>0&&
            StandardMaterials==0&&UnresolvedMaterials==0&&
            RadialMaterials+DiagnosticMaterials==SwitchTargetMaterials;
        /// <summary>対数への切替が済んでいる（警告付きを含む）状態です。上部ラジオの「対数」に使います。</summary>
        public bool IsRadialComplete=>IsFullyRadial||IsRadialWithWarnings;
        public bool IsMixedOrError=>!IsFullyStandard&&!IsRadialComplete;

        /// <summary>Material一覧の現在値から、ラジオ表示専用の構成を集計します。</summary>
        public static MaterialRenderingComposition FromEntries(
            IEnumerable<MaterialEntry> entries,bool reliable=true)
        {
            int standard=0;
            int radial=0;
            int diagnostic=0;
            int unresolved=0;
            int excluded=0;
            int native=0;
            if(entries!=null)
            {
                foreach(MaterialEntry entry in entries)
                {
                    if(entry==null||entry.ShaderUsage==MaterialShaderUsageKind.Missing||
                        entry.RadialState==RadialVersionState.ManualConflict)
                    {
                        unresolved++;
                    }
                    else if(entry.ShaderUsage==MaterialShaderUsageKind.Excluded)
                    {
                        excluded++;
                    }
                    else if(entry.ShaderUsage==MaterialShaderUsageKind.DiagnosticRadial)
                    {
                        diagnostic++;
                    }
                    else if(entry.ShaderUsage==MaterialShaderUsageKind.UrpRadial||
                        entry.ShaderUsage==MaterialShaderUsageKind.CustomRadial)
                    {
                        radial++;
                        if(entry.IsNativeRadial)
                            native++;
                    }
                    else
                    {
                        // BuiltinRP、HDRP、未対応Customも、現在のShaderが非Radialなら
                        // Standardである。変換可能性は切替計画側で別に判定する。
                        standard++;
                    }
                }
            }

            return new MaterialRenderingComposition(
                standard,radial,diagnostic,unresolved,excluded,reliable,native);
        }
    }

    /// <summary>現在Materialに対する対数版Shaderの状態です。</summary>
    public enum RadialVersionState
    {
        NotGenerated,
        GeneratedUnused,
        InUse,
        ConvertedUrpUnused,
        ConvertedUrpInUse,
        UpdateRequired,
        InUseUpdateRequired,
        Generating,
        GenerationFailed,
        Unsupported,
        ConversionError,
        ManualConflict,
        MissingReference,
    }

    /// <summary>1つの実Materialアセットに対応するスキャン結果です。</summary>
    public sealed class MaterialEntry
    {
        // 既存の呼び出し元との互換フィールド。SourceMaterialは常に現在の実Materialです。
        public string SourcePath;
        public string OmniPath;
        public Material SourceMaterial;
        public Material OmniMaterial;
        public string ShaderName;
        public MaterialStatus Status;
        public int SceneUsageCount;
        public bool AppliedInScene;

        public MaterialShaderUsageKind ShaderUsage;
        public RadialVersionState RadialState;
        public string SourceShaderPath;
        public string RadialShaderPath;
        public string GenerationOrigin;
        public string RestoreDetail;

        /// <summary>
        /// 最初からRadialのMaterialです（UB-009）。Shader自身が対数契約を実装し、台帳にも標準版にも
        /// 対応しないため、標準へ戻す対象ではありません。<see cref="RestoreDetail"/> が設定される条件と同じです。
        /// </summary>
        public bool IsNativeRadial;
        public string ProblemDetail;
        public string ExclusionDetail;
        public readonly List<string> UsageLocations=new List<string>();

        public bool NeedsPreparation=>RadialState==RadialVersionState.NotGenerated||
            RadialState==RadialVersionState.UpdateRequired;

        public bool HasProblem=>RadialState==RadialVersionState.GenerationFailed||
            RadialState==RadialVersionState.Unsupported||
            RadialState==RadialVersionState.ConversionError||
            RadialState==RadialVersionState.ManualConflict||
            RadialState==RadialVersionState.MissingReference||
            RadialState==RadialVersionState.InUseUpdateRequired;

        public bool IsExcluded=>ShaderUsage==MaterialShaderUsageKind.Excluded;
    }

    /// <summary>
    /// Projectまたは全ロード済みSceneから、実Materialアセット単位の共通解析結果を作ります。
    /// GUI描画中には呼ばず、Managerの遅延更新からのみ実行します。
    /// </summary>
    public static class OmniMaterialScanner
    {
        internal static readonly string[] DefaultScanRoots={ "Assets","Packages" };

        /// <summary>
        /// 走査1回の間だけ有効な、Shader ごとの判定の記録です（走査の外では null で、毎回計算します）。
        /// 走査はソースを書き換えないため、同じ走査の中で Shader の判定は変わりません。
        /// </summary>
        private static ShaderScanCache s_ShaderCache;

        private sealed class UsageRecord
        {
            public int Count;
            public readonly List<string> Locations=new List<string>();
        }

        public static List<MaterialEntry> Scan(string folder)
        {
            return Scan(string.IsNullOrEmpty(folder)?DefaultScanRoots:new[] { folder });
        }

        public static List<MaterialEntry> Scan(string[] folders)
        {
            Dictionary<Material,UsageRecord> usageMap=BuildUsageMap();
            var entries=new List<MaterialEntry>();
            var seen=new HashSet<Material>();
            string[] guids=AssetDatabase.FindAssets("t:Material",folders);
            for(int index=0;index<guids.Length;index++)
            {
                string path=AssetDatabase.GUIDToAssetPath(guids[index]);
                Material material=AssetDatabase.LoadAssetAtPath<Material>(path);
                if(material==null||!seen.Add(material))
                    continue;

                usageMap.TryGetValue(material,out UsageRecord usage);
                entries.Add(CreateEntry(material,usage));
            }

            Sort(entries);
            return entries;
        }

        /// <summary>
        /// <c>Assets/</c>配下の、独立して書換え可能なMaterialアセットだけを走査します。
        /// 読取専用または埋込みMaterialは理由付きで除外します。
        /// </summary>
        public static ProjectMaterialScanResult ScanWritableProjectAssets()
        {
            return WithShaderScanCache(() => ScanWritableProjectAssetsOnce());
        }

        private static string[] s_ScanRootsForTests;

        /// <summary>テストの間だけ、プロジェクト全体の走査の範囲を狭めます（null で既定へ戻す）。</summary>
        internal static void SetScanRootsForTests(string[] roots)
        {
            s_ScanRootsForTests=roots;
        }

        private static ProjectMaterialScanResult ScanWritableProjectAssetsOnce()
        {
            Dictionary<Material,UsageRecord> usageMap=BuildUsageMap();
            var result=new ProjectMaterialScanResult();
            var seenPaths=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var seenMaterials=new HashSet<Material>();
            string[] guids=AssetDatabase.FindAssets("t:Material",s_ScanRootsForTests??DefaultScanRoots);
            for(int index=0;index<guids.Length;index++)
            {
                OmniSwitchActivity.Report(OmniL10n.Tr("Scanning Materials"),index+1,guids.Length);
                string path=AssetDatabase.GUIDToAssetPath(guids[index]);
                if(string.IsNullOrEmpty(path)||!seenPaths.Add(path))
                    continue;
                Material material=AssetDatabase.LoadAssetAtPath<Material>(path);
                if(material==null)
                    continue;
                // Omniの生成物（BRG sidecar、管理Material、生成Material）は利用者のMaterialではなく、
                // 標準にも対数にも切り替えません。数えると「プロジェクト全体」が常に混在になります。
                if(path.StartsWith(OmniGeneratedAssetPaths.GeneratedRoot+"/",StringComparison.OrdinalIgnoreCase))
                {
                    result.Exclusions.Add(new MaterialScanExclusion
                    {
                        AssetPath=path,
                        Reason="Omniの生成物（"+OmniGeneratedAssetPaths.GeneratedRoot+"）は切替の対象外です。",
                    });
                    continue;
                }
                if(!TryGetWritableProjectMaterial(material,path,out string reason))
                {
                    result.Exclusions.Add(new MaterialScanExclusion
                    {
                        AssetPath=path,
                        Reason=reason,
                    });
                    continue;
                }
                usageMap.TryGetValue(material,out UsageRecord usage);
                MaterialEntry entry=CreateEntry(material,usage);
                ApplyProjectScopeClassification(material,entry);
                Material logical=entry.SourceMaterial!=null?entry.SourceMaterial:material;
                if(seenMaterials.Add(logical))
                    result.Entries.Add(entry);
            }
            Sort(result.Entries);
            result.Exclusions.Sort((left,right)=>string.Compare(
                left.AssetPath,right.AssetPath,StringComparison.OrdinalIgnoreCase));
            return result;
        }

        /// <summary>
        /// 名前は互換性のため維持しますが、対象はアクティブSceneだけでなく全ロード済みSceneです。
        /// 非アクティブなRenderer、Terrain、DecalProjectorも含みます。
        /// </summary>
        public static List<MaterialEntry> ScanUsedInActiveScene()
        {
            Dictionary<Material,UsageRecord> usageMap=BuildUsageMap();
            var entries=new List<MaterialEntry>();
            foreach(KeyValuePair<Material,UsageRecord> pair in usageMap)
            {
                if(pair.Key!=null)
                    entries.Add(CreateEntry(pair.Key,pair.Value,includeProjectDiagnostic:false));
            }

            Sort(entries);
            return entries;
        }

        /// <summary>
        /// Project範囲だけの分類です。Scene範囲は実際にRendererが使うMaterialを数えるので変えません。
        /// ・Material VariantやPackage内のMaterialは、参照を管理Material（対数版の写し）へ差し替えて
        ///   切り替えます。写しへ置き換え済みなら元Materialの行を対数として数えます。
        /// ・Shader自身がRadial変換を実装していて標準版の無いMaterial（Omni/RadialGlobalLit等）は、
        ///   標準へ戻す対象も対数へ切り替える対象も無いので、対象外として数えます。
        /// </summary>
        private static void ApplyProjectScopeClassification(Material material,MaterialEntry entry)
        {
            if(entry.ShaderUsage!=MaterialShaderUsageKind.DiagnosticRadial&&
                OmniMaterialShaderSwitchService.TryGetManagedBuiltInReplacement(
                    material,out Material managed,out Shader managedShader))
            {
                entry.OmniMaterial=managed;
                entry.OmniPath=AssetDatabase.GetAssetPath(managed);
                entry.RadialShaderPath=AssetDatabase.GetAssetPath(managedShader);
                entry.ShaderUsage=OmniShaderCatalogResolver.IsBundledOmniShader(managedShader)
                    ?MaterialShaderUsageKind.UrpRadial
                    :MaterialShaderUsageKind.CustomRadial;
                entry.RadialState=RadialVersionState.InUse;
                entry.Status=MaterialStatus.Generated;
                entry.AppliedInScene=true;
                entry.GenerationOrigin="管理Material（Material Variant・読取専用Material・文字のMaterialの写し）";
                entry.RestoreDetail="「標準レンダリング」で元に戻せます";
                return;
            }

            if(entry.ShaderUsage==MaterialShaderUsageKind.CustomRadial&&
                !OmniMaterialShaderSwitchService.IsApplied(material)&&
                !RadialSourceResolver.IsGeneratedPath(AssetDatabase.GetAssetPath(material.shader))&&
                !TryResolveGeneratedSourceShader(AssetDatabase.GetAssetPath(material.shader),out _))
            {
                entry.ShaderUsage=MaterialShaderUsageKind.Excluded;
                entry.Status=MaterialStatus.Skipped;
                entry.ExclusionDetail="変換不要・対象外: Shader自身が対数描画を実装していて、標準版がありません。";
            }
        }

        /// <summary>
        /// 切替対象のMaterial数です。対象外（Shaderが未対応）を除き、同じMaterialは1件と数えます。
        /// 変更対象の一覧（確認ダイアログの件数）と同じ定義です。
        /// </summary>
        public static int CountSwitchTargets(IEnumerable<MaterialEntry> entries)
        {
            var seen=new HashSet<Material>();
            int count=0;
            foreach(MaterialEntry entry in entries)
            {
                if(entry==null||entry.IsExcluded||entry.SourceMaterial==null)
                    continue;
                if(seen.Add(entry.SourceMaterial))
                    count++;
            }
            return count;
        }

        /// <summary>Shaderが未対応のため切替対象から外したMaterial数です（読取専用・埋込み・生成物は含みません）。</summary>
        public static int CountShaderExcluded(IEnumerable<MaterialEntry> entries)
        {
            int count=0;
            foreach(MaterialEntry entry in entries)
            {
                if(entry!=null&&entry.IsExcluded)
                    count++;
            }
            return count;
        }

        public static bool TryGetWritableProjectMaterial(
            Material material,string path,out string reason)
        {
            reason=string.Empty;
            if(material==null||string.IsNullOrEmpty(path))
            {
                reason="Material or asset path is missing.";
                return false;
            }
            if(!path.StartsWith("Assets/",StringComparison.OrdinalIgnoreCase))
            {
                reason="Read-only Material outside Assets.";
                return false;
            }
            if(OmniMaterialShaderSwitchService.IsEmbeddedShaderGraphMaterial(material,path))
                return true; // 管理Materialの写しへ参照を差し替えて切り替える。
            if(OmniTextMeshProText.UsesManagedCopy(material))
                return true; // フォントの資産の中のMaterialも、写しへ参照を差し替えて切り替える。
            if(!string.Equals(Path.GetExtension(path),".mat",StringComparison.OrdinalIgnoreCase)||
                AssetDatabase.LoadMainAssetAtPath(path)!=material)
            {
                reason="Embedded Material is not a standalone .mat asset.";
                return false;
            }
            if(!AssetDatabase.IsOpenForEdit(path,StatusQueryOptions.UseCachedIfPossible))
            {
                reason="Material is not open for edit.";
                return false;
            }
            return true;
        }

        public static bool CanConvert(Material material)
        {
            if(material==null||material.shader==null)
                return false;
            MaterialEntry entry=CreateEntry(material,null);
            return !entry.IsExcluded&&
                entry.RadialState!=RadialVersionState.Unsupported&&
                entry.RadialState!=RadialVersionState.MissingReference&&
                entry.RadialState!=RadialVersionState.ManualConflict;
        }

        private static MaterialEntry CreateEntry(Material material,UsageRecord usage,
            bool includeProjectDiagnostic=true)
        {
            return CreateEntry(material,usage,ignoreLedger:false,includeProjectDiagnostic:includeProjectDiagnostic);
        }

        /// <param name="ignoreLedger">切替台帳の記録を無いものとして分類します。台帳と食い違う
        /// 記録は次の切替で<see cref="OmniMaterialShaderSwitchService.ReconcileLedger"/>が整理するため、
        /// 表示は整理後と同じ分類にします（走査は書き込みをしません）。</param>
        private static MaterialEntry CreateEntry(Material material,UsageRecord usage,
            bool ignoreLedger,bool includeProjectDiagnostic)
        {
            string materialPath=AssetDatabase.GetAssetPath(material);
            Shader shader=material.shader;
            string shaderPath=shader!=null?AssetDatabase.GetAssetPath(shader):string.Empty;
            var entry=new MaterialEntry
            {
                SourcePath=materialPath,
                SourceMaterial=material,
                ShaderName=shader!=null?shader.name:"(missing)",
                SceneUsageCount=usage?.Count??0,
                SourceShaderPath=shaderPath,
                RestoreDetail=string.Empty,
                ProblemDetail=string.Empty,
            };
            if(usage!=null)
                entry.UsageLocations.AddRange(usage.Locations);

            if(shader==null)
            {
                entry.ShaderUsage=MaterialShaderUsageKind.Missing;
                entry.RadialState=RadialVersionState.MissingReference;
                entry.Status=MaterialStatus.UnsupportedShader;
                entry.ProblemDetail="MaterialのShader参照が切れています。";
                return entry;
            }

            if(OmniMaterialShaderSwitchService.TryGetDiagnosticReplacement(
                    material,out Material diagnosticSource,out Shader diagnosticSourceShader,
                    out string diagnosticReason))
            {
                entry.SourceMaterial=diagnosticSource;
                entry.OmniMaterial=material;
                entry.SourcePath=AssetDatabase.GetAssetPath(diagnosticSource);
                entry.OmniPath=materialPath;
                entry.ShaderName=diagnosticSourceShader!=null
                    ?diagnosticSourceShader.name:"(missing)";
                entry.SourceShaderPath=AssetDatabase.GetAssetPath(diagnosticSourceShader);
                entry.RadialShaderPath=shaderPath;
                entry.ShaderUsage=MaterialShaderUsageKind.DiagnosticRadial;
                entry.RadialState=RadialVersionState.ConversionError;
                entry.Status=MaterialStatus.UnsupportedShader;
                entry.AppliedInScene=true;
                entry.GenerationOrigin="変換エラー・診断表示中";
                entry.ProblemDetail="変換エラー・診断表示中: "+diagnosticReason;
                entry.RestoreDetail="「標準レンダリング」で元に戻せます";
                return entry;
            }

            // Project表示では台帳上の診断も表示する。Sceneでは実際に参照する管理Materialだけを数える。
            if(includeProjectDiagnostic&&OmniMaterialShaderSwitchService.TryGetManagedDiagnostic(
                    material,out Material managedDiagnostic,out Shader originalShader,
                    out string sourceDiagnosticReason))
            {
                entry.OmniMaterial=managedDiagnostic;
                entry.OmniPath=AssetDatabase.GetAssetPath(managedDiagnostic);
                entry.ShaderName=originalShader!=null?originalShader.name:"(missing)";
                entry.SourceShaderPath=AssetDatabase.GetAssetPath(originalShader);
                entry.RadialShaderPath=managedDiagnostic!=null&&managedDiagnostic.shader!=null
                    ?AssetDatabase.GetAssetPath(managedDiagnostic.shader)
                    :string.Empty;
                entry.ShaderUsage=MaterialShaderUsageKind.DiagnosticRadial;
                entry.RadialState=RadialVersionState.ConversionError;
                entry.Status=MaterialStatus.UnsupportedShader;
                entry.AppliedInScene=usage!=null&&usage.Count>0;
                entry.GenerationOrigin="変換エラー・診断表示中";
                entry.ProblemDetail="変換エラー・診断表示中: "+sourceDiagnosticReason;
                entry.RestoreDetail="「標準レンダリング」で元に戻せます";
                return entry;
            }

            if(!ignoreLedger&&OmniMaterialShaderSwitchService.TryGetAppliedShaderMapping(
                    material,out Shader mappedSource,out Shader mappedRadial,out bool conflict))
            {
                if(conflict)
                {
                    MaterialEntry reconciled=CreateEntry(material,usage,ignoreLedger:true,includeProjectDiagnostic:includeProjectDiagnostic);
                    reconciled.RestoreDetail=string.IsNullOrEmpty(reconciled.RestoreDetail)
                        ?StaleLedgerDetail
                        :reconciled.RestoreDetail+" / "+StaleLedgerDetail;
                    return reconciled;
                }
                entry.SourceShaderPath=AssetDatabase.GetAssetPath(mappedSource);
                entry.RadialShaderPath=AssetDatabase.GetAssetPath(mappedRadial);
                entry.GenerationOrigin="Omni切替台帳";
            }

            if(TryGetConversionExclusion(material,shaderPath,out string exclusionReason))
            {
                entry.ShaderUsage=MaterialShaderUsageKind.Excluded;
                entry.RadialState=RadialVersionState.GeneratedUnused;
                entry.Status=MaterialStatus.Skipped;
                entry.GenerationOrigin="変換不要・対象外";
                entry.ExclusionDetail=exclusionReason;
                return entry;
            }

            if(OmniShaderCatalogResolver.TryResolve(shader,out Shader bundled,out _))
            {
                entry.ShaderUsage=MaterialShaderUsageKind.UrpStandard;
                entry.RadialState=RadialVersionState.ConvertedUrpUnused;
                entry.RadialShaderPath=AssetDatabase.GetAssetPath(bundled);
                entry.GenerationOrigin="URP標準Shaderの変換物";
                entry.Status=MaterialStatus.Generated;
                entry.OmniPath=entry.RadialShaderPath;
                return entry;
            }

            if(OmniShaderCatalogResolver.TryResolveSource(shader,out Shader source,out _))
            {
                entry.ShaderUsage=MaterialShaderUsageKind.UrpRadial;
                entry.RadialState=RadialVersionState.ConvertedUrpInUse;
                entry.AppliedInScene=true;
                entry.SourceShaderPath=AssetDatabase.GetAssetPath(source);
                entry.RadialShaderPath=shaderPath;
                entry.GenerationOrigin="URP標準Shaderの変換物";
                entry.Status=MaterialStatus.Generated;
                entry.OmniPath=shaderPath;
                return entry;
            }

            bool radialInUse=(!ignoreLedger&&OmniMaterialShaderSwitchService.IsApplied(material))||
                RadialSourceResolver.IsRadialInjected(material)||
                RadialSourceResolver.IsGeneratedPath(shaderPath);
            if(radialInUse)
            {
                entry.ShaderUsage=MaterialShaderUsageKind.CustomRadial;
                entry.RadialState=IsGeneratedShaderStale(shaderPath)
                    ?RadialVersionState.InUseUpdateRequired
                    :RadialVersionState.InUse;
                entry.AppliedInScene=true;
                entry.RadialShaderPath=shaderPath;
                entry.GenerationOrigin=RadialSourceResolver.IsGeneratedPath(shaderPath)
                    ?"独自Shader生成物"
                    :"Shader内で対数契約を直接実装";
                entry.Status=entry.RadialState==RadialVersionState.InUse
                    ?MaterialStatus.Generated
                    :MaterialStatus.SourceChanged;
                if((ignoreLedger||!OmniMaterialShaderSwitchService.IsApplied(material))&&
                    !TryResolveGeneratedSourceShader(shaderPath,out _))
                {
                    entry.RestoreDetail="標準へ復元不可：標準Shaderとの対応が登録されていません。";
                    entry.IsNativeRadial=true;
                }
                return entry;
            }

            if(IsUnityBuiltIn(materialPath)||IsUnityBuiltIn(shaderPath))
            {
                entry.ShaderUsage=MaterialShaderUsageKind.BuiltInStandard;
                entry.RadialState=RadialVersionState.Unsupported;
                entry.Status=MaterialStatus.UnsupportedShader;
                entry.GenerationOrigin="BuiltinRP Shader";
                entry.ProblemDetail="BuiltinRP未対応: 対応する対数版のShaderがありません。";
                return entry;
            }

            entry.ShaderUsage=MaterialShaderUsageKind.CustomStandard;
            entry.GenerationOrigin="独自Shader生成器";
            if(materialPath.StartsWith("Library/",StringComparison.OrdinalIgnoreCase)||
                shaderPath.StartsWith("Library/",StringComparison.OrdinalIgnoreCase)||
                materialPath.StartsWith("Packages/",StringComparison.OrdinalIgnoreCase))
            {
                entry.RadialState=RadialVersionState.Unsupported;
                entry.Status=MaterialStatus.UnsupportedShader;
                entry.ProblemDetail="読取専用またはBuiltinRP Materialです。厳密な対応先を自動解決できません。";
                return entry;
            }

            // TextMesh Proの文字は、同梱の対数用Shaderの写しに替えるので、生成物はありません。
            if(OmniTextMeshProText.UsesManagedCopy(material))
            {
                entry.RadialShaderPath=OmniTextMeshProText.RadialShaderPath;
                entry.OmniPath=entry.RadialShaderPath;
                if(OmniTextMeshProText.TryGetRadialShader(out _,out string textReason))
                {
                    entry.GenerationOrigin="同梱の対数用の文字のShader";
                    entry.RadialState=RadialVersionState.GeneratedUnused;
                    entry.Status=MaterialStatus.Generated;
                    return entry;
                }
                entry.RadialState=RadialVersionState.Unsupported;
                entry.Status=MaterialStatus.UnsupportedShader;
                entry.ProblemDetail=textReason;
                return entry;
            }

            string radialShaderPath=RadialMaterialConverter.GetOmniOutputPath(shaderPath);
            entry.RadialShaderPath=radialShaderPath;
            entry.OmniPath=radialShaderPath;
            Shader radialShader=LoadShader(radialShaderPath);
            entry.OmniMaterial=AssetDatabase.LoadAssetAtPath<Material>(
                RadialMaterialConverter.GetOmniMaterialOutputPath(material));
            if(radialShader==null)
            {
                entry.RadialState=!string.IsNullOrEmpty(radialShaderPath)&&
                    File.Exists(Path.GetFullPath(radialShaderPath))
                    ?RadialVersionState.GenerationFailed
                    :RadialVersionState.NotGenerated;
                entry.Status=entry.RadialState==RadialVersionState.NotGenerated
                    ?MaterialStatus.NotGenerated
                    :MaterialStatus.Conflict;
            }
            else if(CachedGeneratorStale(shaderPath,out string staleReason))
            {
                entry.RadialState=RadialVersionState.UpdateRequired;
                entry.Status=MaterialStatus.SourceChanged;
                entry.ProblemDetail=staleReason;
            }
            else
            {
                entry.RadialState=RadialVersionState.GeneratedUnused;
                entry.Status=MaterialStatus.Generated;
            }
            return entry;
        }

        /// <summary>生成Shaderが元Shaderより古いかを、理由つきで返します。走査の中では Shader ごとに一度だけ調べます。</summary>
        private static bool CachedGeneratorStale(string shaderPath,out string reason)
        {
            ShaderScanCache cache=s_ShaderCache;
            if(cache==null)
                return OmniShaderGenerator.IsGeneratedShaderStale(shaderPath,out reason);
            string key=shaderPath??string.Empty;
            if(!cache.GeneratorStale.TryGetValue(key,out (bool Stale,string Reason) cached))
            {
                bool stale=OmniShaderGenerator.IsGeneratedShaderStale(shaderPath,out string staleReason);
                cached=(stale,staleReason);
                cache.GeneratorStale[key]=cached;
            }
            reason=cached.Reason;
            return cached.Stale;
        }

        /// <summary>
        /// 走査1回の間だけ <see cref="ShaderScanCache"/> を有効にします。途中で例外になっても、前の状態へ戻します。
        /// </summary>
        private static T WithShaderScanCache<T>(Func<T> scan)
        {
            ShaderScanCache previous=s_ShaderCache;
            s_ShaderCache=new ShaderScanCache();
            try
            {
                return scan();
            }
            finally
            {
                s_ShaderCache=previous;
            }
        }

        /// <summary>1回の走査の中だけ有効な、Shader ごとの判定の記録です。</summary>
        private sealed class ShaderScanCache
        {
            internal readonly Dictionary<string,string> PatchExclusion=
                new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
            internal readonly Dictionary<string,bool> GeneratedStale=
                new Dictionary<string,bool>(StringComparer.OrdinalIgnoreCase);
            internal readonly Dictionary<string,(bool Stale,string Reason)> GeneratorStale=
                new Dictionary<string,(bool Stale,string Reason)>(StringComparer.OrdinalIgnoreCase);
        }

        private const string StaleLedgerDetail=
            "古い切替記録あり（Unityの外で元に戻された等）。次の切替で自動的に整理します。";

        private static bool IsUnityBuiltIn(string path)
        {
            return !string.IsNullOrEmpty(path)&&
                (path.StartsWith("Library/",StringComparison.OrdinalIgnoreCase)||
                 path.StartsWith("Resources/",StringComparison.OrdinalIgnoreCase));
        }

        private static bool IsGeneratedShaderStale(string shaderPath)
        {
            ShaderScanCache cache=s_ShaderCache;
            if(cache==null)
                return ComputeGeneratedShaderStale(shaderPath);
            string key=shaderPath??string.Empty;
            if(!cache.GeneratedStale.TryGetValue(key,out bool stale))
            {
                stale=ComputeGeneratedShaderStale(shaderPath);
                cache.GeneratedStale[key]=stale;
            }
            return stale;
        }

        private static bool ComputeGeneratedShaderStale(string shaderPath)
        {
            if(!RadialSourceResolver.IsGeneratedPath(shaderPath)||
                !TryResolveGeneratedSourceShader(shaderPath,out string sourcePath))
                return false;
            return OmniShaderGenerator.IsGeneratedShaderStale(sourcePath,out _);
        }

        /// <summary>
        /// 物体空間を持たず画面クリップ空間へ直接描くShaderだけを変換不要と認定します。
        /// 2D、UI、透明、Overlay Queueという名前やタグだけでは除外しません。
        /// </summary>
        private static bool TryGetConversionExclusion(
            Material material,string shaderPath,out string reason)
        {
            reason=string.Empty;
            if(OmniComparisonAssets.IsComparisonMaterial(material))
            {
                reason="変換不要・対象外: 比較Sceneの元のMaterialです。Radialの列は比較スコープ（撮影・Play・Player Build）でRadial版へ差し替えます。";
                return true;
            }
            if(OmniRadialExemptShaders.IsExemptPath(shaderPath))
            {
                reason="変換不要・対象外: URP標準の2D Shaderと、モバイル向けのTextMesh Pro Shaderの派生はRadialの変換対象にしません。";
                return true;
            }
            string previewType=material.GetTag("PreviewType",false,string.Empty);
            if(string.Equals(previewType,"Skybox",StringComparison.OrdinalIgnoreCase))
            {
                reason="変換不要・対象外: Skyboxは物体頂点のRadial変換対象ではありません。";
                return true;
            }
            if(material.shader!=null&&material.shader.name.StartsWith("Hidden/",StringComparison.Ordinal)&&
                (!string.Equals(Path.GetExtension(shaderPath),".shader",StringComparison.OrdinalIgnoreCase)||
                 OmniShaderGenerator.ShouldSkipHiddenShader(shaderPath)))
            {
                // 生成器と同じ判定を使い、利用者の実証済みobject passを名前だけで対象外にしません。
                reason="変換不要・対象外: 内部用の Hidden/ Shader は Omni が変換しません。";
                return true;
            }
            if(IsDiagnosticFixture(AssetDatabase.GetAssetPath(material)))
            {
                reason="変換不要・対象外: 変換できない場合の診断を確かめるための、検証用の見本です。";
                return true;
            }
            return TryGetShaderPatchExclusion(shaderPath,out reason);
        }

        /// <summary>
        /// 変換できないShaderの診断表示を確かめるための検証用Materialです（明示的なパス）。
        /// プロジェクト全体の切替では、利用者のMaterialではないので、診断を出し続けず対象外にします。
        /// </summary>
        private static readonly string[] DiagnosticFixturePaths={
            "Assets/Developer/Verification/Core/Fixtures/Shaders/Materials/Unsupported/",
            "Assets/Developer/Verification/Core/Generated/Materials/RenderingRegression_ECS_BRG.mat",
        };

        private static bool IsDiagnosticFixture(string materialPath)
        {
            if(string.IsNullOrEmpty(materialPath))
                return false;
            for(int index=0;index<DiagnosticFixturePaths.Length;index++)
            {
                if(materialPath.StartsWith(DiagnosticFixturePaths[index],StringComparison.Ordinal))
                    return true;
            }
            return false;
        }

        /// <summary>
        /// Shader のソースだけで決まる除外です。走査の中では Shader ごとに一度だけ調べます。同じ Shader を使う材質が
        /// 多く、ソースの読込と <c>PatchText</c> を材質の数だけ繰り返さないためです。
        /// </summary>
        private static bool TryGetShaderPatchExclusion(string shaderPath,out string reason)
        {
            ShaderScanCache cache=s_ShaderCache;
            if(cache==null)
                return ComputeShaderPatchExclusion(shaderPath,out reason);
            string key=shaderPath??string.Empty;
            if(!cache.PatchExclusion.TryGetValue(key,out string cached))
            {
                bool excluded=ComputeShaderPatchExclusion(shaderPath,out string computed);
                cached=excluded?computed:string.Empty;
                cache.PatchExclusion[key]=cached;
            }
            reason=cached;
            return cached.Length>0;
        }

        internal static bool IsShaderPatchExcluded(string shaderPath)
        {
            return TryGetShaderPatchExclusion(shaderPath, out _);
        }

        private static bool ComputeShaderPatchExclusion(string shaderPath,out string reason)
        {
            reason=string.Empty;
            if(string.IsNullOrEmpty(shaderPath)||
                (!shaderPath.StartsWith("Assets/",StringComparison.OrdinalIgnoreCase)&&
                 !shaderPath.StartsWith("Packages/",StringComparison.OrdinalIgnoreCase)))
                return false;

            try
            {
                string extension=Path.GetExtension(shaderPath);
                string source=new UnityShaderFileSystem().ReadAllText(shaderPath);
                if(string.IsNullOrEmpty(source))
                    return false;
                if(string.Equals(extension,".shadergraph",StringComparison.OrdinalIgnoreCase))
                {
                    // Fullscreen Shader Graphも変換します（頂点は変換せず、深度バッファの写像後の深度を
                    // 物理へ戻す注入だけを行う。OmniShaderGraphInjector）。
                    return false;
                }
                if(!string.Equals(extension,".shader",StringComparison.OrdinalIgnoreCase))
                    return false;

                // Fullscreen 判定は版別変換の共通結果を使い、旧 patcher 内部型に依存しない。
                ShaderConversionResult patch=OmniShaderGenerator.PatchForGeneration(source,shaderPath);
                int fullscreenPasses=0;
                for(int index=0;index<patch.Diagnostics.Count;index++)
                {
                    ShaderPassOutcome outcome=patch.Diagnostics[index].Outcome;
                    if(outcome==ShaderPassOutcome.SkippedFullscreenPass)
                    {
                        fullscreenPasses++;
                        continue;
                    }
                    if(outcome==ShaderPassOutcome.SkippedByLightMode||
                        outcome==ShaderPassOutcome.SkippedNoProgram)
                        continue;
                    // BuiltinRP、2D、UI、独自Passを推測で除外しない。
                    return false;
                }
                if(fullscreenPasses>0)
                {
                    reason="変換不要・対象外: 全描画PassがFullscreen/Blit用途です。";
                    return true;
                }
            }
            catch(Exception)
            {
                // 読取・解析不能を対象外へ倒すと未対応Shaderを隠すため、通常分類を続ける。
            }
            return false;
        }

        private static bool TryResolveGeneratedSourceShader(
            string generatedPath,out string sourcePath)
        {
            sourcePath=RadialSourceResolver.ResolveGeneratedAssetSourcePath(generatedPath);
            return !string.IsNullOrEmpty(sourcePath)&&LoadShader(sourcePath)!=null;
        }

        private static Shader LoadShader(string path)
        {
            if(string.IsNullOrEmpty(path))
                return null;
            Shader shader=AssetDatabase.LoadAssetAtPath<Shader>(path);
            if(shader!=null)
                return shader;
            UnityEngine.Object[] assets=AssetDatabase.LoadAllAssetsAtPath(path);
            for(int index=0;index<assets.Length;index++)
            {
                if(assets[index] is Shader subAsset)
                    return subAsset;
            }
            return null;
        }

        private static Dictionary<Material,UsageRecord> BuildUsageMap()
        {
            var result=new Dictionary<Material,UsageRecord>();
            foreach(Renderer renderer in RadialSceneMaterialState.EnumerateRenderers())
            {
                Material[] materials=renderer.sharedMaterials;
                for(int slot=0;slot<materials.Length;slot++)
                {
                    // VFX Graph所有の非Asset MaterialはVFX backendで別途検証する。
                    if(RadialVfxBackend.IsManagedRuntimeMaterial(renderer,materials[slot]))
                        continue;
                    AddUsage(result,materials[slot],renderer.gameObject,"Renderer",slot);
                }
            }

            foreach(Terrain terrain in RadialSceneMaterialState.EnumerateTerrains())
                AddUsage(result,terrain.materialTemplate,terrain.gameObject,"Terrain",0);

            foreach(DecalProjector projector in RadialSceneMaterialState.EnumerateDecalProjectors())
                AddUsage(result,projector.material,projector.gameObject,"Decal",0);

            // 閉じたSubSceneの依存Materialと、実行時にEntityを作る所有者のMaterial（開発環境の許可がある間だけ）。
            foreach(Material material in OmniExternalMaterialSources.Enumerate())
            {
                if(!result.TryGetValue(material,out UsageRecord record))
                {
                    record=new UsageRecord();
                    result.Add(material,record);
                }
                record.Count++;
                record.Locations.Add("DOTS [SubScene / Entity owner]");
            }

            return result;
        }

        private static void AddUsage(Dictionary<Material,UsageRecord> map,Material material,
            GameObject owner,string ownerKind,int slot)
        {
            if(material==null||owner==null)
                return;
            if(!map.TryGetValue(material,out UsageRecord record))
            {
                record=new UsageRecord();
                map.Add(material,record);
            }
            record.Count++;
            record.Locations.Add(owner.scene.name+"/"+GetHierarchyPath(owner.transform)+
                " ["+ownerKind+" slot "+slot+"]");
        }

        private static string GetHierarchyPath(Transform transform)
        {
            string path=transform.name;
            while(transform.parent!=null)
            {
                transform=transform.parent;
                path=transform.name+"/"+path;
            }
            return path;
        }

        private static void Sort(List<MaterialEntry> entries)
        {
            entries.Sort((left,right)=>string.Compare(
                left.SourcePath,right.SourcePath,StringComparison.OrdinalIgnoreCase));
        }
    }
}
