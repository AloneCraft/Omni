namespace Omni.Developer;

// TestResults only. Keep camera slot layout, coordinates and face intersection.
// Only the piecewise law changes the corresponding sample decoder.
internal static class DepthKnotOverlay
{
    static string Once(string source,string before,string after)
    {
        if (source.Split(before).Length!=2)
            throw new InvalidDataException("Review H2 study pattern: "+before);
        return source.Replace(before,after);
    }

    public static void Generate()
    {
        const string root="Assets/Omni/Core/Runtime/";
        const string shader=root+"Sharders/RadialDepthEncoding.hlsl";
        const string camera=root+"Render/OmniCameraDepthSampling.cs";
        const string prefix="TestResults/D32Lab/KnotOverlay/";
        const string start="float OmniH2EncodeEye(float eye, float low, float4 range)";
        const string factor="1.0f / 3.0f - t * 0.25f";
        const string anchor="s_H2Table[256 + i] = Entry(System.Math.Log(1 + i / 256d) * density);";
        string original=File.ReadAllText(shader).ReplaceLineEndings("\n");
        string table=File.ReadAllText(camera).ReplaceLineEndings("\n");
        var variants=new List<string>();
        var methods=new List<string>();
        void Export(string name,string hlsl,string cs)
        {
            var dir=prefix+name+"/";
            foreach (var (path,data) in new[]{(shader,hlsl),(camera,cs)})
            {
                Directory.CreateDirectory(Path.GetDirectoryName(dir+path)!);
                File.WriteAllText(dir+path,data);
            }
            // Compile the exact index and storage functions without Unity includes.
            int begin=hlsl.IndexOf("int OmniH2Index(",StringComparison.Ordinal);
            int end=hlsl.IndexOf("float OmniH2",hlsl.IndexOf(start,StringComparison.Ordinal)+start.Length,StringComparison.Ordinal);
            if (begin<0 || end<=begin) throw new InvalidDataException("H2 function range changed");
            string probe=hlsl[begin..end]+"""
                StructuredBuffer<float4> StudyInput;
                RWStructuredBuffer<uint4> StudyOutput;
                float StudyLogStep;
                int StudyCount;
                [numthreads(64,1,1)] void Probe(uint3 id:SV_DispatchThreadID)
                {
                    if (id.x >= (uint)StudyCount) return;
                    float4 s=StudyInput[id.x];
                    float raw=OmniH2EncodeEye(s.x,s.y,float4(0,0,s.z,1));
                    int index=OmniH2LoadFormat(raw,s.z);
                    float decoded=OmniH2LogScaledDistance(index,1,float4(s.w,StudyLogStep,0,0));
                    StudyOutput[id.x]=uint4(asuint(raw),asuint(index),asuint(decoded),asuint(OmniH2LoadFormat(0,s.z)));
                }
                """;
            File.WriteAllText(dir+"Probe.hlsl",probe);
            Directory.CreateDirectory(prefix+"Gpu");
            File.WriteAllText(prefix+"Gpu/"+name+".compute","#pragma kernel Probe\n#pragma use_dxc\n"+probe);
            int method=cs.IndexOf("private static void FillH2Table(",StringComparison.Ordinal);
            int next=cs.IndexOf("private TextureHandle m_Source;",StringComparison.Ordinal);
            if (method<0 || next<=method) throw new InvalidDataException("Table method boundaries changed");
            methods.Add(Once(cs[method..next],"void FillH2Table(","void Fill_"+name+"("));
            variants.Add($"(\"{name}\",Fill_{name})");
            Console.WriteLine(dir);
        }
        Export("control",original,table);
        foreach (int bins in new[]{8,16})
        {
            // Entry 0 is unreachable for positive normalized inputs. The other unused
            // mantissa slots carry inverse slopes. range.xy remains the product contract.
            var cs=Once(table,"double density = H2Intervals((int)range.z) / System.Math.Log((double)far / near);",$$"""
                const int bins = {{bins}};
                            double Piece(double value)
                            {
                                int exponent = (int)System.Math.Floor(System.Math.Log(value,2));
                                double offset = (value / System.Math.Pow(2,exponent) - 1) * bins;
                                int bin = System.Math.Min(bins-1,System.Math.Max(0,(int)offset));
                                return exponent*System.Math.Log(2) + System.Math.Log(1+bin/(double)bins)
                                    + (offset-bin)*System.Math.Log(1+1d/(bins+bin));
                            }
                            double density = H2Intervals((int)range.z) / (Piece(far)-Piece(near));
                """);
            cs=Once(cs,"double logNear = System.Math.Log(near);","double logNear = Piece(near);");
            cs=Once(cs,anchor,"""
                if (i==0) s_H2Table[0] = new Vector4((float)(logNear/System.Math.Log(2)),
                                    (float)(1/(density*System.Math.Log(2))), (float)System.Math.Log(near,2),0);
                                if (i>=bins) continue;
                                double origin = 1+i/(double)bins;
                                double slope = bins*System.Math.Log(1+1d/(bins+i));
                                s_H2Table[256+i] = Entry(System.Math.Log(origin)*density);
                                s_H2Table[256+i].w = (float)(slope*density);
                                s_H2Table[256+bins+i] = new Vector4((float)System.Math.Log(origin,2),
                                    (float)(System.Math.Log(2)/slope), (float)origin,0);
                """);
            var h=Once(original,"int bin = (int)((bits >> 15) & 255u);",
                $"int bin = (int)((bits >> {(bins==8?20:19)}) & {bins-1}u);");
            int a=h.IndexOf("    int index = OmniH2Index(",StringComparison.Ordinal);
            int b=h.IndexOf("    return OmniH2StoreFormat(index,range.z);",StringComparison.Ordinal);
            if (a<0 || b<=a) throw new InvalidDataException("Review H2 segmented lookup");
            h=Once(h,h[a..b],$$"""
                    precise float delta = (m - (1.0f + bin * (1.0f / {{bins}}.0f))) + low / asfloat(bits & 0x7f800000u);
                    precise float localCode = (power.z + segment.z) + delta * segment.w;
                    int index = anchor + (int)floor(localCode + 0.5f);

                """);
            // The table needs to precede the decoder in the HLSL translation unit.
            a=h.IndexOf("cbuffer OmniH2CameraTable",StringComparison.Ordinal);
            b=h.IndexOf(start,StringComparison.Ordinal);
            if (a<0 || b<=a) throw new InvalidDataException("Review H2 table declaration");
            string declaration=h[a..b];
            h=Once(h,declaration,"");
            a=h.IndexOf("float OmniH2LogScaledDistance(",StringComparison.Ordinal);
            b=h.IndexOf("// Negative Z tags",StringComparison.Ordinal);
            if (a<0 || b<=a) throw new InvalidDataException("Review H2 inverse");
            h=Once(h,h[a..b],declaration+$$"""
                float OmniH2LogScaledDistance(int index, float rayLength, float4 paramsH2)
                {
                    float4 law = _OmniH2Table[0];
                    float high = (float)(index >> 16) * (65536.0f * law.y);
                    float low = (float)(index & 65535) * law.y;
                    float y = (high + law.x) + low;
                    float e = floor(y);
                    float f = y - e;
                    int bin = clamp((int)((exp2(f) - 1.0f) * {{bins}}.0f),0,{{bins-1}});
                    float3 inverseLaw = _OmniH2Table[256+{{bins}}+bin].xyz;
                    float m = inverseLaw.z + (f - inverseLaw.x) * inverseLaw.y;
                    return e + log2(m) + ((paramsH2.x - law.z) + paramsH2.z) + log2(rayLength);
                }

                """);
            Export("linear"+bins,h,cs);
            const string study="Assets/Developer/Tests/EditMode/OmniManager/LargeWorldPhaseStudy.cs";
            string scriptGrid=File.ReadAllText(study);
            scriptGrid=Once(scriptGrid,"? center : distance, near, far, scale);",$"? center : distance, near, far, scale,{bins});");
            scriptGrid=Once(scriptGrid,"DepthPhaseGrid.Header","DepthPhaseGrid.PieceHeader");
            string path=prefix+"linear"+bins+"/"+study;
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path,scriptGrid);
        }
        // The last component of each mantissa entry is unused by the product lookup.
        // Keep the exponent table's density intact for the high precision path.
        var logTable=Once(table,anchor,anchor+"""

                            if (i==0) s_H2Table[256].w=(float)(density*System.Math.Log(2));
                            if (i==1) s_H2Table[257].w=(float)(-logNear*density);
            """);
        const string bits="uint bits = asuint(eye);";
        const string globalPath="""
            if (range.z == -3.0f)
                {
                    float q = log2(eye) * _OmniH2Table[256].w + _OmniH2Table[257].w;
                    return OmniH2StoreFormat((int)floor(q + 0.5f), range.z);
                }
                uint bits = asuint(eye);
            """;
        Export("global16",Once(original,bits,globalPath),logTable);
        const string segment="float4 segment = _OmniH2Table[256+bin];";
        const string localPath="""
            if (range.z == -1.0f)
                {
                    int baseIndex = (int)power.x * 65536 + (int)power.y;
                    float q = power.z + log2(m) * _OmniH2Table[256].w;
                    return OmniH2StoreFormat(baseIndex + (int)floor(q + 0.5f), range.z);
                }
                float4 segment = _OmniH2Table[256+bin];
            """;
        Export("local24",Once(original,segment,localPath),logTable);
        foreach (int order in new[]{2,3})
        foreach (bool center in new[]{false,true})
        foreach (bool inverse in new[]{false,true})
        {
            var hlsl=order==3?Once(original,factor,"1.0f / 3.0f"):
                Once(original,"-0.5f + t * ("+factor+")","-0.5f");
            string origin=center?"1 + (i + 0.5) / 256d":"1 + i / 256d";
            if (center) hlsl=Once(hlsl,"+ bin * (1.0f / 256.0f)","+ (bin + 0.5f) * (1.0f / 256.0f)");
            string entry=anchor.Replace("1 + i / 256d",origin);
            if (inverse)
            {
                entry+="\n                s_H2Table[256+i].w = (float)(1.0 / ("+origin+"));";
                hlsl=Once(hlsl,"float baseFraction, float density)","float baseFraction, float density, float invOrigin)");
                hlsl=Once(hlsl,"+ tail) / origin;","+ tail) * invOrigin;");
                hlsl=Once(hlsl,"power.z+segment.z,power.w);","power.z+segment.z,power.w,segment.w);");
            }
            Export((center?"center":"left")+order+(inverse?"Inv":""),hlsl,Once(table,anchor,entry));
            if (center && inverse && order==3)
            {
                // Each camera slot is keyed by encoding. D32 needs all 256 reciprocal
                // entries while D16 and D24 use two of those lanes for log constants.
                string shared=Once(Once(hlsl,bits,globalPath),segment,localPath);
                var perFormat=Once(table,anchor,entry.Replace("s_H2Table[256+i].w = ",
                    "if (range.z == -2.0f) s_H2Table[256+i].w = ")+"""

                                else if (i==0) s_H2Table[256].w=(float)(density*System.Math.Log(2));
                                else if (i==1) s_H2Table[257].w=(float)(-logNear*density);
                """);
                Export("mixed",shared,perFormat);
            }
        }
        string script=File.ReadAllText("Assets/Developer/Verification/Core/Editor/H2EncodingProbe~/KnotGpuProbe.cs.txt");
        script=Once(script,"/*methods*/",string.Join("\n",methods));
        script=Once(script,"/*variants*/",string.Join(",\n",variants));
        File.WriteAllText(prefix+"Gpu/KnotGpuProbe.cs",script);
    }
}
