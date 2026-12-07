using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.AddressableAssets;
using UnityEditor.AddressableAssets.Build;
using UnityEditor.AddressableAssets.Settings;
using UnityEditor.AddressableAssets.Settings.GroupSchemas;
using UnityEngine;

namespace Omni.ContentDelivery.Editor{
    /// <summary>
    /// Addressables の設定を計画（<see cref="ContentGroupPlan"/>）から作り直し、コンテンツをビルドする（デモ共通。DevelopmentDocs/Plans/AsteriaContentDelivery.md）。
    /// 出力: Build/Content/&lt;デモ&gt;/&lt;ビルド対象&gt;/ （デモ専用）と Build/Content/Shared/&lt;ビルド対象&gt;/ （共通）。カタログはデモ専用側に置く。
    /// バンドルの読み込み先は ContentDelivery のトークン（実行時に基底へ置換）。デモ専用と共通で別のプロファイル変数を使う。
    /// </summary>
    public static class ContentDeliveryBuilder{
        private const string LogPrefix="[ContentDelivery] ";
        public const string DemoBuildVariable="Omni.Demo.BuildPath";
        public const string DemoLoadVariable="Omni.Demo.LoadPath";
        public const string SharedBuildVariable="Omni.Shared.BuildPath";
        public const string SharedLoadVariable="Omni.Shared.LoadPath";
        public static string ContentRoot=>"Build/Content";

        /// <summary>デモ専用バンドルの出力先（ビルド対象は Addressables の [BuildTarget] トークン）。</summary>
        public static string DemoBuildFolder(string demo)=>ContentRoot+"/"+demo+"/[BuildTarget]";
        public static string SharedBuildFolder=>ContentRoot+"/Shared/[BuildTarget]";

        /// <summary>設定を作る／取る。再ビルドで同じカタログ名になるよう playerVersion を固定する（catalog_&lt;playerVersion&gt;.json）。</summary>
        public static AddressableAssetSettings EnsureSettings(string demo,string playerVersion){
            AddressableAssetSettings settings=AddressableAssetSettingsDefaultObject.GetSettings(true);
            if(settings==null){throw new InvalidOperationException("Addressables の設定を作れません。");}
            string profile=settings.activeProfileId;
            Define(settings,DemoBuildVariable,DemoBuildFolder(demo));
            Define(settings,DemoLoadVariable,ContentService.DemoToken+"/[BuildTarget]");
            Define(settings,SharedBuildVariable,SharedBuildFolder);
            Define(settings,SharedLoadVariable,ContentService.SharedToken+"/[BuildTarget]");
            settings.profileSettings.SetValue(profile,DemoBuildVariable,DemoBuildFolder(demo));
            settings.profileSettings.SetValue(profile,DemoLoadVariable,ContentService.DemoToken+"/[BuildTarget]");
            settings.profileSettings.SetValue(profile,SharedBuildVariable,SharedBuildFolder);
            settings.profileSettings.SetValue(profile,SharedLoadVariable,ContentService.SharedToken+"/[BuildTarget]");
            settings.BuildRemoteCatalog=true;
            settings.RemoteCatalogBuildPath.SetVariableByName(settings,DemoBuildVariable);
            settings.RemoteCatalogLoadPath.SetVariableByName(settings,DemoLoadVariable);
            settings.OverridePlayerVersion=playerVersion;
            settings.DisableCatalogUpdateOnStartup=false;
            settings.ContiguousBundles=true;
            // コンテンツは自分でビルドする（Player のビルドに任せない: 失敗の原因を分けて見る）。
            settings.BuildAddressablesWithPlayerBuild=AddressableAssetSettings.PlayerBuildOption.DoNotBuildWithPlayer;
            EditorUtility.SetDirty(settings);
            return settings;
        }

        private static void Define(AddressableAssetSettings settings,string name,string value){
            if(!settings.profileSettings.GetVariableNames().Contains(name)){settings.profileSettings.CreateValue(name,value);}
        }

        /// <summary>
        /// 計画のグループを作り直す。<paramref name="prefixes"/> で始まる既存のグループのうち計画に無いものは消す（古い分割の残りを持ち越さない）。
        /// </summary>
        public static void Apply(AddressableAssetSettings settings,IReadOnlyList<ContentGroupPlan> plans,params string[] prefixes){
            var wanted=new HashSet<string>(plans.Select(p=>p.Group));
            foreach(AddressableAssetGroup stale in settings.groups.Where(g=>g!=null&&!g.ReadOnly&&!wanted.Contains(g.Name)&&prefixes.Any(p=>g.Name.StartsWith(p,StringComparison.Ordinal))).ToList()){
                settings.RemoveGroup(stale);
            }
            foreach(ContentGroupPlan plan in plans){
                AddressableAssetGroup group=settings.FindGroup(plan.Group)??settings.CreateGroup(plan.Group,false,false,false,null,typeof(BundledAssetGroupSchema),typeof(ContentUpdateGroupSchema));
                var schema=group.GetSchema<BundledAssetGroupSchema>();
                schema.BuildPath.SetVariableByName(settings,plan.Shared?SharedBuildVariable:DemoBuildVariable);
                schema.LoadPath.SetVariableByName(settings,plan.Shared?SharedLoadVariable:DemoLoadVariable);
                schema.BundleMode=plan.PackSeparately?BundledAssetGroupSchema.BundlePackingMode.PackSeparately:BundledAssetGroupSchema.BundlePackingMode.PackTogether;
                // WebGL は LZMA を使えない。LZ4（チャンク圧縮）なら部分読みもできる。
                schema.Compression=BundledAssetGroupSchema.BundleCompressionMode.LZ4;
                schema.UseAssetBundleCache=true;
                schema.UseAssetBundleCrc=false;
                schema.IncludeInBuild=true;
                foreach(AddressableAssetEntry old in group.entries.ToList()){group.RemoveAssetEntry(old,false);}
                settings.AddLabel(plan.Label,false);
                foreach(string path in plan.AssetPaths){
                    string guid=AssetDatabase.AssetPathToGUID(path);
                    if(string.IsNullOrEmpty(guid)){throw new InvalidOperationException("資産が見つかりません: "+path);}
                    AddressableAssetEntry entry=settings.CreateOrMoveEntry(guid,group,false,false);
                    entry.address=Path.GetFileNameWithoutExtension(path);
                    entry.SetLabel(plan.Label,true,false,false);
                }
                EditorUtility.SetDirty(group);
            }
            settings.SetDirty(AddressableAssetSettings.ModificationEvent.BatchModification,null,true,true);
            AssetDatabase.SaveAssets();
        }

        /// <summary>コンテンツをビルドする。失敗なら例外。出力フォルダ（ビルド対象を解決したもの）の一覧を返す。</summary>
        public static List<string> Build(AddressableAssetSettings settings,string demo){
            AddressableAssetSettings.CleanPlayerContent(settings.ActivePlayerDataBuilder);
            // 出力フォルダは作り直す（古いバンドルが残ると、使われないファイルまで公開物に入る）。
            string targetName=EditorUserBuildSettings.activeBuildTarget.ToString();
            foreach(string stale in new[]{ContentRoot+"/"+demo+"/"+targetName,ContentRoot+"/Shared/"+targetName}){
                if(Directory.Exists(stale)){Directory.Delete(stale,true);}
            }
            AddressablesPlayerBuildResult result;
            AddressableAssetSettings.BuildPlayerContent(out result);
            if(!string.IsNullOrEmpty(result.Error)){throw new InvalidOperationException("Addressables のビルドに失敗: "+result.Error);}
            string target=EditorUserBuildSettings.activeBuildTarget.ToString();
            var folders=new List<string>();
            foreach(string root in new[]{ContentRoot+"/"+demo+"/"+target,ContentRoot+"/Shared/"+target}){
                if(Directory.Exists(root)){folders.Add(root);}
            }
            Debug.Log(LogPrefix+"ビルドしました: "+string.Join(", ",folders)+" 出力ファイル "+result.OutputPath);
            return folders;
        }

        /// <summary>出力フォルダ内のファイルを公開の条件（合計 1 GB 未満・最大 100 MB 未満）で検査する。違反は例外。</summary>
        public static string VerifyPublishable(IEnumerable<string> folders){
            var files=new List<KeyValuePair<string,long>>();
            foreach(string folder in folders){
                foreach(string file in Directory.GetFiles(folder,"*",SearchOption.AllDirectories)){files.Add(new KeyValuePair<string,long>(file,new FileInfo(file).Length));}
            }
            string violation=ContentDeliveryPlan.CheckPublishable(files);
            if(violation.Length>0){throw new InvalidOperationException("公開の条件を満たしません: "+violation);}
            long total=files.Sum(f=>f.Value);
            KeyValuePair<string,long> largest=files.OrderByDescending(f=>f.Value).FirstOrDefault();
            return $"{files.Count} ファイル、合計 {total/1048576.0:F2} MB、最大 {Path.GetFileName(largest.Key)} {largest.Value/1048576.0:F2} MB";
        }
    }
}
