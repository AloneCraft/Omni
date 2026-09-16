using System;
using System.IO;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;

namespace Omni.PlanetSurface.Tests
{
    /// <summary>EarthToMoonの局所人工物が、頂点追加や深度オフセットへ依存しない契約を検証します。</summary>
    public sealed class EarthToMoonRadialGeometryTests
    {
        [Test]
        public void Builder_UsesRigidAnchorWithoutRadialSafeSubdivision()
        {
            string source = File.ReadAllText(
                "Assets/Omni/Demo/EarthToMoon/Editor/EarthToMoon/EarthToMoonJourneyBuilder.cs");
            StringAssert.Contains("AddComponent<Omni.Logical.RadialRigidAnchor>()", source);
            StringAssert.Contains("RigidPart(p,\"Foundation\"", source);
            StringAssert.DoesNotContain("CreateRadialSafeBoxMesh", source);
            StringAssert.DoesNotContain("RadialSafeSegmentLength", source);
        }

        [Test]
        public void PrimitiveLand_UsesSameVertexBudgetAndHasFoundationCutout()
        {
            Type type = Type.GetType(
                "Omni.EarthToMoon.Editor.EarthToMoonJourneyBuilder, Assembly-CSharp-Editor");
            Assert.That(type, Is.Not.Null);
            MethodInfo method = type.GetMethod(
                "CreatePrimitiveLandMesh", BindingFlags.Static | BindingFlags.NonPublic);
            Assert.That(method, Is.Not.Null);
            Mesh mesh = (Mesh)method.Invoke(null, null);
            try
            {
                Assert.That(mesh.vertexCount, Is.EqualTo(65 * 65),
                    "Foundation cutoutのために地形頂点を増やしてはいけません。");
                Assert.That(mesh.triangles.Length, Is.EqualTo(((64 * 64) - 1) * 6));
                Vector3[] vertices = mesh.vertices;
                foreach(int index in mesh.triangles)
                {
                    Vector3 vertex = vertices[index];
                    Assert.That(
                        Mathf.Abs(vertex.x) >= 600f || Mathf.Abs(vertex.z) >= 600f,
                        "Foundation内側へ自然地形の三角形を残してはいけません。");
                }
            }
            finally
            {
                if(mesh!=null){UnityEngine.Object.DestroyImmediate(mesh);}
            }
        }
    }
}
