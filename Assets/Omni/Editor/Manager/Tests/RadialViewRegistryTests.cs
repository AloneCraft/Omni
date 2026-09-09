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
            Omni.Rendering.Radial.ViewSnapshot draftA=this.CreateSnapshot(cameraA);
            Omni.Rendering.Radial.ViewSnapshot draftB=this.CreateSnapshot(cameraB);

            Assert.That(RadialViewRegistry.Publish(
                cameraA,cameraA.GetEntityId(),in draftA,out Omni.Rendering.Radial.ViewSnapshot publishedA),Is.True);
            Assert.That(RadialViewRegistry.Publish(
                cameraB,cameraB.GetEntityId(),in draftB,out Omni.Rendering.Radial.ViewSnapshot publishedB),Is.True);
            Assert.That(publishedA.FrameRevision,Is.GreaterThan(0UL));
            Assert.That(publishedB.FrameRevision,Is.GreaterThan(publishedA.FrameRevision));
            Assert.That(publishedA.ViewKey,Is.EqualTo(EntityId.ToULong(cameraA.GetEntityId())));
            Assert.That(publishedB.ViewKey,Is.EqualTo(EntityId.ToULong(cameraB.GetEntityId())));

            Assert.That(RadialViewRegistry.TryGetCamera(
                cameraA.GetEntityId(),publishedA.FrameRevision,out Omni.Rendering.Radial.ViewSnapshot afterBForA),Is.True);
            Assert.That(afterBForA.CameraInstanceId,Is.EqualTo(cameraA.GetEntityId()));
            Assert.That(RadialViewRegistry.TryGet(
                cameraB.GetEntityId(),publishedB.FrameRevision,out Omni.Rendering.Radial.ViewSnapshot afterBForB),Is.True);
            Assert.That(afterBForB.CameraInstanceId,Is.EqualTo(cameraB.GetEntityId()));
            Assert.That(RadialViewRegistry.TryGetCurrent(
                cameraA.GetEntityId(),out Omni.Rendering.Radial.ViewSnapshot currentA),Is.True);
            Assert.That(currentA.FrameRevision,Is.EqualTo(publishedA.FrameRevision));

            Assert.That(RadialViewRegistry.Publish(
                cameraA,cameraA.GetEntityId(),in draftA,out Omni.Rendering.Radial.ViewSnapshot republishedA),Is.True);
            Assert.That(republishedA.FrameRevision,Is.GreaterThan(publishedB.FrameRevision));
            Assert.That(RadialViewRegistry.TryGet(
                cameraA.GetEntityId(),publishedA.FrameRevision,out _),Is.False,
                "同じviewIDの旧revisionはstaleとして拒否します。");
            Assert.That(RadialViewRegistry.TryGet(
                cameraB.GetEntityId(),publishedB.FrameRevision,out Omni.Rendering.Radial.ViewSnapshot afterAForB),Is.True);
            Assert.That(afterAForB.FrameRevision,Is.EqualTo(publishedB.FrameRevision));
            Assert.That(RadialViewRegistry.TryGetCurrent(
                cameraA.GetEntityId(),out Omni.Rendering.Radial.ViewSnapshot currentRepublishedA),Is.True);
            Assert.That(currentRepublishedA.FrameRevision,Is.EqualTo(republishedA.FrameRevision));
        }

        [Test]
        public void Publish_ReusesCameraEntryAcrossRepeatedFrames(){
            Camera camera=this.CreateCamera("Radial Reused View");
            Omni.Rendering.Radial.ViewSnapshot draft=this.CreateSnapshot(camera);

            for(int frame=0;frame<100;frame++){
                Assert.That(RadialViewRegistry.Publish(
                    camera,camera.GetEntityId(),in draft,out Omni.Rendering.Radial.ViewSnapshot published),Is.True);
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
            Omni.Rendering.Radial.ViewSnapshot draft=this.CreateSnapshot(camera);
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
            Omni.Logical.Scalar one=this.Scalar(1.0f);
            Omni.Logical.Scalar two=this.Scalar(2.0f);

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
            Omni.Logical.Position3 origin=Omni.Logical.Position3.Zero;
            Omni.Logical.Scalar near=this.Scalar(10.0f);
            Omni.Logical.Scalar far=this.Scalar(100.0f);
            Omni.Logical.Aabb beforeNear=this.CreateBounds(0.0f,0.0f,5.0f,1.0f);
            Omni.Logical.Aabb crossingNear=this.CreateBounds(0.0f,0.0f,10.0f,1.0f);
            Omni.Logical.Aabb beyondFar=this.CreateBounds(0.0f,0.0f,120.0f,1.0f);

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

            Omni.Logical.Scalar invalidFar=this.Scalar(1.0f);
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

        private Omni.Rendering.Radial.ViewSnapshot CreateSnapshot(Camera camera){
            Omni.Logical.Position3 center=Omni.Logical.Position3.Zero;
            Assert.That(Omni.Rendering.Radial.Frustum.TryCreate(
                camera,in center,out Omni.Rendering.Radial.Frustum frustum),Is.True);
            Omni.Logical.Scalar near=this.Scalar(0.3f);
            Omni.Logical.Scalar far=this.Scalar(1000.0f);
            var gpuFrame=new Omni.Rendering.Radial.GpuFrame(
                1.0f,0.0f,10.0f,0.0f,Vector4.zero,0.0f,
                new Vector4(1.0f,0.0f,0.0f,0.0f),new Vector4(0.0f,1.0f,0.0f,0.0f),new Vector4(0.0f,0.0f,1.0f,0.0f));
            RadialSettings settings=RadialSettings.Default;
            return new Omni.Rendering.Radial.ViewSnapshot(
                camera.GetEntityId(),camera.GetEntityId(),Omni.Rendering.Radial.ViewKind.Camera,
                in center,in frustum,in near,in far,camera.nearClipPlane,
                camera.farClipPlane,in settings,in gpuFrame,
                isRadialActive:true,isEyeAtWarpCenter:true,isFailOpen:false);
        }

        private Omni.Logical.Aabb CreateBounds(float x,float y,float z,float extent){
            Omni.Logical.Position3 center=this.Position(x,y,z);
            Omni.Logical.Scalar scalarExtent=this.Scalar(extent);
            var extents=new Omni.Logical.Vector3(scalarExtent,scalarExtent,scalarExtent);
            Assert.That(Omni.Logical.Aabb.TryCreate(in center,in extents,out Omni.Logical.Aabb bounds),Is.True);
            return bounds;
        }

        private Omni.Logical.Position3 Position(float x,float y,float z){
            Assert.That(Omni.Logical.Position3.TryFromFloat3(
                new Unity.Mathematics.float3(x,y,z),out Omni.Logical.Position3 result),Is.True);
            return result;
        }

        private Omni.Logical.Scalar Scalar(float value){
            Assert.That(Omni.Logical.Scalar.TryFromFloat(value,out Omni.Logical.Scalar result),Is.True);
            return result;
        }
    }
}
