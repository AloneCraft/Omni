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
                times=BuildDefaultTimes(show);
            }

            PrepareScene(show);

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
            SessionState.SetBool(KeyActive,true);

            EditorApplication.EnterPlaymode();
            return $"Galaxy play mode capture started: preset={preset}, times={times.Count}";
        }

        /// <summary>Playモード中に1フレームずつ進めながら撮影します。</summary>
        private static void Tick(){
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

            int settle=SessionState.GetInt(KeySettle,0);
            if(settle==0){
                director.SeekAndEvaluate(times[index]);
            }

            settle++;
            SessionState.SetInt(KeySettle,settle);
            if(settle<SettleFrames){
                return;
            }

            string preset=SessionState.GetString(KeyPreset,"standard");
            string path=$"{OutputFolder}/play_{preset}_{times[index]:00.0}s.png";
            ScreenCapture.CaptureScreenshot(path);

            string log=SessionState.GetString(KeyLog,string.Empty);
            SessionState.SetString(KeyLog,log+path+"  "+DescribeState(director)+"\n");
            SessionState.SetInt(KeyIndex,index+1);
            SessionState.SetInt(KeySettle,0);
        }

        /// <summary>
        /// 撮影した瞬間の状態を1行にまとめます。カメラ・天体の正本はLogical位置として
        /// 記録し、Unityのfinite proxy座標を比較根拠にしません。
        /// </summary>
        /// <param name="director">進行役。対象天体の解決に使います。</param>
        private static string DescribeState(GalaxyDirector director){
            var builder=new StringBuilder();

            Camera camera=Camera.main;
            LogicalTransform cameraLogical=camera==null?null:camera.GetComponent<LogicalTransform>();
            if(cameraLogical!=null&&cameraLogical.TryGetWorldLogicalTrs(out LogicalPosition3 cameraPosition,out LogicalQuaternion _,out LogicalVector3 _)){
                builder.Append($"camLogical={cameraPosition}");
            }else{
                builder.Append("camLogical=解決できません");
            }

            if(camera!=null&&OmniCullingDebug.TryGetLastFrameWarpMode(camera,out OmniWarpMode warpMode)){
                builder.Append($" warp(identity={warpMode.Identity} enabled={warpMode.WarpEnabled} driver={warpMode.HasDriver})");
            }else{
                builder.Append(" warp=未記録");
            }

            if(camera!=null&&OmniCullingDebug.TryGetLastFrameCullingRange(camera,out OmniCullingRange range)){
                builder.Append($" cull(near={range.CullNear:0.##e+00} far={range.CullFar:0.##e+00} unmapFailed={range.UnmapFailed})");
            }

            RadialCamera radial=camera==null?null:camera.GetComponent<RadialCamera>();
            if(radial!=null){
                builder.Append($" radial(nearClip={radial.EffectiveNearClip} R={radial.linearRadius:0.#} log2M={radial.EffectiveLog2ViewScale:0.##})");
            }

            var registry=UnityEngine.Object.FindAnyObjectByType<GalaxyBodyRegistry>();
            if(registry!=null&&director.Show!=null&&director.Show.TryResolveShot(director.CurrentTime,out int shotIndex,out _,out _)){
                GalaxyShot shot=director.Show.Shots[shotIndex];
                if(registry.TryGetBodyWorldPosition(shot.TargetIsland,shot.TargetBody,out LogicalPosition3 bodyPosition,out GalaxyBodyInfo _)&&
                    registry.TryGetBodyRenderer(shot.TargetIsland,shot.TargetBody,out MeshRenderer renderer)){
                    builder.Append($" target={shot.TargetBody} visible={renderer.isVisible} logicalPos={bodyPosition}");
                }
            }

            return builder.ToString();
        }

        /// <summary>撮影を終了し、結果ファイルを書いてPlayモードを抜けます。</summary>
        private static void Finish(string status){
            string log=SessionState.GetString(KeyLog,string.Empty);
            string preset=SessionState.GetString(KeyPreset,"standard");

            SessionState.SetBool(KeyActive,false);
            SessionState.SetString(KeyLog,string.Empty);
            SessionState.SetInt(KeyIndex,0);
            SessionState.SetInt(KeySettle,0);

            Directory.CreateDirectory(OutputFolder);
            File.WriteAllText(ResultPath,$"preset={preset} status={status}\n{log}",new UTF8Encoding(false));

            if(EditorApplication.isPlaying){
                EditorApplication.ExitPlaymode();
            }
        }

        /// <summary>Galaxyシーンを開き、対象プリセットをDirectorへ設定して保存します。</summary>
        private static void PrepareScene(GalaxyShowDefinition show){
            if(!EditorSceneManager.GetActiveScene().path.Equals(GalaxySceneBuilder.ScenePath,StringComparison.Ordinal)){
                EditorSceneManager.OpenScene(GalaxySceneBuilder.ScenePath,OpenSceneMode.Single);
            }

            var director=UnityEngine.Object.FindAnyObjectByType<GalaxyDirector>();
            if(director==null){
                throw new InvalidOperationException("シーンにGalaxyDirectorが見つかりません。");
            }

            director.SetShow(show);
            EditorSceneManager.MarkSceneDirty(EditorSceneManager.GetActiveScene());
            EditorSceneManager.SaveScene(EditorSceneManager.GetActiveScene());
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
        private static List<double> BuildDefaultTimes(GalaxyShowDefinition show){
            var times=new List<double>();
            double cursor=0.0;
            GalaxyShot[] shots=show.Shots;
            for(int i=0;i<shots.Length;i++){
                times.Add(cursor+shots[i].DurationSeconds*0.5);
                cursor+=shots[i].DurationSeconds;
            }

            return times;
        }
    }
}
