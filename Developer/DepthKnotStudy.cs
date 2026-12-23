using static System.Math;
using static Omni.Verification.DepthDistribution;

namespace Omni.Developer;

// CPU float model, not a GPU benchmark. Probe both sides of every power of two
// and every 1/256 mantissa knot with identical inputs, including split tails.
internal static class DepthKnotStudy
{
    readonly record struct Model(string Kind,int Bins,int Order,bool Center,bool Reciprocal);

    static IEnumerable<Model> Models()
    {
        yield return new("globalLog2",1,0,false,false);
        yield return new("localLog2",1,0,false,false);
        foreach (int bins in new[]{1,2,4,8,16,32,256})
            yield return new("linear",bins,1,false,false);
        foreach (int bins in new[]{16,32,64,128,256})
        foreach (int order in new[]{1,2,3,4})
        foreach (bool center in new[]{false,true})
        foreach (bool reciprocal in new[]{false,true})
            yield return new("taylor",bins,order,center,reciprocal);
    }

    readonly record struct Entry(int Whole,float Fraction)
    {
        public static Entry Split(double x) => new((int)Floor(x),(float)(x-Floor(x)));
    }

    public static void Write(string output)
    {
        Directory.CreateDirectory(output);
        using var csv=new StreamWriter(Path.Combine(output,"knot-study.csv"));
        csv.WriteLine("bits,near,far,method,bins,order,center,reciprocal,points,adjacentPairs,ties,reversed,excessJumps,wrongRounded,maxCodeError,worstM,firstReversalM,nearCode,farCode,maxDeviationFromH2");
        int rows=0;
        foreach (var (bits,count) in new[]{(16,65534),(24,Intervals24),(32,Codes)})
        foreach (double near in new[]{ScaleB(1,-96),(double).1f})
        {
            double h2Density=count/Log(Limit/near);
            // The outer two samples straddle a change of float representation.
            // The inner three share the same float high part at the knot.
            var groups=new List<double[]>();
            for (int exp=ILogB(near);exp<=95;exp++)
            for (int j=0;j<256;j++)
            {
                float k=MathF.ScaleB(1+j/256f,exp);
                double h=ScaleB(1,exp-26);
                var group=new[]{(double)float.BitDecrement(k),k-h,(double)k,k+h,(double)float.BitIncrement(k)}
                    .Where(x=>x>=near && x<=Limit).ToArray();
                if (group.Length!=0) groups.Add(group);
            }
            foreach (var model in Models())
            {
                // The linear law uses its own inverse. Normalize its endpoints before
                // assessing implementation error separately from intentional bias.
                int law=model.Kind=="linear"?model.Bins:0;
                double start=Piece(near,law);
                double density=law==0?h2Density:count/(Piece(Limit,law)-start);
                float a=(float)(density*Log(2)), b=(float)(-start*density);
                var power=Enumerable.Range(0,256).Select(i=>Entry.Split(((i-127)*Log(2)-start)*density)).ToArray();
                var segments=Enumerable.Range(0,model.Bins).Select(i=>
                {
                    double origin=1+(i+(model.Center ? .5 : 0))/model.Bins;
                    return (Origin:(float)origin,Inv:(float)(1/origin),Start:Entry.Split(Log(origin)*density),
                        Slope:(float)(Log(1+1d/(model.Bins+i))*model.Bins*density));
                }).ToArray();
                int Code(double x)
                {
                    float hi=(float)x,lo=(float)(x-hi);
                    if (model.Kind=="globalLog2")
                        return Clamp((int)Floor((double)(MathF.Log2(hi)*a+b)+.5),0,count);
                    int e=MathF.ILogB(hi);
                    float m=MathF.ScaleB(hi,-e),tail=MathF.ScaleB(lo,-e);
                    var p=power[e+127];
                    var s=segments[(int)((m-1)*model.Bins)];
                    float delta=(m-s.Origin)+tail;
                    float t=model.Reciprocal?delta*s.Inv:delta/s.Origin;
                    float correction=model.Kind switch
                    {
                        "localLog2"=>MathF.Log2(m)*a,
                        "linear"=>delta*s.Slope,
                        _=>(float)density*(model.Order switch
                        {
                            1=>t,
                            2=>t*(1-t*.5f),
                            3=>t*(1+t*(-.5f+t*(1f/3))),
                            _=>t*(1+t*(-.5f+t*(1f/3-t*.25f)))
                        })
                    };
                    return Clamp(p.Whole+s.Start.Whole+(int)MathF.Floor((p.Fraction+s.Start.Fraction+correction)+.5f),0,count);
                }
                int points=0,pairs=0,ties=0,reversed=0,jumps=0,wrong=0,maxError=-1,maxBias=0;
                double worst=0,first=double.NaN;
                foreach (var g in groups)
                {
                    int previous=-1,idealPrevious=-1;
                    foreach (double x in g)
                    {
                        int actual=Code(x), h2=(int)Floor(Log(x/near)*h2Density+.5);
                        int ideal=law==0?h2:(int)Floor((Piece(x,law)-start)*density+.5);
                        maxBias=Max(maxBias,Abs(actual-h2));
                        int error=Abs(actual-ideal);
                        if (error>maxError) { maxError=error; worst=x; }
                        if (error!=0) wrong++;
                        if (previous>=0)
                        {
                            pairs++;
                            if (actual==previous) ties++;
                            if (actual<previous)
                            {
                                if (reversed==0) first=x;
                                reversed++;
                            }
                            if (actual-previous>ideal-idealPrevious) jumps++;
                        }
                        points++;
                        previous=actual;
                        idealPrevious=ideal;
                    }
                }
                if (points<100000 || pairs<=0 || !double.IsFinite(worst)) throw new InvalidDataException("Incomplete knot grid");
                csv.WriteLine(FormattableString.Invariant($"{bits},{near:R},{Limit:R},{model.Kind},{model.Bins},{model.Order},{model.Center},{model.Reciprocal},{points},{pairs},{ties},{reversed},{jumps},{wrong},{maxError},{worst:R},{first:R},{Code(near)},{Code(Limit)},{maxBias}"));
                rows++;
            }
        }
        Console.WriteLine($"{rows} CPU float model comparisons in {output}");
    }
}
