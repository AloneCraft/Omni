using System;
using System.IO;

namespace Omni
{
    /// <summary>
    /// Omni本体の置き場所を1か所で解決します。開発プロジェクトでは<c>Assets/Omni</c>、利用者のプロジェクトでは
    /// UPMの<c>Packages/com.omni.rendering</c>です。本体の資産パスをコードや生成シェーダーへ書くときは、
    /// 文字列の直書きではなく<see cref="Combine"/>を通します。Playerでは資産パスを使わないので
    /// 開発時の値のままです。
    /// </summary>
    public static class OmniProductPaths
    {
        /// <summary>UPMとして配るときのパッケージ名です。</summary>
        public const string PackageName = "com.omni.rendering";

        /// <summary>開発プロジェクトでの本体の根です。</summary>
        public const string DevelopmentRoot = "Assets/Omni";

        private static string s_Root;
        private static string s_AbsoluteRoot;

        /// <summary>本体の根の資産パス（末尾の区切りなし）。</summary>
        public static string Root
        {
            get
            {
                if(s_Root==null)
                {
                    Resolve();
                }
                return s_Root;
            }
        }

        /// <summary>本体の根のファイルシステム上の絶対パス（区切りは<c>/</c>、末尾の区切りなし）。</summary>
        public static string AbsoluteRoot
        {
            get
            {
                if(s_AbsoluteRoot==null)
                {
                    Resolve();
                }
                return s_AbsoluteRoot;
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
        /// 開発プロジェクトの配置（<c>Assets/Omni/...</c>）で保存された資産パスを、現在の配置へ読み替えます。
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
        /// デモの置き場の資産パス（末尾の区切りなし）。開発プロジェクトでは<c>Assets/Omni/Demo</c>、利用者のプロジェクトでは
        /// デモのunitypackageの取り込み先<c>Assets/Samples/Omni/&lt;version&gt;/Demos</c>です。デモが無ければ、取り込み先の既定値を返します。
        /// </summary>
        public static string DemoRoot
        {
            get
            {
#if UNITY_EDITOR
                if(UnityEditor.AssetDatabase.IsValidFolder(DevelopmentRoot+"/Demo"))
                {
                    return DevelopmentRoot+"/Demo";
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

        private static void Resolve()
        {
            string root=DevelopmentRoot;
            string absolute=null;
#if UNITY_EDITOR
            try
            {
                var package=UnityEditor.PackageManager.PackageInfo.FindForAssembly(
                    typeof(OmniProductPaths).Assembly);
                if(package!=null&&string.Equals(package.name,PackageName,StringComparison.Ordinal))
                {
                    root=package.assetPath;
                    absolute=package.resolvedPath;
                }
            }
            catch(Exception)
            {
                // 解決できないときは開発プロジェクトの配置として扱う。
            }

            if(absolute==null)
            {
                absolute=Path.Combine(
                    Directory.GetParent(UnityEngine.Application.dataPath).FullName,root);
            }
            absolute=absolute.Replace('\\','/').TrimEnd('/');
#else
            absolute=root;
#endif
            s_Root=root;
            s_AbsoluteRoot=absolute;
        }
    }
}
