using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using NUnit.Framework;
using UnityEngine;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// Radial有効中の <see cref="Renderer.bounds"/> は描画Cameraごとに保守Boundsへ書き換わり、物理の範囲ではありません
    /// （変形前のDecal重ね描きが出たり出なかったりした原因）。物理の位置関係の判定が
    /// <see cref="RadialPhysicalBounds"/> を使うことを固定します。
    /// </summary>
    public sealed class RadialPhysicalBoundsTests
    {
        [Test]
        public void TryGet_IgnoresRendererBoundsOverwrittenAwayFromPhysical()
        {
            var cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
            try
            {
                cube.transform.position = new Vector3(3f, 0f, 0f);
                cube.transform.localScale = new Vector3(2f, 2f, 2f);
                var renderer = cube.GetComponent<MeshRenderer>();
                renderer.bounds = new Bounds(new Vector3(0f, 500f, 0f), Vector3.one * 40f);

                Assert.That(RadialPhysicalBounds.TryGet(renderer, out Bounds physical), Is.True);
                Assert.That(physical.center.x, Is.EqualTo(3f).Within(1e-4f));
                Assert.That(physical.center.y, Is.EqualTo(0f).Within(1e-4f));
                Assert.That(physical.size.x, Is.EqualTo(2f).Within(1e-4f));
                Assert.That(renderer.bounds.center.y, Is.EqualTo(500f).Within(1e-3f),
                    "The test must keep Renderer.bounds away from the physical range.");
            }
            finally
            {
                Object.DestroyImmediate(cube);
            }
        }

        [Test]
        public void TryGet_RotatedObjectEncapsulatesAllCorners()
        {
            var cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
            try
            {
                cube.transform.rotation = Quaternion.Euler(0f, 45f, 0f);
                Assert.That(RadialPhysicalBounds.TryGet(cube.GetComponent<MeshRenderer>(), out Bounds physical), Is.True);
                Assert.That(physical.size.x, Is.EqualTo(Mathf.Sqrt(2f)).Within(1e-4f));
                Assert.That(physical.size.y, Is.EqualTo(1f).Within(1e-4f));
            }
            finally
            {
                Object.DestroyImmediate(cube);
            }
        }

        /// <summary>
        /// 製品コードが <c>Renderer.bounds</c> を物理の判定に使い直さないための静的な検査です。
        /// 許可するのは、Boundsを書き換える側（Registry）、描画で使ったカリング行列と対にして判定する診断表示、
        /// 物理の範囲を作る <see cref="RadialPhysicalBounds"/> 自身だけです。
        /// </summary>
        [Test]
        public void ProductCode_DoesNotReadRendererBoundsForPhysicalDecisions()
        {
            string root = Path.GetFullPath(Path.Combine(Application.dataPath, "Omni"));
            string[] allowed =
            {
                "RadialRendererBoundsRegistry.cs", "RenderProxyRegistry.cs", "RadialGlobalRenderSystem.cs",
                "OmniDebugOverlay.cs", "RadialPhysicalBounds.cs", "OmniCullingDebug.cs",
                // Bakeは MeshRenderer では元Meshのboundsを読み、localBounds は Mesh の無い Renderer の代替にだけ使う。
                "RadialBaker.cs", "RadialBakeBounds.cs",
                // 自分で作った比較用の描画役の範囲を、Unity に落とされないように広げる(物理の判定には使わない)。
                "LinearReferenceMeshRenderer.cs",
                // 複製した直後の Billboard の元の範囲を控える(Mesh が無く、Radial が範囲を書き換える前)。
                "RadialTerrainVegetationBackend.cs",
                // Unity が持つ範囲が有限かを一覧にする、デモ作成用の点検。
                "CosmicHierarchyAutomation.cs",
            };
            var pattern = new Regex(@"(?<![Mm]esh)(?<![A-Za-z])(?:[A-Za-z_]*[Rr]enderer\w*|renderers\[\w+\]|receiver|rend)\.(?:bounds|localBounds)\b");
            var offenders = Directory.EnumerateFiles(root, "*.cs", SearchOption.AllDirectories)
                .Where(path => !path.Contains($"{Path.DirectorySeparatorChar}Development{Path.DirectorySeparatorChar}") &&
                               !path.Contains($"{Path.DirectorySeparatorChar}Verification{Path.DirectorySeparatorChar}") &&
                               !path.Contains($"{Path.DirectorySeparatorChar}Diagnostics{Path.DirectorySeparatorChar}") &&
                               !path.Contains($"{Path.DirectorySeparatorChar}Tests{Path.DirectorySeparatorChar}") &&
                               !allowed.Contains(Path.GetFileName(path)))
                .SelectMany(path => File.ReadAllLines(path).Select((text, index) => (path, line: index + 1, text))
                    .Where(item => !item.text.TrimStart().StartsWith("//") && !item.text.TrimStart().StartsWith("///") &&
                                   pattern.IsMatch(item.text)))
                .Select(item => $"{item.path.Substring(root.Length + 1)}:{item.line}: {item.text.Trim()}")
                .ToArray();
            Assert.That(offenders, Is.Empty,
                "Renderer.bounds is the conservative bounds Radial overwrites per camera. Use RadialPhysicalBounds for physical " +
                "decisions, or add the file to the allow list with the reason (it pairs with the culling matrix).\n" +
                string.Join("\n", offenders));
        }
    }
}
