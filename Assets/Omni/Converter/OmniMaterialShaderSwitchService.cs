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
        private static OmniMaterialShaderMappingStore s_StoreOverrideForTests;
        public sealed class PlanItem{
            public Material Material;
            public Shader SourceShader;
            public Shader TargetShader;
            public string AssetPath;
            public string StateHash;
        }

        public sealed class Plan{
            public readonly List<PlanItem> Items=new List<PlanItem>();
            public readonly List<string> Issues=new List<string>();
            public readonly List<string> SharedUsages=new List<string>();
            public readonly List<string> UsageLocations=new List<string>();
            public readonly List<string> InvestigatedScopes=new List<string>();
            public readonly List<string> UninvestigatedScopes=new List<string>();
            public bool IsApplicable=>this.Issues.Count==0;
        }

        public readonly struct Result{
            public Result(bool succeeded,int changed,string reason){
                this.Succeeded=succeeded;
                this.Changed=changed;
                this.Reason=reason??string.Empty;
            }

            public bool Succeeded{get;}
            public int Changed{get;}
            public string Reason{get;}
        }

        /// <summary>ロード済みSceneの永続Materialを重複なく収集し、変更せずに解析します。</summary>
        public static Plan AnalyzeLoadedScenes(){
            var materials=new HashSet<Material>();
            var usageCount=new Dictionary<Material,int>();
            foreach(Renderer renderer in RadialSceneMaterialState.EnumerateRenderers()){
                AddMaterials(renderer.sharedMaterials,materials,usageCount);
            }

            foreach(Terrain terrain in RadialSceneMaterialState.EnumerateTerrains()){
                AddMaterial(terrain.materialTemplate,materials,usageCount);
            }

            foreach(DecalProjector projector in RadialSceneMaterialState.EnumerateDecalProjectors()){
                AddMaterial(projector.material,materials,usageCount);
            }

            Plan plan=Analyze(materials,usageCount);
            plan.InvestigatedScopes.Add("Loaded Scenes (active and inactive objects)");
            AddProjectAssetUsages(plan,materials);
            plan.InvestigatedScopes.Add("Project Scene and Prefab dependencies");
            plan.UninvestigatedScopes.Add(
                "Runtime-created Materials and references loaded only by custom code or remote content");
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

            Plan plan=Analyze(unique,null);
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
            var fresh=Analyze(GetMaterials(plan.Items));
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

                for(int index=0;index<added.Count;index++){
                    added[index].TransactionId=string.Empty;
                }
                store.CompleteTransaction();
                EditorUtility.SetDirty(store);
                AssetDatabase.SaveAssets();
                Undo.CollapseUndoOperations(undoGroup);
                RadialGlobalRenderSystem.MarkDirty();
                return new Result(true,added.Count,string.Empty);
            }catch(Exception exception){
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
            OmniMaterialShaderMappingStore store=GetStore(true);
            var issues=new List<string>();
            for(int index=0;index<store.Entries.Count;index++){
                OmniMaterialShaderMappingStore.Entry entry=store.Entries[index];
                if(entry.Material==null||entry.OriginalShader==null){
                    issues.Add("Mapping has a missing Material or source Shader: "+entry.MaterialGuid);
                }else if(entry.Material.shader!=entry.OmniShader){
                    issues.Add("Material Shader changed outside Omni: "+AssetDatabase.GetAssetPath(entry.Material));
                }
            }

            if(issues.Count>0){
                return new Result(false,0,string.Join("\n",issues));
            }

            if(dryRun){
                return new Result(true,store.Entries.Count,string.Empty);
            }

            int undoGroup=Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName("Omni: Restore Original Shaders");
            Undo.RecordObject(store,"Omni: Restore Original Shaders");
            var entries=new List<OmniMaterialShaderMappingStore.Entry>(store.Entries);
            var restoredQueues=new List<int>(entries.Count);
            for(int index=0;index<entries.Count;index++){
                OmniMaterialShaderMappingStore.Entry entry=entries[index];
                Undo.RecordObject(entry.Material,"Omni: Restore Original Shaders");
                restoredQueues.Add(RestoreOriginal(entry,false));
                store.Remove(entry);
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
            return new Result(true,entries.Count,string.Empty);
        }

        public static bool IsApplied(Material material){
            if(material==null){
                return false;
            }

            OmniMaterialShaderMappingStore store=GetStore(false);
            return store!=null&&store.Find(material)!=null;
        }

        private static Plan Analyze(
            HashSet<Material> materials,Dictionary<Material,int> usageCount){
            var plan=new Plan();
            OmniMaterialShaderMappingStore store=GetStore(false);
            foreach(Material material in materials){
                string path=AssetDatabase.GetAssetPath(material);
                if(string.IsNullOrEmpty(path)||!EditorUtility.IsPersistent(material)){
                    plan.Issues.Add("Material is not a persistent asset: "+material.name);
                    continue;
                }

                if(path.StartsWith("Packages/",StringComparison.OrdinalIgnoreCase)){
                    plan.Issues.Add("Package Material is read-only: "+path);
                    continue;
                }

                if(material.isVariant){
                    plan.Issues.Add("Material Variant requires its parent to be analyzed explicitly: "+path);
                    continue;
                }

                OmniMaterialShaderMappingStore.Entry existing=store!=null?store.Find(material):null;
                if(existing!=null){
                    if(material.shader!=existing.OmniShader){
                        plan.Issues.Add("Applied Material has a conflicting Shader: "+path);
                    }

                    continue;
                }

                if(!RadialMaterialPreparationService.TryResolveRadialShader(
                        material.shader,false,out Shader target,out _,out string reason)){
                    plan.Issues.Add(path+": "+reason);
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
            return plan;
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

        private static IEnumerable<Material> GetMaterials(List<PlanItem> items){
            for(int index=0;index<items.Count;index++){
                yield return items[index].Material;
            }
        }

        private static bool SamePlan(Plan expected,Plan actual){
            if(expected.Items.Count!=actual.Items.Count){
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
            return true;
        }

        private static string ComputeStateHash(Material material){
            string json=EditorJsonUtility.ToJson(material,false);
            using(SHA256 sha=SHA256.Create()){
                byte[] hash=sha.ComputeHash(Encoding.UTF8.GetBytes(json));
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

            for(int index=0;index<pending.Count;index++){
                OmniMaterialShaderMappingStore.Entry entry=pending[index];
                if(entry.Material==null||entry.OriginalShader==null||
                    (entry.Material.shader!=entry.OmniShader&&entry.Material.shader!=entry.OriginalShader)){
                    return new Result(false,0,
                        "Interrupted Material transaction requires manual resolution: "+
                        (entry.MaterialGuid??"(missing guid)"));
                }
            }

            for(int index=pending.Count-1;index>=0;index--){
                OmniMaterialShaderMappingStore.Entry entry=pending[index];
                if(entry.Material.shader==entry.OmniShader){
                    RestoreOriginal(entry,true);
                }
                store.Remove(entry);
            }
            store.CompleteTransaction();
            EditorUtility.SetDirty(store);
            AssetDatabase.SaveAssets();
            RadialGlobalRenderSystem.MarkDirty();
            return new Result(true,pending.Count,string.Empty);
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
