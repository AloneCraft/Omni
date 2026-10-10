using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;
using UnityEngine.SceneManagement;
using L=Omni.Logical;
using Debug=UnityEngine.Debug;

namespace Omni.EarthToMoon.Editor{
    /// <summary>
    /// 乗り物(地上キャビン・月側キャビン・輸送船)の姿勢Bake、Timeline/JourneyRides.assetとLunarGateRides.assetを用意します。
    /// 2つは120 Hzの生成物(約64 MBと15 MBのテキスト)で、EarthToMoonRideModelから決定的に作れるため、gitで管理しません(.metaも)。
    /// Scene(Demo DirectorのEarthToMoonRideRig)はGUIDで参照するので、GUIDの正本はこのクラスの定数です。
    /// 無ければ作り直す時機は、Editorの起動・ドメインの再読み込みの後(Play中とコンパイル中は待つ)、EarthToMoonSceneBuilder.Build()とEarthToMoonPlayerBuilderの前、
    /// Playerビルドの前処理です。作れなければ黙らずに、Editorではエラーを出し、EarthToMoonを含むビルドは失敗させます。
    /// </summary>
    public static class EarthToMoonRideBakeAssets{
        /// <summary>本編または月側確認区間の乗り物Bake1つです。</summary>
        internal sealed class Sequence{
            public readonly string Name,Guid;
            public readonly bool Preview;
            public Sequence(string name,bool preview,string guid){this.Name=name;this.Preview=preview;this.Guid=guid;}
            /// <summary>既定の置き場(Timeline/&lt;Name&gt;Rides.asset)です。</summary>
            public string AssetPath=>EarthToMoonSceneBuilder.Folder+"/Timeline/"+this.Name+"Rides.asset";
        }
        // gitの管理から外す前(2026-10-09)の.metaの値。EarthToMoon.unityのRideRigがこのGUIDで参照しているので、変えるとSceneの参照が切れる。
        internal static readonly Sequence Journey=new Sequence("Journey",false,"65ce6cba3cb1dad408fceb1f1ff26eaa");
        internal static readonly Sequence LunarGate=new Sequence("LunarGate",true,"dc87ac01a43a51348887ab3fb759def9");
        internal static readonly Sequence[] Sequences={Journey,LunarGate};
        /// <summary>主オブジェクト(ScriptableObject)のfileIDです。Sceneは{fileID: 11400000, guid: 固定GUID}で参照します。</summary>
        internal const long MainObjectFileId=11400000;
        /// <summary>
        /// これより小さいファイルは、書き出しの途中(仮の中身を取り込んだ後、中身を写して保存する前)で止まったものとして作り直します。
        /// 仮の中身は数百バイト、完成した資産は数MB以上です。
        /// </summary>
        internal const long PlaceholderLimitBytes=1024;
        /// <summary>仮の資産を書いてから移す一時フォルダ(プロジェクトのTemp。Assetsと同じドライブなので、移動は名前の付け替えで済みます)。</summary>
        private const string StagingFolder="Temp/EarthToMoon/RideBake";
        private const string LogPrefix="[EarthToMoon] ";

        internal static Sequence Find(string name){
            foreach(Sequence sequence in Sequences){if(sequence.Name==name){return sequence;}}
            throw new ArgumentException("乗り物Bakeの名前ではありません: "+name);
        }

        /// <summary>
        /// 本編または月側確認区間の乗り物Bakeを120 Hzで計算します。EarthToMoonSceneBuilder.Build()と作り直しの共通の処理です。
        /// 使うのはdefinitionのDurationとMainTimeだけで、SceneやTimelineは読みません。EarthToMoonRideModel.Evaluateは副作用が無いので、同じ入力からは同じ値になります。
        /// </summary>
        internal static EarthToMoonRideBake Create(EarthToMoonDefinition definition,string name){
            int rate=EarthToMoonRideBake.SamplesPerSecond;double interval=1d/rate;int count=(int)(definition.Duration*rate)+1;
            var vehicles=new L.PoseBakeChannel[3];for(int v=0;v<3;v++){vehicles[v]=L.PoseBakeChannel.CreateForBake("Ride"+v,L.PoseBakeChannelKind.CameraPose,count);}
            for(int i=0;i<count;i++){
                double time=i*interval;
                var frame=EarthToMoonRideModel.Evaluate(definition.MainTime(time));var poses=new[]{frame.EarthCabin,frame.MoonCabin,frame.Ship};
                for(int v=0;v<3;v++){vehicles[v].WritePosition(i,new L.Position3(poses[v].Position));vehicles[v].WriteRotation(i,EarthToMoonMath.Rotation(poses[v].Rotation));}
            }
            var rides=ScriptableObject.CreateInstance<EarthToMoonRideBake>();rides.name=name+"Rides";rides.Configure(vehicles,definition.Duration,interval);
            return rides;
        }

        /// <summary>
        /// Build()がConfiguration/&lt;Name&gt;.assetへ設定するのと同じ章定義(ConfigureJourney)を、資産を読まず書かずに作ります。呼出し側がDestroyImmediateします。
        /// </summary>
        internal static EarthToMoonDefinition CreateDefinition(Sequence sequence){
            var definition=ScriptableObject.CreateInstance<EarthToMoonDefinition>();
            definition.name=sequence.Name;definition.ConfigureJourney(sequence.Preview);
            return definition;
        }

        /// <summary>乗り物Bakeを計算します(資産には書きません)。呼出し側がDestroyImmediateします。</summary>
        internal static EarthToMoonRideBake Generate(Sequence sequence){
            EarthToMoonDefinition definition=CreateDefinition(sequence);
            try{return Create(definition,sequence.Name);}
            finally{UnityEngine.Object.DestroyImmediate(definition);}
        }

        /// <summary>
        /// 欠けている乗り物Bakeを固定GUIDで作り直します。揃っていれば何もしません(ファイルの有無・大きさとGUIDだけを見るので軽い)。
        /// 作り直したら1行のLogを出します。作れないとき、または固定GUIDの位置に別のGUIDの資産があるときは例外を投げます(Sceneの参照が切れたままにしない)。
        /// </summary>
        /// <returns>作り直した資産のパスです。揃っていれば空です。</returns>
        public static IReadOnlyList<string> EnsureExist(){
            var regenerated=new List<string>();
            Stopwatch watch=Stopwatch.StartNew();
            foreach(Sequence sequence in Sequences){
                string path=Locate(sequence);
                if(IsComplete(sequence,path)){continue;}
                EarthToMoonRideBake generated=Generate(sequence);
                try{Write(generated,path,sequence.Guid);}
                finally{UnityEngine.Object.DestroyImmediate(generated);}
                regenerated.Add(path);
            }
            if(regenerated.Count>0){
                Debug.Log(LogPrefix+"乗り物の姿勢Bakeを固定GUIDで作り直しました("+watch.Elapsed.TotalSeconds.ToString("0.0",CultureInfo.InvariantCulture)+"秒): "+string.Join(", ",regenerated));
            }
            return regenerated;
        }

        /// <summary>
        /// Build()のTimelineの生成が、乗り物Bakeを固定GUIDの既存の資産へ写せることを確かめます。
        /// 資産が無いとEarthToMoonSceneBuilder.SaveAssetがCreateAssetで新しいGUIDを振り、Sceneの参照が切れるためです。
        /// </summary>
        internal static void RequireFixedGuid(Sequence sequence){
            string guid=AssetDatabase.AssetPathToGUID(sequence.AssetPath);
            if(guid!=sequence.Guid||AssetDatabase.LoadAssetAtPath<EarthToMoonRideBake>(sequence.AssetPath)==null){
                throw new InvalidOperationException(sequence.AssetPath+"が固定GUID("+sequence.Guid+")の乗り物Bakeとしてありません(今のGUID: "+guid+")。先にEnsureExistで作り直してください。");
            }
        }

        /// <summary>固定GUIDの資産が今あるパス(デモのフォルダを移した場合を含む)です。無ければ既定の置き場です。</summary>
        private static string Locate(Sequence sequence){
            string known=AssetDatabase.GUIDToAssetPath(sequence.Guid);
            if(!string.IsNullOrEmpty(known)&&File.Exists(known)){return known;}
            return sequence.AssetPath;
        }

        /// <summary>pathに固定GUIDの完成した資産があればtrue、無いか書き出しの途中で止まったものならfalseです。別のGUIDの資産があれば例外です。</summary>
        private static bool IsComplete(Sequence sequence,string path){
            if(!File.Exists(path)){return false;}
            string guid=AssetDatabase.AssetPathToGUID(path);
            if(string.IsNullOrEmpty(guid)){
                // ファイルはあるが、まだ取り込まれていない(Refreshの前)。取り込むと.metaのGUID(.metaが無ければ新しいGUID)になる。
                AssetDatabase.ImportAsset(path,ImportAssetOptions.ForceSynchronousImport);
                guid=AssetDatabase.AssetPathToGUID(path);
            }
            if(guid!=sequence.Guid){
                throw new InvalidOperationException(path+"のGUIDが"+guid+"で、EarthToMoon.unityが参照する"+sequence.Guid+"と違います(Sceneの乗り物の参照が切れています)。"+
                    path+"と"+path+".metaを消すと、固定GUIDで作り直します。");
            }
            return new FileInfo(path).Length>=PlaceholderLimitBytes;
        }

        /// <summary>
        /// generatedの中身を、pathへguidの資産として書きます。pathに資産が無ければ作り、あれば中身を写します。
        /// <para>
        /// 作るときは、まず.metaと、主オブジェクト(fileID 11400000)のm_Scriptと名前だけを持つ仮の資産をファイルとして置き、ImportAssetで取り込みます。
        /// Unityは新しく見つけたファイルのGUIDを隣の.metaから読む(cloneした直後と同じ経路)ので、GUIDは.metaの値になります。
        /// AssetDatabase.CreateAssetは使いません(.metaを書き直し、GUIDが新しくなるため)。.metaを置いてから取り込むまでを1回の同期処理で行うので、
        /// 自動のRefreshが間に入って.metaを孤児として消したり、.metaの無いファイルへ別のGUIDを振ったりしません。仮の資産はTempで書いてから移すので、途中までのファイルは残りません。
        /// </para>
        /// <para>
        /// 次に、取り込んだ資産へEditorUtility.CopySerializedで中身を写して保存します。EarthToMoonSceneBuilder.SaveAssetが既存の資産へ写すのと同じ経路なので、
        /// 書かれるバイト列はBuild()と同じです。写す前に止まった資産は小さい(PlaceholderLimitBytes未満)ので、次のEnsureExistが作り直します。
        /// </para>
        /// </summary>
        internal static EarthToMoonRideBake Write(EarthToMoonRideBake generated,string path,string guid){
            if(!path.StartsWith("Assets/",StringComparison.Ordinal)||!path.EndsWith(".asset",StringComparison.Ordinal)){throw new ArgumentException("Assets配下の.assetではありません: "+path);}
            string owner=AssetDatabase.GUIDToAssetPath(guid);
            if(!string.IsNullOrEmpty(owner)&&owner!=path&&File.Exists(owner)){throw new InvalidOperationException("GUID "+guid+"は別の資産が使っています: "+owner);}
            var asset=AssetDatabase.LoadAssetAtPath<EarthToMoonRideBake>(path);
            if(asset==null){
                if(File.Exists(path)){throw new InvalidOperationException(path+"を乗り物Bakeとして読めません。"+path+"と"+path+".metaを消すと作り直します。");}
                PlacePlaceholder(generated,path,guid);
                AssetDatabase.ImportAsset(path,ImportAssetOptions.ForceSynchronousImport|ImportAssetOptions.ForceUpdate);
                asset=AssetDatabase.LoadAssetAtPath<EarthToMoonRideBake>(path);
            }
            RequireIdentity(asset,path,guid);
            EditorUtility.CopySerialized(generated,asset);
            EditorUtility.SetDirty(asset);
            AssetDatabase.SaveAssetIfDirty(asset);
            RequireIdentity(asset,path,guid);
            return asset;
        }

        /// <summary>.metaと仮の資産(主オブジェクトのm_Scriptと名前だけ)をファイルとして置きます。取り込みは呼出し側が直後に行います。</summary>
        private static void PlacePlaceholder(EarthToMoonRideBake generated,string path,string guid){
            MonoScript script=MonoScript.FromScriptableObject(generated);
            if(script==null||!AssetDatabase.TryGetGUIDAndLocalFileIdentifier(script,out string scriptGuid,out long scriptFileId)){throw new InvalidOperationException("EarthToMoonRideBakeのスクリプト資産が見つかりません。");}
            string folder=Path.GetDirectoryName(path);
            if(!Directory.Exists(folder)){throw new DirectoryNotFoundException("乗り物Bakeの置き場がありません: "+folder);}
            string yaml=string.Join("\n",
                "%YAML 1.1","%TAG !u! tag:unity3d.com,2011:","--- !u!114 &"+MainObjectFileId.ToString(CultureInfo.InvariantCulture),"MonoBehaviour:",
                "  m_ObjectHideFlags: 0","  m_CorrespondingSourceObject: {fileID: 0}","  m_PrefabInstance: {fileID: 0}","  m_PrefabAsset: {fileID: 0}",
                "  m_GameObject: {fileID: 0}","  m_Enabled: 1","  m_EditorHideFlags: 0",
                "  m_Script: {fileID: "+scriptFileId.ToString(CultureInfo.InvariantCulture)+", guid: "+scriptGuid+", type: 3}","  m_Name: "+generated.name,"");
            string meta=string.Join("\n",
                "fileFormatVersion: 2","guid: "+guid,"NativeFormatImporter:","  externalObjects: {}","  mainObjectFileID: "+MainObjectFileId.ToString(CultureInfo.InvariantCulture),
                "  userData: ","  assetBundleName: ","  assetBundleVariant: ","");
            Directory.CreateDirectory(StagingFolder);
            string staged=Path.Combine(StagingFolder,System.Guid.NewGuid().ToString("N")+".asset");
            var utf8=new UTF8Encoding(false);
            File.WriteAllText(staged,yaml,utf8);
            File.WriteAllText(path+".meta",meta,utf8);
            try{File.Move(staged,path);}
            catch{
                File.Delete(path+".meta");File.Delete(staged);
                throw;
            }
        }

        private static void RequireIdentity(EarthToMoonRideBake asset,string path,string guid){
            if(asset==null){throw new InvalidOperationException(path+"を乗り物Bakeとして取り込めませんでした。");}
            if(!AssetDatabase.TryGetGUIDAndLocalFileIdentifier(asset,out string actualGuid,out long fileId)||actualGuid!=guid||fileId!=MainObjectFileId){
                throw new InvalidOperationException(FormattableString.Invariant($"{path}のGUID・fileIDが{actualGuid}・{fileId}で、期待する{guid}・{MainObjectFileId}と違います。"));
            }
        }

        [InitializeOnLoadMethod]
        private static void ScheduleAfterLoad(){EditorApplication.update-=EnsureOnUpdate;EditorApplication.update+=EnsureOnUpdate;}

        /// <summary>
        /// Editorの起動・ドメインの再読み込みの後に、欠けた乗り物Bakeを作り直します。Play中はEdit Modeへ戻るまで、コンパイル・取り込み中は終わるまで待ちます。
        /// EditorApplication.delayCallではなくupdateで待ちます: Editorが背面にあるとdelayCallは呼ばれず(2026-10-09実測: 同じ状態で別のdelayCallも呼ばれなかった)、
        /// 作り直しが起きないまま乗り物の参照だけが切れた状態になるためです（updateは背面でも回る）。
        /// </summary>
        private static void EnsureOnUpdate(){
            if(EditorApplication.isPlayingOrWillChangePlaymode){
                EditorApplication.update-=EnsureOnUpdate;
                EditorApplication.playModeStateChanged-=EnsureAfterPlay;EditorApplication.playModeStateChanged+=EnsureAfterPlay;
                return;
            }
            if(EditorApplication.isCompiling||EditorApplication.isUpdating){return;}
            EditorApplication.update-=EnsureOnUpdate;
            try{EnsureExist();}
            catch(Exception e){
                Debug.LogError(LogPrefix+"乗り物の姿勢Bake(Timeline/JourneyRides.asset・LunarGateRides.asset)を用意できません。EarthToMoonの乗り物が動かず、EarthToMoonを含むPlayerのビルドも止まります。\n"+e);
            }
        }

        private static void EnsureAfterPlay(PlayModeStateChange state){
            if(state!=PlayModeStateChange.EnteredEditMode){return;}
            EditorApplication.playModeStateChanged-=EnsureAfterPlay;
            EditorApplication.update-=EnsureOnUpdate;EditorApplication.update+=EnsureOnUpdate;
        }
    }

    /// <summary>
    /// Playerビルドの前に、欠けた乗り物Bakeを作り直します(Build Profilesのウィンドウや、EarthToMoonPlayerBuilder以外のビルダーで作る場合のため)。
    /// 作れなくてもEarthToMoonを含まないビルドは止めず、含むビルドはSceneの処理(EarthToMoonRideBakeSceneCheck)で止めます。
    /// </summary>
    internal sealed class EarthToMoonRideBakeBuildPreprocessor:IPreprocessBuildWithReport{
        public int callbackOrder=>-1000;
        public void OnPreprocessBuild(BuildReport report){
            try{EarthToMoonRideBakeAssets.EnsureExist();}
            catch(Exception e){Debug.LogError("[EarthToMoon] 乗り物の姿勢Bakeを用意できません(EarthToMoonを含むビルドは、Sceneの処理で失敗させます)。\n"+e);}
        }
    }

    /// <summary>ビルドするSceneのEarthToMoonRideRigに乗り物Bakeの参照が欠けていれば、ビルドを失敗させます(乗り物が動かないPlayerを作らない)。</summary>
    internal sealed class EarthToMoonRideBakeSceneCheck:IProcessSceneWithReport{
        public int callbackOrder=>-1000;
        public void OnProcessScene(Scene scene,BuildReport report){
            if(report==null){return;}
            foreach(GameObject root in scene.GetRootGameObjects()){
                foreach(EarthToMoonRideRig rig in root.GetComponentsInChildren<EarthToMoonRideRig>(true)){
                    if(rig.Bake==null||rig.PreviewBake==null){
                        throw new BuildFailedException("[EarthToMoon] "+scene.path+"の"+rig.name+"に、乗り物の姿勢Bake(Timeline/JourneyRides.asset・LunarGateRides.asset)の参照がありません。Consoleの[EarthToMoon]のエラーを確認してください。");
                    }
                }
            }
        }
    }
}
