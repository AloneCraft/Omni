using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Omni.Converter;
using Omni.Converter.Guarantees;
using Omni.EarthToMoon.Editor;
using Omni.VersionedConversion;
using UnityEditor;
using UnityEditor.Compilation;
using UnityEditor.PackageManager;
using UnityEditor.PackageManager.Requests;
using UnityEngine;

namespace Omni.Editor.Manager
{
    /// <summary>
    /// 配布物を2つ作ります。本体は UPM の <c>.tgz</c>（<c>com.alonecraft.omni</c>、検証を含む）、デモは別の
    /// <c>.unitypackage</c>（<c>Assets/Samples/Omni/&lt;version&gt;/Demos</c>へ取り込む）です。デモは UPM の上限
    /// （550 MB）を超えるため、パッケージに入れません。どちらも開発プロジェクトの <c>Assets/Omni/Core</c>（本体）と <c>Assets/Omni/Demos</c>（デモ）から、
    /// 明示した収録範囲だけを書き出します。
    /// </summary>
    public static class OmniDistributionPackageBuilder
    {
        internal const string ProductVersion = "0.1.0";
        /// <summary>package.json の author。Packaging/packages.json の publisherName と同じ（Asset Store の発行者名。個人名は入れません）。</summary>
        internal const string PublisherName = "AloneCraft";
        internal const string DemoSourceRoot = "Assets/Omni/Demos";
        private const string QuickStartSourceRoot = "Assets/Omni/Samples/QuickStart";
        private const string TimelineSourceRoot = "Assets/Omni/Core/Runtime/Sequencer";
        private const string QuickStartTarget = "Samples~/QuickStart";
        private const string ExperimentalPackageName = "com.alonecraft.omni.experimental";
        private const string ExperimentalPackageRoot = "Packages/" + ExperimentalPackageName;
        private const string ExperimentalSourceRoot = "Assets/Omni/Experimental/Core";
        private const string DemoDevelopmentRoot = DemoSourceRoot + "/SolarSystem/Editor/Development";

        /// <summary>
        /// 公開していないデモ。配布しません。Packaging/packages.json の excludeFolders と同じにします
        /// （OmniDistributionPackageBuilderTests が照合します）。
        /// </summary>
        internal static readonly string[] UnpublishedDemoRoots =
        {
            DemoSourceRoot + "/Earth2",
        };
        internal const string DevelopmentSourceRoot = "Assets/Omni/Core";
        private const string VersionedUrpFolder = "VersionedUrp~";
        internal const string PackageAssetRoot = "Packages/" + OmniProductPaths.PackageName;
        internal static readonly string DemoSampleRoot = "Assets/Samples/Omni/" + ProductVersion + "/Demos";
        private static readonly string ExperimentalSampleRoot = "Assets/Samples/Omni/" + ProductVersion + "/Experimental/Core";

        /// <summary>UPM のパッケージ（.tgz）の大きさの上限です。</summary>
        internal const long PackageSizeLimitBytes = 550L * 1024 * 1024;

        /// <summary>署名する組織IDの置き場所です。配布物の定義（唯一の元）と同じファイルの、このキーだけを変えます。</summary>
        internal const string SigningSettingsPath="Packaging/packages.json";
        internal const string SigningSettingsKey="signingOrganizationId";

        // Client.Pack が署名として tgz へ入れるファイル名（UPM の署名の仕様）。
        private const string AttestationFileName=".attestation.p7m";
        private const double SigningTimeoutSeconds=600;

        // 本体として収録する範囲（Assets/Omni/Core からの相対）。Demos と Experimental（VirtualGeometry・Streaming を含む）は含めません。
        private static readonly string[] s_ProductRoots=
        {
            "Converter",
            "Documentation",
            "Editor",
            "RadialDiagnostics",
            "Localization~",
            "Runtime",
        };

        // 本体の資産のうち、デモに依存するために、配布物では代わりの Scene（本体だけで動く小さなもの）に差し替えるもの。
        // 値は代わりの Scene の元です（OmniPackageSampleBuilder が作ります）。GUID は本体の資産のままです。
        private static readonly string[][] s_StandIns =
        {
        };

        private static readonly string[] s_ProductFiles=
        {
            "Third-Party Notices.txt",
        };

        // 本体の依存（package.json）。Entities／Entities Graphics は任意です（あるときだけ検査を有効にします）。
        private static readonly string[][] s_PackageDependencies=
        {
            new[]{"com.unity.render-pipelines.universal","17.7.0"},
            new[]{"com.unity.nuget.newtonsoft-json","3.2.2"},
            new[]{"com.unity.inputsystem","6.7.0"},
            new[]{"com.unity.visualeffectgraph","17.7.0"},
            new[]{"com.unity.mathematics","1.4.0"},
            new[]{"com.unity.ugui","2.7.0"},
            // VirtualGeometry の地形の生成（Burst のジョブ）。
            new[]{"com.unity.burst","2.0.0"},
            // Streaming の HTTP の取得元（UnityWebRequest）。
            new[]{"com.unity.modules.unitywebrequest","1.0.0"},
            // 本体が使う組込みモジュール（空のプロジェクトでは入っていない）。Packaging/packages.json と同じにする。
            new[]{"com.unity.modules.terrain","1.0.0"},
            new[]{"com.unity.modules.physics","1.0.0"},
            new[]{"com.unity.modules.cloth","1.0.0"},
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
            // 署名（メニューが Client.Pack で署名したときだけ true）。packageSha256 は配布する tgz（署名後）の値です。
            public bool signed;
            public string signingOrganizationId;
            public string unsignedPackageSha256;
        }

        [Serializable]
        private sealed class SigningSettings
        {
            public string signingOrganizationId;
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

        /// <summary>
        /// 本体（UPM の tgz）とデモを書き出し、本体の tgz に Unity の署名を付けます。署名できなければ出力全体を失敗にします
        /// （tgz・デモ・マニフェストを残しません）。署名には、Unity Hub から起動した Editor に、組織のメンバーとしてサインインしている必要があります。
        /// 署名する組織は <see cref="SigningSettingsPath"/> の <see cref="SigningSettingsKey"/> です。
        /// </summary>
        public static void ExportMenu()
        {
            ExportSignedMenu(includeDemos:true);
        }

        private static void ExportCoreMenu()
        {
            ExportSignedMenu(includeDemos:false);
        }

        private static void ExportSignedMenu(bool includeDemos)
        {
            if (s_SigningJob != null || s_InteractiveExportQueued)
            {
                Debug.LogWarning("Omni: パッケージの署名が進行中です。終わってからもう一度実行してください。");
                return;
            }
            s_InteractiveExportQueued = true;
            SetInteractiveExportStatus(includeDemos ? "Omni 本体とデモを検査・書き出し中…" : "Omni 本体を検査・書き出し中…");
            EditorApplication.delayCall += () => RunInteractiveExport(includeDemos);
        }

        private const string ExportStatusKey = "Omni.Developer.DistributionStatus";
        private static bool s_InteractiveExportQueued;

        private static string ReadInteractiveExportStatus() =>
            SessionState.GetString(ExportStatusKey, "この Editor での書き出しはまだありません。");

        private static void SetInteractiveExportStatus(string status) => SessionState.SetString(ExportStatusKey, status);

        private static void ShowDistributionFolder()
        {
            string directory = Path.GetFullPath("TestResults/Distribution");
            Directory.CreateDirectory(directory);
            EditorUtility.RevealInFinder(directory);
        }

        private static void RunInteractiveExport(bool includeDemos)
        {
            s_InteractiveExportQueued = false;
            try
            {
                string organizationId = ConfirmSigningOrganization();
                if (organizationId == null)
                {
                    SetInteractiveExportStatus("書き出しを中止しました。");
                    return;
                }
                string exported = ExportWithRevertOffer(includeDemos);
                if (exported == null)
                    return;
                Debug.Log(exported);
                SetInteractiveExportStatus("書き出しました。Omni 本体に署名中…");
                BeginSigning(organizationId, includeDemos);
            }
            catch (Exception exception)
            {
                SetInteractiveExportStatus("書き出しに失敗しました。\n" + exception.Message);
                Debug.LogException(exception);
            }
        }

        internal static void ExportSignedForAutomation(Guid requestId,bool includeDemos,Action<bool,string> complete,bool assetStore=false,bool experimental=false)
        {
            if(s_SigningJob!=null)
            {
                throw new InvalidOperationException("パッケージの署名が進行中です。");
            }
            string organizationId=RequireAuthenticatedSigningOrganization();
            string previous=ReadPreviousSigningOrganizationId();
            if(previous!=null&&previous!=organizationId)
            {
                throw new InvalidOperationException(
                    "設定された署名組織が前回と異なります。Editor の署名メニューで確認してください。");
            }
            string outputDirectory=Path.GetFullPath("TestResults/Distribution/cli/"+requestId.ToString("N"));
            if(Directory.Exists(outputDirectory))
            {
                throw new InvalidOperationException("この署名要求の出力先は既に存在します: "+outputDirectory);
            }
            BeginSigning(organizationId,includeDemos,outputDirectory:outputDirectory,
                complete:complete,exportBeforeSigning:true,assetStore:assetStore,experimental:experimental);
        }

        /// <summary>書き出します。Radial の生成物を参照する資産があれば、標準へ戻して再実行するかを尋ねます。中止なら null です。</summary>
        private static string ExportWithRevertOffer(bool includeDemos)
        {
            try
            {
                return Export(includeDemos);
            }
            catch(InvalidOperationException exception)
            {
                Debug.LogError(exception.Message);
                int radialReferences=CountRadialReferenceViolations(includeDemos);
                if(radialReferences==0)
                {
                    SetInteractiveExportStatus("書き出しに失敗しました。\n" + exception.Message);
                    return null;
                }
                bool revert=EditorUtility.DisplayDialog(
                    "Omni: 書き出しを中止しました",
                    "Radial の生成物を参照している資産が "+radialReferences+" 件あります（配布物は標準の状態で保存します）。\n\n"+
                    "標準レンダリングへ戻して、書き出しをやり直しますか？",
                    "標準に戻して再実行","閉じる");
                if(!revert)
                {
                    SetInteractiveExportStatus("書き出しを中止しました。\n" + exception.Message);
                    return null;
                }
                OmniMaterialShaderSwitchService.Result result=OmniMaterialShaderSwitchService.RevertAll(false);
                AssetDatabase.SaveAssets();
                AssetDatabase.Refresh();
                Debug.Log("Omni: 標準へ戻しました: "+result);
                return Export(includeDemos);
            }
        }

        // ── 署名 ──────────────────────────────────────────────────

        /// <summary>署名の組織IDを <see cref="SigningSettingsPath"/> から読みます。未設定なら、置き場所を示して失敗します。</summary>
        internal static string ReadSigningOrganizationId()
        {
            string path=Path.GetFullPath(SigningSettingsPath);
            if(!File.Exists(path))
            {
                throw new InvalidOperationException("署名の設定ファイルがありません: "+SigningSettingsPath);
            }
            return ParseSigningOrganizationId(File.ReadAllText(path));
        }

        internal static string ParseSigningOrganizationId(string json)
        {
            string id=null;
            if(!string.IsNullOrWhiteSpace(json))
            {
                id=JsonUtility.FromJson<SigningSettings>(json)?.signingOrganizationId?.Trim();
            }
            if(string.IsNullOrEmpty(id)||id.Any(character=>!(char.IsLetterOrDigit(character)||character=='-'||character=='_')))
            {
                throw new InvalidOperationException(
                    "署名する組織IDが設定されていません。"+SigningSettingsPath+" の \""+SigningSettingsKey+
                    "\" に、Unity Cloud Dashboard の Organization ID を設定してください。");
            }
            return id;
        }

        /// <summary>前回の書き出しで署名した組織IDです（署名していなければ null）。</summary>
        private static string ReadPreviousSigningOrganizationId()
        {
            string path=Path.GetFullPath("TestResults/Distribution/Omni-"+ProductVersion+".package-manifest.json");
            if(!File.Exists(path))
            {
                return null;
            }
            try
            {
                PackageManifest manifest=JsonUtility.FromJson<PackageManifest>(File.ReadAllText(path));
                return manifest!=null&&manifest.signed&&!string.IsNullOrEmpty(manifest.signingOrganizationId)
                    ? manifest.signingOrganizationId
                    : null;
            }
            catch(ArgumentException)
            {
                return null;
            }
        }

        /// <summary>
        /// 署名の前提となる組織IDとサインインを確認します。
        /// </summary>
        private static string RequireAuthenticatedSigningOrganization()
        {
            string organizationId=ReadSigningOrganizationId();
            if(string.IsNullOrEmpty(CloudProjectSettings.userName))
            {
                throw new InvalidOperationException(
                    "Unity にサインインしていません。Unity Hub から起動した Editor で、組織（"+organizationId+"）のメンバーとしてサインインしてください。");
            }
            return organizationId;
        }

        private static string ConfirmSigningOrganization()
        {
            string organizationId=RequireAuthenticatedSigningOrganization();
            string previous=ReadPreviousSigningOrganizationId();
            Debug.Log("Omni: 署名する組織="+organizationId+"（"+SigningSettingsPath+" の "+SigningSettingsKey+"）。前回="+(previous??"署名なし"));
            if(previous!=null&&previous!=organizationId)
            {
                bool proceed=!Application.isBatchMode&&EditorUtility.DisplayDialog(
                    "Omni: 署名する組織が前回と違います",
                    "前回: "+previous+"\n今回: "+organizationId+"（"+SigningSettingsPath+" の "+SigningSettingsKey+"）\n\nこの組織で署名しますか？",
                    "この組織で署名","中止");
                if(!proceed)
                {
                    Debug.LogWarning("Omni: 署名する組織が前回（"+previous+"）と違うため、書き出しを中止しました。");
                    return null;
                }
            }
            return organizationId;
        }

        private sealed class SigningJob
        {
            public string OrganizationId;
            public string PackagePath;
            public string UnsignedPath;
            public string DemosPath;
            public string ManifestPath;
            public string WorkDirectory;
            public PackRequest Request;
            public double Deadline;
            public string Result;
            public string PackageJsonNote;
            public Action<bool,string> Complete;
        }

        private static SigningJob s_SigningJob;

        private static void BeginSigning(string organizationId,bool includeDemos,
            string outputDirectory=null,Action<bool,string> complete=null,bool exportBeforeSigning=false,bool assetStore=false,bool experimental=false)
        {
            outputDirectory??=Path.GetFullPath("TestResults/Distribution");
            string packageName=experimental?ExperimentalPackageName:OmniProductPaths.PackageName;
            string manifestName=experimental?"Omni.Experimental":"Omni";
            string packagePath=Path.Combine(outputDirectory,packageName+"-"+ProductVersion+".tgz");
            var job=new SigningJob
            {
                OrganizationId=organizationId,
                PackagePath=packagePath,
                UnsignedPath=Path.Combine(outputDirectory,packageName+"-"+ProductVersion+".unsigned.tgz"),
                DemosPath=includeDemos?Path.Combine(outputDirectory,"Omni-Demos-"+ProductVersion+".unitypackage"):null,
                ManifestPath=Path.Combine(outputDirectory,manifestName+"-"+ProductVersion+".package-manifest.json"),
                WorkDirectory=Path.GetFullPath("Temp/OmniSign/"+Guid.NewGuid().ToString("N")),
                Complete=complete,
            };
            try
            {
                if(experimental)
                {
                    PrepareExperimentalSigning(job);
                }
                else if(exportBeforeSigning)
                {
                    Export(includeDemos,outputDirectory,assetStore);
                }
                Directory.CreateDirectory(job.WorkDirectory);
                ExtractTgz(packagePath,job.WorkDirectory);
                job.Request=Client.Pack(
                    Path.Combine(job.WorkDirectory,"package"),Path.Combine(job.WorkDirectory,"out"),organizationId);
            }
            catch(Exception exception)
            {
                FailSigning(job,exception.Message);
                return;
            }
            job.Deadline=EditorApplication.timeSinceStartup+SigningTimeoutSeconds;
            s_SigningJob=job;
            EditorApplication.LockReloadAssemblies();
            EditorApplication.update+=PollSigning;
        }

        /// <summary>既存の Python エクスポーターが作った Experimental を要求専用フォルダーに固定します。</summary>
        private static void PrepareExperimentalSigning(SigningJob job)
        {
            string source=Path.GetFullPath("TestResults/Distribution/asset-store-input/Omni.Experimental-"+ProductVersion+".tgz");
            Directory.CreateDirectory(Path.GetDirectoryName(job.PackagePath));
            File.Copy(source,job.PackagePath);
            string packageJson=ReadTgzText(job.PackagePath,"package.json");
            PackageJsonIdentity identity=JsonUtility.FromJson<PackageJsonIdentity>(packageJson);
            if(identity==null||identity.name!=ExperimentalPackageName||identity.version!=ProductVersion)
            {
                throw new InvalidDataException("Experimental の技術名またはバージョンが一致しません: "+source);
            }
            var manifest=new PackageManifest
            {
                productVersion=ProductVersion,
                unityVersion=Application.unityVersion,
                packageSha256=ComputeHash(job.PackagePath),
                packageBytes=new FileInfo(job.PackagePath).Length,
                packageFiles=ReadTgzHashes(job.PackagePath).Keys.Select(StripRoot).OrderBy(path=>path,StringComparer.Ordinal).ToArray(),
                demoFiles=Array.Empty<string>(),
            };
            File.WriteAllText(job.ManifestPath,JsonUtility.ToJson(manifest,true)+"\n",new UTF8Encoding(false));
        }

        [Serializable]
        private sealed class PackageJsonIdentity
        {
            public string name = null;
            public string version = null;
        }

        private static void PollSigning()
        {
            SigningJob job=s_SigningJob;
            if(job==null)
            {
                EditorApplication.update-=PollSigning;
                return;
            }
            if(!job.Request.IsCompleted)
            {
                if(EditorApplication.timeSinceStartup>job.Deadline)
                {
                    FinishSigning(job,"署名が "+SigningTimeoutSeconds+" 秒以内に終わりませんでした。");
                    return;
                }
                if(job.Complete==null)
                {
                    EditorUtility.DisplayProgressBar("Omni: パッケージに署名中","組織 "+job.OrganizationId+" で署名しています",0.5f);
                }
                return;
            }
            string error;
            try
            {
                error=job.Request.Status==StatusCode.Success
                    ? CompleteSigning(job)
                    : "Client.Pack が失敗しました: "+job.Request.Error?.message+"（code="+job.Request.Error?.errorCode+"）。"+
                      "Unity Hub から起動した Editor で、組織（"+job.OrganizationId+"）のメンバーとしてサインインしているかを確かめてください。";
            }
            catch(Exception exception)
            {
                error=exception.Message;
            }
            FinishSigning(job,error);
        }

        private static void FinishSigning(SigningJob job,string error)
        {
            EditorApplication.update-=PollSigning;
            s_SigningJob=null;
            if(job.Complete==null)
            {
                EditorUtility.ClearProgressBar();
                EditorApplication.UnlockReloadAssemblies();
            }
            try
            {
                if(error!=null)
                {
                    FailSigning(job,error);
                    return;
                }
                TryDeleteDirectory(job.WorkDirectory);
                Debug.Log(job.Result);
                if(job.Complete!=null)
                {
                    job.Complete(true,job.Result+", manifest="+job.ManifestPath);
                }
                else
                {
                    SetInteractiveExportStatus("署名付きの本体を書き出しました。\n" + job.PackagePath +
                        (job.DemosPath == null ? "" : "\nデモ  " + job.DemosPath));
                    ShowSigningSucceeded(job);
                }
            }
            finally
            {
                if(job.Complete!=null)
                {
                    EditorApplication.UnlockReloadAssemblies();
                }
            }
        }

        /// <summary>署名つきで書き出せたことを、出力先と一緒にダイアログで知らせます（「出力先のフォルダを開く」で Explorer が開きます）。</summary>
        private static void ShowSigningSucceeded(SigningJob job)
        {
            if(Application.isBatchMode)
            {
                return;
            }
            string message="署名つきのパッケージを書き出しました（署名した組織: "+job.OrganizationId+"）。\n\n"+
                "出力先:\n"+Path.GetDirectoryName(job.PackagePath)+"\n\n"+
                "・署名つき（配布する）: "+Path.GetFileName(job.PackagePath)+"\n"+
                "・署名前（照合用）: "+Path.GetFileName(job.UnsignedPath);
            if(job.DemosPath!=null)
            {
                message+="\n・デモ: "+Path.GetFileName(job.DemosPath)+"（署名の対象外）";
            }
            if(job.PackageJsonNote!=null)
            {
                message+="\n\n"+(job.PackageJsonNote.Length>300?job.PackageJsonNote.Substring(0,300)+"…":job.PackageJsonNote);
            }
            if(EditorUtility.DisplayDialog("Omni: パッケージを署名つきで書き出しました",
                message,"出力先を開く","閉じる"))
            {
                EditorUtility.RevealInFinder(job.PackagePath);
            }
        }

        /// <summary>署名した tgz を検証し、配布する tgz として置きます。成功なら null、失敗なら理由を返します。</summary>
        private static string CompleteSigning(SigningJob job)
        {
            string signedPath=job.Request.Result?.tarballPath;
            if(string.IsNullOrEmpty(signedPath)||!File.Exists(signedPath))
            {
                return "署名した tgz が見つかりません: "+signedPath;
            }
            // Client.Pack は package.json を書き換えることがある（Unity の仕様に記載が無いので、差を判定して記録する）。
            string packageJsonNote=null;
            List<string> problems=CompareSignedEntries(
                ReadTgzHashes(job.PackagePath),ReadTgzHashes(signedPath),
                name=>
                {
                    if(name!="package.json")
                    {
                        return false;
                    }
                    bool acceptable=IsAcceptablePackageJsonChange(
                        ReadTgzText(job.PackagePath,name),ReadTgzText(signedPath,name),out string detail);
                    packageJsonNote="package.json は署名で書き換わりました（"+(acceptable?"許可":"不許可")+"）: "+detail;
                    return acceptable;
                });
            if(problems.Count>0)
            {
                string kept=Path.GetFullPath("Temp/OmniSign/last-rejected-signed.tgz");
                Directory.CreateDirectory(Path.GetDirectoryName(kept));
                File.Copy(signedPath,kept,true);
                return "署名した tgz の中身が、署名前と一致しません（"+problems.Count+" 件）。最初: "+problems[0]+
                    (packageJsonNote!=null?"。"+packageJsonNote:"")+"。診断用に署名した tgz を残しました: "+kept;
            }
            if(packageJsonNote!=null)
            {
                Debug.LogWarning("Omni: "+packageJsonNote);
            }
            long signedBytes=new FileInfo(signedPath).Length;
            if(signedBytes>PackageSizeLimitBytes)
            {
                return $"署名した tgz が UPM の上限を超えています: {signedBytes} > {PackageSizeLimitBytes}";
            }
            string unsignedSha=ComputeHash(job.PackagePath);
            if(File.Exists(job.UnsignedPath))
            {
                File.Delete(job.UnsignedPath);
            }
            File.Move(job.PackagePath,job.UnsignedPath);
            File.Copy(signedPath,job.PackagePath,true);
            PackageManifest manifest=JsonUtility.FromJson<PackageManifest>(File.ReadAllText(job.ManifestPath));
            manifest.signed=true;
            manifest.signingOrganizationId=job.OrganizationId;
            manifest.unsignedPackageSha256=unsignedSha;
            manifest.packageSha256=ComputeHash(job.PackagePath);
            manifest.packageBytes=signedBytes;
            File.WriteAllText(job.ManifestPath,JsonUtility.ToJson(manifest,true)+"\n",new UTF8Encoding(false));
            job.PackageJsonNote=packageJsonNote;
            job.Result=$"Omni package signed: package={job.PackagePath} ({signedBytes} bytes, sha256={manifest.packageSha256}), "+
                $"unsigned={job.UnsignedPath} (sha256={unsignedSha}), signed=true org={job.OrganizationId}"+
                (packageJsonNote!=null?". "+packageJsonNote:"");
            return null;
        }

        /// <summary>署名できなかったとき、出力（tgz・デモ・マニフェスト）を全て消して、原因を知らせます。</summary>
        private static void FailSigning(SigningJob job,string message)
        {
            bool outputsRemoved=true;
            try
            {
                foreach(string path in new[]{job.PackagePath,job.UnsignedPath,job.DemosPath,job.ManifestPath})
                {
                    if(File.Exists(path))
                    {
                        File.Delete(path);
                    }
                }
                TryDeleteDirectory(job.WorkDirectory);
            }
            catch(Exception exception) when(exception is IOException||exception is UnauthorizedAccessException)
            {
                outputsRemoved=false;
                message+="。出力の片付けにも失敗しました: "+exception.Message;
            }
            if(job.Complete!=null)
            {
                job.Complete(false,message);
            }
            else
            {
                ReportSigningFailure(message,outputsRemoved,true);
            }
        }

        private static void ReportSigningFailure(string message,bool outputsRemoved,bool exportStarted=false)
        {
            string detail=outputsRemoved?"（出力した tgz・デモ・マニフェストは削除しました）":
                exportStarted?"（出力の片付けは完了していません）":"（書き出しは始めていません）";
            string text="署名に失敗しました"+detail+": "+message;
            SetInteractiveExportStatus(text);
            Debug.LogError("Omni: "+text);
            if(!Application.isBatchMode)
            {
                EditorUtility.DisplayDialog("Omni: パッケージの署名に失敗しました",text,"閉じる");
            }
        }

        private static void TryDeleteDirectory(string directory)
        {
            try
            {
                if(!string.IsNullOrEmpty(directory)&&Directory.Exists(directory))
                {
                    Directory.Delete(directory,true);
                }
            }
            catch(Exception exception) when(exception is IOException||exception is UnauthorizedAccessException)
            {
                // 一時ファイルの片付けに失敗しても、署名の結果には関係しません。
            }
        }

        /// <summary>
        /// 署名した tgz が、署名前の tgz と同じファイルを同じ内容で持ち、署名のファイル（<see cref="AttestationFileName"/>）がちょうど1つ増えただけかを調べます。
        /// 引数は、エントリ名→内容の sha256 です。内容が違うファイルは、<paramref name="isAcceptedChange"/>（署名を除く名前を渡す）が true を返せば許します。
        /// 違いがあれば説明の一覧を返します。
        /// </summary>
        internal static List<string> CompareSignedEntries(
            IReadOnlyDictionary<string,string> unsignedEntries,IReadOnlyDictionary<string,string> signedEntries,
            Func<string,bool> isAcceptedChange=null)
        {
            var problems=new List<string>();
            var unsignedFiles=new Dictionary<string,string>(StringComparer.Ordinal);
            foreach(KeyValuePair<string,string> item in unsignedEntries)
            {
                unsignedFiles[StripRoot(item.Key)]=item.Value;
            }
            var signedFiles=new Dictionary<string,string>(StringComparer.Ordinal);
            var attestations=new List<string>();
            foreach(KeyValuePair<string,string> item in signedEntries)
            {
                string name=StripRoot(item.Key);
                if(name==AttestationFileName||name.EndsWith("/"+AttestationFileName,StringComparison.Ordinal))
                {
                    attestations.Add(name);
                    continue;
                }
                signedFiles[name]=item.Value;
            }
            if(attestations.Count==0)
            {
                problems.Add("署名のファイル（"+AttestationFileName+"）がありません");
            }
            else if(attestations.Count>1)
            {
                problems.Add("署名のファイル（"+AttestationFileName+"）が "+attestations.Count+" 個あります");
            }
            foreach(KeyValuePair<string,string> item in unsignedFiles.OrderBy(entry=>entry.Key,StringComparer.Ordinal))
            {
                if(!signedFiles.TryGetValue(item.Key,out string signedHash))
                {
                    problems.Add("署名後に無くなったファイル: "+item.Key);
                }
                else if(signedHash!=item.Value&&!(isAcceptedChange?.Invoke(item.Key)??false))
                {
                    problems.Add("署名後に内容が変わったファイル: "+item.Key);
                }
            }
            foreach(string name in signedFiles.Keys.Where(key=>!unsignedFiles.ContainsKey(key)).OrderBy(key=>key,StringComparer.Ordinal))
            {
                problems.Add("署名後に増えたファイル: "+name);
            }
            return problems;
        }

        /// <summary>
        /// 署名で書き換わった package.json を許すか判定します。許すのは、(1) 空白・改行（整形）だけの違い、
        /// (2) 整形し直されたうえで、最上位の末尾に項目が足されただけ、の2つです。
        /// (2) は Client.Pack の実測の挙動で、git の情報（repository の url・type・revision）が足されます。
        /// 既存の値の変更・削除や、途中への挿入は許しません。<paramref name="detail"/> に違いの要約を返します。
        /// </summary>
        internal static bool IsAcceptablePackageJsonChange(string unsignedJson,string signedJson,out string detail)
        {
            string before=StripJsonWhitespace(unsignedJson);
            string after=StripJsonWhitespace(signedJson);
            if(before==after)
            {
                detail="空白・改行（整形）だけの違いです";
                return true;
            }
            // 署名前の終わりの } を除いた部分が署名後の先頭と一致し、残りが「,項目…}」だけなら、末尾への項目の追加だけです。
            if(before.EndsWith("}",StringComparison.Ordinal)&&
               after.StartsWith(before.Substring(0,before.Length-1),StringComparison.Ordinal))
            {
                string appended=after.Substring(before.Length-1);
                if(appended.Length>2&&appended[0]==','&&appended[appended.Length-1]=='}')
                {
                    string members=appended.Substring(1,appended.Length-2);
                    detail="整形し直され、末尾に項目が追加されました: "+(members.Length>300?members.Substring(0,300)+"…":members);
                    return true;
                }
            }
            int index=0;
            while(index<before.Length&&index<after.Length&&before[index]==after[index])
            {
                index++;
            }
            detail="最初の違い（空白を除いた文字列の "+index+" 文字目）: 署名前「"+Excerpt(before,index)+"」署名後「"+Excerpt(after,index)+"」";
            return false;
        }

        private static string Excerpt(string text,int index)
        {
            int start=Math.Max(0,index-30);
            return text.Substring(start,Math.Min(90,text.Length-start));
        }

        /// <summary>JSON の文字列の外の空白・改行を除きます（整形だけの違いを同じにするため）。</summary>
        private static string StripJsonWhitespace(string json)
        {
            var builder=new StringBuilder(json.Length);
            bool inString=false;
            bool escaped=false;
            foreach(char character in json)
            {
                if(inString)
                {
                    builder.Append(character);
                    if(escaped)
                    {
                        escaped=false;
                    }
                    else if(character=='\\')
                    {
                        escaped=true;
                    }
                    else if(character=='"')
                    {
                        inString=false;
                    }
                    continue;
                }
                if(character=='"')
                {
                    inString=true;
                }
                if(!char.IsWhiteSpace(character)&&character!='\uFEFF')
                {
                    builder.Append(character);
                }
            }
            return builder.ToString();
        }

        /// <summary>tgz の中の1ファイル（先頭のフォルダ名を除いた名前が <paramref name="name"/>）を、UTF-8 の文字列で読みます。</summary>
        internal static string ReadTgzText(string path,string name)
        {
            string text=null;
            using(FileStream file=File.OpenRead(path))
            {
                ReadTgzFiles(file,(entry,content)=>
                {
                    if(StripRoot(entry)==name)
                    {
                        text=Encoding.UTF8.GetString(content);
                    }
                });
            }
            return text??throw new InvalidOperationException("tgz に "+name+" がありません: "+path);
        }

        /// <summary>tar のエントリ名から、先頭のフォルダ名（package）を除きます。</summary>
        private static string StripRoot(string name)
        {
            int slash=name.IndexOf('/');
            return slash>=0?name.Substring(slash+1):name;
        }

        // ── tgz の読み取り ─────────────────────────────────────────

        /// <summary>tgz の全てのファイルについて、エントリ名→内容の sha256 を返します。</summary>
        internal static Dictionary<string,string> ReadTgzHashes(string path)
        {
            var hashes=new Dictionary<string,string>(StringComparer.Ordinal);
            using(FileStream file=File.OpenRead(path))
            using(SHA256 sha=SHA256.Create())
            {
                ReadTgzFiles(file,(name,content)=>
                {
                    byte[] hash=sha.ComputeHash(content);
                    hashes[name]=BitConverter.ToString(hash).Replace("-","").ToLowerInvariant();
                });
            }
            return hashes;
        }

        /// <summary>tgz をフォルダへ展開します（エントリ名のとおりに置き、フォルダの外へ出る名前は拒否します）。</summary>
        internal static void ExtractTgz(string path,string directory)
        {
            string root=Path.GetFullPath(directory).TrimEnd(Path.DirectorySeparatorChar)+Path.DirectorySeparatorChar;
            using(FileStream file=File.OpenRead(path))
            {
                ReadTgzFiles(file,(name,content)=>
                {
                    string target=Path.GetFullPath(Path.Combine(directory,name));
                    if(!target.StartsWith(root,StringComparison.OrdinalIgnoreCase))
                    {
                        throw new InvalidOperationException("tgz のエントリがフォルダの外を指しています: "+name);
                    }
                    Directory.CreateDirectory(Path.GetDirectoryName(target));
                    File.WriteAllBytes(target,content);
                });
            }
        }

        /// <summary>
        /// gzip した tar の通常ファイルを、名前（先頭の ./ は除く）と内容で順に渡します。ustar の prefix、pax（path）、GNU の長い名前に対応します。
        /// フォルダなどファイル以外は読み飛ばします。
        /// </summary>
        internal static void ReadTgzFiles(Stream compressed,Action<string,byte[]> onFile)
        {
            using(var gzip=new GZipStream(compressed,CompressionMode.Decompress,true))
            {
                var header=new byte[512];
                string overrideName=null;
                while(ReadBlock(gzip,header))
                {
                    if(header.All(value=>value==0))
                    {
                        break;
                    }
                    string name=ReadTarUtf8String(header,0,100);
                    string prefix=ReadTarUtf8String(header,345,155);
                    if(prefix.Length>0)
                    {
                        name=prefix+"/"+name;
                    }
                    string sizeText=ReadTarString(header,124,12).Trim();
                    long size=sizeText.Length>0?Convert.ToInt64(sizeText,8):0;
                    char type=(char)header[156];
                    byte[] content=ReadTarContent(gzip,size);
                    switch(type)
                    {
                        case 'x':
                            overrideName=ReadPaxPath(content)??overrideName;
                            break;
                        case 'L':
                            overrideName=Encoding.UTF8.GetString(content).TrimEnd('\0');
                            break;
                        case '0':
                        case '\0':
                        case '7':
                            string entry=overrideName??name;
                            overrideName=null;
                            onFile(entry.StartsWith("./",StringComparison.Ordinal)?entry.Substring(2):entry,content);
                            break;
                        default:
                            // 'g'（pax の全体の宣言）、フォルダ、リンクなどは名前に使いません。
                            break;
                    }
                }
            }
        }

        private static byte[] ReadTarContent(Stream stream,long size)
        {
            long padded=(size+511)/512*512;
            var block=new byte[padded];
            int read=0;
            while(read<padded)
            {
                int count=stream.Read(block,read,(int)(padded-read));
                if(count<=0)
                {
                    throw new InvalidDataException("tgz が途中で終わっています。");
                }
                read+=count;
            }
            if(padded==size)
            {
                return block;
            }
            var content=new byte[size];
            Array.Copy(block,content,size);
            return content;
        }

        /// <summary>pax の拡張ヘッダー（「長さ キー=値」の行）から path を取り出します。無ければ null です。</summary>
        private static string ReadPaxPath(byte[] content)
        {
            int position=0;
            while(position<content.Length)
            {
                int space=Array.IndexOf(content,(byte)' ',position);
                if(space<0)
                {
                    break;
                }
                int length=int.Parse(Encoding.ASCII.GetString(content,position,space-position));
                if(length<=0||position+length>content.Length)
                {
                    break;
                }
                string record=Encoding.UTF8.GetString(content,space+1,position+length-space-2);
                if(record.StartsWith("path=",StringComparison.Ordinal))
                {
                    return record.Substring("path=".Length);
                }
                position+=length;
            }
            return null;
        }

        private static string ReadTarUtf8String(byte[] header,int offset,int length)
        {
            int end=offset;
            while(end<offset+length&&header[end]!=0)
            {
                end++;
            }
            return Encoding.UTF8.GetString(header,offset,end-offset);
        }

        /// <summary>直近の書き出しの違反一覧にある、Radial の生成物を参照する資産の件数です。</summary>
        private static int CountRadialReferenceViolations(bool includeDemos)
        {
            string report=Path.Combine(Path.GetFullPath("TestResults/Distribution"),DependencyReportName(includeDemos));
            return File.Exists(report)
                ? File.ReadLines(report).Count(line=>line.StartsWith("References a generated Radial asset",StringComparison.Ordinal))
                : 0;
        }

        public static string Export()
        {
            return Export(includeDemos:true);
        }

        public static void ExportCoreCandidateBatch()
        {
            string[] arguments=Environment.GetCommandLineArgs();
            int option=Array.IndexOf(arguments,"-omniCoreCandidateOutput");
            if(!Application.isBatchMode||option<0||option+1>=arguments.Length||
               !Path.IsPathFullyQualified(arguments[option+1]))
                throw new ArgumentException("Supply -omniCoreCandidateOutput with a new absolute directory in batch mode.");
            string output=Path.GetFullPath(arguments[option+1]);
            if(Directory.Exists(output)||File.Exists(output))
                throw new IOException("The Core candidate output already exists: "+output);
            Debug.Log(Export(includeDemos:false,outputDirectory:output));
        }

        private static string DependencyReportName(bool includeDemos) =>
            "Omni-"+ProductVersion+(includeDemos?"":"-Core")+".dependency-violations.txt";

        private static string Export(bool includeDemos,string outputDirectory=null,bool assetStore=false)
        {
            if (includeDemos)
            {
                // Batch export can run before the Editor update that generates the ride bakes.
                EarthToMoonRideBakeAssets.EnsureExist();
            }

            string projectRoot=Path.GetFullPath(".");
            outputDirectory??=Path.GetFullPath("TestResults/Distribution");
            Directory.CreateDirectory(outputDirectory);

            List<Entry> package=CollectPackageEntries(projectRoot);
            // Quick Start は本体の Package Manager Samples から取り込みます。
            CollectTree(projectRoot,QuickStartSourceRoot,package,
                new HashSet<string>(package.Select(entry=>entry.SourceAssetPath),StringComparer.Ordinal),
                path=>QuickStartTarget+path.Substring(QuickStartSourceRoot.Length));
            if(!package.Any(entry=>entry.Target==QuickStartTarget+"/QuickStart.unity"))
            {
                throw new FileNotFoundException("Quick Start scene is missing: "+QuickStartSourceRoot);
            }
            List<Entry> demos=includeDemos?CollectDemoEntries(projectRoot):new List<Entry>();

            var violations=new List<string>();
            ValidatePaths(package.Concat(demos).Select(entry=>entry.SourceAssetPath).ToArray(),includeDemos);
            var packageSet=new HashSet<string>(package.Select(entry=>entry.SourceAssetPath),StringComparer.Ordinal);
            var demoSet=new HashSet<string>(demos.Select(entry=>entry.SourceAssetPath),StringComparer.Ordinal);
            // 代わりの Scene の元は、本体の資産の代わりに入るので、本体の一部として許す。
            var packageAllowed=new HashSet<string>(packageSet,StringComparer.Ordinal);
            packageAllowed.UnionWith(package.Where(entry=>entry.DependencyAssetPath!=null)
                .Select(entry=>entry.DependencyAssetPath));
            violations.AddRange(CollectDependencyViolations(package,packageAllowed,null,"package"));
            if(includeDemos)
            {
                // 大型デモの依存は別途導入する Experimental UPM から解決します。
                var experimental=new List<Entry>();
                CollectTree(projectRoot,ExperimentalSourceRoot,experimental,
                    new HashSet<string>(StringComparer.Ordinal),path=>path);
                demoSet.UnionWith(experimental.Select(entry=>entry.SourceAssetPath));
            }
            if(includeDemos)
            {
                var timeline=new List<Entry>();
                CollectTree(projectRoot,TimelineSourceRoot,timeline,new HashSet<string>(StringComparer.Ordinal),path=>path);
                demoSet.UnionWith(timeline.Select(entry=>entry.SourceAssetPath));
            }
            violations.AddRange(CollectDependencyViolations(demos,packageAllowed,demoSet,"demos"));
            string[] allPaths=packageSet.Concat(demoSet).OrderBy(path=>path,StringComparer.Ordinal).ToArray();
            violations.AddRange(CollectStandardStateViolations(allPaths));
            violations.AddRange(CollectImportedSampleViolations(allPaths));

            string packagePath=Path.Combine(outputDirectory,OmniProductPaths.PackageName+"-"+ProductVersion+".tgz");
            string demosPath=Path.Combine(outputDirectory,"Omni-Demos-"+ProductVersion+".unitypackage");
            string reportPath=Path.Combine(outputDirectory,DependencyReportName(includeDemos));

            // 個人名・利用者のフォルダの検査は、書き出す本文（読み替え後）に対して行う。
            WritePackageTgz(package,packagePath,violations);
            if(includeDemos)
            {
                WriteDemosUnityPackage(demos,demosPath,violations,projectRoot);
            }

            long packageBytes=new FileInfo(packagePath).Length;
            long demosBytes=includeDemos?new FileInfo(demosPath).Length:0;
            if(packageBytes>PackageSizeLimitBytes)
            {
                violations.Add($"Package exceeds the UPM size limit: {packageBytes} > {PackageSizeLimitBytes}");
            }

            File.WriteAllLines(reportPath,violations,new UTF8Encoding(false));
            if(violations.Count>0)
            {
                // 検査に通らなかった出力を配布物として残さない。
                File.Delete(packagePath);
                if(includeDemos)
                {
                    File.Delete(demosPath);
                }
                throw new InvalidOperationException(
                    $"Distribution check failed: {violations.Count} violation(s). First: "+
                    violations[0]+". See "+reportPath);
            }

            var manifest=new PackageManifest
            {
                productVersion=ProductVersion,
                unityVersion=Application.unityVersion,
                packageSha256=ComputeHash(packagePath),
                demosSha256=includeDemos?ComputeHash(demosPath):null,
                packageBytes=packageBytes,
                demosBytes=demosBytes,
                packageFiles=package.Select(entry=>entry.Target).OrderBy(path=>path,StringComparer.Ordinal).ToArray(),
                demoFiles=demos.Select(entry=>entry.Target).OrderBy(path=>path,StringComparer.Ordinal).ToArray(),
            };
            File.WriteAllText(
                Path.Combine(outputDirectory,"Omni-"+ProductVersion+".package-manifest.json"),
                JsonUtility.ToJson(manifest,true)+"\n",new UTF8Encoding(false));
            string result=$"Omni distribution exported: package={packagePath} ({packageBytes} bytes, files={package.Count}, " +
                $"sha256={manifest.packageSha256})";
            if(includeDemos)
            {
                result+=$", demos={demosPath} ({demosBytes} bytes, files={demos.Count}, sha256={manifest.demosSha256})";
            }
            return result+", signed=false";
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
                CollectTree(projectRoot,root,entries,seen,PackagePathOf,
                    path=>path!=TimelineSourceRoot&&!path.StartsWith(TimelineSourceRoot+"/",StringComparison.Ordinal));
            }
            for(int index=0;index<s_ProductFiles.Length;index++)
            {
                AddFile(projectRoot,DevelopmentSourceRoot+"/"+s_ProductFiles[index],entries,seen,PackagePathOf);
            }
            CollectVersionedUrp(projectRoot, entries);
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

        private static void CollectVersionedUrp(string projectRoot, List<Entry> entries)
        {
            string relativeRoot=DevelopmentSourceRoot+"/"+VersionedUrpFolder;
            string fullRoot=Path.Combine(projectRoot,relativeRoot);
            // AssetDatabaseの管理外なので、manifestとファイル実体を直接検査します。
            _=PackageContentDigest.Compute(fullRoot);
            var store=new UrpProfileStore(fullRoot);
            var candidates=store.ReadCandidates().ToArray();
            if(candidates.Length==0)
                throw new InvalidDataException("The package has no URP profile: "+relativeRoot);
            foreach(var candidate in candidates)
                if(candidate.IntegrityError!=null)
                    throw new InvalidDataException(candidate.IntegrityError);
            store.ValidateDistributionInventory(candidates.Select(candidate=>candidate.Profile.profileId));
            string injection=PackageContentDigest.Compute(Path.Combine(projectRoot,DevelopmentSourceRoot,"Runtime/Sharders"));
            foreach(var candidate in candidates)
            {
                var profile=candidate.Profile;
                store.ValidateDistributionLayer(profile.converterManifest,"converter",profile.profileId);
                store.ValidateDistributionLayer(profile.shadersManifest,"shaders",profile.profileId);
                if(!UrpProfileManifestResolver.HashesMatch(candidate.ResolvedConverterHash,profile.converterResolvedHash)||
                   !UrpProfileManifestResolver.HashesMatch(candidate.ResolvedShadersHash,profile.shadersResolvedHash))
                    throw new InvalidDataException("同梱 URP の変換器またはシェーダーが記録と一致しません。対象 "+profile.profileId);
                if(!UrpProfileManifestResolver.HashesMatch(injection,profile.injectionSha256))
                    throw new InvalidDataException("Core の共通シェーダーが、同梱 URP を生成したときの内容と一致しません。対象 "+
                        profile.profileId+"。同梱用シェーダーを作り直し、対象の描画を確認してください。");
            }
            string root=PackageContentDigest.ToLongPath(Path.GetFullPath(fullRoot));
            foreach(string file in Directory.EnumerateFiles(root,"*",SearchOption.AllDirectories))
            {
                string relative=file.Substring(root.Length+1).Replace('\\','/');
                UrpProfileManifestResolver.ValidatePath(relative);
                string extension=Path.GetExtension(relative);
                if((extension==".shader"||extension==".shadergraph"||extension==".hlsl")&&
                    File.ReadAllText(file).Contains(DevelopmentSourceRoot+"/",StringComparison.Ordinal))
                    throw new InvalidDataException("A packaged Shader still points to the development Core: "+relative);
                // .meta はこのフォルダでは取込用メタではなく、展開先のGUIDを固定する配布データです。
                entries.Add(new Entry
                {
                    SourceAssetPath=relativeRoot+"/"+relative,
                    SourceFullPath=file,
                    Target=VersionedUrpFolder+"/"+relative,
                });
            }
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

        private static List<Entry> CollectDemoEntries(string projectRoot)
        {
            // 原本が無いデモを出荷しない。通知は依存検査の Asset 一覧へ混ぜず、tar に明示追加する。
            ReadDemoLegalFiles(projectRoot);
            var entries=new List<Entry>();
            var seen=new HashSet<string>(StringComparer.Ordinal);
            if(!Directory.Exists(Path.Combine(projectRoot,DemoSourceRoot)))
            {
                throw new DirectoryNotFoundException("Required demo root is missing: "+DemoSourceRoot);
            }
            CollectTree(projectRoot,DemoSourceRoot,entries,seen,DemoPathOf,IsDistributedDemoPath);
            return entries;
        }

        internal static bool IsDistributedDemoPath(string path)
        {
            return !IsAtOrUnder(path,DemoDevelopmentRoot)&&
                !UnpublishedDemoRoots.Any(root=>IsAtOrUnder(path,root));
        }

        private static bool IsAtOrUnder(string path,string root)
        {
            return path==root||path.StartsWith(root+"/",StringComparison.Ordinal);
        }

        /// <summary>Assets/Omni/Core/X → package 内の X。</summary>
        private static string PackagePathOf(string assetPath)
        {
            const string observer = DevelopmentSourceRoot + "/Runtime/Observer/Prefabs";
            if (assetPath == observer || assetPath.StartsWith(observer + "/", StringComparison.Ordinal))
            {
                return "Samples~/CinemachineObserver" + assetPath.Substring(observer.Length);
            }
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
            string projectRoot,string root,List<Entry> entries,HashSet<string> seen,Func<string,string> map,
            Func<string,bool> include=null)
        {
            AddFolder(projectRoot,root,entries,seen,map);
            string fullRoot=Path.Combine(projectRoot,root);
            foreach(string directory in Directory.GetDirectories(fullRoot,"*",SearchOption.AllDirectories))
            {
                string path=ToAssetPath(projectRoot,directory);
                if(include==null||include(path))
                {
                    AddFolder(projectRoot,path,entries,seen,map);
                }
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
                string path=ToAssetPath(projectRoot,file);
                if(include==null||include(path))
                {
                    AddFile(projectRoot,path,entries,seen,map);
                }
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

        private static void ValidatePaths(string[] paths,bool includeDemos)
        {
            ValidateSecrets(paths);
            string[] denied=
            {
                "Assets/Developer/","Assets/Radial/",
                "Library/","Logs/","Temp/",
            };
            for(int index=0;index<paths.Length;index++)
            {
                // 許可済みの Quick Start のみ、開発ツリーから製品サンプルへ移します。
                if(paths[index]==QuickStartSourceRoot||
                    paths[index].StartsWith(QuickStartSourceRoot+"/",StringComparison.Ordinal))
                {
                    continue;
                }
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
            Require(paths,"Assets/Omni/Core/RadialDiagnostics/UnsupportedConversion.shader");
            // 無いと配布物ではどの変換も保証済みにならない（表が無い＝無効として読む）ので、書き出しで止める。
            Require(paths,DevelopmentSourceRoot+"/"+OmniConversionGuaranteeTable.RelativePath);
            Require(paths,QuickStartSourceRoot+"/QuickStart.unity");
            if(includeDemos)
            {
                Require(paths,"Assets/Omni/Demos/EarthToMoon/EarthToMoon.unity");
            }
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
                if(entry.IsFolder||entry.Target.StartsWith(VersionedUrpFolder+"/",StringComparison.Ordinal))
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
        internal static string RewriteDevelopmentPaths(string text,bool externalExperimental=false)
        {
            return text
                .Replace(DemoSourceRoot,DemoSampleRoot)
                .Replace(ExperimentalSourceRoot,externalExperimental?ExperimentalPackageRoot:ExperimentalSampleRoot)
                .Replace(DevelopmentSourceRoot,PackageAssetRoot);
        }

        private static bool ShouldRewrite(string targetPath,bool demo)
        {
            if(targetPath.StartsWith(VersionedUrpFolder+"/",StringComparison.Ordinal))
                return false;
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
        private static byte[] RewrittenContent(Entry entry,bool demo,List<string> violations,bool externalExperimental=false)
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
            string rewritten=ShouldRewrite(entry.Target,demo)?RewriteDevelopmentPaths(text,externalExperimental):text;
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
            builder.Append("  \"unity\": \"6000.7\",\n");
            builder.Append("  \"unityRelease\": \"1f1\",\n");
            builder.Append("  \"author\": {\"name\": \"").Append(PublisherName).Append("\"},\n");
            // Packaging/packages.json の license と同じ（LICENSE.md はパッケージの直下へ入れます）。
            builder.Append("  \"license\": \"SEE LICENSE IN LICENSE.md\",\n");
            builder.Append("  \"description\": \"Omni holds positions and orientations in Logical coordinates, from very small scales to astronomical ones, and projects them to finite display coordinates for the Scene View, Game View, Player and GPU.\",\n");
            builder.Append("  \"keywords\": [\"rendering\", \"large world\", \"logarithmic\", \"URP\"],\n");
            builder.Append("  \"changelogUrl\": \"https://github.com/AloneCraft/Omni/blob/v").Append(ProductVersion).Append("/CHANGELOG.md\",\n");
            {
                builder.Append("  \"samples\": [{\"displayName\": \"Quick Start\", ");
                builder.Append("\"description\": \"A small scene that shows Omni: bodies from a 2 m sphere to a star-sized sphere one light year away, in one scene.\", ");
                builder.Append("\"path\": \"").Append(QuickStartTarget).Append("\"}, ");
                builder.Append("{\"displayName\": \"Cinemachine Observer\", \"description\": \"Observer rig for Unity Cinemachine.\", ");
                builder.Append("\"path\": \"Samples~/CinemachineObserver\"}],\n");
            }
            builder.Append("  \"dependencies\": {\n");
            for(int index=0;index<s_PackageDependencies.Length;index++)
            {
                builder.Append("    \"").Append(s_PackageDependencies[index][0]).Append("\": \"")
                    .Append(s_PackageDependencies[index][1]).Append('"')
                    .Append(index<s_PackageDependencies.Length-1?",\n":"\n");
            }
            builder.Append("  }\n");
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

        /// <summary>デモだけに適用する NC ライセンスと出典を、リポジトリ内の正本から読みます。</summary>
        private static Dictionary<string,byte[]> ReadDemoLegalFiles(string projectRoot)
        {
            string[][] sources=
            {
                new[]{"DEMO-LICENSE.md","Packaging/DEMO-LICENSE.md"},
                new[]{"CORE-LICENSE.md","LICENSE.md"},
                new[]{"Third-Party Notices.md","Packaging/demo-notices/Third-Party Notices.md"},
                new[]{"Third-Party Notices.txt","Packaging/demo-notices/Third-Party Notices.txt"},
            };
            var result=new Dictionary<string,byte[]>(StringComparer.Ordinal);
            foreach(string[] item in sources)
            {
                string source=Path.Combine(projectRoot,item[1]);
                if(!File.Exists(source))
                {
                    throw new FileNotFoundException("Required demo license or notice is missing: "+item[1],source);
                }
                result.Add(DemoSampleRoot+"/"+item[0],File.ReadAllBytes(source));
            }
            return result;
        }

        private static void WriteDemosUnityPackage(List<Entry> entries,string outputPath,List<string> violations,string projectRoot)
        {
            // 原本欠落や取り込み先の重複では、既存の archive を切り詰める前に失敗する。
            Dictionary<string,byte[]> legalFiles=ReadDemoLegalFiles(projectRoot);
            foreach(string target in legalFiles.Keys)
            {
                if(entries.Any(entry=>string.Equals(entry.Target,target,StringComparison.OrdinalIgnoreCase)))
                {
                    throw new InvalidDataException("Demo license or notice target already exists: "+target);
                }
            }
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
                        byte[] rewritten=RewrittenContent(entry,true,violations,externalExperimental:true);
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
                // 実 Assets や .meta を生成せず、GUID/asset・asset.meta・pathname を archive にだけ足す。
                foreach(var item in legalFiles.OrderBy(pair=>pair.Key,StringComparer.Ordinal))
                {
                    string meta=BuildFileMeta(item.Key);
                    string guid=meta.Split('\n').Single(line=>line.StartsWith("guid: ",StringComparison.Ordinal))
                        .Substring("guid: ".Length).Trim();
                    tar.AddFile(guid+"/asset",item.Value);
                    tar.AddFile(guid+"/asset.meta",Encoding.ASCII.GetBytes(meta));
                    tar.AddFile(guid+"/pathname",Encoding.UTF8.GetBytes(item.Key));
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
