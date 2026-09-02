using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using Omni;
using Omni.Core;
using UnityEngine;

namespace Omni.Editor.Manager.Tests{
    /// <summary>
    /// SaturnシーンのMesoリングBRGが使う、カメラ別Radial Snapshot契約を検証します。
    /// GameObjectに生成した通常Cameraを使い、A→B→A描画順でもviewID状態が混ざらないことを確認します。
    /// </summary>
    [TestFixture]
    public sealed class RadialViewRegistryTests{
        private readonly List<GameObject> m_CreatedObjects=new();

        [SetUp]
        public void SetUp(){
            RadialViewRegistry.ClearAll();
        }

        [TearDown]
        public void TearDown(){
            RadialViewRegistry.ClearAll();
            for(int i=this.m_CreatedObjects.Count-1;i>=0;i--){
                if(this.m_CreatedObjects[i]!=null){
                    Object.DestroyImmediate(this.m_CreatedObjects[i]);
                }
            }

            this.m_CreatedObjects.Clear();
        }

        [Test]
        public void Publish_TryGetAndTryGetCurrentKeepCameraAAndBSeparated(){
            Camera cameraA=this.CreateCamera("Radial View A");
            Camera cameraB=this.CreateCamera("Radial View B");
            RadialViewSnapshot draftA=this.CreateSnapshot(cameraA);
            RadialViewSnapshot draftB=this.CreateSnapshot(cameraB);

            Assert.That(RadialViewRegistry.Publish(
                cameraA,cameraA.GetEntityId(),in draftA,out RadialViewSnapshot publishedA),Is.True);
            Assert.That(RadialViewRegistry.Publish(
                cameraB,cameraB.GetEntityId(),in draftB,out RadialViewSnapshot publishedB),Is.True);
            Assert.That(publishedA.FrameRevision,Is.GreaterThan(0UL));
            Assert.That(publishedB.FrameRevision,Is.GreaterThan(publishedA.FrameRevision));
            Assert.That(publishedA.ViewKey,Is.EqualTo(EntityId.ToULong(cameraA.GetEntityId())));
            Assert.That(publishedB.ViewKey,Is.EqualTo(EntityId.ToULong(cameraB.GetEntityId())));

            Assert.That(RadialViewRegistry.TryGetCamera(
                cameraA.GetEntityId(),publishedA.FrameRevision,out RadialViewSnapshot afterBForA),Is.True);
            Assert.That(afterBForA.CameraInstanceId,Is.EqualTo(cameraA.GetEntityId()));
            Assert.That(RadialViewRegistry.TryGet(
                cameraB.GetEntityId(),publishedB.FrameRevision,out RadialViewSnapshot afterBForB),Is.True);
            Assert.That(afterBForB.CameraInstanceId,Is.EqualTo(cameraB.GetEntityId()));
            Assert.That(RadialViewRegistry.TryGetCurrent(
                cameraA.GetEntityId(),out RadialViewSnapshot currentA),Is.True);
            Assert.That(currentA.FrameRevision,Is.EqualTo(publishedA.FrameRevision));

            Assert.That(RadialViewRegistry.Publish(
                cameraA,cameraA.GetEntityId(),in draftA,out RadialViewSnapshot republishedA),Is.True);
            Assert.That(republishedA.FrameRevision,Is.GreaterThan(publishedB.FrameRevision));
            Assert.That(RadialViewRegistry.TryGet(
                cameraA.GetEntityId(),publishedA.FrameRevision,out _),Is.False,
                "同じviewIDの旧revisionはstaleとして拒否します。");
            Assert.That(RadialViewRegistry.TryGet(
                cameraB.GetEntityId(),publishedB.FrameRevision,out RadialViewSnapshot afterAForB),Is.True);
            Assert.That(afterAForB.FrameRevision,Is.EqualTo(publishedB.FrameRevision));
            Assert.That(RadialViewRegistry.TryGetCurrent(
                cameraA.GetEntityId(),out RadialViewSnapshot currentRepublishedA),Is.True);
            Assert.That(currentRepublishedA.FrameRevision,Is.EqualTo(republishedA.FrameRevision));
        }

        [Test]
        public void Publish_ReusesCameraEntryAcrossRepeatedFrames(){
            Camera camera=this.CreateCamera("Radial Reused View");
            RadialViewSnapshot draft=this.CreateSnapshot(camera);

            for(int frame=0;frame<100;frame++){
                Assert.That(RadialViewRegistry.Publish(
                    camera,camera.GetEntityId(),in draft,out RadialViewSnapshot published),Is.True);
                Assert.That(published.FrameRevision,Is.GreaterThan(0UL));
            }

            Assert.That(RadialViewRegistry.Count,Is.EqualTo(1));
            Assert.That(RadialViewRegistry.EntryCreationCount,Is.EqualTo(1),
                "同じCameraの毎描画でEntryまたはWeakReferenceを作り直してはいけません。");
        }

        [Test]
        public void CameraLookup_UsesNormalizedUlongKeyInsteadOfBoxedEntityId(){
            FieldInfo field=typeof(RadialViewRegistry).GetField(
                "s_ViewKeyByCameraId",BindingFlags.NonPublic|BindingFlags.Static);

            Assert.That(field,Is.Not.Null);
            Assert.That(field.FieldType,Is.EqualTo(typeof(Dictionary<ulong,ulong>)),
                "毎Camera描画の検索キーへEntityIdを直接使うと既定Comparerがboxingします。");
        }

        [Test]
        public void PruneDestroyedCameras_RemovesWeaklyOwnedSnapshot(){
            Camera camera=this.CreateCamera("Radial Destroyed View");
            RadialViewSnapshot draft=this.CreateSnapshot(camera);
            Assert.That(RadialViewRegistry.Publish(
                camera,camera.GetEntityId(),in draft,out _),Is.True);
            Assert.That(RadialViewRegistry.Count,Is.EqualTo(1));

            GameObject owner=camera.gameObject;
            this.m_CreatedObjects.Remove(owner);
            Object.DestroyImmediate(owner);

            Assert.That(RadialViewRegistry.PruneDestroyedCameras(),Is.EqualTo(1));
            Assert.That(RadialViewRegistry.Count,Is.EqualTo(0));
        }

        [Test]
        public void RadialShellPolicy_IndeterminateAlwaysRemainsVisible(){
            LogicalScalar one=this.Scalar(1.0f);
            LogicalScalar two=this.Scalar(2.0f);

            Assert.That(RadialShellPolicy.Compare(in one,in two),Is.EqualTo(RadialShellRelation.Less));
            Assert.That(RadialShellPolicy.Compare(in two,in one),Is.EqualTo(RadialShellRelation.Greater));
            Assert.That(RadialShellPolicy.FromComparison(false,0),Is.EqualTo(RadialShellRelation.Indeterminate));
            Assert.That(RadialShellPolicy.ShouldRemainVisible(
                RadialShellRelation.Indeterminate,RadialShellRelation.Indeterminate,true),Is.True);
            Assert.That(RadialShellPolicy.ShouldRemainVisible(
                RadialShellRelation.Less,RadialShellRelation.Indeterminate,true),Is.False);
            Assert.That(RadialShellPolicy.ShouldRemainVisible(
                RadialShellRelation.Indeterminate,RadialShellRelation.Greater,true),Is.False);
            Assert.That(RadialShellPolicy.ShouldRemainVisible(
                RadialShellRelation.Indeterminate,RadialShellRelation.Greater,false),Is.True);
        }

        [Test]
        public void TryClassifyBounds_CullsOnlyProvenNearAndFarShellExclusions(){
            LogicalPosition3 origin=LogicalPosition3.Zero;
            LogicalScalar near=this.Scalar(10.0f);
            LogicalScalar far=this.Scalar(100.0f);
            LogicalAabb beforeNear=this.CreateBounds(0.0f,0.0f,5.0f,1.0f);
            LogicalAabb crossingNear=this.CreateBounds(0.0f,0.0f,10.0f,1.0f);
            LogicalAabb beyondFar=this.CreateBounds(0.0f,0.0f,120.0f,1.0f);

            Assert.That(RadialShellPolicy.TryClassifyBounds(
                in origin,in beforeNear,in near,in far,true,
                out RadialShellRelation beforeNearRelation,
                out RadialShellRelation beforeNearFarRelation),Is.True);
            Assert.That(beforeNearRelation,Is.EqualTo(RadialShellRelation.Less));
            Assert.That(RadialShellPolicy.ShouldRemainVisible(
                beforeNearRelation,beforeNearFarRelation,true),Is.False);

            Assert.That(RadialShellPolicy.TryClassifyBounds(
                in origin,in crossingNear,in near,in far,true,
                out RadialShellRelation crossingNearRelation,
                out RadialShellRelation crossingNearFarRelation),Is.True);
            Assert.That(crossingNearRelation,Is.EqualTo(RadialShellRelation.Greater));
            Assert.That(RadialShellPolicy.ShouldRemainVisible(
                crossingNearRelation,crossingNearFarRelation,true),Is.True);

            Assert.That(RadialShellPolicy.TryClassifyBounds(
                in origin,in beyondFar,in near,in far,true,
                out RadialShellRelation beyondFarNearRelation,
                out RadialShellRelation beyondFarRelation),Is.True);
            Assert.That(beyondFarRelation,Is.EqualTo(RadialShellRelation.Greater));
            Assert.That(RadialShellPolicy.ShouldRemainVisible(
                beyondFarNearRelation,beyondFarRelation,true),Is.False);

            LogicalScalar invalidFar=this.Scalar(1.0f);
            Assert.That(RadialShellPolicy.TryClassifyBounds(
                in origin,in beforeNear,in near,in invalidFar,true,
                out RadialShellRelation invalidNearRelation,
                out RadialShellRelation invalidFarRelation),Is.False);
            Assert.That(invalidNearRelation,Is.EqualTo(RadialShellRelation.Indeterminate));
            Assert.That(invalidFarRelation,Is.EqualTo(RadialShellRelation.Indeterminate));
        }

        private Camera CreateCamera(string objectName){
            var gameObject=new GameObject(objectName);
            this.m_CreatedObjects.Add(gameObject);
            Camera camera=gameObject.AddComponent<Camera>();
            camera.nearClipPlane=0.3f;
            camera.farClipPlane=1000.0f;
            camera.fieldOfView=60.0f;
            return camera;
        }

        private RadialViewSnapshot CreateSnapshot(Camera camera){
            LogicalPosition3 center=LogicalPosition3.Zero;
            Assert.That(RadialLogicalFrustum.TryCreate(
                camera,in center,out RadialLogicalFrustum frustum),Is.True);
            LogicalScalar near=this.Scalar(0.3f);
            LogicalScalar far=this.Scalar(1000.0f);
            var gpuFrame=new RadialGpuFrame(
                1.0f,0.0f,10.0f,0.0f,Vector4.zero,0.0f,
                new Vector4(1.0f,0.0f,0.0f,0.0f),new Vector4(0.0f,1.0f,0.0f,0.0f),new Vector4(0.0f,0.0f,1.0f,0.0f));
            RadialSettings settings=RadialSettings.Default;
            return new RadialViewSnapshot(
                camera.GetEntityId(),camera.GetEntityId(),RadialViewKind.Camera,
                in center,in frustum,in near,in far,camera.nearClipPlane,
                camera.farClipPlane,in settings,in gpuFrame,
                isRadialActive:true,isEyeAtWarpCenter:true,isFailOpen:false);
        }

        private LogicalAabb CreateBounds(float x,float y,float z,float extent){
            LogicalPosition3 center=this.Position(x,y,z);
            LogicalScalar scalarExtent=this.Scalar(extent);
            var extents=new LogicalVector3(scalarExtent,scalarExtent,scalarExtent);
            Assert.That(LogicalAabb.TryCreate(in center,in extents,out LogicalAabb bounds),Is.True);
            return bounds;
        }

        private LogicalPosition3 Position(float x,float y,float z){
            Assert.That(LogicalPosition3.TryFromFloat3(
                new Unity.Mathematics.float3(x,y,z),out LogicalPosition3 result),Is.True);
            return result;
        }

        private LogicalScalar Scalar(float value){
            Assert.That(LogicalScalar.TryFromFloat(value,out LogicalScalar result),Is.True);
            return result;
        }
    }
}
