using System;
using UnityEngine;

namespace VirtualizedGeometry{
    /// <summary>
    /// 画面上の大きさ（画素）の式の正本。VG の選択（cluster の誤差、Cell の大きさ）が、この関数を呼ぶ。
    /// VG の中では同じ意味の式を別の場所に書かない（演算の順序が変わると、float の結果が bit 単位で変わり、選択の境目がずれる）。
    /// VO は VG を参照しないので、<c>Omni.VirtualObject.VirtualObjectSelector</c> に同じ式の写しを持つ。式を変えるときは両方を変える（同じ値になることを試験で確かめる）。
    /// 線形の画素（<see cref="LinearPixels"/>）と角直径の画素（<see cref="AngularDiameterPixels"/>）は同じ尺度ではない（視野角 70° で前者が約 0.87 倍）。閾値を比べるときは、どちらの画素かをそろえる。
    /// </summary>
    public static class VirtualGeometryScreenSize{
        /// <summary>行列の線形部分の列の長さの最大（非一様な拡大で、最も伸びる軸の倍率）。</summary>
        public static float MaximumScale(Matrix4x4 matrix){
            float x=new Vector3(matrix.m00,matrix.m10,matrix.m20).magnitude;
            float y=new Vector3(matrix.m01,matrix.m11,matrix.m21).magnitude;
            float z=new Vector3(matrix.m02,matrix.m12,matrix.m22).magnitude;
            return Mathf.Max(x,Mathf.Max(y,z));
        }

        /// <summary>透視投影の射影の倍率（画素 / 距離 1 あたりの長さ）。縦の視野角は度。長さ L が距離 d で L × 倍率 / d 画素に見える。</summary>
        public static float PerspectiveProjectionScale(float verticalFieldOfViewDegrees,float pixelHeight){
            return 0.5f*pixelHeight/Mathf.Tan(verticalFieldOfViewDegrees*Mathf.Deg2Rad*0.5f);
        }

        /// <summary><see cref="PerspectiveProjectionScale"/> の、視野角をラジアンで受け取る形（VO の選択が使う）。</summary>
        public static float PerspectiveProjectionScaleRadians(float verticalFieldOfViewRadians,float pixelHeight){
            return 0.5f*pixelHeight/Mathf.Tan(0.5f*verticalFieldOfViewRadians);
        }

        /// <summary>正射影の射影の倍率（画素 / 長さ。距離で割らない）。</summary>
        public static float OrthographicProjectionScale(float orthographicSize,float pixelHeight){
            return pixelHeight/(2f*orthographicSize);
        }

        /// <summary>camera の射影の倍率（正射影なら <see cref="OrthographicProjectionScale"/>、それ以外は <see cref="PerspectiveProjectionScale"/>）。</summary>
        public static float ProjectionScale(Camera camera,float pixelHeight){
            if(camera==null){throw new ArgumentNullException(nameof(camera));}
            return camera.orthographic?OrthographicProjectionScale(camera.orthographicSize,pixelHeight):PerspectiveProjectionScale(camera.fieldOfView,pixelHeight);
        }

        /// <summary>長さ length が距離 distance で画面に占める大きさ（画素。小さい角の直線近似 length × projectionScale / distance）。</summary>
        public static float LinearPixels(float length,float distance,float projectionScale){
            return length*projectionScale/distance;
        }

        /// <summary>半径 radius の球が、距離 distance で画面の高さ screenHeight（画素）に占める直径（画素）。見かけの角直径 2 asin(r / d) を、縦の視野角 fovRadians に対する割合にする。</summary>
        public static double AngularDiameterPixels(double radius,double distance,double fovRadians,double screenHeight){
            if(!(distance>0)||!(radius>0)||!(fovRadians>0)||!(screenHeight>0)){return 0;}
            // 近いほど大きく、球の中にいれば 180°
            double angular=distance<=radius?Math.PI:2*Math.Asin(radius/distance);
            return Math.Min(angular,Math.PI)/fovRadians*screenHeight;
        }
    }
}
