using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Omni.Verification;
using UnityEngine;
using Scalar = Omni.Logical.Scalar;

namespace Omni.Editor.Manager.Tests
{
    public sealed partial class LargeWorldProductStudy
    {
        const int PhaseCount = 128;
        // Greater than the D24 step at 50 km so the GPU output can independently
        // distinguish the locations. The D10 motion sequence is measured separately.
        const float PhaseSpacing = .421173f;
        int frontDepthBits;
        Dictionary<(int front, int back), int> depthPairs;

        IEnumerator PhaseSearch()
        {
            var args = Environment.GetCommandLineArgs();
            int index = Array.IndexOf(args, "-productPhaseDistance");
            double center = distance;
            if (index >= 0)
            {
                Check(six && index == Array.LastIndexOf(args,"-productPhaseDistance") && index+1 < args.Length &&
                    double.TryParse(args[index+1], System.Globalization.NumberStyles.Float,
                        System.Globalization.CultureInfo.InvariantCulture, out center) &&
                    center >= 50000 && center <= Math.Pow(2,95)*.8, "Invalid phase distance");
                if (radial && args.Contains("-productScaled"))
                {
                    float scale = (float)(50000/center);
                    var rc = camera.GetComponent<RadialCamera>();
                    rc.SetViewScale(scale);
                    Check(Math.Abs(rc.EffectiveLog2ViewScale - Math.Log(scale,2)) < 1e-4, "Unexpected phase scale");
                }
                // For clipped standard geometry, verify the attachment at the authored distance only.
                if (radial || center < camera.farClipPlane) AtDistance(center);
                yield return null;
            }
            var logical = camera.GetComponent<Omni.Logical.Transform>();
            Vector3 initial = camera.transform.localPosition;
            double quantum = (double)BitConverter.Int32BitsToSingle(BitConverter.SingleToInt32Bits((float)distance)+1)-distance;
            bool append = File.Exists(root + "/phase-scan.csv");
            using var points = new StreamWriter(root + "/phase-points.csv", append);
            using var pairs = mode == "d32" && OmniCameraDepthSampling.UseH2
                ? new StreamWriter(root + "/phase-depth-pairs.csv") : null;
            pairs?.WriteLine("iteration,sample,frontBits,backBits,pixels");
            using var scan = new StreamWriter(root + "/phase-scan.csv", append) { AutoFlush = true };
            if (!append)
            {
                points.WriteLine(DepthRecordColumns.PhasePoints);
                scan.WriteLine(DepthRecordColumns.PhaseScan);
            }
            Frame(true,true);
            yield return null;
            DepthPhaseGrid grid = null;
            if (six)
            {
                double near = camera.nearClipPlane, far = camera.farClipPlane, scale = 0;
                if (radial)
                {
                    Check(RadialGlobalRenderSystem.TryGetSharedCameraPacket(camera.GetEntityId(), out var packet),
                        "Missing phase configuration");
                    near = packet.LogicalNearClip;
                    far = packet.LogicalFarClip;
                    scale = camera.GetComponent<RadialCamera>().EffectiveLog2ViewScale;
                }
                grid = new DepthPhaseGrid(mode, !radial && center >= far ? center : distance, near, far, scale);
                string plan = root + "/phase-grid.csv";
                if (!File.Exists(plan)) File.WriteAllText(plan, DepthPhaseGrid.Header + "\n");
                File.AppendAllText(plan, grid.Record() + "\n");
                if (grid.State == "FarClip") yield break;
                if (grid.State != "Ready")
                {
                    var control = Observe(Place(0), 0, 0, root);
                    Check(control.overlap >= 100, "Missing phase control");
                    File.AppendAllText(root + "/phase-limits.csv", $"{mode},{grid.State},{control.overlap},{frontDepthBits},{control.error:R}\n");
                    yield break;
                }
            }
            double fail = 0, pass = double.NaN, request = 0;
            double failError = 1, passError = 0;
            bool irregular = false;
            for (int step = 0; step < 32; step++)
            {
                double actual = Place(request);
                Check(step == 0 || actual > fail && (double.IsNaN(pass) || actual < pass), "Phase gap did not advance");
                var packets = new HashSet<Vector4>();
                var gpu = new HashSet<int>();
                var errors = new double[PhaseCount];
                var overlap = new int[PhaseCount];
                for (int i = 0; i < PhaseCount; i++)
                {
                    float x = six ? grid.Offset[i] : (i - (PhaseCount - 1) * .5f) * PhaseSpacing;
                    if (radial)
                    {
                        logical.LocalPosition = new Omni.Logical.Vector3(LogicalValue(x),Scalar.Zero,Scalar.Zero);
                        logical.SyncUnityTransform();
                    }
                    else camera.transform.localPosition = initial + Vector3.right * x;
                    yield return null;
                    if (pairs != null)
                    {
                        depthPairs ??= new Dictionary<(int front, int back), int>();
                        depthPairs.Clear();
                    }
                    var p = Observe(actual,request,-1,root,needMap:false);
                    if (pairs != null)
                    {
                        Check(depthPairs.Values.Sum() == p.overlap, "Missing depth pair pixels");
                        foreach (var entry in depthPairs)
                            pairs.WriteLine($"{step},{i},{entry.Key.front},{entry.Key.back},{entry.Value}");
                    }
                    Check(p.overlap >= 100, $"Phase overlap {p.overlap} at {mode}/{step}/{i}");
                    if (step == 0)
                        Check(p.ordered == 0 && p.reversed == 0 && p.wrong == p.overlap && p.wrongReverse == 0,
                            $"Invalid phase control at {mode}/{i}");
                    Vector4 input;
                    if (radial)
                    {
                        Check(RadialGlobalRenderSystem.TryGetSharedCameraPacket(camera.GetEntityId(),out var packet)
                            && packet.HasLogicalCenter, "Missing phase camera packet");
                        input = packet.OriginRelative;
                    }
                    else input = camera.worldToCameraMatrix.GetColumn(3);
                    packets.Add(input);
                    gpu.Add(frontDepthBits);
                    errors[i] = p.error;
                    overlap[i] = p.overlap;
                    points.WriteLine($"{mode},{brg && radial},{step},{i},{request:R},{actual:R},{x:R},{distance-x:R},{input.x:R},{input.y:R},{input.z:R},{input.w:R},{frontDepthBits},{p.overlap},{p.wrong},{p.wrongReverse},{p.ordered},{p.overlap-p.ordered-p.reversed},{p.reversed},{p.error:R},{jsonFrame}");
                }
                points.Flush();
                pairs?.Flush();
                Check(packets.Count == PhaseCount && (six ? !gpu.Contains(0) : gpu.Count == PhaseCount),
                    $"Invalid phase input or output {mode}: packets={packets.Count} GPU={gpu.Count}");
                var stats = DepthPhaseSummary.Calculate(errors,overlap);
                double error = stats.Mean;
                irregular |= error > failError || error < passError;
                if (error > phaseThreshold) { fail = actual; failError = error; }
                else { pass = actual; passError = error; }
                bool limited = !radial && pass - fail <= quantum;
                bool done = limited || fail > 0 && pass - fail <= pass / 256;
                string state = step == 0 ? "Control" : !done ? "Searching" :
                    limited ? "FloatInputLimit" : irregular ? "NonMonotonic" : "Bracketed";
                scan.WriteLine($"{mode},{brg && radial},{step},{request:R},{actual:R},{stats.Count},{packets.Count},{gpu.Count},{stats.Mean:R},{stats.Weighted:R},{stats.Median:R},{stats.Best:R},{stats.Worst:R},{stats.P90:R},{stats.P95:R},{stats.P99:R},{stats.Variance:R},{fail:R},{pass:R},{state}");
                if (done) yield break;
                // The model only seeds the search. Every bound comes from measured errors.
                double seed = six ? Math.Max(radial ? 0 : quantum, grid.Step * (1 - 2 * phaseThreshold)) :
                    !radial ? quantum : mode == "d24" ? .1 : .0016;
                request = step == 0 ? seed :
                    double.IsNaN(pass) ? actual * 2 : (fail + pass) * .5;
            }
            throw new InvalidOperationException($"Statistical {DepthErrorMetric.Name(phaseThreshold)} did not converge");
        }
    }
}
