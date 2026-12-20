using System.Diagnostics;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using TextFieldParser = Microsoft.VisualBasic.FileIO.TextFieldParser;
using SkiaSharp;

namespace Omni.Developer;

internal sealed partial class VisualCatalog(string project)
{
    const string Legacy = "TestResults/Omni-Visual-Review-1216.html";
    const string Original = "3601f87141cc524f3efe5938da3f6539ff4bc6a217b6267239b8951b1cd19fa0";
    const string Precision = "TestResults/Precision1216";
    const string Formal = "TestResults/FantasyAcceptance-612-670";
    const string Root = "TestResults/Omni";
    const string Policy = "Tools/SampleProjectAcceptance/visual-policy.json";
    const string ImagePrefix = "document.currentScript.dataset.png='";
    const string Fields = "unity urp core scene camera position rotation fov near logicalFar physicalFar width height renderScale hdr msaa aa pipeline lighting fog time seed";
    readonly List<JsonObject> rows = [];
    readonly Dictionary<string,string> paths = new(StringComparer.OrdinalIgnoreCase);
    readonly List<object> evidence = [];
    readonly HashSet<string> images = [];
    static string Hash(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));
    static string Key(string text) => Hash(Encoding.UTF8.GetBytes(text));
    static string S(JsonNode o, string k) => o[k]?.ToString() ?? "";
    static void Check(bool ok, string error)
    {
        if (!ok) throw new InvalidDataException(error);
    }
    static JsonObject Read(string path) => JsonNode.Parse(File.ReadAllBytes(path))!.AsObject();
    static void Save(string path, string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        if (File.Exists(path) && File.ReadAllText(path) == text) return;
        string tmp = path + "." + Guid.NewGuid() + ".tmp";
        File.WriteAllText(tmp, text);
        File.Move(tmp, path, true);
    }
    static void Put(string path, object o) => Save(Root + "/" + path + ".json", JsonSerializer.Serialize(o));
    static string ObjectPath(string hash)
    {
        Check(Regex.IsMatch(hash, @"\A[a-f0-9]{64}\z"), "RGB SHA-256");
        return $"{Root}/Objects/SHA256/{hash}.js";
    }
    static byte[] Decode(byte[] png)
    {
        using var image = SKBitmap.Decode(png, new SKImageInfo(640,360,SKColorType.Rgba8888,SKAlphaType.Unpremul))
            ?? throw new InvalidDataException("PNG decode");
        Check(System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(16)) == 640 &&
              System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(20)) == 360, "640x360 only");
        var rgba = image.Bytes;
        var rgb = new byte[640*360*3];
        for (int i=0,j=0; i<rgba.Length; i+=4)
        {
            rgb[j++] = rgba[i]; rgb[j++] = rgba[i+1]; rgb[j++] = rgba[i+2];
        }
        return rgb;
    }
    static byte[] Pixels(string hash)
    {
        string js = File.ReadAllText(ObjectPath(hash));
        Check(js.StartsWith(ImagePrefix) && js.EndsWith("';"), hash);
        var rgb = Decode(Convert.FromBase64String(js[ImagePrefix.Length..^2]));
        Check(Hash(rgb) == hash, hash);
        return rgb;
    }
    string Image(string file)
    {
        file = Path.GetFullPath(file);
        if (paths.TryGetValue(file, out var known)) return known;
        byte[] png = File.ReadAllBytes(file);
        string h = Hash(Decode(png));
        if (!File.Exists(ObjectPath(h))) Save(ObjectPath(h), ImagePrefix + Convert.ToBase64String(png) + "';");
        return paths[file] = h;
    }
    const string Source=Root+"/Evidence/Legacy1216.json.br";
    static byte[] LegacyJson()
    {
        using var input=new BrotliStream(File.OpenRead(Source),CompressionMode.Decompress);
        using var buffer=new MemoryStream();
        input.CopyTo(buffer);
        return buffer.ToArray();
    }
    static JsonObject Pack(JsonObject row)
    {
        var result=row.DeepClone().AsObject();
        int[] points=row["xy"]!.Deserialize<int[]>()!;
        Check(points.Length==row["e"]!.GetValue<int>(),"超過座標数");
        var runs=new List<int>();
        foreach(int point in points)
        {
            Check(point>=0 && point<640*360,"座標範囲");
            if (runs.Count>0 && runs[^2]+runs[^1]==point) runs[^1]++;
            else { runs.Add(point); runs.Add(1); }
        }
        result.Remove("xy");
        result["xyRuns"]=JsonSerializer.SerializeToNode(runs);
        Check(Unpack(result).SequenceEqual(points),"座標復元");
        return result;
    }
    static IEnumerable<int> Unpack(JsonObject row)
    {
        int[] runs=row["xyRuns"]!.Deserialize<int[]>()!;
        for (int i=0;i<runs.Length;i+=2)
            foreach (int p in Enumerable.Range(runs[i],runs[i+1])) yield return p;
    }
    void Import()
    {
        string source = Root + "/Catalog/Legacy1216.json";
        if (!File.Exists(Source) && !File.Exists(source))
        {
            Check(Hash(File.ReadAllBytes(Legacy)) == Original, "旧ページの版が違います");
            string html = File.ReadAllText(Legacy);
            const string start = "<script id=rows type=application/json>";
            const string marker = "<script type=\"application/octet-stream\" id=\"p";
            int pos = html.IndexOf(start, StringComparison.Ordinal) + start.Length;
            string json = html[pos..html.IndexOf("</script>",pos,StringComparison.Ordinal)];
            while ((pos = html.IndexOf(marker,pos,StringComparison.Ordinal)) >= 0)
            {
                pos += marker.Length;
                string h = html.Substring(pos,64);
                pos += 66;
                string encoded = html[pos..html.IndexOf("</script>",pos,StringComparison.Ordinal)];
                Check(Hash(Decode(Convert.FromBase64String(encoded))) == h,h);
                Save(ObjectPath(h), ImagePrefix + encoded + "';");
            }
            Save(source,json);
        }
        if (!File.Exists(Source))
        {
            Directory.CreateDirectory(Root+"/Evidence");
            using (var zip=new BrotliStream(File.Create(Source+".tmp"),CompressionLevel.Optimal))
                zip.Write(File.ReadAllBytes(source));
            File.Move(Source+".tmp",Source);
            Check(LegacyJson().SequenceEqual(File.ReadAllBytes(source)),source);
        }
        rows.AddRange(JsonSerializer.Deserialize<List<JsonObject>>(LegacyJson())!);
        Check(rows.Count == 560,source);
        foreach (var d in rows)
        {
            int group = d["g"]!.GetValue<int>();
            d["view"] = S(d,"n").Contains("論理Far") ? "visibility" : group is 0 or 4 or 5 ? "diagnostic" : "history";
            d["conditions"] = "未照合";
            d["subject"] = "未確認";
            d["run"] = group==6 ? S(d,"r") : "legacy-" + Key(S(d,"r")=="" ? S(d,"id") : S(d,"r"))[..16];
            d["visual"] = S(d,"status") switch { "0"=>"画像承認", "1"=>"旧承認・保存済み合格", _=>"未確認" };
            d["allowance"] = S(d,"status")=="2" ? "座標限定" : "未照合";
        }
    }
    static IEnumerable<Dictionary<string,string>> Csv(string path)
    {
        using var p = new TextFieldParser(path,Encoding.UTF8);
        p.SetDelimiters(",");
        string[] names = p.ReadFields()!;
        while (!p.EndOfData) yield return names.Zip(p.ReadFields()!).ToDictionary(x=>x.First,x=>x.Second);
    }
    static string Reference(string right)
    {
        var f = new FileInfo(right);
        var dir = f.Directory!;
        if (dir.Name.StartsWith("convert-") && dir.Name.EndsWith("-shown"))
            return Directory.GetFiles(Path.Combine(dir.Parent!.FullName,"installed-"+dir.Name[8..^6]+"-reference-at-boundary-shown"),"*.png").Single();
        if (dir.Name=="reenter") return Path.Combine(dir.Parent!.FullName,"installed",f.Name);
        return right.Replace("-02-対数.png","-01-標準.png");
    }
    static bool Same(string a,string b) => string.Equals(Path.GetFullPath(a),Path.GetFullPath(b),StringComparison.OrdinalIgnoreCase);
    void Archive()
    {
        var links = new List<object>();
        foreach (var record in Csv(Precision+"/archive.csv"))
        {
            var first = record["First"];
            var second = record["Second"];
            bool repaired = Same(first,second);
            string standard = repaired ? Reference(second) : first;
            Check(!Same(standard,second),standard);
            var a = Image(standard);
            var b = Image(second);
            if (repaired) Check(a==b,"再計測が必要 "+standard);
            links.Add(new {name=record["File"],first,second,standard,repaired,a,b});
            foreach (var row in rows.Where(x=>S(x,"g")=="7" && S(x,"r")==record["File"] && S(x,"a")==a && S(x,"b")==b))
            {
                row["standard"]=standard;
                row["radial"]=second;
            }
        }
        Put("Catalog/Archive",links);
        foreach (var rec in JsonSerializer.Deserialize<List<JsonObject>>(File.ReadAllBytes(Precision+"/remaining-data.json"))!)
        {
            string a = S(rec,"a"), b = S(rec,"b");
            Check(!Same(a,b) && Image(a)==rec["hash"]![0]!.ToString() && Image(b)==rec["hash"]![1]!.ToString(),a);
            var row = rows.FirstOrDefault(x=>S(x,"a")==Image(a) && S(x,"b")==Image(b) && S(x,"r")==S(rec,"r") && S(x,"n")==S(rec,"n") && S(x,"t")==S(rec,"t"))
                ?? rows.FirstOrDefault(x=>S(x,"a")==Image(a) && S(x,"b")==Image(b) && S(x,"r")==S(rec,"r"));
            if (row is null)
            {
                row = rec;
                row["id"]=rows.Count+1; row["a"]=Image(a); row["b"]=Image(b);
                row["steps"]=new JsonArray(); row["status"]=4; row["scope"]="追加資料";
                row["view"]="history"; row["run"]="legacy-"+Key(S(row,"r"))[..16];
                rows.Add(row);
            }
            row["standard"]=a; row["radial"]=b;
        }
    }
    static bool Comparable(JsonObject left,JsonObject right) =>
        Fields.Split(' ').All(k=>!string.IsNullOrWhiteSpace(S(left,k)) && S(left,k) is not ("unknown" or "未確認") &&
            JsonNode.DeepEquals(left[k],right[k])) && S(left,"width")=="640" && S(left,"height")=="360";

    // 同じ受入ライブラリで例外適用前の全画素を評価する。
    static JsonObject Measure(string a,string b)
    {
        var start = new ProcessStartInfo("python") {
            WorkingDirectory="Tools/SampleProjectAcceptance",UseShellExecute=false,RedirectStandardOutput=true
        };
        start.ArgumentList.Add("-B");
        start.ArgumentList.Add("-c");
        start.ArgumentList.Add("""
            import sys,json,sample_visual as v
            a,b=map(v.decode_png,sys.argv[1:])
            limits=v.load_policy()['perceptualLimits']
            raw,delta=v.perceptual_comparison(a,b,limits)
            xy=[i for i,x in enumerate(delta) if x>limits['maximum']]
            print(json.dumps(dict(deltaCounts=[sum(t>=limit for t in delta) for limit in (1,2,5)],xy=xy,e=len(xy),c=sum(a[2][i:i+3]!=b[2][i:i+3] for i in range(0,len(a[2]),3)),m=max(delta),p=delta.index(max(delta)),metric=raw)))
            """);
        start.ArgumentList.Add(Path.GetFullPath(a));
        start.ArgumentList.Add(Path.GetFullPath(b));
        using var proc=Process.Start(start)!;
        var output=proc.StandardOutput.ReadToEnd();
        proc.WaitForExit();
        Check(proc.ExitCode==0,a);
        return JsonNode.Parse(output)!.AsObject();
    }
    static string Id(string id)
    {
        Check(Regex.IsMatch(id,@"\A[a-z0-9][a-z0-9_-]{0,79}\z") && !id.StartsWith("legacy-"),"runId");
        return id;
    }
    void Record(JsonObject input)
    {
        string id=Id(S(input,"runId"));
        string folder=Root+"/Runs/"+id;
        string name=S(input,"name"), kind=S(input,"kind");
        string a=Path.GetFullPath(S(input,"standard")), b=Path.GetFullPath(S(input,"radial"));
        Check(!Same(a,b) && new FileInfo(a).LinkTarget==null && new FileInfo(b).LinkTarget==null,"同一参照またはリンク");
        Check(name.Length>0 && kind is "accuracy" or "visibility" or "regression" or "diagnostic" or "performance" or "time" or "restore", "name/kind");
        string ha=Image(a), hb=Image(b);
        string path=folder+"/comparison.json";
        if (File.Exists(path))
        {
            var old=Read(path);
            Check(S(old,"a")==ha && S(old,"b")==hb && JsonNode.DeepEquals(old["input"],input),"runId conflict: "+id);
            return;
        }
        bool match=Comparable(input["left"]!.AsObject(),input["right"]!.AsObject());
        bool subject=false;
        if (input["presence"] is JsonObject proof)
        {
            Check(S(proof,"a")==ha && S(proof,"b")==hb && S(proof,"runId")==id,"描画証跡が違います");
            subject=proof["standardPixels"]!.GetValue<int>() is >0 and <=230400 &&
                proof["radialPixels"]!.GetValue<int>() is >0 and <=230400;
        }
        var row=Measure(a,b);
        Check(Hash(Decode(File.ReadAllBytes(a)))==ha && Hash(Decode(File.ReadAllBytes(b)))==hb,"撮影中");
        row["input"]=input.DeepClone();
        row["n"]=name; row["a"]=ha; row["b"]=hb; row["run"]=id; row["r"]=id;
        row["scope"]=kind; row["t"]=S(input,"condition"); row["steps"]=new JsonArray();
        row["status"]=3; row["standard"]=a; row["radial"]=b;
        row["conditions"]=match?"一致":"不一致・不足";
        row["subject"]=subject?"両側の描画数を記録":"未確認";
        row["view"]=Gate(kind,match,subject,S(input,"phase"));
        if (S(row,"view")=="accuracy")
        {
            Check(S(input,"caseId").Length>0 && DateTimeOffset.TryParse(S(input,"capturedAt"),out var date)
                && date<=DateTimeOffset.UtcNow,"caseId / capturedAt");
            foreach (string existing in Directory.GetFiles(Root+"/Runs","comparison.json",SearchOption.AllDirectories))
            {
                var previous=Read(existing);
                if (S(previous,"view")=="accuracy" && CurrentCaptureKey(previous["input"]!)==CurrentCaptureKey(input))
                    Check(DateTimeOffset.Parse(S(previous["input"]!,"capturedAt"))!=DateTimeOffset.Parse(S(input,"capturedAt")),"同じ撮影時刻");
            }
        }
        row["auto"]=row["metric"]!["passed"]!.GetValue<bool>()?"数値範囲内":"数値超過";
        row["policy"]=Hash(File.ReadAllBytes(Policy));
        foreach (string key in new[]{"cause","fix","regression","note"})
            row[key]=input[key]?.DeepClone();
        Save(path,row.ToJsonString());
    }
    void Snapshot(string path)
    {
        byte[] bytes=File.ReadAllBytes(path);
        string hash=Hash(bytes);
        string dst=Root+"/Evidence/"+hash;
        if (!File.Exists(dst))
        {
            Directory.CreateDirectory(Root+"/Evidence");
            File.WriteAllBytes(dst,bytes);
        }
        Check(Hash(File.ReadAllBytes(dst))==hash,path);
        evidence.Add(new {path,hash,size=bytes.Length});
    }
    void Collect()
    {
        foreach (string file in Directory.GetFiles(Formal,"*owner-decision*.json")
            .Concat(Directory.GetFiles(Formal,"approved*.json"))
            .Concat(Directory.GetFiles(Precision,"*decisions.json"))
            .Concat(new[]{Policy,Precision+"/ApprovalIndex.csv",Precision+"/Supplement.csv",Precision+"/archive.csv",
                Precision+"/remaining-data.json",Precision+"/jobs.csv",Precision+"/jobs-supplement.csv"}).Order())
            Snapshot(file);
        var jobs=new List<object>();
        foreach (string dir in Directory.GetDirectories(Precision+"/probe/runs").Order())
        {
            string result=dir+"/broker-result.json", cleanup=dir+"/cleanup-result.json";
            if (!File.Exists(result) || !File.Exists(cleanup)) continue;
            var task=Read(result)["task"]!;
            var end=Read(cleanup);
            if (S(task,"id")=="" || S(task,"id")!=S(end,"taskId") || S(task,"endedAt")=="") continue;
            jobs.Add(new {run=Path.GetFileName(dir),task,cleanup=end});
            foreach (string k in new[]{"broker-result","cleanup-result","input-proof","phase-timings"})
                if (File.Exists(dir+"/"+k+".json")) Snapshot(dir+"/"+k+".json");
        }
        Put("Catalog/Jobs",jobs);
        Put("Catalog/Evidence",evidence);
        Put("Catalog/Issues",Csv(Precision+"/Supplement.csv").ToArray());
        Put("Catalog/Approvals",Csv(Precision+"/ApprovalIndex.csv").ToArray());
    }
    static void Defaults(JsonObject row)
    {
        foreach (string k in new[]{"conditions","subject","auto","visual","allowance","cause","fix","regression","formal"})
            row[k]??="未確認";
        row["note"]??="";
        row["pair"]=Key(S(row,"a")+S(row,"b"));
    }
    void FormalSteps()
    {
        var steps=new List<object>();
        foreach (var group in rows.Where(x=>S(x,"g")=="6" && S(x,"status")!="4").GroupBy(x=>S(x,"r")))
        {
            string run=group.Key;
            string folder=Formal+"/"+(run switch {
                "terminal612pipelines1"=>"signed-c8e0a3b51/runs/",
                "f67021ffantasyoriginal1"=>"PlayerPreflight/runs/",
                _ when run.StartsWith("c8e")=>"signed-c8e0a3b51/formal-runs/",
                _=>"formal-signed/runs/"
            })+run;
            foreach(string part in Directory.GetDirectories(folder).Order())
            {
                if (run=="f67021ffantasyoriginal1" && Path.GetFileName(part)!="editor") continue;
                if (!Directory.Exists(part+"/results")) continue;
                foreach(string sample in Directory.GetDirectories(part+"/results").Order())
                {
                    string captures=sample+"/captures/";
                    if (!Directory.Exists(captures+"convert")) continue;
                    string tag=S(Read(sample+"/convert.json"),"unity")+" / "+Path.GetFileName(sample)+" / ";
                    foreach (string f in Directory.GetFiles(captures+"convert","*.png").Order())
                    {
                        string left=captures+"installed/"+Path.GetFileName(f);
                        if (!File.Exists(left)) continue;
                        string t=tag+Path.GetFileNameWithoutExtension(f).Split('-')[^1];
                        if (run=="terminal612pipelines1") t+=" / "+Path.GetFileName(part);
                        foreach (string stage in new[]{"convert","repeat","reenter"})
                        {
                            string right=captures+stage+"/"+Path.GetFileName(f);
                            if (!File.Exists(right)) continue;
                            if (stage!="convert" && run!="f670formalcorpus1" && !run.StartsWith("c8e")) continue;
                            string a=Image(left), b=Image(right);
                            var matches=group.Where(x=>S(x,"t")==t && S(x,"a")==a && S(x,"b")==b &&
                                x["steps"]!.AsArray().Any(v=>v!.ToString()==stage)).ToArray();
                            if (matches.Length==0) continue;
                            Check(matches.Length==1 && !Same(left,right),right);
                            matches[0]["standard"]??=left;
                            matches[0]["radial"]??=right;
                            steps.Add(new {run,left,right,stage,a,b,ids=matches.Select(x=>S(x,"id"))});
                        }
                    }
                }
            }
        }
        Put("Catalog/Steps",steps);
    }
    void Toon()
    {
        foreach (string suffix in new[]{"a","b","c","d"})
        {
            string run="pr1216toon6"+suffix;
            string folder=Precision+"/probe/runs/"+run;
            if (!File.Exists(folder+"/cleanup-result.json") || !File.Exists(folder+"/broker-result.json")) continue;
            var task=Read(folder+"/broker-result.json")["task"]!;
            if (S(task,"status")!="Succeeded" || S(task,"id")!=S(Read(folder+"/cleanup-result.json"),"taskId")) continue;
            string cap=folder+"/boundary/results/toon/captures/";
            foreach (string f in Directory.GetFiles(cap+"installed","*.png").Order())
            {
                string dest=cap+"convert/"+Path.GetFileName(f);
                if (!File.Exists(dest)) continue;
                string scene=Path.GetFileName(f) switch {
                    "02a6b7208fdf49cb80a1a498925989df-0.png"=>"UnityChan",
                    "3ca21401b0a1439188d445956244f86b-0.png"=>"UnityChan_Firefly",
                    _=>""
                };
                if (scene=="") continue;
                var input=new JsonObject {
                    ["name"]=scene, ["runId"]=run+"-"+scene.ToLowerInvariant(),
                    ["kind"]="regression", ["condition"]="6000.6.12f1 / Toon / "+run,
                    ["phase"]="history", ["standard"]=f, ["radial"]=dest,
                    ["left"]=new JsonObject(), ["right"]=new JsonObject(),
                    ["note"]="同一実行の installed と convert。試験条件の完全一致と正式合否は未確認。"
                };
                Record(input);
            }
        }
    }
    void Sync()
    {
        if (File.Exists(Source) || File.Exists(Legacy))
        {
            Import();
            Archive();
            FormalSteps();
            Toon();
            Collect();
        }
        else
        {
            Check(!File.Exists(Root+"/Catalog/Legacy1216.json") && !File.Exists(Root+"/Evidence/Legacy1216.template"),"旧資料が不足しています");
            Snapshot(Policy);
            Put("Catalog/Evidence",evidence);
            foreach (var name in new[]{"Archive","Steps","Jobs","Issues","Approvals"})
                Put("Catalog/"+name,Array.Empty<object>());
        }
        foreach (var path in Directory.GetFiles(Root+"/Runs","comparison.json",SearchOption.AllDirectories).Order())
        {
            var row=Read(path);
            row["id"]=rows.Count+1;
            rows.Add(row);
        }
        foreach (var row in rows) Defaults(row);
        SelectCurrent(rows);
        CollectRaw();
        ValidateMigration();
        Put("Catalog/Decisions",rows.Where(x=>S(x,"status") is "0" or "1" or "2").Select(x=>new {
            id=S(x,"id"),run=S(x,"run"),pair=S(x,"pair"),visual=S(x,"visual"),allowance=S(x,"allowance"),note=S(x,"note"),source=S(x,"r")}));
        Put("Catalog/Runs",rows.GroupBy(x=>S(x,"run")).Select(g=>new {id=g.Key,source=S(g.First(),"r"),comparisons=g.Select(x=>S(x,"id"))}));
        Put("Catalog/Cases",rows.GroupBy(x=>(S(x,"n"),S(x,"t"))).Select(g=>new {name=g.Key.Item1,conditions=g.Key.Item2,comparisons=g.Select(x=>S(x,"id"))}));
        Put("Catalog/Pairs",rows.GroupBy(x=>S(x,"pair")).Select(g=>new {pair=g.Key,comparisons=g.Select(x=>S(x,"id"))}));
        Put("Catalog/Comparisons",rows.Select(Pack));
        var copies=paths.GroupBy(x=>x.Value).Where(g=>g.Count()>1)
            .Select(g=>new {rgb=g.Key,files=g.Select(x=>x.Key),duplicateBytes=g.Skip(1).Sum(x=>new FileInfo(x.Key).Length)}).ToList();
        Put("Catalog/Storage",new {protectedCopies=copies,potentialBytes=copies.Sum(x=>x.duplicateBytes),legacyBytes=File.Exists(Source)?87128184:0});
        Save(Root+"/index.html",Page());
        WriteIntegrity();
        Verify();
    }
    string Page() => File.ReadAllText(Path.Combine(project,"Developer/VisualCatalog.html"))
        .Replace("@@DEPTH_REVIEW@@", File.Exists(Precision + "/acceptance/depth-inputs/depth-review.html")
            ? """<p><a href="../Precision1216/acceptance/depth-inputs/depth-review.html">D24・D32 の比較画像と薄板の分解能</a>　配布版と診断候補を別集計</p>"""
            : "")
        .Replace("@@JSON@@",JsonSerializer.Serialize(rows.Select(Pack)));
    void ValidateMigration()
    {
        if (!File.Exists(Source)) return;
        var original=JsonSerializer.Deserialize<List<JsonObject>>(LegacyJson())!;
        var steps=JsonNode.Parse(File.ReadAllBytes(Root+"/Catalog/Steps.json"))!.AsArray();
        var archive=JsonNode.Parse(File.ReadAllBytes(Root+"/Catalog/Archive.json"))!.AsArray();
        Check(archive.Count==193 && steps.Count==897,"旧工程数");
        foreach (var old in original)
        {
            var row=rows.Single(x=>S(x,"id")==S(old,"id"));
            foreach (var field in old)
                Check(JsonNode.DeepEquals(field.Value,row[field.Key]),"移行差 "+field.Key);
            if (S(old,"g")=="6")
                foreach (var stage in old["steps"]!.AsArray())
                    Check(steps.Count(x=>S(x!,"stage")==stage!.ToString() && x!["ids"]!.AsArray().Any(y=>y!.ToString()==S(old,"id"))
                        && S(x,"a")==S(old,"a") && S(x,"b")==S(old,"b") && !Same(S(x,"left"),S(x,"right")))==1,"工程 "+S(old,"id"));
        }
        foreach (var link in archive)
            Check(!Same(S(link!,"standard"),S(link!,"second")) &&
                rows.Any(x=>S(x,"a")==S(link!,"a") && S(x,"b")==S(link!,"b")),"旧画像");
        Check(archive.Count(x=>x!["repaired"]!.GetValue<bool>())==17,"訂正数");
    }
    static string Gate(string kind,bool match,bool subject,string phase) =>
        kind=="accuracy" && (!match || !subject || phase!="current")?"diagnostic":kind;
    static (string Case, string Unity, string Urp) CurrentCaptureKey(JsonNode input)
    {
        var conditions=input["left"]!;
        return (S(input,"caseId"),S(conditions,"unity"),S(conditions,"urp"));
    }
    static void SelectCurrent(IEnumerable<JsonObject> entries)
    {
        foreach (var group in entries.Where(x=>S(x,"view")=="accuracy").GroupBy(x=>CurrentCaptureKey(x["input"]!)))
        {
            var ordered=group.OrderByDescending(x=>DateTimeOffset.Parse(S(x["input"]!,"capturedAt"))).ToArray();
            Check(ordered.Select(x=>DateTimeOffset.Parse(S(x["input"]!,"capturedAt"))).Distinct().Count()==ordered.Length,"同じ撮影時刻");
            foreach (var prior in ordered.Skip(1)) prior["view"]="history";
        }
    }
    static void CheckIntegrity()
    {
        foreach(var kv in Read(Root+"/manifest.json"))
        {
            string file=Root+"/"+kv.Key;
            Check(Hash(File.ReadAllBytes(file))==kv.Value!.ToString(),file);
        }
    }
    static void WriteIntegrity()
    {
        var files=Directory.GetFiles(Root+"/Catalog","*.json").Where(f=>Path.GetFileName(f)!="Legacy1216.json").Append(Source).Append(Root+"/index.html").Concat(Directory.GetFiles(RawFolder))
            .Concat(Directory.GetFiles(Root+"/Runs","comparison.json",SearchOption.AllDirectories));
        Put("manifest",files.Where(File.Exists).Order().ToDictionary(f=>Path.GetRelativePath(Root,f),f=>Hash(File.ReadAllBytes(f))));
    }
    void Verify()
    {
        CheckIntegrity();
        rows.Clear();
        foreach(var record in JsonSerializer.Deserialize<List<JsonObject>>(File.ReadAllBytes(Root+"/Catalog/Comparisons.json"))!)
        {
            record["xy"]=JsonSerializer.SerializeToNode(Unpack(record).ToArray());
            record.Remove("xyRuns");
            rows.Add(record);
        }
        ValidateMigration();
        Check(File.ReadAllText(Root+"/index.html")==Page(),"比較ページ不整合");
        foreach (var row in rows)
        {
            Check(!Same(S(row,"standard"),S(row,"radial")),"同一参照");
            foreach (string key in new[]{"a","b"})
                if (images.Add(S(row,key))) Pixels(S(row,key));
            Check(S(row,"pair")==Key(S(row,"a")+S(row,"b")),"pair");
            if (S(row,"view")=="accuracy")
                Check(S(row,"conditions")=="一致" && S(row,"subject")!="未確認" && S(row,"formal")=="未確認","gate");
        }
        var receipts=JsonNode.Parse(File.ReadAllBytes(Root+"/Catalog/Evidence.json"))!.AsArray();
        foreach(var item in receipts)
        {
            var hash=S(item!,"hash");
            Check(Hash(File.ReadAllBytes(Root+"/Evidence/"+hash))==hash,hash);
        }
        Console.WriteLine($"比較 {rows.Count}, 固有ペア {rows.Select(x=>S(x,"pair")).Distinct().Count()}, RGB {images.Count}, 証跡 {receipts.Count}");
    }
    static void Compact()
    {
        const string skeleton=Root+"/Evidence/Legacy1216.template";
        const string pointer="<!doctype html><meta charset=utf-8><meta http-equiv=refresh content=\"0;url=Omni/index.html\"><a href=\"Omni/index.html\">Omni 共通比較ページ</a>";
        bool done=File.ReadAllText(Legacy)==pointer;
        if (!done)
        {
            Check(Hash(File.ReadAllBytes(Legacy))==Original,Legacy);
            string json=Encoding.UTF8.GetString(LegacyJson());
            string frame=File.ReadAllText(Legacy).Replace(json,"@@ROWS@@");
            frame=Regex.Replace(frame,"(<script type=\"application/octet-stream\" id=\"p([0-9a-f]{64})\">)[A-Za-z0-9+/=]+","$1@@$2@@");
            Check(frame.Length<200000 && frame.Contains("@@ROWS@@"),"テンプレート不一致");
            Save(skeleton,frame);
        }
        string body=Regex.Replace(File.ReadAllText(skeleton),"@@([0-9a-f]{64})@@",m=>
            File.ReadAllText(ObjectPath(m.Groups[1].Value))[ImagePrefix.Length..^2]);
        Check(Key(body.Replace("@@ROWS@@",Encoding.UTF8.GetString(LegacyJson())))==Original,"復元失敗");
        if (!done)
        {
            Check(Hash(File.ReadAllBytes(Legacy))==Original,Legacy);
            Save(Legacy,pointer);
        }
        Console.WriteLine($"旧ページ復元 SHA-256 一致、旧パス縮小 {87128184-new FileInfo(Legacy).Length} bytes");
    }
    static void Test()
    {
        var l=new JsonObject();
        foreach(string k in Fields.Split(' ')) l[k]="1";
        l["width"]=640; l["height"]=360;
        Check(Comparable(l,l),"positive");
        foreach(string k in Fields.Split(' '))
        {
            var r=l.DeepClone().AsObject();
            r[k]="2"; Check(!Comparable(l,r),k);
            r.Remove(k); Check(!Comparable(l,r),k);
        }
        Check(Same("a","./a"),"alias");
        Check(Gate("accuracy",true,true,"current")=="accuracy","現行");
        Check(Gate("accuracy",false,true,"current")=="diagnostic","条件違い");
        Check(Gate("accuracy",true,false,"current")=="diagnostic","背景");
        Check(Gate("accuracy",true,true,"before")=="diagnostic","修正前");
        Check(Gate("visibility",true,true,"current")=="visibility","可視性");
        JsonObject Sample(string date,string unity="6000.6.12f1",string urp="17.6.0") => new()
        {
            ["view"]="accuracy",
            ["input"]=new JsonObject
            {
                ["caseId"]="one", ["capturedAt"]=date,
                ["left"]=new JsonObject { ["unity"]=unity, ["urp"]=urp }
            }
        };
        const string latestDate="2026-12-16T01:00:00Z";
        var latest=Sample(latestDate);
        var old=Sample("2026-12-15T01:00:00Z");
        var otherEditor=Sample(latestDate,"6000.7.0f1","17.7.0");
        var otherUrp=Sample(latestDate,urp:"17.6.1");
        SelectCurrent([latest,old,otherEditor,otherUrp]);
        Check(S(latest,"view")=="accuracy" && S(old,"view")=="history","版内の新旧");
        Check(S(otherEditor,"view")=="accuracy" && S(otherUrp,"view")=="accuracy","Unity と URP の版別");
        Check(Unpack(Pack(new JsonObject { ["e"]=4,["xy"]=new JsonArray(0,1,640,230399) })).SequenceEqual(new[]{0,1,640,230399}),"境界");
        Check(Key("ab")!=Key("ba"),"ordered pair");
        Console.WriteLine("条件・欠落・参照・順序 OK");
    }
    public static int Run(string project,string[] args)
    {
        if (args is ["self-test"]) { Test(); RawTest(); return 0; }
        Directory.SetCurrentDirectory(project);
        Directory.CreateDirectory(Root+"/Runs");
        using var gate=File.Open(Root+"/catalog.lock",FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None);
        var c=new VisualCatalog(project);
        if (args is ["verify"]) c.Verify();
        else if (args is ["compact-1216"]) { c.Verify(); Compact(); }
        else
        {
            if (args is ["record",var path]) c.Record(Read(path));
            else Check(args is ["sync"],"sync | verify | self-test | record manifest.json");
            c.Sync();
        }
        return 0;
    }
}
