using System.Collections.Generic;
using UnityEngine;

namespace Omni.CosmicScale{
    /// <summary>場面の進め役が HUD へ出すラベル（場面の根からの相対位置 m、文言、目印の円の半径 m）。</summary>
    public struct CosmicEventLabel{
        public CosmicVector Offset;
        public string Text;
        public double Radius;
        public CosmicEventLabel(CosmicVector offset,string text,double radius){this.Offset=offset;this.Text=text;this.Radius=radius;}
    }

    /// <summary>今のフレームの場面の状態（<see cref="CosmicEventsDirector"/> が作り、場面の進め役へ渡します）と、進め役が書く出力。</summary>
    public sealed class CosmicEventContext{
        /// <summary>場面の番号（CosmicEventsScript.Scenes の順）、場面の進み（0..1）、場面の始めからのイベントの秒、時計の倍率、場面の始めからの実時間の秒。</summary>
        public int Scene;
        public double Progress,EventTime,Rate,SceneSeconds;
        /// <summary>Edit Mode で Editor が進めた秒（Play 中は 0）。場面の時間が止まっている Edit Mode でも、回転などをこれで動かします。</summary>
        public double EditSeconds;
        public bool Playing;
        /// <summary>出力: シェーダーの時間（_CosmicTime.x、秒）。既定は実時間の経過（Director が入れる）。</summary>
        public double ShaderSeconds;
        /// <summary>出力: 露出の追加（EV、Post Process の postExposure に足す）。</summary>
        public double ExposureEv;
        /// <summary>出力: 本体の状態（_CosmicState、x = 表示の重み、y = 発光の倍率）。添字は材質の _CosmicBody.x。既定はすべて (1, 1, 0, 0)。</summary>
        public Vector4[] BodyState;
        /// <summary>出力: HUD のラベル（毎フレーム空にしてから進め役が足す。HUD は最大 <see cref="CosmicEventsHud.LabelCount"/> 個まで出す）。</summary>
        public readonly List<CosmicEventLabel> Labels=new List<CosmicEventLabel>();
        public CosmicEventsDirector Director;
    }

    /// <summary>
    /// 場面の見た目の進め役（場面の根に付ける）。<see cref="CosmicEventsDirector"/> が今の場面のものだけを毎フレーム呼びます（Edit Mode でも）。
    /// 場面の物体は Scene の生成器（CosmicEventsSceneBuilder）が作り、進め役はその Logical 姿勢・材質の状態・音を、場面の進みとイベントの時刻から決めます。
    /// </summary>
    public abstract class CosmicEventStage:MonoBehaviour{
        /// <summary>主役の位置（場面の根からの相対、m）。カメラはこの点のまわりを回ります。</summary>
        public virtual CosmicVector Focus=>CosmicVector.Zero;
        /// <summary>場面へ入ったとき（音の状態を戻すなど）。</summary>
        public virtual void Enter(CosmicEventContext context){}
        /// <summary>場面から出たとき（鳴り続ける音を止めるなど）。</summary>
        public virtual void Exit(CosmicEventContext context){}
        public abstract void ApplyEvent(CosmicEventContext context);
    }
}
