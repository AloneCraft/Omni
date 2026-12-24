using Omni.Converter;
using System;
using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;
using UnityEngine;

namespace Omni.ActiveGraph
{
    public static partial class OmniShaderGraphInjector
    {
        private const string PRESERVE_DECAL_NORMAL_FUNCTION_NAME="RadialPreserveDecalNormal";

        private sealed class DecalFragmentPort
        {
            internal string Descriptor;
            internal string Label;
            internal bool IsNormal;
            internal string FunctionName=>this.IsNormal?PRESERVE_DECAL_NORMAL_FUNCTION_NAME:PRESERVE_DECAL_ALPHA_FUNCTION_NAME;
            internal string InputName=>this.IsNormal?"OriginalNormal":"OriginalAlpha";
        }

        /// <summary>URP 17.6 の GetActiveBlocks と同じ条件で、実際に生成される出力を選びます。</summary>
        private static DecalFragmentPort SelectDecalFragmentPort(string data,string path)
        {
            if(string.IsNullOrEmpty(data))throw new InvalidDataException("Decal ShaderGraph has no Decal data: "+path);
            bool Enabled(string name)=>Regex.IsMatch(data,"\""+Regex.Escape(name)+"\"\\s*:\\s*true\\b");
            string label;
            bool normal=false;
            if(Enabled("affectsAlbedo")||Enabled("affectsEmission"))label="Alpha";
            else if(Enabled("affectsMAOS"))label="MAOSAlpha";
            else if(Enabled("affectsNormal")&&Enabled("affectsNormalBlend"))label="NormalAlpha";
            else if(Enabled("affectsNormal")){label="NormalTS";normal=true;}
            else throw new InvalidDataException("Decal ShaderGraph has no active supported fragment output: "+path);
            return new DecalFragmentPort{Descriptor="SurfaceDescription."+label,Label=label,IsNormal=normal};
        }

        private static bool IsDecalValueSlot(string json,int slotType,bool normal)
        {
            if(!normal)return IsDecalScalarSlot(json,slotType);
            return (HasFieldValue(json,"m_Type","UnityEditor.ShaderGraph.Vector3MaterialSlot")||
                    HasFieldValue(json,"m_Type","UnityEditor.ShaderGraph.NormalMaterialSlot"))&&
                HasNumericFieldValue(json,"m_SlotType",slotType)&&
                (HasNumericFieldValue(json,"m_StageCapability",2)||HasNumericFieldValue(json,"m_StageCapability",3));
        }

        private static bool TryReadFiniteDecalNormal(string json,out Vector3 value)
        {
            value=default;
            string fields=ReadObjectField(json,"m_Value");
            if(string.IsNullOrEmpty(fields))return false;
            if(!TryReadFiniteDecalNumber(fields,"x",out float x)||
               !TryReadFiniteDecalNumber(fields,"y",out float y)||
               !TryReadFiniteDecalNumber(fields,"z",out float z))return false;
            value=new Vector3(x,y,z);
            return true;
        }

        private static bool TryReadFiniteDecalNumber(string json,string field,out float value)
        {
            Match match=Regex.Match(json,"\""+Regex.Escape(field)+"\"\\s*:\\s*(-?(?:\\d+(?:\\.\\d*)?|\\.\\d+)(?:[eE][+-]?\\d+)?)(?:\\s*[,}])");
            value=0;
            return match.Success&&float.TryParse(match.Groups[1].Value,NumberStyles.Float,CultureInfo.InvariantCulture,out value)&&float.IsFinite(value);
        }

        private static bool DecalNormalBindingMatches(string block, string input)
        {
            bool bound = HasFieldValue(block, "m_Type", "UnityEditor.ShaderGraph.NormalMaterialSlot");
            if (bound != HasFieldValue(input, "m_Type", "UnityEditor.ShaderGraph.NormalMaterialSlot")) return false;
            return !bound || ReadNumericField(block, "m_Space") == ReadNumericField(input, "m_Space");
        }

        private static string ReadNumericField(string json, string field)
        {
            Match match = Regex.Match(json, "\"" + Regex.Escape(field) + "\"\\s*:\\s*(-?\\d+)");
            return match.Success ? match.Groups[1].Value : "0";
        }

        private static string BuildDecalNormalInputSlot(string id, string name, string originalSlot)
        {
            // NormalMaterialSlot は値でなく IN.<space>Normal を既定入力にします。
            // 型と m_Space を含む元の slot を保ち、CFN 内でも同じ入力を要求させます。
            string copy = Regex.Replace(originalSlot, "(\"m_ObjectId\"\\s*:\\s*\")[^\"]*(\")", match => match.Groups[1].Value + id + match.Groups[2].Value);
            copy = Regex.Replace(copy, "(\"m_Id\"\\s*:\\s*)-?\\d+", match => match.Groups[1].Value + "0");
            foreach (string field in new[] { "m_DisplayName", "m_ShaderOutputName" })
            {
                string pattern = "\"" + field + "\"\\s*:\\s*\"[^\"]*\"";
                string replacement = "\"" + field + "\":\"" + name + "\"";
                if (Regex.IsMatch(copy, pattern)) copy = Regex.Replace(copy, pattern, replacement);
                else copy = copy.Insert(copy.LastIndexOf('}'), "," + replacement);
            }
            return copy;
        }
    }
}
