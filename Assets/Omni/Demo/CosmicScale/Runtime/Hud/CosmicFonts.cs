using System;
using System.Collections.Generic;
using UnityEngine;

namespace Omni.CosmicScale{
    /// <summary>
    /// HUD のフォント。フォントは同梱しません。デスクトップは OS の日本語フォントを選び、無ければ日本語を選べなくして英語にします（豆腐を出さない Fail Closed）。
    /// Web（WebGPU）は Unity から OS・ブラウザのフォントを読めないので、日本語は使わず英語だけです（2026-10-02 のユーザー判断）。
    /// </summary>
    public static class CosmicFonts{
        /// <summary>優先順の日本語フォント名（Windows: Yu Gothic UI/Yu Gothic/Meiryo、macOS: Hiragino、Linux: Noto Sans CJK JP など）。</summary>
        public static readonly string[] JapaneseCandidates={
            "Yu Gothic UI","Yu Gothic","Meiryo UI","Meiryo","Hiragino Sans","Hiragino Kaku Gothic ProN","Hiragino Kaku Gothic Pro",
            "Noto Sans CJK JP","Noto Sans JP","IPAexGothic","IPAGothic","TakaoPGothic","VL Gothic","MS Gothic",
        };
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
        private static bool s_Resolved;

        /// <summary>日本語を表示できるフォント（Web とフォントの無い環境では null）。</summary>
        public static Font Japanese{
            get{
                if(!s_Resolved){
                    s_Resolved=true;
                    if(Application.platform!=RuntimePlatform.WebGLPlayer){
                        string name=ChooseJapanese(Font.GetOSInstalledFontNames());
                        s_Japanese=name!=null?Font.CreateDynamicFontFromOSFont(name,DefaultSize):null;
                    }
                }
                return s_Japanese;
            }
        }
        public static bool JapaneseAvailable=>Japanese!=null;
        public static bool IsWeb=>Application.platform==RuntimePlatform.WebGLPlayer;

        /// <summary>言語に合うフォント。英語は Unity 内蔵の LegacyRuntime.ttf。</summary>
        public static Font For(CosmicLanguage language){
            if(language==CosmicLanguage.Japanese&&Japanese!=null){return Japanese;}
            return Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        }
    }
}
