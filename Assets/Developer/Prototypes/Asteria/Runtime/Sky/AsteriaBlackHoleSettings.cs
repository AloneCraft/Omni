using System;
using UnityEngine;

namespace Omni.Asteria{
    /// <summary>
    /// 空のブラックホール（AsteriaShading が持ち、Shaders/Common/AsteriaBlackHole.hlsl が描く）の設定。設計は DevelopmentDocs/Plans/AsteriaBlackHole.md（§13、§17）。
    /// 方向は空の時刻と季節（AsteriaCelestial）が決めます: 黄道の上、デモの日の主星の反対側から赤経で 2.5° の位置で慣性の空に固定され、空の回転 _AsteriaSkyRotation で星空と一緒に回る
    /// （名所の塔から見て、デモの日の 19:30 に方位 約 96°・高度 約 20°）。円盤の軸の像の向きは黄道の極の射影（帯は黄道に沿う）。
    /// 明るさは運転の状態（エディントン比 f）で動かし、見え方は観測者の円盤面からの仰角で変わります。
    /// 色は 3 通り。物理の色（<see cref="PhysicalColor"/>）は円盤を光学的に厚い熱放射とみなし、色温度を f と仰角から決まる局所の全放射の輝度温度にする（可視光は内側の近づく側だけで、円盤の大半は赤外で見えない）。
    /// 可視の帯（<see cref="VisibleBand"/>、既定。物理の色の上に重ねる表示）は、その全放射輝度と輝度温度を可視の赤〜橙の見かけへ写す偽色で、円盤全体（約 29°）が赤橙の広い帯として見える
    /// （f = 4.5e-7 の通常運転で、近づく側が明るい橙〜黄、遠ざかる側と外縁が暗い赤。減給餌で暗い赤、増給餌・フレアで明るい橙〜黄へ）。地面を照らす光（AsteriaBlackHoleLight）は物理のまま変えない。
    /// 演出の色は最高温度を <see cref="PeakTemperature"/>（8,000 K）に固定し、f は明るさの倍率にしか効かない（従来の見え方）。
    /// </summary>
    [Serializable]
    public sealed class AsteriaBlackHoleSettings{
        /// <summary>観測者の円盤面からの仰角（度）の基本値。系の軌道面は赤道面（円盤面）から 6° 傾く。</summary>
        public const float DefaultElevationDegrees=6f;
        /// <summary>演出の色（PhysicalColor = false）の、円盤の最も熱い所の色温度（K）。内側（≲ 10 Rs）は g 倍されて青白、外側（≳ 15 Rs）は T が r^(-3/4) で下がって赤〜橙になる。</summary>
        public const float DefaultPeakTemperature=8000f;
        /// <summary>色を物理で決めるか（既定 true）。false にすると演出の色（最高温度 <see cref="DefaultPeakTemperature"/> の固定）に戻る。</summary>
        public const bool DefaultPhysicalColor=true;
        /// <summary>可視の帯（偽色）で表示するか（既定 true）。物理の色（<see cref="PhysicalColor"/> = true）のときだけ効く。false なら物理の色の画素そのまま。</summary>
        public const bool DefaultVisibleBand=true;
        public const float DefaultFlareStrength=0.25f;
        public const float MaximumElevationDegrees=10f;

        [SerializeField]private bool m_Enabled=true;
        [SerializeField,Range(-10f,10f)]private float m_ElevationDegrees=DefaultElevationDegrees;
        [SerializeField]private float m_EddingtonFraction=(float)AsteriaBlackHolePhysics.DefaultEddingtonFraction;
        [SerializeField,Range(0f,2f)]private float m_FlareStrength=DefaultFlareStrength;
        [SerializeField]private float m_Exposure=1f;
        [SerializeField]private float m_PeakTemperature=DefaultPeakTemperature;
        [SerializeField]private bool m_ReverseRotation;
        [SerializeField]private bool m_PhysicalColor=DefaultPhysicalColor;
        [SerializeField]private bool m_VisibleBand=DefaultVisibleBand;

        /// <summary>空にブラックホールを描くか。</summary>
        public bool Enabled{
            get=>this.m_Enabled;
            set=>this.m_Enabled=value;
        }

        /// <summary>観測者の円盤面からの仰角（度）。−10°〜10°（負は円盤面の反対側から見る）。系の公転の 1 周（17.30 年）で ±6° の間を往復する（半周 8.65 年ごとに円盤面を横切る）。</summary>
        public float ElevationDegrees{
            get=>this.m_ElevationDegrees;
            set=>this.m_ElevationDegrees=Mathf.Clamp(value,-MaximumElevationDegrees,MaximumElevationDegrees);
        }

        /// <summary>光度のエディントン比 f = L / L_Edd（設計書 §7）。f = 4.5e-7（既定）で全放射の放射照度 937 W/m²（主星の 4.7 倍）。</summary>
        public float EddingtonFraction{
            get=>this.m_EddingtonFraction;
            set=>this.m_EddingtonFraction=Mathf.Clamp(value,1e-12f,1e-3f);
        }

        /// <summary>フレア（円盤を公転するホットスポット）の強さ。0 でなし、1 でホットスポットの中心が円盤の 7 倍。</summary>
        public float FlareStrength{
            get=>this.m_FlareStrength;
            set=>this.m_FlareStrength=Mathf.Clamp(value,0f,4f);
        }

        /// <summary>画素値の倍率（既定 1。f から決めた明るさに掛ける）。表示の倍率で、色温度は変えない（物理の色では、1 以外にすると画素値と物理の輝度の対応が外れる）。可視の帯（偽色）でも画素値が Exposure 倍になる。</summary>
        public float Exposure{
            get=>this.m_Exposure;
            set=>this.m_Exposure=Mathf.Max(value,0f);
        }

        /// <summary>演出の色（<see cref="PhysicalColor"/> = false）の、円盤の最も熱い所の色温度（K）。物理の色では使わない（<see cref="EffectivePeakTemperature"/>）。</summary>
        public float PeakTemperature{
            get=>this.m_PeakTemperature;
            set=>this.m_PeakTemperature=Mathf.Clamp(value,2000f,20000f);
        }

        /// <summary>
        /// true（既定）なら色を物理で決める: 円盤を光学的に厚い熱放射とみなし、基準の輝度温度を T_peak = (π F / (σ J(el)))^(1/4)（<see cref="AsteriaBlackHolePhysics.PeakTemperature"/>。像で観測される最高は約 1.33 倍）にする。
        /// 仰角 6° で、f = 1.5e-7 で約 1,250 K（暗い赤）、f = 4.5e-7（既定）で約 1,640 K（赤橙）、9e-7 で 1,950 K、1e-5 で 3,560 K、1e-4 で 6,330 K。false なら演出の色（<see cref="PeakTemperature"/> の固定）。
        /// 空に描く色は <see cref="VisibleBand"/>（既定 true）が物理の色の上に重ねる偽色で、false にするとこの物理の色（可視は内側の近づく側だけ）をそのまま描く。
        /// </summary>
        public bool PhysicalColor{
            get=>this.m_PhysicalColor;
            set=>this.m_PhysicalColor=value;
        }

        /// <summary>
        /// true（既定）なら、物理の色の円盤を可視の帯（偽色）で表示する: 局所の全放射輝度 B（画素値の単位）と輝度温度 T を、表示の色温度 m T（<see cref="AsteriaBlackHoleColor.BandTemperatureGain"/> 倍）と
        /// 輝度 L = L_ref (B / B_ref)^γ（<see cref="AsteriaBlackHoleColor.BandLuminance"/>、<see cref="AsteriaBlackHoleColor.BandReference"/>、<see cref="AsteriaBlackHoleColor.BandExponent"/>）へ写す。
        /// 物理の色が false（演出の色）のときは効かない。false なら物理の色（赤外の外側は見えない）。地面を照らす光は、この設定によらず物理のまま。
        /// </summary>
        public bool VisibleBand{
            get=>this.m_VisibleBand;
            set=>this.m_VisibleBand=value;
        }

        /// <summary>空のシェーダーが可視の帯（偽色）で描くか（<see cref="PhysicalColor"/> かつ <see cref="VisibleBand"/>）。</summary>
        public bool EffectiveVisibleBand=>this.m_PhysicalColor&&this.m_VisibleBand;

        /// <summary>
        /// 空のシェーダーへ渡す円盤の最も熱い所の色温度（K）。物理の色なら f と仰角から決まる T_peak、演出の色なら <see cref="PeakTemperature"/>。
        /// </summary>
        public float EffectivePeakTemperature{
            get{
                if(!this.m_PhysicalColor){return this.m_PeakTemperature;}
                return (float)AsteriaBlackHolePhysics.PeakTemperature(this.EddingtonFraction,this.ElevationDegrees);
            }
        }

        /// <summary>円盤の回転を逆にするか。既定（false）は像の右が近づく側（青く明るい）で、true なら左が近づく側。</summary>
        public bool ReverseRotation{
            get=>this.m_ReverseRotation;
            set=>this.m_ReverseRotation=value;
        }

        /// <summary>運転の状態（設計書 §7）で f を決めます。</summary>
        public void SetState(AsteriaBlackHoleState state){
            this.EddingtonFraction=(float)AsteriaBlackHolePhysics.EddingtonFraction(state);
        }
    }
}
