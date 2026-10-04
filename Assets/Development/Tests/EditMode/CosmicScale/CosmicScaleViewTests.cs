using System;
using NUnit.Framework;
using Omni.CosmicScale.Editor;
using UnityEngine;

namespace Omni.CosmicScale.Tests{
    /// <summary>
    /// 見せ方の部品の外から見える性質: ジェットの描画順（全ブラックホールの空の置き換えの後、体積の前）、
    /// 俯瞰カメラの高さ（注視点から見た主カメラとの角度が指定どおり）、上下2分割の画面の rect、圧縮した世界の内容の広がり、カメラの模型の線画。
    /// </summary>
    public sealed class CosmicScaleViewTests{
        /// <summary>
        /// ジェットはブラックホールの境界の球の外まで伸びる別の物体です。ブラックホールは空の画素を曲げた星空で置き換えるので、
        /// ジェットを先に描くと消されます。全ブラックホール（2950..2954）の後、体積（2960..）の前に描きます。
        /// </summary>
        [Test]
        public void JetsDrawAfterEveryBlackHoleAndBeforeVolumes(){
            int lastHole=int.MinValue,firstVolume=int.MaxValue,jets=0;
            foreach(CosmicEntry entry in CosmicCatalog.All){
                CosmicLook look=CosmicScaleLooks.For(entry);
                if(look.Shader==CosmicShaderKind.BlackHole){lastHole=Math.Max(lastHole,look.RenderQueue);}
                if(look.Shader==CosmicShaderKind.Volume){firstVolume=Math.Min(firstVolume,look.RenderQueue);}
            }
            foreach(CosmicEntry entry in CosmicCatalog.All){
                CosmicLook look=CosmicScaleLooks.For(entry);
                if(look.JetLengthRs<=0){continue;}
                jets++;
                Assert.That(look.Shader,Is.EqualTo(CosmicShaderKind.BlackHole),entry.Id);
                Assert.That(look.JetRenderQueue,Is.GreaterThan(lastHole).And.LessThan(firstVolume),entry.Id);
                // ジェットの境界の球（半径 = 長さ）はレンズの境界の球より大きい（そうでなければ別の物体にする意味がない）。
                Assert.That(look.JetLengthRs,Is.GreaterThan(look.P0.x),entry.Id);
                Assert.That(look.JetP0.w,Is.EqualTo(2f),entry.Id);
            }
            Assert.That(jets,Is.GreaterThan(0));
        }

        /// <summary>
        /// 俯瞰カメラは主カメラ（C）の真上に置き、注視点 T から見た C と俯瞰カメラの間の角度が指定の角度（既定 60°）になる高さにします。
        /// T が C と同じ高さのとき、C より低いとき・高いときのどれでも角度が合います（主カメラの仰角との和が上限を超えない範囲）。
        /// </summary>
        [Test]
        public void OverviewHeightMakesTheRequestedAngleAtTheTarget(){
            foreach(Vector3 target in new[]{new Vector3(0,0,1500),new Vector3(300,-200,1200),new Vector3(-800,150,2500),new Vector3(0,0,4)}){
                Vector3 toCamera=-target;
                float height=CosmicObserverView.OverviewHeight(toCamera,60f);
                Vector3 overview=new Vector3(0,height,0)-target;
                float angle=Vector3.Angle(toCamera,overview);
                Assert.That(angle,Is.EqualTo(60f).Within(0.1f),"target="+target);
                Assert.That(height,Is.GreaterThan(0f),"target="+target);
            }
        }

        /// <summary>俯瞰を表示中は主カメラが上半分・俯瞰が下半分で、隠したときは主カメラが画面全体です。</summary>
        [Test]
        public void ScreenIsSplitIntoMainAboveAndOverviewBelow(){
            Rect main=CosmicObserverView.MainRect(true),overview=CosmicObserverView.OverviewRect;
            Assert.That(main,Is.EqualTo(new Rect(0,0.5f,1,0.5f)));
            Assert.That(overview,Is.EqualTo(new Rect(0,0,1,0.5f)));
            Assert.That(main.yMin,Is.EqualTo(overview.yMax),"上下は隙間なく接する");
            Assert.That(CosmicObserverView.MainRect(false),Is.EqualTo(new Rect(0,0,1,1)));
        }

        /// <summary>
        /// 圧縮した世界での内容の広がり（主役の次の段までの見えている天体の外縁を写した距離）は、有限・正で、線形域より外にあり、
        /// 最後（観測可能な宇宙）では最初（月）より大きい（ワイプのカメラは後半ほど離れる）。
        /// </summary>
        [Test]
        public void ObserverReachGrowsTowardTheEnd(){
            float linear=100f;
            var settings=new RadialSettings(RadialMode.ThresholdLinearLog,RadialSettings.SeamlessRadialScale(linear),linear);
            CosmicLayout layout=CosmicLayout.Default;
            var state=new CosmicShotState(CosmicCatalog.Count);
            float first=0,last=0;
            for(int i=0;i<CosmicCatalog.Count;i++){
                CosmicShot.Evaluate(layout,i,state);
                float reach=CosmicObserverView.ContentReach(settings,layout,state);
                Assert.That(float.IsFinite(reach)&&reach>linear,Is.True,CosmicCatalog.All[i].Id+" reach="+reach);
                if(i==0){first=reach;}
                last=reach;
            }
            Assert.That(last,Is.GreaterThan(first*2f));
        }

        /// <summary>カメラの模型は線（2 頂点ずつ）だけで、長さ 1 の箱に収まります（大きさは ModelLengthMeters 倍で描く）。</summary>
        [Test]
        public void CameraModelIsALineDrawingOfUnitLength(){
            Mesh mesh=CosmicObserverView.BuildModel();
            try{
                Assert.That(mesh.GetTopology(0),Is.EqualTo(MeshTopology.Lines));
                Assert.That(mesh.GetIndices(0).Length%2,Is.EqualTo(0));
                Assert.That(mesh.vertexCount,Is.GreaterThan(24));
                Bounds bounds=mesh.bounds;
                // 模型は長さ 1（z = −0.5 .. 0.5）。視野は別の視錐台で描きます。
                Assert.That(bounds.min.z,Is.EqualTo(-0.5f).Within(1e-4f));
                Assert.That(bounds.max.z,Is.EqualTo(0.5f).Within(1e-4f));
            }finally{UnityEngine.Object.DestroyImmediate(mesh);}
        }

        /// <summary>定規の数字は、間隔が 1 m 未満なら間隔の桁まで小数を出します（0.5 m 間隔で「1 m」が2つ並ばない）。</summary>
        [Test]
        public void RulerLabelsKeepTheDecimalsOfTheStep(){
            Assert.That(CosmicObserverView.RulerLabel(1.5f,0.5f),Is.EqualTo("1.5"));
            Assert.That(CosmicObserverView.RulerLabel(2.5f,0.5f),Is.EqualTo("2.5"));
            Assert.That(CosmicObserverView.RulerLabel(0.15f,0.05f),Is.EqualTo("0.15"));
            Assert.That(CosmicObserverView.RulerLabel(0.3f,0.1f),Is.EqualTo("0.3"));
            Assert.That(CosmicObserverView.RulerLabel(2000f,1000f),Is.EqualTo("2,000"));
            Assert.That(CosmicObserverView.RulerLabel(4f,1f),Is.EqualTo("4"));
        }

        /// <summary>
        /// 俯瞰の視錐台は、主カメラの nearClipPlane・farClipPlane・縦の画角・縦横比そのもので作ります
        /// （far の面の高さ = 2 far tan(画角/2)、幅 = 高さ × 縦横比。原点から near の面の角への線を含む）。
        /// </summary>
        [Test]
        public void FrustumUsesTheCameraClipPlanesAndFieldOfView(){
            var mesh=new Mesh();
            try{
                CosmicObserverView.BuildFrustum(mesh,0.3f,5000f,50f,32f/9f);
                Assert.That(mesh.GetTopology(0),Is.EqualTo(MeshTopology.Lines));
                Bounds bounds=mesh.bounds;
                float height=2f*5000f*Mathf.Tan(25f*Mathf.Deg2Rad);
                Assert.That(bounds.min.z,Is.EqualTo(0f).Within(1e-4f));
                Assert.That(bounds.max.z,Is.EqualTo(5000f).Within(1e-2f));
                Assert.That(bounds.size.y,Is.EqualTo(height).Within(1e-1f));
                Assert.That(bounds.size.x,Is.EqualTo(height*32f/9f).Within(1e-1f));
                Vector3[] vertices=mesh.vertices;
                float nearHalfHeight=0.3f*Mathf.Tan(25f*Mathf.Deg2Rad);
                Assert.That(vertices,Has.Some.Matches<Vector3>(v=>Mathf.Abs(v.z-0.3f)<1e-5f&&Mathf.Abs(Mathf.Abs(v.y)-nearHalfHeight)<1e-5f));
            }finally{UnityEngine.Object.DestroyImmediate(mesh);}
        }

        /// <summary>
        /// カメラの模型の長さは、注視点までの Unity 距離の 1/4 と 200 m の小さい方です（冒頭のサッカーボールの 0.26 m では短く、
        /// 月から後の 1,400 m 以上では 200 m のまま）。
        /// </summary>
        [Test]
        public void CameraModelShrinksOnlyWhenTheSubjectIsClose(){
            Assert.That(CosmicObserverView.ModelLength(0.26f),Is.EqualTo(0.065f).Within(1e-5f));
            Assert.That(CosmicObserverView.ModelLength(1400f),Is.EqualTo(CosmicObserverView.ModelLengthMeters));
            Assert.That(CosmicObserverView.ModelLength(5000f),Is.EqualTo(CosmicObserverView.ModelLengthMeters));
            Assert.That(CosmicObserverView.ModelLength(-1f),Is.EqualTo(0f));
        }

        /// <summary>
        /// 俯瞰の Unity 距離の定規の目盛りの間隔は 1・2・5 × 10^n m で、距離を 2.4 より多く 6 以下の区間に分けます
        /// （後退で距離が伸びると間隔も段階的に伸び、目盛りの数は上限に収まる）。
        /// </summary>
        [Test]
        public void UnityRulerStepFollowsTheDistance(){
            Assert.That(CosmicObserverView.RulerStep(1500f),Is.EqualTo(500f).Within(1e-3f));
            Assert.That(CosmicObserverView.RulerStep(4067f),Is.EqualTo(1000f).Within(1e-3f));
            Assert.That(CosmicObserverView.RulerStep(6170f),Is.EqualTo(2000f).Within(1e-3f));
            for(float distance=0.7f;distance<2e5f;distance*=1.137f){
                float step=CosmicObserverView.RulerStep(distance);
                float mantissa=step/Mathf.Pow(10f,Mathf.Floor(Mathf.Log10(step)+1e-4f));
                Assert.That(new[]{1f,2f,5f},Has.Some.EqualTo(mantissa).Within(1e-3f),"distance="+distance+" step="+step);
                float intervals=distance/step;
                Assert.That(intervals,Is.GreaterThan(2.4f).And.LessThanOrEqualTo(6f),"distance="+distance+" step="+step);
                Assert.That(Mathf.FloorToInt(intervals)+1,Is.LessThanOrEqualTo(CosmicObserverView.MaximumRulerTicks));
            }
        }
    }
}
