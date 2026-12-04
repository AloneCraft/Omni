using System;
using System.IO;
using Omni.VersionedConversion;

internal static class Program
{
    private static int s_Passed;

    private static void Check(bool condition, string name)
    {
        if (!condition) throw new InvalidOperationException(name);
        s_Passed++;
        Console.WriteLine("PASS " + name);
    }

    private static void Main(string[] args)
    {
        string revision = "123456789abc";
        string firstHash = new string('a', 64);
        string secondHash = new string('b', 64);
        var urp = new PackageIdentity("com.unity.render-pipelines.universal", "17.6.0", firstHash);
        var graph = new PackageIdentity("com.unity.shadergraph", "17.6.0", secondHash);
        var first = new ConverterCandidate("first", "6000.6.6f1", revision, "6.6.6f1", true, new[] { urp, graph });
        var second = new ConverterCandidate("second", "6000.6.6f1", revision, "6.6.6f1", true, new[] { urp, graph });

        Check(VersionedConverterSelection.TryGetFolderName("6000.0.85f2", out string folder) && folder == "6.0.85f2", "folder f2");
        Check(VersionedConverterSelection.TryGetFolderName("6000.3.28f1", out folder) && folder == "6.3.28f1", "folder f1");
        Check(!VersionedConverterSelection.TryGetFolderName("6000.6.6a1", out folder), "prerelease rejected");
        Check(!VersionedConverterSelection.TryGetFolderName("6000.06.6f1", out folder), "noncanonical folder rejected");
        Check(VersionedConverterSelection.TryGetEditorRevision("6000.6.8f1", "6000.6.8f1 (237b6593792b)", out string observedRevision) && observedRevision == "237b6593792b", "full Editor revision parsed");
        Check(!VersionedConverterSelection.TryGetEditorRevision("6000.6.8f1", "6000.6.7f1 (237b6593792b)", out _), "full Editor version mismatch rejected");
        Check(!VersionedConverterSelection.TryGetEditorRevision("6000.6.8f1", "6000.6.8f1", out _), "full Editor revision missing rejected");
        Check(!VersionedConverterSelection.TryGetEditorRevision("6000.6.8f1", "6000.6.8f1 (237b6593792z)", out _), "malformed Editor revision rejected");
        Check(VersionedConverterSelection.TrySelect(new[] { first }, "6000.6.6f1", revision, new[] { urp, graph }, null, out var selected, out var reason) && selected == first, "exact match");
        Check(VersionedConverterSelection.TrySelect(new[] { first }, "6000.6.6f1", revision.ToUpperInvariant(), new[] { urp, graph }, null, out selected, out reason), "revision hex case ignored");
        Check(!VersionedConverterSelection.TrySelect(new[] { first }, "6000.6.6f1", "000000000000", new[] { urp, graph }, null, out selected, out reason) && selected == null && reason.Contains("revision"), "different revision rejected");
        Check(!VersionedConverterSelection.TrySelect(new[] { first }, "6000.6.6f1", null, new[] { urp, graph }, null, out selected, out reason) && selected == null, "missing revision rejected");
        Check(!VersionedConverterSelection.TrySelect(new[] { first }, "6000.6.6f1", "123456789abz", new[] { urp, graph }, null, out selected, out reason), "invalid revision rejected");
        var missingRevision = new ConverterCandidate("bad-revision", "6000.6.6f1", null, "6.6.6f1", true, new[] { urp });
        Check(!VersionedConverterSelection.TrySelect(new[] { missingRevision }, "6000.6.6f1", revision, new[] { urp }, null, out selected, out reason), "candidate without revision rejected");
        Check(!VersionedConverterSelection.TrySelect(new[] { first }, "6000.6.7f1", revision, new[] { urp, graph }, null, out selected, out reason) && selected == null, "unknown patch");
        Check(!VersionedConverterSelection.TrySelect(new[] { first }, "6000.6.6f1", revision, new[] { urp }, null, out selected, out reason), "missing dependency");
        Check(reason.Contains("com.unity.shadergraph"), "missing dependency identified");
        Check(!VersionedConverterSelection.TrySelect(new[] { first }, "6000.6.6f1", revision, new[] { graph }, null, out selected, out reason), "missing URP");
        Check(!VersionedConverterSelection.TrySelect(new[] { first }, "6000.6.6f1", revision, new[] { new PackageIdentity(urp.Name, "17.7.0", firstHash), graph }, null, out selected, out reason), "wrong version");
        Check(reason.Contains("6000.6.6f1") && reason.Contains("17.7.0") && reason.Contains("17.6.0") && reason.Contains(urp.Name), "version mismatch explained");
        Check(!VersionedConverterSelection.TrySelect(new[] { first }, "6000.6.6f1", revision, new[] { new PackageIdentity(urp.Name, "17.6.0", secondHash), graph }, null, out selected, out reason), "wrong content");
        Check(reason.Contains(urp.Name) && reason.Contains(secondHash), "content mismatch explained");
        Check(!VersionedConverterSelection.TrySelect(new[] { first, second }, "6000.6.6f1", revision, new[] { urp, graph }, "first", out selected, out reason)
            && selected == null, "ambiguous despite manual request");
        Check(!VersionedConverterSelection.TrySelect(new[] { first }, "6000.6.6f1", revision, new[] { urp, graph }, "second", out selected, out reason), "wrong manual request");
        Check(!VersionedConverterSelection.TrySelect(new[] { new ConverterCandidate("unqualified", "6000.6.6f1", revision, "6.6.6f1", false, new[] { urp }) }, "6000.6.6f1", revision, new[] { urp }, null, out selected, out reason), "unqualified");
        Check(reason.Contains("not qualified"), "unqualified reason explained");
        Check(!VersionedConverterSelection.TrySelect(new[] { first }, "6000.6.6f1", revision, new[] { urp, urp, graph }, null, out selected, out reason), "duplicate package");
        Check(!VersionedConverterSelection.TrySelect(new[] { first, first }, "6000.6.6f1", revision, new[] { urp, graph }, null, out selected, out reason), "duplicate identifier");
        var olderPatch = new ConverterCandidate("old", "6000.6.5f1", "abcdefabcdef", "6.6.5f1", true, new[] { urp, graph });
        Check(VersionedConverterSelection.TrySelect(new[] { olderPatch, first }, "6000.6.6f1", revision, new[] { urp, graph }, null, out selected, out reason)
            && selected == first, "installed patch selects its own converter in a shared catalog");
        Check(VersionedConverterSelection.TrySelect(new[] { first, olderPatch }, "6000.6.5f1", "abcdefabcdef", new[] { urp, graph }, null, out selected, out reason)
            && selected == olderPatch, "earlier installed patch selects its own converter");
        Check(!VersionedConverterSelection.TrySelect(new[] { first, olderPatch }, "6000.6.7f1", revision, new[] { urp, graph }, null, out selected, out reason)
            && selected == null && reason.Contains("No qualified converter"), "same-series candidates do not cover an unregistered patch");
        Check(!VersionedConverterSelection.TrySelect(new[] { olderPatch, first, second }, "6000.6.6f1", revision, new[] { urp, graph }, null, out selected, out reason)
            && selected == null && reason.Contains("Multiple qualified converters"), "same-series catalog rejects two exact matches");
        var otherLine = new ConverterCandidate("other", "6000.3.28f1", revision, "6.3.28f1", true, new[] { urp, graph });
        Check(VersionedConverterSelection.TrySelect(new[] { first, otherLine }, "6000.6.6f1", revision, new[] { urp, graph }, null, out selected, out reason) && selected == first, "independent Unity lines allowed");
        Check(!VersionedConverterSelection.TrySelect(new[] { new ConverterCandidate("bad", "6000.6.6f1", revision, "6.6.6", true, new[] { urp }) }, "6000.6.6f1", revision, new[] { urp }, null, out selected, out reason), "missing suffix in folder");
        var catalog = new VersionedConverterCatalog<object>();
        var firstConverter = new object();
        var secondConverter = new object();
        Check(!catalog.TryResolve("6000.6.6f1", revision, new[] { urp, graph }, null, out var resolved, out reason), "empty catalog rejected");
        IDisposable firstHandle = catalog.Register(first, firstConverter);
        Check(catalog.TryResolve("6000.6.6f1", revision, new[] { urp, graph }, null, out resolved, out reason) && ReferenceEquals(resolved, firstConverter), "registered converter selected");
        Check(!catalog.TryResolve("6000.6.6f1", "ffffffffffff", new[] { urp, graph }, null, out resolved, out reason) && resolved == null, "catalog rechecks revision");
        IDisposable secondHandle = catalog.Register(second, secondConverter);
        Check(!catalog.TryResolve("6000.6.6f1", revision, new[] { urp, graph }, "first", out resolved, out reason) && resolved == null, "catalog duplicate fails closed");
        firstHandle.Dispose();
        firstHandle.Dispose();
        Check(catalog.TryResolve("6000.6.6f1", revision, new[] { urp, graph }, null, out resolved, out reason) && ReferenceEquals(resolved, secondConverter), "dispose removes only its registration");
        Check(!catalog.TryResolve("6000.6.6f1", revision, new[] { urp }, null, out resolved, out reason), "catalog rechecks changed environment");
        secondHandle.Dispose();
        Check(!catalog.TryResolve("6000.6.6f1", revision, new[] { urp, graph }, null, out resolved, out reason), "catalog empty after disposal");
        if (args.Length != 1 || Directory.Exists(args[0]) || File.Exists(args[0]))
            throw new InvalidOperationException("Supply a new dedicated directory for package digest controls.");
        string root = Path.GetFullPath(args[0]);
        Directory.CreateDirectory(Path.Combine(root, "nested"));
        File.WriteAllText(Path.Combine(root, "alpha.txt"), "one");
        File.WriteAllText(Path.Combine(root, "nested", "beta.txt"), "two");
        string original = PackageContentDigest.Compute(root);
        Check(original == "1e9e56d761433824300d23d0962fcd20d43313f338ea9af4b17274632982543c", "package digest independent reference");
        Check(original == Omni.NativeDraw.Generation.GrassPackageDigest.Compute(root), "package digest agrees with Grass profile algorithm");
        Check(PackageContentDigest.Compute(root) == original, "package digest repeatable");
        File.WriteAllText(Path.Combine(root, "alpha.txt"), "ONE");
        Check(PackageContentDigest.Compute(root) != original, "package content change detected");
        File.WriteAllText(Path.Combine(root, "alpha.txt"), "one");
        File.WriteAllText(Path.Combine(root, "extra.txt"), "new");
        Check(PackageContentDigest.Compute(root) != original, "package file addition detected");
        bool missingRejected = false;
        try { PackageContentDigest.Compute(Path.Combine(root, "missing")); }
        catch (DirectoryNotFoundException) { missingRejected = true; }
        Check(missingRejected, "missing package directory rejected");
        Console.WriteLine("PASSED " + s_Passed);
    }
}

