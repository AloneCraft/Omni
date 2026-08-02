using System;
using System.IO;
using NUnit.Framework;
using Omni.Editor.Manager.Radial;
using UnityEditor.PackageManager;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// <b>インストール済みパッケージ</b>に対して事実を主張するテストです。自分のコードではなく
    /// 上流（URP / ShaderGraph）を検査します。
    /// <para>
    /// マクロ乗っ取り方式は、上流の関数名・引数個数・呼び出し経路という 3 つの前提の上に
    /// 成り立っています。これらは Unity のバージョンアップで黙って変わり得ますが、変わっても
    /// <b>コンパイルは通ってしまい、ワープだけが静かに壊れます</b>。それを検出するのが
    /// このテストの唯一の役目です。
    /// </para>
    /// <para>
    /// 失敗したら URP のソースを読み、<see cref="RadialPipelineProfile"/> と
    /// <c>RadialVertexInject.hlsl</c> を新しい経路に合わせて更新してください。
    /// </para>
    /// </summary>
    [TestFixture]
    public class UpstreamContractTests
    {
        private const string Core = "Packages/com.unity.render-pipelines.core/";
        private const string Urp = "Packages/com.unity.render-pipelines.universal/";

        private static string Read(string logicalPath)
        {
            string full = Path.GetFullPath(logicalPath);
            Assert.IsTrue(File.Exists(full),
                $"上流ファイルが見つかりません: {logicalPath}\n{VersionNote()}");
            return File.ReadAllText(full);
        }

        private static string VersionNote()
        {
            PackageInfo info = PackageInfo.FindForAssetPath(Urp + "package.json");
            return info != null
                ? $"解決済み URP バージョン: {info.version} ({info.resolvedPath})"
                : "URP パッケージ情報を取得できませんでした。";
        }

        [Test]
        public void CoreHlsl_DefinesGuardMacro()
        {
            string text = Read(Urp + "ShaderLibrary/Core.hlsl");
            StringAssert.Contains("#define " + RadialPipelineProfile.Universal.GuardMacro, text,
                "Core.hlsl がガードマクロを定義しなくなりました。挿入位置の判定根拠が失われます。\n" +
                VersionNote());
        }

        /// <summary>
        /// 乗っ取り対象がすべて<b>引数 1 個</b>で宣言されていること。
        /// <para>
        /// 関数形式マクロは呼び出し側の引数個数と一致しないと展開されません。上流が既定引数や
        /// オーバーロードを入れると、マクロが素通りしてワープが静かに無効になります
        /// （<c>SpaceTransforms.hlsl</c> には <c>TransformObjectToWorldDir(float3, bool doNormalize = true)</c>
        /// という既定引数つきの実例が既にあります）。
        /// </para>
        /// </summary>
        [Test]
        public void HookSymbols_AreDeclaredWithSingleParameter()
        {
            string spaceTransforms = Read(Core + "ShaderLibrary/SpaceTransforms.hlsl");
            string shaderVarFuncs = Read(Urp + "ShaderLibrary/ShaderVariablesFunctions.hlsl");

            AssertSingleParameterDeclaration(shaderVarFuncs, "GetVertexPositionInputs");
            AssertSingleParameterDeclaration(spaceTransforms, "TransformObjectToHClip");
            AssertSingleParameterDeclaration(spaceTransforms, "TransformWorldToHClip");
        }

        private static void AssertSingleParameterDeclaration(string text, string symbol)
        {
            int at = -1;
            int from = 0;
            while (true)
            {
                int i = text.IndexOf(symbol + "(", from, StringComparison.Ordinal);
                if (i < 0) break;
                // 直前が識別子文字なら別のシンボル（例: OmniGetVertexPositionInputs）
                if (i == 0 || !IsIdentPart(text[i - 1])) { at = i; break; }
                from = i + 1;
            }

            Assert.GreaterOrEqual(at, 0, $"{symbol} の宣言が見つかりません。\n{VersionNote()}");

            int open = at + symbol.Length;
            int depth = 0;
            int commas = 0;
            int close = -1;
            for (int i = open; i < text.Length; i++)
            {
                char c = text[i];
                if (c == '(') depth++;
                else if (c == ')') { depth--; if (depth == 0) { close = i; break; } }
                else if (c == ',' && depth == 1) commas++;
            }

            Assert.GreaterOrEqual(close, 0, $"{symbol} の引数リストが閉じていません。");
            string parameters = text.Substring(open + 1, close - open - 1);

            Assert.AreEqual(0, commas,
                $"{symbol} の引数が 1 個ではなくなりました（'{parameters}'）。" +
                $"関数形式マクロは引数個数が一致しないと展開されないため、ワープが静かに無効になります。\n" +
                VersionNote());

            Assert.IsFalse(parameters.Contains("="),
                $"{symbol} に既定引数が入りました（'{parameters}'）。マクロ乗っ取りが成立しません。\n" +
                VersionNote());
        }

        private static bool IsIdentPart(char c) =>
            (c >= 'A' && c <= 'Z') || (c >= 'a' && c <= 'z') || (c >= '0' && c <= '9') || c == '_';

        /// <summary>
        /// ShaderGraph の頂点経路が「GetVertexPositionInputs で実座標を得て、
        /// positionCS だけ TransformWorldToHClip で作る」形のままであること。
        /// <para>
        /// この 2 つが揃って初めて「positionWS は実座標・positionCS はワープ 1 回」が成立します。
        /// 片方でも変わるとワープが 0 回または 2 回になります。86 個の <c>.shadergraph</c>
        /// すべてがこの経路に乗っているため、影響範囲が最も大きい前提です。
        /// </para>
        /// </summary>
        [Test]
        public void ShaderGraph_VertexPath_StillGoesThroughHookedSymbols()
        {
            string varyings = Read(Urp + "Editor/ShaderGraph/Includes/Varyings.hlsl");

            StringAssert.Contains("GetVertexPositionInputs(", varyings,
                "ShaderGraph の BuildVaryings が GetVertexPositionInputs を経由しなくなりました。\n" +
                VersionNote());

            StringAssert.Contains("TransformWorldToHClip(positionWS)", varyings,
                "ShaderGraph の BuildVaryings が positionCS を TransformWorldToHClip で作らなくなりました。" +
                "ワープ回数が変わっている可能性があります。\n" + VersionNote());
        }

        /// <summary>
        /// 注入ヘッダ自身が、位置アサーションと ShadowCaster/Meta 自己スキップを持っていること。
        /// この 2 つが「黙って壊れる」経路を塞いでいます。
        /// </summary>
        [Test]
        public void InjectHeader_HasAssertionAndSelfSkip()
        {
            string text = Read(RadialPipelineProfile.Universal.InjectIncludePath);

            StringAssert.Contains(RadialPipelineProfile.Universal.ExpectActiveMacro, text,
                "位置アサーションが失われています。挿入位置を外しても検出できなくなります。");
            StringAssert.Contains("#error", text, "位置アサーションの #error が失われています。");
            StringAssert.Contains("SHADERPASS_SHADOWCASTER", text,
                "ShadowCaster の自己スキップが失われています。");
            StringAssert.Contains("SHADERPASS_META", text,
                "Meta の自己スキップが失われています。");
        }
    }
}
