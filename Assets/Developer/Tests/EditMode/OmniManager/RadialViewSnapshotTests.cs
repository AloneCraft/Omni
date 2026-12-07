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
            var valid=new Omni.Rendering.Radial.GpuFrame(
                1.0f,0.0f,10.0f,0.0f,Vector4.zero,0.0f,
                new Vector4(1.0f,0.0f,0.0f,0.0f),new Vector4(0.0f,1.0f,0.0f,0.0f),new Vector4(0.0f,0.0f,1.0f,0.0f));
            var zeroScale=new Omni.Rendering.Radial.GpuFrame(
                0.0f,0.0f,10.0f,0.0f,Vector4.zero,0.0f,
                new Vector4(1.0f,0.0f,0.0f,0.0f),new Vector4(0.0f,1.0f,0.0f,0.0f),new Vector4(0.0f,0.0f,1.0f,0.0f));
            var reservedLinearRadius=new Omni.Rendering.Radial.GpuFrame(
                1.0f,0.0f,0.0f,0.0f,Vector4.zero,0.0f,
                new Vector4(1.0f,0.0f,0.0f,0.0f),new Vector4(0.0f,1.0f,0.0f,0.0f),new Vector4(0.0f,0.0f,1.0f,0.0f));
            var nonFinite=new Omni.Rendering.Radial.GpuFrame(
                1.0f,0.0f,10.0f,float.NaN,Vector4.zero,0.0f,
                new Vector4(1.0f,0.0f,0.0f,0.0f),new Vector4(0.0f,1.0f,0.0f,0.0f),new Vector4(0.0f,0.0f,1.0f,0.0f));

            Assert.That(valid.IsUsable,Is.True);
            Assert.That(zeroScale.IsUsable,Is.False);
            // LinearRadiusはSmooth Log一本化で常に0の予約値になり、IsUsableの条件から外れた（075d9831）。
            Assert.That(reservedLinearRadius.IsUsable,Is.True);
            Assert.That(nonFinite.IsUsable,Is.False);
        }

        [Test]
        public void IsCullingDataUsable_FailOpenSnapshotNeverAuthorizesExactCulling(){
            Omni.Logical.Position3 center=Omni.Logical.Position3.Zero;
            Omni.Rendering.Radial.Frustum invalidFrustum=Omni.Rendering.Radial.Frustum.CreateFailOpen(in center);
            Assert.That(Omni.Logical.Scalar.TryFromFloat(0.3f,out Omni.Logical.Scalar near),Is.True);
            Assert.That(Omni.Logical.Scalar.TryFromFloat(1000.0f,out Omni.Logical.Scalar far),Is.True);
            var gpuFrame=new Omni.Rendering.Radial.GpuFrame(
                1.0f,0.0f,10.0f,0.0f,Vector4.zero,0.0f,
                new Vector4(1.0f,0.0f,0.0f,0.0f),new Vector4(0.0f,1.0f,0.0f,0.0f),new Vector4(0.0f,0.0f,1.0f,0.0f));
            RadialSettings settings=RadialSettings.Default;
            var snapshot=new Omni.Rendering.Radial.ViewSnapshot(
                EntityId.FromULong(1UL),EntityId.FromULong(1UL),Omni.Rendering.Radial.ViewKind.Camera,
                in center,in invalidFrustum,in near,in far,0.3f,1000.0f,
                in settings,in gpuFrame,isRadialActive:true,isEyeAtWarpCenter:true,isFailOpen:true);

            Assert.That(snapshot.IsCullingDataUsable,Is.False);
            Assert.That(snapshot.IsBatchCameraView,Is.False);
        }

        [Test]
        public void Eye_SeparatesWarpCenterAndForbidsObserverShellAndConeCulling(){
            Omni.Logical.Position3 warpCenter=this.Position(0.0f,0.0f,0.0f);
            Omni.Logical.Position3 logicalEye=this.Position(100.0f,0.0f,0.0f);
            var frustum=new Omni.Rendering.Radial.Frustum(
                in logicalEye,Vector3.forward,Vector3.up,60.0f,1.0f,false,0.0f,true);
            Omni.Logical.Scalar near=this.Scalar(0.3f);
            Omni.Logical.Scalar far=this.Scalar(1000.0f);
            var gpuFrame=new Omni.Rendering.Radial.GpuFrame(
                1.0f,0.0f,10.0f,0.0f,Vector4.zero,0.0f,
                new Vector4(1.0f,0.0f,0.0f,0.0f),new Vector4(0.0f,1.0f,0.0f,0.0f),new Vector4(0.0f,0.0f,1.0f,0.0f));
            RadialSettings settings=RadialSettings.Default;
            var observer=new Omni.Rendering.Radial.ViewSnapshot(
                EntityId.FromULong(1UL),EntityId.FromULong(2UL),Omni.Rendering.Radial.ViewKind.Camera,
                in warpCenter,in frustum,in near,in far,0.3f,1000.0f,
                in settings,in gpuFrame,isRadialActive:true,isEyeAtWarpCenter:false,isFailOpen:false);
            var selfCentered=new Omni.Rendering.Radial.ViewSnapshot(
                EntityId.FromULong(3UL),EntityId.FromULong(4UL),Omni.Rendering.Radial.ViewKind.Camera,
                in logicalEye,in frustum,in near,in far,0.3f,1000.0f,
                in settings,in gpuFrame,isRadialActive:true,isEyeAtWarpCenter:true,isFailOpen:false);

            Assert.That(observer.Eye,Is.EqualTo(logicalEye));
            Assert.That(observer.WarpCenter,Is.EqualTo(warpCenter));
            Assert.That(observer.CanUseShellCulling,Is.False);
            Assert.That(observer.CanUseConeCulling,Is.False);
            Assert.That(selfCentered.CanUseShellCulling,Is.True);
            Assert.That(selfCentered.CanUseConeCulling,Is.True);
        }

        private Omni.Logical.Scalar Scalar(float value){
            Assert.That(Omni.Logical.Scalar.TryFromFloat(value,out Omni.Logical.Scalar result),Is.True);
            return result;
        }

        private Omni.Logical.Position3 Position(float x,float y,float z){
            Assert.That(Omni.Logical.Position3.TryFromFloat3(
                new Unity.Mathematics.float3(x,y,z),out Omni.Logical.Position3 result),Is.True);
            return result;
        }
    }
}
