# Unified Architecture for Editing and Visualizing 4D Shapes

[![License: MIT](https://img.shields.io/badge/License-MIT-yellow.svg)](https://opensource.org/licenses/MIT)

Unity implementation for the paper "A Unified Architecture for Editing
and Visualizing 4D Shapes: Implementation and Evaluation of Boolean
Operations and the Plex Mesh Exchange Format". Shape generation,
Boolean operations, cross-section visualization, first-person
navigation, and XPBD-based dynamic vertex updates share one mesh
representation; meshes are exchanged through the Plex format.

Scope: the integrated implementation and its evaluation in the paper
cover 4D. The repository also contains the 3D counterparts (rendering,
navigation, physics, Boolean operations); in the paper, 3D is measured
for Boolean operations only. The Plex format is parameterized by
dimension (see `Verification/Plex/PLEX_SPEC.md`); Unity-side asset
conversion supports 3D and 4D.

## Features

<table border="0" align="center">
  <tr>
    <td align="center" width="33%">
      <img src="https://github.com/user-attachments/assets/c7dffe66-7a0e-4f9b-9d2e-03f1b6fe948d" alt="Parallel Slicing Demo">
    </td>
    <td align="center" width="33%">
      <img src="https://github.com/user-attachments/assets/ec7c236d-4340-4262-918e-45d4445b95de" alt="4D Rotation Demo">
    </td>
    <td align="center" width="33%">
      <img src="https://github.com/user-attachments/assets/82eb06b6-0874-470e-bf67-7415a5e56dcd" alt="XPBD Physics Demo">
    </td>
  </tr>
  <tr>
    <td align="center"><em>Parallel Slicing</em></td>
    <td align="center"><em>Rotation in the XW-plane</em></td>
    <td align="center"><em>XPBD physics simulation</em></td>
  </tr>
</table>

- **Convex hull generation** [3D/4D]: Quickhull-based generation of
  convex meshes for preset point sets (Cube, Tetra, Pole, Random).
- **4D visualization** [4D]: 3D cross-sections of 4D objects by
  hyperplane slicing, with first-person navigation.
- **Boolean operations** [3D/4D]: Union, Intersection, and Difference
  (B − A) in Play Mode. In the paper's measurements the 4D common
  processing time was 58.20–2,206.11 ms depending on the input pair.
  A non-empty result can be saved, reloaded, displayed, and used as
  input to a further Boolean operation.
- **Plex mesh exchange**: binary `.plex` files and a JSON form of the
  common part of the specification (unknown chunks and chunk order are
  not preserved in JSON), with conversion menus between
  ScriptableObject assets, Plex, and JSON.
- **Topology/geometry separation**: vertex indices and vertex
  coordinates are stored separately, so vertex coordinates can change
  dynamically (e.g. under XPBD) while the same mesh representation is
  used for rendering.

<img width="800" alt="Framework flow" src="docs/images/framework-flow.png">

*How the parts connect: the same mesh data (topology in blue,
geometry in red) flows through generation and Boolean operations on
the left, and through coordinate transformation and hyperplane
slicing to the rendered cross-section on the right.*

## Environment Setup

- **Unity**: 2022.3.62f2 (the version this project was saved with; see
  `ProjectSettings/ProjectVersion.txt`).
- **OS tested**: Windows 11 (64-bit). Other operating systems are
  untested.
- **GPU/Driver**: none beyond Unity's system requirements.

1. Clone this repository (or download the source as a ZIP).
2. Open **Unity Hub** → **Add** → select the repository folder.
3. Open the project with **Unity 2022.3.62f2**.
4. Open `Assets/Scenes/SampleScene.unity` and press **Play**.

### Controls (Play Mode)

- **W/A/S/D**: move; **mouse**: look around.
- **Left Ctrl + mouse left/right** (4D): rotate in the XW plane.
- **Esc**: release the cursor; click to lock it again.

`SampleScene` contains both a 3D world and a 4D world, each with its
own character and camera, and the XPBD physics setup already assembled.

## Usage

### Creating a Convex Hull Mesh

1. In the top menu bar, click **Tools** → **Generate 3D Convex Mesh**
   or **Generate 4D Convex Mesh**, then choose a shape (3D: Cube /
   Tetra / Pole / Random; 4D: Cube / Pole / Random). The point sets
   are fixed presets; Random is a fixed set of 16 points.
2. Choose where to save the generated mesh. It is saved as a
   ScriptableObject asset; assign it to the **Mesh Data** field of a
   `RenderMesh3D`/`RenderMesh4D` component to display it. To exchange
   it as JSON or Plex, convert the asset afterwards (see
   "Importing & Exporting Meshes" below).

### Performing a Boolean Operation

<img width="800" alt="Cross-sections of Boolean operation results" src="docs/images/boolean-sections.png">

*What a result looks like when displayed: cross-sections of 4D
Boolean results from the paper — (top) Cube ∪ Hollow Cube,
Random − Hollow Cube, Random ∪ Random; (bottom) Random − Random,
Hollow Cube − Hollow Cube, Cube − Pole.*

The inputs are already set in `SampleScene`. To use your own meshes,
assign the `RenderMesh3D`/`RenderMesh4D` components that hold them to
the **Meshe A** / **Meshe B** fields of the Boolean manager (step 3).

1. Enter **Play Mode**.
2. In the **Hierarchy** window, select the `BooleanManager3D` or
   `BooleanManager4D` GameObject.
3. In the **Inspector** window, find the Boolean manager component and
   check its **Meshe A** / **Meshe B** fields.
4. Click the three dots (⋮) icon on the component and select the
   operation (`Run UnionBoolean`, `Run IntersectionBoolean`, or
   `Run Difference (B - A)`).
5. A Plex JSON file (`ResultMesh3D_<Operation>.json` or
   `ResultMesh4D_<Operation>.json`) is written to the `Assets`
   folder. The result is not displayed automatically. If the file does
   not appear in the Project window, click the Project window to
   refresh it, then select the file and use **Assets → Mesh Data →
   JSON to ScriptableObject** to convert it to an asset. Assign that
   asset to the **Mesh Data** field of a `RenderMesh3D`/`RenderMesh4D`
   to display it, or to a render mesh referenced by **Meshe A** /
   **Meshe B** to use it as input to a further operation.

Notes:

- An empty result is written as an empty mesh, not omitted. An empty
  mesh cannot be used as Boolean input.
- No approximate vertex merging is applied on save: each result facet
  keeps its own vertex slots, so the JSON file holds the computed
  coordinates, facet order, vertex order within each facet, and
  normals as they were computed.

### Importing & Exporting Meshes (Plex / JSON / ScriptableObject)

All conversions are under **Assets** → **Mesh Data** in the top menu
bar (the same items appear when right-clicking in the Project window).
A save dialog asks for the output location.

- **ScriptableObject to Plex** / **ScriptableObject to JSON**: export
  the mesh-data asset selected in the Project window.
- **Plex to ScriptableObject** / **JSON to ScriptableObject**: import
  a Plex or JSON file as a mesh-data asset. Asset conversion supports
  3D and 4D; double-precision input is rounded to single precision.
- **Plex to JSON** / **JSON to Plex**: convert between the two file
  formats. This conversion is not limited to 3D/4D.

## Component Reference

### RenderMesh (`RenderMesh3D` / `RenderMesh4D`)

Renders a mesh; in 4D it draws the cross-section at the slicing
hyperplane. Paths: `Assets/Scripts/3D/Mesh3D/RenderMesh3D.cs`,
`Assets/Scripts/4D/Mesh4D/RenderMesh4D.cs`.

- **Material**: material used to render the mesh.
- **Mesh Data**: the mesh-data asset (ScriptableObject) to render.
- **Character Transform**: the character object that carries the
  camera (`Transform3D` in 3D, `Transform4D` in 4D).
- **Slice W** (4D only): offset of the slicing hyperplane.

### Transform (`Transform3D` / `Transform4D`)

Position, rotation, and scale of an object in 3D/4D space. Paths:
`Assets/Scripts/3D/World3D/Transform3D.cs`,
`Assets/Scripts/4D/World4D/Transform4D.cs`.

### Move (`Move3D` / `Move4D`)

First-person movement and camera rotation (see Controls above).
Paths: `Assets/Scripts/3D/World3D/Move3D.cs`,
`Assets/Scripts/4D/World4D/Move4D.cs`.

- **Mouse Sensitivity** / **Speed**: rotation and translation speed.
- **Move** / **Forward**: current movement and forward vectors
  (updated at run time).
- **Cam**: the camera GameObject.

### PhysicsManager (`PhysicsManager3D` / `PhysicsManager4D`)

Enables XPBD physics for one dimension. Attach one instance per
dimension to an empty GameObject; `SampleScene` already has both.
No Inspector properties. Paths:
`Assets/Scripts/3D/Physics3D/PhysicsManager3D.cs`,
`Assets/Scripts/4D/Physics4D/PhysicsManager4D.cs`.

### Collider (`Collider3D` / `Collider4D`)

Adds collision detection to an object. Requires a `RenderMesh` on the
same GameObject; a `PhysicsBody` on the same object is optional. No
Inspector properties. Paths:
`Assets/Scripts/3D/Physics3D/Collider3D.cs`,
`Assets/Scripts/4D/Physics4D/Collider4D.cs`.

### PhysicsBody (`PhysicsBody3D` / `PhysicsBody4D`)

XPBD body parameters. Paths:
`Assets/Scripts/3D/Physics3D/PhysicsBody3D.cs`,
`Assets/Scripts/4D/Physics4D/PhysicsBody4D.cs`.

- **Mass**, **Sub Steps**, **Solver Iterations**, **Damping**: as
  named.
- **Shape Matching Compliance** (0–1): inverse stiffness of the
  shape-matching constraint; 0 is the rigid limit.
- **Gravity** (0–20): scalar strength of gravity in the −y direction.

### BooleanManager (`BooleanManager3D` / `BooleanManager4D`)

Runs the Boolean operations (see Usage above). Paths:
`Assets/Scripts/3D/Mesh3D/BooleanManager3D.cs`,
`Assets/Scripts/4D/Boolean4D/BooleanManager4D.cs`.

- **Meshe A** / **Meshe B**: the render meshes holding the two
  operands; Difference computes B − A.
- **CELLSIZE**: unused by the standard implementation (broad-phase
  all-pairs + AABB, inside/outside all-search); only the grid modes
  kept for the ablation experiment in `Assets/PaperBenchmark` read it
  (set to 0.1 there).

## Project Structure

```text
Assets/
  Scenes/           SampleScene (the example scene)
  Scripts/          Runtime code
    3D/  4D/        Mesh, Boolean, World, Physics, and Math, per dimension
    Core.cs         Shared data types
    BooleanResult.cs  Shared Boolean result saving
  Editor/           Mesh generation and JSON/Plex conversion menus
    PlexData/       Plex reader/writer used by the converter
  MeshData/         Example meshes referenced by SampleScene (3D/4D)
  Materials/        Object1 material used by the scene and benchmarks
  PaperBenchmark/   Paper measurement code (see its README.md)
  Plugins/          Crc32.NET.dll (Plex CRC)
  Settings/         URP settings
  TextMesh Pro/     Font, settings, and shaders used by the scene
Packages/           Unity package manifest
ProjectSettings/    Unity project settings
Verification/       Paper verification material (see its README)
docs/images/        Figures used in this README
```

The example meshes in `Assets/MeshData/` are the scene's example
inputs. The paper benchmark inputs are the arrays defined in
`Assets/PaperBenchmark/PaperObjects3D.cs` / `PaperObjects4D.cs`; they
are separate data (for example, the benchmark Hollow shapes differ
from the scene's 3D Hollow Cube asset).

Benchmark outputs (`paper_*.csv` / `.png` / `.bin` / `.log`) are
written to the project root and are git-ignored. See
`Assets/PaperBenchmark/README.md` for the benchmark menus (the paper's
benchmark tables and figure, and the grid ablation experiment).

## Verification Material

Unity does not import `Verification/` because it sits outside
`Assets/`. It holds the material behind the paper's verification:
the Plex specification and two independent implementations (C# and
Python) with cross-implementation, JSON round-trip, and validation
tests and sample files; the Experiment 2 analysis code; the SciPy
reference-volume computation; the input ridge tally; and the
measurement data used by those scripts. See `Verification/README.md`
for contents and how to run them.

<img width="800" alt="Input shapes used in the paper's experiments" src="docs/images/experimentObject.png">

*The benchmark inputs behind those measurements: Cube, Pole, Random,
and Hollow Cube in 3D (top) and 4D (bottom, shown as cross-sections
at three w positions), with facet counts. These are the arrays in
`PaperObjects3D.cs` / `PaperObjects4D.cs`, not the generation menu's
presets.*

## Citation

If you use this software in your research, please cite the paper:
Hirohito Arai, "A Unified Architecture for Editing and Visualizing 4D
Shapes: Implementation and Evaluation of Boolean Operations and the
Plex Mesh Exchange Format".
DOI: 10.5281/zenodo.25442254

## License

This project is licensed under the MIT License (see `LICENSE`).
Third-party components are listed in `NOTICE.md`.

## Author

- **Hirohito Arai** (gpepper.works@gmail.com)
