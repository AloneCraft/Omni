using System;
using UnityEngine;

namespace Omni.Celestial{
    /// <summary>
    /// シュヴァルツシルト時空の光線が、半径 r の点から無限遠まで進む間に中心のまわりを回る角度 Δφ の表（単位は Rs = 1）。
    /// ブラックホールのそばの点（例: 降着円盤の粒子）の見かけの位置を求めるのに使います: 点と観測者が中心から見て角 ψ だけ
    /// 離れているとき、Δφ = ψ となる光線が一次像、Δφ = 2π − ψ が中心の裏を回る二次像です。
    /// GPU では、表を半径の行ごとに二分探索して Δφ − asin(b/D) = 目標の角（D は観測者の距離）となる b を求め、
    /// 観測者から見た光の向き（中心から asin(b/D) だけ傾いた向き）を作ります。
    /// 光線の軌道の式 (du/dφ)² = 1/b² − u² + u³（u = 1/r）を数値積分します。
    /// 横軸 s ∈ [0, 1) は光線を1本の単調な列に並べたもの: 前半は外向きに出る光線（衝突パラメーター b を 0 から、半径 r で
    /// 接線方向になる b_t = r/√(1 − 1/r) まで）、後半は一度内向きに進み、近点を回ってから出る光線（b を b_t から光子球の
    /// b_c = 3√3/2 まで）。Δφ は s とともに単調に増え、s → 1 で発散します（光子球をまわる光）。
    /// 縦軸は r ∈ [RMin, RMax]。テクスチャ（RGHalf）: R = Δφ、G = b。
    /// </summary>
    public static class SchwarzschildLensTable{
        public const int Columns=256,Rows=64;
        public const float RMin=1.6f,RMax=14f;
        /// <summary>光子球の衝突パラメーター（Rs 単位）。</summary>
        public const double CriticalImpact=2.598076211353316;
        /// <summary>テクスチャに書く Δφ の上限（rad）。光子球のそばで発散する値を半精度に収めます。</summary>
        public const double MaximumSweep=60.0;
        private static Texture2D s_Texture;

        /// <summary>表のテクスチャ（無ければ作る）。</summary>
        public static Texture2D Texture{get{if(s_Texture==null){s_Texture=Create();}return s_Texture;}}

        public static Texture2D Create(){
            // 半精度（WebGPU では 32 bit 浮動小数のテクスチャの補間が任意機能のため）。Δφ は 0.01 rad、b は 0.01 Rs 程度の精度。
            var texture=new Texture2D(Columns,Rows,TextureFormat.RGHalf,false,true){name="SchwarzschildLensTable",wrapMode=TextureWrapMode.Clamp,filterMode=FilterMode.Bilinear,hideFlags=HideFlags.DontSave};
            var data=new ushort[Columns*Rows*2];
            for(int j=0;j<Rows;j++){
                double r=RMin+(RMax-RMin)*j/(Rows-1);
                for(int i=0;i<Columns;i++){
                    double s=(i+0.5)/Columns;
                    Sample(r,s,out double sweep,out double impact);
                    data[(j*Columns+i)*2]=Mathf.FloatToHalf((float)Math.Min(sweep,MaximumSweep));data[(j*Columns+i)*2+1]=Mathf.FloatToHalf((float)impact);
                }
            }
            texture.SetPixelData(data,0);
            texture.Apply(false,true);
            return texture;
        }

        /// <summary>接線方向になる衝突パラメーター b_t（半径 r で光線が動径に垂直）。</summary>
        public static double TangentImpact(double r)=>r/Math.Sqrt(1.0-1.0/r);

        /// <summary>表の1点: s から衝突パラメーター b と、半径 r から無限遠までに回る角度 Δφ。</summary>
        public static void Sample(double r,double s,out double sweep,out double impact){
            double bt=TangentImpact(r);
            if(r<=1.5||bt<=CriticalImpact){
                // 光子球より内側: 外向きの光線だけ（b ≤ b_t は b_c 以下）。
                impact=bt*Math.Min(s*2.0,1.0);sweep=Outward(r,impact);return;
            }
            if(s<0.5){impact=bt*(s*2.0);sweep=Outward(r,impact);return;}
            // 後半: b を b_t から b_c へ（s → 1 で b_c に近づく。光子球のまわりの巻き数が増える）。
            double k=(s-0.5)*2.0;
            impact=CriticalImpact+(bt-CriticalImpact)*Math.Pow(1.0-k,3.0);
            sweep=Outward(r,impact)+2.0*Periapsis(r,impact);
        }

        /// <summary>半径 r から外向きに無限遠まで: ∫_0^{1/r} du / √(1/b² − u² + u³)。</summary>
        public static double Outward(double r,double b){
            if(b<=0){return 0;}
            return Integrate(0.0,1.0/r,b);
        }

        /// <summary>半径 r から内向きに近点まで: ∫_{1/r}^{u_p} du / √(…)（u_p は 1/b² − u² + u³ = 0 の最小の正根）。</summary>
        public static double Periapsis(double r,double b){
            double up=TurningPoint(b);
            if(double.IsNaN(up)||up<=1.0/r){return 0;}
            return Integrate(1.0/r,up,b);
        }

        /// <summary>近点の u（光子球の外を通る b &gt; b_c の光線だけ）。</summary>
        public static double TurningPoint(double b){
            if(b<=CriticalImpact){return double.NaN;}
            double lo=0,hi=2.0/3.0;
            double inv=1.0/(b*b);
            for(int i=0;i<80;i++){double mid=(lo+hi)*0.5;double f=inv-mid*mid+mid*mid*mid;if(f>0){lo=mid;}else{hi=mid;}}
            return lo;
        }

        /// <summary>
        /// ∫_{a}^{c} du / √(1/b² − u² + u³)。上端が根に近いと被積分関数が発散するので、u = c − (c − a)·(1 − w)² と置き換えて
        /// 平方根の特異点を消してから Simpson 則で積分します。
        /// </summary>
        private static double Integrate(double a,double c,double b){
            if(c<=a){return 0;}
            double inv=1.0/(b*b);
            const int n=256;
            double sum=0,h=1.0/n;
            for(int i=0;i<=n;i++){
                double w=i*h;
                double one=1.0-w;
                double u=c-(c-a)*one*one;
                double du=2.0*(c-a)*one;
                double f=inv-u*u+u*u*u;
                double value=f>1e-14?du/Math.Sqrt(f):0.0;
                if(i==n&&f<=1e-14){
                    // 根の上の端点: du → 0 と √f → 0 の比の極限を、一つ手前の点から外挿します。
                    double uPrev=c-(c-a)*(h)*(h);
                    double fPrev=inv-uPrev*uPrev+uPrev*uPrev*uPrev;
                    value=fPrev>0?2.0*(c-a)*h/Math.Sqrt(fPrev):0.0;
                }
                double weight=(i==0||i==n)?1:((i%2==1)?4:2);
                sum+=weight*value;
            }
            return sum*h/3.0;
        }
    }
}
