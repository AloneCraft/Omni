using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using Omni.Converter;
using UnityEditor;
using UnityEditor.PackageManager;
using UnityEngine;
using UnityEngine.Rendering;

namespace Omni.Editor.Manager
{
    /// <summary>
    /// 標準URP Shaderを開発環境で生成、検証し、製品カタログへ固定します。
    /// 利用者環境のImport、起動、Play、Buildから呼ばれる入口は持ちません。
    /// </summary>
    public static class OmniStandardUrpShaderManufacturer
    {
        public const string GeneratorVersion="standard-urp-catalog-v3";
        public const string ManifestPath=
            OmniGeneratedAssetPaths.ProductUniversalRenderPipelineRoot+
            "/StandardUrp.manifest.json";

        [Serializable]
        private sealed class Manifest
        {
            public string productVersion;
            public string unityVersion;
            public string urpVersion;
            public string generatorVersion;
            public ManifestEntry[] entries;
            public ManifestEntry[] rendererResources;
            public ManifestEntry[] hlsl;
        }

        [Serializable]
        private sealed class ManifestEntry
        {
            public string sourcePath;
            public string sourceGuid;
            public long sourceLocalId;
            public string sourcePackage;
            public string sourceVersion;
            public string inputHash;
            public string outputPath;
            public string outputHash;
            public string shaderName;
            public string[] capabilities;
            public string license;
            public string classification;
            public string conversionReason;
        }

        /// <summary>生成、コンパイル検査、カタログ固定を1回の製造工程として実行します。</summary>
        [MenuItem("Window/Omni Development/Manufacture Standard URP Shaders")]
        public static void ManufactureMenu()
        {
            if(!TryManufacture(out string report))
            {
                Debug.LogError(report);
                return;
            }
            Debug.Log(report);
        }

        /// <summary>成功時だけカタログと決定的manifestを更新します。</summary>
        public static bool TryManufacture(out string report)
        {
            if(!OmniRadialProductLayoutMigration.TryMigrate(out string migrationError))
            {
                report="[OmniStandardUrpManufacturer] 製品資産移行に失敗しました。 "+
                    migrationError;
                return false;
            }

            (int generated,int skipped,List<string> failed)=
                OmniSrpShaderBatchGenerator.GenerateAll();
            if(failed.Count>0||skipped>0)
            {
                report="[OmniStandardUrpManufacturer] 生成に失敗しました。"+
                    $" generated={generated},skipped={skipped},failed="+
                    string.Join(" | ",failed);
                return false;
            }

            if(!Omni.Editor.Build.OmniRenderer2DResourceAdapter.TryInstall(
                    out string renderer2DError))
            {
                report="[OmniStandardUrpManufacturer] Renderer2D接続に失敗しました。 "+
                    renderer2DError;
                return false;
            }
            if(!Omni.Editor.Build.OmniSsaoResourceAdapter.TryInstall(
                    out string ssaoError))
            {
                report="[OmniStandardUrpManufacturer] SSAO接続に失敗しました。 "+
                    ssaoError;
                return false;
            }

            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
            List<string> sourcePaths=CollectSourcePaths();
            var catalogEntries=new List<OmniShaderCatalog.Entry>(sourcePaths.Count);
            var manifestEntries=new List<ManifestEntry>(sourcePaths.Count);
            var errors=new List<string>();
            string urpVersion=string.Empty;

            for(int index=0;index<sourcePaths.Count;index++)
            {
                string sourcePath=sourcePaths[index];
                string outputPath=OmniShaderGenerator.GetProductStandardOutputPath(sourcePath);
                Shader source=AssetDatabase.LoadAssetAtPath<Shader>(sourcePath);
                Shader output=AssetDatabase.LoadAssetAtPath<Shader>(outputPath);
                if(source==null||output==null)
                {
                    errors.Add(sourcePath+": source or output asset is missing");
                    continue;
                }
                if(ShaderUtil.ShaderHasError(output))
                {
                    errors.Add(outputPath+": Shader compile error");
                    continue;
                }

                UnityEditor.PackageManager.PackageInfo package=
                    UnityEditor.PackageManager.PackageInfo.FindForAssetPath(sourcePath);
                string packageName=package?.name??string.Empty;
                string packageVersion=package?.version??string.Empty;
                if(packageName=="com.unity.render-pipelines.universal")
                {
                    urpVersion=packageVersion;
                }

                AssetDatabase.TryGetGUIDAndLocalFileIdentifier(
                    source,out string sourceGuid,out long sourceLocalId);
                string inputHash=ComputeDependencyHash(sourcePath);
                string outputHash=ComputeFileHash(outputPath);
                string[] capabilities=CollectCapabilities(output);
                var catalogEntry=new OmniShaderCatalog.Entry();
                catalogEntry.SetManufacturedData(
                    source,output,packageName,packageVersion,sourcePath,sourceGuid,
                    sourceLocalId,inputHash,outputHash,GeneratorVersion,
                    "Unity Companion License",capabilities);
                catalogEntries.Add(catalogEntry);
                manifestEntries.Add(new ManifestEntry
                {
                    sourcePath=sourcePath,
                    sourceGuid=sourceGuid,
                    sourceLocalId=sourceLocalId,
                    sourcePackage=packageName,
                    sourceVersion=packageVersion,
                    inputHash=inputHash,
                    outputPath=outputPath,
                    outputHash=outputHash,
                    shaderName=output.name,
                    capabilities=capabilities,
                    license="Unity Companion License",
                    classification="MaterialConversion",
                    conversionReason="Radial position, logarithmic depth, lighting and picking",
                });
            }

            var rendererResourceEntries=new List<ManifestEntry>();
            foreach(string sourcePath in
                    OmniSrpShaderBatchGenerator.ProductRenderer2DSourcePaths)
            {
                string outputPath=OmniShaderGenerator.GetProductStandardOutputPath(sourcePath);
                Shader source=AssetDatabase.LoadAssetAtPath<Shader>(sourcePath);
                Shader output=AssetDatabase.LoadAssetAtPath<Shader>(outputPath);
                if(source==null||output==null||ShaderUtil.ShaderHasError(output))
                {
                    errors.Add(outputPath+": Renderer2D product Shader is missing or invalid");
                    continue;
                }
                AssetDatabase.TryGetGUIDAndLocalFileIdentifier(
                    source,out string sourceGuid,out long sourceLocalId);
                rendererResourceEntries.Add(new ManifestEntry
                {
                    sourcePath=sourcePath,
                    sourceGuid=sourceGuid,
                    sourceLocalId=sourceLocalId,
                    sourcePackage="com.unity.render-pipelines.universal",
                    sourceVersion=
                        Omni.Editor.Build.OmniRenderer2DResourceAdapter.SupportedUrpVersion,
                    inputHash=ComputeDependencyHash(sourcePath),
                    outputPath=outputPath,
                    outputHash=ComputeFileHash(outputPath),
                    shaderName=output.name,
                    capabilities=CollectCapabilities(output),
                    license="Unity Companion License",
                    classification="RendererInternal",
                    conversionReason="Renderer2D light, mask, shadow or flattening projection",
                });
            }
            string ssaoSourcePath=OmniShaderGenerator.ProductSsaoShaderSourcePath;
            string ssaoOutputPath=OmniShaderGenerator.ProductSsaoShaderOutputPath;
            Shader ssaoSource=AssetDatabase.LoadAssetAtPath<Shader>(ssaoSourcePath);
            Shader ssaoOutput=AssetDatabase.LoadAssetAtPath<Shader>(ssaoOutputPath);
            if(ssaoSource==null||ssaoOutput==null||ShaderUtil.ShaderHasError(ssaoOutput))
            {
                errors.Add(ssaoOutputPath+": SSAO product Shader is missing or invalid");
            }
            else
            {
                AssetDatabase.TryGetGUIDAndLocalFileIdentifier(
                    ssaoSource,out string ssaoSourceGuid,out long ssaoSourceLocalId);
                rendererResourceEntries.Add(new ManifestEntry
                {
                    sourcePath=ssaoSourcePath,
                    sourceGuid=ssaoSourceGuid,
                    sourceLocalId=ssaoSourceLocalId,
                    sourcePackage="com.unity.render-pipelines.universal",
                    sourceVersion=Omni.Editor.Build.OmniSsaoResourceAdapter.SupportedUrpVersion,
                    inputHash=ComputeDependencyHash(ssaoSourcePath),
                    outputPath=ssaoOutputPath,
                    outputHash=ComputeFileHash(ssaoOutputPath),
                    shaderName=ssaoOutput.name,
                    capabilities=CollectCapabilities(ssaoOutput),
                    license="Unity Companion License",
                    classification="RendererInternal",
                    conversionReason="Radial physical SSAO depth reconstruction and sample reprojection",
                });
            }
            List<ManifestEntry> hlslEntries=CollectHlslManifestEntries(errors);

            Shader cameraMotion=AssetDatabase.LoadAssetAtPath<Shader>(
                "Assets/Omni/Runtime/Sharders/RadialCameraMotionVectors.shader");
            if(cameraMotion==null||ShaderUtil.ShaderHasError(cameraMotion))
            {
                errors.Add("RadialCameraMotionVectors.shader is missing or has compile errors");
            }
            if(errors.Count>0)
            {
                report="[OmniStandardUrpManufacturer] 検証に失敗しました。\n"+
                    string.Join("\n",errors);
                return false;
            }

            EnsureParentFolder(OmniGeneratedAssetPaths.ProductShaderCatalogPath);
            OmniShaderCatalog catalog=AssetDatabase.LoadAssetAtPath<OmniShaderCatalog>(
                OmniGeneratedAssetPaths.ProductShaderCatalogPath);
            if(catalog==null)
            {
                catalog=ScriptableObject.CreateInstance<OmniShaderCatalog>();
                AssetDatabase.CreateAsset(
                    catalog,OmniGeneratedAssetPaths.ProductShaderCatalogPath);
            }
            catalog.ReplaceManufacturedEntries(
                "0.1.0",Application.unityVersion,urpVersion,catalogEntries);
            EditorUtility.SetDirty(catalog);
            // Importing the JSON manifest may refresh assets and reload the catalog.
            // Persist the ordered catalog first so the original 17 module identities
            // remain stable and the five 2D entries stay in their appended group.
            AssetDatabase.SaveAssets();

            var manifest=new Manifest
            {
                productVersion="0.1.0",
                unityVersion=Application.unityVersion,
                urpVersion=urpVersion,
                generatorVersion=GeneratorVersion,
                entries=manifestEntries.ToArray(),
                rendererResources=rendererResourceEntries.ToArray(),
                hlsl=hlslEntries.ToArray(),
            };
            EnsureParentFolder(ManifestPath);
            WriteGeneratedText(
                Path.GetFullPath(ManifestPath),JsonUtility.ToJson(manifest,true)+"\n");
            AssetDatabase.ImportAsset(ManifestPath,ImportAssetOptions.ForceSynchronousImport);
            AssetDatabase.SaveAssets();
            report="[OmniStandardUrpManufacturer] 製造と検証に成功しました。"+
                $" shaders={catalogEntries.Count},cameraMotion=1,catalog="+
                OmniGeneratedAssetPaths.ProductShaderCatalogPath;
            return true;
        }

        private static List<string> CollectSourcePaths()
        {
            var paths=new HashSet<string>(StringComparer.Ordinal);
            foreach(string path in OmniSrpShaderBatchGenerator.ProductStandardSourcePaths)
            {
                paths.Add(path);
            }
            foreach(string path in OmniTerrainShaderClosureGenerator.ProductStandardSourcePaths)
            {
                paths.Add(path);
            }
            // Keep the original 17 verification modules stable, then append the
            // five Renderer2D material shaders as a separately countable group.
            return paths
                .OrderBy(path=>
                    path.IndexOf("/Shaders/2D/",StringComparison.Ordinal)>=0?1:0)
                .ThenBy(path=>path,StringComparer.Ordinal)
                .ToList();
        }

        private static string[] CollectCapabilities(Shader shader)
        {
            var result=new SortedSet<string>(StringComparer.Ordinal);
            ShaderData data=ShaderUtil.GetShaderData(shader);
            var lightModeTag=new ShaderTagId("LightMode");
            for(int subShaderIndex=0;
                subShaderIndex<data.SubshaderCount;
                subShaderIndex++)
            {
                ShaderData.Subshader subShader=data.GetSubshader(subShaderIndex);
                for(int passIndex=0;passIndex<subShader.PassCount;passIndex++)
                {
                    ShaderData.Pass pass=subShader.GetPass(passIndex);
                    string lightMode=pass.FindTagValue(lightModeTag).name;
                    if(!string.IsNullOrEmpty(lightMode))
                    {
                        result.Add(lightMode);
                        result.Add("LightMode:"+lightMode);
                    }
                    if(!string.IsNullOrEmpty(pass.Name))
                    {
                        result.Add("Pass:"+pass.Name);
                    }
                }
            }
            return result.ToArray();
        }

        private static List<ManifestEntry> CollectHlslManifestEntries(
            List<string> errors)
        {
            string root=OmniGeneratedAssetPaths.ProductHlslRoot;
            string fullRoot=Path.GetFullPath(root);
            var entries=new List<ManifestEntry>();
            if(!Directory.Exists(fullRoot))
            {
                errors.Add("Product HLSL root is missing: "+root);
                return entries;
            }
            foreach(string fullOutput in Directory.EnumerateFiles(
                        fullRoot,"*.hlsl",SearchOption.AllDirectories)
                    .OrderBy(path=>path,StringComparer.Ordinal))
            {
                string outputPath=fullOutput
                    .Substring(Path.GetFullPath(".").Length)
                    .TrimStart(Path.DirectorySeparatorChar,Path.AltDirectorySeparatorChar)
                    .Replace(Path.DirectorySeparatorChar,'/');
                string relative=outputPath.Substring(root.Length+1);
                string sourcePath=relative;
                if(!File.Exists(Path.GetFullPath(sourcePath)))
                {
                    errors.Add(outputPath+": source HLSL is missing: "+sourcePath);
                    continue;
                }
                string sourceGuid=AssetDatabase.AssetPathToGUID(sourcePath);
                UnityEditor.PackageManager.PackageInfo package=
                    UnityEditor.PackageManager.PackageInfo.FindForAssetPath(sourcePath);
                entries.Add(new ManifestEntry
                {
                    sourcePath=sourcePath,
                    sourceGuid=sourceGuid,
                    sourceLocalId=0,
                    sourcePackage=package?.name??string.Empty,
                    sourceVersion=package?.version??string.Empty,
                    inputHash=ComputeFileHash(sourcePath),
                    outputPath=outputPath,
                    outputHash=ComputeFileHash(outputPath),
                    shaderName=string.Empty,
                    capabilities=Array.Empty<string>(),
                    license="Unity Companion License",
                    classification="ModifiedDependency",
                    conversionReason=
                        "Radial position, logarithmic depth or physical lighting dependency",
                });
            }
            return entries;
        }

        private static string ComputeDependencyHash(string sourcePath)
        {
            string[] dependencies=AssetDatabase.GetDependencies(sourcePath,true)
                .Where(path=>File.Exists(Path.GetFullPath(path)))
                .OrderBy(path=>path,StringComparer.Ordinal)
                .ToArray();
            using(IncrementalHash hash=IncrementalHash.CreateHash(HashAlgorithmName.SHA256))
            {
                for(int index=0;index<dependencies.Length;index++)
                {
                    byte[] pathBytes=Encoding.UTF8.GetBytes(dependencies[index]+"\n");
                    hash.AppendData(pathBytes);
                    byte[] fileBytes=File.ReadAllBytes(Path.GetFullPath(dependencies[index]));
                    hash.AppendData(fileBytes);
                }
                return ToHex(hash.GetHashAndReset());
            }
        }

        private static string ComputeFileHash(string assetPath)
        {
            using(SHA256 sha=SHA256.Create())
            {
                return ToHex(sha.ComputeHash(File.ReadAllBytes(Path.GetFullPath(assetPath))));
            }
        }

        private static string ToHex(byte[] bytes)
        {
            var builder=new StringBuilder(bytes.Length*2);
            for(int index=0;index<bytes.Length;index++)
            {
                builder.Append(bytes[index].ToString("x2"));
            }
            return builder.ToString();
        }

        private static void WriteGeneratedText(string absolutePath,string content)
        {
            var encoding=new UTF8Encoding(false);
            try
            {
                File.WriteAllText(absolutePath,content,encoding);
            }
            catch(IOException exception) when(
                (exception.HResult&0xffff)==1224&&File.Exists(absolutePath))
            {
                // Unity/Windowsがimport済みTextAssetをメモリマップしている間は、
                // FileMode.CreateのtruncateがERROR_USER_MAPPED_FILEで失敗します。capabilityの
                // 増減でmanifest長が変わる正規生成もあるため、まずUnity自身のcached handleを
                // 解放して通常のtruncateを再試行します。
                ReleaseImportedTextAssetHandle(absolutePath);
                try
                {
                    File.WriteAllText(absolutePath,content,encoding);
                    return;
                }
                catch(IOException retryException) when(
                    (retryException.HResult&0xffff)==1224&&File.Exists(absolutePath))
                {
                    // Asset Import Workerがmappingを保持している場合は、truncateだけが引き続き
                    // 失敗します。既存領域への共有書込みと末尾伸長は可能なので、JSONで許可される
                    // 先頭空白paddingを使ってファイル長を縮めず、内容全体を確定させます。
                    byte[] bytes=encoding.GetBytes(content);
                    OverwriteMappedJson(absolutePath,bytes);
                }
            }
        }

        /// <summary>
        /// import済みTextAsset本体とAssetDatabaseのcached handleを解放し、通常truncateを再試行できる
        /// 状態へ近づけます。Asset Import Worker側のmemory-mapは残り得るため、呼出し側は1224を
        /// 引き続き処理します。
        /// </summary>
        private static void ReleaseImportedTextAssetHandle(string absolutePath)
        {
            string projectRoot=Path.GetFullPath(Path.Combine(Application.dataPath,".."));
            string fullPath=Path.GetFullPath(absolutePath);
            string rootPrefix=projectRoot.TrimEnd(
                Path.DirectorySeparatorChar,Path.AltDirectorySeparatorChar)+
                Path.DirectorySeparatorChar;
            if(fullPath.StartsWith(rootPrefix,StringComparison.OrdinalIgnoreCase))
            {
                string assetPath=fullPath.Substring(rootPrefix.Length).Replace('\\','/');
                TextAsset loaded=AssetDatabase.LoadAssetAtPath<TextAsset>(assetPath);
                if(loaded!=null)
                {
                    Resources.UnloadAsset(loaded);
                }
            }
            AssetDatabase.ReleaseCachedFileHandles();
        }

        /// <summary>
        /// memory-map中でSetEndOfFileできないJSONを、共有書込みだけで完全なJSONへ更新します。
        /// 短縮時に残る領域はJSON仕様上の先頭空白にします。末尾へpaddingするとGitが余分な
        /// EOF空行として扱うため、内容の後ろには何も残しません。次回の通常truncateで除去します。
        /// </summary>
        private static void OverwriteMappedJson(string absolutePath,byte[] contentBytes)
        {
            using(var stream=new FileStream(
                absolutePath,FileMode.Open,FileAccess.ReadWrite,FileShare.ReadWrite))
            {
                long originalLength=stream.Length;
                if(contentBytes.LongLength>originalLength)
                {
                    // mapped sectionを越える分だけ末尾へ先に書くと、SetEndOfFileを使わず伸長できます。
                    stream.Position=originalLength;
                    stream.Write(
                        contentBytes,
                        checked((int)originalLength),
                        checked(contentBytes.Length-(int)originalLength));
                }

                long paddingLength=originalLength-contentBytes.LongLength;
                if(paddingLength>0)
                {
                    byte[] padding=new byte[Math.Min(8192,checked((int)paddingLength))];
                    for(int index=0;index<padding.Length;index++) padding[index]=(byte)' ';
                    stream.Position=0;
                    while(paddingLength>0)
                    {
                        int count=(int)Math.Min(padding.LongLength,paddingLength);
                        stream.Write(padding,0,count);
                        paddingLength-=count;
                    }
                }
                else
                {
                    stream.Position=0;
                }
                stream.Write(contentBytes,0,contentBytes.Length);
                stream.Flush(true);
            }

            byte[] actual=File.ReadAllBytes(absolutePath);
            if(actual.Length<contentBytes.Length)
            {
                throw new IOException("Mapped manifest write was truncated: "+absolutePath);
            }
            int contentOffset=actual.Length-contentBytes.Length;
            for(int index=0;index<contentOffset;index++)
            {
                if(actual[index]!=(byte)' ')
                {
                    throw new IOException("Mapped manifest padding verification failed: "+absolutePath);
                }
            }
            for(int index=0;index<contentBytes.Length;index++)
            {
                if(actual[contentOffset+index]!=contentBytes[index])
                {
                    throw new IOException("Mapped manifest content verification failed: "+absolutePath);
                }
            }
        }

        private static void EnsureParentFolder(string assetPath)
        {
            string parent=Path.GetDirectoryName(assetPath)?.Replace('\\','/');
            if(string.IsNullOrEmpty(parent)||AssetDatabase.IsValidFolder(parent))
            {
                return;
            }
            string[] segments=parent.Split('/');
            string current=segments[0];
            for(int index=1;index<segments.Length;index++)
            {
                string next=current+"/"+segments[index];
                if(!AssetDatabase.IsValidFolder(next))
                {
                    AssetDatabase.CreateFolder(current,segments[index]);
                }
                current=next;
            }
        }
    }
}
