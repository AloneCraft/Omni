using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Omni.Verification;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;

namespace Omni.Editor.Manager.Tests
{
    public sealed class H2PlateWindow : EditorWindow
    {
        [MenuItem("Omni/Verification/LargeWorld Depth Resolution")]
        public static void Open() => GetWindow<H2PlateWindow>("LargeWorld E25").Show();

        public static void VerifyOverview()
        {
            Comparison.VerifyOverview();
            if (!Application.isBatchMode) return;
            var scene = UnityEditor.SceneManagement.EditorSceneManager.OpenScene(ScenePath);
            var probe = new LiveProbe();
            void Expect(double distance, double gap)
            {
                if (!probe.Read(out double d,out double g) || Math.Abs(d-distance) > 1e-6 || Math.Abs(g-gap) > 1e-10)
                    throw new InvalidDataException($"Live depth {d:R} gap {g:R}, expected {distance:R} / {gap:R}");
                Debug.Log($"LargeWorld live depth={d:R} gap={g:R}");
            }
            Expect(50000,.05078125);
            var camera = scene.GetRootGameObjects().Single(o => o.name == "Main Camera");
            var shift = camera.GetComponent("FloatingOriginShift");
            if (shift.GetType().GetMethod("ShiftIfNeeded").Invoke(shift,null) is not true)
                throw new InvalidOperationException("Origin did not shift");
            Expect(50000,.05078125);
            camera.transform.position = new Vector3(1000,0,0);
            Expect(49000,.05078125);
            camera.transform.rotation = new Quaternion(0,1,0,0);
            Expect(26585.47f,0);
            camera.transform.rotation = new Quaternion(0,-1,0,1).normalized;
            Expect(-49000,-.05078125);
            camera.transform.rotation = Quaternion.Euler(0,90,0);
            H2SceneSetup.Convert(scene);
            Expect(49000,.05078125);
        }

        const string ScenePath = "Assets/Developer/H2Probe/LargeWorld.unity";

        sealed class LiveProbe
        {
            UnityEngine.Transform eye, parent, red, blue;
            readonly List<GameObject> roots = new();

            public bool Read(out double depth,out double gap)
            {
                depth = gap = double.NaN;
                var scene = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
                if (!scene.isLoaded || scene.path != ScenePath) return false;
                if (!eye || !parent || !red || !blue || eye.gameObject.scene != scene || parent.gameObject.scene != scene)
                {
                    scene.GetRootGameObjects(roots);
                    eye = roots.FirstOrDefault(o => o.name == "Main Camera" && o.GetComponent<Camera>())?.transform;
                    parent = roots.FirstOrDefault(o => o.name == "PrecisionProbe")?.transform;
                    red = parent?.Find("Red_5e4_1e-6");
                    blue = parent?.Find("Blue_5e4_1e-6");
                    roots.Clear();
                }
                if (!eye || !red || !blue || red.parent != parent || blue.parent != parent) return false;
                var c = eye.GetComponent<Omni.Logical.Transform>();
                var r = red.GetComponent<Omni.Logical.Transform>();
                var b = blue.GetComponent<Omni.Logical.Transform>();
                if (c || r || b)
                {
                    var axis = new Omni.Logical.Vector3(Omni.Logical.Scalar.Zero,Omni.Logical.Scalar.Zero,Omni.Logical.Scalar.One);
                    return c && r && b && c.TryGetWorld(out var origin,out var rotation,out _) &&
                        r.TryGetWorldAffine(out var front,out _) && b.TryGetWorldAffine(out var back,out _) &&
                        Omni.Logical.Quaternion.TryRotate(rotation,axis,out var forward) &&
                        Omni.Logical.Position3.TryDifference(front,origin,out var relative) &&
                        Omni.Logical.Position3.TryDifference(back,front,out var separation) &&
                        Omni.Logical.Vector3.TryDot(relative,forward,out var d) && d.TryToDouble(out depth) &&
                        Omni.Logical.Vector3.TryDot(separation,forward,out var g) && g.TryToDouble(out gap);
                }
                // Keep the small local plate separation out of the large float world translation.
                var basis = parent.localToWorldMatrix;
                var a = red.localPosition;
                var z = blue.localPosition;
                var camera = eye.position;
                // Expand the normalized rotation in double. A float forward vector introduced
                // 3 mm of spurious depth at 50 km for the authored quarter turn.
                var q = eye.rotation;
                double x = q.x, y = q.y, zq = q.z, w = q.w;
                double norm = x*x+y*y+zq*zq+w*w;
                if (!(norm > 0)) return false;
                double fx = 2*(x*zq+w*y)/norm, fy = 2*(y*zq-w*x)/norm;
                double fz = (w*w+zq*zq-x*x-y*y)/norm;
                depth = gap = 0;
                for (int i=0;i<3;i++)
                {
                    double direction = i == 0 ? fx : i == 1 ? fy : fz;
                    depth += ((double)basis[i,3]-camera[i])*direction;
                    for (int j=0;j<3;j++)
                    {
                        double weight = (double)basis[i,j]*direction;
                        depth += weight*a[j];
                        gap += weight*((double)z[j]-a[j]);
                    }
                }
                return double.IsFinite(depth) && double.IsFinite(gap);
            }
        }

        // Batch diagnostic for the two saved-data selectors. No scene or camera changes.
        public static void VerifyPhaseRecords()
        {
            string[] args = Environment.GetCommandLineArgs();
            int index = Array.IndexOf(args, "-phaseRecords");
            if (index < 0 || index + 1 >= args.Length) throw new ArgumentException("Missing -phaseRecords");
            var ids = args[index+1].Split(',');
            int path = Array.IndexOf(args, "-phaseRoot");
            if (path == args.Length - 1) throw new ArgumentException("Missing -phaseRoot directory");
            Comparison.Verify(ids, path < 0 ? null : args[path+1]);
        }

        Comparison comparison;

        void OnEnable()
        {
            minSize = new Vector2(880, 400);
            comparison = new Comparison(false);
        }

        void OnGUI() => comparison.Draw(position.width);
        void OnInspectorUpdate() => Repaint();

        const string GameMenu = "Omni/Verification/LargeWorld Depth Resolution in Game View";
        static IMGUIContainer gameOverlay;

        [MenuItem(GameMenu, true)]
        static bool CanToggleGameOverlay()
        {
            Menu.SetChecked(GameMenu, gameOverlay?.panel != null);
            return !Application.isBatchMode;
        }

        [MenuItem(GameMenu)]
        public static void ToggleGameOverlay()
        {
            if (Application.isBatchMode) return;
            bool visible = gameOverlay?.panel != null;
            HideGameOverlay();
            if (visible) return;

            var type = typeof(EditorWindow).Assembly.GetType("UnityEditor.GameView");
            if (type == null)
            {
                Debug.LogWarning("Game View の型を取得できません。LargeWorld Depth Resolution を別ウィンドウで開いてください。");
                return;
            }
            var game = type.IsInstanceOfType(focusedWindow) ? focusedWindow :
                Resources.FindObjectsOfTypeAll(type).OfType<EditorWindow>()
                    .FirstOrDefault(window => window.rootVisualElement.panel != null);
            if (!game)
            {
                Debug.LogWarning("先に Game View を開き、比較表示をもう一度選択してください。");
                return;
            }

            // Only the editor panel owns this element. No scene, camera, material or render target is modified.
            var saved = new Comparison(true);
            var overlay = new IMGUIContainer { name = "OmniLargeWorldResults" };
            overlay.style.position = Position.Absolute;
            overlay.style.top = 28;
            overlay.style.left = 8;
            overlay.style.right = 8;
            overlay.style.bottom = 8;
            overlay.style.maxHeight = 590;
            overlay.style.backgroundColor = EditorGUIUtility.isProSkin
                ? new Color(.16f, .16f, .16f, .98f) : new Color(.82f, .82f, .82f, .98f);
            overlay.onGUIHandler = () => saved.Draw(overlay.contentRect.width);
            game.rootVisualElement.Add(overlay);
            overlay.schedule.Execute(overlay.MarkDirtyRepaint).Every(250);
            gameOverlay = overlay;
            AssemblyReloadEvents.beforeAssemblyReload += HideGameOverlay;
            EditorApplication.quitting += HideGameOverlay;
            game.Repaint();
        }

        static void HideGameOverlay()
        {
            EditorApplication.delayCall -= HideGameOverlay;
            AssemblyReloadEvents.beforeAssemblyReload -= HideGameOverlay;
            EditorApplication.quitting -= HideGameOverlay;
            gameOverlay?.RemoveFromHierarchy();
            gameOverlay = null;
        }

        sealed class Comparison
        {
            const string Root = "TestResults/LargeWorldProduct";

            static string DisplayDevice(string dir, string device)
            {
                string origin = File.Exists(Path.Combine(dir, "source-project.txt")) ? "分離プロジェクト　" : "";
                return origin + device.Split('\n')[0].Trim();
            }
            const string Header = DepthRecordColumns.Scan;
            const string DistanceHeader = DepthRecordColumns.Distance;
            static readonly double[] Thresholds = { DepthErrorMetric.Primary, DepthErrorMetric.Practical, DepthErrorMetric.HighQuality };
            int tab;
            bool Distance => tab == Thresholds.Length;
            bool Phase => tab >= Thresholds.Length + 1;
            double Threshold => Distance ? DepthErrorMetric.Primary : Thresholds[Phase ? tab - Thresholds.Length - 1 : tab];
            string Metric => DepthErrorMetric.Name(Threshold);
            static readonly string[] Modes = { "standard", "d24", "d32" };
            static readonly string[] Titles = { "標準透視 D32", "対数 D24 H2", "対数 D32 H2" };
            static readonly string[] SixModes = { "standard", "standard24", "standard16", "d16", "d24", "d32" };
            static readonly string[] SixTitles = { "標準透視 D32", "標準透視 D24", "標準透視 D16", "対数 D16 H2", "対数 D24 H2", "対数 D32 H2" };
            const string FormatsHeader = "mode,brg,requested,selected,texture,target,active,rangeTag,rangeStep,state";

            sealed class Sample
            {
                public int overlap;
                public double gap, requested, average, front, back, ordered, equal, reversed;
            }

            sealed class Result
            {
                public double distance, pass, fail, stopDistance;
                public Sample low, high;
                public Sample stop;
                public bool brg;
                public string status;
            }

            sealed class Run
            {
                public string configuration;
                public string id, device;
                public double requested;
                public bool complete, brg;
                public Result[] results;
                public bool six;
                public string[][] formats;
            }

            readonly List<Run> runs = new();
            Run[] gaps = Array.Empty<Run>(), reaches = Array.Empty<Run>();
            Run cachedGap;
            Run[] cachedReaches;
            string[] gapOptions;
            bool overview, showBrg;
            int reachIndex;
            sealed class PhasePoint
            {
                public int sample, overlap;
                public double error, distance, camera, gap;
            }

            sealed class PhaseEntry
            {
                public string mode, status;
                public bool brg;
                public double fail, pass;
                public PhaseMeasurement lower, upper;
                public DepthPhaseGrid grid;
            }

            sealed class PhaseMeasurement
            {
                public double gap;
                public int packets, depths;
                public DepthPhaseSummary summary;
                public PhasePoint[] points;
            }

            sealed class PhaseRun
            {
                public string id, device;
                public bool h2;
                public PhaseEntry[] entries;
            }

            readonly List<PhaseRun> phaseRuns = new();
            int phaseSelected, phaseExcluded;
            Vector2 phaseScroll;
            const string PhaseScanHeader = DepthRecordColumns.PhaseScan;
            const string PhasePointsHeader = DepthRecordColumns.PhasePoints;
            int selected, legacy, incomplete;
            string warning;
            Vector2 scroll;

            static double Number(string s) => double.Parse(s, NumberStyles.Float, CultureInfo.InvariantCulture);

            static string[][] ReadFormats(string folder)
            {
                string file = Path.Combine(folder, "formats.csv");
                if (!File.Exists(file)) throw new FormatException("formats.csv がありません");
                var lines = File.ReadAllLines(file);
                if (lines.Length < 2 || lines[0] != FormatsHeader) throw new FormatException("formats.csv の形式が不一致です");
                var rows = lines.Skip(1).Select(line => line.Split(',')).ToArray();
                if (rows.Any(r => r.Length != 10 || !SixModes.Contains(r[0])) || rows.GroupBy(r => r[0]).Any(g => g.Count() != 1))
                    throw new FormatException("formats.csv のモードまたは列が不正です");
                foreach (var row in rows)
                {
                    bool brg = bool.Parse(row[1]);
                    string expected = row[0] == "d16" || row[0] == "standard16" ? "D16_UNorm" :
                        row[0] == "d24" || row[0] == "standard24" ? "D24_UNorm_S8_UInt" : "D32_SFloat_S8_UInt";
                    if (row[2] != expected || (row[0].StartsWith("standard", StringComparison.Ordinal) && brg))
                        throw new FormatException("formats.csv の要求形式または経路が不正です: " + row[0]);
                    if (row[9] == "Matched")
                    {
                        double tag = Number(row[7]), step = Number(row[8]);
                        int expectedTag = row[0] == "d16" ? -3 : row[0] == "d24" ? -1 : row[0] == "d32" ? -2 : 0;
                        if (row[3] != expected || row[4] != expected || row[5] != expected || row[6] != expected ||
                            !double.IsFinite(tag) || !double.IsFinite(step) ||
                            (expectedTag == 0 ? tag < 0 : tag != expectedTag || step <= 0))
                            throw new FormatException("formats.csv の実形式または符号化が不一致です: " + row[0]);
                    }
                }
                return SixModes.Select(m => rows.SingleOrDefault(r => r[0] == m)).ToArray();
            }

            PhaseEntry ReadPhase(string[][] scans, string[][] points, string mode, DepthPhaseGrid grid = null)
            {
                var rows = scans.Where(r => r[0] == mode).ToArray();
                if (rows.Length == 0 || rows[0][19] != "Control") throw new FormatException("統計の制御点がありません: " + mode);
                bool brg = bool.Parse(rows[0][1]);
                var measurements = new Dictionary<double, PhaseMeasurement>();
                var replay = new DepthPhaseReplay(Threshold);
                foreach (var row in rows)
                {
                    int iteration = int.Parse(row[2], CultureInfo.InvariantCulture);
                    if (bool.Parse(row[1]) != brg) throw new FormatException("統計の経路が不一致です: " + mode);
                    var p = points.Where(v => v[0] == mode && int.Parse(v[2], CultureInfo.InvariantCulture) == iteration).ToArray();
                    if (p.Length != 128 || int.Parse(row[5], CultureInfo.InvariantCulture) != 128) throw new FormatException("統計地点が128件ではありません: " + mode);
                    var seen = new HashSet<int>();
                    var packets = new HashSet<Vector4>();
                    var depths = new HashSet<int>();
                    var values = new PhasePoint[128];
                    double gap = Number(row[4]), requested = Number(row[3]);
                    if (!double.IsFinite(gap) || gap < 0 || !double.IsFinite(requested) || requested < 0) throw new FormatException("すき間が不正です: " + mode);
                    foreach (var v in p)
                    {
                        int index = int.Parse(v[3], CultureInfo.InvariantCulture);
                        int n = int.Parse(v[13], CultureInfo.InvariantCulture);
                        int front = int.Parse(v[14], CultureInfo.InvariantCulture), back = int.Parse(v[15], CultureInfo.InvariantCulture);
                        int ordered = int.Parse(v[16], CultureInfo.InvariantCulture), ties = int.Parse(v[17], CultureInfo.InvariantCulture), reversed = int.Parse(v[18], CultureInfo.InvariantCulture);
                        double average = Number(v[19]), camera = Number(v[6]), distance = Number(v[7]);
                        if (grid != null && !grid.Matches(index, camera, distance)) throw new FormatException("位相位置が不一致です");
                        if (index < 0 || index >= 128 || !seen.Add(index) || bool.Parse(v[1]) != brg || Number(v[4]) != requested || Number(v[5]) != gap ||
                            n < 100 || front < 0 || front > n || back < 0 || back > n || ordered < 0 || ties < 0 || reversed < 0 || (long)ordered + ties + reversed != n ||
                            (iteration == 0 && (ordered != 0 || reversed != 0 || front != n || back != 0)) ||
                            !double.IsFinite(camera) || !double.IsFinite(distance) || !double.IsFinite(average) || Math.Abs(average - DepthErrorMetric.Average(n, front, back)) > 1e-12)
                            throw new FormatException("統計地点が不正です: " + mode + "/" + iteration);
                        float Component(int column)
                        {
                            double value = Number(v[column]);
                            if (!double.IsFinite(value) || value > float.MaxValue || value < -float.MaxValue) throw new FormatException("packet が不正です");
                            return (float)value;
                        }
                        packets.Add(new Vector4(Component(8), Component(9), Component(10), Component(11)));
                        depths.Add(int.Parse(v[12], CultureInfo.InvariantCulture));
                        values[index] = new PhasePoint { sample = index, overlap = n, error = average, camera = camera, distance = distance, gap = gap };
                    }
                    if (packets.Count != int.Parse(row[6], CultureInfo.InvariantCulture) || depths.Count != int.Parse(row[7], CultureInfo.InvariantCulture) || packets.Count != 128 || (grid == null ? depths.Count != 128 : depths.Contains(0)))
                        throw new FormatException("重複排除後の地点数が不一致です: " + mode);
                    var summary = DepthPhaseSummary.Calculate(values.Select(v => v.error).ToArray(), values.Select(v => v.overlap).ToArray());
                    double[] stats = { summary.Mean, summary.Weighted, summary.Median, summary.Best, summary.Worst, summary.P90, summary.P95, summary.P99, summary.Variance };
                    for (int i = 0; i < stats.Length; i++)
                    {
                        double recorded = Number(row[8 + i]);
                        if (!double.IsFinite(recorded) || Math.Abs(recorded - stats[i]) > 1e-10) throw new FormatException("統計値が地点データと不一致です: " + mode);
                    }
                    replay.Verify(iteration,gap,summary.Mean,Number(row[17]),Number(row[18]),row[19],
                        mode.StartsWith("standard",StringComparison.Ordinal),grid?.Distance ?? 50000);
                    if (measurements.ContainsKey(gap)) throw new FormatException("測定すき間が重複しています: " + mode);
                    measurements.Add(gap, new PhaseMeasurement { gap = gap, packets = packets.Count, depths = depths.Count, summary = summary, points = values });
                }
                if (points.Count(v => v[0] == mode) != rows.Length * 128) throw new FormatException("対応しない地点があります: " + mode);
                var last = rows[rows.Length - 1];
                var entry = new PhaseEntry { grid = grid, mode = mode, brg = brg, status = last[19], fail = Number(last[17]), pass = Number(last[18]) };
                if (!(entry.status is "Bracketed" or "NonMonotonic" or "FloatInputLimit") || !double.IsFinite(entry.fail) || !double.IsFinite(entry.pass) || entry.fail < 0 || entry.pass <= entry.fail ||
                    !measurements.TryGetValue(entry.fail, out entry.lower) || !measurements.TryGetValue(entry.pass, out entry.upper) ||
                    entry.lower.summary.Mean <= Threshold || entry.upper.summary.Mean > Threshold)
                    throw new FormatException("統計の端点または状態が不正です: " + mode);
                return entry;
            }

            public static void Verify(string[] ids, string root)
            {
                var pending = new HashSet<string>(ids);
                foreach (double threshold in Thresholds)
                {
                    var editor = new Comparison(false, true, threshold, root);
                    var game = new Comparison(true, true, threshold, root);
                    var latest = editor.phaseRuns.FirstOrDefault(r => r.h2);
                    if (latest == null ? game.phaseRuns.Count != 0 :
                        game.phaseRuns.Count != 1 || game.phaseRuns[0].id != latest.id)
                        throw new InvalidDataException($"Game View did not select the newest {editor.Metric} H2 record");
                    if (latest != null) Debug.Log($"Phase Game View selector {editor.Metric} {latest.id}");
                    foreach (var run in editor.phaseRuns.Where(r => ids.Contains(r.id)))
                    {
                        if (!pending.Remove(run.id)) throw new InvalidDataException("Duplicate phase selection: " + run.id);
                        Debug.Log($"Phase selector {run.id} {editor.Metric} H2={run.h2} BRG={run.entries[2].brg} D32={run.entries[2].pass:R}");
                    }
                }
                if (pending.Count != 0) throw new InvalidDataException("Missing phase records: " + string.Join(", ",pending));
            }

            void ReloadPhase()
            {
                phaseRuns.Clear(); phaseSelected = phaseExcluded = 0;
                if (!Directory.Exists(phaseRoot)) return;
                foreach (var dir in Directory.GetDirectories(phaseRoot).OrderByDescending(p => p, StringComparer.Ordinal))
                {
                    string scan = Path.Combine(dir, "phase-scan.csv"), points = Path.Combine(dir, "phase-points.csv"), deviceFile = Path.Combine(dir, "device.txt");
                    if (!File.Exists(scan) && !File.Exists(points)) continue;
                    try
                    {
                        if (!File.Exists(Path.Combine(dir, "completed.txt")) || !File.Exists(scan) || !File.Exists(points) || !File.Exists(deviceFile)) throw new FormatException("完了記録または入力ファイルがありません");
                        string device = File.ReadAllText(deviceFile);
                        var fields = device.Split('\n')[0].Trim().Split((char[])null, StringSplitOptions.RemoveEmptyEntries);
                        bool h2 = fields.Contains("H2=True"), requestBrg = fields.Contains("BRG=True");
                        bool six = fields.Contains($"metric={Metric}-v2-six");
                        if (!six && fields.Any(f => f is "metric=E25-v2-six" or "metric=E05-v2-six" or "metric=E01-v2-six")) continue;
                        if (Threshold != DepthErrorMetric.Primary && fields.Contains("metric=E25-v2")) continue;
                        if (six && !h2 || h2 == fields.Contains("H2=False") || requestBrg == fields.Contains("BRG=False") ||
                            !fields.Contains("timing=False") || !six && !fields.Contains("metric=E25-v2"))
                            throw new FormatException("測定条件が対象外です");
                        if (latestOnly && !h2) continue;
                        var a = File.ReadAllLines(scan); var b = File.ReadAllLines(points);
                        if (a.Length < 2 || b.Length < 2 || a[0] != PhaseScanHeader || b[0] != PhasePointsHeader) throw new FormatException("CSV 形式が不一致です");
                        var scans = a.Skip(1).Select(v => v.Split(',')).ToArray(); var pointsRows = b.Skip(1).Select(v => v.Split(',')).ToArray();
                        var grids = six ? DepthPhaseGrid.ReadRun(dir, requestBrg) : null;
                        var modes = six ? DepthPhaseGrid.Modes : Modes;
                        if (scans.Any(v => v.Length != 20 || !modes.Contains(v[0])) || pointsRows.Any(v => v.Length != 21 || !modes.Contains(v[0]))) throw new FormatException("CSV の列またはモードが不正です");
                        var entries = modes.Select((mode, i) =>
                        {
                            var grid = grids?[i];
                            bool expectedBrg = requestBrg && !mode.StartsWith("standard", StringComparison.Ordinal);
                            if (six && grid?.State != "Ready")
                            {
                                if (scans.Any(v => v[0] == mode) || pointsRows.Any(v => v[0] == mode))
                                    throw new FormatException("測定対象外の行があります");
                                return new PhaseEntry { mode = mode, brg = expectedBrg, grid = grid, status = grid?.State ?? "FormatUnavailable" };
                            }
                            var item = ReadPhase(scans, pointsRows, mode, grid);
                            if (item.brg != expectedBrg) throw new FormatException("描画経路が不一致です");
                            return item;
                        }).ToArray();
                        if (entries[0].brg || entries[1].brg != requestBrg || entries[2].brg != requestBrg) throw new FormatException("描画経路が不一致です");
                        phaseRuns.Add(new PhaseRun { h2 = h2, id = Path.GetFileName(dir), device = DisplayDevice(dir, device), entries = entries });
                        if (latestOnly) break;
                    }
                    catch (Exception ex) when (ex is IOException || ex is FormatException || ex is OverflowException || ex is UnauthorizedAccessException || ex is ArgumentException)
                    {
                        phaseExcluded++; warning ??= Path.GetFileName(dir) + "  " + ex.Message;
                    }
                }
            }

            static Sample ReadSample(string[] row, bool distance = false)
            {
                if (row == null) return null;
                int Count(int column) => int.Parse(row[column], NumberStyles.None, CultureInfo.InvariantCulture);
                int n = Count(5), ordered = Count(distance ? 8 : 6), equal = Count(distance ? 9 : 7), reversed = Count(distance ? 10 : 8);
                int front = Count(distance ? 6 : 9), back = Count(distance ? 7 : 10);
                if (n == 0 || (long)ordered + equal + reversed != n || front > n || back > n) return null;
                return new Sample
                {
                    requested = Number(row[distance ? 2 : 3]), gap = Number(row[distance ? 3 : 4]), overlap = n,
                    average = DepthErrorMetric.Average(n, front, back),
                    front = (double)front / n, back = (double)back / n,
                    ordered = (double)ordered / n, equal = (double)equal / n, reversed = (double)reversed / n
                };
            }

            Result Read(string[][] rows, string mode)
            {
                var group = rows.Where(r => r[0] == mode).ToArray();
                var last = group.LastOrDefault();
                if (last != null && last[14] == "ClearCodeLimit")
                {
                    var stopped = ReadSample(last);
                    double at = Number(last[2]);
                    if (mode != "standard16" || bool.Parse(last[1]) || group[0][14] != "Control" ||
                        stopped == null || !double.IsFinite(at) || at <= 0 || !(stopped.gap > 0))
                        throw new FormatException("背景値での停止記録が不正です");
                    return new Result { status = last[14], stop = stopped, stopDistance = at, distance = at };
                }
                if (last == null || group[0][14] != "Control" ||
                    !(last[14] is "Bracketed" or "FloatInputLimit" or "BracketedNonMonotonic" or "FloatInputLimitNonMonotonic"))
                    return null;
                double distance = Number(last[2]), lo = Number(last[12]), hi = Number(last[13]);
                bool brg = bool.Parse(last[1]);
                if (!(distance > 0 && double.IsFinite(distance) && lo >= 0 && hi > lo && double.IsFinite(hi)))
                    return null;
                Sample At(double gap) => ReadSample(group.LastOrDefault(r => Number(r[4]) == gap &&
                    Number(r[2]) == distance && bool.Parse(r[1]) == brg));
                var low = At(lo);
                var high = At(hi);
                if (low == null || high == null || low.average <= Threshold ||
                    high.average > Threshold) return null;
                return new Result { distance = distance, brg = brg, low = low, high = high, status = last[14] };
            }

            static Result ReadDistance(string[][] rows, string mode)
            {
                var group = rows.Where(r => r[0] == mode).ToArray();
                var last = group.LastOrDefault();
                if (last == null) return new Result { status = "Missing" };
                var result = new Result { status = last[14], brg = bool.Parse(last[1]) };
                double pass = Number(last[12]), fail = Number(last[13]);
                Sample At(double d) => ReadSample(group.LastOrDefault(r => Number(r[4]) == d &&
                    bool.Parse(r[1]) == result.brg), true);
                double stoppedAt = Number(last[4]);
                if (stoppedAt > 0 && double.IsFinite(stoppedAt))
                {
                    result.stopDistance = stoppedAt;
                    result.stop = ReadSample(last, true);
                }
                if (!(result.status is "Bracketed" or "LocalBracket" or "NonMonotonic"))
                {
                    if (pass > 0 && double.IsFinite(pass))
                    {
                        var measuredPass = At(pass);
                        if (measuredPass != null && measuredPass.gap > 0 && measuredPass.average <= DepthErrorMetric.Primary)
                        {
                            result.pass = pass;
                            result.low = measuredPass;
                        }
                    }
                    return result;
                }
                var lower = At(pass);
                var upper = At(fail);
                if (!(pass > 0 && fail > pass && double.IsFinite(fail)) || lower == null || upper == null ||
                    lower.gap <= 0 || upper.gap <= 0 || lower.average > DepthErrorMetric.Primary ||
                    upper.average <= DepthErrorMetric.Primary)
                {
                    result.status = "InvalidBracket";
                    return result;
                }
                result.pass = pass;
                result.fail = fail;
                result.low = lower;
                result.high = upper;
                return result;
            }

            readonly bool latestOnly;

            readonly string phaseRoot;
            public Comparison(bool latestOnly, bool phase = false, double threshold = DepthErrorMetric.Primary, string root = null)
            {
                this.latestOnly = latestOnly;
                overview = !phase;
                phaseRoot = root ?? Root;
                if (phase) tab = Thresholds.Length + 1 + Array.IndexOf(Thresholds,threshold);
                Reload();
            }

            void Reload()
            {
                if (performance) { ReadTiming(); return; }
                if (flicker) { ReadMotion(); return; }
                if (overview)
                {
                    tab = 0;
                    ReadFixed();
                    gaps = runs.Where(r => r.six && r.complete).ToArray();
                    string gapWarning = warning;
                    tab = Thresholds.Length;
                    ReadFixed();
                    reaches = runs.Where(r => r.six && r.complete).ToArray();
                    // 最新の記録に距離の測定がない場合は、すき間と距離がそろう最新の記録を先に出す。
                    gaps = gaps.OrderByDescending(r => CompatibleReaches(r).Length > 0).ToArray();
                    cachedGap = null;
                    warning ??= gapWarning;
                    tab = 0;
                    reachIndex = 0;
                    return;
                }
                if (Phase) { warning = null; ReloadPhase(); return; }
                ReadFixed();
            }

            void ReadFixed()
            {
                runs.Clear();
                selected = legacy = incomplete = 0;
                warning = null;
                if (!Directory.Exists(Root)) return;
                foreach (var dir in Directory.GetDirectories(Root).OrderByDescending(p => p, StringComparer.Ordinal))
                {
                    string folder = Threshold == DepthErrorMetric.Primary ? dir : Path.Combine(dir, Metric);
                    string file = Path.Combine(folder, Distance ? "distance.csv" : "scan.csv");
                    string info = Path.Combine(folder, "device.txt");
                    if (!File.Exists(file) || !File.Exists(info)) continue;
                    try
                    {
                        var device = File.ReadAllText(info);
                        if (!device.Contains("H2=True") || device.Contains("timing=True")) continue;
                        var tokens = device.Split((char[])null, StringSplitOptions.RemoveEmptyEntries);
                        bool six = tokens.Contains($"metric={Metric}-v2-six");
                        if (!six && !tokens.Contains($"metric={Metric}-v2")) { legacy++; continue; }
                        var lines = File.ReadAllLines(file);
                        if (lines.Length < 2 || lines[0] != (Distance ? DistanceHeader : Header)) { incomplete++; continue; }
                        var rows = lines.Skip(1).Select(line => line.Split(',')).ToArray();
                        if (rows.Any(r => r.Length != 15)) { incomplete++; continue; }
                        bool complete = File.Exists(Path.Combine(dir, "completed.txt"));
                        if ((overview || latestOnly) && !complete) { incomplete++; continue; }
                        if (overview && !six) continue;
                        if (six)
                        {
                            if (!complete) { incomplete++; continue; }
                            var formats = ReadFormats(dir);
                            var config = string.Join("\n",device.Split('\n').Select(s => s.Trim())
                                .Where(s => s.Contains("H2=") || s.Contains(" near=")).OrderBy(s => s,StringComparer.Ordinal));
                            if (formats.Any(f => f == null || bool.Parse(f[1]) != (device.Contains("BRG=True") && !f[0].StartsWith("standard",StringComparison.Ordinal)))) throw new FormatException("形式・経路の記録が不一致です");
                            if (rows.Any(row => !SixModes.Contains(row[0]) || formats[Array.IndexOf(SixModes,row[0])][9] != "Matched" ||
                                bool.Parse(row[1]) != bool.Parse(formats[Array.IndexOf(SixModes,row[0])][1])))
                                throw new FormatException("測定行と形式・描画経路が一致しません");
                            if (Distance)
                            {
                                var groups = rows.GroupBy(row => Number(row[2])).OrderBy(g => g.Key).ToArray();
                                if (groups.Any(group => !(group.Key > 0 && double.IsFinite(group.Key)) ||
                                    formats.Any(f => f[9] == "Matched" && !group.Any(row => row[0] == f[0]))))
                                    throw new FormatException("指定間隔ごとの距離記録が不足しています");
                                foreach (var group in groups)
                                {
                                    var samples = group.ToArray();
                                    runs.Add(new Run { id = Path.GetFileName(dir), device = DisplayDevice(dir, device),
                                        complete = true, brg = device.Contains("BRG=True"), requested = group.Key,
                                        six = true, configuration = config, formats = formats, results = SixModes.Select(m => ReadDistance(samples, m)).ToArray() });
                                }
                                if (!overview && latestOnly && groups.Length > 0) break;
                                continue;
                            }
                            var candidateSix = SixModes.Select(m => Read(rows, m) ?? new Result
                            {
                                distance = rows.FirstOrDefault(r => r[0] == m) is { } first ? Number(first[2]) : 0,
                                status = rows.LastOrDefault(r => r[0] == m)?[14] switch
                                {
                                    "Bracketed" or "BracketedNonMonotonic" or "FloatInputLimit" or "FloatInputLimitNonMonotonic" => "InvalidBracket",
                                    null => "Missing",
                                    var state => state
                                }
                            }).ToArray();
                            runs.Add(new Run { id = Path.GetFileName(dir), device = DisplayDevice(dir, device),
                                results = candidateSix, complete = true, brg = device.Contains("BRG=True"), six = true, configuration = config, formats = formats });
                            if (!overview && latestOnly) break;
                            continue;
                        }
                        if (Distance)
                        {
                            foreach (var group in rows.GroupBy(r => Number(r[2])).OrderBy(g => g.Key))
                            {
                                if (!(group.Key > 0 && double.IsFinite(group.Key))) { incomplete++; continue; }
                                var samples = group.ToArray();
                                runs.Add(new Run { id = Path.GetFileName(dir), device = DisplayDevice(dir, device),
                                    complete = complete, brg = device.Contains("BRG=True"), requested = group.Key,
                                    results = Modes.Select(m => ReadDistance(samples, m)).ToArray() });
                            }
                            // Retain all requested gaps from the same completed run.
                            if (latestOnly && runs.Count != 0) break;
                            continue;
                        }
                        if (!complete) { incomplete++; continue; }
                        var candidate = Modes.Select(m => Read(rows, m)).ToArray();
                        if (candidate.Any(r => r == null || r.distance != candidate[0].distance) ||
                            candidate[0].brg || candidate[1].brg != candidate[2].brg) { incomplete++; continue; }
                        runs.Add(new Run { id = Path.GetFileName(dir), device = DisplayDevice(dir, device), results = candidate, complete = true, brg = candidate[1].brg });
                        if (latestOnly) break;
                    }
                    catch (Exception ex) when (ex is IOException || ex is FormatException || ex is OverflowException || ex is UnauthorizedAccessException)
                    {
                        warning ??= Path.GetFileName(dir) + "  " + ex.Message;
                    }
                }
            }

            static (double scale, string unit) Unit(double meters) => meters switch
            {
                >= 1000 => (.001, "km"),
                >= 1 => (1d, "m"),
                >= .01 => (100d, "cm"),
                >= .001 => (1000d, "mm"),
                _ => (1e6, "μm")
            };

            static string Value(double number) => number.ToString("G8", CultureInfo.InvariantCulture);

            static string Length(double meters)
            {
                var (scale, unit) = Unit(meters);
                return Value(meters * scale) + " " + unit;
            }

            static string State(string state) => state switch
            {
                "Searching" => "探索途中",
                "LocalScan" => "局所走査の途中",
                "Bracketed" => "実測した境界区間",
                "LocalBracket" => "暫定境界（局所探索）",
                "NonMonotonic" => "暫定境界（非単調）",
                "InsufficientCoverage" => "重なり画素不足で測定不能",
                "FloatInputLimit" => "入力座標の精度限界",
                "NoMeasuredPass" => "閾値以下の測定点なし",
                "FarClip" or "FarClipMargin" => "遠クリップ面手前で探索終了",
                "ClearCodeLimit" => "背景と同じ深度番号",
                "PhaseImbalance" => "位相分布に偏り",
                "FormatUnavailable" => "形式を確保できません",
                "ClipLimit" => "クリップ範囲外",
                "InputLimit" => "入力位置を区別できません",
                "RangeLimit" => "探索範囲の限界",
                "IterationLimit" => "探索回数の上限",
                "InvalidBracket" => "上下限の測定値が不整合",
                "Missing" => "記録なし",
                _ => "未対応の状態"
            };

            bool phasePointsOpen;

            void DrawSix(Run run)
            {
                EditorGUILayout.HelpBox(Distance
                    ? $"平均誤表示率25%到達距離　指定すき間 {Length(run.requested)}。固定位置で最初に観測した局所境界です。非単調の場合は、さらに遠くで再び分離できる地点があります。"
                    : "固定位置の板間隔の実測区間と、要求・選択・実際の深度形式を表示します。形式の不一致や探索不能は測定成功に含めません。", MessageType.Info);
                using var view = new EditorGUILayout.ScrollViewScope(scroll);
                scroll = view.scrollPosition;
                using (new EditorGUILayout.HorizontalScope(EditorStyles.toolbar))
                {
                    GUILayout.Label("方式", GUILayout.Width(155));
                    GUILayout.Label("実測区間／状態", GUILayout.Width(270));
                    GUILayout.Label("形式・記録状態", GUILayout.Width(510));
                }
                for (int i = 0; i < SixModes.Length; i++)
                {
                    var result = run.results[i]; var format = run.formats[i];
                    using var line = new EditorGUILayout.HorizontalScope(EditorStyles.helpBox);
                    GUILayout.Label(SixTitles[i], GUILayout.Width(155));
                    string measured = format == null || format[9] != "Matched" ? "形式を確認できません" :
                        result.low == null || result.high == null ? "境界未確定　" + State(result.status) :
                        (Distance ? Length(result.pass) + " ～ " + Length(result.fail)
                                  : Length(result.low.gap) + " ～ " + Length(result.high.gap)) + "  [" + State(result.status) + "]";
                    if (format?[9] == "Matched")
                    {
                        if (result.high == null && result.stop != null)
                            measured += $"\n停止 {Length(result.stopDistance)} / 実すき間 {Length(result.stop.gap)}\n平均誤表示率 {result.stop.average:P2}";
                        if (Distance && result.high == null && result.low != null)
                            measured += $"\n確認済みの通過点 {Length(result.pass)}";
                        var pass = Distance ? result.low : result.high;
                        if (pass != null)
                        {
                            measured += Distance ? $"\n実すき間 {Length(pass.gap)}" : $"\n距離 {Length(result.distance)}";
                            measured += $" / 平均 {pass.average:P2}\n手前先 {pass.front:P2}　奥先 {pass.back:P2}\n正順 {pass.ordered:P2} 同値 {pass.equal:P2} 逆転 {pass.reversed:P2}";
                        }
                    }
                    GUILayout.Label(measured, EditorStyles.wordWrappedLabel, GUILayout.Width(270));
                    string recorded = format == null ? "形式記録なし" :
                        $"{format[9]} / 要求 {format[2]} / 選択 {format[3]} / prepass {format[4]} / target {format[5]} / active {format[6]} / tag {format[7]} / step {format[8]} / {(bool.Parse(format[1]) ? "BRG" : "Renderer")}";
                    GUILayout.Label(recorded, EditorStyles.wordWrappedLabel, GUILayout.Width(510));
                }
            }

            void DrawPhase(float width)
            {
                GUILayout.Label($"完了記録のみ / 不完全または不整合 {phaseExcluded} 件を除外", EditorStyles.miniLabel);
                if (phaseRuns.Count == 0)
                {
                    EditorGUILayout.HelpBox("検証済みの統計記録がありません。", MessageType.Info);
                    return;
                }
                phaseSelected = EditorGUILayout.Popup("記録日時（UTC）", phaseSelected, phaseRuns.Select(r => r.id + (r.h2 ? "  H2" : "  従来") +
                    (r.entries[1].brg ? "  BRG" : "  Renderer")).ToArray());
                var run = phaseRuns[phaseSelected];
                GUILayout.Label(run.device, EditorStyles.miniLabel);
                EditorGUILayout.HelpBox("各端点の128地点の等重み平均で判定します。加重平均は重なり画素数を重みとします。分位点は地点値の線形補間です。", MessageType.Info);
                phasePointsOpen = EditorGUILayout.Foldout(phasePointsOpen, "両端点の全地点を表示");
                using var view = new EditorGUILayout.ScrollViewScope(phaseScroll);
                phaseScroll = view.scrollPosition;
                using (new EditorGUILayout.HorizontalScope())
                foreach (var entry in run.entries)
                {
                    using var column = new EditorGUILayout.VerticalScope(EditorStyles.helpBox, GUILayout.Width(Mathf.Max(324, (width - 40) / 3)));
                    string title = run.entries.Length == 6 ? SixTitles[Array.IndexOf(SixModes, entry.mode)] : Titles[Array.IndexOf(Modes, entry.mode)];
                    if (!run.h2) title = title.Replace(" H2", " 従来方式");
                    GUILayout.Label(title + (entry.brg ? "   BRG" : "   Renderer"), EditorStyles.boldLabel);
                    GUILayout.Label(State(entry.status) + "  [" + entry.status + "]", EditorStyles.wordWrappedLabel);
                    if (entry.grid != null)
                        GUILayout.Label($"中心距離 {Length(entry.grid.Distance)} / View Scale {Math.Pow(2,entry.grid.Log2Scale):G6} / 論理 Near {Length(entry.grid.Near)}");
                    if (entry.lower == null || entry.upper == null) continue;
                    if (entry.grid != null)
                    {
                        var grid = entry.grid;
                        GUILayout.Label($"理論1刻み {Length(grid.Step)} / {grid.Cycles} 区間");
                        GUILayout.Label($"距離 {Length(grid.Distance-grid.Offset[127])} ～ {Length(grid.Distance-grid.Offset[0])}");
                        GUILayout.Label("位相分布 " + string.Join(" ",grid.Histogram), EditorStyles.miniLabel);
                    }
                    if (entry.status == "NonMonotonic") EditorGUILayout.HelpBox("平均誤表示率の非単調を観測しました。区間は局所的な実測結果です。", MessageType.Warning);
                    if (entry.status == "FloatInputLimit") EditorGUILayout.HelpBox("入力座標の刻みに到達しました。区間内を指定できません。", MessageType.Info);
                    if (entry.status == "Bracketed")
                    {
                        double bits = EffectiveBits(entry);
                        string gain = "";
                        var d24 = run.entries.FirstOrDefault(e => e.mode == "d24" && e.status == "Bracketed" && e.upper != null);
                        if (entry.mode is "d16" or "d32" && d24 != null && d24.grid?.Distance == entry.grid?.Distance)
                            gain = $" / D24 との差 {Math.Log((d24.fail+d24.pass)/(entry.fail+entry.pass),2):+0.00;-0.00} bit";
                        GUILayout.Label($"実効 {bits:F2} bit{gain}", EditorStyles.boldLabel);
                    }
                    GUILayout.Label($"失敗点 (>{Threshold:P0}): " + Length(entry.fail));
                    GUILayout.Label($"閾値以下点 (≤{Threshold:P0}): " + Length(entry.pass));
                    foreach (var item in new[] { entry.lower, entry.upper })
                    {
                        var s = item.summary;
                        GUILayout.Space(5);
                        GUILayout.Label((item == entry.lower ? "失敗点 " : "閾値以下点 ") + Length(item.gap), EditorStyles.boldLabel);
                        GUILayout.Label($"平均 {s.Mean:P2} / 加重 {s.Weighted:P2}");
                        GUILayout.Label($"中央値 {s.Median:P2} / 最良 {s.Best:P2} / 最悪 {s.Worst:P2}");
                        GUILayout.Label($"P90 {s.P90:P2} / P95 {s.P95:P2} / P99 {s.P99:P2}");
                        GUILayout.Label($"分散 {Value(s.Variance)} / 地点 {s.Count}");
                        GUILayout.Label($"異なる packet {item.packets} / GPU 深度 {item.depths}（重複 {s.Count-item.depths}）");
                        if (phasePointsOpen)
                            foreach (var point in item.points)
                                GUILayout.Label($"#{point.sample}: {point.error:P2} / 重なり {point.overlap} / 距離 {Length(point.distance)} / camera X {Length(point.camera)}", EditorStyles.miniLabel);
                    }
                }
            }

            // 一様な位相では平均誤表示率 = (1 - すき間/刻み) / 2 なので、境界のすき間から1刻みを戻す。
            double EffectiveBits(PhaseEntry entry)
            {
                double step = .5*(entry.fail+entry.pass) / (1-2*Threshold);
                return Math.Log((entry.grid?.Distance ?? 50000) / step, 2);
            }

            sealed class MotionRun
            {
                public string id, device;
                public (string mode, string text, string tip)[] rows;
            }

            const string MotionHeader = DepthRecordColumns.MotionSummary;
            readonly List<MotionRun> motions = new();
            bool flicker;
            int motionSelected, motionExcluded;

            void ReadMotion()
            {
                motions.Clear();
                motionSelected = motionExcluded = 0;
                warning = null;
                if (!Directory.Exists(Root)) return;
                foreach (var dir in Directory.GetDirectories(Root).OrderByDescending(p => p, StringComparer.Ordinal))
                {
                    string file = Path.Combine(dir, "motion-summary.csv"), device = Path.Combine(dir, "device.txt");
                    if (!File.Exists(file)) continue;
                    try
                    {
                        if (!File.Exists(Path.Combine(dir, "completed.txt")) || !File.Exists(device)) throw new FormatException("完了記録がありません");
                        var lines = File.ReadAllLines(file);
                        if (lines.Length < 2 || lines[0] != MotionHeader) throw new FormatException("ちらつき記録の形式が不一致です");
                        var seen = new HashSet<string>();
                        var rows = lines.Skip(1).Select(line => ReadMotionRow(line.Split(','), seen)).OrderBy(r => Array.IndexOf(SixModes, r.mode)).ToArray();
                        motions.Add(new MotionRun { id = Path.GetFileName(dir), device = DisplayDevice(dir, File.ReadAllText(device)), rows = rows });
                    }
                    catch (Exception e) when (e is IOException or UnauthorizedAccessException or FormatException or OverflowException)
                    {
                        motionExcluded++;
                        warning ??= Path.GetFileName(dir) + "  " + e.Message;
                    }
                }
            }

            static (string mode, string text, string tip) ReadMotionRow(string[] v, HashSet<string> seen)
            {
                if (v.Length != 33) throw new FormatException("ちらつき記録の列数");
                double Rate(int column) => Number(v[column]) is >= 0 and <= 1 and var rate ? rate : throw new FormatException("割合が範囲外です");
                int mode = Array.IndexOf(SixModes, v[0]);
                double flips = Rate(27);
                if (mode < 0 || Number(v[6]) < 1 || Number(v[17]) < 1 || Number(v[22]) < 1 || !(Number(v[5]) > 0) ||
                    Math.Abs(Rate(25) + Rate(26) - flips) > 1e-9 || Math.Abs(.5*(Rate(23) + Rate(24)) - flips) > 1e-9 ||
                    !seen.Add(string.Join("/", v.Take(5)))) throw new FormatException("ちらつき記録の値が不整合です");
                string phase = v[2] switch
                {
                    "move" => "平行移動", "stop" => "平行移動後の停止", "rotate" => "回転", "rotateStop" => "回転後の停止",
                    "both" => "移動と回転", "bothStop" => "移動と回転の後の停止", "jump" => "遠くへの移動と復帰", "jumpStop" => "復帰後の停止",
                    "flight" => "高速移動", "flightStop" => "高速移動後の停止", "origin" => "原点の移動", "originStop" => "原点の移動後の停止",
                    "scale" => "View Scale の変更", "scaleStop" => "View Scale の変更後の停止", _ => v[2]
                };
                return (v[0], $"{SixTitles[mode]}   {(bool.Parse(v[1]) ? "BRG" : "Renderer")}   {phase}\n距離 {Length(Number(v[3]))}   実すき間 {Length(Number(v[5]))}",
                    $"ちらつき率 {flips:P3}（手前先 {Rate(23):P3} / 奥先 {Rate(24):P3}）\n平均誤表示率 {Rate(8):P2}   同値 {Rate(19):P2}   逆転 {Rate(20):P2}   色が変わったフレーム {v[30]} / {v[6]}");
            }

            void DrawMotion()
            {
                GUILayout.Label($"完了記録のみ / 不完全または不整合 {motionExcluded} 件を除外", EditorStyles.miniLabel);
                if (motions.Count == 0) { EditorGUILayout.HelpBox("移動中のちらつきの記録がありません。", MessageType.Info); return; }
                motionSelected = EditorGUILayout.Popup("記録日時（UTC）", motionSelected, motions.Select(m => m.id).ToArray());
                var run = motions[motionSelected];
                GUILayout.Label(run.device, EditorStyles.wordWrappedMiniLabel);
                EditorGUILayout.HelpBox("ちらつき率は、続く2フレームのどちらでも二枚の板が重なる画素のうち、色が入れ替わった割合です。両描画順の平均です。誤表示率とは別の値です。", MessageType.Info);
                using var body = new EditorGUILayout.ScrollViewScope(scroll);
                scroll = body.scrollPosition;
                foreach (var row in run.rows)
                {
                    using var line = new EditorGUILayout.HorizontalScope(EditorStyles.helpBox);
                    GUILayout.Label(row.text, EditorStyles.boldLabel, GUILayout.Width(360));
                    GUILayout.Label(row.tip, GUILayout.Width(460));
                }
            }

            void Show(Run run, int i, float width)
            {
                var r = run.results[i];
                using var column = new EditorGUILayout.VerticalScope(EditorStyles.helpBox, GUILayout.Width(width));
                var large = new GUIStyle(EditorStyles.boldLabel) { fontSize = 16, fixedHeight = 26 };
                GUILayout.Label(Titles[i] + (r.status == "Missing" ? "" : r.brg ? "   BRG" : "   Renderer"), EditorStyles.boldLabel);
                if (Distance)
                {
                    GUILayout.Label("固定した指定すき間   " + Length(run.requested));
                    GUILayout.Label("平均誤表示率25%の交差区間", EditorStyles.boldLabel);
                    GUILayout.Label($"{State(r.status)}  [{r.status}]", EditorStyles.wordWrappedLabel);
                    if (r.status == "NonMonotonic")
                        EditorGUILayout.HelpBox("複数の交差を観測しました。この区間は局所的な結果であり、到達可能な最大距離を示しません。", MessageType.Warning);
                    if (r.high == null)
                    {
                        if (r.low != null)
                            GUILayout.Label("記録された閾値以下の測定点: " + Length(r.pass), EditorStyles.wordWrappedLabel);
                        else
                            GUILayout.Label("有効な閾値以下の測定点: 確認できません", EditorStyles.wordWrappedLabel);
                        if (r.stopDistance > 0)
                        {
                            GUILayout.Label("最後の観測距離: " + Length(r.stopDistance), EditorStyles.wordWrappedLabel);
                            if (r.stop != null)
                                GUILayout.Label("その実すき間: " + Length(r.stop.gap), EditorStyles.wordWrappedLabel);
                        }
                        if (r.status == "FloatInputLimit")
                            EditorGUILayout.HelpBox("入力座標の精度により指定すき間を表現できず、探索を終了しました。", MessageType.Info);
                        return;
                    }
                    var (scale, distanceUnit) = Unit(r.fail);
                    GUILayout.Label($"{Value(r.pass*scale)} ～ {Value(r.fail*scale)} {distanceUnit}", large);
                }
                var (factor, unit) = Unit(r.high.gap);
                string Gap(double meters) => Value(meters * factor);
                if (!Distance)
                {
                    GUILayout.Label("測定時のカメラ距離（視線方向）", EditorStyles.miniLabel);
                    GUILayout.Label(Length(r.distance), large);
                    GUILayout.Label($"{Metric} すき間の実測区間", EditorStyles.miniLabel);
                    GUILayout.Label($"{Gap(r.low.gap)} ～ {Gap(r.high.gap)} {unit}", large);
                }
                GUILayout.Space(6);
                void Row(string field, string low, string high, bool bold = false)
                {
                    using var line = new EditorGUILayout.HorizontalScope();
                    var style = bold ? EditorStyles.boldLabel : EditorStyles.label;
                    GUILayout.Label(field, style, GUILayout.Width(width * .38f));
                    GUILayout.Label(low, style, GUILayout.Width(width * .28f));
                    GUILayout.Label(high, style, GUILayout.Width(width * .28f));
                }
                void Percent(string field, Func<Sample,double> rate, bool bold = false) =>
                    Row(field, $"{rate(r.low):P2}", $"{rate(r.high):P2}", bold);
                Row("測定点", "下側", "上側", true);
                if (Distance) Row("カメラ距離", Length(r.pass), Length(r.fail));
                Row($"指定すき間 ({unit})", Gap(r.low.requested), Gap(r.high.requested));
                Row($"実すき間 ({unit})", Gap(r.low.gap), Gap(r.high.gap));
                Percent("平均誤表示率", s => s.average, true);
                Percent("手前を先に描画", s => s.front);
                Percent("奥を先に描画", s => s.back);
                GUILayout.Space(4);
                Percent("正順分離率", s => s.ordered);
                Percent("深度同値率", s => s.equal);
                Percent("深度逆転率", s => s.reversed);
                Row("重なり画素数", r.low.overlap.ToString("N0"), r.high.overlap.ToString("N0"));
                if (r.status.StartsWith("FloatInputLimit", StringComparison.Ordinal))
                    EditorGUILayout.HelpBox("入力座標の刻みに到達しました。区間内のすき間は指定できません。", MessageType.Info);
                if (!Distance && r.status.EndsWith("NonMonotonic", StringComparison.Ordinal))
                    EditorGUILayout.HelpBox("平均誤表示率が単調に減らないため、局所的な境界です。", MessageType.Warning);
            }

            Run[] CompatibleReaches(Run gap)
            {
                if (gap == null) return Array.Empty<Run>();
                return reaches.Where(r => r.brg == gap.brg && r.configuration == gap.configuration &&
                    r.formats.Zip(gap.formats, (a,b) => a.SequenceEqual(b)).All(same => same))
                    .GroupBy(r => r.requested).Select(group => group.First())
                    .OrderByDescending(r => r.requested == .05).ThenBy(r => r.requested).ToArray();
            }

            static string Boundary(Result r, bool reach)
            {
                if (r == null) return "記録なし";
                if (r.low == null || r.high == null) return State(r.status);
                double lo = reach ? r.pass : r.low.gap, hi = reach ? r.fail : r.high.gap;
                var (scale, unit) = Unit(hi);
                return $"{Value(lo*scale)} ～ {Value(hi*scale)} {unit}";
            }

            public static void VerifyOverview()
            {
                foreach (bool overlay in new[] { false,true })
                foreach (bool brg in new[] { false,true })
                {
                    var view = new Comparison(overlay);
                    view.ReadTiming();
                    if (view.timings.Count == 0) throw new InvalidDataException(view.warning);
                    Debug.Log($"Timing overview rows={view.timings.Count} overlay={overlay} {view.timingDevice}");
                    view.ReadMotion();
                    Debug.Log($"Motion overview runs={view.motions.Count} excluded={view.motionExcluded} {view.warning}");
                    if (view.motions.Count == 0) throw new InvalidDataException("Missing motion records");
                    foreach (var row in view.motions[0].rows) Debug.Log("Motion " + (row.text + " " + row.tip).Replace('\n', ' '));
                    var gap = view.gaps.FirstOrDefault(r => r.brg == brg);
                    var reach = view.CompatibleReaches(gap).FirstOrDefault();
                    if (gap == null || reach == null || reach.brg != brg || gap.results.Length != 6 ||
                        reach.results.Length != 6 || reach.requested != .05)
                        throw new InvalidDataException($"Missing overview overlay={overlay} brg={brg} gaps={view.gaps.Length} reaches={view.reaches.Length} {view.warning}");
                    if (view.CompatibleReaches(gap).Length != 10 ||
                        gap.results.Any(r => r.distance != 50000) ||
                        gap.results[5].high == null || reach.results[5].high == null ||
                        reach.results[0].status != "FarClipMargin" || gap.results[2].status != "ClearCodeLimit")
                        throw new InvalidDataException("Unexpected LargeWorld 50 km reference records: " + gap.id);
                    for (int i=0; i<6; i++)
                        Debug.Log($"Overview overlay={overlay} brg={brg} {gap.id} {reach.id} {SixModes[i]} gap={Boundary(gap.results[i],false)} reach={Boundary(reach.results[i],true)}");
                }
            }

            readonly LiveProbe live = new();
            double refreshAt;
            string liveText;

            void DrawOverview()
            {
                double now = EditorApplication.timeSinceStartup;
                if (liveText == null || now >= refreshAt)
                {
                    refreshAt = now + .25;
                    liveText = live.Read(out double depth,out double spacing)
                        ? $"現在の視線方向　赤の板まで {Length(Math.Abs(depth))}{(depth <= 0 ? "（カメラ後方または同一面）" : "")}　板の中心間隔 {Length(Math.Abs(spacing))}{(spacing < 0 ? "（青が手前）" : "")}"
                        : "現在値を取得できません。LargeWorld をアクティブにし、Main Camera と二枚板を確認してください。";
                }
                GUILayout.Label(liveText,EditorStyles.boldLabel);
                using (new EditorGUILayout.HorizontalScope())
                {
                    GUILayout.Label("H2 の描画経路", GUILayout.Width(105));
                    bool nextBrg = GUILayout.Toolbar(showBrg ? 1 : 0, new[] { "Renderer", "製品 BRG" }, GUILayout.Width(210)) == 1;
                    if (nextBrg != showBrg) { showBrg = nextBrg; reachIndex = 0; }
                    GUILayout.Label("標準透視は通常 Renderer",EditorStyles.miniLabel);
                }
                var gap = gaps.FirstOrDefault(r => r.brg == showBrg);
                if (gap == null)
                {
                    EditorGUILayout.HelpBox("この経路の完了した6方式のすき間測定がありません。", MessageType.Info);
                    return;
                }
                if (cachedGap != gap)
                {
                    cachedGap = gap;
                    cachedReaches = CompatibleReaches(gap);
                    gapOptions = cachedReaches.Select(r => Length(r.requested)).ToArray();
                }
                if (cachedReaches.Length > 0)
                    reachIndex = EditorGUILayout.Popup("距離探索の指定すき間",reachIndex,gapOptions);
                var reach = cachedReaches.ElementAtOrDefault(reachIndex);
                GUILayout.Label(gap.device,EditorStyles.wordWrappedMiniLabel);
                GUILayout.Label($"保存済み・固定位置　すき間 {gap.id}　距離 {reach?.id ?? "一致する記録なし"} （UTC）", EditorStyles.wordWrappedMiniLabel);
                using var body = new EditorGUILayout.ScrollViewScope(scroll);
                scroll = body.scrollPosition;
                using (new EditorGUILayout.HorizontalScope())
                {
                    GUILayout.Label("方式 / 実形式",EditorStyles.boldLabel,GUILayout.Width(165));
                    GUILayout.Label("測定距離",EditorStyles.boldLabel,GUILayout.Width(100));
                    GUILayout.Label("E25 板間隔",EditorStyles.boldLabel,GUILayout.Width(265));
                    GUILayout.Label("E25 到達距離",EditorStyles.boldLabel,GUILayout.Width(265));
                }
                foreach (int i in OverviewOrder)
                {
                    var g = gap.results[i];
                    var d = reach?.results[i];
                    var f = gap.formats[i];
                    using var row = new EditorGUILayout.HorizontalScope(EditorStyles.helpBox);
                    using (new EditorGUILayout.VerticalScope(GUILayout.Width(165)))
                    {
                        GUILayout.Label(SixTitles[i],EditorStyles.boldLabel);
                        GUILayout.Label(f[9]=="Matched" ? f[6] : f[9],EditorStyles.miniLabel);
                    }
                    GUILayout.Label(g.distance>0 && double.IsFinite(g.distance) ? Length(g.distance) : "—",EditorStyles.boldLabel,GUILayout.Width(100));
                    void Cell(Result r,bool distance)
                    {
                        using var cell = new EditorGUILayout.VerticalScope(GUILayout.Width(265));
                        GUILayout.Label(Boundary(r,distance),EditorStyles.boldLabel);
                        if (r?.low != null && r.high != null)
                            GUILayout.Label($"{r.low.average:P2} → {r.high.average:P2}   {State(r.status)}",EditorStyles.miniLabel);
                        else if (distance && r?.low != null && r.pass > 0)
                            GUILayout.Label("通過確認 " + Length(r.pass),EditorStyles.miniLabel);
                    }
                    Cell(g,false);
                    Cell(d,true);
                }
                EditorGUILayout.HelpBox("両描画順の平均誤表示率が25%をまたぐ実測区間です。距離は局所的な境界で、以遠でも再び分離する場合があります。128地点の平均は「統計 E25」で確認できます。",MessageType.None);
            }

            static readonly int[] OverviewOrder = {2,3,1,4,0,5};

            bool performance;
            const string TimingFile = Root + "/timing-summary.panel.csv";
            string timingDevice;
            readonly List<(int objects,string motion,bool brg,bool standard,string label,string values,string runs)> timings = new();
            int[] counts = Array.Empty<int>();
            int objectIndex, motionIndex = 1;

            void ReadTiming()
            {
                timings.Clear();
                warning = null;
                objectIndex = 0;
                const string prefix = "Omni.LargeWorld.Timing.v1 ";
                try
                {
                    using var input = File.OpenText(TimingFile);
                    string first = input.ReadLine();
                    if (first == null || !first.StartsWith(prefix,StringComparison.Ordinal) || first.Length == prefix.Length)
                        throw new FormatException("計時環境の記録がありません");
                    timingDevice = first.Substring(prefix.Length);
                    var header = input.ReadLine()?.Split(',') ?? Array.Empty<string>();
                    var seen = new HashSet<string>();
                    while (input.ReadLine() is string line)
                    {
                        var row = line.Split(',');
                        if (row.Length != header.Length) throw new FormatException("計時列の不一致");
                        string Field(string name)
                        {
                            int index = Array.IndexOf(header,name);
                            return index < 0 ? throw new FormatException(name) : row[index];
                        }
                        double Nonnegative(string field)
                        {
                            double v = Number(Field(field));
                            return double.IsFinite(v) && v >= 0 ? v : throw new FormatException(field);
                        }
                        string mode = Field("mode"), motion = Field("motion");
                        int id = Array.IndexOf(SixModes,mode);
                        bool brg = bool.Parse(Field("brg")), h2 = bool.Parse(Field("h2"));
                        int objects = int.Parse(Field("objects"),CultureInfo.InvariantCulture);
                        int n = int.Parse(Field("samples"),CultureInfo.InvariantCulture);
                        int gpu = int.Parse(Field("gpuValid"),CultureInfo.InvariantCulture);
                        if (id < 0 || (id < 3 && brg) || objects <= 0 || n <= 0 || gpu < 0 || gpu > n ||
                            gpu + Nonnegative("gpuMissing") != n || motion is not ("still" or "translate" or "rotate") ||
                            !seen.Add($"{mode}/{brg}/{h2}/{objects}/{motion}/{Field("attachment")}"))
                            throw new FormatException("計時の件数・方式・重複を確認してください");
                        string title = id < 3 ? SixTitles[id] + (h2 ? "（H2 試行）" : "（従来試行）")
                            : SixTitles[id].Replace("H2",h2 ? "H2" : "従来");
                        string relative = brg ? (Nonnegative("relativeBytesTotal")/n).ToString("F1") : "未計測";
                        string values = $"CPU {Nonnegative("cpuMedianMs"):F3} ms";
                        string bytes = $"相対座標 {relative}   H2 表 {Nonnegative("h2BytesTotal")/n:F1}   発行欠測 {Nonnegative("missingFrames"):F0} 件";
                        timings.Add((objects,motion,brg,id < 3,title+"    "+Field("attachment"),values+"\n"+bytes,Field("runs")));
                    }
                    counts = timings.Select(t => t.objects).Distinct().OrderByDescending(v => v).ToArray();
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException or FormatException or OverflowException)
                {
                    timings.Clear();
                    warning = "計時記録を読み込めません。 " + e.Message;
                }
            }

            void DrawTiming()
            {
                if (timings.Count == 0) { EditorGUILayout.HelpBox(TimingFile + " に有効な記録がありません。",MessageType.Info); return; }
                GUILayout.Label("保存済み計時　" + timingDevice,EditorStyles.wordWrappedLabel);
                using (new EditorGUILayout.HorizontalScope())
                {
                    objectIndex = EditorGUILayout.Popup(objectIndex,counts.Select(n => n+" 物体").ToArray(),GUILayout.Width(105));
                    motionIndex = GUILayout.Toolbar(motionIndex,new[] {"静止","平行移動","回転"},GUILayout.Width(245));
                    showBrg = GUILayout.Toolbar(showBrg ? 1 : 0,new[] {"Renderer","製品 BRG"},GUILayout.Width(210)) == 1;
                }
                GUILayout.Label("CPU は Camera.Render の中央値。転送は B/フレーム。標準透視は通常 Renderer。方式にカーソルを置くと試行 ID を表示。",EditorStyles.wordWrappedMiniLabel);
                GUILayout.Label("GPU 時間と GC は出しません。この記録の測り方に誤りがあったためです。測り直した値は H2RemainingResults.md にあります。",EditorStyles.wordWrappedMiniLabel);
                string motion = new[] {"still","translate","rotate"}[motionIndex];
                using var body = new EditorGUILayout.ScrollViewScope(scroll);
                scroll = body.scrollPosition;
                bool found = false;
                foreach (var t in timings)
                {
                    if (t.objects != counts[objectIndex] || t.motion != motion) continue;
                    if (!t.standard && t.brg != showBrg) continue;
                    found |= !t.standard;
                    using var line = new EditorGUILayout.HorizontalScope(EditorStyles.helpBox);
                    GUILayout.Label(new GUIContent(t.label,t.runs),EditorStyles.boldLabel,GUILayout.Width(320));
                    GUILayout.Label(t.values,GUILayout.Width(490));
                }
                if (!found) EditorGUILayout.HelpBox("選択した経路の対数深度の記録がありません。",MessageType.Info);
            }

            int revision;
            public void Draw(float width)
            {
                if (revision != LargeWorldStudyJob.Revision && Event.current.type == EventType.Layout)
                {
                    revision = LargeWorldStudyJob.Revision;
                    Reload();
                }
                using (new EditorGUILayout.HorizontalScope(EditorStyles.toolbar))
                {
                    GUILayout.Label(performance ? "LargeWorld   /   描画時間と転送量" : flicker ? "LargeWorld   /   移動中のちらつき" : Phase ? $"LargeWorld   /   統計 {Metric}" : Distance ? "LargeWorld   /   平均誤表示率25%の交差区間" : $"LargeWorld   /   平均誤表示率 {Threshold:P0} の境界", EditorStyles.boldLabel);
                    GUILayout.FlexibleSpace();
                    if (GUILayout.Button("記録を再読込", EditorStyles.toolbarButton)) Reload();
                    if (latestOnly && GUILayout.Button("閉じる", EditorStyles.toolbarButton))
                        EditorApplication.delayCall += HideGameOverlay;
                }
                int current = performance ? 8 : flicker ? 9 : overview ? 0 : tab+1;
                int next = GUILayout.Toolbar(current, new[] { "E25 一覧", "E25 すき間", "E05 すき間", "E01 すき間", "E25 距離", "統計 E25", "統計 E05", "統計 E01", "性能", "ちらつき" });
                if (next != current) { performance = next == 8; flicker = next == 9; overview = next == 0; tab = performance || flicker ? 0 : Math.Max(0,next-1); scroll = Vector2.zero; Reload(); }
                if (!performance && !flicker) LargeWorldStudyJob.Draw(ref showBrg);
                if (warning != null) EditorGUILayout.HelpBox(warning, MessageType.Warning);
                if (performance) { DrawTiming(); return; }
                if (flicker) { DrawMotion(); return; }
                if (overview) { DrawOverview(); return; }
                if (Phase) { DrawPhase(width); return; }
                GUILayout.Label($"{(latestOnly ? "直近の完了記録（保存済み）" : "実測結果")}   /   {Metric}-v2   /   旧形式 {legacy} 件・未完了または不整合 {incomplete} 件を除外", EditorStyles.miniLabel);
                if (runs.Count == 0)
                {
                    EditorGUILayout.HelpBox(Root + " に対象の測定記録がありません。旧形式の正順分離率による探索結果は使用しません。", MessageType.Info);
                    return;
                }
                selected = EditorGUILayout.Popup("記録日時（UTC）・対数側", selected,
                    runs.Select(r => r.id + (r.brg ? "   BRG" : "   Renderer") +
                        (Distance ? "   指定 " + Length(r.requested) : "") + (r.complete ? "   実行完了" : "   完了記録なし")).ToArray());
                var run = runs[selected];
                GUILayout.Label(run.device, EditorStyles.miniLabel);
                if (run.six) { DrawSix(run); return; }
                if (!run.complete) EditorGUILayout.HelpBox("completed.txt がありません。表示中の記録は未完了です。", MessageType.Warning);
                if (Distance)
                    EditorGUILayout.HelpBox("距離の下側は平均誤表示率25%以下、上側は25%超の実測点です。距離によって分離状態が変わるため、区間内外の表示品質や最大到達距離を保証しません。", MessageType.Info);
                using var view = new EditorGUILayout.ScrollViewScope(scroll);
                scroll = view.scrollPosition;
                using (new EditorGUILayout.HorizontalScope())
                    for (int i = 0; i < run.results.Length; i++) Show(run, i, Mathf.Max(324, (width-40)/3));
                EditorGUILayout.HelpBox("誤表示率は重なり画素に奥の板の色が残った割合です。描画順を入れ替えた2回の平均で境界を判定します。", MessageType.None);
            }
        }
    }
}
