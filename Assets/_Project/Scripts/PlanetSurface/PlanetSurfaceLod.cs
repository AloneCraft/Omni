using System;
using System.Collections.Generic;
using Omni.BatchRendering;
using UnityEngine;
using UnityEngine.Rendering;
using L = Omni.Logical;
using V = UnityEngine.Vector3;

namespace Omni.PlanetSurface
{
    /// <summary>
    /// カメラ高度に追従してCube-sphereを分割・統合する惑星共通LODです。
    /// EarthToMoonではMoonRootへ付き、宇宙から自由カメラまで同じLogical表面を描きます。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class PlanetSurfaceLod : MonoBehaviour
    {
        private sealed class Node
        {
            internal SurfaceTileKey Key;
            internal Node[] Children;
            internal GameObject Owner;
            internal Mesh Mesh;
            internal MeshRenderer Renderer;
            internal RadialBatchInstanceHandle Handle;
        }

        [SerializeField] private PlanetSurfaceDefinition m_Definition;
        [SerializeField] private Material m_Material;
        [SerializeField] private L.Transform m_Viewer;
        [SerializeField] private MeshRenderer[] m_LegacyRenderers = Array.Empty<MeshRenderer>();
        private readonly Node[] m_Roots = new Node[6];
        private IPlanetSurfaceHeightSource m_HeightSource;
        private L.Transform m_PlanetPose;
        private Camera m_Camera;
        private bool m_Initialized;
        private bool m_HasPrewarmedDirection;
        private bool m_LockPrewarmedSurface;
        private SurfaceTileKey[] m_PrewarmedMaximumKeys = Array.Empty<SurfaceTileKey>();
        private const int PrewarmLockLevel = 8;
        private PlanetSurfaceDiagnostics m_Diagnostics;

        /// <summary>現在のLOD状態をHUDや自動検証から読み取ります。</summary>
        public PlanetSurfaceDiagnostics Diagnostics => m_Diagnostics;

        /// <summary>定義、材質、視点、標高正本と旧表面を設定して初期化します。</summary>
        public void Initialize(
            PlanetSurfaceDefinition definition,
            Material material,
            L.Transform viewer,
            IPlanetSurfaceHeightSource heightSource,
            MeshRenderer[] legacyRenderers,
            V? prewarmDirection = null,
            bool lockPrewarmedSurface = false)
        {
            if (m_Initialized)
            {
                Shutdown();
            }
            m_Definition = definition != null ? definition : throw new ArgumentNullException(nameof(definition));
            m_Material = material != null ? material : throw new ArgumentNullException(nameof(material));
            m_Viewer = viewer != null ? viewer : throw new ArgumentNullException(nameof(viewer));
            m_HeightSource = heightSource ?? throw new ArgumentNullException(nameof(heightSource));
            m_LockPrewarmedSurface = lockPrewarmedSurface;
            m_LegacyRenderers = legacyRenderers ?? Array.Empty<MeshRenderer>();
            m_PlanetPose = GetComponent<L.Transform>();
            if (m_PlanetPose == null)
            {
                throw new InvalidOperationException("PlanetSurfaceLodは天体中心のLogical Transformを必要とします。");
            }
            m_Camera = m_Viewer.GetComponent<Camera>();
            if (m_Camera == null)
            {
                m_Camera = Camera.main;
            }
            for (int face = 0; face < 6; face++)
            {
                m_Roots[face] = CreateNode(new SurfaceTileKey(face, 0, 0, 0));
            }
            if (prewarmDirection.HasValue && prewarmDirection.Value.sqrMagnitude > 0.0f)
            {
                Prewarm(prewarmDirection.Value.normalized);
            }
            SetLegacyVisible(false);
            m_Initialized = true;
            UpdateDiagnostics(0.0, 0);
        }

        private void Update()
        {
            if (!m_Initialized || !TryGetViewerLocal(out V viewerLocal))
            {
                return;
            }
            double altitude = Math.Max(0.0, viewerLocal.magnitude - m_Definition.RadiusMeters);
            int requestedLevel = DesiredLevel(altitude);
            if (m_LockPrewarmedSurface && m_HasPrewarmedDirection)
            {
                UpdateDiagnostics(altitude, requestedLevel);
                return;
            }
            int desiredLevel = requestedLevel;
            DirectionToFaceUv(viewerLocal.normalized, out int face, out double u, out double v);
            int scale = 1 << desiredLevel;
            int targetX = Math.Clamp((int)(u * scale), 0, scale - 1);
            int targetY = Math.Clamp((int)(v * scale), 0, scale - 1);
            if (TryUsePrewarmedBranch(
                    viewerLocal.normalized,
                    requestedLevel,
                    out SurfaceTileKey prewarmed))
            {
                face = prewarmed.Face;
                desiredLevel = prewarmed.Level;
                targetX = prewarmed.X;
                targetY = prewarmed.Y;
            }
            int updates = m_Definition.UpdatesPerFrame;
            while (updates-- > 0)
            {
                if (CollapseOneStaleBranch(face, desiredLevel, targetX, targetY))
                {
                    continue;
                }
                if (!SplitOneTargetBranch(face, desiredLevel, targetX, targetY))
                {
                    break;
                }
            }
            UpdateDiagnostics(altitude, requestedLevel);
        }

        private void Prewarm(V direction)
        {
            DirectionToFaceUv(direction, out int face, out double u, out double v);
            int level = m_Definition.MaximumLevel;
            int scale = 1 << level;
            int x = Math.Clamp((int)(u * scale), 0, scale - 1);
            int y = Math.Clamp((int)(v * scale), 0, scale - 1);
            var keys = new List<SurfaceTileKey>(9);
            for (int offsetY = -1; offsetY <= 1; offsetY++)
            {
                for (int offsetX = -1; offsetX <= 1; offsetX++)
                {
                    int tileX = x + offsetX;
                    int tileY = y + offsetY;
                    if (tileX < 0 || tileY < 0 || tileX >= scale || tileY >= scale)
                    {
                        continue;
                    }
                    var key = new SurfaceTileKey(face, level, tileX, tileY);
                    keys.Add(key);
                    while (SplitOneTargetBranch(face, level, tileX, tileY))
                    {
                    }
                }
            }
            m_PrewarmedMaximumKeys = keys.ToArray();
            m_HasPrewarmedDirection = true;
        }

        private bool TryUsePrewarmedBranch(
            V viewerDirection,
            int requestedLevel,
            out SurfaceTileKey key)
        {
            key = default;
            if (!m_HasPrewarmedDirection)
            {
                return false;
            }
            if (requestedLevel <= Math.Min(PrewarmLockLevel, m_Definition.MaximumLevel))
            {
                key = m_PrewarmedMaximumKeys[0];
                return true;
            }
            DirectionToFaceUv(viewerDirection, out int face, out double u, out double v);
            int level = m_Definition.MaximumLevel;
            int scale = 1 << level;
            int x = Math.Clamp((int)(u * scale), 0, scale - 1);
            int y = Math.Clamp((int)(v * scale), 0, scale - 1);
            var viewerKey = new SurfaceTileKey(face, level, x, y);
            foreach (SurfaceTileKey prewarmed in m_PrewarmedMaximumKeys)
            {
                if (prewarmed.Equals(viewerKey))
                {
                    key = prewarmed;
                    return true;
                }
            }
            return false;
        }

        private void OnDisable()
        {
            if (m_Initialized)
            {
                Shutdown();
            }
        }

        private void OnDestroy()
        {
            if (m_Initialized)
            {
                Shutdown();
            }
        }

        private bool SplitOneTargetBranch(int face, int level, int x, int y)
        {
            Node node = m_Roots[face];
            while (node.Key.Level < level)
            {
                if (node.Children == null)
                {
                    Split(node);
                    return true;
                }
                int shift = level - node.Key.Level - 1;
                node = node.Children[(((y >> shift) & 1) * 2) + ((x >> shift) & 1)];
            }
            return false;
        }

        private bool CollapseOneStaleBranch(int face, int level, int x, int y)
        {
            foreach (Node root in m_Roots)
            {
                if (CollapseOneStaleBranch(root, face, level, x, y))
                {
                    return true;
                }
            }
            return false;
        }

        private bool CollapseOneStaleBranch(Node node, int face, int level, int x, int y)
        {
            if (node.Children == null)
            {
                return false;
            }
            if (!Contains(node.Key, face, level, x, y) || node.Key.Level >= level)
            {
                Merge(node);
                return true;
            }
            int shift = level - node.Key.Level - 1;
            int targetChild = (((y >> shift) & 1) * 2) + ((x >> shift) & 1);
            for (int index = 0; index < 4; index++)
            {
                if (index != targetChild && node.Children[index].Children != null)
                {
                    Merge(node.Children[index]);
                    return true;
                }
            }
            return CollapseOneStaleBranch(node.Children[targetChild], face, level, x, y);
        }

        private static bool Contains(SurfaceTileKey key, int face, int level, int x, int y)
        {
            if (key.Face != face || key.Level > level)
            {
                return false;
            }
            int shift = level - key.Level;
            return (x >> shift) == key.X && (y >> shift) == key.Y;
        }

        private void Split(Node parent)
        {
            parent.Children = new Node[4];
            for (int y = 0; y < 2; y++)
            {
                for (int x = 0; x < 2; x++)
                {
                    parent.Children[y * 2 + x] = CreateNode(parent.Key.Child(x, y));
                }
            }
            SetNodeVisible(parent, false);
        }

        private void Merge(Node parent)
        {
            if (parent.Children == null)
            {
                return;
            }
            foreach (Node child in parent.Children)
            {
                DestroyNode(child);
            }
            parent.Children = null;
            SetNodeVisible(parent, true);
        }

        private Node CreateNode(SurfaceTileKey key)
        {
            Mesh mesh = BuildMesh(key, out V center);
            var owner = new GameObject($"PlanetSurface {key}") { hideFlags = HideFlags.DontSave };
            owner.transform.SetParent(transform, false);
            var logical = owner.AddComponent<L.Transform>();
            logical.LocalPosition = Logical(center.x, center.y, center.z);
            logical.SyncUnityTransform();
            owner.AddComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = owner.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = m_Material;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            return new Node
            {
                Key = key,
                Owner = owner,
                Mesh = mesh,
                Renderer = renderer,
                Handle = RadialBatchRendererRegistry.Register(renderer)
            };
        }

        private Mesh BuildMesh(SurfaceTileKey key, out V center)
        {
            int resolution = m_Definition.GridResolution;
            int surfaceVertexCount = (resolution + 1) * (resolution + 1);
            int skirtVertexCount = (resolution + 1) * 4;
            var vertices = new V[surfaceVertexCount + skirtVertexCount];
            var normals = new V[vertices.Length];
            var tangents = new Vector4[vertices.Length];
            var uv = new Vector2[vertices.Length];
            var directions = new V[vertices.Length];
            int scale = 1 << key.Level;
            double minU = -1.0 + 2.0 * key.X / scale;
            double maxU = -1.0 + 2.0 * (key.X + 1) / scale;
            double minV = -1.0 + 2.0 * key.Y / scale;
            double maxV = -1.0 + 2.0 * (key.Y + 1) / scale;
            V centerDirection = CubeDirection(key.Face, (minU + maxU) * 0.5, (minV + maxV) * 0.5);
            double centerHeight = m_HeightSource.SampleHeightMeters(
                centerDirection.x, centerDirection.y, centerDirection.z);
            center = centerDirection * (float)(m_Definition.RadiusMeters + centerHeight);
            double centerTextureU = LongitudeU(centerDirection);

            for (int row = 0; row <= resolution; row++)
            {
                double cubeV = Lerp(minV, maxV, row / (double)resolution);
                for (int column = 0; column <= resolution; column++)
                {
                    double cubeU = Lerp(minU, maxU, column / (double)resolution);
                    V direction = CubeDirection(key.Face, cubeU, cubeV);
                    double height = m_HeightSource.SampleHeightMeters(
                        direction.x, direction.y, direction.z);
                    int index = row * (resolution + 1) + column;
                    vertices[index] = direction *
                        (float)(m_Definition.RadiusMeters + height) - center;
                    directions[index] = direction;
                    tangents[index] = LongitudeTangent(direction);
                    double textureU = LongitudeU(direction);
                    if (textureU - centerTextureU > 0.5)
                    {
                        textureU -= 1.0;
                    }
                    else if (textureU - centerTextureU < -0.5)
                    {
                        textureU += 1.0;
                    }
                    uv[index] = new Vector2(
                        (float)textureU,
                        (float)(Math.Asin(direction.z) / Math.PI + 0.5));
                }
            }

            // 変位後の隣接頂点から法線を求め、標高の傾斜を照明へ反映します。
            // Cube面ごとのUV向きは異なるため、常に半径外向きかを確認して反転します。
            for (int row = 0; row <= resolution; row++)
            {
                int previousRow = Math.Max(0, row - 1);
                int nextRow = Math.Min(resolution, row + 1);
                for (int column = 0; column <= resolution; column++)
                {
                    int previousColumn = Math.Max(0, column - 1);
                    int nextColumn = Math.Min(resolution, column + 1);
                    int index = row * (resolution + 1) + column;
                    V across = vertices[row * (resolution + 1) + nextColumn] -
                        vertices[row * (resolution + 1) + previousColumn];
                    V vertical = vertices[nextRow * (resolution + 1) + column] -
                        vertices[previousRow * (resolution + 1) + column];
                    V normal = V.Cross(vertical, across);
                    if (normal.sqrMagnitude < 1.0e-12f)
                    {
                        normal = directions[index];
                    }
                    else
                    {
                        normal.Normalize();
                        if (V.Dot(normal, directions[index]) < 0.0f)
                        {
                            normal = -normal;
                        }
                    }
                    normals[index] = normal;
                }
            }

            double patchSpan = 2.0 * m_Definition.RadiusMeters / scale;
            float skirtDepth = (float)Math.Max(
                2.0,
                patchSpan / resolution * m_Definition.SkirtDepthScale);
            int skirtCursor = surfaceVertexCount;
            for (int edge = 0; edge < 4; edge++)
            {
                for (int step = 0; step <= resolution; step++)
                {
                    int source = EdgeVertexIndex(edge, step, resolution);
                    vertices[skirtCursor] = vertices[source] - directions[source] * skirtDepth;
                    directions[skirtCursor] = directions[source];
                    normals[skirtCursor] = normals[source];
                    tangents[skirtCursor] = tangents[source];
                    uv[skirtCursor] = uv[source];
                    skirtCursor++;
                }
            }

            var triangles = new List<int>(
                resolution * resolution * 6 + resolution * 48);
            for (int row = 0; row < resolution; row++)
            {
                for (int column = 0; column < resolution; column++)
                {
                    int a = row * (resolution + 1) + column;
                    int b = a + 1;
                    int c = a + resolution + 1;
                    int d = c + 1;
                    if (V.Dot(
                            V.Cross(vertices[c] - vertices[a], vertices[b] - vertices[a]),
                            centerDirection) > 0.0f)
                    {
                        AddQuad(triangles, a, c, b, d);
                    }
                    else
                    {
                        AddQuad(triangles, a, b, c, d);
                    }
                }
            }

            for (int edge = 0; edge < 4; edge++)
            {
                int skirtStart = surfaceVertexCount + edge * (resolution + 1);
                for (int step = 0; step < resolution; step++)
                {
                    int topA = EdgeVertexIndex(edge, step, resolution);
                    int topB = EdgeVertexIndex(edge, step + 1, resolution);
                    int lowA = skirtStart + step;
                    int lowB = skirtStart + step + 1;
                    AddQuad(triangles, topA, topB, lowA, lowB);
                    AddQuad(triangles, topA, lowA, topB, lowB);
                }
            }

            var mesh = new Mesh
            {
                name = $"PlanetSurface_{key}",
                indexFormat = vertices.Length > ushort.MaxValue
                    ? IndexFormat.UInt32
                    : IndexFormat.UInt16,
                hideFlags = HideFlags.DontSave
            };
            mesh.vertices = vertices;
            mesh.normals = normals;
            mesh.tangents = tangents;
            mesh.uv = uv;
            mesh.SetTriangles(triangles, 0, true);
            mesh.RecalculateBounds();
            Bounds bounds = mesh.bounds;
            bounds.Expand((float)(
                m_HeightSource.MaximumAbsoluteHeightMeters * 2.0 + skirtDepth * 2.0));
            mesh.bounds = bounds;
            return mesh;
        }

        private static int EdgeVertexIndex(int edge, int step, int resolution)
        {
            return edge switch
            {
                0 => step,
                1 => step * (resolution + 1) + resolution,
                2 => resolution * (resolution + 1) + resolution - step,
                _ => (resolution - step) * (resolution + 1)
            };
        }

        private static void AddQuad(List<int> triangles, int a, int b, int c, int d)
        {
            triangles.Add(a);
            triangles.Add(b);
            triangles.Add(c);
            triangles.Add(c);
            triangles.Add(b);
            triangles.Add(d);
        }

        private void DestroyNode(Node node)
        {
            if (node.Children != null)
            {
                foreach (Node child in node.Children)
                {
                    DestroyNode(child);
                }
            }
            if (node.Handle.IsValid)
            {
                RadialBatchRendererRegistry.Unregister(node.Handle);
            }
            if (node.Owner != null)
            {
                Destroy(node.Owner);
            }
            if (node.Mesh != null)
            {
                Destroy(node.Mesh);
            }
        }

        private static void SetNodeVisible(Node node, bool visible)
        {
            if (node.Renderer == null || node.Renderer.enabled == visible)
            {
                return;
            }
            node.Renderer.enabled = visible;
            RadialBatchRendererRegistry.MarkDirty(node.Handle, RadialBatchDirtyFlags.Visibility);
        }

        private void Shutdown()
        {
            for (int index = 0; index < m_Roots.Length; index++)
            {
                if (m_Roots[index] != null)
                {
                    DestroyNode(m_Roots[index]);
                    m_Roots[index] = null;
                }
            }
            SetLegacyVisible(true);
            m_Initialized = false;
            m_HasPrewarmedDirection = false;
            m_LockPrewarmedSurface = false;
            m_PrewarmedMaximumKeys = Array.Empty<SurfaceTileKey>();
            m_HeightSource = null;
        }

        private void SetLegacyVisible(bool visible)
        {
            foreach (MeshRenderer renderer in m_LegacyRenderers)
            {
                if (renderer != null)
                {
                    renderer.enabled = visible;
                }
            }
        }

        private bool TryGetViewerLocal(out V viewerLocal)
        {
            viewerLocal = default;
            if (m_Viewer == null || m_PlanetPose == null ||
                !m_Viewer.TryGetWorld(out L.Position3 viewerWorld, out _, out _) ||
                !m_PlanetPose.TryGetWorld(
                    out L.Position3 planetWorld,
                    out L.Quaternion planetRotation,
                    out _) ||
                !L.Vector3.TrySubtract(viewerWorld.Value, planetWorld.Value, out L.Vector3 delta) ||
                !TryRead(delta.X, out double x) ||
                !TryRead(delta.Y, out double y) ||
                !TryRead(delta.Z, out double z))
            {
                return false;
            }
            Quaternion inverse = Quaternion.Inverse(ToUnity(planetRotation));
            viewerLocal = inverse * new V((float)x, (float)y, (float)z);
            return viewerLocal.sqrMagnitude > 0.0f;
        }

        private int DesiredLevel(double altitude)
        {
            double pixels = Math.Max(1, m_Camera != null ? m_Camera.pixelHeight : 1080);
            double fov = (m_Camera != null ? m_Camera.fieldOfView : 55.0) * Math.PI / 180.0;
            double metersPerPixel = 2.0 * Math.Max(altitude, 1.0) *
                Math.Tan(fov * 0.5) / pixels;
            double targetCell = Math.Max(1.0, metersPerPixel * m_Definition.TargetCellPixels);
            double rootCell = 2.0 * m_Definition.RadiusMeters / m_Definition.GridResolution;
            int level = (int)Math.Ceiling(Math.Log(rootCell / targetCell, 2.0));
            return Math.Clamp(level, 0, m_Definition.MaximumLevel);
        }

        private void UpdateDiagnostics(double altitude, int desiredLevel)
        {
            int leaves = 0;
            int renderers = 0;
            int deepest = 0;
            foreach (Node root in m_Roots)
            {
                Count(root, ref leaves, ref renderers, ref deepest);
            }
            m_Diagnostics = new PlanetSurfaceDiagnostics(
                leaves, renderers, deepest, altitude, desiredLevel);
        }

        private static void Count(Node node, ref int leaves, ref int renderers, ref int deepest)
        {
            if (node == null)
            {
                return;
            }
            renderers++;
            deepest = Math.Max(deepest, node.Key.Level);
            if (node.Children == null)
            {
                leaves++;
                return;
            }
            foreach (Node child in node.Children)
            {
                Count(child, ref leaves, ref renderers, ref deepest);
            }
        }

        private static V CubeDirection(int face, double a, double b)
        {
            V value = face switch
            {
                0 => new V((float)a, 1.0f, (float)b),
                1 => new V((float)a, -1.0f, (float)b),
                2 => new V(1.0f, (float)a, (float)b),
                3 => new V(-1.0f, (float)a, (float)b),
                4 => new V((float)a, (float)b, 1.0f),
                _ => new V((float)a, (float)b, -1.0f)
            };
            return value.normalized;
        }

        private static void DirectionToFaceUv(V direction, out int face, out double u, out double v)
        {
            double ax = Math.Abs(direction.x);
            double ay = Math.Abs(direction.y);
            double az = Math.Abs(direction.z);
            double a;
            double b;
            if (ay >= ax && ay >= az)
            {
                face = direction.y >= 0.0f ? 0 : 1;
                a = direction.x / ay;
                b = direction.z / ay;
            }
            else if (ax >= az)
            {
                face = direction.x >= 0.0f ? 2 : 3;
                a = direction.y / ax;
                b = direction.z / ax;
            }
            else
            {
                face = direction.z >= 0.0f ? 4 : 5;
                a = direction.x / az;
                b = direction.y / az;
            }
            u = Math.Clamp(a * 0.5 + 0.5, 0.0, 1.0 - double.Epsilon);
            v = Math.Clamp(b * 0.5 + 0.5, 0.0, 1.0 - double.Epsilon);
        }

        private static double LongitudeU(V direction) =>
            Math.Atan2(direction.x, direction.y) / (2.0 * Math.PI) + 0.5;

        private static Vector4 LongitudeTangent(V direction)
        {
            V tangent = V.Cross(V.forward, direction);
            if (tangent.sqrMagnitude < 1.0e-8f)
            {
                tangent = V.right;
            }
            else
            {
                tangent.Normalize();
            }
            return new Vector4(tangent.x, tangent.y, tangent.z, 1.0f);
        }

        private static L.Vector3 Logical(double x, double y, double z)
        {
            if (!TryWrite(x, out L.Scalar lx) ||
                !TryWrite(y, out L.Scalar ly) ||
                !TryWrite(z, out L.Scalar lz))
            {
                throw new ArithmeticException("惑星パッチのLogical座標変換に失敗しました。");
            }
            return new L.Vector3(lx, ly, lz);
        }

        private static Quaternion ToUnity(L.Quaternion rotation)
        {
            if (!L.Quaternion.TryRotate(rotation, Logical(0, 0, 1), out L.Vector3 forward) ||
                !L.Quaternion.TryRotate(rotation, Logical(0, 1, 0), out L.Vector3 up) ||
                !TryRead(forward.X, out double fx) ||
                !TryRead(forward.Y, out double fy) ||
                !TryRead(forward.Z, out double fz) ||
                !TryRead(up.X, out double ux) ||
                !TryRead(up.Y, out double uy) ||
                !TryRead(up.Z, out double uz))
            {
                return Quaternion.identity;
            }
            return Quaternion.LookRotation(
                new V((float)fx, (float)fy, (float)fz),
                new V((float)ux, (float)uy, (float)uz));
        }

        private static bool TryWrite(double value, out L.Scalar result)
        {
            return L.Scalar.TryFromDouble(value, out result);
        }

        private static bool TryRead(L.Scalar value, out double result) =>
            value.TryToDouble(out result);

        private static double Lerp(double a, double b, double t) => a + (b - a) * t;
    }
}
