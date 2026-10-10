using System;
using System.Collections.Generic;
using System.Text;

namespace Omni.Localization {
    /// <summary>
    /// gettext .po形式の必要最小サブセットを読むパーサです。
    /// msgctxt/msgid/msgstrの複数行連結とエスケープ(\n \t \" \\)、
    /// #, fuzzyと#~(廃止エントリ)のスキップに対応します。複数形(msgid_plural/msgstr[N])は非対応です。
    /// </summary>
    public static class OmniPoParser {
        public const string ContextSeparator="\u0004";

        /// <summary>1エントリ分の構造化データです。<see cref="Context"/>は無ければnullです。</summary>
        public readonly struct Entry {
            public readonly string Context;
            public readonly string Id;
            public readonly string Value;

            public Entry(string context,string id,string value) {
                Context=context;
                Id=id;
                Value=value;
            }
        }

        /// <summary>
        /// (context+ContextSeparator+id、contextが無ければid) → msgstr の辞書です。
        /// <see cref="OmniL10n.Tr(string)"/>/<see cref="OmniL10n.TrCtx"/>のキー解決と一致させます。
        /// </summary>
        public static Dictionary<string,string> Parse(string text) {
            var catalog=new Dictionary<string,string>(StringComparer.Ordinal);
            foreach(Entry entry in ParseEntries(text)) {
                string key=entry.Context!=null?entry.Context+ContextSeparator+entry.Id:entry.Id;
                catalog[key]=entry.Value;
            }

            return catalog;
        }

        /// <summary>msgctxt/msgid/msgstrを分離したまま列挙します。カタログの書き戻し(マージツール)向けです。</summary>
        public static IEnumerable<Entry> ParseEntries(string text) {
            if(string.IsNullOrEmpty(text)) {
                yield break;
            }

            string entryContext=null;
            string entryId=null;
            string entryValue=null;
            bool entryFuzzy=false;
            bool entryObsolete=false;
            string activeField=null;
            Entry?pendingEntry=null;

            void CommitEntry() {
                if(entryId!=null&&entryValue!=null&&!entryFuzzy&&!entryObsolete&&entryId.Length>0) {
                    pendingEntry=new Entry(entryContext,entryId,entryValue);
                }

                entryContext=null;
                entryId=null;
                entryValue=null;
                entryFuzzy=false;
                entryObsolete=false;
                activeField=null;
            }

            string normalized=text.Replace("\r\n","\n").Replace("\r","\n");
            string[] lines=normalized.Split('\n');

            foreach(string rawLine in lines) {
                string line=rawLine.Trim();

                if(line.Length==0) {
                    CommitEntry();
                    if(pendingEntry.HasValue) {
                        yield return pendingEntry.Value;
                        pendingEntry=null;
                    }
                    continue;
                }

                if(line.StartsWith("#~",StringComparison.Ordinal)) {
                    entryObsolete=true;
                    continue;
                }

                if(line.StartsWith("#,",StringComparison.Ordinal)) {
                    if(line.Contains("fuzzy")) {
                        entryFuzzy=true;
                    }
                    continue;
                }

                if(line[0]=='#') {
                    continue;
                }

                if(TryParseFieldStart(line,"msgctxt",out string ctxLiteral)) {
                    entryContext=Unescape(ctxLiteral);
                    activeField="msgctxt";
                    continue;
                }

                if(TryParseFieldStart(line,"msgid",out string idLiteral)) {
                    entryId=Unescape(idLiteral);
                    activeField="msgid";
                    continue;
                }

                if(TryParseFieldStart(line,"msgstr",out string strLiteral)) {
                    entryValue=Unescape(strLiteral);
                    activeField="msgstr";
                    continue;
                }

                if(line[0]=='"'&&activeField!=null) {
                    string appended=Unescape(ExtractLiteral(line));
                    switch(activeField) {
                        case "msgctxt":entryContext+=appended;break;
                        case "msgid":entryId+=appended;break;
                        case "msgstr":entryValue+=appended;break;
                    }
                }
            }

            CommitEntry();
            if(pendingEntry.HasValue) {
                yield return pendingEntry.Value;
            }
        }

        /// <summary>Escape()の逆変換です。Parse()が読めるリテラル1行分の中身を組み立てます。</summary>
        public static string Escape(string value) {
            if(string.IsNullOrEmpty(value)) {
                return string.Empty;
            }

            var sb=new StringBuilder(value.Length);
            foreach(char c in value) {
                switch(c) {
                    case '\\':sb.Append("\\\\");break;
                    case '"':sb.Append("\\\"");break;
                    case '\n':sb.Append("\\n");break;
                    case '\t':sb.Append("\\t");break;
                    default:sb.Append(c);break;
                }
            }

            return sb.ToString();
        }

        private static bool TryParseFieldStart(string line,string field,out string literal) {
            if(!line.StartsWith(field,StringComparison.Ordinal)) {
                literal=null;
                return false;
            }

            if(line.Length==field.Length||!char.IsWhiteSpace(line[field.Length])) {
                literal=null;
                return false;
            }

            string rest=line.Substring(field.Length).TrimStart();
            if(rest.Length==0||rest[0]!='"') {
                literal=null;
                return false;
            }

            literal=ExtractLiteral(rest);
            return true;
        }

        private static string ExtractLiteral(string line) {
            int start=line.IndexOf('"');
            int end=line.LastIndexOf('"');
            if(start<0||end<=start) {
                return string.Empty;
            }

            return line.Substring(start+1,end-start-1);
        }

        private static string Unescape(string literal) {
            if(string.IsNullOrEmpty(literal)) {
                return string.Empty;
            }

            var sb=new StringBuilder(literal.Length);
            for(int i=0;i<literal.Length;i++) {
                char c=literal[i];
                if(c=='\\'&&i+1<literal.Length) {
                    char next=literal[i+1];
                    switch(next) {
                        case 'n':sb.Append('\n');i++;break;
                        case 't':sb.Append('\t');i++;break;
                        case '"':sb.Append('"');i++;break;
                        case '\\':sb.Append('\\');i++;break;
                        default:sb.Append(c);break;
                    }
                } else {
                    sb.Append(c);
                }
            }

            return sb.ToString();
        }
    }
}
