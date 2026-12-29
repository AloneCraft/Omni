using NUnit.Framework;
using Omni.Converter;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// 本体のシェーダーの相対 include を、別の場所へ写すときに資産パスへ直す処理（<see cref="OmniShaderIncludePaths"/>）の確認です。
    /// </summary>
    public sealed class OmniShaderIncludePathsTests
    {
        [Test]
        public void AbsolutizeRelativeIncludes_ResolvesAgainstTheSourceFile()
        {
            const string source = "Shader \"X\" {\n    HLSLINCLUDE\n    #include \"RadialInject.hlsl\"\n    #include \"../../Runtime/Sharders/RadialWarp.hlsl\"\n    ENDHLSL\n}\n";

            string text = OmniShaderIncludePaths.AbsolutizeRelativeIncludes(
                source, "Assets/Omni/Core/Editor/Sharders/RadialWireDebug.shader");

            StringAssert.Contains("#include \"Assets/Omni/Core/Editor/Sharders/RadialInject.hlsl\"", text);
            StringAssert.Contains("#include \"Assets/Omni/Core/Runtime/Sharders/RadialWarp.hlsl\"", text);
        }

        [Test]
        public void AbsolutizeRelativeIncludes_WorksForPackagePathsAndPragmaIncludes()
        {
            string text = OmniShaderIncludePaths.AbsolutizeRelativeIncludes(
                "#include_with_pragmas \"RadialObjectMotionVectors.hlsl\"\r\n",
                "Packages/com.alonecraft.omni/Runtime/Sharders/RadialGlobalLit.shader");

            Assert.That(text, Is.EqualTo(
                "#include_with_pragmas \"Packages/com.alonecraft.omni/Runtime/Sharders/RadialObjectMotionVectors.hlsl\"\r\n"));
        }

        [Test]
        public void AbsolutizeRelativeIncludes_LeavesRootedIncludesAndUnresolvablePathsAlone()
        {
            const string rooted = "#include \"Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl\"\n" +
                                  "#include \"Assets/Radial/Hlsl/X.hlsl\"\n";
            Assert.That(
                OmniShaderIncludePaths.AbsolutizeRelativeIncludes(rooted, "Assets/Omni/Core/Runtime/Sharders/A.shader"),
                Is.EqualTo(rooted));

            // 根（Assets）より上へ出る相対パスは、解決できないのでそのまま残す。
            const string tooHigh = "#include \"../../../../Z.hlsl\"\n";
            Assert.That(
                OmniShaderIncludePaths.AbsolutizeRelativeIncludes(tooHigh, "Assets/Omni/Core/Runtime/A.shader"),
                Is.EqualTo(tooHigh));
        }

        [Test]
        public void AbsolutizeRelativeIncludes_ReachesAnotherFolderDirectlyUnderAssets()
        {
            Assert.That(
                OmniShaderIncludePaths.AbsolutizeRelativeIncludes(
                    "#include \"../../Shared/Noise.hlsl\"\n", "Assets/MyGame/Shaders/Rock.shader"),
                Is.EqualTo("#include \"Assets/Shared/Noise.hlsl\"\n"));
        }

        [Test]
        public void AbsolutizeRelativeIncludes_DoesNotLeaveThePackage()
        {
            // パッケージの根（Packages/名前）より上は、別のパッケージの置き場所が決まらないので解決しない。
            const string outside = "#include \"../../com.other/Noise.hlsl\"\n";
            Assert.That(
                OmniShaderIncludePaths.AbsolutizeRelativeIncludes(outside, "Packages/com.my.package/Shaders/Rock.shader"),
                Is.EqualTo(outside));
        }

        [Test]
        public void AbsolutizeRelativeIncludes_LeavesUnityBuiltInIncludesAlone()
        {
            // 同じ名前の実体が隣に無い include は、Unity が自分の置き場所から読む（Unity Toon の UnityCG.cginc）。
            string text = OmniShaderIncludePaths.AbsolutizeRelativeIncludes(
                "#include \"UnityCG.cginc\"\n#include \"Mine.hlsl\"\n", "Assets/Radial/Toon.shader",
                path => path == "Assets/Radial/Mine.hlsl");
            Assert.That(text, Is.EqualTo("#include \"UnityCG.cginc\"\n#include \"Assets/Radial/Mine.hlsl\"\n"));
        }

        [Test]
        public void AbsolutizeRelativeIncludes_DoesNotTouchCommentedOrInlineText()
        {
            const string source = "// #include \"Not.hlsl\"\nfloat x = 1; // see #include \"Other.hlsl\"\n";
            Assert.That(
                OmniShaderIncludePaths.AbsolutizeRelativeIncludes(source, "Assets/Omni/Core/Runtime/Sharders/A.shader"),
                Is.EqualTo(source));
        }
    }
}
