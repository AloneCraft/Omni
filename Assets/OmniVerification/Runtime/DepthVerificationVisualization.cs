using System.Collections.Generic;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Omni.Verification
{
    /// <summary>
    /// 基準カメラには映らずScene Viewから見える、元辺・ワープ辺・曲線・接続線を生成します。
    /// </summary>
    public static class DepthVerificationVisualization
    {
        private const int DebugLayer = 2;

        /// <summary>Controllerの現在条件から補助線Meshを再生成します。</summary>
        public static void Rebuild(DepthVerificationController controller)
        {
            if (controller == null || controller.VisualizationRoot == null ||
                controller.FixturesRoot == null || controller.ReferenceCamera == null)
            {
                return;
            }

            Clear(controller.VisualizationRoot);
            RadialSettings settings = ResolveSettings(controller);
            var original = new List<Vector3>();
            var warped = new List<Vector3>();
            var sampled = new List<Vector3>();
            var connections = new List<Vector3>();

            foreach (DepthVerificationMeshMarker marker in
                     controller.FixturesRoot.GetComponentsInChildren<DepthVerificationMeshMarker>(false))
            {
                AppendMarker(
                    marker,
                    controller.ReferenceCamera.transform.position,
                    in settings,
                    controller.SamplesPerEdge,
                    original,
                    warped,
                    sampled,
                    connections);
            }

            if (controller.ShowOriginalEdges)
            {
                CreateLines(controller.VisualizationRoot, "Original edges (cyan)", original,
                    controller.OriginalEdgeMaterial);
            }
            if (controller.ShowWarpedEdges)
            {
                CreateLines(controller.VisualizationRoot, "Warped raster edges (orange)", warped,
                    controller.WarpedEdgeMaterial);
            }
            if (controller.ShowSampledCurves)
            {
                CreateLines(controller.VisualizationRoot, "Individually warped edge samples (magenta)", sampled,
                    controller.SampledCurveMaterial);
            }
            if (controller.ShowConnections)
            {
                CreateLines(controller.VisualizationRoot, "Original to warped vertices", connections,
                    controller.ConnectionMaterial);
            }
        }

        private static RadialSettings ResolveSettings(DepthVerificationController controller)
        {
            RadialCamera radial = controller.RadialCamera;
            if (radial == null || !radial.enabled)
            {
                return new RadialSettings(
                    RadialMode.ThresholdLinearLog,
                    100f * Mathf.Log(2f),
                    100f,
                    0f);
            }

            return new RadialSettings(
                radial.mode,
                radial.EffectiveRadialScale,
                radial.linearRadius,
                radial.EffectiveLog2ViewScale);
        }

        private static void AppendMarker(
            DepthVerificationMeshMarker marker,
            Vector3 cameraPosition,
            in RadialSettings settings,
            int samplesPerEdge,
            List<Vector3> original,
            List<Vector3> warped,
            List<Vector3> sampled,
            List<Vector3> connections)
        {
            MeshFilter filter = marker.MeshFilter;
            Mesh mesh = filter != null ? filter.sharedMesh : null;
            if (mesh == null)
            {
                return;
            }

            Vector3[] vertices = mesh.vertices;
            int[] indices = mesh.GetIndices(0);
            var edges = new HashSet<ulong>();
            for (int triangle = 0; triangle + 2 < indices.Length; triangle += 3)
            {
                AddEdge(edges, indices[triangle], indices[triangle + 1]);
                AddEdge(edges, indices[triangle + 1], indices[triangle + 2]);
                AddEdge(edges, indices[triangle + 2], indices[triangle]);
            }

            int stride = Mathf.Max(1, Mathf.CeilToInt(edges.Count / (float)marker.MaximumEdges));
            int edgeIndex = 0;
            var connectedVertices = new HashSet<int>();
            foreach (ulong edge in edges)
            {
                if (edgeIndex++ % stride != 0)
                {
                    continue;
                }

                int aIndex = (int)(edge >> 32);
                int bIndex = (int)(edge & 0xffffffffu);
                Vector3 a = filter.transform.TransformPoint(vertices[aIndex]);
                Vector3 b = filter.transform.TransformPoint(vertices[bIndex]);
                Vector3 mappedA = DepthVerificationMath.MapWorldPoint(in settings, cameraPosition, a);
                Vector3 mappedB = DepthVerificationMath.MapWorldPoint(in settings, cameraPosition, b);
                AddSegment(original, a, b);
                AddSegment(warped, mappedA, mappedB);

                Vector3 previous = mappedA;
                for (int sample = 1; sample <= samplesPerEdge; sample++)
                {
                    Vector3 point = Vector3.Lerp(a, b, sample / (float)samplesPerEdge);
                    Vector3 mapped = DepthVerificationMath.MapWorldPoint(
                        in settings, cameraPosition, point);
                    AddSegment(sampled, previous, mapped);
                    previous = mapped;
                }

                if (connectedVertices.Add(aIndex))
                {
                    AddSegment(connections, a, mappedA);
                }
                if (connectedVertices.Add(bIndex))
                {
                    AddSegment(connections, b, mappedB);
                }
            }
        }

        private static void AddEdge(HashSet<ulong> edges, int first, int second)
        {
            uint minimum = (uint)Mathf.Min(first, second);
            uint maximum = (uint)Mathf.Max(first, second);
            edges.Add(((ulong)minimum << 32) | maximum);
        }

        private static void AddSegment(List<Vector3> lines, Vector3 start, Vector3 end)
        {
            lines.Add(start);
            lines.Add(end);
        }

        private static void CreateLines(
            Transform parent,
            string name,
            List<Vector3> vertices,
            Material material)
        {
            if (vertices.Count == 0 || material == null)
            {
                return;
            }

            var owner = new GameObject(name);
            owner.layer = DebugLayer;
            owner.hideFlags = HideFlags.DontSave;
            owner.transform.SetParent(parent, false);
            var mesh = new Mesh
            {
                name = name + " Mesh",
                hideFlags = HideFlags.DontSave,
            };
            mesh.SetVertices(vertices);
            var indices = new int[vertices.Count];
            for (int index = 0; index < indices.Length; index++)
            {
                indices[index] = index;
            }
            mesh.SetIndices(indices, MeshTopology.Lines, 0, false);
            mesh.bounds = new Bounds(Vector3.zero, Vector3.one * 1.0e7f);
            owner.AddComponent<MeshFilter>().sharedMesh = mesh;
            owner.AddComponent<MeshRenderer>().sharedMaterial = material;
        }

        private static void Clear(Transform root)
        {
            for (int index = root.childCount - 1; index >= 0; index--)
            {
                GameObject child = root.GetChild(index).gameObject;
                MeshFilter filter = child.GetComponent<MeshFilter>();
                if (filter != null && filter.sharedMesh != null &&
                    (filter.sharedMesh.hideFlags & HideFlags.DontSave) != 0)
                {
                    Object.DestroyImmediate(filter.sharedMesh);
                }

                if (Application.isPlaying)
                {
                    Object.Destroy(child);
                }
                else
                {
                    Object.DestroyImmediate(child);
                }
            }
        }
    }
}
