using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace Omni.Verification.Editor
{
    /// <summary>Fantasy Demo の固定視点で岩の候補を絞り、実画像への寄与と影を個別に調べる。</summary>
    internal static class FantasyRockProbe
    {
        [Serializable]
        private sealed class Observation
        {
            public string stage, light, renderer, mesh, casting, shader, materials;
            public int changedPixels;
            public float distance;
            public string terrain;
            public bool terrainInstanced;
            public float terrainPixelError;
            public string[] features;
            public List<string> trials = new List<string>();
        }

        // この領域は対象を選ぶためだけに使い、全画面の合否には使わない。
        private static Color32[] ReadPixels(string path)
        {
            var image = new Texture2D(2, 2);
            try
            {
                if (!image.LoadImage(File.ReadAllBytes(path)) || image.width != 640 || image.height != 360)
                    throw new InvalidDataException(path);
                return image.GetPixels32();
            }
            finally { UnityEngine.Object.DestroyImmediate(image); }
        }

        private static int CountChanges(Color32[] first, Color32[] next)
        {
            int changes = 0;
            for (int y = 46; y <= 71; y++)
            for (int x = 92; x <= 101; x++)
            {
                int index = (359 - y) * 640 + x;
                var a = first[index];
                var b = next[index];
                if (Math.Abs(a.r - b.r) > 16 || Math.Abs(a.g - b.g) > 16 || Math.Abs(a.b - b.b) > 16)
                    changes++;
            }
            return changes;
        }

        private static List<(MeshRenderer renderer, Mesh mesh, float depth)> Candidates(Camera camera)
        {
            var hits = new List<(MeshRenderer, Mesh, float)>();
            var intersect = typeof(HandleUtility).GetMethod("IntersectRayMesh",
                BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Static, null,
                new[] { typeof(Ray), typeof(Mesh), typeof(Matrix4x4), typeof(RaycastHit).MakeByRefType() }, null);
            if (intersect == null) throw new MissingMethodException("HandleUtility.IntersectRayMesh");
            var ray = camera.ViewportPointToRay(new Vector3(96.5f / 640f, 1f - 59.5f / 360f, 0));
            foreach (var item in camera.gameObject.scene.GetRootGameObjects()
                .SelectMany(root => root.GetComponentsInChildren<MeshRenderer>()))
            {
                if (!item.enabled || !item.bounds.IntersectRay(ray) ||
                    !item.TryGetComponent<MeshFilter>(out var filter) || !filter.sharedMesh) continue;
                var args = new object[] { ray, filter.sharedMesh, item.localToWorldMatrix, default(RaycastHit) };
                if ((bool)intersect.Invoke(null, args))
                    hits.Add((item, filter.sharedMesh, ((RaycastHit)args[3]).distance));
            }
            return hits.OrderBy(hit => hit.Item3).ToList();
        }

        /// <summary>capture は同一の StandardRequest と固定時刻でPNGを保存し、絶対パスを返す。</summary>
        internal static void Run(Camera camera, ScriptableRendererData renderer, string stage,
            string baseline, string output, Func<string, string> capture)
        {
            var first = ReadPixels(baseline);
            var sun = RenderSettings.sun;
            if (!sun || !sun.isActiveAndEnabled)
                sun = camera.gameObject.scene.GetRootGameObjects().SelectMany(root => root.GetComponentsInChildren<Light>())
                    .Where(l => l.type == LightType.Directional && l.isActiveAndEnabled)
                    .OrderByDescending(l => l.intensity).First();
            var report = new Observation { stage = stage, light = sun.name + " " + sun.shadows,
                features = renderer.rendererFeatures.Where(f => f && f.isActive).Select(f => f.name).ToArray() };
            void Save() => File.WriteAllText(Path.Combine(output, stage + "-rock.json"), JsonUtility.ToJson(report, true));
            var previous = camera.targetTexture;
            var target = RenderTexture.GetTemporary(640, 360, 24);
            List<(MeshRenderer renderer, Mesh mesh, float depth)> candidates;
            Ray ray;
            try
            {
                camera.targetTexture = target;
                ray = camera.ViewportPointToRay(new Vector3(96.5f / 640f, 1f - 59.5f / 360f, 0));
                candidates = Candidates(camera);
            }
            finally
            {
                camera.targetTexture = previous;
                RenderTexture.ReleaseTemporary(target);
            }
            int index = 0;
            foreach (var hit in candidates.Take(16))
            {
                var item = hit.renderer;
                string id = "hidden-" + index++;
                var hidden = item.forceRenderingOff;
                int changed;
                try
                {
                    item.forceRenderingOff = true;
                    changed = CountChanges(first, ReadPixels(capture(id)));
                }
                finally { item.forceRenderingOff = hidden; }
                string path = AnimationUtility.CalculateTransformPath(item.transform, null);
                report.trials.Add(id + " " + path + " " + changed);
                Save();
                if (changed == 0) continue;
                report.renderer = path;
                report.mesh = AssetDatabase.GetAssetPath(hit.mesh) + " " + hit.mesh.name;
                report.distance = hit.depth;
                report.changedPixels = changed;
                var materials = item.sharedMaterials;
                report.materials = string.Join("|", materials.Where(m => m).Select(AssetDatabase.GetAssetPath));
                report.shader = string.Join("|", materials.Where(m => m).Select(m => m.shader.name + " " +
                    string.Join(",", Enumerable.Range(0, m.passCount).Select(m.GetPassName))));
                var casting = item.shadowCastingMode;
                report.casting = casting.ToString();
                Save();
                capture("visible");
                try { item.shadowCastingMode = ShadowCastingMode.Off; capture("cast-off"); }
                finally { item.shadowCastingMode = casting; }
                bool receives = item.receiveShadows;
                var copies = materials.Select(m => m ? new Material(m) : null).ToArray();
                try
                {
                    foreach (var copy in copies.Where(m => m))
                    {
                        if (copy.HasProperty("_ReceiveShadows")) copy.SetFloat("_ReceiveShadows", 0);
                        copy.EnableKeyword("_RECEIVE_SHADOWS_OFF");
                    }
                    item.receiveShadows = false;
                    item.sharedMaterials = copies;
                    capture("receive-off");
                }
                finally
                {
                    item.sharedMaterials = materials;
                    item.receiveShadows = receives;
                    foreach (var copy in copies) if (copy) UnityEngine.Object.DestroyImmediate(copy);
                }
                break;
            }
            if (report.changedPixels == 0)
            {
                foreach (var terrain in camera.gameObject.scene.GetRootGameObjects()
                    .SelectMany(root => root.GetComponentsInChildren<Terrain>())
                    .Where(t => t.isActiveAndEnabled && t.drawHeightmap && t.terrainData))
                {
                    var bounds = terrain.terrainData.bounds;
                    bounds.center += terrain.GetPosition();
                    if (!bounds.IntersectRay(ray)) continue;
                    string id = "terrain-hidden-" + index++;
                    int changed;
                    try
                    {
                        terrain.drawHeightmap = false;
                        changed = CountChanges(first, ReadPixels(capture(id)));
                    }
                    finally { terrain.drawHeightmap = true; }
                    report.trials.Add(id + " " + terrain.name + " " + changed);
                    if (changed == 0) continue;
                    report.renderer = AnimationUtility.CalculateTransformPath(terrain.transform, null);
                    report.terrain = AssetDatabase.GetAssetPath(terrain.terrainData);
                    report.terrainInstanced = terrain.drawInstanced;
                    report.terrainPixelError = terrain.heightmapPixelError;
                    if (terrain.TryGetComponent<TerrainCollider>(out var collider) &&
                        collider.Raycast(ray, out var hit, float.MaxValue)) report.distance = hit.distance;
                    report.changedPixels = changed;
                    var material = terrain.materialTemplate;
                    if (material)
                    {
                        report.materials = AssetDatabase.GetAssetPath(material);
                        report.shader = material.shader.name + " " +
                            string.Join(",", Enumerable.Range(0, material.passCount).Select(material.GetPassName));
                    }
                    var casting = terrain.shadowCastingMode;
                    report.casting = casting.ToString();
                    Save();
                    capture("visible");
                    try { terrain.shadowCastingMode = ShadowCastingMode.Off; capture("cast-off"); }
                    finally { terrain.shadowCastingMode = casting; }
                    try { terrain.heightmapPixelError = 1f; capture("terrain-detail"); }
                    finally { terrain.heightmapPixelError = report.terrainPixelError; }
                    try { terrain.drawInstanced = !report.terrainInstanced; capture("terrain-instancing"); }
                    finally { terrain.drawInstanced = report.terrainInstanced; }
                    break;
                }
            }
            Save();
            var shadows = sun.shadows;
            try { sun.shadows = LightShadows.None; capture("sun-off"); }
            finally { sun.shadows = shadows; }
            foreach (var feature in renderer.rendererFeatures.Where(f => f && f.isActive &&
                         f.GetType().Name == "ScreenSpaceAmbientOcclusion").ToArray())
            {
                try { feature.SetActive(false); capture("ssao-off"); }
                finally { feature.SetActive(true); }
            }
            var data = camera.GetComponent<UniversalAdditionalCameraData>();
            if (data && data.renderPostProcessing)
            {
                try { data.renderPostProcessing = false; capture("post-off"); }
                finally { data.renderPostProcessing = true; }
            }
            capture("restored");
        }
    }
}
