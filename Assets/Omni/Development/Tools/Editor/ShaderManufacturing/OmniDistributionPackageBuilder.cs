using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using Omni.Converter;
using Omni.Converter.Guarantees;
using UnityEditor;
using UnityEditor.Compilation;
using UnityEngine;

namespace Omni.Editor.Manager
{
    /// <summary>
    /// 配布物を2つ作ります。本体は UPM の <c>.tgz</c>（<c>com.omni.rendering</c>、検証を含む）、デモは別の
    /// <c>.unitypackage</c>（<c>Assets/Samples/Omni/&lt;version&gt;/Demos</c>へ取り込む）です。デモは UPM の上限
    /// （550 MB）を超えるため、パッケージに入れません。どちらも開発プロジェクトの <c>Assets/Omni/Core</c>（本体）と <c>Assets/Omni/Demos</c>（デモ）から、
    /// 明示した収録範囲だけを書き出します。
    /// </summary>
    public static class OmniDistributionPackageBuilder
    {
        internal const string ProductVersion = "0.1.0";
        internal const string DemoSourceRoot = "Assets/Omni/Demos";
        internal const string DevelopmentSourceRoot = "Assets/Omni/Core";
        internal const string PackageAssetRoot = "Packages/" + OmniProductPaths.PackageName;
        internal static readonly string DemoSampleRoot = "Assets/Samples/Omni/" + ProductVersion + "/Demos";

        /// <summary>UPM のパッケージ（.tgz）の大きさの上限です。</summary>
        internal const long PackageSizeLimitBytes = 550L * 1024 * 1024;

        // 本体として収録する範囲（Assets/Omni/Core からの相対）。Demos は含めません。
        private static readonly string[] s_ProductRoots=
        {
            "Converter",
            "Documentation",
            "Editor",
            "Radial/Diagnostics",
            "Localization~",
            "Resources",
            "Runtime",
            "Verification",
        };

        // 本体の資産のうち、デモに依存するために、配布物では代わりの Scene（本体だけで動く小さなもの）に差し替えるもの。
        // 値は代わりの Scene の元です（OmniPackageSampleBuilder が作ります）。GUID は本体の資産のままです。
        private static readonly string[][] s_StandIns =
        {
            new[]{"Assets/Omni/Core/Verification/Functions/PlanetSurface/MoonSurfaceVerification.unity",
                  "Assets/Omni/Development/Distribution/PackageStandIns/MoonSurfaceVerification.unity"},
        };

        // UPM の Samples タブへ出す例の元（フォルダ名、元のフォルダ、表示名、説明）。配布物では Samples~/<名前> になります。
        private static readonly string[][] s_Samples =
        {
            new[]{"QuickStart", "Assets/Omni/Development/Distribution/PackageSamples/QuickStart",
                  "Quick Start", "A small scene that shows Omni: bodies from a 2 m sphere to a star-sized sphere one light year away, in one scene."},
        };

        private static readonly string[] s_ProductFiles=
        {
            "Third-Party Notices.txt",
        };

        // 本体の依存（package.json）。Entities／Entities Graphics は任意です（あるときだけ検査を有効にします）。
        private static readonly string[][] s_PackageDependencies=
        {
            new[]{"com.unity.render-pipelines.universal","17.6.0"},
            new[]{"com.unity.inputsystem","1.20.0"},
            new[]{"com.unity.timeline","6.6.0"},
            new[]{"com.unity.visualeffectgraph","17.6.0"},
            new[]{"com.unity.cinemachine","6.6.0"},
            new[]{"com.unity.mathematics","1.4.0"},
            new[]{"com.unity.ugui","2.6.0"},
            // 本体が使う組込みモジュール（空のプロジェクトでは入っていない）。Packaging/packages.json と同じにする。
            new[]{"com.unity.modules.terrain","1.0.0"},
            new[]{"com.unity.modules.physics","1.0.0"},
            new[]{"com.unity.modules.particlesystem","1.0.0"},
            new[]{"com.unity.modules.director","1.0.0"},
            new[]{"com.unity.modules.screencapture","1.0.0"},
            new[]{"com.unity.modules.imageconversion","1.0.0"},
            new[]{"com.unity.modules.jsonserialize","1.0.0"},
            new[]{"com.unity.modules.uielements","1.0.0"},
            new[]{"com.unity.modules.imgui","1.0.0"},
            new[]{"com.unity.modules.ui","1.0.0"},
        };

        // 利用者のフォルダや個人名を示す文字列。配布物の本文にあれば止めます。
        private static readonly string[] s_PersonalMarkers=
        {
            "kazuh","C:\\Users\\","C:/Users/","D:\\Unity","D:/Unity","G:\\","F:\\",
        };

        // 同梱する変換保証表の検査が、書き出しと同じ一覧で確かめるため。
        internal static IReadOnlyList<string> PersonalMarkers=>s_PersonalMarkers;

        // 本文を読み替える拡張子（デモの C# 文字列、文書、保存された資産パスなど）。
        private static readonly string[] s_TextExtensions=
        {
            ".cs",".hlsl",".shader",".cginc",".compute",".md",".html",".txt",".json",".uss",".uxml",
            ".unity",".prefab",".asset",".mat",".shadergraph",".shadersubgraph",".vfx",".asmdef",
        };

        [Serializable]
        private sealed class PackageManifest
        {
            public string productVersion;
            public string unityVersion;
            public string packageSha256;
            public string demosSha256;
            public long packageBytes;
            public long demosBytes;
            public string[] packageFiles;
            public string[] demoFiles;
        }

        /// <summary>配布する1ファイルです。</summary>
        private sealed class Entry
        {
            public string SourceAssetPath;
            /// <summary>依存の検査に使う資産パス。代わりの Scene を入れるときは、その元の資産パスです（空なら <see cref="SourceAssetPath"/>）。</summary>
            public string DependencyAssetPath;
            public string SourceFullPath;
            public bool IsFolder;
            public string Target;
            public string MetaFullPath;
        }

        [MenuItem("Window/Omni Development/Export Omni Package (UPM + Demos)")]
        public static void ExportMenu()
        {
            try
            {
                Debug.Log(Export());
            }
            catch(InvalidOperationException exception)
            {
                Debug.LogError(exception.Message);
                int radialReferences=CountRadialReferenceViolations();
                if(radialReferences==0)
                {
                    return;
                }
                bool revert=EditorUtility.DisplayDialog(
                    "Omni: 書き出しを中止しました",
                    "Radial の生成物を参照している資産が "+radialReferences+" 件あります（配布物は標準の状態で保存します）。\n\n"+
                    "標準レンダリングへ戻して、書き出しをやり直しますか？",
                    "標準に戻して再実行","閉じる");
                if(!revert)
                {
                    return;
                }
                OmniMaterialShaderSwitchService.Result result=OmniMaterialShaderSwitchService.RevertAll(false);
                AssetDatabase.SaveAssets();
                AssetDatabase.Refresh();
                Debug.Log("Omni: 標準へ戻しました: "+result);
                Debug.Log(Export());
            }
        }

        /// <summary>直近の書き出しの違反一覧にある、Radial の生成物を参照する資産の件数です。</summary>
        private static int CountRadialReferenceViolations()
        {
            string report=Path.GetFullPath("TestResults/Distribution/Omni-"+ProductVersion+".dependency-violations.txt");
            return File.Exists(report)
                ? File.ReadLines(report).Count(line=>line.StartsWith("References a generated Radial asset",StringComparison.Ordinal))
                : 0;
        }

        public static string Export()
        {
            string projectRoot=Path.GetFullPath(".");
            string outputDirectory=Path.GetFullPath("TestResults/Distribution");
            Directory.CreateDirectory(outputDirectory);

            List<Entry> package=CollectPackageEntries(projectRoot);
            List<Entry> samples=CollectSampleEntries(projectRoot);
            List<Entry> demos=CollectDemoEntries(projectRoot);

            var violations=new List<string>();
            ValidatePaths(package.Concat(demos).Select(entry=>entry.SourceAssetPath).ToArray());
            ValidateSecrets(samples.Select(entry=>entry.SourceAssetPath).ToArray());
            var packageSet=new HashSet<string>(package.Select(entry=>entry.SourceAssetPath),StringComparer.Ordinal);
            var sampleSet=new HashSet<string>(samples.Select(entry=>entry.SourceAssetPath),StringComparer.Ordinal);
            var demoSet=new HashSet<string>(demos.Select(entry=>entry.SourceAssetPath),StringComparer.Ordinal);
            // 代わりの Scene の元は、本体の資産の代わりに入るので、本体の一部として許す。
            var packageAllowed=new HashSet<string>(packageSet,StringComparer.Ordinal);
            packageAllowed.UnionWith(package.Where(entry=>entry.DependencyAssetPath!=null)
                .Select(entry=>entry.DependencyAssetPath));
            violations.AddRange(CollectDependencyViolations(package,packageAllowed,null,"package"));
            violations.AddRange(CollectDependencyViolations(samples,packageAllowed,sampleSet,"samples"));
            violations.AddRange(CollectDependencyViolations(demos,packageAllowed,demoSet,"demos"));
            string[] allPaths=packageSet.Concat(sampleSet).Concat(demoSet).OrderBy(path=>path,StringComparer.Ordinal).ToArray();
            violations.AddRange(CollectStandardStateViolations(allPaths));
            violations.AddRange(CollectImportedSampleViolations(allPaths));

            string packagePath=Path.Combine(outputDirectory,OmniProductPaths.PackageName+"-"+ProductVersion+".tgz");
            string demosPath=Path.Combine(outputDirectory,"Omni-Demos-"+ProductVersion+".unitypackage");
            string reportPath=Path.Combine(outputDirectory,"Omni-"+ProductVersion+".dependency-violations.txt");

            // 個人名・利用者のフォルダの検査は、書き出す本文（読み替え後）に対して行う。
            WritePackageTgz(package.Concat(samples).ToList(),packagePath,violations);
            WriteDemosUnityPackage(demos,demosPath,violations);

            long packageBytes=new FileInfo(packagePath).Length;
            long demosBytes=new FileInfo(demosPath).Length;
            if(packageBytes>PackageSizeLimitBytes)
            {
                violations.Add($"Package exceeds the UPM size limit: {packageBytes} > {PackageSizeLimitBytes}");
            }

            File.WriteAllLines(reportPath,violations,new UTF8Encoding(false));
            if(violations.Count>0)
            {
                // 検査に通らなかった出力を配布物として残さない。
                File.Delete(packagePath);
                File.Delete(demosPath);
                throw new InvalidOperationException(
                    $"Distribution check failed: {violations.Count} violation(s). First: "+
                    violations[0]+". See "+reportPath);
            }

            var manifest=new PackageManifest
            {
                productVersion=ProductVersion,
                unityVersion=Application.unityVersion,
                packageSha256=ComputeHash(packagePath),
                demosSha256=ComputeHash(demosPath),
                packageBytes=packageBytes,
                demosBytes=demosBytes,
                packageFiles=package.Concat(samples).Select(entry=>entry.Target).OrderBy(path=>path,StringComparer.Ordinal).ToArray(),
                demoFiles=demos.Select(entry=>entry.Target).OrderBy(path=>path,StringComparer.Ordinal).ToArray(),
            };
            File.WriteAllText(
                Path.Combine(outputDirectory,"Omni-"+ProductVersion+".package-manifest.json"),
                JsonUtility.ToJson(manifest,true)+"\n",new UTF8Encoding(false));
            return $"Omni distribution exported: package={packagePath} ({packageBytes} bytes, files={package.Count+samples.Count}, " +
                $"sha256={manifest.packageSha256}), demos={demosPath} ({demosBytes} bytes, files={demos.Count}, " +
                $"sha256={manifest.demosSha256})";
        }

        // ── 収録範囲 ──────────────────────────────────────────────

        private static List<Entry> CollectPackageEntries(string projectRoot)
        {
            var entries=new List<Entry>();
            var seen=new HashSet<string>(StringComparer.Ordinal);
            for(int index=0;index<s_ProductRoots.Length;index++)
            {
                string relative=s_ProductRoots[index];
                string root=DevelopmentSourceRoot+"/"+relative;
                if(!Directory.Exists(Path.Combine(projectRoot,root)))
                {
                    throw new DirectoryNotFoundException("Required product root is missing: "+root);
                }
                AddAncestorFolders(projectRoot,relative,entries,seen,PackagePathOf);
                CollectTree(projectRoot,root,entries,seen,PackagePathOf);
            }
            for(int index=0;index<s_ProductFiles.Length;index++)
            {
                AddFile(projectRoot,DevelopmentSourceRoot+"/"+s_ProductFiles[index],entries,seen,PackagePathOf);
            }
            for(int index=0;index<s_StandIns.Length;index++)
            {
                string product=s_StandIns[index][0];
                Entry entry=entries.FirstOrDefault(item=>item.SourceAssetPath==product);
                string standIn=Path.Combine(projectRoot,s_StandIns[index][1]);
                if(entry==null||!File.Exists(standIn))
                {
                    throw new FileNotFoundException(
                        "Stand-in scene is missing (run build-package-sample-scenes): "+s_StandIns[index][1]);
                }
                entry.SourceFullPath=standIn;
                entry.DependencyAssetPath=s_StandIns[index][1];
            }
            RemoveEmptyFolders(entries);
            return entries;
        }

        /// <summary>
        /// 中にファイルが無いフォルダは、tar に入らない（空のフォルダは保存できない）ので、.meta だけを持つと
        /// 取り込みのときに「フォルダが無い」と警告されます。書き出しから外します。
        /// </summary>
        private static void RemoveEmptyFolders(List<Entry> entries)
        {
            var folderHasFile=new HashSet<string>(StringComparer.Ordinal);
            foreach(Entry entry in entries.Where(item=>!item.IsFolder))
            {
                string path=entry.Target;
                int slash=path.LastIndexOf('/');
                while(slash>0)
                {
                    path=path.Substring(0,slash);
                    if(!folderHasFile.Add(path))
                    {
                        break;
                    }
                    slash=path.LastIndexOf('/');
                }
            }
            entries.RemoveAll(entry=>entry.IsFolder&&!folderHasFile.Contains(entry.Target));
        }

        /// <summary>UPM の Samples タブへ出す例（Samples~/&lt;名前&gt;）。</summary>
        private static List<Entry> CollectSampleEntries(string projectRoot)
        {
            var entries=new List<Entry>();
            for(int index=0;index<s_Samples.Length;index++)
            {
                string name=s_Samples[index][0];
                string source=s_Samples[index][1];
                if(!Directory.Exists(Path.Combine(projectRoot,source)))
                {
                    throw new DirectoryNotFoundException("Sample source is missing (run build-package-sample-scenes): "+source);
                }
                var seen=new HashSet<string>(StringComparer.Ordinal);
                CollectTree(projectRoot,source,entries,seen,
                    assetPath=>"Samples~/"+name+assetPath.Substring(source.Length));
            }
            RemoveEmptyFolders(entries);
            return entries;
        }

        private static List<Entry> CollectDemoEntries(string projectRoot)
        {
            var entries=new List<Entry>();
            var seen=new HashSet<string>(StringComparer.Ordinal);
            if(!Directory.Exists(Path.Combine(projectRoot,DemoSourceRoot)))
            {
                throw new DirectoryNotFoundException("Required demo root is missing: "+DemoSourceRoot);
            }
            CollectTree(projectRoot,DemoSourceRoot,entries,seen,DemoPathOf);
            return entries;
        }

        /// <summary>Assets/Omni/Core/X → package 内の X。</summary>
        private static string PackagePathOf(string assetPath)
        {
            return assetPath.Substring(DevelopmentSourceRoot.Length+1);
        }

        /// <summary>Assets/Omni/Demos/X → Assets/Samples/Omni/&lt;version&gt;/Demos/X。</summary>
        private static string DemoPathOf(string assetPath)
        {
            return assetPath.Length==DemoSourceRoot.Length
                ? DemoSampleRoot
                : DemoSampleRoot+assetPath.Substring(DemoSourceRoot.Length);
        }

        private static void AddAncestorFolders(
            string projectRoot,string relative,List<Entry> entries,HashSet<string> seen,Func<string,string> map)
        {
            string[] parts=relative.Split('/');
            string current=DevelopmentSourceRoot;
            for(int index=0;index<parts.Length-1;index++)
            {
                current+="/"+parts[index];
                AddFolder(projectRoot,current,entries,seen,map);
            }
        }

        private static void CollectTree(
            string projectRoot,string root,List<Entry> entries,HashSet<string> seen,Func<string,string> map)
        {
            AddFolder(projectRoot,root,entries,seen,map);
            string fullRoot=Path.Combine(projectRoot,root);
            foreach(string directory in Directory.GetDirectories(fullRoot,"*",SearchOption.AllDirectories))
            {
                AddFolder(projectRoot,ToAssetPath(projectRoot,directory),entries,seen,map);
            }
            foreach(string file in Directory.GetFiles(fullRoot,"*",SearchOption.AllDirectories))
            {
                // 保存の途中にUnityが作る一時ファイル(Scene~RF1234abcd.TMP)は、書き出しの間に消えるため含めない。
                bool saveTemporary=file.Contains("~RF",StringComparison.Ordinal)&&
                    file.EndsWith(".TMP",StringComparison.OrdinalIgnoreCase);
                if(file.EndsWith(".meta",StringComparison.OrdinalIgnoreCase)||saveTemporary)
                {
                    continue;
                }
                AddFile(projectRoot,ToAssetPath(projectRoot,file),entries,seen,map);
            }
        }

        private static void AddFolder(
            string projectRoot,string assetPath,List<Entry> entries,HashSet<string> seen,Func<string,string> map)
        {
            if(!seen.Add(assetPath))
            {
                return;
            }
            entries.Add(NewEntry(projectRoot,assetPath,true,map));
        }

        private static void AddFile(
            string projectRoot,string assetPath,List<Entry> entries,HashSet<string> seen,Func<string,string> map)
        {
            if(!File.Exists(Path.Combine(projectRoot,assetPath)))
            {
                throw new FileNotFoundException("Required product file is missing: "+assetPath);
            }
            if(!seen.Add(assetPath))
            {
                return;
            }
            entries.Add(NewEntry(projectRoot,assetPath,false,map));
        }

        internal static bool IsUnderHiddenFolder(string assetPath)
        {
            string[] parts=assetPath.Replace('\\','/').Split('/');
            for(int index=0;index<parts.Length-1;index++)
            {
                if(parts[index].EndsWith("~",StringComparison.Ordinal))
                {
                    return true;
                }
            }
            return parts.Length>0&&parts[parts.Length-1].EndsWith("~",StringComparison.Ordinal);
        }

        private static Entry NewEntry(string projectRoot,string assetPath,bool folder,Func<string,string> map)
        {
            string full=Path.Combine(projectRoot,assetPath);
            // 名前が ~ で終わるフォルダの中は Unity が取り込まない（.meta を持たない）ので、.meta 無しで収録します。
            string meta=IsUnderHiddenFolder(assetPath)?null:full+".meta";
            if(meta!=null&&!File.Exists(meta))
            {
                throw new FileNotFoundException("Missing .meta (open the project in Unity once): "+assetPath);
            }
            return new Entry
            {
                SourceAssetPath=assetPath,
                SourceFullPath=full,
                IsFolder=folder,
                Target=map(assetPath),
                MetaFullPath=meta,
            };
        }

        private static string ToAssetPath(string projectRoot,string fullPath)
        {
            string root=projectRoot.TrimEnd(Path.DirectorySeparatorChar,'/')+Path.DirectorySeparatorChar;
            return fullPath.Substring(root.Length).Replace('\\','/');
        }

        // ── 検査 ──────────────────────────────────────────────────

        private static void ValidateSecrets(string[] paths)
        {
            for(int index=0;index<paths.Length;index++)
            {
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
        }

        private static void ValidatePaths(string[] paths)
        {
            ValidateSecrets(paths);
            string[] denied=
            {
                "Assets/Omni/Development/","Assets/Radial/",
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

            }

            Require(paths,"Assets/Omni/Core/Runtime/Sharders/RadialCameraMotionVectors.shader");
            Require(paths,"Assets/Omni/Core/Third-Party Notices.txt");
            Require(paths,
                "Assets/Omni/Core/Documentation/Licenses/com.unity.render-pipelines.universal-LICENSE.md");
            Require(paths,"Assets/Omni/Core/Radial/Diagnostics/UnsupportedConversion.shader");
            // 無いと配布物ではどの変換も保証済みにならない（表が無い＝無効として読む）ので、書き出しで止める。
            Require(paths,DevelopmentSourceRoot+"/"+OmniConversionGuaranteeTable.RelativePath);
            Require(paths,"Assets/Omni/Core/Verification/Hub.unity");
            Require(paths,"Assets/Omni/Core/Verification/Functions/FunctionsVerification.unity");
            Require(paths,"Assets/Omni/Demos/EarthToMoon/EarthToMoon.unity");
        }

        /// <summary>
        /// 配布物が、本体（と、デモなら本体＋デモ）とpackageだけで閉じていることを確かめます。依存先がAssets内の
        /// 未収録の資産、未収録のassemblyへの参照のどれかなら違反です。本体がデモへ依存していても違反です
        /// （<paramref name="demoSet"/>がnullの本体側では、デモは未収録の扱いです）。
        /// </summary>
        private static List<string> CollectDependencyViolations(
            List<Entry> entries,HashSet<string> packageSet,HashSet<string> demoSet,string label)
        {
            var allowed=new HashSet<string>(packageSet,StringComparer.Ordinal);
            if(demoSet!=null)
            {
                allowed.UnionWith(demoSet);
            }
            var violations=new List<string>();
            foreach(Entry entry in entries)
            {
                if(entry.IsFolder)
                {
                    continue;
                }
                string path=entry.DependencyAssetPath??entry.SourceAssetPath;
                foreach(string dependency in AssetDatabase.GetDependencies(path,true))
                {
                    if(!IsShippedOrPackageAsset(dependency,allowed))
                    {
                        violations.Add($"Unshipped dependency ({label}): "+path+" -> "+dependency);
                    }
                }
                if(path.EndsWith(".asmdef",StringComparison.OrdinalIgnoreCase))
                {
                    foreach(string reference in ReadAssemblyReferences(File.ReadAllText(entry.SourceFullPath)))
                    {
                        string referencePath=ResolveAssemblyReference(reference);
                        if(!string.IsNullOrEmpty(referencePath)&&!IsShippedOrPackageAsset(referencePath,allowed))
                        {
                            violations.Add($"Unshipped assembly reference ({label}): "+path+" -> "+reference+
                                " ("+referencePath+")");
                        }
                    }
                }
            }
            return violations;
        }

        /// <summary>取り込んだ package のサンプル（<c>Samples~</c>）や TMP Essentials と同じ GUID の資産は、複製なので違反です。</summary>
        private static List<string> CollectImportedSampleViolations(string[] paths)
        {
            var violations=new List<string>();
            HashSet<string> importedGuids=CollectImportedSampleGuids();
            foreach(string path in paths)
            {
                string guid=AssetDatabase.AssetPathToGUID(path);
                if(!string.IsNullOrEmpty(guid)&&importedGuids.Contains(guid))
                {
                    violations.Add("Imported sample asset (same GUID as package sample/TMP Essentials): "+path);
                }
            }
            return violations;
        }

        // ── 本文の読み替え ─────────────────────────────────────────

        /// <summary>
        /// 開発プロジェクトの配置を書いた本文を、配布先の配置へ読み替えます。<c>Assets/Omni/Demos</c> はデモの取り込み先へ、
        /// それ以外の <c>Assets/Omni/Core</c> は package へ変えます。C# の本体は場所に依存しない書き方に直してあるので、
        /// 本体の C# と翻訳カタログは触りません（msgid が変わるため）。
        /// </summary>
        internal static string RewriteDevelopmentPaths(string text)
        {
            return text
                .Replace(DemoSourceRoot,DemoSampleRoot)
                .Replace(DevelopmentSourceRoot,PackageAssetRoot);
        }

        private static bool ShouldRewrite(string targetPath,bool demo)
        {
            string extension=Path.GetExtension(targetPath);
            if(Array.FindIndex(s_TextExtensions,
                   candidate=>candidate.Equals(extension,StringComparison.OrdinalIgnoreCase))<0)
            {
                return false;
            }
            if(demo)
            {
                return true;
            }
            // 本体: 文書、保存された資産パス（Scene／資産の YAML）、第三者表示だけ。ソースは直書きを持たない。
            return !extension.Equals(".cs",StringComparison.OrdinalIgnoreCase)&&
                   !extension.Equals(".asmdef",StringComparison.OrdinalIgnoreCase)&&
                   !extension.Equals(".shader",StringComparison.OrdinalIgnoreCase)&&
                   !extension.Equals(".hlsl",StringComparison.OrdinalIgnoreCase)&&
                   !extension.Equals(".cginc",StringComparison.OrdinalIgnoreCase)&&
                   !extension.Equals(".compute",StringComparison.OrdinalIgnoreCase)&&
                   !extension.Equals(".json",StringComparison.OrdinalIgnoreCase);
        }

        private const long RewriteSizeLimit=64L*1024*1024;

        /// <summary>
        /// 書き出す本文を返します。読み替えが要らないとき、または大きすぎる／バイナリのときは null（元ファイルをそのまま書く）です。
        /// 読み替えた本文は個人名・利用者のフォルダの検査も受けます。
        /// </summary>
        private static byte[] RewrittenContent(Entry entry,bool demo,List<string> violations)
        {
            if(entry.IsFolder)
            {
                return null;
            }
            var info=new FileInfo(entry.SourceFullPath);
            if(info.Length==0||info.Length>RewriteSizeLimit||!IsLikelyText(entry.Target))
            {
                return null;
            }
            byte[] raw=File.ReadAllBytes(entry.SourceFullPath);
            if(Array.IndexOf(raw,(byte)0)>=0)
            {
                return null;
            }
            string text=Encoding.UTF8.GetString(raw);
            string rewritten=ShouldRewrite(entry.Target,demo)?RewriteDevelopmentPaths(text):text;
            for(int index=0;index<s_PersonalMarkers.Length;index++)
            {
                if(rewritten.IndexOf(s_PersonalMarkers[index],StringComparison.Ordinal)>=0)
                {
                    violations.Add("Personal name or user folder in shipped text: "+entry.SourceAssetPath+
                        " ('"+s_PersonalMarkers[index]+"')");
                }
            }
            if(string.Equals(rewritten,text,StringComparison.Ordinal))
            {
                return null;
            }
            // BOM を持つ元ファイルは BOM を保つ。
            bool bom=raw.Length>=3&&raw[0]==0xEF&&raw[1]==0xBB&&raw[2]==0xBF;
            byte[] body=new UTF8Encoding(false).GetBytes(rewritten);
            if(!bom)
            {
                return body;
            }
            var withBom=new byte[body.Length+3];
            withBom[0]=0xEF;
            withBom[1]=0xBB;
            withBom[2]=0xBF;
            Buffer.BlockCopy(body,0,withBom,3,body.Length);
            return withBom;
        }

        private static bool IsLikelyText(string targetPath)
        {
            string extension=Path.GetExtension(targetPath);
            return Array.FindIndex(s_TextExtensions,
                candidate=>candidate.Equals(extension,StringComparison.OrdinalIgnoreCase))>=0;
        }

        // ── 書き出し ──────────────────────────────────────────────

        private static void WritePackageTgz(List<Entry> entries,string outputPath,List<string> violations)
        {
            using(FileStream file=File.Create(outputPath))
            using(var gzip=new GZipStream(file,System.IO.Compression.CompressionLevel.Optimal))
            {
                var tar=new TarWriter(gzip);
                foreach(Entry entry in entries.OrderBy(item=>item.Target,StringComparer.Ordinal))
                {
                    string name="package/"+entry.Target;
                    if(!entry.IsFolder)
                    {
                        byte[] rewritten=RewrittenContent(entry,false,violations);
                        if(rewritten!=null)
                        {
                            tar.AddFile(name,rewritten);
                        }
                        else
                        {
                            tar.AddFile(name,entry.SourceFullPath);
                        }
                    }
                    if(entry.MetaFullPath!=null)
                    {
                        tar.AddFile(name+".meta",entry.MetaFullPath);
                    }
                }
                AddGeneratedPackageFiles(tar);
                tar.Finish();
            }
        }

        private static void AddGeneratedPackageFiles(TarWriter tar)
        {
            tar.AddFile("package/package.json",Encoding.UTF8.GetBytes(BuildPackageJson()));
            tar.AddFile("package/package.json.meta",Encoding.ASCII.GetBytes(BuildFileMeta("package.json")));
            // リポジトリ直下の LICENSE.md と CHANGELOG.md を、Packaging/build_packages.py（common_files）と同じく、パッケージの直下へ入れます。
            string projectRoot=Directory.GetParent(Application.dataPath)?.FullName;
            foreach(string name in new[]{"CHANGELOG.md","LICENSE.md"})
            {
                string path=projectRoot==null?null:Path.Combine(projectRoot,name);
                if(path!=null&&File.Exists(path))
                {
                    tar.AddFile("package/"+name,File.ReadAllBytes(path));
                    tar.AddFile("package/"+name+".meta",Encoding.ASCII.GetBytes(BuildFileMeta(name)));
                }
            }
        }

        internal static string BuildPackageJson()
        {
            var builder=new StringBuilder();
            builder.Append("{\n");
            builder.Append("  \"name\": \"").Append(OmniProductPaths.PackageName).Append("\",\n");
            builder.Append("  \"displayName\": \"Omni\",\n");
            builder.Append("  \"version\": \"").Append(ProductVersion).Append("\",\n");
            builder.Append("  \"unity\": \"6000.6\",\n");
            // Packaging/packages.json の license と同じ（LICENSE.md はパッケージの直下へ入れます）。
            builder.Append("  \"license\": \"SEE LICENSE IN LICENSE.md\",\n");
            builder.Append("  \"description\": \"Omni holds positions and orientations in Logical coordinates, from very small scales to astronomical ones, and projects them to finite display coordinates for the Scene View, Game View, Player and GPU.\",\n");
            builder.Append("  \"keywords\": [\"rendering\", \"large world\", \"logarithmic\", \"URP\"],\n");
            builder.Append("  \"dependencies\": {\n");
            for(int index=0;index<s_PackageDependencies.Length;index++)
            {
                builder.Append("    \"").Append(s_PackageDependencies[index][0]).Append("\": \"")
                    .Append(s_PackageDependencies[index][1]).Append('"')
                    .Append(index<s_PackageDependencies.Length-1?",\n":"\n");
            }
            builder.Append("  },\n");
            builder.Append("  \"samples\": [\n");
            for(int index=0;index<s_Samples.Length;index++)
            {
                builder.Append("    { \"displayName\": \"").Append(s_Samples[index][2])
                    .Append("\", \"description\": \"").Append(s_Samples[index][3])
                    .Append("\", \"path\": \"Samples~/").Append(s_Samples[index][0]).Append("\" }")
                    .Append(index<s_Samples.Length-1?",\n":"\n");
            }
            builder.Append("  ]\n");
            builder.Append("}\n");
            return builder.ToString();
        }

        /// <summary>生成するファイルの .meta（GUID はパスから決まるので、作り直しても変わりません）。</summary>
        internal static string BuildFileMeta(string relativePath)
        {
            using(MD5 md5=MD5.Create())
            {
                byte[] hash=md5.ComputeHash(Encoding.UTF8.GetBytes(OmniProductPaths.PackageName+"/"+relativePath));
                var guid=new StringBuilder(32);
                for(int index=0;index<hash.Length;index++)
                {
                    guid.Append(hash[index].ToString("x2"));
                }
                return "fileFormatVersion: 2\nguid: "+guid+"\nTextScriptImporter:\n  externalObjects: {}\n  userData: \n  assetBundleName: \n  assetBundleVariant: \n";
            }
        }

        private static void WriteDemosUnityPackage(List<Entry> entries,string outputPath,List<string> violations)
        {
            using(FileStream file=File.Create(outputPath))
            using(var gzip=new GZipStream(file,System.IO.Compression.CompressionLevel.Optimal))
            {
                var tar=new TarWriter(gzip);
                foreach(Entry entry in entries.OrderBy(item=>item.Target,StringComparer.Ordinal))
                {
                    if(entry.MetaFullPath==null)
                    {
                        throw new InvalidDataException(".unitypackage cannot contain a ~ folder: "+entry.SourceAssetPath);
                    }
                    string guid=ReadMetaGuid(entry.MetaFullPath);
                    if(guid==null)
                    {
                        throw new InvalidDataException("No guid in "+entry.MetaFullPath);
                    }
                    if(!entry.IsFolder)
                    {
                        byte[] rewritten=RewrittenContent(entry,true,violations);
                        if(rewritten!=null)
                        {
                            tar.AddFile(guid+"/asset",rewritten);
                        }
                        else
                        {
                            tar.AddFile(guid+"/asset",entry.SourceFullPath);
                        }
                    }
                    tar.AddFile(guid+"/asset.meta",entry.MetaFullPath);
                    tar.AddFile(guid+"/pathname",Encoding.UTF8.GetBytes(entry.Target));
                }
                tar.Finish();
            }
        }

        /// <summary>配布物の tar を、読み替えた本文と元ファイルの両方から書く最小の ustar 書き込みです。</summary>
        internal sealed class TarWriter
        {
            private readonly Stream m_Output;

            public TarWriter(Stream output)
            {
                m_Output=output;
            }

            public void AddFile(string name,byte[] content)
            {
                WriteHeader(name,content.Length);
                m_Output.Write(content,0,content.Length);
                Pad(content.Length);
            }

            public void AddFile(string name,string sourcePath)
            {
                var info=new FileInfo(sourcePath);
                WriteHeader(name,info.Length);
                using(FileStream source=File.OpenRead(sourcePath))
                {
                    source.CopyTo(m_Output);
                }
                Pad(info.Length);
            }

            public void Finish()
            {
                m_Output.Write(new byte[1024],0,1024);
            }

            private void Pad(long length)
            {
                int remainder=(int)(length%512);
                if(remainder!=0)
                {
                    m_Output.Write(new byte[512-remainder],0,512-remainder);
                }
            }

            private void WriteHeader(string name,long length)
            {
                SplitName(name,out string prefix,out string shortName);
                var header=new byte[512];
                WriteString(header,0,100,shortName);
                WriteString(header,100,8,"0000644\0");
                WriteString(header,108,8,"0000000\0");
                WriteString(header,116,8,"0000000\0");
                WriteString(header,124,12,Convert.ToString(length,8).PadLeft(11,'0')+"\0");
                WriteString(header,136,12,"00000000000\0");
                for(int index=148;index<156;index++)
                {
                    header[index]=(byte)' ';
                }
                header[156]=(byte)'0';
                WriteString(header,257,6,"ustar\0");
                WriteString(header,263,2,"00");
                WriteString(header,345,155,prefix);
                int checksum=0;
                for(int index=0;index<512;index++)
                {
                    checksum+=header[index];
                }
                WriteString(header,148,8,Convert.ToString(checksum,8).PadLeft(6,'0')+"\0 ");
                m_Output.Write(header,0,header.Length);
            }

            internal static void SplitName(string name,out string prefix,out string shortName)
            {
                byte[] bytes=Encoding.UTF8.GetBytes(name);
                if(bytes.Length<=100)
                {
                    prefix=string.Empty;
                    shortName=name;
                    return;
                }
                // 100 バイト以内の名前と 155 バイト以内の接頭辞に、'/' の位置で分ける。
                for(int index=name.Length-1;index>0;index--)
                {
                    if(name[index]!='/')
                    {
                        continue;
                    }
                    string left=name.Substring(0,index);
                    string right=name.Substring(index+1);
                    if(Encoding.UTF8.GetByteCount(left)<=155&&Encoding.UTF8.GetByteCount(right)<=100)
                    {
                        prefix=left;
                        shortName=right;
                        return;
                    }
                }
                throw new InvalidOperationException("Path is too long for a ustar archive: "+name);
            }

            private static void WriteString(byte[] header,int offset,int length,string value)
            {
                byte[] bytes=Encoding.UTF8.GetBytes(value);
                if(bytes.Length>length)
                {
                    throw new InvalidOperationException("tar field is too long: "+value);
                }
                Buffer.BlockCopy(bytes,0,header,offset,bytes.Length);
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
