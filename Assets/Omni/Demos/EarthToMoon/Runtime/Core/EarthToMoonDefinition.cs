using System;
using UnityEngine;
using L=Omni.Logical;

namespace Omni.EarthToMoon{
    /// <summary>
    /// EarthToMoonの本編(360秒)または月側確認区間(85秒)の章定義。
    /// Configuration/Journey.assetとLunarGate.assetとしてEarthToMoonSceneBuilderが生成し、Demo Director・字幕Track・Bakeが共有します。
    /// </summary>
    public sealed class EarthToMoonDefinition:ScriptableObject{
        [Serializable]
        public sealed class Shot{
            public double Time;
            public string Title="",Caption="";
        }

        [SerializeField]private Shot[] m_Shots=Array.Empty<Shot>();
        [SerializeField]private double m_Duration=360;
        [SerializeField]private bool m_LunarPreview;
        public bool LunarPreview=>this.m_LunarPreview;
        public Shot[] Shots=>this.m_Shots;
        public double Duration=>this.m_Duration;
        /// <summary>確認区間の0〜85秒を本編の265〜360秒へ写します。本編ではそのまま返します。</summary>
        public double MainTime(double seconds){
            if(this.m_LunarPreview){return EarthToMoonRideModel.PreviewStart+Math.Clamp(seconds/85,0,1)*(EarthToMoonRideModel.Duration-EarthToMoonRideModel.PreviewStart);}
            return seconds;
        }
        /// <summary>本編または月側確認区間の章を、RideModelの章時刻から設定します。</summary>
        /// <param name="lunarPreview">trueで265秒以降を85秒へ圧縮した確認区間を作ります。</param>
        public void ConfigureJourney(bool lunarPreview){
            this.m_LunarPreview=lunarPreview;this.m_Duration=EarthToMoonRideModel.Duration;
            int first=0;if(lunarPreview){this.m_Duration=85;first=EarthToMoonRideModel.PreviewFirstChapter;}
            double[] times=EarthToMoonRideModel.ChapterTimes;
            this.m_Shots=new Shot[times.Length-first];
            for(int i=first;i<times.Length;i++){
                double t=times[i];
                if(lunarPreview){t=(t-EarthToMoonRideModel.PreviewStart)*85/(EarthToMoonRideModel.Duration-EarthToMoonRideModel.PreviewStart);}
                this.m_Shots[i-first]=new Shot{Time=t,Title=EarthToMoonRideModel.Titles[i],Caption=EarthToMoonRideModel.Captions[i]};
            }
        }
        /// <summary>
        /// 章番号(本編0〜10、確認区間は8〜10)。アセットに焼き込んだ見出しは日本語なので、表示は章番号から実行環境の言語で引き直します。
        /// </summary>
        public int ChapterAt(int index)=>(this.m_LunarPreview?EarthToMoonRideModel.PreviewFirstChapter:0)+index;
        /// <summary>表示用の章名(実行環境の言語)。</summary>
        public string TitleAt(int index)=>EarthToMoonRideModel.Title(this.ChapterAt(index));
        /// <summary>表示用の字幕(実行環境の言語)。</summary>
        public string CaptionAt(int index)=>EarthToMoonRideModel.Caption(this.ChapterAt(index));
        /// <summary>任意時刻のカメラ姿勢を純粋計算します。絶対位置はfloatへ変換しません。</summary>
        public void Sample(double time,out L.Position3 position,out L.Quaternion rotation){
            EarthToMoonRideModel.Frame frame=EarthToMoonRideModel.Evaluate(this.MainTime(time));
            position=new L.Position3(frame.Camera.Position);rotation=EarthToMoonMath.Rotation(frame.Camera.Rotation);
        }
        /// <summary>指定時刻が属する章番号(Shots配列の添字)を返します。</summary>
        public int IndexAt(double time){
            int index=0;
            for(int i=1;i<this.m_Shots.Length;i++){if(time>=this.m_Shots[i].Time){index=i;}else{break;}}
            return index;
        }
    }
}
