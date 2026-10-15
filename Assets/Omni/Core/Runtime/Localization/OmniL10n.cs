using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;
#if UNITY_EDITOR
using System.IO;
using System.Text;
using UnityEditor;
#endif

namespace Omni.Localization {
    /// <summary>
    /// Omni独自のgettext方式ローカライズAPIです。カタログは<c>Assets/Omni/Core/Localization~/&lt;locale&gt;.po</c>から
    /// Editor専用に読み込みます。フォルダ名の<c>~</c>は、.poをUnityの翻訳機能（LocalizationImporter）に取り込ませないためです（取り込ませるとpackageで「will not be compiled」のエラーになります）。Playerビルドにはカタログを含めず、Tr()はmsgid(英語原文)をそのまま返します。
    /// </summary>
    /// <remarks>
    /// UnityEditor.L10nをそのまま使わない理由は、対応言語がEditorの言語(ja/ko/zh-hans/zh-hant等)に固定されており
    /// 任意言語へスケールアウトできないためです。方式(英語msgid・gettext .po・Tr() API)はUnity純正パッケージ
    /// (Timeline/Memory Profiler等)に倣いつつ、カタログ探索とロケール解決だけ独自実装します。
    /// </remarks>
    public static class OmniL10n {
        public static event Action Changed;

#if UNITY_EDITOR
        private static string CatalogDirectory=>OmniProductPaths.Combine("Localization~");
        private const string EditorPrefsLocaleKey="Omni.L10n.Locale";

        private static readonly Dictionary<string,string> s_EmptyCatalog=new Dictionary<string,string>(0);

        private static Dictionary<string,string> s_Catalog;
        private static string s_LoadedLocale=string.Empty;
        private static string s_OverrideLocale=string.Empty;

        /// <summary>現在解決されているロケールコードです("ja"/"en"/"fr"等)。カタログが無ければ"en"相当です。</summary>
        public static string CurrentLocale {
            get {
                EnsureLoaded();
                return s_LoadedLocale;
            }
        }

        /// <summary>
        /// 選択可能なロケールコード一覧です。"en"(msgidの言語なのでカタログ不要)は常に含み、
        /// それ以外は<c>Assets/Omni/Core/Localization~/*.po</c>から見つかったものです。
        /// </summary>
        public static IReadOnlyList<string> AvailableLocales {
            get {
                var result=new List<string> {"en"};
                string dir=ProjectPathToAbsolute(CatalogDirectory);
                if(Directory.Exists(dir)) {
                    foreach(string file in Directory.GetFiles(dir,"*.po")) {
                        string locale=Path.GetFileNameWithoutExtension(file);
                        if(locale!="en") {
                            result.Add(locale);
                        }
                    }
                }

                result.Sort(StringComparer.Ordinal);
                return result;
            }
        }

        /// <summary>表示言語を明示的に上書きします。空文字は「自動(Editor言語に追従)」を意味します。</summary>
        public static void SetLocale(string locale) {
            string normalized=locale??string.Empty;
            if(s_Catalog!=null&&s_OverrideLocale==normalized) {
                return;
            }

            s_OverrideLocale=normalized;
            EditorPrefs.SetString(EditorPrefsLocaleKey,s_OverrideLocale);
            Reload();
        }

        /// <summary>カタログを破棄して再読込します。手動で.poを編集した後の反映に使います。</summary>
        public static void Reload() {
            s_Catalog=null;
            EnsureLoaded();
            Changed?.Invoke();
        }

        private static void EnsureLoaded() {
            if(s_Catalog!=null) {
                return;
            }

            string locale=ResolveLocale();
            s_LoadedLocale=locale;
            s_Catalog=LoadCatalog(locale);
        }

        private static string ResolveLocale() {
            string overrideLocale=string.IsNullOrEmpty(s_OverrideLocale)
                ?EditorPrefs.GetString(EditorPrefsLocaleKey,string.Empty)
                :s_OverrideLocale;

            if(!string.IsNullOrEmpty(overrideLocale)) {
                return overrideLocale;
            }

            string mapped=MapSystemLanguage(GetEditorLanguage());
            if(!string.IsNullOrEmpty(mapped)) {
                return mapped;
            }

            return MapSystemLanguage(Application.systemLanguage);
        }

        /// <summary>
        /// Unity Editorの表示言語です。<c>UnityEditor.LocalizationDatabase</c>は型自体がinternalで
        /// コンパイル時参照できないため、リフレクションで読みます
        /// （<c>com.unity.learn.iet-framework</c>パッケージの<c>Localization.cs</c>と同じ手法）。
        /// メンバー(<c>currentEditorLanguage</c>)自体はpublicなので、型がinternalでも
        /// デフォルトのBindingFlags(Public)で取得できます。将来のUnityバージョンでシグネチャが
        /// 変わっても表示言語解決自体は失敗させたくないため、例外は握りつぶしてフォールバックします。
        /// </summary>
        private static SystemLanguage GetEditorLanguage() {
            try {
                Type type=Type.GetType(
                    "UnityEditor.LocalizationDatabase, UnityEditor.CoreModule, " +
                    "Version=0.0.0.0, Culture=neutral, PublicKeyToken=null");
                System.Reflection.PropertyInfo property=type?.GetProperty("currentEditorLanguage");
                if(property!=null) {
                    return (SystemLanguage)property.GetValue(null);
                }
            } catch {
                // リフレクション経路が壊れてもフォールバックへ委ねる。
            }

            return Application.systemLanguage;
        }

        private static string MapSystemLanguage(SystemLanguage language) {
            switch(language) {
                case SystemLanguage.Japanese:return"ja";
                case SystemLanguage.English:return"en";
                case SystemLanguage.French:return"fr";
                case SystemLanguage.German:return"de";
                case SystemLanguage.Korean:return"ko";
                case SystemLanguage.ChineseSimplified:return"zh-hans";
                case SystemLanguage.ChineseTraditional:return"zh-hant";
                case SystemLanguage.Chinese:return"zh-hans";
                case SystemLanguage.Spanish:return"es";
                case SystemLanguage.Portuguese:return"pt";
                case SystemLanguage.Russian:return"ru";
                case SystemLanguage.Italian:return"it";
                default:return string.Empty;
            }
        }

        private static Dictionary<string,string> LoadCatalog(string locale) {
            if(string.IsNullOrEmpty(locale)||locale=="en") {
                return s_EmptyCatalog;
            }

            string path=ProjectPathToAbsolute($"{CatalogDirectory}/{locale}.po");
            if(!File.Exists(path)) {
                return s_EmptyCatalog;
            }

            string text=File.ReadAllText(path,Encoding.UTF8);
            return OmniPoParser.Parse(text);
        }

        private static string ProjectPathToAbsolute(string projectRelativePath) {
            if(OmniProductPaths.IsUnder(projectRelativePath)) {return OmniProductPaths.ToAbsolute(projectRelativePath);}
            string projectRoot=Directory.GetParent(Application.dataPath).FullName;
            return Path.Combine(projectRoot,projectRelativePath);
        }
#endif

        /// <summary>msgid(英語原文)を現在ロケールへ翻訳します。訳が無ければmsgidをそのまま返します。</summary>
        public static string Tr(string source) {
            if(string.IsNullOrEmpty(source)) {
                return source;
            }

#if UNITY_EDITOR
            EnsureLoaded();
            if(s_Catalog.TryGetValue(source,out string translated)&&!string.IsNullOrEmpty(translated)) {
                return translated;
            }
#endif
            return source;
        }

        /// <summary>Tr(source)を書式文字列として使い、argsを埋め込みます。</summary>
        public static string Tr(string source,params object[] args) {
            return string.Format(CultureInfo.InvariantCulture,Tr(source),args);
        }

        /// <summary>
        /// 同じ英語原文でも文脈によって訳が異なる場合に使います(gettextのmsgctxtに相当)。
        /// </summary>
        public static string TrCtx(string context,string source) {
            if(string.IsNullOrEmpty(source)) {
                return source;
            }

#if UNITY_EDITOR
            EnsureLoaded();
            string key=context+OmniPoParser.ContextSeparator+source;
            if(s_Catalog.TryGetValue(key,out string translated)&&!string.IsNullOrEmpty(translated)) {
                return translated;
            }
#endif
            return source;
        }

        /// <summary>
        /// デモHUDの起動言語に使う「日本語環境か」です。Editorでは(Play中も)Omniの表示言語＝Editorの言語に追従し、
        /// Playerでは実行環境(OS)の言語に従います。Web(WebGPU)は英語のみなので常にfalseです。
        /// </summary>
        public static bool IsJapaneseEnvironment() {
            if(Application.platform==RuntimePlatform.WebGLPlayer) {
                return false;
            }
#if UNITY_EDITOR
            return CurrentLocale=="ja";
#else
            return Application.systemLanguage==SystemLanguage.Japanese;
#endif
        }

        /// <summary>ラベルとツールチップの両方を翻訳したGUIContentを返します。</summary>
        public static GUIContent TrContent(string label,string tooltip=null) {
            return new GUIContent(Tr(label),string.IsNullOrEmpty(tooltip)?string.Empty:Tr(tooltip));
        }

        /// <summary>言語選択メニュー表示用に、ロケールコードをその言語自身の表記で返します。未知のコードはそのまま返します。</summary>
        public static string NativeLanguageName(string locale) {
            switch(locale) {
                case"ja":return"日本語";
                case"en":return"English";
                case"fr":return"Français";
                case"de":return"Deutsch";
                case"ko":return"한국어";
                case"zh-hans":return"简体中文";
                case"zh-hant":return"繁體中文";
                case"es":return"Español";
                case"pt":return"Português";
                case"ru":return"Русский";
                case"it":return"Italiano";
                default:return locale;
            }
        }
    }
}
