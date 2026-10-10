using System;
using UnityEngine;
using L=Omni.Logical;

namespace Omni.CosmicScale{
    /// <summary>
    /// 進め役が共通に使う小さな関数（状態の書き込み、Logical 姿勢の移動・大きさ、閃光の形）。
    /// 状態の添字は場面ごとに使い回します（Director が毎フレーム全部を (1, 1, 0, 0) に戻してから、今の場面の進め役だけが書くため）。
    /// </summary>
    public static class CosmicEventKit{
        /// <summary>場面 5 以降の進め役が使う状態の添字の始まり（53〜63）。</summary>
        public const int FirstSharedBody=53;

        public static void Set(CosmicEventContext c,int index,Vector4 value){if(index>=0&&index<c.BodyState.Length){c.BodyState[index]=value;}}
        /// <summary>表示の重み（x）と発光の倍率（y）。</summary>
        public static void Body(CosmicEventContext c,int index,double fade,double emission=1){Set(c,index,new Vector4((float)fade,(float)emission,0,0));}
        /// <summary>磁力線（Marks、種類 4）の表示の重み・発光の倍率・ねじれ角（rad。状態の z、磁軸まわりに緯度の向きへ比例して回す）。</summary>
        public static void FieldLines(CosmicEventContext c,int index,double fade,double emission,double twist){Set(c,index,new Vector4((float)fade,(float)emission,(float)twist,0));}
        /// <summary>光点（CosmicPointGlow）の重み（w）。</summary>
        public static void Glow(CosmicEventContext c,int index,double weight){Set(c,index,new Vector4(1,1,0,(float)Math.Max(weight,0)));}

        /// <summary>姿勢の位置と直径（m、一様）を書きます（Play 中だけ。Edit Mode では Scene に保存した姿勢のまま）。</summary>
        public static void Place(L.Transform pose,CosmicVector position,double diameter){
            if(pose==null||!Application.isPlaying){return;}
            pose.LocalPosition=CosmicMath.Vector(position);
            L.Scalar s=CosmicMath.Number(Math.Max(diameter,1));
            pose.LocalScale=new L.Vector3(s,s,s);
            pose.SyncUnityTransform();
        }
        public static void Move(L.Transform pose,CosmicVector position){
            if(pose==null||!Application.isPlaying){return;}
            pose.LocalPosition=CosmicMath.Vector(position);pose.SyncUnityTransform();
        }

        /// <summary>閃光の形: <paramref name="at"/> で立ち上がり（<paramref name="rise"/>）、その後 <paramref name="decay"/> で指数的に消えます（単位は呼び出し側でそろえる）。</summary>
        public static double Flash(double x,double at,double rise,double decay){
            double s=x-at;
            if(s<=0){return 0;}
            return CosmicMath.SmoothStep(0,rise,s)*Math.Exp(-Math.Max(s-rise,0)/decay);
        }
        /// <summary><paramref name="a"/>〜<paramref name="b"/> で 0 → 1、<paramref name="c"/>〜<paramref name="d"/> で 1 → 0。</summary>
        public static double Window(double x,double a,double b,double c,double d)=>CosmicMath.SmoothStep(a,b,x)*(1-CosmicMath.SmoothStep(c,d,x));
        public static CosmicVector Lerp(CosmicVector a,CosmicVector b,double t)=>a+(b-a)*t;
    }
}
