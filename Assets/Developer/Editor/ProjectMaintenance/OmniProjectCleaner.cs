using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using Omni.Converter;
using Omni.Editor.Build;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;

namespace Omni.Development.ProjectMaintenance{
    /// <summary>クリーンで消す対象の選択です。</summary>
    internal readonly struct OmniProjectCleanOptions{
        internal OmniProjectCleanOptions(bool deleteGenerated,bool deleteCaches,bool deleteLogs,
            bool deleteTestResults,bool relaunch){
            this.DeleteGenerated=deleteGenerated;
            this.DeleteCaches=deleteCaches;
            this.DeleteLogs=deleteLogs;
            this.DeleteTestResults=deleteTestResults;
            this.Relaunch=relaunch;
        }

        /// <summary>Omniの生成物（Assets/Radial、ProjectSettings/Omni）を消します。</summary>
        internal bool DeleteGenerated{get;}

        /// <summary>Library、Temp、obj、生成されたcsproj／sln／slnxを消します。</summary>
        internal bool DeleteCaches{get;}

        /// <summary>Logsを消します。</summary>
        internal bool DeleteLogs{get;}

        /// <summary>検証の証跡TestResultsを消します。</summary>
        internal bool DeleteTestResults{get;}

        /// <summary>消し終えた後にUnityを起動し直します。</summary>
        internal bool Relaunch{get;}
    }

    /// <summary>実行前に利用者へ見せる確認結果です。</summary>
    internal sealed class OmniProjectCleanReport{
        internal readonly List<string> Targets=new List<string>();
        internal readonly List<string> RevertedMaterials=new List<string>();
        internal readonly List<string> BrokenReferences=new List<string>();
        internal readonly List<string> Blockers=new List<string>();
        internal int MaterialsToRevert;
        internal string MaterialRevertReason=string.Empty;
        internal long TargetBytes;
        internal int TargetFiles;
        internal bool CameraMotionVectorsInstalled;
    }

    /// <summary>
    /// Omni導入前の状態へ戻すデバッグ用クリーンです。Editor内ではOmniが書き換えた既存資産
    /// （MaterialのShader、URPのCamera MotionVectors resource）だけを戻し、ファイルの削除は
    /// Editor終了後に外部のPowerShellで行います。Editor内でAssets/Radialを消すと、Scene BRGの
    /// 自動準備などが直後に生成物を作り直すためです。
    /// </summary>
    internal static class OmniProjectCleaner{
        private const int GeneratedReferenceListLimit=200;
        private static readonly Regex s_GuidPattern=new Regex(
            @"guid:\s*([0-9a-f]{32})",RegexOptions.Compiled);
        private static readonly string[] s_ReferenceExtensions={
            ".unity",".prefab",".mat",".asset",".controller",".overrideController",".anim",
            ".playable",".vfx",".shadergraph",".shadersubgraph",".lighting",".terrainlayer"
        };

        /// <summary>プロジェクトのルート（Assetsの親）です。</summary>
        internal static string ProjectRoot=>Path.GetFullPath(Path.Combine(Application.dataPath,".."));

        /// <summary>
        /// 消す対象の絶対パスを返します。プロジェクトのルート直下の許可リストだけを返し、
        /// 存在しないもの、リンク、ルートの外は含めません。
        /// </summary>
        internal static List<string> ResolveTargets(string projectRoot,OmniProjectCleanOptions options){
            string root=NormalizeRoot(projectRoot);
            var relative=new List<string>();
            if(options.DeleteGenerated){
                relative.Add(OmniGeneratedAssetPaths.UserDataRoot);
                relative.Add(OmniGeneratedAssetPaths.UserDataRoot+".meta");
                relative.Add(OmniGeneratedAssetPaths.ProjectSettingsRoot);
            }
            if(options.DeleteCaches){
                relative.Add("Library");
                relative.Add("Temp");
                relative.Add("obj");
                foreach(string pattern in new[]{"*.csproj","*.sln","*.slnx"}){
                    foreach(string file in Directory.GetFiles(root,pattern,SearchOption.TopDirectoryOnly)){
                        relative.Add(Path.GetFileName(file));
                    }
                }
            }
            if(options.DeleteLogs){
                relative.Add("Logs");
            }
            if(options.DeleteTestResults){
                relative.Add("TestResults");
            }

            var targets=new List<string>();
            foreach(string item in relative){
                string full=Path.GetFullPath(Path.Combine(root,item));
                if(!IsAllowedTarget(root,full)){
                    throw new InvalidOperationException("Refusing to delete outside the allow list: "+full);
                }
                if(!File.Exists(full)&&!Directory.Exists(full)){
                    continue;
                }
                if(IsReparsePoint(full)){
                    throw new InvalidOperationException("Refusing to delete a link or junction: "+full);
                }
                targets.Add(full);
            }
            return targets;
        }

        /// <summary>
        /// 許可リストの判定です。ルート直下の許可名、または許可されたProject設定だけを通し、
        /// 同梱の正本（Assets/Omni）と、ルートの外は拒否します。
        /// </summary>
        internal static bool IsAllowedTarget(string projectRoot,string fullPath){
            string root=NormalizeRoot(projectRoot);
            string full=Path.GetFullPath(fullPath).TrimEnd(Path.DirectorySeparatorChar);
            if(!full.StartsWith(root+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase)){
                return false;
            }

            string relative=full.Substring(root.Length+1).Replace('\\','/');
            if(relative.StartsWith("Assets/Omni",StringComparison.OrdinalIgnoreCase)){
                return false;
            }
            switch(relative){
                case OmniGeneratedAssetPaths.UserDataRoot:
                case OmniGeneratedAssetPaths.UserDataRoot+".meta":
                case OmniGeneratedAssetPaths.ProjectSettingsRoot:
                case "Library":
                case "Temp":
                case "obj":
                case "Logs":
                case "TestResults":
                    return true;
            }
            if(relative.IndexOf('/')<0&&
               (relative.EndsWith(".csproj",StringComparison.OrdinalIgnoreCase)||
                relative.EndsWith(".sln",StringComparison.OrdinalIgnoreCase)||
                relative.EndsWith(".slnx",StringComparison.OrdinalIgnoreCase))){
                return true;
            }
            return false;
        }

        /// <summary>
        /// 実行前の確認結果を作ります。Material復元はdry runで数だけを調べ、ファイルは変更しません。
        /// </summary>
        internal static OmniProjectCleanReport CreateReport(OmniProjectCleanOptions options){
            var report=new OmniProjectCleanReport();
            CollectBlockers(report);
            OmniMaterialShaderSwitchService.Result dryRun=OmniMaterialShaderSwitchService.RevertAll(true);
            report.MaterialsToRevert=dryRun.Changed;
            if(!dryRun.Succeeded){
                report.MaterialRevertReason=dryRun.Reason;
                report.Blockers.Add("Material revert dry run failed: "+dryRun.Reason);
            }
            report.CameraMotionVectorsInstalled=
                OmniUniversalRendererResourceInstaller.TryValidateInstalled(out _);
            try{
                report.Targets.AddRange(ResolveTargets(ProjectRoot,options));
            }catch(Exception exception){
                report.Blockers.Add(exception.Message);
            }
            foreach(string target in report.Targets){
                Measure(target,ref report.TargetFiles,ref report.TargetBytes);
            }
            if(options.DeleteGenerated){
                report.BrokenReferences.AddRange(FindReferencesToGenerated(ProjectRoot));
            }
            return report;
        }

        /// <summary>
        /// Assets/Radial配下のGUIDを参照する、Assets/Radialの外のYAML資産を返します。
        /// 生成物を消すと、これらの参照が切れます。
        /// </summary>
        internal static List<string> FindReferencesToGenerated(string projectRoot){
            string root=NormalizeRoot(projectRoot);
            // 列挙結果と前方一致で比べるため、区切り文字をOSの形へ揃えます。
            string generated=Path.GetFullPath(Path.Combine(root,OmniGeneratedAssetPaths.UserDataRoot));
            var guids=new HashSet<string>(StringComparer.Ordinal);
            if(Directory.Exists(generated)){
                foreach(string meta in Directory.GetFiles(generated,"*.meta",SearchOption.AllDirectories)){
                    foreach(string line in File.ReadLines(meta)){
                        if(line.StartsWith("guid:",StringComparison.Ordinal)){
                            guids.Add(line.Substring(5).Trim());
                            break;
                        }
                    }
                }
            }

            var result=new List<string>();
            string assets=Path.Combine(root,"Assets");
            if(guids.Count==0||!Directory.Exists(assets)){
                return result;
            }
            string generatedPrefix=generated+Path.DirectorySeparatorChar;
            foreach(string file in Directory.EnumerateFiles(assets,"*",SearchOption.AllDirectories)){
                if(file.StartsWith(generatedPrefix,StringComparison.OrdinalIgnoreCase)||
                   Array.IndexOf(s_ReferenceExtensions,Path.GetExtension(file))<0||
                   !IsYamlText(file)){
                    continue;
                }
                foreach(Match match in s_GuidPattern.Matches(File.ReadAllText(file))){
                    if(guids.Contains(match.Groups[1].Value)){
                        result.Add(file.Substring(root.Length+1).Replace('\\','/'));
                        break;
                    }
                }
                if(result.Count>=GeneratedReferenceListLimit){
                    break;
                }
            }
            return result;
        }

        /// <summary>
        /// Editor終了後に動く後始末用PowerShellの本文を作ります。PowerShell 5.1がBOMなしUTF-8を
        /// 誤読するため本文はASCIIだけで書き、パスはUTF-16のBase64で埋め込みます。
        /// </summary>
        internal static string BuildCleanupScript(int unityProcessId,string projectRoot,
            IReadOnlyList<string> targets,string logPath,string relaunchExecutable){
            var script=new StringBuilder();
            script.AppendLine("$ErrorActionPreference = 'Continue'");
            script.AppendLine("function D([string]$b){ [Text.Encoding]::Unicode.GetString([Convert]::FromBase64String($b)) }");
            script.AppendLine("$root = D '"+Encode(NormalizeRoot(projectRoot))+"'");
            script.AppendLine("$log = D '"+Encode(logPath)+"'");
            script.AppendLine("function Log([string]$m){ Add-Content -LiteralPath $log -Value ((Get-Date -Format o) + ' ' + $m) -Encoding UTF8 }");
            script.AppendLine("Log ('start pid="+unityProcessId+" root=' + $root)");
            // Unity本体と、同じプロジェクトを開くAssetImportWorkerが終わるまで待ちます（上限300秒）。
            script.AppendLine("for ($i = 0; $i -lt 300; $i++) {");
            script.AppendLine("  $alive = Get-Process -Id "+unityProcessId+" -ErrorAction SilentlyContinue");
            script.AppendLine("  $workers = Get-CimInstance Win32_Process -Filter \"Name='Unity.exe'\" | Where-Object { $_.CommandLine -and $_.CommandLine.Replace('/', '\\').ToLowerInvariant().Contains($root.ToLowerInvariant()) }");
            script.AppendLine("  if (-not $alive -and -not $workers) { break }");
            script.AppendLine("  Start-Sleep -Seconds 1");
            script.AppendLine("}");
            script.AppendLine("if (Get-Process -Id "+unityProcessId+" -ErrorAction SilentlyContinue) { Log 'abort: Unity did not exit within 300 seconds'; exit 1 }");
            script.AppendLine("$failed = 0");
            foreach(string target in targets){
                script.AppendLine("$t = D '"+Encode(target)+"'");
                script.AppendLine("for ($r = 0; $r -lt 5 -and (Test-Path -LiteralPath $t); $r++) { Remove-Item -LiteralPath $t -Recurse -Force -ErrorAction SilentlyContinue; if (Test-Path -LiteralPath $t) { Start-Sleep -Seconds 2 } }");
                script.AppendLine("if (Test-Path -LiteralPath $t) { $failed++; Log ('failed ' + $t) } else { Log ('deleted ' + $t) }");
            }
            script.AppendLine("Log ('done failed=' + $failed)");
            if(!string.IsNullOrEmpty(relaunchExecutable)){
                script.AppendLine("$exe = D '"+Encode(relaunchExecutable)+"'");
                script.AppendLine("Start-Process -FilePath $exe -ArgumentList @('-projectPath', ('\"' + $root + '\"'))");
                script.AppendLine("Log 'relaunched Unity'");
            }
            return script.ToString();
        }

        /// <summary>
        /// Omniの変更を戻し、後始末用スクリプトを起動してEditorを終了します。
        /// 戻す処理が一つでも失敗したら、何も消さずに理由を返します。
        /// </summary>
        internal static bool TryExecute(OmniProjectCleanOptions options,out string message){
            var report=new OmniProjectCleanReport();
            CollectBlockers(report);
            if(report.Blockers.Count>0){
                message=string.Join("\n",report.Blockers);
                return false;
            }

            List<string> targets;
            try{
                targets=ResolveTargets(ProjectRoot,options);
            }catch(Exception exception){
                message=exception.Message;
                return false;
            }

            OmniMaterialShaderSwitchService.Result reverted=OmniMaterialShaderSwitchService.RevertAll(false);
            if(!reverted.Succeeded){
                message="Material revert failed. Nothing was deleted: "+reverted.Reason;
                return false;
            }
            OmniUniversalRendererResourceInstaller.RestoreDefault();
            if(!IsCameraMotionVectorsDefault()){
                message="URP Camera MotionVectors resource was not restored. Nothing was deleted.";
                return false;
            }
            AssetDatabase.SaveAssets();

            string stamp=DateTime.Now.ToString("yyyyMMdd-HHmmss");
            string scriptPath=Path.Combine(Path.GetTempPath(),"OmniProjectClean-"+stamp+".ps1");
            string logPath=Path.Combine(Path.GetTempPath(),"OmniProjectClean-"+stamp+".log");
            string relaunch=null;
            if(options.Relaunch){
                relaunch=EditorApplication.applicationPath;
            }
            File.WriteAllText(scriptPath,
                BuildCleanupScript(Process.GetCurrentProcess().Id,ProjectRoot,targets,logPath,relaunch),
                Encoding.ASCII);
            var start=new ProcessStartInfo("powershell.exe",
                "-NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File \""+scriptPath+"\""){
                UseShellExecute=false,
                CreateNoWindow=true,
            };
            Process.Start(start);
            message="Reverted "+reverted.Changed+" material(s). Cleanup log: "+logPath;
            UnityEngine.Debug.Log("[Omni] Project clean started. "+message);
            EditorApplication.Exit(0);
            return true;
        }

        private static void CollectBlockers(OmniProjectCleanReport report){
            if(Application.platform!=RuntimePlatform.WindowsEditor){
                report.Blockers.Add("Project clean currently supports the Windows Editor only.");
            }
            if(EditorApplication.isPlayingOrWillChangePlaymode){
                report.Blockers.Add("Exit Play Mode first.");
            }
            if(EditorApplication.isCompiling||EditorApplication.isUpdating){
                report.Blockers.Add("Wait until compilation and asset import finish.");
            }
            for(int index=0;index<SceneManager.sceneCount;index++){
                Scene scene=SceneManager.GetSceneAt(index);
                if(scene.isDirty){
                    report.Blockers.Add("Save or discard the unsaved Scene first: "+scene.path);
                }
            }
        }

        private static bool IsCameraMotionVectorsDefault(){
            if(!GraphicsSettings.TryGetRenderPipelineSettings(
                   out UniversalRendererResources resources)||resources==null){
                return false;
            }
            string actual=AssetDatabase.GetAssetPath(resources.cameraMotionVector);
            return actual==OmniUniversalRendererResourceInstaller.DefaultCameraMotionShaderPath;
        }

        private static void Measure(string path,ref int files,ref long bytes){
            if(File.Exists(path)){
                files++;
                bytes+=new FileInfo(path).Length;
                return;
            }
            foreach(string file in Directory.EnumerateFiles(path,"*",SearchOption.AllDirectories)){
                files++;
                bytes+=new FileInfo(file).Length;
            }
        }

        private static bool IsYamlText(string path){
            using(var stream=File.OpenRead(path)){
                var header=new byte[5];
                int read=stream.Read(header,0,header.Length);
                return read==5&&Encoding.ASCII.GetString(header)=="%YAML";
            }
        }

        private static bool IsReparsePoint(string path){
            return (File.GetAttributes(path)&FileAttributes.ReparsePoint)!=0;
        }

        private static string NormalizeRoot(string projectRoot){
            return Path.GetFullPath(projectRoot).TrimEnd(Path.DirectorySeparatorChar,Path.AltDirectorySeparatorChar);
        }

        private static string Encode(string value){
            return Convert.ToBase64String(Encoding.Unicode.GetBytes(value));
        }
    }
}
