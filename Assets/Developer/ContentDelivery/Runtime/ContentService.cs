using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.AddressableAssets;
using UnityEngine.ResourceManagement.AsyncOperations;

namespace Omni.ContentDelivery{
    /// <summary>
    /// コンテンツ配信の入口（デモ共通。DevelopmentDocs/Plans/AsteriaContentDelivery.md）。
    /// バンドルの場所は、ビルドではトークン（<see cref="DemoToken"/>・<see cref="SharedToken"/>）で焼き、実行時に <see cref="ContentDeliverySettings"/> の基底へ
    /// <c>Addressables.InternalIdTransformFunc</c> で置き換える。Remote（A）と Local（B）の違いは基底だけで、バンドルとカタログは同じもの。
    /// 使い方: <c>yield return ContentService.Initialize();</c> のあと <see cref="Ready"/> が true なら <see cref="LoadAll{T}"/> などで読む。
    /// Embedded（既定。従来のビルド）では何もせず、<see cref="Enabled"/> が false のまま。
    /// </summary>
    public static class ContentService{
        public const string DemoToken="omni-content://demo";
        public const string SharedToken="omni-content://shared";
        /// <summary>ビルドが書く既定（Resources 配下の JSON。無ければ Embedded）。</summary>
        public const string DefaultsResource="OmniContentDelivery";

        private static bool started;
        private static bool done;

        public static ContentDeliverySettings Settings{get;private set;}=new ContentDeliverySettings();
        /// <summary>Embedded 以外で、初期化を始めた。</summary>
        public static bool Enabled=>Settings.Mode!=ContentDeliveryMode.Embedded;
        /// <summary>初期化が終わった（成功か失敗かは <see cref="Error"/>）。Embedded は常に true。</summary>
        public static bool Finished=>!Enabled||done;
        /// <summary>初期化が成功して、バンドルを読める。</summary>
        public static bool Ready{get;private set;}
        public static string Error{get;private set;}=string.Empty;
        /// <summary>初期化で読んだカタログの識別子（診断用）。</summary>
        public static string CatalogId{get;private set;}=string.Empty;
        public static int LoadedBundleCount{get;private set;}
        /// <summary>置き換えたバンドル／カタログの URL の数と最後の 1 件（診断用）。</summary>
        public static int TransformCount{get;private set;}
        public static string LastTransformed{get;private set;}=string.Empty;

        /// <summary>取得元を決める（Embedded なら何も起きない）。例外は取得元の指定の誤り。</summary>
        public static ContentDeliverySettings ResolveSettings(){
            var defaults=new ContentDeliverySettings.Defaults();
            TextAsset asset=Resources.Load<TextAsset>(DefaultsResource);
            if(asset!=null){JsonUtility.FromJsonOverwrite(asset.text,defaults);}
            bool web=Application.platform==RuntimePlatform.WebGLPlayer;
            string folder=web?string.Empty:Path.GetDirectoryName(Application.dataPath);
            return ContentDeliverySettings.Resolve(defaults,Environment.GetCommandLineArgs(),web?Application.absoluteURL:string.Empty,web,folder);
        }

        /// <summary>Addressables を取得元つきで初期化する（コルーチン）。失敗しても例外を投げず、<see cref="Error"/> に残す。</summary>
        public static IEnumerator Initialize(){
            if(started){while(!done&&Enabled){yield return null;}yield break;}
            started=true;
            try{Settings=ResolveSettings();}
            catch(Exception e){Error=e.Message;done=true;Debug.LogError("[ContentDelivery] 取得元の指定が不正です: "+e.Message);yield break;}
            if(!Enabled){done=true;yield break;}
            Debug.Log("[ContentDelivery] mode="+Settings.Mode+" demo="+Settings.DemoBase+" shared="+Settings.SharedBase);
            Addressables.InternalIdTransformFunc=Transform;
            AsyncOperationHandle<UnityEngine.AddressableAssets.ResourceLocators.IResourceLocator> init=Addressables.InitializeAsync(false);
            while(!init.IsDone){yield return null;}
            if(init.Status!=AsyncOperationStatus.Succeeded){
                Error="Addressables の初期化に失敗: "+(init.OperationException?.Message??init.Status.ToString());
                done=true;Debug.LogError("[ContentDelivery] "+Error);Addressables.Release(init);yield break;
            }
            CatalogId=init.Result!=null?init.Result.LocatorId:string.Empty;
            Addressables.Release(init);
            Ready=true;done=true;
            Debug.Log("[ContentDelivery] 初期化しました: locators="+System.Linq.Enumerable.Count(Addressables.ResourceLocators)+" catalog="+CatalogId+" transformed="+TransformCount);
        }

        /// <summary>トークンを基底に置き換える。トークンでない ID はそのまま（Player 内のものや、Addressables 自身のキャッシュなど）。</summary>
        public static string Transform(UnityEngine.ResourceManagement.ResourceLocations.IResourceLocation location){
            return Rewrite(location.InternalId,Settings);
        }

        public static string Rewrite(string id,ContentDeliverySettings settings){
            if(string.IsNullOrEmpty(id)){return id;}
            string result=id;
            if(id.StartsWith(DemoToken,StringComparison.Ordinal)){result=settings.DemoBase+id.Substring(DemoToken.Length);}
            else if(id.StartsWith(SharedToken,StringComparison.Ordinal)){result=settings.SharedBase+id.Substring(SharedToken.Length);}
            else{return id;}
            TransformCount++;LastTransformed=result;
            return result;
        }

        /// <summary>ラベルの付いた資産を全部読む（コルーチン）。成功なら result に入る。</summary>
        public static IEnumerator LoadAll<T>(string label,List<T> result,Action<string> failed) where T:UnityEngine.Object{
            AsyncOperationHandle<IList<T>> handle=Addressables.LoadAssetsAsync<T>(label,null);
            while(!handle.IsDone){yield return null;}
            if(handle.Status!=AsyncOperationStatus.Succeeded){
                failed?.Invoke(label+" を読めません: "+(handle.OperationException?.Message??handle.Status.ToString()));
                yield break;
            }
            result.AddRange(handle.Result);
            LoadedBundleCount++;
        }

        public static IEnumerator Load<T>(string address,Action<T> loaded,Action<string> failed) where T:UnityEngine.Object{
            AsyncOperationHandle<T> handle=Addressables.LoadAssetAsync<T>(address);
            while(!handle.IsDone){yield return null;}
            if(handle.Status!=AsyncOperationStatus.Succeeded){failed?.Invoke(address+" を読めません: "+(handle.OperationException?.Message??handle.Status.ToString()));yield break;}
            loaded?.Invoke(handle.Result);
        }
    }
}
