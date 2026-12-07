using System.Globalization;
using System.Text;
using Unity.Mathematics;

namespace VirtualGeometry.Omni{
    /// <summary>
    /// 月の接触シーンの HUD の数値（倍精度）。入力は Logical から読み戻した月の中心・視点・ボールの位置なので、置いた位置そのものの隙間/埋まりを表す。
    /// 符号: 隙間は正が離れている、負が埋まっている。単位は HUD で mm。
    /// </summary>
    public readonly struct MoonContactReport{
        public readonly MoonContactPair Pair;
        /// <summary>接触する 2 つの月の中心間距離（m）。</summary>
        public readonly double CenterDistance;
        /// <summary>理想の接触の中心間距離 2R（m）。</summary>
        public readonly double NominalDistance;
        /// <summary>理想の球どうしの隙間（m）= 中心間距離 − 2R。</summary>
        public readonly double GapMeters;
        /// <summary>普通月を接触軸に沿って離した距離（m）。VG どうしの組では 0。</summary>
        public readonly double OrdinarySeparationMeters;
        /// <summary>普通月のメッシュの三角形と相手の球の最小の隙間（m。負は埋まり）。VG どうしの組では NaN。</summary>
        public readonly double MeshGapMeters;
        /// <summary>視点から接触点までの距離（m）。</summary>
        public readonly double ViewpointToContact;
        /// <summary>ボールの中心から、接触する 2 つの月の表面までの符号付き距離（m。正は外側）。</summary>
        public readonly double BallToFirstSurface,BallToSecondSurface;
        /// <summary>ボールの中心から接触点までの距離（m）。</summary>
        public readonly double BallToContact;

        public MoonContactReport(MoonContactPair pair,double3 ordinaryCenter,double3 vgACenter,double3 vgBCenter,double ordinarySeparation,double meshGap,double3 viewpoint,double3 ball){
            this.Pair=pair;
            double3 first=pair==MoonContactPair.OrdinaryAndVgA?ordinaryCenter:vgACenter;
            double3 second=pair==MoonContactPair.OrdinaryAndVgA?vgACenter:vgBCenter;
            double3 contact=MoonContactLayout.ContactPoint(pair);
            this.CenterDistance=math.length(first-second);
            this.NominalDistance=2*MoonContactLayout.MoonRadius;
            this.GapMeters=MoonContactLayout.SurfaceGap(first,MoonContactLayout.MoonRadius,second,MoonContactLayout.MoonRadius);
            this.OrdinarySeparationMeters=pair==MoonContactPair.OrdinaryAndVgA?ordinarySeparation:0;
            this.MeshGapMeters=pair==MoonContactPair.OrdinaryAndVgA?meshGap:double.NaN;
            this.ViewpointToContact=math.length(viewpoint-contact);
            this.BallToFirstSurface=MoonContactLayout.SignedDistanceToSphere(ball,first,MoonContactLayout.MoonRadius);
            this.BallToSecondSurface=MoonContactLayout.SignedDistanceToSphere(ball,second,MoonContactLayout.MoonRadius);
            this.BallToContact=math.length(ball-contact);
        }

        private static string Mm(double meters)=>(meters*1000.0).ToString("+0.000000;-0.000000;0.000000",CultureInfo.InvariantCulture);

        /// <summary>HUD の本文（UI Toolkit の rich text）。</summary>
        public string Format(){
            var text=new StringBuilder();
            string firstName=this.Pair==MoonContactPair.OrdinaryAndVgA?"普通月":"VG 月 A";
            string secondName=this.Pair==MoonContactPair.OrdinaryAndVgA?"VG 月 A":"VG 月 B";
            text.Append("<b>").Append(MoonContactLayout.PairNames[(int)this.Pair]).Append("</b>\n");
            text.Append("中心間距離  ").Append(this.CenterDistance.ToString("F6",CultureInfo.InvariantCulture)).Append(" m   (2R = ").Append(this.NominalDistance.ToString("F6",CultureInfo.InvariantCulture)).Append(" m)\n");
            text.Append("球どうしの隙間(倍精度)  <b>").Append(Mm(this.GapMeters)).Append(" mm</b>   (+ 離れている / − 埋まっている)\n");
            if(this.Pair==MoonContactPair.OrdinaryAndVgA){
                text.Append("普通月メッシュの最小の隙間  <b>").Append(Mm(this.MeshGapMeters)).Append(" mm</b>   埋まりを避けて離した距離  <b>")
                    .Append(Mm(this.OrdinarySeparationMeters)).Append(" mm</b>\n");
            }
            text.Append("視点→接触点  ").Append(this.ViewpointToContact.ToString("F4",CultureInfo.InvariantCulture)).Append(" m   ボール→接触点  ")
                .Append(this.BallToContact.ToString("F4",CultureInfo.InvariantCulture)).Append(" m\n");
            text.Append("ボール中心→").Append(firstName).Append("表面  ").Append(Mm(this.BallToFirstSurface)).Append(" mm\n");
            text.Append("ボール中心→").Append(secondName).Append("表面  ").Append(Mm(this.BallToSecondSurface)).Append(" mm");
            return text.ToString();
        }
    }
}
