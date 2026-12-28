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
            internal Renderer Renderer;
            internal BillboardAsset BillboardClone;
            internal Transform PoseSource;
            internal int GrassPrototype = -1;
            internal Transform TreeAnchor;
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
            internal readonly List<BillboardAsset> Billboards = new List<BillboardAsset>();
            internal readonly Dictionary<BillboardAsset, BillboardAsset> BillboardClones = new Dictionary<BillboardAsset, BillboardAsset>();
            internal readonly List<Item> Items = new List<Item>();
            internal readonly List<string> Diagnostics = new List<string>();
        }
        private static readonly Dictionary<Terrain, Record> s_Records = new Dictionary<Terrain, Record>();
        private static readonly Dictionary<Renderer, Transform> s_Poses = new Dictionary<Renderer, Transform>();
        private static readonly Dictionary<Renderer, Bounds> s_BillboardLocalBounds = new Dictionary<Renderer, Bounds>();
        private static readonly Dictionary<Renderer, DetailInstances> s_Instances = new Dictionary<Renderer, DetailInstances>();
        private const int MaxInstancesPerDraw = 1023;

        /// <summary>まとめたmeshの元になった、個体ごとの行列です。</summary>
        private sealed class DetailInstances
        {
            internal Mesh Mesh;
            internal Matrix4x4[] Local;
            internal Matrix4x4[] World;
            internal Matrix4x4 TerrainToWorld;
        }

        public static bool TryPrepare(Terrain terrain, List<MeshRenderer> destination, out string reason)
        {
            if (destination == null) { reason = null; return false; }
            var all = new List<Renderer>();
            if (!TryPrepareAll(terrain, all, out reason)) return false;
            foreach (Renderer renderer in all) if (renderer is MeshRenderer mesh) destination.Add(mesh);
            return true;
        }

        public static bool TryPrepareAll(Terrain terrain, List<Renderer> destination, out string reason)
        {
            reason = null;
            if (terrain == null || terrain.terrainData == null || destination == null) return false;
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

        public static bool TryGetPoseSource(Renderer renderer, out Transform source)
            => s_Poses.TryGetValue(renderer, out source) && source != null;

        public static bool TryGetBillboardLocalBounds(Renderer renderer, out Bounds bounds)
            => s_BillboardLocalBounds.TryGetValue(renderer, out bounds);

        public static void SetCameraVisibility(Terrain terrain, Camera camera, bool requested)
        {
            if (!s_Records.TryGetValue(terrain, out Record record)) return;
            Omni.Logical.RenderPose cameraPose = default;
            bool hasCamera = camera != null && Omni.Logical.RenderPose.TryResolve(camera.transform, out cameraPose);
            Transform lastTree = null;
            bool lastTreeInRange = false;
            foreach (Item item in record.Items)
            {
                bool visible = requested && item.AuthoredEnabled && hasCamera;
                if (visible && item.TreeAnchor != null)
                {
                    if (item.TreeAnchor != lastTree)
                    {
                        lastTree = item.TreeAnchor;
                        lastTreeInRange = Omni.Logical.RenderPose.TryResolve(lastTree, out Omni.Logical.RenderPose pose) &&
                            Omni.Logical.Position3.TryDifference(pose.Position, cameraPose.Position, out Omni.Logical.Vector3 relative) &&
                            relative.TryToFloat3(out Unity.Mathematics.float3 finite) &&
                            Unity.Mathematics.math.lengthsq(finite) <= terrain.treeDistance * terrain.treeDistance;
                    }
                    visible = lastTreeInRange;
                }
                if (visible && item.Detail)
                    visible = WithinDetailDistance(item, cameraPose, terrain.detailObjectDistance);
                if (item.Renderer != null) item.Renderer.enabled = visible;
            }
        }

        /// <summary>「Use GPU Instancing」の小物で、個体ごとの行列を持つRendererかを返します。</summary>
        internal static bool HasDetailInstances(Renderer renderer) => s_Instances.ContainsKey(renderer);

        /// <summary>
        /// まとめたmeshの代わりに、個体ごとの行列でこのCameraへ描きます。Shaderが物の位置・向き・Instance IDを使う小物
        /// （距離で縮む草、風の位相など）は、まとめたmeshでは全個体が地形の原点を物の位置として読み、標準と違う絵になります。
        /// </summary>
        /// <param name="renderer">このCamera用のBoundsを適用ずみのRendererです。描けた場合は表示を止めます。</param>
        /// <param name="block">Unityの行列を写像に使う設定を書いた値です。</param>
        internal static void DrawDetailInstances(Renderer renderer, Camera camera, MaterialPropertyBlock block)
        {
            Material material = renderer.sharedMaterial;
            if (!renderer.enabled || material == null || !material.enableInstancing ||
                !s_Instances.TryGetValue(renderer, out DetailInstances instances)) return;

            Matrix4x4 terrainToWorld = renderer.localToWorldMatrix;
            if (instances.World == null || instances.TerrainToWorld != terrainToWorld)
            {
                instances.World ??= new Matrix4x4[instances.Local.Length];
                for (int i = 0; i < instances.Local.Length; ++i) instances.World[i] = terrainToWorld * instances.Local[i];
                instances.TerrainToWorld = terrainToWorld;
            }
            var parameters = new RenderParams(material)
            {
                camera = camera, layer = renderer.gameObject.layer, renderingLayerMask = renderer.renderingLayerMask,
                matProps = block, worldBounds = renderer.bounds, shadowCastingMode = renderer.shadowCastingMode,
                receiveShadows = renderer.receiveShadows, lightProbeUsage = renderer.lightProbeUsage,
            };
            for (int start = 0; start < instances.World.Length; start += MaxInstancesPerDraw)
                Graphics.RenderMeshInstanced(parameters, instances.Mesh, 0, instances.World,
                    Mathf.Min(MaxInstancesPerDraw, instances.World.Length - start), start);
            renderer.enabled = false;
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
            s_BillboardLocalBounds.Clear();
            s_Instances.Clear();
        }
        private static void DestroyContents(Record record)
        {
            foreach (Item item in record.Items)
                if (item.Renderer != null) { s_Poses.Remove(item.Renderer); s_BillboardLocalBounds.Remove(item.Renderer); s_Instances.Remove(item.Renderer); }
            foreach (GameObject root in record.Roots) DestroyRoot(root);
            foreach (Mesh mesh in record.Meshes) Destroy(mesh);
            foreach (BillboardAsset billboard in record.Billboards) Destroy(billboard);
            record.Items.Clear(); record.Roots.Clear(); record.Meshes.Clear(); record.Billboards.Clear(); record.BillboardClones.Clear(); record.Ready = false;
        }
        private static void Destroy(Object value)
        {
            if (value == null) return;
            if (Application.isPlaying) Object.Destroy(value); else Object.DestroyImmediate(value);
        }
        private static void DestroyRoot(GameObject root)
        {
            if (root == null) return;
            foreach (LODGroup group in root.GetComponentsInChildren<LODGroup>(true))
                RadialLodGroupPresentation.UnregisterGenerated(group);
            root.SetActive(false);
            Destroy(root);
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
                int rootCount = record.Roots.Count, itemCount = record.Items.Count, billboardCount = record.Billboards.Count;
                try
                {
                    if (prefab == null) throw new InvalidOperationException("Missing tree prefab.");
                    GameObject root = Root(record, "Radial Terrain Tree " + index);
                    root.transform.localPosition = Vector3.Scale(instance.position, data.size);
                    root.transform.localRotation = Quaternion.Euler(0f, instance.rotation * Mathf.Rad2Deg, 0f);
                    root.transform.localScale = new Vector3(instance.widthScale, instance.heightScale, instance.widthScale);
                    var renderers = new Dictionary<Renderer, Renderer>();
                    var groups = new List<(LODGroup Source, GameObject Destination)>();
                    // Unity Terrain leaves the draw distance of root LODGroup trees to the LODGroup.
                    Transform treeDistanceAnchor = prefab.TryGetComponent<LODGroup>(out _) ? null : root.transform;
                    CloneTreeNode(record, prefab.transform, root.transform, treeDistanceAnchor, renderers, groups);
                    foreach (var entry in groups)
                    {
                        LODGroup group = CloneTreeLods(entry.Source, entry.Destination, renderers);
                        RadialLodGroupPresentation.RegisterGenerated(group, root.GetComponentInParent<Omni.Logical.Transform>());
                    }
                }
                catch (Exception exception)
                {
                    failedPrototypes.Add(prototypeIndex);
                    RollBackPartialItems(record, rootCount, itemCount, billboardCount);
                    record.Diagnostics.Add("tree prototype " + prototypeIndex + " (" + (prefab != null ? prefab.name : "null") + ") skipped: " + exception.Message);
                }
            }
            // 失敗したprototypeは、先に成功したinstanceも含めて外す（同じprototypeの木が一部だけ残らないように）。
            if (failedPrototypes.Count > 0) RemoveTreeInstancesOfPrototypes(record, data, failedPrototypes);
        }
        private static void RollBackPartialItems(Record record, int rootCount, int itemCount, int billboardCount)
        {
            for (int i = record.Items.Count - 1; i >= itemCount; --i)
            {
                if (record.Items[i].Renderer != null) { s_Poses.Remove(record.Items[i].Renderer); s_BillboardLocalBounds.Remove(record.Items[i].Renderer); s_Instances.Remove(record.Items[i].Renderer); }
                record.Items.RemoveAt(i);
            }
            for (int i = record.Roots.Count - 1; i >= rootCount; --i)
            {
                DestroyRoot(record.Roots[i]);
                record.Roots.RemoveAt(i);
            }
            for (int i = record.Billboards.Count - 1; i >= billboardCount; --i)
            {
                ForgetBillboard(record, record.Billboards[i]);
                record.Billboards.RemoveAt(i);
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
                        if (item.Renderer != null && item.Renderer.transform.IsChildOf(root.transform))
                        {
                            s_Poses.Remove(item.Renderer);
                            s_BillboardLocalBounds.Remove(item.Renderer);
                        }
                    record.Items.RemoveAll(item => item.Renderer != null && item.Renderer.transform.IsChildOf(root.transform));
                    DestroyRoot(root);
                }
                else kept.Add(root);
            }
            record.Roots.Clear();
            record.Roots.AddRange(kept);
            for (int i = record.Billboards.Count - 1; i >= 0; --i)
            {
                BillboardAsset clone = record.Billboards[i];
                bool used = false;
                foreach (Item item in record.Items) if (item.BillboardClone == clone) { used = true; break; }
                if (!used) { ForgetBillboard(record, clone); record.Billboards.RemoveAt(i); }
            }
        }
        private static void ForgetBillboard(Record record, BillboardAsset clone)
        {
            BillboardAsset key = null;
            foreach (var pair in record.BillboardClones) if (pair.Value == clone) { key = pair.Key; break; }
            if (key != null) record.BillboardClones.Remove(key);
            Destroy(clone);
        }
        private static void CloneTreeNode(Record record, Transform source, Transform parent, Transform treeAnchor,
            Dictionary<Renderer, Renderer> renderers, List<(LODGroup Source, GameObject Destination)> groups)
        {
            if (source.GetComponent<SkinnedMeshRenderer>() != null)
                throw new InvalidOperationException("The tree contains a non-mesh renderer: " + source.name);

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
                record.Items.Add(new Item { Renderer = renderer, PoseSource = owner.transform, TreeAnchor = treeAnchor, AuthoredEnabled = authored.enabled });s_Poses.Add(renderer, owner.transform);
                renderers.Add(authored, renderer);
            }
            if (source.TryGetComponent(out BillboardRenderer authoredBillboard))
            {
                BillboardAsset original = authoredBillboard.billboard;
                if (original == null || original.material == null || !record.Binding.TryResolve(original.material, out Material radial))
                    throw new InvalidOperationException("Missing generated billboard material: " + source.name);
                if (!record.BillboardClones.TryGetValue(original, out BillboardAsset copy))
                {
                    copy = Object.Instantiate(original);
                    if (copy == null) throw new InvalidOperationException("Could not clone billboard: " + source.name);
                    copy.hideFlags = HideFlags.HideAndDontSave;
                    copy.material = radial;
                    record.Billboards.Add(copy);
                    record.BillboardClones.Add(original, copy);
                }
                var renderer = owner.AddComponent<BillboardRenderer>();
                renderer.billboard = copy;
                s_BillboardLocalBounds.Add(renderer, renderer.localBounds);
                renderer.enabled = authoredBillboard.enabled;
                renderer.shadowCastingMode = authoredBillboard.shadowCastingMode;
                renderer.receiveShadows = authoredBillboard.receiveShadows;
                renderer.lightProbeUsage = authoredBillboard.lightProbeUsage;
                renderer.reflectionProbeUsage = authoredBillboard.reflectionProbeUsage;
                renderer.renderingLayerMask = authoredBillboard.renderingLayerMask;
                record.Items.Add(new Item { Renderer = renderer, BillboardClone = copy, PoseSource = owner.transform, TreeAnchor = treeAnchor, AuthoredEnabled = authoredBillboard.enabled });
                s_Poses.Add(renderer, owner.transform);
                renderers.Add(authoredBillboard, renderer);
            }
            if (source.TryGetComponent(out LODGroup group))
                groups.Add((group, owner));
            foreach (Transform child in source) CloneTreeNode(record, child, owner.transform, treeAnchor, renderers, groups);
            owner.SetActive(source.gameObject.activeSelf);
        }

        private static LODGroup CloneTreeLods(LODGroup source, GameObject destination,
            Dictionary<Renderer, Renderer> renderers)
        {
            LOD[] levels = source.GetLODs();
            for (int levelIndex = 0; levelIndex < levels.Length; levelIndex++)
            {
                Renderer[] originals = levels[levelIndex].renderers;
                var copies = new Renderer[originals.Length];
                for (int rendererIndex = 0; rendererIndex < originals.Length; rendererIndex++)
                {
                    Renderer original = originals[rendererIndex];
                    if (original != null && !renderers.TryGetValue(original, out copies[rendererIndex]))
                        throw new InvalidOperationException("Tree LOD references a renderer outside the cloned mesh hierarchy: " + original.name);
                }
                levels[levelIndex].renderers = copies;
            }

            var group = destination.AddComponent<LODGroup>();
            group.SetLODs(levels);
            group.localReferencePoint = source.localReferencePoint;
            group.size = source.size;
            group.fadeMode = source.fadeMode;
            group.animateCrossFading = source.animateCrossFading;
            group.lastLODBillboard = source.lastLODBillboard;
            group.enabled = source.enabled;
            return group;
        }

        /// <summary>標準の URP が小物用のShader（TerrainDetailLit）で描く小物かを返します。</summary>
        internal static bool UsesDetailLit(DetailPrototype prototype) =>
            prototype.usePrototypeMesh && prototype.renderMode == DetailRenderMode.VertexLit && !prototype.useInstancing;

        private static void BuildDetails(Record record)
        {
            TerrainData data = record.Terrain.terrainData;
            DetailPrototype[] prototypes = data.detailPrototypes;
            for (int prototypeIndex = 0; prototypeIndex < prototypes.Length; ++prototypeIndex)
            {
                DetailPrototype prototype = prototypes[prototypeIndex];
                Material radial = record.Binding.GetDetailMaterial(prototypeIndex);
                int rootCount = record.Roots.Count, itemCount = record.Items.Count, meshCount = record.Meshes.Count, billboardCount = record.Billboards.Count;
                try
                {
                Mesh sourceMesh = null;
                if (prototype.usePrototypeMesh)
                {
                    MeshFilter filter = prototype.prototype != null ? prototype.prototype.GetComponent<MeshFilter>() : null;
                    sourceMesh = record.Binding.ResolveDetailMesh(prototypeIndex, filter != null ? filter.sharedMesh : null);
                }
                for (int z = 0; z < data.detailPatchCount; ++z)
                for (int x = 0; x < data.detailPatchCount; ++x)
                {
                    DetailInstanceTransform[] instances = data.ComputeDetailInstanceTransforms(x, z, prototypeIndex, record.Terrain.detailObjectDensity, out Bounds detailBounds);
                    if (instances.Length == 0) continue;
                    if (radial == null) throw new InvalidOperationException("Missing generated detail material " + prototypeIndex);
                    Matrix4x4[] transforms = null;
                    Mesh mesh = prototype.usePrototypeMesh
                        ? DetailMesh(sourceMesh, instances, out transforms) : GrassMesh(data, prototype, instances);
                    mesh.name = "Radial Terrain Detail " + prototypeIndex + " " + x + "," + z;mesh.hideFlags = HideFlags.DontSave;record.Meshes.Add(mesh);
                    GameObject owner = Root(record, mesh.name);owner.AddComponent<MeshFilter>().sharedMesh = mesh;
                    MeshRenderer renderer = owner.AddComponent<MeshRenderer>();renderer.sharedMaterial = radial;
                    // URP の Terrain テクスチャ草は受影だけを行います。
                    // 標準の Vertex Lit の小物（インスタンス無し）も、影を落としません。
                    renderer.shadowCastingMode = prototype.usePrototypeMesh && !UsesDetailLit(prototype)
                        ? ShadowCastingMode.On : ShadowCastingMode.Off;
                    renderer.receiveShadows = true;
                    record.Items.Add(new Item { Renderer = renderer, PoseSource = record.Terrain.transform, Detail = true, LocalDetailBounds = detailBounds, GrassPrototype = prototype.usePrototypeMesh ? -1 : prototypeIndex });s_Poses.Add(renderer, record.Terrain.transform);
                    if (prototype.usePrototypeMesh && prototype.useInstancing)
                        s_Instances.Add(renderer, new DetailInstances { Mesh = sourceMesh, Local = transforms });
                }
                }
                catch (Exception exception)
                {
                    for (int i = record.Meshes.Count - 1; i >= meshCount; --i) { Destroy(record.Meshes[i]); record.Meshes.RemoveAt(i); }
                    RollBackPartialItems(record, rootCount, itemCount, billboardCount);
                    record.Diagnostics.Add("detail prototype " + prototypeIndex + " skipped: " + exception.Message);
                }
            }
        }
        private static Mesh DetailMesh(Mesh source, DetailInstanceTransform[] instances, out Matrix4x4[] transforms)
        {
            if (source == null || source.subMeshCount != 1 || source.vertexCount == 0)
                throw new InvalidOperationException("Native mesh detail requires one root mesh/submesh.");
            if (!Application.isEditor && !source.isReadable)
                throw new InvalidOperationException("The mesh detail is not readable in Player. Reapply Omni conversion to this Terrain.");
            var combines = new CombineInstance[instances.Length];
            transforms = new Matrix4x4[instances.Length];
            for (int index = 0; index < instances.Length; ++index)
            {
                DetailInstanceTransform instance = instances[index];
                transforms[index] = Matrix4x4.TRS(
                    new Vector3(instance.posX, instance.posY, instance.posZ), Quaternion.Euler(0f, instance.rotationY * Mathf.Rad2Deg, 0f),
                    new Vector3(instance.scaleXZ, instance.scaleY, instance.scaleXZ));
                combines[index] = new CombineInstance { mesh = source, transform = transforms[index] };
            }
            var mesh = new Mesh { indexFormat = IndexFormat.UInt32 };
            try
            {
                mesh.CombineMeshes(combines, true, true);
                long expectedIndices = (long)source.GetIndexCount(0) * instances.Length;
                if (mesh.vertexCount == 0 || mesh.subMeshCount != 1 || expectedIndices == 0 ||
                    mesh.GetIndexCount(0) != expectedIndices)
                    throw new InvalidOperationException("Combining native mesh detail produced incomplete geometry.");
                mesh.RecalculateBounds();
                return mesh;
            }
            catch
            {
                Destroy(mesh);
                throw;
            }
        }
        private static Mesh GrassMesh(TerrainData terrainData, DetailPrototype prototype, DetailInstanceTransform[] instances)
        {
            bool billboard = prototype.renderMode == DetailRenderMode.GrassBillboard;
            Vector3 terrainSize = terrainData.size;
            var vertices = new List<Vector3>();var normals = new List<Vector3>();var uv = new List<Vector2>();
            var tangents = new List<Vector4>();var colors = new List<Color>();var indices = new List<int>();
            foreach (DetailInstanceTransform instance in instances)
            {
                Vector3 center = new Vector3(instance.posX, instance.posY, instance.posZ);
                // 草の板は直立させ、照明用の法線は根元の地形の傾斜に合わせる。
                Vector3 groundNormal = terrainData.GetInterpolatedNormal(center.x / terrainSize.x, center.z / terrainSize.z);
                Quaternion yaw = Quaternion.Euler(0f, instance.rotationY * Mathf.Rad2Deg, 0f);
                // Unity の個体サイズに使われた比率を、健康色と乾燥色の補間にも使います。
                float healthyRatio;
                if (prototype.minWidth < prototype.maxWidth)
                    healthyRatio = Mathf.InverseLerp(prototype.minWidth, prototype.maxWidth, instance.scaleXZ);
                else if (prototype.minHeight < prototype.maxHeight)
                    healthyRatio = Mathf.InverseLerp(prototype.minHeight, prototype.maxHeight, instance.scaleY);
                else
                    healthyRatio = Mathf.PerlinNoise(instance.posX * prototype.noiseSpread, instance.posZ * prototype.noiseSpread);
                Color tint = Color.Lerp(prototype.dryColor, prototype.healthyColor, healthyRatio);
                int planes = billboard ? 1 : 2;
                for (int plane = 0; plane < planes; ++plane)
                {
                    int start = vertices.Count;
                    for (int corner = 0; corner < 4; ++corner)
                    {
                        float side = (corner & 1) == 0 ? -.5f : .5f;float height = corner < 2 ? 0f : 1f;
                        Vector3 offset = new Vector3(side * instance.scaleXZ, height * instance.scaleY, 0f);
                        if (plane != 0) offset = new Vector3(0f, offset.y, offset.x);
                        vertices.Add(billboard ? center : center + yaw * offset);normals.Add(groundNormal);
                        uv.Add(new Vector2((corner & 1), height));tangents.Add(billboard ? new Vector4(side * instance.scaleXZ, height * instance.scaleY, 0f, 1f) : new Vector4(1f, 0f, 0f, 1f));
                        // URP 標準の草の頂点色を測ると、根元は先端の約 0.62 倍の明るさになる。
                        Color color = tint * Mathf.Lerp(0.622f, 1f, height);
                        color.a = height;
                        colors.Add(color);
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
