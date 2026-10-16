using System;

namespace Omni.Asteria{
    /// <summary>
    /// 物語の BGM の合成（外部の曲を使わない手続き生成。容量ゼロ）。ゆっくり息をする和音のパッド: 根音・5 度・オクターブ・短 3 度・上の倍音を少しずつ離調した正弦波で重ね、
    /// 根音が変わるときは周波数をなめらかに滑らせる（章ごとの響きの移り変わり。クリックを出さない）。純粋な計算で、AudioClip の PCM 読み取りから呼ぶ。
    /// 左右はわずかに位相を変えて広がりを出す。出力は [-1, 1] に収まる（合計の振幅 0.8 まで）。
    /// </summary>
    public sealed class AsteriaAmbientSynth{
        /// <summary>和音の部分音: 根音に対する周波数比と振幅（合計 ≤ 1）、左右の離調（Hz）。</summary>
        private static readonly double[] Ratios={1.0,1.5,2.0,2.4,3.0,4.0};
        private static readonly double[] Amplitudes={0.30,0.18,0.16,0.10,0.07,0.04};
        private static readonly double[] Detune={0.00,0.11,-0.13,0.17,-0.09,0.21};
        /// <summary>全体の最大振幅（音量の余裕）。</summary>
        public const double Headroom=0.8;
        /// <summary>根音が目標へ滑る時定数（秒）。</summary>
        public const double GlideSeconds=6;

        private readonly double sampleRate;
        private readonly double[] phaseLeft=new double[Ratios.Length],phaseRight=new double[Ratios.Length];
        private double root;
        private double breath;

        public AsteriaAmbientSynth(double sampleRate,double initialRoot){
            if(!(sampleRate>0)){throw new ArgumentOutOfRangeException(nameof(sampleRate));}
            if(!(initialRoot>0)){throw new ArgumentOutOfRangeException(nameof(initialRoot));}
            this.sampleRate=sampleRate;
            this.root=initialRoot;
        }

        /// <summary>いまの根音（Hz）。</summary>
        public double Root=>this.root;

        /// <summary>
        /// data（インターリーブ、channels チャンネル）へ書く。targetRoot は目標の根音（Hz）、gain は音量（0..1）。
        /// 書く量は data.Length / channels サンプル。状態（位相・根音・息）を持ち越すので、続けて呼ぶと途切れない。
        /// </summary>
        public void Fill(float[] data,int channels,double targetRoot,double gain){
            if(data==null){throw new ArgumentNullException(nameof(data));}
            if(channels<1||channels>2){throw new ArgumentOutOfRangeException(nameof(channels));}
            double g=Math.Clamp(gain,0,1)*Headroom;
            double glide=1-Math.Exp(-1.0/(GlideSeconds*this.sampleRate));
            int frames=data.Length/channels;
            for(int i=0;i<frames;i++){
                this.root+=(targetRoot-this.root)*glide;
                // 息: 0.05 Hz のゆっくりした揺れ（音量 0.75〜1）
                this.breath+=2*Math.PI*0.05/this.sampleRate;
                if(this.breath>2*Math.PI){this.breath-=2*Math.PI;}
                double envelope=0.875+0.125*Math.Sin(this.breath);
                double left=0,right=0;
                for(int k=0;k<Ratios.Length;k++){
                    double f=this.root*Ratios[k];
                    this.phaseLeft[k]+=2*Math.PI*(f+Detune[k])/this.sampleRate;
                    this.phaseRight[k]+=2*Math.PI*(f-Detune[k])/this.sampleRate;
                    if(this.phaseLeft[k]>2*Math.PI){this.phaseLeft[k]-=2*Math.PI;}
                    if(this.phaseRight[k]>2*Math.PI){this.phaseRight[k]-=2*Math.PI;}
                    left+=Amplitudes[k]*Math.Sin(this.phaseLeft[k]);
                    right+=Amplitudes[k]*Math.Sin(this.phaseRight[k]);
                }
                left*=g*envelope;right*=g*envelope;
                if(channels==1){data[i]=(float)(0.5*(left+right));}
                else{data[i*2]=(float)left;data[i*2+1]=(float)right;}
            }
        }

        /// <summary>
        /// ループできる BGM の PCM（インターリーブのステレオ）を、根音 root（Hz）の和音で seconds 秒ぶん作る。Web の音声は PCM のストリーム（コールバック）を鳴らさないので、
        /// 章ごとに作ってループで流す。末尾の crossfade 秒を先頭へ等パワーで重ねるので、ループの継ぎ目（最後のサンプルと最初のサンプル）は連続する。
        /// 出力は [-1, 1] に収まる（解析上の上限は 0.8 × 0.85 × 0.85 × √2 ≈ 0.82。章 A・C・D は根音の周期がループ長でほぼ整数になり、重ねる 2 つの根音がほぼ同相なので、ループの先頭の 3 秒は少し（最大 √2 倍）膨らむ）。一度に作る量が大きいので、主スレッドを止めたくないときは LoopRenderer を使う。
        /// </summary>
        public static float[] RenderLoop(double sampleRate,double root,double seconds,double crossfade){
            var renderer=new LoopRenderer(sampleRate,root,seconds,crossfade);
            while(!renderer.Done){renderer.Step(int.MaxValue);}
            return renderer.Result;
        }

        /// <summary>RenderLoop を、呼び出しごとに framesPerCall フレームずつ作り進める（主スレッドを止めないため）。Done になったら Result を使う。</summary>
        public sealed class LoopRenderer{
            private readonly AsteriaAmbientSynth synth;
            private readonly float[] render;
            private readonly int loopFrames,crossfadeFrames;
            private int written;
            public float[] Result{get;private set;}
            public bool Done=>this.Result!=null;
            /// <summary>0..1</summary>
            public float Progress=>this.Result!=null?1f:(float)this.written/(this.render.Length/2);

            public LoopRenderer(double sampleRate,double root,double seconds,double crossfade){
                if(!(seconds>crossfade&&crossfade>0)){throw new ArgumentOutOfRangeException(nameof(crossfade));}
                this.synth=new AsteriaAmbientSynth(sampleRate,root);
                this.loopFrames=(int)Math.Round(seconds*sampleRate);
                this.crossfadeFrames=(int)Math.Round(crossfade*sampleRate);
                this.render=new float[(this.loopFrames+this.crossfadeFrames)*2];
            }

            public void Step(int framesPerCall){
                if(this.Done){return;}
                int total=this.render.Length/2;
                int frames=(int)Math.Min((long)framesPerCall,total-this.written);
                var chunk=new float[frames*2];
                this.synth.Fill(chunk,2,this.synth.Root,0.85);
                Array.Copy(chunk,0,this.render,this.written*2,chunk.Length);
                this.written+=frames;
                if(this.written<total){return;}
                var result=new float[this.loopFrames*2];
                Array.Copy(this.render,result,result.Length);
                // 先頭の crossfade 区間へ、続きの（loopFrames 以降の）音を等パワーで重ねる: 先頭 = 続きの音（消える）+ 元の先頭（立ち上がる）
                for(int i=0;i<this.crossfadeFrames;i++){
                    double t=(double)i/this.crossfadeFrames;
                    float fadeOut=(float)Math.Cos(t*Math.PI/2),fadeIn=(float)Math.Sin(t*Math.PI/2);
                    for(int c=0;c<2;c++){
                        result[i*2+c]=this.render[(this.loopFrames+i)*2+c]*fadeOut+this.render[i*2+c]*fadeIn;
                    }
                }
                this.Result=result;
            }
        }

        /// <summary>章（A〜D）の根音（Hz）。A は A1、B は D2、C は F2、D は A1（始まりに戻る）。不明な章は A。</summary>
        public static double RootForChapter(char chapter){
            switch(char.ToUpperInvariant(chapter)){
                case 'B':return 73.42;
                case 'C':return 87.31;
                case 'D':return 55.0;
                default:return 55.0;
            }
        }
    }
}
