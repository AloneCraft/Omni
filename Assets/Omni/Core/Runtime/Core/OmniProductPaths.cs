using System;
using System.IO;

namespace Omni
{
    /// <summary>
    /// Omni本体の置き場所を1か所で解決します。開発プロジェクトでは<c>Assets/Omni/Core</c>、利用者のプロジェクトでは
    /// UPMの<c>Packages/com.alonecraft.omni</c>です。本体の資産パスをコードや生成シェーダーへ書くときは、
    /// 文字列の直書きではなく<see cref="Combine"/>を通します。Playerでは資産パスを使わないので
    /// 開発時の値のままです。
    /// </summary>
    public static class OmniProductPaths
    {
        /// <summary>UPMとして配るときのパッケージ名です。</summary>
        public const string PackageName = "com.alonecraft.omni";

        /// <summary>開発プロジェクトでの本体の根です。</summary>
        public const string DevelopmentRoot = "Assets/Omni/Core";

        /// <summary>開発プロジェクトでのデモの置き場です（本体の兄弟フォルダ）。</summary>
        public const string DevelopmentDemoRoot = "Assets/Omni/Demos";

        // 確かに解決できたときだけ入れます。解決できなかった間は、呼ぶたびに解決し直します（誤った値を、ドメインが
        // 再読み込みされるまで固定しない）。
        private static string s_Root;
        private static string s_AbsoluteRoot;
#if UNITY_EDITOR
        private static bool s_WarnedUnresolved;
#endif

        /// <summary>本体の根の資産パス（末尾の区切りなし）。</summary>
        public static string Root
        {
            get
            {
                string root=s_Root;
                if(root==null)
                {
                    Resolve(out root,out _);
                }
                return root;
            }
        }

        /// <summary>本体の根のファイルシステム上の絶対パス（区切りは<c>/</c>、末尾の区切りなし）。</summary>
        public static string AbsoluteRoot
        {
            get
            {
                string absolute=s_AbsoluteRoot;
                if(absolute==null)
                {
                    Resolve(out _,out absolute);
                }
                return absolute;
            }
        }

        /// <summary>本体がUPMのpackageとして入っているならtrueです。</summary>
        public static bool IsPackage=>!string.Equals(Root,DevelopmentRoot,StringComparison.Ordinal);

        /// <summary>本体の根からの相対パス（<c>Runtime/Sharders/RadialInject.hlsl</c>など）を資産パスにします。</summary>
        public static string Combine(string relativePath)
        {
            if(string.IsNullOrEmpty(relativePath))
            {
                return Root;
            }
            return Root+"/"+relativePath.TrimStart('/');
        }

        /// <summary>本体の根からの相対パスをファイルシステム上の絶対パスにします。</summary>
        public static string CombineAbsolute(string relativePath)
        {
            if(string.IsNullOrEmpty(relativePath))
            {
                return AbsoluteRoot;
            }
            return AbsoluteRoot+"/"+relativePath.TrimStart('/');
        }

        /// <summary>
        /// 開発プロジェクトの配置（<c>Assets/Omni/Core/...</c>）で保存された資産パスを、現在の配置へ読み替えます。
        /// Sceneなどに保存された文字列のパスを、packageとして入った本体でも使えるようにします。
        /// 本体の下でないパスは、そのまま返します。
        /// </summary>
        public static string FromDevelopmentPath(string path)
        {
            if(string.IsNullOrEmpty(path)||!IsPackage)
            {
                return path;
            }
            string normalized=path.Replace('\\','/');
            if(normalized.Length>DevelopmentRoot.Length&&
               normalized.StartsWith(DevelopmentRoot,StringComparison.Ordinal)&&
               normalized[DevelopmentRoot.Length]=='/')
            {
                return Root+normalized.Substring(DevelopmentRoot.Length);
            }
            return path;
        }

        /// <summary>
        /// デモの置き場の資産パス（末尾の区切りなし）。開発プロジェクトでは<c>Assets/Omni/Demos</c>、利用者のプロジェクトでは
        /// デモのunitypackageの取り込み先<c>Assets/Samples/Omni/&lt;version&gt;/Demos</c>です。デモが無ければ、取り込み先の既定値を返します。
        /// </summary>
        public static string DemoRoot
        {
            get
            {
#if UNITY_EDITOR
                if(UnityEditor.AssetDatabase.IsValidFolder(DevelopmentDemoRoot))
                {
                    return DevelopmentDemoRoot;
                }
                const string samples="Assets/Samples/Omni";
                if(UnityEditor.AssetDatabase.IsValidFolder(samples))
                {
                    string best=null;
                    foreach(string versionFolder in UnityEditor.AssetDatabase.GetSubFolders(samples))
                    {
                        string candidate=versionFolder+"/Demos";
                        if(UnityEditor.AssetDatabase.IsValidFolder(candidate)&&
                           (best==null||string.CompareOrdinal(candidate,best)>0))
                        {
                            best=candidate;
                        }
                    }
                    if(best!=null)
                    {
                        return best;
                    }
                }
#endif
                return DefaultDemoRoot;
            }
        }

        /// <summary>デモのunitypackageの既定の取り込み先です。</summary>
        public const string DefaultDemoRoot="Assets/Samples/Omni/0.1.0/Demos";

        /// <summary>デモの置き場からの相対パス（<c>EarthToMoon/EarthToMoon.unity</c>など）を資産パスにします。</summary>
        public static string DemoPath(string relativePath)
        {
            return DemoRoot+"/"+relativePath.TrimStart('/');
        }

        /// <summary>資産パスがデモの置き場の下なら true です。</summary>
        public static bool IsDemoPath(string assetPath)
        {
            if(string.IsNullOrEmpty(assetPath))
            {
                return false;
            }
            string normalized=assetPath.Replace('\\','/');
            string root=DemoRoot;
            return normalized.Length>root.Length&&
                normalized.StartsWith(root,StringComparison.OrdinalIgnoreCase)&&
                normalized[root.Length]=='/';
        }

        /// <summary>本体の根の下にある資産パスを、ファイルシステム上の絶対パスにします。</summary>
        public static string ToAbsolute(string assetPath)
        {
            string normalized=assetPath.Replace('\\','/');
            if(normalized.Length>Root.Length&&
               normalized.StartsWith(Root,StringComparison.OrdinalIgnoreCase)&&
               normalized[Root.Length]=='/')
            {
                return AbsoluteRoot+normalized.Substring(Root.Length);
            }
            throw new ArgumentException("Not under the Omni product root: "+assetPath,nameof(assetPath));
        }

        /// <summary>
        /// 資産パスが本体の根の下（<paramref name="relativeFolder"/>の下）にあるかを返します。
        /// <paramref name="relativeFolder"/>が空なら本体全体です。
        /// </summary>
        public static bool IsUnder(string assetPath,string relativeFolder="")
        {
            if(string.IsNullOrEmpty(assetPath))
            {
                return false;
            }
            string prefix=string.IsNullOrEmpty(relativeFolder)?Root:Combine(relativeFolder);
            string normalized=assetPath.Replace('\\','/');
            return normalized.Length>prefix.Length&&
                normalized.StartsWith(prefix,StringComparison.OrdinalIgnoreCase)&&
                normalized[prefix.Length]=='/';
        }

        /// <summary>
        /// 本体の置き場所を解決します。確かに解決できたときだけ値を保持します。解決できなかったときは、暫定の値（Package Manager が
        /// 資産パスを答えていればそれ、無ければ開発プロジェクトの配置）を返しますが保持せず、次の呼び出しでもう一度解決します。ドメインの再読み込みの直後は、Package Manager が
        /// まだ答えられないことがあり、そのとき<c>Assets/Omni/Core</c>へ固定すると、packageで入れた本体の保証表や生成Shaderの
        /// includeパスが見つからなくなります（取り込み試験で、VFXのSceneの切替の途中のドメイン再読み込みの後に再現）。
        /// </summary>
        private static void Resolve(out string root,out string absolute)
        {
#if UNITY_EDITOR
            string packageRoot=null;
            string packageAbsolute=null;
            try
            {
                var package=UnityEditor.PackageManager.PackageInfo.FindForAssembly(
                    typeof(OmniProductPaths).Assembly);
                if(package==null||!string.Equals(package.name,PackageName,StringComparison.Ordinal))
                {
                    package=UnityEditor.PackageManager.PackageInfo.FindForPackageName(PackageName);
                }
                if(package!=null&&string.Equals(package.name,PackageName,StringComparison.Ordinal))
                {
                    packageRoot=package.assetPath;
                    packageAbsolute=package.resolvedPath;
                }
            }
            catch(Exception)
            {
                // Package Managerが答えられない。ファイルの有無で決める。
            }

            string projectRoot;
            try
            {
                projectRoot=Directory.GetParent(UnityEngine.Application.dataPath).FullName;
            }
            catch(Exception)
            {
                projectRoot=Directory.GetCurrentDirectory();
            }
            projectRoot=projectRoot.Replace('\\','/').TrimEnd('/');

            RootResolution resolution=Decide(packageRoot,packageAbsolute,projectRoot,File.Exists,FindDirectories);
            root=resolution.Root;
            absolute=resolution.AbsoluteRoot;
            if(resolution.Definitive)
            {
                s_AbsoluteRoot=absolute;
                s_Root=root;
            }
            else if(!s_WarnedUnresolved)
            {
                s_WarnedUnresolved=true;
                UnityEngine.Debug.LogWarning("[Omni] Could not locate the Omni product folder yet (Package Manager is not ready and "+
                    "Assets/Omni/Core does not exist). Using "+root+" for now and resolving again on the next access.");
            }
#else
            root=DevelopmentRoot;
            absolute=root;
            s_AbsoluteRoot=absolute;
            s_Root=root;
#endif
        }

        internal readonly struct RootResolution
        {
            public readonly string Root;
            public readonly string AbsoluteRoot;
            /// <summary>
            /// 確かに解決できたときtrue。falseのときは暫定の値で、保持してはなりません（Package Managerが資産パスを答えていれば
            /// Rootはその資産パスで、AbsoluteRootは実在しないことがある。答えていなければ開発プロジェクトの配置）。
            /// 呼び出し元がstatic readonlyで<c>Combine</c>を呼ぶと、その暫定値が固定されるので、使うたびに評価する。
            /// </summary>
            public readonly bool Definitive;
            public readonly string Source;

            public RootResolution(string root,string absoluteRoot,bool definitive,string source)
            {
                Root=root;
                AbsoluteRoot=absoluteRoot;
                Definitive=definitive;
                Source=source;
            }
        }

        /// <summary>
        /// 本体の根を決めます。Package Managerの答え（無ければnull）が、実在するフォルダ（<c>package.json</c>がある）を指すならそれ、
        /// 無ければファイルの有無の順です: 開発プロジェクトの本体のファイルがある、packageを埋め込んである、
        /// Library/PackageCacheに1つだけある。どれでもなければ、解決できていません。
        /// 実在を確かめるのは、Package Managerが資産パス（<c>Packages/com.alonecraft.omni</c>）だけを答えてフォルダを空で返すことがあるためです
        /// （取り込み試験p3cで、VFXのSceneの切替の後に再現）。注意: UnityのEditorの<c>System.IO</c>は<c>プロジェクト/Packages/&lt;名前&gt;</c>を
        /// 仮想パスとして解決するので、<c>File.Exists</c>はOSに実体が無くても通り、そのとき確定する絶対パスはEditorの中のIOでは使えます
        /// （OSやほかのツールには実在しない）。
        /// </summary>
        internal static RootResolution Decide(string packageAssetPath,string packageResolvedPath,string projectRoot,
            Func<string,bool> fileExists,Func<string,string,string[]> findDirectories)
        {
            string packageRoot="Packages/"+PackageName;
            if(!string.IsNullOrEmpty(packageAssetPath))
            {
                packageRoot=packageAssetPath;
                if(!string.IsNullOrEmpty(packageResolvedPath))
                {
                    string resolved=packageResolvedPath.Replace('\\','/').TrimEnd('/');
                    if(fileExists(resolved+"/package.json"))
                    {
                        return new RootResolution(packageAssetPath,resolved,true,"PackageManager");
                    }
                }
            }

            string developmentAbsolute=projectRoot+"/"+DevelopmentRoot;
            if(fileExists(developmentAbsolute+"/Runtime/Core/OmniProductPaths.cs"))
            {
                return new RootResolution(DevelopmentRoot,developmentAbsolute,true,"development");
            }

            string embedded=projectRoot+"/"+packageRoot;
            if(fileExists(embedded+"/package.json"))
            {
                return new RootResolution(packageRoot,embedded,true,"embedded");
            }

            string[] cached=findDirectories(projectRoot+"/Library/PackageCache",PackageName+"@*");
            if(cached!=null&&cached.Length==1)
            {
                string directory=cached[0].Replace('\\','/').TrimEnd('/');
                if(fileExists(directory+"/package.json"))
                {
                    return new RootResolution(packageRoot,directory,true,"PackageCache");
                }
            }

            // 解決できていない。資産パスはPackage Managerが答えていればそれが正しいので、根はそれを返す（保持はしない）。
            if(!string.IsNullOrEmpty(packageAssetPath))
            {
                return new RootResolution(packageAssetPath,projectRoot+"/"+packageAssetPath,false,"unresolved");
            }

            return new RootResolution(DevelopmentRoot,developmentAbsolute,false,"unresolved");
        }

#if UNITY_EDITOR
        private static string[] FindDirectories(string parent,string pattern)
        {
            return Directory.Exists(parent)?Directory.GetDirectories(parent,pattern):Array.Empty<string>();
        }
#endif
    }
}
