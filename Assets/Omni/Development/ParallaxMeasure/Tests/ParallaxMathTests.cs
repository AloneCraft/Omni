using NUnit.Framework;
using UnityEngine;

namespace ParallaxMeasure.Tests{
    /// <summary>視差の式(CPU 版。GPU の基準)、視点の幾何、統計の集計を、GPU を使わずに確かめる。</summary>
    public sealed class ParallaxMathTests{
        static Vector3 Dir(float elevationDegrees,float azimuthDegrees){
            float e=elevationDegrees*Mathf.Deg2Rad,a=azimuthDegrees*Mathf.Deg2Rad;
            return new Vector3(Mathf.Cos(e)*Mathf.Sin(a),Mathf.Sin(e),Mathf.Cos(e)*Mathf.Cos(a));
        }

        [Test]
        public void HeightFieldStaysInUnitRangeAndIsDeterministic(){
            for(int i=0;i<2000;i++){
                var p=new Vector2(i*0.173f-150f,i*-0.311f+40f);
                float h=ParallaxMath.Height01(p);
                Assert.That(h,Is.InRange(0f,1f));
                Assert.That(ParallaxMath.Height01(p),Is.EqualTo(h));
            }
        }

        [Test]
        public void HeightFieldIsContinuousAcrossLatticeCells(){
            // 値ノイズなので、格子の境界で飛ばない(1 mm 動いても高さ(0..1)は 0.01 以上変わらない)。
            for(int i=0;i<500;i++){
                var p=new Vector2(i*0.1f,i*0.07f);
                float a=ParallaxMath.Height01(p),b=ParallaxMath.Height01(p+new Vector2(0.001f,0.001f));
                Assert.That(Mathf.Abs(a-b),Is.LessThan(0.01f));
            }
        }

        [Test]
        public void OffAndVerticalViewDoNotShift(){
            var s=ParallaxSettings.Default;
            var p=new Vector2(3.3f,7.1f);
            Assert.That(ParallaxMath.Shift(p,Dir(20f,30f),s.With(ParallaxMode.Off,0.02f)),Is.EqualTo(Vector2.zero));
            foreach(ParallaxMode mode in new[]{ParallaxMode.Single,ParallaxMode.Pom}){
                Vector2 shift=ParallaxMath.Shift(p,Vector3.up,s.With(mode,0.02f));
                Assert.That(shift.magnitude,Is.LessThan(1e-4f),mode+": 真上から見ると座標はずれない");
            }
        }

        [Test]
        public void SingleOffsetIsHeightOverEyeElevationTowardTheEye(){
            var s=ParallaxSettings.Default.With(ParallaxMode.Single,0.02f);
            var p=new Vector2(1.7f,2.9f);
            Vector3 v=Dir(30f,40f);
            float height=(ParallaxMath.Height01(p)-s.refLevel)*s.heightScale;
            Vector2 expected=new Vector2(v.x,v.z)/v.y*height;
            Vector2 shift=ParallaxMath.Shift(p,v,s);
            Assert.That((shift-expected).magnitude,Is.LessThan(1e-6f));
            if(height>0f){Assert.That(Vector2.Dot(shift,new Vector2(v.x,v.z)),Is.GreaterThan(0f),"基準より高い所は目の側へずれる");}
            else if(height<0f){Assert.That(Vector2.Dot(shift,new Vector2(v.x,v.z)),Is.LessThan(0f),"基準より低い所は目と反対へずれる");}
        }

        [Test]
        public void SingleOffsetIsCappedByTheMinimumEyeElevation(){
            var low=ParallaxSettings.Default.With(ParallaxMode.Single,0.1f);
            var p=new Vector2(1.7f,2.9f);
            Vector3 grazing=Dir(1f,0f);
            Vector2 shift=ParallaxMath.Shift(p,grazing,low);
            float height=(ParallaxMath.Height01(p)-low.refLevel)*low.heightScale;
            Assert.That(shift.magnitude,Is.LessThanOrEqualTo(Mathf.Abs(height)/0.1f*grazing.z+1e-6f),"仰角 sin 0.1 で打ち切られる");
        }

        [Test]
        public void PomHitLiesOnTheHeightField(){
            // 戻った座標 q の高さ場の高さと、光線がそこで通る高さが一致する(層の間の線形補間の誤差内)。
            var s=ParallaxSettings.Default.With(ParallaxMode.Pom,0.02f);
            int checkedCount=0;
            for(int i=0;i<200;i++){
                var p=new Vector2(i*0.37f-20f,i*0.21f+3f);
                Vector3 v=Dir(8f+(i%7)*10f,(i*37)%360);
                float vy=Mathf.Max(v.y,s.minEyeUp);
                Vector2 q=ParallaxMath.SurfacePoint(p,v,s);
                Vector2 vxz=new Vector2(v.x,v.z);
                float rayY=Vector2.Dot(q-p,vxz)/vxz.sqrMagnitude*vy;
                float top=(1f-s.refLevel)*s.heightScale,bottom=-s.refLevel*s.heightScale;
                if(rayY<=bottom+1e-6f){continue;}
                float surfaceY=(ParallaxMath.Height01(q)-s.refLevel)*s.heightScale;
                Assert.That(rayY,Is.LessThanOrEqualTo(top+1e-6f));
                Assert.That(Mathf.Abs(rayY-surfaceY),Is.LessThan(0.0015f),"i="+i);
                checkedCount++;
            }
            Assert.That(checkedCount,Is.GreaterThan(150));
        }

        [Test]
        public void ViewPoseProjectsItsOwnRays(){
            ViewPose pose=ViewPose.Looking(0.5f,0.3f,4f,60f,320,180);
            foreach((int x,int y) in new[]{(10,5),(160,90),(300,20),(5,170),(250,60)}){
                if(!pose.GroundHit(x,y,0f,out Vector3 hit,out float distance)){continue;}
                Assert.That(pose.Project(hit,out float px,out float py));
                Assert.That(px,Is.EqualTo(x).Within(0.01f));
                Assert.That(py,Is.EqualTo(y).Within(0.01f));
                Assert.That(distance,Is.EqualTo((hit-pose.position).magnitude).Within(1e-3f));
            }
        }

        [Test]
        public void ViewCentreLooksAtTheTargetOnTheGround(){
            ViewPose pose=ViewPose.Looking(2f,0f,4f,60f,640,360);
            Vector3 centre=pose.forward;
            float t=-pose.position.y/centre.y;
            Vector3 hit=pose.position+centre*t;
            Assert.That(hit.x,Is.EqualTo(0f).Within(1e-4f));
            Assert.That(hit.z,Is.EqualTo(4f).Within(1e-4f));
            Assert.That(pose.Right,Is.EqualTo(Vector3.right).Using(new Vector3EqualityComparer(1e-5f)));
        }

        sealed class Vector3EqualityComparer:System.Collections.Generic.IEqualityComparer<Vector3>{
            readonly float tolerance;
            public Vector3EqualityComparer(float tolerance){this.tolerance=tolerance;}
            public bool Equals(Vector3 a,Vector3 b)=>(a-b).magnitude<=tolerance;
            public int GetHashCode(Vector3 v)=>v.GetHashCode();
        }
    }
}
