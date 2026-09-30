using NUnit.Framework;
using Omni.Development.DotsRadial.Editor;
using UnityEngine;

namespace Omni.Development.DotsRadial.Tests
{
    public sealed class DotsRadialSelectionOnlyBrgTests
    {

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
