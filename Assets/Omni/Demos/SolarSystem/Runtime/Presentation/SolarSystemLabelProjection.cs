using System;
using Omni.SolarSystem.Ephemeris;
using L=Omni.Logical;
using Q=UnityEngine.Quaternion;

namespace Omni.SolarSystem{
    /// <summary>1天体分のラベル配置（画素座標は左上原点、y は下向き）。</summary>
    public struct SolarSystemLabelPlacement{
        public bool Visible;
        public float X,Y;
        /// <summary>画面上の円板の半径（画素）。</summary>
        public float RadiusPixels;
        public double Distance;
    }

    /// <summary>
    /// 天体名ラベルの画面位置。カメラと天体の差を Logical で求めてから倍精度にし、カメラの回転の逆で視点座標へ移して透視投影します。
    /// Game View の Radial（自己中心）は視線の方向を保つ写像なので、方向から求めた画面位置は描画された天体の位置と一致します。
    /// カメラの後ろは非表示、手前の天体の円板に隠れる天体も非表示にします（円板どうしの角距離で判定）。
    /// </summary>
    public static class SolarSystemLabelProjection{
        public static void Project(L.Vector3 cameraPosition,Q cameraRotation,float verticalFovDegrees,float pixelWidth,float pixelHeight,
            SolarSystemCameraController.IBodyState bodies,SolarSystemLabelPlacement[] result){
            if(result==null||result.Length<SolarBodies.Count){throw new ArgumentException("結果の配列が短すぎます。",nameof(result));}
            Q inverse=Q.Inverse(cameraRotation);
            double tanHalf=Math.Tan(verticalFovDegrees*Math.PI/360.0);
            double aspect=pixelWidth/Math.Max(1.0,pixelHeight);
            var directions=new Double3[SolarBodies.Count];
            var angular=new double[SolarBodies.Count];
            foreach(SolarBody body in SolarBodies.All){
                int i=(int)body;
                Double3 world=SolarSystemMath.Difference(bodies.Position(body),cameraPosition);
                double distance=world.Length;
                Double3 view=SolarSystemMath.ToDouble3(inverse*SolarSystemMath.ToVector3(world.Normalized));
                directions[i]=world.Normalized;
                double radius=bodies.Radius(body);
                angular[i]=Math.Asin(Math.Min(1,radius/Math.Max(distance,1)));
                var placement=new SolarSystemLabelPlacement{Distance=distance};
                if(view.Z>1e-6){
                    double ndcX=view.X/view.Z/(tanHalf*aspect);
                    double ndcY=view.Y/view.Z/tanHalf;
                    placement.X=(float)((ndcX*0.5+0.5)*pixelWidth);
                    placement.Y=(float)((0.5-ndcY*0.5)*pixelHeight);
                    placement.RadiusPixels=(float)(Math.Tan(angular[i])/tanHalf*pixelHeight*0.5);
                    placement.Visible=placement.X>=-50&&placement.X<=pixelWidth+50&&placement.Y>=-50&&placement.Y<=pixelHeight+50;
                }
                result[i]=placement;
            }
            // 手前の天体の円板の内側に入る天体は隠します。
            foreach(SolarBody body in SolarBodies.All){
                int i=(int)body;
                if(!result[i].Visible){continue;}
                foreach(SolarBody other in SolarBodies.All){
                    int j=(int)other;
                    if(j==i||result[j].Distance>=result[i].Distance){continue;}
                    double separation=Math.Acos(Math.Clamp(Double3.Dot(directions[i],directions[j]),-1,1));
                    if(separation<angular[j]){result[i].Visible=false;break;}
                }
            }
        }
    }
}
