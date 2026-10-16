using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Omni.Asteria{
    /// <summary>
    /// 寸法表（Data/AsteriaWorld.json）を読むための最小の JSON 読み取り。
    /// 値は Dictionary&lt;string,object&gt;（オブジェクト）、List&lt;object&gt;（配列）、double、string、bool、null になります。
    /// JsonUtility は「数値か {value, provenance} の組か」が混在する寸法表を読めないため、Asteria デモの中だけで使います。
    /// </summary>
    public static class AsteriaJson{
        /// <summary>JSON の文字列を読みます。形式が壊れていれば FormatException を投げます（寸法表の誤りを黙って通さない）。</summary>
        public static object Parse(string text){
            if(text==null){throw new ArgumentNullException(nameof(text));}
            var parser=new Parser(text);
            parser.SkipWhitespace();
            object value=parser.ReadValue();
            parser.SkipWhitespace();
            if(!parser.AtEnd){throw parser.Error("JSON の後ろに余分な文字があります");}
            return value;
        }

        private sealed class Parser{
            private readonly string text;
            private int position;

            public Parser(string text){this.text=text;}

            public bool AtEnd=>this.position>=this.text.Length;

            public FormatException Error(string message){
                return new FormatException($"{message}（{this.position} 文字目）");
            }

            public void SkipWhitespace(){
                while(!this.AtEnd&&char.IsWhiteSpace(this.text[this.position])){this.position++;}
            }

            public object ReadValue(){
                this.SkipWhitespace();
                if(this.AtEnd){throw this.Error("値がありません");}
                char c=this.text[this.position];
                switch(c){
                    case '{':return this.ReadObject();
                    case '[':return this.ReadArray();
                    case '"':return this.ReadString();
                    case 't':this.Expect("true");return true;
                    case 'f':this.Expect("false");return false;
                    case 'n':this.Expect("null");return null;
                    default:return this.ReadNumber();
                }
            }

            private void Expect(string word){
                if(string.CompareOrdinal(this.text,this.position,word,0,word.Length)!=0){throw this.Error($"{word} が必要です");}
                this.position+=word.Length;
            }

            private Dictionary<string,object> ReadObject(){
                var result=new Dictionary<string,object>(StringComparer.Ordinal);
                this.position++;
                this.SkipWhitespace();
                if(!this.AtEnd&&this.text[this.position]=='}'){this.position++;return result;}
                while(true){
                    this.SkipWhitespace();
                    if(this.AtEnd||this.text[this.position]!='"'){throw this.Error("キーの文字列が必要です");}
                    string key=this.ReadString();
                    this.SkipWhitespace();
                    if(this.AtEnd||this.text[this.position]!=':'){throw this.Error(": が必要です");}
                    this.position++;
                    result[key]=this.ReadValue();
                    this.SkipWhitespace();
                    if(this.AtEnd){throw this.Error("} が必要です");}
                    char c=this.text[this.position++];
                    if(c=='}'){return result;}
                    if(c!=','){throw this.Error(", か } が必要です");}
                }
            }

            private List<object> ReadArray(){
                var result=new List<object>();
                this.position++;
                this.SkipWhitespace();
                if(!this.AtEnd&&this.text[this.position]==']'){this.position++;return result;}
                while(true){
                    result.Add(this.ReadValue());
                    this.SkipWhitespace();
                    if(this.AtEnd){throw this.Error("] が必要です");}
                    char c=this.text[this.position++];
                    if(c==']'){return result;}
                    if(c!=','){throw this.Error(", か ] が必要です");}
                }
            }

            private string ReadString(){
                var builder=new StringBuilder();
                this.position++;
                while(true){
                    if(this.AtEnd){throw this.Error("文字列が閉じていません");}
                    char c=this.text[this.position++];
                    if(c=='"'){return builder.ToString();}
                    if(c!='\\'){builder.Append(c);continue;}
                    if(this.AtEnd){throw this.Error("エスケープが途中で終わっています");}
                    char e=this.text[this.position++];
                    switch(e){
                        case '"':builder.Append('"');break;
                        case '\\':builder.Append('\\');break;
                        case '/':builder.Append('/');break;
                        case 'b':builder.Append('\b');break;
                        case 'f':builder.Append('\f');break;
                        case 'n':builder.Append('\n');break;
                        case 'r':builder.Append('\r');break;
                        case 't':builder.Append('\t');break;
                        case 'u':
                            if(this.position+4>this.text.Length){throw this.Error("\\u の後ろに 4 桁が必要です");}
                            builder.Append((char)Convert.ToInt32(this.text.Substring(this.position,4),16));
                            this.position+=4;
                            break;
                        default:throw this.Error("不明なエスケープです");
                    }
                }
            }

            private double ReadNumber(){
                int start=this.position;
                while(!this.AtEnd&&"+-0123456789.eE".IndexOf(this.text[this.position])>=0){this.position++;}
                if(start==this.position){throw this.Error("値が必要です");}
                string token=this.text.Substring(start,this.position-start);
                if(!double.TryParse(token,NumberStyles.Float,CultureInfo.InvariantCulture,out double value)){
                    throw this.Error($"数値として読めません: {token}");
                }
                return value;
            }
        }
    }
}
