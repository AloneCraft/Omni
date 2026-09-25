using System;
using System.Security.Cryptography;
using Layout=Omni.EarthToMoon2.EarthToMoon2IslandLayout;

namespace Omni.EarthToMoon2.Editor{
    /// <summary>島の生成結果。高さは海抜メートル(海底は負)、マスクは画素ごとに砂・岩・植生・サンゴの重み(0〜255、残りは土)です。</summary>
    public sealed class EarthToMoon2IslandData{
        public int Resolution;
        public float[] Heights;
        public byte[] Masks;
        /// <summary>高さとマスクのsha256。同じseedと生成規則なら同じ値になります。</summary>
        public string Hash;
    }

    /// <summary>
    /// 地上アンカーの架空の火山島を、seedから決定論的に生成します。UnityEngineに依存しない純粋計算です。
    /// 構成: 東寄りの盾状火山(山頂約800m、カルデラ)と放射状の尾根、西側の海岸平野、
    /// 風上(東)の海崖と風下(西)の湾と砂浜、裾礁の輪と礁湖(水深3〜8m)、外洋斜面(-4500mへ漸近)、施設パッド(海抜12m、半径920m)。
    /// 山体は粗い格子(10m)で粒子による水食をかけてから、5m格子へ補間して細部と海岸・礁を解析的に加えます。
    /// </summary>
    public static class EarthToMoon2IslandGenerator{
        /// <summary>島の重心(山体と海岸線の基準)。値はEarthToMoon2IslandLayoutが正本です。</summary>
        public const double CenterEast=EarthToMoon2IslandLayout.CenterEastMeters,CenterNorth=EarthToMoon2IslandLayout.CenterNorthMeters;
        /// <summary>山頂の位置。パッドの造成が山腹を削らないよう、パッドから2.6km東に置きます。</summary>
        public const double SummitEast=2650,SummitNorth=250,SummitHeight=860;
        public const double CoastRadiusEast=3000,CoastRadiusNorth=2800;
        private const int ErosionResolution=(Layout.Resolution+1)/2;

        public static EarthToMoon2IslandData Generate(){
            return Generate(Layout.Seed,300000);
        }

        /// <param name="seed">乱数の種。</param>
        /// <param name="particles">水食の粒子数。</param>
        public static EarthToMoon2IslandData Generate(int seed,int particles){
            uint s=(uint)seed;
            int n=ErosionResolution;
            double cell=Layout.CellMeters*2;
            var macro=new double[n*n];
            for(int j=0;j<n;j++){
                for(int i=0;i<n;i++){
                    macro[j*n+i]=MacroHeight(Layout.East(i*2),Layout.North(j*2),s);
                }
            }
            var flow=new double[n*n];
            var original=(double[])macro.Clone();
            Erode(macro,flow,n,cell,particles,s);
            SmoothErosion(original,macro,n);
            int r=Layout.Resolution;
            var heights=new float[r*r];
            var masks=new byte[r*r*4];
            var land=new double[r*r];
            for(int j=0;j<r;j++){
                for(int i=0;i<r;i++){
                    double e=Layout.East(i),no=Layout.North(j);
                    double m=SampleMacro(macro,n,i*0.5,j*0.5);
                    double f=SampleMacro(flow,n,i*0.5,j*0.5);
                    land[j*r+i]=f;
                    heights[j*r+i]=(float)FinalHeight(e,no,m,s);
                }
            }
            for(int j=0;j<r;j++){
                for(int i=0;i<r;i++){
                    WriteMask(heights,land,masks,r,i,j,s);
                }
            }
            return new EarthToMoon2IslandData{Resolution=r,Heights=heights,Masks=masks,Hash=ComputeHash(heights,masks)};
        }

        public static string ComputeHash(float[] heights,byte[] masks){
            var bytes=new byte[heights.Length*4+masks.Length];
            Buffer.BlockCopy(heights,0,bytes,0,heights.Length*4);
            Buffer.BlockCopy(masks,0,bytes,heights.Length*4,masks.Length);
            using(var sha=SHA256.Create()){
                return BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-","").ToLowerInvariant();
            }
        }

        // ── 海岸線 ──

        /// <summary>島の重心から見た方位(東から反時計回り、ラジアン)の海岸線半径。湾は西北西に1つ置きます。</summary>
        public static double CoastRadius(double theta,uint seed){
            double c=Math.Cos(theta),sn=Math.Sin(theta);
            double ellipse=1/Math.Sqrt(c*c/(CoastRadiusEast*CoastRadiusEast)+sn*sn/(CoastRadiusNorth*CoastRadiusNorth));
            double wobble=0.07*Fbm(c*1.4+11.3,sn*1.4+5.1,4,seed+11)+0.025*Fbm(c*5+3.7,sn*5+8.2,3,seed+12);
            double bay=AngleDelta(theta,DegreeToRadian(152));
            wobble-=0.2*Math.Exp(-bay*bay/(0.24*0.24));
            return ellipse*(1+wobble);
        }
        /// <summary>海岸線からの符号付き距離の近似(メートル、沖が正)と方位を返します。</summary>
        public static double CoastDistance(double east,double north,uint seed,out double theta){
            double dx=east-CenterEast,dy=north-CenterNorth;
            theta=Math.Atan2(dy,dx);
            double radius=CoastRadius(theta,seed);
            return Math.Sqrt(dx*dx+dy*dy)-radius;
        }
        /// <summary>風上の海崖の重み。東向きの海岸で1、西で0です。</summary>
        public static double CliffWeight(double theta)=>SmoothStep(0.05,0.65,Math.Cos(theta));

        // ── 山体(粗い格子) ──

        private static double MacroHeight(double east,double north,uint seed){
            double coast=CoastDistance(east,north,seed,out double theta);
            double inland=-coast;
            // 海岸平野: 海岸から内陸へ緩やかに上がる。
            // 海岸線の細かな揺らぎを含めると、島の重心から放射状の筋が出るため、滑らかな海岸線からの距離を使います。
            double inlandSmooth=SmoothCoastRadius(theta,seed)-Math.Sqrt((east-CenterEast)*(east-CenterEast)+(north-CenterNorth)*(north-CenterNorth));
            double plain=3+14*SmoothStep(0,1400,inlandSmooth)+12*Math.Max(-0.4,Fbm(east/520,north/520,5,seed+21));
            foreach(var cone in Cones){plain=Math.Max(plain,Cone(east,north,cone[0],cone[1],cone[2],cone[3]));}
            // 盾状火山。南北に少し潰し、放射状の尾根をドメインワープしたノイズで刻みます。
            double wx=east+140*Fbm(east/900+3,north/900,3,seed+31),wy=north+140*Fbm(east/900,north/900+7,3,seed+32);
            double dx=wx-SummitEast,dy=(wy-SummitNorth)/0.9;
            double dv=Math.Sqrt(dx*dx+dy*dy);
            double phi=Math.Atan2(dy,dx);
            double shield=SummitHeight*Math.Pow(Math.Max(0,1-dv/2300),1.55);
            double ridge=Ridged(Math.Cos(phi)*3.2+dv/1400,Math.Sin(phi)*3.2-dv/1700,4,seed+33);
            shield*=1+0.3*(ridge-0.55)*SmoothStep(250,900,dv);
            // 北東と南への古い尾根(浸食された側火山列)。
            shield=Math.Max(shield,Spur(wx,wy,SummitEast,SummitNorth,DegreeToRadian(48),2300,SummitHeight*0.62));
            shield=Math.Max(shield,Spur(wx,wy,SummitEast,SummitNorth,DegreeToRadian(-95),2400,SummitHeight*0.55));
            // カルデラ: 縁を持ち上げ、内側を掘り下げます。
            double rim=Math.Sqrt((east-SummitEast)*(east-SummitEast)+(north-SummitNorth)*(north-SummitNorth));
            shield+=28*Math.Exp(-Sq((rim-390)/70));
            shield-=120*SmoothStep(390,230,rim);
            double h=SmoothMax(plain,shield,60);
            // 風上側は海岸近くまで高さを残し、海崖を作ります。
            h+=CliffWeight(theta)*45*SmoothStep(0,500,inland)*(0.7+0.3*Fbm(east/300,north/300,3,seed+41));
            // 海側は外へ向かって下げ、粗い格子の水食が海へ流れ出るようにします。
            if(inland<0){h=Math.Min(h,inland*0.05);}
            return h;
        }
        /// <summary>海岸平野の小さなスコリア丘(東、北、半径、高さ)。パッドの造成域(1350m)の外に置きます。</summary>
        public static readonly double[][] Cones={new double[]{700,-1750,300,105},new double[]{150,1700,260,80},new double[]{-1350,-1250,170,42}};
        private static double Cone(double east,double north,double ce,double cn,double radius,double height){
            double d=Math.Sqrt((east-ce)*(east-ce)+(north-cn)*(north-cn));
            double h=height*Math.Pow(Math.Max(0,1-d/radius),1.2);
            h-=height*0.35*SmoothStep(radius*0.28,radius*0.12,d);
            return h;
        }
        private static double SmoothCoastRadius(double theta,uint seed){
            double c=Math.Cos(theta),sn=Math.Sin(theta);
            double ellipse=1/Math.Sqrt(c*c/(CoastRadiusEast*CoastRadiusEast)+sn*sn/(CoastRadiusNorth*CoastRadiusNorth));
            double bay=AngleDelta(theta,DegreeToRadian(152));
            return ellipse*(1+0.07*Fbm(c*1.4+11.3,sn*1.4+5.1,4,seed+11)-0.2*Math.Exp(-bay*bay/(0.24*0.24)));
        }
        /// <summary>湾の砂浜の重み。湾の中央で1です。</summary>
        public static double BayWeight(double theta)=>Math.Exp(-Sq(AngleDelta(theta,DegreeToRadian(152))/0.3));
        private static double Spur(double x,double y,double ox,double oy,double angle,double length,double height){
            double ax=Math.Cos(angle),ay=Math.Sin(angle);
            double px=x-ox,py=y-oy;
            double along=px*ax+py*ay,across=px*ay-py*ax;
            if(along<0){return 0;}
            double t=along/length;
            if(t>=1){return 0;}
            double width=260+520*t;
            return height*Math.Pow(1-t,1.3)*Math.Exp(-Sq(across/width));
        }

        // ── 水食 ──

        /// <summary>
        /// 粒子による水食(慣性付きの滴下粒子)。陸上から粒子を落とし、流下に沿って削り・堆積させます。
        /// flowには各セルを通った水量を加算します(谷の植生や土の分布に使います)。
        /// </summary>
        private static void Erode(double[] h,double[] flow,int n,double cell,int particles,uint seed){
            // 高さはメートル、1歩は1セル(10m)。容量は1歩の落差(メートル)に比例させます。
            const double inertia=0.06,capacityFactor=0.08,minDrop=0.02,depositRate=0.3,erodeRate=0.25,evaporate=0.015,gravity=0.5,maxSpeed=6;
            const int lifetime=48,brush=2;
            var weights=new double[(brush*2+1)*(brush*2+1)];
            double total=0;
            for(int j=-brush;j<=brush;j++){
                for(int i=-brush;i<=brush;i++){
                    double w=Math.Max(0,brush+0.5-Math.Sqrt(i*i+j*j));
                    weights[(j+brush)*(brush*2+1)+i+brush]=w;total+=w;
                }
            }
            for(int k=0;k<weights.Length;k++){weights[k]/=total;}
            var rng=new XorShift(seed*2654435761u+7);
            for(int p=0;p<particles;p++){
                double x=rng.Next()*(n-3)+1,y=rng.Next()*(n-3)+1;
                if(h[(int)y*n+(int)x]<3){continue;}
                double dirX=0,dirY=0,speed=1,water=1,sediment=0;
                for(int step=0;step<lifetime;step++){
                    int cx=(int)x,cy=(int)y;
                    double ox=x-cx,oy=y-cy;
                    Gradient(h,n,x,y,out double gx,out double gy,out double height);
                    dirX=dirX*inertia-gx*(1-inertia);dirY=dirY*inertia-gy*(1-inertia);
                    double len=Math.Sqrt(dirX*dirX+dirY*dirY);
                    if(len<1e-9){break;}
                    dirX/=len;dirY/=len;
                    x+=dirX;y+=dirY;
                    if(x<3||y<3||x>=n-4||y>=n-4){break;}
                    flow[cy*n+cx]+=water;
                    Gradient(h,n,x,y,out _,out _,out double newHeight);
                    double delta=newHeight-height;
                    double capacity=Math.Max(-delta,minDrop)*speed*water*capacityFactor;
                    if(sediment>capacity||delta>0){
                        double amount;
                        if(delta>0){amount=Math.Min(delta,sediment);}else{amount=(sediment-capacity)*depositRate;}
                        sediment-=amount;
                        h[cy*n+cx]+=amount*(1-ox)*(1-oy);h[cy*n+cx+1]+=amount*ox*(1-oy);
                        h[(cy+1)*n+cx]+=amount*(1-ox)*oy;h[(cy+1)*n+cx+1]+=amount*ox*oy;
                    }else{
                        double amount=Math.Min((capacity-sediment)*erodeRate,-delta);
                        for(int j=-brush;j<=brush;j++){
                            for(int i=-brush;i<=brush;i++){
                                int k=(cy+j)*n+cx+i;
                                double take=Math.Min(amount*weights[(j+brush)*(brush*2+1)+i+brush],Math.Max(0,h[k]-0.5));
                                h[k]-=take;sediment+=take;
                            }
                        }
                    }
                    speed=Math.Min(maxSpeed,Math.Sqrt(Math.Max(0,speed*speed-delta*gravity)));
                    water*=1-evaporate;
                }
            }
        }
        /// <summary>
        /// 水食の差分をぼかし、堆積を4mまでに抑えます。
        /// 粒子が平野を直進して線状に堆積すると、山から放射状の筋になるためです(観測: 平野に最大25mの堆積の筋)。
        /// </summary>
        private static void SmoothErosion(double[] original,double[] eroded,int n){
            var delta=new double[n*n];
            for(int k=0;k<delta.Length;k++){delta[k]=Math.Min(4,eroded[k]-original[k]);}
            var temp=new double[n*n];
            for(int pass=0;pass<2;pass++){
                for(int j=0;j<n;j++){
                    for(int i=0;i<n;i++){
                        double sum=0;
                        for(int d=-1;d<=1;d++){sum+=delta[j*n+Math.Clamp(i+d,0,n-1)];}
                        temp[j*n+i]=sum/3;
                    }
                }
                for(int j=0;j<n;j++){
                    for(int i=0;i<n;i++){
                        double sum=0;
                        for(int d=-1;d<=1;d++){sum+=temp[Math.Clamp(j+d,0,n-1)*n+i];}
                        delta[j*n+i]=sum/3;
                    }
                }
            }
            for(int k=0;k<delta.Length;k++){eroded[k]=original[k]+delta[k];}
        }
        private static void Gradient(double[] h,int n,double x,double y,out double gx,out double gy,out double height){
            int cx=(int)x,cy=(int)y;
            double ox=x-cx,oy=y-cy;
            double a=h[cy*n+cx],b=h[cy*n+cx+1],c=h[(cy+1)*n+cx],d=h[(cy+1)*n+cx+1];
            gx=(b-a)*(1-oy)+(d-c)*oy;
            gy=(c-a)*(1-ox)+(d-b)*ox;
            height=a*(1-ox)*(1-oy)+b*ox*(1-oy)+c*(1-ox)*oy+d*ox*oy;
        }
        private static double SampleMacro(double[] field,int n,double gx,double gy){
            float Read(int k)=>(float)field[k];
            return Layout.SampleBicubic(Read,n,gx,gy);
        }

        // ── 5m格子の仕上げ ──

        private static double FinalHeight(double east,double north,double macro,uint seed){
            double coast=CoastDistance(east,north,seed,out double theta);
            double cliff=CliffWeight(theta);
            double h;
            if(coast<0){
                double inland=-coast;
                double rough=SmoothStep(20,180,macro);
                double land=macro+rough*(5*Fbm(east/140,north/140,4,seed+51)+1.2*Fbm(east/28,north/28,3,seed+52));
                // 砂浜: 汀線(-1m)から1:14で上がる斜面を、内陸で地形へつなぎます。
                // 湾の奥は遠浅(1:30)にして幅の広い砂浜にします。
                // 斜面は浜の上端(海抜3.5m)で止めます。止めないと内陸でも上がり続け、max()で地形を上書きします。
                double beach=Math.Min(3.5,-1+inland/Lerp(14,30,BayWeight(theta)));
                double beachLand=Lerp(beach,Math.Max(land,beach),SmoothStep(35,Lerp(220,420,BayWeight(theta)),inland));
                // 海崖: 汀線から25mで崖の上まで立ち上がります。
                double cliffLand=Lerp(-4,land,SmoothStep(0,25,inland));
                h=Lerp(beachLand,cliffLand,cliff);
            }else{
                h=SeaFloor(east,north,coast,theta,cliff,seed);
            }
            // パッド周辺は必ず陸にし、造成面へつなぎます。
            double rp=Math.Sqrt(east*east+north*north);
            if(rp<1350){h=Math.Max(h,Lerp(8,h,SmoothStep(1150,1350,rp)));}
            double pad=Layout.PadWeight(east,north);
            h=Lerp(h,EarthToMoon2RideModel.EarthPadElevation,pad);
            return Math.Clamp(h,Layout.MinimumHeightMeters,Layout.MaximumHeightMeters);
        }

        /// <summary>礁湖の幅(汀線から礁の内縁まで、メートル)。風下の西で広く、風上の東で狭くします。</summary>
        public static double LagoonWidth(double theta,uint seed){
            return Lerp(1350,260,CliffWeight(theta))*(1+0.14*Fbm(Math.Cos(theta)*2+1,Math.Sin(theta)*2+4,3,seed+61));
        }
        public const double ReefWidth=170;

        private static double SeaFloor(double east,double north,double coast,double theta,double cliff,uint seed){
            double width=LagoonWidth(theta,seed);
            double shore=Lerp(-1,-4,cliff);
            // 礁の切れ目(水道)。湾の正面に1本置きます。
            double pass=Math.Exp(-Sq(AngleDelta(theta,DegreeToRadian(160))/0.035));
            double lagoon;
            {
                double u=Math.Clamp(coast/width,0,1);
                double depth=0.9+6.6*Math.Pow(Math.Sin(Math.PI*Math.Min(1,u*1.15)),0.75);
                lagoon=-depth-0.6*Fbm(east/90,north/90,3,seed+71);
                // 離礁(パッチリーフ)。水深1.6mに置き、水の色が乗るようにします(浅すぎると白い斑点に見えます)。
                double patch=Fbm(east/160+9,north/160+2,4,seed+72);
                lagoon=Lerp(lagoon,-1.6,SmoothStep(0.36,0.48,patch)*SmoothStep(0.1,0.25,u));
                lagoon=Lerp(shore,lagoon,SmoothStep(0,70,coast));
            }
            double crest=-0.35+0.55*Fbm(east/45,north/45,3,seed+73);
            crest=Math.Min(crest,0.3);
            crest=Lerp(crest,-11,pass);
            double x=coast-width-ReefWidth;
            double outer=-0.5-55*(1-Math.Exp(-Math.Max(0,x)/70))-4440*(1-Math.Exp(-Math.Max(0,x)/5000));
            double h=Lerp(lagoon,crest,SmoothStep(width-40,width+20,coast));
            h=Lerp(h,outer,SmoothStep(width+ReefWidth-30,width+ReefWidth+25,coast));
            return h;
        }

        // ── マスク ──

        private static void WriteMask(float[] heights,double[] flowField,byte[] masks,int r,int i,int j,uint seed){
            double e=Layout.East(i),no=Layout.North(j);
            int k=j*r+i;
            double h=heights[k];
            double hx=heights[j*r+Math.Min(r-1,i+1)]-heights[j*r+Math.Max(0,i-1)];
            double hy=heights[Math.Min(r-1,j+1)*r+i]-heights[Math.Max(0,j-1)*r+i];
            double slope=Math.Atan(Math.Sqrt(hx*hx+hy*hy)/(2*Layout.CellMeters))*180/Math.PI;
            double coast=CoastDistance(e,no,seed,out double theta);
            double cliff=CliffWeight(theta);
            double sand=0,rock=0,veg=0,coral=0;
            if(coast>=0){
                double width=LagoonWidth(theta,seed);
                double patch=Fbm(e/160+9,no/160+2,4,seed+72);
                coral=Math.Max(SmoothStep(0.34,0.46,patch),SmoothStep(width-60,width,coast));
                coral*=1-SmoothStep(20,60,-h);
                sand=1-coral;
                rock=cliff*(1-SmoothStep(0,40,coast))*0.7;
                sand*=1-rock;
            }else{
                double inland=-coast;
                double flow=flowField[k];
                double beach=(1-cliff)*(1-SmoothStep(3,5,h))*(1-SmoothStep(8,16,slope));
                rock=SmoothStep(26,40,slope);
                rock=Math.Max(rock,cliff*(1-SmoothStep(0,30,inland)));
                double rim=Math.Sqrt((e-SummitEast)*(e-SummitEast)+(no-SummitNorth)*(no-SummitNorth));
                rock=Math.Max(rock,SmoothStep(430,300,rim)*0.8);
                rock=Math.Max(rock,LavaFlow(e,no,seed));
                sand=beach*(1-rock);
                double wetSide=0.88+0.12*SmoothStep(-0.2,0.6,Math.Cos(theta));
                veg=(1-sand)*(1-rock)*SmoothStep(3,6,h)*wetSide*(0.7+0.3*SmoothStep(-0.3,0.3,Fbm(e/220,no/220,4,seed+81)));
                veg=Math.Min(1,veg*(1+0.4*SmoothStep(20,200,flow)));
                // 風下の平野は乾いた草地と土が混じります。
                veg*=Lerp(0.86,1,SmoothStep(-0.6,0.2,Math.Cos(theta))+SmoothStep(80,300,h));
            }
            if(Math.Sqrt(e*e+no*no)<Layout.PadRadiusMeters+Layout.PadBlendMeters*0.5){sand=0;rock=0;veg=0;coral=0;}
            double total=sand+rock+veg+coral;
            if(total>1){sand/=total;rock/=total;veg/=total;coral/=total;}
            masks[k*4]=Byte(sand);masks[k*4+1]=Byte(rock);masks[k*4+2]=Byte(veg);masks[k*4+3]=Byte(coral);
        }
        /// <summary>山頂から南東と北東へ流れた新しい溶岩流(植生のない玄武岩の帯)。</summary>
        private static double LavaFlow(double e,double no,uint seed){
            double best=0;
            foreach(double degrees in new[]{-38.0,62.0}){
                double a=DegreeToRadian(degrees);
                double px=e-SummitEast,py=no-SummitNorth;
                double along=px*Math.Cos(a)+py*Math.Sin(a);
                double across=-px*Math.Sin(a)+py*Math.Cos(a);
                across+=180*Fbm(along/500,degrees,3,seed+91);
                if(along<350||along>2400){continue;}
                double width=45+90*SmoothStep(350,2200,along);
                best=Math.Max(best,SmoothStep(width,width*0.5,Math.Abs(across)));
            }
            return best;
        }
        private static byte Byte(double v)=>(byte)Math.Round(Math.Clamp(v,0,1)*255);

        // ── ノイズと補助関数 ──

        private static readonly double[] GradX={1,0.7071067811865476,0,-0.7071067811865476,-1,-0.7071067811865476,0,0.7071067811865476};
        private static readonly double[] GradY={0,0.7071067811865476,1,0.7071067811865476,0,-0.7071067811865476,-1,-0.7071067811865476};
        private static uint Hash(int x,int y,uint seed){
            uint h=(uint)x*0x8da6b343u^(uint)y*0xd8163841u^seed*0xcb1ab31fu;
            h^=h>>13;h*=0x5bd1e995u;h^=h>>15;
            return h;
        }
        /// <summary>8方向勾配のPerlinノイズ(-1〜1程度)。三角関数を使わず、実行環境によらず同じ値を返します。</summary>
        public static double Perlin(double x,double y,uint seed){
            int ix=(int)Math.Floor(x),iy=(int)Math.Floor(y);
            double fx=x-ix,fy=y-iy;
            double Dot(int cx,int cy,double dx,double dy){
                uint g=Hash(cx,cy,seed)&7;
                return GradX[g]*dx+GradY[g]*dy;
            }
            double u=Fade(fx),v=Fade(fy);
            double a=Dot(ix,iy,fx,fy),b=Dot(ix+1,iy,fx-1,fy),c=Dot(ix,iy+1,fx,fy-1),d=Dot(ix+1,iy+1,fx-1,fy-1);
            return Lerp(Lerp(a,b,u),Lerp(c,d,u),v)*1.4142135623730951;
        }
        public static double Fbm(double x,double y,int octaves,uint seed){
            double sum=0,amplitude=0.5,frequency=1,norm=0;
            for(int o=0;o<octaves;o++){
                sum+=amplitude*Perlin(x*frequency,y*frequency,seed+(uint)o*1013);
                norm+=amplitude;amplitude*=0.5;frequency*=2.03;
            }
            return sum/norm;
        }
        private static double Ridged(double x,double y,int octaves,uint seed){
            double sum=0,amplitude=0.5,frequency=1,norm=0;
            for(int o=0;o<octaves;o++){
                sum+=amplitude*(1-Math.Abs(Perlin(x*frequency,y*frequency,seed+(uint)o*733)));
                norm+=amplitude;amplitude*=0.5;frequency*=2.1;
            }
            return sum/norm;
        }
        private static double Fade(double t)=>t*t*t*(t*(t*6-15)+10);
        private static double Lerp(double a,double b,double t)=>a+(b-a)*t;
        private static double Sq(double v)=>v*v;
        public static double SmoothStep(double a,double b,double v){
            double t=Math.Clamp((v-a)/(b-a),0,1);
            return t*t*(3-2*t);
        }
        private static double SmoothMax(double a,double b,double k){
            double h=Math.Clamp(0.5+0.5*(b-a)/k,0,1);
            return Lerp(a,b,h)+k*h*(1-h);
        }
        private static double DegreeToRadian(double degrees)=>degrees*Math.PI/180;
        private static double AngleDelta(double a,double b){
            double d=a-b;
            while(d>Math.PI){d-=2*Math.PI;}
            while(d<-Math.PI){d+=2*Math.PI;}
            return d;
        }
        private struct XorShift{
            private uint state;
            public XorShift(uint seed){
                this.state=seed;
                if(seed==0){this.state=1;}
            }
            public double Next(){
                this.state^=this.state<<13;this.state^=this.state>>17;this.state^=this.state<<5;
                return this.state/4294967296.0;
            }
        }
    }
}
