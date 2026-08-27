using System.Collections.Generic;
using NUnit.Framework;
using Omni;
using UnityEngine;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// TerrainDataを正本にした、非保存のRadial Terrainパッチ基盤を検証します。
    /// Galaxy/Saturnの実Sceneを保存せずに、Native Terrainとの切替と更新通知を確認します。
    /// </summary>
    [TestFixture]
    public sealed class RadialTerrainPatchRegistryTests
    {
        private readonly List<GameObject> m_CreatedObjects = new();
        private readonly List<TerrainData> m_CreatedData = new();

        [TearDown]
        public void TearDown()
        {
            RadialTerrainPatchRegistry.ReleaseAll();

            for (int i = m_CreatedObjects.Count - 1; i >= 0; i--)
            {
                if (m_CreatedObjects[i] != null)
                {
                    Object.DestroyImmediate(m_CreatedObjects[i]);
                }
            }

            m_CreatedObjects.Clear();

            for (int i = m_CreatedData.Count - 1; i >= 0; i--)
            {
                if (m_CreatedData[i] != null)
                {
                    Object.DestroyImmediate(m_CreatedData[i]);
                }
            }

            m_CreatedData.Clear();
        }

        [Test]
        public void TryActivate_ReadyThenRelease_HidesOnlyNativeSurfaceAndRestoresIt()
        {
            Terrain terrain = CreateTerrain("Terrain patch ready", 33);
            terrain.drawHeightmap = true;
            terrain.drawTreesAndFoliage = true;
            float detailDensity = terrain.detailObjectDensity;

            Assert.That(
                RadialTerrainPatchRegistry.TryActivate(terrain, out RadialTerrainPatchDiagnostics ready),
                Is.True);
            Assert.That(ready.State, Is.EqualTo(RadialTerrainBackendState.Ready));
            Assert.That(ready.PatchCount, Is.EqualTo(1));
            Assert.That(ready.NativeHeightmapSuppressed, Is.True);
            Assert.That(ready.TreesAndDetailsUntouched, Is.True);
            Assert.That(terrain.drawHeightmap, Is.False,
                "パッチbackendがReadyになった後だけNative surfaceを止めます。");
            Assert.That(terrain.drawTreesAndFoliage, Is.True,
                "v1ではTree/Detailの描画設定を変更しません。");
            Assert.That(terrain.detailObjectDensity, Is.EqualTo(detailDensity));

            var patches = new List<MeshRenderer>();
            Assert.That(RadialTerrainPatchRegistry.TryGetPatchRenderers(terrain, patches), Is.True);
            Assert.That(patches, Has.Count.EqualTo(1));
            Assert.That(patches[0].transform.IsChildOf(terrain.transform), Is.True);
            Assert.That((patches[0].gameObject.hideFlags & HideFlags.DontSave) != 0, Is.True,
                "生成patchはScene/Prefabへ保存してはいけません。");
            Assert.That(patches[0].GetComponent<MeshFilter>().sharedMesh.vertexCount,
                Is.EqualTo(33 * 33));

            RadialTerrainPatchRegistry.Release(terrain);

            Assert.That(terrain.drawHeightmap, Is.True,
                "backendを解除したら元のNative Terrain表示を復元します。");
            Assert.That(RadialTerrainPatchRegistry.TryGetDiagnostics(terrain, out _), Is.False);
        }

        [Test]
        public void MarkHeightmapDirty_RebuildDirty_UpdatesOnlyIntersectingPatchState()
        {
            Terrain terrain = CreateTerrain("Terrain patch dirty", 65);
            Assert.That(
                RadialTerrainPatchRegistry.TryActivate(terrain, out RadialTerrainPatchDiagnostics initial),
                Is.True);
            Assert.That(initial.PatchCount, Is.EqualTo(4));
            Assert.That(initial.DirtyPatchCount, Is.Zero);

            // 左上の小領域だけを変更した通知として渡し、全Terrainを無条件にdirtyにしません。
            RadialTerrainPatchRegistry.MarkHeightmapDirty(terrain, new RectInt(1, 1, 2, 2));

            Assert.That(RadialTerrainPatchRegistry.TryGetDiagnostics(terrain, out RadialTerrainPatchDiagnostics dirty),
                Is.True);
            Assert.That(dirty.DirtyPatchCount, Is.EqualTo(1));

            Assert.That(RadialTerrainPatchRegistry.RebuildDirty(terrain, out RadialTerrainPatchDiagnostics rebuilt),
                Is.True);
            Assert.That(rebuilt.State, Is.EqualTo(RadialTerrainBackendState.Ready));
            Assert.That(rebuilt.DirtyPatchCount, Is.Zero);
            Assert.That(terrain.drawHeightmap, Is.False);
        }

        private Terrain CreateTerrain(string name, int heightmapResolution)
        {
            var data = new TerrainData
            {
                heightmapResolution = heightmapResolution,
                size = new Vector3(heightmapResolution - 1, 40.0f, heightmapResolution - 1),
            };
            this.m_CreatedData.Add(data);

            data.SetHeights(0, 0, new float[heightmapResolution, heightmapResolution]);
            GameObject gameObject = Terrain.CreateTerrainGameObject(data);
            gameObject.name = name;
            this.m_CreatedObjects.Add(gameObject);
            return gameObject.GetComponent<Terrain>();
        }
    }
}
