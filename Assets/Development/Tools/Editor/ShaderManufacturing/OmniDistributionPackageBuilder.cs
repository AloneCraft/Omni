using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using Omni.Converter;
using UnityEditor;
using UnityEditor.Compilation;
using UnityEngine;

namespace Omni.Editor.Manager
{
    /// <summary>明示収録一覧だけから配布unitypackageと検査manifestを作ります。</summary>
    public static class OmniDistributionPackageBuilder
    {
        private static readonly string[] s_ProductRoots=
        {
            "Assets/Omni/Converter",
            "Assets/Omni/Demo",
            "Assets/Omni/Documentation",
            "Assets/Omni/Editor",
            "Assets/Omni/Radial/Diagnostics",
            "Assets/Omni/Radial/Resources",
            "Assets/Omni/Radial/Universal Render Pipeline",
            "Assets/Omni/Radial/Hlsl",
            "Assets/Omni/Localization",
            "Assets/Omni/Resources",
            "Assets/Omni/Runtime",
            "Assets/Omni/Verification",
        };

        [Serializable]
        private sealed class PackageManifest
        {
            public string productVersion;
            public string unityVersion;
            public string packageSha256;
            public string[] assetPaths;
        }

        [MenuItem("Window/Omni Development/Export Verified Omni Package")]
        public static void ExportMenu()
        {
            Debug.Log(Export());
        }

        public static string Export()
        {
            OmniShaderCatalog catalog=AssetDatabase.LoadAssetAtPath<OmniShaderCatalog>(
                OmniGeneratedAssetPaths.ProductShaderCatalogPath);
            if(catalog==null||
                catalog.Entries.Count!=OmniStandardUrpShaderManufacturer.ProductCatalogEntryCount)
            {
                throw new InvalidOperationException(
                    "Verified OmniShaderCatalog with "+
                    OmniStandardUrpShaderManufacturer.ProductCatalogEntryCount+
                    " entries is required before export.");
            }

            var paths=new HashSet<string>(StringComparer.Ordinal);
            paths.Add("Assets/Omni");
            paths.Add("Assets/Omni/Third-Party Notices.txt");
            for(int index=0;index<s_ProductRoots.Length;index++)
            {
                CollectPaths(s_ProductRoots[index],paths);
            }

            string[] ordered=paths.OrderBy(path=>path,StringComparer.Ordinal).ToArray();
            ValidatePaths(ordered);
            string outputDirectory=Path.GetFullPath("TestResults/Distribution");
            Directory.CreateDirectory(outputDirectory);
            ValidateDependencies(ordered,outputDirectory);
            string packagePath=Path.Combine(outputDirectory,"Omni-0.1.0.unitypackage");
            AssetDatabase.ExportPackage(ordered,packagePath,ExportPackageOptions.Default);
            if(!File.Exists(packagePath)||new FileInfo(packagePath).Length==0)
            {
                throw new IOException("Unity package export produced no file: "+packagePath);
            }

            var manifest=new PackageManifest
            {
                productVersion="0.1.0",
                unityVersion=Application.unityVersion,
                packageSha256=ComputeHash(packagePath),
                assetPaths=ordered,
            };
            string manifestPath=Path.Combine(outputDirectory,"Omni-0.1.0.package-manifest.json");
            File.WriteAllText(
                manifestPath,JsonUtility.ToJson(manifest,true)+"\n",new UTF8Encoding(false));
            return $"Omni package exported: assets={ordered.Length}, " +
                $"sha256={manifest.packageSha256}, path={packagePath}";
        }

        private static void CollectPaths(string root,HashSet<string> paths)
        {
            if(!Directory.Exists(Path.GetFullPath(root)))
            {
                throw new DirectoryNotFoundException("Required product root is missing: "+root);
            }
            paths.Add(root);
            string fullRoot=Path.GetFullPath(root);
            foreach(string directory in Directory.GetDirectories(fullRoot,"*",SearchOption.AllDirectories))
            {
                paths.Add(ToAssetPath(directory));
            }
            foreach(string file in Directory.GetFiles(fullRoot,"*",SearchOption.AllDirectories))
            {
                if(!file.EndsWith(".meta",StringComparison.OrdinalIgnoreCase))
                {
                    paths.Add(ToAssetPath(file));
                }
            }
        }

        private static void ValidatePaths(string[] paths)
        {
            string[] denied=
            {
                "Assets/Development/","Assets/Radial/",
                "Library/","Logs/","Temp/",
            };
            for(int index=0;index<paths.Length;index++)
            {
                for(int deniedIndex=0;deniedIndex<denied.Length;deniedIndex++)
                {
                    if(paths[index].StartsWith(denied[deniedIndex],StringComparison.OrdinalIgnoreCase))
                    {
                        throw new InvalidOperationException(
                            "Denied asset entered package list: "+paths[index]);
                    }
                }

                string fileName=Path.GetFileName(paths[index]);
                string extension=Path.GetExtension(fileName);
                if(extension.Equals(".pfx",StringComparison.OrdinalIgnoreCase)||
                   extension.Equals(".p12",StringComparison.OrdinalIgnoreCase)||
                   extension.Equals(".pem",StringComparison.OrdinalIgnoreCase)||
                   extension.Equals(".key",StringComparison.OrdinalIgnoreCase)||
                   fileName.Equals(".env",StringComparison.OrdinalIgnoreCase)||
                   fileName.IndexOf("credential",StringComparison.OrdinalIgnoreCase)>=0||
                   fileName.IndexOf("secret",StringComparison.OrdinalIgnoreCase)>=0)
                {
                    throw new InvalidOperationException(
                        "Potential secret entered package list: "+paths[index]);
                }
            }

            Require(paths,OmniGeneratedAssetPaths.ProductShaderCatalogPath);
            Require(paths,OmniStandardUrpShaderManufacturer.ManifestPath);
            Require(paths,"Assets/Omni/Runtime/Sharders/RadialCameraMotionVectors.shader");
            Require(paths,"Assets/Omni/Third-Party Notices.txt");
            Require(paths,
                "Assets/Omni/Documentation/Licenses/com.unity.render-pipelines.universal-LICENSE.md");
            Require(paths,"Assets/Omni/Radial/Diagnostics/UnsupportedConversion.shader");
            Require(paths,"Assets/Omni/Verification/Hub.unity");
            Require(paths,"Assets/Omni/Verification/Functions/FunctionsVerification.unity");
        }

        /// <summary>
        /// 配布物が配布物とpackageだけで閉じていることを確かめます。依存先がAssets内の未収録の資産、
        /// packageの<c>Samples~</c>やTMP Essentialsから取り込んだ資産（GUIDが同じ）、未収録のassemblyへの参照の
        /// どれかなら一覧を書き出して止めます。
        /// </summary>
        private static void ValidateDependencies(string[] paths,string outputDirectory)
        {
            var package=new HashSet<string>(paths,StringComparer.Ordinal);
            var violations=new List<string>();
            foreach(string path in paths)
            {
                if(AssetDatabase.IsValidFolder(path))
                {
                    continue;
                }
                foreach(string dependency in AssetDatabase.GetDependencies(path,true))
                {
                    if(!IsShippedOrPackageAsset(dependency,package))
                    {
                        violations.Add("Unshipped dependency: "+path+" -> "+dependency);
                    }
                }
                if(path.EndsWith(".asmdef",StringComparison.OrdinalIgnoreCase))
                {
                    foreach(string reference in ReadAssemblyReferences(File.ReadAllText(Path.GetFullPath(path))))
                    {
                        string referencePath=ResolveAssemblyReference(reference);
                        if(!string.IsNullOrEmpty(referencePath)&&!IsShippedOrPackageAsset(referencePath,package))
                        {
                            violations.Add("Unshipped assembly reference: "+path+" -> "+reference+
                                " ("+referencePath+")");
                        }
                    }
                }
            }

            violations.AddRange(CollectStandardStateViolations(paths));

            HashSet<string> importedGuids=CollectImportedSampleGuids();
            foreach(string path in paths)
            {
                string guid=AssetDatabase.AssetPathToGUID(path);
                if(!string.IsNullOrEmpty(guid)&&importedGuids.Contains(guid))
                {
                    violations.Add("Imported sample asset (same GUID as package sample/TMP Essentials): "+path);
                }
            }

            string reportPath=Path.Combine(outputDirectory,"Omni-0.1.0.dependency-violations.txt");
            File.WriteAllLines(reportPath,violations,new UTF8Encoding(false));
            if(violations.Count>0)
            {
                throw new InvalidOperationException(
                    $"Package dependency check failed: {violations.Count} violation(s). First: "+
                    violations[0]+". See "+reportPath);
            }
        }

        private static readonly string[] s_YamlAssetExtensions=
        {
            ".mat",".unity",".prefab",".asset",".controller",".overrideController",".anim",
            ".playable",".signal",".mask",".lighting",".terrainlayer",".brush",".preset",
        };

        private static readonly System.Text.RegularExpressions.Regex s_GuidReference=
            new System.Text.RegularExpressions.Regex(@"guid: ([0-9a-f]{32})");

        /// <summary>
        /// 配布物は標準状態で保存し、利用者が対数へ切り替えます。配布するYAML資産が
        /// <c>Assets/Radial</c>の生成物を参照している（対数のまま保存した）か、解決できないGUID
        /// （生成物を消したcloneで対数のまま保存した参照など）を持つなら、違反として返します。
        /// <see cref="AssetDatabase.GetDependencies(string,bool)"/>は解決できないGUIDを返さないので、本文を読みます。
        /// </summary>
        internal static List<string> CollectStandardStateViolations(IEnumerable<string> paths)
        {
            var violations=new List<string>();
            var resolved=new Dictionary<string,string>(StringComparer.Ordinal);
            foreach(string path in paths)
            {
                string extension=Path.GetExtension(path);
                if(Array.FindIndex(s_YamlAssetExtensions,
                        candidate=>candidate.Equals(extension,StringComparison.OrdinalIgnoreCase))<0)
                {
                    continue;
                }
                string text=File.ReadAllText(Path.GetFullPath(path));
                if(!text.StartsWith("%YAML",StringComparison.Ordinal))
                {
                    continue;
                }
                var reported=new HashSet<string>(StringComparer.Ordinal);
                foreach(System.Text.RegularExpressions.Match match in s_GuidReference.Matches(text))
                {
                    string guid=match.Groups[1].Value;
                    if(!reported.Add(guid))
                    {
                        continue;
                    }
                    if(!resolved.TryGetValue(guid,out string target))
                    {
                        target=AssetDatabase.GUIDToAssetPath(guid);
                        resolved.Add(guid,target);
                    }
                    if(string.IsNullOrEmpty(target))
                    {
                        violations.Add("Unresolved GUID (save the asset in the standard state): "+
                            path+" -> "+guid);
                    }
                    else if(target.StartsWith(
                                OmniGeneratedAssetPaths.UserDataRoot+"/",StringComparison.OrdinalIgnoreCase))
                    {
                        violations.Add("References a generated Radial asset (switch to standard before export): "+
                            path+" -> "+target);
                    }
                }
            }
            return violations;
        }

        /// <summary>配布物、package内の資産、Assets外（組込み資源など）への依存ならtrueです。</summary>
        internal static bool IsShippedOrPackageAsset(string dependency,ISet<string> package)
        {
            if(string.IsNullOrEmpty(dependency))
            {
                return true;
            }
            string normalized=dependency.Replace('\\','/');
            if(!normalized.StartsWith("Assets/",StringComparison.Ordinal))
            {
                return true;
            }
            return package.Contains(normalized);
        }

        /// <summary>asmdefのreferences（名前またはGUID:）を返します。</summary>
        internal static IEnumerable<string> ReadAssemblyReferences(string asmdefText)
        {
            var definition=JsonUtility.FromJson<AssemblyDefinitionReferences>(asmdefText);
            return definition?.references??Array.Empty<string>();
        }

        [Serializable]
        private sealed class AssemblyDefinitionReferences
        {
            public string[] references;
        }

        private static string ResolveAssemblyReference(string reference)
        {
            if(reference.StartsWith("GUID:",StringComparison.OrdinalIgnoreCase))
            {
                return AssetDatabase.GUIDToAssetPath(reference.Substring("GUID:".Length));
            }
            return CompilationPipeline.GetAssemblyDefinitionFilePathFromAssemblyName(reference);
        }

        /// <summary>
        /// 導入済みpackageの<c>Samples~</c>とTMP Essentialsの資産のGUIDです。サンプルを取り込むとGUIDが
        /// 保たれるため、配布物に同じGUIDがあれば取り込んだ資産の複製です。
        /// </summary>
        private static HashSet<string> CollectImportedSampleGuids()
        {
            var guids=new HashSet<string>(StringComparer.Ordinal);
            string cache=Path.GetFullPath("Library/PackageCache");
            if(!Directory.Exists(cache))
            {
                return guids;
            }
            foreach(string packageDirectory in Directory.GetDirectories(cache))
            {
                string samples=Path.Combine(packageDirectory,"Samples~");
                if(Directory.Exists(samples))
                {
                    foreach(string meta in Directory.GetFiles(samples,"*.meta",SearchOption.AllDirectories))
                    {
                        string guid=ReadMetaGuid(meta);
                        if(guid!=null)
                        {
                            guids.Add(guid);
                        }
                    }
                }
                foreach(string unityPackage in Directory.GetFiles(
                            packageDirectory,"TMP Essential Resources.unitypackage",SearchOption.AllDirectories))
                {
                    using(FileStream stream=File.OpenRead(unityPackage))
                    {
                        guids.UnionWith(ReadUnityPackageGuids(stream));
                    }
                }
            }
            return guids;
        }

        private static string ReadMetaGuid(string metaPath)
        {
            foreach(string line in File.ReadLines(metaPath))
            {
                if(line.StartsWith("guid: ",StringComparison.Ordinal))
                {
                    return line.Substring("guid: ".Length).Trim();
                }
            }
            return null;
        }

        /// <summary>.unitypackage（gzipしたtar）の各資産のGUID（先頭のディレクトリ名）を返します。</summary>
        internal static HashSet<string> ReadUnityPackageGuids(Stream compressed)
        {
            var guids=new HashSet<string>(StringComparer.Ordinal);
            using(var gzip=new GZipStream(compressed,CompressionMode.Decompress,true))
            {
                var header=new byte[512];
                while(ReadBlock(gzip,header))
                {
                    if(header.All(value=>value==0))
                    {
                        break;
                    }
                    string name=ReadTarString(header,0,100);
                    string prefix=ReadTarString(header,345,155);
                    if(prefix.Length>0)
                    {
                        name=prefix+"/"+name;
                    }
                    string sizeText=ReadTarString(header,124,12).Trim();
                    long size=sizeText.Length>0?Convert.ToInt64(sizeText,8):0;
                    string trimmed=name.StartsWith("./",StringComparison.Ordinal)?name.Substring(2):name;
                    int slash=trimmed.IndexOf('/');
                    string first=slash>=0?trimmed.Substring(0,slash):trimmed;
                    if(first.Length==32&&first.All(Uri.IsHexDigit))
                    {
                        guids.Add(first.ToLowerInvariant());
                    }
                    long remaining=(size+511)/512*512;
                    var skip=new byte[512];
                    while(remaining>0)
                    {
                        if(!ReadBlock(gzip,skip))
                        {
                            return guids;
                        }
                        remaining-=512;
                    }
                }
            }
            return guids;
        }

        private static string ReadTarString(byte[] header,int offset,int length)
        {
            int end=offset;
            while(end<offset+length&&header[end]!=0)
            {
                end++;
            }
            return Encoding.ASCII.GetString(header,offset,end-offset);
        }

        private static bool ReadBlock(Stream stream,byte[] buffer)
        {
            int read=0;
            while(read<buffer.Length)
            {
                int count=stream.Read(buffer,read,buffer.Length-read);
                if(count<=0)
                {
                    return false;
                }
                read+=count;
            }
            return true;
        }

        private static void Require(string[] paths,string required)
        {
            if(Array.IndexOf(paths,required)<0)
            {
                throw new InvalidOperationException("Required package asset is missing: "+required);
            }
        }

        private static string ToAssetPath(string fullPath)
        {
            string project=Path.GetFullPath(".").TrimEnd(Path.DirectorySeparatorChar)+
                Path.DirectorySeparatorChar;
            return fullPath.Substring(project.Length).Replace('\\','/');
        }

        private static string ComputeHash(string path)
        {
            using(SHA256 sha=SHA256.Create())
            using(FileStream stream=File.OpenRead(path))
            {
                byte[] bytes=sha.ComputeHash(stream);
                var builder=new StringBuilder(bytes.Length*2);
                for(int index=0;index<bytes.Length;index++)
                {
                    builder.Append(bytes[index].ToString("x2"));
                }
                return builder.ToString();
            }
        }
    }
}
