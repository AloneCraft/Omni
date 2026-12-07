using NUnit.Framework;
using Omni.Editor.Overlay;
using UnityEngine;
using UnityEngine.Rendering;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>高密度Meshの選択輪郭用簡略化を検証します。</summary>
    [TestFixture]
    public sealed class OutlineMeshSimplifierTests
    {
        [TearDown]
        public void TearDown()
        {
            OutlineMeshSimplifier.Clear();
        }

        /// <summary>
        /// GalaxySphere_512x256と同じ頂点密度の球を、輪郭専用の上限内へ削減できることを固定します。
        /// </summary>
        [Test]
        public void DenseUvSphere_IsReducedAndCached()
        {
            const int longitudeSegments = 512;
            const int latitudeSegments = 256;
            int columns = longitudeSegments + 1;
            int rows = latitudeSegments + 1;
            var vertices = new Vector3[columns * rows];
            var triangles = new int[longitudeSegments * latitudeSegments * 6];

            for (int y = 0; y < rows; y++)
            {
                float latitude = ((float)y / latitudeSegments - 0.5f) * Mathf.PI;
                float cosLatitude = Mathf.Cos(latitude);
                float sinLatitude = Mathf.Sin(latitude);
                for (int x = 0; x < columns; x++)
                {
                    float longitude = (float)x / longitudeSegments * Mathf.PI * 2.0f;
                    vertices[y * columns + x] = new Vector3(
                        cosLatitude * Mathf.Sin(longitude),
                        sinLatitude,
                        cosLatitude * Mathf.Cos(longitude)) * 0.5f;
                }
            }

            int triangleIndex = 0;
            for (int y = 0; y < latitudeSegments; y++)
            {
                for (int x = 0; x < longitudeSegments; x++)
                {
                    int current = y * columns + x;
                    int next = current + columns;
                    triangles[triangleIndex++] = current;
                    triangles[triangleIndex++] = next;
                    triangles[triangleIndex++] = current + 1;
                    triangles[triangleIndex++] = current + 1;
                    triangles[triangleIndex++] = next;
                    triangles[triangleIndex++] = next + 1;
                }
            }

            var mesh = new Mesh
            {
                name = "OutlineMeshSimplifierTests Dense UV Sphere",
                indexFormat = IndexFormat.UInt32,
                vertices = vertices,
                triangles = triangles,
            };

            try
            {
                Assert.That(mesh.vertexCount, Is.EqualTo(131841));
                Assert.That(
                    OutlineMeshSimplifier.TryGet(
                        mesh, vertices, triangles, 8192, out OutlineMeshData first),
                    Is.True);
                Assert.That(first.Vertices.Length, Is.LessThanOrEqualTo(8192));
                Assert.That(first.Vertices.Length, Is.GreaterThanOrEqualTo(3));
                Assert.That(first.Triangles.Length % 3, Is.EqualTo(0));
                Assert.That(first.Triangles.Length, Is.GreaterThan(0));

                Assert.That(
                    OutlineMeshSimplifier.TryGet(
                        mesh, vertices, triangles, 8192, out OutlineMeshData second),
                    Is.True);
                Assert.That(second, Is.SameAs(first));
            }
            finally
            {
                Object.DestroyImmediate(mesh);
            }
        }

        /// <summary>同一セルへ潰れた三角形を出力へ残さないことを固定します。</summary>
        [Test]
        public void CollapsedTriangles_AreRemoved()
        {
            Vector3[] vertices =
            {
                new(0.0f, 0.0f, 0.0f),
                new(0.01f, 0.0f, 0.0f),
                new(0.0f, 0.01f, 0.0f),
            };
            int[] triangles = { 0, 1, 2 };
            var mesh = new Mesh { vertices = vertices, triangles = triangles };

            try
            {
                Assert.That(
                    OutlineMeshSimplifier.TryGet(
                        mesh, vertices, triangles, 3, out OutlineMeshData data),
                    Is.False);
                Assert.That(data, Is.Null);
            }
            finally
            {
                Object.DestroyImmediate(mesh);
            }
        }
    }
}
