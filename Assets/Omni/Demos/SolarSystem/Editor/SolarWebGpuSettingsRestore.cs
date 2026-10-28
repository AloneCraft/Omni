using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace Omni.SolarSystem.Editor{
    /// <summary>SolarSystem WebGPU ビルドの一時 PlayerSettings をディスク上で限定復元する。</summary>
    internal sealed class SolarWebGpuSettingsRestore:IDisposable{
        private readonly string path;
        private readonly string[] original;
        private bool disposed;
        private static readonly string[] Patterns={
            @"(?m)(?<=  - m_BuildTarget: WebGLSupport\r?\n    m_APIs: )[^\r\n]+",
            @"(?m)(?<=  - m_BuildTarget: WebGLSupport\r?\n    m_APIs: [^\r\n]+\r?\n    m_Automatic: )[^\r\n]+",
            @"(?m)(?<=^  webGLCompressionFormat: )[^\r\n]+",
            @"(?m)(?<=^  webGLDecompressionFallback: )[^\r\n]+",
            @"(?m)(?<=^  webGLMaximumMemorySize: )[^\r\n]+",
        };
        // Unity 6000.6.6f1: GraphicsDeviceType.WebGPU = 28, little-endian Int32.
        private static readonly string[] Temporary={"1c000000i","0",((int)SolarSystemPlayerBuilder.WebGpuCompression).ToString(System.Globalization.CultureInfo.InvariantCulture),"1","4096"};
        private static readonly UTF8Encoding Utf8=new UTF8Encoding(false,true);

        private SolarWebGpuSettingsRestore(string projectRoot){
            string root=Path.GetFullPath(projectRoot).TrimEnd(Path.DirectorySeparatorChar,Path.AltDirectorySeparatorChar);
            path=Path.GetFullPath(Path.Combine(root,"ProjectSettings","ProjectSettings.asset"));
            RequireNoReparse(root,path);
            original=ReadValues(Utf8.GetString(File.ReadAllBytes(path)));
        }
        /// <summary>設定変更前にディスク上の対象値を記録する。</summary>
        internal static SolarWebGpuSettingsRestore Capture(string projectRoot)=>new SolarWebGpuSettingsRestore(projectRoot);

        internal static string[] ReadValues(string text){
            return Patterns.Select(pattern=>{
                MatchCollection matches=Regex.Matches(text,pattern);
                if(matches.Count!=1){throw new InvalidDataException("ProjectSettings の対象項目が一意ではありません: "+pattern);}
                return matches[0].Value;
            }).ToArray();
        }
        /// <summary>元値または既知の一時値だけを元値へ戻し、他のテキストを保持する。</summary>
        internal static string RestoreText(string current,string[] captured){
            if(captured==null||captured.Length!=Patterns.Length){throw new ArgumentException("対象値の数が不正です。",nameof(captured));}
            string[] values=ReadValues(current);
            for(int i=0;i<values.Length;i++){
                if(values[i]!=captured[i]&&values[i]!=Temporary[i]){throw new InvalidDataException("WebGPU 設定に未知の変更があります: "+i);}
            }
            for(int i=0;i<values.Length;i++){
                int index=i;
                current=Regex.Replace(current,Patterns[i],_=>captured[index]);
            }
            return current;
        }
        public void Dispose(){
            if(disposed){return;}
            string root=Directory.GetParent(Directory.GetParent(path).FullName).FullName;
            RequireNoReparse(root,path);
            byte[] before=File.ReadAllBytes(path);
            string text=Utf8.GetString(before);
            string restored=RestoreText(text,original);
            if(restored==text){disposed=true;return;}
            string temp=path+".solar-"+Guid.NewGuid().ToString("N")+".tmp";
            string backupDirectory=Path.Combine(root,"Temp","SolarSystemSettingsRestore");
            Directory.CreateDirectory(backupDirectory);
            for(string p=backupDirectory;p!=null;p=Path.GetDirectoryName(p)){
                if((File.GetAttributes(p)&FileAttributes.ReparsePoint)!=0){throw new IOException("復元backupに再解析pointがあります。");}
            }
            string backup=Path.Combine(backupDirectory,"ProjectSettings-"+Guid.NewGuid().ToString("N")+".asset");
            try{
                using(var stream=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None)){
                    byte[] bytes=Utf8.GetBytes(restored);stream.Write(bytes,0,bytes.Length);stream.Flush(true);
                }
                RequireNoReparse(root,path);
                using(var sha=SHA256.Create()){
                    if(!sha.ComputeHash(before).SequenceEqual(sha.ComputeHash(File.ReadAllBytes(path)))){throw new IOException("ProjectSettings が復元中に変更されました。");}
                }
                // バックアップは復旧用に保持する。置換と検査の間の外部書込みは排他調整が必要。
                File.Replace(temp,path,backup);
                disposed=true;
            }finally{if(File.Exists(temp)){File.Delete(temp);}}
        }
        private static void RequireNoReparse(string root,string file){
            string expected=Path.GetFullPath(Path.Combine(root,"ProjectSettings","ProjectSettings.asset"));
            if(!string.Equals(file,expected,StringComparison.OrdinalIgnoreCase)){throw new IOException("ProjectSettings のパスが不正です。");}
            for(string p=file;p!=null;p=Path.GetDirectoryName(p)){
                if((File.GetAttributes(p)&FileAttributes.ReparsePoint)!=0){throw new IOException("再解析ポイントを含むパスは使用できません: "+p);}
            }
        }
    }
}
