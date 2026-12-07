using System.Collections;
using System.Collections.Generic;
using Omni.ContentDelivery;
using UnityEngine;

namespace Omni.Asteria{
    /// <summary>配信（Addressables）の声を待っているか。待っている間は物語を始めない（AsteriaWebEntry、AsteriaPlayerSmoke）。</summary>
    public static class AsteriaContentGate{
        /// <summary>配信の声が届くのを待っている。</summary>
        public static bool Pending{get;internal set;}
        /// <summary>配信の声を読めなかった（理由は <see cref="Message"/>）。握りつぶさず、音声の無い台詞として報告に出る。</summary>
        public static bool Failed{get;internal set;}
        public static string Message{get;internal set;}=string.Empty;
        /// <summary>配信から読んだ声の数。</summary>
        public static int LoadedClips{get;internal set;}
        /// <summary>声が配信で届く設定か（Awake の時点では Pending がまだ立っていないので、取得元の設定から見る）。届く設定のときは、Awake の「音声の無い台詞」の警告を出さない（届いたあとに AddClips が数え直す）。</summary>
        public static bool ExpectsDeliveredClips{
            get{
                if(Pending){return true;}
                try{return ContentService.ResolveSettings().Mode!=ContentDeliveryMode.Embedded;}catch(System.Exception){return false;}
            }
        }
    }

    /// <summary>
    /// 声（AudioClip）を Addressables のバンドルから読み、AsteriaNarration に渡す（DevelopmentDocs/Plans/AsteriaContentDelivery.md）。
    /// 取得元（Remote=A・Local=B）は <see cref="ContentDelivery"/> が起動引数／URL／ビルドの既定から決める。Embedded（従来のビルド・Editor の Play）では何もしない。
    /// Scene は変えず、Scene を読んだ直後に自分で立つ。声のラベルは <see cref="VoiceLabel"/>。
    /// </summary>
    public sealed class AsteriaContentLoader:MonoBehaviour{
        public const string VoiceLabel="asteria-voice";

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Initialize(){
            AsteriaNarration narration=FindAnyObjectByType<AsteriaNarration>();
            if(narration==null){return;}
            ContentDeliverySettings settings;
            try{settings=ContentService.ResolveSettings();}
            catch(System.Exception e){Fail("取得元の指定が不正です: "+e.Message);return;}
            if(settings.Mode==ContentDeliveryMode.Embedded){return;}
            // 起動の同じフレームで立てる（AsteriaWebEntry の Start より前に Pending を見せる）。
            AsteriaContentGate.Pending=true;AsteriaContentGate.Failed=false;AsteriaContentGate.Message=string.Empty;
            var go=new GameObject("AsteriaContentLoader"){hideFlags=HideFlags.DontSave};
            DontDestroyOnLoad(go);
            go.AddComponent<AsteriaContentLoader>();
        }

        private static void Fail(string message){
            AsteriaContentGate.Pending=false;AsteriaContentGate.Failed=true;AsteriaContentGate.Message=message;
            Debug.LogError("[Asteria][Content] "+message);
        }

        private IEnumerator Start(){
            float began=Time.realtimeSinceStartup;
            yield return ContentService.Initialize();
            if(!ContentService.Ready){Fail("配信を初期化できません: "+ContentService.Error);Destroy(this.gameObject);yield break;}
            var clips=new List<AudioClip>();
            string failure=null;
            yield return ContentService.LoadAll(VoiceLabel,clips,message=>failure=message);
            if(failure!=null){Fail(failure);Destroy(this.gameObject);yield break;}
            AsteriaNarration narration=FindAnyObjectByType<AsteriaNarration>();
            if(narration==null){Fail("AsteriaNarration が見つかりません。");Destroy(this.gameObject);yield break;}
            narration.AddClips(clips);
            AsteriaContentGate.LoadedClips=clips.Count;
            AsteriaContentGate.Pending=false;
            Debug.Log($"[Asteria][Content] 声を {clips.Count} 本読みました（mode={ContentService.Settings.Mode} base={ContentService.Settings.DemoBase} {Time.realtimeSinceStartup-began:0.00}s）。音声の無い台詞={narration.MissingClips}");
        }
    }
}
