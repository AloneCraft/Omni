using System;
using System.Collections.Generic;
using System.IO;
using Omni.Converter;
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
        Missing,
    }

    /// <summary>現在Materialに対する対数版Shaderの状態です。</summary>
    public enum RadialVersionState
    {
        NotGenerated,
        GeneratedUnused,
        InUse,
        BundledUnused,
        BundledInUse,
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
        public string ProblemDetail;
        public readonly List<string> UsageLocations=new List<string>();

        public bool NeedsPreparation=>RadialState==RadialVersionState.NotGenerated||
            RadialState==RadialVersionState.UpdateRequired;

        public bool HasProblem=>RadialState==RadialVersionState.GenerationFailed||
            RadialState==RadialVersionState.Unsupported||
            RadialState==RadialVersionState.ConversionError||
            RadialState==RadialVersionState.ManualConflict||
            RadialState==RadialVersionState.MissingReference||
            RadialState==RadialVersionState.InUseUpdateRequired;
    }

    /// <summary>
    /// Projectまたは全ロード済みSceneから、実Materialアセット単位の共通解析結果を作ります。
    /// GUI描画中には呼ばず、Managerの遅延更新からのみ実行します。
    /// </summary>
    public static class OmniMaterialScanner
    {
        internal static readonly string[] DefaultScanRoots={ "Assets","Packages" };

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
                    entries.Add(CreateEntry(pair.Key,pair.Value));
            }

            Sort(entries);
            return entries;
        }

        public static bool CanConvert(Material material)
        {
            if(material==null||material.shader==null)
                return false;
            MaterialEntry entry=CreateEntry(material,null);
            return entry.RadialState!=RadialVersionState.Unsupported&&
                entry.RadialState!=RadialVersionState.MissingReference&&
                entry.RadialState!=RadialVersionState.ManualConflict;
        }

        private static MaterialEntry CreateEntry(Material material,UsageRecord usage)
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

            if(OmniMaterialShaderSwitchService.TryGetAppliedShaderMapping(
                    material,out Shader mappedSource,out Shader mappedRadial,out bool conflict))
            {
                entry.SourceShaderPath=AssetDatabase.GetAssetPath(mappedSource);
                entry.RadialShaderPath=AssetDatabase.GetAssetPath(mappedRadial);
                entry.GenerationOrigin="Omni切替台帳";
                if(conflict)
                {
                    entry.ShaderUsage=RadialSourceResolver.IsRadialInjected(material)
                        ?MaterialShaderUsageKind.CustomRadial
                        :MaterialShaderUsageKind.CustomStandard;
                    entry.RadialState=RadialVersionState.ManualConflict;
                    entry.Status=MaterialStatus.Conflict;
                    entry.ProblemDetail="切替後にShaderが手編集されています。自動上書きせず確認が必要です。";
                    return entry;
                }
            }

            if(OmniShaderCatalogResolver.TryResolve(shader,out Shader bundled,out _))
            {
                entry.ShaderUsage=MaterialShaderUsageKind.UrpStandard;
                entry.RadialState=RadialVersionState.BundledUnused;
                entry.RadialShaderPath=AssetDatabase.GetAssetPath(bundled);
                entry.GenerationOrigin="同梱カタログ";
                entry.Status=MaterialStatus.Generated;
                entry.OmniPath=entry.RadialShaderPath;
                return entry;
            }

            if(OmniShaderCatalogResolver.TryResolveSource(shader,out Shader source,out _))
            {
                entry.ShaderUsage=MaterialShaderUsageKind.UrpRadial;
                entry.RadialState=RadialVersionState.BundledInUse;
                entry.AppliedInScene=true;
                entry.SourceShaderPath=AssetDatabase.GetAssetPath(source);
                entry.RadialShaderPath=shaderPath;
                entry.GenerationOrigin="同梱カタログ";
                entry.Status=MaterialStatus.Generated;
                entry.OmniPath=shaderPath;
                return entry;
            }

            bool radialInUse=OmniMaterialShaderSwitchService.IsApplied(material)||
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
                if(!OmniMaterialShaderSwitchService.IsApplied(material)&&
                    !TryResolveGeneratedSourceShader(shaderPath,out _))
                {
                    entry.RestoreDetail="標準へ復元不可：標準Shaderとの対応が登録されていません。";
                }
                return entry;
            }

            if(IsUnityBuiltIn(materialPath)||IsUnityBuiltIn(shaderPath))
            {
                entry.ShaderUsage=MaterialShaderUsageKind.BuiltInStandard;
                entry.RadialState=RadialVersionState.Unsupported;
                entry.Status=MaterialStatus.UnsupportedShader;
                entry.GenerationOrigin="Unity組み込みShader";
                entry.ProblemDetail="Built-in未対応: 完全一致する同梱Radial Shaderがありません。";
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
                entry.ProblemDetail="読取専用またはUnity組み込みMaterialです。厳密な対応先を自動解決できません。";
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
            else if(OmniShaderGenerator.IsGeneratedShaderStale(shaderPath,out string staleReason))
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

        private static bool IsUnityBuiltIn(string path)
        {
            return !string.IsNullOrEmpty(path)&&
                (path.StartsWith("Library/",StringComparison.OrdinalIgnoreCase)||
                 path.StartsWith("Resources/",StringComparison.OrdinalIgnoreCase));
        }

        private static bool IsGeneratedShaderStale(string shaderPath)
        {
            if(!RadialSourceResolver.IsGeneratedPath(shaderPath)||
                !TryResolveGeneratedSourceShader(shaderPath,out string sourcePath))
                return false;
            return OmniShaderGenerator.IsGeneratedShaderStale(sourcePath,out _);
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
                    AddUsage(result,materials[slot],renderer.gameObject,"Renderer",slot);
            }

            foreach(Terrain terrain in RadialSceneMaterialState.EnumerateTerrains())
                AddUsage(result,terrain.materialTemplate,terrain.gameObject,"Terrain",0);

            foreach(DecalProjector projector in RadialSceneMaterialState.EnumerateDecalProjectors())
                AddUsage(result,projector.material,projector.gameObject,"Decal",0);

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
