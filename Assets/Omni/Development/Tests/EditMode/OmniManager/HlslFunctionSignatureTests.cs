using System.Linq;
using NUnit.Framework;
using Omni.Editor.Manager.Hlsl;

namespace Omni.Editor.Manager.Tests
{
    public class HlslFunctionSignatureTests
    {
        [TestCase("half4 frag() : SV_Target { return 1; }", true, 0, "SV_Target")]
        [TestCase("V vert(Attributes IN) { V o; return o; }", true, 1, "")]
        [TestCase("half4 frag(V IN, out float d : SV_Depth) : SV_Target { d=0.5; return 1; }", true, 2, "SV_Target")]
        [TestCase("void f(const inout float3 pos, in float scale) { pos=pos*scale; }", true, 2, "")]
        [TestCase("void f(float values[2]) { }", false, 0, "")]
        [TestCase("void f(float value = 1.0) { }", false, 0, "")]
        [TestCase("void f(\n#if A\nfloat value\n#endif\n) { }", false, 0, "")]
        [TestCase("float4 f(float4 p : POSITION) : SV_POSITION { return p; }", true, 1, "SV_POSITION")]
        public void FunctionSignature_RoundTripsAndDoesNotExposePartialParameters(
            string source, bool understood, int count, string returnSemantic)
        {
            HlslDocument document = HlslIslandParser.Parse(source, 0, source.Length);
            Assert.That(document.Malformed, Is.False);
            Assert.That(HlslIslandParser.TryVerifyRoundTrip(document, out string detail), Is.True, detail);
            FunctionDecl[] functions = document.Items.OfType<FunctionDecl>().ToArray();
            Assert.That(functions.Length, Is.EqualTo(1));
            Assert.That(functions[0].ParameterListUnderstood, Is.EqualTo(understood));
            Assert.That(functions[0].Params.Count, Is.EqualTo(count));
            Assert.That(functions[0].ReturnSemanticSpan.Of(source), Is.EqualTo(returnSemantic));
        }
    }
}
