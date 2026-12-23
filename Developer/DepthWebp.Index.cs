using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using SkiaSharp;

namespace Omni.Developer;

internal static partial class DepthWebp
{
    static readonly string[] SixModes=["standard16","standard24","standard","d16","d24","d32"];
    static readonly string[] ViewNames=["boundary","boundary-front","boundary-reverse","boundary-depth","boundary-ties","boundary-inversions"];
    static readonly string[] ViewLabels=["平均誤表示","手前から描画 A","奥から描画 B","深度比較","同値","逆転"];

    const string IndexScript="""
        <script>
        const search=document.querySelector('input'), select=document.querySelector('select');
        const cases=[...document.querySelectorAll('details')];
        function filter(){
          const term=search.value.trim().toLowerCase();
          let count=0;
          for(const row of cases){
            const allowed=select.value==='linked'?row.id===location.hash.slice(1).split('/')[0]:
              select.value==='maps'?!!row.querySelector('.boundary'):
              select.value==='missing'?row.dataset.missing==='1':true;
            row.hidden=!allowed||!row.querySelector('summary').textContent.toLowerCase().includes(term);
            if(!row.hidden) count++;
          }
          document.querySelector('output').textContent=count+' / '+cases.length+' 条件';
        }
        search.addEventListener('input',filter);
        select.addEventListener('change',filter);
        filter();
        function show(row,link){
          const full=row.querySelector('.full'), img=full.querySelector('img');
          row.querySelector('nav [aria-current]').removeAttribute('aria-current');
          link.setAttribute('aria-current','true');
          full.href=img.src=link.href;
          img.alt=row.querySelector('summary').textContent+'　'+link.textContent;
        }
        document.addEventListener('click',event=>{
          const link=event.target.closest('nav a');
          if(!link||event.ctrlKey||event.metaKey||event.shiftKey||event.altKey||event.button!==0) return;
          event.preventDefault();
          show(link.closest('details'),link);
        });
        function locate(){
          const [id,view]=location.hash.slice(1).split('/');
          const row=cases.find(x=>x.id===id);
          select.querySelector('[value=linked]')?.remove();
          if(!row){filter();return;}
          select.add(new Option('指定された条件','linked'));
          select.value='linked';
          search.value='';
          filter();
          row.open=true;
          const link=[...row.querySelectorAll('nav a')].find(x=>x.dataset.view===view);
          if(link) show(row,link);
        }
        addEventListener('hashchange',locate);
        locate();
        </script></html>
        """;

    static bool AppendViews(StringBuilder page,string folder,Func<string,string> link,JsonNode data,string name,string image)
    {
        string record=Path.Combine(folder,"boundary.json");
        string[] files=ViewNames.Select(v=>Path.Combine(folder,v+".webp")).ToArray();
        bool maps=File.Exists(record);
        if (maps ? !files.All(File.Exists) : files.Any(File.Exists))
            throw new InvalidDataException("Incomplete boundary set: "+folder);
        page.Append($"<nav aria-label='表示画像'><a aria-current='true' data-view='color' href='{link(image)}'>色差 4段階</a>");
        if (maps)
        {
            for (int i=0;i<files.Length;i++)
                page.Append($"<a data-view='{ViewNames[i]}' href='{link(files[i])}'>{ViewLabels[i]}</a>");
        }
        page.Append($"</nav><a class='full' href='{link(image)}'><img loading='lazy' src='{link(image)}' alt='{name}　色差 4段階'></a>");
        if (!maps) return false;
        var boundary=JsonNode.Parse(File.ReadAllText(record))!;
        string metric=(string)boundary["metric"]!;
        double target=(double)boundary["target"]!;
        string code=Omni.Verification.DepthErrorMetric.Name(target);
        if (code is not ("E25" or "E05" or "E01") || metric!=code+"-v2-six" || (string?)boundary["device"]!=(string?)data["device"] ||
            !((string)data["device"]!).Split('\n')[0].Contains("metric="+metric,StringComparison.Ordinal) ||
            boundary["cells"]!.AsArray().Count!=12 || boundary["modes"]!.AsArray().Count!=6)
            throw new InvalidDataException("Mismatched boundary record: "+record);
        page.Append($"<h2 class='boundary'>{code}　両描画順の平均誤表示率 {target:P0} の探索区間</h2>");
        page.Append("<p>各行は固定したカメラ位置での下限と上限です。平均は重複画素だけを対象に、手前先 A と奥先 B を同じ重みで集計します。"
            +"平均誤表示マップの緑は両方正解、黄は片方だけ誤表示、赤は両方誤表示、灰は対象外です。位相を変えた統計値とは区別してください。</p>");
        page.Append("<div class=scroll><table><tr><th>方式と実際の形式</th><th>端点</th><th>距離 m</th><th>すき間 mm</th><th>平均</th><th>手前先 A</th><th>奥先 B</th><th>同値</th><th>逆転</th><th>重複 px</th></tr>");
        for (int i=0;i<6;i++)
        {
            var info=boundary["modes"]![i]!;
            string mode=SixModes[i],status=(string)info["status"]!;
            string label=(i<3?"標準 ":"H2 ")+SixModes[3+i%3].ToUpperInvariant();
            var format=info["format"]?.AsArray();
            if ((string?)info["mode"]!=mode || format!=null && (format.Count!=10 || (string?)format[0]!=mode ||
                !data["attachments"]!.AsArray().Any(x=>(string?)x==string.Join(",",format.Select(y=>(string)y!)))))
                throw new InvalidDataException("Mismatched depth format: "+record+" "+mode);
            string attachment=WebUtility.HtmlEncode((string?)format?[6]??"未確認");
            string reason=status switch {
                "EarlyClearMismatch"=>"予測した境界より手前で奥の板が背景値と一致。境界未確定",
                "ClearCodeLimit"=>"板と背景の深度値が一致。境界未確定",
                _=>WebUtility.HtmlEncode(status)
            };
            string heading=$"{label}<small>{attachment}</small>";
            Sample? low=null;
            for (int k=0;k<2;k++)
            {
                var cell=boundary["cells"]![2*i+k]!;
                var s=cell["sample"]?.Deserialize<Sample>();
                bool expected=status.StartsWith("Bracketed") || status.StartsWith("FloatInputLimit");
                if ((string?)cell["mode"]!=mode || (string?)cell["bound"]!=(k==0?"low":"high") || expected!=(s!=null))
                    throw new InvalidDataException("Unexpected endpoint: "+record+" "+mode);
                if (s==null)
                {
                    if (k==0) page.Append($"<tr><th>{heading}</th><td colspan=9>{reason}</td></tr>");
                    continue;
                }
                if (s.Mode!=mode || s.State!=status || format==null || !bool.TryParse((string?)format[1],out bool brg) || brg!=s.Brg ||
                    !(s.Low>=0 && s.High>s.Low && s.Distance>0) || s.Gap!=(k==0?s.Low:s.High) ||
                    k==1 && (low!.Low!=s.Low || low.High!=s.High || low.Distance!=s.Distance) ||
                    s.Overlap<=0 || s.Overlap>checked((int)data["w"]!*(int)data["h"]!) ||
                    s.Ties<0 || s.Reversed<0 || (long)s.Ties+s.Reversed>s.Overlap || s.Error!=(double)cell["sample"]!["Error"]!)
                    throw new InvalidDataException("Invalid boundary counts or limits: "+record+" "+mode);
                if (k==0)
                {
                    low=s;
                    string note=status.StartsWith("FloatInputLimit")?"入力座標の丸め限界":"";
                    if (status.Contains("NonMonotonic")) note+=" 非単調";
                    page.Append($"<tr><th rowspan=2>{heading}<small>{(s.Brg?"BRG":"Renderer")}　{note}</small></th>");
                }
                else page.Append("<tr>");
                double n=s.Overlap;
                page.Append($"<td>{(k==0?"下限":"上限")}</td><td>{s.Distance:G9}</td><td>{s.Gap*1000:G9}</td>"
                    +$"<td>{s.Error:P3}</td><td>{s.FrontWrong/n:P3}</td><td>{s.BackWrong/n:P3}</td>"
                    +$"<td>{s.Ties/n:P3}</td><td>{s.Reversed/n:P3}</td><td>{s.Overlap:N0}</td></tr>");
            }
        }
        page.Append($"</table></div><a href='{link(record)}'>境界の測定記録</a>");
        return true;
    }

    static void ValidateIndex(JsonNode data,string folder,bool verifySources)
    {
        var meta=data["metadata"]!.AsArray();
        var pairs=data["pairs"]!.AsArray();
        int w=(int)data["w"]!,h=(int)data["h"]!,pixels=checked(w*h);
        void Check(bool valid,string what)
        {
            if (!valid) throw new InvalidDataException(what+": "+folder);
        }
        Check(w>0 && h>0 && meta.Select(x=>(string)x!["mode"]!).SequenceEqual(SixModes),"Unexpected capture layout");
        bool Available(int i)=>(string?)meta[i]!["state"] is "Matched" or "ClearCodeLimit";
        int count=0;
        var images=new SKColor[6][];
        var masks=new byte[3][];
        if (verifySources)
        {
            for (int i=0;i<6;i++)
            {
                string path=(string)meta[i]!["file"]!;
                if (meta[i]!["sha256"]==null && !Available(i)) continue;
                byte[] bytes=File.ReadAllBytes(path);
                Check(Convert.ToHexString(SHA256.HashData(bytes))==(string?)meta[i]!["sha256"],"Changed source "+path);
                if (!Available(i)) continue;
                using var img=SKBitmap.Decode(bytes);
                Check(img!=null && img.Width==w && img.Height==h,"Source size "+path);
                images[i]=img!.Pixels;
            }
        }
        for (int j=0;j<3;j++)
        {
            var pair=pairs.SingleOrDefault(p=>(string?)p!["reference"]==SixModes[j] && (string?)p["compared"]==SixModes[j+3]);
            Check((pair!=null)==(Available(j) && Available(j+3)),"Pair and capture states disagree");
            if (pair==null) continue;
            count++;
            var thresholds=pair["thresholds"]!.AsArray();
            double mean=(double)pair["meanDeltaE00"]!,max=(double)pair["maxDeltaE00"]!;
            Check(mean>=0 && max>=mean && thresholds.Count==Levels.Length,"Invalid color summary");
            int prior=pixels;
            for (int k=0;k<Levels.Length;k++)
            {
                var t=thresholds[k]!;
                int n=(int)t["pixels"]!;
                Check((string?)t["threshold"]==Levels[k] && n>=0 && n<=prior && (double)t["fraction"]! ==(double)n/pixels,
                    "Invalid threshold "+Levels[k]);
                prior=n;
            }
            if (!verifySources) continue;
            byte[] mask=masks[j]=new byte[pixels];
            double sum=0,peak=0;
            for (int i=0;i<pixels;i++)
            {
                var a=images[j][i]; var b=images[j+3][i];
                if (a.Red==b.Red && a.Green==b.Green && a.Blue==b.Blue) continue;
                double value=DeltaE(ToLab(a),ToLab(b));
                sum+=value;
                peak=Math.Max(peak,value);
                mask[i]=(byte)(value>=5?4:value>=2?3:value>=1?2:1);
            }
            Check(Math.Abs(sum/pixels-mean)<1e-10 && Math.Abs(peak-max)<1e-10,"Color metrics disagree with PNG");
            for (int k=0;k<Levels.Length;k++)
                Check(mask.Count(x=>x>k)==(int)thresholds[k]!["pixels"]!,"Pixel count disagrees with PNG");
        }
        Check(count==pairs.Count,"Unexpected pair");
        if (!verifySources) return;

        var captureRoots=meta.Select(m=>Path.GetFullPath(Path.Combine((string)m!["file"]!,"../..")))
            .Distinct().ToArray();
        Check(captureRoots.Length==1,"Sources from different folders");
        string root=captureRoots[0];
        if (File.Exists(Path.Combine(folder,"boundary.json")) || File.Exists(Path.Combine(root,"scan.csv")))
            Boundary(root,folder,verifyOnly:true);

        // Decode the stored animation independently of the generator's pre-encode checks.
        using var codec=SKCodec.Create(Path.Combine(folder,"matched-six.webp"));
        int width=checked(w*3),height=checked(2*h+128);
        Check(codec!=null && codec.FrameCount==4 && codec.Info.Width==width && codec.Info.Height==height &&
            codec.FrameInfo.All(info=>info.Duration==1000),"Invalid WebP dimensions or timing");
        using var decoded=new SKBitmap(width,height,SKColorType.Rgba8888,SKAlphaType.Unpremul);
        for (int k=0;k<4;k++)
        {
            Check(codec!.GetPixels(decoded.Info,decoded.GetPixels(),new SKCodecOptions(k))==SKCodecResult.Success,"WebP decode");
            var bytes=decoded.GetPixelSpan();
            for (int j=0;j<6;j++)
            {
                if (!Available(j)) continue;
                int x=j%3*w,y=j<3?84:h+128;
                for (int i=0;i<pixels;i++)
                {
                    int p=((y+i/w)*width+x+i%w)*4;
                    var expected=j>=3 && masks[j-3]!=null && masks[j-3][i]>k ? new SKColor(255,0,154) : images[j][i];
                    if (bytes[p]!=expected.Red || bytes[p+1]!=expected.Green || bytes[p+2]!=expected.Blue || bytes[p+3]!=255)
                        throw new InvalidDataException($"WebP pixel {SixModes[j]} frame {k+1} ({i%w},{i/w}): "+folder);
                }
            }
        }
    }
}
