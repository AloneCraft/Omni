using System;
using UnityEngine;

namespace Omni.CosmicScale{
    /// <summary>
    /// 宇宙イベント図鑑の効果音を実行時に合成します（外部の音源は使いません。DevelopmentDocs/Plans/CosmicEventsDesign.md）。
    /// 宇宙の現象そのものは音を出さないので、どれも映像に合わせた演出の音です。合成は決まった種の乱数で、毎回同じ波形になります。
    /// </summary>
    public static class CosmicEventsAudio{
        public const int SampleRate=44100;

        /// <summary>パルサーのパルス（短いクリック、約 12 ms）。</summary>
        public static AudioClip Click(){
            int n=(int)(0.012*SampleRate);
            var data=new float[n];
            var random=new System.Random(11);
            for(int i=0;i<n;i++){
                double t=(double)i/SampleRate;
                double env=Math.Exp(-t/0.002);
                data[i]=(float)(env*(0.6*Math.Sin(2*Math.PI*1800*t)+0.4*(random.NextDouble()*2-1)));
            }
            return Clip("CosmicEventClick",data);
        }

        /// <summary>周期 <paramref name="period"/> 秒のクリックの連なり（ループ用、長さ 1 秒に収まる整数周期）。実時間のパルサーの唸り。</summary>
        public static AudioClip PulseTrain(double period){
            int cycles=Math.Max(1,(int)Math.Round(1.0/period));
            int n=(int)Math.Round(cycles*period*SampleRate);
            var data=new float[n];
            var random=new System.Random(13);
            int samplesPerCycle=n/cycles;
            for(int c=0;c<cycles;c++){
                for(int i=0;i<samplesPerCycle&&c*samplesPerCycle+i<n;i++){
                    double t=(double)i/SampleRate;
                    double env=Math.Exp(-t/0.003);
                    data[c*samplesPerCycle+i]=(float)(env*(0.5*Math.Sin(2*Math.PI*900*t)+0.5*(random.NextDouble()*2-1)));
                }
            }
            return Clip("CosmicEventPulseTrain",data);
        }

        /// <summary>
        /// 重力波のチャープ（周波数が上がり、合体の瞬間に最大、その後リングダウンで消える）。<paramref name="startHz"/> → <paramref name="peakHz"/> を
        /// <paramref name="seconds"/> 秒で（周波数は合体までの時間の −3/8 乗）。
        /// </summary>
        public static AudioClip Chirp(double startHz,double peakHz,double seconds,double ringdownSeconds){
            int n=(int)((seconds+ringdownSeconds)*SampleRate);
            var data=new float[n];
            double phase=0;
            // f(t) = peak × (τ / τ_end)^(−3/8)、τ = 合体までの時間。τ_end は f(0) = start になる値から決めます。
            double tau0=seconds/(1-Math.Pow(peakHz/startHz,-8.0/3.0));
            for(int i=0;i<n;i++){
                double t=(double)i/SampleRate;
                double f,amplitude;
                if(t<seconds){
                    double tau=tau0-t;
                    f=startHz*Math.Pow(tau/tau0,-3.0/8.0);
                    amplitude=0.25+0.75*Math.Pow(f/peakHz,2.0/3.0);
                }else{
                    double r=t-seconds;
                    f=peakHz;
                    amplitude=Math.Exp(-r/(ringdownSeconds*0.25));
                }
                phase+=2*Math.PI*f/SampleRate;
                data[i]=(float)(0.7*amplitude*Math.Sin(phase));
            }
            return Clip("CosmicEventChirp",data);
        }

        /// <summary>爆発（低い雑音の減衰、<paramref name="seconds"/> 秒）。</summary>
        public static AudioClip Boom(double seconds){
            int n=(int)(seconds*SampleRate);
            var data=new float[n];
            var random=new System.Random(17);
            double low=0,lower=0;
            for(int i=0;i<n;i++){
                double t=(double)i/SampleRate;
                double env=Math.Min(1,t/0.02)*Math.Exp(-t/(seconds*0.3));
                double white=random.NextDouble()*2-1;
                // 2 段の 1 次の低域通過（約 120 Hz と 60 Hz）で低い轟きにします。
                low+=(white-low)*0.017;lower+=(low-lower)*0.0085;
                data[i]=(float)(env*(6*lower+0.25*Math.Sin(2*Math.PI*38*t)));
            }
            Normalize(data,0.9f);
            return Clip("CosmicEventBoom",data);
        }

        /// <summary>閃光（短い高い音の減衰、約 0.6 秒）。</summary>
        public static AudioClip Flash(){
            int n=(int)(0.6*SampleRate);
            var data=new float[n];
            var random=new System.Random(19);
            double high=0;
            for(int i=0;i<n;i++){
                double t=(double)i/SampleRate;
                double env=Math.Exp(-t/0.12);
                double white=random.NextDouble()*2-1;
                high=white-high*0.2;
                data[i]=(float)(env*(0.35*high+0.4*Math.Sin(2*Math.PI*(2400-1400*t)*t)));
            }
            Normalize(data,0.7f);
            return Clip("CosmicEventFlash",data);
        }

        private static void Normalize(float[] data,float peak){
            float max=0;foreach(float v in data){max=Mathf.Max(max,Mathf.Abs(v));}
            if(max<=0){return;}
            float scale=peak/max;
            for(int i=0;i<data.Length;i++){data[i]*=scale;}
        }

        private static AudioClip Clip(string name,float[] data){
            AudioClip clip=AudioClip.Create(name,data.Length,1,SampleRate,false);
            clip.SetData(data,0);
            clip.hideFlags=HideFlags.DontSave;
            return clip;
        }
    }
}
