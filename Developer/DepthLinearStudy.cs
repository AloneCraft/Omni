using static System.Math;
using static Omni.Verification.DepthDistribution;

namespace Omni.Developer;

internal static class DepthLinearStudy
{
    // Continuous piecewise log in real arithmetic. Roundoff in shader implementations is a separate study.
    internal static double Decode(double y,int bins)=>Omni.Verification.DepthPhaseGrid.InversePiece(y,bins);

    public static void Write(string output)
    {
        Directory.CreateDirectory(output);
        using var summary=new StreamWriter(Path.Combine(output,"linear.csv"));
        using var chart=new StreamWriter(Path.Combine(output,"octaves.csv"));
        var plots=new List<object>();
        const string header="bits,near,far,bins,codes,idealRelative,worstRelative,worstAtM,worstGapM,bestRelative,lossBits,roundTripMaxCodes,checkedSteps";
        summary.WriteLine(header);
        chart.WriteLine(header+",exponent");
        foreach (var (bits,count) in new[]{(16,65534),(24,Intervals24),(32,Codes)})
        foreach (double near in new[]{ScaleB(1,-96),(double).1f})
        foreach (int bins in new[]{0,1,2,4,8,16,32,256})
        {
            double start=Piece(near,bins),span=Piece(Limit,bins)-start;
            double ideal=double.ExpM1(Log(Limit/near)/count);
            double Index(double d)=>(Piece(d,bins)-start)*count/span;
            double At(int i)=>i==0?near:i==count?Limit:Decode(start+i*span/count,bins);
            double worst=0,best=double.PositiveInfinity,at=0,maxError=0;
            int checks=0;
            var curve=new List<double[]>();
            string Row(double hi,double lo,double where,double err,int n)=>FormattableString.Invariant(
                $"{bits},{near:R},{Limit:R},{bins},{count},{ideal:R},{hi:R},{where:R},{hi*where:R},{lo:R},{Log2(hi/ideal):R},{err:R},{n}");
            // Within a linear segment the inverse step is constant, so relative spacing decreases.
            // Check the step straddling every knot plus the two adjacent steps, including both endpoints.
            for (int e=ILogB(near);e<95;e++)
            {
                double left=Max(near,ScaleB(1,e)),right=ScaleB(1,e+1);
                var steps=new HashSet<int>();
                void Knot(double d)
                {
                    int k=(int)Floor(Index(d));
                    for (int i=k-1;i<=k+1;i++) if (i>=0 && i<count) steps.Add(i);
                }
                Knot(left); Knot(right);
                for (int j=1;j<bins;j++)
                {
                    double d=ScaleB(1+(double)j/bins,e);
                    if (d>left) Knot(d);
                }
                double hi=0,lo=double.PositiveInfinity,where=0,err=0;
                int samples=0;
                foreach (int i in steps)
                {
                    double a=At(i),b=At(i+1);
                    if (!(a>=near && b>a && b<=Limit)) throw new ArithmeticException("Invalid decode");
                    if (a<left || a>=right) continue;
                    double relative=(b-a)/a;
                    if (relative>hi) { hi=relative; where=a; }
                    lo=Min(lo,relative);
                    err=Max(err,Max(Abs(Index(a)-i),Abs(Index(b)-(i+1))));
                    samples++;
                }
                if (samples==0 || !(err<.5)) throw new ArithmeticException("Missing or non-reversible octave");
                chart.WriteLine(Row(hi,lo,where,err,samples)+","+e);
                curve.Add([e,Log2(hi/ideal),-Log2(hi),where,where*hi]);
                if (hi>worst) { worst=hi; at=where; }
                best=Min(best,lo);
                maxError=Max(maxError,err);
                checks+=samples;
            }
            if (bits==16)
            {
                double exhaustive=0;
                for(int i=0;i<count;i++) exhaustive=Max(exhaustive,(At(i+1)-At(i))/At(i));
                if (Abs(exhaustive-worst)>1e-11) throw new ArithmeticException("D16 reference mismatch");
            }
            summary.WriteLine(Row(worst,best,at,maxError,checks));
            plots.Add(new { bits,near,bins,curve,loss=Log2(worst/ideal),at });
        }
        File.WriteAllText(Path.Combine(output,"index.html"),"""
            <!doctype html><html lang="ja"><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1">
            <title>H2と仮数の線形補間</title>
            <style>body{font:16px/1.65 system-ui;color:#143045;background:#f4f7fa;max-width:1100px;margin:3vw auto;padding:1rem}
            h1{font-size:1.6rem}select{font:inherit;margin-right:1rem}table{border-collapse:collapse;width:100%;background:white}
            th,td{text-align:right;border-bottom:1px solid #d7e0e9;padding:.4rem}th{background:#16394d;color:white}
            svg{display:block;width:100%;background:white;margin-top:1rem}a{color:#006c70}</style>
            <h1>H2 と仮数の線形補間 ｜ 理論上の分解能</h1>
            <p>距離が2倍になる区間ごとに、隣接する復元値の相対間隔が最大になる箇所を表示。各方式の逆関数を使う。GPU の演算誤差と描画時間は含まない。</p>
            <label>形式 <select id="bits"><option>32</option><option>24</option><option>16</option></select></label>
            <label>Near <select id="near"><option>2⁻⁹⁶ m</option><option>0.1 m</option></select></label>
            <label>縦軸 <select id="metric"><option>H2 比の低下 bit</option><option>実効 bit</option><option>最大相対間隔での絶対間隔 log10(m)</option></select></label>
            <svg viewBox="0 0 960 340"></svg><p>横軸は区間左端の指数 e（距離 2ᵉ ～ 2ᵉ⁺¹ m、最初の区間は Near 以上）。</p>
            <table><thead><tr><th>形式</th><th>全域の最大低下 bit</th><th>発生距離の例 m</th></tr></thead><tbody></tbody></table>
            <p><a href="linear.csv">全体 CSV</a>　<a href="octaves.csv">指数別 CSV</a></p><script>
            const data=
            """+System.Text.Json.JsonSerializer.Serialize(plots)+"""
            ;
            const $=s=>document.querySelector(s);
            function draw(){
              const rows=data.filter(a=>a.bits==$('#bits').value && (a.near>.01)==$('#near').selectedIndex);
              const f=p=>[p[1],p[2],Math.log10(p[4])][$('#metric').selectedIndex];
              const values=rows.flatMap(a=>a.curve.map(f)),min=Math.min(...values),max=Math.max(...values);
              const first=rows[0].curve[0][0],x=e=>70+860*(e-first)/(94-first),y=v=>290-260*(v-min)/(max-min);
              let svg='',table='';
              for(let i=0;i<=5;i++){
                let v=min+(max-min)*i/5,e=Math.round(first+(94-first)*i/5);
                svg+='<path stroke="#d7e0e9" d="M70 '+y(v)+'h860"/><text x="5" y="'+(y(v)+5)+'">'+v.toFixed(3)+'</text><text y="320" x="'+(x(e)-10)+'">'+e+'</text>';
              }
              rows.forEach((a,i)=>{
                const color=['#172839','#b33623','#86460b','#96660a','#006b6e','#1e61b9','#6b3aa8','#a42b6b'][i];
                const label=a.bins?a.bins+'分割':'理想H2';
                svg+='<polyline stroke="'+color+'" stroke-width="2" fill="none" points="'+a.curve.map(p=>x(p[0])+','+y(f(p))).join(' ')+'"><title>'+label+'</title></polyline>';
                table+='<tr><td style="color:'+color+'">'+label+'</td><td>'+a.loss.toFixed(6)+'</td><td>'+(a.bins?a.at.toExponential(6):'全域一定')+'</td></tr>';
              });
              $('svg').innerHTML=svg;$('tbody').innerHTML=table;
            }document.querySelectorAll('select').forEach(s=>s.onchange=draw);draw();</script></html>
            """);
    }
}
