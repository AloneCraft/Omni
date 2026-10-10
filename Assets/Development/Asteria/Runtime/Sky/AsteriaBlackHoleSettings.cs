using System;
using UnityEngine;

namespace Omni.Asteria{
    /// <summary>
    /// 空のブラックホール（AsteriaShading が持ち、Shaders/Common/AsteriaBlackHole.hlsl が描く）の設定。設計は Docs/Plans/AsteriaBlackHole.md（§13、§17）。
    /// 方向は空の時刻と季節（AsteriaCelestial）が決めます: 黄道の上、デモの日の主星の反対側から赤経で 2.5° の位置で慣性の空に固定され、空の回転 _AsteriaSkyRotation で星空と一緒に回る
    /// （名所の塔から見て、デモの日の 19:30 に方位 約 96°・高度 約 20°）。円盤の軸の像の向きは黄道の極の射影（帯は黄道に沿う）。
    /// 明るさは運転の状態（エディントン比 f）で動かし、見え方は観測者の円盤面からの仰角で変わります。
    /// 色は 2 通り（<see cref="PhysicalColor"/>）: 物理の色（既定）は円盤を光学的に厚い熱放射とみなし、色温度を f と仰角から決まる局所の全放射の輝度温度にする（f = 4.5e-7 の通常運転は赤橙の帯。
    /// 減給餌で暗い赤、増給餌・フレアで橙〜白へ）。演出の色は最高温度を <see cref="PeakTemperature"/>（8,000 K）に固定し、f は明るさの倍率にしか効かない（従来の見え方）。
    /// </summary>
    [Serializable]
    public sealed class AsteriaBlackHoleSettings{
        /// <summary>観測者の円盤面からの仰角（度）の基本値。系の軌道面は赤道面（円盤面）から 6° 傾く。</summary>
        public const float DefaultElevationDegrees=6f;
        /// <summary>演出の色（PhysicalColor = false）の、円盤の最も熱い所の色温度（K）。内側（≲ 10 Rs）は g 倍されて青白、外側（≳ 15 Rs）は T が r^(-3/4) で下がって赤〜橙になる。</summary>
        public const float DefaultPeakTemperature=8000f;
        /// <summary>色を物理で決めるか（既定 true）。false にすると演出の色（最高温度 <see cref="DefaultPeakTemperature"/> の固定）に戻る。</summary>
        public const bool DefaultPhysicalColor=true;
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

        /// <summary>画素値の倍率（既定 1。f から決めた明るさに掛ける）。表示の倍率で、色温度は変えない（物理の色では、1 以外にすると画素値と物理の輝度の対応が外れる）。</summary>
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
        /// </summary>
        public bool PhysicalColor{
            get=>this.m_PhysicalColor;
            set=>this.m_PhysicalColor=value;
        }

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
