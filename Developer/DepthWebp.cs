using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using SkiaSharp;

namespace Omni.Developer;

internal static partial class DepthWebp
{
    static readonly string[] Levels = ["RGB != 0", "dE00 >= 1", "dE00 >= 2", "dE00 >= 5"];

    public static void WriteIndex(string output,IEnumerable<string> folders,bool verifySources=false)
    {
        string root=Path.GetDirectoryName(Path.GetFullPath(output))!;
        static string Html(string value)=>System.Net.WebUtility.HtmlEncode(value);
        string Link(string path)=>string.Join("/",Path.GetRelativePath(root,path)
            .Split(Path.DirectorySeparatorChar).Select(Uri.EscapeDataString));
        var page=new System.Text.StringBuilder("""
            <!doctype html><html lang="ja"><meta charset="utf-8"><meta name="viewport" content="width=device-width">
            <title>Omni | 6方式の画像比較</title>
            <style>
            body{margin:3vw auto;width:min(94%,1200px);background:#101923;color:#e7eef6;font:16px/1.65 system-ui}
            h1{font-size:1.8rem}p,small{color:#b6cada}a{color:#8fe1dc}strong{color:#ff75bb}
            details{margin:16px 0;padding:16px;background:#1b2a38;border-radius:10px;overflow:auto}
            summary{cursor:pointer;font-size:1.12rem;font-weight:bold}table{width:100%;border-collapse:collapse}
            th,td{text-align:right;padding:6px 10px;border-bottom:1px solid #3c5164;font-variant-numeric:tabular-nums}
            th:first-child{text-align:left}img{width:100%;margin-top:12px}td[colspan]{color:#ffd189}
            .scroll{overflow-x:auto}td small{display:block}th,td{white-space:nowrap}td[colspan]{white-space:normal}
            nav{display:flex;gap:.65em;flex-wrap:wrap;margin:1em 0}nav a,input,select{font:inherit;color:inherit;
            background:#101923;border:1px solid #547185;border-radius:6px;padding:.35em .7em}
            nav a[aria-current]{background:#8fe1dc;color:#101923}summary small{font-weight:400}
            input{max-width:80%}output{color:#8fe1dc}h2{font-size:1.1rem}details[open] summary{color:#8fe1dc}
            </style><h1>Omni　6方式の画像比較</h1>
            <p>項目を開くと、上段に標準透視、下段に H2 を表示します。列は左から D16、D24、D32。
            同じビット数で差のある画素を<strong>ピンク</strong>で示します。各段階は1秒です。</p>
            <p>表の数値は色差が条件を満たす画素数です。照明・投影・材質などの影響を含みます。
            二枚板の E25 は両描画順の平均誤表示率が 25% になる境界です。色差とは別に測ります。
            @Base はベースカメラ単独です。WebGPU の GPU 欄にはブラウザー内部の情報も含まれます。</p>
            <label>条件を検索 <input type="search" placeholder="シーン名・API・描画経路"></label>
            <label>表示 <select><option value="">すべて</option><option value="maps">二枚板の境界あり</option>
            <option value="missing">色の比較不能を含む</option></select></label>　<output></output>
            """);
        int items=0,comparisons=0,maps=0;
        foreach (string folder in folders.Select(Path.GetFullPath).Distinct())
        {
            string json=Path.Combine(folder,"thresholds-six.json"), image=Path.Combine(folder,"matched-six.webp");
            var data=JsonNode.Parse(File.ReadAllText(json))!;
            if (!File.Exists(image) || (string?)data["webp"]!="matched-six.webp" ||
                !data["levels"]!.AsArray().Select(x=>(string)x!).SequenceEqual(Levels))
                throw new InvalidDataException("Missing WebP or inconsistent thresholds: "+folder);
            string name=Html((string)data["name"]!);
            string device=((string)data["device"]!).Split('\n')[0];
            var meta=data["metadata"]!.AsArray().ToDictionary(x=>(string)x!["mode"]!);
            var pairs=data["pairs"]!.AsArray();
            ValidateIndex(data,folder,verifySources);
            items++;
            comparisons+=pairs.Count;
            if (device.Length==0) device=(string)meta["standard"]!["report"]!["device"]!+" "+(string)meta["standard"]!["report"]!["gpu"]!;
            if (device.Contains("BRG="))
            {
                string route=device.Contains("BRG=True") ? "H2 は製品 BRG、標準は Renderer" : "Renderer";
                name=$"{name}　{route}";
                device=device.Split(" H2=")[0];
            }
            page.Append($"<details id='case-{items}' data-missing='{(pairs.Count<3?1:0)}'><summary>{name}　画像比較 {pairs.Count}/3 組　<small>{Html(device)}</small></summary>");
            page.Append($"<p>各画像 {(int)data["w"]!} × {(int)data["h"]!} px　同じ形式の標準と H2 の全画面比較</p>");
            if (meta["standard"]!["report"] is JsonNode earth && (string?)earth["scene"]=="Assets/Omni/Demos/Earth2/Earth2.unity")
            {
                string clip=(string?)earth["effect"]=="RainVeil" ? "海上 1,500 m、雨の帯を有効化。撮影時だけクリップ範囲を変更" :
                    (bool)earth["physicalClip"]! ? "地球全体を含むように撮影時だけ変更" : "シーン保存時の設定";
                page.Append($"<p>Earth2　{clip}。Unity Near / Far は {(double)earth["unityNear"]!:G7} / {(double)earth["unityFar"]!:G9} m、H2 の論理 Near / Far は {(double)earth["logicalNear"]!:G7} / {(double)earth["logicalFar"]!:G7} m。標準側は地表の材質を保ったまま Radial を無効にした透視深度です。</p>");
            }
            if (meta["standard"]!["report"] is JsonNode saturn && (string?)saturn["scene"]=="Assets/Omni/Demos/SolarSystem/SolarSystem.unity")
                page.Append($"<p>SolarSystem・土星　標準の Unity Near / Far は {(double)saturn["unityNear"]!:G7} / {(double)saturn["unityFar"]!:G9} m、H2 の Unity Near は {(double)meta["d32"]!["report"]!["unityNear"]!:G7} m、論理 Near / Far は {(double)saturn["logicalNear"]!:G7} / {(double)saturn["logicalFar"]!:G7} m。土星本体と環を個別に消した対照画像で表示を確認します。標準側はシーンの材質を維持した透視深度で、カメラ位置を単精度の絶対座標に戻しています。全画面の色差にはクリップ範囲、背景、座標や照明の違いも含みます。</p>");
            if (pairs.Any(p=>p?["regions"] is JsonArray { Count: > 0 }))
                page.Append("<p>本体・環の対象画素は、片方でも対象を消すと RGB 各成分の差の絶対値の合計が 12 を超える場所です。両方に数える画素があるため、行の合計は全画面の値と一致しません。</p>");
            if (meta["standard"]!["report"] is JsonNode moon && (string?)moon["scene"]=="Assets/Omni/Demos/Moon/Moon.unity")
                page.Append($"<p>Moon　Unity Near / Far は {(double)moon["unityNear"]!:G7} / {(double)moon["unityFar"]!:G9} m。月面の地形を消した対照画像で表示を検査します。標準側はシーンの材質を維持した透視深度です。</p>");
            if (meta["standard"]!["report"] is JsonNode journey && (string?)journey["effect"]=="Atmosphere")
            {
                string clip=(bool)journey["physicalClip"]! ? "比較用のクリップ範囲" : "保存時のクリップ範囲";
                page.Append($"<p>EarthToMoon　{clip}。Unity Near / Far は {(double)journey["unityNear"]!:G7} / {(double)journey["unityFar"]!:G9} m。大気と地形を個別に消した対照画像で両方の表示を検査します。標準側はシーンの材質を維持した透視深度です。</p>");
            }
            foreach (var item in meta.Where(m=>(string?)m.Value!["state"]=="ClearCodeLimit"))
                page.Append($"<p>{Html(item.Key)} は背景と同じ深度番号です。色差は記録しますが、深度の境界は判定できません。</p>");
            page.Append("<div class=scroll><table><tr><th>形式</th><th>RGB 不一致</th><th>ΔE00 ≥ 1</th><th>ΔE00 ≥ 2</th><th>ΔE00 ≥ 5</th><th>平均 ΔE00</th><th>最大 ΔE00</th></tr>");
            foreach (string mode in new[]{"d16","d24","d32"})
            {
                string standard=mode=="d32"?"standard":"standard"+mode[1..];
                var pair=pairs.SingleOrDefault(p=>(string?)p!["compared"]==mode && (string?)p["reference"]==standard);
                page.Append($"<tr><th>{mode.ToUpperInvariant()}</th>");
                if (pair==null)
                {
                    string reason=string.Join(" / ",new[]{standard,mode}.Select(m=>(string)meta[m]!["state"]!).Where(s=>s!="Matched"));
                    page.Append($"<td colspan=6>比較不能　{Html(reason)}</td>");
                }
                else
                {
                    foreach (var t in pair["thresholds"]!.AsArray())
                        page.Append($"<td>{(int)t!["pixels"]!:N0}<small>{(double)t["fraction"]!:P5}</small></td>");
                    page.Append($"<td>{(double)pair["meanDeltaE00"]!:G6}</td><td>{(double)pair["maxDeltaE00"]!:G6}</td>");
                }
                page.Append("</tr>");
                if (pair?["regions"] is JsonArray regions)
                    foreach (var region in regions)
                    {
                        string area=(string)region!["part"]! == "body" ? "本体" : "環";
                        page.Append($"<tr><th>{mode.ToUpperInvariant()} {area}　対象 {(int)region["union"]!:N0} px</th>");
                        foreach (var n in region["counts"]!.AsArray()) page.Append($"<td>{(int)n!:N0}</td>");
                        page.Append("<td colspan=2>領域別は画素数のみ</td></tr>");
                    }
            }
            page.Append($"</table></div><a href='{Link(json)}'>撮影条件と色差集計</a>");
            if (AppendViews(page,folder,Link,data,name,image)) maps++;
            page.AppendLine("</details>");
        }
        if (items==0) throw new ArgumentException("Missing input folder");
        Directory.CreateDirectory(root);
        File.WriteAllText(output,page.Append(IndexScript).ToString());
        Console.WriteLine($"cases={items} colorPairs={comparisons}/{items*3} boundarySets={maps} verifiedSources={verifySources}");
    }

    public static void Run(string source, string output, string name)
    {
        if (Math.Abs(DeltaE((50,2.6772,-79.7751),(50,0,-82.7485))-2.0425)>0.00005)
            throw new InvalidDataException("CIEDE2000 reference pair");
        Directory.CreateDirectory(output);
        var rows = new List<object>();
        string root=Path.GetFullPath(Path.Combine(source,".."));
        string devicePath=Path.Combine(root,"device.txt");
        bool sample=File.Exists(Path.Combine(source,"standard16.json"));
        if (sample || File.Exists(devicePath) && File.ReadLines(devicePath).First().Contains("-v2-six"))
        {
            bool trio=CompareSix(source,output,name,root,sample);
            if (!sample && File.Exists(Path.Combine(root,"scan.csv"))) Boundary(root,output);
            if (!trio) return;
            Compare("matched",name,"Standard D32",Path.Combine(source,"standard.png"),
                Path.Combine(source,"d24.png"),Path.Combine(source,"d32.png"));
            File.WriteAllText(Path.Combine(output,"thresholds.json"),
                JsonSerializer.Serialize(new {name,levels=Levels,rows},new JsonSerializerOptions {WriteIndented=true}));
            return;
        }
        if (File.Exists(Path.Combine(source,"standard-d32.json")))
        {
            Dictionary<string,string> Read(string step)
            {
                var data=JsonNode.Parse(File.ReadAllText(Path.Combine(source,step+".json")))!;
                if ((string?)data["step"]!=step) throw new InvalidDataException(step);
                var attachments=File.ReadLines(Path.Combine(source,step+".log"))
                    .Where(line=>line.StartsWith("SIDE_DEPTH_ATTACHMENT ",StringComparison.Ordinal))
                    .Select(line=>line.Split('|')).Where(parts=>parts.Length>=5 && parts[1]==step)
                    .ToLookup(parts=>parts[2],parts=>parts[4]);
                string expected=step.Contains("24") ? "D24_UNorm_S8_UInt" : "D32_SFloat_S8_UInt";
                return data["scenes"]!.AsArray().ToDictionary(scene => (string)scene!["path"]!, scene =>
                {
                    if (scene!["captures"]!.AsArray().Count!=1 ||
                        (step.StartsWith("d") && ((string?)scene["outcome"]!="Completed" || (int)scene["enabledRadialCameras"]!<1)))
                        throw new InvalidDataException(scene["path"]!.ToString());
                    string capture=(string)scene["captures"]!.AsArray().Single()!;
                    if (!attachments[Path.GetFileName(capture)].Distinct().SequenceEqual(new[]{expected}))
                        throw new InvalidDataException($"Unverified {expected} for {capture}");
                    return Path.Combine(source,"captures",step,Path.GetFileName(capture));
                });
            }
            var standard=Read("standard-d32");
            var other=Read("standard-d24");
            var d24=Read("d24-linear");
            var d32=Read("d32-perspective");
            foreach (var (path,file) in standard)
            {
                string id=Path.GetFileNameWithoutExtension(path);
                if (new[]{file,other[path],d24[path],d32[path]}.Select(x=>Path.GetFileName(x)).Distinct().Count()!=1)
                    throw new InvalidDataException(path);
                Compare(id+"-std32","Legacy / "+id,"Standard D32",file,d24[path],d32[path]);
                if (!File.ReadAllBytes(file).SequenceEqual(File.ReadAllBytes(other[path])))
                    Compare(id+"-std24","Legacy / "+id,"Standard D24",other[path],d24[path],d32[path]);
            }
        }
        else
        {
            Compare("matched",name,"Standard",Path.Combine(source,"standard.png"),
                Path.Combine(source,"d24.png"),Path.Combine(source,"d32.png"));
            var parent=Directory.GetParent(Path.TrimEndingDirectorySeparator(Path.GetFullPath(source)));
            if (parent!=null && File.Exists(Path.Combine(parent.FullName,"scan.csv")) &&
                File.Exists(Path.Combine(parent.FullName,"standard-low.png")))
                Boundary(parent.FullName,output);
        }
        if (rows.Count==0) throw new InvalidDataException("No captures");
        File.WriteAllText(Path.Combine(output,"thresholds.json"),
            JsonSerializer.Serialize(new {name,levels=Levels,rows},new JsonSerializerOptions {WriteIndented=true}));

        void Compare(string id,string title,string reference,params string[] files)
        {
            int w=0,h=0;
            var images=files.Select(file =>
            {
                using var bitmap=SKBitmap.Decode(file) ?? throw new InvalidDataException(file);
                if (w==0) (w,h)=(bitmap.Width,bitmap.Height);
                if (bitmap.Width!=w || bitmap.Height!=h) throw new InvalidDataException("Capture dimensions");
                var colors=bitmap.Pixels;
                if (colors.All(x=>x==colors[0])) throw new InvalidDataException("Uniform capture "+file);
                return colors;
            }).ToArray();
            string LabelFor(int i)
            {
                string sidecar=Path.ChangeExtension(files[i],".json");
                string label=i==1?"Log D24":"Log D32";
                if (!File.Exists(sidecar)) return label;
                var data=JsonNode.Parse(File.ReadAllText(sidecar))!;
                return (string?)data["result"] switch
                {
                    "Applied"=>label+" H2", "Fallback"=>"Fallback ("+label+" requested)",
                    _ => "Unverified ("+label+" requested)"
                };
            }
            string first=LabelFor(1),second=LabelFor(2);
            var errors=new[]{new byte[w*h],new byte[w*h]};
            var maxDeltaE00=new double[2];
            var sumDeltaE00=new double[2];
            for (int j=0;j<2;j++)
            for (int i=0;i<w*h;i++)
            {
                var a=images[0][i];
                var b=images[j+1][i];
                if (a.Red==b.Red && a.Green==b.Green && a.Blue==b.Blue) continue;
                double de=DeltaE(ToLab(a),ToLab(b));
                maxDeltaE00[j]=Math.Max(maxDeltaE00[j],de);
                sumDeltaE00[j]+=de;
                errors[j][i]=(byte)(de>=5 ? 4 : de>=2 ? 3 : de>=1 ? 2 : 1);
            }
            int width=3*w,height=h+76;
            var counts=new List<int[]>();
            var frames=new byte[4][];
            using var typeface=SKTypeface.FromFamilyName("Segoe UI");
            using var font=new SKFont(typeface,Math.Min(21,w/17f));
            using var paint=new SKPaint {IsAntialias=true};
            for (int k=0;k<4;k++)
            {
                int[] c=errors.Select(e=>e.Count(x=>x>k)).ToArray();
                counts.Add(c);
                using var bmp=new SKBitmap(width,height,SKColorType.Rgba8888,SKAlphaType.Opaque);
                using var canvas=new SKCanvas(bmp);
                canvas.Clear(new SKColor(18,28,41));
                paint.Color=new SKColor(113,227,211);
                canvas.DrawText($"{title}    /    {k+1} of 4    /    {Levels[k]}    /    pink = difference from standard",12,27,SKTextAlign.Left,font,paint);
                paint.Color=SKColors.White;
                string[] labels=[reference,$"{first}    {c[0]:N0} px   {100d*c[0]/(w*h):0.0000}%",
                    $"{second}    {c[1]:N0} px   {100d*c[1]/(w*h):0.0000}%"];
                for (int j=0;j<3;j++) canvas.DrawText(labels[j],j*w+12,61,SKTextAlign.Left,font,paint);
                var rgb=frames[k]=new byte[width*height*3];
                var bytes=bmp.GetPixelSpan();
                for (int i=0;i<width*76;i++) bytes.Slice(4*i,3).CopyTo(rgb.AsSpan(i*3,3));
                for (int j=0;j<3;j++)
                for (int i=0;i<w*h;i++)
                {
                    int pos=3*((76+i/w)*width+j*w+i%w);
                    var pixel=j>0 && errors[j-1][i]>k ? new SKColor(255,0,154) : images[j][i];
                    rgb[pos]=pixel.Red;
                    rgb[pos+1]=pixel.Green;
                    rgb[pos+2]=pixel.Blue;
                }
            }
            string webp=id+".webp";
            File.WriteAllBytes(Path.Combine(output,webp),VisualCatalog.Animation(width,height,frames));
            var sources=files.Select(path=>new {path,sha256=Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)))}).ToArray();
            var colorDifference=Enumerable.Range(0,2).Select(j=>new {
                compared=j==0?"d24":"d32", maxDeltaE00=maxDeltaE00[j], meanDeltaE00=sumDeltaE00[j]/(w*h),
                levels=counts.Select((c,k)=>new {threshold=Levels[k],pixels=c[j],fraction=(double)c[j]/(w*h)})
            }).ToArray();
            var row=JsonSerializer.SerializeToNode(new {title,reference,webp,sources,w,h,countsD24D32=counts,colorDifference})!.AsObject();
            // Preserve observed per-camera attachment and H2 status, including fallback cameras.
            var metadata=new JsonArray();
            foreach (string path in files)
            {
                string sidecar=Path.ChangeExtension(path,".json");
                metadata.Add(File.Exists(sidecar) ? JsonNode.Parse(File.ReadAllText(sidecar)) : null);
            }
            row["captureMetadata"]=metadata;
            string devicePath=Path.Combine(source,"..","device.txt");
            if (File.Exists(devicePath)) row["device"]=File.ReadAllText(devicePath);
            Console.WriteLine($"{webp} colorDifference {JsonSerializer.Serialize(colorDifference)}");
            if (title.Contains("PaintSplat",StringComparison.OrdinalIgnoreCase) ||
                Path.GetFullPath(source).Split(Path.DirectorySeparatorChar).Contains("PaintSplat",StringComparer.OrdinalIgnoreCase))
            {
                static bool Blue(SKColor c) => c.Blue>c.Red+30 && c.Green>c.Red+20;
                var baseline=images[0].Select(Blue).ToArray();
                object CountBlue(SKColor[] pixels)
                {
                    int total=0, retainedAtStandardPosition=0;
                    for (int i=0;i<pixels.Length;i++)
                    {
                        if (!Blue(pixels[i])) continue;
                        total++;
                        if (baseline[i]) retainedAtStandardPosition++;
                    }
                    return new {total,retainedAtStandardPosition};
                }
                var bluePixels=new {rule="B > R + 30 && G > R + 20",standard=CountBlue(images[0]),
                    d24=CountBlue(images[1]),d32=CountBlue(images[2])};
                row["bluePixels"]=JsonSerializer.SerializeToNode(bluePixels);
                Console.WriteLine($"{webp} bluePixels {JsonSerializer.Serialize(bluePixels)}");
            }
            rows.Add(row);
            Console.WriteLine($"{webp} {JsonSerializer.Serialize(counts)}");
        }
    }

    sealed record Sample(string Mode,bool Brg,double Distance,double Gap,int Overlap,int Ties,int Reversed,
        int FrontWrong,int BackWrong,double Low,double High,string State)
    {
        public double Error => Omni.Verification.DepthErrorMetric.Average(Overlap,FrontWrong,BackWrong);
        public static Sample Read(string line)
        {
            string[] v=line.Split(',');
            double Number(int i)=>double.Parse(v[i],System.Globalization.CultureInfo.InvariantCulture);
            return new(v[0],bool.Parse(v[1]),Number(2),Number(4),int.Parse(v[5]),int.Parse(v[7]),int.Parse(v[8]),
                int.Parse(v[9]),int.Parse(v[10]),Number(12),Number(13),v[14]);
        }
    }

    static double? GridDistance(string root)
    {
        if (Directory.GetParent(root)?.Name!="grid") return null;
        double d=double.Parse(Path.GetFileName(root),System.Globalization.CultureInfo.InvariantCulture);
        if (!(d>0 && double.IsFinite(d))) throw new InvalidDataException("Invalid grid distance");
        return d;
    }

    static void VerifyEffect(string file,JsonNode report,SKBitmap bitmap,string component="effect",bool[]? mask=null)
    {
        using var control=SKBitmap.Decode(Path.ChangeExtension(file,"without-"+component+".png"));
        if (control==null || control.Width!=bitmap.Width || control.Height!=bitmap.Height)
            throw new InvalidDataException("Missing effect control: "+file);
        var original=bitmap.Pixels;
        var comparison=control.Pixels;
        int changed=0;
        for(int i=0;i<original.Length;i++)
        {
            var a=original[i]; var b=comparison[i];
            bool different=Math.Abs(a.Red-b.Red)+Math.Abs(a.Green-b.Green)+Math.Abs(a.Blue-b.Blue)>12;
            if (different) changed++;
            if (mask!=null) mask[i]=different;
        }
        if (changed==0 || changed!=(int)report[component+"Changed"]!)
            throw new InvalidDataException("Inconsistent effect coverage: "+file);
    }

    static void VerifyEarthSurface(string file,JsonNode report,SKBitmap bitmap,bool radial)
    {
        using var control=SKBitmap.Decode(Path.ChangeExtension(file,"without-terrain.png"));
        int w=bitmap.Width,h=bitmap.Height;
        if (control==null || control.Width!=w || control.Height!=h || w<128 || h<128 ||
            (bool)report["radialEnabled"]! != radial || (int)report["selectedTiles"]!<=0 ||
            !string.IsNullOrEmpty((string?)report["terrainFailure"]) ||
            (string?)report["terrainCamera"]!="Main Camera" || (int)report["centerPixels"]! != 128*128)
            throw new InvalidDataException("Missing Earth2 surface evidence: "+file);
        int changed=0;
        for(int y=h/2-64;y<h/2+64;y++)
        for(int x=w/2-64;x<w/2+64;x++)
        {
            var a=bitmap.GetPixel(x,y);
            var b=control.GetPixel(x,y);
            if (Math.Abs(a.Red-b.Red)+Math.Abs(a.Green-b.Green)+Math.Abs(a.Blue-b.Blue)>12) changed++;
        }
        if (changed<128*64 || changed!=(int)report["centerChanged"]!)
            throw new InvalidDataException("Inconsistent Earth2 center coverage: "+file);
        using var distance=SKBitmap.Decode(Path.ChangeExtension(file,"distance.png"));
        if (distance==null || distance.Width!=w || distance.Height!=h || (int)report["distanceInRange"]! != 128*128)
            throw new InvalidDataException("Missing Earth2 distance check: "+file);
        for(int y=h/2-64;y<h/2+64;y++)
        for(int x=w/2-64;x<w/2+64;x++)
        {
            var c=distance.GetPixel(x,y);
            if (c.Green<=c.Red+32 || c.Green<=c.Blue+32)
                throw new InvalidDataException("Earth2 distance outside the diagnostic band: "+file);
        }
    }

    static bool CompareSix(string source,string output,string name,string root,bool sample)
    {
        string[] modes = SixModes;
        string[] labels = ["Standard D16","Standard D24","Standard D32","H2 D16","H2 D24","H2 D32"];
        var states = new string[6];
        var images = new SKColor[6][];
        var reports = new JsonNode?[6];
        string device = sample ? "" : File.ReadAllText(Path.Combine(root,"device.txt"));
        string folder = root;
        if (!sample && Path.GetFileName(root) is "E05" or "E01") folder=Directory.GetParent(root)!.FullName;
        if (!sample && Directory.GetParent(root)?.Name=="grid") folder=Directory.GetParent(root)!.Parent!.FullName;
        if (!sample && (!device.Contains(" H2=True ") || !File.Exists(Path.Combine(folder,"completed.txt"))))
            throw new InvalidDataException("Incomplete six-mode recording");
        var formats = sample ? null : DepthReachReport.ReadFormats(folder,device.Contains(" BRG=True "));
        var attachments = sample ? null : File.ReadAllLines(Path.Combine(folder,"formats.csv"));
        string? setup = null;
        string?[] saturnCameras=new string?[2];
        var saturnMasks=new Dictionary<string,bool[][]>();
        int w=0,h=0;
        for (int i=0;i<6;i++)
        {
            string mode=modes[i], file=Path.Combine(source, mode+".png");
            JsonNode? report=null;
            if (sample)
            {
                report=JsonNode.Parse(File.ReadAllText(Path.Combine(source,mode+".json")))!;
                string expected=(i%3) switch { 0=>"D16_UNorm", 1=>"D24_UNorm_S8_UInt", _=>"D32_SFloat_S8_UInt" };
                string scene=string.Join("|",new[]{"scene","device","gpu","stackCount","position","rotation"}.Select(k=>report[k]!.ToJsonString()));
                scene+="|"+(string?)report["effect"];
                bool planet=(string?)report["scene"] is "Assets/Omni/Demos/EarthToMoon/EarthToMoon.unity" or "Assets/Omni/Demos/Moon/Moon.unity" or "Assets/Omni/Demos/SolarSystem/SolarSystem.unity";
                if (planet)
                {
                    if (!File.Exists(Path.Combine(root,"..","completed.txt")) || string.IsNullOrEmpty((string?)report["logicalPose"]))
                        throw new InvalidDataException("Incomplete planet recording: "+source);
                    scene+="|"+(string)report["logicalPose"]!+"|"+(bool)report["cloudVolume"]!;
                }
                if (planet || (string?)report["scene"]=="Assets/Omni/Demos/Earth2/Earth2.unity")
                {
                    if ((string?)report["scene"]=="Assets/Omni/Demos/SolarSystem/SolarSystem.unity")
                    {
                        string camera=report["unityNear"]!.ToJsonString()+"|"+report["physicalCamera"]!.ToJsonString();
                        saturnCameras[i/3] ??= camera;
                        if (saturnCameras[i/3]!=camera || !((double)report["unityNear"]!>0 && (double)report["unityNear"]!<(double)report["unityFar"]!))
                            throw new InvalidDataException("Different Saturn camera within a depth family: "+mode);
                        if (i>=3 && (string?)report["result"]=="Applied")
                        {
                            var packet=report["views"]!.AsArray().Single(v=>(string?)v!["role"]=="Base")!;
                            var range=packet["range"]!;
                            var (tag,intervals)=i switch {3=>(-3,65534),4=>(-1,16777214),_=>(-2,1056964608)};
                            double span=Math.Log2((double)report["logicalFar"]!/(double)report["logicalNear"]!);
                            if (!(bool)packet["packet"]! || (double)range["z"]! != tag || (double)range["w"]!<=0 ||
                                !(span>0 && double.IsFinite(span)) || Math.Abs((double)range["y"]!*intervals/span-1)>1e-6)
                                throw new InvalidDataException("Saturn depth range mismatch: "+mode);
                        }
                    }
                    else scene+="|"+report["unityNear"]!.ToJsonString();
                    scene+="|"+string.Join("|",new[]{"unityFar","logicalNear","logicalFar","physicalClip"}.Select(k=>report[k]!.ToJsonString()));
                    if (report["views"]!.AsArray().FirstOrDefault() is JsonNode view)
                        scene+="|"+string.Join("|",new[]{"e00","e01","e02","e10","e11","e12"}.Select(k=>view["projection"]![k]!.ToJsonString()));
                }
                setup ??= scene;
                if (scene!=setup || (string?)report["requested"]!=mode || (string?)report["requestedFormat"]!=expected)
                    throw new InvalidDataException("Different capture setup: "+mode);
                string outcome=(string)report["result"]!;
                if (outcome=="Unavailable" || outcome=="Fallback")
                {
                    states[i]=outcome+" / "+(string?)report["reason"];
                }
                else
                {
                    var views=report["views"]!.AsArray();
                    if (outcome!=(i<3?"Standard":"Applied") || views.Count==0 ||
                        new[]{"selectedFormat","selectedTexture","targetFormat"}.Any(k=>(string?)report[k]!=expected) ||
                        views.Any(v=>(string?)v!["attachment"]!=expected || (int)v["records"]!<1) ||
                        (i<3 ? views.Any(v=>(string?)v!["status"]!="NoH2") :
                            !views.Any(v=>(string?)v!["role"]=="Base" && (string?)v["status"]=="H2-"+mode.ToUpperInvariant())))
                        throw new InvalidDataException("Unverified capture: "+mode);
                    states[i]="Matched";
                }
            }
            else states[i]=formats![mode];
            if (states[i]=="Matched")
            {
                if (!sample && File.Exists(Path.Combine(root,mode+".txt")) && !File.Exists(file))
                    states[i]=File.ReadAllText(Path.Combine(root,mode+".txt")).Trim();
                else if (!sample && File.Exists(Path.Combine(root,mode+"-coverage.txt")))
                    states[i]="InsufficientCoverage";
                else
                {
                    using var bitmap=SKBitmap.Decode(file) ?? throw new InvalidDataException(file);
                    if ((string?)report?["scene"]=="Assets/Omni/Demos/SolarSystem/SolarSystem.unity" &&
                        ((string?)report["effect"]!="SaturnRing" || (bool)report["radialEnabled"]! != (i>=3)))
                        throw new InvalidDataException("Missing Saturn ring evidence: "+file);
                    if ((string?)report?["scene"]=="Assets/Omni/Demos/SolarSystem/SolarSystem.unity")
                    {
                        foreach (var component in new[]{"body","effect"})
                        {
                            if (!saturnMasks.TryGetValue(component,out var masks)) saturnMasks[component]=masks=new bool[6][];
                            masks[i]=new bool[bitmap.Width*bitmap.Height];
                            VerifyEffect(file,report,bitmap,component,masks[i]);
                        }
                    }
                    else if (!string.IsNullOrEmpty((string?)report?["effect"])) VerifyEffect(file,report!,bitmap);
                    if ((string?)report?["scene"] is "Assets/Omni/Demos/EarthToMoon/EarthToMoon.unity" or "Assets/Omni/Demos/Moon/Moon.unity")
                    {
                        bool moon=(string?)report["scene"]=="Assets/Omni/Demos/Moon/Moon.unity";
                        if ((string?)report["effect"]!=(moon ? "" : "Atmosphere") || (int)report["atmospherePasses"]! != (moon ? 0 : 1) ||
                            (int)report["drawnCells"]!<=0 || (int)report["usedSlots"]!<=0 || !string.IsNullOrEmpty((string?)report["terrainFailure"]) ||
                            (bool)report["radialEnabled"]! != (i>=3))
                            throw new InvalidDataException("Missing planet evidence: "+file);
                        VerifyEffect(file,report,bitmap,"terrain");
                    }
                    if ((string?)report?["scene"]=="Assets/Omni/Demos/Earth2/Earth2.unity")
                        VerifyEarthSurface(file,report,bitmap,i>=3);
                    if (w==0) (w,h)=(bitmap.Width,bitmap.Height);
                    if (bitmap.Width!=w || bitmap.Height!=h) throw new InvalidDataException("Different six-mode dimensions");
                    images[i]=bitmap.Pixels;
                    if (images[i].All(p=>p==images[i][0])) throw new InvalidDataException("Uniform capture "+file);
                }
            }
            reports[i]=report;
        }
        if (w==0) throw new InvalidDataException("No verified images");
        if (!sample && File.Exists(Path.Combine(root,"scan.csv")))
        {
            var rows=File.ReadLines(Path.Combine(root,"scan.csv")).Skip(1).Select(v=>v.Split(',')).ToArray();
            if (GridDistance(root) is double distance)
            {
                // AtDistance stores the standard transform in Unity float coordinates.
                foreach (var row in rows)
                    if (row.Length!=15 || !modes.Contains(row[0]) ||
                        double.Parse(row[2],System.Globalization.CultureInfo.InvariantCulture) !=
                            (row[0].StartsWith("standard",StringComparison.Ordinal) ? (double)(float)distance : distance))
                        throw new InvalidDataException("Different grid distance: "+root);
            }
            var captured=rows.GroupBy(c=>c[0]).ToDictionary(g=>g.Key,g=>g.Skip(1).FirstOrDefault());
            double? request=null;
            for (int j=0;j<6;j++)
            {
                if (images[j]==null) continue;
                if (!captured.TryGetValue(modes[j],out var row) || row==null || row.Length!=15)
                    throw new InvalidDataException("Missing matched sample: "+modes[j]);
                double value=double.Parse(row[3],System.Globalization.CultureInfo.InvariantCulture);
                if (!(value>0 && double.IsFinite(value)) || request.HasValue && request.Value!=value)
                    throw new InvalidDataException("Different requested gaps");
                request=value;
                if (row[14]=="ClearCodeLimit") states[j]="ClearCodeLimit";
            }
        }
        return RenderSix(source,output,name,modes,labels,states,images,reports,device,attachments,saturnMasks,w,h);
    }

    internal static void WebLargeWorld(string log,string output)
    {
        if (!H2WebBrowser.Verify(log) || !H2WebBrowser.VerifyLargeWorld(log))
            throw new InvalidDataException("Incomplete WebGPU measurement");
        var lines=log.Split('\n');
        string[] modes=["standard16","standard24","standard","d16","d24","d32"];
        string[] labels=["Standard D16","Standard D24","Standard D32","H2 D16","H2 D24","H2 D32"];
        string device=lines.Single(l=>l.Contains("H2_WEB_DEVICE ")).Split("H2_WEB_DEVICE ")[1].Trim();
        var attachments=lines.Where(l=>l.Contains("H2_WEB_LW_RESULT ")).ToArray();
        foreach (int view in new[]{2,3})
        {
            string order=view==2 ? "FrontFirst" : "BackFirst";
            string folder=Path.Combine(output,order);
            var images=new SKColor[6][];
            Directory.CreateDirectory(folder);
            for(int i=0;i<6;i++)
            {
                string format=(i%3) switch {0=>"D16_UNorm",1=>"D24_UNorm_S8_UInt",_=>"D32_SFloat_S8_UInt"};
                string id=$"H2_WEB_LW_PNG radial={i>=3} requested={format} view={view} ";
                var encoded=new System.Text.StringBuilder();
                int length=0;
                foreach(string line in lines.Where(l=>l.Contains(id)))
                {
                    var m=System.Text.RegularExpressions.Regex.Match(line,@"offset=(\d+) size=(\d+) data=([A-Za-z0-9+/=]+)");
                    if (!m.Success || int.Parse(m.Groups[1].Value)!=encoded.Length)
                        throw new InvalidDataException("Missing or reordered PNG chunk "+id);
                    int size=int.Parse(m.Groups[2].Value);
                    if (size<=0 || size>16_000_000 || length!=0 && size!=length)
                        throw new InvalidDataException("Invalid PNG size "+id);
                    length=size;
                    encoded.Append(m.Groups[3].Value);
                }
                if (length==0 || encoded.Length!=length) throw new InvalidDataException("Incomplete PNG "+id);
                byte[] png=Convert.FromBase64String(encoded.ToString());
                using var bitmap=SKBitmap.Decode(png);
                if (bitmap==null || bitmap.Width!=1280 || bitmap.Height!=720)
                    throw new InvalidDataException("Invalid WebGPU capture "+id);
                images[i]=bitmap.Pixels;
                if (images[i].All(pixel=>pixel==images[i][0])) throw new InvalidDataException("Empty WebGPU capture "+id);
                File.WriteAllBytes(Path.Combine(folder,modes[i]+".png"),png);
            }
            RenderSix(folder,folder,"WebGPU LargeWorld 50 km / 50.78125 mm / "+order,modes,labels,
                Enumerable.Repeat("Matched",6).ToArray(),images,new JsonNode?[6],device,attachments,new(),1280,720);
        }
    }

    static bool RenderSix(string source,string output,string name,string[] modes,string[] labels,string[] states,
        SKColor[][] images,JsonNode?[] reports,string device,string[]? attachments,
        Dictionary<string,bool[][]> saturnMasks,int w,int h)
    {
        var metadata=modes.Select((mode,i)=>
        {
            string file=Path.Combine(source,mode+".png");
            return new { mode, state=states[i], report=reports[i], file,
                sha256=File.Exists(file)?Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(file))):null };
        }).ToArray();
        var errors=new byte[3][];
        var pairs=new List<object>();
        for (int j=0;j<3;j++)
        {
            if (images[j]==null || images[j+3]==null) continue;
            var e=errors[j]=new byte[w*h];
            double max=0,sum=0;
            for(int i=0;i<e.Length;i++)
            {
                var a=images[j][i]; var b=images[j+3][i];
                if(a.Red==b.Red && a.Green==b.Green && a.Blue==b.Blue) continue;
                double de=DeltaE(ToLab(a),ToLab(b));
                max=Math.Max(max,de); sum+=de;
                e[i]=(byte)(de>=5?4:de>=2?3:de>=1?2:1);
            }
            var regions=new List<object>();
            foreach (var (component,masks) in saturnMasks)
            {
                int union=0,both=0;
                var counts=new int[Levels.Length];
                for (int i=0;i<e.Length;i++)
                {
                    if (!masks[j][i] && !masks[j+3][i]) continue;
                    union++;
                    if (masks[j][i] && masks[j+3][i]) both++;
                    for (int k=0;k<e[i];k++) counts[k]++;
                }
                regions.Add(new {part=component=="body"?"body":"ring",union,both,counts});
            }
            pairs.Add(new {reference=modes[j],compared=modes[j+3],maxDeltaE00=max,meanDeltaE00=sum/(w*h),regions,
                thresholds=Levels.Select((threshold,k)=>new {threshold,pixels=e.Count(x=>x>k),fraction=(double)e.Count(x=>x>k)/e.Length}).ToArray()});
        }
        int width=3*w,height=2*h+128;
        var frames=new byte[4][];
        using var face=SKTypeface.FromFamilyName("Yu Gothic UI",SKFontStyle.Bold);
        using var paint=new SKPaint {IsAntialias=true};
        for(int k=0;k<4;k++)
        {
            using var bmp=new SKBitmap(width,height,SKColorType.Rgba8888,SKAlphaType.Opaque);
            using var canvas=new SKCanvas(bmp);
            canvas.Clear(new SKColor(18,28,41));
            void Label(string title,int x,int y,int size,int available,SKColor color)
            {
                using var font=new SKFont(face,size);
                float measured=font.MeasureText(title);
                if(measured>available) font.Size*=available/measured;
                paint.Color=color;
                canvas.DrawText(title,x,y,SKTextAlign.Left,font,paint);
            }
            Label($"{name}    /    {k+1} of 4    /    {Levels[k]}    /    Pink = difference from standard at the same bit depth",16,33,26,width-32,new SKColor(113,227,211));
            for(int j=0;j<6;j++)
            {
                int x=j%3*w,y=j<3?84:h+128;
                string status=states[j]=="Matched"?"":states[j];
                if(j>=3 && images[j]!=null)
                    status+=(status.Length>0?"    ":"")+(errors[j-3]==null?"No standard reference":$"{errors[j-3].Count(v=>v>k):N0} px   {(double)errors[j-3].Count(v=>v>k)/(w*h):P4}");
                Label(labels[j]+"    "+status,x+16,y-13,23,w-32,SKColors.White);
                if(images[j]==null) Label("No verified capture",x+24,y+h/2,28,w-48,new SKColor(255,202,107));
            }
            var rgb=frames[k]=new byte[3*width*height];
            var span=bmp.GetPixelSpan();
            for(int p=0;p<width*height;p++) span.Slice(4*p,3).CopyTo(rgb.AsSpan(p*3,3));
            for(int j=0;j<6;j++)
            {
                if(images[j]==null) continue;
                int x=j%3*w,y=j<3?84:h+128;
                for(int i=0;i<w*h;i++)
                {
                    var c=j>=3 && errors[j-3]!=null && errors[j-3][i]>k ? new SKColor(255,0,154) : images[j][i];
                    int p=3*((y+i/w)*width+x+i%w);
                    rgb[p]=c.Red; rgb[p+1]=c.Green; rgb[p+2]=c.Blue;
                }
            }
        }
        string webp="matched-six.webp";
        File.WriteAllBytes(Path.Combine(output,webp),VisualCatalog.Animation(width,height,frames));
        File.WriteAllText(Path.Combine(output,"thresholds-six.json"),JsonSerializer.Serialize(
            new {name,webp,w,h,device,attachments,levels=Levels,metadata,pairs},new JsonSerializerOptions{WriteIndented=true}));
        Console.WriteLine($"{webp} / {pairs.Count} verified pairs");
        return images[2]!=null && images[4]!=null && images[5]!=null;
    }

    static void Boundary(string root,string output,bool verifyOnly=false)
    {
        string devicePath=Path.Combine(root,"device.txt");
        string device=File.Exists(devicePath) ? File.ReadAllText(devicePath) : "";
        var metric=System.Text.RegularExpressions.Regex.Match(device,@"(?:^|\s)metric=(E25|E05|E01)-v2(-six)?(?:\s|$)");
        if (!metric.Success)
        {
            if (verifyOnly || File.Exists(Path.Combine(root,"standard-low-reverse.png")))
                throw new InvalidDataException("Boundary measurement version missing");
            Console.WriteLine("Legacy ordered-rate scan excluded from average-error boundaries.");
            return;
        }
        string code=metric.Groups[1].Value;
        bool six=metric.Groups[2].Success;
        string[] modes=six ? SixModes : ["standard","d24","d32"];
        string[] titles=six ? ["標準  D16","標準  D24","標準  D32","対数  D16","対数  D24","対数  D32"] : ["標準  D32","対数  D24","対数  D32"];
        var formats=new Dictionary<string,string[]>();
        if (six)
        {
            string folder=Path.GetFileName(root) is "E05" or "E01" ? Directory.GetParent(root)!.FullName : root;
            if (Directory.GetParent(root)?.Name=="grid") folder=Directory.GetParent(root)!.Parent!.FullName;
            string[] f=File.ReadAllLines(Path.Combine(folder,"formats.csv"));
            if (f.Length<2 || f[0]!="mode,brg,requested,selected,texture,target,active,rangeTag,rangeStep,state")
                throw new InvalidDataException("Unknown formats.csv schema");
            foreach (string line in f.Skip(1))
            {
                string[] value=line.Split(',');
                if (value.Length!=10 || !modes.Contains(value[0]) || !formats.TryAdd(value[0],value))
                    throw new InvalidDataException("Invalid formats.csv record");
                string expected=value[0] is "standard16" or "d16" ? "D16_UNorm" :
                    value[0] is "standard24" or "d24" ? "D24_UNorm_S8_UInt" : "D32_SFloat_S8_UInt";
                if (value[2]!=expected) throw new InvalidDataException("Unexpected requested format: "+value[0]);
                if (value[9]=="Matched")
                {
                    double tag=double.Parse(value[7],System.Globalization.CultureInfo.InvariantCulture);
                    double step=double.Parse(value[8],System.Globalization.CultureInfo.InvariantCulture);
                    int wanted=value[0] switch { "d16"=>-3, "d24"=>-1, "d32"=>-2, _=>0 };
                    if (value[3]!=expected || value[4]!=expected || value[5]!=expected || value[6]!=expected ||
                        !double.IsFinite(tag) || !double.IsFinite(step) ||
                        (wanted==0 ? tag<0 : tag!=wanted || step<=0))
                        throw new InvalidDataException("Inconsistent matched format: "+value[0]);
                }
            }
        }
        int percent=int.Parse(code[1..]);
        double target=percent/100d;
        string[] lines=File.ReadAllLines(Path.Combine(root,"scan.csv"));
        if (lines[0].Split(',').Length!=15 || !lines[0].StartsWith("mode,brg,distanceM,requestedGapM,actualGapM,overlap,ordered,ties,reversed,frontFirstWrong,backFirstWrong,")
            || !lines[0].EndsWith(",loM,hiM,state"))
            throw new InvalidDataException("Unknown scan.csv schema");
        var samples=lines.Skip(1).Select(Sample.Read).ToLookup(s=>s.Mode);
        double? gridDistance=six ? GridDistance(root) : null;
        var cells=new List<(Sample? data,SKColor[][]? panels)>();
        var statuses=new List<string>();
        const int w=1280,h=720;
        int left=w,top=h,right=-1,bottom=-1;
        SKColor[] ReadPixels(string file)
        {
            using var image=SKBitmap.Decode(file) ?? throw new InvalidDataException(file);
            if (image.Width!=w || image.Height!=h) throw new InvalidDataException(file);
            return image.Pixels;
        }
        foreach (string mode in modes)
        {
            var last=samples[mode].LastOrDefault();
            string reason=last?.State ?? "記録なし";
            if (six && !formats.TryGetValue(mode,out _)) reason="形式記録なし";
            else if (six && formats[mode][9]!="Matched") reason=formats[mode][9];
            if (six && (last==null || reason!=last.State || last.State=="ClearCodeLimit" ||
                !(last.State.StartsWith("Bracketed") || last.State.StartsWith("FloatInputLimit"))))
            {
                statuses.Add(reason);
                cells.Add((null,null)); cells.Add((null,null));
                continue;
            }
            if (last==null) throw new InvalidDataException($"Missing {mode} scan");
            statuses.Add(last.State);
            if (!(last.State.StartsWith("Bracketed") || last.State.StartsWith("FloatInputLimit")) ||
                !(last.Low>=0 && last.High>last.Low && double.IsFinite(last.High)))
                throw new InvalidDataException($"Incomplete {mode} scan");
            foreach (bool low in new[]{true,false})
            {
                // The low endpoint may have been sampled before any upper bound existed.
                var row=samples[mode].Last(s=>s.Gap==(low ? last.Low : last.High))
                    with { Low=last.Low, High=last.High, State=last.State };
                if (row.Overlap<=0 || !double.IsFinite(row.Distance) || row.Distance<=0 ||
                    (!gridDistance.HasValue && cells.Any(c=>c.data!=null && c.data.Distance!=row.Distance)))
                    throw new InvalidDataException($"Inconsistent {mode} sample");
                string file=Path.Combine(root,mode+(low ? "-low" : "-high"));
                var a=ReadPixels(file+"-front.png");
                var b=ReadPixels(file+"-reverse.png");
                var depth=ReadPixels(file+"-depth.png");
                var map=new SKColor[w*h];
                int overlap=0,front=0,back=0,ties=0,reversed=0;
                // Only the measured intersection of the two single-plate silhouettes is comparable.
                for (int i=0;i<map.Length;i++)
                {
                    map[i]=new SKColor(119,128,141);
                    var d=depth[i];
                    if (d.Red==0 && d.Green==0 && d.Blue==0)
                    {
                        depth[i]=SKColors.Black;
                        continue;
                    }
                    if (d.Red==255 && d.Green==255 && d.Blue==0) ties++;
                    else if (d.Red==255 && d.Green==0 && d.Blue==0) reversed++;
                    else if (d.Red!=0 || d.Green!=255 || d.Blue!=0) throw new InvalidDataException(file+" depth palette");
                    if (Math.Abs(a[i].Blue-a[i].Red)<=10 || Math.Abs(b[i].Blue-b[i].Red)<=10)
                        throw new InvalidDataException(file+" unclassified overlap pixel");
                    int fa=a[i].Blue>a[i].Red ? 1 : 0, fb=b[i].Blue>b[i].Red ? 1 : 0;
                    front+=fa;
                    back+=fb;
                    overlap++;
                    map[i]=(fa+fb) switch {0=>new SKColor(33,182,110),1=>new SKColor(255,205,48),_=>new SKColor(243,65,64)};
                    left=Math.Min(left,i%w); right=Math.Max(right,i%w);
                    top=Math.Min(top,i/w); bottom=Math.Max(bottom,i/w);
                }
                if ((overlap,front,back,ties,reversed)!=(row.Overlap,row.FrontWrong,row.BackWrong,row.Ties,row.Reversed))
                    throw new InvalidDataException("CSV and map disagree: "+file);
                cells.Add((row,[map,a,b,depth]));
            }
        }
        if (right<left || bottom<top) { left=top=0; right=bottom=0; }
        int cw=right-left+1,ch=bottom-top+1;
        int scale=Math.Max(2,Math.Min(508/cw,268/ch));
        int col=Math.Max(552,cw*scale+44),block=Math.Max(460,ch*scale+192);
        string[] names=ViewNames;
        string[] legends=["平均誤表示マップ    緑 0%    黄 50%    赤 100%    灰 判定対象外",
            "描画順 A    手前の赤い板を先に描画。重複領域の青い画素が誤表示。",
            "描画順 B    奥の青い板を先に描画。重複領域の青い画素が誤表示。",
            "深度比較    緑 正常    黄 同値    赤 逆転    黒 判定対象外",
            "深度同値マップ    黄 同値    紺 同値以外    黒 判定対象外",
            "深度逆転マップ    赤 逆転    紺 逆転以外    黒 判定対象外"];
        for (int panel=0;panel<names.Length;panel++) Render(panel);
        var summary=new {metric=code+"-v2"+(six?"-six":""),target,device,scale,left,top,cw,ch,
            modes=modes.Select((mode,i)=>new {mode,status=statuses[i],format=formats.GetValueOrDefault(mode)}),
            cells=cells.Select((cell,index)=>new {mode=modes[index/2],bound=index%2==0?"low":"high",sample=cell.data})};
        string summaryFile=Path.Combine(output,"boundary.json");
        if (verifyOnly)
        {
            if (!JsonNode.DeepEquals(JsonNode.Parse(File.ReadAllText(summaryFile)),JsonSerializer.SerializeToNode(summary)))
                throw new InvalidDataException("Boundary summary disagrees with scan.csv: "+summaryFile);
        }
        else File.WriteAllText(summaryFile,JsonSerializer.Serialize(summary,new JsonSerializerOptions { WriteIndented=true }));

        void Render(int panel)
        {
            int groupHeight=2*block+100;
            if (verifyOnly)
            {
                string path=Path.Combine(output,names[panel]+".webp");
                byte[] saved=File.ReadAllBytes(path);
                using var observed=SKBitmap.Decode(saved);
                if (observed==null || !saved.AsSpan(12,4).SequenceEqual("VP8L"u8) ||
                    observed.Width!=3*col || observed.Height!=144+groupHeight*(six?2:1))
                    throw new InvalidDataException("Invalid boundary image: "+path);
                var pixels=observed.Pixels;
                for (int j=0;j<cells.Count;j++)
                {
                    if (cells[j].panels is not { } panels) continue;
                    int x=j/2%3*col+12+(col-24-cw*scale)/2,y=196+j/6*groupHeight+(j%2)*block+158;
                    for (int r=0;r<ch*scale;r++)
                    for (int c=0;c<cw*scale;c++)
                    {
                        var color=panels[Math.Min(panel,3)][(top+r/scale)*w+left+c/scale];
                        if (pixels[(y+r)*observed.Width+x+c]!=PanelColor(panel,color))
                            throw new InvalidDataException($"Boundary pixels disagree: {path} cell {j} ({c},{r})");
                    }
                }
                return;
            }
            using var bitmap=new SKBitmap(col*3,144+groupHeight*(six?2:1),SKColorType.Rgba8888,SKAlphaType.Opaque);
            using var canvas=new SKCanvas(bitmap);
            using var face=SKTypeface.FromFamilyName("Yu Gothic UI",SKFontStyle.Bold);
            if (!face.ContainsGlyph('標')) throw new InvalidOperationException("Japanese font required for boundary.webp");
            using var paint=new SKPaint {IsAntialias=true};
            var white=new SKColor(240,246,254);
            var muted=new SKColor(176,196,219);
            var green=new SKColor(105,230,204);
            var yellow=new SKColor(255,202,107);
            void Label(string text,int x,int y,int size,SKColor color,int maxWidth)
            {
                using var font=new SKFont(face,size);
                float width=font.MeasureText(text);
                if (width>maxWidth) font.Size*=maxWidth/width;
                paint.Color=color;
                canvas.DrawText(text,x,y,SKTextAlign.Left,font,paint);
            }
            canvas.Clear(new SKColor(13,23,36));
            double? distance=gridDistance ?? cells.FirstOrDefault(c=>c.data!=null).data?.Distance;
            Label($"LargeWorld    /    指定距離 {(distance.HasValue ? distance.Value.ToString("G9")+" m" : "未測定")}    /    {code}    平均誤表示率 {percent}% の探索区間",24,48,36,white,col*3-48);
            Label($"{legends[panel]}     ｜     最近傍 {scale} 倍",24,85,23,muted,col*3-48);
            for (int j=0;j<modes.Length;j++)
            {
                int x=(j%3)*col+12, yOffset=(j/3)*groupHeight;
                var lo=cells[2*j].data;
                var hi=cells[2*j+1].data;
                if (lo==null || hi==null)
                {
                    Label(titles[j],x+10,136+yOffset,31,green,col-44);
                    Label("境界なし: "+statuses[j],x+10,174+yOffset,25,yellow,col-44);
                    continue;
                }
                bool hit=lo.Error==target || hi.Error==target;
                string status=hit ? $"{percent}% を観測" :
                    lo.Error>target && hi.Error<target ? $"{percent}% を挟む" : $"{percent}% を挟まず";
                string note=samples[modes[j]].Last().State;
                if (note.Contains("NonMonotonic")) status+="・非単調";
                string backend=lo.Brg?"BRG":"Renderer";
                string h2=modes[j].StartsWith("standard",StringComparison.Ordinal)?"":device.Contains("H2=True")?"  H2":device.Contains("H2=False")?"  従来":"";
                Label($"{titles[j]}{h2}    /    {backend}",x+10,136+yOffset,31,green,col-44);
                Label($"{status}    幅 {(hi.Gap-lo.Gap)*1000:0.##########} mm",x+10,174+yOffset,25,yellow,col-44);
                for (int k=0;k<2;k++)
                {
                    int y=196+yOffset+k*block;
                    var (row,panels)=cells[2*j+k];
                    if (row==null || panels==null) throw new InvalidDataException("Missing boundary endpoint");
                    double rate=100d/row.Overlap;
                    paint.Color=new SKColor(26,42,61);
                    canvas.DrawRect(x,y,col-24,block-12,paint);
                    Label($"{(k==0?"下限":"上限")}   {row.Gap*1000:0.##########} mm",x+16,y+37,30,white,col-56);
                    Label($"平均誤表示率 {100*row.Error:0.000}%    重複 {row.Overlap:N0} px",x+16,y+76,27,yellow,col-56);
                    Label($"手前先 A {rate*row.FrontWrong:0.000}%     奥先 B {rate*row.BackWrong:0.000}%",x+16,y+109,23,white,col-56);
                    Label($"深度同値 {rate*row.Ties:0.000}%     深度逆転 {rate*row.Reversed:0.000}%",x+16,y+141,23,muted,col-56);
                    using var crop=new SKBitmap(cw,ch,SKColorType.Rgba8888,SKAlphaType.Opaque);
                    for (int r=0;r<ch;r++)
                    for (int c=0;c<cw;c++)
                    {
                        var color=panels[Math.Min(panel,3)][(top+r)*w+left+c];
                        crop.SetPixel(c,r,PanelColor(panel,color));
                    }
                    using var image=SKImage.FromBitmap(crop);
                    canvas.DrawImage(image,SKRect.Create(x+(col-24-cw*scale)/2,y+158,cw*scale,ch*scale),
                        new SKSamplingOptions(SKFilterMode.Nearest,SKMipmapMode.None));
                }
            }
            Label("平均誤表示率は重複領域での A と B の誤表示率の平均です。幅は実測した板の隙間の上限と下限の差です。",24,bitmap.Height-16,22,muted,col*3-48);
            using var encoded=bitmap.Encode(SKEncodedImageFormat.Webp,100);
            byte[] bytes=encoded.ToArray();
            using var decoded=SKBitmap.Decode(bytes);
            if (!bytes.AsSpan(12,4).SequenceEqual("VP8L"u8) || decoded.Width!=bitmap.Width ||
                decoded.Height!=bitmap.Height || !bitmap.Pixels.SequenceEqual(decoded.Pixels))
                throw new InvalidDataException("boundary.webp lossless verification");
            string file=names[panel]+".webp";
            File.WriteAllBytes(Path.Combine(output,file),bytes);
            Console.WriteLine($"{file} crop={left},{top} {cw}x{ch} scale={scale}");
        }
    }

    static SKColor PanelColor(int panel,SKColor color) =>
        panel>=4 && color!=SKColors.Black && color!=(panel==4?SKColors.Yellow:SKColors.Red)
            ? new SKColor(35,57,81) : color;

    // Same sRGB D65 reference as AxisTests/ComparisonImageMetrics, with SKColor channels.
    static readonly double[] s_Linear=BuildSrgbTable();
    private static double[] BuildSrgbTable()
    {
        var table = new double[256];
        for (int i = 0; i < table.Length; i++)
        {
            double channel = i / 255.0;
            table[i] = channel <= 0.04045 ? channel / 12.92 : Math.Pow((channel + 0.055) / 1.055, 2.4);
        }
        return table;
    }

    private static (double L, double A, double B) ToLab(SKColor pixel)
    {
        double r = s_Linear[pixel.Red], g = s_Linear[pixel.Green], b = s_Linear[pixel.Blue];
        double x = LabCurve((0.4124564 * r + 0.3575761 * g + 0.1804375 * b) / 0.95047);
        double y = LabCurve(0.2126729 * r + 0.7151522 * g + 0.0721750 * b);
        double z = LabCurve((0.0193339 * r + 0.1191920 * g + 0.9503041 * b) / 1.08883);
        return (116 * y - 16, 500 * (x - y), 200 * (y - z));
    }

    private static double LabCurve(double x)
    {
        const double delta = 6.0 / 29.0;
        return x > delta * delta * delta ? Math.Pow(x, 1.0 / 3.0) : x / (3 * delta * delta) + 4.0 / 29.0;
    }

    // Sharma, Wu and Dalal, The CIEDE2000 Color-Difference Formula: Implementation Notes.
    private static double DeltaE((double L, double A, double B) first, (double L, double A, double B) second)
    {
        double chroma = (Chroma(first.A, first.B) + Chroma(second.A, second.B)) / 2;
        double g = 0.5 * (1 - ChromaCorrection(chroma));
        double a1 = (1 + g) * first.A, a2 = (1 + g) * second.A;
        double c1 = Chroma(a1, first.B), c2 = Chroma(a2, second.B);
        double h1 = Hue(a1, first.B), h2 = Hue(a2, second.B);
        double hueDiff = h2 - h1;
        double hueMean = (h1 + h2) / 2;
        if (c1 == 0 || c2 == 0)
        {
            hueDiff = 0;
            hueMean = h1 + h2;
        }
        else if (Math.Abs(hueDiff) > 180)
        {
            hueDiff += hueDiff > 0 ? -360 : 360;
            hueMean += hueMean < 180 ? 180 : -180;
        }

        double meanDistanceFrom50 = (first.L + second.L) / 2 - 50;
        double meanChroma = (c1 + c2) / 2;
        double t = 1 - 0.17 * Cos(hueMean - 30) + 0.24 * Cos(2 * hueMean) +
            0.32 * Cos(3 * hueMean + 6) - 0.20 * Cos(4 * hueMean - 63);
        double rotation = -2 * ChromaCorrection(meanChroma) *
            Sin(60 * Math.Exp(-Square((hueMean - 275) / 25)));
        double lightness = (second.L - first.L) /
            (1 + 0.015 * Square(meanDistanceFrom50) / Math.Sqrt(20 + Square(meanDistanceFrom50)));
        double saturation = (c2 - c1) / (1 + 0.045 * meanChroma);
        double hue = 2 * Math.Sqrt(c1 * c2) * Sin(hueDiff / 2) / (1 + 0.015 * meanChroma * t);
        return Math.Sqrt(Math.Max(0, Square(lightness) + Square(saturation) + Square(hue) + rotation * saturation * hue));
    }

    private static double Square(double value) => value * value;
    private static double Chroma(double a, double b) => Math.Sqrt(Square(a) + Square(b));
    private static double ChromaCorrection(double chroma)
    {
        double power = Math.Pow(chroma, 7);
        return Math.Sqrt(power / (power + 6103515625.0)); // 25^7
    }
    private static double Hue(double a, double b)
    {
        double degrees = Math.Atan2(b, a) * (180 / Math.PI);
        return degrees < 0 ? degrees + 360 : degrees;
    }
    private static double Sin(double degrees) => Math.Sin(degrees * (Math.PI / 180));
    private static double Cos(double degrees) => Math.Cos(degrees * (Math.PI / 180));
}
