using System;
using System.IO;
using NUnit.Framework;
using Omni.Converter;
using UnityEditor;
using UnityEngine;
using UnityEngine.VFX;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// 製品の VFX Graph の組み立て（<see cref="VfxGraphAuthoring"/>、<see cref="VfxGraphBuilder"/>）を、一時フォルダへ実際に作って取り込み、
    /// 公開プロパティ・Custom HLSL の slot・取り込み時の Radial のパッチまで確かめます。
    /// </summary>
    public sealed class VfxGraphAuthoringTests
    {
        private static readonly string Folder = "Assets/__OmniVfxGraphAuthoringTest";

        [TearDown]
        public void TearDown()
        {
            if (AssetDatabase.IsValidFolder(Folder)) AssetDatabase.DeleteAsset(Folder);
        }

        [Test]
        public void CheckEnvironment_この版のVFXGraphで組み立てられる()
        {
            Assert.That(VfxGraphAuthoring.CheckEnvironment(out string reason), Is.True, reason);
            Assert.That(reason, Is.Null);
        }

        [Test]
        public void Author_組み立てた資産を取り込みRadialのパッチが当たる()
        {
            const string code =
                "void TestInit(inout VFXAttributes attributes, in float radius)\n" +
                "{\n" +
                "    attributes.position = float3(radius, 0.0, 0.0);\n" +
                "    attributes.size = 0.1;\n" +
                "}\n";
            string path = Folder + "/Minimal.vfx";
            VisualEffectAsset asset = VfxGraphAuthoring.Author(path, graph =>
            {
                object rate = graph.Parameter(typeof(float), "Rate", 10f, new Vector2(-600f, 0f));
                object radius = graph.Parameter(typeof(float), "Radius", 2f, new Vector2(-600f, 100f));
                object spawner = graph.Context("VFXBasicSpawner", new Vector2(0f, 0f));
                graph.Connect(rate, graph.Slot(graph.Block(spawner, "VFXSpawnerConstantRate"), "Rate"));
                object initialize = graph.Context("VFXBasicInitialize", new Vector2(0f, 300f));
                graph.Set(graph.DataOf(initialize), "capacity", 64u);
                graph.SetSpace(initialize, "Local");
                graph.Link(spawner, initialize);
                graph.Set(graph.DataOf(initialize), "boundsMode", "Manual");
                graph.SetValue(graph.Slot(initialize, "bounds"), graph.Box(Vector3.zero, new Vector3(8f, 8f, 8f)));
                // Custom HLSL の入力 slot は引数名の前に "_" が付きます。
                graph.Connect(radius, graph.Slot(graph.CustomHlslBlock(initialize, code), "_radius"));
                object output = graph.Context("VFXPlanarPrimitiveOutput", new Vector2(0f, 700f));
                graph.Set(output, "primitiveType", "Quad");
                graph.Link(initialize, output);
            });

            Assert.That(asset, Is.Not.Null);
            Assert.That(File.Exists(path + ".meta"), Is.True);
            VfxGraphAuthoring.RequireExposedProperties(asset, ("Rate", typeof(float)), ("Radius", typeof(float)));
            Assert.Throws<InvalidOperationException>(() =>
                VfxGraphAuthoring.RequireExposedProperties(asset, ("Missing", typeof(float))));

            Assert.That(RadialVfxBackend.GenerateForAssetPaths(new[] { path }, out string copyError), Is.True, copyError);
            RadialVfxBackend.CountPreparedShaders(asset, out int renderShaders, out int preparedShaders);
            Assert.That(renderShaders, Is.GreaterThan(0), "表示用シェーダーが生成されていません。");
            Assert.That(preparedShaders, Is.EqualTo(renderShaders), "対数用の写しがありません。");

            // 作り直しても GUID は変わりません（Scene・Profile の参照を保つ）。
            string guid = AssetDatabase.AssetPathToGUID(path);
            VfxGraphAuthoring.Author(path, graph =>
            {
                object spawner = graph.Context("VFXBasicSpawner", new Vector2(0f, 0f));
                object initialize = graph.Context("VFXBasicInitialize", new Vector2(0f, 300f));
                graph.Link(spawner, initialize);
            }, requireExistingGuid: true);
            Assert.That(AssetDatabase.AssetPathToGUID(path), Is.EqualTo(guid));
        }

        [Test]
        public void Author_不正なパスやGUIDの無い資産は書かずに止める()
        {
            Assert.Throws<ArgumentException>(() => VfxGraphAuthoring.Author(Folder + "/Wrong.asset", _ => { }));
            Assert.Throws<ArgumentException>(() => VfxGraphAuthoring.Author("Packages/x.vfx", _ => { }));
            string missing = Folder + "/Missing.vfx";
            Assert.Throws<FileNotFoundException>(() => VfxGraphAuthoring.Author(missing, _ => { }, requireExistingGuid: true));
            Assert.That(File.Exists(missing), Is.False);
        }
    }
}
