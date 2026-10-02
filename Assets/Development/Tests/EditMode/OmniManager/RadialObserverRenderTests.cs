using System.Collections.Generic;
using NUnit.Framework;
using Omni.Observer;
using UnityEngine;
using UnityEngine.Rendering;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// Radial観察カメラの実描画（GPU画像）を検証します。対象を出したときと消したときの画像を比べ、
    /// 「何かが描かれたか」と「描かれた位置が比較表示の契約どおりか」だけを見ます。
    /// 対象が1画素も写らない画像（背景だけの一致）は合格にしません。
    /// </summary>
    [TestFixture]
    public sealed class RadialObserverRenderTests
    {
        private const int RenderWidth = 320;
        private const int RenderHeight = 180;

        private readonly List<GameObject> m_Objects = new();
        private readonly List<Object> m_Assets = new();
        private Light m_Light;
        private bool m_StaticsSaved;
        private bool m_WarpEnabledSaved;
        private bool m_DisableCullingSaved;

        [SetUp]
        public void SetUp()
        {
            // 静的フラグの退避は SetUp の最初の文に置く（NUnit は SetUp が途中で抜けても TearDown を呼ぶ）。
            m_WarpEnabledSaved = RadialGlobalRenderSystem.WarpEnabled;
            m_DisableCullingSaved = Omni.Logical.OmniCullingDebug.DisableCulling;
            m_StaticsSaved = true;
            RadialGlobalRenderSystem.WarpEnabled = true;
        }

        [TearDown]
        public void TearDown()
        {
            RadialGlobalWarpSourceRegistry.Clear();
            RadialGlobalRenderSystem.RestoreAllCameraOverrides();
            for (int i = m_Objects.Count - 1; i >= 0; i--)
            {
                if (m_Objects[i] != null)
                {
                    Object.DestroyImmediate(m_Objects[i]);
                }
            }

            m_Objects.Clear();
            for (int i = m_Assets.Count - 1; i >= 0; i--)
            {
                if (m_Assets[i] != null)
                {
                    Object.DestroyImmediate(m_Assets[i]);
                }
            }

            m_Assets.Clear();
            if (m_StaticsSaved)
            {
                RadialGlobalRenderSystem.WarpEnabled = m_WarpEnabledSaved;
                Omni.Logical.OmniCullingDebug.DisableCulling = m_DisableCullingSaved;
            }
        }

        /// <summary>
        /// 対照: 設定元のRadialCamera自身（Owner）が、対象を描くこと。ここが0画素なら、以降の観察側の失敗は
        /// 観察カメラの問題ではなく、検証の用意（対象・材質・Radial対応）の問題です。
        /// </summary>
        [Test]
        public void Control_TheSourceCameraItselfSeesTheTarget([Values(true, false)] bool disableCulling)
        {
            RequireGraphicsDevice();
            Omni.Logical.OmniCullingDebug.DisableCulling = disableCulling;
            (Camera source, _) = CreateSource();
            GameObject target = CreateTarget(new Vector3(4f, 0f, 10f), 0.8f);

            DiffResult result = Measure(source, target);

            Assert.That(result.DifferentPixels, Is.GreaterThan(20), "the Owner camera drew nothing; the setup is invalid");
        }

        /// <summary>
        /// 観察カメラが、対象をC+F(P-C)の位置へ描くこと（視点Eは物理位置のまま）。
        /// 期待位置は、観察カメラが <c>C+F(P-C)</c> を投影した画面位置です。
        /// </summary>
        [Test]
        public void Observer_DrawsTheWarpedTargetAtThePositionOfTheComparisonContract(
            [Values(true, false)] bool disableCulling,
            [Values(true, false)] bool includeUnwarpedCullingVolume)
        {
            RequireGraphicsDevice();
            Omni.Logical.OmniCullingDebug.DisableCulling = disableCulling;
            (Camera source, RadialCamera driver) = CreateSource();
            var targetPosition = new Vector3(4f, 0f, 10f);
            GameObject target = CreateTarget(targetPosition, 0.8f);

            Camera observer = CreateObserver();
            RadialWarpSource warpSource = RadialWarpSource.Observer(
                driver, includeUnwarpedCullingVolume: includeUnwarpedCullingVolume);
            RadialGlobalWarpSourceRegistry.Register(observer, in warpSource, _ =>
                new Omni.Logical.SceneViewRenderContext(
                    Omni.Logical.Position3.Zero, source.transform.position, isComparisonMode: true));

            RadialSettings settings = RadialSettings.FromDriver(driver);
            Assert.That(Omni.Logical.Position3.TryFromFloat3(
                new Unity.Mathematics.float3(targetPosition.x, targetPosition.y, targetPosition.z),
                out Omni.Logical.Position3 logicalTarget), Is.True);
            Assert.That(Omni.Logical.Position3.TryDifference(
                logicalTarget, Omni.Logical.Position3.Zero, out Omni.Logical.Vector3 relative), Is.True);
            Assert.That(settings.TryMap(relative, out Unity.Mathematics.float3 mapped), Is.True);
            Vector3 expectedWorld = source.transform.position + new Vector3(mapped.x, mapped.y, mapped.z);
            observer.transform.LookAt(source.transform.position + new Vector3(mapped.x, mapped.y, mapped.z) * 0.5f);
            Vector3 expectedViewport = observer.WorldToViewportPoint(expectedWorld);

            // 参考: 通常Observer（視点も圧縮する F(P-C)-F(E-C)）なら、視点は C+F(E-C) にあるものとして投影される。
            Vector3 observerPosition = observer.transform.position;
            Assert.That(Omni.Logical.Position3.TryFromFloat3(
                new Unity.Mathematics.float3(observerPosition.x, observerPosition.y, observerPosition.z),
                out Omni.Logical.Position3 logicalEye), Is.True);
            Assert.That(Omni.Logical.Position3.TryDifference(
                logicalEye, Omni.Logical.Position3.Zero, out Omni.Logical.Vector3 eyeRelative), Is.True);
            Assert.That(settings.TryMap(eyeRelative, out Unity.Mathematics.float3 mappedEye), Is.True);
            observer.transform.position = source.transform.position + new Vector3(mappedEye.x, mappedEye.y, mappedEye.z);
            Vector3 warpedEyeViewport = observer.WorldToViewportPoint(expectedWorld);
            observer.transform.position = observerPosition;
            Assert.That(expectedViewport.z, Is.GreaterThan(0f));
            Assert.That(expectedViewport.x, Is.InRange(0.05f, 0.95f), "the test geometry must keep the target in view");
            Assert.That(expectedViewport.y, Is.InRange(0.05f, 0.95f));

            DiffResult result = Measure(observer, target);

            // 描画の前提を、画像より先に観測する: Camera別のRadial packetが発行され、比較セマンティクス
            // （視点は物理位置のまま）の印（State.z=-1）が立っていること。
            Assert.That(RadialGlobalRenderSystem.TryGetSharedCameraPacket(
                observer.GetEntityId(), out RadialGlobalRenderSystem.SharedCameraPacket packet), Is.True,
                "no Radial camera packet was published for the observer camera");
            TestContext.WriteLine($"packet: enabled={packet.Enabled} state={packet.State} " +
                $"eye={packet.EyeRelative} curve={packet.Curve}");
            Assert.That(packet.State.z, Is.EqualTo(-1f),
                $"comparison-eye marker missing (state={packet.State}, eye={packet.EyeRelative})");

            var block = new MaterialPropertyBlock();
            target.GetComponent<MeshRenderer>().GetPropertyBlock(block);
            TestContext.WriteLine(
                $"mpb: mode={block.GetFloat("_RadialGlobal_Mode")} scale={block.GetFloat("_RadialGlobal_RadialScale")} " +
                $"eye={block.GetVector("_RadialGlobal_EyeRelative")} eyeExp={block.GetFloat("_RadialGlobal_EyeRelativeExponent")} " +
                $"useTransform={block.GetFloat("_RadialGlobal_UseRadialTransform")} " +
                $"rel={block.GetVector("_RadialGlobal_RadialTransformRelative")} " +
                $"exps={block.GetVector("_RadialGlobal_RadialTransformExponents")} " +
                $"pixels={result.DifferentPixels} centroid={result.Centroid}");

            Assert.That(result.DifferentPixels, Is.GreaterThan(5),
                "the observer drew nothing (background-only images are not evidence)");
            Assert.That(Vector2.Distance(result.Centroid, new Vector2(expectedViewport.x, expectedViewport.y)),
                Is.LessThan(0.06f),
                $"centroid={result.Centroid}, expected(eye physical)={expectedViewport}, " +
                $"if the eye were also warped={warpedEyeViewport}, pixels={result.DifferentPixels}");
        }

        private readonly struct DiffResult
        {
            public readonly int DifferentPixels;
            public readonly Vector2 Centroid;

            public DiffResult(int differentPixels, Vector2 centroid)
            {
                DifferentPixels = differentPixels;
                Centroid = centroid;
            }
        }

        private DiffResult Measure(Camera camera, GameObject target)
        {
            RenderTexture renderTexture = RenderTexture.GetTemporary(
                RenderWidth, RenderHeight, 24, RenderTextureFormat.ARGB32);
            var withTarget = new Texture2D(RenderWidth, RenderHeight, TextureFormat.RGBA32, false);
            var withoutTarget = new Texture2D(RenderWidth, RenderHeight, TextureFormat.RGBA32, false);
            RenderTexture previousTarget = camera.targetTexture;
            RenderTexture previousActive = RenderTexture.active;
            try
            {
                camera.targetTexture = renderTexture;
                target.SetActive(true);
                RadialGlobalRenderSystem.MarkDirty();
                Capture(camera, renderTexture, withTarget);
                target.SetActive(false);
                RadialGlobalRenderSystem.MarkDirty();
                Capture(camera, renderTexture, withoutTarget);

                Color32[] a = withTarget.GetPixels32();
                Color32[] b = withoutTarget.GetPixels32();
                int different = 0;
                double sumX = 0;
                double sumY = 0;
                for (int i = 0; i < a.Length; i++)
                {
                    if (a[i].r != b[i].r || a[i].g != b[i].g || a[i].b != b[i].b)
                    {
                        different++;
                        sumX += (i % RenderWidth + 0.5) / RenderWidth;
                        sumY += (i / RenderWidth + 0.5) / RenderHeight;
                    }
                }

                Vector2 centroid = different > 0
                    ? new Vector2((float)(sumX / different), (float)(sumY / different))
                    : new Vector2(-1f, -1f);
                return new DiffResult(different, centroid);
            }
            finally
            {
                camera.targetTexture = previousTarget;
                RenderTexture.active = previousActive;
                Object.DestroyImmediate(withTarget);
                Object.DestroyImmediate(withoutTarget);
                RenderTexture.ReleaseTemporary(renderTexture);
            }
        }

        private static void Capture(Camera camera, RenderTexture renderTexture, Texture2D destination)
        {
            camera.Render();
            RenderTexture.active = renderTexture;
            destination.ReadPixels(new Rect(0f, 0f, RenderWidth, RenderHeight), 0, 0);
            destination.Apply();
        }

        private (Camera, RadialCamera) CreateSource()
        {
            var go = new GameObject("RadialObserverRenderTests Source");
            m_Objects.Add(go);
            Camera camera = ConfigureCamera(go.AddComponent<Camera>());
            RadialCamera driver = go.AddComponent<RadialCamera>();
            driver.mode = RadialMode.SmoothLinearLog;
            driver.autoRadialScale = false;
            driver.octaveStep = 1f;
            driver.linearRadius = 2f;
            driver.farClip = RadialCamera.DefaultFarClip;
            driver.SetIdentityViewScale();
            return (camera, driver);
        }

        private Camera CreateObserver()
        {
            var go = new GameObject("RadialObserverRenderTests Observer");
            m_Objects.Add(go);
            Camera camera = ConfigureCamera(go.AddComponent<Camera>());
            camera.fieldOfView = 60f;
            go.transform.position = new Vector3(-4f, 4f, -6f);
            return camera;
        }

        private static Camera ConfigureCamera(Camera camera)
        {
            camera.enabled = false;
            camera.fieldOfView = 60f;
            camera.aspect = (float)RenderWidth / RenderHeight;
            camera.nearClipPlane = 0.3f;
            camera.farClipPlane = 1000f;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = Color.black;
            camera.allowHDR = false;
            camera.allowMSAA = false;
            camera.cullingMask = ~0;
            return camera;
        }

        /// <summary>
        /// Radial対応Material（<c>Omni/RadialGlobalLit</c>）の球を置きます。通常のURP材質のままでは
        /// Radialの対象にならず、ワープされずに描かれるため、観察カメラの検証になりません。
        /// 見かけ上の位置を点として測れるよう、小さな球にします。
        /// </summary>
        private GameObject CreateTarget(Vector3 position, float size)
        {
            if (m_Light == null)
            {
                var lightObject = new GameObject("RadialObserverRenderTests Light");
                m_Objects.Add(lightObject);
                lightObject.transform.rotation = Quaternion.Euler(35f, -25f, 0f);
                m_Light = lightObject.AddComponent<Light>();
                m_Light.type = LightType.Directional;
                m_Light.intensity = 2f;
            }

            GameObject go = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            go.name = "RadialObserverRenderTests Target";
            m_Objects.Add(go);
            go.transform.position = position;
            go.transform.localScale = Vector3.one * size;
            Object.DestroyImmediate(go.GetComponent<Collider>());

            MeshRenderer renderer = go.GetComponent<MeshRenderer>();
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;

            Shader shader = Shader.Find("Omni/RadialGlobalLit");
            Assert.That(shader, Is.Not.Null, "Omni/RadialGlobalLit was not found");
            var material = new Material(shader);
            m_Assets.Add(material);
            Assert.That(material.HasProperty("_RadialGlobal_UseRadialTransform"), Is.True,
                "the target material must be Radial aware");
            if (material.HasProperty("_BaseColor"))
            {
                material.SetColor("_BaseColor", Color.white);
            }

            renderer.sharedMaterial = material;
            return go;
        }

        private static void RequireGraphicsDevice()
        {
            if (SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null)
            {
                Assert.Ignore("GPU is required (do not run with -nographics).");
            }
        }
    }
}
