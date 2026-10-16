using System;
using UnityEngine;

namespace Omni.Asteria{
    /// <summary>
    /// 近景の区画を作る範囲を、視野角と画面の高さに合わせる倍率（Virtual Object の不変条件 1: 表現の切替は距離の m ではなく画素で決める）。
    /// 近景の範囲の定数（峡谷の段 60 km、都市 14 km など）は、視野角 70°・画面の高さ 1080 画素を基準にした値で、
    /// 倍率は同じ大きさの対象が同じ画素に見える距離の比（VirtualObjectSelector.DistanceForPixels。小さい角では h / fov に比例）。
    /// 視野が狭い・画面が高い（対象が大きく見える）ほど遠くまで作り、広い・低いほど近くだけにする。極端な値で区画が爆発しないよう 0.5〜1.5 倍に収める。
    /// </summary>
    public static class AsteriaViewScale{
        public const double ReferenceFovDegrees=70,ReferenceScreenHeight=1080,MinimumFactor=0.5,MaximumFactor=1.5;

        /// <summary>0 より大きければ、画面の高さ（画素）としてカメラの値の代わりに使う（撮影の自動化が、撮影の解像度で範囲を決めるため）。</summary>
        public static double ScreenHeightOverride{get;set;}

        /// <summary>範囲の倍率。視野角（度）か画面の高さが無効なら 1。</summary>
        public static double Factor(double fovDegrees,double screenHeight){
            if(!(fovDegrees>0)||!(fovDegrees<180)||!(screenHeight>0)){return 1;}
            double distance=VirtualObject.VirtualObjectSelector.DistanceForPixels(1,1,fovDegrees*Math.PI/180,screenHeight);
            double reference=VirtualObject.VirtualObjectSelector.DistanceForPixels(1,1,ReferenceFovDegrees*Math.PI/180,ReferenceScreenHeight);
            return Math.Clamp(distance/reference,MinimumFactor,MaximumFactor);
        }

        /// <summary>カメラ（と ScreenHeightOverride）から求めた範囲の倍率。カメラが無ければ 1。</summary>
        public static double Factor(Camera camera){
            if(camera==null){return 1;}
            return Factor(camera.fieldOfView,ScreenHeight(camera));
        }

        /// <summary>画面の高さ（画素）。ScreenHeightOverride があればそれ、なければカメラの値。</summary>
        public static double ScreenHeight(Camera camera){
            if(ScreenHeightOverride>0){return ScreenHeightOverride;}
            return camera!=null?camera.pixelHeight:0;
        }
    }
}
