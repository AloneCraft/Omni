using System;
using System.IO;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEngine;

namespace Omni.SolarSystem.Editor{
    /// <summary>地表先読みの受入用Playerを固有の出力へ作る。既存Editor/Playerや既存ビルドを置き換えない。</summary>
    public static class SolarSurfacePredictionAcceptance{
        /// <summary>所有するbatchmodeだけで実行する。-solar-prediction-runでRun IDを指定できる。</summary>
        public static void BuildWindowsCommandLine(){
            if(!Application.isBatchMode)throw new InvalidOperationException("Predictive acceptance requires an owned batchmode Editor.");
            string previous=SolarSystemPlayerBuilder.WindowsOutputOverride;
            try{
                string run=DateTime.UtcNow.ToString("yyyyMMdd-HHmmss");string[] args=Environment.GetCommandLineArgs();
                for(int i=0;i+1<args.Length;i++)if(args[i]=="-solar-prediction-run")run=args[i+1];
                if(!Regex.IsMatch(run,"^[A-Za-z0-9-]{1,64}$"))throw new ArgumentException("Invalid predictive acceptance Run ID.");
                string root=Path.GetFullPath(Path.Combine(Application.dataPath,".."));
                string folder=Path.GetFullPath(Path.Combine(root,"Build","SolarSurfacePrediction",run,"Windows"));
                string allowed=Path.GetFullPath(Path.Combine(root,"Build","SolarSurfacePrediction"))+Path.DirectorySeparatorChar;
                if(!folder.StartsWith(allowed,StringComparison.OrdinalIgnoreCase)||Directory.Exists(folder))throw new InvalidOperationException("Acceptance output must be new and inside Build/SolarSurfacePrediction.");
                SolarSystemPlayerBuilder.WindowsOutputOverride=Path.Combine(folder,"SolarSystem.exe");
                Debug.Log("[SolarPredictionBuild] "+SolarSystemPlayerBuilder.BuildWindows());EditorApplication.Exit(0);
            }catch(Exception error){Debug.LogException(error);EditorApplication.Exit(1);}
            finally{SolarSystemPlayerBuilder.WindowsOutputOverride=previous;}
        }
    }
}
