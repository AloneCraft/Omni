using System;
using Omni.Localization;
using UnityEngine;

namespace Omni.EarthToMoon{
    /// <summary>
    /// EarthToMoon の HUD の言語。既定は実行環境（<see cref="OmniL10n.IsJapaneseEnvironment"/>: Editor は Editor の言語、Player は OS の言語、
    /// Web（WebGPU）は英語のみ。Unity の Web プレイヤーは OS・ブラウザのフォントを読めず、フォントも同梱しないため）。
    /// 起動引数 <c>e2-lang=ja|en</c>（先頭の - は付けても付けなくても可）で上書きできます（SolarSystem の solar-lang=、CosmicScale の cosmic-lang= と同じ形式）。
    /// 英語の文字列は ASCII だけにします（内蔵フォントで欠ける記号を出さない。テストで検査）。
    /// </summary>
    public static class EarthToMoonText{
        public const string LanguageArgument="e2-lang=";
        private static string s_Argument;

        public static bool Japanese=>Resolve(Argument(),OmniL10n.IsJapaneseEnvironment(),Application.platform==RuntimePlatform.WebGLPlayer);
        public static string Tr(string english,string japanese)=>Japanese?japanese:english;

        /// <summary>引数が ja/en ならそれ、無ければ実行環境の言語。Web は引数に関わらず英語です（日本語のフォントが無いため）。純関数です。</summary>
        public static bool Resolve(string argument,bool environmentIsJapanese,bool isWeb){
            if(isWeb){return false;}
            if(string.Equals(argument,"ja",StringComparison.OrdinalIgnoreCase)){return true;}
            if(string.Equals(argument,"en",StringComparison.OrdinalIgnoreCase)){return false;}
            return environmentIsJapanese;
        }

        private static string Argument(){
            if(s_Argument!=null){return s_Argument;}
            s_Argument=string.Empty;
            foreach(string raw in Environment.GetCommandLineArgs()){
                string trimmed=raw.TrimStart('-');
                if(trimmed.StartsWith(LanguageArgument,StringComparison.Ordinal)){s_Argument=trimmed.Substring(LanguageArgument.Length);break;}
            }
            return s_Argument;
        }
    }
}
