using System;
using System.Collections.Generic;

namespace Omni.ContentDelivery{
    /// <summary>コンテンツ（Addressables のバンドル）の取得元。</summary>
    public enum ContentDeliveryMode{
        /// <summary>Player に入れたものだけを使う（Addressables を使わない。従来のビルド）。</summary>
        Embedded,
        /// <summary>A: 基底 URL からカタログとバンドルを読む（WebGPU の既定。Windows でも HTTP で読める）。</summary>
        Remote,
        /// <summary>B: ローカルのフォルダにあるバンドルを読む（Windows の既定）。</summary>
        Local
    }

    /// <summary>
    /// 取得元の決定（Unity に依存しない純粋関数。EditMode のテストで確かめる）。
    /// 優先順位: 起動引数（Windows）／URL の問い合わせ（Web）が、ビルドの既定より先。
    /// 引数: -content-mode embedded|remote|local、-content-url 基底URL、-content-path フォルダ、-content-shared-url、-content-shared-path。
    /// Web の問い合わせ: ?content=remote|embedded&amp;content-url=...（Web では local を使えないので、指定されたら失敗にする。黙って Remote に落とさない）。
    /// 基底は「そのフォルダの直下に ビルド対象名/catalog_*.json とバンドルがある」場所。相対指定はページの URL を基準に絶対 URL にする。
    /// </summary>
    public sealed class ContentDeliverySettings{
        public const string ModeArgument="-content-mode";
        public const string UrlArgument="-content-url";
        public const string PathArgument="-content-path";
        public const string SharedUrlArgument="-content-shared-url";
        public const string SharedPathArgument="-content-shared-path";

        public ContentDeliveryMode Mode{get;set;}=ContentDeliveryMode.Embedded;
        /// <summary>デモ専用バンドルの基底（URL とフォルダ。Mode に合う側が使われる）。</summary>
        public string RemoteBase{get;set;}=string.Empty;
        public string LocalBase{get;set;}=string.Empty;
        /// <summary>共通バンドル（複数のデモが使う資産）の基底。空ならデモ専用の兄弟の shared を使う。</summary>
        public string SharedRemoteBase{get;set;}=string.Empty;
        public string SharedLocalBase{get;set;}=string.Empty;

        /// <summary>ビルドが持つ既定（Resources の JSON。ビルドの間だけ ContentDeliveryBuild が書く）。</summary>
        [Serializable]
        public sealed class Defaults{
            public bool enabled;
            public string webMode="remote";
            public string standaloneMode="local";
            public string remoteBase="Content";
            public string sharedRemoteBase="";
            public string localBase="Content";
            public string sharedLocalBase="";
        }

        /// <summary>
        /// 取得元を決める。<paramref name="pageUrl"/> は Web のページの URL（Web 以外は空）、<paramref name="applicationFolder"/> は Windows の実行ファイルのフォルダ。
        /// 既定が無効（enabled=false）で、引数も指定しなければ Embedded。
        /// </summary>
        public static ContentDeliverySettings Resolve(Defaults defaults,IReadOnlyList<string> arguments,string pageUrl,bool web,string applicationFolder){
            if(defaults==null){throw new ArgumentNullException(nameof(defaults));}
            arguments??=Array.Empty<string>();
            var settings=new ContentDeliverySettings();
            string modeText=web?QueryValue(pageUrl,"content"):ArgumentValue(arguments,ModeArgument);
            ContentDeliveryMode mode;
            if(modeText!=null){mode=ParseMode(modeText);}
            else if(!defaults.enabled){mode=ContentDeliveryMode.Embedded;}
            else{mode=ParseMode(web?defaults.webMode:defaults.standaloneMode);}
            if(mode==ContentDeliveryMode.Local&&web){throw new InvalidOperationException("Web ではローカルのフォルダを読めません（content=local は使えません）。");}
            settings.Mode=mode;
            if(mode==ContentDeliveryMode.Embedded){return settings;}

            string url=web?QueryValue(pageUrl,"content-url"):ArgumentValue(arguments,UrlArgument);
            string sharedUrl=web?QueryValue(pageUrl,"content-shared-url"):ArgumentValue(arguments,SharedUrlArgument);
            string path=ArgumentValue(arguments,PathArgument);
            string sharedPath=ArgumentValue(arguments,SharedPathArgument);
            string remote=string.IsNullOrEmpty(url)?defaults.remoteBase:url;
            string sharedRemote=string.IsNullOrEmpty(sharedUrl)?defaults.sharedRemoteBase:sharedUrl;
            string local=string.IsNullOrEmpty(path)?defaults.localBase:path;
            string sharedLocal=string.IsNullOrEmpty(sharedPath)?defaults.sharedLocalBase:sharedPath;
            settings.RemoteBase=ResolveUrl(remote,pageUrl,applicationFolder);
            settings.SharedRemoteBase=string.IsNullOrEmpty(sharedRemote)?string.Empty:ResolveUrl(sharedRemote,pageUrl,applicationFolder);
            settings.LocalBase=ResolveFolder(local,applicationFolder);
            settings.SharedLocalBase=string.IsNullOrEmpty(sharedLocal)?string.Empty:ResolveFolder(sharedLocal,applicationFolder);
            return settings;
        }

        /// <summary>デモ専用バンドルの現在の基底。Remote は URL、Local はフォルダ。</summary>
        public string DemoBase=>this.Mode==ContentDeliveryMode.Local?this.LocalBase:this.RemoteBase;

        /// <summary>共通バンドルの現在の基底。未指定ならデモ専用の兄弟の shared フォルダ。</summary>
        public string SharedBase{
            get{
                string explicitBase=this.Mode==ContentDeliveryMode.Local?this.SharedLocalBase:this.SharedRemoteBase;
                if(!string.IsNullOrEmpty(explicitBase)){return explicitBase;}
                string demo=this.DemoBase.TrimEnd('/','\\');
                int cut=Math.Max(demo.LastIndexOf('/'),demo.LastIndexOf('\\'));
                return cut<0?demo+"/shared":demo.Substring(0,cut)+"/shared";
            }
        }

        public static ContentDeliveryMode ParseMode(string text){
            switch((text??string.Empty).Trim().ToLowerInvariant()){
                case "embedded":case "off":return ContentDeliveryMode.Embedded;
                case "remote":case "a":return ContentDeliveryMode.Remote;
                case "local":case "b":return ContentDeliveryMode.Local;
                default:throw new ArgumentException("content の値を読めません: '"+text+"'（embedded・remote・local）");
            }
        }

        public static string ArgumentValue(IReadOnlyList<string> arguments,string name){
            for(int i=0;i<arguments.Count;i++){
                if(arguments[i]!=name){continue;}
                if(i+1>=arguments.Count){throw new ArgumentException(name+" に値がありません。");}
                return arguments[i+1];
            }
            return null;
        }

        /// <summary>URL の問い合わせ（?a=b&amp;c=d）から値を取る（%エスケープを戻す）。無ければ null。</summary>
        public static string QueryValue(string url,string key){
            if(string.IsNullOrEmpty(url)){return null;}
            int q=url.IndexOf('?');
            if(q<0){return null;}
            string query=url.Substring(q+1);
            int hash=query.IndexOf('#');
            if(hash>=0){query=query.Substring(0,hash);}
            foreach(string pair in query.Split('&')){
                int eq=pair.IndexOf('=');
                string name=eq<0?pair:pair.Substring(0,eq);
                if(name!=key){continue;}
                return eq<0?string.Empty:Uri.UnescapeDataString(pair.Substring(eq+1));
            }
            return null;
        }

        /// <summary>相対 URL をページの URL を基準に絶対化する。:// を含む絶対指定はそのまま。末尾の / は除く。ページが無ければフォルダとして解決する。</summary>
        public static string ResolveUrl(string value,string pageUrl,string applicationFolder){
            if(string.IsNullOrEmpty(value)){throw new ArgumentException("基底 URL が空です。");}
            string trimmed=value.Trim().TrimEnd('/');
            if(trimmed.Contains("://")){return trimmed;}
            if(string.IsNullOrEmpty(pageUrl)){return ResolveFolder(value,applicationFolder);}
            string page=pageUrl;
            int cut=page.IndexOfAny(new[]{'?','#'});
            if(cut>=0){page=page.Substring(0,cut);}
            return new Uri(new Uri(page),trimmed+"/").ToString().TrimEnd('/');
        }

        public static string ResolveFolder(string value,string applicationFolder){
            if(string.IsNullOrEmpty(value)){throw new ArgumentException("フォルダが空です。");}
            string path=value.Trim().Replace('\\','/');
            bool rooted=path.StartsWith("/")||(path.Length>1&&path[1]==':');
            if(!rooted){path=(applicationFolder??string.Empty).Replace('\\','/').TrimEnd('/')+"/"+path;}
            return path.TrimEnd('/');
        }
    }
}
