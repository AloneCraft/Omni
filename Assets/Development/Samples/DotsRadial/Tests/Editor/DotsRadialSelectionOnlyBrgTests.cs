using NUnit.Framework;
using Omni.Development.DotsRadial.Editor;
using UnityEngine;

namespace Omni.Development.DotsRadial.Tests
{
    public sealed class DotsRadialSelectionOnlyBrgTests
    {
        [Test]
        public void InvisibleSpriteMask_HasFiniteQuestionMarkSelectionSurface()
        {
            Mesh marker = DotsRadialSelectionOnlyBrg.SpriteMaskMarkerMesh;

            Assert.That(marker, Is.Not.Null);
            Assert.That(marker.vertexCount, Is.GreaterThan(0));
            Assert.That(marker.triangles.Length, Is.GreaterThanOrEqualTo(3));
            Assert.That(marker.bounds.size.x, Is.InRange(0.25f, 1f));
            Assert.That(marker.bounds.size.y, Is.InRange(0.5f, 1f));
            Assert.That(marker.bounds.size.z, Is.LessThan(0.01f));
            foreach (Vector3 vertex in marker.vertices)
            {
                Assert.That(float.IsFinite(vertex.x) &&
                            float.IsFinite(vertex.y) &&
                            float.IsFinite(vertex.z), Is.True);
            }
        }

        [Test]
        public void SelectionMaterial_HasNativePickingAndOutlinePasses()
        {
            Shader shader = Shader.Find(
                "Hidden/Omni/Development/DotsRadial/SceneSelection");

            Assert.That(shader, Is.Not.Null);
            var material = new Material(shader);
            try
            {
                Assert.That(material.FindPass("ScenePickingPass"), Is.GreaterThanOrEqualTo(0));
                Assert.That(material.FindPass("SceneSelectionPass"), Is.GreaterThanOrEqualTo(0));
            }
            finally
            {
                Object.DestroyImmediate(material);
            }
        }
    }
}
