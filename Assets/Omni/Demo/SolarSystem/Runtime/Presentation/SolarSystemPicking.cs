using System;
using Omni.SolarSystem.Ephemeris;
using L=Omni.Logical;
using Q=UnityEngine.Quaternion;

namespace Omni.SolarSystem{
    public enum SolarPickKind{
        /// <summary>天体に当たった。</summary>
        Hit,
        /// <summary>画面の上で何も無い所を指した（空クリック）。</summary>
        Miss,
        /// <summary>判定できない（UI がポインタを覆っている、画面の外、カメラが無効）。Miss と区別し、選択を変えません。</summary>
        Unavailable,
    }

    public readonly struct SolarPickResult{
        public readonly SolarPickKind Kind;
        public readonly SolarBody Body;
        public SolarPickResult(SolarPickKind kind,SolarBody body){this.Kind=kind;this.Body=body;}
        public static SolarPickResult Unavailable=>new SolarPickResult(SolarPickKind.Unavailable,SolarBody.Sun);
    }

    /// <summary>
    /// クリックした画素から天体を選ぶ純粋な計算。天体の中心の画面位置（ラベルと同じ投影）を中心に、見かけの半径（最小 <see cref="MinimumRadiusPixels"/> 画素）の
    /// 円板の内側を指していれば当たりとし、複数なら手前（カメラに近い）を優先します。実寸では遠い天体は画素より小さいので、最小半径で選びやすくします。
    /// </summary>
    public static class SolarSystemPicking{
        public const float MinimumRadiusPixels=14;

        /// <param name="pointerPixel">画素座標（左上原点、y は下向き、カメラの描画領域の中）。</param>
        /// <param name="blockedByUi">UI Toolkit のパネルがポインタを覆っているとき true。</param>
        public static SolarPickResult Pick(L.Vector3 cameraPosition,Q cameraRotation,float verticalFovDegrees,float pixelWidth,float pixelHeight,
            SolarSystemCameraController.IBodyState bodies,float pointerX,float pointerY,bool blockedByUi){
            if(blockedByUi||!(pixelWidth>0)||!(pixelHeight>0)||float.IsNaN(pointerX)||float.IsNaN(pointerY)){return SolarPickResult.Unavailable;}
            if(pointerX<0||pointerY<0||pointerX>pixelWidth||pointerY>pixelHeight){return SolarPickResult.Unavailable;}
            var placements=new SolarSystemLabelPlacement[SolarBodies.Count];
            SolarSystemLabelProjection.Project(cameraPosition,cameraRotation,verticalFovDegrees,pixelWidth,pixelHeight,bodies,placements);
            return Pick(placements,pointerX,pointerY);
        }

        /// <summary>配置済みの天体（<see cref="SolarSystemLabelProjection.Project"/> の結果）から選びます。</summary>
        public static SolarPickResult Pick(SolarSystemLabelPlacement[] placements,float pointerX,float pointerY){
            bool found=false;SolarBody best=SolarBody.Sun;double bestDistance=double.PositiveInfinity;
            foreach(SolarBody body in SolarBodies.All){
                SolarSystemLabelPlacement placement=placements[(int)body];
                if(!placement.Visible){continue;}
                float radius=Math.Max(placement.RadiusPixels,MinimumRadiusPixels);
                float dx=pointerX-placement.X,dy=pointerY-placement.Y;
                if(dx*dx+dy*dy>radius*radius){continue;}
                if(placement.Distance<bestDistance){bestDistance=placement.Distance;best=body;found=true;}
            }
            return found?new SolarPickResult(SolarPickKind.Hit,best):new SolarPickResult(SolarPickKind.Miss,SolarBody.Sun);
        }
    }
}
