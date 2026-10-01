using System;
using System.Collections.Generic;
using UnityEngine;

namespace Omni.SolarSystem{
    /// <summary>
    /// HUD のフォント。デスクトップは同梱フォントを使わず OS の日本語フォントを選び、無ければ日本語を選べなくして英語にします（豆腐を出さない Fail Closed）。
    /// WebGL はブラウザの OS フォントを Unity から読めないので、同梱のサブセット（Resources/SolarSystem/HudFont、Tools/Build-SolarSystemHudFont.py が作る）を使います。
    /// </summary>
    public static class SolarSystemFonts{
        /// <summary>優先順の日本語フォント名（Windows: Yu Gothic UI/Yu Gothic/Meiryo、macOS: Hiragino、Linux: Noto Sans CJK JP など）。</summary>
        public static readonly string[] JapaneseCandidates={
            "Yu Gothic UI","Yu Gothic","Meiryo UI","Meiryo","Hiragino Sans","Hiragino Kaku Gothic ProN","Hiragino Kaku Gothic Pro",
            "Noto Sans CJK JP","Noto Sans JP","IPAexGothic","IPAGothic","TakaoPGothic","VL Gothic","MS Gothic",
        };
        public const string EmbeddedResourcePath="SolarSystem/HudFont";
        public const int DefaultSize=16;

        /// <summary>インストール済みのフォント名から、優先順で最初の日本語フォントを返します（無ければ null）。純関数です。</summary>
        public static string ChooseJapanese(IEnumerable<string> installed){
            if(installed==null){return null;}
            var names=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach(string name in installed){if(!string.IsNullOrEmpty(name)){names.Add(name);}}
            foreach(string candidate in JapaneseCandidates){if(names.Contains(candidate)){return candidate;}}
            return null;
        }

        private static Font s_Japanese;
        private static bool s_JapaneseResolved;

        /// <summary>日本語を表示できるフォント（無ければ null）。結果は保持します。</summary>
        public static Font Japanese{
            get{
                if(!s_JapaneseResolved){s_JapaneseResolved=true;s_Japanese=ResolveJapanese();}
                return s_Japanese;
            }
        }

        public static bool JapaneseAvailable=>Japanese!=null;

        private static Font ResolveJapanese(){
            if(Application.platform==RuntimePlatform.WebGLPlayer){return Resources.Load<Font>(EmbeddedResourcePath);}
            string name=ChooseJapanese(Font.GetOSInstalledFontNames());
            return name!=null?Font.CreateDynamicFontFromOSFont(name,DefaultSize):null;
        }

        /// <summary>言語に合うフォント。英語は Unity 内蔵の LegacyRuntime.ttf、日本語は <see cref="Japanese"/>（無ければ内蔵）。</summary>
        public static Font For(SolarLanguage language){
            if(language==SolarLanguage.Japanese&&Japanese!=null){return Japanese;}
            return Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        }
    }
}
