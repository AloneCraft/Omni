using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace Omni.Asteria.Editor{
    /// <summary>
    /// WebGPU ビルドの容量の分類と build-report.json の内容（DevelopmentDocs/Plans/AsteriaBlenderKit.md「予算内訳」）。
    /// Unity に依存しない純関数にして、ビルドしなくても EditMode テストで検証できるようにする。
    /// categories は packedAssets（圧縮前の包んだ大きさ）の型による分類、outputFiles は出力フォルダの実ファイルの拡張子ごとの合計（圧縮後。予算の判定に使う値）。
    /// </summary>
    public static class AsteriaBuildReport{
        public const string Texture="texture",Mesh="mesh",Audio="audio",Shader="shader",Material="material",Animation="animation",Other="other";
        /// <summary>分類の表示順。</summary>
        public static readonly string[] Categories={Texture,Mesh,Audio,Shader,Material,Animation,Other};

        /// <summary>Unity の型名（BuildReport の PackedAssetInfo.type.Name）を分類へ。</summary>
        public static string Classify(string typeName){
            switch(typeName){
                case "Texture2D":case "Texture3D":case "Cubemap":case "Texture2DArray":case "CubemapArray":case "RenderTexture":case "Sprite":case "Texture":
                    return Texture;
                case "Mesh":return Mesh;
                case "AudioClip":return Audio;
                case "Shader":case "ShaderVariantCollection":case "ComputeShader":return Shader;
                case "Material":return Material;
                case "AnimationClip":case "AnimatorController":case "RuntimeAnimatorController":return Animation;
                default:return Other;
            }
        }

        /// <summary>出力の合計が上限に達した（以上）か。「200 MB 未満にする」の既存の意味と同じ。</summary>
        public static bool IsOverLimit(long totalBytes,AsteriaQualityBudget tier)=>tier.LimitBytes>0&&totalBytes>=tier.LimitBytes;

        public static bool IsOverTarget(long totalBytes,AsteriaQualityBudget tier)=>tier.TargetBytes>0&&totalBytes>=tier.TargetBytes;

        /// <summary>
        /// GitHub Pages への公開の検査。Applies は公開するティア（<see cref="AsteriaQualityBudget.Publishable"/>）か。公開するティアだけが、合計が repositoryBytes 未満・最大のファイルが fileBytes 未満を満たす必要がある。
        /// </summary>
        public readonly struct PagesCheck{
            public readonly bool Applies;
            public readonly long TotalBytes;
            public readonly string LargestName;
            public readonly long LargestBytes;
            public PagesCheck(bool applies,long totalBytes,string largestName,long largestBytes){this.Applies=applies;this.TotalBytes=totalBytes;this.LargestName=largestName;this.LargestBytes=largestBytes;}
            public double RepositoryRatio=>(double)this.TotalBytes/AsteriaQualityBudget.PagesRepositoryBytes;
            public bool TotalOk=>this.TotalBytes<AsteriaQualityBudget.PagesRepositoryBytes;
            public bool FileOk=>this.LargestBytes<AsteriaQualityBudget.PagesFileBytes;
            public bool FileWarning=>this.LargestBytes>=AsteriaQualityBudget.PagesFileWarningBytes;
            /// <summary>公開するティアが検査を満たさない（ビルド失敗の条件）。</summary>
            public bool Violated=>this.Applies&&!(this.TotalOk&&this.FileOk);
        }

        /// <summary>出力の実ファイルから Pages の検査を求める。</summary>
        public static PagesCheck EvaluatePages(IEnumerable<(string name,long bytes)> files,AsteriaQualityBudget tier){
            long total=0,largest=0;string largestName="";
            foreach((string name,long bytes) in files){
                total+=bytes;
                if(bytes>largest){largest=bytes;largestName=name;}
            }
            return new PagesCheck(tier.Publishable,total,largestName,largest);
        }

        /// <summary>型名の別の集計（分類 → バイト）。表示順に全分類を含める（0 でも）。</summary>
        public static Dictionary<string,ulong> SumByCategory(IEnumerable<(string typeName,ulong bytes)> packed){
            var sums=Categories.ToDictionary(c=>c,c=>0UL);
            foreach((string typeName,ulong bytes) in packed){sums[Classify(typeName)]+=bytes;}
            return sums;
        }

        /// <summary>実ファイルの拡張子ごとの合計（バイト、大きい順）。拡張子が無いものは "(なし)"。</summary>
        public static List<(string extension,long bytes)> SumByExtension(IEnumerable<(string name,long bytes)> files){
            return files.GroupBy(f=>{string e=System.IO.Path.GetExtension(f.name).ToLowerInvariant();return e.Length==0?"(なし)":e;})
                .Select(g=>(g.Key,g.Sum(f=>f.bytes))).OrderByDescending(p=>p.Item2).ThenBy(p=>p.Item1,StringComparer.Ordinal).ToList();
        }

        /// <summary>
        /// build-report.json。packed は (元の資産のパス, 型名, バイト)、kitPrefix のパス以下はキットの内訳（メッシュ・テクスチャ・その他）として別に出す。
        /// </summary>
        public static string Describe(string target,long total,AsteriaQualityBudget tier,IReadOnlyList<(string source,string typeName,ulong bytes)> packed,
                                      IEnumerable<(string name,long bytes)> files,string kitPrefix){
            List<(string name,long bytes)> fileList=files.ToList();
            PagesCheck pages=EvaluatePages(fileList,tier);
            var b=new StringBuilder();
            b.Append("{\n  \"target\": ").Append(Q(target)).Append(",\n");
            b.Append("  \"tier\": {\"id\": ").Append(Q(tier.Id)).Append(", \"limitBytes\": ").Append(tier.LimitBytes).Append(", \"targetBytes\": ").Append(tier.TargetBytes)
             .Append(", \"textureMaxSize\": ").Append(tier.TextureMaxSize).Append(", \"firstLod\": ").Append(tier.FirstLod)
             .Append(", \"variantsPerType\": ").Append(tier.VariantsPerType).Append(", \"trimSheets\": ").Append(tier.TrimSheets).Append("},\n");
            b.Append("  \"outputBytes\": ").Append(total).Append(",\n  \"limitBytes\": ").Append(tier.LimitBytes).Append(",\n");
            b.Append("  \"withinBudget\": ").Append(IsOverLimit(total,tier)?"false":"true").Append(",\n");
            b.Append("  \"pages\": {\"applies\": ").Append(pages.Applies?"true":"false").Append(", \"totalBytes\": ").Append(pages.TotalBytes)
             .Append(", \"repositoryBudgetBytes\": ").Append(AsteriaQualityBudget.PagesRepositoryBytes)
             .Append(", \"repositoryRatio\": ").Append(pages.RepositoryRatio.ToString("F4",CultureInfo.InvariantCulture))
             .Append(", \"largestFile\": ").Append(Q(pages.LargestName)).Append(", \"largestFileBytes\": ").Append(pages.LargestBytes)
             .Append(", \"fileLimitBytes\": ").Append(AsteriaQualityBudget.PagesFileBytes)
             .Append(", \"fileWarning\": ").Append(pages.FileWarning?"true":"false")
             .Append(", \"ok\": ").Append(pages.TotalOk&&pages.FileOk?"true":"false").Append("},\n");
            Dictionary<string,ulong> categories=SumByCategory(packed.Select(p=>(p.typeName,p.bytes)));
            b.Append("  \"categories\": [\n");
            AppendRows(b,Categories.Select(c=>(c,categories[c])));
            b.Append("  ],\n");
            var kit=packed.Where(p=>kitPrefix!=null&&p.source.StartsWith(kitPrefix,StringComparison.Ordinal)).ToList();
            Dictionary<string,ulong> kitCategories=SumByCategory(kit.Select(p=>(p.typeName,p.bytes)));
            b.Append("  \"kit\": {\"bytes\": ").Append(kit.Aggregate(0UL,(a,p)=>a+p.bytes)).Append(", \"categories\": [\n");
            AppendRows(b,Categories.Select(c=>(c,kitCategories[c])),"      ");
            b.Append("  ]},\n");
            b.Append("  \"outputFiles\": [\n");
            AppendRows(b,SumByExtension(fileList).Select(p=>(p.extension,(ulong)p.bytes)));
            b.Append("  ],\n");
            b.Append("  \"types\": [\n");
            AppendRows(b,packed.GroupBy(p=>p.typeName).Select(g=>(g.Key,g.Aggregate(0UL,(a,p)=>a+p.bytes))).OrderByDescending(p=>p.Item2));
            b.Append("  ],\n  \"assets\": [\n");
            AppendRows(b,packed.GroupBy(p=>p.source).Select(g=>(g.Key,g.Aggregate(0UL,(a,p)=>a+p.bytes))).OrderByDescending(p=>p.Item2).Take(80));
            b.Append("  ]\n}\n");
            return b.ToString();
        }

        private static void AppendRows(StringBuilder b,IEnumerable<(string name,ulong bytes)> rows,string indent="    "){
            bool first=true;
            foreach((string name,ulong bytes) in rows){
                if(!first){b.Append(",\n");}first=false;
                b.Append(indent).Append("{\"name\": ").Append(Q(name)).Append(", \"bytes\": ").Append(bytes.ToString(CultureInfo.InvariantCulture)).Append('}');
            }
            b.Append('\n');
        }

        private static string Q(string text)=>"\""+text.Replace("\\","/").Replace("\"","'")+"\"";
    }
}
