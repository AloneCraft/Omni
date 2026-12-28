using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using Omni.Localization;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace Omni.Converter{
    /// <summary>
    /// 書込可能なMaterialはShaderを切り替え、読取専用のMaterialは管理用の写しへ参照を切り替えます。
    /// 解析と変更を分離し、対象が1件でも不正なら書き込み前に停止します。
    /// </summary>
    public static class OmniMaterialShaderSwitchService{
        public const string DiagnosticShaderName="Omni/Radial/Diagnostics/UnsupportedConversion";
        // 変換できない理由は、もう一度変換しないと分からないので、診断表示の写し自身に書いておきます。表示にだけ使います。
        private const string DiagnosticReasonTag="OmniUnsupportedReason";
        public enum ReferenceScope{
            LoadedScenes,
            ProjectAssets,
        }
        private static UniversalRenderPipelineAsset s_LoadedScenePipelineForTests;
        private static bool s_IgnoreProjectDirtySceneGuardForTests;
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
            /// <summary>Built-in専用ShaderをURPのShaderへ移すUpgraderです。不要ならnullです。</summary>
            public UnityEditor.Rendering.MaterialUpgrader UrpUpgrader;
            /// <summary>管理Materialの写しをURPのShaderへ移してから対数へ切り替えるならtrueです。</summary>
            public bool UsesUrpUpgrade=>UrpUpgrader!=null;
            /// <summary>TextMesh Proの文字のMaterialならtrueです。写しは3Dの文字の参照だけを差し替えます。</summary>
            public bool IsText;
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
            /// <summary>Radialの変換対象にしない標準URP Shader(URPの2D Shader)の材質です。何も変えません。</summary>
            public readonly List<Material> ExemptMaterials=new List<Material>();
            public readonly HashSet<Material> ProblemMaterials=new HashSet<Material>();
            public readonly List<string> Issues=new List<string>();
            public readonly List<string> HardIssues=new List<string>();
            public readonly List<string> SharedUsages=new List<string>();
            public readonly List<string> LoadedUsageLocations=new List<string>();
            public readonly List<string> UsageLocations=new List<string>();
            public readonly List<string> InvestigatedScopes=new List<string>();
            public readonly List<string> UninvestigatedScopes=new List<string>();
            internal readonly Dictionary<string,Hash128> ShaderDependencyHashes=new Dictionary<string,Hash128>();
            internal ReferenceScope Scope=ReferenceScope.LoadedScenes;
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
        /// Legacyの準備入口です。適用時は準備後の出力を読み取ります。
        /// </summary>
        public static Plan PrepareLoadedScenes()=>
            BuildLoadedScenePlan(allowUserGeneration:true,includeProjectUsagesOnSuccess:true);

        /// <summary>切替準備が止まった場合にだけ、プロジェクトの参照元を調べます。</summary>
        internal static Plan PrepareLoadedScenesForSwitch()=>
            BuildLoadedScenePlan(allowUserGeneration:true,includeProjectUsagesOnSuccess:false);

        /// <summary>ロード済みSceneの切替対象Materialを重複なく返します（解析や変更はしません）。</summary>
        public static HashSet<Material> CollectLoadedSceneMaterials(){
            var materials=new HashSet<Material>();
            CollectLoadedSceneMaterials(materials,new Dictionary<Material,int>());
            return materials;
        }

        /// <summary>共有パイプラインの参照を除き、ロード済みシーンに材質の切替候補があるかを調べます。</summary>
        internal static bool HasLoadedSceneMaterialCandidates(){
            var materials=new HashSet<Material>();
            CollectLoadedSceneMaterialReferences(materials,new Dictionary<Material,int>());
            return materials.Count>0;
        }

        /// <summary>ロード済みSceneの永続Materialを重複なく収集し、変更せずに解析します。</summary>
        public static Plan AnalyzeLoadedScenes()=>
            BuildLoadedScenePlan(allowUserGeneration:false,includeProjectUsagesOnSuccess:true);

        /// <summary>確認画面では、適用可能な計画の件数は既存の材質解析から得ます。</summary>
        internal static Plan AnalyzeLoadedScenesForReview()=>
            BuildLoadedScenePlan(allowUserGeneration:false,includeProjectUsagesOnSuccess:false);

        private static Plan BuildLoadedScenePlan(bool allowUserGeneration,bool includeProjectUsagesOnSuccess){
            var materials=new HashSet<Material>();
            var usageCount=new Dictionary<Material,int>();
            CollectLoadedSceneMaterials(materials,usageCount);
            Plan plan=Analyze(materials,usageCount,allowUserGeneration);
            AddLoadedSceneScopeDetails(plan,materials,includeProjectUsagesOnSuccess||!plan.IsApplicable);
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
            string profileProblem=OmniActiveProfileGate.Problem();
            if(profileProblem!=null){
                return new Result(false,0,profileProblem);
            }
            bool project=plan!=null&&plan.Scope==ReferenceScope.ProjectAssets;
            if(project){
                s_ProjectSession=new ProjectMutationSession();
            }
            try{
                return ApplyCore(plan);
            }finally{
                if(project){
                    try{
                        FlushProjectSession();
                    }finally{
                        s_ProjectSession=null;
                    }
                }
            }
        }

        /// <summary>シェーダーの欄をまとめて替える件数です。進み具合を表示する単位でもあります。</summary>
        private const int FieldBatchSize=32;

        /// <summary>Materialのシェーダーの欄を、少しずつまとめて替えます。</summary>
        private static void SwitchFields(List<KeyValuePair<Material,Shader>> targets,string label,
            Action<IReadOnlyList<KeyValuePair<Material,Shader>>> change){
            for(int index=0;index<targets.Count;index+=FieldBatchSize){
                List<KeyValuePair<Material,Shader>> batch=
                    targets.GetRange(index,Math.Min(FieldBatchSize,targets.Count-index));
                OmniSwitchActivity.Report(label,index+batch.Count,targets.Count);
                using(OmniSwitchActivity.Measure("saveItem")){
                    change(batch);
                }
            }
        }

        private static Result ApplyCore(Plan plan){
            if(plan==null||!plan.IsApplicable){
                return new Result(false,0,"Material switch plan contains unresolved issues.");
            }

            foreach(KeyValuePair<string,Hash128> shader in plan.ShaderDependencyHashes){
                if(AssetDatabase.GetAssetDependencyHash(shader.Key)!=shader.Value){
                    return new Result(false,0,"Shader changed after preflight. Analyze again before applying: "+shader.Key);
                }
            }

            Plan fresh;
            using(OmniSwitchActivity.Measure("reAnalyze")){
                fresh=Analyze(
                    new HashSet<Material>(GetMaterials(plan)),
                    null,
                    allowUserGeneration:false,
                    checkPatchExclusion:false);
            }
            fresh.Scope=plan.Scope;
            if(!fresh.IsApplicable||!SamePlan(plan,fresh)){
                return new Result(false,0,"Material state changed after preflight. Analyze again before applying.");
            }
            if(plan.Items.Count==0&&plan.BuiltInItems.Count==0&&plan.DiagnosticItems.Count==0){
                return new Result(true,0,string.Empty);
            }
            if(plan.Scope==ReferenceScope.ProjectAssets){
                try{
                    ValidateProjectReferenceMutation(GetReplacementSources(plan));
                }catch(Exception exception){
                    return new Result(false,0,exception.Message);
                }
            }

            int undoGroup=Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName("Omni: Apply Shaders In Place");
            var created=new List<Material>();
            var replaced=new List<OmniMaterialCopies.Copy>();
            try{
                SwitchFields(
                    plan.Items.ConvertAll(item=>new KeyValuePair<Material,Shader>(item.Material,item.TargetShader)),
                    OmniL10n.Tr("Applying Shaders"),
                    batch=>OmniMaterialShaderField.ToRadial(batch,"Omni: Apply Shaders In Place"));

                List<OmniMaterialCopies.Copy> copies;
                using(OmniSwitchActivity.Measure("createManaged")){
                    copies=WriteCopies(plan,created);
                }
                int replacedDiagnostics=0;
                for(int index=0;index<copies.Count;index++){
                    OmniMaterialCopies.Copy copy=copies[index];
                    OmniSwitchActivity.Report(
                        OmniL10n.Tr("Replacing Material references"),index+1,copies.Count);
                    if(ReplaceMaterialReferences(plan.Scope,copy.Original,copy.Material,true,
                        "Omni: Replace Material With Copy")>0){
                        replaced.Add(copy);
                        if(copy.Kind==OmniMaterialCopies.Kind.Diagnostic){
                            replacedDiagnostics++;
                        }
                    }
                }

                FlushProjectSession();
                AssetDatabase.SaveAssets();
                Undo.CollapseUndoOperations(undoGroup);
                RadialGlobalRenderSystem.MarkDirty();
                return new Result(true,plan.Items.Count+replaced.Count,
                    string.Empty,plan.DiagnosticItems.Count,replacedDiagnostics);
            }catch(Exception exception){
                for(int index=replaced.Count-1;index>=0;index--){
                    ReplaceMaterialReferences(
                        plan.Scope,replaced[index].Material,replaced[index].Original,false,
                        "Omni: Roll Back Material Copy");
                }
                foreach(Material copy in created){
                    AssetDatabase.DeleteAsset(AssetDatabase.GetAssetPath(copy));
                }
                string reason=exception.Message;
                try{
                    SwitchFields(
                        plan.Items.ConvertAll(item=>new KeyValuePair<Material,Shader>(item.Material,item.SourceShader)),
                        OmniL10n.Tr("Restoring Shaders"),
                        batch=>OmniMaterialShaderField.ToOriginal(batch,"Omni: Apply Shaders In Place"));
                }catch(Exception restore){
                    reason+=Environment.NewLine+restore.Message;
                }
                Undo.RevertAllDownToGroup(undoGroup);
                AssetDatabase.SaveAssets();
                return new Result(false,0,reason);
            }
        }

        /// <summary>Project全体の、対数に切り替わっているMaterialを元のShaderへ戻し、利用者の編集を保持します。</summary>
        public static Result RevertAll(bool dryRun){
            return RevertInternal(null,dryRun,ReferenceScope.LoadedScenes);
        }

        /// <summary>
        /// ロード済みSceneで使用中のMaterialだけを標準Shaderへ戻します。
        /// 未ロードSceneだけが利用するMaterialには触れません。
        /// </summary>
        public static Result RevertLoadedScenes(bool dryRun){
            var materials=new HashSet<Material>();
            var usageCount=new Dictionary<Material,int>();
            CollectLoadedSceneMaterials(materials,usageCount);
            return RevertInternal(materials,dryRun,ReferenceScope.LoadedScenes);
        }

        /// <summary>
        /// Assets配下の書換可能な独立Materialを標準Shaderへ戻します。
        /// 管理診断MaterialへのProject参照も元Materialへ復元します。
        /// </summary>
        public static Result RevertProjectAssets(
            IEnumerable<Material> materials,bool dryRun){
            var target=new HashSet<Material>();
            if(materials!=null){
                foreach(Material material in materials){
                    if(material!=null){
                        target.Add(material);
                    }
                }
            }
            return RevertInternal(target,dryRun,ReferenceScope.ProjectAssets);
        }

        /// <summary>
        /// 写し（読取専用Materialの代わり、または診断表示）のうち、もう使えないものを片づけます。
        /// 切替（対数・標準とも）の解析の前に呼びます。対数用Shaderでなくなった写しと、今は変換できるMaterialの診断表示は、
        /// 参照を元のMaterialへ戻してから消します（次の適用で作り直します）。
        /// </summary>
        /// <param name="targetMaterials">対象のMaterial。nullなら全部の写しが対象です。</param>
        /// <param name="details">片づけた内容を1件1行で追加します（null可）。</param>
        /// <returns>片づけた写しの数です。</returns>
        public static int ReconcileCopies(
            IEnumerable<Material> targetMaterials,ReferenceScope referenceScope,List<string> details){
            List<OmniMaterialCopies.Copy> stale=OmniMaterialCopies.Collect(targetMaterials).FindAll(IsStale);
            if(stale.Count==0){
                return 0;
            }

            bool ownsSession=referenceScope==ReferenceScope.ProjectAssets&&s_ProjectSession==null;
            if(ownsSession){
                // 写しを1件ずつ戻すたびに全資産を走査しないよう、整理の全体を1つのセッションで囲み、索引を1回だけ作ります。
                s_ProjectSession=new ProjectMutationSession{
                    ReuseIndexAcrossWrites=true,
                    IndexSources=stale.ConvertAll(copy=>copy.Material),
                };
            }
            try{
                int undoGroup=Undo.GetCurrentGroup();
                int reconciled=0;
                var dropped=stale.FindAll(copy=>TryDropCopy(referenceScope,copy,details));
                // 参照を戻し終えた写しをまとめて消します。先にラベルを作るのは、消した後は写しを読めないためです。
                var labels=dropped.ConvertAll(CopyOriginalLabel);
                var materials=dropped.ConvertAll(copy=>copy.Material);
                HashSet<Material> deleted=DeleteUnusedCopies(referenceScope,materials);
                for(int index=0;index<materials.Count;index++){
                    // 消した写しは Unity 上で null 扱いになるので、参照そのもので比べます。
                    if(deleted.Contains(materials[index])){
                        reconciled++;
                        AddDetail(details,OmniL10n.Tr(
                            "Removed an unusable Material copy; it is created again on the next switch: {0}",
                            labels[index]));
                    }
                }
                if(reconciled>0){
                    AssetDatabase.SaveAssets();
                    Undo.CollapseUndoOperations(undoGroup);
                    RadialGlobalRenderSystem.MarkDirty();
                }
                return reconciled;
            }finally{
                if(ownsSession){
                    try{
                        FlushProjectSession();
                    }finally{
                        s_ProjectSession=null;
                    }
                }
            }
        }

        private static bool IsStale(OmniMaterialCopies.Copy copy){
            if(copy.Original==null){
                // 参照を戻す先がありません。標準へ戻すときに、Materialを示して止まります。
                return false;
            }
            Shader shader=copy.Material.shader;
            if(copy.Kind==OmniMaterialCopies.Kind.Diagnostic){
                return shader==null||!string.Equals(shader.name,DiagnosticShaderName,StringComparison.Ordinal)||
                    IsDiagnosticCauseResolved(copy.Original);
            }
            return !IsRadialMaterial(copy.Material)&&!OmniShaderCatalogResolver.TryResolveSource(shader,out _,out _);
        }

        private static bool IsRadialMaterial(Material material)=>
            OmniShaderCatalogResolver.IsBundledOmniShader(material.shader)||
            RadialMaterialContract.DeclaresRadialTransform(material)||
            RadialSourceResolver.IsGeneratedPath(AssetDatabase.GetAssetPath(material.shader));

        /// <summary>診断表示の写しの件数です。0なら診断の再評価は要りません。</summary>
        public static int DiagnosticCopyCount(){
            string folder=OmniMaterialCopies.Folder(OmniMaterialCopies.Kind.Diagnostic);
            return AssetDatabase.IsValidFolder(folder)
                ?AssetDatabase.FindAssets("t:Material",new[]{folder}).Length:0;
        }

        /// <summary>
        /// 診断表示にしたMaterialが、今は診断なしで変換できるかを返します。解析だけで、何も書き換えません
        /// （利用者のShaderの生成もしません）。
        /// </summary>
        private static bool IsDiagnosticCauseResolved(Material original){
            if(original==null){
                return false;
            }
            Plan plan=Analyze(new[]{original});
            return plan.IsApplicable&&plan.DiagnosticItems.Count==0&&
                plan.Items.Count+plan.BuiltInItems.Count>0;
        }

        /// <summary>
        /// 写しへの参照を元のMaterialへ戻し、写しを消します。参照を戻せない（未保存Sceneなどで止まる）ときや、
        /// ほかのSceneがまだ使っているときは、写しを残してfalseを返します。
        /// </summary>
        private static bool TryDropCopy(
            ReferenceScope referenceScope,OmniMaterialCopies.Copy copy,List<string> details){
            try{
                if(referenceScope==ReferenceScope.ProjectAssets){
                    EnsureReconcileIndex();
                    ValidateProjectReferenceMutation(new[]{copy.Material});
                }
                ReplaceMaterialReferences(referenceScope,copy.Material,copy.Original,true,
                    "Omni: Reconcile Material Copy");
                return true;
            }catch(Exception exception){
                AddDetail(details,OmniL10n.Tr(
                    "Could not restore references to a Material from its unusable copy ({0}): {1}",
                    CopyOriginalLabel(copy),exception.Message));
                return false;
            }
        }

        private static string CopyOriginalLabel(OmniMaterialCopies.Copy copy)=>
            AssetDatabase.GetAssetPath(copy.Original)+" ("+copy.Original.name+")";

        /// <summary>
        /// 参照を戻し終えた写しを消します。読み込み済みSceneの範囲では、未ロードSceneや未保存の復元前データが
        /// まだ参照し得るので、使われている写しは残します。
        /// Project全体の参照は、写しの数にかかわらず1回だけ読みます。
        /// </summary>
        /// <returns>消せた写しです。</returns>
        private static HashSet<Material> DeleteUnusedCopies(ReferenceScope scope,IReadOnlyList<Material> copies){
            var deleted=new HashSet<Material>();
            if(copies.Count==0){
                return deleted;
            }
            var unused=new List<Material>(copies);
            if(scope==ReferenceScope.LoadedScenes){
                HashSet<Material> loaded=CollectLoadedSceneMaterials();
                unused.RemoveAll(loaded.Contains);
                try{
                    ProjectReferenceIndex index=BuildProjectReferenceIndex(unused);
                    unused.RemoveAll(copy=>index.PathsFor(GetSerializedObjectReferenceToken(copy)).Count>0);
                }catch(InvalidOperationException){
                    // どの写しが原因か分からないので、1件ずつ確かめます。確かめられない写しは残します。
                    unused.RemoveAll(copy=>!IsUnreferencedInProject(copy));
                }
            }
            foreach(Material copy in unused){
                if(AssetDatabase.DeleteAsset(AssetDatabase.GetAssetPath(copy))){
                    deleted.Add(copy);
                }
            }
            return deleted;
        }

        private static bool IsUnreferencedInProject(Material copy){
            try{
                using(var references=EnumerateProjectReferenceAssetsByScan(copy).GetEnumerator()){
                    return !references.MoveNext();
                }
            }catch(InvalidOperationException){
                // バイナリ参照や読取不能な資産があるときは、削除の安全を確認できません。
                return false;
            }
        }

        /// <summary>
        /// 写しの整理で、最初の復元のときだけ、整理する写し全部の索引を作ります。
        /// 作れなければ、従来どおり1件ごとに作ります。
        /// </summary>
        private static void EnsureReconcileIndex(){
            ProjectMutationSession session=s_ProjectSession;
            if(session==null||!session.ReuseIndexAcrossWrites||session.Index!=null||
                session.IndexSources==null||session.IndexSources.Count==0){
                return;
            }
            try{
                session.Index=ReuseOrBuildReferenceIndex(session.IndexSources);
            }catch(Exception){
                session.Index=null;
                session.IndexSources=null;
            }
        }

        private static void AddDetail(List<string> details,string detail){
            details?.Add(detail);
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
            return RevertInternal(target,dryRun,ReferenceScope.LoadedScenes);
        }

        private static Result RevertInternal(
            HashSet<Material> targetMaterials,bool dryRun,ReferenceScope referenceScope){
            bool project=referenceScope==ReferenceScope.ProjectAssets;
            if(project){
                s_ProjectSession=new ProjectMutationSession();
            }
            try{
                return RevertInternalCore(targetMaterials,dryRun,referenceScope);
            }finally{
                if(project){
                    try{
                        FlushProjectSession();
                    }finally{
                        s_ProjectSession=null;
                    }
                }
            }
        }

        private static Result RevertInternalCore(
            HashSet<Material> targetMaterials,bool dryRun,ReferenceScope referenceScope){
            var issues=new List<string>();
            var originals=new List<KeyValuePair<Material,Shader>>();
            foreach(Material material in targetMaterials??CollectProjectMaterials()){
                if(OmniMaterialShaderField.TryGetOriginal(material,out Shader original)){
                    originals.Add(new KeyValuePair<Material,Shader>(material,original));
                }else if(OmniMaterialShaderField.HasUnknownOriginal(material)){
                    issues.Add(OmniL10n.Tr(
                        "The original Shader of {0} no longer exists in the Project, so the Material cannot be restored. Assign a Shader to the Material in the Inspector, then switch again.",
                        AssetDatabase.GetAssetPath(material)));
                }
            }

            List<OmniMaterialCopies.Copy> copies=OmniMaterialCopies.Collect(targetMaterials);
            foreach(OmniMaterialCopies.Copy copy in copies){
                if(copy.Original==null){
                    issues.Add(OmniL10n.Tr(
                        "The original Material of the copy {0} no longer exists in the Project, so references to it cannot be restored. Assign another Material to the objects that use the copy, then switch again.",
                        AssetDatabase.GetAssetPath(copy.Material)));
                }
            }
            if(issues.Count>0){
                return new Result(false,0,string.Join("\n",issues));
            }

            if(referenceScope==ReferenceScope.ProjectAssets){
                try{
                    ValidateProjectReferenceMutation(copies.ConvertAll(copy=>copy.Material));
                }catch(Exception exception){
                    return new Result(false,0,exception.Message);
                }
            }

            if(dryRun){
                return new Result(true,originals.Count+copies.Count,string.Empty);
            }

            int undoGroup=Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName("Omni: Restore Original Shaders");
            try{
                SwitchFields(originals,OmniL10n.Tr("Restoring Shaders"),
                    batch=>OmniMaterialShaderField.ToOriginal(batch,"Omni: Restore Original Shaders"));
            }catch(Exception exception) when(exception is IOException||
                exception is UnauthorizedAccessException||exception is InvalidOperationException){
                // 済んだMaterialは元に戻っています。原因を直してもう一度戻せば、残りから続きます。
                return new Result(false,0,exception.Message);
            }

            if(referenceScope==ReferenceScope.ProjectAssets&&s_ProjectSession!=null){
                // 読み込み済みSceneの全コンポーネントの走査は、差し替えるMaterialごとではなく、全部まとめて1回で済ませます。
                var sceneReplacements=new Dictionary<Material,Material>();
                foreach(OmniMaterialCopies.Copy copy in copies){
                    sceneReplacements[copy.Material]=copy.Original;
                }
                PrepareLoadedSceneSerializedReplacements(
                    sceneReplacements,"Omni: Restore Project Material References");
            }

            var deletions=new List<Material>();
            for(int index=0;index<copies.Count;index++){
                OmniMaterialCopies.Copy copy=copies[index];
                OmniSwitchActivity.Report(
                    OmniL10n.Tr("Restoring Material references"),index+1,copies.Count);
                ReplaceMaterialReferences(
                    referenceScope,copy.Material,copy.Original,true,"Omni: Restore Material From Copy");
                // Project範囲は全参照を元Materialへ戻すので、写しも消します。残すと元Materialが「対数」と数えられます。
                // ロード済みScene範囲では、ほかのSceneがまだ写しを参照し得ます。診断表示の写しは、どこからも使われなければ
                // 消します（残っているとビルドが止まります）。
                if(referenceScope==ReferenceScope.ProjectAssets||copy.Kind==OmniMaterialCopies.Kind.Diagnostic){
                    deletions.Add(copy.Material);
                }
            }
            DeleteUnusedCopies(referenceScope,deletions);

            FlushProjectSession();
            AssetDatabase.SaveAssets();
            Undo.CollapseUndoOperations(undoGroup);
            RadialGlobalRenderSystem.MarkDirty();
            return new Result(true,originals.Count+copies.Count,string.Empty);
        }

        private static HashSet<Material> CollectProjectMaterials(){
            if(OmniShaderCatalogResolver.HasPairsForTests||OmniMaterialCopies.HasRootForTests){
                throw new InvalidOperationException(
                    "A test is running; restore explicit Materials instead of the whole Project.");
            }
            return OmniMaterialShaderField.FindCandidates();
        }

        /// <summary>Materialがその場で対数用Shaderに切り替わっていればtrueです。今のShaderから判定します。</summary>
        public static bool IsApplied(Material material)=>
            OmniMaterialShaderField.TryGetOriginal(material,out _);

        public static bool TryGetDiagnosticReplacement(Material material,
            out Material original,out Shader originalShader,out string failureReason){
            original=null;
            originalShader=null;
            failureReason=string.Empty;
            if(material==null){
                return false;
            }
            if(!OmniMaterialCopies.TryGetCopy(material,out OmniMaterialCopies.Copy copy)||
                copy.Kind!=OmniMaterialCopies.Kind.Diagnostic){
                return false;
            }
            original=copy.Original;
            originalShader=original!=null?original.shader:null;
            failureReason=material.GetTag(DiagnosticReasonTag,false,string.Empty);
            return true;
        }

        /// <summary>
        /// 管理Material（読取専用MaterialやVariantの代わりに参照させた写し）なら、その元Materialを返します。
        /// 元は、写しのファイル名にある番号から引きます。元が消えていれば<paramref name="original"/>はnullです。
        /// </summary>
        public static bool TryGetManagedReplacementSource(Material managed,out Material original){
            original=null;
            if(managed==null){
                return false;
            }
            if(!OmniMaterialCopies.TryGetCopy(managed,out OmniMaterialCopies.Copy copy)||
                copy.Kind!=OmniMaterialCopies.Kind.Radial){
                return false;
            }
            original=copy.Original;
            return true;
        }

        /// <summary>
        /// 元Materialに対応する管理診断Materialを返します。Project走査では元と管理物を
        /// 二重計上せず、元Materialの行を診断状態として表示するために使用します。
        /// </summary>
        public static bool TryGetManagedDiagnostic(Material original,
            out Material managed,out Shader originalShader,out string failureReason){
            managed=null;
            originalShader=null;
            failureReason=string.Empty;
            if(original==null){
                return false;
            }
            managed=OmniMaterialCopies.Find(OmniMaterialCopies.Kind.Diagnostic,original);
            if(managed==null){
                return false;
            }
            originalShader=original.shader;
            failureReason=managed.GetTag(DiagnosticReasonTag,false,string.Empty);
            return true;
        }

        /// <summary>
        /// 元Material（Material VariantやPackage内の読取専用Material）を、対数Shaderの管理Material
        /// （Assets/Radial配下の写し）へ置き換え済みかを返します。参照は写しへ差し替わっているので、
        /// 一覧では元Materialの行を対数として数えます。
        /// </summary>
        public static bool TryGetManagedBuiltInReplacement(Material original,
            out Material managed,out Shader radialShader){
            managed=null;
            radialShader=null;
            if(original==null){
                return false;
            }
            managed=OmniMaterialCopies.Find(OmniMaterialCopies.Kind.Radial,original);
            if(managed==null||OmniMaterialShaderField.IsMissing(managed.shader)){
                managed=null;
                return false;
            }
            radialShader=managed.shader;
            return true;
        }

        /// <summary>
        /// その場で対数用Shaderに切り替わっているMaterialの、元のShaderと対数用Shaderを返します。
        /// 対数用Shaderのファイルが消えていれば、対数用Shaderはnullです。
        /// </summary>
        public static bool TryGetAppliedShaderMapping(Material material,
            out Shader sourceShader,out Shader radialShader){
            radialShader=null;
            if(!OmniMaterialShaderField.TryGetOriginal(material,out sourceShader)){
                return false;
            }
            radialShader=OmniMaterialShaderField.IsMissing(material.shader)?null:material.shader;
            return true;
        }

        /// <summary>
        /// Shader Graphがインポート時に作る既定Materialかを返します。
        /// メモリ上でShaderを変更しても再インポートで戻るため、管理Materialへ参照を差し替えます。
        /// </summary>
        public static bool IsEmbeddedShaderGraphMaterial(Material material,string path){
            return material!=null&&!string.IsNullOrEmpty(path)&&
                path.StartsWith("Assets/",StringComparison.OrdinalIgnoreCase)&&
                string.Equals(Path.GetExtension(path),".shadergraph",StringComparison.OrdinalIgnoreCase)&&
                string.Equals(AssetDatabase.GetAssetPath(material),path,StringComparison.OrdinalIgnoreCase)&&
                AssetDatabase.IsSubAsset(material);
        }

        /// <summary>Fullscreen Shader Graphの既定Materialを判定する既存APIです。</summary>
        public static bool IsEmbeddedFullscreenGraphMaterial(Material material,string path){
            if(!IsEmbeddedShaderGraphMaterial(material,path)){
                return false;
            }
            try{
                return File.ReadAllText(Path.GetFullPath(path),Encoding.UTF8).IndexOf(
                    "UnityEditor.Rendering.Universal.ShaderGraph.UniversalFullscreenSubTarget",
                    StringComparison.Ordinal)>=0;
            }catch(Exception){
                return false;
            }
        }

        private static Plan Analyze(HashSet<Material> materials,
            Dictionary<Material,int> usageCount,bool allowUserGeneration,bool checkPatchExclusion=true){
            var plan=new Plan();
            int analyzed=0;
            foreach(Material material in materials){
                OmniSwitchActivity.Report(OmniL10n.Tr("Analyzing Materials"),++analyzed,materials.Count);
                string path=AssetDatabase.GetAssetPath(material);
                if(string.IsNullOrEmpty(path)||!EditorUtility.IsPersistent(material)){
                    AddHardIssue(plan,material,OmniL10n.Tr(
                        "Material is not a persistent asset: {0}. It is embedded in the Scene (for example an '(Instance)' made in the editor), so Omni has no source asset to convert. Assign a Material asset (.mat) under Assets/ to the Renderer listed under 'Loaded Scene object usages', then switch again.",
                        material.name));
                    continue;
                }

                if(OmniExternalShaderTargets.TryResolve(material,out Shader externalTarget)&&
                    (externalTarget==null||!externalTarget.isSupported||ShaderUtil.ShaderHasError(externalTarget)||
                     !RadialMaterialContract.DeclaresRadialTransform(externalTarget))){
                    AddHardIssue(plan,material,"Registered external Material or its Radial Shader changed or is invalid: "+path);
                    continue;
                }

                // URPの2D Shaderはフォークもカタログ項目も無く、診断表示にも変換にもしません。
                // Sceneの独自Featureも、Project走査と同じ全Pass fullscreen解析に従います。
                // 未解析・物体Pass混在・解析失敗は通常の変換/診断へ進め、推測で除外しません。
                if(OmniRadialExemptShaders.IsExempt(material.shader)||
                    (checkPatchExclusion&&RadialMaterialPreparationService.IsShaderPatchExcluded(material.shader))){
                    plan.ExemptMaterials.Add(material);
                    continue;
                }

                // 比較Sceneの元のMaterialは、その場で対数へ書き換えません（Radialの列は比較スコープが差し替える）。
                if(OmniComparisonAssets.IsComparisonMaterial(material)){
                    plan.ExemptMaterials.Add(material);
                    continue;
                }

                // TextMesh Proの文字は、対数用の文字のShaderの写しに替えます。元のMaterialは
                // フォントの資産の中にあり、画面の文字も使うので、その場では書き換えません。
                if(OmniTextMeshProText.UsesManagedCopy(material)){
                    if(TryResolveRadialTarget(material,allowUserGeneration,out Shader textTarget,out string textReason)){
                        plan.BuiltInItems.Add(new BuiltInPlanItem{
                            OriginalMaterial=material,
                            SourceShader=material.shader,
                            TargetShader=textTarget,
                            AssetPath=path,
                            StateHash=ComputeStateHash(material),
                            IsText=true,
                        });
                    }else{
                        AddDiagnosticIssue(plan,material,path+": "+textReason);
                    }
                    continue;
                }

                // Graph内の既定MaterialとPackage内のMaterialは読取専用で、VariantはShaderを親から受け継ぐため
                // Variant自身のShaderを変えられません（Shader Graph埋込みMaterialを親に持つ等、
                // 親も書き換えられないことが多い）。これらはその場では差し替えず、組込みMaterialと
                // 同じ管理Material（Assets/Radial配下の写し）を作って参照だけを差し替えます。
                // 代わりのShaderを登録したShaderも同じです。対数用Shaderから逆算すると、元ではなく代わりのShaderが出るためです。
                if(path.StartsWith("Packages/",StringComparison.OrdinalIgnoreCase)||material.isVariant||
                    IsEmbeddedShaderGraphMaterial(material,path)||
                    OmniRadialShaderSubstitutes.TryGetSubstitute(material.shader,out _,out _)){
                    AddCopyItem(plan,material,path,allowUserGeneration);
                    continue;
                }

                if(IsRadialMaterial(material)){
                    plan.AlreadyRadialMaterials.Add(material);
                    continue;
                }
                // モデルやフォントの中のMaterialは、取り込み直すと元へ戻るので、その場では替えられません。
                if(AssetDatabase.IsForeignAsset(material)){
                    AddCopyItem(plan,material,path,allowUserGeneration);
                    continue;
                }
                if(IsBuiltInAssetPath(path)){
                    bool hasBuiltInTarget = OmniShaderCatalogResolver.TryResolve(
                        material.shader, out Shader builtInTarget, out string builtInReason);
                    if (!hasBuiltInTarget && TryResolveBuiltInForwardSprite(material, path, out Shader spriteTarget))
                    {
                        builtInTarget = spriteTarget;
                        hasBuiltInTarget = true;
                    }
                    if(hasBuiltInTarget){
                        plan.BuiltInItems.Add(new BuiltInPlanItem{
                            OriginalMaterial=material,
                            SourceShader=material.shader,
                            TargetShader=builtInTarget,
                            AssetPath=path,
                            StateHash=ComputeStateHash(material),
                        });
                    }else if(OmniBuiltInToUrpUpgrade.TryFind(material.shader,
                            out UnityEditor.Rendering.MaterialUpgrader urpUpgrader,
                            out Shader upgradedTarget,out _)){
                        // Omniの対応表に無いBuilt-in専用Shader。URPのUpgraderでURPのShaderへ移した
                        // 管理Materialの写しを、対数へ変換します（元のMaterialは書き換えません）。
                        plan.BuiltInItems.Add(new BuiltInPlanItem{
                            OriginalMaterial=material,
                            SourceShader=material.shader,
                            TargetShader=upgradedTarget,
                            AssetPath=path,
                            StateHash=ComputeStateHash(material),
                            UrpUpgrader=urpUpgrader,
                        });
                    }else{
                        AddDiagnosticIssue(plan,material,path+
                            ": Built-in Material requires an exact managed replacement; Shader="+
                            (material.shader!=null?material.shader.name:"<missing>")+"; "+
                            builtInReason);
                    }
                    continue;
                }

                if(IsBuiltInAssetPath(AssetDatabase.GetAssetPath(material.shader))){
                    if(OmniShaderCatalogResolver.TryResolve(
                            material.shader,out Shader builtInTarget,out string builtInReason)){
                        // Assets配下の独立Materialは書換可能なので、ShaderがBuiltinRPでも
                        // 通常Materialと同じく、その場でShaderの欄を替える。管理Materialが必要なのは
                        // unity_builtin_extra等、元Material自身が読取専用の場合だけ。
                        plan.Items.Add(new PlanItem{
                            Material=material,
                            SourceShader=material.shader,
                            TargetShader=builtInTarget,
                            AssetPath=path,
                            StateHash=ComputeStateHash(material),
                        });
                    }else{
                        AddDiagnosticIssue(plan,material,path+
                            ": BuiltinRP未対応; Shader="+
                            (material.shader!=null?material.shader.name:"<missing>")+"; "+
                            builtInReason);
                    }
                    continue;
                }

                if(!TryResolveRadialTarget(
                        material,allowUserGeneration,out Shader target,out string reason)){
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

            plan.Items.Sort((left,right)=>ComparePlanOrder(
                left.AssetPath,left.Material,right.AssetPath,right.Material));
            plan.BuiltInItems.Sort((left,right)=>ComparePlanOrder(
                left.AssetPath,left.OriginalMaterial,right.AssetPath,right.OriginalMaterial));
            plan.DiagnosticItems.Sort((left,right)=>ComparePlanOrder(
                left.AssetPath,left.OriginalMaterial,right.AssetPath,right.OriginalMaterial));
            if(checkPatchExclusion){
                // 再照合では選択済みの材質だけを調べます。ソースと出力が同じなら
                // Fullscreen判定のパッチ解析を再実行せず、現在の参照を調べられます。
                foreach(Material material in GetMaterials(plan)){
                    RecordShaderDependencyHash(plan,material.shader);
                }
                foreach(PlanItem item in plan.Items){
                    RecordShaderDependencyHash(plan,item.TargetShader);
                }
                foreach(BuiltInPlanItem item in plan.BuiltInItems){
                    RecordShaderDependencyHash(plan,item.TargetShader);
                }
            }
            return plan;
        }

        private static void AddCopyItem(Plan plan,Material material,string path,bool allowUserGeneration){
            if(!TryResolveManagedTarget(material,allowUserGeneration,out Shader target,out string reason)){
                AddDiagnosticIssue(plan,material,path+": "+reason);
                return;
            }
            plan.BuiltInItems.Add(new BuiltInPlanItem{
                OriginalMaterial=material,
                SourceShader=material.shader,
                TargetShader=target,
                AssetPath=path,
                StateHash=ComputeStateHash(material),
            });
        }

        private static void RecordShaderDependencyHash(Plan plan,Shader shader){
            string path=AssetDatabase.GetAssetPath(shader);
            if(!string.IsNullOrEmpty(path)&&
               (path.StartsWith("Assets/",StringComparison.Ordinal)||path.StartsWith("Packages/",StringComparison.Ordinal))&&
               !plan.ShaderDependencyHashes.ContainsKey(path)){
                plan.ShaderDependencyHashes.Add(path,AssetDatabase.GetAssetDependencyHash(path));
            }
        }

        /// <summary>
        /// Assets配下の書換可能Materialを対象に、必要なユーザーShader生成まで含めて解析します。
        /// 呼出し側はFullscreen等の変換不要Materialを除外して渡します。
        /// </summary>
        public static Plan PrepareProjectAssets(IEnumerable<Material> materials){
            var unique=new HashSet<Material>();
            if(materials!=null){
                foreach(Material material in materials){
                    if(material!=null){
                        unique.Add(material);
                    }
                }
            }
            Plan plan;
            using(OmniSwitchActivity.Measure("analyze")){
                plan=Analyze(unique,null,true);
            }
            plan.Scope=ReferenceScope.ProjectAssets;
            plan.InvestigatedScopes.Add("Writable standalone Materials under Assets");
            plan.InvestigatedScopes.Add("Serialized project asset references");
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
            CollectLoadedSceneMaterialReferences(materials,usageCount);
            CollectLoadedPipelineMaterials(materials,usageCount);
        }

        private static void CollectLoadedSceneMaterialReferences(
            HashSet<Material> materials,Dictionary<Material,int> usageCount){
            foreach(Renderer renderer in RadialSceneMaterialState.EnumerateRenderers()){
                Material[] slots=renderer.sharedMaterials;
                for(int slot=0;slots!=null&&slot<slots.Length;slot++){
                    // VFX Graphの実行時Materialは永続.matとして書き換えず、
                    // RadialVfxBackendの準備状態で検証する。
                    if(!RadialVfxBackend.IsManagedRuntimeMaterial(renderer,slots[slot])){
                        AddMaterial(slots[slot],materials,usageCount);
                    }
                }
            }

            foreach(Terrain terrain in RadialSceneMaterialState.EnumerateTerrains()){
                AddMaterial(terrain.materialTemplate,materials,usageCount);
            }

            foreach(DecalProjector projector in RadialSceneMaterialState.EnumerateDecalProjectors()){
                AddMaterial(projector.material,materials,usageCount);
            }

            CollectLoadedFullscreenComponentMaterials(materials,usageCount);

            // 閉じたSubSceneの依存Materialや、実行時にEntityを作る所有者のMaterial（開発環境の許可がある間だけ）。
            foreach(Material material in OmniExternalMaterialSources.Enumerate()){
                AddMaterial(material,materials,usageCount);
            }
        }

        private static void CollectLoadedPipelineMaterials(HashSet<Material> materials,Dictionary<Material,int> usageCount){
            var pipeline=s_LoadedScenePipelineForTests;
            if(pipeline==null){
                pipeline=GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset;
            }
            foreach(Material material in CollectRenderObjectsOverrideMaterials(pipeline)){
                AddMaterial(material,materials,usageCount);
            }

            // 全画面の霧もScene深度を読むため、対数深度から物理深度へ戻すShaderが必要です。
            // Scene Rendererのslotに現れない参照も、切替と復元の同じMaterial契約へ含めます。
            if(pipeline!=null){
                foreach(ScriptableRendererData rendererData in pipeline.rendererDataList){
                    if(rendererData==null){
                        continue;
                    }
                    foreach(ScriptableRendererFeature feature in rendererData.rendererFeatures){
                        if(feature==null||!feature.isActive){
                            continue;
                        }
                        // outline等の独自FeatureもSceneの描画に参加するため、型名ではなく保存された
                        // Material参照を収集する。Shader/Materialの適格性と生成規約は既存の解析に委ねる。
                        using(var serializedFeature=new SerializedObject(feature)){
                            SerializedProperty property=serializedFeature.GetIterator();
                            while(property.Next(true)){
                                if(property.propertyType==SerializedPropertyType.ObjectReference&&
                                    property.objectReferenceValue is Material material){
                                    AddMaterial(material,materials,usageCount);
                                }
                            }
                        }
                    }
                }
            }
        }

        private static void CollectLoadedFullscreenComponentMaterials(
            HashSet<Material> materials,Dictionary<Material,int> usageCount){
            var eligible=new Dictionary<Material,bool>();
            // シーンのスクリプトから登録する全画面Passは、Rendererのスロットには現れない。
            foreach(MonoBehaviour behaviour in UnityEngine.Object.FindObjectsByType<MonoBehaviour>(FindObjectsInactive.Include)){
                if(!RadialSceneMaterialState.IsPersistentSceneComponent(behaviour)){
                    continue;
                }
                using var serialized=new SerializedObject(behaviour);
                using var property=serialized.GetIterator();
                while(property.NextVisible(true)){
                    if(property.propertyType!=SerializedPropertyType.ObjectReference||
                        !(property.objectReferenceValue is Material material)){
                        continue;
                    }
                    if(!eligible.TryGetValue(material,out bool include)){
                        // 写しに替わっていれば、元のMaterialで判定します。
                        Material source=OmniMaterialCopies.TryGetCopy(material,out OmniMaterialCopies.Copy copy)
                            ?copy.Original:material;
                        include=IsEmbeddedFullscreenGraphMaterial(source,AssetDatabase.GetAssetPath(source));
                        eligible.Add(material,include);
                    }
                    if(include){
                        AddMaterial(material,materials,usageCount);
                    }
                }
            }
        }

        /// <summary>
        /// URP資産のRendererが持つ有効なRender Objectsの上書きMaterialを返します。
        /// 上書きPassはScene BRGが描く物体も描き直すので、Sceneの材質と一緒にRadialへ切り替え、
        /// 標準へ戻すときも一緒に戻します（OmniRenderObjectsBrgCompatibilityValidatorが同じ範囲を検査します）。
        /// Shaderだけを上書きする設定はMaterialを持たないので含みません。
        /// </summary>
        internal static List<Material> CollectRenderObjectsOverrideMaterials(
            UniversalRenderPipelineAsset pipeline){
            var result=new List<Material>();
            if(pipeline==null){
                return result;
            }

            ReadOnlySpan<ScriptableRendererData> rendererDataList=pipeline.rendererDataList;
            for(int rendererIndex=0;rendererIndex<rendererDataList.Length;rendererIndex++){
                if(rendererDataList[rendererIndex] is not UniversalRendererData rendererData){
                    continue;
                }

                foreach(ScriptableRendererFeature feature in rendererData.rendererFeatures){
                    if(feature is RenderObjects renderObjects&&renderObjects.isActive&&
                        renderObjects.settings!=null&&
                        renderObjects.settings.overrideMode==
                            RenderObjects.RenderObjectsSettings.OverrideMaterialMode.Material&&
                        renderObjects.settings.overrideMaterial!=null){
                        result.Add(renderObjects.settings.overrideMaterial);
                    }
                }
            }

            return result;
        }

        private static void AddLoadedSceneScopeDetails(
            Plan plan,HashSet<Material> materials,bool includeProjectUsages){
            const string projectUsageScope="Project Scene and Prefab dependencies";
            plan.InvestigatedScopes.Add("Loaded Scenes (active and inactive objects)");
            AddLoadedSceneUsages(plan,materials);
            if(includeProjectUsages){
                using(OmniSwitchActivity.Measure("projectMaterialUsages")){
                    AddProjectAssetUsages(plan,materials);
                }
                plan.InvestigatedScopes.Add(projectUsageScope);
            }else{
                plan.UninvestigatedScopes.Add(projectUsageScope);
            }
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
                            DescribeMaterialRef(slots[slot])+" -> "+
                            DescribeOwner(renderer.gameObject,"Renderer",slot));
                    }
                }
            }
            foreach(Terrain terrain in RadialSceneMaterialState.EnumerateTerrains()){
                Material material=terrain.materialTemplate;
                if(material!=null&&materials.Contains(material)&&
                    plan.ProblemMaterials.Contains(material)){
                    plan.LoadedUsageLocations.Add(
                        DescribeMaterialRef(material)+" -> "+
                        DescribeOwner(terrain.gameObject,"Terrain",0));
                }
            }
            foreach(DecalProjector projector in RadialSceneMaterialState.EnumerateDecalProjectors()){
                Material material=projector.material;
                if(material!=null&&materials.Contains(material)&&
                    plan.ProblemMaterials.Contains(material)){
                    plan.LoadedUsageLocations.Add(
                        DescribeMaterialRef(material)+" -> "+
                        DescribeOwner(projector.gameObject,"Decal",0));
                }
            }
            plan.LoadedUsageLocations.Sort(StringComparer.Ordinal);
        }

        /// <summary>使用箇所の一覧に出す Material の名前。資産パスが空（Scene に埋め込まれた Material）のときは、名前で示す。</summary>
        private static string DescribeMaterialRef(Material material){
            string path=material!=null?AssetDatabase.GetAssetPath(material):string.Empty;
            if(!string.IsNullOrEmpty(path)){
                return path;
            }
            return OmniL10n.Tr("<Scene-embedded Material '{0}'>",material!=null?material.name:"<null>");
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

        /// <summary>管理Materialへ差し替える読取専用MaterialやVariantの変換先Shaderを決めます。</summary>
        private static bool TryResolveManagedTarget(Material material,bool allowUserGeneration,
            out Shader target,out string reason){
            target=null;
            reason=string.Empty;
            if(material.shader==null){
                reason="Material has no Shader.";
                return false;
            }
            if(IsBuiltInAssetPath(AssetDatabase.GetAssetPath(material.shader))){
                return OmniShaderCatalogResolver.TryResolve(material.shader,out target,out reason);
            }
            return TryResolveRadialTarget(material,allowUserGeneration,out target,out reason);
        }

        /// <summary>
        /// 変換先の Radial Shader を決めます。生成された Shader が Radial の契約（<c>_RadialGlobal_UseRadialTransform</c>）を
        /// 宣言していなければ、変換先にしません。変換器が 1 つの Pass にもワープを注入できなかった Shader
        /// （例: Scene の深度を読む水の Shader）は契約を持たず、そのまま切り替えると「切替は完了するが、ワープされないまま
        /// 描かれる（Scene BRG は拒否する）」状態になる。診断表示へ回して、利用者が気づけるようにする。
        /// </summary>
        private static bool TryResolveRadialTarget(Material material,bool allowUserGeneration,
            out Shader target,out string reason){
            Shader source=material.shader;
            if(OmniExternalShaderTargets.TryResolve(material,out target)){
                if(target==null||!target.isSupported||ShaderUtil.ShaderHasError(target)||
                    !RadialMaterialContract.DeclaresRadialTransform(target)){
                    reason="Registered external Radial Shader is unavailable, invalid, or lacks the Radial contract.";
                    target=null;
                    return false;
                }
                reason=string.Empty;
                return true;
            }
            if(!RadialMaterialPreparationService.TryResolveRadialShader(
                    source,allowUserGeneration,out target,out _,out reason)){
                return false;
            }
            if(target!=null&&
                RadialSourceResolver.IsGeneratedPath(AssetDatabase.GetAssetPath(target))&&
                !RadialMaterialContract.DeclaresRadialTransform(target)&&
                !RadialMaterialPreparationService.IsGeneratedRadialDecal(target,out _)){
                reason=OmniL10n.Tr(
                    "The generated Radial Shader does not declare the Radial contract (_RadialGlobal_UseRadialTransform): Omni could not inject the warp into any pass of {0}. Check the [OmniShaderGen] diagnostics, or the AI conversion panel of the Shaders tab.",
                    source!=null?source.name:"<missing>");
                target=null;
                return false;
            }
            return true;
        }

        private static bool TryResolveBuiltInForwardSprite(Material source, string materialPath, out Shader target)
        {
            target = null;
            const string builtIn = "Resources/unity_builtin_extra";
            // 内蔵既定Materialのみに適用する。Forward用で、Renderer2Dの対応範囲は従来どおりです。
            if (!string.Equals(materialPath, builtIn, StringComparison.OrdinalIgnoreCase) ||
                !string.Equals(source.name, "Sprites-Default", StringComparison.Ordinal) ||
                source.shader == null || !string.Equals(source.shader.name, "Sprites/Default", StringComparison.Ordinal) ||
                !string.Equals(AssetDatabase.GetAssetPath(source.shader), builtIn, StringComparison.OrdinalIgnoreCase))
                return false;

            target = AssetDatabase.LoadAssetAtPath<Shader>(
                OmniProductPaths.Combine("Runtime/Sharders/RadialForwardSprite.shader"));
            return target != null && target.isSupported && !ShaderUtil.ShaderHasError(target) &&
                RadialMaterialContract.DeclaresRadialTransform(target);
        }

        private static bool IsBuiltInAssetPath(string path){
            return !string.IsNullOrEmpty(path)&&
                (path.StartsWith("Library/",StringComparison.OrdinalIgnoreCase)||
                 path.StartsWith("Resources/",StringComparison.OrdinalIgnoreCase));
        }

        /// <summary>計画の写しを全部そろえます。対数の写し、診断表示の写しの順に返します。</summary>
        private static List<OmniMaterialCopies.Copy> WriteCopies(Plan plan,List<Material> created){
            var copies=new List<OmniMaterialCopies.Copy>();
            var contents=new List<OmniMaterialCopies.Copy>();
            foreach(BuiltInPlanItem item in plan.BuiltInItems){
                Material existing=OmniMaterialCopies.Find(OmniMaterialCopies.Kind.Radial,item.OriginalMaterial);
                if(existing!=null&&existing.shader==item.TargetShader&&
                    !item.AssetPath.StartsWith("Assets/",StringComparison.OrdinalIgnoreCase)){
                    // 組み込みとPackageのMaterialは利用者が編集できないので、写しへの編集を残します。
                    copies.Add(new OmniMaterialCopies.Copy(OmniMaterialCopies.Kind.Radial,existing,item.OriginalMaterial));
                    continue;
                }
                // Assetsの中のMaterialは、標準へ戻している間の編集も入るよう、毎回、元の今の値から作り直します。
                contents.Add(new OmniMaterialCopies.Copy(
                    OmniMaterialCopies.Kind.Radial,BuildRadialCopy(item),item.OriginalMaterial));
            }
            foreach(DiagnosticPlanItem item in plan.DiagnosticItems){
                contents.Add(new OmniMaterialCopies.Copy(OmniMaterialCopies.Kind.Diagnostic,
                    BuildDiagnosticCopy(item.FailureReason),item.OriginalMaterial));
            }

            List<Material> written=OmniMaterialCopies.Write(contents,created);
            for(int index=0;index<contents.Count;index++){
                copies.Add(new OmniMaterialCopies.Copy(contents[index].Kind,written[index],contents[index].Original));
            }
            return copies;
        }

        private static Material BuildStandaloneCopy(Material original){
            var copy=new Material(original);
            if(copy.isVariant){
                // VariantはShaderを持てないので、親を外して現在の値を持つ独立Materialにします。
                copy.parent=null;
            }
            return copy;
        }

        private static Material BuildRadialCopy(BuiltInPlanItem item){
            Material copy=BuildStandaloneCopy(item.OriginalMaterial);
            if(item.UrpUpgrader!=null){
                // 先にURPのShaderとProperty名へ移し、その状態から対数Shaderへ切り替えます。
                OmniBuiltInToUrpUpgrade.Apply(copy,item.UrpUpgrader);
            }
            OmniMaterialShaderField.SetObject(copy,item.TargetShader);
            if(item.IsText){
                OmniTextMeshProText.MarkSourceKind(copy,item.SourceShader);
            }
            return copy;
        }

        private static Material BuildDiagnosticCopy(string reason){
            Shader shader=Shader.Find(DiagnosticShaderName);
            if(shader==null){
                throw new InvalidOperationException("Omni diagnostic Shader is missing: "+DiagnosticShaderName);
            }
            var copy=new Material(shader);
            if(copy.HasProperty("_RadialGlobal_UseRadialTransform")){
                // 診断置換対象は通常のUnity Transformを持つため、shared transform契約を
                // 明示します。0のままではRadialCamera下でnative clipへ縮退し、診断面が消えます。
                copy.SetFloat("_RadialGlobal_UseRadialTransform",-1f);
            }
            // SRPDefaultUnlit is selected from the transparent renderer list. The diagnostic
            // pass still uses Blend One Zero, alpha=1 and ZWrite On, so the surface is opaque.
            copy.renderQueue=shader.renderQueue;
            copy.SetOverrideTag(DiagnosticReasonTag,reason??string.Empty);
            return copy;
        }

        /// <summary>
        /// SceneやPrefabが参照しているのに消えている写しを、同じGUIDで作り直します（Assets/Radialを消した、入れずに受け取った
        /// など）。切替とビルドの準備の前に、対数用Shaderの作り直し（<see cref="OmniMissingShaderCopies"/>）に続けて呼びます。
        /// </summary>
        /// <returns>作り直した写しの数です。</returns>
        internal static int RestoreMissingCopies(ReferenceScope scope){
            var missing=new HashSet<string>(OmniMaterialCopies.FindMissing(scope==ReferenceScope.ProjectAssets
                ?AssetDatabase.GetAllAssetPaths().Where(IsReferenceTextPath)
                :EnumerateLoadedReferencePaths()).Select(reference=>reference.Key));
            if(missing.Count==0){
                return 0;
            }

            List<OmniMaterialCopies.Copy> found=OmniMaterialCopies.FindOriginals(missing);
            Plan plan=Analyze(new HashSet<Material>(found.Select(copy=>copy.Original)),null,
                allowUserGeneration:true,checkPatchExclusion:false);
            var contents=new List<OmniMaterialCopies.Copy>();
            foreach(OmniMaterialCopies.Copy copy in found){
                Material content;
                if(copy.Kind==OmniMaterialCopies.Kind.Diagnostic){
                    content=BuildDiagnosticCopy(
                        plan.DiagnosticItems.Find(item=>item.OriginalMaterial==copy.Original)?.FailureReason);
                }else{
                    // 今は変換できなければ、元のままの写しにします。続く整理が、参照を元へ戻して消します。
                    BuiltInPlanItem item=plan.BuiltInItems.Find(candidate=>candidate.OriginalMaterial==copy.Original);
                    content=item!=null?BuildRadialCopy(item):BuildStandaloneCopy(copy.Original);
                }
                contents.Add(new OmniMaterialCopies.Copy(copy.Kind,content,copy.Original));
            }
            OmniMaterialCopies.Write(contents,null);

            if(found.Count>0){
                Debug.Log(OmniL10n.Tr("[Omni] Recreated {0} Material copies that Scenes or Prefabs refer to:\n{1}",
                    found.Count,string.Join("\n",found.Select(
                        copy=>AssetDatabase.GetAssetPath(copy.Original)+" ("+copy.Original.name+")"))));
            }
            if(found.Count<missing.Count){
                Debug.LogWarning(OmniL10n.Tr(
                    "[Omni] {0} Material copies that Scenes or Prefabs refer to could not be recreated, because their original Materials no longer exist in the Project.",
                    missing.Count-found.Count));
            }
            return found.Count;
        }

        /// <summary>
        /// 渡した資産と、そこからたどれる資産のうち、消えている対数用Shaderか写しを指すファイルを返します。作り直しはしません。
        /// </summary>
        internal static List<string> FindFilesWithMissingOutputs(IEnumerable<string> roots){
            string[] files=AssetDatabase.GetDependencies(
                roots.Where(path=>!string.IsNullOrEmpty(path)).ToArray(),true).Where(IsReferenceTextPath).ToArray();
            return OmniMaterialCopies.FindMissing(files).Select(reference=>reference.Value)
                .Concat(OmniMissingShaderCopies.FindReferrers(files))
                .Distinct().OrderBy(path=>path,StringComparer.Ordinal).ToList();
        }

        private static bool IsReferenceTextPath(string path)=>
            path.StartsWith("Assets/",StringComparison.OrdinalIgnoreCase)&&CanContainSerializedMaterialReference(path);

        private static IEnumerable<string> EnumerateLoadedReferencePaths(){
            var roots=new List<string>();
            for(int index=0;index<SceneManager.sceneCount;index++){
                roots.Add(SceneManager.GetSceneAt(index).path);
            }
            roots.Add(AssetDatabase.GetAssetPath(GraphicsSettings.currentRenderPipeline));
            roots.RemoveAll(string.IsNullOrEmpty);
            return AssetDatabase.GetDependencies(roots.ToArray(),true).Where(IsReferenceTextPath);
        }

        private sealed class ProjectTextChange{
            public string AssetPath;
            public string OriginalText;
        }

        private static IEnumerable<Material> GetReplacementSources(Plan plan){
            for(int index=0;index<plan.BuiltInItems.Count;index++){
                yield return plan.BuiltInItems[index].OriginalMaterial;
            }
            for(int index=0;index<plan.DiagnosticItems.Count;index++){
                yield return plan.DiagnosticItems[index].OriginalMaterial;
            }
        }

        private static int ReplaceMaterialReferences(
            ReferenceScope scope,Material from,Material to,bool recordUndo,string undoName){
            using(OmniSwitchActivity.Measure("replaceReferences")){
                if(scope==ReferenceScope.ProjectAssets){
                    return ReplaceProjectMaterialReferences(from,to,recordUndo,undoName);
                }
                int changed=ReplaceLoadedSceneMaterialReferences(from,to,recordUndo,undoName);
                if(from!=null&&to!=null&&from!=to&&
                    (IsEmbeddedFullscreenGraphMaterial(from,AssetDatabase.GetAssetPath(from))||
                     IsEmbeddedFullscreenGraphMaterial(to,AssetDatabase.GetAssetPath(to)))){
                    changed+=ReplaceLoadedSceneSerializedReferences(from,to,recordUndo,undoName,
                        persistentBehavioursOnly:true);
                }
                return changed;
            }
        }

        /// <summary>
        /// Project全体の管理Material置換は、元Materialそのものを破壊せず、書換可能な
        /// serialized参照だけを同じGUID/local ID形式で差し替えます。2D/UIもMaterial参照の
        /// 一種として扱い、画面専用かどうかはScannerの明示的なShader用途判定へ委ねます。
        /// </summary>
        private static int ReplaceProjectMaterialReferences(
            Material from,Material to,bool recordUndo,string undoName){
            if(from==null||to==null||from==to){
                return 0;
            }

            string fromToken=GetSerializedObjectReferenceToken(from);
            string toToken=GetSerializedObjectReferenceToken(to);
            ProjectMutationSession session=s_ProjectSession;
            if(session!=null&&session.Index!=null&&session.Index.Tokens.Contains(toToken)){
                // 差し替え先が別の差し替え元でもあるときは、索引が古くなり得るので使いません。
                session.Index=null;
            }
            var changedFiles=new List<ProjectTextChange>();
            var changedScenes=new HashSet<Scene>();
            int changed=0;
            try{
                using(OmniSwitchActivity.Measure("sceneWalk")){
                    changed+=ReplaceLoadedSceneMaterialReferences(
                        from,to,recordUndo,undoName,changedScenes);
                    if(session==null||!session.SceneWalkDone.Contains(from)){
                        changed+=ReplaceLoadedSceneSerializedReferences(
                            from,to,recordUndo,undoName,changedScenes);
                    }
                }
                SaveScenesChangedByProjectReferenceReplacement(changedScenes);

                foreach(string assetPath in EnumerateProjectReferenceAssets(from)){
                    if(IsLoadedScenePath(assetPath)){
                        continue;
                    }
                    string fullPath=Path.GetFullPath(assetPath);
                    string source=File.ReadAllText(fullPath,Encoding.UTF8);
                    if(source.IndexOf(fromToken,StringComparison.Ordinal)<0){
                        throw new InvalidOperationException(
                            "Material reference dependency could not be rewritten safely: "+assetPath);
                    }
                    // 参照の種別（type: 2=Assetそのもの、3=Graph等の取り込み資産の内部）も差し替え先に合わせます。
                    // 種別を元のまま残すと、埋込みMaterial（type: 3）から管理Material（.mat、type: 2）への
                    // 置換が読み込めず、参照が空になります。
                    string toType=AssetDatabase.IsMainAsset(to)?"2":"3";
                    string replaced=OmniTextMeshProText.IsTextPair(from,to)
                        ?OmniTextMeshProText.ReplaceWorldTextReferences(
                            source,text=>ReplaceReferenceToken(text,fromToken,toToken,toType))
                        :ReplaceReferenceToken(source,fromToken,toToken,toType);
                    if(string.Equals(source,replaced,StringComparison.Ordinal)){
                        continue;
                    }
                    changedFiles.Add(new ProjectTextChange{
                        AssetPath=assetPath,
                        OriginalText=source,
                    });
                    WriteAssetTextAtomically(fullPath,replaced);
                    changed++;
                }
                for(int index=0;index<changedFiles.Count;index++){
                    if(session!=null){
                        // 同じ資産が複数のMaterialを参照していても、インポートは最後に1回だけにします。
                        session.PendingImports.Add(changedFiles[index].AssetPath);
                        continue;
                    }
                    AssetDatabase.ImportAsset(
                        changedFiles[index].AssetPath,
                        ImportAssetOptions.ForceSynchronousImport|ImportAssetOptions.ForceUpdate);
                }
                return changed;
            }catch{
                try{
                    var rollbackScenes=new HashSet<Scene>();
                    ReplaceLoadedSceneMaterialReferences(
                        to,from,false,"Omni: Roll Back Project Material References",
                        rollbackScenes);
                    ReplaceLoadedSceneSerializedReferences(
                        to,from,false,"Omni: Roll Back Project Material References",
                        rollbackScenes);
                    SaveScenesChangedByProjectReferenceReplacement(rollbackScenes);
                }catch(Exception sceneRollbackException){
                    Debug.LogError(
                        "[OmniMaterialSwitch] Loaded Scene reference rollback failed.\n"+
                        sceneRollbackException);
                }
                for(int index=changedFiles.Count-1;index>=0;index--){
                    ProjectTextChange change=changedFiles[index];
                    try{
                        WriteAssetTextAtomically(
                            Path.GetFullPath(change.AssetPath),change.OriginalText);
                        AssetDatabase.ImportAsset(
                            change.AssetPath,
                            ImportAssetOptions.ForceSynchronousImport|ImportAssetOptions.ForceUpdate);
                    }catch(Exception rollbackException){
                        Debug.LogError(
                            "[OmniMaterialSwitch] Project reference rollback failed: "+
                            change.AssetPath+"\n"+rollbackException);
                    }
                }
                throw;
            }
        }

        private static void ValidateProjectReferenceMutation(
            IEnumerable<Material> sourceMaterials){
            if(PrefabStageUtility.GetCurrentPrefabStage()!=null){
                throw new InvalidOperationException(
                    "Project Material switching is unavailable while Prefab Stage is open.");
            }
            if(!s_IgnoreProjectDirtySceneGuardForTests){
                for(int index=0;index<SceneManager.sceneCount;index++){
                    Scene scene=SceneManager.GetSceneAt(index);
                    if(scene.IsValid()&&scene.isLoaded&&scene.isDirty){
                        throw new InvalidOperationException(
                            "Project Material switching stopped because a loaded Scene has unsaved changes: "+
                            scene.path);
                    }
                }
            }
            var seen=new HashSet<Material>();
            if(sourceMaterials==null){
                return;
            }
            var uniqueSources=new List<Material>();
            foreach(Material candidate in sourceMaterials){
                if(candidate!=null&&seen.Add(candidate)){
                    uniqueSources.Add(candidate);
                }
            }
            ProjectReferenceIndex referenceIndex=ReuseOrBuildReferenceIndex(uniqueSources);
            if(s_ProjectSession!=null){
                s_ProjectSession.Index=referenceIndex;
            }
            foreach(Material source in uniqueSources){
                string token=GetSerializedObjectReferenceToken(source);
                foreach(string assetPath in referenceIndex.PathsFor(token)){
                    if(IsLoadedScenePath(assetPath)){
                        continue;
                    }
                    if(!AssetDatabase.IsOpenForEdit(
                            assetPath,StatusQueryOptions.UseCachedIfPossible)){
                        throw new InvalidOperationException(
                            "Material reference asset is read-only: "+assetPath);
                    }
                    string fullPath=Path.GetFullPath(assetPath);
                    if(!File.Exists(fullPath)){
                        throw new InvalidOperationException(
                            "Material reference asset is missing: "+assetPath);
                    }
                    string text=File.ReadAllText(fullPath,Encoding.UTF8);
                    if(!text.StartsWith("%YAML",StringComparison.Ordinal)||
                        text.IndexOf(token,StringComparison.Ordinal)<0){
                        throw new InvalidOperationException(
                            "Material reference asset is not a safely rewritable ForceText asset: "+
                            assetPath);
                    }
                }
            }
        }

        /// <summary>Project範囲の切替1回ぶんで、まとめて処理するための状態です。</summary>
        private sealed class ProjectMutationSession{
            internal ProjectReferenceIndex Index;
            /// <summary>
            /// 真のとき、書き込みの後も、索引が全ての対象を含んでいれば使い回します。写しの整理は、1件ごとに別のMaterialの
            /// 参照だけを書き換え、他のMaterialの参照先は変わらないので、索引を1回だけ作れば足ります。
            /// </summary>
            internal bool ReuseIndexAcrossWrites;
            /// <summary>写しの整理が、参照を戻す写しです。最初の復元で、これらの索引を1回だけ作ります。</summary>
            internal List<Material> IndexSources;
            internal readonly HashSet<string> PendingImports=
                new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            internal readonly HashSet<Scene> DeferredScenes=new HashSet<Scene>();
            internal readonly HashSet<Material> SceneWalkDone=new HashSet<Material>();
        }

        private static ProjectMutationSession s_ProjectSession;

        /// <summary>YAML資産や Scene を書いた回数です。索引を作ったあとに書き換わったかを判定します。</summary>
        private static long s_ProjectWriteStamp;
        private static string s_ReferenceIndexKey;
        private static ProjectReferenceIndex s_ReferenceIndex;
        private static int s_ReferenceIndexSession;
        private static long s_ReferenceIndexStamp;

        /// <summary>
        /// 同じ切替の中で、ドライランと本番が同じ材質の索引を求めるときに、作り直さず使い回します。
        /// 切替の外、または索引の作成後に YAML 資産や Scene を書いていたら、使い回しません。
        /// </summary>
        private static ProjectReferenceIndex ReuseOrBuildReferenceIndex(IReadOnlyList<Material> sources){
            ProjectMutationSession session=s_ProjectSession;
            if(session!=null&&session.ReuseIndexAcrossWrites&&session.Index!=null&&
                IndexCoversAll(session.Index,sources)){
                return session.Index;
            }
            string key=ReferenceIndexKey(sources);
            if(s_ReferenceIndex!=null&&CanReuseReferenceIndex(
                    s_ReferenceIndexKey,key,s_ReferenceIndexSession,OmniSwitchActivity.Session,
                    OmniSwitchActivity.IsActive,s_ReferenceIndexStamp,s_ProjectWriteStamp)){
                OmniSwitchActivity.Report(OmniL10n.Tr("Reusing the reference index"),0,0);
                return s_ReferenceIndex;
            }

            ProjectReferenceIndex built;
            using(OmniSwitchActivity.Measure("validateIndex")){
                built=BuildProjectReferenceIndex(sources);
            }
            if(OmniSwitchActivity.IsActive){
                s_ReferenceIndexKey=key;
                s_ReferenceIndex=built;
                s_ReferenceIndexSession=OmniSwitchActivity.Session;
                s_ReferenceIndexStamp=s_ProjectWriteStamp;
            }else{
                s_ReferenceIndexKey=null;
                s_ReferenceIndex=null;
            }
            return built;
        }

        private static bool IndexCoversAll(ProjectReferenceIndex index,IReadOnlyList<Material> sources){
            for(int sourceIndex=0;sourceIndex<sources.Count;sourceIndex++){
                if(sources[sourceIndex]==null||
                    !index.Tokens.Contains(GetSerializedObjectReferenceToken(sources[sourceIndex]))){
                    return false;
                }
            }
            return true;
        }

        /// <summary>索引の使い回しを許すかの判定です（純関数）。切替の中で、書き換えが無いときだけ真になります。</summary>
        internal static bool CanReuseReferenceIndex(
            string cachedKey,string key,int cachedSession,int session,bool active,
            long cachedStamp,long stamp){
            return active&&cachedKey!=null&&cachedKey==key&&cachedSession==session&&cachedStamp==stamp;
        }

        /// <summary>材質の参照（トークン）を並べた、索引の同一性のキーです。</summary>
        internal static string ReferenceIndexKey(IEnumerable<Material> sources){
            var tokens=new List<string>();
            foreach(Material source in sources){
                tokens.Add(GetSerializedObjectReferenceToken(source));
            }
            tokens.Sort(StringComparer.Ordinal);
            return string.Join("\n",tokens);
        }

        /// <summary>索引の対象になりうる資産の絶対パスです。対象外、またはファイルが無い資産は null を返します。</summary>
        private static string ReferenceCandidateFullPath(string path){
            if(string.IsNullOrEmpty(path)||
                !path.StartsWith("Assets/",StringComparison.OrdinalIgnoreCase)||
                AssetDatabase.IsValidFolder(path)||
                !CanContainSerializedMaterialReference(path)){
                return null;
            }
            string fullPath=Path.GetFullPath(path);
            return File.Exists(fullPath)?fullPath:null;
        }

        /// <summary>索引の読込で同時に持つ資産の上限です（件数と、ファイルの合計バイト数）。</summary>
        private const int PrefetchBatchMaxFiles=64;
        private const long PrefetchBatchMaxBytes=32L*1024*1024;

        /// <summary>
        /// <paramref name="startIndex"/> 以降の候補を、件数と合計サイズの上限まで並列に読みます。
        /// 全候補を一度に読むと、大きなプロジェクトでは数百MBの文字列を索引の完成まで抱えるため、束に分けます。
        /// </summary>
        private static Dictionary<string,string> PrefetchProjectTextBatch(string[] paths,int startIndex,out int endIndex){
            var fullPaths=new List<string>();
            long bytes=0;
            endIndex=startIndex;
            for(int index=startIndex;index<paths.Length&&fullPaths.Count<PrefetchBatchMaxFiles;index++){
                string fullPath=ReferenceCandidateFullPath(paths[index]);
                if(fullPath==null){
                    continue;
                }
                long length=new FileInfo(fullPath).Length;
                if(fullPaths.Count>0&&bytes+length>PrefetchBatchMaxBytes){
                    break;
                }
                fullPaths.Add(fullPath);
                bytes+=length;
                endIndex=index+1;
            }

            string[] texts;
            Exception[] errors;
            using(OmniSwitchActivity.Measure("readAssets")){
                OmniParallelFileReader.ReadAll(fullPaths,out texts,out errors);
            }
            var result=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
            for(int index=0;index<fullPaths.Count;index++){
                if(errors[index]==null&&texts[index]!=null){
                    result[fullPaths[index]]=texts[index];
                }
            }
            return result;
        }

        /// <summary>
        /// 差し替える全Materialについて、それを参照するYAML資産を、プロジェクトを1回走査して求めた結果です。
        /// 以前はMaterialごとに全ファイルを読み直していたため、数分かかっていました。
        /// </summary>
        private sealed class ProjectReferenceIndex{
            private static readonly List<string> NoPaths=new List<string>();
            internal readonly Dictionary<string,List<string>> PathsByToken=
                new Dictionary<string,List<string>>(StringComparer.Ordinal);
            internal readonly HashSet<string> Tokens=new HashSet<string>(StringComparer.Ordinal);

            internal IReadOnlyList<string> PathsFor(string token){
                return PathsByToken.TryGetValue(token,out List<string> paths)?paths:NoPaths;
            }
        }

        private static ProjectReferenceIndex BuildProjectReferenceIndex(IReadOnlyList<Material> sources){
            var index=new ProjectReferenceIndex();
            if(sources.Count==0){
                // 差し替える材質が無ければ、どの資産も参照していません。資産を読まずに空の索引を返します。
                return index;
            }
            ProjectReferenceScanCountForTests++;
            var tokensByGuid=new Dictionary<string,List<string>>(StringComparer.Ordinal);
            var sourcePathByToken=new Dictionary<string,string>(StringComparer.Ordinal);
            var sourcePaths=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for(int sourceIndex=0;sourceIndex<sources.Count;sourceIndex++){
                Material source=sources[sourceIndex];
                string token=GetSerializedObjectReferenceToken(source);
                string sourcePath=AssetDatabase.GetAssetPath(source);
                index.Tokens.Add(token);
                sourcePathByToken[token]=sourcePath;
                sourcePaths.Add(sourcePath);
                string guid=token.Substring(token.IndexOf("guid: ",StringComparison.Ordinal)+6);
                if(!tokensByGuid.TryGetValue(guid,out List<string> sameGuid)){
                    sameGuid=new List<string>();
                    tokensByGuid[guid]=sameGuid;
                }
                sameGuid.Add(token);
            }

            string[] paths=AssetDatabase.GetAllAssetPaths();
            Dictionary<string,string> prefetched=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
            var found=new List<string>();
            int prefetchEnd=0;
            for(int pathIndex=0;pathIndex<paths.Length;pathIndex++){
                OmniSwitchActivity.Report(
                    OmniL10n.Tr("Scanning project assets"),pathIndex+1,paths.Length);
                string path=paths[pathIndex];
                string fullPath=ReferenceCandidateFullPath(path);
                if(fullPath==null){
                    continue;
                }
                string text;
                if(!prefetched.TryGetValue(fullPath,out text)){
                    if(pathIndex>=prefetchEnd){
                        // 束の範囲の外に来たときだけ、今の資産から始まる次の束を読みます。古い束は、次の束を読む前に手放します。
                        prefetched=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
                        prefetched=PrefetchProjectTextBatch(paths,pathIndex,out prefetchEnd);
                    }
                    // 束の範囲にあるのに読めなかった資産は、後続を読み直さず、この資産だけ直接読みます。
                    if(!prefetched.TryGetValue(fullPath,out text)){
                        try{
                            text=File.ReadAllText(fullPath,Encoding.UTF8);
                        }catch(IOException exception){
                            throw new InvalidOperationException(
                                "Material reference asset could not be read: "+path,exception);
                        }
                    }
                }
                if(!text.StartsWith("%YAML",StringComparison.Ordinal)){
                    string[] dependencies=AssetDatabase.GetDependencies(path,false);
                    for(int dependencyIndex=0;dependencyIndex<dependencies.Length;dependencyIndex++){
                        if(sourcePaths.Contains(dependencies[dependencyIndex])){
                            throw new InvalidOperationException(
                                "Material reference asset is binary and cannot be rewritten safely: "+path);
                        }
                    }
                    continue;
                }

                // GUIDが一致した箇所だけ、完全な参照（fileIDつき）を確かめます。1つのファイルを1回なぞるだけで、
                // 差し替えるMaterialの数に比例して読み直しません。
                found.Clear();
                int cursor=0;
                while(true){
                    cursor=text.IndexOf("guid: ",cursor,StringComparison.Ordinal);
                    if(cursor<0){
                        break;
                    }
                    cursor+=6;
                    if(cursor+32>text.Length){
                        break;
                    }
                    if(tokensByGuid.TryGetValue(text.Substring(cursor,32),out List<string> candidates)){
                        for(int candidateIndex=0;candidateIndex<candidates.Count;candidateIndex++){
                            string candidate=candidates[candidateIndex];
                            if(!found.Contains(candidate)&&
                                text.IndexOf(candidate,StringComparison.Ordinal)>=0){
                                found.Add(candidate);
                            }
                        }
                    }
                }
                for(int foundIndex=0;foundIndex<found.Count;foundIndex++){
                    string token=found[foundIndex];
                    if(string.Equals(path,sourcePathByToken[token],StringComparison.OrdinalIgnoreCase)){
                        continue;
                    }
                    if(!index.PathsByToken.TryGetValue(token,out List<string> list)){
                        list=new List<string>();
                        index.PathsByToken[token]=list;
                    }
                    list.Add(path);
                }
            }

            return index;
        }

        /// <summary>
        /// 読み込み済みSceneの全コンポーネントを1回なぞって、対応表の全Materialを差し替えます。
        /// Materialごとに全コンポーネントのSerializedObjectを作り直すと、数が多いときに非常に遅いためです。
        /// </summary>
        private static int ReplaceLoadedSceneSerializedReferences(
            IReadOnlyDictionary<Material,Material> replacements,bool recordUndo,string undoName,
            HashSet<Scene> changedScenes){
            int changed=0;
            int visited=0;
            for(int sceneIndex=0;sceneIndex<SceneManager.sceneCount;sceneIndex++){
                Scene scene=SceneManager.GetSceneAt(sceneIndex);
                if(!scene.IsValid()||!scene.isLoaded||!RadialSwitchSceneScope.Includes(scene)){
                    continue;
                }
                foreach(GameObject root in scene.GetRootGameObjects()){
                    Component[] components=root.GetComponentsInChildren<Component>(true);
                    for(int componentIndex=0;componentIndex<components.Length;componentIndex++){
                        Component component=components[componentIndex];
                        if(component==null){
                            continue;
                        }
                        visited++;
                        if((visited&0xFF)==0){
                            OmniSwitchActivity.Report(
                                OmniL10n.Tr("Scanning Scene components"),visited,0);
                        }
                        var serialized=new SerializedObject(component);
                        SerializedProperty iterator=serialized.GetIterator();
                        bool enterChildren=true;
                        bool componentChanged=false;
                        while(iterator.NextVisible(enterChildren)){
                            enterChildren=true;
                            if(iterator.propertyType!=SerializedPropertyType.ObjectReference){
                                continue;
                            }
                            var current=iterator.objectReferenceValue as Material;
                            if(current==null||!replacements.TryGetValue(current,out Material replacement)||
                                !OmniTextMeshProText.MayReplace(component,current,replacement)){
                                continue;
                            }
                            if(!componentChanged&&recordUndo){
                                Undo.RecordObject(component,undoName);
                            }
                            iterator.objectReferenceValue=replacement;
                            componentChanged=true;
                            changed++;
                        }
                        if(componentChanged){
                            serialized.ApplyModifiedPropertiesWithoutUndo();
                            EditorUtility.SetDirty(component);
                            TrackChangedScene(changedScenes,component.gameObject.scene);
                        }
                    }
                }
            }
            return changed;
        }

        private static void PrepareLoadedSceneSerializedReplacements(
            Dictionary<Material,Material> replacements,string undoName){
            ProjectMutationSession session=s_ProjectSession;
            if(session==null||replacements==null||replacements.Count==0){
                return;
            }
            using(OmniSwitchActivity.Measure("sceneWalkBatch")){
                var changedScenes=new HashSet<Scene>();
                ReplaceLoadedSceneSerializedReferences(replacements,true,undoName,changedScenes);
                foreach(Scene scene in changedScenes){
                    session.DeferredScenes.Add(scene);
                }
                foreach(Material from in replacements.Keys){
                    session.SceneWalkDone.Add(from);
                }
            }
        }

        /// <summary>
        /// 後回しにしたSceneの保存と資産のインポートを、まとめて1回だけ実行します。
        /// Project範囲の切替の最後に呼びます（何度呼んでも、残りが無ければ何もしません）。
        /// </summary>
        private static void FlushProjectSession(){
            ProjectMutationSession session=s_ProjectSession;
            if(session==null){
                return;
            }
            if(session.DeferredScenes.Count>0){
                using(OmniSwitchActivity.Measure("sceneSave")){
                    OmniSwitchActivity.Report(OmniL10n.Tr("Saving Scenes"),0,0);
                    var scenes=new List<Scene>(session.DeferredScenes);
                    session.DeferredScenes.Clear();
                    SaveScenesNow(scenes);
                }
            }
            if(session.PendingImports.Count>0){
                using(OmniSwitchActivity.Measure("import")){
                    var importPaths=new List<string>(session.PendingImports);
                    session.PendingImports.Clear();
                    for(int index=0;index<importPaths.Count;index++){
                        OmniSwitchActivity.Report(
                            OmniL10n.Tr("Importing assets"),index+1,importPaths.Count);
                        AssetDatabase.ImportAsset(
                            importPaths[index],
                            ImportAssetOptions.ForceSynchronousImport|ImportAssetOptions.ForceUpdate);
                    }
                }
            }
        }

        private static IEnumerable<string> EnumerateProjectReferenceAssets(Material source){
            ProjectReferenceIndex index=s_ProjectSession?.Index;
            if(index!=null){
                string token=GetSerializedObjectReferenceToken(source);
                if(index.Tokens.Contains(token)){
                    return index.PathsFor(token);
                }
            }
            return EnumerateProjectReferenceAssetsByScan(source);
        }

        /// <summary>Project全体の参照を読み直した回数です。試験で使います。</summary>
        internal static int ProjectReferenceScanCountForTests{ get; private set; }

        private static IEnumerable<string> EnumerateProjectReferenceAssetsByScan(Material source){
            ProjectReferenceScanCountForTests++;
            string sourcePath=AssetDatabase.GetAssetPath(source);
            string token=GetSerializedObjectReferenceToken(source);
            string[] paths=AssetDatabase.GetAllAssetPaths();
            for(int index=0;index<paths.Length;index++){
                string path=paths[index];
                if(string.IsNullOrEmpty(path)||
                    !path.StartsWith("Assets/",StringComparison.OrdinalIgnoreCase)||
                    string.Equals(path,sourcePath,StringComparison.OrdinalIgnoreCase)||
                    AssetDatabase.IsValidFolder(path)||
                    !CanContainSerializedMaterialReference(path)){
                    continue;
                }
                string fullPath=Path.GetFullPath(path);
                if(!File.Exists(fullPath)){
                    continue;
                }
                string text;
                try{
                    text=File.ReadAllText(fullPath,Encoding.UTF8);
                }catch(IOException exception){
                    throw new InvalidOperationException(
                        "Material reference asset could not be read: "+path,exception);
                }
                if(!text.StartsWith("%YAML",StringComparison.Ordinal)){
                    string[] dependencies=AssetDatabase.GetDependencies(path,false);
                    for(int dependencyIndex=0;dependencyIndex<dependencies.Length;dependencyIndex++){
                        if(string.Equals(
                                dependencies[dependencyIndex],sourcePath,
                                StringComparison.OrdinalIgnoreCase)){
                            throw new InvalidOperationException(
                                "Material reference asset is binary and cannot be rewritten safely: "+path);
                        }
                    }
                    continue;
                }
                if(text.IndexOf(token,StringComparison.Ordinal)>=0){
                    yield return path;
                }
            }
        }

        private static bool CanContainSerializedMaterialReference(string assetPath){
            string extension=Path.GetExtension(assetPath);
            return string.Equals(extension,".unity",StringComparison.OrdinalIgnoreCase)||
                string.Equals(extension,".prefab",StringComparison.OrdinalIgnoreCase)||
                string.Equals(extension,".asset",StringComparison.OrdinalIgnoreCase)||
                string.Equals(extension,".mat",StringComparison.OrdinalIgnoreCase)||
                string.Equals(extension,".controller",StringComparison.OrdinalIgnoreCase)||
                string.Equals(extension,".overrideController",StringComparison.OrdinalIgnoreCase)||
                string.Equals(extension,".anim",StringComparison.OrdinalIgnoreCase)||
                string.Equals(extension,".playable",StringComparison.OrdinalIgnoreCase)||
                string.Equals(extension,".timeline",StringComparison.OrdinalIgnoreCase)||
                string.Equals(extension,".mask",StringComparison.OrdinalIgnoreCase)||
                string.Equals(extension,".renderTexture",StringComparison.OrdinalIgnoreCase)||
                string.Equals(extension,".spriteatlas",StringComparison.OrdinalIgnoreCase)||
                string.Equals(extension,".guiskin",StringComparison.OrdinalIgnoreCase)||
                string.Equals(extension,".terrainlayer",StringComparison.OrdinalIgnoreCase)||
                string.Equals(extension,".preset",StringComparison.OrdinalIgnoreCase)||
                string.Equals(extension,".vfx",StringComparison.OrdinalIgnoreCase)||
                string.Equals(extension,".shadergraph",StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>参照のfileID／GUIDと種別（type）を、差し替え先に合わせて書き換えます。</summary>
        internal static string ReplaceReferenceToken(
            string source,string fromToken,string toToken,string toType){
            return System.Text.RegularExpressions.Regex.Replace(
                source,
                System.Text.RegularExpressions.Regex.Escape(fromToken)+@", type: \d",
                toToken+", type: "+toType);
        }

        private static string GetSerializedObjectReferenceToken(UnityEngine.Object asset){
            if(asset==null||!AssetDatabase.TryGetGUIDAndLocalFileIdentifier(
                    asset,out string guid,out long localId)||string.IsNullOrEmpty(guid)){
                throw new InvalidOperationException(
                    "Material reference has no stable GUID/local ID: "+
                    (asset!=null?asset.name:"<missing>"));
            }
            return "fileID: "+localId+", guid: "+guid;
        }

        private static bool IsLoadedScenePath(string assetPath){
            for(int index=0;index<SceneManager.sceneCount;index++){
                Scene scene=SceneManager.GetSceneAt(index);
                if(scene.IsValid()&&scene.isLoaded&&string.Equals(
                        scene.path,assetPath,StringComparison.OrdinalIgnoreCase)){
                    return true;
                }
            }
            return false;
        }

        private static int ReplaceLoadedSceneSerializedReferences(
            Material from,Material to,bool recordUndo,string undoName,
            HashSet<Scene> changedScenes=null,bool persistentBehavioursOnly=false){
            int changed=0;
            for(int sceneIndex=0;sceneIndex<SceneManager.sceneCount;sceneIndex++){
                Scene scene=SceneManager.GetSceneAt(sceneIndex);
                if(!scene.IsValid()||!scene.isLoaded||!RadialSwitchSceneScope.Includes(scene)){
                    continue;
                }
                foreach(GameObject root in scene.GetRootGameObjects()){
                    Component[] components=root.GetComponentsInChildren<Component>(true);
                    for(int componentIndex=0;componentIndex<components.Length;componentIndex++){
                        Component component=components[componentIndex];
                        if(component==null||!OmniTextMeshProText.MayReplace(component,from,to)||(persistentBehavioursOnly&&
                            (!(component is MonoBehaviour)||!RadialSceneMaterialState.IsPersistentSceneComponent(component)))){
                            continue;
                        }
                        var serialized=new SerializedObject(component);
                        SerializedProperty iterator=serialized.GetIterator();
                        bool enterChildren=true;
                        bool componentChanged=false;
                        while(iterator.NextVisible(enterChildren)){
                            enterChildren=true;
                            if(iterator.propertyType!=SerializedPropertyType.ObjectReference||
                                iterator.objectReferenceValue!=from){
                                continue;
                            }
                            if(!componentChanged&&recordUndo){
                                Undo.RecordObject(component,undoName);
                            }
                            iterator.objectReferenceValue=to;
                            componentChanged=true;
                            changed++;
                        }
                        if(componentChanged){
                            serialized.ApplyModifiedPropertiesWithoutUndo();
                            EditorUtility.SetDirty(component);
                            TrackChangedScene(changedScenes,component.gameObject.scene);
                        }
                    }
                }
            }
            return changed;
        }

        private static void TrackChangedScene(
            HashSet<Scene> changedScenes,Scene scene){
            if(changedScenes!=null&&scene.IsValid()&&scene.isLoaded){
                changedScenes.Add(scene);
            }
        }

        private static void SaveScenesChangedByProjectReferenceReplacement(
            IEnumerable<Scene> changedScenes){
            ProjectMutationSession session=s_ProjectSession;
            if(session!=null&&changedScenes!=null){
                // Sceneの保存は、差し替えるMaterialごとではなく、最後に1回だけ行います。
                foreach(Scene scene in changedScenes){
                    if(scene.IsValid()&&scene.isLoaded){
                        session.DeferredScenes.Add(scene);
                    }
                }
                return;
            }
            SaveScenesNow(changedScenes);
        }

        private static void SaveScenesNow(
            IEnumerable<Scene> changedScenes){
            s_ProjectWriteStamp++;
            if(changedScenes==null){
                return;
            }
            foreach(Scene scene in changedScenes){
                if(!scene.IsValid()||!scene.isLoaded||!scene.isDirty){
                    continue;
                }
                if(string.IsNullOrEmpty(scene.path)||!EditorSceneManager.SaveScene(scene)){
                    throw new IOException(
                        "Failed to save a Scene after Material reference replacement: "+
                        (string.IsNullOrEmpty(scene.path)?scene.name:scene.path));
                }
            }
        }

        private static void WriteAssetTextAtomically(string fullPath,string contents){
            s_ProjectWriteStamp++;
            string directory=Path.GetDirectoryName(fullPath);
            string tempPath=Path.Combine(
                directory??string.Empty,
                Path.GetFileName(fullPath)+".omni-"+Guid.NewGuid().ToString("N")+".tmp");
            try{
                File.WriteAllText(tempPath,contents,new UTF8Encoding(false));
                File.Replace(tempPath,fullPath,null);
            }finally{
                if(File.Exists(tempPath)){
                    File.Delete(tempPath);
                }
            }
        }

        private static int ReplaceLoadedSceneMaterialReferences(
            Material from,Material to,bool recordUndo,string undoName,
            HashSet<Scene> changedScenes=null){
            if(from==null||to==null||from==to){
                return 0;
            }

            int changed=0;
            bool textPair=OmniTextMeshProText.IsTextPair(from,to);
            foreach(Renderer renderer in RadialSceneMaterialState.EnumerateRenderers()){
                if(textPair){
                    changed+=ReplaceWorldTextReferences(renderer,from,to,recordUndo,undoName,changedScenes);
                }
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
                    TrackChangedScene(changedScenes,renderer.gameObject.scene);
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
                TrackChangedScene(changedScenes,terrain.gameObject.scene);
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
                TrackChangedScene(changedScenes,projector.gameObject.scene);
                changed++;
            }
            return changed;
        }

        /// <summary>
        /// 3Dの文字の部品は、RendererとはべつにMaterialの参照を持ち、作り直しのたびにRendererへ入れ直します。
        /// 両方を差し替えないと、Sceneを開き直した時に元のMaterialへ戻ります。
        /// </summary>
        private static int ReplaceWorldTextReferences(
            Renderer renderer,Material from,Material to,bool recordUndo,string undoName,HashSet<Scene> changedScenes){
            int changed=0;
            foreach(MonoBehaviour behaviour in renderer.GetComponents<MonoBehaviour>()){
                if(!OmniTextMeshProText.IsWorldText(behaviour)){
                    continue;
                }
                var serialized=new SerializedObject(behaviour);
                SerializedProperty iterator=serialized.GetIterator();
                int before=changed;
                while(iterator.Next(true)){
                    if(iterator.propertyType==SerializedPropertyType.ObjectReference&&
                        iterator.objectReferenceValue==from){
                        iterator.objectReferenceValue=to;
                        changed++;
                    }
                }
                if(changed==before){
                    continue;
                }
                if(recordUndo){
                    Undo.RecordObject(behaviour,undoName);
                }
                serialized.ApplyModifiedPropertiesWithoutUndo();
                EditorUtility.SetDirty(behaviour);
                TrackChangedScene(changedScenes,behaviour.gameObject.scene);
            }
            return changed;
        }

        /// <summary>SceneのMaterial収集だけに使うURPを一時的に指定します。nullで解除します。</summary>
        internal static void SetLoadedScenePipelineForTests(UniversalRenderPipelineAsset pipeline){
            s_LoadedScenePipelineForTests=pipeline;
        }

        internal static void SetProjectDirtySceneGuardOverrideForTests(bool ignore){
            s_IgnoreProjectDirtySceneGuardForTests=ignore;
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

        /// <summary>
        /// 計画の並び順です。組み込みやモデルの中のMaterialは置き場所が同じなので、中の番号でも並べます。
        /// 置き場所だけだと並びが毎回変わり、<see cref="SamePlan"/>が「状態が変わった」と誤って止めます。
        /// </summary>
        private static int ComparePlanOrder(
            string leftPath,Material left,string rightPath,Material right){
            int order=string.CompareOrdinal(leftPath,rightPath);
            if(order!=0||ReferenceEquals(left,right)){
                return order;
            }
            AssetDatabase.TryGetGUIDAndLocalFileIdentifier(left,out _,out long leftId);
            AssetDatabase.TryGetGUIDAndLocalFileIdentifier(right,out _,out long rightId);
            return leftId.CompareTo(rightId);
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
            // 準備は生成器の失敗理由を保持し、再照合は現在の出力を診断します。
            // 文面が違っても、同じ材質が診断対象のままなら準備時の理由を通知に使います。
            for(int index=0;index<expected.DiagnosticItems.Count;index++){
                if(expected.DiagnosticItems[index].OriginalMaterial!=
                        actual.DiagnosticItems[index].OriginalMaterial||
                    expected.DiagnosticItems[index].SourceShader!=
                        actual.DiagnosticItems[index].SourceShader||
                    !string.Equals(expected.DiagnosticItems[index].StateHash,
                        actual.DiagnosticItems[index].StateHash,StringComparison.Ordinal)){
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
        }

        private static void OnUndoRedo(){
            RadialGlobalRenderSystem.MarkDirty();
        }
    }
}
