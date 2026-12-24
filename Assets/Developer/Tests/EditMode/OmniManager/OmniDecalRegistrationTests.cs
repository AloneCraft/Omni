using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// 描画器を作り直しても、有効なデカールが全部 URP に登録されることを、実際のカメラの描画で確かめます。
    /// 登録の中身は公開されていないので、試験だけが非公開の項目を読みます。
    /// </summary>
    public sealed class OmniDecalRegistrationTests
    {
        private const BindingFlags Flags =
            BindingFlags.Static | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

        private Camera m_Camera;
        private RenderTexture m_Target;
        private readonly List<Material> m_Materials = new();
        private int m_RegisteredBeforeRepair;

        [SetUp]
        public void SetUp()
        {
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            m_Target = new RenderTexture(64, 64, 24);
            m_Camera = new GameObject("Camera", typeof(Camera)).GetComponent<Camera>();
            m_Camera.targetTexture = m_Target;
            Material decal = UnityEditor.AssetDatabase.LoadAssetAtPath<Material>(
                "Packages/com.unity.render-pipelines.universal/Runtime/Materials/Decal.mat");
            for (int i = 0; i < 3; i++) m_Materials.Add(new Material(decal));
            RenderPipelineManager.endCameraRendering += CountBeforeRepair;
            Recreate();
            Render();
            // 予約された修復をここで終える。残すと、試験で置いた投影体の世代が進み、登録漏れの条件が作れない。
            Render();
        }

        [TearDown]
        public void TearDown()
        {
            RenderPipelineManager.endCameraRendering -= CountBeforeRepair;
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            UnityEngine.Object.DestroyImmediate(m_Target);
            foreach (Material material in m_Materials) UnityEngine.Object.DestroyImmediate(material);
            m_Materials.Clear();
        }

        [Test]
        public void 描画器を作り直しても番号の重なったデカールが欠けない()
        {
            for (int i = 0; i < 6; i++) Create(0);
            // URP が作り直す時の順番（番号順）と逆に登録し、古い番号を必ず重ねる。番号は作った順とは限らない。
#pragma warning disable CS0618 // URP と同じ並べ方を使う。
            DecalProjector[] projectors = UnityEngine.Object.FindObjectsByType<DecalProjector>(
                FindObjectsInactive.Include, FindObjectsSortMode.InstanceID);
#pragma warning restore CS0618
            Assert.That(projectors.Length, Is.EqualTo(6));
            for (int i = projectors.Length - 1; i >= 0; i--) projectors[i].gameObject.SetActive(true);
            Render();
            AssertRegistered();

            Recreate();
            Render();
            Assert.That(m_RegisteredBeforeRepair, Is.LessThan(6), "URP の登録漏れを再現できていない");
            Render();
            AssertRegistered();

            // 直した後の番号は重ならないので、次の作り直しでは最初の描画から全部登録される。
            Recreate();
            Render();
            Assert.That(m_RegisteredBeforeRepair, Is.EqualTo(6));
            AssertRegistered();
        }

        [Test]
        public void 休止中に描画器が変わったデカールも有効にすれば欠けない()
        {
            var projectors = new List<DecalProjector>();
            for (int i = 0; i < 8; i++) projectors.Add(Create(0));
            for (int i = projectors.Count - 1; i >= 0; i--) projectors[i].gameObject.SetActive(true);
            Render();
            projectors[1].enabled = false;
            projectors[2].gameObject.SetActive(false);
            projectors[5].gameObject.SetActive(false);

            Recreate();
            Render();
            Render();
            AssertRegistered();
            Assert.That(projectors[1].enabled, Is.False);

            projectors[5].gameObject.SetActive(true);
            Render();
            AssertRegistered();
            projectors[1].enabled = true;
            projectors[2].gameObject.SetActive(true);
            Render();
            AssertRegistered();
        }

        [Test]
        public void 直した後の描く順番はURPと同じでSceneを変更済みにしない()
        {
            for (int i = 0; i < 12; i++) Create(0).gameObject.SetActive(true);
            Create(0).enabled = false;
            Scene scene = SceneManager.GetActiveScene();
            EditorSceneManager.SaveScene(scene, "Assets/OmniDecalRegistrationTests.unity");
            try
            {
                Assert.That(scene.isDirty, Is.False);
                Recreate();
                Render();
                Render();
                Assert.That(scene.isDirty, Is.False);
#pragma warning disable CS0618 // URP と同じ並べ方と比べる。
                DecalProjector[] expected = UnityEngine.Object.FindObjectsByType<DecalProjector>(FindObjectsSortMode.InstanceID)
                    .Where(p => p.isActiveAndEnabled).ToArray();
#pragma warning restore CS0618
                Assert.That(Registered(), Is.EqualTo(expected));
            }
            finally
            {
                EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
                UnityEditor.AssetDatabase.DeleteAsset("Assets/OmniDecalRegistrationTests.unity");
            }
        }

        /// <summary>
        /// URP は、デカール用でない材質の投影体を取り除いた後、初期化していない値を読んで描画を止めることがある。
        /// 登録を直す操作が、これを起こさないことを確かめる。
        /// </summary>
        [Test]
        public void デカール用でない材質が混ざっていても作り直しの後に描画が止まらない()
        {
            m_Materials.Add(new Material(Shader.Find("Universal Render Pipeline/Unlit")));
            var projectors = new List<DecalProjector>();
            for (int i = 0; i < 24; i++) projectors.Add(Create(i % 2 == 0 ? 0 : 3));
            for (int i = projectors.Count - 1; i >= 0; i--) projectors[i].gameObject.SetActive(true);
            for (int step = 0; step < 20; step++)
            {
                Recreate();
                for (int i = 0; i < 4; i++) Render();
                AssertRegistered();
                Assert.That(projectors.All(p => p.enabled), Is.True);
            }
        }

        [TestCase(1)]
        [TestCase(2)]
        [TestCase(3)]
        public void 追加と削除と休止と作り直しを混ぜても登録と有効なデカールが一致する(int seed)
        {
            var random = new System.Random(seed);
            var projectors = new List<DecalProjector>();
            int dropped = 0;
            for (int step = 0; step < 150; step++)
            {
                for (int change = random.Next(1, 6); change > 0; change--)
                {
                    int action = random.Next(6);
                    if (action <= 1 || projectors.Count == 0)
                    {
                        DecalProjector created = Create(random.Next(3));
                        created.gameObject.SetActive(random.Next(4) != 0);
                        projectors.Add(created);
                        continue;
                    }

                    int index = random.Next(projectors.Count);
                    DecalProjector target = projectors[index];
                    if (action == 2) target.enabled = !target.enabled;
                    else if (action == 3) target.gameObject.SetActive(!target.gameObject.activeSelf);
                    else if (action == 4) target.material = m_Materials[random.Next(3)];
                    else
                    {
                        UnityEngine.Object.DestroyImmediate(target.gameObject);
                        projectors.RemoveAt(index);
                    }
                }

                var states = projectors.Select(p => p.enabled).ToArray();
                if (random.Next(5) == 0) Recreate();
                Render();
                if (m_RegisteredBeforeRepair < projectors.Count(p => p.isActiveAndEnabled)) dropped++;
                Render();
                AssertRegistered();
                Assert.That(projectors.Select(p => p.enabled), Is.EqualTo(states));
            }

            TestContext.WriteLine($"seed={seed}: 直す前に欠けた描画 {dropped} 回");
        }

        private DecalProjector Create(int material)
        {
            var go = new GameObject("Decal");
            go.SetActive(false);
            var projector = go.AddComponent<DecalProjector>();
            projector.material = m_Materials[material];
            return projector;
        }

        private void Render() => m_Camera.Render();

        private static void Recreate()
        {
            foreach (ScriptableRendererData data in UniversalRenderPipeline.asset.rendererDataList)
                if (data != null) data.SetDirty();
        }

        private void CountBeforeRepair(ScriptableRenderContext context, Camera camera)
        {
            if (camera == m_Camera) m_RegisteredBeforeRepair = Registered().Count;
        }

        private static void AssertRegistered()
        {
            List<DecalProjector> registered = Registered();
            Assert.That(registered, Is.Unique);
            Assert.That(registered, Is.EquivalentTo(UnityEngine.Object.FindObjectsByType<DecalProjector>()
                .Where(p => p.isActiveAndEnabled)));
        }

        private static List<DecalProjector> Registered()
        {
            var result = new List<DecalProjector>();
            object shared = typeof(DecalRendererFeature).GetField("sharedDecalEntityManager", Flags).GetValue(null);
            object manager = shared.GetType().GetField("m_DecalEntityManager", Flags).GetValue(shared);
            Assert.That(manager, Is.Not.Null, "URP がデカールの登録先を作っていない");
            foreach (object chunk in (IEnumerable)manager.GetType().GetField("entityChunks", Flags).GetValue(manager))
            {
                int count = (int)chunk.GetType().GetProperty("count", Flags).GetValue(chunk);
                var projectors = (DecalProjector[])chunk.GetType().GetField("decalProjectors", Flags).GetValue(chunk);
                for (int i = 0; i < count; i++) result.Add(projectors[i]);
            }

            return result;
        }
    }
}
