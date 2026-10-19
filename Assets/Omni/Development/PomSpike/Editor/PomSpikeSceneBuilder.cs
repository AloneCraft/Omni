using System;
using System.IO;
using PomSpike;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace PomSpike.Editor
{
    /// <summary>PomSpike.unity・高さ場テクスチャ・材質・平面メッシュを作ります(開発用)。</summary>
    public static class PomSpikeSceneBuilder
    {
        public const string Root = "Assets/Omni/Development/PomSpike";
        public const string ScenePath = Root + "/PomSpike.unity";
        public const string HeightPath = Root + "/Data/PomHeight.asset";
        public const string QuadPath = Root + "/Data/PomQuad.asset";
        public const string PomMaterialPath = Root + "/Data/PomSpike_Pom.mat";
        public const string MeshMaterialPath = Root + "/Data/PomSpike_Mesh.mat";
        public const int N = 512;
        public const float Tile = 4f;
        public const float Amplitude = 0.12f;
        public const float QuadZMax = 80f;

        [MenuItem("Window/Omni Development/Pom Spike/Build Scene")]
        public static void BuildScene()
        {
            Directory.CreateDirectory(Root + "/Data");
            Texture2D height = BuildHeightTexture();
            Mesh quad = BuildQuad();
            Shader shader = Shader.Find("Omni/Development/PomSpike/Ground");
            if (shader == null) throw new InvalidOperationException("Shader Omni/Development/PomSpike/Ground が見つかりません。");
            Material pom = BuildMaterial(PomMaterialPath, shader, height);
            Material mesh = BuildMaterial(MeshMaterialPath, shader, height);

            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            var camGo = new GameObject("Cam");
            var cam = camGo.AddComponent<Camera>();
            cam.nearClipPlane = 0.05f;
            cam.farClipPlane = 1000f;
            cam.fieldOfView = 50f;
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.03f, 0.04f, 0.08f, 1f);
            cam.allowMSAA = false;
            cam.enabled = true;
            camGo.tag = "MainCamera";
            camGo.transform.position = new Vector3(0, 1.7f, 0);
            camGo.transform.rotation = Quaternion.Euler(12f, 0, 0);

            var quadGo = new GameObject("PomQuad");
            quadGo.AddComponent<MeshFilter>().sharedMesh = quad;
            quadGo.AddComponent<MeshRenderer>().sharedMaterial = pom;

            var patchGo = new GameObject("MeshPatch");
            var patch = patchGo.AddComponent<PomMeshPatch>();
            patch.heightMap = height;
            patch.amplitude = Amplitude;
            patch.tile = Tile;
            patch.zMin = -1f;
            patch.zMax = 24f;
            patchGo.AddComponent<MeshRenderer>().sharedMaterial = mesh;
            patch.Rebuild();
            patchGo.GetComponent<MeshRenderer>().enabled = false;

            var liveGo = new GameObject("Live");
            var live = liveGo.AddComponent<PomSpikeLive>();
            live.cam = cam;
            live.quad = quadGo.GetComponent<MeshRenderer>();
            live.patch = patchGo.GetComponent<MeshRenderer>();

            EditorSceneManager.SaveScene(scene, ScenePath);
            AssetDatabase.SaveAssets();
        }

        static Material BuildMaterial(string path, Shader shader, Texture2D height)
        {
            var m = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (m == null)
            {
                m = new Material(shader);
                AssetDatabase.CreateAsset(m, path);
            }
            m.shader = shader;
            m.SetTexture("_PomHeight", height);
            m.SetFloat("_PomAmp", Amplitude);
            m.SetFloat("_PomTile", Tile);
            EditorUtility.SetDirty(m);
            return m;
        }

        static Mesh BuildQuad()
        {
            var q = AssetDatabase.LoadAssetAtPath<Mesh>(QuadPath);
            if (q == null)
            {
                q = new Mesh { name = "PomQuad" };
                AssetDatabase.CreateAsset(q, QuadPath);
            }
            q.Clear();
            q.vertices = new[]
            {
                new Vector3(-2.2f, 0, -1.5f), new Vector3(2.2f, 0, -1.5f),
                new Vector3(-2.2f, 0, QuadZMax), new Vector3(2.2f, 0, QuadZMax),
            };
            q.triangles = new[] { 0, 2, 1, 1, 2, 3 };
            q.bounds = new Bounds(new Vector3(0, -Amplitude * 0.5f, QuadZMax * 0.5f), new Vector3(4.4f, Amplitude * 2f, QuadZMax + 3f));
            EditorUtility.SetDirty(q);
            return q;
        }

        // 周期Nの値ノイズ(整数格子のハッシュ)。
        static float Hash(int x, int y, int seed)
        {
            unchecked
            {
                uint h = (uint)(x * 374761393 + y * 668265263 + seed * 1274126177);
                h = (h ^ (h >> 13)) * 1274126177u;
                h ^= h >> 16;
                return (h & 0xFFFFFF) / (float)0x1000000;
            }
        }

        static float ValueNoise(float u, float v, int period, int seed)
        {
            float x = u * period, y = v * period;
            int x0 = Mathf.FloorToInt(x), y0 = Mathf.FloorToInt(y);
            float fx = x - x0, fy = y - y0;
            fx = fx * fx * (3 - 2 * fx);
            fy = fy * fy * (3 - 2 * fy);
            int xa = ((x0 % period) + period) % period, xb = (xa + 1) % period;
            int ya = ((y0 % period) + period) % period, yb = (ya + 1) % period;
            float a = Mathf.Lerp(Hash(xa, ya, seed), Hash(xb, ya, seed), fx);
            float b = Mathf.Lerp(Hash(xa, yb, seed), Hash(xb, yb, seed), fx);
            return Mathf.Lerp(a, b, fy);
        }

        public static float[] BakeHeights()
        {
            var h = new float[N * N];
            var rng = new System.Random(20261019);
            var craters = new (float x, float y, float r, float d)[10];
            for (int i = 0; i < craters.Length; i++)
                craters[i] = ((float)rng.NextDouble(), (float)rng.NextDouble(), Mathf.Lerp(0.15f, 0.9f, (float)rng.NextDouble()), Mathf.Lerp(0.3f, 1f, (float)rng.NextDouble()));
            float min = float.MaxValue, max = float.MinValue;
            for (int iy = 0; iy < N; iy++)
            {
                for (int ix = 0; ix < N; ix++)
                {
                    float u = (ix + 0.5f) / N, v = (iy + 0.5f) / N;
                    // 周期4mの4m→1m(period 4)・0.25m(16)・0.06m(64)の3段 + クレーター。
                    float val = 0.55f * ValueNoise(u, v, 4, 1) + 0.30f * ValueNoise(u, v, 16, 2) + 0.15f * ValueNoise(u, v, 64, 3);
                    foreach (var c in craters)
                    {
                        float dx = Mathf.Abs(u - c.x); dx = Mathf.Min(dx, 1f - dx);
                        float dy = Mathf.Abs(v - c.y); dy = Mathf.Min(dy, 1f - dy);
                        float r = Mathf.Sqrt(dx * dx + dy * dy) * Tile / c.r;
                        if (r < 1f) val -= c.d * 0.5f * (1f - r * r);
                        else if (r < 1.4f) val += c.d * 0.08f * (1.4f - r);
                    }
                    h[iy * N + ix] = val;
                    min = Mathf.Min(min, val); max = Mathf.Max(max, val);
                }
            }
            for (int i = 0; i < h.Length; i++) h[i] = (h[i] - min) / (max - min);
            return h;
        }

        static Texture2D BuildHeightTexture()
        {
            var existing = AssetDatabase.LoadAssetAtPath<Texture2D>(HeightPath);
            if (existing != null) return existing;
            var t = new Texture2D(N, N, TextureFormat.RFloat, false, true)
            {
                name = "PomHeight",
                wrapMode = TextureWrapMode.Repeat,
                filterMode = FilterMode.Bilinear,
            };
            t.SetPixelData(BakeHeights(), 0);
            t.Apply(false, false);
            AssetDatabase.CreateAsset(t, HeightPath);
            return t;
        }
    }
}
