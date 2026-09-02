using System;

namespace Omni.Galaxy{
    internal readonly struct GalaxyPlayerInputAcceptanceTimeline{
        internal readonly string TargetIsland;
        internal readonly string TargetBody;
        internal readonly double BeforeTime;
        internal readonly double WheelTime;
        internal readonly double FocusTime;

        internal GalaxyPlayerInputAcceptanceTimeline(
            string targetIsland,string targetBody,double beforeTime,
            double wheelTime,double focusTime){
            this.TargetIsland=targetIsland;
            this.TargetBody=targetBody;
            this.BeforeTime=beforeTime;
            this.WheelTime=wheelTime;
            this.FocusTime=focusTime;
        }
    }

    internal static class GalaxyPlayerInputAcceptanceContract{
        internal static bool TryResolveTimeline(
            GalaxyShowDefinition show,out GalaxyPlayerInputAcceptanceTimeline timeline,
            out string failure){
            timeline=default;
            failure=null;
            GalaxyShot[] shots=show!=null?show.Shots:null;
            if(shots==null||shots.Length==0){
                failure="Show has no shots.";
                return false;
            }

            double cursor=0.0;
            for(int i=0;i<shots.Length;i++){
                GalaxyShot shot=shots[i];
                double duration=shot.DurationSeconds;
                if(duration>0.0&&shot.StartDistanceRadii!=shot.EndDistanceRadii&&
                   !string.IsNullOrEmpty(shot.TargetIsland)&&
                   !string.IsNullOrEmpty(shot.TargetBody)){
                    bool startIsFar=shot.StartDistanceRadii>shot.EndDistanceRadii;
                    double farNormalized=startIsFar?0.12:0.88;
                    double nearNormalized=startIsFar?0.88:0.12;
                    timeline=new GalaxyPlayerInputAcceptanceTimeline(
                        shot.TargetIsland,shot.TargetBody,
                        cursor+duration*farNormalized,
                        cursor+duration*0.5,
                        cursor+duration*nearNormalized);
                    return true;
                }

                cursor+=Math.Max(0.0,duration);
            }

            failure="Show has no positive-duration shot with a changing distance.";
            return false;
        }
    }
}
