// Omni のソースから、API の構造（型、メンバー、シグネチャ、HLSL の関数、Shader のプロパティとキーワード）を
// JSON へ書き出す。構文だけを解析する（コンパイルや Unity の DLL は使わない）。
// どれを正式な公開 API として載せるかは ../public-api.yaml が決めるので、ここでは public な型をすべて書き出す。
// --check-samples を付けると、文書の C# のコード例の構文だけを検査する。
using System.Diagnostics;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace ApiExtract;

internal static class Program {
    // 製品の asmdef が使う define。無効な #if の中の宣言は構文木に入らないため、製品として
    // 有効になる側をすべて定義する。
    private static readonly string[] PreprocessorSymbols = [
        "UNITY_EDITOR","UNITY_6000_0_OR_NEWER","UNITY_2023_1_OR_NEWER","UNITY_2022_1_OR_NEWER",
        "OMNI_INPUT_SYSTEM","OMNI_OBSERVER_HAS_CINEMACHINE","OMNI_OBSERVER_HAS_INPUTSYSTEM",
        "ENABLE_INPUT_SYSTEM",
    ];

    // 載せる候補のフォルダー（Assets/Omni/Core からの相対）。Verification、版別の変換器、テストは対象外。
    private static readonly string[] SourceRoots = ["Runtime","Editor","Converter"];

    // Omni 自身の Shader と HLSL を探すフォルダー（Assets/Omni/Core からの相対）。
    private static readonly string[] ShaderRoots = ["Runtime","RadialDiagnostics"];

    private static int Main(string[] args) {
        string? omni = null;
        string? output = null;
        string? productVersion = null;
        string? samples = null;
        for(int i = 0;i<args.Length;i++) {
            switch(args[i]) {
                case "--omni": omni = args[++i]; break;
                case "--out": output = args[++i]; break;
                case "--product-version": productVersion = args[++i]; break;
                case "--check-samples": samples = args[++i]; break;
                default:
                    Console.Error.WriteLine($"unknown argument: {args[i]}");
                    return 2;
            }
        }
        if(samples is not null) return CheckSamples(samples);
        if(omni is null||output is null) {
            Console.Error.WriteLine("usage: ApiExtract --omni <Omni project root> --out <json> [--product-version <x.y.z>]\n" +
                "       ApiExtract --check-samples <json>");
            return 2;
        }
        string assetRoot = Path.Combine(omni,"Assets","Omni","Core");
        if(!Directory.Exists(assetRoot)) {
            Console.Error.WriteLine($"Assets/Omni/Core not found under {omni}");
            return 1;
        }

        var types = new SortedDictionary<string,TypeInfo>(StringComparer.Ordinal);
        var parseOptions = new CSharpParseOptions(LanguageVersion.Preview,DocumentationMode.Parse,
            SourceCodeKind.Regular,PreprocessorSymbols);
        int fileCount = 0;
        foreach(string root in SourceRoots) {
            string dir = Path.Combine(assetRoot,root);
            if(!Directory.Exists(dir)) continue;
            foreach(string file in Directory.EnumerateFiles(dir,"*.cs",SearchOption.AllDirectories)
                         .OrderBy(p => p,StringComparer.Ordinal)) {
                string relative = Path.GetRelativePath(omni,file).Replace('\\','/');
                if(IsExcludedPath(relative)) continue;
                var tree = CSharpSyntaxTree.ParseText(File.ReadAllText(file),parseOptions,file);
                string assembly = FindAssemblyName(file,assetRoot);
                Collect(tree.GetCompilationUnitRoot(),"",null,relative,assembly,types);
                fileCount++;
            }
        }

        var api = new ApiDocument {
            // 元にしたコミットは書かない。生成物を同じリポジトリへコミットするので、書くと毎回差分が出る。
            Source = new SourceInfo(productVersion),
            Types = [.. types.Values],
            Hlsl = ExtractHlsl(omni,assetRoot),
            Shaders = ExtractShaders(omni,assetRoot),
        };
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(output))!);
        var json = JsonSerializer.Serialize(api,new JsonSerializerOptions {
            WriteIndented = true,
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        });
        File.WriteAllText(output,json.Replace("\r\n","\n")+"\n");
        Console.WriteLine($"{fileCount} files, {types.Count} public types, " +
            $"{api.Hlsl.Functions.Count} HLSL functions, {api.Shaders.Count} shaders -> {output}");
        return 0;
    }

    // 文書の C# のコード例の構文を検査する。入力は [{ "id": "...", "code": "..." }] の JSON。
    // 構文の誤りだけを見る（型や名前の解決はしない）。断片（文だけ、メンバーだけ）も受け付けるため、
    // そのまま・クラスで包む・メソッドで包む、の 3 通りのうち 1 つでも通れば合格にする。
    private static int CheckSamples(string inputPath) {
        using var doc = JsonDocument.Parse(File.ReadAllText(inputPath));
        var options = new CSharpParseOptions(LanguageVersion.Preview,DocumentationMode.None,
            SourceCodeKind.Regular,PreprocessorSymbols);
        int failures = 0;
        int count = 0;
        foreach(var item in doc.RootElement.EnumerateArray()) {
            count++;
            string id = item.GetProperty("id").GetString()??"";
            string code = item.GetProperty("code").GetString()??"";
            string[] candidates = [
                code,
                "class __Sample {\n"+code+"\n}",
                "class __Sample { void __M() {\n"+code+"\n} }",
            ];
            // using は型の外にしか書けないので、包む形では先頭へ出す。
            var usings = Regex.Matches(code,@"^\s*using\s+[\w.=\s]+;\s*$",RegexOptions.Multiline);
            if(usings.Count>0) {
                string head = string.Concat(usings.Select(u => u.Value.Trim()+"\n"));
                string rest = Regex.Replace(code,@"^\s*using\s+[\w.=\s]+;\s*$","",RegexOptions.Multiline);
                candidates = [code,head+"class __Sample {\n"+rest+"\n}",head+"class __Sample { void __M() {\n"+rest+"\n} }"];
            }
            List<Diagnostic>? best = null;
            foreach(string candidate in candidates) {
                var errors = CSharpSyntaxTree.ParseText(candidate,options).GetDiagnostics()
                    .Where(d => d.Severity==DiagnosticSeverity.Error).ToList();
                if(best is null||errors.Count<best.Count) best = errors;
                if(errors.Count==0) break;
            }
            if(best is { Count: >0 }) {
                failures++;
                Console.Error.WriteLine($"{id}: {best[0].GetMessage()}");
            }
        }
        Console.WriteLine($"{count} samples, {failures} with syntax errors");
        return failures==0 ? 0 : 1;
    }

    private static bool IsExcludedPath(string relative) =>
        relative.Contains("/Tests/",StringComparison.Ordinal)||
        relative.Contains("/Test/",StringComparison.Ordinal);

    // ファイルから上へたどって、最初に見つかった asmdef の name を返す。
    private static string FindAssemblyName(string file,string assetRoot) {
        var dir = new DirectoryInfo(Path.GetDirectoryName(file)!);
        string stop = Path.GetFullPath(assetRoot);
        while(dir is not null&&dir.FullName.Length>=stop.Length) {
            var asmdef = dir.GetFiles("*.asmdef").FirstOrDefault();
            if(asmdef is not null) {
                using var doc = JsonDocument.Parse(File.ReadAllText(asmdef.FullName));
                return doc.RootElement.GetProperty("name").GetString()??asmdef.Name;
            }
            dir = dir.Parent;
        }
        return "";
    }

    private static void Collect(SyntaxNode node,string ns,TypeInfo? parent,string file,string assembly,
        SortedDictionary<string,TypeInfo> types) {
        foreach(var child in node.ChildNodes()) {
            switch(child) {
                case BaseNamespaceDeclarationSyntax n:
                    string name = ns.Length==0 ? n.Name.ToString() : ns+"."+n.Name;
                    Collect(n,name,null,file,assembly,types);
                    break;
                case BaseTypeDeclarationSyntax t:
                    CollectType(t,ns,parent,file,assembly,types);
                    break;
                case DelegateDeclarationSyntax d when IsPublic(d.Modifiers,parent):
                    AddDelegate(d,ns,parent,file,assembly,types);
                    break;
            }
        }
    }

    // 入れ子の型は親が公開のときだけ公開になる。interface のメンバーは暗黙に公開。
    private static bool IsPublic(SyntaxTokenList modifiers,TypeInfo? parent) {
        if(parent is not null&&parent.Kind=="interface") return true;
        return modifiers.Any(SyntaxKind.PublicKeyword);
    }

    private static void CollectType(BaseTypeDeclarationSyntax t,string ns,TypeInfo? parent,string file,
        string assembly,SortedDictionary<string,TypeInfo> types) {
        if(!IsPublic(t.Modifiers,parent)) return;
        string kind = t switch {
            ClassDeclarationSyntax => "class",
            StructDeclarationSyntax => "struct",
            InterfaceDeclarationSyntax => "interface",
            EnumDeclarationSyntax => "enum",
            RecordDeclarationSyntax r => r.ClassOrStructKeyword.IsKind(SyntaxKind.StructKeyword) ? "record struct" : "record",
            _ => "type",
        };
        string typeParams = t is TypeDeclarationSyntax td&&td.TypeParameterList is not null
            ? td.TypeParameterList.ToString() : "";
        string simpleName = t.Identifier.Text+typeParams;
        string fullName = parent is not null ? parent.FullName+"."+simpleName
            : ns.Length==0 ? simpleName : ns+"."+simpleName;

        if(!types.TryGetValue(fullName,out var info)) {
            info = new TypeInfo {
                FullName = fullName,
                Name = simpleName,
                Namespace = ns,
                Kind = kind,
                Assembly = assembly,
                DeclaringType = parent?.FullName,
            };
            types.Add(fullName,info);
        }
        // partial の型は、宣言ごとに属性・基底・メンバーを足し合わせる。
        info.Files.Add(new Location(file,LineOf(t)));
        info.Modifiers = MergeModifiers(info.Modifiers,t.Modifiers);
        info.Attributes.AddRange(ReadAttributes(t.AttributeLists));
        if(t.BaseList is not null&&info.BaseList is null)
            info.BaseList = string.Join(", ",t.BaseList.Types.Select(b => b.ToString()));
        info.Summary ??= ReadSummary(t);
        info.Doc ??= ReadDoc(t);
        info.Signature ??= TypeSignature(t,info,typeParams);

        if(t is EnumDeclarationSyntax e) {
            foreach(var m in e.Members) {
                info.Members.Add(new MemberInfo {
                    Kind = "enumMember",
                    Name = m.Identifier.Text,
                    Signature = m.Identifier.Text+(m.EqualsValue is null ? "" : " "+m.EqualsValue.ToString()),
                    DefaultValue = m.EqualsValue?.Value.ToString(),
                    Attributes = ReadAttributes(m.AttributeLists),
                    Summary = ReadSummary(m),
                    Line = LineOf(m),
                    File = file,
                });
            }
            return;
        }
        if(t is not TypeDeclarationSyntax type) return;
        foreach(var member in type.Members) {
            if(member is BaseTypeDeclarationSyntax nested) {
                CollectType(nested,ns,info,file,assembly,types);
                continue;
            }
            if(member is DelegateDeclarationSyntax del) {
                if(IsPublic(del.Modifiers,info)) AddDelegate(del,ns,info,file,assembly,types);
                continue;
            }
            foreach(var m in ReadMember(member,info,file)) info.Members.Add(m);
        }
    }

    private static void AddDelegate(DelegateDeclarationSyntax d,string ns,TypeInfo? parent,string file,
        string assembly,SortedDictionary<string,TypeInfo> types) {
        string name = d.Identifier.Text+(d.TypeParameterList?.ToString()??"");
        string fullName = parent is not null ? parent.FullName+"."+name : ns.Length==0 ? name : ns+"."+name;
        var stripped = d.WithAttributeLists(default).WithoutTrivia();
        types[fullName] = new TypeInfo {
            FullName = fullName,
            Name = name,
            Namespace = ns,
            Kind = "delegate",
            Assembly = assembly,
            DeclaringType = parent?.FullName,
            Signature = Normalize(stripped),
            Summary = ReadSummary(d),
            Attributes = ReadAttributes(d.AttributeLists),
            Files = [new Location(file,LineOf(d))],
        };
    }

    private static IEnumerable<MemberInfo> ReadMember(MemberDeclarationSyntax member,TypeInfo owner,string file) {
        bool ownerIsInterface = owner.Kind=="interface";
        var attributes = ReadAttributes(member.AttributeLists);
        bool isPublic = ownerIsInterface||member.Modifiers.Any(SyntaxKind.PublicKeyword);
        string? summary = ReadSummary(member);
        DocInfo? doc = ReadDoc(member);
        int line = LineOf(member);

        switch(member) {
            case FieldDeclarationSyntax f: {
                bool isConst = f.Modifiers.Any(SyntaxKind.ConstKeyword);
                bool isStatic = f.Modifiers.Any(SyntaxKind.StaticKeyword)||isConst;
                bool isReadonly = f.Modifiers.Any(SyntaxKind.ReadOnlyKeyword);
                bool serializeField = attributes.Any(a => a.Name=="SerializeField"||a.Name=="SerializeReference");
                bool nonSerialized = attributes.Any(a => a.Name=="NonSerialized");
                // Unity が保存する（Inspector に出せる）フィールド: 公開のインスタンスフィールドか、
                // [SerializeField] を付けたもの。型が保存可能かは構文だけでは判定しない。
                bool serialized = !isStatic&&!isReadonly&&!nonSerialized&&(isPublic||serializeField);
                if(!isPublic&&!serialized) yield break;
                foreach(var v in f.Declaration.Variables) {
                    var mods = string.Join(" ",f.Modifiers.Select(m => m.Text));
                    yield return new MemberInfo {
                        Kind = isConst ? "const" : "field",
                        Name = v.Identifier.Text,
                        Signature = $"{mods} {f.Declaration.Type} {v.Identifier.Text}".Trim()+
                            (isConst&&v.Initializer is not null ? " "+v.Initializer : ""),
                        Type = f.Declaration.Type.ToString(),
                        DefaultValue = v.Initializer?.Value.ToString(),
                        IsStatic = isStatic,
                        IsPublic = isPublic,
                        Serialized = serialized,
                        Attributes = attributes,
                        Summary = summary,
                    Doc = doc,
                        Line = line,
                        File = file,
                    };
                }
                yield break;
            }
            case EventFieldDeclarationSyntax ef when isPublic:
                foreach(var v in ef.Declaration.Variables) {
                    var mods = string.Join(" ",ef.Modifiers.Select(m => m.Text));
                    yield return new MemberInfo {
                        Kind = "event",
                        Name = v.Identifier.Text,
                        Signature = $"{mods} event {ef.Declaration.Type} {v.Identifier.Text}".Trim(),
                        Type = ef.Declaration.Type.ToString(),
                        IsStatic = ef.Modifiers.Any(SyntaxKind.StaticKeyword),
                        IsPublic = true,
                        Attributes = attributes,
                        Summary = summary,
                    Doc = doc,
                        Line = line,
                        File = file,
                    };
                }
                yield break;
            case PropertyDeclarationSyntax p when isPublic:
                yield return new MemberInfo {
                    Kind = "property",
                    Name = p.Identifier.Text,
                    Signature = PropertySignature(p),
                    Type = p.Type.ToString(),
                    DefaultValue = p.Initializer?.Value.ToString(),
                    IsStatic = p.Modifiers.Any(SyntaxKind.StaticKeyword),
                    IsPublic = true,
                    Attributes = attributes,
                    Summary = summary,
                    Doc = doc,
                    Line = line,
                    File = file,
                };
                yield break;
            case IndexerDeclarationSyntax ix when isPublic:
                yield return new MemberInfo {
                    Kind = "indexer",
                    Name = "this[]",
                    Signature = IndexerSignature(ix),
                    Type = ix.Type.ToString(),
                    Parameters = ParameterTypes(ix.ParameterList.Parameters),
                    IsPublic = true,
                    Attributes = attributes,
                    Summary = summary,
                    Doc = doc,
                    Line = line,
                    File = file,
                };
                yield break;
            case MethodDeclarationSyntax m when isPublic:
                yield return new MemberInfo {
                    Kind = "method",
                    Name = m.Identifier.Text+(m.TypeParameterList?.ToString()??""),
                    Signature = Normalize(m.WithBody(null).WithExpressionBody(null)
                        .WithSemicolonToken(default).WithAttributeLists(default).WithoutTrivia()),
                    Type = m.ReturnType.ToString(),
                    Parameters = ParameterTypes(m.ParameterList.Parameters),
                    IsStatic = m.Modifiers.Any(SyntaxKind.StaticKeyword),
                    IsPublic = true,
                    Attributes = attributes,
                    Summary = summary,
                    Doc = doc,
                    Line = line,
                    File = file,
                };
                yield break;
            case ConstructorDeclarationSyntax c when isPublic:
                yield return new MemberInfo {
                    Kind = "constructor",
                    Name = owner.Name,
                    Signature = Normalize(c.WithBody(null).WithExpressionBody(null).WithInitializer(null)
                        .WithSemicolonToken(default).WithAttributeLists(default).WithoutTrivia()),
                    Parameters = ParameterTypes(c.ParameterList.Parameters),
                    IsStatic = c.Modifiers.Any(SyntaxKind.StaticKeyword),
                    IsPublic = true,
                    Attributes = attributes,
                    Summary = summary,
                    Doc = doc,
                    Line = line,
                    File = file,
                };
                yield break;
            case OperatorDeclarationSyntax o when isPublic:
                yield return new MemberInfo {
                    Kind = "operator",
                    Name = "operator "+o.OperatorToken.Text,
                    Signature = Normalize(o.WithBody(null).WithExpressionBody(null)
                        .WithSemicolonToken(default).WithAttributeLists(default).WithoutTrivia()),
                    Type = o.ReturnType.ToString(),
                    Parameters = ParameterTypes(o.ParameterList.Parameters),
                    IsStatic = true,
                    IsPublic = true,
                    Attributes = attributes,
                    Summary = summary,
                    Doc = doc,
                    Line = line,
                    File = file,
                };
                yield break;
            case ConversionOperatorDeclarationSyntax co when isPublic:
                yield return new MemberInfo {
                    Kind = "conversion",
                    Name = $"{co.ImplicitOrExplicitKeyword.Text} operator {co.Type}",
                    Signature = Normalize(co.WithBody(null).WithExpressionBody(null)
                        .WithSemicolonToken(default).WithAttributeLists(default).WithoutTrivia()),
                    Type = co.Type.ToString(),
                    Parameters = ParameterTypes(co.ParameterList.Parameters),
                    IsStatic = true,
                    IsPublic = true,
                    Attributes = attributes,
                    Summary = summary,
                    Doc = doc,
                    Line = line,
                    File = file,
                };
                yield break;
        }
    }

    private static List<string> ParameterTypes(SeparatedSyntaxList<ParameterSyntax> parameters) =>
        [.. parameters.Select(p => string.Join(" ",p.Modifiers.Select(m => m.Text).Append(p.Type?.ToString()??""))
            .Trim())];

    // 本体を取り除き、アクセサーだけを「{ get; set; }」の形で残す。
    private static string PropertySignature(PropertyDeclarationSyntax p) {
        string accessors = p.AccessorList is null
            ? "get;"
            : string.Join(" ",p.AccessorList.Accessors.Select(a =>
                (string.Join(" ",a.Modifiers.Select(m => m.Text))+" "+a.Keyword.Text+";").Trim()));
        string mods = string.Join(" ",p.Modifiers.Select(m => m.Text));
        return $"{mods} {p.Type} {p.Identifier.Text} {{ {accessors} }}".Trim();
    }

    private static string IndexerSignature(IndexerDeclarationSyntax ix) {
        string accessors = ix.AccessorList is null
            ? "get;"
            : string.Join(" ",ix.AccessorList.Accessors.Select(a =>
                (string.Join(" ",a.Modifiers.Select(m => m.Text))+" "+a.Keyword.Text+";").Trim()));
        string mods = string.Join(" ",ix.Modifiers.Select(m => m.Text));
        return $"{mods} {ix.Type} this{ix.ParameterList} {{ {accessors} }}".Trim();
    }

    private static string TypeSignature(BaseTypeDeclarationSyntax t,TypeInfo info,string typeParams) {
        string mods = string.Join(" ",t.Modifiers.Where(m => !m.IsKind(SyntaxKind.PartialKeyword)).Select(m => m.Text));
        string keyword = info.Kind=="record struct" ? "record struct" : info.Kind;
        string bases = t.BaseList is null ? "" : " : "+string.Join(", ",t.BaseList.Types.Select(b => b.ToString()));
        return $"{mods} {keyword} {t.Identifier.Text}{typeParams}{bases}".Trim();
    }

    private static string MergeModifiers(string? current,SyntaxTokenList modifiers) {
        var set = new List<string>((current??"").Split(' ',StringSplitOptions.RemoveEmptyEntries));
        foreach(var m in modifiers) if(!set.Contains(m.Text)) set.Add(m.Text);
        return string.Join(" ",set);
    }

    private static string Normalize(SyntaxNode node) =>
        Regex.Replace(node.NormalizeWhitespace(" ","\n").ToFullString().Replace("\n"," "),@"\s+"," ").Trim();

    private static int LineOf(SyntaxNode node) =>
        node.GetLocation().GetLineSpan().StartLinePosition.Line+1;

    private static List<AttributeInfo> ReadAttributes(SyntaxList<AttributeListSyntax> lists) {
        var result = new List<AttributeInfo>();
        foreach(var list in lists)
        foreach(var a in list.Attributes) {
            string name = a.Name.ToString();
            int dot = name.LastIndexOf('.');
            if(dot>=0) name = name[(dot+1)..];
            if(name.EndsWith("Attribute",StringComparison.Ordinal)) name = name[..^"Attribute".Length];
            result.Add(new AttributeInfo(name,a.ArgumentList is null
                ? null
                : string.Join(", ",a.ArgumentList.Arguments.Select(x => x.ToString()))));
        }
        return result;
    }

    // XML ドキュメントコメントの <summary> を平文にする（<see cref="X"/> は X、<c>x</c> は x）。
    private static string? ReadSummary(SyntaxNode node) {
        var doc = node.GetLeadingTrivia()
            .Select(t => t.GetStructure())
            .OfType<DocumentationCommentTriviaSyntax>()
            .LastOrDefault();
        if(doc is null) return null;
        string raw = string.Join("\n",doc.ToFullString().Split('\n')
            .Select(l => Regex.Replace(l,@"^\s*///\s?","")));
        try {
            var root = XElement.Parse("<doc>"+raw+"</doc>",LoadOptions.PreserveWhitespace);
            var summary = root.Element("summary");
            if(summary is null) return null;
            string text = string.Concat(summary.Nodes().Select(FlattenXml));
            text = Regex.Replace(text,@"[ \t]*\n[ \t]*","\n").Trim();
            return text.Length==0 ? null : text;
        }
        catch(System.Xml.XmlException) {
            var m = Regex.Match(raw,@"<summary>(.*?)</summary>",RegexOptions.Singleline);
            return m.Success ? m.Groups[1].Value.Trim() : null;
        }
    }

    // XML ドキュメントコメントの remarks、param、returns、exception を平文にする。どれも無ければ null。
    private static DocInfo? ReadDoc(SyntaxNode node) {
        var trivia = node.GetLeadingTrivia()
            .Select(t => t.GetStructure())
            .OfType<DocumentationCommentTriviaSyntax>()
            .LastOrDefault();
        if(trivia is null) return null;
        string raw = string.Join("\n",trivia.ToFullString().Split('\n')
            .Select(l => Regex.Replace(l,@"^\s*///\s?","")));
        XElement root;
        try { root = XElement.Parse("<doc>"+raw+"</doc>",LoadOptions.PreserveWhitespace); }
        catch(System.Xml.XmlException) { return null; }
        static string Flat(XElement e) =>
            Regex.Replace(string.Concat(e.Nodes().Select(FlattenXml)),@"[ \t]*\n[ \t]*","\n").Trim();
        var info = new DocInfo();
        bool any = false;
        if(root.Element("remarks") is { } remarks) { info.Remarks = Flat(remarks); any = true; }
        if(root.Element("returns") is { } returns) { info.Returns = Flat(returns); any = true; }
        foreach(var p in root.Elements("param")) {
            if((string?)p.Attribute("name") is { } name) { info.Params[name] = Flat(p); any = true; }
        }
        foreach(var e in root.Elements("exception")) {
            string cref = (string?)e.Attribute("cref") is { } c ? StripCref(c) : "";
            info.Exceptions.Add((cref+" "+Flat(e)).Trim());
            any = true;
        }
        return any ? info : null;
    }

    private static string FlattenXml(XNode node) => node switch {
        XText text => text.Value,
        XElement e when e.Name.LocalName is "see" or "seealso" =>
            (string?)e.Attribute("cref") is { } cref ? StripCref(cref)
            : (string?)e.Attribute("langword")??(string?)e.Attribute("href")??e.Value,
        XElement e when e.Name.LocalName is "paramref" or "typeparamref" => (string?)e.Attribute("name")??"",
        XElement e => string.Concat(e.Nodes().Select(FlattenXml)),
        _ => "",
    };

    private static string StripCref(string cref) {
        int colon = cref.IndexOf(':');
        return colon==1 ? cref[2..] : cref;
    }

    private static readonly Regex ShaderName = new(@"^\s*Shader\s+""([^""]+)""",RegexOptions.Multiline|RegexOptions.Compiled);
    private static readonly Regex ShaderPropertyLine = new(
        @"^\s*(?<attrs>(?:\[[^\]]*\]\s*)*)(?<name>_\w+)\s*\(\s*""(?<display>[^""]*)""\s*,\s*(?<type>\w+(?:\s*\([^)]*\))?)\s*\)\s*=\s*(?<default>.+?)\s*$",
        RegexOptions.Compiled);
    private static readonly Regex KeywordPragma = new(
        @"^\s*#\s*pragma\s+(?<pragma>(?:multi_compile|shader_feature|dynamic_branch)\w*)\s+(?<keywords>[^/\r\n]+)",
        RegexOptions.Compiled);
    private static readonly Regex LightModeTag = new(@"""LightMode""\s*=\s*""([^""]+)""",RegexOptions.Compiled);

    private static List<ShaderKeywordSet> ReadKeywordSets(string[] lines,string relative) {
        var result = new List<ShaderKeywordSet>();
        for(int i = 0;i<lines.Length;i++) {
            var m = KeywordPragma.Match(lines[i]);
            if(!m.Success) continue;
            var keywords = m.Groups["keywords"].Value.Split([' ','\t'],StringSplitOptions.RemoveEmptyEntries).ToList();
            result.Add(new ShaderKeywordSet(m.Groups["pragma"].Value,keywords,relative,i+1));
        }
        return result;
    }

    // Omni 自身の Shader（.shader）から、名前、Properties、キーワードの宣言、Pass の LightMode を集める。
    private static List<ShaderInfo> ExtractShaders(string omni,string assetRoot) {
        var result = new List<ShaderInfo>();
        foreach(string sub in ShaderRoots) {
            string dir = Path.Combine(assetRoot,sub);
            if(!Directory.Exists(dir)) continue;
            foreach(string file in Directory.EnumerateFiles(dir,"*.shader",SearchOption.AllDirectories)
                         .OrderBy(p => p,StringComparer.Ordinal)) {
                string relative = Path.GetRelativePath(omni,file).Replace('\\','/');
                string text = File.ReadAllText(file);
                string[] lines = text.Replace("\r\n","\n").Split('\n');
                var name = ShaderName.Match(text);
                if(!name.Success) continue;
                var info = new ShaderInfo { Name = name.Groups[1].Value,File = relative };
                // Properties { ... } の中だけを読む（波括弧の深さで終わりを決める）。
                int depth = 0;
                bool inProperties = false;
                bool opened = false;
                for(int i = 0;i<lines.Length;i++) {
                    string line = Regex.Replace(lines[i],@"//.*$","");
                    if(!inProperties) {
                        if(!Regex.IsMatch(line,@"^\s*Properties\b")) continue;
                        inProperties = true;
                    }
                    // 既定値の {}（テクスチャの "white" {} など）は深さに数えない。
                    string structural = Regex.Replace(line,@"\{\s*\}","");
                    var p = ShaderPropertyLine.Match(line);
                    if(p.Success&&depth==1) {
                        var attrs = Regex.Matches(p.Groups["attrs"].Value,@"\[([^\]]*)\]").Select(a => a.Groups[1].Value).ToList();
                        info.Properties.Add(new ShaderProperty(p.Groups["name"].Value,p.Groups["display"].Value,
                            Regex.Replace(p.Groups["type"].Value,@"\s+",""),p.Groups["default"].Value.Trim(),attrs,i+1));
                    }
                    int opens = structural.Count(c => c=='{');
                    int closes = structural.Count(c => c=='}');
                    if(opens>0) opened = true;
                    depth += opens-closes;
                    if(opened&&depth<=0) break;
                }
                info.KeywordSets = ReadKeywordSets(lines,relative);
                info.Passes = [.. LightModeTag.Matches(text).Select(m => m.Groups[1].Value).Distinct(StringComparer.Ordinal)];
                result.Add(info);
            }
        }
        return result;
    }

    private static bool IsShaderDefinition(string line,string name) =>
        Regex.IsMatch(line,$@"^\s*#\s*define\s+{Regex.Escape(name)}\b")||
        Regex.IsMatch(line,$@"^\s*(?:uniform\s+)?(?:float|half|int|uint|bool)[1-4]?(?:x[1-4])?\s+{Regex.Escape(name)}\s*[;\[]");

    private static readonly Regex HlslFunction = new(
        // 戻り値は組み込みの型か、大文字で始まる構造体の名前（RadialMapSample など）。
        @"^[ \t]*(?:inline[ \t]+)?(?<ret>void|bool|int|uint|float[1-4]?(?:x[1-4])?|half[1-4]?(?:x[1-4])?|real[1-4]?|[A-Z][A-Za-z0-9]*)[ \t]+(?<name>[A-Za-z_]\w*)[ \t]*\((?<params>[^)]*)\)",
        RegexOptions.Multiline|RegexOptions.Compiled);

    private static readonly Regex ShaderIdentifier = new(
        @"\b(?:_OmniRadialCamera_\w+|_RadialGlobal_\w+|OMNI_RADIAL_\w+|OMNI_BRG_\w+|OMNI_VFX_\w+)\b",
        RegexOptions.Compiled);

    // HLSL の関数の宣言と、Shader 向けの識別子（グローバルのプロパティと #define）を集める。
    private static HlslInfo ExtractHlsl(string omni,string assetRoot) {
        var info = new HlslInfo();
        string includeDir = Path.Combine(assetRoot,"Runtime","Sharders");
        if(Directory.Exists(includeDir)) {
            foreach(string file in Directory.EnumerateFiles(includeDir,"*.hlsl").OrderBy(p => p,StringComparer.Ordinal)) {
                string relative = Path.GetRelativePath(omni,file).Replace('\\','/');
                string text = File.ReadAllText(file);
                info.Includes.Add(relative);
                info.KeywordSets.AddRange(ReadKeywordSets(text.Replace("\r\n","\n").Split('\n'),relative));
                foreach(Match m in HlslFunction.Matches(text)) {
                    int line = text[..m.Index].Count(c => c=='\n')+1;
                    string parameters = Regex.Replace(m.Groups["params"].Value,@"\s+"," ").Trim();
                    info.Functions.Add(new HlslFunction(relative,m.Groups["name"].Value,m.Groups["ret"].Value,
                        parameters,line));
                }
            }
        }
        // 識別子の場所は、HLSL の定義（#define や変数の宣言）を優先し、無ければ最初に現れた所にする。
        var seen = new SortedDictionary<string,Location>(StringComparer.Ordinal);
        var fallback = new SortedDictionary<string,Location>(StringComparer.Ordinal);
        foreach(string sub in ShaderRoots) {
            string dir = Path.Combine(assetRoot,sub);
            if(!Directory.Exists(dir)) continue;
            foreach(string file in Directory.EnumerateFiles(dir,"*.*",SearchOption.AllDirectories)
                         .Where(p => p.EndsWith(".hlsl")||p.EndsWith(".cs")||p.EndsWith(".shader"))
                         .OrderBy(p => p.EndsWith(".hlsl") ? 0 : p.EndsWith(".shader") ? 1 : 2)
                         .ThenBy(p => p,StringComparer.Ordinal)) {
                bool shaderSource = !file.EndsWith(".cs");
                string relative = Path.GetRelativePath(omni,file).Replace('\\','/');
                string[] lines = File.ReadAllLines(file);
                for(int i = 0;i<lines.Length;i++)
                foreach(Match m in ShaderIdentifier.Matches(lines[i])) {
                    var location = new Location(relative,i+1);
                    if(shaderSource&&IsShaderDefinition(lines[i],m.Value)) seen.TryAdd(m.Value,location);
                    fallback.TryAdd(m.Value,location);
                }
            }
        }
        foreach(var (name,location) in fallback) seen.TryAdd(name,location);
        info.Identifiers = seen;
        return info;
    }
}

internal sealed record SourceInfo(string? ProductVersion);

internal sealed record Location(string File,int Line);

internal sealed record AttributeInfo(string Name,string? Arguments);

internal sealed record HlslFunction(string File,string Name,string ReturnType,string Parameters,int Line);

internal sealed class HlslInfo {
    public List<string> Includes { get; set; } = [];
    public List<HlslFunction> Functions { get; set; } = [];
    public List<ShaderKeywordSet> KeywordSets { get; set; } = [];
    public SortedDictionary<string,Location> Identifiers { get; set; } = new(StringComparer.Ordinal);
}

internal sealed class ApiDocument {
    public required SourceInfo Source { get; init; }
    public required List<TypeInfo> Types { get; init; }
    public required HlslInfo Hlsl { get; init; }
    public required List<ShaderInfo> Shaders { get; init; }
}

internal sealed record ShaderProperty(string Name,string DisplayName,string Type,string Default,List<string> Attributes,int Line);

internal sealed record ShaderKeywordSet(string Pragma,List<string> Keywords,string File,int Line);

internal sealed class ShaderInfo {
    public required string Name { get; init; }
    public required string File { get; init; }
    public List<ShaderProperty> Properties { get; set; } = [];
    public List<ShaderKeywordSet> KeywordSets { get; set; } = [];
    public List<string> Passes { get; set; } = [];
}

internal sealed class DocInfo {
    public string? Remarks { get; set; }
    public SortedDictionary<string,string> Params { get; set; } = new(StringComparer.Ordinal);
    public string? Returns { get; set; }
    public List<string> Exceptions { get; set; } = [];
}

internal sealed class TypeInfo {
    public required string FullName { get; init; }
    public required string Name { get; init; }
    public required string Namespace { get; init; }
    public required string Kind { get; init; }
    public required string Assembly { get; init; }
    public string? DeclaringType { get; init; }
    public string? Modifiers { get; set; }
    public string? Signature { get; set; }
    public string? BaseList { get; set; }
    public string? Summary { get; set; }
    public DocInfo? Doc { get; set; }
    public List<AttributeInfo> Attributes { get; set; } = [];
    public List<Location> Files { get; set; } = [];
    public List<MemberInfo> Members { get; set; } = [];
}

internal sealed class MemberInfo {
    public required string Kind { get; init; }
    public required string Name { get; init; }
    public required string Signature { get; init; }
    public string? Type { get; init; }
    public List<string>? Parameters { get; init; }
    public string? DefaultValue { get; init; }
    public bool IsStatic { get; init; }
    public bool IsPublic { get; init; }
    public bool Serialized { get; init; }
    public List<AttributeInfo> Attributes { get; init; } = [];
    public string? Summary { get; init; }
    public DocInfo? Doc { get; init; }
    public required string File { get; init; }
    public int Line { get; init; }
}
