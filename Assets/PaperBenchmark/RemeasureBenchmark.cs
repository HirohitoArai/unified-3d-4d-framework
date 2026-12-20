// RemeasureBenchmark.cs
// One-menu re-measurement under mode D (broad all-pairs + AABB,
// inside/outside all-search, candidate order unified), the
// standard 3D/4D implementation.
//
// Run (Play mode, dedicated benchmark scene or SampleScene):
//   Tools > Paper Benchmark > Run D Remeasure (Table5+6, Play mode)
//
// Sequence, all under mode D:
//   1. Table 5: 3D + 4D all 10 pairs each, warmup 3 + 10 timed
//      trials, median / IQR / facet counts / accuracy
//      (PaperBenchmark.Run).
//      -> paper_benchmark_results_<stamp>.csv
//   2. Table 6: all 30 operations re-exported with volume /
//      boundary evaluation and the 3,000-point check
//      (PaperBenchmark.RunExport).
//      -> paper_mesh_export_<stamp>.csv + .bin
//
// Every exit is explicit in the Console: ALL DONE on success,
// ALL DONE (FAILED) with the failing stage on failure.
// Performance measurement is done on the real machine, plugged in.
using System;
using System.Collections;
using UnityEngine;

public class RemeasureBenchmark : MonoBehaviour
{
    void Start() { StartCoroutine(RunAll()); }

    IEnumerator RunAll()
    {
        // Standard implementation D (also the default); set explicitly.
        BooleanManager4D.UseGrid = false;
        BooleanManager4D.UseInsideOutsideGrid = false;
        BooleanManager4D.SortCandidatePairs = true;
        BooleanManager4D.ProfileEnabled = false;
        BooleanManager3D.UseGrid = false;
        BooleanManager3D.UseInsideOutsideGrid = false;
        BooleanManager3D.SortCandidatePairs = true;
        BooleanManager3D.ProfileEnabled = false;

        yield return null; // let the scene settle before blocking work

        string table5 = null, table6 = null;
        try
        {
            Debug.Log("[Remeasure] (1/2) Table 5 (3D+4D 10 pairs each, mode D) ...");
            table5 = PaperBenchmark.Run();
            Debug.Log("[Remeasure] Table 5 done: " + table5);
        }
        catch (Exception e)
        {
            Debug.LogError("[Remeasure] Table 5 FAILED: " + e);
            Debug.LogError("===== [Remeasure] ALL DONE (FAILED at Table 5). " +
                           "Table6 not run. =====");
            Destroy(gameObject);
            yield break;
        }

        yield return null;

        try
        {
            Debug.Log("[Remeasure] (2/2) Table 6 export (30 operations, mode D) ...");
            table6 = PaperBenchmark.RunExport();
            Debug.Log("[Remeasure] Table 6 done: " + table6);
        }
        catch (Exception e)
        {
            Debug.LogError("[Remeasure] Table 6 FAILED: " + e);
            Debug.LogError("===== [Remeasure] ALL DONE (FAILED at Table 6). " +
                           "Table5: " + table5 + " =====");
            Destroy(gameObject);
            yield break;
        }

        Debug.Log("===== [Remeasure] ALL DONE. Table5: " + table5 +
                  " / Table6: " + table6 + " (project folder) =====");
        Destroy(gameObject);
    }
}
