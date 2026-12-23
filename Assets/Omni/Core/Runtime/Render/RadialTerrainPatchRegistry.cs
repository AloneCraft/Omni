using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.SceneManagement;

namespace Omni
{
    /// <summary>
    /// Radial描画用Terrainパッチbackendのライフサイクル状態です。
    /// TerrainDataは常に正本であり、この状態は非保存の描画派生物だけを表します。
    /// </summary>
    public enum RadialTerrainBackendState
    {
        /// <summary>Terrainは登録されていません。</summary>
        Disabled,

        /// <summary>非保存パッチを組み立てています。</summary>
        Initializing,

        /// <summary>全patchが有効で、Native Terrain surfaceを停止しています。</summary>
        Ready,

        /// <summary>Heightmapまたは穴の更新に伴い一部patchを再構築しています。</summary>
        Rebuilding,

        /// <summary>Native Terrainを表示する安全側の代替状態です。</summary>
        NativeFallback,

        /// <summary>backend構築に失敗し、Native Terrainを復元した状態です。</summary>
        Faulted,
    }

    /// <summary>
    /// <see cref="RadialTerrainPatchRegistry"/> の読み取り専用診断値です。
    /// Omni Manager/ValidatorがTerrainDataを変更せずにbackendの状態を表示するために使います。
    /// </summary>
    public readonly struct RadialTerrainPatchDiagnostics
    {
        /// <summary>現在のbackend状態です。</summary>
        public readonly RadialTerrainBackendState State;

        /// <summary>生成済みの33×33相当patch数です。</summary>
        public readonly int PatchCount;

        /// <summary>Heightmapまたは穴の変更を受けて再構築待ちになっているpatch数です。</summary>
        public readonly int DirtyPatchCount;

        /// <summary>v1固定LODです。quadtree LOD導入まで常に0です。</summary>
        public readonly int CurrentLodLevel;

        /// <summary>Native Terrain surface（drawHeightmap）をbackendが停止している場合はtrueです。</summary>
        public readonly bool NativeHeightmapSuppressed;

        /// <summary>Tree/Detail設定へ触れていないことを示します。</summary>
        public readonly bool TreesAndDetailsUntouched;

        /// <summary>Faulted時の理由です。正常時はnullです。</summary>
        public readonly string FaultReason;

        internal RadialTerrainPatchDiagnostics(
            RadialTerrainBackendState state,
            int patchCount,
            int dirtyPatchCount,
            bool nativeHeightmapSuppressed,
            string faultReason)
        {
            this.State = state;
            this.PatchCount = patchCount;
            this.DirtyPatchCount = dirtyPatchCount;
            this.CurrentLodLevel = 0;
            this.NativeHeightmapSuppressed = nativeHeightmapSuppressed;
            this.TreesAndDetailsUntouched = true;
            this.FaultReason = faultReason;
        }
    }

    /// <summary>
    /// TerrainDataを正本として、Radial描画に使う非保存MeshRenderer patchを管理します。
    /// <para>
    /// これはGalaxy/Saturn等のSceneへコンポーネントを保存しないRuntime registryです。Native Terrainを
    /// 隠すのは全patchを構築できた<see cref="RadialTerrainBackendState.Ready"/>後だけで、構築失敗・
    /// 解除・Scene境界では必ず元の<see cref="Terrain.drawHeightmap"/>へ戻します。
    /// </para>
    /// <para>
    /// 写像しないCameraが描く間は、patchを壊さずに隠して元の表示へ戻します
    /// （<see cref="HideForCamera"/>／<see cref="ShowAfterCamera"/>）。写像するCameraと交互に描いても作り直しません。
    /// </para>
    /// <para>
    /// 現段階は33×33相当の固定LOD 0を提供する安全な土台です。カメラ依存quadtree選択は、
    /// 呼び出し側がpatch一覧をカメラ別に利用できるようになってから追加します。
    /// </para>
    /// </summary>
    public static class RadialTerrainPatchRegistry
    {
        /// <summary>1patch辺のquad数です。</summary>
        public const int PatchQuadResolution = 32;

        /// <summary>完全patch辺の頂点数です。</summary>
        public const int PatchVertexResolution = PatchQuadResolution + 1;

        private const int HeightNormalSampleRadius = 1;
        private const string ConvertedTerrainLit =
            "Omni/Radial/com.unity.render-pipelines.universal/Shaders/Terrain/TerrainLit";
        private const string NativePerPixelNormal = "_TERRAIN_INSTANCED_PERPIXEL_NORMAL";
        private const string GraphPatchPerPixelNormal = "ENABLE_TERRAIN_PERPIXEL_NORMAL";
        private static readonly int s_PatchNormalMapId = Shader.PropertyToID("_OmniTerrainPatchNormalMap");
        private static readonly int s_PatchNormalUvId = Shader.PropertyToID("_OmniTerrainPatchNormalUv");
        private static readonly int s_GraphNormalMapId = Shader.PropertyToID("_TerrainNormalmapTexture");
        private static readonly int s_GraphHeightmapRecipSizeId = Shader.PropertyToID("_TerrainHeightmapRecipSize");

        private sealed class PatchRecord
        {
            internal RectInt SampleRect;
            internal GameObject GameObject;
            internal Mesh Mesh;
            internal MeshFilter Filter;
            internal MeshRenderer Renderer;
            internal bool Dirty;
        }

        private sealed class TerrainRecord
        {
            internal Terrain Terrain;
            internal TerrainData TerrainData;
            internal Material MaterialTemplate;
            internal Material PatchMaterial;
            internal long MaterialTemplateCrc;
            internal int LightmapIndex;
            internal Vector4 LightmapScaleOffset;
            internal readonly Texture2D[] NormalMaps = new Texture2D[MaxBasePassLayers];
            internal readonly Texture2D[] MaskMaps = new Texture2D[MaxBasePassLayers];
            internal RenderTexture SurfaceNormalMap;
            internal Vector4 SurfaceNormalUv;
            internal int HeightmapResolution;
            internal int HolesResolution;
            internal Vector3 Size;
            internal TerrainLayer[] Layers;
            internal bool OriginalDrawHeightmap;
            internal bool NativeHeightmapSuppressed;
            /// <summary>写像しないCameraが描く間だけ、patchを隠して元の表示へ戻している場合はtrueです。</summary>
            internal bool HiddenForCamera;
            internal RadialTerrainBackendState State;
            internal string FaultReason;
            internal readonly List<PatchRecord> Patches = new();
        }

        /// <summary>URP TerrainLitの基本Passが1回で描くレイヤー数です。</summary>
        private const int MaxBasePassLayers = 4;

        private static readonly Dictionary<Terrain, TerrainRecord> s_Records = new();
        private static readonly List<Terrain> s_ReleaseScratch = new();
        private static bool s_Subscribed;

        /// <summary>
        /// 指定Terrainの非保存patch backendを有効化します。
        /// </summary>
        /// <param name="terrain">
        /// TerrainDataを保持する元Terrainです。nullまたはTerrainData欠落時はfalseを返し、
        /// Sceneやアセットを作成・保存しません。
        /// </param>
        /// <param name="diagnostics">成功・失敗後の読み取り専用状態です。</param>
        /// <returns>全patchがReadyになった場合だけtrueです。</returns>
        public static bool TryActivate(Terrain terrain, out RadialTerrainPatchDiagnostics diagnostics)
        {
            EnsureSubscribed();
            diagnostics = default;
            if (terrain == null || terrain.terrainData == null)
            {
                return false;
            }

            if (!s_Records.TryGetValue(terrain, out TerrainRecord record))
            {
                record = new TerrainRecord
                {
                    Terrain = terrain,
                    TerrainData = terrain.terrainData,
                    MaterialTemplate = terrain.materialTemplate,
                    HeightmapResolution = terrain.terrainData.heightmapResolution,
                    HolesResolution = terrain.terrainData.holesResolution,
                    Size = terrain.terrainData.size,
                    OriginalDrawHeightmap = terrain.drawHeightmap,
                    State = RadialTerrainBackendState.Disabled,
                };
                s_Records.Add(terrain, record);
            }

            // 有効化を求めるのは写像するCameraです。直前のCameraのために隠したままにしません。
            ShowPatches(record);

            if (record.State == RadialTerrainBackendState.Ready && !HasDefinitionChanged(record))
            {
                if (CountDirty(record) == 0)
                {
                    RefreshPatchMaterial(record);
                    diagnostics = CreateDiagnostics(record);
                    return true;
                }

                return RebuildDirty(record, out diagnostics);
            }

            return BuildAll(record, out diagnostics);
        }

        /// <summary>
        /// Heightmap更新済みのpatchだけを再構築します。
        /// </summary>
        /// <param name="terrain">対象Terrain。未登録ならfalseです。</param>
        /// <param name="diagnostics">再構築後またはfault後の状態です。</param>
        /// <returns>Ready状態を維持できた場合はtrueです。</returns>
        public static bool RebuildDirty(Terrain terrain, out RadialTerrainPatchDiagnostics diagnostics)
        {
            diagnostics = default;
            if (terrain == null || !s_Records.TryGetValue(terrain, out TerrainRecord record))
            {
                return false;
            }

            return RebuildDirty(record, out diagnostics);
        }

        /// <summary>
        /// TerrainCallbacksから受け取ったHeightmap変更範囲をdirtyとして記録します。
        /// </summary>
        /// <param name="terrain">変更されたTerrainです。未登録の場合は何もしません。</param>
        /// <param name="changedSamples">
        /// 変更されたheightmap sample矩形です。境界法線が参照する隣接sampleの変更も再構築対象にします。
        /// </param>
        public static void MarkHeightmapDirty(Terrain terrain, RectInt changedSamples)
        {
            if (terrain == null || !s_Records.TryGetValue(terrain, out TerrainRecord record))
            {
                return;
            }

            if (record.State != RadialTerrainBackendState.Ready &&
                record.State != RadialTerrainBackendState.Rebuilding)
            {
                return;
            }

            if (changedSamples.width <= 0 || changedSamples.height <= 0)
            {
                MarkAllDirty(record);
                return;
            }

            var affectedSamples = new RectInt(
                changedSamples.xMin - HeightNormalSampleRadius,
                changedSamples.yMin - HeightNormalSampleRadius,
                changedSamples.width + 2 * HeightNormalSampleRadius,
                changedSamples.height + 2 * HeightNormalSampleRadius);
            for (int i = 0; i < record.Patches.Count; i++)
            {
                PatchRecord patch = record.Patches[i];
                if (patch != null && patch.SampleRect.Overlaps(affectedSamples))
                {
                    patch.Dirty = true;
                }
            }
        }

        /// <summary>
        /// TerrainCallbacksから受け取った穴の変更範囲をdirtyとして記録します。
        /// </summary>
        /// <param name="terrain">変更されたTerrainです。未登録の場合は何もしません。</param>
        /// <param name="changedQuads">
        /// 変更された穴のtexel矩形です。穴の1 texelはheightmapの1 quadに対応します。
        /// 空の矩形は範囲不明として全patchを再構築対象にします。
        /// </param>
        public static void MarkHolesDirty(Terrain terrain, RectInt changedQuads)
        {
            if (terrain == null || !s_Records.TryGetValue(terrain, out TerrainRecord record))
            {
                return;
            }

            if (record.State != RadialTerrainBackendState.Ready &&
                record.State != RadialTerrainBackendState.Rebuilding)
            {
                return;
            }

            if (changedQuads.width <= 0 || changedQuads.height <= 0)
            {
                MarkAllDirty(record);
                return;
            }

            for (int i = 0; i < record.Patches.Count; i++)
            {
                PatchRecord patch = record.Patches[i];
                if (patch == null)
                {
                    continue;
                }

                // SampleRectは頂点の範囲なので、quadの範囲は各軸で1つ少なくなります。
                var patchQuads = new RectInt(
                    patch.SampleRect.xMin,
                    patch.SampleRect.yMin,
                    patch.SampleRect.width - 1,
                    patch.SampleRect.height - 1);
                if (patchQuads.Overlaps(changedQuads))
                {
                    patch.Dirty = true;
                }
            }
        }

        /// <summary>
        /// 写像しないCameraが描く間だけ、patchを隠して元のNative Terrain表示へ戻します。patchは壊しません。
        /// </summary>
        /// <param name="terrain">対象Terrain。未登録・Ready以外・既に隠している場合は何もしません。</param>
        /// <returns>
        /// 隠した場合はtrueです。呼び出し側はそのCameraの描画の後で<see cref="ShowAfterCamera"/>を呼びます。
        /// </returns>
        public static bool HideForCamera(Terrain terrain)
        {
            if (terrain == null || !s_Records.TryGetValue(terrain, out TerrainRecord record) ||
                record.State != RadialTerrainBackendState.Ready || record.HiddenForCamera)
            {
                return false;
            }

            SetPatchRenderingOff(record, true);
            RadialTerrainVegetationBackend.SetCameraVisibility(terrain, null, false);
            RestoreNativeHeightmap(record);
            record.HiddenForCamera = true;
            return true;
        }

        /// <summary>
        /// <see cref="HideForCamera"/>で隠したpatchを表示へ戻し、Native Terrain surfaceを再び止めます。
        /// </summary>
        /// <param name="terrain">対象Terrain。未登録または隠していない場合は何もしません。</param>
        public static void ShowAfterCamera(Terrain terrain)
        {
            if (ReferenceEquals(terrain, null) || !s_Records.TryGetValue(terrain, out TerrainRecord record))
            {
                return;
            }

            ShowPatches(record);
        }

        /// <summary>
        /// 指定Terrainに紐付くpatch Rendererを末尾へ追加します。
        /// </summary>
        /// <param name="terrain">登録済みTerrainです。</param>
        /// <param name="destination">
        /// 追加先リストです。nullの場合はfalseを返します。既存要素は消しません。
        /// </param>
        /// <returns>Ready backendのpatchを少なくとも1件返せた場合はtrueです。</returns>
        public static bool TryGetPatchRenderers(Terrain terrain, List<MeshRenderer> destination)
        {
            if (terrain == null || destination == null ||
                !s_Records.TryGetValue(terrain, out TerrainRecord record) ||
                record.State != RadialTerrainBackendState.Ready)
            {
                return false;
            }

            int countBefore = destination.Count;
            for (int i = 0; i < record.Patches.Count; i++)
            {
                MeshRenderer renderer = record.Patches[i]?.Renderer;
                if (renderer != null)
                {
                    destination.Add(renderer);
                }
            }

            if (terrain.TryGetComponent(out RadialTerrainVegetationBinding binding) && binding.enabled)
                RadialTerrainVegetationBackend.TryPrepare(terrain, destination, out _);
            return destination.Count > countBefore;
        }

        /// <summary>Mesh と Billboard の両方を描画対象として取得します。</summary>
        public static bool TryGetAllPatchRenderers(Terrain terrain, List<Renderer> destination) =>
            TryGetAllPatchRenderers(terrain, destination, out _);

        internal static bool TryGetAllPatchRenderers(Terrain terrain, List<Renderer> destination, out bool vegetationReady)
        {
            vegetationReady = false;
            if (terrain == null || destination == null || !s_Records.TryGetValue(terrain, out TerrainRecord record) ||
                record.State != RadialTerrainBackendState.Ready) return false;
            int before = destination.Count;
            foreach (var patch in record.Patches) if (patch?.Renderer != null) destination.Add(patch.Renderer);
            if (terrain.TryGetComponent(out RadialTerrainVegetationBinding binding) && binding.enabled)
                vegetationReady = RadialTerrainVegetationBackend.TryPrepareAll(terrain, destination, out _);
            return destination.Count > before;
        }

        /// <summary>
        /// 指定Terrainの現在状態を返します。
        /// </summary>
        /// <param name="terrain">照会対象のTerrainです。</param>
        /// <param name="diagnostics">登録されている場合の診断値です。</param>
        /// <returns>登録済みならtrueです。</returns>
        public static bool TryGetDiagnostics(Terrain terrain, out RadialTerrainPatchDiagnostics diagnostics)
        {
            if (terrain != null && s_Records.TryGetValue(terrain, out TerrainRecord record))
            {
                diagnostics = CreateDiagnostics(record);
                return true;
            }

            diagnostics = default;
            return false;
        }

        /// <summary>
        /// 指定Terrainのpatch backendを破棄し、元のNative Terrain表示を戻します。
        /// </summary>
        /// <param name="terrain">解除対象。nullや未登録なら何もしません。</param>
        public static void Release(Terrain terrain)
        {
            // Unityの擬似null（Destroy後のTerrain）でもDictionaryのキー自体は残り得ます。
            // その場合も派生Meshを必ず破棄し、次のScene/Assembly Reloadへ持ち越しません。
            if (ReferenceEquals(terrain, null) ||
                !s_Records.TryGetValue(terrain, out TerrainRecord record))
            {
                return;
            }

            RestoreNativeHeightmap(record);
            DestroyPatches(record);
            s_Records.Remove(terrain);
        }

        /// <summary>
        /// すべての非保存patchを破棄し、全TerrainのNative表示を復元します。
        /// Scene unload、Assembly Reload、テスト後始末で呼びます。
        /// </summary>
        public static void ReleaseAll()
        {
            s_ReleaseScratch.Clear();
            foreach (Terrain terrain in s_Records.Keys)
            {
                s_ReleaseScratch.Add(terrain);
            }

            for (int i = 0; i < s_ReleaseScratch.Count; i++)
            {
                Release(s_ReleaseScratch[i]);
            }

            s_ReleaseScratch.Clear();
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void RuntimeInit()
        {
            Unsubscribe();
            ReleaseAll();
            EnsureSubscribed();
        }

#if UNITY_EDITOR
        [UnityEditor.InitializeOnLoadMethod]
        private static void EditorInit()
        {
            EnsureSubscribed();
        }
#endif

        private static bool BuildAll(TerrainRecord record, out RadialTerrainPatchDiagnostics diagnostics)
        {
            Terrain terrain = record.Terrain;
            diagnostics = default;
            if (terrain == null || terrain.terrainData == null)
            {
                EnterFault(record, "TerrainまたはTerrainDataが破棄されています。");
                diagnostics = CreateDiagnostics(record);
                return false;
            }

            try
            {
                record.State = RadialTerrainBackendState.Initializing;
                record.FaultReason = null;
                RestoreNativeHeightmap(record);
                DestroyPatches(record);

                record.TerrainData = terrain.terrainData;
                record.MaterialTemplate = terrain.materialTemplate;
                record.HeightmapResolution = record.TerrainData.heightmapResolution;
                record.HolesResolution = record.TerrainData.holesResolution;
                record.Size = record.TerrainData.size;
                record.Layers = record.TerrainData.terrainLayers;
                record.OriginalDrawHeightmap = terrain.drawHeightmap;

                ValidateTerrainData(record.TerrainData);
                RefreshPatchMaterial(record);
                CreateAllPatches(record);
                if (record.Patches.Count == 0)
                {
                    throw new InvalidOperationException("生成対象のTerrain patchがありません。");
                }

                // 全patchが作れた時点で初めてNative surfaceを止めます。途中失敗時は元Terrainを描き続けます。
                terrain.drawHeightmap = false;
                record.NativeHeightmapSuppressed = true;
                record.State = RadialTerrainBackendState.Ready;
                diagnostics = CreateDiagnostics(record);
                return true;
            }
            catch (Exception exception)
            {
                EnterFault(record, exception.Message);
                diagnostics = CreateDiagnostics(record);
                return false;
            }
        }

        private static bool RebuildDirty(TerrainRecord record, out RadialTerrainPatchDiagnostics diagnostics)
        {
            diagnostics = default;
            if (record.Terrain == null || record.Terrain.terrainData == null)
            {
                EnterFault(record, "TerrainまたはTerrainDataが破棄されています。");
                diagnostics = CreateDiagnostics(record);
                return false;
            }

            if (record.State != RadialTerrainBackendState.Ready)
            {
                diagnostics = CreateDiagnostics(record);
                return false;
            }

            if (HasDefinitionChanged(record))
            {
                return BuildAll(record, out diagnostics);
            }

            if (CountDirty(record) == 0)
            {
                RefreshPatchMaterial(record);
                diagnostics = CreateDiagnostics(record);
                return true;
            }

            try
            {
                record.State = RadialTerrainBackendState.Rebuilding;
                RefreshPatchMaterial(record);
                for (int i = 0; i < record.Patches.Count; i++)
                {
                    PatchRecord patch = record.Patches[i];
                    if (patch == null || !patch.Dirty)
                    {
                        continue;
                    }

                    Mesh replacement = BuildPatchMesh(record.TerrainData, patch.SampleRect);
                    replacement.name = patch.Mesh != null ? patch.Mesh.name : "Radial Terrain Patch Mesh";
                    replacement.hideFlags = HideFlags.DontSave;
                    replacement.MarkDynamic();

                    Mesh previous = patch.Mesh;
                    patch.Mesh = replacement;
                    patch.Filter.sharedMesh = replacement;
                    CopyTerrainMaterialState(record, patch.Renderer);
                    patch.Dirty = false;
                    DestroyUnityObject(previous);
                }

                record.State = RadialTerrainBackendState.Ready;
                diagnostics = CreateDiagnostics(record);
                return true;
            }
            catch (Exception exception)
            {
                EnterFault(record, exception.Message);
                diagnostics = CreateDiagnostics(record);
                return false;
            }
        }

        private static void CreateAllPatches(TerrainRecord record)
        {
            int cellsPerAxis = record.TerrainData.heightmapResolution - 1;
            for (int z = 0; z < cellsPerAxis; z += PatchQuadResolution)
            {
                int quadHeight = Mathf.Min(PatchQuadResolution, cellsPerAxis - z);
                for (int x = 0; x < cellsPerAxis; x += PatchQuadResolution)
                {
                    int quadWidth = Mathf.Min(PatchQuadResolution, cellsPerAxis - x);
                    var sampleRect = new RectInt(x, z, quadWidth + 1, quadHeight + 1);
                    record.Patches.Add(CreatePatch(record, sampleRect));
                }
            }
        }

        private static PatchRecord CreatePatch(TerrainRecord record, RectInt sampleRect)
        {
            Mesh mesh = BuildPatchMesh(record.TerrainData, sampleRect);
            mesh.name = $"Radial Terrain Patch {sampleRect.xMin},{sampleRect.yMin}";
            mesh.hideFlags = HideFlags.DontSave;
            mesh.MarkDynamic();

            var patchObject = new GameObject(mesh.name)
            {
                hideFlags = HideFlags.HideAndDontSave,
                layer = record.Terrain.gameObject.layer,
            };
            patchObject.transform.SetParent(record.Terrain.transform, false);

            MeshFilter filter = patchObject.AddComponent<MeshFilter>();
            filter.sharedMesh = mesh;
            MeshRenderer renderer = patchObject.AddComponent<MeshRenderer>();
            renderer.enabled = record.Terrain.enabled;
            CopyTerrainMaterialState(record, renderer);
            CopyBakedLightmap(record.Terrain, renderer);

            return new PatchRecord
            {
                SampleRect = sampleRect,
                GameObject = patchObject,
                Mesh = mesh,
                Filter = filter,
                Renderer = renderer,
            };
        }

        /// <summary>
        /// TerrainDataの高さ・穴をもとに、1patch分のMeshを作ります。
        /// trueは表面、falseは穴というTerrain holesの契約に従い、穴quadは三角形を出しません。
        /// </summary>
        private static Mesh BuildPatchMesh(TerrainData data, RectInt sampleRect)
        {
            if (data == null)
            {
                throw new ArgumentNullException(nameof(data));
            }

            int vertexWidth = sampleRect.width;
            int vertexHeight = sampleRect.height;
            if (vertexWidth < 2 || vertexHeight < 2)
            {
                throw new ArgumentOutOfRangeException(nameof(sampleRect), "patchは最低2×2 sampleが必要です。");
            }

            int resolution = data.heightmapResolution;
            int heightMinX = Mathf.Max(0, sampleRect.xMin - HeightNormalSampleRadius);
            int heightMinZ = Mathf.Max(0, sampleRect.yMin - HeightNormalSampleRadius);
            int heightWidth = Mathf.Min(resolution, sampleRect.xMax + HeightNormalSampleRadius) - heightMinX;
            int heightHeight = Mathf.Min(resolution, sampleRect.yMax + HeightNormalSampleRadius) - heightMinZ;
            float[,] heights = data.GetHeights(heightMinX, heightMinZ, heightWidth, heightHeight);
            bool[,] holes = GetPatchHoles(data, sampleRect);
            int vertexCount = vertexWidth * vertexHeight;
            var vertices = new Vector3[vertexCount];
            var normals = new Vector3[vertexCount];
            var uvs = new Vector2[vertexCount];
            float denominator = resolution - 1;
            Vector3 size = data.size;
            Vector3 sampleScale = data.heightmapScale;
            int heightOffsetX = sampleRect.xMin - heightMinX;
            int heightOffsetZ = sampleRect.yMin - heightMinZ;

            // 同じ高さサンプルを共有し、パッチの継ぎ目にも同じ法線を割り当てます。
            for (int z = 0; z < vertexHeight; z++)
            {
                int heightZ = z + heightOffsetZ;
                int lowerZ = Mathf.Max(0, heightZ - HeightNormalSampleRadius);
                int upperZ = Mathf.Min(heightHeight - 1, heightZ + HeightNormalSampleRadius);
                for (int x = 0; x < vertexWidth; x++)
                {
                    int heightX = x + heightOffsetX;
                    int lowerX = Mathf.Max(0, heightX - HeightNormalSampleRadius);
                    int upperX = Mathf.Min(heightWidth - 1, heightX + HeightNormalSampleRadius);
                    int index = z * vertexWidth + x;
                    float normalizedX = (sampleRect.xMin + x) / denominator;
                    float normalizedZ = (sampleRect.yMin + z) / denominator;
                    vertices[index] = new Vector3(
                        normalizedX * size.x,
                        heights[heightZ, heightX] * size.y,
                        normalizedZ * size.z);
                    float slopeX = (heights[heightZ, upperX] - heights[heightZ, lowerX]) * size.y /
                        ((upperX - lowerX) * sampleScale.x);
                    float slopeZ = (heights[upperZ, heightX] - heights[lowerZ, heightX]) * size.y /
                        ((upperZ - lowerZ) * sampleScale.z);
                    normals[index] = new Vector3(-slopeX, 1.0f, -slopeZ).normalized;
                    uvs[index] = new Vector2(normalizedX, normalizedZ);
                }
            }

            var triangles = new List<int>((vertexWidth - 1) * (vertexHeight - 1) * 6);
            for (int z = 0; z < vertexHeight - 1; z++)
            {
                for (int x = 0; x < vertexWidth - 1; x++)
                {
                    // TerrainData.GetHolesではfalseのセルが穴です。穴の境界は将来skirt生成時に扱います。
                    if (holes != null && !holes[z, x])
                    {
                        continue;
                    }

                    int lowerLeft = z * vertexWidth + x;
                    int lowerRight = lowerLeft + 1;
                    int upperLeft = lowerLeft + vertexWidth;
                    int upperRight = upperLeft + 1;
                    triangles.Add(lowerLeft);
                    triangles.Add(upperLeft);
                    triangles.Add(lowerRight);
                    triangles.Add(lowerRight);
                    triangles.Add(upperLeft);
                    triangles.Add(upperRight);
                }
            }

            var mesh = new Mesh();
            mesh.vertices = vertices;
            mesh.normals = normals;
            mesh.uv = uvs;
            mesh.triangles = triangles.ToArray();
            mesh.RecalculateBounds();
            return mesh;
        }

        private static bool[,] GetPatchHoles(TerrainData data, RectInt sampleRect)
        {
            int quadWidth = sampleRect.width - 1;
            int quadHeight = sampleRect.height - 1;
            if (quadWidth <= 0 || quadHeight <= 0 || data.holesResolution <= 0 ||
                sampleRect.xMin < 0 || sampleRect.yMin < 0 ||
                sampleRect.xMin + quadWidth > data.holesResolution ||
                sampleRect.yMin + quadHeight > data.holesResolution)
            {
                // holes情報を安全に取得できない場合は表面を残します。穴を誤って広げるより安全です。
                return null;
            }

            return data.GetHoles(sampleRect.xMin, sampleRect.yMin, quadWidth, quadHeight);
        }

        private static void RefreshPatchMaterial(TerrainRecord record)
        {
            // TerrainLit は地表全体の UV に unity_LightmapST を適用する。分割後も元の割り当てを共有する。
            int bakedIndex = record.Terrain.lightmapIndex;
            Vector4 scaleOffset = record.Terrain.lightmapScaleOffset;
            if (record.LightmapIndex != bakedIndex || !record.LightmapScaleOffset.Equals(scaleOffset))
            {
                record.LightmapIndex = bakedIndex;
                record.LightmapScaleOffset = scaleOffset;
                foreach (PatchRecord patch in record.Patches)
                    CopyBakedLightmap(record.Terrain, patch.Renderer);
            }
            Material source = record.MaterialTemplate;
            if (source == null) return;

            if (source.shader == null) return;
            bool terrainLitGraph = IsTerrainLitGraph(source);
            var graphNormalKeyword = source.shader.keywordSpace.FindKeyword(GraphPatchPerPixelNormal);
            bool graphSupportsPixelNormals = terrainLitGraph && graphNormalKeyword.isValid;
            RenderTexture surfaceNormalMap = (source.shader.name == ConvertedTerrainLit || graphSupportsPixelNormals) &&
                record.Terrain.drawInstanced && source.IsKeywordEnabled(NativePerPixelNormal)
                ? record.Terrain.normalmapTexture : null;
            bool useGraphPixelNormals = graphSupportsPixelNormals && surfaceNormalMap != null &&
                surfaceNormalMap.width == record.HeightmapResolution && surfaceNormalMap.height == record.HeightmapResolution &&
                record.HeightmapResolution > 1;
            Vector4 surfaceNormalUv = Vector4.zero;
            if (surfaceNormalMap != null)
            {
                float intervals = record.HeightmapResolution - 1;
                surfaceNormalUv = new Vector4(intervals / surfaceNormalMap.width, intervals / surfaceNormalMap.height,
                    0.5f / surfaceNormalMap.width, 0.5f / surfaceNormalMap.height);
            }
            bool mapsChanged = !ReferenceEquals(record.SurfaceNormalMap, surfaceNormalMap) ||
                !record.SurfaceNormalUv.Equals(surfaceNormalUv);
            record.SurfaceNormalMap = surfaceNormalMap;
            record.SurfaceNormalUv = surfaceNormalUv;
            bool hasNormal = false;
            bool hasMask = false;
            for (int i = 0; i < MaxBasePassLayers; i++)
            {
                TerrainLayer layer = i < record.Layers.Length ? record.Layers[i] : null;
                Texture2D normal = layer != null ? layer.normalMapTexture : null;
                Texture2D mask = layer != null ? layer.maskMapTexture : null;
                mapsChanged |= !ReferenceEquals(record.NormalMaps[i], normal) ||
                    !ReferenceEquals(record.MaskMaps[i], mask);
                record.NormalMaps[i] = normal;
                record.MaskMaps[i] = mask;
                hasNormal |= normal != null;
                hasMask |= mask != null;
            }

            // Native Terrain がレイヤーから選ぶバリアントを、独立した MeshRenderer にも渡します。
            // 元の Terrain Material は他の Terrain と共有できるため、変更は一時 Material に限定します。
            bool needsNormal = hasNormal && source.shader.keywordSpace.FindKeyword("_NORMALMAP").isValid &&
                !source.IsKeywordEnabled("_NORMALMAP");
            bool needsMask = hasMask && source.shader.keywordSpace.FindKeyword("_MASKMAP").isValid &&
                !source.IsKeywordEnabled("_MASKMAP");
            // TerrainLit Graph のインスタンス頂点処理は Native Terrain のパッチ座標を使う。
            // ここで描く MeshRenderer の頂点には、すでに高さと地形上の位置が入っている。
            bool disableNativeInstancing = source.enableInstancing && terrainLitGraph;
            if (record.PatchMaterial == null && (needsNormal || needsMask || disableNativeInstancing || useGraphPixelNormals))
            {
                record.PatchMaterial = new Material(source)
                {
                    name = source.name + " (Omni Terrain Patch)",
                    hideFlags = HideFlags.HideAndDontSave,
                };
                mapsChanged = true;
            }

            if (record.PatchMaterial != null)
            {
                long crc = source.ComputeCRC();
                bool patchInstancing = source.enableInstancing && !disableNativeInstancing;
                if (mapsChanged || record.MaterialTemplateCrc != crc || record.PatchMaterial.shader != source.shader ||
                    record.PatchMaterial.enableInstancing != patchInstancing)
                {
                    record.PatchMaterial.shader = source.shader;
                    record.PatchMaterial.CopyPropertiesFromMaterial(source);
                    record.PatchMaterial.enableInstancing = patchInstancing;
                    if (needsNormal) record.PatchMaterial.EnableKeyword("_NORMALMAP");
                    if (needsMask) record.PatchMaterial.EnableKeyword("_MASKMAP");
                    if (graphSupportsPixelNormals) record.PatchMaterial.SetKeyword(graphNormalKeyword, useGraphPixelNormals);
                    record.MaterialTemplateCrc = crc;
                }
            }

            if (!mapsChanged) return;
            foreach (PatchRecord patch in record.Patches)
            {
                CopyTerrainMaterialState(record, patch.Renderer);
            }
        }

        private static bool IsTerrainLitGraph(Material material) => material != null &&
            material.GetTag("ShaderGraphTargetId", false) == "UniversalTerrainLitSubTarget";

        private static void CopyBakedLightmap(Terrain terrain, MeshRenderer renderer)
        {
            if (renderer == null) return;
            renderer.lightmapIndex = terrain.lightmapIndex;
            renderer.lightmapScaleOffset = terrain.lightmapScaleOffset;
        }

        private static void CopyTerrainMaterialState(TerrainRecord record, MeshRenderer renderer)
        {
            Terrain terrain = record.Terrain;
            if (terrain == null || renderer == null)
            {
                return;
            }

            renderer.sharedMaterial = record.PatchMaterial != null ? record.PatchMaterial : record.MaterialTemplate;
            var block = new MaterialPropertyBlock();
            // GetSplatMaterialPropertyBlockは利用者がSetSplatMaterialPropertyBlockで設定した値だけを返し、
            // Terrainが描画時に渡す制御テクスチャやレイヤーの値を含みません。patchはTerrainの外で描くため、
            // それらをTerrainDataから明示的に写します（写さないとTerrainLitのアルベドが0になり黒く描かれました）。
            terrain.GetSplatMaterialPropertyBlock(block);
            WriteTerrainSplatInputs(terrain.terrainData, block, IsTerrainLitGraph(renderer.sharedMaterial));
            // MeshRendererにはTerrainの高さ由来の法線テクスチャが自動で渡らない。
            block.SetVector(s_PatchNormalUvId, record.SurfaceNormalUv);
            if (record.SurfaceNormalMap != null)
            {
                block.SetTexture(s_PatchNormalMapId, record.SurfaceNormalMap);
                if (renderer.sharedMaterial.IsKeywordEnabled(GraphPatchPerPixelNormal))
                {
                    float size = record.HeightmapResolution;
                    block.SetTexture(s_GraphNormalMapId, record.SurfaceNormalMap);
                    block.SetVector(s_GraphHeightmapRecipSizeId, new Vector4(1f / size, 1f / size,
                        1f / (size - 1f), 1f / (size - 1f)));
                }
            }
            renderer.SetPropertyBlock(block);
        }

        /// <summary>URP TerrainLitの基本Pass（最初の4レイヤー）が読む制御テクスチャとレイヤーの値を書きます。</summary>
        private static void WriteTerrainSplatInputs(TerrainData data, MaterialPropertyBlock block, bool terrainLitGraph)
        {
            Texture2D[] alphamaps = data.alphamapTextures;
            if (alphamaps.Length > 0 && alphamaps[0] != null)
            {
                Texture2D control = alphamaps[0];
                block.SetTexture("_Control", control);
                block.SetVector("_Control_ST", new Vector4(1.0f, 1.0f, 0.0f, 0.0f));
                block.SetVector("_Control_TexelSize",
                    new Vector4(1.0f / control.width, 1.0f / control.height, control.width, control.height));
            }

            TerrainLayer[] layers = data.terrainLayers;
            Vector3 size = data.size;
            block.SetFloat("_NumLayersCount", layers.Length);
            for (int index = 0; index < layers.Length && index < MaxBasePassLayers; index++)
            {
                TerrainLayer layer = layers[index];
                if (layer == null)
                {
                    continue;
                }

                Texture2D diffuse = layer.diffuseTexture;
                bool diffuseHasAlpha = diffuse != null && GraphicsFormatUtility.HasAlphaChannel(diffuse.graphicsFormat);
                if (diffuse != null)
                {
                    block.SetTexture("_Splat" + index, diffuse);
                    block.SetVector("_Splat" + index + "_TexelSize",
                        new Vector4(1.0f / diffuse.width, 1.0f / diffuse.height, diffuse.width, diffuse.height));
                    block.SetFloat("_DiffuseHasAlpha" + index, diffuseHasAlpha ? 1.0f : 0.0f);
                }

                Vector2 tileSize = layer.tileSize;
                if (tileSize.x > 0.0f && tileSize.y > 0.0f)
                {
                    block.SetVector("_Splat" + index + "_ST", new Vector4(
                        size.x / tileSize.x,
                        size.z / tileSize.y,
                        layer.tileOffset.x / tileSize.x,
                        layer.tileOffset.y / tileSize.y));
                }

                if (layer.normalMapTexture != null)
                {
                    block.SetTexture("_Normal" + index, layer.normalMapTexture);
                }
                block.SetFloat("_NormalScale" + index, layer.normalScale);
                if (layer.maskMapTexture != null)
                {
                    block.SetTexture("_Mask" + index, layer.maskMapTexture);
                }
                block.SetFloat("_LayerHasMask" + index, layer.maskMapTexture != null ? 1.0f : 0.0f);
                block.SetFloat("_Metallic" + index, layer.metallic);
                // Native Terrain supplies a unit coefficient in diffuse-alpha mode.
                // Terrain Lit Graph reads this coefficient directly when no mask map is present.
                float smoothness = terrainLitGraph && diffuseHasAlpha &&
                    layer.smoothnessSource == TerrainLayerSmoothnessSource.DiffuseAlphaChannel
                    ? 1.0f : layer.smoothness;
                block.SetFloat("_Smoothness" + index, smoothness);
                // TerrainLit は選択された source をそのまま解釈する。RGB の暗黙の alpha=1 を
                // Smoothness に使わないよう、Native Terrain と同じくレイヤーの値へ戻す。
                TerrainLayerSmoothnessSource smoothnessSource = layer.smoothnessSource;
                if (!terrainLitGraph && !diffuseHasAlpha &&
                    smoothnessSource == TerrainLayerSmoothnessSource.DiffuseAlphaChannel)
                    smoothnessSource = TerrainLayerSmoothnessSource.ConstantOnly;
                block.SetFloat("_SmoothnessSource" + index, (float)smoothnessSource);
                block.SetVector("_DiffuseRemapScale" + index, layer.diffuseRemapMax);
                block.SetVector("_MaskMapRemapOffset" + index, layer.maskMapRemapMin);
                block.SetVector("_MaskMapRemapScale" + index, layer.maskMapRemapMax - layer.maskMapRemapMin);
            }
        }

        private static bool SameLayers(TerrainLayer[] recorded, TerrainLayer[] current)
        {
            if (recorded == null || current == null || recorded.Length != current.Length)
            {
                return ReferenceEquals(recorded, current);
            }

            for (int index = 0; index < recorded.Length; index++)
            {
                if (!ReferenceEquals(recorded[index], current[index]))
                {
                    return false;
                }
            }

            return true;
        }

        private static void ValidateTerrainData(TerrainData data)
        {
            if (data == null || data.heightmapResolution < 2)
            {
                throw new InvalidOperationException("heightmapResolutionは2以上でなければなりません。");
            }

            Vector3 size = data.size;
            if (!IsFinite(size) || size.x <= 0.0f || size.y < 0.0f || size.z <= 0.0f)
            {
                throw new InvalidOperationException("TerrainData.sizeが有限かつ有効ではありません。");
            }

            // 5枚目以降のレイヤーはTerrainLitの追加Pass（TerrainLitAdd）で重ねますが、patchは基本Passだけを描きます。
            // 一部のレイヤーが欠けた絵を出さず、Native Terrainを表示する安全側へ倒します。
            if (data.terrainLayers.Length > MaxBasePassLayers)
            {
                throw new InvalidOperationException(
                    "Radial Terrain patchは基本Passの" + MaxBasePassLayers + "レイヤーまで対応します（現在" +
                    data.terrainLayers.Length + "レイヤー）。");
            }
        }

        private static bool HasDefinitionChanged(TerrainRecord record)
        {
            Terrain terrain = record.Terrain;
            TerrainData data = terrain != null ? terrain.terrainData : null;
            return data == null ||
                !ReferenceEquals(record.TerrainData, data) ||
                record.HeightmapResolution != data.heightmapResolution ||
                record.HolesResolution != data.holesResolution ||
                record.Size != data.size ||
                !ReferenceEquals(record.MaterialTemplate, terrain.materialTemplate) ||
                !SameLayers(record.Layers, data.terrainLayers);
        }

        private static int CountDirty(TerrainRecord record)
        {
            int count = 0;
            for (int i = 0; i < record.Patches.Count; i++)
            {
                if (record.Patches[i] != null && record.Patches[i].Dirty)
                {
                    count++;
                }
            }

            return count;
        }

        private static void MarkAllDirty(TerrainRecord record)
        {
            for (int i = 0; i < record.Patches.Count; i++)
            {
                if (record.Patches[i] != null)
                {
                    record.Patches[i].Dirty = true;
                }
            }
        }

        private static void EnterFault(TerrainRecord record, string reason)
        {
            RestoreNativeHeightmap(record);
            DestroyPatches(record);
            record.State = RadialTerrainBackendState.Faulted;
            record.FaultReason = string.IsNullOrWhiteSpace(reason) ? "不明なTerrain patch構築エラーです。" : reason;
        }

        private static void RestoreNativeHeightmap(TerrainRecord record)
        {
            if (record == null || !record.NativeHeightmapSuppressed)
            {
                return;
            }

            if (record.Terrain != null)
            {
                record.Terrain.drawHeightmap = record.OriginalDrawHeightmap;
            }

            record.NativeHeightmapSuppressed = false;
        }

        private static void ShowPatches(TerrainRecord record)
        {
            if (!record.HiddenForCamera)
            {
                return;
            }

            record.HiddenForCamera = false;
            if (record.State != RadialTerrainBackendState.Ready || record.Terrain == null)
            {
                return;
            }

            SetPatchRenderingOff(record, false);
            record.Terrain.drawHeightmap = false;
            record.NativeHeightmapSuppressed = true;
        }

        private static void SetPatchRenderingOff(TerrainRecord record, bool off)
        {
            for (int i = 0; i < record.Patches.Count; i++)
            {
                MeshRenderer renderer = record.Patches[i]?.Renderer;
                if (renderer != null)
                {
                    renderer.forceRenderingOff = off;
                }
            }
        }

        private static void DestroyPatches(TerrainRecord record)
        {
            if (record != null) RadialTerrainVegetationBackend.Release(record.Terrain);
            if (record == null)
            {
                return;
            }

            for (int i = record.Patches.Count - 1; i >= 0; i--)
            {
                PatchRecord patch = record.Patches[i];
                if (patch == null)
                {
                    continue;
                }

                DestroyUnityObject(patch.GameObject);
                DestroyUnityObject(patch.Mesh);
            }

            record.Patches.Clear();
            record.HiddenForCamera = false;
            DestroyUnityObject(record.PatchMaterial);
            record.PatchMaterial = null;
            record.MaterialTemplateCrc = 0;
        }

        private static RadialTerrainPatchDiagnostics CreateDiagnostics(TerrainRecord record)
        {
            return new RadialTerrainPatchDiagnostics(
                record.State,
                record.Patches.Count,
                CountDirty(record),
                record.NativeHeightmapSuppressed,
                record.FaultReason);
        }

        private static void EnsureSubscribed()
        {
            if (s_Subscribed)
            {
                return;
            }

            TerrainCallbacks.heightmapChanged += OnHeightmapChanged;
            TerrainCallbacks.textureChanged += OnTextureChanged;
            SceneManager.sceneUnloaded += OnSceneUnloaded;
            Application.quitting += ReleaseAll;
#if UNITY_EDITOR
            UnityEditor.AssemblyReloadEvents.beforeAssemblyReload += ReleaseAll;
            UnityEditor.EditorApplication.quitting += ReleaseAll;
            UnityEditor.SceneManagement.EditorSceneManager.sceneSaving += OnSceneSaving;
#endif
            s_Subscribed = true;
        }

        private static void Unsubscribe()
        {
            if (!s_Subscribed)
            {
                return;
            }

            TerrainCallbacks.heightmapChanged -= OnHeightmapChanged;
            TerrainCallbacks.textureChanged -= OnTextureChanged;
            SceneManager.sceneUnloaded -= OnSceneUnloaded;
            Application.quitting -= ReleaseAll;
#if UNITY_EDITOR
            UnityEditor.AssemblyReloadEvents.beforeAssemblyReload -= ReleaseAll;
            UnityEditor.EditorApplication.quitting -= ReleaseAll;
            UnityEditor.SceneManagement.EditorSceneManager.sceneSaving -= OnSceneSaving;
#endif
            s_Subscribed = false;
        }

        private static void OnHeightmapChanged(Terrain terrain, RectInt heightRegion, bool synched)
        {
            MarkHeightmapDirty(terrain, heightRegion);
        }

        private static void OnTextureChanged(Terrain terrain, string textureName, RectInt texelRegion, bool synched)
        {
            // patchは穴のquadの三角形を出さないことで穴を表すため、穴の変更だけがMeshの形を変えます。
            // alphamapはTerrainDataのテクスチャをそのまま参照しているので、作り直しは要りません。
            if (textureName == TerrainData.HolesTextureName)
            {
                MarkHolesDirty(terrain, texelRegion);
            }
        }

        private static void OnSceneUnloaded(Scene scene)
        {
            ReleaseScene(scene);
        }

#if UNITY_EDITOR
        private static void OnSceneSaving(Scene scene, string path)
        {
            // drawHeightmap=falseや一時MeshRendererをSceneへ焼き付けないため、保存前に必ず解除します。
            ReleaseScene(scene);
        }
#endif

        private static void ReleaseScene(Scene scene)
        {
            s_ReleaseScratch.Clear();
            foreach (KeyValuePair<Terrain, TerrainRecord> pair in s_Records)
            {
                Terrain terrain = pair.Key;
                if (terrain == null || terrain.gameObject.scene == scene)
                {
                    s_ReleaseScratch.Add(terrain);
                }
            }

            for (int i = 0; i < s_ReleaseScratch.Count; i++)
            {
                Release(s_ReleaseScratch[i]);
            }

            s_ReleaseScratch.Clear();
        }

        private static void DestroyUnityObject(UnityEngine.Object target)
        {
            if (target == null)
            {
                return;
            }

            if (Application.isPlaying)
            {
                UnityEngine.Object.Destroy(target);
            }
            else
            {
                UnityEngine.Object.DestroyImmediate(target);
            }
        }

        private static bool IsFinite(Vector3 value)
        {
            return float.IsFinite(value.x) && float.IsFinite(value.y) && float.IsFinite(value.z);
        }
    }
}
