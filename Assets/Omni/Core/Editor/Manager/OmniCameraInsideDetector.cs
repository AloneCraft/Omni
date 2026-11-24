using System.Collections.Generic;
using Unity.Mathematics;
using UnityEngine;

namespace Omni.Editor.Manager
{
    /// <summary>
    /// カメラが中身の詰まった物の内側にあるかを確かめます。内側にあると、面が全部裏向きになり、
    /// Game ViewにもScene Viewにも何も写りません（2026-11-24、Moonの保存されたカメラが月の中心にあった）。
    /// </summary>
    /// <remarks>
    /// <para>
    /// 判定は2種類です。
    /// <list type="number">
    /// <item>Rendererを持たない物（惑星の地表など）は、<see cref="Omni.Logical.ISolidVolumeSource"/>が返す
    /// 「確実に内側の球」の中か。</item>
    /// <item>MeshRendererは、Meshの箱に内接する楕円体の中で、しかもカメラから見て面の
    /// <see cref="BackFacingThreshold"/>以上が裏向きか。コックピットのように内側から見るよう作った物は、
    /// 面がカメラの方を向くので内側とみなしません。半透明（RenderQueue 2500以上）と、両面・表裏逆の材質
    /// （<c>_Cull</c>が背面以外）の物は、内側から見るのが普通なので対象から外します。</item>
    /// </list>
    /// </para>
    /// <para>
    /// 位置はLogicalの差で求め、物の向きと大きさで割り戻してMeshの座標へ直します。宇宙の大きさ（10²³ m）でも
    /// floatが溢れないよう、一番大きい成分で割ってから逆行列を求めます。
    /// </para>
    /// </remarks>
    public static class OmniCameraInsideDetector
    {
        /// <summary>カメラから見て、この割合以上の面が裏向きなら、閉じた物の内側とみなします。</summary>
        internal const float BackFacingThreshold = 0.95f;

        /// <summary>裏向きの割合を数える三角形の上限（大きなMeshは間引いて数えます）。</summary>
        internal const int MaxSampledTriangles = 20000;

        private static readonly Dictionary<Mesh, (int VertexCount, Vector3[] Vertices, int[] Triangles)> s_MeshCache = new();

        /// <summary>判定の結果です。</summary>
        public readonly struct Finding
        {
            internal Finding(Camera camera, Component enclosing, string detail)
            {
                Camera = camera;
                Enclosing = enclosing;
                Detail = detail;
            }

            /// <summary>内側にあるカメラです。</summary>
            public Camera Camera { get; }

            /// <summary>カメラを包んでいる物です。</summary>
            public Component Enclosing { get; }

            /// <summary>判定の詳しい値（Consoleと診断用）。</summary>
            public string Detail { get; }
        }

        /// <summary>読み込み中のSceneで、物の内側にある有効なGame用カメラを1つ探します。</summary>
        public static bool TryFind(out Finding finding)
        {
            finding = default;
            MonoBehaviour[] behaviours = null;
            MeshRenderer[] renderers = null;
            foreach (Camera camera in Object.FindObjectsByType<Camera>())
            {
                if (camera == null || !camera.isActiveAndEnabled || camera.cameraType != CameraType.Game)
                {
                    continue;
                }

                behaviours ??= Object.FindObjectsByType<MonoBehaviour>();
                renderers ??= Object.FindObjectsByType<MeshRenderer>();
                if (TryFindFor(camera, behaviours, renderers, out finding))
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// 1台のカメラが、渡した物（中身の詰まった物の部品とMeshRenderer）のどれかの内側にあるかを確かめます。
        /// </summary>
        internal static bool TryFindFor(
            Camera camera, IReadOnlyList<MonoBehaviour> behaviours, IReadOnlyList<MeshRenderer> renderers, out Finding finding)
        {
            finding = default;
            if (camera == null || !Omni.Logical.RenderPose.TryResolve(camera.transform, out Omni.Logical.RenderPose eyePose))
            {
                return false;
            }

            foreach (MonoBehaviour behaviour in behaviours)
            {
                if (behaviour is Omni.Logical.ISolidVolumeSource solid && behaviour.isActiveAndEnabled &&
                    IsInsideSolid(behaviour.transform, solid, in eyePose.Position, out float radius))
                {
                    finding = new Finding(camera, behaviour, "solid sphere radius=" + radius.ToString("G4", System.Globalization.CultureInfo.InvariantCulture));
                    return true;
                }
            }

            foreach (MeshRenderer renderer in renderers)
            {
                if (renderer == null || !renderer.enabled || !renderer.gameObject.activeInHierarchy ||
                    !IsOpaqueSingleSided(renderer) ||
                    !renderer.TryGetComponent(out MeshFilter filter) || filter.sharedMesh == null ||
                    !filter.sharedMesh.isReadable ||
                    !TryLocalPoint(renderer.transform, in eyePose.Position, out float3 local, out bool mirrored) ||
                    !IsInsideInscribedEllipsoid(local, filter.sharedMesh.bounds))
                {
                    continue;
                }

                float backFacing = BackFacingFraction(filter.sharedMesh, local, mirrored);
                if (backFacing >= BackFacingThreshold)
                {
                    finding = new Finding(camera, renderer, "backFacing=" + backFacing.ToString("P1", System.Globalization.CultureInfo.InvariantCulture));
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// Logicalの目の位置を、<paramref name="target"/>の姿勢（向きと大きさを含む）の局所座標へ直します。
        /// <paramref name="mirrored"/>は、大きさに負があって面の表裏が入れ替わるときtrueです。
        /// </summary>
        internal static bool TryLocalPoint(Transform target, in Omni.Logical.Position3 eye, out float3 local, out bool mirrored)
        {
            local = default;
            mirrored = false;
            if (target == null ||
                !Omni.Logical.RenderPose.TryResolve(target, out Omni.Logical.RenderPose pose) ||
                !Omni.Logical.Position3.TryDifference(eye, pose.Position, out Omni.Logical.Vector3 difference) ||
                !difference.TryToFloat3(out float3 offset) ||
                !TryBasisToFloat(in pose.Basis, out float3x3 basis))
            {
                return false;
            }

            return TrySolve(basis, offset, out local, out mirrored);
        }

        /// <summary>
        /// <c>basis × local = offset</c>を解きます。成分が宇宙の大きさでも溢れないよう、一番大きい成分で割ってから解きます。
        /// </summary>
        internal static bool TrySolve(float3x3 basis, float3 offset, out float3 local, out bool mirrored)
        {
            local = default;
            mirrored = false;
            float largest = math.max(
                math.cmax(math.abs(basis.c0)),
                math.max(math.cmax(math.abs(basis.c1)), math.cmax(math.abs(basis.c2))));
            if (!(largest > 0.0f) || !float.IsFinite(largest))
            {
                return false;
            }

            float3x3 normalized = basis * (1.0f / largest);
            float determinant = math.determinant(normalized);
            if (!(math.abs(determinant) > 1.0e-12f))
            {
                return false;
            }

            local = math.mul(math.inverse(normalized), offset / largest);
            mirrored = determinant < 0.0f;
            return math.all(math.isfinite(local));
        }

        /// <summary>目が、<paramref name="owner"/>の姿勢で置いた「確実に内側の球」の中にあるかを返します。</summary>
        internal static bool IsInsideSolid(
            Transform owner, Omni.Logical.ISolidVolumeSource solid, in Omni.Logical.Position3 eye, out float radius)
        {
            radius = 0.0f;
            return solid != null &&
                solid.TryGetSolidLocalSphere(out Vector3 center, out radius) &&
                TryLocalPoint(owner, in eye, out float3 local, out _) &&
                IsInsideSphere(local, center, radius);
        }

        /// <summary>局所座標の点が、球の内側にあるかを返します。</summary>
        internal static bool IsInsideSphere(float3 local, Vector3 center, float radius)
        {
            if (!(radius > 0.0f) || !float.IsFinite(radius))
            {
                return false;
            }

            float3 normalized = (local - (float3)center) / radius;
            return math.lengthsq(normalized) < 1.0f;
        }

        /// <summary>局所座標の点が、箱に内接する楕円体の内側にあるかを返します（箱の角の近くで誤らないため）。</summary>
        internal static bool IsInsideInscribedEllipsoid(float3 local, Bounds bounds)
        {
            float3 extents = bounds.extents;
            if (math.cmin(extents) <= 0.0f)
            {
                // 平らな物（Plane・Quad）は中身が無いので、内側にはなりません。
                return false;
            }

            float3 normalized = (local - (float3)bounds.center) / extents;
            return math.lengthsq(normalized) < 1.0f;
        }

        /// <summary>
        /// 局所座標の目から見て、裏向きの三角形の割合を返します。Unityの面は時計回りが表で、
        /// <c>cross(b−a, c−a)</c>が外向きの法線です。大きなMeshは間引いて数えます。
        /// </summary>
        internal static float BackFacingFraction(Mesh mesh, float3 eye, bool mirrored)
        {
            if (!s_MeshCache.TryGetValue(mesh, out var cached) || cached.VertexCount != mesh.vertexCount)
            {
                cached = (mesh.vertexCount, mesh.vertices, mesh.triangles);
                s_MeshCache[mesh] = cached;
            }

            Vector3[] vertices = cached.Vertices;
            int[] triangles = cached.Triangles;
            int triangleCount = triangles.Length / 3;
            if (triangleCount == 0)
            {
                return 0.0f;
            }

            int step = math.max(1, triangleCount / MaxSampledTriangles);
            int counted = 0, back = 0;
            for (int t = 0; t < triangleCount; t += step)
            {
                float3 a = vertices[triangles[t * 3]];
                float3 b = vertices[triangles[t * 3 + 1]];
                float3 c = vertices[triangles[t * 3 + 2]];
                float3 normal = math.cross(b - a, c - a);
                if (math.lengthsq(normal) <= 0.0f)
                {
                    continue;
                }

                float facing = math.dot(normal, eye - a);
                if (mirrored)
                {
                    facing = -facing;
                }

                counted++;
                if (facing < 0.0f)
                {
                    back++;
                }
            }

            return counted > 0 ? (float)back / counted : 0.0f;
        }

        /// <summary>
        /// 不透明で、背面だけを省く材質だけかを返します。半透明や両面の物は、内側から見るのが普通なので対象にしません。
        /// </summary>
        internal static bool IsOpaqueSingleSided(Renderer renderer)
        {
            Material[] materials = renderer.sharedMaterials;
            bool any = false;
            foreach (Material material in materials)
            {
                if (material == null)
                {
                    continue;
                }

                any = true;
                if (material.renderQueue >= 2500)
                {
                    return false;
                }

                // URP の _Cull は 0=両面、1=表面を省く、2=背面を省く。
                if (material.HasProperty("_Cull") && Mathf.RoundToInt(material.GetFloat("_Cull")) != 2)
                {
                    return false;
                }
            }

            return any;
        }

        private static bool TryBasisToFloat(in Omni.Logical.Matrix3x3 value, out float3x3 result)
        {
            result = default;
            if (!value.M00.TryToFloat(out float m00) || !value.M01.TryToFloat(out float m01) || !value.M02.TryToFloat(out float m02) ||
                !value.M10.TryToFloat(out float m10) || !value.M11.TryToFloat(out float m11) || !value.M12.TryToFloat(out float m12) ||
                !value.M20.TryToFloat(out float m20) || !value.M21.TryToFloat(out float m21) || !value.M22.TryToFloat(out float m22))
            {
                return false;
            }

            // 行列の第 (行, 列) 成分。列ベクトルの形で持つ。
            result = new float3x3(
                new float3(m00, m10, m20),
                new float3(m01, m11, m21),
                new float3(m02, m12, m22));
            return true;
        }
    }
}
