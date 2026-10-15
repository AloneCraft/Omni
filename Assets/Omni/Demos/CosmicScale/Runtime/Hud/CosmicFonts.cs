using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.TextCore.Text;
using UnityEngine.UIElements;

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
        private static bool s_Resolved,s_Created;

        /// <summary>日本語を表示できるフォント（Web とフォントの無い環境では null）。</summary>
        public static Font Japanese{
            get{
                // Domain Reload 無効の Editor では static が Play をまたいで残り、OS から作った動的フォントは Play の終了で破棄される。破棄されていたら作り直す。
                if(!s_Resolved||(s_Created&&s_Japanese==null)){
                    s_Resolved=true;
                    if(Application.platform!=RuntimePlatform.WebGLPlayer){
                        string name=ChooseJapanese(Font.GetOSInstalledFontNames());
                        s_Japanese=name!=null?Font.CreateDynamicFontFromOSFont(name,DefaultSize):null;
                        s_Created=s_Japanese!=null;
                    }
                }
                return s_Japanese;
            }
        }
        public static bool JapaneseAvailable=>Japanese!=null;
        public static bool IsWeb=>Application.platform==RuntimePlatform.WebGLPlayer;

        private static readonly Dictionary<Font,FontAsset> s_Assets=new Dictionary<Font,FontAsset>();
        /// <summary>距離場の字形の標本の大きさと余白（画素）。縁の太さの上限は余白 ÷ 標本の大きさ程度です。</summary>
        public const int AtlasSampling=90,AtlasPadding=18;

        /// <summary>
        /// 言語に合うフォントの定義（HUD の style.unityFontDefinition に入れる）。フォントから距離場（SDF）の FontAsset を作るので、文字の縁取り
        /// （<see cref="CosmicHudText.Outline"/> の unityTextOutline）が効きます。<see cref="For"/> の Font を unityFont に入れると距離場でないため縁が描かれず、
        /// 明るい天体の上で文字が埋もれた（2026-10-06 のユーザー指摘「文字が黒で縁取りしていないので見にくい」）。3 つの宇宙デモで同じ関数を使い、文字を揃えます。
        /// </summary>
        public static FontDefinition DefinitionFor(CosmicLanguage language){
            Font font=For(language);
            if(!s_Assets.TryGetValue(font,out FontAsset asset)||asset==null){
                // 余白（padding）は既定の 9 では太い縁が字形の外で切れるので、標本の大きさ 90 に対して 18 にします。
                asset=FontAsset.CreateFontAsset(font,AtlasSampling,AtlasPadding,UnityEngine.TextCore.LowLevel.GlyphRenderMode.SDFAA,1024,1024);
                if(asset!=null){asset.hideFlags=HideFlags.DontSave;}
                s_Assets[font]=asset;
            }
            return asset!=null?FontDefinition.FromSDFFont(asset):FontDefinition.FromFont(font);
        }

        /// <summary>言語に合うフォント。英語は Unity 内蔵の LegacyRuntime.ttf。</summary>
        public static Font For(CosmicLanguage language){
            if(language==CosmicLanguage.Japanese&&Japanese!=null){return Japanese;}
            return Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        }
    }
}
