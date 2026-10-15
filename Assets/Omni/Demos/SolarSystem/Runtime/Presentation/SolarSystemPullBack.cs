using System;
using Omni.SolarSystem.Ephemeris;

namespace Omni.SolarSystem{
    /// <summary>
    /// 「引き」の名場面のカメラの経路（2026-10-07 のユーザー指示「遠距離に俯瞰するとき、これらの近くを回るように離れていって」）。
    /// 地球 → 火星 → 木星 → 土星 → 天王星 → 海王星の順に、各惑星のまわりを回りながら次の惑星へ移り、最後は太陽の上空（約 100 au）から
    /// 小惑星帯・カイパーベルトまでの全体を見下ろします。位置は太陽中心（Unity 軸・メートル・倍精度）で、計算は純粋（UnityEngine に依存しない）。
    /// </summary>
    public static class SolarSystemPullBack{
        /// <summary>経由する惑星と、そのまわりを回る距離（半径の倍数、主な衛星の軌道の外側）。</summary>
        public static readonly (SolarBody body,double radii)[] Stops={
            (SolarBody.Earth,8),(SolarBody.Mars,10),(SolarBody.Jupiter,40),(SolarBody.Saturn,32),(SolarBody.Uranus,28),(SolarBody.Neptune,24),
        };
        /// <summary>1 つの惑星の区間の長さ（実時間の秒）と、最後に太陽の上空へ上がる区間の長さ。</summary>
        public const double StopSeconds=9,FinalSeconds=12;
        /// <summary>最後に見下ろす高さ（太陽からのメートル、約 100 au）と、黄道面からの仰角（度）。</summary>
        public const double FinalDistanceMeters=1.5e13,FinalElevationDegrees=62;
        /// <summary>惑星のまわりを回る速さ（度/秒）と、回る面の仰角（度）。</summary>
        public const double OrbitDegreesPerSecond=12,OrbitElevationDegrees=18,StartDegrees=-50;

        public static double Duration=>Stops.Length*StopSeconds+FinalSeconds;

        /// <summary>
        /// 経過 <paramref name="seconds"/> 秒のカメラの位置と、見る点（どちらも太陽中心）。前半は惑星のまわりを回り、後半で次の惑星（最後は上空）へなめらかに移ります。
        /// </summary>
        public static void Evaluate(double seconds,Func<SolarBody,Double3> position,Func<SolarBody,double> radius,out Double3 camera,out Double3 look){
            if(position==null){throw new ArgumentNullException(nameof(position));}
            if(radius==null){throw new ArgumentNullException(nameof(radius));}
            double t=Math.Max(0,Math.Min(seconds,Duration));
            int index=Math.Min((int)(t/StopSeconds),Stops.Length);
            if(index>=Stops.Length){
                // 最後の区間: 海王星のまわりから太陽の上空へ。
                double s=SmoothStep((t-Stops.Length*StopSeconds)/FinalSeconds);
                Orbit(Stops.Length-1,t,position,radius,out Double3 from,out Double3 fromLook);
                Double3 top=FinalPoint(position(SolarBody.Earth));
                camera=Travel(from,top,s);look=Lerp(fromLook,Double3.Zero,s);
                return;
            }
            double local=t-index*StopSeconds;
            Orbit(index,t,position,radius,out Double3 here,out Double3 hereLook);
            // 区間の後半 40% で次の停留点へ移ります。
            double blend=SmoothStep((local/StopSeconds-0.6)/0.4);
            if(blend<=0){camera=here;look=hereLook;return;}
            Double3 next,nextLook;
            if(index+1<Stops.Length){Orbit(index+1,t,position,radius,out next,out nextLook);}
            else{next=FinalPoint(position(SolarBody.Earth));nextLook=Double3.Zero;blend=0;}
            camera=Travel(here,next,blend);look=Lerp(hereLook,nextLook,blend);
        }

        /// <summary>停留点 <paramref name="index"/> の惑星のまわりを、太陽の側から回り込む位置。</summary>
        private static void Orbit(int index,double seconds,Func<SolarBody,Double3> position,Func<SolarBody,double> radius,out Double3 camera,out Double3 look){
            (SolarBody body,double radii)=Stops[index];
            Double3 center=position(body);
            Double3 sunward=(-center).Normalized;
            // 黄道面（Unity の y が北）の中で、太陽の側（昼の面）を中心に −50° から回り込みます。角度はこの惑星の区間の中の時間で決め、
            // 夜の側へ回り込まないようにします（全周させると火星を夜の側から見て暗く写った）。
            double local=seconds-index*StopSeconds;
            double angle=(StartDegrees+local*OrbitDegreesPerSecond)*Math.PI/180;
            double elevation=OrbitElevationDegrees*Math.PI/180;
            Double3 horizontal=Rotate(new Double3(sunward.X,0,sunward.Z).Normalized,angle);
            Double3 direction=horizontal*Math.Cos(elevation)+new Double3(0,Math.Sin(elevation),0);
            camera=center+direction*(radius(body)*radii);
            look=center;
        }

        /// <summary>太陽の上空の終点（地球の方向から仰角 <see cref="FinalElevationDegrees"/> で、<see cref="FinalDistanceMeters"/> の距離）。</summary>
        private static Double3 FinalPoint(Double3 earth){
            Double3 horizontal=new Double3(earth.X,0,earth.Z).Normalized;
            double e=FinalElevationDegrees*Math.PI/180;
            return (horizontal*Math.Cos(e)+new Double3(0,Math.Sin(e),0))*FinalDistanceMeters;
        }

        private static Double3 Rotate(Double3 v,double angle){
            double c=Math.Cos(angle),s=Math.Sin(angle);
            return new Double3(v.X*c-v.Z*s,v.Y,v.X*s+v.Z*c);
        }

        private static Double3 Lerp(Double3 a,Double3 b,double t)=>a+(b-a)*t;

        /// <summary>
        /// 2 点の間の移動。太陽からの向きは球面で、距離は対数で補間します（直線だと、太陽の反対側の惑星へ移るときに太陽の近くを通る）。
        /// </summary>
        private static Double3 Travel(Double3 a,Double3 b,double t){
            double ra=a.Length,rb=b.Length;
            if(!(ra>0)||!(rb>0)){return Lerp(a,b,t);}
            Double3 da=a*(1/ra),db=b*(1/rb);
            double dot=Math.Max(-1,Math.Min(1,Double3.Dot(da,db)));
            double angle=Math.Acos(dot);
            Double3 direction;
            if(angle<1e-6){direction=da;}
            else{
                double sa=Math.Sin(angle);
                direction=da*(Math.Sin((1-t)*angle)/sa)+db*(Math.Sin(t*angle)/sa);
            }
            return direction*Math.Exp(Math.Log(ra)+(Math.Log(rb)-Math.Log(ra))*t);
        }
        private static double SmoothStep(double x){x=Math.Max(0,Math.Min(1,x));return x*x*(3-2*x);}
    }
}
