using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Threading;
using UnityEditor;
using UnityEngine;

namespace Omni.SolarSystem.Editor{
    /// <summary>明示opt-inした所有batchだけで物理メモリ80%超のmanaged GCを記録する。</summary>
    [InitializeOnLoad]
    internal static class SolarOwnedMemoryGuard{
        private static readonly string LogPath;
        private static readonly Timer Watch;
        private static int collecting,stopped;
        private static double nextCollection;
        static SolarOwnedMemoryGuard(){
            if(!Application.isBatchMode||AssetDatabase.IsAssetImportWorkerProcess())return;
            string[] arguments=Environment.GetCommandLineArgs();string requested=null;
            for(int i=0;i<arguments.Length-1;i++)if(arguments[i]=="-solarOwnedGcLogPath")requested=arguments[i+1];
            if(string.IsNullOrEmpty(requested))return;
            string allowed=Path.GetFullPath(Path.Combine(Application.dataPath,"../TestResults/SolarSystem"))+Path.DirectorySeparatorChar;
            string path=Path.GetFullPath(requested);
            if(!path.StartsWith(allowed,StringComparison.OrdinalIgnoreCase))throw new InvalidOperationException("Owned GC log must be under TestResults/SolarSystem.");
            LogPath=path;
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            if(!File.Exists(path))File.WriteAllText(path,"utc,durationSeconds,systemBefore,systemAfter,managedBefore,managedAfter,privateBefore,privateAfter,workingBefore,workingAfter,collectionBefore,collectionAfter\n");
            AssemblyReloadEvents.beforeAssemblyReload+=Stop;EditorApplication.quitting+=Stop;
            // Unity APIをcallbackから呼ばず、main threadの長い処理中も圧迫を観測する。
            Watch=new Timer(Check,null,1000,1000);
        }
        private static void Stop(){Interlocked.Exchange(ref stopped,1);Watch?.Dispose();}
        private static void Check(object state){
            if(Volatile.Read(ref stopped)!=0||Interlocked.Exchange(ref collecting,1)!=0)return;
            try{
                double now=Stopwatch.GetTimestamp()/(double)Stopwatch.Frequency;
                if(now<nextCollection||!SolarProcessMemory.TryReadSystemLoad(out uint before)||before<=80)return;
                nextCollection=now+30;
                long managedBefore=GC.GetTotalMemory(false);int genBefore=GC.CollectionCount(GC.MaxGeneration);
                SolarProcessMemory.TryRead(out long privateBefore,out long workingBefore);
                var clock=Stopwatch.StartNew();GC.Collect(GC.MaxGeneration,GCCollectionMode.Forced,true);clock.Stop();
                long managedAfter=GC.GetTotalMemory(false);int genAfter=GC.CollectionCount(GC.MaxGeneration);
                SolarProcessMemory.TryRead(out long privateAfter,out long workingAfter);SolarProcessMemory.TryReadSystemLoad(out uint after);
                File.AppendAllText(LogPath,string.Join(",",DateTime.UtcNow.ToString("O"),clock.Elapsed.TotalSeconds.ToString("R",CultureInfo.InvariantCulture),before,after,managedBefore,managedAfter,privateBefore,privateAfter,workingBefore,workingAfter,genBefore,genAfter)+"\n");
            }catch(Exception error){
                try{File.AppendAllText(LogPath+".error.txt",DateTime.UtcNow.ToString("O")+" "+error+"\n");}catch(IOException){}
            }finally{Volatile.Write(ref collecting,0);}
        }
    }
}
