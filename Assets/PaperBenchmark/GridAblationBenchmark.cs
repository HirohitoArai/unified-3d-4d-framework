// GridAblationBenchmark.cs
// Controlled experiment on the spatial grid: is the grid needed at
// each stage, and which implementation is most reasonable at the
// mesh sizes of this study?
//
// Four modes, crossing the two stages that use the grid:
//   A: broad Grid       / inside-outside Grid
//   B: broad All-pairs  / inside-outside Grid
//   C: broad Grid       / inside-outside All-search
//   D: broad All-pairs  / inside-outside All-search (standard)
// Broad All-pairs enumerates every facet pair with the same AABB
// test. Inside-outside All-search builds no grid and tests the ray
// against every input facet of the other shape. Intersection,
// re-subdivision, ray test, quantization and tolerances are the
// existing logic in all modes. Candidate-pair order is unified by
// input facet indices in all modes (SortCandidatePairs; its time
// is recorded separately as sort_ms and is not part of any stage).
// The inside/outside aggregation keys crossing events by quantized
// x and counts sign presence only, so classification does not
// depend on enumeration order or duplicate finds.
//
// Conditions match the paper tables: Cube-Cube, Random-Random and
// Hollow Cube-Hollow Cube (4D), ObjA at origin, ObjB shifted +0.5
// on every axis, no rotation, CELLSIZE = 0.1, difference = B-A.
// Warmup 3 rounds and 10 timed rounds per pair; within each round
// the four modes run in rotated order to spread thermal/load bias.
// GC.Collect() before each timed run, outside CutMeshes().
//
// Identity verification (outside the timed region) compares, per
// pair, every mode and trial against mode A trial 1: candidate
// pair set and order, crossed pair set and order, per-facet
// inside/outside classification (canonical hash of the four sets),
// union/intersection/difference facet counts, output mesh vertex
// coordinates and facet composition (canonical hash), volume
// estimates, and the existing 3,000-point inside/outside results
// (System.Random(0), uniform in [-2.6,2.6]^4, first timed trial
// of each mode). On mismatch the first stage that differs is
// recorded.
//
// Run: press Play, then
// Tools > Paper Benchmark > Run Grid Ablation Benchmark (Play mode).
// The CSV (timestamped, never overwriting) is written to the
// project root and flushed after every trial. On exception the
// CSV ends with a FAILED line and the Console shows DONE (FAILED). Paper numbers
// must be measured on the real machine, plugged in.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using UnityEngine;
using FacetData4D = Geometry4D.FacetData4D;

public class GridAblationBenchmark : MonoBehaviour
{
    public const int WarmupRounds = 3;
    public const int Trials = 10;
    public const float CellSize = 0.1f;

    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    static string F(double x, string fmt = "F3") => x.ToString(fmt, Inv);

    static readonly string[] PairNames = { "Cube", "Random", "Hollow Cube" };

    // mode -> (broad grid, inside/outside grid)
    static readonly (string Name, bool BroadGrid, bool InsideGrid)[] Modes =
    {
        ("A", true, true),
        ("B", false, true),
        ("C", true, false),
        ("D", false, false),
    };

    public static string LastLogPath { get; private set; }

    void Start() { StartCoroutine(RunCoroutine()); }

    IEnumerator RunCoroutine()
    {
        // Manual enumeration so an exception in a step is caught
        // here and reported as DONE (FAILED) instead of silently
        // killing the coroutine with no completion signal.
        var steps = RunSteps(quick: false).GetEnumerator();
        while (true)
        {
            bool moved;
            try { moved = steps.MoveNext(); }
            catch (Exception e)
            {
                UnityEngine.Debug.LogError("[Grid Ablation] FAILED: " + e);
                UnityEngine.Debug.LogError(
                    "===== [Grid Ablation] DONE (FAILED). Output: " +
                    LastLogPath + " =====");
                yield break;
            }
            if (!moved) break;
            yield return null; // let the editor breathe between trials
        }
        UnityEngine.Debug.Log("===== [Grid Ablation] DONE. Output: " + LastLogPath + " =====");
    }

    // Synchronous entry (also used by the out-of-Unity harness).
    // quick=true: Cube-Cube only, warmup 1 / trials 2.
    public static string RunAll(bool quick = false,
                                int warmupOverride = -1, int trialsOverride = -1)
    {
        try
        {
            foreach (var _ in RunSteps(quick, warmupOverride, trialsOverride)) { }
        }
        catch (Exception e)
        {
            UnityEngine.Debug.LogError("[Grid Ablation] FAILED: " + e);
            UnityEngine.Debug.LogError(
                "===== [Grid Ablation] DONE (FAILED). Output: " +
                LastLogPath + " =====");
            throw;
        }
        UnityEngine.Debug.Log(
            "===== [Grid Ablation] DONE. Output: " + LastLogPath + " =====");
        return LastLogPath;
    }

    class Trial
    {
        public string Pair, Mode;
        public int Round, OrderInRound;
        public double BroadBuild, BroadExtract, Broad, Sort, Narrow, Tess;
        public double InsideBuild, InsideExec, Inside, Other, Total;
        public long InA, InB, AllPairs, AabbChecks, Candidates, Crossed;
        public long RetessA, RetessB, InsideTargets;
        public long CellRegBroad, CellRegInside, Enumerated, RayChecks;
        public int Union, Intersection, Difference;
        public double VolUnion, VolIntersection, VolDifference;
        // identity verification material (outside timing)
        public string CandidateIndices, CrossedIndices;
        public string ClassifyHash, UnionHash, IntersectionHash, DifferenceHash;
        public string Points3000; // per op, first timed trial only
    }

    static IEnumerable<object> RunSteps(bool quick,
                                        int warmupOverride = -1,
                                        int trialsOverride = -1)
    {
        int warmup = warmupOverride >= 0 ? warmupOverride
                     : quick ? 1 : WarmupRounds;
        int trials = trialsOverride >= 0 ? trialsOverride
                     : quick ? 2 : Trials;
        string stamp = DateTime.Now.ToString("yyyyMMdd_HHmmss", Inv);
        string path = Path.Combine(Directory.GetCurrentDirectory(),
            "paper_grid_ablation_" + stamp + ".csv");
        LastLogPath = path;
        UnityEngine.Debug.Log("===== [Grid Ablation] START. Output: " + path + " =====");
        var shift = new Vector4(0.5f, 0.5f, 0.5f, 0.5f);
        var allTrials = new List<Trial>();
        var points = SamplePoints();

        using (var w = new StreamWriter(path, false))
        {
            void Line(string s) { w.WriteLine(s); w.Flush(); }

            Line("# GridAblationBenchmark " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", Inv));
            Line("# unity," + Application.unityVersion);
            Line("# platform," + Application.platform);
            Line("# os," + SystemInfo.operatingSystem);
            Line("# cpu," + SystemInfo.processorType + " x" + SystemInfo.processorCount);
            Line("# memory_mb," + SystemInfo.systemMemorySize);
            Line("# editor," + Application.isEditor + " playing," + Application.isPlaying);
            Line("# pairs,Cube-Cube;Random-Random;Hollow Cube-Hollow Cube (4D only)");
            Line("# modes,A=broad Grid/inside Grid (current); B=broad All-pairs/inside Grid; C=broad Grid/inside All-search; D=broad All-pairs/inside All-search");
            Line("# stages,broad_grid_build=grid registration (0 without grid); broad_extract=candidate extraction+AABB (all-pairs: enumeration+AABB); broad=build+extract; sort=candidate order unification (excluded from stages); narrow=facet intersection tests; tessellation=re-subdivision; inside_grid_build=inside/outside grid registration (0 in all-search); inside_exec=classification execution; inside_outside=build+exec; other=residual; total=CutMeshes()");
            Line("# counts,cell_registrations_broad / cell_registrations_inside=grid registrations (0 when that stage has no grid); ray_facet_checks=ray-facet tests actually executed (grid counts repeats via several cells); enumerated_before_dedup=AABB-passing enumerations before duplicate removal");
            Line("# warmup_rounds," + warmup + " trials," + trials +
                 " (mode order rotated each round; GC.Collect before each timed trial, outside CutMeshes)");
            Line("# cellsize," + F(CellSize, "F2"));
            Line("# placement,ObjA at origin with no rotation; ObjB shifted +0.5 on every axis with no rotation");
            Line("# difference,B-A");
            Line("# sort_candidate_pairs,true (candidate order unified by input facet indices in all modes)");
            Line("# identity,each mode/trial compared with mode A trial 1 of the same pair; points3000 from first timed trial of each mode");
            Line("pair,mode,round,order_in_round," +
                 "broad_grid_build_ms,broad_extract_ms,broad_ms,sort_ms,narrow_ms,tessellation_ms," +
                 "inside_grid_build_ms,inside_exec_ms,inside_outside_ms,other_ms,total_ms," +
                 "input_facets_a,input_facets_b,all_pairs,aabb_checks,candidate_pairs,crossed_pairs," +
                 "retessellated_a,retessellated_b,inside_outside_targets," +
                 "cell_registrations_broad,cell_registrations_inside,enumerated_before_dedup,ray_facet_checks," +
                 "union_facets,intersection_facets,difference_facets," +
                 "union_volume,intersection_volume,difference_volume");

            bool completed = false;
            bool prevProfile = BooleanManager4D.ProfileEnabled;
            bool prevGrid = BooleanManager4D.UseGrid;
            bool prevInsideGrid = BooleanManager4D.UseInsideOutsideGrid;
            bool prevSort = BooleanManager4D.SortCandidatePairs;
            try
            {
                int pairIndex = 0;
                foreach (var name in PairNames)
                {
                    pairIndex++;
                    UnityEngine.Debug.Log("[Grid Ablation] pair " + pairIndex + "/3: " + name + "-" + name + " ...");
                    if (quick && name != "Cube") continue;
                    var data = PaperBenchmarkCommon.Obj4D(name);
                    var created = new List<GameObject>();
                    try
                    {
                        var mgrGo = new GameObject("GridAblationBenchmark4D");
                        mgrGo.hideFlags = HideFlags.HideAndDontSave;
                        created.Add(mgrGo);
                        var mgr = mgrGo.AddComponent<BooleanManager4D>();
                        mgr.CELLSIZE = CellSize;
                        mgr.MesheA = PaperBenchmarkCommon.MakeRender4D(
                            data, Vector4.zero, created, "GridAblationMesh4D",
                            character: null, hideAndDontSave: true, initializeData: true);
                        mgr.MesheB = PaperBenchmarkCommon.MakeRender4D(
                            data, shift, created, "GridAblationMesh4D",
                            character: null, hideAndDontSave: true, initializeData: true);
                        foreach (var go in created) go.SetActive(false);
                        var cut = PaperBenchmarkCommon.CutAction(mgr);

                        BooleanManager4D.ProfileEnabled = true;
                        BooleanManager4D.SortCandidatePairs = true;

                        // warmup rounds, mode order rotated
                        for (int r = 0; r < warmup; r++)
                            foreach (var mode in RotatedModes(r))
                            {
                                BooleanManager4D.UseGrid = mode.BroadGrid;
                                BooleanManager4D.UseInsideOutsideGrid = mode.InsideGrid;
                                cut();
                                yield return null;
                            }

                        // timed rounds, mode order rotated
                        for (int r = 0; r < trials; r++)
                        {
                            int order = 0;
                            foreach (var mode in RotatedModes(r))
                            {
                                BooleanManager4D.UseGrid = mode.BroadGrid;
                                BooleanManager4D.UseInsideOutsideGrid = mode.InsideGrid;
                                GC.Collect();
                                GC.WaitForPendingFinalizers();
                                cut();
                                var t = ReadTrial(mgr, name, mode.Name, r + 1, order + 1);
                                if (r == 0)
                                    t.Points3000 = Points3000Signature(mgr, points);
                                allTrials.Add(t);
                                Line(string.Join(",", t.Pair, t.Mode, t.Round, t.OrderInRound,
                                    F(t.BroadBuild), F(t.BroadExtract), F(t.Broad), F(t.Sort),
                                    F(t.Narrow), F(t.Tess),
                                    F(t.InsideBuild), F(t.InsideExec), F(t.Inside),
                                    F(t.Other), F(t.Total),
                                    t.InA, t.InB, t.AllPairs, t.AabbChecks,
                                    t.Candidates, t.Crossed,
                                    t.RetessA, t.RetessB, t.InsideTargets,
                                    t.CellRegBroad, t.CellRegInside, t.Enumerated, t.RayChecks,
                                    t.Union, t.Intersection, t.Difference,
                                    F(t.VolUnion, "F9"), F(t.VolIntersection, "F9"),
                                    F(t.VolDifference, "F9")));
                                UnityEngine.Debug.Log("[GridAblationBenchmark] " + t.Pair +
                                    " mode " + t.Mode + " round " + t.Round +
                                    " total_ms=" + F(t.Total, "F1") +
                                    " broad_ms=" + F(t.Broad, "F1") +
                                    " inside_ms=" + F(t.Inside, "F1"));
                                order++;
                                yield return null;
                            }
                        }
                    }
                    finally
                    {
                        foreach (var go in created)
                        {
                            if (go == null) continue;
                            if (Application.isPlaying) UnityEngine.Object.Destroy(go);
                            else UnityEngine.Object.DestroyImmediate(go);
                        }
                    }
                }

                WriteSummary(Line, allTrials);
                WriteIdentity(Line, allTrials);
                Line("# done");
                completed = true;
            }
            finally
            {
                if (!completed)
                    Line("# FAILED: benchmark aborted before completion" +
                         " (exception in Console); rows above are partial");
                BooleanManager4D.ProfileEnabled = prevProfile;
                BooleanManager4D.UseGrid = prevGrid;
                BooleanManager4D.UseInsideOutsideGrid = prevInsideGrid;
                BooleanManager4D.SortCandidatePairs = prevSort;
            }
        }
    }

    static IEnumerable<(string Name, bool BroadGrid, bool InsideGrid)> RotatedModes(int round)
    {
        for (int i = 0; i < Modes.Length; i++)
            yield return Modes[(i + round) % Modes.Length];
    }

    static Trial ReadTrial(BooleanManager4D mgr, string pair, string mode,
                           int round, int order)
    {
        var union = PaperBenchmarkCommon.SelectOutput(mgr, "Union");
        var inter = PaperBenchmarkCommon.SelectOutput(mgr, "Intersection");
        var diff = PaperBenchmarkCommon.SelectOutput(mgr, "Difference");
        return new Trial
        {
            Pair = pair + "-" + pair, Mode = mode, Round = round, OrderInRound = order,
            BroadBuild = BooleanManager4D.ProfileBroadGridBuildMs,
            BroadExtract = BooleanManager4D.ProfileBroadExtractMs,
            Broad = BooleanManager4D.ProfileBroadMs,
            Sort = BooleanManager4D.ProfileSortMs,
            Narrow = BooleanManager4D.ProfileNarrowMs,
            Tess = BooleanManager4D.ProfileTessellationMs,
            InsideBuild = BooleanManager4D.ProfileInsideGridBuildMs,
            InsideExec = BooleanManager4D.ProfileInsideExecMs,
            Inside = BooleanManager4D.ProfileInsideOutsideMs,
            Other = BooleanManager4D.ProfileOtherMs,
            Total = BooleanManager4D.ProfileTotalMs,
            InA = BooleanManager4D.ProfileInputFacetsA,
            InB = BooleanManager4D.ProfileInputFacetsB,
            AllPairs = BooleanManager4D.ProfileAllPairs,
            AabbChecks = BooleanManager4D.ProfileAabbChecks,
            Candidates = BooleanManager4D.ProfileCandidatePairs,
            Crossed = BooleanManager4D.ProfileCrossedPairs,
            RetessA = BooleanManager4D.ProfileRetessellatedA,
            RetessB = BooleanManager4D.ProfileRetessellatedB,
            InsideTargets = BooleanManager4D.ProfileInsideOutsideTargets,
            CellRegBroad = BooleanManager4D.ProfileCellRegistrations,
            CellRegInside = BooleanManager4D.ProfileCellRegistrationsInsideOutside,
            Enumerated = BooleanManager4D.ProfileEnumeratedBeforeDedup,
            RayChecks = BooleanManager4D.ProfileRayFacetChecks,
            Union = union.Count, Intersection = inter.Count, Difference = diff.Count,
            VolUnion = Volume(union), VolIntersection = Volume(inter),
            VolDifference = Volume(diff),
            CandidateIndices = BooleanManager4D.ProfileCandidatePairIndices,
            CrossedIndices = BooleanManager4D.ProfileCrossedPairIndices,
            ClassifyHash = Hash(
                SetSignature(PaperBenchmarkCommon.ResultSet(mgr, "_AinB")) + "|" +
                SetSignature(PaperBenchmarkCommon.ResultSet(mgr, "_AoutB")) + "|" +
                SetSignature(PaperBenchmarkCommon.ResultSet(mgr, "_BinA")) + "|" +
                SetSignature(PaperBenchmarkCommon.ResultSet(mgr, "_BoutA"))),
            UnionHash = Hash(SetSignature(union)),
            IntersectionHash = Hash(SetSignature(inter)),
            DifferenceHash = Hash(SetSignature(diff)),
        };
    }

    // Canonical facet-set signature: each facet as its sorted vertex
    // coordinates plus normal (F6), facets sorted, so the signature
    // is independent of set iteration order.
    static string SetSignature(IEnumerable<FacetData4D> facets)
    {
        var list = new List<string>();
        foreach (var f in facets)
        {
            var verts = new string[f.FacetVert.Length];
            for (int i = 0; i < verts.Length; i++)
                verts[i] = V(f.FacetVert[i]);
            Array.Sort(verts, StringComparer.Ordinal);
            list.Add(string.Join(";", verts) + "#" + V(f.FacetNormal));
        }
        list.Sort(StringComparer.Ordinal);
        return string.Join("\n", list);
    }

    static string V(Vector4 v) =>
        F(v.x, "F6") + "," + F(v.y, "F6") + "," + F(v.z, "F6") + "," + F(v.w, "F6");

    static string Hash(string s)
    {
        using (var sha = SHA256.Create())
        {
            var bytes = sha.ComputeHash(Encoding.UTF8.GetBytes(s));
            var sb = new StringBuilder(bytes.Length * 2);
            foreach (var b in bytes) sb.Append(b.ToString("x2", Inv));
            return sb.ToString();
        }
    }

    // Existing 3,000 points (same generation as PaperBenchmark):
    // System.Random(0), uniform in [-2.6,2.6]^4.
    static Vector4[] SamplePoints()
    {
        var rng = new System.Random(0);
        var pts = new Vector4[3000];
        for (int i = 0; i < 3000; i++)
            pts[i] = new Vector4(
                (float)(-2.6 + 5.2 * rng.NextDouble()),
                (float)(-2.6 + 5.2 * rng.NextDouble()),
                (float)(-2.6 + 5.2 * rng.NextDouble()),
                (float)(-2.6 + 5.2 * rng.NextDouble()));
        return pts;
    }

    // Inside/outside of the 3,000 points for each operation output,
    // ray parity along a fixed direction (same form as
    // PaperBenchmark.Inside). Returned as "union|intersection|
    // difference" bit strings.
    static string Points3000Signature(BooleanManager4D mgr, Vector4[] points)
    {
        var parts = new string[3];
        string[] ops = { "Union", "Intersection", "Difference" };
        for (int i = 0; i < ops.Length; i++)
        {
            var facets = PaperBenchmarkCommon.SelectOutput(mgr, ops[i]).ToArray();
            var inside = Inside(points, facets);
            var sb = new StringBuilder(inside.Length);
            foreach (var b in inside) sb.Append(b ? '1' : '0');
            parts[i] = sb.ToString();
        }
        return string.Join("|", parts);
    }

    static bool[] Inside(Vector4[] pts, FacetData4D[] facets)
    {
        double[] D = { 1.0, 0.317, 0.731, 0.193 };
        double dn = Math.Sqrt(D[0] * D[0] + D[1] * D[1] + D[2] * D[2] + D[3] * D[3]);
        for (int i = 0; i < 4; i++) D[i] /= dn;
        var result = new bool[pts.Length];
        int nf = facets.Length;
        var inv = new double[nf][,]; var ok = new bool[nf]; var f0 = new double[nf][];
        for (int fi = 0; fi < nf; fi++)
        {
            var f = facets[fi];
            double[,] m = new double[4, 4];
            double[][] cols =
            {
                new double[]{f.FacetVert[1].x-f.FacetVert[0].x,f.FacetVert[1].y-f.FacetVert[0].y,f.FacetVert[1].z-f.FacetVert[0].z,f.FacetVert[1].w-f.FacetVert[0].w},
                new double[]{f.FacetVert[2].x-f.FacetVert[0].x,f.FacetVert[2].y-f.FacetVert[0].y,f.FacetVert[2].z-f.FacetVert[0].z,f.FacetVert[2].w-f.FacetVert[0].w},
                new double[]{f.FacetVert[3].x-f.FacetVert[0].x,f.FacetVert[3].y-f.FacetVert[0].y,f.FacetVert[3].z-f.FacetVert[0].z,f.FacetVert[3].w-f.FacetVert[0].w},
                new double[]{-D[0],-D[1],-D[2],-D[3]}
            };
            for (int c = 0; c < 4; c++) for (int r = 0; r < 4; r++) m[r, c] = cols[c][r];
            f0[fi] = new double[] { f.FacetVert[0].x, f.FacetVert[0].y, f.FacetVert[0].z, f.FacetVert[0].w };
            inv[fi] = Invert(m, out ok[fi]);
        }
        for (int pi = 0; pi < pts.Length; pi++)
        {
            int cnt = 0; double[] p = { pts[pi].x, pts[pi].y, pts[pi].z, pts[pi].w };
            for (int fi = 0; fi < nf; fi++)
            {
                if (!ok[fi]) continue;
                double[] rhs = new double[4]; for (int i = 0; i < 4; i++) rhs[i] = p[i] - f0[fi][i];
                double[] sol = new double[4];
                for (int r = 0; r < 4; r++) { double s = 0; for (int c = 0; c < 4; c++) s += inv[fi][r, c] * rhs[c]; sol[r] = s; }
                double a = sol[0], b = sol[1], c2 = sol[2], t = sol[3];
                if (t > 1e-7 && a >= -1e-9 && b >= -1e-9 && c2 >= -1e-9 && a + b + c2 <= 1 + 1e-9) cnt++;
            }
            result[pi] = (cnt % 2 == 1);
        }
        return result;
    }

    static double[,] Invert(double[,] m, out bool ok)
    {
        int n = 4; double[,] a = new double[n, 2 * n];
        for (int r = 0; r < n; r++) { for (int c = 0; c < n; c++) a[r, c] = m[r, c]; a[r, n + r] = 1; }
        ok = true;
        for (int c = 0; c < n; c++)
        {
            int piv = c; double best = Math.Abs(a[c, c]);
            for (int r = c + 1; r < n; r++) if (Math.Abs(a[r, c]) > best) { best = Math.Abs(a[r, c]); piv = r; }
            if (best < 1e-12) { ok = false; return new double[n, n]; }
            if (piv != c) for (int k = 0; k < 2 * n; k++) { double tmp = a[c, k]; a[c, k] = a[piv, k]; a[piv, k] = tmp; }
            double d = a[c, c]; for (int k = 0; k < 2 * n; k++) a[c, k] /= d;
            for (int r = 0; r < n; r++) { if (r == c) continue; double f = a[r, c]; for (int k = 0; k < 2 * n; k++) a[r, k] -= f * a[c, k]; }
        }
        var inv = new double[n, n];
        for (int r = 0; r < n; r++) for (int c = 0; c < n; c++) inv[r, c] = a[r, n + c];
        return inv;
    }

    static double[] UnitNormalOrThrow(Vector4 normal)
    {
        double lenSq = (double)normal.x * normal.x + (double)normal.y * normal.y
                     + (double)normal.z * normal.z + (double)normal.w * normal.w;
        if (!(lenSq > 0.0) || double.IsInfinity(lenSq))
            throw new InvalidOperationException(
                "Volume evaluation requires a finite, non-zero facet normal: " + normal);
        double inv = 1.0 / Math.Sqrt(lenSq);
        return new[] { normal.x * inv, normal.y * inv, normal.z * inv, normal.w * inv };
    }

    // Volume estimate, same formula as PaperBenchmark.Accuracy.
    static double Volume(List<FacetData4D> facets)
    {
        double vol = 0;
        foreach (var f in facets)
        {
            var pts = f.FacetVert;
            double[,] e = new double[3, 4];
            for (int j = 0; j < 3; j++)
            {
                e[j, 0] = pts[j + 1].x - pts[0].x;
                e[j, 1] = pts[j + 1].y - pts[0].y;
                e[j, 2] = pts[j + 1].z - pts[0].z;
                e[j, 3] = pts[j + 1].w - pts[0].w;
            }
            double[,] g = new double[3, 3];
            for (int r = 0; r < 3; r++)
                for (int c = 0; c < 3; c++)
                {
                    double s = 0;
                    for (int i = 0; i < 4; i++) s += e[r, i] * e[c, i];
                    g[r, c] = s;
                }
            double det = g[0, 0] * (g[1, 1] * g[2, 2] - g[1, 2] * g[2, 1])
                       - g[0, 1] * (g[1, 0] * g[2, 2] - g[1, 2] * g[2, 0])
                       + g[0, 2] * (g[1, 0] * g[2, 1] - g[1, 1] * g[2, 0]);
            double area = Math.Sqrt(Math.Max(det, 0)) / 6.0;
            // The divergence-theorem volume requires a unit
            // normal; normalise explicitly here instead of
            // relying on the stored normal already being unit.
            double[] n = UnitNormalOrThrow(f.FacetNormal);
            vol += area * (pts[0].x * n[0] + pts[0].y * n[1] +
                           pts[0].z * n[2] + pts[0].w * n[3]) / 4.0;
        }
        return vol;
    }

    static void WriteSummary(Action<string> Line, List<Trial> all)
    {
        Line("# summary: median/iqr/mean/min/max/stddev per stage (ms)");
        Line("# pair,mode,stage,median_ms,iqr_ms,mean_ms,min_ms,max_ms,stddev_ms");
        var stages = new (string Name, Func<Trial, double> Get)[]
        {
            ("broad_grid_build", t => t.BroadBuild),
            ("broad_extract", t => t.BroadExtract),
            ("broad", t => t.Broad),
            ("sort", t => t.Sort),
            ("narrow", t => t.Narrow),
            ("tessellation", t => t.Tess),
            ("inside_grid_build", t => t.InsideBuild),
            ("inside_exec", t => t.InsideExec),
            ("inside_outside", t => t.Inside),
            ("other", t => t.Other),
            ("total", t => t.Total),
        };
        double Median(List<Trial> l, Func<Trial, double> g)
        {
            var v = new double[l.Count];
            for (int i = 0; i < l.Count; i++) v[i] = g(l[i]);
            return Stats(v).Median;
        }
        foreach (var name in PairNames)
        {
            var pair = name + "-" + name;
            var byMode = new Dictionary<string, List<Trial>>();
            foreach (var mode in Modes)
            {
                var list = all.FindAll(t => t.Pair == pair && t.Mode == mode.Name);
                if (list.Count == 0) continue;
                byMode[mode.Name] = list;
                foreach (var (stageName, get) in stages)
                {
                    var values = new double[list.Count];
                    for (int i = 0; i < list.Count; i++) values[i] = get(list[i]);
                    var st = Stats(values);
                    Line("# " + string.Join(",", pair, mode.Name, stageName,
                        F(st.Median), F(st.Iqr), F(st.Mean), F(st.Min),
                        F(st.Max), F(st.StdDev)));
                }
                var t0 = list[0];
                Line("# counts " + pair + " " + mode.Name +
                     " all_pairs=" + t0.AllPairs +
                     " aabb_checks=" + t0.AabbChecks +
                     " candidate_pairs=" + t0.Candidates +
                     " crossed_pairs=" + t0.Crossed +
                     " enumerated_before_dedup=" + t0.Enumerated +
                     " cell_registrations_broad=" + t0.CellRegBroad +
                     " cell_registrations_inside=" + t0.CellRegInside +
                     " inside_outside_targets=" + t0.InsideTargets +
                     " ray_facet_checks=" + t0.RayChecks);
            }
            if (byMode.Count < 4) continue;
            // A vs B and C vs D: broad grid effect.
            // A vs C and B vs D: inside/outside grid effect.
            // A vs D: removing the grid entirely.
            var comparisons = new (string Label, string X, string Y, string What)[]
            {
                ("A_vs_B", "A", "B", "broad grid effect (inside grid)"),
                ("C_vs_D", "C", "D", "broad grid effect (inside all-search)"),
                ("A_vs_C", "A", "C", "inside grid effect (broad grid)"),
                ("B_vs_D", "B", "D", "inside grid effect (broad all-pairs)"),
                ("A_vs_D", "A", "D", "grid removed entirely"),
            };
            foreach (var (label, x, y, what) in comparisons)
            {
                Line("# comparison " + pair + " " + label + " (" + what + ")" +
                     " total_median_" + x + "=" + F(Median(byMode[x], t => t.Total)) +
                     " total_median_" + y + "=" + F(Median(byMode[y], t => t.Total)) +
                     " ratio_" + y + "_over_" + x + "=" +
                     F(Median(byMode[y], t => t.Total) / Median(byMode[x], t => t.Total), "F3") +
                     " broad_median_" + x + "=" + F(Median(byMode[x], t => t.Broad)) +
                     " broad_median_" + y + "=" + F(Median(byMode[y], t => t.Broad)) +
                     " inside_median_" + x + "=" + F(Median(byMode[x], t => t.Inside)) +
                     " inside_median_" + y + "=" + F(Median(byMode[y], t => t.Inside)));
            }
            // Registration cost vs search reduction, per stage.
            Line("# grid_cost " + pair +
                 " broad: build_median_A=" + F(Median(byMode["A"], t => t.BroadBuild)) +
                 " extract_median_A=" + F(Median(byMode["A"], t => t.BroadExtract)) +
                 " extract_median_B=" + F(Median(byMode["B"], t => t.BroadExtract)) +
                 " aabb_checks A=" + byMode["A"][0].AabbChecks +
                 " B=" + byMode["B"][0].AabbChecks +
                 " registrations_A=" + byMode["A"][0].CellRegBroad +
                 " | inside: build_median_A=" + F(Median(byMode["A"], t => t.InsideBuild)) +
                 " exec_median_A=" + F(Median(byMode["A"], t => t.InsideExec)) +
                 " exec_median_C=" + F(Median(byMode["C"], t => t.InsideExec)) +
                 " ray_checks A=" + byMode["A"][0].RayChecks +
                 " C=" + byMode["C"][0].RayChecks +
                 " registrations_A=" + byMode["A"][0].CellRegInside);
        }
    }

    static void WriteIdentity(Action<string> Line, List<Trial> all)
    {
        Line("# identity: every mode/trial vs mode A trial 1 of the same pair");
        foreach (var name in PairNames)
        {
            var pair = name + "-" + name;
            var reference = all.Find(t => t.Pair == pair && t.Mode == "A" && t.Round == 1);
            if (reference == null) continue;
            foreach (var mode in Modes)
            {
                var list = all.FindAll(t => t.Pair == pair && t.Mode == mode.Name);
                string firstDiffStage = "none";
                int diffTrials = 0;
                foreach (var t in list)
                {
                    string stage = FirstDiffStage(reference, t);
                    if (stage != "none")
                    {
                        diffTrials++;
                        if (firstDiffStage == "none")
                            firstDiffStage = stage + " (round " + t.Round + ")";
                    }
                }
                var t0 = list.Count > 0 ? list[0] : null;
                Line("# identity " + pair + " mode " + mode.Name +
                     " trials=" + list.Count +
                     " diff_trials=" + diffTrials +
                     " first_diff_stage=" + firstDiffStage +
                     " candidate_pairs=" + (t0?.Candidates.ToString() ?? "-") +
                     " crossed_pairs=" + (t0?.Crossed.ToString() ?? "-") +
                     " union_facets=" + (t0?.Union.ToString() ?? "-") +
                     " intersection_facets=" + (t0?.Intersection.ToString() ?? "-") +
                     " difference_facets=" + (t0?.Difference.ToString() ?? "-") +
                     " union_volume_diff=" + (t0 == null ? "-" : F(t0.VolUnion - reference.VolUnion, "G6")) +
                     " intersection_volume_diff=" + (t0 == null ? "-" : F(t0.VolIntersection - reference.VolIntersection, "G6")) +
                     " difference_volume_diff=" + (t0 == null ? "-" : F(t0.VolDifference - reference.VolDifference, "G6")) +
                     " points3000_match=" +
                     (t0?.Points3000 == null ? "not_recorded"
                      : (t0.Points3000 == reference.Points3000).ToString()));
            }
        }
    }

    // First stage at which t differs from the reference, in pipeline
    // order. "none" means identical on every checked item.
    static string FirstDiffStage(Trial reference, Trial t)
    {
        if (t.CandidateIndices != reference.CandidateIndices)
            return "candidate_pairs";
        if (t.CrossedIndices != reference.CrossedIndices)
            return "crossed_pairs";
        if (t.RetessA != reference.RetessA || t.RetessB != reference.RetessB)
            return "retessellated_counts";
        if (t.ClassifyHash != reference.ClassifyHash)
            return "inside_outside_classification";
        if (t.Union != reference.Union || t.Intersection != reference.Intersection ||
            t.Difference != reference.Difference)
            return "output_facet_counts";
        if (t.UnionHash != reference.UnionHash ||
            t.IntersectionHash != reference.IntersectionHash ||
            t.DifferenceHash != reference.DifferenceHash)
            return "output_mesh";
        if (t.VolUnion != reference.VolUnion ||
            t.VolIntersection != reference.VolIntersection ||
            t.VolDifference != reference.VolDifference)
            return "volume_estimate";
        if (t.Points3000 != null && reference.Points3000 != null &&
            t.Points3000 != reference.Points3000)
            return "points3000";
        return "none";
    }

    struct Stat { public double Median, Iqr, Mean, Min, Max, StdDev; }

    // IQR uses the inclusive quartile method (same as the paper table).
    static Stat Stats(double[] values)
    {
        var sorted = (double[])values.Clone();
        Array.Sort(sorted);
        double Quantile(double p)
        {
            double pos = p * (sorted.Length - 1);
            int lo = (int)Math.Floor(pos);
            int hi = Math.Min(lo + 1, sorted.Length - 1);
            return sorted[lo] + (sorted[hi] - sorted[lo]) * (pos - lo);
        }
        double sum = 0;
        foreach (var v in values) sum += v;
        double mean = sum / values.Length;
        double varSum = 0;
        foreach (var v in values) varSum += (v - mean) * (v - mean);
        return new Stat
        {
            Median = Quantile(0.5),
            Iqr = Quantile(0.75) - Quantile(0.25),
            Mean = mean,
            Min = sorted[0],
            Max = sorted[sorted.Length - 1],
            StdDev = Math.Sqrt(varSum / values.Length),
        };
    }
}
