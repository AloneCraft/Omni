using static System.Math;
using Omni.Verification;
using static Omni.Verification.DepthDistribution;

namespace Omni.Developer;

// Work in t=ln(d/N). A density is the number of codes per unit of t.
internal static class DistributionStudy
{
    public static void CommonH2(string dir,string? probe)
    {
        Directory.CreateDirectory(dir);
        using var csv=new StreamWriter(Path.Combine(dir,"four.csv"));
        csv.WriteLine("near,far,d,mode,stepM,relative,bits,oldOverNew");
        var lines=new List<double[]>();
        var gpu=new List<(int mode,double d,double gap)>();
        if(probe!=null)
        {
            foreach(var row in File.ReadLines(Path.Combine(probe,"gpu.csv")).Skip(1).Select(s=>s.Split(',')))
            {
                double distance=double.Parse(row[1]);
                int id=Array.IndexOf(new[]{0,16,1,10},int.Parse(row[0]));
                if(id<0 || distance<.3 || row[2]!="0") continue;
                double gap=row[3] switch {
                    "WithinBand"=>double.Parse(row[4]),
                    "Bracketed"=>Sqrt(double.Parse(row[6])*double.Parse(row[7])),
                    _=>throw new InvalidDataException(row[3])};
                gpu.Add((id,distance,gap));
            }
            if(gpu.Select(g=>g.mode).Distinct().Count()!=4) throw new InvalidDataException("Missing H2 mode");
        }
        foreach(double n in new[]{.0005,.3,1,100})
        foreach(double l in new[]{1e5,1e12,Limit})
        {
            var m=new DepthDistribution(n,l);
            double t=Log(l/n);
            double Step(int k)
            {
                double a=t/k;
                return a*(1+a*(.5+a*(1d/6+a/24)));
            }
            double h24=Step(Intervals24),h32=Step(Codes);
            if(Abs(Log(1+h32)*Codes-t)>2e-7 || Abs(h24/h32-63)>.001)
                throw new ArithmeticException("H2 ratio");
            foreach(double d in Enumerable.Range(0,4097).Select(i=>i==4096?l:n*Exp(t*i/4096))
                .Concat(Samples().Concat(Enumerable.Range(1,24).SelectMany(k=>new[]{m.Boundary(k),m.Boundary(k)*1.0000001})).Where(x=>x>=n && x<=l)).Distinct().Order())
            {
                var r=m.Row(d);
                double[] step={r[10],d*h24,r[12],d*h32};
                for(int i=0;i<4;i++)
                {
                    double s=step[i];
                    csv.WriteLine($"{n},{l},{d},{new[]{0,16,1,10}[i]},{s},{s/d},{Log2(d/s)},{step[i&2]/s}");
                }
                if(n==.3 && l==Limit) lines.Add(new[]{d}.Concat(step).ToArray());
            }
        }
        string json=System.Text.Json.JsonSerializer.Serialize(lines);
        string svg=Plot(2);
        File.WriteAllText(Path.Combine(dir,"four.svg"),svg);
        File.WriteAllText(Path.Combine(dir,"four.html"),"""
        <!doctype html><meta charset=utf-8><title>Omni H2</title><style>body{font:16px system-ui;max-width:1100px;margin:auto;color:#17324a}svg{width:100%}input{width:100%}pre{line-height:1.7}</style>
        <h1>Omni　深度分解能の理論比較</h1><p>中央視線　Near 0.3 m　Far 2⁹⁵ m　横軸 log₁₀(距離 / m)　現行D24は微分近似</p>
        <p>線は理論1刻み。丸はD09の誤表示率50%付近の間隔（位相0）で、1刻みとは異なる指標です。改善倍率は理論値のみ。</p>
        <label><input style="width:auto" type=checkbox checked onchange="document.querySelector('style').sheet.insertRule('circle{visibility:'+(this.checked?'visible':'hidden')+' !important}',document.querySelector('style').sheet.cssRules.length)">GPU測定点</label>
        <select onchange="show(this.value)"><option value=2>相対精度 bit</option><option value=0>log₁₀(刻み / m)</option><option value=1>log₁₀(相対刻み)</option><option value=3>log₂(改善倍率)</option></select>
        <div id="plot"></div><input type=range min=0 value=0 oninput="read(this.value)"><pre></pre><script>
        """+"const data="+json+", charts="+System.Text.Json.JsonSerializer.Serialize(Enumerable.Range(0,4).Select(Plot).ToArray())+";"+"""
        function show(i){document.querySelector('#plot').innerHTML=charts[i]}
        document.querySelector('input[type=range]').max=data.length-1
        function read(i){const [d,...s]=data[i]; document.querySelector('pre').textContent=d.toPrecision(7)+' m\n'+s.map((a,j)=>['現行D24','H2 D24','現行D32','H2 D32'][j]+'   '+a.toPrecision(6)+' m   '+(a/d).toPrecision(6)+'   '+Math.log2(d/a).toFixed(4)+' bit').join('\n')}
        show(2);read(0)</script>
        """);
        string Plot(int k)
        {
            double Value(double[] a,int j)=>k switch{0=>Log10(a[j+1]),1=>Log10(a[j+1]/a[0]),2=>Log2(a[0]/a[j+1]),
                _=>Log2(a[new[]{1,3,2,1}[j]]/a[new[]{2,4,4,4}[j]])};
            var all=lines.SelectMany(a=>Enumerable.Range(0,4).Select(j=>Value(a,j)));
            double lo=Floor(all.Min()),hi=Ceiling(all.Max());
            double X(double d)=>65+950*(Log10(d)+.6)/29.3;
            double Y(double v)=>420-350*(v-lo)/(hi-lo);
            var b=new System.Text.StringBuilder("<svg xmlns='http://www.w3.org/2000/svg' viewBox='0 0 1060 470' font-family='sans-serif' font-size='14'><rect width='100%' height='100%' fill='white'/>");
            for(double y=lo;y<=hi;y+=Ceiling((hi-lo)/10))
                b.Append($"<path d='M65 {Y(y)}h950' stroke='#dae2ea'/><text x='20' y='{Y(y)}'>{y}</text>");
            for(int x=0;x<=28;x+=2)b.Append($"<text x='{X(Pow(10,x))}' y='450'>{x}</text>");
            for(int j=0;j<4;j++)
            {
                string color=new[]{"#a05212","#008873","#975bc5","#145acd"}[j];
                string name=(k==3?new[]{"24→H2","32→H2","H2 24→32","24→H2 32"}:new[]{"D24","D24 H2","D32","D32 H2"})[j];
                b.Append($"<text x='{80+j*245}' y='32' fill='{color}'>{name}</text><polyline stroke='{color}' stroke-width='2' fill='none' points='");
                foreach(var a in lines)b.Append($"{X(a[0]):F2},{Y(Value(a,j)):F2} ");
                b.Append("'/>");
                if(k<3) foreach(var g in gpu.Where(g=>g.mode==j))
                {
                    double v=k==0?Log10(g.gap):k==1?Log10(g.gap/g.d):Log2(g.d/g.gap);
                    b.Append($"<circle cx='{X(g.d):F2}' cy='{Y(v):F2}' r='2.5' fill='{color}'><title>{name} {g.d:G5} m / GPU 50% {g.gap:G5} m</title></circle>");
                }
            }
            return b.Append("</svg>").ToString();
        }
    }

    public static void Compare(string dir,string regular,string trials)
    {
        var perf=File.ReadLines(Path.Combine(dir,"statistics.csv")).Skip(1).Select(s=>s.Split(','))
            .Where(r=>r[3]=="all" && r[2].StartsWith("translate",StringComparison.Ordinal)).ToArray();
        var scan=new[]{regular,trials}.SelectMany(path=>File.ReadLines(Path.Combine(path,"gpu.csv"))
            .Skip(1).Select(line=>line.Split(','))).GroupBy(r=>(r[0],r[1],r[2])).Select(g=>g.Last()).ToArray();
        double Relative(string[] r)=>r[3] switch
        {
            "WithinBand"=>double.Parse(r[4])/double.Parse(r[1]),
            "Bracketed"=>Sqrt(double.Parse(r[6])*double.Parse(r[7]))/double.Parse(r[1]),
            _=>throw new InvalidDataException(r[3])
        };
        using var csv=new StreamWriter(Path.Combine(dir,"pareto.csv"));
        csv.WriteLine("backend,motion,mode,rows,worstRelative50,distance,phase,cpuMs,gpuMs,gpuPercentVsD24,frontier");
        foreach(var panel in perf.GroupBy(r=>(path:r[0],motion:r[2])))
        {
            double Time(string mode,string metric)=>double.Parse(panel.Single(r=>r[1]==mode && r[4]==metric)[9]);
            var points=panel.Select(r=>r[1]).Distinct().Select(id=>
            {
                var list=scan.Where(r=>r[0]==id).ToArray();
                var worst=list.MaxBy(Relative)??throw new InvalidDataException("Missing mode "+id);
                if(list.Length!=scan.Count(r=>r[0]=="0")) throw new InvalidDataException("Incomplete mode "+id);
                return (id,count:list.Length,worst,rel:Relative(worst),gpu:Time(id,"gpuMs"),cpu:Time(id,"cpuMs"));
            }).OrderBy(p=>p.rel).ToArray();
            double G(double v)=>100*(v/Time("0","gpuMs")-1);
            double low=Min(-5,Floor(points.Min(p=>G(p.gpu)))-1);
            double high=Max(5,Ceiling(points.Max(p=>G(p.gpu)))+1);
            double X(double v)=>75+600*(G(v)-low)/(high-low);
            double Y(double r)=>355-280*(Log10(r)+8)/4;
            using var w=new StreamWriter(Path.Combine(dir,$"{panel.Key.path}-{panel.Key.motion}.svg"));
            w.WriteLine("<svg xmlns='http://www.w3.org/2000/svg' viewBox='0 0 1080 440' font-family='Segoe UI,sans-serif' fill='#1d3554'><rect width='1080' height='440' fill='white'/>");
            void Label(double x,double y,string value)=>w.WriteLine($"<text x='{x}' y='{y}'>{value}</text>");
            Label(32,28,$"{panel.Key.path} / {panel.Key.motion}    •    worst sampled D09 relative gap at 50%    ×    D10 GPU time");
            for(int j=0;j<5;j++)
            {
                int y=75+j*70;
                Label(16,y+5,$"1e-{4+j}");
                w.WriteLine($"<path stroke='#dce4ec' d='M75 {y}H675'/>");
            }
            for(int j=0;j<=5;j++) Label(60+j*120,385,$"{low+j*(high-low)/5:F1}%");
            Label(140,419,"GPU change vs D24   /   lower left is better");
            Label(720,61,"Mode      Worst gap        GPU vs D24");
            int yRow=90;
            foreach(var p in points)
            {
                bool front=!points.Any(q=>q.gpu<=p.gpu && q.rel<=p.rel && (q.gpu<p.gpu || q.rel<p.rel));
                csv.WriteLine($"{panel.Key.path},{panel.Key.motion},{p.id},{p.count},{p.rel},{p.worst[1]},{p.worst[2]},{p.cpu},{p.gpu},{G(p.gpu)},{front}");
                double x=X(p.gpu),y=Y(p.rel);
                string color=front?"#00846d":"#9c593b";
                w.WriteLine($"<path d='M{x} {y} L704 {yRow-5}' stroke='{color}' opacity='.32'/><circle cx='{x}' cy='{y}' r='5' fill='{color}'><title>Mode {p.id}</title></circle>");
                Label(720,yRow,(front?"◆ ":"")+p.id);Label(800,yRow,$"{p.rel:E3}");Label(938,yRow,$"{G(p.gpu):F2}%");
                yRow+=36;
            }
            Label(720,405,"◆  Non-dominated median, no noise margin");
            w.WriteLine("</svg>");
        }
    }
    static void PlotProfiles(string folder)
    {
        var data=File.ReadLines(Path.Combine(folder,"profiles.csv")).Skip(1)
            .Select(line=>line.Split(',').Select(v=>double.Parse(v)).ToArray()).ToList();
        using var w=new StreamWriter(Path.Combine(folder,"profiles.html"));
        string[] names={"B","H1","H2","H3","H4","H5","H6","P1","P16"};
        string[] colors={"#153965","#9498a1","#027a9e","#ae570e","#8954ba","#de526c","#048459","#955728","#0875e0"};
        w.WriteLine("""
        <!doctype html><html lang="ja"><meta charset="utf-8"><title>Omni | D32 深度配分</title>
        <style>body{font:16px system-ui;color:#18273e;background:#fafbfd;max-width:1160px;margin:3em auto;padding:0 2em}
        svg{background:white;width:100%;margin:12px 0;border:1px solid #dbe1ec}label{margin-right:18px;font-weight:600}
        summary{cursor:pointer;font-size:20px;font-weight:600;margin:20px 0}text{font:14px system-ui;fill:#344462}</style>
        <h1>Omni　深度配分の比較</h1><p>中心視線の連続モデル。縦軸は深度1刻みの相対幅を等比配分 H2 で割った値。小さいほど高精度。横軸は Near からの距離倍率の常用対数。</p>
        <p>表示範囲外は上下端で打ち切り。H1 は全域の大半で上限を超えるため初期表示から除外。H5 と H6 は Near 0.3 m で H2 と重なる。線名で表示を切り替えられます。</p>
        """);
        for(int k=0;k<names.Length;k++)
            w.WriteLine($"<style>body:has(#c{k}:not(:checked)) .s{k}{{display:none}}</style><label style='color:{colors[k]}'><input type='checkbox' id='c{k}' {(k==1?"":"checked")}>{names[k]}</label>");
        foreach(double n in new[]{.0005,.3})
        foreach(bool zoom in new[]{true,false})
        {
            double span=zoom?.5:Log10(Limit/n),low=zoom?.65:-1,high=zoom?1.55:8;
            string label=zoom?"近距離  /  縦軸は倍率":"全域  /  縦軸は倍率の log₂";
            w.WriteLine($"<details open><summary>Near {n} m　{label}</summary><svg viewBox='0 0 1100 360'>");
            for(int j=0;j<=6;j++)
            {
                int y=20+j*50;
                w.WriteLine($"<path stroke='#dce4ef' d='M75 {y}H1075'/><text x='16' y='{y+5}'>{high-(high-low)*j/6:F2}</text>");
            }
            for(int j=0;j<=10;j++)
                w.WriteLine($"<text x='{57+j*100}' y='345'>{span*j/10:F2}</text>");
            for(int k=0;k<names.Length;k++)
            {
                w.Write($"<polyline class='s{k}' fill='none' stroke='{colors[k]}' stroke-width='1.6' points='");
                foreach(var r in data.Where(r=>r[0]==n))
                {
                    double t=Log10(r[1]/n);
                    if(t>span+1e-10) break;
                    double ratio=r[k+2]/r[4],v=zoom?ratio:Log2(ratio);
                    w.Write($"{75+1000*t/span:F2},{20+300*Clamp((high-v)/(high-low),0,1):F2} ");
                }
                w.WriteLine($"'><title>{names[k]}</title></polyline>");
            }
            w.WriteLine("</svg></details>");
        }
        w.WriteLine("<p>H5 は現行密度に下限を設定。H6 はさらに対数密度の傾きを ±1 に制限。P1・P16 は仮数区間の一次補間。曲線は標本間を直線で結び、境界の厳密な最大値は secants.csv に別記。</p></html>");
    }
    static void Draw(string dir)
    {
        string[] colors={"#646d84","#194481","#27735e","#538400","#843392","#b44916","#006e87","#a43e6c"};
        var perf=File.ReadLines(Path.Combine(dir,"statistics.csv")).Skip(1).Select(v=>v.Split(','))
            .Where(r=>r[2]=="translate" && r[3]=="all").ToArray();
        bool bits=perf.Any(r=>r[1]=="15");
        string[] labels=bits?new[]{"D24","D32","H4","H4 Compute","H2","P1 / 256","P16 / 256","Direct bits"}
            :new[]{"D24","D32","H4","H4 Compute","H2","P1","P16"};
        int[] ids=bits?new[]{0,1,6,9,10,13,14,15}:new[]{0,1,6,9,10,11,12};
        var scan=File.ReadLines(Path.Combine(dir,"accuracy.csv")).Skip(1).Select(v=>v.Split(',')).ToArray();
        using var w=new StreamWriter(Path.Combine(dir,"comparison.svg"));
        w.WriteLine("<svg xmlns='http://www.w3.org/2000/svg' viewBox='0 0 1170 770' font-family='Segoe UI, sans-serif' fill='#16273e'><rect width='1170' height='770' fill='#f6f8fb'/>");
        void Text(double x,double y,string s,int size=15)=>w.WriteLine($"<text x='{x}' y='{y}' font-size='{size}'>{s}</text>");
        Text(32,42,"D10    /    50 km     •     parallel motion     •     960 × 540     •     Editor",24);
        int y=80;
        foreach(string path in new[]{"Renderer","BRG"})
        {
            Text(32,y,path,18);Text(175,y,"CPU median (ms)");Text(490,y,"GPU median (ms)");
            Text(820,y,"Rear visible (%)    3 mm     4 mm     50.78 mm");
            double Get(int mode,string metric)=>double.Parse(perf.Single(r=>r[0]==path && int.Parse(r[1])==mode && r[4]==metric)[9]);
            for(int i=0;i<ids.Length;i++)
            {
                y+=bits?35:40;Text(32,y,labels[i]);
                foreach(string metric in new[]{"cpuMs","gpuMs"})
                {
                    int x=metric=="cpuMs"?175:490;
                    double v=Get(ids[i],metric),width=v/ids.Max(id=>Get(id,metric))*218;
                    w.WriteLine($"<rect x='{x}' y='{y-16}' width='{width}' height='18' fill='{colors[i]}'/>");
                    Text(x+226,y,v.ToString("F4"));
                }
                int col=920;
                foreach(double gap in new[]{.003,.004,.05078125})
                {
                    var r=scan.Single(r=>r[0]==path && int.Parse(r[1])==ids[i] && double.Parse(r[2])==gap);
                    Text(col,y,(100*double.Parse(r[4])/double.Parse(r[3])).ToString("F2"));
                    col+=74;
                }
            }
            y+=52;
        }
        Text(32,752,"CPU and GPU scales are independent per panel.   |   Accuracy uses all scan poses, front drawn first.");
        w.WriteLine("</svg>");
    }
    public static void WidePhase(string dir,string renderer,string brg)
    {
        var parts = new[]{renderer,brg};
        if(parts.Any(p=>!File.Exists(Path.Combine(p,"scan.csv")))) throw new InvalidDataException("Missing sweep");
        Directory.CreateDirectory(dir);
        var all=new List<string>();
        for(int i=0;i<2;i++)
        {
            var lines=File.ReadAllLines(Path.Combine(parts[i],"scan.csv"));
            if(i==0) all.Add(lines[0]);
            var rows=lines.Skip(1).Select(l=>l.Split(',')).ToArray();
            foreach(string id in new[]{"0","1","10","16"})
            foreach(string gap in new[]{"0","0.05078125"})
            {
                int count=gap=="0"?12:128;
                var subset=rows.Where(r=>r[0]==(i==0?"Renderer":"BRG") && r[1]==id && r[2]==gap).ToArray();
                if(subset.Length!=count || subset.Where((r,j)=>int.Parse(r[3])!=j ||
                    Abs(double.Parse(r[4])-j*.021173)>1e-6 || r[5]!="0" || int.Parse(r[6])<=0 ||
                    i==1 && int.Parse(r[12])<=0).Any()) throw new InvalidDataException(parts[i]+" "+id);
            }
            all.AddRange(lines.Skip(1));
        }
        File.WriteAllLines(Path.Combine(dir,"scan.csv"),all);
        Accuracy(dir,4);
        var svg = new System.Text.StringBuilder("<svg xmlns='http://www.w3.org/2000/svg' viewBox='0 0 1080 610' font-family='sans-serif' font-size='14'><rect width='100%' height='100%' fill='white'/>");
        svg.Append("<text x='35' y='32' font-size='20'>50 km　板間隔 50.78125 mm　手前を先に描画　128 地点</text>");
        svg.Append("<text x='35' y='60'>赤は奥の板の誤表示率、青は前の地点から色が変わった割合。各地点の高さは 0〜100%。</text>");
        int line=0;
        foreach(string backend in new[]{"Renderer","BRG"})
        foreach(var (id,label) in new[]{("0","D24"),("16","H2 D24"),("1","D32"),("10","H2 D32")})
        {
            var rows=all.Skip(1).Select(l=>l.Split(',')).Where(r=>r[0]==backend && r[1]==id && r[2]!="0").ToArray();
            int y=130+line++*61;
            svg.Append($"<text x='28' y='{y-25}'>{backend} {label}</text><path d='M175 {y}h768' stroke='#9aacbc'/>");
            foreach(var (num,den,color,offset) in new[]{(7,6,"#be422d",0),(10,11,"#1978bd",3)})
            {
                for(int i=0;i<rows.Length;i++)
                {
                    int count=int.Parse(rows[i][den]);
                    if(count==0) continue;
                    double h=48d*int.Parse(rows[i][num])/count;
                    svg.Append($"<rect x='{175+i*6+offset}' y='{y-h:F2}' width='3' height='{h:F2}' fill='{color}'><title>{rows[i][4]} m　{h/48:P2}</title></rect>");
                }
                double rate=rows.Sum(r=>double.Parse(r[num]))/rows.Sum(r=>double.Parse(r[den]));
                svg.Append($"<text x='965' y='{y-31+offset*7}' fill='{color}'>{rate:P2}</text>");
            }
        }
        svg.Append("<text x='175' y='589'>カメラ移動量　0 m</text><text x='840' y='589'>2.688971 m</text></svg>");
        File.WriteAllText(Path.Combine(dir,"motion.svg"),svg.ToString());
    }

    static void PlateBoundary(string dir)
    {
        var samples=File.ReadLines(Path.Combine(dir,"p50-samples.csv")).Skip(1)
            .Select(line=>line.Split(',')).ToLookup(r=>(r[0],r[1],r[2]));
        var steps=File.ReadLines(Path.Combine(dir,"p50.csv")).Skip(1).Select(line=>line.Split(',')).ToArray();
        var output=new List<string>{"backend,mode,format,steps,phases,lowerMm,upperMm,lowerRate,upperRate,reversals,status"};
        if(samples.Count!=steps.Length) throw new InvalidDataException("Missing or duplicate P50 steps");
        foreach(string backend in new[]{"Renderer","BRG"})
        foreach(string mode in new[]{"0","16","1","10"})
        {
            var rows=steps.Where(r=>r[0]==backend && r[1]==mode).ToArray();
            var rates=new SortedDictionary<double,double>();
            int reversals=0;
            foreach(var row in rows)
            {
                var group=samples[(backend,mode,row[4])].OrderBy(r=>int.Parse(r[3])).ToArray();
                int phases=int.Parse(row[8]);
                if(phases<2 || group.Length!=phases || group.Where((r,i)=>int.Parse(r[3])!=i).Any())
                    throw new InvalidDataException("Incomplete P50 phase sweep");
                var order=group.Select(r=>uint.Parse(r[7]).CompareTo(uint.Parse(r[8]))).ToArray();
                int correct=order.Count(v=>v>0),equal=order.Count(v=>v==0);
                double rate=(double)correct/phases;
                if(correct!=int.Parse(row[5]) || equal!=int.Parse(row[6]) || phases-correct-equal!=int.Parse(row[7])
                    || rate!=double.Parse(row[9]) || !order.SequenceEqual(group.Select(r=>int.Parse(r[9]))))
                    throw new InvalidDataException("P50 depth codes disagree with counts");
                rates.Add(double.Parse(row[4]),rate);
                reversals+=phases-correct-equal;
            }
            var last=rows.Last();
            double lo=double.Parse(last[10]),hi=double.Parse(last[11]);
            if(last[12] is not ("Bracketed" or "LocalBracketNonMonotonic")
                || !(0<lo && lo<hi && hi-lo<=hi/256 && rates[lo]<.5 && rates[hi]>=.5))
                throw new InvalidDataException($"Invalid P50 boundary {backend} {mode}");
            output.Add($"{backend},{mode},{last[2]},{rows.Length},{last[8]},{lo*1000:R},{hi*1000:R},{rates[lo]:R},{rates[hi]:R},{reversals},{last[12]}");
        }
        File.WriteAllLines(Path.Combine(dir,"boundary.csv"),output);
    }

    public static void Benchmark(string dir)
    {
        if(File.Exists(Path.Combine(dir,"p50.csv")))
        {
            PlateBoundary(dir);
            return;
        }
        if(!File.ReadLines(Path.Combine(dir,"timing.csv")).Skip(1).Any())
        {
            Accuracy(dir,File.ReadLines(Path.Combine(dir,"scan.csv")).Any(l=>l.StartsWith("Renderer,16,"))?4:8);
            return;
        }
        using var output=new StreamWriter(Path.Combine(dir,"statistics.csv"));
        output.WriteLine("backend,mode,motion,round,metric,count,missing,min,mean,median,p95,p99,max,stddev");
        var rows=File.ReadLines(Path.Combine(dir,"timing.csv")).Skip(1).Select(l=>l.Split(',')).ToArray();
        int modes=rows.Any(r=>r[1]=="16")?4:rows.Any(r=>r[1]=="15")?8:7;
        if(rows.Length!=modes*2*3*3*80 || rows.Any(r=>r[8]!="0" || r[9]!="0" || r[0]=="BRG" && r[11]=="0"))
            throw new InvalidDataException("Incomplete D10 timing or resident upload");
        foreach(bool pooled in new[]{false,true})
        foreach(var group in rows.GroupBy(r=>string.Join(",",r.Take(3))+","+(pooled?"all":r[12])))
        foreach(int col in new[]{4,5,7})
        {
            var x=group.Where(r=>col!=5 || r[6]=="1" && double.Parse(r[5])>0)
                .Select(r=>double.Parse(r[col])).Order().ToArray();
            string metric=col==4?"cpuMs":col==5?"gpuMs":"threadAlloc";
            if(x.Length==0)
            {
                if(pooled) throw new InvalidDataException(group.Key);
                output.WriteLine($"{group.Key},{metric},0,{group.Count()},,,,,,,");
                continue;
            }
            double Q(double p)
            {
                double a=(x.Length-1)*p;
                return x[(int)a]+(x[(int)Ceiling(a)]-x[(int)a])*(a-Floor(a));
            }
            double mean=x.Average(),std=Sqrt(x.Average(v=>(v-mean)*(v-mean)));
            output.WriteLine($"{group.Key},{metric},{x.Length},{group.Count()-x.Length},{x[0]},{mean},{Q(.5)},{Q(.95)},{Q(.99)},{x[^1]},{std}");
        }
        if(File.Exists(Path.Combine(dir,"coverage.csv")))
        {
            var covered=File.ReadLines(Path.Combine(dir,"coverage.csv")).Select(l=>l.Split(',')).ToArray();
            if(covered.Length!=modes*18 || covered.Any(r=>int.Parse(r[4])+int.Parse(r[5])!=960*540))
                throw new InvalidDataException("Coverage");
            return;
        }
        Accuracy(dir,modes);
        output.Dispose();
        if(modes!=4) Draw(dir);
    }
    static void Accuracy(string dir,int modes)
    {
        using var accuracy=new StreamWriter(Path.Combine(dir,"accuracy.csv"));
        accuracy.WriteLine("backend,mode,gapM,pixels,frontWrong,backWrong,orderFlips,temporalFlips,common");
        var samples=File.ReadLines(Path.Combine(dir,"scan.csv")).Skip(1).Select(l=>l.Split(',')).ToArray();
        if(samples.Length!=modes*2*(samples.Any(r=>r[3]=="127")?140:samples.Any(r=>r[2]=="1")?252:168) || samples.GroupBy(r=>(r[0],r[1],r[2],r[3])).Any(g=>g.Count()!=1))
            throw new InvalidDataException("Incomplete scan");
        foreach(var g in samples.GroupBy(r=>string.Join(",",r.Take(3))))
            accuracy.WriteLine(g.Key+","+string.Join(",",Enumerable.Range(6,6).Select(i=>g.Sum(r=>int.Parse(r[i])))));
        if(samples.Any(r=>r[8]!="0" && double.Parse(r[2])>0))
            throw new InvalidDataException("Rear plate wins when drawn first");
    }
    public static void Run(string folder)
    {
        using var summary=new StreamWriter(Path.Combine(folder,"allocation.csv"));
        using var curves=new StreamWriter(Path.Combine(folder,"profiles.csv"));
        using var piece=new StreamWriter(Path.Combine(folder,"secants.csv"));
        using var correction=new StreamWriter(Path.Combine(folder,"correction.csv"));
        correction.WriteLine("near,c,worstRelative,maxLossVsB,atMetres,minimumC,maximumC");
        summary.WriteLine("near,steps,slopeCap,lambda,worstRelative,idealRelative,extraCodes,minBoverCandidate");
        curves.WriteLine("near,d,B,H1,H2,H3,H4,H5,H6,P1,P16");
        piece.WriteLine("near,bins,bits,worstOverIdeal,bestOverIdeal,maxJump,relativeWorst");
        foreach(double n in new[]{.0005,.3})
        {
            var m=new DepthDistribution(n);
            double tMax=Log(m.L/n),ideal=tMax/Codes;
            foreach(int bins in new[]{1,2,4,8,16,32,64,128,256})
            {
                double span=Piece(m.L,bins)-Piece(n,bins);
                double worst=span/(bins*Log(1+1d/bins)),best=worst*bins/(bins+1);
                double jump=2*Log(1+1d/(2*bins-1))/Log(1+1d/bins);
                foreach(double bits in new[]{26,27,28,29,29.5,Log2(Codes)})
                {
                    double count=Min(Codes,Round(Pow(2,bits)));
                    piece.WriteLine($"{n},{bins},{bits},{worst/count/ideal},{best/count/ideal},{jump},{worst/count}");
                }
            }
            foreach(int steps in new[]{32768,131072})
            {
                var knots=new SortedSet<double>(Enumerable.Range(0,steps+1).Select(i=>tMax*((double)i/steps)));
                for(int k=1;k<128;k++)
                {
                    double t=Log(m.Boundary(k)/n);
                    if(t>=tMax) break;
                    if(t>0){knots.Add(t-1e-11);knots.Add(t+1e-11);}
                }
                double[] x=knots.ToArray();
                double B(double t)
                {
                    double d=n*Exp(t),z=m.Z(d),raw=m.A/z-m.B;
                    return m.A/(z*z*Log(2)*(1+1/(m.Scale*d))*Pow(2,Floor(Log2(raw))-23));
                }
                double[] baseline=x.Select(B).ToArray();
                if(steps==131072)
                {
                    double lower=0,upper=double.PositiveInfinity,w=1-n/m.L;
                    for(int i=0;i<x.Length;i++)
                    {
                        double a=baseline[i]*w-Codes*Exp(-x[i]);
                        double b=Codes-baseline[i]*tMax;
                        if(a<0) lower=Max(lower,b/a);
                        else if(a>0) upper=Min(upper,b/a);
                        else if(b<0) throw new ArithmeticException("Infeasible c");
                    }
                    foreach(double c in new[]{0,.001,.005,.01,.025,.05,.1,lower}.Distinct())
                    {
                        double Gap(double t)=>(tMax+c*w)/(Codes*(1+c*Exp(-t)));
                        int worst=Enumerable.Range(0,x.Length).MaxBy(i=>Gap(x[i])*baseline[i]);
                        correction.WriteLine($"{n},{c},{Gap(tMax)},{Gap(x[worst])*baseline[worst]},{n*Exp(x[worst])},{lower},{upper}");
                    }
                }
                double[] h5=Array.Empty<double>();
                foreach(double cap in new[]{double.PositiveInfinity,16,4,1,.25})
                {
                    var envelope=baseline.ToArray();
                    // Least majorant of log-density with bounded slope at the grid knots.
                    for(int i=1;i<x.Length;i++)
                        envelope[i]=Max(envelope[i],envelope[i-1]*Exp(-cap*(x[i]-x[i-1])));
                    for(int i=x.Length-2;i>=0;i--)
                        envelope[i]=Max(envelope[i],envelope[i+1]*Exp(-cap*(x[i+1]-x[i])));
                    double Cost(double floor)
                    {
                        double total=0;
                        for(int i=1;i<x.Length;i++)
                            total+=(x[i]-x[i-1])*.5*(Max(envelope[i],floor)+Max(envelope[i-1],floor));
                        return total;
                    }
                    if(Cost(0)>Codes) throw new ArithmeticException("Infeasible envelope");
                    double lo=0,hi=1/ideal;
                    for(int k=0;k<52;k++)
                    {
                        double mid=(lo+hi)/2;
                        if(Cost(mid)>Codes) hi=mid; else lo=mid;
                    }
                    if(Abs(Cost(lo)-Codes)>.01) throw new ArithmeticException("Budget");
                    var density=envelope.Select(v=>Max(v,lo)).ToArray();
                    double minRatio=density.Zip(baseline,(u,v)=>u/v).Min();
                    if(minRatio<1 || lo>1/ideal) throw new ArithmeticException("Constraint");
                    summary.WriteLine($"{n},{steps},{cap},{lo},{1/lo},{ideal},{Codes-lo*tMax},{minRatio}");
                    if(double.IsInfinity(cap)) h5=density;
                    if(steps!=131072 || cap!=1) continue;
                    for(int i=0;i<x.Length;i++)
                    {
                        if(i%32!=0 && x[i]>.25 && (i==0 || x[i]-x[i-1]>1e-9) &&
                            (i==x.Length-1 || x[i+1]-x[i]>1e-9)) continue;
                        double d=n*Exp(x[i]);
                        double S(int bins)
                        {
                            double u=d/Pow(2,Floor(Log2(d)));
                            int b=Clamp((int)((u-1)*bins),0,bins-1);
                            return (Piece(m.L,bins)-Piece(n,bins))/(Codes*u*bins*Log(1+1d/(bins+b)));
                        }
                        curves.WriteLine($"{n},{d},{1/baseline[i]},{(m.L-n)/Codes/d},{ideal},{(m.Z(m.L)-m.Z(n))*Log(2)*(1+1/(m.Scale*d))/Codes},{1/(m.Density*(1+.025*n/d))},{1/h5[i]},{1/density[i]},{S(1)},{S(16)}");
                    }
                }
            }
        }
        curves.Dispose();
        PlotProfiles(folder);
    }
}
