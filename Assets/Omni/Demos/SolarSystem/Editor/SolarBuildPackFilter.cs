using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace Omni.SolarSystem.Editor{
    /// <summary>外部配信packの自動コピーだけを所有する配布出力から除く。入力Assetsは変更しない。</summary>
    public static class SolarBuildPackFilter{
        private sealed class Pack{
            public string Source,Output,Relative,Hash;
            public long Bytes;
        }
        public const string ManifestName="external-packs-excluded.csv";

        public static int ExcludeCopiedPacks(string projectDirectory,string outputDirectory){
            string project=Full(projectDirectory),output=Full(outputDirectory),assets=Full(Path.Combine(project,"Assets"));
            if(!Within(output,project)||output.Equals(project,StringComparison.OrdinalIgnoreCase)||Within(output,assets)){
                throw new InvalidOperationException("Pack filtering requires an owned build output outside Assets and inside the project.");
            }
            CheckNoLinks(output,project);
            string sourceRoot=Path.Combine(assets,"StreamingAssets");
            var sources=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
            if(Directory.Exists(sourceRoot)){
                foreach(string path in Directory.GetFiles(sourceRoot,"*.otp",SearchOption.AllDirectories)){
                    CheckNoLinks(path,project);
                    sources.Add(Path.GetRelativePath(sourceRoot,path).Replace('\\','/'),path);
                }
            }
            var packs=new List<Pack>();var copied=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach(string path in Directory.GetFiles(output,"*.otp",SearchOption.AllDirectories)){
                CheckNoLinks(path,project);
                string relative=Path.GetRelativePath(output,path).Replace('\\','/');
                string marker="StreamingAssets/";
                int start=relative.StartsWith(marker,StringComparison.OrdinalIgnoreCase)?0:relative.IndexOf("/"+marker,StringComparison.OrdinalIgnoreCase)+1;
                if(start<0||!relative.Substring(start).StartsWith(marker,StringComparison.OrdinalIgnoreCase)){
                    throw new InvalidOperationException("Unknown pack in build output: "+relative);
                }
                string sourceRelative=relative.Substring(start+marker.Length);
                if(!sources.TryGetValue(sourceRelative,out string source)||!copied.Add(sourceRelative)){
                    throw new InvalidOperationException("Unmatched or duplicate copied pack: "+relative);
                }
                string hash=Hash(path);
                if(hash!=Hash(source)){throw new InvalidOperationException("Copied pack differs from source: "+relative);}
                packs.Add(new Pack{Source=source,Output=path,Relative=relative,Hash=hash,Bytes=new FileInfo(path).Length});
            }
            if(copied.Count!=sources.Count){throw new InvalidOperationException("Not all source packs have identifiable loose copies; embedded or missing copies require investigation.");}
            packs.Sort((a,b)=>string.Compare(a.Relative,b.Relative,StringComparison.Ordinal));
            // 先に監査記録を永続化する。削除に失敗した場合も成功を返さず、入力は変更しない。
            using(var stream=new FileStream(Path.Combine(output,ManifestName),FileMode.Create,FileAccess.Write,FileShare.Read)){
                using(var writer=new StreamWriter(stream,new UTF8Encoding(false),4096,true)){
                    writer.WriteLine("relativePath,bytes,sha256");
                    foreach(Pack pack in packs){writer.WriteLine("\""+pack.Relative.Replace("\"","\"\"")+"\","+pack.Bytes.ToString(CultureInfo.InvariantCulture)+","+pack.Hash);}
                    writer.Flush();
                }
                stream.Flush(true);
            }
            foreach(Pack pack in packs){
                CheckNoLinks(pack.Output,project);CheckNoLinks(pack.Source,project);
                if(!Within(Full(pack.Output),output)||Hash(pack.Output)!=pack.Hash||Hash(pack.Source)!=pack.Hash){
                    throw new InvalidOperationException("Pack changed before exclusion: "+pack.Relative);
                }
                File.Delete(pack.Output);
            }
            return packs.Count;
        }
        private static string Full(string path)=>Path.GetFullPath(path).TrimEnd(Path.DirectorySeparatorChar,Path.AltDirectorySeparatorChar);
        private static bool Within(string path,string root)=>path.Equals(root,StringComparison.OrdinalIgnoreCase)||path.StartsWith(root+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase);
        private static void CheckNoLinks(string path,string project){
            string current=Full(path);
            while(Within(current,project)){
                if((File.GetAttributes(current)&FileAttributes.ReparsePoint)!=0){throw new InvalidOperationException("Reparse point is not a build-owned pack path: "+current);}
                if(current.Equals(project,StringComparison.OrdinalIgnoreCase)){return;}
                current=Path.GetDirectoryName(current);
            }
            throw new InvalidOperationException("Pack path escaped the project.");
        }
        private static string Hash(string path){using(var algorithm=SHA256.Create())using(var stream=File.OpenRead(path)){return BitConverter.ToString(algorithm.ComputeHash(stream)).Replace("-","").ToLowerInvariant();}}
    }
}
