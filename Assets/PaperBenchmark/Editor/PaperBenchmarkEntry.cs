// PaperBenchmarkEntry.cs
// Editor menu entry for PaperBenchmark. One click runs the whole
// measurements and writes timestamped paper_*.csv logs to the project root.
using System;
using System.IO;
using UnityEditor;
using UnityEngine;

public static class PaperBenchmarkEntry
{
        [MenuItem("Tools/Paper Benchmark/Run Grid Ablation Benchmark (Play mode)")]
    public static void RunGridAblationBenchmark()
    {
        if (!EditorApplication.isPlaying)
        {
            EditorUtility.DisplayDialog("Paper Benchmark",
                "Press Play first, then run this menu again.", "OK");
            return;
        }
        if (UnityEngine.Object.FindObjectOfType<GridAblationBenchmark>() != null)
        {
            EditorUtility.DisplayDialog("Paper Benchmark",
                "Grid ablation benchmark is already running.", "OK");
            return;
        }
        Debug.Log("===== [Paper Benchmark] START: Grid Ablation (3 pairs x 4 modes). Wait for DONE. =====");
        var go = new GameObject("GridAblationBenchmark");
        go.AddComponent<GridAblationBenchmark>();
    }

        [MenuItem("Tools/Paper Benchmark/Run D Remeasure (Table5+6, Play mode)")]
    public static void RunDRemeasure()
    {
        if (!EditorApplication.isPlaying)
        {
            EditorUtility.DisplayDialog("Paper Benchmark",
                "Press Play first (dedicated benchmark scene or SampleScene), " +
                "then run this menu again. Plug in power for measurement.", "OK");
            return;
        }
        if (UnityEngine.Object.FindObjectOfType<RemeasureBenchmark>() != null ||
            UnityEngine.Object.FindObjectOfType<RenderBenchmark>() != null)
        {
            EditorUtility.DisplayDialog("Paper Benchmark",
                "A benchmark is already running.", "OK");
            return;
        }
        Debug.Log("===== [Paper Benchmark] START: D Remeasure (Table5 -> Table6 export). Wait for ALL DONE. =====");
        var go = new GameObject("RemeasureBenchmark");
        go.AddComponent<RemeasureBenchmark>();
    }

        [MenuItem("Tools/Paper Benchmark/Open Results Log")]
    public static void OpenLog()
    {
        string path = PaperBenchmark.LogPath;
        if (!File.Exists(path))
        {
            var logs = Directory.GetFiles(Directory.GetCurrentDirectory(),
                "paper_benchmark_results_*.csv");
            if (logs.Length > 0)
            {
                Array.Sort(logs);
                path = logs[logs.Length - 1];
            }
        }
        if (File.Exists(path))
            EditorUtility.OpenWithDefaultApp(path);
        else
            EditorUtility.DisplayDialog("Paper Benchmark",
                "No log file yet:\n" + path, "OK");
    }


    [MenuItem("Tools/Paper Benchmark/Run Unified Render Benchmark (Table 7, Play mode)")]
    public static void RunUnifiedRenderBenchmark()
    {
        if (!EditorApplication.isPlaying)
        {
            EditorUtility.DisplayDialog("Paper Benchmark",
                "Press Play first (dedicated benchmark scene), then run this menu again.", "OK");
            return;
        }
        if (UnityEngine.Object.FindObjectOfType<RenderBenchmark>() != null)
        {
            EditorUtility.DisplayDialog("Paper Benchmark",
                "A benchmark is already running.", "OK");
            return;
        }
        Debug.Log("===== [Paper Benchmark] START: Unified Render (8 conditions). Wait for DONE. =====");
        var go = new GameObject("RenderBenchmarkUnified");
        go.AddComponent<RenderBenchmark>();
    }

    [MenuItem("Tools/Paper Benchmark/Capture Figure 9 (dedicated scene, Play mode)")]
    public static void CaptureFigures()
    {
        if (!EditorApplication.isPlaying)
        {
            EditorUtility.DisplayDialog("Paper Benchmark",
                "Press Play first (dedicated benchmark scene), then run this menu again.", "OK");
            return;
        }
        if (UnityEngine.Object.FindObjectOfType<RenderBenchmark>() != null)
        {
            EditorUtility.DisplayDialog("Paper Benchmark",
                "A benchmark is already running.", "OK");
            return;
        }
        Debug.Log("===== [Paper Benchmark] START: Capture Figure 9. Wait for DONE. =====");
        var go = new GameObject("RenderBenchmarkFigures");
        var rb = go.AddComponent<RenderBenchmark>();
        rb.FigureCapture = true;
    }
}
