using System;
using System.Collections.Generic;

namespace Omni.CosmicScale{
    /// <summary>突入するカメラの1時点（単位はシュバルツシルト半径 Rs と Rs/c）。</summary>
    public readonly struct CosmicPlungeSample{
        /// <summary>固有時（Rs/c）、半径（Rs）、軌道面内の角度（ラジアン）。</summary>
        public readonly double Tau,Radius,Phi;
        /// <summary>雨粒の系（無限遠から静止して真っすぐ落ちる観測者）に対するカメラの速度の、外向きの半径方向と軌道の進む向きの成分（光速比）。</summary>
        public readonly double BetaRadial,BetaTangential;
        public CosmicPlungeSample(double tau,double radius,double phi,double betaRadial,double betaTangential){
            this.Tau=tau;this.Radius=radius;this.Phi=phi;this.BetaRadial=betaRadial;this.BetaTangential=betaTangential;
        }
        /// <summary>雨粒の観測者の落下の速さ v = √(Rs/r)（その場に静止した観測者から見た速さ。地平面の内側では 1 を超え、静止した観測者は存在しない）。</summary>
        public double RaindropSpeed=>Math.Sqrt(1/this.Radius);
    }

    /// <summary>
    /// いて座A* へ突入するカメラの測地線（純関数、回転しないシュバルツシルト時空）。NASA SVS 14576 の演出（近づき、短く周回し、地平面を越える）を、
    /// 無限遠で静止から落ちる軌道（比エネルギー E = 1）と、捕獲の境目（L = 2 Rs·c）より少し小さい角運動量 L で再現します。
    /// 運動の式（Rs = c = 1）: (dr/dτ)² = E² − (1 − 1/r)(1 + L²/r²)、dφ/dτ = L/r²。地平面の内側（r &lt; 1）でもそのまま成り立ちます。
    /// 雨粒の系に対する速度: 局所のエネルギー γ = E + v·u_r̂ と γ² = 1 + u_r̂² + (L/r)² から γ を求め（数値的に安定な形）、
    /// β_r = (γ − 1)/(v γ)、β_φ = (L/r)/γ（v = √(1/r)）。
    /// </summary>
    public sealed class CosmicPlungeTrajectory{
        /// <summary>角運動量（Rs·c）。2 に近いほど地平面の外を長く回ってから落ちます。</summary>
        public const double DefaultAngularMomentum=1.9;
        /// <summary>地平面の外の再生の速さの係数（<see cref="PlaybackRate"/>）。</summary>
        public const double PlaybackFactor=10;
        /// <summary>軌道の始まりと終わりの半径（Rs）。終わりは潮汐でカメラが壊れる目安（NASA SVS 14576 の約 0.01 Rs）。</summary>
        public const double DefaultStartRadius=150,EndRadius=0.01;
        /// <summary>積分の1歩の大きさ（半径の相対変化と角度の上限）。</summary>
        private const double StepFraction=0.01;
        private readonly List<CosmicPlungeSample> m_Samples=new List<CosmicPlungeSample>();

        public double AngularMomentum{get;}
        public IReadOnlyList<CosmicPlungeSample> Samples=>this.m_Samples;
        public double Duration=>this.m_Samples[this.m_Samples.Count-1].Tau;
        /// <summary>地平面（r = 1）を越える固有時。</summary>
        public double HorizonTau{get;}

        public static CosmicPlungeTrajectory Default=>s_Default??=new CosmicPlungeTrajectory(DefaultAngularMomentum,DefaultStartRadius);
        private static CosmicPlungeTrajectory s_Default;

        public CosmicPlungeTrajectory(double angularMomentum,double startRadius){
            this.AngularMomentum=angularMomentum;
            double l=angularMomentum,r=startRadius,phi=0,tau=0;
            this.m_Samples.Add(Sample(tau,r,phi,l));
            double horizon=double.NaN;
            while(r>EndRadius){
                // 刻みは、1歩で半径が 1% 以上、角度が 0.01 rad 以上変わらない大きさにします（特異点の近くでは dr/dτ ∝ r^−1.5 で急に速くなる）。
                (double dr1,double dp1)=Derivative(r,l);
                double h=StepFraction*Math.Min(r/Math.Max(-dr1,1e-12),1/Math.Max(dp1,1e-12));
                h=Math.Max(h,1e-12);
                (double dr2,double dp2)=Derivative(r+0.5*h*dr1,l);
                (double dr3,double dp3)=Derivative(r+0.5*h*dr2,l);
                (double dr4,double dp4)=Derivative(r+h*dr3,l);
                double next=r+h/6*(dr1+2*dr2+2*dr3+dr4);
                if(next<=EndRadius){h*=(r-EndRadius)/(r-next);next=EndRadius;}
                if(double.IsNaN(horizon)&&r>1&&next<=1){horizon=tau+h*(r-1)/(r-next);}
                phi+=h/6*(dp1+2*dp2+2*dp3+dp4);tau+=h;r=next;
                this.m_Samples.Add(Sample(tau,r,phi,l));
            }
            this.HorizonTau=horizon;
        }

        private static (double dr,double dphi) Derivative(double r,double l){
            double value=1-(1-1/r)*(1+l*l/(r*r));
            return (-Math.Sqrt(Math.Max(value,0)),l/(r*r));
        }

        private static CosmicPlungeSample Sample(double tau,double r,double phi,double l){
            double a=r,lr=l/r,v=Math.Sqrt(1/r);
            double k=a+1+lr*lr;
            double gamma=k/(a+Math.Sqrt(a*a+(1-a)*k));
            double betaRadial=(gamma-1)/(v*gamma),betaTangential=lr/gamma;
            return new CosmicPlungeSample(tau,r,phi,betaRadial,betaTangential);
        }

        /// <summary>軌道が半径 <paramref name="radius"/>（Rs）を通る固有時（Rs/c、表の間は線形補間）。通らなければ終わりの固有時。</summary>
        public double TauAtRadius(double radius){
            for(int i=1;i<this.m_Samples.Count;i++){
                if(this.m_Samples[i].Radius<=radius){
                    CosmicPlungeSample a=this.m_Samples[i-1],b=this.m_Samples[i];
                    return a.Tau+(b.Tau-a.Tau)*(a.Radius-radius)/Math.Max(a.Radius-b.Radius,1e-12);
                }
            }
            return this.Duration;
        }

        /// <summary>固有時 τ の状態（表の間は線形補間）。</summary>
        public CosmicPlungeSample At(double tau){
            if(tau<=0){return this.m_Samples[0];}
            if(tau>=this.Duration){return this.m_Samples[this.m_Samples.Count-1];}
            int lo=0,hi=this.m_Samples.Count-1;
            while(hi-lo>1){int mid=(lo+hi)/2;if(this.m_Samples[mid].Tau<=tau){lo=mid;}else{hi=mid;}}
            CosmicPlungeSample a=this.m_Samples[lo],b=this.m_Samples[hi];
            double f=(tau-a.Tau)/Math.Max(b.Tau-a.Tau,1e-12);
            return new CosmicPlungeSample(tau,a.Radius+(b.Radius-a.Radius)*f,a.Phi+(b.Phi-a.Phi)*f,a.BetaRadial+(b.BetaRadial-a.BetaRadial)*f,a.BetaTangential+(b.BetaTangential-a.BetaTangential)*f);
        }

        /// <summary>
        /// 再生の速さ（固有時の秒 / 実時間の秒）。地平面の内側は実時間（等倍、地平面から壊れるまで約 14 秒、NASA SVS 14576 の 12.8 秒に近い）、
        /// 外側は K r^1.5（K = <see cref="PlaybackFactor"/>）で、近づく区間の再生時間は半径の対数に比例します。1〜1.8 Rs で滑らかにつなぎます。
        /// L = 1.9 では、近づく区間 約 18 秒、周回 約 9 秒、地平面の手前 約 13 秒、内側 約 14 秒（いて座A* の Rs/c = 42 秒）。
        /// </summary>
        public static double PlaybackRate(double radius){
            if(radius<=1){return 1;}
            double t=Math.Clamp((radius-1)/0.8,0,1);t=t*t*(3-2*t);
            return 1+(PlaybackFactor*Math.Pow(radius,1.5)-1)*t;
        }
    }
    /// <summary>
    /// 突入のカメラから見たブラックホールの影の縁（光線追跡の検算用、純関数）。単位は Rs = 1、c = 1。
    /// 影の縁は、光子球の衝突係数 b = (√27 / 2) Rs の光です。
    /// </summary>
    public static class CosmicPlungeOptics{
        public static readonly double CriticalImpact=Math.Sqrt(27)/2;

        /// <summary>静止した観測者の影の角半径: sinα = (√27 / 2)(1 / r)√(1 − 1 / r)（r ≥ 1.5）。</summary>
        public static double StaticShadowAngle(double radius)=>Math.Asin(Math.Min(1,CriticalImpact/radius*Math.Sqrt(1-1/radius)));

        /// <summary>
        /// 雨粒の観測者（無限遠から静止して落ちる）の影の角半径 ψ: r sinψ = b (1 − v cosψ)、v = √(1 / r)（CosmicPlungeShading.hlsl の衝突係数の式）。
        /// 外向きに進む光（影の方向から来る光）の縁を二分法で解きます（r ≥ 2.6）。
        /// </summary>
        public static double RaindropShadowAngle(double radius){
            double v=Math.Sqrt(1/radius),lo=0,hi=Math.PI/2;
            for(int i=0;i<80;i++){
                double mid=0.5*(lo+hi);
                if(radius*Math.Sin(mid)-CriticalImpact*(1-v*Math.Cos(mid))<0){lo=mid;}else{hi=mid;}
            }
            return 0.5*(lo+hi);
        }

        /// <summary>
        /// 影の画面上の面積（画素²）。雨粒の系の影の縁の光の向きを、カメラの速度 β（雨粒の系に対する）で光行差の逆変換をしてカメラの系へ移し、
        /// 画面（縦の画角の tan(半分) = <paramref name="tanHalf"/>、幅 × 高さ）へ投影した多角形を、画面の矩形で切り取った面積です。
        /// 縁の一部がカメラの後ろへ回ると投影できないので NaN を返します。
        /// </summary>
        public static double ShadowAreaPixels(CosmicVector position,CosmicVector beta,CosmicVector right,CosmicVector up,CosmicVector forward,double tanHalf,int width,int height,int samples=720){
            double r=position.Length;
            CosmicVector rhat=position/r;
            double psi=RaindropShadowAngle(r);
            CosmicVector e1=CosmicVector.Cross(rhat,Math.Abs(rhat.Y)<0.9?new CosmicVector(0,1,0):new CosmicVector(1,0,0)).Normalized;
            CosmicVector e2=CosmicVector.Cross(rhat,e1);
            double b2=CosmicVector.Dot(beta,beta);
            double gamma=1/Math.Sqrt(1-b2);
            CosmicVector bhat=b2>0?beta/Math.Sqrt(b2):CosmicVector.Zero;
            double aspect=(double)width/height;
            var polygon=new List<(double x,double y)>(samples);
            for(int i=0;i<samples;i++){
                double theta=2*Math.PI*i/samples;
                // 雨粒の系の光の進む向き（外向きの半径方向から ψ）。
                CosmicVector n=rhat*Math.Cos(psi)+(e1*Math.Cos(theta)+e2*Math.Sin(theta))*Math.Sin(psi);
                // カメラの系へ（シェーダーの変換の逆 = −β のローレンツ変換）。
                CosmicVector observed=b2>0?(n-beta*gamma+bhat*((gamma-1)*CosmicVector.Dot(n,bhat)))/(gamma*(1-CosmicVector.Dot(beta,n))):n;
                CosmicVector view=-observed.Normalized;
                double depth=CosmicVector.Dot(view,forward);
                if(depth<=1e-6){return double.NaN;}
                polygon.Add((CosmicVector.Dot(view,right)/depth/(tanHalf*aspect)*width*0.5,CosmicVector.Dot(view,up)/depth/tanHalf*height*0.5));
            }
            // 画面の矩形（中心が原点）で切り取ります（Sutherland–Hodgman）。
            double hx=width*0.5,hy=height*0.5;
            polygon=Clip(polygon,p=>p.x+hx,(a,b)=>(-hx,a.y+(b.y-a.y)*(-hx-a.x)/(b.x-a.x)));
            polygon=Clip(polygon,p=>hx-p.x,(a,b)=>(hx,a.y+(b.y-a.y)*(hx-a.x)/(b.x-a.x)));
            polygon=Clip(polygon,p=>p.y+hy,(a,b)=>(a.x+(b.x-a.x)*(-hy-a.y)/(b.y-a.y),-hy));
            polygon=Clip(polygon,p=>hy-p.y,(a,b)=>(a.x+(b.x-a.x)*(hy-a.y)/(b.y-a.y),hy));
            double area=0;
            for(int i=0;i<polygon.Count;i++){
                var p0=polygon[i];var p1=polygon[(i+1)%polygon.Count];
                area+=p0.x*p1.y-p1.x*p0.y;
            }
            return Math.Abs(area)*0.5;
        }

        /// <summary>多角形を、内側の判定（≥ 0 が内側）の半平面で切り取ります。</summary>
        private static List<(double x,double y)> Clip(List<(double x,double y)> polygon,Func<(double x,double y),double> inside,Func<(double x,double y),(double x,double y),(double x,double y)> cross){
            var result=new List<(double x,double y)>(polygon.Count+4);
            for(int i=0;i<polygon.Count;i++){
                var a=polygon[i];var b=polygon[(i+1)%polygon.Count];
                bool ia=inside(a)>=0,ib=inside(b)>=0;
                if(ia){result.Add(a);}
                if(ia!=ib){result.Add(cross(a,b));}
            }
            return result;
        }
    }
}
