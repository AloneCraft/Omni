using System.Globalization;
using static Omni.Verification.DepthDistribution;

namespace Omni.Developer;

// Each row covers one ordered distance sweep. Do not mix different laws when
// counting index errors, or treat the three view scales as independent distances.
internal static class DepthKnotGpuReport
{
    const string Header="variant,tag,near,far,logScale,count,wrong,maxCodeError,worstM,reversed,firstReversalM,ties,zeroRaw,clearFailures,firstIndex,lastIndex,maxDecodedLogError,maxRelativeError,worstDecodeM";
    static readonly string[] Names=["control","global16","local24","left2","left3","center2","center3",
        "left2Inv","left3Inv","center2Inv","center3Inv","mixed","linear8","linear16"];

    public static void Write(string root)
    {
        string device=File.ReadAllText(Path.Combine(root,"device.txt"));
        if (!device.Contains("Direct3D 12",StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Expected Direct3D 12 device");
        var lines=File.ReadAllLines(Path.Combine(root,"results.csv"));
        if (lines.Length!=1+Names.Length*18 || lines[0]!=Header)
            throw new InvalidDataException("Incomplete or unknown GPU probe");
        var keys=new HashSet<(string,int,float,int)>();
        var counts=new Dictionary<float,int>();
        var rows=lines.Skip(1).Select((line,i)=>
        {
            var f=line.Split(',');
            void Check(bool valid)
            {
                if (!valid) throw new InvalidDataException($"Invalid GPU probe row {i+2}");
            }
            int I(int j)=>int.Parse(f[j],NumberStyles.AllowLeadingSign,CultureInfo.InvariantCulture);
            double D(int j)=>double.Parse(f[j],NumberStyles.Float,CultureInfo.InvariantCulture);
            Check(f.Length==19 && Names.Contains(f[0]));
            int tag=I(1), scale=I(4), count=I(5);
            float near=(float)D(2), far=(float)D(3);
            int codes=tag switch { -3=>65534,-1=>Intervals24,-2=>Codes,_=>0 };
            Check(codes>0 && scale is -16 or 0 or 16 && keys.Add((f[0],tag,near,scale)));
            Check((near==.1f || near==MathF.ScaleB(1,-96)) && far==MathF.ScaleB(1,95));
            Check(count>=100000 && (counts.TryAdd(near,count) || counts[near]==count));
            foreach(int j in new[]{6,9,11,12,13}) Check(I(j)>=0 && I(j)<=count);
            foreach(int j in new[]{7,14,15}) Check(I(j)>=0 && I(j)<=codes);
            bool InRange(int j)=>D(j)>=near && D(j)<=far;
            Check(InRange(8) && InRange(18) && (I(9)==0 ? double.IsNaN(D(10)) : InRange(10)));
            Check((I(6)==0)==(I(7)==0) && I(9)+I(11)<count);
            Check(double.IsFinite(D(16)) && D(16)>=0 && double.IsFinite(D(17)) && D(17)>=0);
            return new { name=f[0],bits=tag==-3?16:tag==-1?24:32,near,scale,count,wrong=I(6),error=I(7),
                worst=D(8),reverse=I(9),ties=I(11),zero=I(12),clear=I(13),endpoints=(I(14)==0?0:1)+(I(15)==codes?0:1),
                relative=D(17),decode=D(18) };
        }).ToArray();
        using var writer=new StreamWriter(Path.Combine(root,"summary.csv"));
        writer.WriteLine("variant,bits,pointsAcrossScales,wrong,maxCodeError,worstM,near,logScale,reversals,ties,zeroRaw,clearFailures,endpointFailures,maxRelativeError,worstDecodeM,decodeNear,decodeLogScale");
        foreach(var g in rows.GroupBy(r=>(r.name,r.bits)).OrderBy(g=>g.Key.bits).ThenBy(g=>g.Key.name,StringComparer.Ordinal))
        {
            var a=g.MaxBy(r=>r.error)!;
            var b=g.MaxBy(r=>r.relative)!;
            writer.WriteLine(FormattableString.Invariant($"{a.name},{a.bits},{g.Sum(r=>r.count)},{g.Sum(r=>r.wrong)},{a.error},{a.worst:R},{a.near:R},{a.scale},{g.Sum(r=>r.reverse)},{g.Sum(r=>r.ties)},{g.Sum(r=>r.zero)},{g.Sum(r=>r.clear)},{g.Sum(r=>r.endpoints)},{b.relative:R},{b.decode:R},{b.near:R},{b.scale}"));
        }
    }
}
