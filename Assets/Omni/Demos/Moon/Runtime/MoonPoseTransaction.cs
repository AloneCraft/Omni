using System;

namespace Omni.Moon{
    /// <summary>同じ時刻の姿勢と地面高さが揃ったときだけ公開する。取得待ちで別の位置と古い高さを組み合わせない。</summary>
    public sealed class MoonPoseTransaction{
        public delegate bool GroundQuery(MoonWaypoint pose,out double heightMeters);
        private bool pending;
        private double candidateSeconds;
        private MoonWaypoint candidate;
        private MoonWaypoint? manual;

        public void Reset(){this.pending=false;}

        public bool TryAdvance(MoonWaypoint[] route,double currentSeconds,double stepSeconds,bool loop,MoonWaypoint? manualPose,
            GroundQuery ground,out MoonWaypoint pose,out double seconds,out double height){
            pose=default;seconds=currentSeconds;height=0;
            if(route==null||route.Length==0||ground==null){throw new ArgumentNullException();}
            if(!double.IsFinite(currentSeconds)||!double.IsFinite(stepSeconds)||stepSeconds<0){throw new ArgumentOutOfRangeException();}
            if(!this.pending||!Nullable.Equals(this.manual,manualPose)){
                double duration=route[route.Length-1].Seconds;
                this.candidateSeconds=currentSeconds+stepSeconds;
                if(this.candidateSeconds>duration){this.candidateSeconds=loop?this.candidateSeconds%duration:duration;}
                this.candidate=manualPose??MoonTourMath.Evaluate(route,this.candidateSeconds,out _);
                this.manual=manualPose;this.pending=true;
            }
            if(!ground(this.candidate,out double sampled)||!double.IsFinite(sampled)){return false;}
            pose=this.candidate;seconds=this.candidateSeconds;height=sampled;this.pending=false;
            return true;
        }
    }
}
