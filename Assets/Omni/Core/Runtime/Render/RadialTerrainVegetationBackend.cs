using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace Omni
{
    /// <summary>
    /// TerrainDataを正本に保ち、非保存の植生描画（木・mesh detail）だけを組み立てます。
    /// 組み立てられない木のprototypeやdetailは、そのprototypeだけをFail Closedで外して診断へ記録し、
    /// 他の植生は描画します（1つの非対応素材で全植生が消えないようにするため）。
    /// </summary>
    public static class RadialTerrainVegetationBackend
    {
        private sealed class Item
        {
            internal MeshRenderer Renderer;
            internal Transform PoseSource;
            internal int GrassPrototype = -1;
            internal bool Tree;
            internal bool Detail;
            internal Bounds LocalDetailBounds;
            internal bool AuthoredEnabled = true;
        }
        private sealed class Record
        {
            internal Terrain Terrain;
            internal RadialTerrainVegetationBinding Binding;
            internal int Revision;
            internal bool Ready;
            internal string Error;
            internal readonly List<GameObject> Roots = new List<GameObject>();
            internal readonly List<Mesh> Meshes = new List<Mesh>();
            internal readonly List<Item> Items = new List<Item>();
            internal readonly List<string> Diagnostics = new List<string>();
        }
        private static readonly Dictionary<Terrain, Record> s_Records = new Dictionary<Terrain, Record>();
        private static readonly Dictionary<MeshRenderer, Transform> s_Poses = new Dictionary<MeshRenderer, Transform>();

        public static bool TryPrepare(Terrain terrain, List<MeshRenderer> destination, out string reason)
        {
            reason = null;
            if (terrain == null || terrain.terrainData == null || destination == null) return false;
            // 植生の根はTerrainの子としてLogical階層へ接続します。親にLogical Transformが無いTerrainでは
            // 親子合成が成立しない（試験で組み立てが戻らなくなった）ので、Fail Closedで準備しません。
            if (!terrain.TryGetComponent(out Omni.Logical.Transform _))
            {
                reason = "Terrain vegetation requires the Terrain to have an Omni Logical Transform.";
                return false;
            }
            var binding = terrain.GetComponent<RadialTerrainVegetationBinding>();
            if (binding == null || binding.SourceData != terrain.terrainData)
            {
                reason = "Terrain vegetation material bindings are missing or stale.";
                return false;
            }
            if (!s_Records.TryGetValue(terrain, out Record record) || record.Revision != binding.Revision)
            {
                Release(terrain);
                record = new Record { Terrain = terrain, Binding = binding, Revision = binding.Revision };
                s_Records.Add(terrain, record);
                try
                {
                    BuildTrees(record);
                    BuildDetails(record);
                    record.Ready = true;
                    if (record.Diagnostics.Count > 0)
                        Debug.LogWarning("[Omni] Terrain vegetation was partially prepared: " + string.Join(" | ", record.Diagnostics));
                }
                catch (Exception exception)
                {
                    DestroyContents(record);
                    record.Error = exception.Message;
                }
            }
            if (!record.Ready) { reason = record.Error; return false; }
            if (record.Diagnostics.Count > 0) reason = string.Join(" | ", record.Diagnostics);
            foreach (Item item in record.Items)
                if (item.Renderer != null) destination.Add(item.Renderer);
            return true;
        }

        /// <summary>準備で外した木・detailの理由です（準備前または未対応のTerrainは空）。</summary>
        public static IReadOnlyList<string> GetDiagnostics(Terrain terrain)
            => !ReferenceEquals(terrain, null) && s_Records.TryGetValue(terrain, out Record record)
                ? (IReadOnlyList<string>)record.Diagnostics : Array.Empty<string>();

        public static bool TryGetPoseSource(MeshRenderer renderer, out Transform source)
            => s_Poses.TryGetValue(renderer, out source) && source != null;

        public static void SetCameraVisibility(Terrain terrain, Camera camera, bool requested)
        {
            if (!s_Records.TryGetValue(terrain, out Record record)) return;
            Omni.Logical.RenderPose cameraPose = default;
            bool hasCamera = camera != null && Omni.Logical.RenderPose.TryResolve(camera.transform, out cameraPose);
            foreach (Item item in record.Items)
            {
                bool visible = requested && item.AuthoredEnabled && hasCamera;
                if (visible && item.Tree)
                {
                    visible = Omni.Logical.RenderPose.TryResolve(item.PoseSource, out Omni.Logical.RenderPose pose) &&
                        Omni.Logical.Position3.TryDifference(pose.Position, cameraPose.Position, out Omni.Logical.Vector3 relative) &&
                        relative.TryToFloat3(out Unity.Mathematics.float3 finite) &&
                        Unity.Mathematics.math.lengthsq(finite) <= terrain.treeDistance * terrain.treeDistance;
                }
                if (visible && item.Detail)
                    visible = WithinDetailDistance(item, cameraPose, terrain.detailObjectDistance);
                if (item.Renderer != null) item.Renderer.enabled = visible;
            }
        }

        private static bool WithinDetailDistance(Item item, Omni.Logical.RenderPose cameraPose, float distance)
        {
            if (distance <= 0f || !Omni.Logical.RenderPose.TryResolve(item.PoseSource, out Omni.Logical.RenderPose terrainPose) ||
                !Omni.Logical.Position3.TryDifference(terrainPose.Position, cameraPose.Position, out Omni.Logical.Vector3 origin)) return false;
            Vector3 minimum = item.LocalDetailBounds.min, maximum = item.LocalDetailBounds.max;
            Vector3 lower = new Vector3(float.PositiveInfinity,float.PositiveInfinity,float.PositiveInfinity);
            Vector3 upper = new Vector3(float.NegativeInfinity,float.NegativeInfinity,float.NegativeInfinity);
            for (int i=0;i<8;i++)
            {
                var local = new Unity.Mathematics.float3((i&1)==0?minimum.x:maximum.x,(i&2)==0?minimum.y:maximum.y,(i&4)==0?minimum.z:maximum.z);
                if (!Omni.Logical.Vector3.TryFromFloat3(local, out Omni.Logical.Vector3 logicalLocal) ||
                    !Omni.Logical.Matrix3x3.TryMultiplyVector(terrainPose.Basis, logicalLocal, out Omni.Logical.Vector3 transformed) ||
                    !Omni.Logical.Vector3.TryAdd(origin, transformed, out Omni.Logical.Vector3 relative) ||
                    !relative.TryToFloat3(out Unity.Mathematics.float3 point)) return false;
                lower=Vector3.Min(lower,new Vector3(point.x,point.y,point.z));upper=Vector3.Max(upper,new Vector3(point.x,point.y,point.z));
            }
            var bounds = new Bounds((lower+upper)*0.5f,upper-lower);
            return bounds.SqrDistance(Vector3.zero) <= distance*distance;
        }

        public static void Release(Terrain terrain)
        {
            if (ReferenceEquals(terrain, null) || !s_Records.TryGetValue(terrain, out Record record)) return;
            s_Records.Remove(terrain);
            DestroyContents(record);
        }
        public static void ReleaseAll()
        {
            foreach (Record record in s_Records.Values) DestroyContents(record);
            s_Records.Clear();
            s_Poses.Clear();
        }
        private static void DestroyContents(Record record)
        {
            foreach (Item item in record.Items)
                if (item.Renderer != null) s_Poses.Remove(item.Renderer);
            foreach (GameObject root in record.Roots) Destroy(root);
            foreach (Mesh mesh in record.Meshes) Destroy(mesh);
            record.Items.Clear(); record.Roots.Clear(); record.Meshes.Clear(); record.Ready = false;
        }
        private static void Destroy(Object value)
        {
            if (value == null) return;
            if (Application.isPlaying) Object.Destroy(value); else Object.DestroyImmediate(value);
        }
        private static GameObject Root(Record record, string name)
        {
            var owner = new GameObject(name) { hideFlags = HideFlags.HideAndDontSave, layer = record.Terrain.gameObject.layer };
            owner.transform.SetParent(record.Terrain.transform, false);
            record.Roots.Add(owner);
            return owner;
        }

        private static void BuildTrees(Record record)
        {
            TerrainData data = record.Terrain.terrainData;
            TreePrototype[] prototypes = data.treePrototypes;
            var failedPrototypes = new HashSet<int>();
            for (int index = 0; index < data.treeInstanceCount; ++index)
            {
                TreeInstance instance = data.GetTreeInstance(index);
                int prototypeIndex = instance.prototypeIndex;
                if (prototypeIndex < 0 || prototypeIndex >= prototypes.Length)
                {
                    record.Diagnostics.Add("tree instance " + index + ": invalid prototype index " + prototypeIndex);
                    continue;
                }
                if (failedPrototypes.Contains(prototypeIndex)) continue;
                GameObject prefab = prototypes[prototypeIndex].prefab;
                int rootCount = record.Roots.Count, itemCount = record.Items.Count;
                try
                {
                    if (prefab == null) throw new InvalidOperationException("Missing tree prefab.");
                    GameObject root = Root(record, "Radial Terrain Tree " + index);
                    root.transform.localPosition = Vector3.Scale(instance.position, data.size);
                    root.transform.localRotation = Quaternion.Euler(0f, instance.rotation * Mathf.Rad2Deg, 0f);
                    root.transform.localScale = new Vector3(instance.widthScale, instance.heightScale, instance.widthScale);
                    // Terrain-relative値のままLogical階層へ接続し、巨大な絶対座標へ先に変換しない。
                    root.AddComponent<Omni.Logical.Transform>();
                    CloneTreeNode(record, prefab.transform, root.transform);
                }
                catch (Exception exception)
                {
                    failedPrototypes.Add(prototypeIndex);
                    RollBackPartialItems(record, rootCount, itemCount);
                    record.Diagnostics.Add("tree prototype " + prototypeIndex + " (" + (prefab != null ? prefab.name : "null") + ") skipped: " + exception.Message);
                }
            }
            // 失敗したprototypeは、先に成功したinstanceも含めて外す（同じprototypeの木が一部だけ残らないように）。
            if (failedPrototypes.Count > 0) RemoveTreeInstancesOfPrototypes(record, data, failedPrototypes);
        }
        private static void RollBackPartialItems(Record record, int rootCount, int itemCount)
        {
            for (int i = record.Items.Count - 1; i >= itemCount; --i)
            {
                if (record.Items[i].Renderer != null) s_Poses.Remove(record.Items[i].Renderer);
                record.Items.RemoveAt(i);
            }
            for (int i = record.Roots.Count - 1; i >= rootCount; --i)
            {
                Destroy(record.Roots[i]);
                record.Roots.RemoveAt(i);
            }
        }
        private static void RemoveTreeInstancesOfPrototypes(Record record, TerrainData data, HashSet<int> prototypes)
        {
            const string prefix = "Radial Terrain Tree ";
            var kept = new List<GameObject>();
            foreach (GameObject root in record.Roots)
            {
                if (root == null) continue;
                if (!root.name.StartsWith(prefix, StringComparison.Ordinal)) { kept.Add(root); continue; }
                if (int.TryParse(root.name.Substring(prefix.Length), out int instanceIndex) &&
                    instanceIndex >= 0 && instanceIndex < data.treeInstanceCount &&
                    prototypes.Contains(data.GetTreeInstance(instanceIndex).prototypeIndex))
                {
                    foreach (Item item in record.Items)
                        if (item.Renderer != null && item.Renderer.transform.IsChildOf(root.transform)) s_Poses.Remove(item.Renderer);
                    record.Items.RemoveAll(item => item.Renderer != null && item.Renderer.transform.IsChildOf(root.transform));
                    Destroy(root);
                }
                else kept.Add(root);
            }
            record.Roots.Clear();
            record.Roots.AddRange(kept);
        }
        private static void CloneTreeNode(Record record, Transform source, Transform parent)
        {
            var owner = new GameObject(source.name) { hideFlags = HideFlags.HideAndDontSave, layer = record.Terrain.gameObject.layer };
            owner.transform.SetParent(parent, false);owner.transform.localPosition = source.localPosition;
            owner.transform.localRotation = source.localRotation;owner.transform.localScale = source.localScale;
            MeshFilter filter = source.GetComponent<MeshFilter>();MeshRenderer authored = source.GetComponent<MeshRenderer>();
            if (filter != null && authored != null && filter.sharedMesh != null)
            {
                owner.AddComponent<MeshFilter>().sharedMesh = filter.sharedMesh;
                MeshRenderer renderer = owner.AddComponent<MeshRenderer>();
                Material[] materials = authored.sharedMaterials;var radial = new Material[materials.Length];
                for (int slot = 0; slot < materials.Length; ++slot)
                    if (!record.Binding.TryResolve(materials[slot], out radial[slot]))
                        throw new InvalidOperationException("Missing generated tree material: " + materials[slot]?.name);
                renderer.sharedMaterials = radial;renderer.enabled = authored.enabled;
                renderer.shadowCastingMode = authored.shadowCastingMode;renderer.receiveShadows = authored.receiveShadows;
                renderer.lightProbeUsage = authored.lightProbeUsage;renderer.reflectionProbeUsage = authored.reflectionProbeUsage;
                renderer.renderingLayerMask = authored.renderingLayerMask;
                record.Items.Add(new Item { Renderer = renderer, PoseSource = owner.transform, Tree = true, AuthoredEnabled = authored.enabled });s_Poses.Add(renderer, owner.transform);
            }
            // 複数LODを黙って重ねない。選択経路の実装前は、そのprototypeを明示的に外す。
            LODGroup lod = source.GetComponent<LODGroup>();
            if (lod != null && lod.lodCount > 1) throw new InvalidOperationException("Multi-LOD tree selection is not implemented.");
            if (source.GetComponent<SkinnedMeshRenderer>() != null) throw new InvalidOperationException("Skinned tree source is not supported.");
            foreach (Transform child in source) CloneTreeNode(record, child, owner.transform);
        }

        private static void BuildDetails(Record record)
        {
            TerrainData data = record.Terrain.terrainData;
            DetailPrototype[] prototypes = data.detailPrototypes;
            for (int prototypeIndex = 0; prototypeIndex < prototypes.Length; ++prototypeIndex)
            {
                DetailPrototype prototype = prototypes[prototypeIndex];
                Material radial = record.Binding.GetDetailMaterial(prototypeIndex);
                int rootCount = record.Roots.Count, itemCount = record.Items.Count, meshCount = record.Meshes.Count;
                try
                {
                for (int z = 0; z < data.detailPatchCount; ++z)
                for (int x = 0; x < data.detailPatchCount; ++x)
                {
                    DetailInstanceTransform[] instances = data.ComputeDetailInstanceTransforms(x, z, prototypeIndex, record.Terrain.detailObjectDensity, out Bounds detailBounds);
                    if (instances.Length == 0) continue;
                    if (radial == null) throw new InvalidOperationException("Missing generated detail material " + prototypeIndex);
                    Mesh mesh = prototype.usePrototypeMesh
                        ? DetailMesh(prototype, instances) : GrassMesh(prototype, instances);
                    mesh.name = "Radial Terrain Detail " + prototypeIndex + " " + x + "," + z;mesh.hideFlags = HideFlags.DontSave;record.Meshes.Add(mesh);
                    GameObject owner = Root(record, mesh.name);owner.AddComponent<MeshFilter>().sharedMesh = mesh;
                    MeshRenderer renderer = owner.AddComponent<MeshRenderer>();renderer.sharedMaterial = radial;
                    renderer.shadowCastingMode = ShadowCastingMode.On;renderer.receiveShadows = true;
                    record.Items.Add(new Item { Renderer = renderer, PoseSource = record.Terrain.transform, Detail = true, LocalDetailBounds = detailBounds, GrassPrototype = prototype.usePrototypeMesh ? -1 : prototypeIndex });s_Poses.Add(renderer, record.Terrain.transform);
                }
                }
                catch (Exception exception)
                {
                    for (int i = record.Meshes.Count - 1; i >= meshCount; --i) { Destroy(record.Meshes[i]); record.Meshes.RemoveAt(i); }
                    RollBackPartialItems(record, rootCount, itemCount);
                    record.Diagnostics.Add("detail prototype " + prototypeIndex + " skipped: " + exception.Message);
                }
            }
        }
        private static Mesh DetailMesh(DetailPrototype prototype, DetailInstanceTransform[] instances)
        {
            MeshFilter source = prototype.prototype != null ? prototype.prototype.GetComponent<MeshFilter>() : null;
            if (source == null || source.sharedMesh == null || source.sharedMesh.subMeshCount != 1)
                throw new InvalidOperationException("Native mesh detail requires one root mesh/submesh.");
            var combines = new CombineInstance[instances.Length];
            for (int index = 0; index < instances.Length; ++index)
            {
                DetailInstanceTransform instance = instances[index];
                combines[index] = new CombineInstance { mesh = source.sharedMesh, transform = Matrix4x4.TRS(
                    new Vector3(instance.posX, instance.posY, instance.posZ), Quaternion.Euler(0f, instance.rotationY * Mathf.Rad2Deg, 0f),
                    new Vector3(instance.scaleXZ, instance.scaleY, instance.scaleXZ)) };
            }
            var mesh = new Mesh { indexFormat = IndexFormat.UInt32 };mesh.CombineMeshes(combines, true, true);mesh.RecalculateBounds();return mesh;
        }
        private static Mesh GrassMesh(DetailPrototype prototype, DetailInstanceTransform[] instances)
        {
            bool billboard = prototype.renderMode == DetailRenderMode.GrassBillboard;
            var vertices = new List<Vector3>();var normals = new List<Vector3>();var uv = new List<Vector2>();
            var tangents = new List<Vector4>();var colors = new List<Color>();var indices = new List<int>();
            foreach (DetailInstanceTransform instance in instances)
            {
                Vector3 center = new Vector3(instance.posX, instance.posY, instance.posZ);
                Quaternion yaw = Quaternion.Euler(0f, instance.rotationY * Mathf.Rad2Deg, 0f);
                int planes = billboard ? 1 : 2;
                for (int plane = 0; plane < planes; ++plane)
                {
                    int start = vertices.Count;
                    for (int corner = 0; corner < 4; ++corner)
                    {
                        float side = (corner & 1) == 0 ? -.5f : .5f;float height = corner < 2 ? 0f : 1f;
                        Vector3 offset = new Vector3(side * instance.scaleXZ, height * instance.scaleY, 0f);
                        if (plane != 0) offset = new Vector3(0f, offset.y, offset.x);
                        vertices.Add(billboard ? center : center + yaw * offset);normals.Add(Vector3.up);
                        uv.Add(new Vector2((corner & 1), height));tangents.Add(billboard ? new Vector4(side * instance.scaleXZ, height * instance.scaleY, 0f, 1f) : new Vector4(1f, 0f, 0f, 1f));
                        Color color = prototype.healthyColor;color.a = height;colors.Add(color);
                    }
                    indices.Add(start);indices.Add(start + 2);indices.Add(start + 1);indices.Add(start + 1);indices.Add(start + 2);indices.Add(start + 3);
                }
            }
            var mesh = new Mesh { indexFormat = IndexFormat.UInt32 };mesh.SetVertices(vertices);mesh.SetNormals(normals);mesh.SetUVs(0, uv);mesh.SetTangents(tangents);mesh.SetColors(colors);mesh.SetTriangles(indices, 0);mesh.RecalculateBounds();
            if (billboard)
            {
                // offsetはShaderで展開されるため、有限の最大寸法を追加する。
                Bounds bounds = mesh.bounds;bounds.Expand(new Vector3(prototype.maxWidth * 2f, prototype.maxHeight * 2f, prototype.maxWidth * 2f));mesh.bounds = bounds;
            }
            return mesh;
        }
    }
}
