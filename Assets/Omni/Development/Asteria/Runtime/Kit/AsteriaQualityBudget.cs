using System;
using System.Collections.Generic;
using System.Globalization;

namespace Omni.Asteria{
    /// <summary>
    /// 容量ティア（DevelopmentDocs/Plans/AsteriaBlenderKit.md「容量ティア」）。WebGPU 版の出力の合計の上限と、キット（Blender 製の基礎メッシュと基準テクスチャ）の採用範囲を決める。
    /// マスターは 1 つだけで、ティアの違いは「取り込み設定とキットの採用範囲」だけで作る（Blender を再実行しない）:
    /// テクスチャの最大サイズ、LOD の採用範囲、建物の型ごとの変種数、トリムシートの枚数。
    /// ティアは建物の配置（AsteriaCityGrammar の出力）に入力されない。ティアが変えるのは「どの変種のメッシュで描くか」の写像だけ（<see cref="SlotFor"/>）。
    /// </summary>
    public sealed class AsteriaQualityBudget{
        public const long MiB=1024L*1024;
        public const int LastLod=2;
        /// <summary>GitHub Pages に公開するときの、リポジトリ全体の予算（バイト。ユーザー判断 2026-10-22: 1 GB 以内）。公開するティアの出力の合計はこれ未満にする。</summary>
        public const long PagesRepositoryBytes=1024*MiB;
        /// <summary>GitHub の 1 ファイルの上限（100 MB）。公開するティアの最大のファイルはこれ未満にする（LFS は Pages で実体を配信できない）。</summary>
        public const long PagesFileBytes=100*MiB;
        /// <summary>最大のファイルがこの大きさ以上なら警告する（Pages の 1 ファイル上限の 8 割。分割を検討する）。</summary>
        public const long PagesFileWarningBytes=80*MiB;

        /// <summary>ビルド引数 -asteriaTier の既定（従来の固定 200 MB と同じ）。</summary>
        public const string DefaultTierId="web";

        /// <summary>識別子（web・1gb・2gb、任意値は "<MB>mb"）。</summary>
        public readonly string Id;
        /// <summary>出力の合計の上限（バイト）。これ以上はビルド失敗。</summary>
        public readonly long LimitBytes;
        /// <summary>これを超えたら警告（目標）。</summary>
        public readonly long TargetBytes;
        /// <summary>キットのテクスチャの最大サイズ（px）。</summary>
        public readonly int TextureMaxSize;
        /// <summary>採用する LOD の最初（0 = LOD0 から）。LOD2 までを採用する。</summary>
        public readonly int FirstLod;
        /// <summary>建物の型ごとに採用する変種の数（マスターの変種の先頭から）。</summary>
        public readonly int VariantsPerType;
        /// <summary>採用するトリムシートの組数（M1 は 1 組）。</summary>
        public readonly int TrimSheets;
        /// <summary>GitHub Pages へ公開するティアか。公開するティアは、ビルドで Pages の検査（合計 &lt; 1 GB、最大のファイル &lt; 100 MB）を満たさなければ失敗にする。公開しないティア（2gb）はローカルの確認用。</summary>
        public readonly bool Publishable;

        private AsteriaQualityBudget(string id,long limitBytes,long targetBytes,int textureMaxSize,int firstLod,int variantsPerType,int trimSheets,bool publishable){
            this.Id=id;this.LimitBytes=limitBytes;this.TargetBytes=targetBytes;this.TextureMaxSize=textureMaxSize;
            this.FirstLod=firstLod;this.VariantsPerType=variantsPerType;this.TrimSheets=trimSheets;this.Publishable=publishable;
        }

        public static readonly AsteriaQualityBudget Web=new AsteriaQualityBudget("web",200*MiB,100*MiB,1024,1,2,1,true);
        public static readonly AsteriaQualityBudget OneGigabyte=new AsteriaQualityBudget("1gb",1024*MiB,512*MiB,2048,0,3,1,true);
        public static readonly AsteriaQualityBudget TwoGigabytes=new AsteriaQualityBudget("2gb",2048*MiB,1024*MiB,4096,0,4,1,false);

        /// <summary>定義済みのティア（上限の小さい順）。</summary>
        public static IReadOnlyList<AsteriaQualityBudget> Tiers{get;}=new[]{Web,OneGigabyte,TwoGigabytes};

        /// <summary>
        /// 任意の上限（バイト）のティア。採用範囲は、上限が収まる最大の定義済みティアのもの（どれにも収まらなければ web）。
        /// 目標は上限の半分。
        /// </summary>
        public static AsteriaQualityBudget ForLimit(long limitBytes){
            if(limitBytes<=0){throw new ArgumentOutOfRangeException(nameof(limitBytes),"上限は正の値です。");}
            AsteriaQualityBudget basis=Web;
            foreach(AsteriaQualityBudget tier in Tiers){
                if(tier.LimitBytes<=limitBytes){basis=tier;}
            }
            long megabytes=limitBytes/MiB;
            string id=limitBytes%MiB==0?megabytes.ToString(CultureInfo.InvariantCulture)+"mb":limitBytes.ToString(CultureInfo.InvariantCulture)+"b";
            return new AsteriaQualityBudget(id,limitBytes,limitBytes/2,basis.TextureMaxSize,basis.FirstLod,basis.VariantsPerType,basis.TrimSheets,limitBytes<=PagesRepositoryBytes);
        }

        /// <summary>"web"・"1gb"・"2gb"、または任意値（"350mb"・"3gb"）。大文字小文字は問わない。</summary>
        public static bool TryParse(string text,out AsteriaQualityBudget budget){
            budget=null;
            if(string.IsNullOrWhiteSpace(text)){return false;}
            string value=text.Trim().ToLowerInvariant();
            foreach(AsteriaQualityBudget tier in Tiers){
                if(tier.Id==value){budget=tier;return true;}
            }
            long scale;
            string number;
            if(value.EndsWith("gb",StringComparison.Ordinal)){scale=1024*MiB;number=value.Substring(0,value.Length-2);}
            else if(value.EndsWith("mb",StringComparison.Ordinal)){scale=MiB;number=value.Substring(0,value.Length-2);}
            else{return false;}
            if(!double.TryParse(number,NumberStyles.Float,CultureInfo.InvariantCulture,out double amount)||amount<=0||double.IsInfinity(amount)){return false;}
            double bytes=amount*scale;
            if(bytes>=long.MaxValue){return false;}
            budget=ForLimit((long)bytes);
            return true;
        }

        public static AsteriaQualityBudget Parse(string text){
            if(!TryParse(text,out AsteriaQualityBudget budget)){throw new FormatException("容量ティア「"+text+"」を読めません。web・1gb・2gb、または 350mb のような値を指定してください。");}
            return budget;
        }

        public bool AdoptsLod(int lod)=>lod>=this.FirstLod&&lod<=LastLod;

        /// <summary>型 1 つで採用する変種の数（マスターの変種の数 available が上限）。</summary>
        public int AdoptedVariants(int available)=>Math.Max(0,Math.Min(this.VariantsPerType,available));

        /// <summary>
        /// マスターの変種の番号（建物の鍵と、型のマスターの変種数だけで決まる。ティアに依らない）。
        /// 都市の配置と同じ決定論の乱数（AsteriaCityMath.Unit）から作るので、ティアを替えても同じ建物は同じマスター番号になる。
        /// </summary>
        public static int MasterVariant(uint buildingKey,int masterVariants){
            if(masterVariants<=0){throw new ArgumentOutOfRangeException(nameof(masterVariants));}
            double unit=AsteriaCityMath.Unit((long)buildingKey,0xB17,0,0);
            return Math.Min(masterVariants-1,(int)(unit*masterVariants));
        }

        /// <summary>マスターの変種を、採用した変種（先頭から AdoptedVariants 個）へ写す。ティアで変わるのはこの写像だけ。</summary>
        public int SlotFor(int masterVariant,int available){
            int adopted=this.AdoptedVariants(available);
            if(adopted<=0){throw new InvalidOperationException("採用する変種がありません。");}
            return masterVariant%adopted;
        }

        public override string ToString()=>this.Id;
    }
}
