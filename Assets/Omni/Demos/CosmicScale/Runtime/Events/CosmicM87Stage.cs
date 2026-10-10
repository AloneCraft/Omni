using System;
using UnityEngine;
using L=Omni.Logical;

namespace Omni.CosmicScale{
    /// <summary>
    /// 場面 11「M87 のジェット」の進め役。楕円銀河（CosmicScale の巨大楕円銀河の体積を M87 の大きさにしたもの）の中心の光点（ブラックホールとその近く）から、
    /// 相対論的ジェット（CosmicBlackHole の mode 2、手前へ向かう側をビーミングで明るく）が伸びます。ジェットの軸は視線から <see cref="ViewAngle"/> 傾き、
    /// 光の塊（光点で強調）は光速の <see cref="KnotBeta"/> 倍で進みます。光の届く時間が縮むので、塊はジェットに沿って光速の 1/(1 − β cos θ) 倍、
    /// 空に投影して β sin θ / (1 − β cos θ) 倍（約 5.9 倍）で動いて見えます（見かけの超光速運動）。カメラは地球に近い向きから見るので、画面でもその速さで動きます。
    /// 塊の位置は見かけの速さで動かし（地球で見える位置）、ラベルに見かけの速さを出します。
    /// </summary>
    public sealed class CosmicM87Stage:CosmicEventStage{
        /// <summary>塊の速さ（光速比）と、ジェットの軸と視線の角（rad）。</summary>
        public const double KnotBeta=0.99,ViewAngle=15*Math.PI/180;
        public const double LightYear=CosmicEventsScript.LightYear;
        /// <summary>空に投影したジェットの長さ（光年、約 5000 光年）と、ジェットの本当の長さ（m）。</summary>
        public const double ProjectedLength=5000;
        public static double TrueLength=>ProjectedLength/Math.Sin(ViewAngle)*LightYear;
        /// <summary>塊の出発点（ジェットに沿った距離、m）と、繰り返す区間の長さ（m）。</summary>
        public const double KnotStart=200*LightYear,KnotSpan=3000*LightYear;

        [SerializeField]private L.Transform m_Knot;
        [SerializeField]private int m_KnotBody=32,m_CoreBody=31,m_GalaxyBody=30;
        [SerializeField]private double m_GalaxyRadius=6e20;
        /// <summary>ジェットの軸（場面の根の軸、単位ベクトル。Scene の生成器が物体の向きと同じに入れる）。</summary>
        [SerializeField]private Vector3 m_Axis=Vector3.up;

        public void Configure(L.Transform knot,int knotBody,int coreBody,int galaxyBody,double galaxyRadius,Vector3 axis){
            this.m_Knot=knot;this.m_KnotBody=knotBody;this.m_CoreBody=coreBody;this.m_GalaxyBody=galaxyBody;this.m_GalaxyRadius=galaxyRadius;this.m_Axis=axis;
        }

        /// <summary>ジェットに沿った見かけの速さ（光速比）と、空に投影した見かけの速さ（光速比）。</summary>
        public static double ApparentAlongJet=>KnotBeta/(1-KnotBeta*Math.Cos(ViewAngle));
        public static double ApparentOnSky=>KnotBeta*Math.Sin(ViewAngle)/(1-KnotBeta*Math.Cos(ViewAngle));

        public override void ApplyEvent(CosmicEventContext c){
            double t=c.EventTime+c.EditSeconds*CosmicEventsScript.Rate(c.Scene,0);
            // シェーダーの時間は年（ジェットの模様の流れの速さは「単位 / 年」で材質に入れる）。
            c.ShaderSeconds=t/CosmicEventsScript.Year;
            double along=KnotStart+(ApparentAlongJet*CosmicBinaryBlackHoleStage.SpeedOfLight*t)%KnotSpan;
            var axis=new CosmicVector(this.m_Axis.x,this.m_Axis.y,this.m_Axis.z).Normalized;
            CosmicVector knot=axis*along;
            if(this.m_Knot!=null&&Application.isPlaying){this.m_Knot.LocalPosition=CosmicMath.Vector(knot);this.m_Knot.SyncUnityTransform();}
            if(this.m_KnotBody>=0&&this.m_KnotBody<c.BodyState.Length){c.BodyState[this.m_KnotBody]=new Vector4(1,1,0,1);}
            // 銀河の体積はカメラが中心へ寄るほど薄くします（中では画面全体が霧になるため）。中心の光点はいつも出します。
            double distance=c.Director!=null?c.Director.CameraDistance:this.m_GalaxyRadius;
            double outside=CosmicMath.SmoothStep(0.02*this.m_GalaxyRadius,0.4*this.m_GalaxyRadius,distance);
            if(this.m_GalaxyBody>=0&&this.m_GalaxyBody<c.BodyState.Length){c.BodyState[this.m_GalaxyBody]=new Vector4((float)(0.25+0.75*outside),1,0,0);}
            if(this.m_CoreBody>=0&&this.m_CoreBody<c.BodyState.Length){c.BodyState[this.m_CoreBody]=new Vector4(1,1,0,1);}
            string text=CosmicEventsStrings.Format("ev.m87.knot",ApparentOnSky.ToString("0.0",System.Globalization.CultureInfo.InvariantCulture));
            c.Labels.Add(new CosmicEventLabel(knot,text,30*LightYear));
        }
    }
}
