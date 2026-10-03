using System.IO;
using NUnit.Framework;
using Omni.Editor.BatchRendering;
using UnityEditor;
using UnityEngine;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// 初めてsidecarを作るMaterialが複数あるとき（新しくコピーしたSceneの最初のPlayなど）、
    /// 全sidecarが保存時点で期待Shader・GPU Instancing・DOTS keywordを持つことを検証します。
    /// 作成してから設定すると、後続のCreateAssetが起こすimportで設定が捨てられ、最初のPlayだけが
    /// 「BRG sidecar is incomplete／stale」で止まりました。
    /// </summary>
    public sealed class RadialSceneBrgNewSidecarBatchTests
    {
        private const string CanonicalLitPath =
            "Assets/Omni/Radial/Universal Render Pipeline/Shaders/Lit.shader";
        private const string Root = "Assets/Development/Tests/EditMode/OmniManager/NewSidecarBatch.Temp";
        private const int MaterialCount = 12;

        [TearDown]
        public void TearDown()
        {
            AssetDatabase.DeleteAsset(Root);
        }

        [Test]
        public void NewSidecars_AreCompleteOnDiskAfterTheFirstPreparation()
        {
            Shader canonical = AssetDatabase.LoadAssetAtPath<Shader>(CanonicalLitPath);
            Assert.That(canonical, Is.Not.Null);
            AssetDatabase.DeleteAsset(Root);
            Directory.CreateDirectory(Path.GetFullPath(Root));
            AssetDatabase.Refresh();

            // 生成Shaderも作り直される状況（Shader変更の直後）にします。Shaderの書込み・importが挟まると、
            // 作成後に設定したsidecarの内容が失われやすくなります。
            Shader generated = RadialSceneBrgEditorIntegration.GetExpectedBrgShaderForTests(canonical);
            if (generated != null)
            {
                AssetDatabase.DeleteAsset(AssetDatabase.GetAssetPath(generated));
            }

            var owners = new GameObject[MaterialCount];
            var sourcePaths = new string[MaterialCount];
            for (int index = 0; index < MaterialCount; index++)
            {
                sourcePaths[index] = Root + "/Source" + index + ".mat";
                var source = new Material(canonical);
                AssetDatabase.CreateAsset(source, sourcePaths[index]);
                owners[index] = new GameObject("New sidecar source " + index);
                owners[index].AddComponent<MeshFilter>().sharedMesh =
                    Resources.GetBuiltinResource<Mesh>("Cube.fbx");
                owners[index].AddComponent<MeshRenderer>().sharedMaterial = source;
            }

            try
            {
                bool prepared = RadialSceneBrgEditorIntegration.TryEnsureLoadedSceneSidecarsForTests(
                    false, out RadialSceneBrgPreparationFailure failure);
                Assert.That(prepared, Is.True, failure != null ? failure.Reason : string.Empty);
            }
            finally
            {
                foreach (GameObject owner in owners)
                {
                    Object.DestroyImmediate(owner);
                }
            }

            Shader expected = RadialSceneBrgEditorIntegration.GetExpectedBrgShaderForTests(canonical);
            Assert.That(expected, Is.Not.Null);
            for (int index = 0; index < MaterialCount; index++)
            {
                string sidecarPath = "Assets/Radial/BRG/Materials/" +
                    AssetDatabase.AssetPathToGUID(sourcePaths[index]) + "_BRG.mat";
                // ディスクの内容で読み直し、メモリ上だけの設定を見ないようにします。
                AssetDatabase.ImportAsset(sidecarPath, ImportAssetOptions.ForceUpdate);
                Material sidecar = AssetDatabase.LoadAssetAtPath<Material>(sidecarPath);
                string state = sidecarPath + ": shader=" +
                    (sidecar != null && sidecar.shader != null ? AssetDatabase.GetAssetPath(sidecar.shader) : "<null>");
                Assert.That(sidecar, Is.Not.Null, state);
                Assert.That(sidecar.shader, Is.SameAs(expected), state);
                Assert.That(sidecar.enableInstancing, Is.True, state);
                Assert.That(sidecar.IsKeywordEnabled("DOTS_INSTANCING_ON"), Is.True, state);
            }
        }
    }
}
