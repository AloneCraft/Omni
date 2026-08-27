using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using Omni.Localization;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Omni.Saturn.Editor{
    /// <summary>
    /// Saturn Sceneの構造検証結果です。エラー一覧は外部から変更できません。
    /// </summary>
    public sealed class SaturnSceneValidationResult{
        private readonly ReadOnlyCollection<string> m_Errors;

        internal SaturnSceneValidationResult(IList<string> errors){
            int count=errors==null?0:errors.Count;
            var copied=new string[count];
            for(int i=0;i<count;i++){
                copied[i]=errors[i]??string.Empty;
            }

            this.m_Errors=Array.AsReadOnly(copied);
        }

        /// <summary>構造エラーがない場合はtrueです。</summary>
        public bool IsValid{
            get{
                return this.m_Errors.Count==0;
            }
        }

        /// <summary>検出したエラーの不変一覧です。</summary>
        public ReadOnlyCollection<string> Errors{
            get{
                return this.m_Errors;
            }
        }

        /// <summary>ログやIPC結果へ出せる表示文字列です。</summary>
        public string ToDisplayString(){
            return this.IsValid?OmniL10n.Tr("The Saturn Scene structure validation passed."):string.Join("\n",this.m_Errors);
        }
    }

    /// <summary>
    /// Saturn Sceneとrelease用Asset参照を検証します。
    /// <para>
    /// Scene: <c>Assets/Scenes/Saturn/Saturn.unity</c>。IPCは
    /// <see cref="ExecuteValidateSaturnScene"/>を呼び、Sceneを再生成せずに構造だけを確認します。
    /// 実WAV・BGM・立ち絵が未導入の期間は<see cref="ValidateReleaseAssets"/>が失敗するのが正常です。
    /// </para>
    /// </summary>
    public static class SaturnSceneValidator{
        /// <summary>
        /// 外部IPCと自動化から呼ぶ、引数なしの構造検証入口です。
        /// </summary>
        /// <exception cref="InvalidOperationException">Scene構造が不正な場合。</exception>
        public static void ExecuteValidateSaturnScene(){
            SaturnSceneValidationResult result=ValidateBuiltScene();
            if(!result.IsValid){
                throw new InvalidOperationException(result.ToDisplayString());
            }

            Debug.Log($"[Saturn] {result.ToDisplayString()}");
        }

        /// <summary>
        /// 外部IPCとrelease automationから呼ぶ、必須音源・クレジットを含む検証入口です。
        /// </summary>
        /// <exception cref="InvalidOperationException">構造またはrelease資産が不正な場合。</exception>
        public static void ExecuteValidateSaturnRelease(){
            SaturnSceneValidationResult result=ValidateReleaseAssets();
            if(!result.IsValid){
                throw new InvalidOperationException(result.ToDisplayString());
            }

            Debug.Log($"[Saturn] {result.ToDisplayString()}");
        }

        /// <summary>
        /// 保存済みSaturn Sceneを読み取り専用で開いて構造を検証します。
        /// </summary>
        /// <returns>構造検証結果。</returns>
        public static SaturnSceneValidationResult ValidateBuiltScene(){
            return ValidateAtPath(false);
        }

        /// <summary>
        /// 保存済みSaturn Sceneを読み取り専用で開き、必須配布資産まで検証します。
        /// </summary>
        /// <returns>release資産を含む検証結果。</returns>
        public static SaturnSceneValidationResult ValidateReleaseAssets(){
            return ValidateAtPath(true);
        }

        /// <summary>
        /// 既に読み込まれたSceneの構造を検証します。EditModeテストは一時Sceneへ使えます。
        /// </summary>
        /// <param name="scene">検証対象の読み込み済みScene。</param>
        /// <returns>構造検証結果。</returns>
        public static SaturnSceneValidationResult ValidateScene(Scene scene){
            var errors=new List<string>();
            SaturnSceneReferences references=ValidateStructure(scene,errors);
            _=references;
            return new SaturnSceneValidationResult(errors);
        }

        private static SaturnSceneValidationResult ValidateAtPath(bool includeReleaseAssets){
            var errors=new List<string>();
            if(AssetDatabase.LoadAssetAtPath<SceneAsset>(SaturnSceneBuilder.ScenePath)==null){
                errors.Add(OmniL10n.Tr("The Saturn Scene does not exist: {0}", SaturnSceneBuilder.ScenePath));
                return new SaturnSceneValidationResult(errors);
            }

            Scene scene=SceneManager.GetSceneByPath(SaturnSceneBuilder.ScenePath);
            bool closeAfterValidation=false;
            if(!scene.IsValid()||!scene.isLoaded){
                scene=EditorSceneManager.OpenScene(SaturnSceneBuilder.ScenePath,OpenSceneMode.Additive);
                closeAfterValidation=true;
            }

            try{
                SaturnSceneReferences references=ValidateStructure(scene,errors);
                if(includeReleaseAssets&&references!=null){
                    ValidateRelease(references,errors);
                }
            }finally{
                if(closeAfterValidation&&scene.IsValid()&&scene.isLoaded){
                    EditorSceneManager.CloseScene(scene,true);
                }
            }

            return new SaturnSceneValidationResult(errors);
        }

        private static SaturnSceneReferences ValidateStructure(Scene scene,List<string> errors){
            if(!scene.IsValid()||!scene.isLoaded){
                errors.Add(OmniL10n.Tr("The Saturn Scene to validate is not loaded."));
                return null;
            }

            GameObject root=FindObject(scene,"Saturn Demo");
            if(root==null){
                errors.Add(OmniL10n.Tr("The Saturn Demo root is missing."));
                return null;
            }

            SaturnSceneReferences references=root.GetComponent<SaturnSceneReferences>();
            if(root.GetComponent<SaturnDirector>()==null){
                errors.Add(OmniL10n.Tr("The Saturn Demo is missing a SaturnDirector."));
            }

            if(references==null){
                errors.Add(OmniL10n.Tr("The Saturn Demo is missing SaturnSceneReferences."));
            }else{
                if(references.DemoDefinition==null){
                    errors.Add(OmniL10n.Tr("The Saturn Demo's Demo Definition reference is missing."));
                }else if(!references.DemoDefinition.TryValidate(out string demoError)){
                    errors.Add(OmniL10n.Tr("The Saturn Demo Definition is invalid: {0}", demoError));
                }

                if(references.PresentationDefinition==null){
                    errors.Add(OmniL10n.Tr("The Saturn Demo's Presentation Definition reference is missing."));
                }
            }

            GameObject body=FindObject(scene,"Saturn Body");
            if(body==null||body.GetComponent<MeshFilter>()==null||body.GetComponent<MeshRenderer>()==null){
                errors.Add(OmniL10n.Tr("The Saturn Body's Macro MeshRenderer wiring is missing."));
            }else if(body.GetComponent<MeshFilter>().sharedMesh==null||body.GetComponent<MeshRenderer>().sharedMaterial==null){
                errors.Add(OmniL10n.Tr("The Saturn Body's Mesh or Material reference is missing."));
            }

            GameObject macroRing=FindObject(scene,"Saturn Macro Ring");
            if(macroRing==null||macroRing.GetComponent<MeshFilter>()==null||macroRing.GetComponent<MeshRenderer>()==null){
                errors.Add(OmniL10n.Tr("The Saturn Macro Ring's MeshRenderer wiring is missing."));
            }else if(macroRing.GetComponent<MeshFilter>().sharedMesh==null||macroRing.GetComponent<MeshRenderer>().sharedMaterial==null){
                errors.Add(OmniL10n.Tr("The Saturn Macro Ring's Mesh or Material reference is missing."));
            }else if(macroRing.GetComponent<SaturnMacroRingController>()==null){
                errors.Add(OmniL10n.Tr("The Saturn Macro Ring is missing a SaturnMacroRingController."));
            }

            GameObject mesoOrbitOrigin=FindObject(scene,"Saturn Meso Orbit Origin");
            if(mesoOrbitOrigin==null){
                errors.Add(OmniL10n.Tr("The Saturn Meso Orbit Origin is missing."));
            }else if(mesoOrbitOrigin.transform.localPosition.sqrMagnitude>1e-10f||Vector3.Distance(mesoOrbitOrigin.transform.localScale,Vector3.one)>1e-5f||Quaternion.Angle(mesoOrbitOrigin.transform.localRotation,Quaternion.Euler(0.0f,0.0f,26.73f))>0.01f){
                errors.Add(OmniL10n.Tr(
                    "The Saturn Meso Orbit Origin's position, scale, or tilt is incorrect."));
            }

            GameObject meso=FindObject(scene,"Saturn Meso BRG");
            if(meso==null){
                errors.Add(OmniL10n.Tr("The Saturn Meso BRG's wiring destination is missing."));
            }else if(meso.GetComponentInChildren<MeshRenderer>(true)!=null){
                errors.Add(OmniL10n.Tr(
                    "The Saturn Meso BRG has a MeshRenderer fallback outside diagnostics. Use the " +
                    "BRG backend."));
            }else if(mesoOrbitOrigin!=null&&meso.transform.parent!=mesoOrbitOrigin.transform){
                errors.Add(OmniL10n.Tr(
                    "The Saturn Meso BRG must be a child of the Saturn Meso Orbit Origin."));
            }else if(meso.GetComponent<SaturnRingRenderer>()==null){
                errors.Add(OmniL10n.Tr("The Saturn Meso BRG is missing a SaturnRingRenderer."));
            }

            GameObject cameraObject=FindObject(scene,"Main Camera");
            if(cameraObject==null||cameraObject.GetComponent<Camera>()==null){
                errors.Add(OmniL10n.Tr("The Main Camera is missing."));
            }

            GameObject presentation=FindObject(scene,"Saturn Presentation");
            SaturnPresentationController presentationController=presentation==null?null:presentation.GetComponent<SaturnPresentationController>();
            if(presentationController==null){
                errors.Add(OmniL10n.Tr("The Saturn Presentation is missing a SaturnPresentationController."));
            }else if(references!=null&&references.PresentationDefinition!=null&&presentationController.Presentation!=references.PresentationDefinition){
                errors.Add(OmniL10n.Tr(
                    "The SaturnPresentationController's Definition reference does not match the " +
                    "Saturn Scene root."));
            }

            GameObject presentationCanvas=FindObject(scene,"Saturn Presentation Canvas");
            if(presentationCanvas==null||presentationCanvas.GetComponent<Canvas>()==null||presentationCanvas.GetComponent<SaturnCaptionController>()==null){
                errors.Add(OmniL10n.Tr(
                    "The Saturn Presentation Canvas or SaturnCaptionController is missing."));
            }

            GameObject audioObject=FindObject(scene,"Saturn Audio");
            if(audioObject==null||audioObject.GetComponents<AudioSource>().Length<2){
                errors.Add(OmniL10n.Tr(
                    "The Saturn Audio does not have 2 AudioSources for BGM/communication."));
            }else if(audioObject.GetComponent<SaturnSequenceAudioController>()==null){
                errors.Add(OmniL10n.Tr("The Saturn Audio is missing a SaturnSequenceAudioController."));
            }

            return references;
        }

        private static void ValidateRelease(SaturnSceneReferences references,List<string> errors){
            if(references.PresentationDefinition==null){
                return;
            }

            var assetIssues=new List<SaturnAssetValidationIssue>();
            if(!references.PresentationDefinition.ValidateForRelease(assetIssues)){
                for(int i=0;i<assetIssues.Count;i++){
                    if(assetIssues[i].IsBlocking){
                        errors.Add(assetIssues[i].ToString());
                    }
                }
            }
        }

        private static GameObject FindObject(Scene scene,string name){
            GameObject[] roots=scene.GetRootGameObjects();
            for(int rootIndex=0;rootIndex<roots.Length;rootIndex++){
                Transform[] transforms=roots[rootIndex].GetComponentsInChildren<Transform>(true);
                for(int transformIndex=0;transformIndex<transforms.Length;transformIndex++){
                    if(string.Equals(transforms[transformIndex].name,name,StringComparison.Ordinal)){
                        return transforms[transformIndex].gameObject;
                    }
                }
            }

            return null;
        }
    }
}
