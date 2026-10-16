using System;

namespace Omni.Asteria{
    /// <summary>
    /// 自由カメラの決まった視点（M3 の空中通路。設計書 AsteriaCityGeneration.md の VIEW-1: 名所の塔の空中通路からスパイアへの視線）。
    /// 名所の塔（寸法表 landmarks.heroTower）と双子の塔をつなぐ通路（AsteriaLandmarkModel.HeroTowers）の真ん中に立ち、スパイアの中ほどの高さを見る。
    /// 位置は倍精度の天体座標（惑星の中心から。地面は高さ源の値）、向きは方位（北 0・東 90）と仰角（上向きが正）。
    /// </summary>
    public readonly struct AsteriaViewpoint{
        /// <summary>目の位置（天体座標、m）。</summary>
        public readonly double X,Y,Z;
        /// <summary>方位（ラジアン、北 0・東 90）と仰角（ラジアン、上向きが正）。</summary>
        public readonly double Yaw,Pitch;
        /// <summary>視点の名前。</summary>
        public readonly string Name;
        public AsteriaViewpoint(string name,double x,double y,double z,double yaw,double pitch){
            this.Name=name;this.X=x;this.Y=y;this.Z=z;this.Yaw=yaw;this.Pitch=pitch;
        }
    }

    public static class AsteriaViewpoints{
        /// <summary>通路に立つときの目の高さ（通路の床から、m）。</summary>
        public const double EyeAboveDeck=1.7;

        /// <summary>空中通路の数（寸法表 heroTower.walkwayAltitudes）。</summary>
        public static int WalkwayCount(AsteriaWorld world)=>world.Node("landmarks","heroTower").Numbers("walkwayAltitudes").Length;

        /// <summary>
        /// index 番目の空中通路の真ん中の視点（床の上 EyeAboveDeck）。通路は主塔の東（局所 +X）へ伸び、通路の高さは名所の塔の地面から。
        /// 最も高い通路（最後の index）はスパイアの中ほどの高さ（mainHeight の半分）を向く（スパイアは主塔の西南西にあり、低い通路からは主塔に遮られる
        /// が、主塔が細くなる高さ 1,600 m の通路なら主塔の脇に尖塔が見える）。それより低い通路は、主塔に遮られないよう北の街並みを向く
        /// （方位 0、わずかに下。2026-10-15 の決定: 寸法表の塔の配置は変えない）。
        /// </summary>
        public static AsteriaViewpoint Walkway(AsteriaWorld world,AsteriaLayout layout,AsteriaHeightSource height,int index){
            AsteriaNode ht=world.Node("landmarks","heroTower");
            double[] altitudes=ht.Numbers("walkwayAltitudes");
            if(index<0||index>=altitudes.Length){throw new ArgumentOutOfRangeException(nameof(index));}
            double[] footprint=ht.Numbers("footprint");
            AsteriaNode twin=ht.Child("twin");
            double[] offset=twin.Numbers("offset"),twinFootprint=twin.Numbers("footprint");
            // 通路は主塔の東の面から双子の塔の西の面まで（AsteriaLandmarkModel.HeroTowers と同じ式）
            double mid=(footprint[0]/2+(offset[0]-twinFootprint[0]/2))/2;
            AsteriaFrames.BodyFromLatLon(ht.Number("latitudeDeg"),ht.Number("longitudeDeg"),out double ux,out double uy,out double uz);
            AsteriaFreeCameraModel.Basis(ux,uy,uz,out double ex,out double ey,out double ez,out _,out _,out _);
            double radius=layout.Radius;
            // 主塔の地面の高さ（名所の区域は均してあるので、中心の高さで足りる）に、通路の高さと目の高さを足す
            double ground=height.SampleHeightMeters(new Omni.PlanetSurface.SurfaceVector(ux,uy,uz),0);
            double r=radius+ground;
            double px=ux*r+ex*mid,py=uy*r+ey*mid,pz=uz*r+ez*mid;
            double length=Math.Sqrt(px*px+py*py+pz*pz);
            double eye=altitudes[index]+EyeAboveDeck;
            double dx=px/length,dy=py/length,dz=pz/length;
            double ex2=dx*(r+eye),ey2=dy*(r+eye),ez2=dz*(r+eye);
            // スパイアの中ほど
            AsteriaNode cs=world.Node("landmarks","centralSpire");
            AsteriaFrames.BodyFromLatLon(cs.Number("latitudeDeg"),cs.Number("longitudeDeg"),out double sx,out double sy,out double sz);
            double sr=radius+height.SampleHeightMeters(new Omni.PlanetSurface.SurfaceVector(sx,sy,sz),0)+cs.Number("mainHeight")*0.5;
            double tx=sx*sr-ex2,ty=sy*sr-ey2,tz=sz*sr-ez2;
            AsteriaFreeCameraModel.Basis(dx,dy,dz,out double e1,out double e2,out double e3,out double n1,out double n2,out double n3);
            double east=tx*e1+ty*e2+tz*e3,north=tx*n1+ty*n2+tz*n3,up=tx*dx+ty*dy+tz*dz;
            double horizontal=Math.Sqrt(east*east+north*north);
            if(index<altitudes.Length-1){
                // 低い通路: 北の街並み（主塔の北の発着台の方）を、わずかに見下ろして見る
                return new AsteriaViewpoint("walkway"+index+"-city",ex2,ey2,ez2,0,-3*Math.PI/180);
            }
            return new AsteriaViewpoint("walkway"+index+"-spire",ex2,ey2,ez2,Math.Atan2(east,north),Math.Atan2(up,horizontal));
        }
    }
}
