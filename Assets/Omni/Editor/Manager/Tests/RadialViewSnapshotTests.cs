using NUnit.Framework;
using Omni;
using Omni.Core;
using UnityEngine;

namespace Omni.Editor.Manager.Tests{
    /// <summary>
    /// SaturnシーンのMesoリングBRGへ渡す不変Radial Snapshotのfail-open契約を検証します。
    /// GPU入力がNaNまたは退化値なら、セルを消すのではなく正確カリング不可として扱います。
    /// </summary>
    [TestFixture]
    public sealed class RadialViewSnapshotTests{
        [Test]
        public void IsUsable_RejectsNonFiniteAndDegenerateGpuFrame(){
            var valid=new RadialGpuFrame(
                1.0f,0.0f,10.0f,0.0f,Vector4.zero,0.0f,
                new Vector4(1.0f,0.0f,0.0f,0.0f),new Vector4(0.0f,1.0f,0.0f,0.0f),new Vector4(0.0f,0.0f,1.0f,0.0f));
            var zeroScale=new RadialGpuFrame(
                0.0f,0.0f,10.0f,0.0f,Vector4.zero,0.0f,
                new Vector4(1.0f,0.0f,0.0f,0.0f),new Vector4(0.0f,1.0f,0.0f,0.0f),new Vector4(0.0f,0.0f,1.0f,0.0f));
            var zeroRadius=new RadialGpuFrame(
                1.0f,0.0f,0.0f,0.0f,Vector4.zero,0.0f,
                new Vector4(1.0f,0.0f,0.0f,0.0f),new Vector4(0.0f,1.0f,0.0f,0.0f),new Vector4(0.0f,0.0f,1.0f,0.0f));
            var nonFinite=new RadialGpuFrame(
                1.0f,0.0f,10.0f,float.NaN,Vector4.zero,0.0f,
                new Vector4(1.0f,0.0f,0.0f,0.0f),new Vector4(0.0f,1.0f,0.0f,0.0f),new Vector4(0.0f,0.0f,1.0f,0.0f));

            Assert.That(valid.IsUsable,Is.True);
            Assert.That(zeroScale.IsUsable,Is.False);
            Assert.That(zeroRadius.IsUsable,Is.False);
            Assert.That(nonFinite.IsUsable,Is.False);
        }

        [Test]
        public void IsCullingDataUsable_FailOpenSnapshotNeverAuthorizesExactCulling(){
            LogicalPosition3 center=LogicalPosition3.Zero;
            RadialLogicalFrustum invalidFrustum=RadialLogicalFrustum.CreateFailOpen(in center);
            Assert.That(LogicalScalar.TryFromFloat(0.3f,out LogicalScalar near),Is.True);
            Assert.That(LogicalScalar.TryFromFloat(1000.0f,out LogicalScalar far),Is.True);
            var gpuFrame=new RadialGpuFrame(
                1.0f,0.0f,10.0f,0.0f,Vector4.zero,0.0f,
                new Vector4(1.0f,0.0f,0.0f,0.0f),new Vector4(0.0f,1.0f,0.0f,0.0f),new Vector4(0.0f,0.0f,1.0f,0.0f));
            RadialSettings settings=RadialSettings.Default;
            var snapshot=new RadialViewSnapshot(
                EntityId.FromULong(1UL),EntityId.FromULong(1UL),RadialViewKind.Camera,
                in center,in invalidFrustum,in near,in far,0.3f,1000.0f,
                in settings,in gpuFrame,isRadialActive:true,isEyeAtWarpCenter:true,isFailOpen:true);

            Assert.That(snapshot.IsCullingDataUsable,Is.False);
            Assert.That(snapshot.IsBatchCameraView,Is.False);
        }

        [Test]
        public void LogicalEye_SeparatesWarpCenterAndForbidsObserverShellAndConeCulling(){
            LogicalPosition3 warpCenter=this.Position(0.0f,0.0f,0.0f);
            LogicalPosition3 logicalEye=this.Position(100.0f,0.0f,0.0f);
            var frustum=new RadialLogicalFrustum(
                in logicalEye,Vector3.forward,Vector3.up,60.0f,1.0f,false,0.0f,true);
            LogicalScalar near=this.Scalar(0.3f);
            LogicalScalar far=this.Scalar(1000.0f);
            var gpuFrame=new RadialGpuFrame(
                1.0f,0.0f,10.0f,0.0f,Vector4.zero,0.0f,
                new Vector4(1.0f,0.0f,0.0f,0.0f),new Vector4(0.0f,1.0f,0.0f,0.0f),new Vector4(0.0f,0.0f,1.0f,0.0f));
            RadialSettings settings=RadialSettings.Default;
            var observer=new RadialViewSnapshot(
                EntityId.FromULong(1UL),EntityId.FromULong(2UL),RadialViewKind.Camera,
                in warpCenter,in frustum,in near,in far,0.3f,1000.0f,
                in settings,in gpuFrame,isRadialActive:true,isEyeAtWarpCenter:false,isFailOpen:false);
            var selfCentered=new RadialViewSnapshot(
                EntityId.FromULong(3UL),EntityId.FromULong(4UL),RadialViewKind.Camera,
                in logicalEye,in frustum,in near,in far,0.3f,1000.0f,
                in settings,in gpuFrame,isRadialActive:true,isEyeAtWarpCenter:true,isFailOpen:false);

            Assert.That(observer.LogicalEye,Is.EqualTo(logicalEye));
            Assert.That(observer.WarpCenter,Is.EqualTo(warpCenter));
            Assert.That(observer.CanUseLogicalShellCulling,Is.False);
            Assert.That(observer.CanUseLogicalConeCulling,Is.False);
            Assert.That(selfCentered.CanUseLogicalShellCulling,Is.True);
            Assert.That(selfCentered.CanUseLogicalConeCulling,Is.True);
        }

        private LogicalScalar Scalar(float value){
            Assert.That(LogicalScalar.TryFromFloat(value,out LogicalScalar result),Is.True);
            return result;
        }

        private LogicalPosition3 Position(float x,float y,float z){
            Assert.That(LogicalPosition3.TryFromFloat3(
                new Unity.Mathematics.float3(x,y,z),out LogicalPosition3 result),Is.True);
            return result;
        }
    }
}
