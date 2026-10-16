using System;
using System.Collections.Generic;

namespace Omni.Asteria{
    /// <summary>台詞 1 つ（Audio/Voice/AsteriaVoiceManifest.json の 1 行）。</summary>
    public sealed class AsteriaVoiceLine{
        /// <summary>台詞の番号（A1-1 など。音声ファイルの名前と同じ）。</summary>
        public string Id;
        /// <summary>話者（トウコ、ジン、トワ、ハルカ）。</summary>
        public string Speaker;
        /// <summary>音の聞こえ方（記録 = 語り、船内、無線、ヘルメットなど）。</summary>
        public string Sound;
        /// <summary>物語の開始からの秒数と、音声の長さ（秒）。</summary>
        public double Start,Seconds;
        /// <summary>字幕（日本語・英語）。</summary>
        public string Ja,En;
        /// <summary>音声ファイル名（拡張子つき）。</summary>
        public string File;
        public double End=>this.Start+this.Seconds;
        /// <summary>語り（記録官の記録。話者の名前を字幕に付けない）か。</summary>
        public bool IsNarration=>this.Sound=="記録";
    }

    /// <summary>
    /// 声の一覧（VOICEVOX で作った 4 人の台詞）。台詞は物語の時刻（秒）に開始し、重ならない（読み込みで検査する）。
    /// 台本の正本（仕様/Asteria/台詞台本.md）と音声は、生成スクリプトが manifest に書く（Tools/Generate-AsteriaVoice.py）。
    /// </summary>
    public sealed class AsteriaVoiceManifest{
        private readonly List<AsteriaVoiceLine> lines;

        public AsteriaVoiceManifest(IReadOnlyList<AsteriaVoiceLine> lines,IReadOnlyList<string> credits){
            var sorted=new List<AsteriaVoiceLine>(lines??throw new ArgumentNullException(nameof(lines)));
            sorted.Sort((a,b)=>a.Start.CompareTo(b.Start));
            for(int i=1;i<sorted.Count;i++){
                if(sorted[i].Start<sorted[i-1].End-1e-9){throw new FormatException($"台詞 {sorted[i-1].Id} と {sorted[i].Id} が重なっています。");}
            }
            this.lines=sorted;
            this.Credits=credits??Array.Empty<string>();
        }

        /// <summary>開始の早い順の台詞。</summary>
        public IReadOnlyList<AsteriaVoiceLine> Lines=>this.lines;
        /// <summary>クレジット（VOICEVOX:話者名）。声を流している間、画面に出す（規約）。</summary>
        public IReadOnlyList<string> Credits{get;}
        /// <summary>最後の台詞が終わる秒数（台詞が無ければ 0）。</summary>
        public double Duration=>this.lines.Count==0?0:this.lines[this.lines.Count-1].End;

        /// <summary>時刻 time に流れている台詞（無ければ null）。台詞の開始ちょうどは含み、終わりちょうどは含まない。</summary>
        public AsteriaVoiceLine ActiveAt(double time){
            int lo=0,hi=this.lines.Count-1;
            while(lo<=hi){
                int mid=(lo+hi)/2;
                AsteriaVoiceLine line=this.lines[mid];
                if(time<line.Start){hi=mid-1;}
                else if(time>=line.End){lo=mid+1;}
                else{return line;}
            }
            return null;
        }

        /// <summary>manifest（JSON の文字列）を読みます。形式が壊れていれば FormatException（黙って通さない）。</summary>
        public static AsteriaVoiceManifest Parse(string json){
            if(!(AsteriaJson.Parse(json) is Dictionary<string,object> root)){throw new FormatException("manifest の根がオブジェクトではありません。");}
            if(!root.TryGetValue("lines",out object rawLines)||!(rawLines is List<object> items)){throw new FormatException("manifest に lines がありません。");}
            var result=new List<AsteriaVoiceLine>(items.Count);
            foreach(object item in items){
                if(!(item is Dictionary<string,object> d)){throw new FormatException("lines の要素がオブジェクトではありません。");}
                result.Add(new AsteriaVoiceLine{
                    Id=Text(d,"id"),Speaker=Text(d,"speaker"),Sound=Text(d,"sound"),Ja=Text(d,"ja"),En=Text(d,"en"),File=Text(d,"file"),
                    Start=Number(d,"start"),Seconds=Number(d,"seconds"),
                });
            }
            var credits=new List<string>();
            if(root.TryGetValue("credits",out object rawCredits)&&rawCredits is List<object> list){
                foreach(object c in list){if(c is string s){credits.Add(s);}}
            }
            return new AsteriaVoiceManifest(result,credits);
        }

        private static string Text(Dictionary<string,object> d,string key){
            if(!d.TryGetValue(key,out object value)||!(value is string s)){throw new FormatException($"台詞の {key} がありません。");}
            return s;
        }

        private static double Number(Dictionary<string,object> d,string key){
            if(!d.TryGetValue(key,out object value)||!(value is double n)||!double.IsFinite(n)||n<0){throw new FormatException($"台詞の {key} がありません（0 以上の数）。");}
            return n;
        }
    }
}
