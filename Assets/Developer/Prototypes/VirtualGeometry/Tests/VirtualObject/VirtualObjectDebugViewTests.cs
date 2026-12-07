using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using VirtualGeometry.Omni;

namespace Omni.VirtualObject.Tests{
    /// <summary>
    /// VO 置換の可視化（<see cref="VirtualObjectDebugView"/>）の、画面に依らない約束: 段 0（置き換えていない）は点線、段 1 以上（VO の表現に置き換わっている）は実線、
    /// 準備待ちは点滅、失敗は赤、枠は VO が測った画素の大きさ、位置は視点から対象への向きで決まる（Radial の写像は向きを変えない）。
    /// </summary>
    public sealed class VirtualObjectDebugViewTests{
        private readonly List<UnityEngine.Object> created=new List<UnityEngine.Object>();

        [TearDown]
        public void TearDown(){
            for(int i=this.created.Count-1;i>=0;i--){if(this.created[i]!=null){UnityEngine.Object.DestroyImmediate(this.created[i]);}}
            this.created.Clear();
        }

        [Test]
        public void ReplacedMeansLevelOneOrMore_AndEachLevelHasItsOwnColour(){
            Assert.That(VirtualObjectDebugView.IsReplaced(0),Is.False,"段 0 は置き換えていない（元のまま）");
            Assert.That(VirtualObjectDebugView.IsReplaced(1),Is.True);
            Assert.That(VirtualObjectDebugView.IsReplaced(5),Is.True);
            for(int a=0;a<4;a++){
                for(int b=a+1;b<4;b++){
                    Assert.That(VirtualObjectDebugView.LevelColor(a),Is.Not.EqualTo(VirtualObjectDebugView.LevelColor(b)),"段 "+a+" と "+b+" は別の色");
                }
            }
            Assert.That(VirtualObjectDebugView.LevelColor(99),Is.EqualTo(VirtualObjectDebugView.LevelColor(VirtualObjectDebugView.LevelColors.Length-1)),"最後の色に丸める");
            Assert.That(VirtualObjectDebugView.LevelColor(-3),Is.EqualTo(VirtualObjectDebugView.LevelColor(0)));
        }

        [Test]
        public void FrameColour_IsRedOnFailure_BlinksWhileWaiting_AndSolidOtherwise(){
            Assert.That(VirtualObjectDebugView.FrameColor(2,false,true,0.1),Is.EqualTo(VirtualObjectDebugView.FailureColor),"失敗は段に依らず赤");
            Assert.That(VirtualObjectDebugView.FrameColor(2,true,true,0.1),Is.EqualTo(VirtualObjectDebugView.FailureColor),"失敗は準備待ちより優先");
            Color steady=VirtualObjectDebugView.FrameColor(2,false,false,0.37);
            Assert.That(steady,Is.EqualTo(VirtualObjectDebugView.LevelColor(2)));
            float minimum=1f,maximum=0f;
            for(int i=0;i<200;i++){
                float alpha=VirtualObjectDebugView.FrameColor(2,true,false,i*0.01).a;
                minimum=Mathf.Min(minimum,alpha);maximum=Mathf.Max(maximum,alpha);
            }
            Assert.That(minimum,Is.LessThan(0.4f),"点滅の暗い側");
            Assert.That(maximum,Is.GreaterThan(0.9f),"点滅の明るい側");
            Assert.That(minimum,Is.GreaterThanOrEqualTo(0.25f-1e-4f),"消えきらない");
        }

        [Test]
        public void FrameRect_IsCentredOnTheObjectAndSizedByTheMeasuredPixels(){
            Rect frame=VirtualObjectDebugView.FrameRect(new Vector2(300,200),100);
            Assert.That(frame.center,Is.EqualTo(new Vector2(300,200)));
            Assert.That(frame.width,Is.EqualTo(100f).Within(1e-4f));
            Assert.That(frame.height,Is.EqualTo(100f).Within(1e-4f));
            Rect tiny=VirtualObjectDebugView.FrameRect(new Vector2(10,10),0.5);
            Assert.That(tiny.width,Is.EqualTo(2*VirtualObjectDebugView.MinimumHalfSize),"小さい対象も見える大きさにする");
            Assert.That(VirtualObjectDebugView.FrameRect(Vector2.zero,double.NaN).width,Is.EqualTo(2*VirtualObjectDebugView.MinimumHalfSize));
            Assert.That(VirtualObjectDebugView.FrameRect(Vector2.zero,-5).width,Is.EqualTo(2*VirtualObjectDebugView.MinimumHalfSize));
        }

        [Test]
        public void Label_SaysReplacedOrOriginal_TheDesiredLevelWhileWaiting_AndFailure(){
            string original=VirtualObjectDebugView.Label("Moon",0,0,12.4,false,null);
            StringAssert.Contains("VO: Moon",original);
            StringAssert.Contains("段 0",original);
            StringAssert.Contains("元",original);
            StringAssert.DoesNotContain("置換",original);
            StringAssert.Contains("12px",original);
            string replaced=VirtualObjectDebugView.Label("Moon",2,2,250,false,null);
            StringAssert.Contains("置換",replaced);
            StringAssert.DoesNotContain("→",replaced);
            string waiting=VirtualObjectDebugView.Label("Moon",1,2,250,true,null);
            StringAssert.Contains("段 1 → 2",waiting,"望む段と描く段の違い");
            StringAssert.Contains("準備待ち",waiting);
            StringAssert.Contains("失敗",VirtualObjectDebugView.Label("Moon",1,2,250,false,"理由"));
        }

        [Test]
        public void DashedLine_AlternatesLineAndGapAlongTheWholeLength(){
            var segments=VirtualObjectDebugView.DashedLine(new Vector2(0,0),new Vector2(100,0));
            float dash=VirtualObjectDebugView.DashLength;
            Assert.That(segments.Count,Is.EqualTo(Mathf.CeilToInt(100f/(2*dash))));
            Assert.That(segments[0].Key,Is.EqualTo(new Vector2(0,0)));
            Assert.That(segments[0].Value.x,Is.EqualTo(dash).Within(1e-4f));
            Assert.That(segments[1].Key.x,Is.EqualTo(2*dash).Within(1e-4f),"線の間は線と同じ長さの空き");
            Assert.That(segments[segments.Count-1].Value.x,Is.LessThanOrEqualTo(100f+1e-4f),"終点を越えない");
            Assert.That(VirtualObjectDebugView.DashedLine(Vector2.one,Vector2.one),Is.Empty,"長さ 0 は空");
            var diagonal=VirtualObjectDebugView.DashedLine(new Vector2(0,0),new Vector2(30,40));
            Assert.That(diagonal[0].Value.magnitude,Is.EqualTo(dash).Within(1e-3f));
        }

        [Test]
        public void TryProject_PlacesTheObjectByDirection_AndRejectsBehindTheCamera(){
            var cameraObject=new GameObject("probe camera");this.created.Add(cameraObject);
            Camera camera=cameraObject.AddComponent<Camera>();
            camera.fieldOfView=60;
            cameraObject.transform.position=Vector3.zero;cameraObject.transform.rotation=Quaternion.identity;
            Assert.That(VirtualObjectDebugView.TryProject(camera,Vector3.forward,out Vector2 centre),Is.True);
            Assert.That(centre.x,Is.EqualTo(camera.pixelWidth*0.5f).Within(0.5f),"正面は画面の中央");
            Assert.That(centre.y,Is.EqualTo(camera.pixelHeight*0.5f).Within(0.5f));
            Assert.That(VirtualObjectDebugView.TryProject(camera,Vector3.up+Vector3.forward*3,out Vector2 above),Is.True);
            Assert.That(above.y,Is.LessThan(centre.y),"上は GUI 座標で小さい y");
            Assert.That(VirtualObjectDebugView.TryProject(camera,Vector3.right+Vector3.forward*3,out Vector2 right),Is.True);
            Assert.That(right.x,Is.GreaterThan(centre.x));
            Assert.That(VirtualObjectDebugView.TryProject(camera,Vector3.back,out _),Is.False,"カメラの後ろは描かない");
            Assert.That(VirtualObjectDebugView.TryProject(camera,Vector3.zero,out _),Is.False,"向きが無い");
            Assert.That(VirtualObjectDebugView.TryProject(null,Vector3.forward,out _),Is.False);
        }
    }
}
