using System;
using UnityEngine;

namespace Omni.EarthToMoon2{
    /// <summary>通常再生の境界通過だけで短い扉・ロック・接続音を鳴らします。シークと停止は無音です。</summary>
    public sealed class EarthToMoon2JourneySound:MonoBehaviour{
        private EarthToMoon2Director m_Director;
        private AudioSource m_Source;
        private AudioClip m_Door,m_Lock,m_Dock;
        private double m_Previous;
        private bool m_WasPlaying;
        private static readonly double[] s_Events={25,28,125,128,151,155,240,243,260,265,343,346};
        private void Start(){
            this.m_Director=this.GetComponent<EarthToMoon2Director>();this.m_Source=this.gameObject.AddComponent<AudioSource>();this.m_Source.playOnAwake=false;this.m_Source.volume=0.2f;
            this.m_Door=Tone("Door mechanism",0.6f,140);this.m_Lock=Tone("Lock",0.15f,420);this.m_Dock=Tone("Dock connection",0.45f,75);
        }
        private static AudioClip Tone(string name,float seconds,float frequency){
            int rate=22050,count=(int)(seconds*rate);float[] samples=new float[count];uint noise=41;
            for(int i=0;i<count;i++){double t=(double)i/rate,e=Math.Sin(Math.PI*i/count);noise=noise*1664525+1013904223;samples[i]=(float)((0.22*Math.Sin(2*Math.PI*frequency*t)+0.04*((noise>>16)/32768d-1))*e*e);}
            var clip=AudioClip.Create(name,count,1,rate,false);clip.SetData(samples,0);return clip;
        }
        private void Update(){
            if(this.m_Director==null){return;}double t=this.m_Director.Definition.MainTime(this.m_Director.TimeSeconds);
            bool play=this.m_Director.Playing&&!this.m_Director.Free&&!this.m_Director.Returning&&!this.m_Director.PointerSeeking;
            if(play&&this.m_WasPlaying&&t>=this.m_Previous&&t-this.m_Previous<0.5){
                for(int i=0;i<s_Events.Length;i++){if(this.m_Previous<s_Events[i]&&t>=s_Events[i]){AudioClip clip=this.m_Door;if(i%2==1){clip=this.m_Lock;}if(i==2||i==6||i==10){clip=this.m_Dock;}this.m_Source.PlayOneShot(clip);}}
            }
            if(!play){this.m_Source.Stop();}this.m_Previous=t;this.m_WasPlaying=play;
        }
        private void OnDestroy(){if(this.m_Door!=null){Destroy(this.m_Door);Destroy(this.m_Lock);Destroy(this.m_Dock);}}
    }
}
