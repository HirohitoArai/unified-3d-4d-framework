// RenderBenchmarkSceneBuilder.cs
// Dedicated scene for the unified render benchmark (Table 7,
// 8 conditions), so the measurement does not depend on
// SampleScene contents (other objects, UI, physics, input).
//
// The scene is built by code from the Editor menu and saved as
// Assets/PaperBenchmark/RenderBenchmarkScene.unity; no hand-written
// scene YAML. If the saved scene already exists it is opened
// as-is. Contents are only what the measurement needs:
//   - Main Camera (same transform as SampleScene's Camera4D:
//     origin, identity rotation; the cross-section mesh is built
//     in character-local coordinates around the origin)
//   - Directional Light
//   - BenchmarkCharacter: Transform4D only. Deliberately no
//     Move4D (or any input component), so keyboard/mouse input
//     cannot move the camera or the slice during measurement;
//     RenderBenchmark drives this Transform4D along the fixed
//     automated trajectory, identical for all 8 conditions.
// Render targets are created at run time by RenderBenchmark.
//
// Usage: Tools > Paper Benchmark > Create/Open Dedicated Render
// Benchmark Scene. This creates the scene if missing and opens
// it; then press Play and run the Unified Render Benchmark
// (Table 7) or Capture Figure 9 menu. Display settings
// (1920x1080, quality PC, no vsync, no frame-rate limit) are
// checked by the benchmark's pre-measurement gate and are not
// set here. The created scene file is a run artifact and is
// excluded by .gitignore.
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

[InitializeOnLoad]
public static class RenderBenchmarkSceneBuilder
{
    public const string ScenePath =
        "Assets/PaperBenchmark/RenderBenchmarkScene.unity";
    // The project's existing orange material, fixed for all
    // measurement targets (no plain substitute).
    public const string MaterialPath = "Assets/Materials/Object1.mat";

    static Material LoadTargetMaterial()
    {
        var material = AssetDatabase.LoadAssetAtPath<Material>(MaterialPath);
        if (material == null)
            Debug.LogError("[RenderBenchmark] target material not found: " +
                           MaterialPath);
        return material;
    }
    [MenuItem("Tools/Paper Benchmark/Create/Open Dedicated Render Benchmark Scene")]
    public static void CreateOrOpenScene()
    {
        if (!EnsureScene()) return;
        EditorUtility.DisplayDialog("Paper Benchmark",
            "Dedicated render benchmark scene is open:\n" + ScenePath +
            "\n\nPress Play, then run:\nTools > Paper Benchmark > " +
            "Run Unified Render Benchmark (Table 7, Play mode)\n" +
            "or Capture Figure 9 (dedicated scene, Play mode)", "OK");
    }

    // Returns true when the dedicated scene is the active scene,
    // creating and saving it first if it does not exist yet.
    static bool EnsureScene()
    {
        if (SceneManager.GetActiveScene().path == ScenePath &&
            !EditorApplication.isPlaying)
            return true;
        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
            return false;
        if (System.IO.File.Exists(ScenePath))
        {
            EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            return true;
        }
        BuildScene();
        return true;
    }

    static void BuildScene()
    {
        var scene = EditorSceneManager.NewScene(
            NewSceneSetup.EmptyScene, NewSceneMode.Single);

        var cameraGo = new GameObject("Main Camera");
        cameraGo.tag = "MainCamera";
        var camera = cameraGo.AddComponent<Camera>();
        camera.clearFlags = CameraClearFlags.Skybox;
        camera.nearClipPlane = 0.3f;
        camera.farClipPlane = 1000f;
        camera.fieldOfView = 60f;
        // Same transform as SampleScene's Camera4D.
        cameraGo.transform.position = Vector3.zero;
        cameraGo.transform.rotation = Quaternion.identity;

        var lightGo = new GameObject("Directional Light");
        var light = lightGo.AddComponent<Light>();
        light.type = LightType.Directional;
        light.intensity = 1f;
        lightGo.transform.rotation = Quaternion.Euler(50f, -30f, 0f);

        // Character whose Transform4D RenderBenchmark drives.
        // No Move4D: user input must not move camera/slice.
        var characterGo = new GameObject("BenchmarkCharacter");
        var character = characterGo.AddComponent<Transform4D>();
        // Same initial 4D position as SampleScene's Character4D;
        // the automated trajectory overrides it during the run.
        character.Position = new Vector4(0f, 2f, -5f, 0f);
        character.Rotation = GeometricAlgebra4D.Bivector4D.zero;

        // Holder carrying the fixed orange material reference in
        // the scene itself; renderer disabled, no mesh, so it
        // adds no rendering load. RenderBenchmark reads the
        // material from here (or from the menu assignment).
        var holderGo = new GameObject("BenchmarkMaterial");
        holderGo.AddComponent<MeshFilter>();
        var holderRenderer = holderGo.AddComponent<MeshRenderer>();
        holderRenderer.sharedMaterial = LoadTargetMaterial();
        holderRenderer.enabled = false;

        EditorSceneManager.MarkSceneDirty(scene);
        EditorSceneManager.SaveScene(scene, ScenePath);
        AssetDatabase.Refresh();
        Debug.Log("[RenderBenchmark] created dedicated scene: " + ScenePath);
    }
}
