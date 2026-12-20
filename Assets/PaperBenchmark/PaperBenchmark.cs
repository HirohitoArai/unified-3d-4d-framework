// PaperBenchmark.cs
// One-button re-measurement for the paper tables (3D + 4D boolean operations).
//
// How to run (Unity Editor):
//   Tools > Paper Benchmark > Run D Remeasure (Table5+6, Play mode)
// Results are written to <project root>/paper_benchmark_results.csv
// (one row is flushed to the file as soon as a pair finishes, so a partial
//  log remains even if a later pair throws or the run is cancelled).
//
// Timing scope: ONLY BooleanManager{3D,4D}.CutMeshes() is timed with
// Stopwatch. Scene/object setup, facet selection for Union/Intersection/
// Difference, accuracy aggregation and file output are outside the timer.
// Each pair gets WarmupTrials (3) untimed runs first (JIT warmup), then Trials (10)
// timed runs; GC.Collect() is called before each timed run (outside the
// timer). The log contains median / mean / min / max and every trial.
//
// Conditions (same as the paper tables):
//   ObjB shifted +0.5 on every axis, CELLSIZE = 0.1, difference = B - A.
//   4D accuracy: volume vs reference, |S|, unmatched ridges,
//   3000-point inside/outside parity (points: uniform in [-2.6,2.6]^4,
//   System.Random seed 0, same points for all 30 operations).
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Reflection;
using UnityEngine;
using FacetData3D = Geometry3D.FacetData3D;
using FacetData4D = Geometry4D.FacetData4D;

public static class PaperBenchmark
{
    // ---- knobs (edit here when debugging) ----
    public const int WarmupTrials = 3;   // untimed CutMeshes() runs per pair
    public const int Trials = 10;        // timed CutMeshes() runs per pair
    public const float CellSize = 0.1f;  // CELLSIZE for both 3D and 4D
    public const string LogFileName = "paper_benchmark_results.csv";

    public static string LastLogPath { get; private set; }
    public static string LastWarnings { get; private set; } = "";
    static readonly List<string> Warnings = new List<string>();
    public static string LogPath => LastLogPath ??
        Path.Combine(Directory.GetCurrentDirectory(), LogFileName);

    // Optional progress callback (set by the Editor menu entry).
    // Return false to cancel; the partial log is kept.
    public static Func<string, float, bool> Progress;

    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    static string F(double x, string fmt = "F6") => x.ToString(fmt, Inv);

    // Reference volumes (4D), order: pairs
    // (0,0)(0,1)(0,2)(0,3)(1,1)(1,2)(1,3)(2,2)(2,3)(3,3),
    // ops Union, Intersection, Difference(B-A). From reference30.csv.
    static readonly double[] Ref = {
        26.9375,5.0625,10.9375, 16.432,0.432,0.432, 26.987185045746838,5.846977887033449,10.987185045746841,
        24.0415,2.4705,8.0415, 1.7245,0.0035,0.8605, 17.38436259085859,0.3138003419217032,16.52036259085859,
        11.194,0.182,10.33, 27.054113094932937,6.6142127706276534,10.219950162152639,
        24.47684324382867,2.8693196889516277,7.64268031104837, 20.052,0.972,9.54 };


    // Runs the benchmark and returns the log file path.
    public static string Run(bool fourDOnly = false, bool threeDOnly = false)
    {
        string stamp = DateTime.Now.ToString("yyyyMMdd_HHmmss", Inv);
        string path = Path.Combine(Directory.GetCurrentDirectory(),
            "paper_benchmark_results_" + stamp + ".csv");
        LastLogPath = path;
        Warnings.Clear();
        using (var w = new StreamWriter(path, false))
        {
            void Line(string s) { w.WriteLine(s); w.Flush(); }

            Line("# PaperBenchmark " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", Inv));
            Line("# unity," + Application.unityVersion);
            Line("# platform," + Application.platform);
            Line("# mode,full(all combinations)");
            Line("# boolean3d_mode,D standard (broad all-pairs+AABB, inside/outside all-search, candidate order unified by input indices); grid paths kept for ablation reproduction only");
            Line("# boolean4d_mode,D standard (broad all-pairs+AABB, inside/outside all-search, candidate order unified by input indices); grid paths kept for ablation reproduction only");
            Line("# os," + SystemInfo.operatingSystem);
            Line("# cpu," + SystemInfo.processorType + " x" + SystemInfo.processorCount);
            Line("# memory_mb," + SystemInfo.systemMemorySize);
            Line("# editor," + Application.isEditor + " playing," + Application.isPlaying);
            Line("# git_commit," + GitCommit());
            Line("# timing_scope,common processing only: CutMeshes() (intersection test, re-tessellation, inside/outside classification); result construction per operation and file output excluded");
            Line("# accuracy_source,output of the last timed trial (no extra CutMeshes call for accuracy)");
            Line("# warmup_trials," + WarmupTrials);
            Line("# trials," + Trials + " (GC.Collect before each timed trial, outside the timer; median is the reported value)");
            Line("# cellsize," + F(CellSize, "F2") + " (grid ablation condition; unused by standard D)");
            Line("# eps_boolean3d," + ConstEps(typeof(BooleanManager3D)));
            Line("# eps_boolean4d," + ConstEps(typeof(BooleanManager4D)));
            Line("# eps_buildconvex3d," + ConstEps(typeof(BuildConvexMesh3D)));
            Line("# eps_buildconvex4d," + ConstEps(typeof(BuildConvexMesh4D)));
            Line("# placement,ObjA at origin with no rotation; ObjB shifted +0.5 on every axis with no rotation");
            Line("# difference,B-A");
            try
            {
                if (!threeDOnly) Run4D(Line);
                if (!fourDOnly) Run3D(Line);
                foreach (var warn in Warnings) Line("# WARNING: " + warn);
                Line("# warnings," + Warnings.Count);
                Line("# done");
            }
            catch (OperationCanceledException)
            {
                Line("# cancelled (partial results above)");
                UnityEngine.Debug.LogWarning("[PaperBenchmark] cancelled; partial log: " + path);
            }
            catch (Exception e)
            {
                Line("# FAILED: " + e);
                UnityEngine.Debug.LogError(e);
                throw;
            }
        }
        LastWarnings = Warnings.Count == 0 ? "" :
            Warnings.Count + " warning(s):\n" + string.Join("\n", Warnings);
        UnityEngine.Debug.Log("[PaperBenchmark] wrote " + path);
        return path;
    }


    // ---- Mesh export + accuracy on the same output mesh ----
    // One CutMeshes() per pair (same code, input and conditions as the
    // timed run). For every operation the existing accuracy values
    // (volume, reference, difference, |S|, unmatched ridges,
    // 3000-point mismatch) are computed from that output mesh and
    // written to a CSV, and the output facets themselves are written
    // to a binary file so further validation can run on exactly the
    // mesh that was produced here, not on a regenerated one.
    //
    // Binary format (little-endian):
    //   magic "PBXM", uint32 version=1
    //   int32 conditionTextBytes, UTF-8 condition text
    //   int32 objectCount; per object: string name (int32 len + UTF-8),
    //     int32 vertexCount, float32 vertices (vertexCount*4),
    //     int32 facetCount, int32 facetIndices (facetCount*4),
    //     float32 facetNormals (facetCount*4)
    //   int32 operationCount; per operation: string a, string b,
    //     string op, int32 facetCount, then per facet
    //     float32 vertices (4*4) and float32 normal (4)
    public static string RunExport()
    {
        string stamp = DateTime.Now.ToString("yyyyMMdd_HHmmss", Inv);
        string csvPath = Path.Combine(Directory.GetCurrentDirectory(),
            "paper_mesh_export_" + stamp + ".csv");
        string binPath = Path.Combine(Directory.GetCurrentDirectory(),
            "paper_mesh_export_" + stamp + ".bin");
        LastLogPath = csvPath;
        Warnings.Clear();

        BooleanManager4D.UseGrid = false;
        BooleanManager4D.UseInsideOutsideGrid = false;
        BooleanManager4D.SortCandidatePairs = true;
        BooleanManager4D.ProfileEnabled = false;
        var objects = new[] { PaperObjects4D.Cube(), PaperObjects4D.Pole(), PaperObjects4D.Random(), PaperObjects4D.HollowCube() };
        var names = new[] { "Cube", "Pole", "Random", "Hollow Cube" };
        var shift = new Vector4(0.5f, 0.5f, 0.5f, 0.5f);
        var pairs = new List<(int, int)>();
        for (int i = 0; i < 4; i++) for (int j = i; j < 4; j++) pairs.Add((i, j));

        string conditions =
            "boolean4d_mode=D standard (broad all-pairs+AABB, inside/outside all-search, candidate order unified)\n" +
            "unity=" + Application.unityVersion + "\n" +
            "platform=" + Application.platform + "\n" +
            "os=" + SystemInfo.operatingSystem + "\n" +
            "editor=" + Application.isEditor + " playing=" + Application.isPlaying + "\n" +
            "git_commit=" + GitCommit() + "\n" +
            "cellsize=" + F(CellSize, "F2") + " (grid ablation condition; unused by standard D)\n" +
            "eps_boolean4d=" + ConstEps(typeof(BooleanManager4D)) + "\n" +
            "placement=ObjA at origin no rotation; ObjB shifted +0.5 on every axis no rotation\n" +
            "difference=B-A\n" +
            "exported=" + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", Inv) + "\n";

        using (var csv = new StreamWriter(csvPath, false))
        using (var bin = new BinaryWriter(File.Create(binPath)))
        {
            void Line(string s) { csv.WriteLine(s); csv.Flush(); }
            void WriteString(string s)
            {
                var bytes = System.Text.Encoding.UTF8.GetBytes(s);
                bin.Write(bytes.Length);
                bin.Write(bytes);
            }

            Line("# PaperBenchmark mesh export + accuracy " +
                 DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", Inv));
            foreach (var c in conditions.Split('\n'))
                if (c.Length > 0) Line("# " + c);
            Line("# accuracy_source,same output mesh as written to the .bin file");
            Line("a,b,op,facets,volume,ref,diff,gapS,unmatched,mismatch3000");

            bin.Write(System.Text.Encoding.ASCII.GetBytes("PBXM"));
            bin.Write(1);
            WriteString(conditions);
            bin.Write(objects.Length);
            for (int i = 0; i < objects.Length; i++)
            {
                WriteString(names[i]);
                bin.Write(objects[i].VertexCount);
                foreach (var v in objects[i].Vertices) bin.Write(v);
                bin.Write(objects[i].FacetCount);
                foreach (var idx in objects[i].FacetIndices) bin.Write(idx);
                foreach (var n in objects[i].FacetNormals) bin.Write(n);
            }
            bin.Write(pairs.Count * 3);

            var pts = SamplePoints();
            int seq = 0;
            for (int pi = 0; pi < pairs.Count; pi++)
            {
                var (ia, ib) = pairs[pi];
                ReportProgress($"export 4D {names[ia]}-{names[ib]} ({pi + 1}/{pairs.Count})",
                               (float)pi / pairs.Count);
                var created = new List<GameObject>();
                try
                {
                    var mgrGo = NewHidden("PaperBenchmarkExport4D", created);
                    var mgr = mgrGo.AddComponent<BooleanManager4D>();
                    mgr.CELLSIZE = CellSize;
                    mgr.MesheA = MakeRender4D(objects[ia], Vector4.zero, created);
                    mgr.MesheB = MakeRender4D(objects[ib], shift, created);
                    foreach (var go in created) go.SetActive(false);

                    var cut = (Action)Delegate.CreateDelegate(typeof(Action), mgr,
                        typeof(BooleanManager4D).GetMethod("CutMeshes",
                            BindingFlags.NonPublic | BindingFlags.Instance));
                    cut();

                    const BindingFlags BF = BindingFlags.NonPublic | BindingFlags.Instance;
                    var t = typeof(BooleanManager4D);
                    HashSet<FacetData4D> Set4(string name) =>
                        (HashSet<FacetData4D>)t.GetField(name, BF).GetValue(mgr);
                    var ainB = Set4("_AinB");
                    var aoutB = Set4("_AoutB");
                    var binA = Set4("_BinA");
                    var boutA = Set4("_BoutA");
                    // Shared result selection (BooleanResult), same as the
                    // normal Play-mode save path.
                    var union = BooleanResult.Select4D(ainB, aoutB, binA, boutA, "Union");
                    var inter = BooleanResult.Select4D(ainB, aoutB, binA, boutA, "Intersection");
                    var diff = BooleanResult.Select4D(ainB, aoutB, binA, boutA, "Difference");

                    var lists = new[] { union, inter, diff };
                    var ops = new[] { "Union", "Intersection", "Difference" };
                    bool[] inA = Inside(pts, Build4D(objects[ia], Vector4.zero));
                    bool[] inB = Inside(pts, Build4D(objects[ib], shift));
                    for (int k = 0; k < 3; k++)
                    {
                        var acc = Accuracy(lists[k]);
                        bool[] got = Inside(pts, lists[k].ToArray());
                        int mismatch = 0;
                        for (int i = 0; i < pts.Length; i++)
                        {
                            bool exp = k == 0 ? (inA[i] || inB[i]) : k == 1 ? (inA[i] && inB[i]) : (inB[i] && !inA[i]);
                            if (exp != got[i]) mismatch++;
                        }
                        Line(string.Join(",", names[ia], names[ib], ops[k], lists[k].Count,
                            F(acc.Vol, "F9"), F(Ref[seq], "F9"), F(acc.Vol - Ref[seq], "G6"),
                            F(acc.Gap, "G6"), acc.Unmatched, mismatch));
                        WriteString(names[ia]);
                        WriteString(names[ib]);
                        WriteString(ops[k]);
                        bin.Write(lists[k].Count);
                        foreach (var f in lists[k])
                        {
                            foreach (var v in f.FacetVert)
                            {
                                bin.Write(v.x); bin.Write(v.y);
                                bin.Write(v.z); bin.Write(v.w);
                            }
                            bin.Write(f.FacetNormal.x); bin.Write(f.FacetNormal.y);
                            bin.Write(f.FacetNormal.z); bin.Write(f.FacetNormal.w);
                        }
                        bin.Flush();
                        seq++;
                    }
                }
                catch (OperationCanceledException) { throw; }
                catch (Exception e)
                {
                    Line($"# 4D {names[ia]}-{names[ib]} FAILED: {e.Message}");
                    UnityEngine.Debug.LogError(e);
                    seq += 3;
                }
                finally { DestroyObjects(created); }
            }
            Line("# done");
        }
        LastWarnings = "";
        UnityEngine.Debug.Log("[PaperBenchmark] wrote " + csvPath + " and " + binPath);
        return csvPath;
    }

    static void ReportProgress(string label, float fraction)
    {
        UnityEngine.Debug.Log("[PaperBenchmark] " + label);
        if (Progress != null && !Progress(label, fraction))
            throw new OperationCanceledException();
    }

    // Warmup + timed trials of one CutMeshes() call. Returns trial times (ms).
    // probeCounts (outside the timer) reads the Union/Intersection/Difference
    // facet counts after each run so count drift between trials is caught.
    // The output left in the manager after the last timed trial is the exact
    // output the accuracy aggregation reads; accuracy never re-runs CutMeshes.
    static double[] TimeCut(Action cut, Func<int[]> probeCounts, string label)
    {
        int[] reference = null;
        void CheckCounts(string phase)
        {
            int[] counts = probeCounts();
            if (reference == null) { reference = counts; return; }
            for (int i = 0; i < counts.Length; i++)
                if (counts[i] != reference[i])
                    Warn(label + " facet count changed at " + phase +
                         ": " + string.Join("/", reference) + " -> " +
                         string.Join("/", counts));
        }
        for (int i = 0; i < WarmupTrials; i++) { cut(); CheckCounts("warmup " + (i + 1)); }
        var times = new double[Trials];
        for (int i = 0; i < Trials; i++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            var sw = Stopwatch.StartNew();
            cut();
            sw.Stop();
            times[i] = sw.Elapsed.TotalMilliseconds;
            CheckCounts("trial " + (i + 1));
        }
        return times;
    }

    static (double median, double mean, double min, double max, double stddev, double iqr) Stats(double[] times)
    {
        var sorted = (double[])times.Clone();
        Array.Sort(sorted);
        double sum = 0;
        foreach (var t in times) sum += t;
        double median = sorted.Length % 2 == 1
            ? sorted[sorted.Length / 2]
            : (sorted[sorted.Length / 2 - 1] + sorted[sorted.Length / 2]) / 2.0;
        double mean = sum / times.Length;
        double varSum = 0;
        foreach (var x in times) varSum += (x - mean) * (x - mean);
        // Inclusive quartiles (same definition as the paper tables).
        double Quartile(double q)
        {
            double rank = q * (sorted.Length - 1);
            int lo = (int)Math.Floor(rank);
            int hi = Math.Min(lo + 1, sorted.Length - 1);
            return sorted[lo] + (sorted[hi] - sorted[lo]) * (rank - lo);
        }
        return (median, mean, sorted[0], sorted[sorted.Length - 1],
                Math.Sqrt(varSum / times.Length), Quartile(0.75) - Quartile(0.25));
    }

    static string ConstEps(Type type)
    {
        var f = type.GetField("EPS", BindingFlags.NonPublic | BindingFlags.Public |
                                     BindingFlags.Static | BindingFlags.Instance);
        return f == null ? "unknown" : Convert.ToString(f.GetValue(null), Inv);
    }

    static string GitCommit()
    {
        try
        {
            string gitDir = Path.Combine(Directory.GetCurrentDirectory(), ".git");
            string head = File.ReadAllText(Path.Combine(gitDir, "HEAD")).Trim();
            if (!head.StartsWith("ref: ")) return head;
            string refName = head.Substring(5).Trim();
            string refPath = Path.Combine(gitDir, refName.Replace('/', Path.DirectorySeparatorChar));
            if (File.Exists(refPath)) return File.ReadAllText(refPath).Trim();
            string packed = Path.Combine(gitDir, "packed-refs");
            if (File.Exists(packed))
                foreach (var line in File.ReadAllLines(packed))
                    if (line.EndsWith(" " + refName)) return line.Split(' ')[0];
            return "unknown";
        }
        catch { return "unknown (not a git checkout)"; }
    }

    static void Warn(string message)
    {
        Warnings.Add(message);
        UnityEngine.Debug.LogWarning("[PaperBenchmark] WARNING: " + message);
    }

    static string TrialList(double[] times)
    {
        var parts = new string[times.Length];
        for (int i = 0; i < times.Length; i++) parts[i] = F(times[i], "F2");
        return string.Join(";", parts);
    }

    static void DestroyObjects(List<GameObject> objects)
    {
        foreach (var go in objects)
        {
            if (go == null) continue;
            if (Application.isPlaying) UnityEngine.Object.Destroy(go);
            else UnityEngine.Object.DestroyImmediate(go);
        }
        objects.Clear();
    }

    static GameObject NewHidden(string name, List<GameObject> objects)
    {
        var go = new GameObject(name);
        go.hideFlags = HideFlags.HideAndDontSave;
        objects.Add(go);
        return go;
    }

    // ---------------- 4D ----------------
    static void Run4D(Action<string> line)
    {
        // Standard implementation D (also the default); set explicitly
        // so a previous ablation/profile run cannot leak its mode in.
        BooleanManager4D.UseGrid = false;
        BooleanManager4D.UseInsideOutsideGrid = false;
        BooleanManager4D.SortCandidatePairs = true;
        BooleanManager4D.ProfileEnabled = false;
        var objects = new[] { PaperObjects4D.Cube(), PaperObjects4D.Pole(), PaperObjects4D.Random(), PaperObjects4D.HollowCube() };
        var names = new[] { "Cube", "Pole", "Random", "Hollow Cube" };
        var shift = new Vector4(0.5f, 0.5f, 0.5f, 0.5f);
        var pairs = new List<(int, int)>();
        for (int i = 0; i < 4; i++) for (int j = i; j < 4; j++) pairs.Add((i, j));

        line("# section,boolean4d");
        line("# common_time_ms = CutMeshes() time for the pair (one value per pair, shared by the three operations)");
        line("a,b,op,facets,common_time_ms_median,common_time_ms_mean,common_time_ms_min,common_time_ms_max,common_time_ms_stddev,common_time_ms_iqr,common_time_ms_trials,a_vertices,a_facets,b_vertices,b_facets,volume,ref,diff,gapS,unmatched,mismatch3000");
        var pts = SamplePoints();
        int seq = 0;
        for (int pi = 0; pi < pairs.Count; pi++)
        {
            var (ia, ib) = pairs[pi];
            ReportProgress($"4D {names[ia]}-{names[ib]} ({pi + 1}/{pairs.Count})",
                           0.9f * pi / pairs.Count);
            var created = new List<GameObject>();
            try
            {
                var mgrGo = NewHidden("PaperBenchmark4D", created);
                var mgr = mgrGo.AddComponent<BooleanManager4D>();
                mgr.CELLSIZE = CellSize;
                mgr.MesheA = MakeRender4D(objects[ia], Vector4.zero, created);
                mgr.MesheB = MakeRender4D(objects[ib], shift, created);
                foreach (var go in created) go.SetActive(false);

                var cut = (Action)Delegate.CreateDelegate(typeof(Action), mgr,
                    typeof(BooleanManager4D).GetMethod("CutMeshes",
                        BindingFlags.NonPublic | BindingFlags.Instance));
                const BindingFlags BF = BindingFlags.NonPublic | BindingFlags.Instance;
                var t = typeof(BooleanManager4D);
                HashSet<FacetData4D> Set4(string name) =>
                    (HashSet<FacetData4D>)t.GetField(name, BF).GetValue(mgr);
                int[] Probe4() => new[]
                {
                    Set4("_AoutB").Count + Set4("_BoutA").Count,
                    Set4("_AinB").Count + Set4("_BinA").Count,
                    Set4("_BoutA").Count + Set4("_AinB").Count,
                };
                double[] times = TimeCut(cut, Probe4, $"4D {names[ia]}-{names[ib]}");
                var st = Stats(times);

                // Facet selection (outside the timer) from the output of the
                // last timed trial above. No extra CutMeshes() call here, so
                // accuracy is measured on the same mesh that was timed.
                var ainB = Set4("_AinB");
                var aoutB = Set4("_AoutB");
                var binA = Set4("_BinA");
                var boutA = Set4("_BoutA");
                // Shared result selection (BooleanResult), same as the
                // normal Play-mode save path.
                var union = BooleanResult.Select4D(ainB, aoutB, binA, boutA, "Union");
                var inter = BooleanResult.Select4D(ainB, aoutB, binA, boutA, "Intersection");
                var diff = BooleanResult.Select4D(ainB, aoutB, binA, boutA, "Difference");

                var lists = new[] { union, inter, diff };
                var ops = new[] { "Union", "Intersection", "Difference" };
                bool[] inA = Inside(pts, Build4D(objects[ia], Vector4.zero));
                bool[] inB = Inside(pts, Build4D(objects[ib], shift));
                for (int k = 0; k < 3; k++)
                {
                    var acc = Accuracy(lists[k]);
                    bool[] got = Inside(pts, lists[k].ToArray());
                    int mismatch = 0;
                    for (int i = 0; i < pts.Length; i++)
                    {
                        bool exp = k == 0 ? (inA[i] || inB[i]) : k == 1 ? (inA[i] && inB[i]) : (inB[i] && !inA[i]);
                        if (exp != got[i]) mismatch++;
                    }
                    int refIndex = seq;
                    line(string.Join(",", names[ia], names[ib], ops[k], lists[k].Count,
                        F(st.median, "F2"), F(st.mean, "F2"), F(st.min, "F2"), F(st.max, "F2"),
                        F(st.stddev, "F2"), F(st.iqr, "F2"), TrialList(times),
                        objects[ia].VertexCount, objects[ia].FacetCount,
                        objects[ib].VertexCount, objects[ib].FacetCount,
                        F(acc.Vol, "F9"), F(Ref[refIndex], "F9"), F(acc.Vol - Ref[refIndex], "G6"),
                        F(acc.Gap, "G6"), acc.Unmatched, mismatch));
                    UnityEngine.Debug.Log($"[PaperBenchmark] 4D {names[ia]}-{names[ib]} {ops[k]} facets={lists[k].Count} median_ms={F(st.median, "F1")} diff={F(acc.Vol - Ref[refIndex], "G4")} unmatched={acc.Unmatched} mismatch={mismatch}");
                    seq++;
                }
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception e)
            {
                line($"# 4D {names[ia]}-{names[ib]} FAILED: {e.Message}");
                UnityEngine.Debug.LogError(e);
                seq += 3;
            }
            finally { DestroyObjects(created); }
        }
    }

    static RenderMesh4D MakeRender4D(PaperObjects4D.ObjectData obj, Vector4 shift, List<GameObject> created) =>
        PaperBenchmarkCommon.MakeRender4D(obj, shift, created, "PaperBenchmarkMesh4D",
            character: null, hideAndDontSave: true, initializeData: true);

    static FacetData4D[] Build4D(PaperObjects4D.ObjectData obj, Vector4 shift){
        var r=new FacetData4D[obj.FacetCount];
        for(int i=0;i<obj.FacetCount;i++){
            Vector4 V(int vi){int b=vi*4; return new Vector4(obj.Vertices[b],obj.Vertices[b+1],obj.Vertices[b+2],obj.Vertices[b+3])+shift;}
            int fb=i*4;
            var verts=new[]{V(obj.FacetIndices[fb]),V(obj.FacetIndices[fb+1]),V(obj.FacetIndices[fb+2]),V(obj.FacetIndices[fb+3])};
            var n=new Vector4(obj.FacetNormals[fb],obj.FacetNormals[fb+1],obj.FacetNormals[fb+2],obj.FacetNormals[fb+3]);
            r[i]=new FacetData4D(verts,n);
        }
        return r;
    }
    struct Acc{public double Vol,Gap;public int Unmatched;}
    static double[] UnitNormalOrThrow(Vector4 normal)
    {
        double lenSq=(double)normal.x*normal.x+(double)normal.y*normal.y
                    +(double)normal.z*normal.z+(double)normal.w*normal.w;
        if(!(lenSq>0.0)||double.IsInfinity(lenSq))
            throw new InvalidOperationException(
                "Volume evaluation requires a finite, non-zero facet normal: "+normal);
        double inv=1.0/Math.Sqrt(lenSq);
        return new[]{normal.x*inv,normal.y*inv,normal.z*inv,normal.w*inv};
    }
    static Acc Accuracy(List<FacetData4D> facets)
    {
        double vol=0; double[] S=new double[4];
        var index=new Dictionary<string,int>(); int vertCount=0; var quads=new List<int[]>();
        foreach(var f in facets){
            var pts=f.FacetVert;
            double[,] e=new double[3,4];
            for(int j=0;j<3;j++){e[j,0]=pts[j+1].x-pts[0].x;e[j,1]=pts[j+1].y-pts[0].y;e[j,2]=pts[j+1].z-pts[0].z;e[j,3]=pts[j+1].w-pts[0].w;}
            double[,] g=new double[3,3];
            for(int r=0;r<3;r++)for(int c=0;c<3;c++){double s=0;for(int i=0;i<4;i++)s+=e[r,i]*e[c,i];g[r,c]=s;}
            double det=g[0,0]*(g[1,1]*g[2,2]-g[1,2]*g[2,1])-g[0,1]*(g[1,0]*g[2,2]-g[1,2]*g[2,0])+g[0,2]*(g[1,0]*g[2,1]-g[1,1]*g[2,0]);
            double area=Math.Sqrt(Math.Max(det,0))/6.0;
            // Volume and the vector-area sum S require a unit
            // normal; normalise explicitly here instead of
            // relying on the stored normal already being unit.
            double[] n=UnitNormalOrThrow(f.FacetNormal);
            vol+=area*(pts[0].x*n[0]+pts[0].y*n[1]+pts[0].z*n[2]+pts[0].w*n[3])/4.0;
            S[0]+=area*n[0];S[1]+=area*n[1];S[2]+=area*n[2];S[3]+=area*n[3];
            var quad=new int[4];
            for(int i=0;i<4;i++){
                string key=Math.Round(pts[i].x*10000)+","+Math.Round(pts[i].y*10000)+","+Math.Round(pts[i].z*10000)+","+Math.Round(pts[i].w*10000);
                if(!index.TryGetValue(key,out int idx)){idx=vertCount++;index[key]=idx;}
                quad[i]=idx;
            }
            quads.Add(quad);
        }
        var ridgeCount=new Dictionary<string,int>();
        foreach(var q in quads)for(int omit=0;omit<4;omit++){
            var r=new List<int>(); for(int i=0;i<4;i++)if(i!=omit)r.Add(q[i]); r.Sort();
            string key=r[0]+","+r[1]+","+r[2];
            ridgeCount[key]=ridgeCount.TryGetValue(key,out int c)?c+1:1;
        }
        int unmatched=0;
        foreach(var kv in ridgeCount) if(kv.Value==1) unmatched++;
        return new Acc{Vol=vol,Gap=Math.Sqrt(S[0]*S[0]+S[1]*S[1]+S[2]*S[2]+S[3]*S[3]),Unmatched=unmatched};
    }

    static Vector4[] SamplePoints(){
        var rng=new System.Random(0); var pts=new Vector4[3000];
        for(int i=0;i<3000;i++)pts[i]=new Vector4(
            (float)(-2.6+5.2*rng.NextDouble()),(float)(-2.6+5.2*rng.NextDouble()),
            (float)(-2.6+5.2*rng.NextDouble()),(float)(-2.6+5.2*rng.NextDouble()));
        return pts;
    }

    // Ray parity along fixed direction, same form as previous Python check.
    static bool[] Inside(Vector4[] pts, FacetData4D[] facets)
    {
        double[] D={1.0,0.317,0.731,0.193};
        double dn=Math.Sqrt(D[0]*D[0]+D[1]*D[1]+D[2]*D[2]+D[3]*D[3]);
        for(int i=0;i<4;i++)D[i]/=dn;
        var result=new bool[pts.Length];
        // Precompute facet edge matrices and inverses (columns e1,e2,e3,-D)
        int nf=facets.Length;
        var inv=new double[nf][,]; var ok=new bool[nf]; var f0=new double[nf][];
        for(int fi=0;fi<nf;fi++){
            var f=facets[fi];
            double[,] m=new double[4,4];
            double[][] cols={
                new double[]{f.FacetVert[1].x-f.FacetVert[0].x,f.FacetVert[1].y-f.FacetVert[0].y,f.FacetVert[1].z-f.FacetVert[0].z,f.FacetVert[1].w-f.FacetVert[0].w},
                new double[]{f.FacetVert[2].x-f.FacetVert[0].x,f.FacetVert[2].y-f.FacetVert[0].y,f.FacetVert[2].z-f.FacetVert[0].z,f.FacetVert[2].w-f.FacetVert[0].w},
                new double[]{f.FacetVert[3].x-f.FacetVert[0].x,f.FacetVert[3].y-f.FacetVert[0].y,f.FacetVert[3].z-f.FacetVert[0].z,f.FacetVert[3].w-f.FacetVert[0].w},
                new double[]{-D[0],-D[1],-D[2],-D[3]}};
            for(int c=0;c<4;c++)for(int r=0;r<4;r++)m[r,c]=cols[c][r];
            f0[fi]=new double[]{f.FacetVert[0].x,f.FacetVert[0].y,f.FacetVert[0].z,f.FacetVert[0].w};
            inv[fi]=Invert(m,out ok[fi]);
        }
        for(int pi=0;pi<pts.Length;pi++){
            int cnt=0; double[] p={pts[pi].x,pts[pi].y,pts[pi].z,pts[pi].w};
            for(int fi=0;fi<nf;fi++){
                if(!ok[fi])continue;
                double[] rhs=new double[4]; for(int i=0;i<4;i++)rhs[i]=p[i]-f0[fi][i];
                double[] sol=new double[4];
                for(int r=0;r<4;r++){double s=0;for(int c=0;c<4;c++)s+=inv[fi][r,c]*rhs[c];sol[r]=s;}
                double a=sol[0],b=sol[1],c2=sol[2],t=sol[3];
                if(t>1e-7&&a>=-1e-9&&b>=-1e-9&&c2>=-1e-9&&a+b+c2<=1+1e-9)cnt++;
            }
            result[pi]=(cnt%2==1);
        }
        return result;
    }

    static double[,] Invert(double[,] m,out bool ok){
        int n=4; double[,] a=new double[n,2*n];
        for(int r=0;r<n;r++){for(int c=0;c<n;c++)a[r,c]=m[r,c];a[r,n+r]=1;}
        ok=true;
        for(int c=0;c<n;c++){
            int piv=c; double best=Math.Abs(a[c,c]);
            for(int r=c+1;r<n;r++)if(Math.Abs(a[r,c])>best){best=Math.Abs(a[r,c]);piv=r;}
            if(best<1e-12){ok=false;return new double[n,n];}
            if(piv!=c)for(int k=0;k<2*n;k++){double tmp=a[c,k];a[c,k]=a[piv,k];a[piv,k]=tmp;}
            double d=a[c,c]; for(int k=0;k<2*n;k++)a[c,k]/=d;
            for(int r=0;r<n;r++){if(r==c)continue;double f=a[r,c];for(int k=0;k<2*n;k++)a[r,k]-=f*a[c,k];}
        }
        var inv=new double[n,n];
        for(int r=0;r<n;r++)for(int c=0;c<n;c++)inv[r,c]=a[r,n+c];
        return inv;
    }


    // ---------------- 3D ----------------
    static void Run3D(Action<string> line)
    {
        var objects = new[] { PaperObjects3D.Cube(), PaperObjects3D.Pole(), PaperObjects3D.Random(), PaperObjects3D.Hollow() };
        var names = new[] { "Cube", "Pole", "Random", "Hollow Cube" };
        var shift = new Vector3(0.5f, 0.5f, 0.5f);
        var pairs = new List<(int, int)>();
        for (int ia = 0; ia < 4; ia++) for (int ib = ia; ib < 4; ib++) pairs.Add((ia, ib));

        line("# section,boolean3d");
        line("# common_time_ms = CutMeshes() time for the pair (one value per pair, shared by the three operations)");
        line("a,b,op,facets,common_time_ms_median,common_time_ms_mean,common_time_ms_min,common_time_ms_max,common_time_ms_stddev,common_time_ms_iqr,common_time_ms_trials,a_vertices,a_facets,b_vertices,b_facets");
        for (int pi = 0; pi < pairs.Count; pi++)
        {
            var (ia, ib) = pairs[pi];
            ReportProgress($"3D {names[ia]}-{names[ib]} ({pi + 1}/{pairs.Count})",
                           0.9f + 0.1f * pi / pairs.Count);
            var created = new List<GameObject>();
            try
            {
                var mgrGo = NewHidden("PaperBenchmark3D", created);
                var mgr = mgrGo.AddComponent<BooleanManager3D>();
                mgr.CELLSIZE = CellSize;
                mgr.MesheA = MakeRender3D(objects[ia], Vector3.zero, created);
                mgr.MesheB = MakeRender3D(objects[ib], shift, created);
                foreach (var go in created) go.SetActive(false);

                var cut = (Action)Delegate.CreateDelegate(typeof(Action), mgr,
                    typeof(BooleanManager3D).GetMethod("CutMeshes",
                        BindingFlags.NonPublic | BindingFlags.Instance));
                const BindingFlags BF = BindingFlags.NonPublic | BindingFlags.Instance;
                var t = typeof(BooleanManager3D);
                HashSet<FacetData3D> Set3(string name) =>
                    (HashSet<FacetData3D>)t.GetField(name, BF).GetValue(mgr);
                int[] Probe3() => new[]
                {
                    Set3("_AoutB").Count + Set3("_BoutA").Count,
                    Set3("_AinB").Count + Set3("_BinA").Count,
                    Set3("_BoutA").Count + Set3("_AinB").Count,
                };
                double[] times = TimeCut(cut, Probe3, $"3D {names[ia]}-{names[ib]}");
                var st = Stats(times);

                var ainB = Set3("_AinB");
                var aoutB = Set3("_AoutB");
                var binA = Set3("_BinA");
                var boutA = Set3("_BoutA");
                var counts = new[]
                {
                    aoutB.Count + boutA.Count,   // Union
                    ainB.Count + binA.Count,     // Intersection
                    boutA.Count + ainB.Count,    // Difference (B - A)
                };
                var ops = new[] { "Union", "Intersection", "Difference" };
                for (int k = 0; k < 3; k++)
                {
                    line(string.Join(",", names[ia], names[ib], ops[k], counts[k],
                        F(st.median, "F2"), F(st.mean, "F2"), F(st.min, "F2"), F(st.max, "F2"),
                        F(st.stddev, "F2"), F(st.iqr, "F2"), TrialList(times),
                        objects[ia].VertexCount, objects[ia].FacetCount,
                        objects[ib].VertexCount, objects[ib].FacetCount));
                    UnityEngine.Debug.Log($"[PaperBenchmark] 3D {names[ia]}-{names[ib]} {ops[k]} facets={counts[k]} median_ms={F(st.median, "F2")}");
                }
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception e)
            {
                line($"# 3D {names[ia]}-{names[ib]} FAILED: {e.Message}");
                UnityEngine.Debug.LogError(e);
            }
            finally { DestroyObjects(created); }
        }
    }

    static RenderMesh3D MakeRender3D(PaperObjects3D.ObjectData obj, Vector3 shift, List<GameObject> created)
    {
        var go = NewHidden("PaperBenchmarkMesh3D", created);
        go.AddComponent<MeshFilter>();
        go.AddComponent<MeshRenderer>();
        var tr = go.AddComponent<Transform3D>();
        var rm = go.AddComponent<RenderMesh3D>();
        var data = ScriptableObject.CreateInstance<MeshData3D>();
        data.hideFlags = HideFlags.HideAndDontSave;
        var verts = new Vector3[obj.VertexCount];
        for (int i = 0; i < obj.VertexCount; i++)
            verts[i] = new Vector3(obj.Vertices[i * 3], obj.Vertices[i * 3 + 1],
                                   obj.Vertices[i * 3 + 2]) + shift;
        data.Vertices = verts;
        var faces = new Core.FacetInfo3D[obj.FacetCount];
        for (int i = 0; i < obj.FacetCount; i++)
        {
            // Set fields directly: the Core.FacetInfo3D constructor sorts the
            // indices, which would change the facet vertex order of the data.
            var fi = new Core.FacetInfo3D();
            fi.V0 = obj.FacetIndices[i * 3];
            fi.V1 = obj.FacetIndices[i * 3 + 1];
            fi.V2 = obj.FacetIndices[i * 3 + 2];
            fi.Normal = new Vector3(obj.FacetNormals[i * 3], obj.FacetNormals[i * 3 + 1],
                                    obj.FacetNormals[i * 3 + 2]);
            faces[i] = fi;
        }
        data.SurfaceFaces = faces;
        const BindingFlags BF = BindingFlags.NonPublic | BindingFlags.Instance;
        typeof(RenderMesh3D).GetField("_meshData", BF).SetValue(rm, data);
        typeof(RenderMesh3D).GetField("_objectTransform", BF).SetValue(rm, tr);
        typeof(RenderMesh3D).GetField("_characterTransform", BF).SetValue(rm, tr);
        typeof(RenderMesh3D).GetMethod("InitializeData", BF).Invoke(rm, null);
        return rm;
    }
}
