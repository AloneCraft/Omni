using System;
using NUnit.Framework;

namespace Omni.Asteria.Tests{
    /// <summary>BGM の合成（AsteriaAmbientSynth）が、有限・範囲内・連続（クリックなし）・決定論であることと、エンディングの暗転の式を確かめます。</summary>
    public sealed class AsteriaAmbientSynthTests{
        private static float[] Render(AsteriaAmbientSynth synth,int frames,double target,double gain,int channels=2){
            var data=new float[frames*channels];
            synth.Fill(data,channels,target,gain);
            return data;
        }

        /// <summary>出力は有限で、音量 1 でも [-1,1] に収まり（振幅の余裕 0.8）、音量 0 なら無音。</summary>
        [Test]
        public void OutputIsFiniteBoundedAndSilentAtZeroGain(){
            var synth=new AsteriaAmbientSynth(48000,55);
            float[] loud=Render(synth,48000*4,55,1);
            float peak=0;
            foreach(float v in loud){Assert.That(float.IsFinite(v),Is.True);peak=Math.Max(peak,Math.Abs(v));}
            Assert.That(peak,Is.GreaterThan(0.05f),"鳴っている");
            Assert.That(peak,Is.LessThanOrEqualTo((float)AsteriaAmbientSynth.Headroom+1e-4f));
            float[] quiet=Render(new AsteriaAmbientSynth(48000,55),4800,55,0);
            foreach(float v in quiet){Assert.That(v,Is.EqualTo(0f));}
        }

        /// <summary>続けて呼んでも途切れない: 1 回で 2 秒書いた波形と、4 回に分けて書いた波形が一致する。</summary>
        [Test]
        public void ChunkedRenderingMatchesOneShot(){
            var whole=Render(new AsteriaAmbientSynth(48000,55),96000,55,0.8);
            var chunked=new AsteriaAmbientSynth(48000,55);
            var joined=new float[whole.Length];
            int offset=0;
            foreach(int frames in new[]{20000,31000,1000,44000}){
                var part=Render(chunked,frames,55,0.8);
                Array.Copy(part,0,joined,offset,part.Length);offset+=part.Length;
            }
            for(int i=0;i<whole.Length;i++){Assert.That(joined[i],Is.EqualTo(whole[i]).Within(1e-6f),"サンプル "+i);}
        }

        /// <summary>根音が変わっても波形が連続する（隣のサンプルの差が小さい。最高の部分音 4 倍音でも 1 サンプルの位相の進みは小さい）。</summary>
        [Test]
        public void RootGlideDoesNotClick(){
            var synth=new AsteriaAmbientSynth(48000,55);
            Render(synth,48000,55,0.8);
            float[] data=Render(synth,48000*10,87.31,0.8);
            float maxStep=0;
            for(int i=1;i<data.Length/2;i++){maxStep=Math.Max(maxStep,Math.Abs(data[i*2]-data[(i-1)*2]));}
            Assert.That(maxStep,Is.LessThan(0.08f),"クリック");
            // 根音は目標へ近づく（時定数 6 秒、10 秒で 80% 以上）
            Assert.That(synth.Root,Is.GreaterThan(55+(87.31-55)*0.8));
            Assert.That(synth.Root,Is.LessThanOrEqualTo(87.31));
        }

        /// <summary>同じ入力は同じ波形（決定論）。モノラルは左右の平均。</summary>
        [Test]
        public void IsDeterministicAndMonoIsTheMean(){
            var a=Render(new AsteriaAmbientSynth(44100,55),10000,73.42,0.5);
            var b=Render(new AsteriaAmbientSynth(44100,55),10000,73.42,0.5);
            Assert.That(b,Is.EqualTo(a));
            var stereo=Render(new AsteriaAmbientSynth(44100,55),2000,55,0.5,2);
            var mono=Render(new AsteriaAmbientSynth(44100,55),2000,55,0.5,1);
            for(int i=0;i<2000;i++){Assert.That(mono[i],Is.EqualTo(0.5f*(stereo[i*2]+stereo[i*2+1])).Within(1e-6f));}
        }

        /// <summary>
        /// エンディングの暗転: D1 の終わり（EndingTime）の 6 秒前までは 0、D1 の終わりで 1、途中は単調に増える。既定（案 B）は 3 秒黒のまま、その後 3 秒で 0 へ下がり（D2 の降下が見える）、
        /// 物語の終わり（D2 の後）は 0。案 A は黒を置かずに下がる。
        /// </summary>
        [Test]
        public void EndingFadeRisesToBlackAtTheEndOfD1AndOpensOnTheEpilogue(){
            double end=AsteriaStoryTimeline.EndingTime;
            Assert.That(AsteriaStoryDirector.EndingStyle,Is.EqualTo(AsteriaStoryDirector.AsteriaEndingStyle.TitleThenEpilogue),"既定は案 B");
            Assert.That(AsteriaStoryDirector.EndingFade(0),Is.EqualTo(0));
            Assert.That(AsteriaStoryDirector.EndingFade(end-AsteriaStoryDirector.EndingFadeSeconds),Is.EqualTo(0));
            Assert.That(AsteriaStoryDirector.EndingFade(end),Is.EqualTo(1));
            double previous=0;
            for(double t=end-8;t<=end;t+=0.25){double f=AsteriaStoryDirector.EndingFade(t);Assert.That(f,Is.GreaterThanOrEqualTo(previous));previous=f;}
            Assert.That(AsteriaStoryDirector.EndingTitleSeconds,Is.LessThan(AsteriaStoryDirector.EndingFadeSeconds),"タイトルは暗転の途中から");
            // 案 B: 黒を 3 秒置き、3 秒で明るくする（D2 の降り始めは 3 秒後なので、降下は明るくなりながら始まる）
            Assert.That(AsteriaStoryDirector.EndingFade(end+AsteriaStoryDirector.EndingHoldSeconds),Is.EqualTo(1));
            Assert.That(AsteriaStoryDirector.EndingFade(end+AsteriaStoryDirector.EndingHoldSeconds+AsteriaStoryDirector.EpilogueFadeInSeconds),Is.EqualTo(0));
            Assert.That(AsteriaStoryDirector.EndingFade(AsteriaStoryTimeline.Duration),Is.EqualTo(0),"物語の終わり（歩行へ渡る）は暗転なし");
            Assert.That(AsteriaStoryDirector.EndingFade(AsteriaStoryTimeline.Duration+100),Is.EqualTo(0));
            previous=1;
            for(double t=end;t<=end+10;t+=0.25){double f=AsteriaStoryDirector.EndingFade(t);Assert.That(f,Is.LessThanOrEqualTo(previous));previous=f;}
            Assert.That(AsteriaStoryTimeline.DescentStartSeconds,Is.GreaterThanOrEqualTo(AsteriaStoryDirector.EndingHoldSeconds),"黒の間は降り始めない");
            // タイトル: D1 の終わりの 4 秒前から出て、黒の間の最後の 1 秒で消える
            Assert.That(AsteriaStoryDirector.EndingTitleAlpha(end-AsteriaStoryDirector.EndingTitleSeconds),Is.EqualTo(0));
            Assert.That(AsteriaStoryDirector.EndingTitleAlpha(end),Is.EqualTo(1));
            Assert.That(AsteriaStoryDirector.EndingTitleAlpha(end+AsteriaStoryDirector.EndingHoldSeconds-AsteriaStoryDirector.EndingTitleOutSeconds),Is.EqualTo(1));
            Assert.That(AsteriaStoryDirector.EndingTitleAlpha(end+AsteriaStoryDirector.EndingHoldSeconds),Is.EqualTo(0),"明るくなる前に消える");
            // 案 A: タイトルなし、黒を置かない
            var a=AsteriaStoryDirector.AsteriaEndingStyle.NoTitle;
            Assert.That(AsteriaStoryDirector.EndingFade(end,a),Is.EqualTo(1));
            Assert.That(AsteriaStoryDirector.EndingFade(end+AsteriaStoryDirector.EpilogueFadeInSeconds,a),Is.EqualTo(0));
            for(double t=end-8;t<=end+5;t+=0.25){Assert.That(AsteriaStoryDirector.EndingTitleAlpha(t,a),Is.EqualTo(0));}
        }

        [Test]
        public void ChapterRootsAndInvalidArguments(){
            Assert.That(AsteriaAmbientSynth.RootForChapter('A'),Is.EqualTo(55));
            Assert.That(AsteriaAmbientSynth.RootForChapter('b'),Is.EqualTo(73.42));
            Assert.That(AsteriaAmbientSynth.RootForChapter('C'),Is.EqualTo(87.31));
            Assert.That(AsteriaAmbientSynth.RootForChapter('D'),Is.EqualTo(55));
            Assert.That(AsteriaAmbientSynth.RootForChapter('?'),Is.EqualTo(55));
            Assert.Throws<ArgumentOutOfRangeException>(()=>new AsteriaAmbientSynth(0,55));
            Assert.Throws<ArgumentOutOfRangeException>(()=>new AsteriaAmbientSynth(48000,0));
            Assert.Throws<ArgumentOutOfRangeException>(()=>new AsteriaAmbientSynth(48000,55).Fill(new float[4],3,55,1));
        }

        /// <summary>Web のループ（RenderLoop）: 長さは seconds × サンプル周波数、有限で [-1, 1] に収まり、継ぎ目（最後のサンプル → 最初のサンプル）が連続し、同じ入力では同じ結果。</summary>
        [Test]
        public void WebLoopIsSeamlessFiniteAndDeterministic(){
            const int rate=8000;
            float[] loop=AsteriaAmbientSynth.RenderLoop(rate,55,6,2);
            Assert.That(loop.Length,Is.EqualTo(6*rate*2));
            float peak=0,maxStep=0;
            for(int i=0;i<loop.Length;i++){
                Assert.That(float.IsFinite(loop[i]),Is.True);
                peak=Math.Max(peak,Math.Abs(loop[i]));
                if(i>=2){maxStep=Math.Max(maxStep,Math.Abs(loop[i]-loop[i-2]));}
            }
            Assert.That(peak,Is.LessThanOrEqualTo(1f));
            Assert.That(peak,Is.GreaterThan(0.05f),"無音ではない");
            for(int c=0;c<2;c++){
                float seam=Math.Abs(loop[(loop.Length/2-1)*2+c]-loop[c]);
                Assert.That(seam,Is.LessThanOrEqualTo(maxStep*1.5f+1e-6f),"継ぎ目の段差 ch"+c);
            }
            float[] again=AsteriaAmbientSynth.RenderLoop(rate,55,6,2);
            Assert.That(again,Is.EqualTo(loop));
        }

        /// <summary>
        /// ループの中身は、同じ根音で続けて作った参照の波形と一致する（継ぎ目の式の検証。重ねの位置や長さのずれを検出する）:
        /// 重ねの後ろ（crossfade 以降）は参照そのもの、先頭（t = 0）は参照の loopFrames 番目（続きの音が 100%）、重ねの途中は等パワーの混合。
        /// </summary>
        [Test]
        public void WebLoopMatchesTheContinuousReferenceWaveform(){
            const int rate=8000,loopFrames=6*rate,crossfadeFrames=2*rate;
            float[] loop=AsteriaAmbientSynth.RenderLoop(rate,55,6,2);
            var reference=new float[(loopFrames+crossfadeFrames)*2];
            new AsteriaAmbientSynth(rate,55).Fill(reference,2,55,0.85);
            for(int c=0;c<2;c++){Assert.That(loop[c],Is.EqualTo(reference[loopFrames*2+c]).Within(1e-6),"先頭は続きの音 ch"+c);}
            for(int i=crossfadeFrames;i<loopFrames;i+=97){
                for(int c=0;c<2;c++){Assert.That(loop[i*2+c],Is.EqualTo(reference[i*2+c]).Within(1e-6),"重ねの後ろ i="+i);}
            }
            for(int i=0;i<crossfadeFrames;i+=211){
                double t=(double)i/crossfadeFrames;
                for(int c=0;c<2;c++){
                    double expected=reference[(loopFrames+i)*2+c]*Math.Cos(t*Math.PI/2)+reference[i*2+c]*Math.Sin(t*Math.PI/2);
                    Assert.That(loop[i*2+c],Is.EqualTo(expected).Within(1e-5),"重ねの途中 i="+i);
                }
            }
        }

        /// <summary>LoopRenderer を少しずつ進めても、一度に作った結果と同じ。無効な重ね（長さ以上）は拒否する。</summary>
        [Test]
        public void IncrementalLoopRendererMatchesOneShot(){
            const int rate=4000;
            float[] oneShot=AsteriaAmbientSynth.RenderLoop(rate,73.42,3,1);
            var renderer=new AsteriaAmbientSynth.LoopRenderer(rate,73.42,3,1);
            int steps=0;
            while(!renderer.Done){renderer.Step(777);steps++;Assert.That(renderer.Progress,Is.InRange(0f,1f));}
            Assert.That(steps,Is.GreaterThan(5));
            Assert.That(renderer.Result,Is.EqualTo(oneShot));
            Assert.Throws<ArgumentOutOfRangeException>(()=>new AsteriaAmbientSynth.LoopRenderer(rate,55,2,2));
        }
    }
}
