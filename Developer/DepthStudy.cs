using System.Globalization;
using Omni.Verification;
using static System.Math;
using static Omni.Verification.DepthDistribution;

namespace Omni.Developer;

internal static class DepthStudy
{
    const string Header = "m,logicalNear,logicalFar,z,raw,bits,exponent,mantissa,ulpFar,derivative,D24,Blocal,Badjacent,C,E,relative,H,Hbits,Hexp,D24overB,BoverH,gainBits,far,near,A,B";

    public static int Run(string folder,string? measured)
    {
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        Directory.CreateDirectory(folder);
        DistributionStudy.Run(folder);
        var model = new DepthDistribution();
        CheckBoundaries(folder,model);
        using var points = new StreamWriter(Path.Combine(folder,"points.csv"));
        points.WriteLine(Header);
        foreach (var d in Samples())
            points.WriteLine(string.Join(",", (d < .3 ? new DepthDistribution(.0005) : model).Row(d)));
        using var far = new StreamWriter(Path.Combine(folder,"far.csv"));
        far.WriteLine("margin,inside," + Header);
        foreach (var y in new[] { 9.0001e10, 1e11, 2e11, 1e12, Limit / Ly })
        foreach (var margin in new[] { .05,.01,.005,.001,.0001,0 })
        {
            var m = new DepthDistribution(.3, y * Ly, margin);
            var row = m.Row(9e10 * Ly);
            far.WriteLine($"{margin},{m.Z(m.L) < m.Far && m.A / m.Z(m.L) > m.B}," + string.Join(",",row));
        }
        var rows = Enumerable.Range(0,2401).Select(i => model.Row(.3 * Pow(Limit / .3,i / 2400d))).ToArray();
        File.WriteAllLines(Path.Combine(folder,"curve.csv"),rows.Select(r => string.Join(",",r)).Prepend(Header));
        using var svg = new StreamWriter(Path.Combine(folder,"study.svg"));
        var gpu = measured==null ? null : ReadResults(folder,measured);
        int height=gpu==null ? 1460 : 1740;
        svg.WriteLine($"<svg xmlns='http://www.w3.org/2000/svg' viewBox='0 0 1060 {height}' font-family='sans-serif' fill='#18283c'><rect width='100%' height='100%' fill='white'/>");
        svg.WriteLine("<text x='40' y='32' font-size='22'>LargeWorld   /   Center ray · storage model   /   log10 distance (m)</text>");
        int[] cols = [10,12,16];
        string[] colors = ["#ad580f","#2252c4","#008064"];
        for (int j=0;j<3;j++)
            svg.WriteLine($"<text x='{100+j*280}' y='62' fill='{colors[j]}'>{new[]{"D24","D32 perspective","H weighted log"}[j]}</text>");
        if(gpu!=null) svg.WriteLine("<text x='735' y='62'>● D09 GPU Δ50 · phase 0</text>");
        void Plot(int panel,string title,double lo,double hi,Func<double[],int,double> value)
        {
            int top = 108 + 273*panel;
            double X(double d) => 105 + 30 * Log10(d);
            double Y(double v) => top + 206 * (hi-v)/(hi-lo);
            svg.WriteLine($"<text x='42' y='{top-12}' font-weight='bold'>{title}</text>");
            for(int t=0;t<=4;t++)
            {
                double v=lo+(hi-lo)*t/4;
                svg.WriteLine($"<path d='M88 {Y(v)}h880' stroke='#d9e0e8'/><text x='24' y='{Y(v)+5}'>{v:G4}</text>");
            }
            for(int t=0;t<=28;t+=4)
                svg.WriteLine($"<text x='{105+30*t}' y='{top+227}'>{t}</text>");
            for(int j=0;j<3;j++)
            {
                if ((panel is 1 or 4 && j==0) || (panel==2 && j!=2)) continue;
                if(panel!=5)
                {
                    var line = rows.Select(r=>$"{X(r[0]):F2},{Y(value(r,cols[j])):F2}");
                    svg.WriteLine($"<polyline points='{string.Join(" ",line)}' fill='none' stroke='{colors[j]}' stroke-width='1.9'/>");
                }
                if(gpu==null || panel==4) continue;
                foreach(var r in gpu.Where(r=>r[0]>=.3))
                {
                    double v=value(r,cols[j]);
                    if(!double.IsFinite(v)) continue;
                    svg.WriteLine($"<circle cx='{X(r[0]):F2}' cy='{Y(v):F2}' r='3' fill='{colors[j]}'><title>{r[0]:G6} m / {v:G5}</title></circle>");
                }
            }
        }
        Plot(0,"01    log10 gap (m)",-10,26,(r,i)=>Log10(r[i]));
        Plot(1,"02    log2 (D24 gap / gap)",-4,12,(r,i)=>Log2(r[10]/r[i]));
        Plot(2,"03    log2 (perspective gap / H gap)   ·   0 = parity",-2,10,(r,i)=>Log2(r[12]/r[i]));
        Plot(3,"04    effective bits",10,30,(r,i)=>Log2(r[0]/r[i]));
        Plot(4,"05    unbiased exponent",-128,0,(r,i)=>r[i==12?6:18]);
        if(gpu!=null) Plot(5,"06    log2 (GPU Δ50 / one storage step)",-4,12,(r,i)=>Log2(r[i]/model.Row(r[0])[i]));
        svg.WriteLine("</svg>");
        return 0;
    }

    static List<double[]> ReadResults(string folder,string source)
    {
        var points=new List<double[]>();
        using var csv=new StreamWriter(Path.Combine(folder,"comparison.csv"));
        csv.WriteLine("m,phase,D24,B,H,gain,bits,D24status,Bstatus,Hstatus");
        foreach(var group in File.ReadLines(Path.Combine(source,"gpu.csv")).Skip(1)
            .Select(line=>line.Split(',')).GroupBy(x=>(d:double.Parse(x[1]),phase:double.Parse(x[2]))))
        {
            var modes=group.ToDictionary(x=>int.Parse(x[0]));
            double Gap(int mode)
            {
                var v=modes[mode];
                return v[3] switch
                {
                    "WithinBand"=>double.Parse(v[4]),
                    "Bracketed"=>Sqrt(double.Parse(v[6])*double.Parse(v[7])),
                    _=>double.NaN
                };
            }
            var (d,phase)=group.Key;
            double a=Gap(0), b=Gap(1), h=Gap(6);
            csv.WriteLine($"{d},{phase},{a},{b},{h},{b/h},{Log2(b/h)},{modes[0][3]},{modes[1][3]},{modes[6][3]}");
            if(phase!=0) continue;
            var row=new double[17];
            row[0]=d;
            row[10]=a;
            row[12]=b;
            row[16]=h;
            points.Add(row);
        }
        if(points.Count!=Samples().Count()) throw new InvalidDataException("Incomplete D09 sweep");
        return points;
    }

    // Construct binary inputs exactly before doing decimal arithmetic. At an
    // exponent transition both one-sided spacings matter.
    static void CheckBoundaries(string folder, DepthDistribution model)
    {
        const decimal ln2 = .6931471805599453094172321215m;
        static decimal Binary(double x)
        {
            int e = ILogB(x) - 23;
            return (decimal)ScaleB(x,-e) / (1L << -e);
        }
        static decimal ExpSmall(decimal t)
        {
            decimal s=1;
            for(int j=30;j>0;j--) s=1+t*s/j;
            return s;
        }
        decimal a=Binary(model.A), b=Binary(model.B);
        decimal Restore(int code)
        {
            decimal z=a/(b+Binary(BitConverter.Int32BitsToSingle(code)));
            int whole=(int)z;
            decimal f=ExpSmall((z-whole)*ln2);
            for(int j=0;j<whole;j++) f*=2;
            return 3*(f-1);
        }
        using var output=new StreamWriter(Path.Combine(folder,"boundaries.csv"));
        output.WriteLine("exponent,code,m,ly,nearSide,farSide,HnearSide,HfarSide");
        int previous=0;
        for(int k=1;k<=13;k++)
        {
            int code=(127-k)<<23;
            decimal d=Restore(code), left=d-Restore(code+1), right=Restore(code-1)-d;
            int i=(int)Round(model.Index((double)d));
            double h=model.Inverse(i), before=h-model.Inverse(i-1), after=model.Inverse(i+1)-h;
            if (i<=previous || right<=0 || Abs(left/right-2)>.00002m ||
                Abs((double)right/model.Row((double)d)[12]-1)>1e-10 ||
                Abs(before/after-1)>1e-6 || after>(double)right)
                throw new ArithmeticException($"Boundary {k}");
            previous=i;
            output.WriteLine($"{-k},{code:X8},{d},{d/(decimal)Ly},{left},{right},{before:R},{after:R}");
        }
    }
}
