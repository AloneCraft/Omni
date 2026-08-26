using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using Omni.Converter;
using Omni;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// 「適用 → 復元」が不動点であること（元と完全に同じ参照へ戻ること）を確認します。
    /// <para>
    /// 2026-08-01 に約 120 箇所のマテリアル参照がダングリングした事故があり、
    /// このプロジェクトで最も費用対効果の高いテストです。参照の同一性は
    /// <c>(guid, localId)</c> で見ます —— これは Unity 自身がシーン YAML に書く
    /// 参照の同一性そのものなので、「見た目が同じ別アセット」を取り違えません。
    /// </para>
    /// </summary>
    [TestFixture]
    public class RadialMaterialRoundTripTests
    {
        private readonly List<GameObject> m_Created = new List<GameObject>();
        private Scene m_Scene;
        private bool m_OwnsScene;
        private bool m_WarpEnabledBackup;
        private bool m_WarpEnabledCaptured;

        [SetUp]
        public void SetUp()
        {
            // 退避は必ず SetUp の最初に行うこと。NUnit は SetUp が例外や早期 return で
            // 抜けても TearDown を呼ぶため、退避より先に離脱すると m_WarpEnabledBackup が
            // bool の既定値 false のまま TearDown へ渡り、
            // RadialGlobalRenderSystem.WarpEnabled を false で潰してしまう。
            // WarpEnabled は UI を持たずドメインリロードでしか true へ戻らない静的フラグなので、
            // 一度潰れると Scene View が恒等（ワープなし）で描かれ続け、LogicalTransform 配下の
            // 対象が丸ごと消える（互換性非表示）。実際にこの事故を起こしていた。
            m_WarpEnabledBackup = RadialGlobalRenderSystem.WarpEnabled;
            m_WarpEnabledCaptured = true;

            // EditorSceneManager.NewScene(..., Additive) は、現在アクティブなシーンが
            // 未保存の Untitled シーン（path == ""）だと例外を投げる（Unity 側の制約）。
            // テストランナーは EditMode 実行中アクティブシーンを未保存の一時シーンへ
            // 差し替えるため、この条件は実行のたびに必ず成立する。以前はここで Assert.Ignore
            // していたが、それでは本フィクスチャが一度も実行されない状態が常態化していた。
            // 未保存シーンは保存対象の実データではない（ランナーの一時シーン、または利用者が
            // 保存していない作業シーン）ので、追加シーンを作らずそこへ直接テスト対象を作る。
            // 作った GameObject は TearDown で必ず個別に破棄する。
            if (string.IsNullOrEmpty(SceneManager.GetActiveScene().path))
            {
                m_Scene = SceneManager.GetActiveScene();
                m_OwnsScene = false;
                return;
            }

            // 保存済みのシーンを開いている場合は、そのシーンを一切触らないよう
            // 空のテスト用シーンを追加で開きます。
            m_Scene = EditorSceneManager.NewScene(
                NewSceneSetup.EmptyScene, NewSceneMode.Additive);
            m_OwnsScene = true;
        }

        [TearDown]
        public void TearDown()
        {
            if (m_WarpEnabledCaptured)
            {
                RadialGlobalRenderSystem.WarpEnabled = m_WarpEnabledBackup;
                m_WarpEnabledCaptured = false;
            }

            // 追加シーンを作らなかった場合はシーンを閉じられないので、個別に破棄する。
            for (int i = 0; i < m_Created.Count; i++)
            {
                if (m_Created[i] != null)
                    Object.DestroyImmediate(m_Created[i]);
            }
            m_Created.Clear();

            if (m_OwnsScene && m_Scene.IsValid())
                EditorSceneManager.CloseScene(m_Scene, removeScene: true);
            m_OwnsScene = false;
        }

        private static string Identity(Object o)
        {
            if (o == null) return "(null)";
            return AssetDatabase.TryGetGUIDAndLocalFileIdentifier(o, out string guid, out long id)
                ? $"{guid}:{id}"
                : $"(not-an-asset):{o.name}";
        }

        /// <summary>シーン内の全 Renderer スロットの参照同一性をスナップショットします。</summary>
        private static Dictionary<string, string> Snapshot()
        {
            var snap = new Dictionary<string, string>();
            foreach (Renderer r in RadialSceneMaterialState.EnumerateRenderers())
            {
                Material[] mats = r.sharedMaterials;
                if (mats == null) continue;

                string key = GlobalObjectId.GetGlobalObjectIdSlow(r).ToString();
                for (int i = 0; i < mats.Length; i++)
                    snap[$"{key}#{i}"] = Identity(mats[i]);
            }
            return snap;
        }

        private GameObject CreateCube(Material material, string name)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = name;
            SceneManager.MoveGameObjectToScene(go, m_Scene);
            m_Created.Add(go);
            go.GetComponent<Renderer>().sharedMaterial = material;
            return go;
        }

        /// <summary>
        /// 変換対象になり得る実マテリアルを 1 つ探します。無ければテストをスキップします。
        /// </summary>
        private static Material FindConvertibleMaterial()
        {
            foreach (string guid in AssetDatabase.FindAssets("t:Material", new[] { "Assets" }))
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                if (RadialMaterialConverter.ShouldSkip(path)) continue;
                if (!path.EndsWith(".mat", System.StringComparison.OrdinalIgnoreCase)) continue;

                var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
                if (mat != null && mat.shader != null) return mat;
            }
            return null;
        }

        [Test]
        public void ConvertMaterial_RemovesRetiredAbsoluteWorldRadialValues()
        {
            const string sourcePath = "Assets/Scenes/Galaxy/Materials/GalaxyEarth.mat";
            Material source = AssetDatabase.LoadAssetAtPath<Material>(sourcePath);
            Assert.That(source, Is.Not.Null,
                "Galaxy Earth source material is required for this migration regression.");

            Material generated = RadialMaterialConverter.ConvertMaterial(source);
            Assert.That(generated, Is.Not.Null);

            string generatedPath = AssetDatabase.GetAssetPath(generated);
            string yaml = File.ReadAllText(Path.GetFullPath(generatedPath));
            foreach (string retired in new[]
            {
                "_RadialGlobal_CameraPos",
                "_RadialGlobal_CameraPosLo",
                "_RadialGlobal_PrevCameraPos",
                "_RadialGlobal_ObjectRelativeHi",
                "_RadialGlobal_ObjectRelativeLo",
                "_RadialGlobal_UseObjectRelative",
                "_RadialGlobal_RigidAnchorWS",
                "_RadialGlobal_RigidAnchorLog2Scale",
                "_RadialGlobal_NearClip",
            })
            {
                StringAssert.DoesNotContain(retired, yaml,
                    retired + " remained in the generated material.");
            }
        }
        [Test]
        public void ApplyThenRevert_RestoresOriginalReferences()
        {
            Material source = FindConvertibleMaterial();
            if (source == null)
                Assert.Ignore("変換できるマテリアルがプロジェクトに見つかりませんでした。");

            // 生成物が無いと適用されないので、先に用意する。
            Material generated = OmniMaterialGenerator.Generate(source);
            RadialMaterialConverter.SaveGuidManifest();
            if (generated == null)
                Assert.Ignore($"生成に失敗したためスキップします: {AssetDatabase.GetAssetPath(source)}");

            CreateCube(source, "OmniTest_Active");

            // 非アクティブも対象に含まれること。従来は列挙から漏れており、
            // 「適用されたのに戻らない」取り残しの原因でした。
            GameObject inactive = CreateCube(source, "OmniTest_Inactive");
            inactive.SetActive(false);

            Dictionary<string, string> before = Snapshot();

            RadialMaterialApplier.ApplyToScene();
            Dictionary<string, string> applied = Snapshot();
            Assert.AreNotEqual(before, applied, "適用でマテリアル参照が変化していません。");

            RadialSceneMaterialState.RevertResult result =
                RadialSceneMaterialState.Revert(dryRun: false);
            Assert.IsFalse(result.Aborted, "復元が中止されました: " + result.AbortReason);

            Dictionary<string, string> after = Snapshot();

            Assert.AreEqual(before.Count, after.Count, "スロット数が変わりました。");
            foreach (KeyValuePair<string, string> kv in before)
            {
                Assert.IsTrue(after.ContainsKey(kv.Key), $"スロットが消えました: {kv.Key}");
                Assert.AreEqual(kv.Value, after[kv.Key],
                    $"参照が元へ戻っていません: {kv.Key}\n" +
                    RadialSceneMaterialState.Describe(in result));
            }
        }

        [Test]
        public void Revert_IsIdempotent()
        {
            Material source = FindConvertibleMaterial();
            if (source == null) Assert.Ignore("変換できるマテリアルがありません。");
            if (OmniMaterialGenerator.Generate(source) == null) Assert.Ignore("生成に失敗しました。");
            RadialMaterialConverter.SaveGuidManifest();

            CreateCube(source, "OmniTest_Idempotent");
            RadialMaterialApplier.ApplyToScene();

            RadialSceneMaterialState.Revert(dryRun: false);
            Dictionary<string, string> once = Snapshot();

            RadialSceneMaterialState.RevertResult second =
                RadialSceneMaterialState.Revert(dryRun: false);

            Assert.AreEqual(0, second.Renderers, "2 回目の復元で書き込みが発生しました。");
            CollectionAssert.AreEquivalent(once, Snapshot(), "2 回目の復元で参照が変わりました。");
        }

        [Test]
        public void DryRun_DoesNotModifyScene()
        {
            Material source = FindConvertibleMaterial();
            if (source == null) Assert.Ignore("変換できるマテリアルがありません。");
            if (OmniMaterialGenerator.Generate(source) == null) Assert.Ignore("生成に失敗しました。");
            RadialMaterialConverter.SaveGuidManifest();

            CreateCube(source, "OmniTest_DryRun");
            RadialMaterialApplier.ApplyToScene();

            Dictionary<string, string> before = Snapshot();
            RadialSceneMaterialState.Revert(dryRun: true);

            CollectionAssert.AreEquivalent(before, Snapshot(),
                "ドライランがシーンを書き換えました。");
        }

        /// <summary>
        /// 適用状態の判定がシーンの実データから出ていること。
        /// これが非シリアライズのフィールド由来だったせいで、ドメインリロード後に
        /// 「元に戻す」が押せなくなる詰みが起きていました。
        /// </summary>
        [Test]
        public void SceneState_ReportsRevertibleSlots_AfterApply()
        {
            Material source = FindConvertibleMaterial();
            if (source == null) Assert.Ignore("変換できるマテリアルがありません。");
            if (OmniMaterialGenerator.Generate(source) == null) Assert.Ignore("生成に失敗しました。");
            RadialMaterialConverter.SaveGuidManifest();

            CreateCube(source, "OmniTest_State");

            RadialSceneState beforeApply = RadialSceneMaterialState.Scan();
            Assert.Greater(beforeApply.ApplicableSlots, 0, "適用可能スロットが検出されません。");

            RadialMaterialApplier.ApplyToScene();

            RadialSceneState afterApply = RadialSceneMaterialState.Scan();
            Assert.Greater(afterApply.AppliedSlots, 0, "適用済みスロットが検出されません。");
            Assert.Greater(afterApply.RevertibleSlots, 0,
                "復元可能スロットが 0 です。マニフェストの逆引きが機能していません。\n" +
                string.Join("\n", afterApply.Unresolved));

            RadialSceneMaterialState.Revert(dryRun: false);
        }

        /// <summary>
        /// ワープ一時停止が恒等値を「配布する」こと。書き込みを止めるだけでは、
        /// 生成シェーダーの Properties 既定値（Mode=2 / S=1 / R=10）でワープしてしまいます。
        /// </summary>
        [Test]
        public void WarpKillSwitch_DistributesIdentityMode()
        {
            var go = new GameObject("OmniTest_Camera");
            SceneManager.MoveGameObjectToScene(go, m_Scene);
            m_Created.Add(go);
            var camera = go.AddComponent<Camera>();
            go.AddComponent<RadialCamera>();

            try
            {
                RadialGlobalRenderSystem.WarpEnabled = false;
                RadialGlobalRenderSystem.ApplyForCamera(camera);

                float mode = Shader.GetGlobalFloat("_RadialGlobal_Mode");
                Assert.Less(mode, -0.5f,
                    "一時停止中に恒等センチネルが配布されていません。" +
                    "RadialWarp.hlsl は mode < -0.5 で素通しします。");

                Assert.AreEqual(0f, Shader.GetGlobalFloat("_RadialGlobal_Log2ViewScale"), 1e-6f,
                    "恒等時の Log2ViewScale が 0（M=1）ではありません。");
            }
            finally
            {
                RadialGlobalRenderSystem.WarpEnabled = true;
            }
        }
    }
}
