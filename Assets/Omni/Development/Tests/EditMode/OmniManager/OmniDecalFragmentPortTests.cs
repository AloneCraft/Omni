using System;
using System.IO;
using NUnit.Framework;
using Omni.Converter;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>URP が構成ごとに実際に生成する Decal 出力へ、値と接続を保って注入します。</summary>
    public sealed class OmniDecalFragmentPortTests
    {
        [TestCase("Alpha",false)]
        [TestCase("MAOSAlpha",false)]
        [TestCase("NormalAlpha",false)]
        [TestCase("NormalTS",false)]
        [TestCase("Alpha",true)]
        [TestCase("MAOSAlpha",true)]
        [TestCase("NormalAlpha",true)]
        [TestCase("NormalTS",true)]
        public void ActiveFragmentPort_PreservesDataAndConnectionsAcrossReinjection(string port,bool connected)
        {
            string flags=Flags(port);
            string source=Graph(port,flags,connected);
            WithGraph(source,path=>
            {
                OmniShaderGraphInjector.InjectRadialWarp(path);
                string converted=File.ReadAllText(path);
                Assert.That(OmniShaderGraphInjector.TryValidateDecalProjectorGraph(converted,out string reason),Is.True,reason);
                StringAssert.Contains(flags,converted,"元の色・発光・Normal・MAOS の機能設定を変えません。");
                StringAssert.Contains("\"m_SerializedDescriptor\":\"SurfaceDescription."+port+"\"",converted);
                if(port=="NormalTS")
                {
                    StringAssert.IsMatch("\"m_DisplayName\":\"OriginalNormal\"[^}]*\"m_Value\":\\{\"x\":0\\.2,\"y\":-0\\.3,\"z\":0\\.9\\}",converted);
                    StringAssert.IsMatch("\"m_Type\":\"UnityEditor.ShaderGraph.NormalMaterialSlot\",\"m_ObjectId\":\"[^\"]+\",\"m_Id\":0,\"m_SlotType\":0,\"m_StageCapability\":2,\"m_DisplayName\":\"OriginalNormal\",\"m_ShaderOutputName\":\"OriginalNormal\",\"m_Space\":3", converted);
                }
                else
                {
                    StringAssert.IsMatch("\"m_DisplayName\":\"OriginalAlpha\"[^}]*\"m_Value\":0\\.25",converted);
                }
                if(connected)
                {
                    StringAssert.Contains("\"m_OutputSlot\":{\"m_Node\":{\"m_Id\":\"source\"}",converted);
                    StringAssert.Contains("\"m_ObjectId\":\"source-slot\"",converted);
                }
                byte[] before=File.ReadAllBytes(path);
                OmniShaderGraphInjector.InjectRadialWarp(path);
                CollectionAssert.AreEqual(before,File.ReadAllBytes(path),"再注入で元の式や既定値・接続を書き換えません。");
                if (port == "NormalTS")
                {
                    string tampered = converted.Replace("\"m_ShaderOutputName\":\"OriginalNormal\",\"m_Space\":3", "\"m_ShaderOutputName\":\"OriginalNormal\",\"m_Space\":0");
                    Assert.That(tampered, Is.Not.EqualTo(converted));
                    Assert.That(OmniShaderGraphInjector.TryValidateDecalProjectorGraph(tampered, out _), Is.False, "接空間からObject空間への入力変更を受理しません。");
                }
            });
        }

        [Test]
        public void NoActiveFragmentOutput_RejectsWithoutChangingSource()
        {
            string source=Graph("Alpha","\"affectsAlbedo\":false,\"affectsEmission\":false,\"affectsNormal\":false,\"affectsNormalBlend\":false,\"affectsMAOS\":false",false);
            WithGraph(source,path=>
            {
                byte[] before=File.ReadAllBytes(path);
                Assert.Throws<InvalidDataException>(()=>OmniShaderGraphInjector.InjectRadialWarp(path));
                CollectionAssert.AreEqual(before,File.ReadAllBytes(path));
            });
        }

        static string Flags(string port)
        {
            bool alpha=port=="Alpha";
            bool normal=port=="NormalAlpha"||port=="NormalTS";
            return "\"affectsAlbedo\":"+B(alpha)+",\"affectsEmission\":false,\"affectsNormal\":"+B(normal)+",\"affectsNormalBlend\":"+B(port=="NormalAlpha")+",\"affectsMAOS\":"+B(port=="MAOSAlpha");
        }
        static string B(bool value)=>value?"true":"false";
        static string Edge(string from,int output,string to,int input)=>"{\"m_OutputSlot\":{\"m_Node\":{\"m_Id\":\""+from+"\"},\"m_SlotId\":"+output+"},\"m_InputSlot\":{\"m_Node\":{\"m_Id\":\""+to+"\"},\"m_SlotId\":"+input+"}}";
        static string Graph(string port,string flags,bool connected)
        {
            bool vector=port=="NormalTS";
            string type=vector?"Vector3":"Vector1";
            string value=vector?"{\"x\":0.2,\"y\":-0.3,\"z\":0.9}":"0.25";
            string nodes="{\"m_Id\":\"block\"}"+(connected?",{\"m_Id\":\"source\"}":"");
            string root="{\"m_Type\":\"UnityEditor.ShaderGraph.GraphData\",\"m_ObjectId\":\"root\",\"m_Nodes\":["+nodes+"],\"m_Edges\":["+(connected?Edge("source",0,"block",0):"")+"],\"m_FragmentContext\":{\"m_Blocks\":[{\"m_Id\":\"block\"}]},\"m_ActiveTargets\":[{\"m_Id\":\"target\"}]}";
            string target="{\"m_Type\":\"UnityEditor.Rendering.Universal.ShaderGraph.UniversalTarget\",\"m_ObjectId\":\"target\",\"m_ActiveSubTarget\":{\"m_Id\":\"decal\"}}";
            string decal="{\"m_Type\":\"UnityEditor.Rendering.Universal.ShaderGraph.UniversalDecalSubTarget\",\"m_ObjectId\":\"decal\",\"m_DecalData\":{"+flags+"}}";
            string block="{\"m_Type\":\"UnityEditor.ShaderGraph.BlockNode\",\"m_ObjectId\":\"block\",\"m_SerializedDescriptor\":\"SurfaceDescription."+port+"\",\"m_Slots\":[{\"m_Id\":\"block-slot\"}]}";
            string blockType=vector?"Normal":type;
            string slot="{\"m_Type\":\"UnityEditor.ShaderGraph."+blockType+"MaterialSlot\",\"m_ObjectId\":\"block-slot\",\"m_Id\":0,\"m_SlotType\":0,\"m_StageCapability\":2,\"m_DisplayName\":\""+port+"\",\"m_ShaderOutputName\":\""+port+"\",\"m_Space\":3,\"m_Value\":"+value+",\"m_DefaultValue\":"+value+"}";
            string text=string.Join("\n\n",root,target,decal,block,slot);
            if(connected)
            {
                text+="\n\n{\"m_Type\":\"UnityEditor.ShaderGraph."+type+"Node\",\"m_ObjectId\":\"source\",\"m_Slots\":[{\"m_Id\":\"source-slot\"}]}";
                text+="\n\n{\"m_Type\":\"UnityEditor.ShaderGraph."+type+"MaterialSlot\",\"m_ObjectId\":\"source-slot\",\"m_Id\":0,\"m_SlotType\":1,\"m_StageCapability\":2,\"m_Value\":"+value+",\"m_DefaultValue\":"+value+"}";
            }
            return text;
        }
        static void WithGraph(string source,Action<string> action)
        {
            string folder=Path.Combine("Temp","OmniCoverageDecalTests",Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            string path=Path.Combine(folder,"Contract.shadergraph");
            try{File.WriteAllText(path,source);action(path);}
            finally{File.Delete(path);Directory.Delete(folder);}
        }
    }
}
