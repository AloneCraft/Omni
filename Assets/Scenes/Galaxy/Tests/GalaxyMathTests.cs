using System;
using System.Reflection;
using NUnit.Framework;
using Omni.Core;
using UnityEngine;
using Omni.Galaxy.Editor;

namespace Omni.Galaxy.Tests{
    /// <summary>
    /// カメラ演出の補間・イージングの純関数を検証します。
    /// ショットの端で位置が飛ばないこと（端点の厳密性）が最も重要です。
    /// </summary>
    public class GalaxyMath{
        [Test,Category("Unit")]public void EaseInOutSharp(){
            {
                //端点が厳密に0と1になるテスト。ここがずれるとカット境界で絵が飛ぶ
                Assert.AreEqual(0.0f,Omni.Galaxy.GalaxyMath.EaseInOutSharp(0.0f,6.0f),1e-6f);
                Assert.AreEqual(1.0f,Omni.Galaxy.GalaxyMath.EaseInOutSharp(1.0f,6.0f),1e-6f);
            }
            {
                //中点が0.5になるテスト（シグモイドは中心対称なので）
                Assert.AreEqual(0.5f,Omni.Galaxy.GalaxyMath.EaseInOutSharp(0.5f,6.0f),1e-5f);
            }
            {
                //単調増加であるテスト
                float previous=-1.0f;
                for(int i=0;i<=100;i++){
                    float t=i/100.0f;
                    float value=Omni.Galaxy.GalaxyMath.EaseInOutSharp(t,8.0f);
                    Assert.GreaterOrEqual(value,previous);
                    previous=value;
                }
            }
            {
                //sharpnessが0以下なら等速になるテスト
                Assert.AreEqual(0.3f,Omni.Galaxy.GalaxyMath.EaseInOutSharp(0.3f,0.0f),1e-6f);
                Assert.AreEqual(0.7f,Omni.Galaxy.GalaxyMath.EaseInOutSharp(0.7f,-2.0f),1e-6f);
            }
        }

        [Test,Category("Unit")]public void RemapWithConstantSpeedEdges(){
            {
                //端の等速域ではtがそのまま返るテスト
                Assert.AreEqual(0.05f,Omni.Galaxy.GalaxyMath.RemapWithConstantSpeedEdges(0.05f,0.2f,6.0f),1e-6f);
                Assert.AreEqual(0.95f,Omni.Galaxy.GalaxyMath.RemapWithConstantSpeedEdges(0.95f,0.2f,6.0f),1e-6f);
            }
            {
                //境界で位置が連続につながるテスト。ここが不連続だとカット内で絵が飛ぶ
                const float Edge=0.2f;
                float justInside=Omni.Galaxy.GalaxyMath.RemapWithConstantSpeedEdges(Edge+1e-4f,Edge,6.0f);
                Assert.AreEqual(Edge,justInside,1e-3f);

                float justBefore=Omni.Galaxy.GalaxyMath.RemapWithConstantSpeedEdges(1.0f-Edge-1e-4f,Edge,6.0f);
                Assert.AreEqual(1.0f-Edge,justBefore,1e-3f);
            }
            {
                //edgeFractionが0なら通常のイージングと一致するテスト
                float eased=Omni.Galaxy.GalaxyMath.EaseInOutSharp(0.4f,6.0f);
                Assert.AreEqual(eased,Omni.Galaxy.GalaxyMath.RemapWithConstantSpeedEdges(0.4f,0.0f,6.0f),1e-6f);
            }
        }

        [Test,Category("Unit")]public void LerpDistanceLog2(){
            {
                //端点がrawまで厳密に一致するテスト
                LogicalScalar from=FromFloat(1000.0f);
                LogicalScalar to=FromFloat(1.0e9f);
                Assert.IsTrue(Omni.Galaxy.GalaxyMath.TryLerpDistanceLog2(from,to,0.0f,out LogicalScalar atStart));
                Assert.IsTrue(Omni.Galaxy.GalaxyMath.TryLerpDistanceLog2(from,to,1.0f,out LogicalScalar atEnd));
                Assert.AreEqual(from,atStart);
                Assert.AreEqual(to,atEnd);
            }
            {
                //中点が幾何平均になるテスト。対数空間の等速＝毎秒同じ倍率で近づくこと
                Assert.IsTrue(Omni.Galaxy.GalaxyMath.TryLerpDistanceLog2(FromFloat(100.0f),FromFloat(10000.0f),0.5f,out LogicalScalar mid));
                Assert.AreEqual(1000.0f,ToFloat(mid),1e-3f);
            }
            {
                //0や負の距離では線形補間へ退避するテスト（0除算やNaNを出さない）
                Assert.IsTrue(Omni.Galaxy.GalaxyMath.TryLerpDistanceLog2(LogicalScalar.Zero,FromFloat(100.0f),0.5f,out LogicalScalar value));
                Assert.AreEqual(50.0f,ToFloat(value),1e-3f);
            }
        }
        [Test,Category("Unit")]public void LerpAngleDegrees(){
            {
                //0度から350度へは-10度側の最短経路を通るテスト
                float value=Omni.Galaxy.GalaxyMath.LerpAngleDegrees(0.0f,350.0f,0.5f);
                Assert.AreEqual(-5.0f,value,1e-4f);
            }
            {
                //通常の範囲は素直に補間されるテスト
                Assert.AreEqual(45.0f,Omni.Galaxy.GalaxyMath.LerpAngleDegrees(0.0f,90.0f,0.5f),1e-4f);
            }
        }

        [Test,Category("Unit")]public void DirectionFromYawPitch(){
            {
                //yaw=0,pitch=0でZ+方向を向くテスト
                Assert.IsTrue(Omni.Galaxy.GalaxyMath.TryDirectionFromYawPitch(0.0f,0.0f,out LogicalVector3 direction));
                Assert.AreEqual(0.0f,ToFloat(direction.X),1e-5f);
                Assert.AreEqual(0.0f,ToFloat(direction.Y),1e-5f);
                Assert.AreEqual(1.0f,ToFloat(direction.Z),1e-5f);
            }
            {
                //常に単位ベクトルであるテスト
                for(int i=0;i<36;i++){
                    Assert.IsTrue(Omni.Galaxy.GalaxyMath.TryDirectionFromYawPitch(i*10.0f,i*2.0f-30.0f,out LogicalVector3 direction));
                    Assert.IsTrue(LogicalVector3.TryLength(direction,out LogicalScalar length));
                    Assert.AreEqual(1.0f,ToFloat(length),1e-4f);
                }
            }
            {
                //極付近でもNaNにならずClampされるテスト
                Assert.IsTrue(Omni.Galaxy.GalaxyMath.TryDirectionFromYawPitch(0.0f,120.0f,out LogicalVector3 up));
                Assert.IsTrue(up.TryToFloat3(out Unity.Mathematics.float3 boundaryUp));
                Assert.IsFalse(float.IsNaN(boundaryUp.x)||float.IsNaN(boundaryUp.y)||float.IsNaN(boundaryUp.z));
            }
        }

        [Test,Category("Unit")]public void TryDirectionFromYawPitch_UsesLogicalVector(){
            Assert.IsTrue(Omni.Galaxy.GalaxyMath.TryDirectionFromYawPitch(37.0f,-21.0f,out LogicalVector3 direction));
            Assert.IsTrue(LogicalVector3.TryLength(direction,out LogicalScalar length));
            Assert.AreEqual(1.0f,ToFloat(length),1e-5f);
        }

        [Test,Category("Unit")]public void FadeAlpha(){
            {
                //フェードインの途中は0と1の間になるテスト
                Assert.AreEqual(0.0f,Omni.Galaxy.GalaxyMath.FadeAlpha(0.0f,10.0f,1.0f,1.0f),1e-6f);
                Assert.AreEqual(0.5f,Omni.Galaxy.GalaxyMath.FadeAlpha(0.5f,10.0f,1.0f,1.0f),1e-6f);
                Assert.AreEqual(1.0f,Omni.Galaxy.GalaxyMath.FadeAlpha(1.0f,10.0f,1.0f,1.0f),1e-6f);
            }
            {
                //中盤は全開のテスト
                Assert.AreEqual(1.0f,Omni.Galaxy.GalaxyMath.FadeAlpha(5.0f,10.0f,1.0f,1.0f),1e-6f);
            }
            {
                //フェードアウトの途中と終端のテスト
                Assert.AreEqual(0.5f,Omni.Galaxy.GalaxyMath.FadeAlpha(9.5f,10.0f,1.0f,1.0f),1e-6f);
                Assert.AreEqual(0.0f,Omni.Galaxy.GalaxyMath.FadeAlpha(10.0f,10.0f,1.0f,1.0f),1e-6f);
            }
            {
                //区間外は0のテスト
                Assert.AreEqual(0.0f,Omni.Galaxy.GalaxyMath.FadeAlpha(-1.0f,10.0f,1.0f,1.0f),1e-6f);
                Assert.AreEqual(0.0f,Omni.Galaxy.GalaxyMath.FadeAlpha(11.0f,10.0f,1.0f,1.0f),1e-6f);
            }
            {
                //尺が0なら0を返すテスト（0除算しない）
                Assert.AreEqual(0.0f,Omni.Galaxy.GalaxyMath.FadeAlpha(0.0f,0.0f,1.0f,1.0f),1e-6f);
            }
        }
        [Test,Category("EditMode")]public void GalaxyStillCapture_RestoresRawRotationAfterCaptureEvaluation(){
            var target=new GameObject("GalaxyStillCaptureRawPoseTest");
            try{
                LogicalTransform logical=target.AddComponent<LogicalTransform>();
                logical.LocalPosition=new LogicalVector3(FromFloat(123.25f),FromFloat(-45.5f),FromFloat(0.125f));
                logical.LocalRotation=QuaternionToLogical(Quaternion.Euler(17.0f,-31.0f,9.0f));
                logical.LocalScale=new LogicalVector3(FromFloat(1.25f),FromFloat(0.75f),FromFloat(2.5f));
                logical.SyncUnityTransform();

                // 浮動小数の再正規化で失われやすい最下位bitを、既存の正規化済みrawへ加えます。
                // スコープがLocalRotation setterで戻す実装だと、このbitは保持できません。
                ulong[] rotationX=GetSerializedRaw(logical,"m_RotationX");
                rotationX[0]^=1UL;
                ulong[] beforePositionX=CloneRaw(logical,"m_PositionX");
                ulong[] beforeRotationX=CloneRaw(logical,"m_RotationX");
                ulong[] beforeScaleX=CloneRaw(logical,"m_ScaleX");

                Assert.IsTrue(target.activeSelf);
                using(GalaxyStillCapture.CaptureLogicalPosesForTesting(logical)){
                    logical.LocalPosition=new LogicalVector3(FromFloat(-900.0f),FromFloat(800.0f),FromFloat(-700.0f));
                    logical.LocalRotation=QuaternionToLogical(Quaternion.Euler(-70.0f,45.0f,120.0f));
                    logical.LocalScale=new LogicalVector3(FromFloat(3.0f),FromFloat(4.0f),FromFloat(5.0f));
                    logical.SyncUnityTransform();
                    target.SetActive(false);
                }

                CollectionAssert.AreEqual(beforePositionX,GetSerializedRaw(logical,"m_PositionX"));
                CollectionAssert.AreEqual(beforeRotationX,GetSerializedRaw(logical,"m_RotationX"));
                CollectionAssert.AreEqual(beforeScaleX,GetSerializedRaw(logical,"m_ScaleX"));
                Assert.IsTrue(target.activeSelf);
            }finally{
                UnityEngine.Object.DestroyImmediate(target);
            }
        }

        private static LogicalQuaternion QuaternionToLogical(Quaternion value){
            Assert.IsTrue(LogicalQuaternion.TryFromFloat4(value.x,value.y,value.z,value.w,out LogicalQuaternion result));
            return result;
        }

        private static ulong[] CloneRaw(LogicalTransform logical,string fieldName){
            ulong[] raw=GetSerializedRaw(logical,fieldName);
            var copy=new ulong[raw.Length];
            Array.Copy(raw,copy,raw.Length);
            return copy;
        }

        private static ulong[] GetSerializedRaw(LogicalTransform logical,string fieldName){
            FieldInfo field=typeof(LogicalTransform).GetField(fieldName,BindingFlags.Instance|BindingFlags.NonPublic);
            Assert.IsNotNull(field,$"raw field was not found: {fieldName}");
            ulong[] raw=field.GetValue(logical) as ulong[];
            Assert.IsNotNull(raw,$"raw field was null: {fieldName}");
            return raw;
        }

        private static LogicalScalar FromFloat(float value){
            Assert.IsTrue(LogicalScalar.TryFromFloat(value,out LogicalScalar result));
            return result;
        }

        private static float ToFloat(in LogicalScalar value){
            Assert.IsTrue(value.TryToFloat(out float result));
            return result;
        }
    }
}
