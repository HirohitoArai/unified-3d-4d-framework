// RenderBenchmark.cs
// Integrated rendering performance for meshes produced by Boolean
// operations, under the same conditions as the paper's Table 7:
// 30 s of continuous movement and xz/xw view rotation, average FPS,
// lowest FPS (0.2 s windows, same definition as FpsCounter), and
// 99th percentile frame time; each value averaged over 3 runs.
// Camera movement/rotation is automated.
//
// Run: open the dedicated benchmark scene (Tools > Paper Benchmark
// > Create/Open Dedicated Render Benchmark Scene), press Play, then
// Tools > Paper Benchmark > Run Unified Render Benchmark (Table 7,
// Play mode). It measures 8 conditions in one run under identical
// automated conditions: Cube x1/5/10/15/20 plus three Boolean
// outputs. Its full specification (placement, camera trajectory,
// FPS definitions) is in the comment above RunUnified and in the
// CSV header it writes. The CSV is written to the project root.
//
// The same component also captures the six Figure 9 panels
// (Tools > Paper Benchmark > Capture Figure 9 (dedicated scene,
// Play mode)); see the comment above CaptureFigures.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using Core;
using GeometricAlgebra4D;
using UnityEngine;

public class RenderBenchmark : MonoBehaviour
{
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    struct Target { public string A, B, Op; }
    static readonly Target[] Targets =
    {
        new Target { A = "Cube", B = "Cube", Op = "Intersection" },
        new Target { A = "Cube", B = "Hollow Cube", Op = "Union" },
        new Target { A = "Random", B = "Hollow Cube", Op = "Difference" },
    };

    // Material for measurement targets: the project's existing
    // orange material (Assets/Materials/Object1.mat), fixed.
    // No plain substitute material is created. Resolution order:
    // this field (assigned by the dedicated-scene menu), the
    // BenchmarkMaterial holder in the dedicated scene, then the
    // _material of an existing scene RenderMesh4D.
    public Material TargetMaterial;

    Material ResolveTargetMaterial(RenderMesh4D[] existing)
    {
        if (TargetMaterial != null) return TargetMaterial;
        var holder = GameObject.Find("BenchmarkMaterial");
        var holderRenderer = holder != null
            ? holder.GetComponent<MeshRenderer>() : null;
        if (holderRenderer != null && holderRenderer.sharedMaterial != null)
            return holderRenderer.sharedMaterial;
        if (existing != null && existing.Length > 0)
            return (Material)GetPrivate(existing[0], "_material");
        return null;
    }

    StreamWriter _log;
    string _stamp;
    Transform4D _character;
    Vector4 _charPos0;
    Bivector4D _charRot0;
    readonly List<MeshRenderer> _hidden = new List<MeshRenderer>();

    void Start()
    {
        TmpUiFix.Activate();
        StartCoroutine(FigureCapture ? CaptureFigures() : RunUnified());
    }

    static object GetPrivate(object o, string name) =>
        PaperBenchmarkCommon.GetPrivate(o, name);
    static void SetPrivate(object o, string name, object v) =>
        PaperBenchmarkCommon.SetPrivate(o, name, v);

    void Line(string s)
    {
        _log.WriteLine(s); _log.Flush();
        UnityEngine.Debug.Log("[RenderBenchmark] " + s);
    }

    PaperObjects4D.ObjectData Obj(string name) => PaperBenchmarkCommon.Obj4D(name);

    // Build the Boolean output facets the same way as the export run.
    List<Geometry4D.FacetData4D> BuildOutput(Target t, out double opMs)
    {
        var created = new List<GameObject>();
        var sw = Stopwatch.StartNew();
        try
        {
            var mgrGo = new GameObject("RenderBenchmarkBoolean");
            created.Add(mgrGo);
            var mgr = mgrGo.AddComponent<BooleanManager4D>();
            mgr.CELLSIZE = 0.1f;
            // Standard implementation D (also the default).
            BooleanManager4D.UseGrid = false;
            BooleanManager4D.UseInsideOutsideGrid = false;
            BooleanManager4D.SortCandidatePairs = true;
            BooleanManager4D.ProfileEnabled = false;
            mgr.MesheA = MakeRender(Obj(t.A), Vector4.zero, created);
            mgr.MesheB = MakeRender(Obj(t.B), new Vector4(0.5f, 0.5f, 0.5f, 0.5f), created);
            foreach (var go in created) go.SetActive(false);
            PaperBenchmarkCommon.CutAction(mgr)();
            var list = PaperBenchmarkCommon.SelectOutput(mgr, t.Op);
            opMs = sw.Elapsed.TotalMilliseconds;
            return list;
        }
        finally
        {
            foreach (var go in created) Destroy(go);
        }
    }

    RenderMesh4D MakeRender(PaperObjects4D.ObjectData data, Vector4 shift, List<GameObject> created) =>
        PaperBenchmarkCommon.MakeRender4D(data, shift, created, "RenderBenchmarkInput",
            character: _character, startInactive: true);

    // ============================================================
    // Unified Table 7 measurement (one Play-mode menu run,
    // 8 conditions under identical automated conditions):
    //   Cube x1 / x5 / x10 / x15 / x20 (47 facets each),
    //   Cube-Cube Intersection, Cube-Hollow Cube Union,
    //   Random-Hollow Cube Difference (B-A, as in the paper).
    //
    // Specification (also written into the CSV header):
    // - Placement: every object sits near the origin with no object
    //   rotation; the cross-section hyperplane is w = 0 in character
    //   coordinates (_sliceW = 0). Cube i (0-based) is the
    //   PaperObjects4D.Cube() hypercube [-1,1]^4 shifted by
    //   x = ((i % 5) - 2) * 0.22, y = ((i / 5) - 1.5) * 0.22,
    //   z = ((i % 3) - 1) * 0.20, w = 0, so the cubes are spread
    //   around the origin (total extent x [-1.44,1.44],
    //   y [-1.33,1.33], z [-1.20,1.20]) instead of overlapping
    //   exactly. Boolean inputs use the paper placement (ObjA at
    //   origin, ObjB shifted +0.5 on every axis, CELLSIZE 0.1) and
    //   the output facets are displayed as one object.
    // - Camera (character) motion, identical for all 8 conditions,
    //   driven by elapsed time s in seconds from the start of the
    //   warmup / each rep: position = UnifiedBasePosition
    //   (0, 2, -5, 0) -- the SampleScene Character4D position --
    //   plus (0.25 sin(0.5 s), 0, 0.25 cos(0.4 s), 0.25 sin(0.3 s)).
    //   The base offset is required: RenderMesh4D.WorldtoLocal
    //   puts the cross-section at local z = dot(Forward,
    //   object - character), so a character at the origin puts
    //   the section on the camera plane (z ~ 0, inside the near
    //   clip plane) and nothing is visible. With z = -5 the
    //   section sits ~5 units in front of the camera, as in
    //   SampleScene. Rotation = xz plane 12 deg/s and xw
    //   plane 9 deg/s, composed as R = R_xw(9 s) * R_xz(12 s)
    //   (the UpdateRotationFromEuler order). The amplitude 0.25
    //   (the older RenderBenchmark used 0.5) keeps the w = 0 slice
    //   strictly inside every target for the whole trajectory, so
    //   the cross-section never disappears: the slice offset from
    //   each target centre stays below the target half-extent along
    //   the slice normal (worst case Cube-Cube Intersection,
    //   centre 0.25 / half-extent 0.75 per axis, offset at most
    //   0.5 * (|ana_x| + |ana_w|) against extent
    //   0.75 * (|ana_x| + |ana_w|)).
    // - Rotation is applied to Transform4D.GeometricRotation via
    //   RotateByGA4D. Setting Transform4D.Rotation alone does not
    //   update GeometricRotation in Play mode (only OnValidate
    //   recomputes it), so the older path's rotation assignment
    //   does not rotate the view; this path sets the rotor
    //   directly and also mirrors the Euler field for consistency.
    // - Per condition: 1 s wait, 3 s warmup with the same motion
    //   (not measured), then
    //   3 reps of 30 s. Each rep restarts the motion at s = 0.
    // - FPS definitions, identical for all conditions: frame times
    //   are Time.unscaledDeltaTime recorded once per frame after
    //   the first (baseline) frame of the rep; average FPS =
    //   recorded frames / sum of recorded frame times; lowest FPS
    //   = minimum over 0.2 s windows (a window closes when its
    //   accumulated time reaches 0.2 s, FPS = frames / window time;
    //   the trailing partial window is discarded); p99 frame time
    //   = element ceil(0.99 * N) - 1 of the sorted frame times.
    //   Reported values are the mean over the 3 reps; per-rep
    //   values are logged as comment lines.
    // - Cross-section triangle count: sum over the condition's
    //   objects of Mesh.GetIndexCount(0) / 3, sampled once per
    //   recorded frame (the mesh built by the previous frame's
    //   LateUpdate); reported as the mean over the measurement
    //   period (mean of the per-rep means) plus min/max over all
    //   sampled frames.
    // - Existing scene RenderMesh4D components are disabled (not
    //   just their renderers) during the run so their per-frame
    //   cross-section computation is not part of the load, and are
    //   re-enabled afterwards.
    // - Pre-measurement gates (checked, never set by this code;
    //   results recorded in the CSV header): the run does not
    //   start unless the resolution is 1920x1080, the quality
    //   level name is "PC", QualitySettings.vSyncCount is 0 and
    //   Application.targetFrameRate is -1, and unless applying
    //   the xz (12 deg) and xw (9 deg) rotations actually changes
    //   the character basis (Right/Up/Forward/Ana from
    //   GeometricRotation) that RenderMesh4D.WorldtoLocal uses
    //   for cross-section generation, and restoring s = 0 returns
    //   it to the baseline. On failure the settings that must be
    //   changed are shown in the log and in a dialog, and no
    //   condition is measured.
    // ============================================================
    // Called once when the unified run ends, on success and on
    // gate/abort failure alike, so a caller never waits forever
    // for a completion signal that a failed gate swallowed.
    public System.Action OnFinished;

    const float UnifiedWarmupSeconds = 3f;
    const float UnifiedMeasureSeconds = 30f;
    const int UnifiedReps = 3;
    static readonly int[] UnifiedCubeCounts = { 1, 5, 10, 15, 20 };

    bool _abortUnified;
    readonly List<RenderMesh4D> _disabledExisting = new List<RenderMesh4D>();
    readonly List<MonoBehaviour> _disabledInput = new List<MonoBehaviour>();
    GA4D _charGeom0;
    GA4D _appliedRotor;

    // User input must not move the camera or the slice during
    // measurement: disable every component that reads input and
    // drives the character/camera (Move4D/Move3D) or reacts to
    // keys (KeyOverlayCanvas) for the whole run, restore after.
    // In the dedicated benchmark scene none of these exist; this
    // also protects the SampleScene path. Returns a log line.
    string DisableInputComponents()
    {
        _disabledInput.Clear();
        foreach (var c in FindObjectsOfType<Move4D>())
            if (c.enabled) { c.enabled = false; _disabledInput.Add(c); }
        foreach (var c in FindObjectsOfType<Move3D>())
            if (c.enabled) { c.enabled = false; _disabledInput.Add(c); }
        foreach (var c in FindObjectsOfType<KeyOverlayCanvas>())
            if (c.enabled) { c.enabled = false; _disabledInput.Add(c); }
        Cursor.lockState = CursorLockMode.None;
        Cursor.visible = true;
        var names = new List<string>();
        foreach (var c in _disabledInput) names.Add(c.GetType().Name);
        return "# input_lock=disabled " + _disabledInput.Count +
               " input component(s) during measurement" +
               (names.Count > 0 ? " (" + string.Join(", ", names) + ")" : "") +
               "; camera/slice driven only by the fixed automated trajectory," +
               " identical for all 8 conditions";
    }

    void RestoreInputComponents()
    {
        foreach (var c in _disabledInput) if (c != null) c.enabled = true;
        _disabledInput.Clear();
    }

    static Vector4 CubeOffset(int i) => new Vector4(
        ((i % 5) - 2) * 0.22f,
        ((i / 5) - 1.5f) * 0.22f,
        ((i % 3) - 1) * 0.20f,
        0f);

    // Set the character geometric rotor to `desired` (absolute).
    void SetCharacterRotor(GA4D desired)
    {
        var invApplied = new GA4D().Set(_appliedRotor).Reverse();
        var delta = new GA4D().Set(desired).Multiply(invApplied);
        _character.RotateByGA4D(delta);
        _appliedRotor = new GA4D().Set(desired);
    }

    // Character base position for the unified motion: the
    // SampleScene Character4D position. See the specification
    // comment above RunUnified for why the origin does not work.
    static readonly Vector4 UnifiedBasePosition = new Vector4(0f, 2f, -5f, 0f);

    // Drive the character the same way Move4D does in
    // SampleScene: Move4D sits on the same GameObject as the
    // Transform4D it drives, moves it via Position, and rotates
    // it via Transform4D.Rotate(plane, angle), which composes a
    // rotor into GeometricRotation. It never assigns the
    // Bivector4D Rotation euler: that setter does not recompute
    // GeometricRotation (only OnValidate does), so euler
    // assignment alone cannot move the slice. Here the absolute
    // rotor for time s is composed into GeometricRotation via
    // RotateByGA4D (SetCharacterRotor), reaching the same
    // GeometricRotation Move4D's incremental Rotate calls would,
    // but exactly reproducible at every s for all 8 conditions.
    void UnifiedMotionAt(float s)
    {
        var rotXz = new GA4D().CreateRotor(Bivector4D.Rotxz, s * 12f);
        var rotXw = new GA4D().CreateRotor(Bivector4D.Rotxw, s * 9f);
        SetCharacterRotor(rotXw.Multiply(rotXz));
        _character.Position = UnifiedBasePosition + new Vector4(
            Mathf.Sin(s * 0.5f) * 0.25f, 0f,
            Mathf.Cos(s * 0.4f) * 0.25f,
            Mathf.Sin(s * 0.3f) * 0.25f);
    }

    // ---- Pre-measurement gates (unified run) ----
    // Display settings are checked against the required values
    // and never set by this code. On failure, `fixes` names each
    // setting that must be changed, with its current value.
    bool CheckUnifiedSettings(out string report, out List<string> fixes)
    {
        fixes = new List<string>();
        int level = QualitySettings.GetQualityLevel();
        string quality = level >= 0 && level < QualitySettings.names.Length
            ? QualitySettings.names[level]
            : "<invalid level " + level + ">";
        if (Screen.width != 1920 || Screen.height != 1080)
            fixes.Add("Resolution: set the Game view / player resolution to 1920x1080" +
                      " (current " + Screen.width + "x" + Screen.height + ")");
        if (quality != "PC")
            fixes.Add("Quality: set the quality level to 'PC'" +
                      " (current '" + quality + "')");
        if (QualitySettings.vSyncCount != 0)
            fixes.Add("VSync: set VSync Count to Don't Sync (vSyncCount = 0)" +
                      " (current " + QualitySettings.vSyncCount + ")");
        if (Application.targetFrameRate != -1)
            fixes.Add("Frame rate limit: set Application.targetFrameRate to -1 (no limit)" +
                      " (current " + Application.targetFrameRate + ")");
        report = "# settings_check=" + (fixes.Count == 0 ? "PASS" : "FAIL") +
            " screen=" + Screen.width + "x" + Screen.height + " (required 1920x1080)" +
            " quality=" + quality + " (required PC)" +
            " vsync=" + QualitySettings.vSyncCount + " (required 0)" +
            " targetFrameRate=" + Application.targetFrameRate + " (required -1)";
        return fixes.Count == 0;
    }

    static void ShowGateDialog(string title, string message)
    {
#if UNITY_EDITOR
        UnityEditor.EditorUtility.DisplayDialog(title, message, "OK");
#endif
    }

    // The transform cross-section generation uses:
    // RenderMesh4D.WorldtoLocal projects world vertices onto the
    // character Right/Up/Forward/Ana basis, which Transform4D
    // derives from GeometricRotation.
    Vector4[] CharacterBasis() => new[]
        { _character.Right, _character.Up, _character.Forward, _character.Ana };

    static float BasisDelta(Vector4[] a, Vector4[] b)
    {
        float max = 0f;
        for (int i = 0; i < a.Length; i++)
        {
            float dx = a[i].x - b[i].x, dy = a[i].y - b[i].y;
            float dz = a[i].z - b[i].z, dw = a[i].w - b[i].w;
            float d = Mathf.Sqrt(dx * dx + dy * dy + dz * dz + dw * dw);
            if (d > max) max = d;
        }
        return max;
    }

    // Verify before measuring that the xz/xw rotation is actually
    // reflected in the character basis: apply xz 12 deg alone,
    // xw 9 deg alone, then the combined measurement motion at
    // s = 1 (xz 12 deg + xw 9 deg), and check the basis moved
    // each time and returns to the s = 0 baseline afterwards.
    // Leaves the character at UnifiedMotionAt(0).
    bool VerifyRotationReflected(out string report)
    {
        const float Threshold = 0.001f;
        UnifiedMotionAt(0f);
        var basis0 = CharacterBasis();
        SetCharacterRotor(new GA4D().CreateRotor(Bivector4D.Rotxz, 12f));
        float xzDelta = BasisDelta(basis0, CharacterBasis());
        SetCharacterRotor(new GA4D().CreateRotor(Bivector4D.Rotxw, 9f));
        float xwDelta = BasisDelta(basis0, CharacterBasis());
        UnifiedMotionAt(1f);
        float combinedDelta = BasisDelta(basis0, CharacterBasis());
        UnifiedMotionAt(0f);
        float restoreDelta = BasisDelta(basis0, CharacterBasis());
        bool ok = xzDelta > Threshold && xwDelta > Threshold &&
                  combinedDelta > Threshold && restoreDelta <= Threshold;
        report = "# rotation_check=" + (ok ? "PASS" : "FAIL") +
            " xz_basis_delta=" + xzDelta.ToString("F4", Inv) +
            " xw_basis_delta=" + xwDelta.ToString("F4", Inv) +
            " combined_basis_delta=" + combinedDelta.ToString("F4", Inv) +
            " restore_delta=" + restoreDelta.ToString("F4", Inv) +
            " threshold=" + Threshold.ToString("F4", Inv) +
            " (basis Right/Up/Forward/Ana from GeometricRotation, the transform" +
            " RenderMesh4D.WorldtoLocal uses for cross-section generation;" +
            " xz 12 deg and xw 9 deg applied separately and combined via" +
            " UnifiedMotionAt(1), then restored to UnifiedMotionAt(0))";
        return ok;
    }

    IEnumerator RunUnified()
    {
        _stamp = DateTime.Now.ToString("yyyyMMdd_HHmmss", Inv);
        string logPath = Path.Combine(Directory.GetCurrentDirectory(),
            "paper_render_unified_" + _stamp + ".csv");
        _log = new StreamWriter(logPath, false);
        UnityEngine.Debug.Log("===== [Render Benchmark] START: Unified Render (8 conditions). Output: " + logPath + " =====");
        Line("# RenderBenchmark unified (Table 7, 8 conditions) " +
             DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", Inv));
        Line("# unity=" + Application.unityVersion + " platform=" + Application.platform);
        Line("# os=" + SystemInfo.operatingSystem + " cpu=" + SystemInfo.processorType);
        Line("# gpu=" + SystemInfo.graphicsDeviceName);
        Line("# screen=" + Screen.width + "x" + Screen.height +
             " quality=" + QualitySettings.names[QualitySettings.GetQualityLevel()] +
             " vsync=" + QualitySettings.vSyncCount +
             " targetFrameRate=" + Application.targetFrameRate +
             " (required values checked below; recorded, not set by this code)");
        Line("# placement,cubes: PaperObjects4D.Cube() [-1,1]^4 (47 facets), cube i offset" +
             " x=((i%5)-2)*0.22 y=((i/5)-1.5)*0.22 z=((i%3)-1)*0.20 w=0, no object rotation;" +
             " boolean: ObjA at origin, ObjB +0.5 on every axis, difference B-A (standard D; CELLSIZE unused)," +
             " output as one object; slice w=0 in character coordinates");
        Line("# motion,identical for all conditions; s=seconds from warmup/rep start;" +
             " character position=(0,2,-5,0)+(0.25 sin(0.5 s),0,0.25 cos(0.4 s),0.25 sin(0.3 s))" +
             " (base = SampleScene Character4D position; section ~5 units in front of camera);" +
             " rotation xz 12 deg/s and xw 9 deg/s as R=R_xw(9 s)*R_xz(12 s) applied to" +
             " GeometricRotation via RotateByGA4D");
        Line("# timing,per condition: 1 s wait, 3 s warmup (same motion, not measured)," +
             " then 3 reps x 30 s; motion restarts at s=0 each rep");
        Line("# fps,frame time=Time.unscaledDeltaTime once per frame after the rep baseline frame;" +
             " avg_fps=frames/sum(frame times); lowest_fps=min over 0.2 s windows" +
             " (window closes at >=0.2 s, trailing partial window discarded);" +
             " p99_frametime_ms=sorted frame times index ceil(0.99 N)-1; reported=mean over 3 reps");
        Line("# triangles,sum over objects of Mesh.GetIndexCount(0)/3 sampled once per recorded frame;" +
             " triangles_avg=mean over measurement period (mean of per-rep means)," +
             " triangles_min/max over all sampled frames");
        Line("# scene,name=" + UnityEngine.SceneManagement.SceneManager.GetActiveScene().name +
             " path=" + UnityEngine.SceneManagement.SceneManager.GetActiveScene().path +
             "; existing RenderMesh4D components disabled during the run and restored after;" +
             " character position/rotation restored after;" +
             " input components disabled during the run (see input_lock line)");

        // Gate 1: display settings. Do not start measuring unless
        // they match the required values exactly.
        if (!CheckUnifiedSettings(out string settingsReport, out var settingsFixes))
        {
            Line(settingsReport);
            foreach (var fix in settingsFixes)
                Line("# settings_fix_needed: " + fix);
            Line("# FAILED: settings check failed; measurement not started");
            string message = "Render benchmark not started. Change these settings first:\n\n- " +
                             string.Join("\n- ", settingsFixes) +
                             "\n\nCheck result written to:\n" + logPath;
            UnityEngine.Debug.LogError("[RenderBenchmark] " + message);
            ShowGateDialog("Render Benchmark: settings check failed", message);
            _log.Close();
            UnityEngine.Debug.LogError("===== [Render Benchmark] DONE (FAILED: settings gate). Output: " + logPath + " =====");
            if (OnFinished != null) OnFinished();
            yield break;
        }
        Line(settingsReport);

        GameObject world4 = null, world3 = null;
        foreach (var go in Resources.FindObjectsOfTypeAll<GameObject>())
        {
            if (!go.scene.IsValid()) continue;
            if (go.name == "4DWorld") world4 = go;
            if (go.name == "3DWorld") world3 = go;
        }
        bool world4Was = world4 != null && world4.activeSelf;
        bool world3Was = world3 != null && world3.activeSelf;
        if (world3 != null) world3.SetActive(false);
        if (world4 != null) world4.SetActive(true);
        yield return null;
        yield return null;

        var existing = FindObjectsOfType<RenderMesh4D>();
        var material = ResolveTargetMaterial(existing);
        if (material == null)
        {
            Line("# FAILED: target material (Assets/Materials/Object1.mat) not found;" +
                 " use the dedicated scene menu or open SampleScene");
            _log.Close();
            UnityEngine.Debug.LogError("===== [Render Benchmark] DONE (FAILED: material not found). Output: " + logPath + " =====");
            if (OnFinished != null) OnFinished();
            yield break;
        }
        Line("# material=" + material.name +
             " shader=" + (material.shader != null ? material.shader.name : "null") +
             " (project orange material Assets/Materials/Object1.mat, fixed)");
        // Character: dedicated scene has BenchmarkCharacter
        // (Transform4D only, no input); SampleScene path takes it
        // from an existing RenderMesh4D as before.
        var characterGo = GameObject.Find("BenchmarkCharacter");
        _character = characterGo != null
            ? characterGo.GetComponent<Transform4D>() : null;
        if (_character == null && existing.Length > 0)
            _character = (Transform4D)GetPrivate(existing[0], "_characterTransform");
        if (_character == null)
        {
            Line("# FAILED: no BenchmarkCharacter / RenderMesh4D in scene" +
                 " (use the dedicated scene menu or open SampleScene)");
            _log.Close();
            UnityEngine.Debug.LogError("===== [Render Benchmark] DONE (FAILED: no character). Output: " + logPath + " =====");
            if (OnFinished != null) OnFinished();
            yield break;
        }
        Line(DisableInputComponents());
        _charPos0 = _character.Position;
        _charRot0 = _character.Rotation;
        _charGeom0 = new GA4D().Set(_character.GeometricRotation);
        _appliedRotor = new GA4D().Set(_character.GeometricRotation);
        Line("# character_initial_position=" + _charPos0 +
             " (motion base is fixed at " + UnifiedBasePosition + " regardless)");

        // Gate 2: the xz/xw rotation must actually reach the
        // transform cross-section generation uses. Do not start
        // measuring if it does not.
        if (!VerifyRotationReflected(out string rotationReport))
        {
            Line(rotationReport);
            Line("# FAILED: rotation check failed; measurement not started");
            RestoreInputComponents();
            SetCharacterRotor(_charGeom0);
            _character.Position = _charPos0;
            _character.Rotation = _charRot0;
            if (world4 != null) world4.SetActive(world4Was);
            if (world3 != null) world3.SetActive(world3Was);
            string message = "Render benchmark not started: applying the xz/xw rotation" +
                             " did not change the character basis used for cross-section" +
                             " generation (or restoring s = 0 did not return it).\n\n" +
                             rotationReport + "\n\nCheck result written to:\n" + logPath;
            UnityEngine.Debug.LogError("[RenderBenchmark] " + message);
            ShowGateDialog("Render Benchmark: rotation check failed", message);
            _log.Close();
            UnityEngine.Debug.LogError("===== [Render Benchmark] DONE (FAILED: rotation gate). Output: " + logPath + " =====");
            if (OnFinished != null) OnFinished();
            yield break;
        }
        Line(rotationReport);

        foreach (var r in existing)
        {
            if (r.enabled) { r.enabled = false; _disabledExisting.Add(r); }
            var mr = r.GetComponent<MeshRenderer>();
            if (mr != null && mr.enabled) { mr.enabled = false; _hidden.Add(mr); }
        }

        Line("condition,objects,facets,triangles_avg,triangles_min,triangles_max," +
             "avg_fps,lowest_fps,p99_frametime_ms");
        foreach (var count in UnifiedCubeCounts)
        {
            yield return MeasureUnifiedCubes(count, material);
            if (_abortUnified) break;
        }
        if (!_abortUnified)
            foreach (var t in Targets)
            {
                yield return MeasureUnifiedBoolean(t, material);
                if (_abortUnified) break;
            }

        RestoreInputComponents();
        foreach (var r in _disabledExisting) if (r != null) r.enabled = true;
        foreach (var mr in _hidden) if (mr != null) mr.enabled = true;
        if (world4 != null) world4.SetActive(world4Was);
        if (world3 != null) world3.SetActive(world3Was);
        SetCharacterRotor(_charGeom0);
        _character.Position = _charPos0;
        _character.Rotation = _charRot0;
        if (_abortUnified)
        {
            Line("# FAILED: measurement aborted (see FAILED line above);" +
                 " rows above are partial");
            _log.Close();
            UnityEngine.Debug.LogError("===== [Render Benchmark] DONE (FAILED: aborted). Output: " + logPath + " =====");
        }
        else
        {
            Line("# done");
            _log.Close();
            UnityEngine.Debug.Log("===== [Render Benchmark] DONE. Output: " + logPath + " =====");
        }
        if (OnFinished != null) OnFinished();
    }

    GameObject MakeUnifiedTarget(MeshData4D md, Material material)
    {
        var go = new GameObject("RenderBenchmarkUnifiedTarget");
        go.SetActive(false);
        go.AddComponent<MeshFilter>();
        go.AddComponent<MeshRenderer>();
        go.AddComponent<Transform4D>();
        var rm = go.AddComponent<RenderMesh4D>();
        SetPrivate(rm, "_material", material);
        SetPrivate(rm, "_meshData", md);
        SetPrivate(rm, "_characterTransform", _character);
        return go;
    }

    IEnumerator MeasureUnifiedCubes(int count, Material material)
    {
        var data = Obj("Cube");
        var gos = new List<GameObject>();
        for (int i = 0; i < count; i++)
            gos.Add(MakeUnifiedTarget(
                PaperBenchmarkCommon.MakeMeshData4D(data, CubeOffset(i)), material));
        yield return MeasureUnified("Cube x" + count, gos,
            count * data.FacetCount);
    }

    IEnumerator MeasureUnifiedBoolean(Target t, Material material)
    {
        string name = t.A + "-" + t.B + " " + t.Op;
        var facets = BuildOutput(t, out double opMs);
        var md = PaperBenchmarkCommon.MakeMeshDataFromFacets(facets);
        var gos = new List<GameObject> { MakeUnifiedTarget(md, material) };
        Line("# " + name + " facets=" + facets.Count +
             " op_ms=" + opMs.ToString("F1", Inv));
        yield return MeasureUnified(name, gos, facets.Count);
    }

    IEnumerator MeasureUnified(string name, List<GameObject> gos,
                               int facets)
    {
        UnifiedMotionAt(0f);
        foreach (var go in gos) go.SetActive(true);
        yield return new WaitForEndOfFrame();
        yield return new WaitForEndOfFrame();
        var meshes = new List<Mesh>();
        // sharedMesh, NOT .mesh: the MeshFilter.mesh getter clones
        // the mesh and assigns the clone to the filter, so the
        // renderer (and this list) would keep showing the clone
        // while RenderMesh4D.LateUpdate keeps rewriting its own
        // _mesh -- the cross-section then looks static even though
        // the character moves. sharedMesh is the actual _mesh.
        foreach (var go in gos) meshes.Add(go.GetComponent<MeshFilter>().sharedMesh);
        // Identity gate: every target must be active, its
        // RenderMesh4D enabled, and its _characterTransform the
        // very Transform4D this benchmark drives. Record the
        // state and abort on any mismatch instead of measuring
        // a static or wrong-character scene.
        for (int i = 0; i < gos.Count; i++)
        {
            var rm = gos[i].GetComponent<RenderMesh4D>();
            var rmCharacter = rm != null
                ? GetPrivate(rm, "_characterTransform") as Transform4D : null;
            bool identityOk = rm != null && rm.enabled &&
                gos[i].activeInHierarchy && rmCharacter == _character &&
                meshes[i] != null;
            Line("# " + name + " target" + i +
                 " active=" + gos[i].activeInHierarchy +
                 " render_mesh_enabled=" + (rm != null && rm.enabled) +
                 " character_is_driven_character=" + (rmCharacter == _character) +
                 " shared_mesh=" + (meshes[i] != null));
            if (!identityOk)
            {
                Line("# FAILED: " + name + " target" + i +
                     " is inactive/disabled or its _characterTransform" +
                     " is not the driven character; measurement aborted");
                UnityEngine.Debug.LogError("[RenderBenchmark] " + name +
                    ": target identity check failed; aborting unified benchmark");
                _abortUnified = true;
                foreach (var go in gos) Destroy(go);
                yield break;
            }
        }
        // Visibility gate: the cross-section must actually be
        // generated (and in front of the camera) before any
        // timing. A blank screen must fail loudly here instead
        // of producing FPS numbers for an empty scene.
        long triFirst = 0;
        foreach (var mesh in meshes) triFirst += (long)mesh.GetIndexCount(0) / 3;
        Line("# " + name + " triangles_first=" + triFirst +
             " character_position=" + _character.Position);
        if (triFirst == 0)
        {
            Line("# FAILED: " + name + " produced no cross-section triangles;" +
                 " measurement aborted (check character position / slice)");
            UnityEngine.Debug.LogError("[RenderBenchmark] " + name +
                ": no cross-section triangles; aborting unified benchmark");
            _abortUnified = true;
            foreach (var go in gos) Destroy(go);
            yield break;
        }

        // Motion gate: changing the trajectory must actually
        // change the generated cross-section mesh. Sample the
        // mesh vertices at s = 0 and s = 2 (xz 24 deg, xw 18 deg
        // plus position offset); if neither the triangle count
        // nor any vertex moves, the character motion is not
        // reaching RenderMesh4D and measuring would be a static
        // scene, so abort instead of recording FPS for it.
        var verts0 = new List<Vector3[]>();
        foreach (var mesh in meshes) verts0.Add(mesh.vertices);
        UnifiedMotionAt(2f);
        yield return new WaitForEndOfFrame();
        yield return new WaitForEndOfFrame();
        long triMoved = 0;
        float maxDelta = 0f;
        for (int m = 0; m < meshes.Count; m++)
        {
            var v1 = meshes[m].vertices;
            triMoved += (long)meshes[m].GetIndexCount(0) / 3;
            int n = Mathf.Min(verts0[m].Length, v1.Length);
            for (int i = 0; i < n; i++)
            {
                float d = (v1[i] - verts0[m][i]).magnitude;
                if (d > maxDelta) maxDelta = d;
            }
        }
        Line("# " + name + " motion_check triangles_s0=" + triFirst +
             " triangles_s2=" + triMoved +
             " max_vertex_delta=" + maxDelta.ToString("F4", Inv) +
             " character_position_s2=" + _character.Position);
        UnifiedMotionAt(0f);
        yield return new WaitForEndOfFrame();
        if (triMoved == triFirst && maxDelta < 0.001f)
        {
            Line("# FAILED: " + name + " cross-section did not change" +
                 " when the trajectory moved (s=0 -> s=2);" +
                 " measurement aborted (character motion is not" +
                 " reaching RenderMesh4D)");
            UnityEngine.Debug.LogError("[RenderBenchmark] " + name +
                ": cross-section static under trajectory motion;" +
                " aborting unified benchmark");
            _abortUnified = true;
            foreach (var go in gos) Destroy(go);
            yield break;
        }

        // 1 s settle before warmup (kept from the original
        // sequence so the timing conditions do not change).
        yield return new WaitForSeconds(1f);

        float warm = 0f;
        UnifiedMotionAt(0f);
        while (warm < UnifiedWarmupSeconds)
        {
            yield return null;
            warm += Time.unscaledDeltaTime;
            UnifiedMotionAt(warm);
        }

        double avgSum = 0, lowSum = 0, p99Sum = 0, triAvgSum = 0;
        long triMin = long.MaxValue, triMax = 0;
        for (int rep = 0; rep < UnifiedReps; rep++)
        {
            UnifiedMotionAt(0f);
            yield return null; // baseline frame, not recorded
            var frameTimes = new List<float>();
            float elapsed = 0f;
            float winTime = 0f; int winFrames = 0; float lowest = float.MaxValue;
            long triSum = 0; int triSamples = 0;
            long repTriMin = long.MaxValue, repTriMax = 0;
            while (elapsed < UnifiedMeasureSeconds)
            {
                yield return null;
                float dt = Time.unscaledDeltaTime;
                frameTimes.Add(dt * 1000f);
                elapsed += dt;
                winTime += dt; winFrames++;
                if (winTime >= 0.2f)
                {
                    float fps = winFrames / winTime;
                    if (fps < lowest) lowest = fps;
                    winTime = 0f; winFrames = 0;
                }
                UnifiedMotionAt(elapsed);
                long tri = 0;
                foreach (var mesh in meshes)
                    tri += (long)mesh.GetIndexCount(0) / 3;
                triSum += tri; triSamples++;
                if (tri < repTriMin) repTriMin = tri;
                if (tri > repTriMax) repTriMax = tri;
            }
            frameTimes.Sort();
            float p99 = frameTimes[Mathf.Min(frameTimes.Count - 1,
                (int)Math.Ceiling(0.99 * frameTimes.Count) - 1)];
            double avg = frameTimes.Count / elapsed;
            double triAvg = triSamples > 0 ? (double)triSum / triSamples : 0;
            avgSum += avg; lowSum += lowest; p99Sum += p99; triAvgSum += triAvg;
            if (repTriMin < triMin) triMin = repTriMin;
            if (repTriMax > triMax) triMax = repTriMax;
            Line("# " + name + " rep" + (rep + 1) +
                 " avg_fps=" + avg.ToString("F2", Inv) +
                 " lowest_fps=" + lowest.ToString("F2", Inv) +
                 " p99_ms=" + p99.ToString("F2", Inv) +
                 " frames=" + frameTimes.Count +
                 " triangles_avg=" + triAvg.ToString("F1", Inv) +
                 " triangles_min=" + repTriMin +
                 " triangles_max=" + repTriMax);
        }
        Line(string.Join(",", name, gos.Count, facets,
            (triAvgSum / UnifiedReps).ToString("F1", Inv),
            triMin, triMax,
            (avgSum / UnifiedReps).ToString("F2", Inv),
            (lowSum / UnifiedReps).ToString("F2", Inv),
            (p99Sum / UnifiedReps).ToString("F2", Inv)));
        foreach (var go in gos) Destroy(go);
        yield return null;
    }

    // ============================================================
    // Figure capture (paper Figure 9): the three Boolean
    // outputs, photographed in the dedicated scene so the shape
    // fills the centre of the frame from a diagonal direction.
    // The old figures were screenshots from the measurement runs
    // (shape small at the bottom, sky/ground filling the frame,
    // FPS readout in the corner).
    //
    // Framing: every output is centred near (0.25,0.25,0.25,0.25)
    // (ObjA at the origin, ObjB shifted +0.5 on every axis). The
    // character is placed at centre - Forward * FigureDistance
    // after applying the capture rotor, so the shape centre
    // projects to (0, 0, FigureDistance) in character
    // coordinates: screen centre, FigureDistance units in front
    // of the camera (field of view 60 deg). FigureDistance = 5.2
    // is only the starting distance: auto-framing then centres
    // the section bounds and moves back along Forward (which
    // translates the section without changing the slice) until
    // the whole section fits with margin, so nothing is cropped.
    //
    // Angles (degrees, rotor R = R_xw * R_xz * R_yz applied to
    // GeometricRotation via RotateByGA4D, the same route Move4D
    // uses): one fixed angle per panel, the angle each published
    // panel was captured at. AnaOffset shifts the slice plane
    // along Ana. See FigureShots for the list.
    //
    // Colour/background: material is the fixed orange Object1.
    // The three panels form one horizontal strip figure in the
    // paper, so each panel is captured square (1440x1440) with a
    // transparent background: the camera renders into an ARGB32
    // RenderTexture cleared to alpha 0 (no sky, no ground), and
    // the PNG keeps the alpha channel. ScreenCapture is not used
    // because it does not preserve transparency. The FPS
    // readout (TmpUiFix IMGUI / FpsCounter) and any Canvas are
    // disabled before the captured frames and restored after, so
    // no FPS text enters the figures.
    //
    // Output: paper_figure_<manuscript file name>.png next to the
    // project folder, plus paper_figure_capture_<stamp>.csv
    // recording centre, distance, angles, character position,
    // triangle count and the section mesh bounds (framing check:
    // bounds centre near (0,0,FigureDistance), size of order 2).
    // A target whose section has no triangles is logged as
    // FAILED and not photographed.
    // ============================================================
    public bool FigureCapture;
    Camera _figureCamera;

    static readonly Vector4 FigureCenter = new Vector4(0.25f, 0.25f, 0.25f, 0.25f);
    const float FigureDistance = 5.2f; // initial; auto-framing only moves farther
    const int FigurePanelPixels = 1440;
    static readonly Color FigureBackground = new Color(0f, 0f, 0f, 0f);

    struct FigureAngle { public float Xz, Xw, Yz, AnaOffset; }
    struct FigureShot
    {
        public Target Target;
        public string FileName;
        public FigureAngle[] Angles;
    }
    static FigureAngle Ang(float xz, float xw, float yz, float ana)
        => new FigureAngle { Xz = xz, Xw = xw, Yz = yz, AnaOffset = ana };
    // The six published Figure 9 panels, in panel order, each at
    // the single angle it was captured at.
    static readonly FigureShot[] FigureShots =
    {
        new FigureShot { Target = new Target { A = "Cube", B = "Hollow Cube", Op = "Union" },
            FileName = "renderCubeHollowUnion.png",
            Angles = new[] { Ang(45f, 38f, 25f, 0.25f) } },
        new FigureShot { Target = new Target { A = "Random", B = "Hollow Cube", Op = "Difference" },
            FileName = "renderRandomHollowDifference.png",
            Angles = new[] { Ang(-25f, 30f, 15f, 0f) } },
        new FigureShot { Target = new Target { A = "Random", B = "Random", Op = "Union" },
            FileName = "renderRandomRandomUnion.png",
            Angles = new[] { Ang(-30f, 50f, 35f, 0.3f) } },
        new FigureShot { Target = new Target { A = "Random", B = "Random", Op = "Difference" },
            FileName = "renderRandomRandomDifference.png",
            Angles = new[] { Ang(48f, -28f, -38f, -0.25f) } },
        new FigureShot { Target = new Target { A = "Hollow Cube", B = "Hollow Cube", Op = "Difference" },
            FileName = "renderHollowHollowDifference.png",
            Angles = new[] { Ang(-45f, 30f, 40f, 0.3f) } },
        new FigureShot { Target = new Target { A = "Cube", B = "Pole", Op = "Difference" },
            FileName = "renderCubePoleDifference.png",
            Angles = new[] { Ang(-28f, 44f, 30f, 0f) } },
    };

    IEnumerator CaptureFigures()
    {
        _stamp = DateTime.Now.ToString("yyyyMMdd_HHmmss", Inv);
        string logPath = Path.Combine(Directory.GetCurrentDirectory(),
            "paper_figure_capture_" + _stamp + ".csv");
        _log = new StreamWriter(logPath, false);
        UnityEngine.Debug.Log("===== [Figure Capture] START. Output: " + logPath + " =====");
        Line("# RenderBenchmark figure capture (paper Figure 9) " +
             DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", Inv));
        Line("# unity=" + Application.unityVersion + " platform=" + Application.platform);
        Line("# screen=" + Screen.width + "x" + Screen.height +
             " quality=" + QualitySettings.names[QualitySettings.GetQualityLevel()]);
        Line("# scene,name=" + UnityEngine.SceneManagement.SceneManager.GetActiveScene().name +
             " path=" + UnityEngine.SceneManagement.SceneManager.GetActiveScene().path);
        Line("# framing,shape centre=" + FigureCenter +
             " character position=centre-Forward*" +
             FigureDistance.ToString("F2", Inv) +
             " (shape centre projects to screen centre); rotor" +
             " R=R_xw*R_xz*R_yz per target (angles in the rows below);" +
             " slice w=0 in character coordinates; transparent" +
             " background (ARGB32 RenderTexture " + FigurePanelPixels +
             "x" + FigurePanelPixels + " cleared to alpha 0, no sky/ground);" +
             " FPS readout and Canvas disabled during capture");
        Line("file,target,facets,triangles,xz_deg,xw_deg,yz_deg," +
             "character_position,bounds_center,bounds_size");

        var existing = FindObjectsOfType<RenderMesh4D>();
        var material = ResolveTargetMaterial(existing);
        if (material == null)
        {
            Line("# FAILED: target material (Assets/Materials/Object1.mat) not found;" +
                 " use the dedicated scene menu");
            _log.Close();
            UnityEngine.Debug.LogError("===== [Figure Capture] DONE (FAILED: material not found). Output: " + logPath + " =====");
            yield break;
        }
        Line("# material=" + material.name +
             " shader=" + (material.shader != null ? material.shader.name : "null") +
             " (project orange material Assets/Materials/Object1.mat, fixed)");
        var characterGo = GameObject.Find("BenchmarkCharacter");
        _character = characterGo != null
            ? characterGo.GetComponent<Transform4D>() : null;
        if (_character == null && existing.Length > 0)
            _character = (Transform4D)GetPrivate(existing[0], "_characterTransform");
        if (_character == null)
        {
            Line("# FAILED: no BenchmarkCharacter / RenderMesh4D in scene" +
                 " (use the dedicated scene menu)");
            _log.Close();
            UnityEngine.Debug.LogError("===== [Figure Capture] DONE (FAILED: no character). Output: " + logPath + " =====");
            yield break;
        }
        Line(DisableInputComponents());
        _charPos0 = _character.Position;
        _charRot0 = _character.Rotation;
        _charGeom0 = new GA4D().Set(_character.GeometricRotation);
        _appliedRotor = new GA4D().Set(_character.GeometricRotation);

        foreach (var r in existing)
        {
            if (r.enabled) { r.enabled = false; _disabledExisting.Add(r); }
            var mr = r.GetComponent<MeshRenderer>();
            if (mr != null && mr.enabled) { mr.enabled = false; _hidden.Add(mr); }
        }

        // Hide the FPS readout and any UI for the captured frames.
        var hiddenUi = new List<MonoBehaviour>();
        foreach (var c in FindObjectsOfType<TmpUiFix>())
            if (c.enabled) { c.enabled = false; hiddenUi.Add(c); }
        foreach (var c in FindObjectsOfType<FpsCounter>())
            if (c.enabled) { c.enabled = false; hiddenUi.Add(c); }
        var hiddenCanvas = new List<Canvas>();
        foreach (var c in FindObjectsOfType<Canvas>())
            if (c.enabled) { c.enabled = false; hiddenCanvas.Add(c); }
        Line("# ui_hidden=" + hiddenUi.Count + " FPS component(s), " +
             hiddenCanvas.Count + " Canvas(es) disabled during capture");

        // Transparent background instead of skybox/ground.
        var camera = Camera.main;
        _figureCamera = camera;
        CameraClearFlags clearWas = CameraClearFlags.Skybox;
        Color backgroundWas = Color.black;
        if (camera != null)
        {
            clearWas = camera.clearFlags;
            backgroundWas = camera.backgroundColor;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = FigureBackground;
        }
        else
            Line("# WARNING: no Main Camera found; background unchanged");

        foreach (var shot in FigureShots)
            yield return CaptureFigure(shot, material);

        if (camera != null)
        {
            camera.clearFlags = clearWas;
            camera.backgroundColor = backgroundWas;
        }
        foreach (var c in hiddenUi) if (c != null) c.enabled = true;
        foreach (var c in hiddenCanvas) if (c != null) c.enabled = true;
        RestoreInputComponents();
        foreach (var r in _disabledExisting) if (r != null) r.enabled = true;
        foreach (var mr in _hidden) if (mr != null) mr.enabled = true;
        SetCharacterRotor(_charGeom0);
        _character.Position = _charPos0;
        _character.Rotation = _charRot0;
        Line("# done");
        _log.Close();
        UnityEngine.Debug.Log("===== [Figure Capture] DONE. Output: " + logPath + " =====");
    }

    IEnumerator CaptureFigure(FigureShot shot, Material material)
    {
        var t = shot.Target;
        string name = t.A + "-" + t.B + " " + t.Op;
        var facets = BuildOutput(t, out double opMs);
        var md = PaperBenchmarkCommon.MakeMeshDataFromFacets(facets);
        var go = MakeUnifiedTarget(md, material);
        go.SetActive(true);

        foreach (var ang in shot.Angles)
        {
            var rotYz = new GA4D().CreateRotor(Bivector4D.Rotyz, ang.Yz);
            var rotXz = new GA4D().CreateRotor(Bivector4D.Rotxz, ang.Xz);
            var rotXw = new GA4D().CreateRotor(Bivector4D.Rotxw, ang.Xw);
            SetCharacterRotor(rotXw.Multiply(rotXz).Multiply(rotYz));
            _character.Position = FigureCenter
                - _character.Forward * FigureDistance
                + _character.Ana * ang.AnaOffset;

            // Auto-frame: centre the section bounds on screen and
            // move back (along Forward only, which translates the
            // section without changing the slice) until the whole
            // section fits with margin. FOV is 60 deg vertical,
            // square panel, so |x|,|y| must stay under
            // tan(30deg)*z; require under 0.78 of that.
            long triangles = 0;
            Vector3 boundsCenter = Vector3.zero, boundsSize = Vector3.zero;
            for (int iter = 0; iter < 6; iter++)
            {
                yield return new WaitForEndOfFrame();
                yield return new WaitForEndOfFrame();
                var mesh = go.GetComponent<MeshFilter>().sharedMesh;
                triangles = mesh != null ? (long)mesh.GetIndexCount(0) / 3 : 0;
                var verts = mesh != null ? mesh.vertices : new Vector3[0];
                if (verts.Length == 0) break;
                Vector3 min = verts[0], max = verts[0];
                float maxRatio = 0f;
                foreach (var v in verts)
                {
                    min = Vector3.Min(min, v);
                    max = Vector3.Max(max, v);
                    float z = Mathf.Max(v.z, 0.1f);
                    maxRatio = Mathf.Max(maxRatio,
                        Mathf.Max(Mathf.Abs(v.x), Mathf.Abs(v.y)) / z);
                }
                boundsCenter = (min + max) * 0.5f;
                boundsSize = max - min;
                float limit = 0.78f * 0.5774f; // tan(30 deg), half FOV
                bool centred = Mathf.Abs(boundsCenter.x) < 0.05f
                            && Mathf.Abs(boundsCenter.y) < 0.05f;
                if (centred && maxRatio <= limit) break;
                // Centre: moving the character by +Right*c shifts
                // the section by -c in x (same for Up/y).
                _character.Position += _character.Right * boundsCenter.x
                                     + _character.Up * boundsCenter.y;
                if (maxRatio > limit)
                    _character.Position -= _character.Forward
                        * boundsCenter.z * (maxRatio / limit - 1f);
            }

            string fileName = shot.FileName;
            Line(string.Join(",", fileName, name, facets.Count, triangles,
                ang.Xz.ToString("F1", Inv), ang.Xw.ToString("F1", Inv),
                ang.Yz.ToString("F1", Inv),
                "\"" + _character.Position + "\"",
                "\"" + boundsCenter.ToString("F2") + "\"",
                "\"" + boundsSize.ToString("F2") + "\""));
            if (triangles == 0)
            {
                Line("# FAILED: " + name + " produced no cross-section triangles" +
                     "; not photographed");
                UnityEngine.Debug.LogError("[RenderBenchmark] " + name +
                    ": no cross-section triangles at capture angle");
                continue;
            }
            string png = Path.Combine(Directory.GetCurrentDirectory(),
                "paper_figure_" + fileName);
            if (_figureCamera == null)
            {
                Line("# FAILED: no Main Camera; cannot capture " + name);
                continue;
            }
            CaptureTransparentPng(_figureCamera, png);
            yield return new WaitForSeconds(1f);
            Line("# wrote " + png + " (op_ms=" + opMs.ToString("F1", Inv) + ")");
        }
        Destroy(go);
        yield return null;
    }

    // Render one square panel with a transparent background and
    // write it as an RGBA PNG. The camera's clear flags/background
    // are set to alpha 0 by the caller; rendering into an ARGB32
    // RenderTexture (instead of ScreenCapture) preserves alpha.
    void CaptureTransparentPng(Camera camera, string path)
    {
        var rt = new RenderTexture(FigurePanelPixels, FigurePanelPixels, 24,
            RenderTextureFormat.ARGB32);
        var prevTarget = camera.targetTexture;
        var prevActive = RenderTexture.active;
        camera.targetTexture = rt;
        camera.Render();
        RenderTexture.active = rt;
        var tex = new Texture2D(FigurePanelPixels, FigurePanelPixels,
            TextureFormat.RGBA32, false);
        tex.ReadPixels(new Rect(0, 0, FigurePanelPixels, FigurePanelPixels),
            0, 0);
        tex.Apply();
        File.WriteAllBytes(path, tex.EncodeToPNG());
        camera.targetTexture = prevTarget;
        RenderTexture.active = prevActive;
        Destroy(tex);
        rt.Release();
        Destroy(rt);
    }

}
