using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using Omni.Core;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace Omni.Galaxy.Editor{
    /// <summary>
    /// GalaxyデモをPlayモードで実際に動かし、指定時刻のGame Viewを撮影します。
    /// <para>
    /// 編集モードの手動描画では、カリング用Boundsの同期が1フレーム遅れるなど
    /// 本番の描画ループと挙動が一致しません。動画として出すのはPlayモードの絵なので、
    /// 検証もPlayモードで行います。
    /// </para>
    /// <para>
    /// このプロジェクトはPlayモード突入時にDomain Reloadが走ります
    /// （EditorSettingsの m_EnterPlayModeOptions が 0 ＝どちらの無効化も選んでいない）。
    /// staticなフィールドもイベント購読もそこで破棄されるため、進行状態は
    /// Domain Reloadを跨いで残る <see cref="SessionState"/> に置いています。
    /// 完了は結果ファイルの出現で判断します（呼び出し側のコールバックも
    /// 同じ理由で生き残れないためです）。
    /// </para>
    /// </summary>
    public static class GalaxyPlayModeCapture{
        internal const string OutputFolder="Temp/GalaxyVerification";
        internal const string ResultPath=OutputFolder+"/result.txt";

        private const string KeyActive="Omni.Galaxy.Capture.Active";
        private const string KeyPreset="Omni.Galaxy.Capture.Preset";
        private const string KeyTimes="Omni.Galaxy.Capture.Times";
        private const string KeyIndex="Omni.Galaxy.Capture.Index";
        private const string KeySettle="Omni.Galaxy.Capture.Settle";
        private const string KeyLog="Omni.Galaxy.Capture.Log";
        private const string KeyEntered="Omni.Galaxy.Capture.Entered";
        private const string KeyWait="Omni.Galaxy.Capture.Wait";
        private const string KeyConfigured="Omni.Galaxy.Capture.Configured";
        private const string KeyRestorePending="Omni.Galaxy.Capture.RestorePending";
        private const string KeyPendingStatus="Omni.Galaxy.Capture.PendingStatus";
        private const string KeySceneSetup="Omni.Galaxy.Capture.SceneSetup";
        private const string KeySelection="Omni.Galaxy.Capture.Selection";
        private const string KeySceneAssetHash="Omni.Galaxy.Capture.SceneAssetHash";

        [Serializable]
        private sealed class SceneSetupSnapshot{
            public SceneSetupEntry[] scenes=Array.Empty<SceneSetupEntry>();
        }

        [Serializable]
        private struct SceneSetupEntry{
            public string path;
            public bool isLoaded;
            public bool isActive;
        }

        /// <summary>シークしてから撮るまでに回す描画フレーム数。</summary>
        private const int SettleFrames=4;

        /// <summary>Playモードへ入るのを待つ最大Tick数。</summary>
        private const int EnterPlayModeGraceTicks=600;

        [InitializeOnLoadMethod]
        private static void Initialize(){
            EditorApplication.update+=Tick;
        }

        /// <summary>
        /// 撮影を開始します。呼び出しはすぐ返り、実際の撮影はPlayモードで進みます。
        /// 完了は<see cref="ResultPath"/>の出現で判断してください。
        /// </summary>
        /// <param name="arguments">"プリセット[:時刻,時刻,...]" 形式。</param>
        /// <returns>開始したことを示すメッセージ。</returns>
        public static string Begin(string arguments){
            if(EditorApplication.isPlayingOrWillChangePlaymode){
                throw new InvalidOperationException("すでにPlayモードです。exit-playmodeで抜けてから実行してください。");
            }

            ParseArguments(arguments,out string preset,out List<double> times);
            string showPath=ResolveShowPath(preset);
            var show=AssetDatabase.LoadAssetAtPath<GalaxyShowDefinition>(showPath);
            if(show==null){
                throw new InvalidOperationException($"ショー定義が見つかりません: {showPath}");
            }

            if(times.Count==0){
                times=GalaxyCaptureSamplePlan.BuildDefaultTimes(show);
            }

            PrepareAuthoringSceneForCapture();

            Directory.CreateDirectory(OutputFolder);
            if(File.Exists(ResultPath)){
                File.Delete(ResultPath);
            }

            var builder=new StringBuilder();
            for(int i=0;i<times.Count;i++){
                if(i>0){
                    builder.Append(',');
                }

                builder.Append(times[i].ToString(CultureInfo.InvariantCulture));
            }

            SessionState.SetString(KeyPreset,preset);
            SessionState.SetString(KeyTimes,builder.ToString());
            SessionState.SetString(KeyLog,string.Empty);
            SessionState.SetInt(KeyIndex,0);
            SessionState.SetInt(KeySettle,0);
            SessionState.SetBool(KeyEntered,false);
            SessionState.SetInt(KeyWait,0);
            SessionState.SetBool(KeyConfigured,false);
            SessionState.SetBool(KeyRestorePending,false);
            SessionState.SetString(KeyPendingStatus,string.Empty);
            SessionState.SetBool(KeyActive,true);

            EditorApplication.EnterPlaymode();
            return $"Galaxy play mode capture started: preset={preset}, times={times.Count}";
        }

        /// <summary>Playモード中に1フレームずつ進めながら撮影します。</summary>
        private static void Tick(){
            if(SessionState.GetBool(KeyRestorePending,false)){
                if(!EditorApplication.isPlayingOrWillChangePlaymode){
                    RestoreEditorStateAndComplete();
                }

                return;
            }

            if(!SessionState.GetBool(KeyActive,false)){
                return;
            }

            if(!EditorApplication.isPlaying){
                // Playモードへ入るまでには数フレームかかります。入る前の状態を
                // 「抜けた」と誤判定しないよう、一度でも入るまでは待ちます。
                if(!SessionState.GetBool(KeyEntered,false)){
                    int waited=SessionState.GetInt(KeyWait,0)+1;
                    SessionState.SetInt(KeyWait,waited);
                    if(waited>EnterPlayModeGraceTicks){
                        Finish("Playモードへ入れませんでした。");
                    }

                    return;
                }

                Finish("Playモードを抜けたため中断しました。");
                return;
            }

            SessionState.SetBool(KeyEntered,true);

            double[] times=ParseTimes(SessionState.GetString(KeyTimes,string.Empty));
            int index=SessionState.GetInt(KeyIndex,0);
            if(index>=times.Length){
                Finish("完了");
                return;
            }

            var director=UnityEngine.Object.FindAnyObjectByType<GalaxyDirector>();
            if(director==null){
                Finish("GalaxyDirectorが見つかりません。");
                return;
            }

            if(!SessionState.GetBool(KeyConfigured,false)){
                string capturePreset=SessionState.GetString(KeyPreset,"standard");
                string showPath=ResolveShowPath(capturePreset);
                var show=AssetDatabase.LoadAssetAtPath<GalaxyShowDefinition>(showPath);
                if(show==null){
                    Finish($"ショー定義が見つかりません: {showPath}");
                    return;
                }

                if(!ApplyShowForCaptureIfPlaying(
                    EditorApplication.isPlaying,
                    ()=>director.SetShow(show))){
                    Finish("Playモード外ではGalaxy Showを適用できません。");
                    return;
                }

                SessionState.SetBool(KeyConfigured,true);
            }

            int settle=SessionState.GetInt(KeySettle,0);
            if(settle==0){
                director.SeekAndEvaluateForCapture(times[index]);
            }

            settle++;
            SessionState.SetInt(KeySettle,settle);
            if(settle<SettleFrames){
                return;
            }

            // Play中は通常のGalaxyDirector.Updateがsettle待ちの間も時刻を進めます。
            // Shot終了直前のサンプルが次Shotへ跨がないよう、GPU/Caption証拠を取る
            // このTickで指定時刻をもう一度評価し、カメラ・対象島・Captionを揃えます。
            director.SeekAndEvaluateForCapture(times[index]);

            string preset=SessionState.GetString(KeyPreset,"standard");
            string timeText=times[index].ToString("000000.000000",CultureInfo.InvariantCulture);
            string path=$"{OutputFolder}/play_{preset}_{index:000}_{timeText}s.png";
            Camera camera=Camera.main;
            if(camera==null||director.Show==null||
                !director.Show.TryResolveShot(times[index],out int shotIndex,out _,out _)){
                Finish($"sample={index}のCameraまたはShotを解決できません。");
                return;
            }

            // EditorApplication.updateのsettle回数は、Game Cameraの描画完了回数ではありません。
            // 論理Cameraだけが新時刻へ進み、Radial snapshot / BRG residentが前サンプルの
            // ままPickerへ渡ることを防ぐため、Edit撮影と同じ正式なURP経路を同期します。
            SynchronizeCameraForEvidence(camera);

            GalaxyShot shot=director.Show.Shots[shotIndex];
            GalaxyBodyRegistry registry=UnityEngine.Object.FindAnyObjectByType<GalaxyBodyRegistry>();
            GalaxyCaptionController captionController=
                UnityEngine.Object.FindAnyObjectByType<GalaxyCaptionController>();
            if(registry==null||
                !registry.TryGetBodyRenderer(
                    shot.TargetIsland,shot.TargetBody,out MeshRenderer targetRenderer)){
                Finish($"sample={index}の対象Rendererを解決できません。");
                return;
            }
            string targetMaskPath=
                $"{OutputFolder}/play_{preset}_{index:000}_{timeText}s_target-id-mask.png";
            if(!GalaxyCaptureGpuEvidence.TryCaptureTargetMask(
                camera,targetRenderer.gameObject,targetMaskPath,
                out int targetPixelCount,out string maskFailure)){
                Finish($"sample={index} target GPU evidence failed: {maskFailure}");
                return;
            }
            if(!GalaxyCaptureGpuEvidence.TryDescribeCaption(
                captionController,in shot,out string captionEvidence,out string captionFailure)){
                Finish($"sample={index} Caption evidence failed: {captionFailure}");
                return;
            }

            ScreenCapture.CaptureScreenshot(path);

            string log=SessionState.GetString(KeyLog,string.Empty);
            SessionState.SetString(
                KeyLog,
                log+path+"  sample="+index+" targetPixels="+targetPixelCount+
                " targetMask="+targetMaskPath+
                " captionMain="+EscapeEvidence(shot.CaptionMain)+
                " captionSub="+EscapeEvidence(shot.CaptionSub)+" "+
                captionEvidence+" "+DescribeState(director)+"\n");
            SessionState.SetInt(KeyIndex,index+1);
            SessionState.SetInt(KeySettle,0);
        }

        private static void SynchronizeCameraForEvidence(Camera camera){
            int width=Math.Max(1,camera.pixelWidth);
            int height=Math.Max(1,camera.pixelHeight);
            RenderTexture syncTarget=RenderTexture.GetTemporary(
                width,height,24,RenderTextureFormat.ARGB32);
            RenderTexture previousTarget=camera.targetTexture;
            try{
                camera.targetTexture=syncTarget;
                // 1回目でCamera基準のRadial/BRG状態を更新し、2回目でその状態を描画します。
                GalaxyStillCapture.RenderThroughPipeline(camera,syncTarget);
                GalaxyStillCapture.RenderThroughPipeline(camera,syncTarget);
            }finally{
                camera.targetTexture=previousTarget;
                RenderTexture.ReleaseTemporary(syncTarget);
            }
        }

        /// <summary>
        /// 撮影した瞬間の状態を1行にまとめます。カメラ・天体の正本はLogical位置として
        /// 記録し、Unityのfinite proxy座標を比較根拠にしません。
        /// </summary>
        /// <param name="director">進行役。対象天体の解決に使います。</param>
        private static string DescribeState(GalaxyDirector director){
            var builder=new StringBuilder();

            Camera camera=Camera.main;
            Omni.Logical.Transform cameraPose=camera==null?null:camera.GetComponent<Omni.Logical.Transform>();
            if(cameraPose!=null&&cameraPose.TryGetWorldTrs(out Omni.Logical.Position3 cameraPosition,out Omni.Logical.Quaternion _,out Omni.Logical.Vector3 _)){
                builder.Append($"camLogical={cameraPosition}");
            }else{
                builder.Append("camLogical=解決できません");
            }

            if(camera!=null&&Omni.Logical.OmniCullingDebug.TryGetLastFrameWarpMode(camera,out Omni.Logical.OmniWarpMode warpMode)){
                builder.Append($" warp(identity={warpMode.Identity} enabled={warpMode.WarpEnabled} driver={warpMode.HasDriver})");
            }else{
                builder.Append(" warp=未記録");
            }

            if(camera!=null&&Omni.Logical.OmniCullingDebug.TryGetLastFrameCullingRange(camera,out Omni.Logical.OmniCullingRange range)){
                builder.Append($" cull(near={range.CullNear:0.##e+00} far={range.CullFar:0.##e+00} unmapFailed={range.UnmapFailed})");
            }

            RadialCamera radial=camera==null?null:camera.GetComponent<RadialCamera>();
            if(radial!=null){
                builder.Append($" radial(nearClip={radial.EffectiveNearClip} R={radial.linearRadius:0.#} log2M={radial.EffectiveLog2ViewScale:0.##})");
            }

            var registry=UnityEngine.Object.FindAnyObjectByType<GalaxyBodyRegistry>();
            if(registry!=null&&director.Show!=null&&director.Show.TryResolveShot(director.CurrentTime,out int shotIndex,out _,out _)){
                GalaxyShot shot=director.Show.Shots[shotIndex];
                if(registry.TryGetBodyWorldPosition(shot.TargetIsland,shot.TargetBody,out Omni.Logical.Position3 bodyPosition,out GalaxyBodyInfo _)&&
                    registry.TryGetBodyRenderer(shot.TargetIsland,shot.TargetBody,out MeshRenderer renderer)){
                    builder.Append($" target={shot.TargetBody} visible={renderer.isVisible} logicalPos={bodyPosition}");
                }
            }

            return builder.ToString();
        }

        private static string EscapeEvidence(string value){
            return (value??string.Empty)
                .Replace("\\","\\\\")
                .Replace("\r","\\r")
                .Replace("\n","\\n")
                .Replace(" ","\\s");
        }

        /// <summary>
        /// 撮影を終了してPlayモードを抜けます。結果は元のEditor Scene構成を
        /// 復元してGalaxy SceneのHashを確認した後にだけ確定します。
        /// </summary>
        private static void Finish(string status){
            SessionState.SetBool(KeyActive,false);
            SessionState.SetString(KeyPendingStatus,status);
            SessionState.SetBool(KeyRestorePending,true);

            if(EditorApplication.isPlaying){
                EditorApplication.ExitPlaymode();
                return;
            }

            if(!EditorApplication.isPlayingOrWillChangePlaymode){
                RestoreEditorStateAndComplete();
            }
        }

        /// <summary>
        /// 元のScene構成・選択・Galaxy Scene Hashを保存し、必要な場合だけGalaxyを開きます。
        /// ShowはEdit Modeへ適用せず、元Sceneをdirtyにも保存対象にもしません。
        /// </summary>
        private static void PrepareAuthoringSceneForCapture(){
            for(int sceneIndex=0;sceneIndex<UnityEngine.SceneManagement.SceneManager.sceneCount;sceneIndex++){
                var loadedScene=UnityEngine.SceneManagement.SceneManager.GetSceneAt(sceneIndex);
                if(loadedScene.isLoaded&&loadedScene.isDirty){
                    throw new InvalidOperationException(
                        $"未保存SceneがあるためGalaxy Play検証を開始できません: {loadedScene.path}");
                }
            }

            SceneSetup[] setup=EditorSceneManager.GetSceneManagerSetup();
            SessionState.SetString(KeySceneSetup,SerializeSceneSetup(setup));
            UnityEngine.Object selection=Selection.activeObject;
            string selectionId=selection==null
                ?string.Empty
                :GlobalObjectId.GetGlobalObjectIdSlow(selection).ToString();
            SessionState.SetString(KeySelection,selectionId);
            SessionState.SetString(
                KeySceneAssetHash,
                AssetDatabase.GetAssetDependencyHash(GalaxySceneBuilder.ScenePath).ToString());

            if(!EditorSceneManager.GetActiveScene().path.Equals(GalaxySceneBuilder.ScenePath,StringComparison.Ordinal)){
                EditorSceneManager.OpenScene(GalaxySceneBuilder.ScenePath,OpenSceneMode.Single);
            }
        }

        /// <summary>
        /// Play中だけShow適用Actionを実行します。Edit ModeのAuthoring Sceneへ
        /// 同じ処理が流入することを禁止する単一のガードです。
        /// </summary>
        /// <param name="isPlaying">実際にPlay Mode中ならtrueです。</param>
        /// <param name="applyShow">Play Scene内のGalaxyDirectorへShowを適用する処理です。</param>
        /// <returns>処理を1回実行した場合だけtrueです。</returns>
        internal static bool ApplyShowForCaptureIfPlaying(bool isPlaying,Action applyShow){
            if(!isPlaying){
                return false;
            }

            if(applyShow==null){
                throw new ArgumentNullException(nameof(applyShow));
            }

            applyShow();
            return true;
        }

        /// <summary>Domain Reloadを跨いでScene構成を保持できるJSONへ変換します。</summary>
        internal static string SerializeSceneSetup(SceneSetup[] setup){
            if(setup==null){
                throw new ArgumentNullException(nameof(setup));
            }

            var entries=new SceneSetupEntry[setup.Length];
            for(int index=0;index<setup.Length;index++){
                entries[index]=new SceneSetupEntry{
                    path=setup[index].path,
                    isLoaded=setup[index].isLoaded,
                    isActive=setup[index].isActive,
                };
            }

            return JsonUtility.ToJson(new SceneSetupSnapshot{scenes=entries});
        }

        /// <summary>SessionStateのJSONからUnityのScene構成を復元します。</summary>
        internal static SceneSetup[] DeserializeSceneSetup(string json){
            if(string.IsNullOrWhiteSpace(json)){
                return Array.Empty<SceneSetup>();
            }

            SceneSetupSnapshot snapshot=JsonUtility.FromJson<SceneSetupSnapshot>(json);
            SceneSetupEntry[] entries=snapshot?.scenes??Array.Empty<SceneSetupEntry>();
            var setup=new SceneSetup[entries.Length];
            for(int index=0;index<entries.Length;index++){
                setup[index]=new SceneSetup{
                    path=entries[index].path,
                    isLoaded=entries[index].isLoaded,
                    isActive=entries[index].isActive,
                };
            }

            return setup;
        }

        /// <summary>
        /// Play終了後に元Scene構成と選択を復元し、Galaxy Sceneの資産Hashが
        /// 不変だった場合だけ成功結果を書きます。
        /// </summary>
        private static void RestoreEditorStateAndComplete(){
            string status=SessionState.GetString(KeyPendingStatus,"中断");
            string log=SessionState.GetString(KeyLog,string.Empty);
            string preset=SessionState.GetString(KeyPreset,"standard");
            var failures=new List<string>();
            try{
                SceneSetup[] setup=DeserializeSceneSetup(
                    SessionState.GetString(KeySceneSetup,string.Empty));
                if(setup.Length>0){
                    EditorSceneManager.RestoreSceneManagerSetup(setup);
                }

                string selectionId=SessionState.GetString(KeySelection,string.Empty);
                if(string.IsNullOrEmpty(selectionId)){
                    Selection.activeObject=null;
                }else if(GlobalObjectId.TryParse(selectionId,out GlobalObjectId globalId)){
                    Selection.activeObject=GlobalObjectId.GlobalObjectIdentifierToObjectSlow(globalId);
                }else{
                    failures.Add($"選択IDを復元できません: {selectionId}");
                }

                string expectedHash=SessionState.GetString(KeySceneAssetHash,string.Empty);
                string actualHash=
                    AssetDatabase.GetAssetDependencyHash(GalaxySceneBuilder.ScenePath).ToString();
                if(!string.Equals(expectedHash,actualHash,StringComparison.Ordinal)){
                    failures.Add(
                        $"Galaxy Scene資産Hashが変化しました: {expectedHash} -> {actualHash}");
                }
            }catch(Exception exception){
                failures.Add($"Editor状態の復元に失敗しました: {exception}");
            }finally{
                SessionState.SetBool(KeyActive,false);
                SessionState.SetBool(KeyRestorePending,false);
                SessionState.SetBool(KeyConfigured,false);
                SessionState.SetBool(KeyEntered,false);
                SessionState.SetString(KeyLog,string.Empty);
                SessionState.SetString(KeyPendingStatus,string.Empty);
                SessionState.SetString(KeySceneSetup,string.Empty);
                SessionState.SetString(KeySelection,string.Empty);
                SessionState.SetString(KeySceneAssetHash,string.Empty);
                SessionState.SetInt(KeyIndex,0);
                SessionState.SetInt(KeySettle,0);
                SessionState.SetInt(KeyWait,0);
            }

            if(failures.Count>0){
                status+=" / 復元失敗: "+string.Join(" | ",failures);
            }

            Directory.CreateDirectory(OutputFolder);
            File.WriteAllText(
                ResultPath,
                $"preset={preset} status={status}\n{log}",
                new UTF8Encoding(false));
            SceneView.RepaintAll();
        }

        /// <summary>"standard:0,8,20" のような引数を分解します。</summary>
        private static void ParseArguments(string arguments,out string preset,out List<double> times){
            preset="standard";
            times=new List<double>();
            if(string.IsNullOrEmpty(arguments)){
                return;
            }

            string[] parts=arguments.Split(':');
            if(parts.Length>0&&!string.IsNullOrWhiteSpace(parts[0])){
                preset=parts[0].Trim().ToLowerInvariant();
            }

            if(parts.Length>1){
                double[] parsed=ParseTimes(parts[1]);
                times.AddRange(parsed);
            }
        }

        /// <summary>カンマ区切りの時刻列を解釈します。</summary>
        private static double[] ParseTimes(string text){
            if(string.IsNullOrEmpty(text)){
                return Array.Empty<double>();
            }

            string[] values=text.Split(',');
            var result=new List<double>(values.Length);
            for(int i=0;i<values.Length;i++){
                if(double.TryParse(values[i].Trim(),NumberStyles.Float,CultureInfo.InvariantCulture,out double value)){
                    result.Add(value);
                }
            }

            return result.ToArray();
        }

        /// <summary>プリセット名からショー定義のパスを引きます。</summary>
        private static string ResolveShowPath(string preset){
            if(string.Equals(preset,"short",StringComparison.Ordinal)){
                return GalaxyShowAssetBuilder.ShortPath;
            }

            if(string.Equals(preset,"long",StringComparison.Ordinal)){
                return GalaxyShowAssetBuilder.LongPath;
            }

            return GalaxyShowAssetBuilder.StandardPath;
        }

        /// <summary>時刻の指定が無いとき、全ショットの中央付近を代表時刻にします。</summary>
    }
}
