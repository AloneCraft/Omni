using System;
using UnityEngine;

namespace Omni.Asteria{
    /// <summary>
    /// 空のブラックホール（AsteriaShading が持ち、Shaders/Common/AsteriaBlackHole.hlsl が描く）の設定。設計は Docs/Plans/AsteriaBlackHole.md（§13、§17）。
    /// 方向は「基準の名所（名所の塔）から見た高度・方位」で、慣性の空に固定されます（空の回転 _AsteriaSkyRotation で星空と一緒に回る）。
    /// 明るさは運転の状態（エディントン比 f）で動かし、見え方は観測者の円盤面からの仰角で変わります。
    /// </summary>
    [Serializable]
    public sealed class AsteriaBlackHoleSettings{
        /// <summary>観測者の円盤面からの仰角（度）の基本値。軌道面は赤道面（円盤面）から 6° 傾く。</summary>
        public const float DefaultElevationDegrees=6f;
        /// <summary>名所の塔（寸法表 landmarks.heroTower）から見たブラックホールの中心の方位（北 0°、東 90°）と高度（度）。脚本 D1（19:30）に東の地平線の上 20° 前後。</summary>
        public const float DefaultSkyAzimuthDegrees=95f;
        public const float DefaultSkyElevationDegrees=20f;
        /// <summary>円盤の最も熱い所の色温度（K）。内側（≲ 10 Rs）は g 倍されて青白、外側（≳ 15 Rs）は T が r^(-3/4) で下がって赤〜橙になる。</summary>
        public const float DefaultPeakTemperature=8000f;
        public const float DefaultFlareStrength=0.25f;
        public const float MaximumElevationDegrees=10f;

        [SerializeField]private bool m_Enabled=true;
        [SerializeField,Range(-10f,10f)]private float m_ElevationDegrees=DefaultElevationDegrees;
        [SerializeField]private float m_EddingtonFraction=(float)AsteriaBlackHolePhysics.DefaultEddingtonFraction;
        [SerializeField,Range(0f,2f)]private float m_FlareStrength=DefaultFlareStrength;
        [SerializeField]private float m_Exposure=1f;
        [SerializeField]private float m_SkyAzimuthDegrees=DefaultSkyAzimuthDegrees;
        [SerializeField]private float m_SkyElevationDegrees=DefaultSkyElevationDegrees;
        [SerializeField]private float m_PeakTemperature=DefaultPeakTemperature;
        [SerializeField]private bool m_ReverseRotation;

        /// <summary>空にブラックホールを描くか。</summary>
        public bool Enabled{
            get=>this.m_Enabled;
            set=>this.m_Enabled=value;
        }

        /// <summary>観測者の円盤面からの仰角（度）。−10°〜10°（負は円盤面の反対側から見る）。軌道の 1 周（6.7 年）で ±6° の間を往復する。</summary>
        public float ElevationDegrees{
            get=>this.m_ElevationDegrees;
            set=>this.m_ElevationDegrees=Mathf.Clamp(value,-MaximumElevationDegrees,MaximumElevationDegrees);
        }

        /// <summary>光度のエディントン比 f = L / L_Edd（設計書 §7）。f = 3e-9 で全放射の放射照度 13.4 W/m²（S0 の 1%）。</summary>
        public float EddingtonFraction{
            get=>this.m_EddingtonFraction;
            set=>this.m_EddingtonFraction=Mathf.Clamp(value,1e-12f,1e-3f);
        }

        /// <summary>フレア（円盤を公転するホットスポット）の強さ。0 でなし、1 でホットスポットの中心が円盤の 7 倍。</summary>
        public float FlareStrength{
            get=>this.m_FlareStrength;
            set=>this.m_FlareStrength=Mathf.Clamp(value,0f,4f);
        }

        /// <summary>画素値の倍率（既定 1。f から決めた明るさに掛ける）。</summary>
        public float Exposure{
            get=>this.m_Exposure;
            set=>this.m_Exposure=Mathf.Max(value,0f);
        }

        /// <summary>基準の名所から見たブラックホールの中心の方位（度、北 0°、東 90°）。</summary>
        public float SkyAzimuthDegrees{
            get=>this.m_SkyAzimuthDegrees;
            set=>this.m_SkyAzimuthDegrees=value;
        }

        /// <summary>基準の名所から見たブラックホールの中心の高度（度）。</summary>
        public float SkyElevationDegrees{
            get=>this.m_SkyElevationDegrees;
            set=>this.m_SkyElevationDegrees=Mathf.Clamp(value,-89f,89f);
        }

        /// <summary>円盤の最も熱い所の色温度（K）。</summary>
        public float PeakTemperature{
            get=>this.m_PeakTemperature;
            set=>this.m_PeakTemperature=Mathf.Clamp(value,2000f,20000f);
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
