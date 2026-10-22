using System;
using System.Collections.Generic;

namespace Omni.ContentDelivery.Editor{
    /// <summary>Addressables の 1 グループ（= 1 つ以上のバンドル）に入れる資産の計画。Unity の API を使わない値（分割の計算を EditMode で確かめるため）。</summary>
    public sealed class ContentGroupPlan{
        /// <summary>グループ名。デモ専用は "デモ名.用途.NN"、共通は "Shared.用途.NN"。</summary>
        public string Group;
        /// <summary>共通リポジトリへ移すグループか（true なら共通の基底 SharedToken から読む）。</summary>
        public bool Shared;
        /// <summary>資産に付けるラベル（実行時は <c>ContentService.LoadAll</c> がこのラベルで読む）。</summary>
        public string Label;
        public readonly List<string> AssetPaths=new();
        /// <summary>true なら資産ごとに別のバンドル（大きな資産を個別に取りたいとき）。</summary>
        public bool PackSeparately;
    }

    /// <summary>資産の見積もり（パスとバイト）。</summary>
    public readonly struct ContentAssetSize{
        public readonly string Path;
        public readonly long Bytes;
        public ContentAssetSize(string path,long bytes){this.Path=path;this.Bytes=bytes;}
    }

    public static class ContentDeliveryPlan{
        /// <summary>1 バンドルの上限（GitHub の 1 ファイル 100 MB 未満に対し、見積もりの誤差を見て 64 MB を目安にする）。</summary>
        public const long DefaultBundleBudgetBytes=64L*1024*1024;
        /// <summary>ビルド後の検査で失敗にする 1 ファイルの上限（GitHub の上限 100 MB 未満）。</summary>
        public const long FileLimitBytes=100L*1000*1000;
        /// <summary>1 つのリポジトリの公開物の合計の上限（1 GB 未満）。</summary>
        public const long RepositoryLimitBytes=1000L*1000*1000;

        /// <summary>
        /// 資産を予算以下の組に分ける（名前順に詰める。決定的）。1 つで予算を超える資産は単独の組にして <paramref name="oversized"/> に入れる
        /// （1 つの資産は 1 つのバンドルにしか入れられないので分けられない。呼び出し側が警告か失敗にする）。
        /// </summary>
        public static List<List<ContentAssetSize>> Split(IEnumerable<ContentAssetSize> assets,long budgetBytes,List<ContentAssetSize> oversized=null){
            if(assets==null){throw new ArgumentNullException(nameof(assets));}
            if(budgetBytes<=0){throw new ArgumentOutOfRangeException(nameof(budgetBytes));}
            var sorted=new List<ContentAssetSize>(assets);
            sorted.Sort((a,b)=>string.CompareOrdinal(a.Path,b.Path));
            var groups=new List<List<ContentAssetSize>>();
            List<ContentAssetSize> current=null;
            long currentBytes=0;
            foreach(ContentAssetSize asset in sorted){
                if(asset.Bytes>budgetBytes){
                    oversized?.Add(asset);
                    groups.Add(new List<ContentAssetSize>{asset});
                    current=null;
                    continue;
                }
                if(current==null||currentBytes+asset.Bytes>budgetBytes){
                    current=new List<ContentAssetSize>();groups.Add(current);currentBytes=0;
                }
                current.Add(asset);currentBytes+=asset.Bytes;
            }
            return groups;
        }

        /// <summary>分けた組からグループ計画を作る。組が 1 つなら名前に番号を付けない。</summary>
        public static List<ContentGroupPlan> ToGroups(string baseName,bool shared,string label,List<List<ContentAssetSize>> parts){
            var result=new List<ContentGroupPlan>();
            for(int i=0;i<parts.Count;i++){
                var plan=new ContentGroupPlan{Group=parts.Count==1?baseName:baseName+"."+i.ToString("00"),Shared=shared,Label=label};
                foreach(ContentAssetSize asset in parts[i]){plan.AssetPaths.Add(asset.Path);}
                result.Add(plan);
            }
            return result;
        }

        /// <summary>公開物（ファイル名とバイト）の検査: 合計 &lt; 1 GB かつ最大のファイル &lt; 100 MB。違反の説明を返す（無ければ空）。</summary>
        public static string CheckPublishable(IEnumerable<KeyValuePair<string,long>> files){
            long total=0;string largestName=string.Empty;long largest=-1;
            foreach(KeyValuePair<string,long> file in files){
                total+=file.Value;
                if(file.Value>largest){largest=file.Value;largestName=file.Key;}
            }
            var errors=new List<string>();
            if(total>=RepositoryLimitBytes){errors.Add("合計 "+total+" バイトが 1 GB 未満ではありません");}
            if(largest>=FileLimitBytes){errors.Add("最大のファイル "+largestName+" "+largest+" バイトが 100 MB 未満ではありません");}
            return string.Join("; ",errors);
        }
    }
}
