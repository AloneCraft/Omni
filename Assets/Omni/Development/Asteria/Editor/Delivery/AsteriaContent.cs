using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Omni.ContentDelivery;
using Omni.ContentDelivery.Editor;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace Omni.Asteria.Editor{
    /// <summary>
    /// Asteria のコンテンツ配信（Addressables）の計画とビルド（Docs/Plans/AsteriaContentDelivery.md）。
    /// 第 1 段の対象: 声（AudioClip）。Scene とキット（Asteria/Kit。別の作り込みが済んでから）は Player に残す。
    /// ビルド引数 <c>-asteriaContent</c> があるとき、Player のビルドの直前に Addressables のコンテンツをビルドし、
    /// Scene に埋めた声を（ビルド中の Scene のコピーから）外し、Player の既定を「配信あり」にする。引数が無ければ従来どおり何も変わらない。
    /// </summary>
    public static class AsteriaContent{
        public const string Argument="-asteriaContent";
        public const string Demo="Asteria";
        private const string LogPrefix="[Asteria][Content] ";
        public const string VoiceFolder="Assets/Omni/Development/Asteria/Audio/Voice";
        public static bool StripEmbeddedVoice{get;private set;}

        public static bool Requested(string[] arguments)=>Array.IndexOf(arguments,Argument)>=0;

        /// <summary>声のバンドルの計画。決定的に 1 バンドルあたり予算以下へ分ける。</summary>
        public static List<ContentGroupPlan> Plan(long budgetBytes=ContentDeliveryPlan.DefaultBundleBudgetBytes){
            var assets=AssetDatabase.FindAssets("t:AudioClip",new[]{VoiceFolder})
                .Select(AssetDatabase.GUIDToAssetPath)
                .Select(path=>new ContentAssetSize(path,new FileInfo(path).Length));
            var oversized=new List<ContentAssetSize>();
            List<List<ContentAssetSize>> parts=ContentDeliveryPlan.Split(assets,budgetBytes,oversized);
            if(oversized.Count>0){throw new InvalidOperationException("1 バンドルの予算を超える声があります: "+string.Join(", ",oversized.Select(o=>o.Path)));}
            return ContentDeliveryPlan.ToGroups(Demo+".Voice",false,Omni.Asteria.AsteriaContentLoader.VoiceLabel,parts);
        }

        /// <summary>設定と計画を適用してコンテンツをビルドし、公開条件（合計 1 GB 未満・最大 100 MB 未満）を検査する。出力フォルダを返す。</summary>
        public static List<string> BuildBundles(){
            var settings=ContentDeliveryBuilder.EnsureSettings(Demo,"asteria");
            ContentDeliveryBuilder.Apply(settings,Plan(),Demo+".","Shared.");
            List<string> folders=ContentDeliveryBuilder.Build(settings,Demo);
            Debug.Log(LogPrefix+"バンドル: "+ContentDeliveryBuilder.VerifyPublishable(folders));
            return folders;
        }

        /// <summary>バッチ用: バンドルだけをビルドして終了する（成功 0、失敗 1）。-buildTarget で対象を選ぶ。</summary>
        public static void BuildBundlesCommandLine(){
            try{BuildBundles();EditorApplication.Exit(0);}
            catch(Exception e){Debug.LogError(LogPrefix+"失敗しました: "+e);EditorApplication.Exit(1);}
        }

        [MenuItem("Omni/Development/Asteria/Content/Build Bundles")]
        private static void BuildBundlesMenu(){BuildBundles();}

        /// <summary>
        /// Player のビルドの間だけ有効にする。-asteriaContent が無ければ何もしない。
        /// 終了（Dispose）で、バンドルと共通バンドルを出力フォルダの Content/&lt;ビルド対象&gt; と shared/&lt;ビルド対象&gt; へ写す（Web は同じ静的サイトの相対 URL、Windows は実行ファイルの隣）。
        /// </summary>
        public static IDisposable Begin(string outputFolder){
            if(!Requested(Environment.GetCommandLineArgs())){return null;}
            return new Scope(outputFolder);
        }

        private sealed class Scope:IDisposable{
            private readonly string output;
            private readonly ContentDeliveryBuildScope defaults;
            private readonly List<string> folders;
            private readonly string target=EditorUserBuildSettings.activeBuildTarget.ToString();

            public Scope(string output){
                this.output=output;
                this.folders=BuildBundles();
                this.defaults=ContentDeliveryBuildScope.Begin(new ContentDeliverySettings.Defaults{enabled=true,webMode="remote",standaloneMode="local",remoteBase="Content",localBase="Content"});
                StripEmbeddedVoice=true;
            }

            public void Dispose(){
                StripEmbeddedVoice=false;
                this.defaults.Dispose();
                foreach(string folder in this.folders){
                    bool shared=folder.Replace('\\','/').Contains("/Shared/");
                    string destination=Path.Combine(this.output,shared?"shared":"Content",this.target);
                    CopyFolder(folder,destination);
                    Debug.Log(LogPrefix+folder+" -> "+destination);
                }
            }
        }

        private static void CopyFolder(string source,string destination){
            if(Directory.Exists(destination)){Directory.Delete(destination,true);}
            Directory.CreateDirectory(destination);
            foreach(string file in Directory.GetFiles(source)){File.Copy(file,Path.Combine(destination,Path.GetFileName(file)));}
        }
    }

    /// <summary>配信ありのビルドの間だけ、ビルド中の Scene のコピーから声の埋め込みを外す（保存済みの Scene は変わらない）。</summary>
    internal sealed class AsteriaContentSceneProcessor:IProcessSceneWithReport{
        public int callbackOrder=>0;
        public void OnProcessScene(UnityEngine.SceneManagement.Scene scene,BuildReport report){
            if(!AsteriaContent.StripEmbeddedVoice){return;}
            foreach(GameObject root in scene.GetRootGameObjects()){
                foreach(AsteriaNarration narration in root.GetComponentsInChildren<AsteriaNarration>(true)){
                    int before=narration.EmbeddedClipCount;
                    narration.ClearEmbeddedClips();
                    Debug.Log("[Asteria][Content] Scene の声の埋め込みを外しました: "+before+" 本 ("+scene.path+")");
                }
            }
        }
    }
}
