using System.Collections.Generic;
using NUnit.Framework;
using Omni;
using Omni.Core;
using UnityEngine;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// Unityの巨大Transform／巨大AABBを使わずに判定する物理安全域の回帰テストです。
    /// </summary>
    [TestFixture]
    public sealed class LogicalPhysicalSafetyTests
    {
        private readonly List<GameObject> m_CreatedObjects=new();

        [TearDown]
        public void TearDown()
        {
            LogicalRenderProxyRegistry.RestoreAll();
            LogicalPhysicalSafety.ResetDefaults();
            for(int i=this.m_CreatedObjects.Count-1;i>=0;i--)
            {
                if(this.m_CreatedObjects[i]!=null)
                {
                    Object.DestroyImmediate(this.m_CreatedObjects[i]);
                }
            }

            this.m_CreatedObjects.Clear();
        }

        [Test]
        public void TransformOnly_AabbInsideLimit_UsesStandardPath()
        {
            GameObject target=this.CreateTransformOnly("Safety inside");
            target.transform.position=new Vector3(9998.0f,0.0f,0.0f);
            target.transform.localScale=Vector3.one;

            Assert.That(LogicalRenderPose.TryResolve(target.transform,out LogicalRenderPose pose),Is.True);
            LogicalPhysicalSafetyResult result=LogicalPhysicalSafety.Evaluate(
                in pose,new Bounds(Vector3.zero,Vector3.one*2.0f));

            Assert.That(result.IsSafe,Is.True,result.Reason);
            Assert.That(result.Maximum.x,Is.EqualTo(9999.0f).Within(1.0e-6f));
            Assert.That(target.GetComponent<LogicalTransform>(),Is.Null);
        }

        [Test]
        public void TransformOnly_AabbBeyondLimit_ImmediatelyUsesProxyPath()
        {
            GameObject target=this.CreateTransformOnly("Safety outside");
            target.transform.position=new Vector3(10000.01f,0.0f,0.0f);

            Assert.That(LogicalRenderPose.TryResolve(target.transform,out LogicalRenderPose pose),Is.True);
            LogicalPhysicalSafetyResult result=LogicalPhysicalSafety.Evaluate(
                in pose,new Bounds(Vector3.zero,Vector3.one));

            Assert.That(result.IsSafe,Is.False);
            StringAssert.Contains("10000",result.Reason);
        }

        [Test]
        public void RotatedNonUniformScale_UsesWholeTransformedAabb()
        {
            GameObject target=this.CreateTransformOnly("Safety rotated");
            target.transform.position=new Vector3(9998.0f,0.0f,0.0f);
            target.transform.rotation=Quaternion.Euler(0.0f,0.0f,45.0f);
            target.transform.localScale=new Vector3(6.0f,2.0f,1.0f);

            Assert.That(LogicalRenderPose.TryResolve(target.transform,out LogicalRenderPose pose),Is.True);
            LogicalPhysicalSafetyResult result=LogicalPhysicalSafety.Evaluate(
                in pose,new Bounds(Vector3.zero,Vector3.one));

            Assert.That(result.IsSafe,Is.False,
                "回転した非一様Scaleの全AABBが安全域外へ出ることを見落としています。");
            Assert.That(
                result.LogicalBounds.TryGetMaximum(
                    out LogicalPosition3 maximum),
                Is.True);
            Assert.That(
                LogicalScalar.TryFromFloat(
                    LogicalPhysicalSafety.Limit,
                    out LogicalScalar limit),
                Is.True);
            Assert.That(maximum.Value.X,Is.GreaterThan(limit));
        }

        [Test]
        public void ForceProxy_HasNoHysteresisAndResetsToAuto()
        {
            GameObject target=this.CreateTransformOnly("Safety force proxy");
            Assert.That(LogicalRenderPose.TryResolve(target.transform,out LogicalRenderPose pose),Is.True);
            Bounds localBounds=new Bounds(Vector3.zero,Vector3.one);

            LogicalPhysicalSafety.Mode=LogicalPhysicalSafetyMode.ForceProxy;
            Assert.That(LogicalPhysicalSafety.Evaluate(in pose,in localBounds).IsSafe,Is.False);

            LogicalPhysicalSafety.Mode=LogicalPhysicalSafetyMode.Auto;
            Assert.That(LogicalPhysicalSafety.Evaluate(in pose,in localBounds).IsSafe,Is.True,
                "強制解除直後に状態が残ってはいけません。");
        }

        [Test]
        public void LogicalTransform_HugePosition_KeepsLogicalPoseAndUsesProxyPath()
        {
            GameObject target=this.CreateTransformOnly("Safety logical huge");
            LogicalTransform logical=target.AddComponent<LogicalTransform>();
            Assert.That(LogicalScalar.TryParse(
                "950737950171172051122527404033.5",out LogicalScalar huge),Is.True);
            Assert.That(LogicalScalar.TryFromFloat(2.0f,out LogicalScalar two),Is.True);
            logical.LocalPosition=new LogicalVector3(
                huge,LogicalScalar.Zero,LogicalScalar.Zero);
            logical.LocalScale=new LogicalVector3(
                two,two,two);

            Assert.That(LogicalRenderPose.TryResolve(target.transform,out LogicalRenderPose pose),Is.True);
            Assert.That(pose.PrecisionGuaranteed,Is.True);
            LogicalPhysicalSafetyResult result=LogicalPhysicalSafety.Evaluate(
                in pose,new Bounds(Vector3.zero,Vector3.one));

            Assert.That(result.IsSafe,Is.False);
            Assert.That(result.LogicalBounds.Center.Value.X,Is.EqualTo(huge));
            Assert.That(float.IsFinite(target.transform.position.x),Is.True,
                "巨大論理値をUnity Transformへ書き込んではいけません。");
        }

        [Test]
        public void LogicalTransform_ZeroScale_FailsResolutionInsteadOfClaimingSafe()
        {
            // ゼロスケールは固定小数点レイヤが「有効値」として意図的に通すため、以前は
            // ゼロ行列の基底が PrecisionGuaranteed=true を名乗って解決成功していました。
            // その結果 worldExtents=0 → min=max=(0,0,0) → 「安全域内」と誤判定され、
            // 安全域外の巨大オブジェクトが中立化されたUnity Transform（原点・スケール1）の
            // まま素の経路で描かれます（実機で「原点付近の極小球」として観測）。
            GameObject target=this.CreateTransformOnly("Safety degenerate basis");
            LogicalTransform logical=target.AddComponent<LogicalTransform>();
            Assert.That(LogicalScalar.TryFromFloat(12287.5f,out LogicalScalar farAway),Is.True);
            logical.LocalPosition=new LogicalVector3(
                LogicalScalar.Zero,LogicalScalar.Zero,farAway);
            logical.LocalScale=new LogicalVector3(
                LogicalScalar.Zero,LogicalScalar.Zero,LogicalScalar.Zero);

            Assert.That(LogicalRenderPose.TryResolve(target.transform,out LogicalRenderPose _),
                Is.False,
                "ゼロ基底は解決失敗にしないと、安全域外の対象が「安全」と誤判定されます。");
        }

        [Test]
        public void LogicalTransform_SingleAxisZeroScale_StillResolves()
        {
            // 1軸だけゼロ（意図的に潰したオブジェクト）は巻き添えにしてはいけません。
            // 位置は正しく残るので安全域判定も正しく働きます。
            GameObject target=this.CreateTransformOnly("Safety flattened");
            LogicalTransform logical=target.AddComponent<LogicalTransform>();
            Assert.That(LogicalScalar.TryFromFloat(12287.5f,out LogicalScalar farAway),Is.True);
            Assert.That(LogicalScalar.TryFromFloat(2.0f,out LogicalScalar two),Is.True);
            logical.LocalPosition=new LogicalVector3(
                LogicalScalar.Zero,LogicalScalar.Zero,farAway);
            logical.LocalScale=new LogicalVector3(
                two,LogicalScalar.Zero,two);

            Assert.That(LogicalRenderPose.TryResolve(target.transform,out LogicalRenderPose pose),
                Is.True);
            LogicalPhysicalSafetyResult result=LogicalPhysicalSafety.Evaluate(
                in pose,new Bounds(Vector3.zero,Vector3.one));

            Assert.That(result.IsSafe,Is.False,
                "潰れていても安全域外の位置なら、安全域外と判定されなければなりません。");
        }

        private GameObject CreateTransformOnly(string name)
        {
            var target=new GameObject(name);
            this.m_CreatedObjects.Add(target);
            return target;
        }
    }
}
