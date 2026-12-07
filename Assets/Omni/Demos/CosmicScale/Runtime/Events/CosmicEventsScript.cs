using System;

namespace Omni.CosmicScale{
    /// <summary>時計の節: 場面の進み <see cref="At"/>（0..1）での早送りの倍率（1 実秒あたりのイベントの秒）。節の間は倍率を対数で補間します。</summary>
    public readonly struct CosmicEventClock{
        public readonly double At,Rate;
        public CosmicEventClock(double at,double rate){this.At=at;this.Rate=rate;}
    }

    /// <summary>カメラの節: 場面の進み <see cref="At"/> での主役までの距離（m）と、方位・仰角（度）。節の間は距離を対数で、角度を線形で、滑らかに補間します。</summary>
    public readonly struct CosmicEventCameraKey{
        public readonly double At,Distance,Yaw,Pitch;
        public CosmicEventCameraKey(double at,double distance,double yaw,double pitch){this.At=at;this.Distance=distance;this.Yaw=yaw;this.Pitch=pitch;}
    }

    /// <summary>宇宙イベント図鑑の 1 場面の台本（DevelopmentDocs/Plans/CosmicEventsDesign.md の「イベントの並び」）。</summary>
    public sealed class CosmicEventScene{
        /// <summary>場面の ID（文言の ID は ev.&lt;Id&gt;.title など）。</summary>
        public readonly string Id;
        /// <summary>自動再生の長さ（実時間の秒）。</summary>
        public readonly double Seconds;
        public readonly CosmicEventClock[] Clock;
        public readonly CosmicEventCameraKey[] Camera;
        /// <summary>シークバーに名前を出すか（文言 ev.&lt;Id&gt;.seek）。</summary>
        public readonly bool Major;
        public CosmicEventScene(string id,double seconds,CosmicEventClock[] clock,CosmicEventCameraKey[] camera,bool major=true){
            if(clock==null||clock.Length==0){throw new ArgumentException("時計の節がありません: "+id);}
            if(camera==null||camera.Length==0){throw new ArgumentException("カメラの節がありません: "+id);}
            this.Id=id;this.Seconds=seconds;this.Clock=clock;this.Camera=camera;this.Major=major;
        }
        public string TitleId=>"ev."+this.Id+".title";
        public string BodyId=>"ev."+this.Id+".body";
        public string NoteId=>"ev."+this.Id+".note";
        public string SeekId=>"ev."+this.Id+".seek";
    }

    /// <summary>
    /// 宇宙イベント図鑑の台本（純関数）。場面を時間スケールの順に並べ、再生位置（全体の実時間の秒）から場面・場面の進み・イベントの時刻・時計・カメラを求めます。
    /// 場面ごとの時計（1 実秒あたりのイベントの秒）は節の間を対数で補間し、イベントの時刻はその積分（区間ごとの解析解）です。
    /// カメラの距離は、天体の大きさの違いが何桁もあるので対数で補間します（引きで始め、見せ場で寄る）。値は撮影で決めた表示用の値です。
    /// </summary>
    public static class CosmicEventsScript{
        public const double Millisecond=1e-3,Minute=60,Hour=3600,Day=86400,Week=7*Day;
        public const double Year=CosmicOrbit.JulianYearSeconds,Month=Year/12;
        public const double Kilometer=1e3,LightYear=9.4607304725808e15,Parsec=3.0856775814913673e16,AstronomicalUnit=1.495978707e11;

        public static readonly CosmicEventScene[] Scenes={
            // 1. かに星雲のパルサー: 1秒 = 20ミリ秒（約 1.7 秒で 1 回転）、最後に実時間へ。星雲の全体 → 中性子星とビーム。
            new CosmicEventScene("pulsar",30,
                new[]{new CosmicEventClock(0,20*Millisecond),new CosmicEventClock(0.8,20*Millisecond),new CosmicEventClock(0.95,1)},
                new[]{new CosmicEventCameraKey(0,16*LightYear,20,15),new CosmicEventCameraKey(0.2,16*LightYear,30,15),new CosmicEventCameraKey(0.55,80*Kilometer,60,15),new CosmicEventCameraKey(1,120*Kilometer,90,15)}),
            // 2. GW150914: 1秒 = 10ミリ秒（最後の 0.2 秒を約 20 秒に）。
            new CosmicEventScene("bbh",30,
                new[]{new CosmicEventClock(0,10*Millisecond)},
                new[]{new CosmicEventCameraKey(0,30000*Kilometer,30,35),new CosmicEventCameraKey(0.62,1500*Kilometer,70,22),new CosmicEventCameraKey(1,4000*Kilometer,110,28)}),
            // 3. GW170817 の章: 合体と重力波 → ガンマ線バースト → キロノバ（時計を速めて 1秒 = 1日へ）。ジェットは軌道面に垂直（物体の Y）なので、
            //    バーストの間にカメラを横（仰角 20°）から真上近く（仰角 82°）へ回し込み、ビーミングで白く飛ぶのを見せます。キロノバの間は、カメラを青い殻の半径（0.3c × 経過時間）の約 4 倍に保って引きます（時計が指数で速まるので、引きの節を細かく置く）。
            new CosmicEventScene("bns",42,
                new[]{new CosmicEventClock(0,10*Millisecond),new CosmicEventClock(0.28,10*Millisecond),new CosmicEventClock(0.32,1),new CosmicEventClock(0.5,1),new CosmicEventClock(0.62,Day),new CosmicEventClock(1,Day)},
                new[]{new CosmicEventCameraKey(0,300*Kilometer,30,30),new CosmicEventCameraKey(0.28,150*Kilometer,60,25),new CosmicEventCameraKey(0.36,3e5*Kilometer,85,20),new CosmicEventCameraKey(0.48,3e5*Kilometer,175,88),new CosmicEventCameraKey(0.52,3e5*Kilometer,190,40),
                    new CosmicEventCameraKey(0.6,2.1e9*Kilometer,205,32),new CosmicEventCameraKey(0.62,1.4e10*Kilometer,210,30),new CosmicEventCameraKey(0.66,6.6e10*Kilometer,214,28),
                    new CosmicEventCameraKey(0.72,1.45e11*Kilometer,218,27),new CosmicEventCameraKey(0.85,3.1e11*Kilometer,224,26),new CosmicEventCameraKey(1,5e11*Kilometer,230,25)}),
            // 4. 比較: 中性子星 + ブラックホール（GW200105）。
            new CosmicEventScene("nsbh",15,
                new[]{new CosmicEventClock(0,10*Millisecond)},
                new[]{new CosmicEventCameraKey(0,600*Kilometer,40,30),new CosmicEventCameraKey(0.8,300*Kilometer,90,25),new CosmicEventCameraKey(1,350*Kilometer,100,25)},false),
            // 5. SGR 1806-20 の巨大フレア: 閃光は 1秒 = 10ミリ秒、その後は実時間、最後に地球の電離層。
            new CosmicEventScene("magnetar",35,
                new[]{new CosmicEventClock(0,1),new CosmicEventClock(0.25,10*Millisecond),new CosmicEventClock(0.4,10*Millisecond),new CosmicEventClock(0.5,1)},
                new[]{new CosmicEventCameraKey(0,2000*Kilometer,20,20),new CosmicEventCameraKey(0.3,300*Kilometer,50,15),new CosmicEventCameraKey(0.8,600*Kilometer,90,15),new CosmicEventCameraKey(0.9,3e4*Kilometer,120,10),new CosmicEventCameraKey(1,2.5e4*Kilometer,130,10)}),
            // 6. プロキシマ・ケンタウリのフレアと惑星 b: 実時間。
            new CosmicEventScene("proxima",25,
                new[]{new CosmicEventClock(0,1)},
                new[]{new CosmicEventCameraKey(0,3e7*Kilometer,30,15),new CosmicEventCameraKey(0.4,5e6*Kilometer,50,12),new CosmicEventCameraKey(1,8e6*Kilometer,80,12)}),
            // 7. 太陽の章: プロミネンス（1秒 = 10分）→ フレア → CME（1秒 = 1時間）→ オーロラ。
            new CosmicEventScene("sun",60,
                new[]{new CosmicEventClock(0,10*Minute),new CosmicEventClock(0.35,10*Minute),new CosmicEventClock(0.5,Hour),new CosmicEventClock(1,Hour)},
                new[]{new CosmicEventCameraKey(0,4e6*Kilometer,20,10),new CosmicEventCameraKey(0.3,1.2e6*Kilometer,40,10),new CosmicEventCameraKey(0.6,1.2e8*Kilometer,60,20),new CosmicEventCameraKey(0.85,1.5e5*Kilometer,80,20),new CosmicEventCameraKey(1,4e4*Kilometer,85,15)}),
            // 8. へびつかい座 RS 星（回帰新星）: 1秒 = 1日。
            new CosmicEventScene("nova",30,
                new[]{new CosmicEventClock(0,Day)},
                new[]{new CosmicEventCameraKey(0,1e9*Kilometer,30,25),new CosmicEventCameraKey(0.15,6e8*Kilometer,60,20),new CosmicEventCameraKey(0.35,4e9*Kilometer,80,22),new CosmicEventCameraKey(1,1.5e10*Kilometer,100,25)}),
            // 9. AT2022cmc（ジェットを出す潮汐破壊）: 1秒 = 1週。
            new CosmicEventScene("tde",35,
                new[]{new CosmicEventClock(0,Week)},
                new[]{new CosmicEventCameraKey(0,1.5e9*Kilometer,30,25),new CosmicEventCameraKey(0.25,6e8*Kilometer,60,20),new CosmicEventCameraKey(0.5,1e9*Kilometer,90,18),new CosmicEventCameraKey(1,4e9*Kilometer,120,15)}),
            // 10. もしベテルギウスが超新星になったら: 1秒 = 1か月。最後に地球の夜空。
            new CosmicEventScene("supernova",35,
                new[]{new CosmicEventClock(0,Month)},
                new[]{new CosmicEventCameraKey(0,5e9*Kilometer,30,15),new CosmicEventCameraKey(0.3,3e9*Kilometer,50,12),new CosmicEventCameraKey(0.6,1.5e12*Kilometer,80,12),new CosmicEventCameraKey(CosmicSupernovaStage.EarthTo,CosmicSupernovaStage.EarthDistance,CosmicSupernovaStage.EarthView().yaw,CosmicSupernovaStage.EarthView().pitch),new CosmicEventCameraKey(1,CosmicSupernovaStage.EarthDistance,CosmicSupernovaStage.EarthView().yaw,CosmicSupernovaStage.EarthView().pitch)}),
            // 11. M87 のジェットと見かけの超光速運動: 1秒 = 1年。
            new CosmicEventScene("m87",30,
                new[]{new CosmicEventClock(0,Year)},
                new[]{new CosmicEventCameraKey(0,60000*LightYear,30,15),new CosmicEventCameraKey(0.35,9000*LightYear,33,15),new CosmicEventCameraKey(1,1800*LightYear,38,15)}),
            // 12. OJ 287 の二重ブラックホール: 1秒 = 1年。
            new CosmicEventScene("oj287",30,
                new[]{new CosmicEventClock(0,Year)},
                new[]{new CosmicEventCameraKey(0,1*LightYear,30,30),new CosmicEventCameraKey(0.5,0.3*LightYear,60,25),new CosmicEventCameraKey(1,0.5*LightYear,100,25)}),
            // 13. 超新星残骸: カシオペア座 A（1秒 = 100年）→ 網状星雲（速める）。
            new CosmicEventScene("remnant",35,
                new[]{new CosmicEventClock(0,100*Year),new CosmicEventClock(0.4,100*Year),new CosmicEventClock(0.7,1000*Year),new CosmicEventClock(1,1000*Year)},
                new[]{new CosmicEventCameraKey(0,40*LightYear,30,15),new CosmicEventCameraKey(0.4,30*LightYear,60,15),new CosmicEventCameraKey(1,150*LightYear,100,20)}),
            // 星の一生（恒星の誕生 → 超新星爆発 → パルサー → マグネター）: 1秒 = 10万年 → 100万年（主系列）→ 10万年（超巨星）→ 1日〜1年（爆発）→ 20ミリ秒（パルサー）→ 実時間（マグネター）。
            //    カメラは分子雲（10 光年）→ 主系列の星（0.5 au）→ 超巨星（25 au）→ 爆発の殻の外（2×10^15 m）→ 中性子星（120 km）。寄りは対数の段差が大きいので 0.58〜0.82 に広げる。
            new CosmicEventScene("lifecycle",60,
                new[]{new CosmicEventClock(0,1e5*Year),new CosmicEventClock(0.16,1e5*Year),new CosmicEventClock(0.2,1e6*Year),new CosmicEventClock(0.34,1e6*Year),new CosmicEventClock(0.37,1e5*Year),
                    new CosmicEventClock(0.44,1e5*Year),new CosmicEventClock(0.48,Day),new CosmicEventClock(0.52,Year),new CosmicEventClock(0.58,Year),new CosmicEventClock(0.74,20*Millisecond),
                    new CosmicEventClock(0.9,20*Millisecond),new CosmicEventClock(0.92,1),new CosmicEventClock(1,1)},
                new[]{new CosmicEventCameraKey(0,10*LightYear,20,15),new CosmicEventCameraKey(0.18,0.05*LightYear,40,15),new CosmicEventCameraKey(0.3,0.5*AstronomicalUnit,55,12),new CosmicEventCameraKey(0.36,0.6*AstronomicalUnit,65,12),
                    new CosmicEventCameraKey(0.46,25*AstronomicalUnit,80,12),new CosmicEventCameraKey(0.58,2e15,100,15),new CosmicEventCameraKey(0.82,120*Kilometer,140,15),
                    new CosmicEventCameraKey(0.9,120*Kilometer,160,15),new CosmicEventCameraKey(1,300*Kilometer,180,15)}),
            // 14. M82 の超銀河風: 1秒 = 10万年。
            new CosmicEventScene("starburst",30,
                new[]{new CosmicEventClock(0,1e5*Year)},
                new[]{new CosmicEventCameraKey(0,1.2e5*LightYear,30,15),new CosmicEventCameraKey(0.5,5e4*LightYear,60,10),new CosmicEventCameraKey(1,8e4*LightYear,90,12)}),
            // 15. 天の川とアンドロメダの衝突: 1秒 = 1000万年。最後に地球の夜空。
            new CosmicEventScene("collision",45,
                new[]{new CosmicEventClock(0,1e7*Year)},
                new[]{new CosmicEventCameraKey(0,1.5e6*LightYear,30,30),new CosmicEventCameraKey(0.6,6e5*LightYear,80,25),new CosmicEventCameraKey(1,9e5*LightYear,120,30)}),
        };

        public static int Count=>Scenes.Length;
        public static double TotalSeconds{
            get{double total=0;foreach(CosmicEventScene s in Scenes){total+=s.Seconds;}return total;}
        }

        /// <summary>場面 <paramref name="index"/> が始まる再生位置（実時間の秒）。</summary>
        public static double SceneStart(int index){
            double start=0;
            for(int i=0;i<Math.Clamp(index,0,Scenes.Length);i++){start+=Scenes[i].Seconds;}
            return start;
        }

        /// <summary>再生位置（実時間の秒）の場面と、場面の進み（0..1）。最後の場面の終わりは進み 1。</summary>
        public static int SceneAt(double position,out double progress){
            double start=0;
            for(int i=0;i<Scenes.Length;i++){
                double seconds=Scenes[i].Seconds;
                if(position<start+seconds||i==Scenes.Length-1){
                    progress=Math.Clamp((position-start)/seconds,0,1);
                    return i;
                }
                start+=seconds;
            }
            progress=1;return Scenes.Length-1;
        }

        /// <summary>場面 <paramref name="index"/> の進み <paramref name="progress"/> での時計の倍率（1 実秒あたりのイベントの秒）。</summary>
        public static double Rate(int index,double progress){
            CosmicEventClock[] clock=Scenes[index].Clock;
            double f=Math.Clamp(progress,0,1);
            if(f<=clock[0].At){return clock[0].Rate;}
            for(int i=1;i<clock.Length;i++){
                if(f<=clock[i].At){
                    double x=(f-clock[i-1].At)/Math.Max(clock[i].At-clock[i-1].At,1e-12);
                    return Math.Exp(Math.Log(clock[i-1].Rate)+(Math.Log(clock[i].Rate)-Math.Log(clock[i-1].Rate))*x);
                }
            }
            return clock[clock.Length-1].Rate;
        }

        /// <summary>場面 <paramref name="index"/> の始めから進み <paramref name="progress"/> までに過ぎたイベントの時間（秒）。倍率の積分（区間ごとの解析解）。</summary>
        public static double EventTime(int index,double progress){
            CosmicEventScene scene=Scenes[index];
            CosmicEventClock[] clock=scene.Clock;
            double f=Math.Clamp(progress,0,1);
            double total=0;
            // 最初の節より前と最後の節より後は一定の倍率。
            double a=0,ra=clock[0].Rate;
            for(int i=0;i<=clock.Length&&a<f;i++){
                double b=i<clock.Length?clock[i].At:1;
                double rb=i<clock.Length?clock[i].Rate:clock[clock.Length-1].Rate;
                if(b<=a){ra=rb;continue;}
                double end=Math.Min(b,f);
                double k=(Math.Log(rb)-Math.Log(ra))/(b-a);
                total+=Math.Abs(k)<1e-12?ra*(end-a):ra*(Math.Exp(k*(end-a))-1)/k;
                a=b;ra=rb;
            }
            return total*scene.Seconds;
        }

        /// <summary>場面 <paramref name="index"/> の進み <paramref name="progress"/> のカメラ（主役までの距離 m、方位・仰角 度）。</summary>
        public static (double distance,double yaw,double pitch) CameraAt(int index,double progress){
            CosmicEventCameraKey[] keys=Scenes[index].Camera;
            double f=Math.Clamp(progress,0,1);
            if(f<=keys[0].At){return (keys[0].Distance,keys[0].Yaw,keys[0].Pitch);}
            for(int i=1;i<keys.Length;i++){
                if(f<=keys[i].At){
                    CosmicEventCameraKey p=keys[i-1],q=keys[i];
                    double x=(f-p.At)/Math.Max(q.At-p.At,1e-12);
                    double s=x*x*(3-2*x);
                    // 角度は線形（ゆっくり回り込み続ける）、距離は滑らかに対数で（引き → 寄り）。
                    return (Math.Exp(Math.Log(p.Distance)+(Math.Log(q.Distance)-Math.Log(p.Distance))*s),p.Yaw+(q.Yaw-p.Yaw)*x,p.Pitch+(q.Pitch-p.Pitch)*s);
                }
            }
            CosmicEventCameraKey last=keys[keys.Length-1];
            return (last.Distance,last.Yaw,last.Pitch);
        }
    }
}
