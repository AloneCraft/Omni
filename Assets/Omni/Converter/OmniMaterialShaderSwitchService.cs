using System;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace Omni.Converter{
    /// <summary>
    /// Material参照を複製せず、永続Material自身のShaderを安全に切り替えます。
    /// 解析と変更を分離し、対象が1件でも不正なら書き込み前に停止します。
    /// </summary>
    public static class OmniMaterialShaderSwitchService{
        public const string DiagnosticShaderName="Omni/Radial/Diagnostics/UnsupportedConversion";
        private static OmniMaterialShaderMappingStore s_StoreOverrideForTests;
        public sealed class PlanItem{
            public Material Material;
            public Shader SourceShader;
            public Shader TargetShader;
            public string AssetPath;
            public string StateHash;
        }

        public sealed class BuiltInPlanItem{
            public Material OriginalMaterial;
            public Shader SourceShader;
            public Shader TargetShader;
            public string AssetPath;
            public string StateHash;
        }

        public sealed class DiagnosticPlanItem{
            public Material OriginalMaterial;
            public Shader SourceShader;
            public string AssetPath;
            public string StateHash;
            public string FailureReason;
        }

        public sealed class Plan{
            public readonly List<PlanItem> Items=new List<PlanItem>();
            public readonly List<BuiltInPlanItem> BuiltInItems=new List<BuiltInPlanItem>();
            public readonly List<DiagnosticPlanItem> DiagnosticItems=
                new List<DiagnosticPlanItem>();
            public readonly List<Material> AlreadyRadialMaterials=new List<Material>();
            public readonly HashSet<Material> ProblemMaterials=new HashSet<Material>();
            public readonly List<string> Issues=new List<string>();
            public readonly List<string> HardIssues=new List<string>();
            public readonly List<string> SharedUsages=new List<string>();
            public readonly List<string> LoadedUsageLocations=new List<string>();
            public readonly List<string> UsageLocations=new List<string>();
            public readonly List<string> InvestigatedScopes=new List<string>();
            public readonly List<string> UninvestigatedScopes=new List<string>();
            internal bool AllowUserGeneration;
            public bool IsApplicable=>this.HardIssues.Count==0;
        }

        public readonly struct Result{
            public Result(bool succeeded,int changed,string reason,
                int conversionErrorCount=0,int diagnosticsApplied=0){
                this.Succeeded=succeeded;
                this.Changed=changed;
                this.Reason=reason??string.Empty;
                this.ConversionErrorCount=conversionErrorCount;
                this.DiagnosticsApplied=diagnosticsApplied;
            }

            public bool Succeeded{get;}
            public int Changed{get;}
            public string Reason{get;}
            public int ConversionErrorCount{get;}
            public int DiagnosticsApplied{get;}
        }

        /// <summary>
        /// ロード済みSceneを対象に、必要なユーザーShader生成まで行って適用可能な計画を返します。
        /// 同梱Shaderは生成器へ渡しません。
        /// </summary>
        public static Plan PrepareLoadedScenes(){
            var materials=new HashSet<Material>();
            var usageCount=new Dictionary<Material,int>();
            CollectLoadedSceneMaterials(materials,usageCount);
            Plan plan=Analyze(materials,usageCount,true);
            AddLoadedSceneScopeDetails(plan,materials);
            return plan;
        }

        /// <summary>ロード済みSceneの永続Materialを重複なく収集し、変更せずに解析します。</summary>
        public static Plan AnalyzeLoadedScenes(){
            var materials=new HashSet<Material>();
            var usageCount=new Dictionary<Material,int>();
            CollectLoadedSceneMaterials(materials,usageCount);
            Plan plan=Analyze(materials,usageCount,false);
            AddLoadedSceneScopeDetails(plan,materials);
            return plan;
        }

        /// <summary>明示されたMaterial集合だけを解析します。テストと部分適用UIの共通入口です。</summary>
        public static Plan Analyze(IEnumerable<Material> materials){
            var unique=new HashSet<Material>();
            if(materials!=null){
                foreach(Material material in materials){
                    if(material!=null){
                        unique.Add(material);
                    }
                }
            }

            Plan plan=Analyze(unique,null,false);
            plan.InvestigatedScopes.Add("Explicit Material set");
            plan.UninvestigatedScopes.Add("All references outside the explicit Material set");
            return plan;
        }

        /// <summary>解析済み計画を再検証し、同じMaterialアセットへ一括適用します。</summary>
        public static Result Apply(Plan plan){
            if(plan==null||!plan.IsApplicable){
                return new Result(false,0,"Material switch plan contains unresolved issues.");
            }

            OmniMaterialShaderMappingStore store=GetStore(true);
            var fresh=Analyze(
                new HashSet<Material>(GetMaterials(plan)),
                null,
                plan.AllowUserGeneration);
            if(!fresh.IsApplicable||!SamePlan(plan,fresh)){
                return new Result(false,0,"Material state changed after preflight. Analyze again before applying.");
            }

            int undoGroup=Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName("Omni: Apply Shaders In Place");
            Undo.RecordObject(store,"Omni: Apply Shaders In Place");
            string transactionId=Guid.NewGuid().ToString("N");
            store.BeginTransaction(transactionId);
            EditorUtility.SetDirty(store);
            AssetDatabase.SaveAssets();

            var added=new List<OmniMaterialShaderMappingStore.Entry>();
            var addedBuiltIns=new List<OmniMaterialShaderMappingStore.BuiltInReplacement>();
            var replacedBuiltIns=new List<OmniMaterialShaderMappingStore.BuiltInReplacement>();
            var addedDiagnostics=
                new List<OmniMaterialShaderMappingStore.DiagnosticReplacement>();
            var replacedDiagnostics=
                new List<OmniMaterialShaderMappingStore.DiagnosticReplacement>();
            var repairedDiagnostics=
                new List<OmniMaterialShaderMappingStore.DiagnosticReplacement>();
            try{
                for(int index=0;index<plan.Items.Count;index++){
                    PlanItem item=plan.Items[index];
                    if(store.Find(item.Material)!=null){
                        continue;
                    }

                    Undo.RecordObject(item.Material,"Omni: Apply Shaders In Place");
                    OmniMaterialShaderMappingStore.Entry entry=Capture(item.Material,item.TargetShader);
                    entry.TransactionId=transactionId;
                    store.Add(entry);
                    added.Add(entry);
                    ApplyShader(item.Material,item.TargetShader,entry);
                    EditorUtility.SetDirty(item.Material);
                    EditorUtility.SetDirty(store);
                    // 各Materialと台帳を同時に永続化し、Editor終了が途中に割り込んでも
                    // TransactionIdからこの処理分だけ復旧できるようにします。
                    AssetDatabase.SaveAssets();
                }

                for(int index=0;index<plan.BuiltInItems.Count;index++){
                    BuiltInPlanItem item=plan.BuiltInItems[index];
                    OmniMaterialShaderMappingStore.BuiltInReplacement replacement=
                        store.FindBuiltIn(item.OriginalMaterial,item.TargetShader);
                    if(replacement==null){
                        Material managed=CreateManagedBuiltInMaterial(item);
                        replacement=new OmniMaterialShaderMappingStore.BuiltInReplacement{
                            TransactionId=transactionId,
                            OriginalMaterial=item.OriginalMaterial,
                            ManagedMaterial=managed,
                            OriginalShader=item.SourceShader,
                            OmniShader=item.TargetShader,
                            SourceIdentity=BuiltInSourceIdentity(item.OriginalMaterial),
                        };
                        store.Add(replacement);
                        addedBuiltIns.Add(replacement);
                    }else if(replacement.ManagedMaterial==null||
                        replacement.ManagedMaterial.shader!=item.TargetShader){
                        throw new InvalidOperationException(
                            "Managed built-in Material has a conflicting or missing Shader: "+
                            item.AssetPath);
                    }

                    int changedReferences=ReplaceLoadedSceneMaterialReferences(
                        item.OriginalMaterial,replacement.ManagedMaterial,true,
                        "Omni: Replace Built-in Material");
                    if(changedReferences>0){
                        replacedBuiltIns.Add(replacement);
                    }
                    EditorUtility.SetDirty(store);
                    AssetDatabase.SaveAssets();
                }

                Shader diagnosticShader=plan.DiagnosticItems.Count>0
                    ?Shader.Find(DiagnosticShaderName):null;
                if(plan.DiagnosticItems.Count>0&&diagnosticShader==null){
                    throw new InvalidOperationException(
                        "Omni diagnostic Shader is missing: "+DiagnosticShaderName);
                }
                for(int index=0;index<plan.DiagnosticItems.Count;index++){
                    DiagnosticPlanItem item=plan.DiagnosticItems[index];
                    OmniMaterialShaderMappingStore.DiagnosticReplacement replacement=
                        store.FindDiagnostic(item.OriginalMaterial);
                    if(replacement==null){
                        Material managed=CreateManagedDiagnosticMaterial(item,diagnosticShader);
                        replacement=new OmniMaterialShaderMappingStore.DiagnosticReplacement{
                            TransactionId=transactionId,
                            OriginalMaterial=item.OriginalMaterial,
                            ManagedMaterial=managed,
                            OriginalShader=item.SourceShader,
                            DiagnosticShader=diagnosticShader,
                            SourceIdentity=BuiltInSourceIdentity(item.OriginalMaterial),
                            FailureReason=item.FailureReason,
                        };
                        store.Add(replacement);
                        addedDiagnostics.Add(replacement);
                    }else if(replacement.ManagedMaterial==null){
                        replacement.ManagedMaterial=
                            CreateManagedDiagnosticMaterial(item,diagnosticShader);
                        replacement.DiagnosticShader=diagnosticShader;
                        replacement.OriginalShader=item.SourceShader;
                        replacement.FailureReason=item.FailureReason;
                        repairedDiagnostics.Add(replacement);
                    }else if(replacement.ManagedMaterial.shader!=diagnosticShader){
                        throw new InvalidOperationException(
                            "Managed diagnostic Material has a conflicting or missing Shader: "+
                            item.AssetPath);
                    }

                    int changedReferences=ReplaceLoadedSceneMaterialReferences(
                        item.OriginalMaterial,replacement.ManagedMaterial,true,
                        "Omni: Show Unsupported Shader Diagnostic");
                    if(changedReferences>0){
                        replacedDiagnostics.Add(replacement);
                    }
                    EditorUtility.SetDirty(store);
                    AssetDatabase.SaveAssets();
                }

                for(int index=0;index<added.Count;index++){
                    added[index].TransactionId=string.Empty;
                }
                for(int index=0;index<addedBuiltIns.Count;index++){
                    addedBuiltIns[index].TransactionId=string.Empty;
                }
                for(int index=0;index<addedDiagnostics.Count;index++){
                    addedDiagnostics[index].TransactionId=string.Empty;
                }
                store.CompleteTransaction();
                EditorUtility.SetDirty(store);
                AssetDatabase.SaveAssets();
                Undo.CollapseUndoOperations(undoGroup);
                RadialGlobalRenderSystem.MarkDirty();
                return new Result(true,
                    added.Count+replacedBuiltIns.Count+replacedDiagnostics.Count,
                    string.Empty,plan.DiagnosticItems.Count,replacedDiagnostics.Count);
            }catch(Exception exception){
                for(int index=replacedDiagnostics.Count-1;index>=0;index--){
                    OmniMaterialShaderMappingStore.DiagnosticReplacement entry=
                        replacedDiagnostics[index];
                    ReplaceLoadedSceneMaterialReferences(
                        entry.ManagedMaterial,entry.OriginalMaterial,false,
                        "Omni: Roll Back Unsupported Shader Diagnostic");
                }
                for(int index=addedDiagnostics.Count-1;index>=0;index--){
                    OmniMaterialShaderMappingStore.DiagnosticReplacement entry=
                        addedDiagnostics[index];
                    store.Remove(entry);
                    if(entry.ManagedMaterial!=null){
                        AssetDatabase.DeleteAsset(AssetDatabase.GetAssetPath(entry.ManagedMaterial));
                    }
                }
                for(int index=repairedDiagnostics.Count-1;index>=0;index--){
                    OmniMaterialShaderMappingStore.DiagnosticReplacement entry=
                        repairedDiagnostics[index];
                    string managedPath=AssetDatabase.GetAssetPath(entry.ManagedMaterial);
                    entry.ManagedMaterial=null;
                    if(!string.IsNullOrEmpty(managedPath)){
                        AssetDatabase.DeleteAsset(managedPath);
                    }
                }
                for(int index=replacedBuiltIns.Count-1;index>=0;index--){
                    OmniMaterialShaderMappingStore.BuiltInReplacement entry=
                        replacedBuiltIns[index];
                    ReplaceLoadedSceneMaterialReferences(
                        entry.ManagedMaterial,entry.OriginalMaterial,false,
                        "Omni: Roll Back Built-in Material");
                }
                for(int index=addedBuiltIns.Count-1;index>=0;index--){
                    OmniMaterialShaderMappingStore.BuiltInReplacement entry=addedBuiltIns[index];
                    store.Remove(entry);
                    if(entry.ManagedMaterial!=null){
                        AssetDatabase.DeleteAsset(AssetDatabase.GetAssetPath(entry.ManagedMaterial));
                    }
                }
                for(int index=added.Count-1;index>=0;index--){
                    OmniMaterialShaderMappingStore.Entry entry=added[index];
                    RestoreOriginal(entry,true);
                    store.Remove(entry);
                }

                store.CompleteTransaction();
                EditorUtility.SetDirty(store);
                AssetDatabase.SaveAssets();
                for(int index=0;index<added.Count;index++){
                    SetRawRenderQueue(added[index].Material,added[index].OriginalRawRenderQueue);
                    EditorUtility.SetDirty(added[index].Material);
                }
                AssetDatabase.SaveAssets();
                Undo.RevertAllDownToGroup(undoGroup);
                return new Result(false,0,exception.Message);
            }
        }

        /// <summary>台帳内の適用済みMaterialを元Shaderへ戻し、利用者編集を保持します。</summary>
        public static Result RevertAll(bool dryRun){
            return RevertInternal(null,dryRun,includeBundledCatalogMaterials:false);
        }

        /// <summary>
        /// ロード済みSceneで使用中のMaterialだけを標準Shaderへ戻します。
        /// 未ロードSceneだけが利用する台帳項目には触れません。
        /// </summary>
        public static Result RevertLoadedScenes(bool dryRun){
            var materials=new HashSet<Material>();
            var usageCount=new Dictionary<Material,int>();
            CollectLoadedSceneMaterials(materials,usageCount);
            return RevertInternal(materials,dryRun,includeBundledCatalogMaterials:true);
        }

        /// <summary>明示されたMaterialだけを復元します。限定復元のテストにも使用します。</summary>
        public static Result Revert(IEnumerable<Material> materials,bool dryRun){
            var target=new HashSet<Material>();
            if(materials!=null){
                foreach(Material material in materials){
                    if(material!=null){
                        target.Add(material);
                    }
                }
            }
            return RevertInternal(target,dryRun,includeBundledCatalogMaterials:true);
        }

        private static Result RevertInternal(
            HashSet<Material> targetMaterials,bool dryRun,bool includeBundledCatalogMaterials){
            OmniMaterialShaderMappingStore store=GetStore(true);
            var issues=new List<string>();
            var entries=new List<OmniMaterialShaderMappingStore.Entry>();
            for(int index=0;index<store.Entries.Count;index++){
                OmniMaterialShaderMappingStore.Entry entry=store.Entries[index];
                if(targetMaterials!=null&&!targetMaterials.Contains(entry.Material)){
                    continue;
                }
                entries.Add(entry);
                if(entry.Material==null||entry.OriginalShader==null){
                    issues.Add("Mapping has a missing Material or source Shader: "+entry.MaterialGuid);
                }else if(entry.Material.shader!=entry.OmniShader){
                    issues.Add("Material Shader changed outside Omni: "+AssetDatabase.GetAssetPath(entry.Material));
                }
            }

            var bundled=new List<(Material Material,Shader Source)>();
            var builtInReplacements=
                new List<OmniMaterialShaderMappingStore.BuiltInReplacement>();
            for(int index=0;index<store.BuiltInReplacements.Count;index++){
                OmniMaterialShaderMappingStore.BuiltInReplacement entry=
                    store.BuiltInReplacements[index];
                if(targetMaterials!=null&&!targetMaterials.Contains(entry.ManagedMaterial)){
                    continue;
                }
                if(entry.OriginalMaterial==null||entry.ManagedMaterial==null||
                    entry.ManagedMaterial.shader!=entry.OmniShader){
                    issues.Add("Managed built-in Material mapping is missing or conflicting: "+
                        entry.SourceIdentity);
                    continue;
                }
                builtInReplacements.Add(entry);
            }
            var diagnosticReplacements=
                new List<OmniMaterialShaderMappingStore.DiagnosticReplacement>();
            for(int index=0;index<store.DiagnosticReplacements.Count;index++){
                OmniMaterialShaderMappingStore.DiagnosticReplacement entry=
                    store.DiagnosticReplacements[index];
                if(targetMaterials!=null&&!targetMaterials.Contains(entry.ManagedMaterial)){
                    continue;
                }
                if(entry.OriginalMaterial==null||entry.ManagedMaterial==null||
                    entry.ManagedMaterial.shader!=entry.DiagnosticShader){
                    issues.Add("Managed diagnostic Material mapping is missing or conflicting: "+
                        entry.SourceIdentity);
                    continue;
                }
                diagnosticReplacements.Add(entry);
            }
            if(includeBundledCatalogMaterials&&targetMaterials!=null){
                foreach(Material material in targetMaterials){
                    if(material==null||store.Find(material)!=null||
                        store.FindManagedBuiltIn(material)!=null||
                        store.FindManagedDiagnostic(material)!=null){
                        continue;
                    }
                    if(OmniShaderCatalogResolver.TryResolveSource(
                            material.shader,out Shader source,out _)){
                        bundled.Add((material,source));
                    }
                }
            }

            if(issues.Count>0){
                return new Result(false,0,string.Join("\n",issues));
            }

            if(dryRun){
                return new Result(
                    true,entries.Count+bundled.Count+builtInReplacements.Count+
                        diagnosticReplacements.Count,string.Empty);
            }

            int undoGroup=Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName("Omni: Restore Original Shaders");
            Undo.RecordObject(store,"Omni: Restore Original Shaders");
            var restoredQueues=new List<int>(entries.Count);
            for(int index=0;index<entries.Count;index++){
                OmniMaterialShaderMappingStore.Entry entry=entries[index];
                Undo.RecordObject(entry.Material,"Omni: Restore Original Shaders");
                restoredQueues.Add(RestoreOriginal(entry,false));
                store.Remove(entry);
            }

            for(int index=0;index<bundled.Count;index++){
                Material material=bundled[index].Material;
                Undo.RecordObject(material,"Omni: Restore Bundled Shader");
                SwitchShaderPreservingProperties(material,bundled[index].Source);
                EditorUtility.SetDirty(material);
            }

            for(int index=0;index<builtInReplacements.Count;index++){
                OmniMaterialShaderMappingStore.BuiltInReplacement entry=
                    builtInReplacements[index];
                ReplaceLoadedSceneMaterialReferences(
                    entry.ManagedMaterial,entry.OriginalMaterial,true,
                    "Omni: Restore Built-in Material");
            }
            for(int index=0;index<diagnosticReplacements.Count;index++){
                OmniMaterialShaderMappingStore.DiagnosticReplacement entry=
                    diagnosticReplacements[index];
                ReplaceLoadedSceneMaterialReferences(
                    entry.ManagedMaterial,entry.OriginalMaterial,true,
                    "Omni: Restore Unsupported Shader Material");
                string managedPath=AssetDatabase.GetAssetPath(entry.ManagedMaterial);
                store.Remove(entry);
                if(!string.IsNullOrEmpty(managedPath)){
                    AssetDatabase.DeleteAsset(managedPath);
                }
            }

            store.CompleteTransaction();
            EditorUtility.SetDirty(store);
            AssetDatabase.SaveAssets();
            Undo.CollapseUndoOperations(undoGroup);
            // Shader変更直後の最初の保存ではURPがSurface状態からQueueを再評価します。
            // 検証済みの明示値をその後に確定し、2回目の保存で永続化します。
            for(int index=0;index<entries.Count;index++){
                if(restoredQueues[index]>=0&&
                    entries[index].Material.HasProperty("_QueueControl")){
                    entries[index].Material.SetFloat("_QueueControl",1f);
                }
                SetRawRenderQueue(entries[index].Material,restoredQueues[index]);
                EditorUtility.SetDirty(entries[index].Material);
            }
            AssetDatabase.SaveAssets();
            RadialGlobalRenderSystem.MarkDirty();
            return new Result(
                true,entries.Count+bundled.Count+builtInReplacements.Count+
                    diagnosticReplacements.Count,string.Empty);
        }

        public static bool IsApplied(Material material){
            if(material==null){
                return false;
            }

            OmniMaterialShaderMappingStore store=GetStore(false);
            return store!=null&&store.Find(material)!=null;
        }

        public static bool TryGetDiagnosticReplacement(Material material,
            out Material original,out Shader originalShader,out string failureReason){
            original=null;
            originalShader=null;
            failureReason=string.Empty;
            if(material==null){
                return false;
            }
            OmniMaterialShaderMappingStore store=GetStore(false);
            OmniMaterialShaderMappingStore.DiagnosticReplacement entry=
                store!=null?store.FindManagedDiagnostic(material):null;
            if(entry==null){
                return false;
            }
            original=entry.OriginalMaterial;
            originalShader=entry.OriginalShader;
            failureReason=entry.FailureReason??string.Empty;
            return true;
        }

        /// <summary>
        /// 台帳に登録された標準／対数Shaderと、現在の割当が競合しているかを返します。
        /// </summary>
        public static bool TryGetAppliedShaderMapping(Material material,
            out Shader sourceShader,out Shader radialShader,out bool conflict){
            sourceShader=null;
            radialShader=null;
            conflict=false;
            if(material==null)
                return false;
            OmniMaterialShaderMappingStore store=GetStore(false);
            OmniMaterialShaderMappingStore.Entry entry=store!=null?store.Find(material):null;
            if(entry==null)
                return false;
            sourceShader=entry.OriginalShader;
            radialShader=entry.OmniShader;
            conflict=material.shader!=entry.OmniShader;
            return true;
        }

        private static Plan Analyze(HashSet<Material> materials,
            Dictionary<Material,int> usageCount,bool allowUserGeneration){
            var plan=new Plan{AllowUserGeneration=allowUserGeneration};
            OmniMaterialShaderMappingStore store=GetStore(false);
            foreach(Material material in materials){
                string path=AssetDatabase.GetAssetPath(material);
                if(string.IsNullOrEmpty(path)||!EditorUtility.IsPersistent(material)){
                    AddHardIssue(plan,material,"Material is not a persistent asset: "+material.name);
                    continue;
                }

                if(path.StartsWith("Packages/",StringComparison.OrdinalIgnoreCase)){
                    AddHardIssue(plan,material,"Package Material is read-only: "+path);
                    continue;
                }

                if(material.isVariant){
                    AddHardIssue(plan,material,
                        "Material Variant requires its parent to be analyzed explicitly: "+path);
                    continue;
                }

                OmniMaterialShaderMappingStore.Entry existing=store!=null?store.Find(material):null;
                if(existing!=null){
                    if(material.shader!=existing.OmniShader){
                        AddHardIssue(plan,material,
                            "Applied Material has a conflicting Shader: "+path);
                    }

                    continue;
                }

                string shaderPath=AssetDatabase.GetAssetPath(material.shader);
                if(OmniShaderCatalogResolver.IsBundledOmniShader(material.shader)||
                    material.HasProperty("_RadialGlobal_UseRadialTransform")||
                    RadialSourceResolver.IsGeneratedPath(shaderPath)){
                    plan.AlreadyRadialMaterials.Add(material);
                    continue;
                }
                if(IsBuiltInAssetPath(path)||IsBuiltInAssetPath(shaderPath)){
                    if(OmniShaderCatalogResolver.TryResolve(
                            material.shader,out Shader builtInTarget,out string builtInReason)){
                        plan.BuiltInItems.Add(new BuiltInPlanItem{
                            OriginalMaterial=material,
                            SourceShader=material.shader,
                            TargetShader=builtInTarget,
                            AssetPath=path,
                            StateHash=ComputeStateHash(material),
                        });
                    }else{
                        AddDiagnosticIssue(plan,material,path+
                            ": Built-in Material requires an exact managed replacement; Shader="+
                            (material.shader!=null?material.shader.name:"<missing>")+"; "+
                            builtInReason);
                    }
                    continue;
                }

                if(!RadialMaterialPreparationService.TryResolveRadialShader(
                        material.shader,allowUserGeneration,out Shader target,out _,out string reason)){
                    AddDiagnosticIssue(plan,material,path+": "+reason);
                    continue;
                }

                plan.Items.Add(new PlanItem{
                    Material=material,
                    SourceShader=material.shader,
                    TargetShader=target,
                    AssetPath=path,
                    StateHash=ComputeStateHash(material),
                });
                if(usageCount!=null&&usageCount.TryGetValue(material,out int count)&&count>1){
                    plan.SharedUsages.Add(path+": "+count+" loaded Scene references");
                }
            }

            plan.Items.Sort((left,right)=>string.CompareOrdinal(left.AssetPath,right.AssetPath));
            plan.BuiltInItems.Sort(
                (left,right)=>string.CompareOrdinal(left.AssetPath,right.AssetPath));
            plan.DiagnosticItems.Sort(
                (left,right)=>string.CompareOrdinal(left.AssetPath,right.AssetPath));
            return plan;
        }

        private static void AddHardIssue(Plan plan,Material material,string issue){
            plan.Issues.Add(issue);
            plan.HardIssues.Add(issue);
            if(material!=null){
                plan.ProblemMaterials.Add(material);
            }
        }

        private static void AddDiagnosticIssue(Plan plan,Material material,string issue){
            plan.Issues.Add(issue);
            plan.DiagnosticItems.Add(new DiagnosticPlanItem{
                OriginalMaterial=material,
                SourceShader=material!=null?material.shader:null,
                AssetPath=material!=null?AssetDatabase.GetAssetPath(material):string.Empty,
                StateHash=material!=null?ComputeStateHash(material):string.Empty,
                FailureReason=issue,
            });
            if(material!=null){
                plan.ProblemMaterials.Add(material);
            }
        }

        private static void CollectLoadedSceneMaterials(
            HashSet<Material> materials,Dictionary<Material,int> usageCount){
            foreach(Renderer renderer in RadialSceneMaterialState.EnumerateRenderers()){
                AddMaterials(renderer.sharedMaterials,materials,usageCount);
            }

            foreach(Terrain terrain in RadialSceneMaterialState.EnumerateTerrains()){
                AddMaterial(terrain.materialTemplate,materials,usageCount);
            }

            foreach(DecalProjector projector in RadialSceneMaterialState.EnumerateDecalProjectors()){
                AddMaterial(projector.material,materials,usageCount);
            }
        }

        private static void AddLoadedSceneScopeDetails(Plan plan,HashSet<Material> materials){
            plan.InvestigatedScopes.Add("Loaded Scenes (active and inactive objects)");
            AddLoadedSceneUsages(plan,materials);
            AddProjectAssetUsages(plan,materials);
            plan.InvestigatedScopes.Add("Project Scene and Prefab dependencies");
            plan.UninvestigatedScopes.Add(
                "Runtime-created Materials and references loaded only by custom code or remote content");
        }

        private static void AddLoadedSceneUsages(Plan plan,HashSet<Material> materials){
            foreach(Renderer renderer in RadialSceneMaterialState.EnumerateRenderers()){
                Material[] slots=renderer.sharedMaterials;
                for(int slot=0;slot<slots.Length;slot++){
                    if(slots[slot]!=null&&materials.Contains(slots[slot])){
                        List<string> destinations=plan.ProblemMaterials.Contains(slots[slot])
                            ?plan.LoadedUsageLocations
                            :null;
                        destinations?.Add(
                            AssetDatabase.GetAssetPath(slots[slot])+" -> "+
                            DescribeOwner(renderer.gameObject,"Renderer",slot));
                    }
                }
            }
            foreach(Terrain terrain in RadialSceneMaterialState.EnumerateTerrains()){
                Material material=terrain.materialTemplate;
                if(material!=null&&materials.Contains(material)&&
                    plan.ProblemMaterials.Contains(material)){
                    plan.LoadedUsageLocations.Add(
                        AssetDatabase.GetAssetPath(material)+" -> "+
                        DescribeOwner(terrain.gameObject,"Terrain",0));
                }
            }
            foreach(DecalProjector projector in RadialSceneMaterialState.EnumerateDecalProjectors()){
                Material material=projector.material;
                if(material!=null&&materials.Contains(material)&&
                    plan.ProblemMaterials.Contains(material)){
                    plan.LoadedUsageLocations.Add(
                        AssetDatabase.GetAssetPath(material)+" -> "+
                        DescribeOwner(projector.gameObject,"Decal",0));
                }
            }
            plan.LoadedUsageLocations.Sort(StringComparer.Ordinal);
        }

        private static string DescribeOwner(GameObject owner,string kind,int slot){
            string path=owner.name;
            Transform parent=owner.transform.parent;
            while(parent!=null){
                path=parent.name+"/"+path;
                parent=parent.parent;
            }
            return owner.scene.name+"/"+path+" ["+kind+" slot "+slot+"]";
        }

        private static bool IsBuiltInAssetPath(string path){
            return !string.IsNullOrEmpty(path)&&
                (path.StartsWith("Library/",StringComparison.OrdinalIgnoreCase)||
                 path.StartsWith("Resources/",StringComparison.OrdinalIgnoreCase));
        }

        private static Material CreateManagedBuiltInMaterial(BuiltInPlanItem item){
            EnsureAssetFolder(OmniGeneratedAssetPaths.ManagedBuiltInMaterialRoot);
            string identity=BuiltInSourceIdentity(item.OriginalMaterial)+"|"+
                item.TargetShader.name;
            string hash=ComputeTextHash(identity).Substring(0,16);
            string path=OmniGeneratedAssetPaths.ManagedBuiltInMaterialRoot+
                "/BuiltIn_"+hash+".mat";
            Material existing=AssetDatabase.LoadAssetAtPath<Material>(path);
            if(existing!=null){
                if(existing.shader!=item.TargetShader){
                    throw new InvalidOperationException(
                        "Managed built-in Material path is already occupied by a conflicting asset: "+path);
                }
                return existing;
            }

            var managed=new Material(item.OriginalMaterial){
                name=item.OriginalMaterial.name+" (Omni Managed)",
            };
            AssetDatabase.CreateAsset(managed,path);
            OmniMaterialShaderMappingStore.Entry snapshot=Capture(managed,item.TargetShader);
            ApplyShader(managed,item.TargetShader,snapshot);
            EditorUtility.SetDirty(managed);
            AssetDatabase.SaveAssets();
            return managed;
        }

        private static Material CreateManagedDiagnosticMaterial(
            DiagnosticPlanItem item,Shader diagnosticShader){
            EnsureAssetFolder(OmniGeneratedAssetPaths.ManagedDiagnosticMaterialRoot);
            string identity=BuiltInSourceIdentity(item.OriginalMaterial)+"|"+
                DiagnosticShaderName;
            string hash=ComputeTextHash(identity).Substring(0,16);
            string path=OmniGeneratedAssetPaths.ManagedDiagnosticMaterialRoot+
                "/Unsupported_"+hash+".mat";
            Material existing=AssetDatabase.LoadAssetAtPath<Material>(path);
            if(existing!=null){
                if(existing.shader!=diagnosticShader){
                    throw new InvalidOperationException(
                        "Managed diagnostic Material path is occupied by a conflicting asset: "+path);
                }
                return existing;
            }

            var managed=new Material(diagnosticShader){
                name=item.OriginalMaterial.name+" (Omni Conversion Error)",
            };
            if(managed.HasProperty("_RadialGlobal_UseRadialTransform")){
                // 診断置換対象は通常のUnity Transformを持つため、shared transform契約を
                // 明示します。0のままではRadialCamera下でnative clipへ縮退し、診断面が消えます。
                managed.SetFloat("_RadialGlobal_UseRadialTransform",-1f);
            }
            // SRPDefaultUnlit is selected from the transparent renderer list. The diagnostic
            // pass still uses Blend One Zero, alpha=1 and ZWrite On, so the surface is opaque.
            managed.renderQueue=diagnosticShader.renderQueue;
            AssetDatabase.CreateAsset(managed,path);
            EditorUtility.SetDirty(managed);
            AssetDatabase.SaveAssets();
            return managed;
        }

        private static string BuiltInSourceIdentity(Material material){
            if(material==null){
                return "<missing>";
            }
            return AssetDatabase.GetAssetPath(material)+"|"+material.name+"|"+
                (material.shader!=null?material.shader.name:"<missing shader>");
        }

        private static void EnsureAssetFolder(string path){
            string[] parts=path.Split('/');
            string current=parts[0];
            for(int index=1;index<parts.Length;index++){
                string next=current+"/"+parts[index];
                if(!AssetDatabase.IsValidFolder(next)){
                    AssetDatabase.CreateFolder(current,parts[index]);
                }
                current=next;
            }
        }

        private static int ReplaceLoadedSceneMaterialReferences(
            Material from,Material to,bool recordUndo,string undoName){
            if(from==null||to==null||from==to){
                return 0;
            }

            int changed=0;
            foreach(Renderer renderer in RadialSceneMaterialState.EnumerateRenderers()){
                Material[] slots=renderer.sharedMaterials;
                bool rendererChanged=false;
                for(int slot=0;slot<slots.Length;slot++){
                    if(slots[slot]!=from){
                        continue;
                    }
                    if(!rendererChanged&&recordUndo){
                        Undo.RecordObject(renderer,undoName);
                    }
                    rendererChanged=true;
                    slots[slot]=to;
                    changed++;
                }
                if(rendererChanged){
                    renderer.sharedMaterials=slots;
                    EditorUtility.SetDirty(renderer);
                }
            }

            foreach(Terrain terrain in RadialSceneMaterialState.EnumerateTerrains()){
                if(terrain.materialTemplate!=from){
                    continue;
                }
                if(recordUndo){
                    Undo.RecordObject(terrain,undoName);
                }
                terrain.materialTemplate=to;
                EditorUtility.SetDirty(terrain);
                changed++;
            }

            foreach(DecalProjector projector in RadialSceneMaterialState.EnumerateDecalProjectors()){
                if(projector.material!=from){
                    continue;
                }
                if(recordUndo){
                    Undo.RecordObject(projector,undoName);
                }
                projector.material=to;
                EditorUtility.SetDirty(projector);
                changed++;
            }
            return changed;
        }

        internal static void SetStoreForTests(OmniMaterialShaderMappingStore store){
            s_StoreOverrideForTests=store;
        }

        private static OmniMaterialShaderMappingStore GetStore(bool create){
            if(s_StoreOverrideForTests!=null){
                return s_StoreOverrideForTests;
            }
            OmniMaterialShaderMappingStore store=
                AssetDatabase.LoadAssetAtPath<OmniMaterialShaderMappingStore>(
                    OmniGeneratedAssetPaths.MaterialMappingPath);
            return store==null&&create?OmniMaterialShaderMappingStore.LoadOrCreate():store;
        }

        private static OmniMaterialShaderMappingStore.Entry Capture(Material material,Shader target){
            AssetDatabase.TryGetGUIDAndLocalFileIdentifier(material,out string guid,out long localId);
            return new OmniMaterialShaderMappingStore.Entry{
                Material=material,
                OriginalShader=material.shader,
                OmniShader=target,
                MaterialGuid=guid,
                MaterialLocalId=localId,
                OriginalRawRenderQueue=GetRawRenderQueue(material),
                OriginalKeywords=(string[])material.shaderKeywords.Clone(),
                OriginalInstancing=material.enableInstancing,
                OriginalDoubleSidedGi=material.doubleSidedGI,
                OriginalGiFlags=material.globalIlluminationFlags,
                OriginalPasses=CapturePasses(material),
            };
        }

        private static void ApplyShader(
            Material material,Shader target,OmniMaterialShaderMappingStore.Entry entry){
            SwitchShaderPreservingProperties(material,target);
            SetRawRenderQueue(material,entry.OriginalRawRenderQueue);
            ApplyDefinedKeywords(material,entry.OriginalKeywords);
            material.enableInstancing=entry.OriginalInstancing;
            material.doubleSidedGI=entry.OriginalDoubleSidedGi;
            material.globalIlluminationFlags=entry.OriginalGiFlags;
            RestorePasses(material,entry.OriginalPasses);
            entry.AppliedRawRenderQueue=GetRawRenderQueue(material);
            entry.AppliedKeywords=(string[])material.shaderKeywords.Clone();
            entry.AppliedInstancing=material.enableInstancing;
            entry.AppliedDoubleSidedGi=material.doubleSidedGI;
            entry.AppliedGiFlags=material.globalIlluminationFlags;
            entry.AppliedPasses=CapturePasses(material);
        }

        private static int RestoreOriginal(
            OmniMaterialShaderMappingStore.Entry entry,bool forceSnapshot){
            Material material=entry.Material;
            int currentRawRenderQueue=GetRawRenderQueue(material);
            bool queueUnchanged=currentRawRenderQueue==entry.AppliedRawRenderQueue;
            bool hasCurrentQueueControl=material.HasProperty("_QueueControl");
            float currentQueueControl=hasCurrentQueueControl
                ?material.GetFloat("_QueueControl")
                :0f;
            string[] currentKeywords=(string[])material.shaderKeywords.Clone();
            bool keywordsUnchanged=SameStrings(currentKeywords,entry.AppliedKeywords);
            bool instancingUnchanged=material.enableInstancing==entry.AppliedInstancing;
            bool doubleSidedUnchanged=material.doubleSidedGI==entry.AppliedDoubleSidedGi;
            bool giUnchanged=material.globalIlluminationFlags==entry.AppliedGiFlags;
            bool passesUnchanged=PassesMatch(material,entry.AppliedPasses);
            SwitchShaderPreservingProperties(material,entry.OriginalShader);
            if(forceSnapshot||keywordsUnchanged){
                ApplyDefinedKeywords(material,entry.OriginalKeywords);
            }else{
                ApplyDefinedKeywords(material,currentKeywords);
            }
            if(forceSnapshot||instancingUnchanged){
                material.enableInstancing=entry.OriginalInstancing;
            }
            if(forceSnapshot||doubleSidedUnchanged){
                material.doubleSidedGI=entry.OriginalDoubleSidedGi;
            }
            if(forceSnapshot||giUnchanged){
                material.globalIlluminationFlags=entry.OriginalGiFlags;
            }
            if(forceSnapshot||passesUnchanged){
                RestorePasses(material,entry.OriginalPasses);
            }
            if(!forceSnapshot&&!queueUnchanged&&hasCurrentQueueControl&&
                material.HasProperty("_QueueControl")){
                material.SetFloat("_QueueControl",currentQueueControl);
            }
            // Shader依存状態の再構築後に設定しないと、URP keyword更新がQueueを既定値へ戻します。
            int restoredRawQueue=forceSnapshot||queueUnchanged
                ?entry.OriginalRawRenderQueue
                :currentRawRenderQueue;
            SetRawRenderQueue(material,restoredRawQueue);
            EditorUtility.SetDirty(material);
            return restoredRawQueue;
        }

        private static List<OmniMaterialShaderMappingStore.PassState> CapturePasses(Material material){
            var result=new List<OmniMaterialShaderMappingStore.PassState>();
            for(int index=0;index<material.passCount;index++){
                string name=material.GetPassName(index);
                result.Add(new OmniMaterialShaderMappingStore.PassState{
                    Name=name,
                    Enabled=material.GetShaderPassEnabled(name),
                });
            }

            return result;
        }

        private static void RestorePasses(
            Material material,List<OmniMaterialShaderMappingStore.PassState> passes){
            if(passes==null){
                return;
            }

            for(int index=0;index<passes.Count;index++){
                if(material.FindPass(passes[index].Name)>=0){
                    material.SetShaderPassEnabled(passes[index].Name,passes[index].Enabled);
                }
            }
        }

        private static bool PassesMatch(
            Material material,List<OmniMaterialShaderMappingStore.PassState> expected){
            if(expected==null){
                return true;
            }
            for(int index=0;index<expected.Count;index++){
                if(material.FindPass(expected[index].Name)>=0&&
                    material.GetShaderPassEnabled(expected[index].Name)!=expected[index].Enabled){
                    return false;
                }
            }
            return true;
        }

        private static bool SameStrings(string[] left,string[] right){
            left=left??Array.Empty<string>();
            right=right??Array.Empty<string>();
            if(left.Length!=right.Length){
                return false;
            }
            Array.Sort(left,StringComparer.Ordinal);
            Array.Sort(right,StringComparer.Ordinal);
            for(int index=0;index<left.Length;index++){
                if(!string.Equals(left[index],right[index],StringComparison.Ordinal)){
                    return false;
                }
            }
            return true;
        }

        private static void ApplyDefinedKeywords(Material material,string[] names){
            material.shaderKeywords=Array.Empty<string>();
            if(material.shader==null||names==null){
                return;
            }
            for(int index=0;index<names.Length;index++){
                var keyword=new LocalKeyword(material.shader,names[index]);
                if(keyword.isValid){
                    material.SetKeyword(keyword,true);
                }
            }
        }

        private static void SetRawRenderQueue(Material material,int rawQueue){
            if(rawQueue>=0){
                material.renderQueue=rawQueue;
                return;
            }
            var serialized=new SerializedObject(material);
            SerializedProperty property=serialized.FindProperty("m_CustomRenderQueue");
            if(property==null){
                material.renderQueue=rawQueue;
                return;
            }
            property.intValue=rawQueue;
            serialized.ApplyModifiedPropertiesWithoutUndo();
        }

        private static void SwitchShaderPreservingProperties(Material material,Shader shader){
            // 6.5系の孤立Material復元で実績のある順序です。先に切替先Shaderを設定し、
            // その後に切替直前のMaterial snapshotを写すことで、URPのShader変更時初期化から
            // Texture scale/offset、Surface、Queueなどのserialized値を保護します。
            var snapshot=new Material(material);
            try{
                material.shader=shader;
                material.CopyPropertiesFromMaterial(snapshot);
            }finally{
                UnityEngine.Object.DestroyImmediate(snapshot);
            }
        }

        private static int GetRawRenderQueue(Material material){
            var serialized=new SerializedObject(material);
            SerializedProperty property=serialized.FindProperty("m_CustomRenderQueue");
            return property!=null?property.intValue:material.rawRenderQueue;
        }

        private static IEnumerable<Material> GetMaterials(Plan plan){
            for(int index=0;index<plan.Items.Count;index++){
                yield return plan.Items[index].Material;
            }
            for(int index=0;index<plan.BuiltInItems.Count;index++){
                yield return plan.BuiltInItems[index].OriginalMaterial;
            }
            for(int index=0;index<plan.DiagnosticItems.Count;index++){
                yield return plan.DiagnosticItems[index].OriginalMaterial;
            }
        }

        private static bool SamePlan(Plan expected,Plan actual){
            if(expected.Items.Count!=actual.Items.Count||
                expected.BuiltInItems.Count!=actual.BuiltInItems.Count||
                expected.DiagnosticItems.Count!=actual.DiagnosticItems.Count){
                return false;
            }
            for(int index=0;index<expected.Items.Count;index++){
                if(expected.Items[index].Material!=actual.Items[index].Material||
                    expected.Items[index].SourceShader!=actual.Items[index].SourceShader||
                    expected.Items[index].TargetShader!=actual.Items[index].TargetShader||
                    !string.Equals(expected.Items[index].StateHash,actual.Items[index].StateHash,
                        StringComparison.Ordinal)){
                    return false;
                }
            }
            for(int index=0;index<expected.BuiltInItems.Count;index++){
                if(expected.BuiltInItems[index].OriginalMaterial!=
                        actual.BuiltInItems[index].OriginalMaterial||
                    expected.BuiltInItems[index].SourceShader!=
                        actual.BuiltInItems[index].SourceShader||
                    expected.BuiltInItems[index].TargetShader!=
                        actual.BuiltInItems[index].TargetShader||
                    !string.Equals(expected.BuiltInItems[index].StateHash,
                        actual.BuiltInItems[index].StateHash,StringComparison.Ordinal)){
                    return false;
                }
            }
            for(int index=0;index<expected.DiagnosticItems.Count;index++){
                if(expected.DiagnosticItems[index].OriginalMaterial!=
                        actual.DiagnosticItems[index].OriginalMaterial||
                    expected.DiagnosticItems[index].SourceShader!=
                        actual.DiagnosticItems[index].SourceShader||
                    !string.Equals(expected.DiagnosticItems[index].StateHash,
                        actual.DiagnosticItems[index].StateHash,StringComparison.Ordinal)||
                    !string.Equals(expected.DiagnosticItems[index].FailureReason,
                        actual.DiagnosticItems[index].FailureReason,StringComparison.Ordinal)){
                    return false;
                }
            }
            return true;
        }

        private static string ComputeStateHash(Material material){
            string json=EditorJsonUtility.ToJson(material,false);
            return ComputeTextHash(json);
        }

        private static string ComputeTextHash(string text){
            using(SHA256 sha=SHA256.Create()){
                byte[] hash=sha.ComputeHash(Encoding.UTF8.GetBytes(text));
                var builder=new StringBuilder(hash.Length*2);
                for(int index=0;index<hash.Length;index++){
                    builder.Append(hash[index].ToString("x2"));
                }
                return builder.ToString();
            }
        }

        internal static Result RecoverInterruptedTransaction(){
            OmniMaterialShaderMappingStore store=GetStore(false);
            if(store==null||!store.TransactionInProgress){
                return new Result(true,0,string.Empty);
            }

            string transactionId=store.TransactionId;
            var pending=new List<OmniMaterialShaderMappingStore.Entry>();
            for(int index=0;index<store.Entries.Count;index++){
                OmniMaterialShaderMappingStore.Entry entry=store.Entries[index];
                if(string.Equals(entry.TransactionId,transactionId,StringComparison.Ordinal)){
                    pending.Add(entry);
                }
            }
            var pendingBuiltIns=
                new List<OmniMaterialShaderMappingStore.BuiltInReplacement>();
            for(int index=0;index<store.BuiltInReplacements.Count;index++){
                OmniMaterialShaderMappingStore.BuiltInReplacement entry=
                    store.BuiltInReplacements[index];
                if(string.Equals(entry.TransactionId,transactionId,StringComparison.Ordinal)){
                    pendingBuiltIns.Add(entry);
                }
            }
            var pendingDiagnostics=
                new List<OmniMaterialShaderMappingStore.DiagnosticReplacement>();
            for(int index=0;index<store.DiagnosticReplacements.Count;index++){
                OmniMaterialShaderMappingStore.DiagnosticReplacement entry=
                    store.DiagnosticReplacements[index];
                if(string.Equals(entry.TransactionId,transactionId,StringComparison.Ordinal)){
                    pendingDiagnostics.Add(entry);
                }
            }

            for(int index=0;index<pending.Count;index++){
                OmniMaterialShaderMappingStore.Entry entry=pending[index];
                if(entry.Material==null||entry.OriginalShader==null||
                    (entry.Material.shader!=entry.OmniShader&&entry.Material.shader!=entry.OriginalShader)){
                    return new Result(false,0,
                        "Interrupted Material transaction requires manual resolution: "+
                        (entry.MaterialGuid??"(missing guid)"));
                }
            }
            for(int index=0;index<pendingBuiltIns.Count;index++){
                OmniMaterialShaderMappingStore.BuiltInReplacement entry=pendingBuiltIns[index];
                if(entry.OriginalMaterial==null||entry.ManagedMaterial==null||
                    entry.ManagedMaterial.shader!=entry.OmniShader){
                    return new Result(false,0,
                        "Interrupted managed built-in Material transaction requires manual resolution: "+
                        entry.SourceIdentity);
                }
            }
            for(int index=0;index<pendingDiagnostics.Count;index++){
                OmniMaterialShaderMappingStore.DiagnosticReplacement entry=
                    pendingDiagnostics[index];
                if(entry.OriginalMaterial==null||entry.ManagedMaterial==null||
                    entry.ManagedMaterial.shader!=entry.DiagnosticShader){
                    return new Result(false,0,
                        "Interrupted diagnostic Material transaction requires manual resolution: "+
                        entry.SourceIdentity);
                }
            }

            for(int index=pending.Count-1;index>=0;index--){
                OmniMaterialShaderMappingStore.Entry entry=pending[index];
                if(entry.Material.shader==entry.OmniShader){
                    RestoreOriginal(entry,true);
                }
                store.Remove(entry);
            }
            for(int index=pendingBuiltIns.Count-1;index>=0;index--){
                OmniMaterialShaderMappingStore.BuiltInReplacement entry=pendingBuiltIns[index];
                ReplaceLoadedSceneMaterialReferences(
                    entry.ManagedMaterial,entry.OriginalMaterial,false,
                    "Omni: Recover Built-in Material");
                string managedPath=AssetDatabase.GetAssetPath(entry.ManagedMaterial);
                store.Remove(entry);
                if(!string.IsNullOrEmpty(managedPath)){
                    AssetDatabase.DeleteAsset(managedPath);
                }
            }
            for(int index=pendingDiagnostics.Count-1;index>=0;index--){
                OmniMaterialShaderMappingStore.DiagnosticReplacement entry=
                    pendingDiagnostics[index];
                ReplaceLoadedSceneMaterialReferences(
                    entry.ManagedMaterial,entry.OriginalMaterial,false,
                    "Omni: Recover Unsupported Shader Diagnostic");
                string managedPath=AssetDatabase.GetAssetPath(entry.ManagedMaterial);
                store.Remove(entry);
                if(!string.IsNullOrEmpty(managedPath)){
                    AssetDatabase.DeleteAsset(managedPath);
                }
            }
            store.CompleteTransaction();
            EditorUtility.SetDirty(store);
            AssetDatabase.SaveAssets();
            RadialGlobalRenderSystem.MarkDirty();
            return new Result(true,pending.Count+pendingBuiltIns.Count+
                pendingDiagnostics.Count,string.Empty);
        }

        private static void AddMaterials(
            Material[] source,HashSet<Material> materials,Dictionary<Material,int> usageCount){
            if(source==null){
                return;
            }
            for(int index=0;index<source.Length;index++){
                AddMaterial(source[index],materials,usageCount);
            }
        }

        private static void AddMaterial(
            Material material,HashSet<Material> materials,Dictionary<Material,int> usageCount){
            if(material==null){
                return;
            }
            materials.Add(material);
            if(usageCount.TryGetValue(material,out int count)){
                usageCount[material]=count+1;
            }else{
                usageCount.Add(material,1);
            }
        }

        private static void AddProjectAssetUsages(Plan plan,HashSet<Material> materials){
            var materialPaths=new Dictionary<string,Material>(StringComparer.OrdinalIgnoreCase);
            foreach(Material material in materials){
                if(plan.ProblemMaterials.Count>0&&!plan.ProblemMaterials.Contains(material)){
                    continue;
                }
                string path=AssetDatabase.GetAssetPath(material);
                if(!string.IsNullOrEmpty(path)){
                    materialPaths[path]=material;
                }
            }
            if(materialPaths.Count==0){
                return;
            }

            var assetPaths=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach(string guid in AssetDatabase.FindAssets("t:Scene")){
                assetPaths.Add(AssetDatabase.GUIDToAssetPath(guid));
            }
            foreach(string guid in AssetDatabase.FindAssets("t:Prefab")){
                assetPaths.Add(AssetDatabase.GUIDToAssetPath(guid));
            }

            foreach(string assetPath in assetPaths){
                string[] dependencies=AssetDatabase.GetDependencies(assetPath,true);
                for(int index=0;index<dependencies.Length;index++){
                    if(materialPaths.ContainsKey(dependencies[index])){
                        plan.UsageLocations.Add(assetPath+" -> "+dependencies[index]);
                    }
                }
            }
            plan.UsageLocations.Sort(StringComparer.Ordinal);
        }
    }

    /// <summary>Undo/Redo後に描画側のMaterial分類を再評価します。</summary>
    [InitializeOnLoad]
    internal static class OmniMaterialShaderSwitchUndoBridge{
        static OmniMaterialShaderSwitchUndoBridge(){
            Undo.undoRedoPerformed+=OnUndoRedo;
            EditorApplication.delayCall+=RecoverInterruptedTransaction;
        }

        private static void OnUndoRedo(){
            RadialGlobalRenderSystem.MarkDirty();
        }

        private static void RecoverInterruptedTransaction(){
            OmniMaterialShaderSwitchService.Result result=
                OmniMaterialShaderSwitchService.RecoverInterruptedTransaction();
            if(!result.Succeeded){
                Debug.LogError("[Omni Material] "+result.Reason);
            }else if(result.Changed>0){
                Debug.LogWarning(
                    "[Omni Material] Recovered "+result.Changed+
                    " Material(s) from an interrupted Shader switch transaction.");
            }
        }
    }
}
