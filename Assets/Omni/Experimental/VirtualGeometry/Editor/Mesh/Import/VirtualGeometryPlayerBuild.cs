using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace VirtualizedGeometry.Editor{
    /// <summary>
    /// Player のビルドへ、ビルドする Scene が参照する変換データ(page archive、Library/VirtualGeometry)だけを収録する。
    /// Scene の処理中に参照の VirtualGeometryRenderer から page の相対パスを集め、ビルドの後に Player の StreamingAssets/VirtualGeometry へ写す。
    /// 実行時の読み出しは <see cref="VirtualGeometryPagePaths"/>(Windows は StreamingAssets のファイル、WebGL は URL への Range 要求)。
    /// </summary>
    internal sealed class VirtualGeometryPlayerBuild:IProcessSceneWithReport,IPostprocessBuildWithReport{
        public int callbackOrder=>0;
        private static readonly HashSet<string> referenced=new HashSet<string>(StringComparer.Ordinal);

        public void OnProcessScene(Scene scene,BuildReport report){
            if(report==null){return;}
            foreach(GameObject root in scene.GetRootGameObjects()){
                foreach(VirtualGeometryRenderer renderer in root.GetComponentsInChildren<VirtualGeometryRenderer>(true)){
                    VirtualGeometryMeshAsset asset=renderer.MeshAsset;
                    if(asset!=null&&!string.IsNullOrEmpty(asset.PageRelativePath)){referenced.Add(asset.PageRelativePath);}
                }
            }
        }

        public void OnPostprocessBuild(BuildReport report){
            try{
                if(referenced.Count==0){return;}
                string destinationRoot=StreamingAssetsFolder(report.summary.outputPath,report.summary.platform);
                if(destinationRoot==null){Debug.LogWarning("Virtual Geometry: この Player の StreamingAssets の場所が分からないため、変換データを収録しません: "+report.summary.platform);return;}
                foreach(string relative in referenced){
                    string source=VirtualGeometryPagePaths.Resolve(relative);
                    if(!File.Exists(source)){throw new BuildFailedException("Virtual Geometry の変換データが見つかりません: "+source);}
                    string destination=Path.Combine(destinationRoot,relative);
                    Directory.CreateDirectory(Path.GetDirectoryName(destination));
                    File.Copy(source,destination,true);
                    Debug.Log("Virtual Geometry: 変換データを収録しました: "+relative+" ("+new FileInfo(source).Length/1024+" KB)");
                }
            }finally{referenced.Clear();}
        }

        // Windows は <exe の名前>_Data/StreamingAssets、WebGL は出力フォルダー/StreamingAssets。
        private static string StreamingAssetsFolder(string outputPath,BuildTarget platform){
            if(platform==BuildTarget.WebGL){return Path.Combine(outputPath,"StreamingAssets");}
            if(platform==BuildTarget.StandaloneWindows64||platform==BuildTarget.StandaloneWindows){
                string folder=Path.GetDirectoryName(outputPath);string name=Path.GetFileNameWithoutExtension(outputPath);
                return Path.Combine(folder,name+"_Data","StreamingAssets");
            }
            return null;
        }
    }
}
