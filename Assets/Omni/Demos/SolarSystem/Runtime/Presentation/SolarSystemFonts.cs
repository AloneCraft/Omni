using System;
using System.Collections.Generic;
using UnityEngine;

namespace Omni.SolarSystem{
    /// <summary>SolarSystem HUDは同梱Noto Sans CJK JPと動的SDFを使い、WebGPUもOSに依存せず日本語を表示する。</summary>
    public static class SolarSystemFonts{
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
        private static bool s_JapaneseResolved,s_JapaneseCreated;

        /// <summary>日本語を表示できるフォント（無ければ null）。結果は保持します。</summary>
        public static Font Japanese{
            get{
                // Domain Reload 無効の Editor では static が Play をまたいで残り、OS から作った動的フォントは Play の終了で破棄される。破棄されていたら作り直す。
                if(!s_JapaneseResolved||(s_JapaneseCreated&&s_Japanese==null)){s_JapaneseResolved=true;s_Japanese=ResolveJapanese();s_JapaneseCreated=s_Japanese!=null;}
                return s_Japanese;
            }
        }

        public static bool JapaneseAvailable=>Japanese!=null;

        private static Font ResolveJapanese(){
            Font bundled=Resources.Load<Font>("SolarSystem/NotoSansCJKjp-Regular");
            if(bundled!=null){return bundled;}
            if(Application.platform==RuntimePlatform.WebGLPlayer){return null;}
            string name=ChooseJapanese(Font.GetOSInstalledFontNames());
            return name!=null?Font.CreateDynamicFontFromOSFont(name,DefaultSize):null;
        }

        private static UnityEngine.TextCore.Text.FontAsset s_HudAsset;
        /// <summary>同梱原本から必要な字形を動的に追加する。検索欄の日本語も固定部分集合に制限しない。</summary>
        public static UnityEngine.UIElements.FontDefinition DefinitionFor(SolarLanguage language){
            if(s_HudAsset==null){s_HudAsset=Resources.Load<UnityEngine.TextCore.Text.FontAsset>("SolarSystem/HudFont");}
            // 子Material/Atlasも保存された資産を参照する。Scene/Play終了で子だけ破棄される動的生成cacheは持たない。
            return s_HudAsset!=null?UnityEngine.UIElements.FontDefinition.FromSDFFont(s_HudAsset):UnityEngine.UIElements.FontDefinition.FromFont(For(language));
        }

        /// <summary>日英とも同じ同梱原本を使う。欠落時だけUnity内蔵フォントへ戻る。</summary>
        public static Font For(SolarLanguage language){
            if(Japanese!=null){return Japanese;}
            return Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        }
    }
}
