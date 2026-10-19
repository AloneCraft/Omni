using System.Collections.Generic;
using System.Runtime.InteropServices;
using UnityEngine;

namespace Omni.Streaming.Unity{
    /// <summary>
    /// ブラウザ(WebGL)でタブが背面のとき、<see cref="StreamingBehaviour"/> を約 10 Hz で進める。
    /// ブラウザは隠れたタブの描画ループ(requestAnimationFrame とタイマー)を約 1 秒に 1 回へ絞るので、Update だけで進めると、取得の完了の検出と次の要求の発行が 1 fps に落ちる。
    /// Web Worker のタイマーは絞られないので、そこから(<c>OmniStreaming.jslib</c>)隠れているときだけ <c>Module.SendMessage</c> で <see cref="OnPump"/> を呼ぶ。
    /// <see cref="StreamingBehaviour.BackgroundPump"/> を true にした利用者だけが対象。他のプラットフォーム・Editor では何もしない。
    /// </summary>
    public sealed class WebBackgroundPump:MonoBehaviour{
        public const string ObjectName="OmniStreamingBackgroundPump";
        public const int IntervalMilliseconds=100;
#if UNITY_WEBGL && !UNITY_EDITOR
        [DllImport("__Internal")] private static extern void OmniStreaming_BackgroundPumpStart(string objectName,string methodName,int intervalMilliseconds);
        [DllImport("__Internal")] private static extern void OmniStreaming_BackgroundPumpStop();
#endif
        private static WebBackgroundPump instance;
        private readonly List<StreamingBehaviour> targets=new List<StreamingBehaviour>();

        /// <summary>背面のポンプで host を進めた回数(診断用)。</summary>
        public static long Pumps{get;private set;}

        public static void Register(StreamingBehaviour behaviour){
#if UNITY_WEBGL && !UNITY_EDITOR
            if(behaviour==null){return;}
            if(instance==null){
                var owner=new GameObject(ObjectName);
                DontDestroyOnLoad(owner);
                instance=owner.AddComponent<WebBackgroundPump>();
                OmniStreaming_BackgroundPumpStart(ObjectName,nameof(OnPump),IntervalMilliseconds);
            }
            if(!instance.targets.Contains(behaviour)){instance.targets.Add(behaviour);}
#endif
        }

        public static void Unregister(StreamingBehaviour behaviour){
            if(instance==null){return;}
            instance.targets.Remove(behaviour);
        }

        // JS(Worker 経由)から、タブが隠れているときだけ呼ばれる。
        private void OnPump(){
            Pumps++;
            for(int i=this.targets.Count-1;i>=0;i--){
                StreamingBehaviour target=this.targets[i];
                if(target==null){this.targets.RemoveAt(i);continue;}
                target.PumpFromBackground();
            }
        }

        private void OnDestroy(){
            if(instance==this){
                instance=null;
#if UNITY_WEBGL && !UNITY_EDITOR
                OmniStreaming_BackgroundPumpStop();
#endif
            }
        }
    }
}
