using System.Collections.Generic;
using NUnit.Framework;
using Omni.Bake;
using Omni.Core;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// 古いベイクや、並びのずれたベイクで、見えるはずのRendererを隠さないことを確かめます。
    /// ベイクは再実行するまで更新されないので、Sceneの編集だけで現在の位置とずれます。
    /// </summary>
    [TestFixture]
    public sealed class RadialShellCullingStaleBakeTests
    {
        private const float FarPosition = 1000000f;
        private const float NearPosition = 2f;

        private const string RadialShaderSource =
            "Shader \"Hidden/Omni/Tests/ShellCullingStaleBake\"{SubShader{" +
            "Tags{\"OmniRadial\"=\"True\"}Pass{}}}";

        private readonly List<Object> m_CreatedObjects = new();
        private Camera m_Camera;
        private RadialCamera m_Driver;
        private Material m_Material;
        private bool m_DisableCullingSaved;

        [SetUp]
        public void SetUp()
        {
            this.m_DisableCullingSaved = Omni.Logical.OmniCullingDebug.DisableCulling;
            Omni.Logical.OmniCullingDebug.DisableCulling = false;
            RadialCullingSystem.ClearAll();

            GameObject cameraObject = this.Track(new GameObject("Shell Culling Camera"));
            this.m_Camera = cameraObject.AddComponent<Camera>();
            this.m_Camera.enabled = false;
            this.m_Camera.orthographic = false;
            this.m_Camera.nearClipPlane = 0.1f;
            this.m_Camera.farClipPlane = 5f;
            this.m_Driver = cameraObject.AddComponent<RadialCamera>();

            Shader shader = this.Track(ShaderUtil.CreateShaderAsset(RadialShaderSource));
            this.m_Material = this.Track(new Material(shader));
        }

        [TearDown]
        public void TearDown()
        {
            RadialCullingSystem.ClearAll();
            Omni.Logical.OmniCullingDebug.DisableCulling = this.m_DisableCullingSaved;
            for (int i = this.m_CreatedObjects.Count - 1; i >= 0; i--)
            {
                if (this.m_CreatedObjects[i] != null)
                {
                    Object.DestroyImmediate(this.m_CreatedObjects[i]);
                }
            }

            this.m_CreatedObjects.Clear();
            RadialGlobalRenderSystem.MarkDirty();
        }

        [Test]
        public void CurrentBake_HidesFarRendererAndKeepsNearRenderer()
        {
            Renderer far = this.CreateCube("Far", FarPosition);
            Renderer near = this.CreateCube("Near", NearPosition);
            this.Bind(new[] { Bake(far), Bake(near) }, far, near);

            this.Apply();

            Assert.That(far.forceRenderingOff, Is.True, "現在の位置と合うベイクでは、範囲外の物を隠します。");
            Assert.That(near.forceRenderingOff, Is.False);
        }

        [Test]
        public void RendererMovedNearAfterBake_IsNotHidden()
        {
            Renderer moved = this.CreateCube("Moved", FarPosition);
            this.Bind(new[] { Bake(moved) }, moved);
            this.Apply();
            Assert.That(moved.forceRenderingOff, Is.True, "前提: 動かす前は隠れています。");

            moved.transform.position = new Vector3(0f, 0f, NearPosition);
            this.Apply();

            Assert.That(moved.forceRenderingOff, Is.False, "ベイク後に手前へ動かした物を隠してはいけません。");
        }

        [Test]
        public void LogicalRendererMovedNearAfterBake_IsNotHidden()
        {
            Renderer moved = this.CreateCube("Logical Moved", 0f);
            Omni.Logical.Transform pose = Omni.Logical.Transform.AddTo(moved.gameObject);
            pose.LocalPosition = LogicalTestValues.Vector("0", "0", "100000000000000000000");
            this.Bind(new[] { Bake(moved) }, moved);
            this.Apply();
            Assert.That(moved.forceRenderingOff, Is.True, "前提: 動かす前は隠れています。");

            pose.LocalPosition = LogicalTestValues.Vector("0", "0", "2");
            this.Apply();

            Assert.That(moved.forceRenderingOff, Is.False);
        }

        [Test]
        public void MeshGrownAfterBake_IsNotHidden()
        {
            Renderer grown = this.CreateCube("Grown", FarPosition);
            this.Bind(new[] { Bake(grown) }, grown);
            this.Apply();
            Assert.That(grown.forceRenderingOff, Is.True, "前提: Meshを替える前は隠れています。");

            Mesh mesh = this.Track(new Mesh());
            mesh.bounds = new Bounds(Vector3.zero, Vector3.one * (FarPosition * 4f));
            grown.GetComponent<MeshFilter>().sharedMesh = mesh;
            this.Apply();

            Assert.That(grown.forceRenderingOff, Is.False, "カメラまで届く大きさに変わった物を隠してはいけません。");
        }

        [Test]
        public void ShiftedEntryOrder_DoesNotHideNearRenderer()
        {
            Renderer far = this.CreateCube("Far", FarPosition);
            Renderer near = this.CreateCube("Near", NearPosition);
            this.Bind(new[] { Bake(far), Bake(near) }, near, far);

            this.Apply();

            Assert.That(near.forceRenderingOff, Is.False, "別の物の位置で、手前の物を隠してはいけません。");
        }

        [TestCase(1)]
        [TestCase(3)]
        public void CountMismatch_HidesNothing(int entryCount)
        {
            Renderer first = this.CreateCube("First", FarPosition);
            Renderer second = this.CreateCube("Second", FarPosition);
            var entries = new Omni.Rendering.Radial.BakeEntry[entryCount];
            for (int i = 0; i < entries.Length; i++)
            {
                entries[i] = Bake(first);
            }

            this.Bind(entries, first, second);

            this.Apply();

            Assert.That(first.forceRenderingOff, Is.False, "件数の合わないベイクは、対応を信頼できません。");
            Assert.That(second.forceRenderingOff, Is.False);
        }

        private void Apply() => RadialCullingSystem.ApplyShellCulling(this.m_Camera, this.m_Driver);

        private T Track<T>(T created) where T : Object
        {
            this.m_CreatedObjects.Add(created);
            return created;
        }

        private Renderer CreateCube(string name, float z)
        {
            GameObject cube = this.Track(GameObject.CreatePrimitive(PrimitiveType.Cube));
            cube.name = name;
            cube.transform.position = new Vector3(0f, 0f, z);
            Renderer renderer = cube.GetComponent<MeshRenderer>();
            renderer.sharedMaterial = this.m_Material;
            return renderer;
        }

        private static Omni.Rendering.Radial.BakeEntry Bake(Renderer renderer)
        {
            Assert.That(
                Omni.Logical.RenderPose.TryResolve(renderer.transform, out Omni.Logical.RenderPose pose) &
                pose.TryGetWorldAabb(
                    renderer.GetComponent<MeshFilter>().sharedMesh.bounds, out Omni.Logical.Aabb bounds),
                Is.True);
            return new Omni.Rendering.Radial.BakeEntry
            {
                Bounds = Omni.Rendering.Radial.Aabb.From(bounds),
                IsStatic = true,
                FarFieldGroup = -1,
            };
        }

        private void Bind(Omni.Rendering.Radial.BakeEntry[] entries, params Renderer[] renderers)
        {
            GameObject host = this.Track(new GameObject("Shell Culling Binding"));
            Assert.That(host.scene, Is.EqualTo(SceneManager.GetActiveScene()));
            RadialBakeBinding binding = host.AddComponent<RadialBakeBinding>();
            Omni.Rendering.Radial.BakeData data =
                this.Track(ScriptableObject.CreateInstance<Omni.Rendering.Radial.BakeData>());
            Assert.That(
                Omni.Logical.Aabb.TryCreate(
                    Omni.Logical.Position3.Zero, Omni.Logical.Vector3.Zero, out Omni.Logical.Aabb region),
                Is.True);
            data.SetData(
                string.Empty,
                RadialSettings.Default,
                region,
                hasCameraRegion: false,
                string.Empty,
                entries,
                System.Array.Empty<Omni.Rendering.Radial.FarFieldGroup>());
            binding.SetData(data, renderers);
        }
    }
}
