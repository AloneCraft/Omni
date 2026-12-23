namespace Omni.Developer;

// Only generate isolated study sources. Never install an experimental backend in the product.
internal static class DepthAnchorProbe
{
    // Strict equality regression for the single-camera six-format two-board fixture.
    // No timing data from replay: each draw recreates the two residents.
    public static void CheckReplay(string output,string baseline,string baseLog,string trial,string trialLog)
    {
        static string[] Lines(string dir,string name) => File.ReadAllLines(Path.Combine(dir,name));
        static void Verify(string dir,string log,bool replay)
        {
            var run=new DirectoryInfo(dir).Name;
            var lines=File.ReadAllLines(log);
            foreach (string flag in new[]{"-force-d3d12","-productSix","-productBrg","-productPhase"})
                if (!lines.Contains(flag)) throw new InvalidDataException($"{run}: missing {flag}");
            if (lines.Contains("-brgAnchorD")!=replay || lines.Contains("-brgAnchorReplay")!=replay ||
                !lines.Contains("LargeWorld product saved TestResults/LargeWorldProduct/"+run) ||
                !lines.Any(l=>l.Contains("Version:") && l.Contains("Direct3D 12")))
                throw new InvalidDataException($"{run}: incorrect backend, device or run log");
            var points=Lines(dir,"phase-points.csv");
            int expected=0;
            foreach (string mode in new[]{"d16","d24","d32"})
            {
                int count=points.Count(p=>p.StartsWith(mode+",True,",StringComparison.Ordinal));
                if (count<256 || count%128!=0 ||
                    !Lines(dir,"phase-scan.csv").Any(s=>s.StartsWith(mode+",True,",StringComparison.Ordinal) &&
                        s.EndsWith(",Bracketed",StringComparison.Ordinal)))
                    throw new InvalidDataException($"{run}: missing phase boundary for {mode}");
                // One visibility control per format, four renders per camera sample.
                expected+=1+4*count;
            }
            var records=lines.Where(l=>l.StartsWith("H2_ANCHOR_D ",StringComparison.Ordinal)).ToArray();
            if (records.Length!=(replay?expected:0) ||
                records.Any(l=>l!="H2_ANCHOR_D count=2 builds=1 bytes=320 dispatches=1"))
                throw new InvalidDataException($"{run}: compute coverage invalid ({records.Length} records)");
            Console.WriteLine($"{run}: {records.Length} verified compute dispatches");
        }
        Verify(baseline,baseLog,false);
        Verify(trial,trialLog,true);
        DepthPhaseReport.Write(output,[Path.Combine(baseline,"phase-scan.csv"),Path.Combine(trial,"phase-scan.csv")]);
        foreach (var file in new[]{"device.txt","formats.csv","phase-grid.csv","phase-scan.csv","phase-points.csv"})
        {
            var a=Lines(baseline,file);
            var b=Lines(trial,file);
            for (int i=0;i<Math.Max(a.Length,b.Length);i++)
                if (i>=a.Length || i>=b.Length || a[i]!=b[i])
                    throw new InvalidDataException($"{file}:{i+1}: A/D mismatch");
        }
        Console.WriteLine("Exact two-board replay matched including depth codes and both draw orders.");
    }

    public static void Generate()
    {
        const string folder="Assets/Omni/Core/Runtime/BatchRendering";
        const string source=folder+"/RadialSceneBatchBackend.Data.cs";
        const string probe="Assets/Developer/Verification/Core/Editor/H2RelativeProbe~/";
        const string output="TestResults/D32Lab/AnchorOverlay/";
        const string call="return TryUploadCameraRelativeTransforms(\n                    cameraPacketSlot,\n                    in packet.LogicalCenter);";
        const string dispose="m_Buffer?.Dispose(); m_Buffer = null;";
        var data=File.ReadAllText(source).ReplaceLineEndings("\n");
        if (data.Split(call).Length!=2 || data.Split(dispose).Length!=2)
            throw new InvalidDataException("Camera upload or disposal changed. Review D probe integration.");
        data=data.Replace(call,"#if UNITY_EDITOR\n                if (useD) return UploadD(cameraPacketSlot,in packet.LogicalCenter);\n#endif\n                "+call)
            .Replace(dispose,"#if UNITY_EDITOR\n            ReleaseD();\n#endif\n            "+dispose);
        Directory.CreateDirectory(output+folder);
        File.WriteAllText(output+source,data);
        File.Copy(probe+"RelativeD.cs.txt",output+folder+"/RelativeD.cs",true);
        File.Copy(probe+"RelativeD.compute",output+"Assets/RelativeD.compute",true);
        Console.WriteLine(Path.GetFullPath(output));
    }
}
