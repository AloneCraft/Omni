using System.Text.RegularExpressions;
using NUnit.Framework;
using VirtualizedGeometry.Editor;

namespace VirtualGeometry.World.Tests{
    public sealed class PlanetIndexedShaderConversionTests{
        private const string Source=@"Shader ""Test/IndexedTerrain"" {
Properties { _Color(""Color"",Color)=(1,1,1,1) }
SubShader {
Tags { ""RenderPipeline""=""UniversalPipeline"" }
HLSLINCLUDE
struct Input { float3 positionOS : POSITION; };
float4 Vert(Input input) : SV_POSITION { return float4(input.positionOS,1); }
float4 Frag() : SV_Target { return 1; }
ENDHLSL
Pass { Name ""Forward"" Tags { ""LightMode""=""UniversalForward"" }
HLSLPROGRAM
#pragma vertex Vert
#pragma fragment Frag
ENDHLSL
}
Pass { Name ""Depth"" Tags { ""LightMode""=""DepthOnly"" }
HLSLPROGRAM
#pragma vertex Vert
#pragma fragment Frag
ENDHLSL
}
Pass { Name ""Normals"" Tags { ""LightMode""=""DepthNormals"" }
HLSLPROGRAM
#pragma vertex Vert
#pragma fragment Frag
ENDHLSL
}
}}
";

        [Test]
        public void MultipleAttributesOnOneLineRetainNormalsAndUvsInEveryGeneratedPass(){
            var source=Source.Replace("float3 positionOS : POSITION;", "float3 positionOS : POSITION; float3 normalOS : NORMAL; float2 uv : TEXCOORD0;");
            foreach(bool indexed in new[]{false,true}){
                var converted=VirtualGeometryShaderSource.Convert(source,null,_=>null,indexed);
                Assert.That(converted.Error,Is.Null);
                int passes=indexed?6:3;
                Assert.That(Regex.Matches(converted.Source,@"attributes\.normalOS=\(float3\)").Count,Is.EqualTo(passes));
                Assert.That(Regex.Matches(converted.Source,@"attributes\.uv=\(float2\)").Count,Is.EqualTo(passes));
            }
        }

        [Test]
        public void LegacyConversionDoesNotAcquireIndexedBindingsOrAnInstanceInput(){
            var implicitDefault=VirtualGeometryShaderSource.Convert(Source,null,_=>null);
            var explicitDefault=VirtualGeometryShaderSource.Convert(Source,null,_=>null,false);
            Assert.That(implicitDefault.Error,Is.Null);
            Assert.That(implicitDefault.Source,Is.EqualTo(explicitDefault.Source));
            StringAssert.DoesNotContain("VG_TERRAIN_INDEXED",implicitDefault.Source);
            StringAssert.DoesNotContain("SV_InstanceID",implicitDefault.Source);
            Assert.That(Regex.Matches(implicitDefault.Source,"VGLoadVertexData\\(vgVertexId\\)").Count,Is.EqualTo(3));
        }

        [Test]
        public void OptInRetainsLegacyPassesAndAddsAnIndexedForwardDepthAndNormals(){
            var converted=VirtualGeometryShaderSource.Convert(Source,null,_=>null,true);
            Assert.That(converted.Error,Is.Null);
            Assert.That(converted.Warnings,Is.Empty);
            foreach(string pass in new[]{"VirtualGeometryForward","VirtualGeometryDepthOnly","VirtualGeometryDepthNormals"}){
                Assert.That(Regex.Matches(converted.Source,"Name\\s+\""+pass+"\"").Count,Is.EqualTo(1));
                Assert.That(Regex.Matches(converted.Source,"Name\\s+\""+pass+"Terrain\"").Count,Is.EqualTo(1));
            }
            Assert.That(Regex.Matches(converted.Source,"vgInstanceId:SV_InstanceID").Count,Is.EqualTo(3));
            Assert.That(Regex.Matches(converted.Source,"VGLoadTerrainVertexData\\(vgVertexId,vgInstanceId\\)").Count,Is.EqualTo(3));
            Assert.That(Regex.Matches(converted.Source,"VGLoadVertexData\\(vgVertexId\\)").Count,Is.EqualTo(3));
            StringAssert.Contains("Properties { _Color",converted.Source);
            StringAssert.Contains("Shader \"VirtualGeometry/Test/IndexedTerrain\"",converted.Source);
        }

        [Test]
        public void IndexedAndLegacyPassSelectionDoesNotIntroduceAnExtraRuntimeShaderKeyword(){
            var converted=VirtualGeometryShaderSource.Convert(Source,null,_=>null,true);
            StringAssert.DoesNotContain("multi_compile",converted.Source);
            StringAssert.DoesNotContain("shader_feature",converted.Source);
            Assert.That(Regex.Matches(converted.Source,"#define VG_TERRAIN_INDEXED 1").Count,Is.EqualTo(3));
        }
    }
}
