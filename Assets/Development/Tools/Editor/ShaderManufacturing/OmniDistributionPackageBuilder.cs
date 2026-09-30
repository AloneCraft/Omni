using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using Omni.Converter;
using UnityEditor;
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
            "Assets/Omni/Radial/Resources",
            "Assets/Omni/Radial/Universal Render Pipeline",
            "Assets/Omni/Radial/Hlsl",
            "Assets/Omni/Radial/VFX",
            "Assets/Omni/Localization",
            "Assets/Omni/Resources",
            "Assets/Omni/Runtime",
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
                if(paths[index].EndsWith(".asmdef",StringComparison.OrdinalIgnoreCase))
                {
                    string text=File.ReadAllText(Path.GetFullPath(paths[index]));
                    if(text.Contains("Omni.ShaderManufacturing"))
                    {
                        throw new InvalidOperationException(
                            "Product assembly references development manufacturing: "+paths[index]);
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
