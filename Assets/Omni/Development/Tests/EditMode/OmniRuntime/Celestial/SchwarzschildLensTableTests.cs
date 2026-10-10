using System;
using NUnit.Framework;
using UnityEngine;

namespace Omni.Celestial.Tests{
    /// <summary>
    /// シュヴァルツシルト時空の光線の表（<see cref="SchwarzschildLensTable"/>）の契約を検証します。
    /// </summary>
    public sealed class SchwarzschildLensTableTests{
        /// <summary>
        /// 半径ごとに回る角度が光線の列に沿って単調に増え、無限遠から来て無限遠へ去る光線の曲がりが
        /// 弱い場の展開 2/b + 15π/(16b²) + (128/3)/(8b³)（Rs = 1）に一致します。
        /// </summary>
        [Test,Category("Unit")]
        public void Sweep_光線の列に沿って単調に増え弱い場の曲がりに一致する(){
            foreach(double r in new[]{2.0,4.0,8.0,13.0}){
                double previous=-1;
                for(int i=0;i<200;i++){
                    SchwarzschildLensTable.Sample(r,(i+0.5)/200.0,out double sweep,out double impact);
                    Assert.That(double.IsFinite(sweep)&&double.IsFinite(impact),Is.True,$"r={r} i={i}");
                    Assert.That(sweep,Is.GreaterThanOrEqualTo(previous-1e-9),$"r={r} i={i}");
                    previous=sweep;
                }
            }
            foreach(double b in new[]{20.0,50.0}){
                double up=SchwarzschildLensTable.TurningPoint(b);
                double deflection=2.0*SchwarzschildLensTable.Periapsis(1e9,b)-Math.PI;
                double expected=2.0/b+15.0*Math.PI/16.0/(b*b)+128.0/3.0/(8.0*b*b*b);
                Assert.That(up,Is.GreaterThan(0));
                Assert.That(deflection,Is.EqualTo(expected).Within(expected*0.02),$"b={b}");
            }
        }

        /// <summary>光子球より内側を通る光線（b ≤ b_c）は近点を持たず、表は外向きの光線だけになります。</summary>
        [Test,Category("Unit")]
        public void TurningPoint_光子球の衝突パラメーター以下では近点が無い(){
            Assert.That(double.IsNaN(SchwarzschildLensTable.TurningPoint(SchwarzschildLensTable.CriticalImpact)),Is.True);
            Assert.That(double.IsNaN(SchwarzschildLensTable.TurningPoint(1.0)),Is.True);
            Assert.That(SchwarzschildLensTable.TurningPoint(SchwarzschildLensTable.CriticalImpact+1e-3),Is.GreaterThan(0.0));
        }

        /// <summary>
        /// テクスチャは表の寸法の半精度 2 チャンネルで、全ての画素の値が半精度で有限です（GPU の二分探索の前提）。
        /// テクスチャは CPU から読めない状態で作られるので、値は書き込みと同じ標本点で確かめます。
        /// </summary>
        [Test,Category("Unit")]
        public void Create_表の寸法の有限な半精度テクスチャを作る(){
            Texture2D texture=SchwarzschildLensTable.Create();
            try{
                Assert.That(texture.width,Is.EqualTo(SchwarzschildLensTable.Columns));
                Assert.That(texture.height,Is.EqualTo(SchwarzschildLensTable.Rows));
                Assert.That(texture.format,Is.EqualTo(TextureFormat.RGHalf));
                Assert.That(texture.wrapMode,Is.EqualTo(TextureWrapMode.Clamp));
            }
            finally{UnityEngine.Object.DestroyImmediate(texture);}
            for(int j=0;j<SchwarzschildLensTable.Rows;j++){
                double r=SchwarzschildLensTable.RMin+(SchwarzschildLensTable.RMax-SchwarzschildLensTable.RMin)*j/(SchwarzschildLensTable.Rows-1);
                for(int i=0;i<SchwarzschildLensTable.Columns;i++){
                    SchwarzschildLensTable.Sample(r,(i+0.5)/SchwarzschildLensTable.Columns,out double sweep,out double impact);
                    float sweepHalf=Mathf.HalfToFloat(Mathf.FloatToHalf((float)Math.Min(sweep,SchwarzschildLensTable.MaximumSweep)));
                    float impactHalf=Mathf.HalfToFloat(Mathf.FloatToHalf((float)impact));
                    Assert.That(float.IsFinite(sweepHalf)&&float.IsFinite(impactHalf),Is.True,$"r={r} i={i}");
                }
            }
        }
    }
}
