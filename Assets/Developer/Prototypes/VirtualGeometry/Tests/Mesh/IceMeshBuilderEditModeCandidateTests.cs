// 固定氷メッシュのVG変換を明示的に検証する。
using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using VirtualizedGeometry;
using VirtualizedGeometry.Editor;

namespace VirtualGeometry.Omni.Tests
{
    /// <summary>固定氷Meshが既存public VG Builderとpage codecを通ることだけを確認するCPU EditMode候補。</summary>
    public sealed class IceMeshBuilderEditModeCandidateTests
    {
        private const string Fixture = "Assets/Developer/Prototypes/VirtualGeometry/Tests/Mesh/Fixtures/SharedIceCandidate.json";
        private const string ExpectedHash = "015927b3d5287881128c84f31a816cc71c6e148d4140ca9eafa6c25c4288c52b";
        [Serializable] private sealed class Data { public float[] positions, normals; public int[] indices; }
        [Serializable] private sealed class Report
        {
            public string status = "Failed", reason, fixtureSha256;
            public int quantizationBits, vertices, clusters, triangles, serializedBytes;
            public bool transientPageDeleted, gpuExecuted, sceneOperated;
        }

        /// <summary>量子化なし/16bitの2条件。元Scene、Camera、Material、AssetDatabaseは使わない。</summary>
        [TestCase(0)]
        [TestCase(16)]
        [Explicit("Fixed experimental stage fixture. Select this method explicitly after ownership and source-hash checks.")]
        public void FixedIceConvertsAndRoundTripsWithoutChangingTriangles(int bits)
        {
            string workspace = Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
            string fixture = Path.Combine(workspace, Fixture);
            string folder = Path.Combine(workspace, "TestResults/SaturnVgIce/BuilderEditMode", DateTime.UtcNow.ToString("yyyyMMdd-HHmmss-fffffff") + "-q" + bits);
            Directory.CreateDirectory(folder);
            string pagePath = Path.Combine(folder, "transient.vgpage");
            var report = new Report { quantizationBits = bits };
            try
            {
                if (Application.isPlaying)
                {
                    report.status = "Unavailable";
                    Assert.Ignore("CPU EditMode experiment must not run during user Play.");
                }
                Assert.That(File.Exists(fixture), Is.True, "Fixed stage fixture missing; do not substitute a different mesh.");
                byte[] json = File.ReadAllBytes(fixture);
                // Gitの改行変換と内容改変を区別する。importerのbytesは元ファイルと完全一致させる。
                var imported = AssetDatabase.LoadAssetAtPath<TextAsset>(Fixture);
                Assert.That(imported, Is.Not.Null, "Fixed JSON was not imported as a TextAsset.");
                Assert.That(AssetDatabase.GetAssetPath(imported), Is.EqualTo(Fixture));
                CollectionAssert.AreEqual(json, imported.bytes, "Unity importer changed the fixture bytes.");
                string canonicalJson = System.Text.Encoding.UTF8.GetString(json).Replace("\r\n", "\n").TrimEnd('\r', '\n') + "\n";
                using (var sha = SHA256.Create()) report.fixtureSha256 = BitConverter.ToString(sha.ComputeHash(System.Text.Encoding.UTF8.GetBytes(canonicalJson))).Replace("-", "").ToLowerInvariant();
                Assert.That(report.fixtureSha256, Is.EqualTo(ExpectedHash), "Fixed fixture changed.");
                var data = JsonUtility.FromJson<Data>(System.Text.Encoding.UTF8.GetString(json));
                Assert.That(data.positions.Length, Is.EqualTo(642 * 3));
                Assert.That(data.normals.Length, Is.EqualTo(data.positions.Length));
                Assert.That(data.indices.Length, Is.EqualTo(1280 * 3));
                int count = data.positions.Length / 3;
                var positions = new Vector3[count];
                var normals = new Vector3[count];
                var uv = new Vector2[count];
                Bounds bounds = default;
                for (int i = 0; i < count; i++)
                {
                    positions[i] = Read(data.positions, i); normals[i] = Read(data.normals, i);
                    Assert.That(normals[i].sqrMagnitude, Is.EqualTo(1).Within(.00001));
                    if (i == 0) bounds = new Bounds(positions[i], Vector3.zero); else bounds.Encapsulate(positions[i]);
                }
                var settings = new VirtualGeometryBuildSettings
                {
                    GenerateHierarchy = false, GenerateStreamingPages = false,
                    MaxTrianglesPerCluster = 128, PositionQuantizationBits = bits,
                };
                var output = VirtualGeometryBuilder.Build(new VirtualGeometryMeshInput(positions, normals, uv, new[] { data.indices }), settings);
                Assert.That(output.InputTriangleCount, Is.EqualTo(1280));
                Assert.That(output.LeafTriangleCount, Is.EqualTo(1280));
                Assert.That(output.Page.MaterialCount, Is.EqualTo(1));
                Assert.That(output.Page.Clusters.Length, Is.GreaterThan(1));
                byte[] bytes = output.PageBytes;
                File.WriteAllBytes(pagePath, bytes);
                VirtualGeometryPage page = VirtualGeometryPageCodec.Read(File.ReadAllBytes(pagePath));
                Assert.That(page.Indices.Length, Is.EqualTo(data.indices.Length), "No hierarchy: every input triangle must remain.");
                Assert.That(page.Clusters.Length, Is.EqualTo(output.Page.Clusters.Length));
                Assert.That(page.MaterialCount, Is.EqualTo(1));
                float maxExtent = Mathf.Max(bounds.size.x, Mathf.Max(bounds.size.y, bounds.size.z));
                float tolerance = bits == 0 ? .000001f : maxExtent / ((1 << bits) - 1) * 2f;
                var inputOfVertex = new int[page.Vertices.Length];
                for (int v = 0; v < page.Vertices.Length; v++)
                {
                    var vertex = page.Vertices[v];
                    Assert.That(Finite(vertex.Position) && Finite(vertex.Normal), Is.True);
                    int nearest = -1; float distance = float.PositiveInfinity;
                    for (int i = 0; i < count; i++)
                    {
                        float d = (positions[i] - vertex.Position).sqrMagnitude;
                        if (d < distance) { nearest = i; distance = d; }
                    }
                    Assert.That(Mathf.Sqrt(distance), Is.LessThanOrEqualTo(tolerance), "Converted vertex has no matching input within quantization budget.");
                    Assert.That(Vector3.Distance(vertex.Normal, normals[nearest]), Is.LessThan(.00001f), "Input real mesh normal was not preserved.");
                    inputOfVertex[v] = nearest;
                }
                var triangles = new Dictionary<string, int>();
                for (int i = 0; i < data.indices.Length; i += 3) Add(triangles, Key(data.indices[i], data.indices[i + 1], data.indices[i + 2]));
                var covered = new int[page.Indices.Length];
                foreach (var cluster in page.Clusters)
                {
                    Assert.That(cluster.MaterialSlot, Is.Zero);
                    Assert.That(cluster.IndexCount, Is.InRange(3u, 128u * 3));
                    Assert.That(cluster.IndexCount % 3, Is.Zero);
                    Assert.That((ulong)cluster.FirstIndex + cluster.IndexCount, Is.LessThanOrEqualTo((ulong)page.Indices.Length));
                    Assert.That(Finite(cluster.BoundsCenter) && float.IsFinite(cluster.BoundsRadius) && cluster.BoundsRadius > 0, Is.True);
                    Assert.That(float.IsFinite(cluster.GeometricError) && cluster.GeometricError >= 0, Is.True);
                    for (uint k = 0; k < cluster.IndexCount; k++)
                    {
                        int index = checked((int)(cluster.FirstIndex + k));
                        covered[index]++;
                        uint v = page.Indices[index];
                        Assert.That(v, Is.LessThan((uint)page.Vertices.Length));
                        Assert.That(Vector3.Distance(page.Vertices[v].Position, cluster.BoundsCenter), Is.LessThanOrEqualTo(cluster.BoundsRadius + tolerance));
                    }
                }
                foreach (int coverage in covered) Assert.That(coverage, Is.EqualTo(1), "Cluster ranges overlap or leave an index hole.");
                for (int i = 0; i < page.Indices.Length; i += 3)
                {
                    string key = Key(inputOfVertex[page.Indices[i]], inputOfVertex[page.Indices[i + 1]], inputOfVertex[page.Indices[i + 2]]);
                    Assert.That(triangles.TryGetValue(key, out int remaining) && remaining > 0, Is.True, "Output introduced, duplicated, or reversed a triangle.");
                    triangles[key]--;
                }
                foreach (int remaining in triangles.Values) Assert.That(remaining, Is.Zero, "Input triangle was lost.");
                var expanded = page.Bounds; expanded.Expand(tolerance * 2);
                foreach (var vertex in page.Vertices) Assert.That(expanded.Contains(vertex.Position), Is.True, "Page bounds omit a converted vertex.");
                report.vertices = page.Vertices.Length; report.clusters = page.Clusters.Length;
                report.triangles = page.Indices.Length / 3; report.serializedBytes = bytes.Length;
                report.reason = "Public VG Builder and codec preserve fixed mesh triangles/normals within quantization budget; GPU not tested.";
                CollectionAssert.AreEqual(json, File.ReadAllBytes(fixture), "Fixture source changed during the CPU test.");
                CollectionAssert.AreEqual(json, imported.bytes, "Imported fixture changed during the CPU test.");
                report.status = "Passed";
            }
            catch (Exception e) { if (report.status != "Unavailable") report.status = "Failed"; report.reason = e.ToString(); throw; }
            finally
            {
                try
                {
                    // このrunが作った単一pageだけを削除する。入力fixtureと証拠JSONは保持。
                    if (File.Exists(pagePath)) File.Delete(pagePath);
                    report.transientPageDeleted = !File.Exists(pagePath);
                    if (!report.transientPageDeleted) throw new IOException("Transient page was not deleted.");
                }
                catch (Exception e) { report.status = "Failed"; report.reason += " Cleanup failed: " + e; throw; }
                finally { File.WriteAllText(Path.Combine(folder, "result.json"), JsonUtility.ToJson(report, true)); }
            }
        }

        private static Vector3 Read(float[] a, int i) { var p = new Vector3(a[i * 3], a[i * 3 + 1], a[i * 3 + 2]); Assert.That(Finite(p), Is.True); return p; }
        private static bool Finite(Vector3 p) => float.IsFinite(p.x) && float.IsFinite(p.y) && float.IsFinite(p.z);
        private static void Add(Dictionary<string, int> map, string key) { map.TryGetValue(key, out int count); map[key] = count + 1; }
        // 循環順序だけを正規化し、反転した面を同じ三角形とみなさない。
        private static string Key(int a, int b, int c) { if (b < a && b < c) return b + ":" + c + ":" + a; if (c < a && c < b) return c + ":" + a + ":" + b; return a + ":" + b + ":" + c; }
    }
}
