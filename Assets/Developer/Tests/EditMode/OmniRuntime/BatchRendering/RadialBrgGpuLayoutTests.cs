using NUnit.Framework;
using Unity.Collections;
using UnityEngine;
using UnityEngine.Rendering;

namespace Omni.BatchRendering.Tests
{
    /// <summary>
    /// BRGのC# headerとDOTS Instancing metadataがshader契約からずれないことを検証します。
    /// </summary>
    public sealed class RadialBrgGpuLayoutTests
    {
        /// <summary>
        /// 粒子recordとCamera固有headerの固定byte数を検証します。
        /// </summary>
        [Test, Category("Unit")]
        public void HeaderLayout_OrbitLocalToWorldを含む固定サイズを維持する()
        {
            Assert.That(RadialBrgGpuLayout.ParticleRecordByteSize, Is.EqualTo(32));
            Assert.That(RadialBrgGpuLayout.HeaderByteSize, Is.EqualTo(208));
            Assert.That(RadialBrgGpuLayout.HeaderDataOffsetBytes, Is.EqualTo(128));
            Assert.That(RadialBrgGpuLayout.TransformDataOffsetBytes, Is.EqualTo(64U));
            Assert.That(RadialBrgGpuLayout.ParticleDataOffsetBytes, Is.EqualTo(336));
            Assert.That(RadialBrgGpuLayout.ParticleDataOffsetWords, Is.EqualTo(84));
            Assert.That(
                RadialBrgGpuLayout.ParticleDataOffsetWords * sizeof(uint),
                Is.EqualTo(RadialBrgGpuLayout.ParticleDataOffsetBytes));
            Assert.That(RadialBrgGpuLayout.MetadataCount, Is.EqualTo(2));
            Assert.That(RadialBrgGpuLayout.OrbitLocalToWorldOffset, Is.EqualTo(272U));
            Assert.That(RadialBrgGpuLayout.IsHeaderLayoutValid(), Is.True);
        }

        /// <summary>
        /// Orbit local変換はheaderの有限値判定対象であることを検証します。
        /// </summary>
        [Test, Category("Unit")]
        public void Header_OrbitLocalToWorldが非有限なら無効になる()
        {
            RadialBrgViewHeader header = RadialBrgViewHeader.Identity;
            header.OrbitLocalToWorld = Matrix4x4.TRS(
                new Vector3(10f, 20f, 30f),
                Quaternion.Euler(0f, 35f, 0f),
                new Vector3(2f, 1f, 0.5f));

            Assert.That(header.IsFinite(), Is.True);

            Matrix4x4 nonFinite = header.OrbitLocalToWorld;
            nonFinite.m00 = float.NaN;
            header.OrbitLocalToWorld = nonFinite;

            Assert.That(header.IsFinite(), Is.False);
        }

        /// <summary>
        /// DOTS metadataがBRG標準transformを共有identityへ接続することを検証します。
        /// </summary>
        [Test, Category("Unit")]
        public void WriteMetadata_標準transformを共有identityへ接続する()
        {
            NativeArray<MetadataValue> metadata = new NativeArray<MetadataValue>(
                RadialBrgGpuLayout.MetadataCount,
                Allocator.Temp,
                NativeArrayOptions.UninitializedMemory);
            try
            {
                RadialBrgGpuLayout.WriteMetadata(metadata);

                Assert.That(metadata[0].NameID, Is.EqualTo(Shader.PropertyToID("unity_ObjectToWorld")));
                Assert.That(metadata[0].Value, Is.EqualTo(RadialBrgGpuLayout.TransformDataOffsetBytes));
                Assert.That(metadata[1].NameID, Is.EqualTo(Shader.PropertyToID("unity_WorldToObject")));
                Assert.That(metadata[1].Value, Is.EqualTo(RadialBrgGpuLayout.TransformDataOffsetBytes));
            }
            finally
            {
                metadata.Dispose();
            }
        }

        /// <summary>
        /// Game Viewと比較Cameraを往復しても、Aのview keyがBのkeyへ置き換わらないことを検証します。
        /// </summary>
        [Test, Category("Unit")]
        public void ViewKey_AtoBtoAではAの識別値を維持する()
        {
            RadialBatchViewKey firstA = new RadialBatchViewKey(0xA11CEUL);
            RadialBatchViewKey viewB = new RadialBatchViewKey(0xB22CEUL);
            RadialBatchViewKey secondA = new RadialBatchViewKey(0xA11CEUL);

            Assert.That(firstA.IsValid, Is.True);
            Assert.That(viewB.IsValid, Is.True);
            Assert.That(firstA, Is.Not.EqualTo(viewB));
            Assert.That(secondA, Is.EqualTo(firstA));
            Assert.That(secondA.Value, Is.EqualTo(firstA.Value));
        }

        [Test, Category("Unit")]
        public void ViewKey_FromCameraUsesCameraComponentEntityId()
        {
            var owner = new GameObject(nameof(ViewKey_FromCameraUsesCameraComponentEntityId));
            try
            {
                Camera camera = owner.AddComponent<Camera>();
                RadialBatchViewKey key = RadialBatchViewKey.FromCamera(camera);

                Assert.That(
                    key.Value,
                    Is.EqualTo(EntityId.ToULong(camera.GetEntityId())));
                Assert.That(
                    key.Value,
                    Is.Not.EqualTo(EntityId.ToULong(owner.GetEntityId())),
                    "BRG Camera culling viewID identifies the Camera component.");
            }
            finally
            {
                Object.DestroyImmediate(owner);
            }
        }
    }
}
