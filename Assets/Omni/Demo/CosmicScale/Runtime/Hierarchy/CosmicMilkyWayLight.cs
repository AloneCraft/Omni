using System;
using System.Collections.Generic;

namespace Omni.CosmicScale{
    /// <summary>
    /// 天の川の分解できない淡い光（純関数）。架空の星の空をやめ、星は点群（カタログと推定の点）だけにしたので、天の川の帯はこの拡散光で描きます
    /// （2026-10-05 のユーザー判断）。光度の密度の形は天の川の点群（<see cref="CosmicHierarchyCatalogData.MilkyWayPoints"/>）と同じ式で、
    /// 座標は天の川の座標系（kpc、原点 = いて座A*、Y = 円盤の法線、X = 中心から太陽の向き、<see cref="CosmicHierarchyModel.CloudRotation"/>(1)）。
    /// シェーダーの式は Shaders/Common/CosmicHierarchySkyShading.hlsl（塵の塊のノイズはシェーダーだけ）。数値は概略値（推定）です。
    /// </summary>
    public static class CosmicMilkyWayLight{
        /// <summary>円盤: スケール長・厚さ（kpc）、端（kpc）、腕の本数とピッチ角（点群と同じ）。</summary>
        public const double ScaleLength=2.6,ScaleHeight=0.3,EdgeStart=15,EdgeEnd=20,ArmCount=4,PitchDegrees=12;
        /// <summary>バルジ: 棒の角度（度、X から）と標準偏差（kpc、長軸・面内の短軸・厚さ。点群と同じ）。</summary>
        public const double BarDegrees=27,BulgeLong=1.8,BulgeShort=0.4,BulgeHeight=0.6;
        /// <summary>太陽の位置の光度の密度（V、L⊙/pc³）と、バルジの総光度（L⊙）。</summary>
        public const double SolarDensity=0.05,BulgeLuminosity=1e10;
        /// <summary>塵: 太陽の近くの銀河面での減光（V 等級/kpc）、厚さとスケール長（kpc）。</summary>
        public const double SolarExtinction=1.0,DustHeight=0.1,DustLength=3.5;
        /// <summary>視線の積分: 最初と最後の距離（kpc）。歩幅の基本は幾何級数（<see cref="PathSteps"/> 歩で最初から最後へ、近くは細かく遠くは粗く）です。</summary>
        public const double PathStart=0.001,PathEnd=40;
        public const int PathSteps=32;
        /// <summary>歩数の上限（シェーダーのループの上限と同じ。シミュレーションの最大は 60）。</summary>
        public const int MaxSteps=80;
        /// <summary>
        /// 円盤の層の歩幅。厚さ 0.3 kpc の円盤と 0.1 kpc の塵の層を幾何級数の粗い歩幅（数 kpc）で標本化すると、各歩の殻と円盤の交線が
        /// 同心円の縞（モアレ）になった（2026-10-05 の撮影。細かい刻みに対して 0.0〜3.2 倍）。そこで視線の高さ |y|（kpc）が
        /// <see cref="LayerHalfHeight"/> 以下の間は、1 歩で動く高さを <see cref="DustStepHeight"/>（|y| ≤ <see cref="DustHalfHeight"/>）または
        /// <see cref="DiskStepHeight"/> にし、歩幅 = 高さの刻み ÷ |方向の y|（<see cref="MinStep"/>〜<see cref="LayerMaxStep"/>）にします。
        /// 層の外から近づくときは層の縁にちょうど着く歩幅（<see cref="LayerEdgeMinStep"/> 以上）にして、層を飛び越えません。
        /// </summary>
        public const double LayerHalfHeight=1.2,DustHalfHeight=0.35,DustStepHeight=0.08,DiskStepHeight=0.25,LayerMaxStep=1.0,MinStep=0.002,LayerEdgeMinStep=0.01;
        /// <summary>M_V = 0 の星の光度（L⊙、太陽の M_V = 4.83）。</summary>
        public static readonly double ZeroMagnitudeLuminosity=Math.Pow(10,0.4*4.83);
        /// <summary>
        /// 表示の倍率: 点群は 1 点の光（明るさ × 約 3 画素²）で描くので、拡散光も 1 画素の光の量に同じ倍率を掛けて、点群と同じ明るさの尺度にします。
        /// </summary>
        public const double DisplayFactor=3.5;
        /// <summary>拡散光の露出（基準の等級）。肉眼の 6.5 等で固定します（点群の露出は外へ出ると上がるが、面輝度は距離によらない）。</summary>
        public const double Reference=6.5;

        static double R0=>CosmicHierarchyCatalog.GalacticCenterDistance/CosmicHierarchyCatalog.Kiloparsec;

        /// <summary>
        /// 今の腕と棒の角度（ラジアン、θ が増える向きが正、<see cref="CosmicGalacticRotation"/>）。Director が時刻から毎フレーム書きます（既定は J2000 の 0）。
        /// シェーダーの _CosmicGalaxyRotation.y・z と同じ値です。
        /// </summary>
        public static double ArmAngle,BarAngle;

        /// <summary>
        /// 淡い光の腕の濃淡の強さ（点群の採用の確率の濃淡に対する割合）と、腕が現れる半径の範囲（kpc、棒の内側には腕がない）。
        /// 分解できない淡い光は主に古い星の光で、腕との明暗の差は小さい（若い星は点群が腕に沿って描く）。点群と同じ濃淡（最大 2.9 倍）のままだと、
        /// 上から見た対数螺旋の腕が等間隔の同心円の波（モアレ）に見えた（2026-10-05 のユーザー報告）。
        /// </summary>
        public const double ArmContrast=0.35,ArmFadeStart=1.5,ArmFadeEnd=4.0;

        /// <summary>腕の濃淡。点群の採用の確率と同じ形（0.35 + 0.65 a³、平均 0.553）を、<see cref="ArmContrast"/> の割合まで弱め、中心の近くでは消します。</summary>
        public static double Arm(double radius,double theta){
            double phase=ArmCount*(theta-Math.Log(Math.Max(radius,0.5)/R0)/Math.Tan(PitchDegrees*Math.PI/180));
            double a=0.5+0.5*Math.Cos(phase);
            double shape=(0.35+0.65*a*a*a)/0.553125;
            return 1+ArmContrast*Smooth(ArmFadeStart,ArmFadeEnd,radius)*(shape-1);
        }

        /// <summary>光度の密度（L⊙/pc³）。位置は天の川の座標系（kpc）。太陽の位置（R0, 0, 0）で <see cref="SolarDensity"/>。</summary>
        public static double Luminosity(double x,double y,double z){
            double radius=Math.Sqrt(x*x+z*z),theta=Math.Atan2(z,x);
            double edge=1-Smooth(EdgeStart,EdgeEnd,radius);
            double disk=SolarDensity*Math.Exp(-(radius-R0)/ScaleLength)*Math.Exp(-Math.Abs(y)/ScaleHeight)*edge*Arm(radius,theta-ArmAngle)/Arm(R0,0);
            double c=Math.Cos(BarDegrees*Math.PI/180+BarAngle),s=Math.Sin(BarDegrees*Math.PI/180+BarAngle);
            double u=x*c+z*s,v=-x*s+z*c;
            double peak=BulgeLuminosity/(Math.Pow(2*Math.PI,1.5)*BulgeLong*BulgeShort*BulgeHeight*1e9);
            double bulge=peak*Math.Exp(-(u*u/(2*BulgeLong*BulgeLong)+v*v/(2*BulgeShort*BulgeShort)+y*y/(2*BulgeHeight*BulgeHeight)));
            return disk+bulge;
        }

        /// <summary>減光（V 等級/kpc、塊のない平均）。</summary>
        public static double Extinction(double x,double y,double z){
            double radius=Math.Sqrt(x*x+z*z);
            return SolarExtinction*Math.Exp(-(radius-R0)/DustLength)*Math.Exp(-Math.Abs(y)/DustHeight)*(1-Smooth(EdgeStart,EdgeEnd,radius));
        }

        /// <summary>
        /// 面輝度（L⊙/pc²、∫ j e^−τ dl を 4π で割らない量）。<paramref name="origin"/> から <paramref name="direction"/>（単位ベクトル）へ、
        /// 歩幅は <see cref="NextEdge"/>（幾何級数を基本に、円盤の層では細かく）で、歩数は <paramref name="steps"/> に返します。
        /// </summary>
        public static double SurfaceBrightness(CosmicVector origin,CosmicVector direction,out int steps){
            double sum=0,optical=0,previous=0;
            steps=0;
            while(previous<PathEnd&&steps<MaxSteps){
                double next=NextEdge(previous,origin.Y,direction.Y),mid=0.5*(previous+next),dl=next-previous;
                CosmicVector p=origin+direction*mid;
                double extinction=Extinction(p.X,p.Y,p.Z)*dl;
                sum+=Luminosity(p.X,p.Y,p.Z)*Math.Exp(-0.921*(optical+0.5*extinction))*dl*1000;
                optical+=extinction;
                previous=next;steps++;
            }
            return sum;
        }

        public static double SurfaceBrightness(CosmicVector origin,CosmicVector direction)=>SurfaceBrightness(origin,direction,out _);

        /// <summary>
        /// 次の歩の終わりの距離（kpc）。<paramref name="previous"/> は今の距離、<paramref name="originY"/> と <paramref name="directionY"/> は
        /// 円盤の法線方向の位置と視線の成分。シェーダー（CosmicHierarchySkyShading.hlsl）と同じ規則です。
        /// </summary>
        public static double NextEdge(double previous,double originY,double directionY){
            double ratio=Math.Pow(PathEnd/PathStart,1.0/PathSteps);
            double step=previous>0?Math.Max(previous*(ratio-1),PathStart*ratio):PathStart*ratio;
            double y=originY+directionY*previous,ay=Math.Abs(y),ady=Math.Max(Math.Abs(directionY),1e-3);
            if(ay<=LayerHalfHeight){
                double rise=ay<=DustHalfHeight?DustStepHeight:DiskStepHeight;
                step=Math.Min(step,Math.Min(Math.Max(rise/ady,MinStep),LayerMaxStep));
            }else if(y*directionY<0){
                step=Math.Min(step,Math.Max((ay-LayerHalfHeight)/ady,LayerEdgeMinStep));
            }
            return previous+step;
        }

        /// <summary>1 画素の明るさ（点群と同じ尺度）。<paramref name="pixelSolidAngle"/> は 1 画素の立体角（sr）。</summary>
        public static double PixelIntensity(double surfaceBrightness,double pixelSolidAngle)=>
            surfaceBrightness*100/ZeroMagnitudeLuminosity*pixelSolidAngle*Math.Pow(10,0.4*Reference)*DisplayFactor;

        /// <summary>天の川の外へ出たときに拡散光を消す重み（天の川の体積が現れる区間 1.02〜1.3 × 半径の逆）。</summary>
        public static double InsideWeight(double distanceOverRadius)=>1-Smooth(1.02,1.3,distanceOverRadius);

        static double Smooth(double a,double b,double x){double t=Math.Clamp((x-a)/(b-a),0,1);return t*t*(3-2*t);}

        // ── 目の順応の近似（表示の規則） ──

        /// <summary>
        /// 目の順応の近似: カメラの位置から見た空の平均の面輝度（L⊙/pc²）が <see cref="AdaptationReference"/> を超えると、淡い光の表示を
        /// (平均 / 基準)^−<see cref="AdaptationExponent"/> 倍に抑えます（平均の見え方は 基準 × (平均 / 基準)^0.25 になり、明るい所ほど明るくは見える）。
        /// 基準は太陽の位置の平均（約 28）。いて座A* の近くでは平均が約 400 で、肉眼の露出のままでは空一面が明るい灰色になり、
        /// ブラックホールと星が埋もれた（2026-10-05 の撮影）。点群の星・星の地図・降着円盤には掛けません（物理の推定ではなく表示の選択）。
        /// </summary>
        public const double AdaptationReference=30,AdaptationExponent=0.75;

        /// <summary>空の平均の面輝度（L⊙/pc²）。立方体の 26 方向（面・辺・角）の平均です（全天の細かい平均との差は内側で 1 割以内）。</summary>
        public static double MeanSurfaceBrightness(CosmicVector origin){
            double sum=0;int count=0;
            for(int x=-1;x<=1;x++){
                for(int y=-1;y<=1;y++){
                    for(int z=-1;z<=1;z++){
                        if(x==0&&y==0&&z==0){continue;}
                        sum+=SurfaceBrightness(origin,new CosmicVector(x,y,z).Normalized);count++;
                    }
                }
            }
            return sum/count;
        }

        /// <summary>目の順応の倍率（<see cref="AdaptationReference"/> 以下では 1）。</summary>
        public static double AdaptationGain(double meanSurfaceBrightness)=>
            meanSurfaceBrightness<=AdaptationReference?1:Math.Pow(meanSurfaceBrightness/AdaptationReference,-AdaptationExponent);

        // ── データの星の地図（いて座A* から見た空、レンズの画面外と突入の背景） ──

        /// <summary>地図の 1 面のセルの数（一辺）。6 面を横に並べたテクスチャ（6N × N）。</summary>
        public const int MapCells=256;

        /// <summary>向き → 立方体の面（0..5: +X −X +Y −Y +Z −Z）と面の座標（0..1）。シェーダーの CosmicHierarchyCubeFace と同じ。</summary>
        public static int CubeFace(CosmicVector d,out double u,out double v){
            double ax=Math.Abs(d.X),ay=Math.Abs(d.Y),az=Math.Abs(d.Z);
            int face;double sc,tc,ma;
            if(ax>=ay&&ax>=az){face=d.X>=0?0:1;ma=ax;sc=d.X>=0?-d.Z:d.Z;tc=-d.Y;}
            else if(ay>=az){face=d.Y>=0?2:3;ma=ay;sc=d.X;tc=d.Y>=0?d.Z:-d.Z;}
            else{face=d.Z>=0?4:5;ma=az;sc=d.Z>=0?d.X:-d.X;tc=-d.Y;}
            u=0.5*(sc/ma+1);v=0.5*(tc/ma+1);
            return face;
        }

        /// <summary>面と面の座標 → 向き（<see cref="CubeFace"/> の逆）。</summary>
        public static CosmicVector CubeDirection(int face,double u,double v){
            double sc=2*u-1,tc=2*v-1;
            CosmicVector d=face switch{
                0=>new CosmicVector(1,-tc,-sc),1=>new CosmicVector(-1,-tc,sc),
                2=>new CosmicVector(sc,1,tc),3=>new CosmicVector(sc,-1,-tc),
                4=>new CosmicVector(sc,-tc,1),_=>new CosmicVector(-sc,-tc,-1),
            };
            return d.Normalized;
        }

        /// <summary>地図の 1 セル（面の中のずれ −0.5..0.5、明るさ = 点群と同じ尺度の光束、表面温度 K）。</summary>
        public readonly struct MapStar{
            public readonly float OffsetU,OffsetV,Flux,Temperature;
            public MapStar(float u,float v,float flux,float temperature){this.OffsetU=u;this.OffsetV=v;this.Flux=flux;this.Temperature=temperature;}
        }

        /// <summary>
        /// データの星の地図を作ります。<paramref name="stars"/> はワールドの軸での「見る位置から星への向き」と見かけの等級と表面温度。
        /// 1 セルに 1 個（明るい方を残す）。明るさは点群と同じ露出（<see cref="Reference"/>）の光束 10^(−0.4 (m − 基準))。
        /// </summary>
        public static MapStar[] BuildMap(IEnumerable<(CosmicVector direction,double apparent,float temperature)> stars,out int stored,out int dropped){
            var map=new MapStar[6*MapCells*MapCells];
            stored=0;dropped=0;
            foreach(var (direction,apparent,temperature) in stars){
                if(direction.Length<=0){continue;}
                int face=CubeFace(direction.Normalized,out double u,out double v);
                double fu=u*MapCells,fv=v*MapCells;
                int cu=Math.Min(MapCells-1,(int)Math.Floor(fu)),cv=Math.Min(MapCells-1,(int)Math.Floor(fv));
                float flux=(float)Math.Pow(10,-0.4*(apparent-Reference));
                int index=face*MapCells*MapCells+cv*MapCells+cu;
                if(map[index].Flux>0){dropped++;if(map[index].Flux>=flux){continue;}}else{stored++;}
                map[index]=new MapStar((float)(fu-cu-0.5),(float)(fv-cv-0.5),flux,temperature);
            }
            return map;
        }
    }
}
