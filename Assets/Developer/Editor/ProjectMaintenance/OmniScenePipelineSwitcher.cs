using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEditor.TestTools.TestRunner.Api;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;

namespace Omni.Development.ProjectMaintenance{
    /// <summary>
    /// <see cref="OmniScenePipelineRequirements"/>に登録したデモのSceneを読み込んでいる間だけ、品質レベルの
    /// URP資産をそのデモの資産へ差し替え、Sceneが無くなったら元へ戻します（開発環境だけの仕組み）。
    /// URP Package SamplesはCameraが専用URP資産のRenderer一覧を番号で選ぶため、PC_Highのままでは描けません。
    /// 差し替えはメモリ上だけにとどめ、QualitySettings.assetへの保存とPlayerビルドには持ち込みません。
    /// 登録でforwardPlusWhileLoadedを指定した資産は、ForwardのRendererも同じ間だけメモリ上でForward+にします。
    /// </summary>
    [InitializeOnLoad]
    internal static class OmniScenePipelineSwitcher{
        internal const string QualitySettingsPath="ProjectSettings/QualitySettings.asset";
        private const string OriginalKey="Omni.ScenePipelineSwitcher.Original";
        private const string AppliedKey="Omni.ScenePipelineSwitcher.Applied";
        private const string OriginalAntiAliasingKey="Omni.ScenePipelineSwitcher.OriginalAntiAliasing";
        private const string LeftoverWarnedKey="Omni.ScenePipelineSwitcher.LeftoverWarned";
        internal const string TestRunKey="Omni.ScenePipelineSwitcher.TestRun";
        internal const string UserRequirementKey="Omni.ScenePipelineSwitcher.UserRequirement";
        private const string HoldUntilKey="Omni.ScenePipelineSwitcher.HoldUntil";
        private const string ForwardPlusRenderersKey="Omni.ScenePipelineSwitcher.ForwardPlusRenderers";
        private const float RestoreHoldSeconds=30f;
        private const string NoneGuid="none";
        private const string LogPrefix="[Omni][Scene URP資産] ";
        private static readonly HashSet<string> s_WarnedScenes=new HashSet<string>(StringComparer.Ordinal);
        private static string s_LastProblem=string.Empty;
        private static bool s_EvaluateQueued;

        static OmniScenePipelineSwitcher(){
            EditorSceneManager.sceneOpening+=OnSceneOpening;
            EditorSceneManager.sceneOpened+=OnSceneOpened;
            EditorSceneManager.sceneClosed+=OnSceneClosed;
            EditorSceneManager.newSceneCreated+=OnNewSceneCreated;
            SceneManager.sceneLoaded+=OnSceneLoaded;
            SceneManager.sceneUnloaded+=OnSceneUnloaded;
            EditorApplication.playModeStateChanged+=OnPlayModeStateChanged;
            EditorApplication.quitting+=OnQuitting;
            TestRunnerApi.RegisterTestCallback(new TestRunCallbacks());
            if(!HasLoadedScene()){
                ApplyLastSceneSetup(ReadLastSceneSetup());
            }

            QueueEvaluate();
        }

        /// <summary>この仕組みが品質レベルのURP資産を差し替えている間はtrueです。</summary>
        internal static bool IsSwitched=>!string.IsNullOrEmpty(SessionState.GetString(AppliedKey,string.Empty));

        /// <summary>読み込み済みのSceneから、品質レベルのURP資産を決め直します。</summary>
        internal static void Evaluate(){
            OmniScenePipelineRequirements requirements=OmniScenePipelineRequirements.Load();
            if(requirements==null){
                if(IsSwitched){
                    Restore();
                }

                return;
            }

            var required=new List<(RenderPipelineAsset asset,string scenePath)>();
            bool hasScenePath=false;
            for(int i=0;i<SceneManager.sceneCount;i++){
                Scene scene=SceneManager.GetSceneAt(i);
                if(!scene.isLoaded){
                    continue;
                }

                if(!string.IsNullOrEmpty(scene.path)){
                    hasScenePath=true;
                }

                RenderPipelineAsset asset=requirements.Resolve(scene.path);
                if(asset!=null){
                    required.Add((asset,scene.path));
                }
            }

            if(hasScenePath){
                SessionState.EraseFloat(HoldUntilKey);
                RememberUserRequirement(required);
            }else if(SessionState.GetFloat(HoldUntilKey,0f)>(float)EditorApplication.timeSinceStartup){
                // テストの後、テストランナーが元のSceneを戻すまでの間（未保存のSceneだけの間）は戻しません。
                return;
            }

            Apply(requirements,required);
        }

        /// <summary>
        /// 要求の集合から品質レベルのURP資産を決めます。要求が0個なら元へ戻し、1個ならその資産へ切り替えます。
        /// 2個以上、または他の処理（HubのOmniVerificationPipelineScopeなど）が差し替え中なら切り替えません。
        /// </summary>
        internal static void Apply(OmniScenePipelineRequirements requirements,
            IReadOnlyList<(RenderPipelineAsset asset,string scenePath)> required){
            if(BuildPipeline.isBuildingPlayer){
                return;
            }

            RenderPipelineAsset current=QualitySettings.renderPipeline;
            if(IsSwitched&&current!=LoadAsset(AppliedKey)){
                Report($"他の処理が品質レベルのURP資産を{NameOf(current)}へ変えています。元に戻るまで切り替えません。");
                return;
            }

            var distinct=new List<RenderPipelineAsset>();
            var scenes=new List<string>();
            for(int i=0;i<required.Count;i++){
                if(!distinct.Contains(required[i].asset)){
                    distinct.Add(required[i].asset);
                }

                scenes.Add(Path.GetFileNameWithoutExtension(required[i].scenePath)+"→"+required[i].asset.name);
            }

            if(distinct.Count==0){
                s_LastProblem=string.Empty;
                if(IsSwitched){
                    Restore();
                }else{
                    WarnLeftover(requirements,current);
                }

                return;
            }

            if(distinct.Count>1){
                if(IsSwitched){
                    Restore();
                }

                Report("読み込み済みのSceneが別々のURP資産を前提にしています（"+string.Join("、",scenes)+
                    "）。どれにも切り替えません。Sceneを1つのデモだけにしてください。",true);
                return;
            }

            s_LastProblem=string.Empty;
            RenderPipelineAsset target=distinct[0];
            if(current==target){
                // 切替済みのまま登録が変わった場合（Domain Reloadの後など）も、Forward+の上書きを揃えます。
                if(IsSwitched&&requirements!=null&&requirements.RequiresForwardPlus(target)&&
                    string.IsNullOrEmpty(SessionState.GetString(ForwardPlusRenderersKey,string.Empty))){
                    OverrideRenderingModes(target);
                }

                return;
            }

            if(!IsSwitched){
                SessionState.SetString(OriginalKey,GuidOf(current));
                // URPはパイプラインを作るたびに資産のMSAAを品質設定のantiAliasingへ書き写します
                // （UniversalRenderPipelineのコンストラクター）。戻すときに元の値も戻すため控えます。
                SessionState.SetInt(OriginalAntiAliasingKey,QualitySettings.antiAliasing);
            }

            // 別のデモの資産から移るときは、前の資産のRendererを先に戻します。
            RestoreRenderingModes();
            SessionState.SetString(AppliedKey,GuidOf(target));
            QualitySettings.renderPipeline=target;
            Debug.Log(LogPrefix+string.Join("、",scenes)+$" のため、品質レベル\"{CurrentQualityName()}\"のURP資産を"+
                $"{NameOf(current)}から{target.name}へ切り替えました。Sceneを閉じると戻します（ProjectSettingsには保存しません）。");
            if(requirements!=null&&requirements.RequiresForwardPlus(target)){
                OverrideRenderingModes(target);
            }
        }

        /// <summary>
        /// URP資産のRendererのうちForwardのものを、メモリ上だけForward+にします（資産のファイルは変えません）。
        /// ForwardではScene BRGの物体が追加ライトを受けられないのでLegacyで描かれ、Legacyは保守Boundsで
        /// 物体ごとの反射Probeを選び違えます。Forward+は追加ライトも反射Probeも画素ごとに引くので、対数でも
        /// 標準と同じ画像になります。URPのrenderingModeのsetterはRendererの作り直しだけを要求し、
        /// 資産を保存対象（EditorUtility.SetDirty）にはしません。
        /// </summary>
        private static void OverrideRenderingModes(RenderPipelineAsset target){
            if(target is not UniversalRenderPipelineAsset universal){
                return;
            }

            var guids=new List<string>();
            var names=new List<string>();
            foreach(ScriptableRendererData data in universal.rendererDataList){
                if(data is UniversalRendererData rendererData&&rendererData.renderingMode==RenderingMode.Forward){
                    string guid=AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(rendererData));
                    if(string.IsNullOrEmpty(guid)){
                        continue;
                    }

                    rendererData.renderingMode=RenderingMode.ForwardPlus;
                    guids.Add(guid);
                    names.Add(rendererData.name);
                }
            }

            if(guids.Count==0){
                return;
            }

            SessionState.SetString(ForwardPlusRenderersKey,string.Join(";",guids));
            Debug.Log(LogPrefix+$"{target.name}のForwardのRenderer {guids.Count}本（{string.Join("、",names)}）を、"+
                "Sceneを開いている間だけForward+で描きます（資産のファイルは変えません）。");
        }

        /// <summary>メモリ上だけForward+にしたRendererをForwardへ戻します。</summary>
        private static void RestoreRenderingModes(){
            string recorded=SessionState.GetString(ForwardPlusRenderersKey,string.Empty);
            SessionState.EraseString(ForwardPlusRenderersKey);
            if(string.IsNullOrEmpty(recorded)){
                return;
            }

            foreach(string guid in recorded.Split(';')){
                var rendererData=AssetDatabase.LoadAssetAtPath<UniversalRendererData>(AssetDatabase.GUIDToAssetPath(guid));
                if(rendererData!=null&&rendererData.renderingMode==RenderingMode.ForwardPlus){
                    rendererData.renderingMode=RenderingMode.Forward;
                }
            }
        }

        /// <summary>メモリ上だけForward+にしているRendererの資産パスです。</summary>
        private static HashSet<string> OverriddenRendererPaths(){
            var paths=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            string recorded=SessionState.GetString(ForwardPlusRenderersKey,string.Empty);
            if(string.IsNullOrEmpty(recorded)){
                return paths;
            }

            foreach(string guid in recorded.Split(';')){
                string path=AssetDatabase.GUIDToAssetPath(guid);
                if(!string.IsNullOrEmpty(path)){
                    paths.Add(path);
                }
            }

            return paths;
        }

        /// <summary>差し替えをやめて元のURP資産へ戻します。他の処理が差し替え中なら何もしません。</summary>
        internal static void Restore(){
            if(!IsSwitched){
                return;
            }

            RenderPipelineAsset applied=LoadAsset(AppliedKey);
            RenderPipelineAsset current=QualitySettings.renderPipeline;
            if(current!=applied){
                Report($"他の処理が品質レベルのURP資産を{NameOf(current)}へ変えているので、元へ戻せません。元に戻ったら戻します。");
                return;
            }

            RenderPipelineAsset original=LoadAsset(OriginalKey);
            int originalAntiAliasing=SessionState.GetInt(OriginalAntiAliasingKey,-1);
            RestoreRenderingModes();
            ClearState();
            QualitySettings.renderPipeline=original;
            // 元の資産でURPが描き直す前に保存（Editorの終了時など）されても、切替中の値を残しません。
            if(originalAntiAliasing>=0){
                QualitySettings.antiAliasing=originalAntiAliasing;
            }
            Debug.Log(LogPrefix+$"品質レベル\"{CurrentQualityName()}\"のURP資産を{NameOf(applied)}から{NameOf(original)}へ戻しました。");
        }

        /// <summary>
        /// 保存の直前に呼ばれ、差し替え中はQualitySettings.assetと、メモリ上だけForward+にしたRendererの
        /// 資産を保存の対象から外します。外した資産は変更ありのまま残り、元へ戻した後の保存で書かれます。
        /// </summary>
        internal static string[] FilterSavePaths(string[] paths){
            if(paths==null||!IsSwitched){
                return paths;
            }

            HashSet<string> overridden=OverriddenRendererPaths();
            var kept=new List<string>(paths.Length);
            var removed=new List<string>();
            for(int i=0;i<paths.Length;i++){
                if(string.Equals(paths[i],QualitySettingsPath,StringComparison.OrdinalIgnoreCase)||
                    overridden.Contains(paths[i])){
                    removed.Add(Path.GetFileName(paths[i]));
                }else{
                    kept.Add(paths[i]);
                }
            }

            if(removed.Count==0){
                return paths;
            }

            Debug.Log(LogPrefix+"デモ用のURP資産へ差し替え中なので、"+string.Join("、",removed)+"を保存しませんでした。");
            return kept.ToArray();
        }

        /// <summary>Playerビルドの最初に元のURP資産へ戻します。ビルドが終わった後に決め直します。</summary>
        internal static void SuspendForBuild(){
            if(IsSwitched){
                Restore();
            }

            QueueEvaluate();
        }

        /// <summary>
        /// Editorの起動直後は、前回のSceneがsceneOpeningを通らずに復元され（EditorApplication.Internal_RestoreLastOpenedScenes）、
        /// サンプルの検査がAwakeで判定します。そのため復元の前に、Unityが残した前回のScene構成
        /// （Library/LastSceneManagerSetup.txt）から切り替えておきます。読めない構成は無視します。
        /// </summary>
        internal static void ApplyLastSceneSetup(string setupText){
            if(string.IsNullOrEmpty(setupText)){
                return;
            }

            OmniScenePipelineRequirements requirements=OmniScenePipelineRequirements.Load();
            if(requirements==null){
                return;
            }

            var required=new List<(RenderPipelineAsset asset,string scenePath)>();
            string path=null;
            foreach(string line in setupText.Split('\n')){
                string trimmed=line.Trim();
                if(trimmed.StartsWith("- path:",StringComparison.Ordinal)){
                    path=trimmed.Substring("- path:".Length).Trim().Trim('\'','"');
                }else if(trimmed.StartsWith("isLoaded:",StringComparison.Ordinal)&&path!=null){
                    RenderPipelineAsset asset=requirements.Resolve(path);
                    if(asset!=null&&trimmed.Substring("isLoaded:".Length).Trim()=="1"){
                        required.Add((asset,path));
                    }

                    path=null;
                }
            }

            if(required.Count>0){
                Apply(requirements,required);
            }
        }

        /// <summary>テスト用: 差し替えの記録と、Sceneを戻すまでの保留を消します（品質レベルの値は変えません。Forward+にしたRendererは戻します）。</summary>
        internal static void ClearStateForTests(){
            RestoreRenderingModes();
            ClearState();
            SessionState.EraseFloat(HoldUntilKey);
            s_LastProblem=string.Empty;
        }

        private static void OnSceneOpening(string path,OpenSceneMode mode){
            OmniScenePipelineRequirements requirements=OmniScenePipelineRequirements.Load();
            if(requirements==null){
                return;
            }

            // URP Package SamplesのCheckAssignedRenderPipelineAssetはAwakeで判定してCameraを止めるので、
            // Sceneを読み込む前に切り替えておきます。
            var required=new List<(RenderPipelineAsset asset,string scenePath)>();
            if(mode!=OpenSceneMode.Single){
                for(int i=0;i<SceneManager.sceneCount;i++){
                    Scene scene=SceneManager.GetSceneAt(i);
                    if(!scene.isLoaded){
                        continue;
                    }

                    RenderPipelineAsset asset=requirements.Resolve(scene.path);
                    if(asset!=null){
                        required.Add((asset,scene.path));
                    }
                }
            }

            if(mode!=OpenSceneMode.AdditiveWithoutLoading){
                string scenePath=ToProjectPath(path);
                RenderPipelineAsset incoming=requirements.Resolve(scenePath);
                if(incoming!=null){
                    required.Add((incoming,scenePath));
                }

                SessionState.EraseFloat(HoldUntilKey);
                RememberUserRequirement(required);
            }

            Apply(requirements,required);
        }

        /// <summary>
        /// テストの実行が終わった直後（テストランナーが元のSceneを戻す前）に、テスト前のSceneが
        /// 求めていたURP資産へ切り替えます。テストランナーはRestoreSceneManagerSetupで戻すので
        /// sceneOpeningを通らず、そのままではサンプルの検査がAwakeで判定してErrorを出します。
        /// </summary>
        internal static void PrepareSceneRestoreAfterTests(){
            SessionState.SetBool(TestRunKey,false);
            RenderPipelineAsset asset=LoadAsset(UserRequirementKey);
            OmniScenePipelineRequirements requirements=OmniScenePipelineRequirements.Load();
            if(asset==null||requirements==null){
                return;
            }

            Apply(requirements,new List<(RenderPipelineAsset,string)>{(asset,"テスト前のScene")});
            SessionState.SetFloat(HoldUntilKey,(float)EditorApplication.timeSinceStartup+RestoreHoldSeconds);
        }

        /// <summary>
        /// 利用者が開いているSceneの要求を覚えます。テストの実行中はテストが開くSceneで上書きしません。
        /// </summary>
        private static void RememberUserRequirement(IReadOnlyList<(RenderPipelineAsset asset,string scenePath)> required){
            if(SessionState.GetBool(TestRunKey,false)){
                return;
            }

            RenderPipelineAsset single=null;
            for(int i=0;i<required.Count;i++){
                if(single==null){
                    single=required[i].asset;
                }else if(single!=required[i].asset){
                    single=null;
                    break;
                }
            }

            if(single==null){
                SessionState.EraseString(UserRequirementKey);
            }else{
                SessionState.SetString(UserRequirementKey,GuidOf(single));
            }
        }

        private sealed class TestRunCallbacks:ICallbacks{
            public void RunStarted(ITestAdaptor testsToRun){
                SessionState.SetBool(TestRunKey,true);
            }

            public void RunFinished(ITestResultAdaptor result){
                PrepareSceneRestoreAfterTests();
            }

            public void TestStarted(ITestAdaptor test){
            }

            public void TestFinished(ITestResultAdaptor result){
            }
        }

        private static void OnSceneOpened(Scene scene,OpenSceneMode mode){
            Evaluate();
            WarnIfRendererMissing(scene);
        }

        private static void OnSceneClosed(Scene scene){
            QueueEvaluate();
        }

        private static void OnNewSceneCreated(Scene scene,NewSceneSetup setup,NewSceneMode mode){
            QueueEvaluate();
        }

        private static void OnSceneLoaded(Scene scene,LoadSceneMode mode){
            QueueEvaluate();
        }

        private static void OnSceneUnloaded(Scene scene){
            QueueEvaluate();
        }

        private static void OnPlayModeStateChanged(PlayModeStateChange change){
            QueueEvaluate();
        }

        private static void OnQuitting(){
            Restore();
        }

        private static void QueueEvaluate(){
            if(s_EvaluateQueued){
                return;
            }

            s_EvaluateQueued=true;
            EditorApplication.delayCall+=()=>{
                s_EvaluateQueued=false;
                if(BuildPipeline.isBuildingPlayer){
                    QueueEvaluate();
                    return;
                }

                Evaluate();
            };
        }

        /// <summary>
        /// 登録していないSceneのCameraが、今のURP資産に無いRenderer番号を使っていたら知らせます。
        /// 外部のデモを取り込んだのに登録表へ足していないときに気づくためです。
        /// </summary>
        private static void WarnIfRendererMissing(Scene scene){
            if(!scene.isLoaded||string.IsNullOrEmpty(scene.path)||s_WarnedScenes.Contains(scene.path)){
                return;
            }

            OmniScenePipelineRequirements requirements=OmniScenePipelineRequirements.Load();
            if(requirements!=null&&requirements.Resolve(scene.path)!=null){
                return;
            }

            var asset=QualitySettings.renderPipeline as UniversalRenderPipelineAsset;
            if(asset==null){
                asset=GraphicsSettings.defaultRenderPipeline as UniversalRenderPipelineAsset;
            }

            if(asset==null){
                return;
            }

            int rendererCount=asset.rendererDataList.Length;
            var missing=new StringBuilder();
            foreach(GameObject root in scene.GetRootGameObjects()){
                foreach(UniversalAdditionalCameraData data in root.GetComponentsInChildren<UniversalAdditionalCameraData>(true)){
                    using(var serialized=new SerializedObject(data)){
                        SerializedProperty index=serialized.FindProperty("m_RendererIndex");
                        if(index!=null&&index.intValue>=rendererCount){
                            if(missing.Length>0){
                                missing.Append("、");
                            }

                            missing.Append(data.name).Append('(').Append(index.intValue).Append(')');
                        }
                    }
                }
            }

            if(missing.Length==0){
                return;
            }

            s_WarnedScenes.Add(scene.path);
            Debug.LogWarning(LogPrefix+$"{scene.path}のCamera {missing}は、今のURP資産{asset.name}（Renderer {rendererCount}本）に無い"+
                $"Rendererを指しています。外部のデモなら、前提のURP資産を登録表{OmniScenePipelineRequirements.AssetPath}へ足してください。");
        }

        private static bool HasLoadedScene(){
            for(int i=0;i<SceneManager.sceneCount;i++){
                Scene scene=SceneManager.GetSceneAt(i);
                if(scene.isLoaded&&!string.IsNullOrEmpty(scene.path)){
                    return true;
                }
            }

            return false;
        }

        private static string ReadLastSceneSetup(){
            string path=Path.Combine(Path.GetFullPath(Path.Combine(Application.dataPath,"..")),"Library","LastSceneManagerSetup.txt");
            try{
                if(File.Exists(path)){
                    return File.ReadAllText(path);
                }
            }catch(IOException){
            }catch(UnauthorizedAccessException){
            }

            return null;
        }

        private static void WarnLeftover(OmniScenePipelineRequirements requirements,RenderPipelineAsset current){
            if(!requirements.Contains(current)||SessionState.GetBool(LeftoverWarnedKey,false)){
                return;
            }

            SessionState.SetBool(LeftoverWarnedKey,true);
            Debug.LogWarning(LogPrefix+$"品質レベル\"{CurrentQualityName()}\"のURP資産が、デモ用の{current.name}のままです"+
                "（この仕組みが切り替えたものではありません。ProjectSettingsに保存された可能性があります）。"+
                "OmniのSceneはPC_Highを前提にしているので、Project Settingsの品質で戻してください。");
        }

        private static void Report(string message,bool error=false){
            if(string.Equals(message,s_LastProblem,StringComparison.Ordinal)){
                return;
            }

            s_LastProblem=message;
            if(error){
                Debug.LogError(LogPrefix+message);
            }else{
                Debug.LogWarning(LogPrefix+message);
            }
        }

        private static void ClearState(){
            SessionState.EraseString(OriginalKey);
            SessionState.EraseString(AppliedKey);
            SessionState.EraseInt(OriginalAntiAliasingKey);
        }

        private static string GuidOf(RenderPipelineAsset asset){
            if(asset==null){
                return NoneGuid;
            }

            string guid=AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(asset));
            if(string.IsNullOrEmpty(guid)){
                return NoneGuid;
            }else{
                return guid;
            }
        }

        private static RenderPipelineAsset LoadAsset(string key){
            string guid=SessionState.GetString(key,string.Empty);
            if(string.IsNullOrEmpty(guid)||guid==NoneGuid){
                return null;
            }

            return AssetDatabase.LoadAssetAtPath<RenderPipelineAsset>(AssetDatabase.GUIDToAssetPath(guid));
        }

        private static string NameOf(RenderPipelineAsset asset){
            if(asset==null){
                return "None";
            }else{
                return asset.name;
            }
        }

        private static string CurrentQualityName(){
            int level=QualitySettings.GetQualityLevel();
            string[] names=QualitySettings.names;
            if(level>=0&&level<names.Length){
                return names[level];
            }else{
                return level.ToString();
            }
        }

        private static string ToProjectPath(string path){
            string normalized=(path??string.Empty).Replace('\\','/');
            string root=Path.GetFullPath(Path.Combine(Application.dataPath,"..")).Replace('\\','/');
            if(!root.EndsWith("/",StringComparison.Ordinal)){
                root+="/";
            }

            if(normalized.StartsWith(root,StringComparison.OrdinalIgnoreCase)){
                return normalized.Substring(root.Length);
            }else{
                return normalized;
            }
        }
    }

    /// <summary>差し替え中のQualitySettings.assetを保存させません。</summary>
    internal sealed class OmniScenePipelineSaveGuard:AssetModificationProcessor{
        private static string[] OnWillSaveAssets(string[] paths){
            return OmniScenePipelineSwitcher.FilterSavePaths(paths);
        }
    }

    /// <summary>Playerビルドの変種の判断にデモ用のURP資産を入れないよう、ビルドの最初に元へ戻します。</summary>
    internal sealed class OmniScenePipelineBuildGuard:IPreprocessBuildWithReport{
        public int callbackOrder=>int.MinValue;

        public void OnPreprocessBuild(BuildReport report){
            OmniScenePipelineSwitcher.SuspendForBuild();
        }
    }
}
