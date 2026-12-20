# Verification

Material behind the numbers reported in the paper, kept outside
`Assets/` so Unity does not import it. Nothing here is needed to run
the framework itself.

## Contents

- `Plex/` — the Plex v2 format specification (`PLEX_SPEC.md`) and two
  independent implementations (C# `PlexV2.cs`, Python `plex_v2.py`)
  with cross-implementation, JSON round-trip, and validation
  (negative-case) tests, plus sample files
  (`samples/Random3D.plex`, `samples/Random4D.plex`). See
  `Plex/README.md` for details.
- `Experiment2/analyze_export.py` — Experiment 2 analysis of the
  exported output meshes: 3,000 fixed sample points, 1,000 additional
  interior points per operation, points on both sides of output
  facets at three offsets, and fixed-w cross-sections. The reference
  side classifies points from the input shapes (supporting
  half-spaces for convex inputs, outer box minus through-hole box for
  Hollow Cube); the output side uses ray parity against the exported
  facets only. The mesh is never regenerated here.
- `ReferenceVolumes/reference_volumes.py` — recomputes the reference
  volumes with SciPy (`HalfspaceIntersection` + `ConvexHull`,
  inclusion-exclusion for pairs involving the hole) and compares them
  against the `ref` column of the bundled export CSV.
- `InputRidges/count_input_ridges.py` — tallies the input ridges of
  the benchmark objects (Cube / Pole / Hollow Cube / Random, 3D and
  4D) from the literal arrays in
  `Assets/PaperBenchmark/PaperObjects3D.cs` / `PaperObjects4D.cs`,
  including how many Hollow Cube input ridges belong to only one
  facet.
- `reference-data/` — the final measurement outputs the scripts
  above run on (2026-12-19): the benchmark results CSV, the mesh
  export CSV and binary (`paper_mesh_export_*.bin`, the input of
  `analyze_export.py`), and the Experiment 2 results
  (`exp2_results.json`, `exp2_sections.json`, `exp2_log.txt`).

Figure capture for the paper's Boolean cross-section figure is part
of the Unity project itself: `Tools > Paper Benchmark > Capture
Figure 9` in `Assets/PaperBenchmark/` (see its README). No separate
generation script exists for the basic-objects figure; its inputs are
the same `PaperObjects3D.cs` / `PaperObjects4D.cs` shapes, shown
through the framework's hyperplane slicing.

## How to run

Python 3 with NumPy is required for `Experiment2/`; SciPy is
additionally required for `ReferenceVolumes/`. The Plex C# tests
require the .NET SDK (`dotnet` on PATH, or set `DOTNET`).

```sh
# Plex: cross-implementation (20), JSON round-trip (14),
# validation, Python (114) and C# (124)
cd Plex
dotnet build
python3 run_tests.py
python3 run_json_tests.py
python3 run_validation_tests.py
python3 run_cs_validation_tests.py
cd ..

# Experiment 2 (writes exp2_results.json / exp2_sections.json
# to the current directory; compare with reference-data/)
cd Experiment2
python3 analyze_export.py ../reference-data/paper_mesh_export_20261219_221410.bin
cd ..

# Reference volumes (SciPy) vs the bundled export CSV
python3 ReferenceVolumes/reference_volumes.py

# Input ridge tally (standard library only)
python3 InputRidges/count_input_ridges.py
```

Test runs create `bin/`, `obj/`, `test-output/`, and `__pycache__/`
directories; they are run outputs and can be deleted freely.
