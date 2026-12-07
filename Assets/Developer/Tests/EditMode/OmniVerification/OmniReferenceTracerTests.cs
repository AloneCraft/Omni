using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using Omni.Verification.Reference;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using L = Omni.Logical;
using LogicalTransform = Omni.Logical.Transform;

namespace Omni.Verification.Tests
{
    /// <summary>
    /// 正解の見本(CPU の double で描く絵)が、遠い場所・とても長い物でも正確であることを確かめます。GPU は使いません。
    /// </summary>
    public sealed class OmniReferenceTracerTests
    {
        private readonly List<GameObject> m_Objects = new List<GameObject>();

        [TearDown]
        public void TearDown()
        {
            foreach (GameObject go in m_Objects)
                if (go != null) Object.DestroyImmediate(go);
            m_Objects.Clear();
        }

        private static L.Scalar S(double value)
        {
            Assert.That(L.Scalar.TryFromDouble(value, out L.Scalar scalar), Is.True, value.ToString("R"));
            return scalar;
        }

        private static L.Vector3 V(double x, double y, double z) => new L.Vector3(S(x), S(y), S(z));

        private static L.Quaternion Q(Quaternion q)
        {
            Assert.That(L.Quaternion.TryFromFloat4(q.x, q.y, q.z, q.w, out L.Quaternion result), Is.True);
            return result;
        }

        private LogicalTransform Logical(string name, Transform parent)
        {
            var go = new GameObject(name);
            if (parent == null) m_Objects.Add(go);
            else go.transform.SetParent(parent, false);
            return go.AddComponent<LogicalTransform>();
        }

        /// <summary>原点から <paramref name="frameDistance"/> m の枠に、Camera と、長さ <paramref name="length"/> m の 30° 傾けた柱を置く。</summary>
        private (Camera Camera, Transform Frame) TiltedPillar(double frameDistance, double length, double cameraZ)
        {
            LogicalTransform root = Logical("Reference Test Root", null);
            LogicalTransform frame = Logical("Frame", root.transform);
            frame.LocalPosition = V(frameDistance, 0, 0);
            LogicalTransform pivot = Logical("Pivot", frame.transform);
            pivot.LocalPosition = V(0, 1.7, 30);
            pivot.LocalRotation = Q(Quaternion.Euler(30f, 0f, 0f));
            LogicalTransform pillar = Logical("Pillar", pivot.transform);
            pillar.LocalPosition = V(0, -length * 0.25, 0);
            pillar.LocalScale = V(0.8, length, 0.8);
            pillar.gameObject.AddComponent<MeshFilter>().sharedMesh = Resources.GetBuiltinResource<Mesh>("Cube.fbx");
            pillar.gameObject.AddComponent<MeshRenderer>();
            LogicalTransform eye = Logical("Camera", frame.transform);
            eye.LocalPosition = V(0, 1.7, cameraZ);
            Camera camera = eye.gameObject.AddComponent<Camera>();
            camera.enabled = false;
            camera.fieldOfView = 60f;
            camera.nearClipPlane = 0.03f;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = Color.black;
            return (camera, frame.transform);
        }

        private static OmniReferenceTracer.Image Draw(Camera camera, Transform frame) =>
            OmniReferenceTracer.Render(OmniReferenceScene.Capture(camera, frame, 16f / 9f), 96, 54, parallel: false);

        private static int Differing(OmniReferenceTracer.Image a, OmniReferenceTracer.Image b)
        {
            int count = 0;
            for (int i = 0; i < a.Pixels.Length; i += 4)
            {
                int d = Mathf.Max(Mathf.Abs(a.Pixels[i] - b.Pixels[i]), Mathf.Max(Mathf.Abs(a.Pixels[i + 1] - b.Pixels[i + 1]),
                    Mathf.Abs(a.Pixels[i + 2] - b.Pixels[i + 2])));
                if (d > 2) count++;
            }
            return count;
        }

        [UnityEngine.TestTools.UnityTest]
        public System.Collections.IEnumerator LegacyProbeLightIgnoresCameraCullingBounds()
        {
            const string fixture = "Assets/Developer/Verification/Core/Fixtures/Basics/L02_BakedLights.unity";
            Scene previous = SceneManager.GetActiveScene();
            Scene room = SceneManager.GetSceneByPath(fixture);
            bool opened = !room.isLoaded;
            var previousPipeline = QualitySettings.renderPipeline;
            var root = new GameObject("Reference probe sample");
            m_Objects.Add(root);
            try
            {
                if (opened) room = EditorSceneManager.OpenScene(fixture, OpenSceneMode.Additive);
                Assert.That(SceneManager.SetActiveScene(room), Is.True);
                if (opened) SceneManager.MoveGameObjectToScene(root, room);
                var pipeline = UnityEditor.AssetDatabase.LoadAssetAtPath<UnityEngine.Rendering.Universal.UniversalRenderPipelineAsset>(
                    "Assets/Developer/Verification/Core/Settings/OmniVerification_URP.asset");
                Assert.That(pipeline, Is.Not.Null);
                QualitySettings.renderPipeline = pipeline;
                yield return null;
                Assert.That(LightProbes.GetSharedLightProbesForScene(room), Is.Not.Null, "ベイク済み fixture のプローブ");
                LightProbes.Tetrahedralize();
                LightProbes probes = LightmapSettings.lightProbes;
                Assert.That(probes, Is.Not.Null);
                var positions = probes.positions;
                var baked = probes.bakedProbes;
                Assert.That(positions.Length, Is.GreaterThan(1));
                int other = Enumerable.Range(1, positions.Length - 1).OrderByDescending(i =>
                    Mathf.Abs(baked[i][0, 0] - baked[0][0, 0]) + Mathf.Abs(baked[i][2, 0] - baked[0][2, 0])).First();
                var surface = GameObject.CreatePrimitive(PrimitiveType.Sphere);
                surface.transform.SetParent(root.transform, false);
                surface.transform.position = positions[0];
                var renderer = surface.GetComponent<MeshRenderer>();
                renderer.lightProbeUsage = UnityEngine.Rendering.LightProbeUsage.BlendProbes;
                renderer.lightmapIndex = -1;
                var camera = new GameObject("Reference eye").AddComponent<Camera>();
                camera.transform.SetParent(root.transform, false);
                camera.enabled = false;
                var anchor = new GameObject("Reference probe anchor").transform;
                anchor.SetParent(root.transform, false);
                D3[] Sample()
                {
                    var instance = OmniReferenceScene.Capture(camera, root.transform, 1).Instances.Single();
                    Assert.That(instance.ProbeIrradiance, Is.Not.Null, "Legacy Light Probes を使う");
                    return instance.ProbeIrradiance;
                }
                static double Difference(D3[] a, D3[] b) => a.Zip(b, (x, y) => (x - y).Length).Max();

                D3[] physical = Sample();
                renderer.bounds = new Bounds(positions[other], Vector3.one);
                D3[] afterCamera = Sample();
                renderer.probeAnchor = anchor;
                anchor.position = positions[other];
                D3[] atOther = Sample();
                anchor.position = positions[0];
                D3[] atPhysical = Sample();
                TestContext.WriteLine($"positions={positions[0]:R} / {positions[other]:R}, probeContrast={Difference(physical, atOther):R}, " +
                    $"explicitAnchorError={Difference(physical, atPhysical):R}, cullingBoundsError={Difference(physical, afterCamera):R}");
                Assert.That(Difference(physical, atOther), Is.GreaterThan(.001), "比較点の間でベイク光が変わる");
                Assert.That(Difference(physical, atPhysical), Is.LessThan(1e-5));
                Assert.That(Difference(physical, afterCamera), Is.LessThan(1e-5));
            }
            finally
            {
                if (opened && room.isLoaded) EditorSceneManager.CloseScene(room, true);
                if (previous.isLoaded) SceneManager.SetActiveScene(previous);
                QualitySettings.renderPipeline = previousPipeline;
            }
        }

        [Test]
        public void VertexColorOptInInterpolatesTriangleRgb()
        {
            LogicalTransform root = Logical("Reference Test Root", null);
            Camera camera = Logical("Camera", root.transform).gameObject.AddComponent<Camera>();
            camera.enabled = false;
            Shader shader = Shader.Find("Universal Render Pipeline/Unlit");
            Assert.That(shader, Is.Not.Null);
            var material = new Material(shader);
            var mesh = new Mesh();
            try
            {
                mesh.vertices = new[] { new Vector3(-1, -1, 3), new Vector3(0, 2, 3), new Vector3(1, -1, 3) };
                mesh.colors = new[] { Color.red, Color.green, Color.blue };
                mesh.triangles = new[] { 0, 1, 2 };
                GameObject owner = Logical("Tinted Triangle", root.transform).gameObject;
                owner.AddComponent<MeshFilter>().sharedMesh = mesh;
                owner.AddComponent<MeshRenderer>().sharedMaterial = material;
                material.SetColor("_BaseColor", Color.white);
                material.SetFloat("_Cull", 0f);

                OmniReferenceTracer.Image Render() => OmniReferenceTracer.Render(
                    OmniReferenceScene.Capture(camera, root.transform, 1), 1, 1, parallel: false);

                var withoutTag = Render();
                Assert.That(withoutTag.HitPixels, Is.EqualTo(1));
                Assert.That(withoutTag.Pixels, Is.EqualTo(new byte[] { 255, 255, 255, 255 }));

                material.SetOverrideTag(OmniReferenceScene.VertexColorTag, "true");
                var withTag = Render();
                Assert.That(withTag.HitPixels, Is.EqualTo(1));
                float component = QualitySettings.activeColorSpace == ColorSpace.Linear
                    ? Mathf.LinearToGammaSpace(1f / 3f) : 1f / 3f;
                for (int channel = 0; channel < 3; channel++)
                    Assert.That(withTag.Pixels[channel], Is.EqualTo(Mathf.RoundToInt(255 * component)).Within(1));
            }
            finally
            {
                Object.DestroyImmediate(mesh);
                Object.DestroyImmediate(material);
            }
        }

        [Test]
        public void FixedReflectionUsesBoxExitAndFadesAtTheInfluenceBoundary()
        {
            var owner = new GameObject("Fixed Reflection");
            m_Objects.Add(owner);
            owner.transform.position = new Vector3(100, 12, 25);
            ReflectionProbe source = owner.AddComponent<ReflectionProbe>();
            source.mode = UnityEngine.Rendering.ReflectionProbeMode.Custom;
            source.boxProjection = true;
            source.blendDistance = 1;
            source.size = Vector3.one * 8;
            var cubemap = new Cubemap(4, TextureFormat.RGBAHalf, false);
            try
            {
                var red = new Color[16];
                var blue = new Color[16];
                System.Array.Fill(red, Color.red);
                System.Array.Fill(blue, Color.blue);
                System.Array.Fill(blue, Color.green, 0, 4);
                System.Array.Fill(blue, Color.red, 12, 4);
                cubemap.SetPixels(red, CubemapFace.PositiveX);
                cubemap.SetPixels(blue, CubemapFace.PositiveZ);
                cubemap.Apply();
                source.customBakedTexture = cubemap;

                var probe = OmniReferenceReflectionProbe.Capture(source, new D3(100, 12, 25));
                var direction = new D3(0.4, 0, 1);
                D3 centered = probe.Sample(D3.Zero, direction, 0);
                D3 nearSide = probe.Sample(new D3(3.9, 0, 0), direction, 0);
                Assert.That(centered.Z, Is.GreaterThan(centered.X));
                Assert.That(nearSide.X, Is.GreaterThan(nearSide.Z));
                D3 up = probe.Sample(D3.Zero, new D3(0, 0.75, 1), 0);
                D3 down = probe.Sample(D3.Zero, new D3(0, -0.75, 1), 0);
                Assert.That(up.Y, Is.GreaterThan(up.X));
                Assert.That(down.X, Is.GreaterThan(down.Y));
                Assert.That(probe.Weight(D3.Zero), Is.EqualTo(1));
                Assert.That(probe.Weight(new D3(3.5, 0, 0)), Is.EqualTo(0.5));
                Assert.That(probe.Weight(new D3(4.01, 0, 0)), Is.Zero);
            }
            finally
            {
                Object.DestroyImmediate(cubemap);
            }
        }

        [Test]
        public void ShadowsOnlyGeometryDoesNotBlockTheCamera()
        {
            (Camera camera, Transform frame) = TiltedPillar(0, 10, 26);
            OmniReferenceTracer.Image visible = Draw(camera, frame);
            Assert.That(visible.HitPixels, Is.GreaterThan(0));

            frame.GetComponentInChildren<MeshRenderer>().shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.ShadowsOnly;
            OmniReferenceScene scene = OmniReferenceScene.Capture(camera, frame, 16f / 9f);

            Assert.That(scene.Instances, Has.Count.EqualTo(1));
            Assert.That(scene.Instances[0].CastShadows, Is.True);
            Assert.That(OmniReferenceTracer.Render(scene, 96, 54, parallel: false).HitPixels, Is.Zero);
        }

        [Test]
        public void AlphaCutoutRevealsGeometryBehindTheTransparentTexels()
        {
            var root = new GameObject("Alpha Clip Fixture");
            m_Objects.Add(root);
            var eye = new GameObject("Eye");
            eye.transform.SetParent(root.transform, false);
            Camera camera = eye.AddComponent<Camera>();
            camera.enabled = false;
            camera.nearClipPlane = 0.03f;

            void MakeQuad(string name, float depth)
            {
                var quad = new GameObject(name);
                quad.transform.SetParent(root.transform, false);
                quad.transform.localPosition = new Vector3(0, 0, depth);
                quad.transform.localScale = Vector3.one * 2;
                quad.AddComponent<MeshFilter>().sharedMesh = Resources.GetBuiltinResource<Mesh>("Quad.fbx");
                quad.AddComponent<MeshRenderer>();
            }

            MakeQuad("Cutout", 2);
            MakeQuad("Behind", 3);
            OmniReferenceScene scene = OmniReferenceScene.Capture(camera, root.transform, 1);
            OmniReferenceScene.Instance front = scene.Instances.Find(instance => instance.Name == "Cutout");
            front.Materials[0].Cull = 0;
            front.Materials[0].AlphaCutoff = 0.5;
            front.Materials[0].BaseMap = new OmniReferenceScene.TextureData
            {
                Width = 2,
                Height = 1,
                Levels = new[] { new float[] { 1, 1, 1, 0, 1, 1, 1, 1 } },
                LevelWidth = new[] { 2 },
                LevelHeight = new[] { 1 },
            };
            scene.Instances.Find(instance => instance.Name == "Behind").Materials[0].Cull = 0;
            Assert.That(OmniReferenceTracer.TryTrace(scene, D3.Zero, new D3(-0.25, 0, 1), out double cutoutDepth, out _), Is.True);
            Assert.That(OmniReferenceTracer.TryTrace(scene, D3.Zero, new D3(0.25, 0, 1), out double solidDepth, out _), Is.True);
            Assert.That(cutoutDepth, Is.EqualTo(3).Within(1e-6));
            Assert.That(solidDepth, Is.EqualTo(2).Within(1e-6));
        }

        [Test]
        public void SixWaySmokeUsesTextureOpacityAndRetainsForegroundOcclusion()
        {
            var root = new GameObject("Six-Way opacity test");
            m_Objects.Add(root);
            var eye = new GameObject("Eye");
            eye.transform.SetParent(root.transform, false);
            var camera = eye.AddComponent<Camera>();
            camera.enabled = false;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = Color.black;
            camera.fieldOfView = 60f;

            var smoke = GameObject.CreatePrimitive(PrimitiveType.Quad);
            smoke.name = "Smoke";
            smoke.transform.SetParent(root.transform, false);
            smoke.transform.localPosition = new Vector3(0, 0, 3);
            smoke.transform.localScale = Vector3.one * 3;
            var blocker = GameObject.CreatePrimitive(PrimitiveType.Quad);
            blocker.name = "Blocker";
            blocker.transform.SetParent(root.transform, false);
            blocker.transform.localPosition = new Vector3(0.57f, 0, 2);
            blocker.transform.localScale = Vector3.one * 0.4f;
            blocker.SetActive(false);

            var light = new GameObject("Front light");
            light.transform.SetParent(root.transform, false);
            light.AddComponent<Light>().type = LightType.Directional;
            var lobes = new OmniReferenceScene.TextureData
            {
                Width = 2,
                Height = 1,
                Levels = new[] { new float[] { 0.8f, 0.8f, 0.8f, 0, 0.8f, 0.8f, 0.8f, 1 } },
                LevelWidth = new[] { 2 },
                LevelHeight = new[] { 1 },
            };

            OmniReferenceTracer.Image Render()
            {
                var scene = OmniReferenceScene.Capture(camera, root.transform, 1);
                var material = scene.Instances.Find(instance => instance.Name == "Smoke").Materials[0];
                material.Cull = 0;
                material.CastsShadow = false;
                material.SixWay = (lobes, lobes);
                var foreground = scene.Instances.Find(instance => instance.Name == "Blocker");
                if (foreground != null)
                {
                    var solid = foreground.Materials[0];
                    solid.Cull = 0;
                    solid.BaseColor = new D3(0, 1, 0);
                    solid.Unlit = true;
                }
                return OmniReferenceTracer.Render(scene, 96, 96, parallel: false);
            }

            int clear = (48 * 96 + 23) * 4;
            int visible = (48 * 96 + 71) * 4;
            var image = Render();
            Assert.That(image.Pixels[clear], Is.Zero);
            Assert.That(image.Pixels[visible], Is.GreaterThan(128));
            blocker.SetActive(true);
            var withBlocker = Render();
            Assert.That(withBlocker.Pixels[visible], Is.Zero);
            Assert.That(withBlocker.Pixels[visible + 1], Is.EqualTo(255));
        }

        [Test]
        public void DistanceToAFacingPlaneIsExact()
        {
            (Camera camera, Transform frame) = TiltedPillar(0, 10, 26);
            var scene = OmniReferenceScene.Capture(camera, frame, 16f / 9f);
            // Camera(z = 26)から +Z へ。柱の手前の面は、柱の中心(z = 30)から太さの半分(0.4 m)だけ手前で、30° 傾いている。
            // 目の高さ(1.7 m)は柱の軸の点そのものなので、面までの水平の距離は 4 − 0.4 / cos30°。
            Assert.That(OmniReferenceTracer.TryTrace(scene, scene.Camera.Position, new D3(0, 0, 1), out double t, out _), Is.True);
            // 傾きは、柱に設定した四元数(float から作った値)そのものの角度で測る。
            Quaternion tilt = Quaternion.Euler(30f, 0f, 0f);
            double angle = 2.0 * System.Math.Atan2(tilt.x, tilt.w);
            Assert.That(t, Is.EqualTo(4.0 - 0.4 / System.Math.Cos(angle)).Within(1e-12));
        }

        [Test]
        public void VeryLongTiltedPillarNearTheCameraLooksLikeAShortOne()
        {
            // 4 m の近さでは、長さ 10¹⁸ m の柱も 10⁴ m の柱も、見えている部分は同じ形(端は画面の外)。
            (Camera longCamera, Transform longFrame) = TiltedPillar(3.2e8, 1e18, 26);
            (Camera shortCamera, Transform shortFrame) = TiltedPillar(3.2e8, 1e4, 26);
            OmniReferenceTracer.Image longImage = Draw(longCamera, longFrame);
            OmniReferenceTracer.Image shortImage = Draw(shortCamera, shortFrame);
            Assert.That(shortImage.HitPixels, Is.GreaterThan(96 * 54 / 10), "the pillar must actually be drawn");
            Assert.That(longImage.HitPixels, Is.EqualTo(shortImage.HitPixels));
            Assert.That(Differing(longImage, shortImage), Is.LessThanOrEqualTo(2));
        }

        [Test]
        public void FarFrameGivesTheSameImageAsTheOrigin()
        {
            (Camera nearCamera, Transform nearFrame) = TiltedPillar(0, 1e9, 14);
            (Camera farCamera, Transform farFrame) = TiltedPillar(3.2e8, 1e9, 14);
            OmniReferenceTracer.Image nearImage = Draw(nearCamera, nearFrame);
            OmniReferenceTracer.Image farImage = Draw(farCamera, farFrame);
            Assert.That(nearImage.HitPixels, Is.GreaterThan(0));
            Assert.That(Differing(nearImage, farImage), Is.EqualTo(0));
        }

        [Test]
        public void LogicalRotationConvertsToDoubleExactly()
        {
            Quaternion source = Quaternion.Euler(30f, 0f, 0f);
            L.Quaternion logical = Q(source);
            Assert.That(logical.X.TryToDouble(out double x), Is.True);
            Assert.That(logical.W.TryToDouble(out double w), Is.True);
            Assert.That(x, Is.EqualTo((double)source.x));
            Assert.That(w, Is.EqualTo((double)source.w));
        }
    }
}
