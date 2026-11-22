using System;

namespace Omni.Earth{
    /// <summary>
    /// 地球の大気モデルの double の参照実装(Shaders/Common/EarthAtmosphere.hlsl と同じ定数・式)。
    /// GPU の LUT を検証するテストの正解値に使います。単位は km。
    /// </summary>
    public static class EarthAtmosphereModel{
        public static readonly double[] RayleighScattering={5.802e-3,13.558e-3,33.1e-3};
        public const double MieScattering=2.0e-3,MieAbsorption=0.22e-3;
        public static readonly double[] OzoneAbsorption={0.650e-3,1.881e-3,0.085e-3};
        /// <summary>大気上端の地表からの高さ(km)。</summary>
        public const double AtmosphereHeightKm=100;
        /// <summary>透過率LUTの寸法と、生成時の積分段数(シェーダーと同じ)。</summary>
        public const int TransmittanceWidth=256,TransmittanceHeight=64,TransmittanceSteps=40;
        public const int SkyViewWidth=192,SkyViewHeight=108;

        public static void Density(double height,out double rayleigh,out double mie,out double ozone){
            rayleigh=Math.Exp(-Math.Max(height,0)/8.0);
            mie=Math.Exp(-Math.Max(height,0)/1.2);
            ozone=Math.Max(0,1-Math.Abs(height-25.0)/15.0);
        }
        /// <summary>高さ(km)での消散係数(1/km、RGB)。</summary>
        public static double[] Extinction(double height){
            Density(height,out double r,out double m,out double o);
            var result=new double[3];
            for(int c=0;c<3;c++){result[c]=RayleighScattering[c]*r+(MieScattering+MieAbsorption)*m+OzoneAbsorption[c]*o;}
            return result;
        }

        /// <summary>
        /// 地球中心からr(km)の点から、天頂角の余弦muの向きに大気上端までの透過率(RGB)。
        /// 地面に当たる向きは0を返します。stepsはLUT生成と同じ中点則の段数です。
        /// </summary>
        public static double[] Transmittance(double groundRadius,double r,double mu,int steps=TransmittanceSteps){
            double top=groundRadius+AtmosphereHeightKm;
            double sin=Math.Sqrt(Math.Max(1-mu*mu,0));
            // 地面との交差: r²(mu²-1)+Rg² ≥ 0 かつ mu<0
            if(mu<0&&r*r*(mu*mu-1)+groundRadius*groundRadius>1e-9*groundRadius*groundRadius){return new double[3];}
            double discriminant=r*r*(mu*mu-1)+top*top;
            double length=Math.Max(-r*mu+Math.Sqrt(Math.Max(discriminant,0)),0);
            double dt=length/steps;
            // 積分の途中で配列を作らない(以前は 1 歩ごとに Extinction が配列を返し、1 回の透過率で 40 個の配列を確保していた。毎フレームの GC のスパイクの元。
            // 2026-11-22、Earth2 の飛行の確保の測定で、1 フレーム 40 回の最大の出どころだった)。結果は同じ。
            double depth0=0,depth1=0,depth2=0;
            for(int i=0;i<steps;i++){
                double t=dt*(i+0.5);
                double x=sin*t,y=r+mu*t;
                double height=Math.Sqrt(x*x+y*y)-groundRadius;
                Density(height,out double rayleigh,out double mie,out double ozone);
                double mieExtinction=(MieScattering+MieAbsorption)*mie;
                depth0+=(RayleighScattering[0]*rayleigh+mieExtinction+OzoneAbsorption[0]*ozone)*dt;
                depth1+=(RayleighScattering[1]*rayleigh+mieExtinction+OzoneAbsorption[1]*ozone)*dt;
                depth2+=(RayleighScattering[2]*rayleigh+mieExtinction+OzoneAbsorption[2]*ozone)*dt;
            }
            return new[]{Math.Exp(-depth0),Math.Exp(-depth1),Math.Exp(-depth2)};
        }

        /// <summary>透過率LUTの画素中心(ix,iy)が表す半径rと余弦mu(Bruneton 2017の写像の逆変換)。</summary>
        public static void TransmittanceTexel(double groundRadius,int ix,int iy,out double r,out double mu){
            double top=groundRadius+AtmosphereHeightKm;
            double xMu=(double)ix/(TransmittanceWidth-1),xR=(double)iy/(TransmittanceHeight-1);
            double h=Math.Sqrt(top*top-groundRadius*groundRadius);
            double rho=h*xR;
            r=Math.Sqrt(rho*rho+groundRadius*groundRadius);
            double dMin=top-r,dMax=rho+h;
            double d=dMin+xMu*(dMax-dMin);
            mu=1;
            if(d>0){mu=Math.Clamp((h*h-rho*rho-d*d)/(2*r*d),-1,1);}
        }

        /// <summary>地球中心から見た位置p(km)から方向sun(単位ベクトル)への透過率。地面に隠れると0、大気の外は大気上端から評価します。</summary>
        public static double[] SunTransmittance(double groundRadius,double px,double py,double pz,double sx,double sy,double sz){
            double r=Math.Sqrt(px*px+py*py+pz*pz);
            if(r<=0){return new double[]{1,1,1};}
            double mu=(px*sx+py*sy+pz*sz)/r;
            double top=groundRadius+AtmosphereHeightKm;
            if(r>top){
                // 大気の外: 太陽への直線が大気を通らなければ1、通るなら入射点(大気上端)から評価します。
                double b=r*mu,c=r*r-top*top,disc=b*b-c;
                if(disc<0||-b-Math.Sqrt(disc)<0){return new double[]{1,1,1};}
                double t=-b-Math.Sqrt(disc);
                double qx=px+sx*t,qy=py+sy*t,qz=pz+sz*t;
                r=top;mu=(qx*sx+qy*sy+qz*sz)/r;
            }
            return Transmittance(groundRadius,r,mu);
        }

        /// <summary>RGBの輝度(Rec.709)。</summary>
        public static double Luminance(double[] rgb)=>0.2126*rgb[0]+0.7152*rgb[1]+0.0722*rgb[2];
    }
}
