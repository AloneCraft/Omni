using System;

namespace Omni.Asteria{
    /// <summary>
    /// 空のブラックホールの像のうち、実行時に C# が使う部分（Shaders/Common/AsteriaBlackHole.hlsl の AsteriaBhDiscImage の周辺）: 観測者の仰角の有効な大きさと、
    /// 画素値の倍率に使う像の全放射の積分 J(el) の表。像そのものの CPU 版（式の基準モデル）は試験側（Tests の AsteriaBlackHoleReference）にあり、製品には置かない。
    /// </summary>
    public static class AsteriaBlackHoleImage{
        /// <summary>
        /// 円盤の見かけの最小の厚み: 観測者の仰角の大きさは 1° 以上に収める（|el| &lt; 1° は 1° の像。H/r ≈ 0.017 の厚みに相当）。
        /// 幾何学的に薄い円盤を真横から見ると一次像の厚みが 0 になり（縁から見る瞬間に円盤が消える）、設計書 §6 の「真横の細い線」にならないため。
        /// </summary>
        public static readonly double MinimumElevation=1.0*Math.PI/180.0;

        /// <summary>
        /// 像の全放射の形状の立体角積分 J(el) [sr]（模様なし・フレアなし、コロナあり）を、仰角 0°〜10° の 1° 刻みで。
        /// Python の基準実装（仕様/Asteria/blackhole/flux_table.py と同じ積分。ψ 4000 × α 720 の極座標の積分）の、観測者の距離 r_o = 78.322 Rs（<see cref="AsteriaBlackHoleLens.ObserverDistance"/>）での出力。
        /// J は r_o の 2 乗にほぼ反比例する（r_o = 113.43 の値の約 2.0 倍）。仰角 0° の値は 1° の値と同じ（最小の厚み）。
        /// 形状の式（温度分布・不透明度・コロナ・表）か観測者の距離を変えたら作り直します（試験 PixelScaleReproducesTheIrradianceFromTheImage が食い違いを検出する）。
        /// </summary>
        public static readonly double[] FluxTable={
            4.443772e-03,4.443772e-03,5.006179e-03,5.562177e-03,6.111054e-03,6.650126e-03,7.173635e-03,7.666439e-03,8.137056e-03,8.662351e-03,9.233896e-03,
        };

        /// <summary>観測者の仰角（rad）→ 像に使う有効な仰角（大きさを <see cref="MinimumElevation"/> 以上にする。符号は保ち、0 は正）。</summary>
        public static double EffectiveElevation(double elevationRad){
            return (elevationRad<0?-1.0:1.0)*Math.Max(Math.Abs(elevationRad),MinimumElevation);
        }

        /// <summary>J(el) [sr]（<see cref="FluxTable"/> を 1° 刻みで線形補間。仰角の符号は無視し、1°〜10° に収める）。</summary>
        public static double FluxIntegral(double elevationDeg){
            double e=Math.Clamp(Math.Abs(elevationDeg),1.0,FluxTable.Length-1.0);
            int i=Math.Min((int)Math.Floor(e),FluxTable.Length-2);
            double f=e-i;
            return FluxTable[i]*(1-f)+FluxTable[i+1]*f;
        }
    }
}
