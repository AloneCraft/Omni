using System;

namespace VirtualGeometry.World{
    public enum PlanetLodBudgetMode{Fixed,Adaptive}
    [Flags] public enum PlanetLodBudgetSignals{Frame=1,Residency=2,Pending=4,All=7}

    /// <summary>各値は測定値/予算。nullは未取得で、0の余裕とは扱わない。</summary>
    public readonly struct PlanetLodBudgetSample{
        public readonly double? Frame,Residency,Pending;
        public PlanetLodBudgetSample(double? frame,double? residency,double? pending){
            Check(frame);Check(residency);Check(pending);Frame=frame;Residency=residency;Pending=pending;
        }
        private static void Check(double? value){
            if(value.HasValue&&(value.Value<0||double.IsNaN(value.Value)||double.IsInfinity(value.Value))){throw new ArgumentOutOfRangeException(nameof(value));}
        }
    }

    /// <summary>Layer全体の閾値倍率だけを調整する。選択cutや接地、pool容量を直接変更しない。</summary>
    public sealed class PlanetLodBudgetController{
        public const double MaximumMultiplier=2,RecoveryThreshold=.8,RecoveryDelaySeconds=1;
        public const double AttackSeconds=.25,RecoveryPerSecond=.95;
        public double Multiplier{get;private set;}=1;
        private double lowSeconds;
        private long lastFrame=long.MinValue;
        public void Reset(){Multiplier=1;lowSeconds=0;lastFrame=long.MinValue;}

        /// <summary>
        /// 保存された信号の指定を、<see cref="Step"/> へ渡せる形にする。Inspector の Flags の欄で「Everything」を選ぶと、Unity は定義した信号の外のビットも
        /// 立てた値(-1)を書くので、定義の外のビットを落として全ての信号(<see cref="PlanetLodBudgetSignals.All"/>)にする。
        /// 「Nothing」(0)は 0 のまま返す(見る信号が無い指定で、<see cref="Step"/> は受け付けない。呼ぶ側が扱いを決める)。
        /// </summary>
        public static PlanetLodBudgetSignals FromSerialized(PlanetLodBudgetSignals value)=>value&PlanetLodBudgetSignals.All;

        /// <summary>1 frameの全Cameraに同じ倍率を返す。欠測があれば回復せず、有効な超過信号には反応する。</summary>
        public double Step(long frame,PlanetLodBudgetMode mode,double deltaSeconds,in PlanetLodBudgetSample sample,PlanetLodBudgetSignals monitored=PlanetLodBudgetSignals.All){
            if(deltaSeconds<0||double.IsNaN(deltaSeconds)||double.IsInfinity(deltaSeconds)){throw new ArgumentOutOfRangeException(nameof(deltaSeconds));}
            if(mode!=PlanetLodBudgetMode.Fixed&&mode!=PlanetLodBudgetMode.Adaptive){throw new ArgumentOutOfRangeException(nameof(mode));}
            if(monitored==0||(monitored&~PlanetLodBudgetSignals.All)!=0){throw new ArgumentOutOfRangeException(nameof(monitored));}
            if(frame<lastFrame){throw new ArgumentOutOfRangeException(nameof(frame));}
            if(frame==lastFrame){return Multiplier;}
            lastFrame=frame;
            if(mode==PlanetLodBudgetMode.Fixed){Multiplier=1;lowSeconds=0;return Multiplier;}
            double peak=0;bool complete=true;
            Accumulate(sample.Frame,PlanetLodBudgetSignals.Frame,monitored,ref peak,ref complete);
            Accumulate(sample.Residency,PlanetLodBudgetSignals.Residency,monitored,ref peak,ref complete);
            Accumulate(sample.Pending,PlanetLodBudgetSignals.Pending,monitored,ref peak,ref complete);
            if(peak>1){
                Multiplier=Math.Min(MaximumMultiplier,Multiplier*Math.Pow(peak,deltaSeconds/(2*AttackSeconds)));
                lowSeconds=0;
            }else if(complete&&peak<=RecoveryThreshold){
                double wait=Math.Max(0,RecoveryDelaySeconds-lowSeconds);
                double recovery=Math.Max(0,deltaSeconds-wait);
                lowSeconds=Math.Min(RecoveryDelaySeconds,lowSeconds+deltaSeconds);
                Multiplier=Math.Max(1,Multiplier*Math.Pow(RecoveryPerSecond,recovery));
            }else{lowSeconds=0;}
            return Multiplier;
        }
        private static void Accumulate(double? ratio,PlanetLodBudgetSignals signal,PlanetLodBudgetSignals monitored,ref double peak,ref bool complete){
            if((monitored&signal)==0){return;}
            if(!ratio.HasValue){complete=false;return;}
            peak=Math.Max(peak,ratio.Value);
        }
    }
}
