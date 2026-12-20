using GeometricAlgebra4D;
using Geometry4D;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using UnityEngine;

//Perform 4D Boolean operations
public class BooleanManager4D : MonoBehaviour
{
    //Variables for retrieving data from the drawing method
    public RenderMesh4D MesheA;
    public RenderMesh4D MesheB;

    //Variables for retrieving data from the drawing method
    private FacetData4D[] _dataA;
    private FacetData4D[] _dataB;

    //Tolerance and its reciprocal
    const float EPS = 1e-6f;
    const float INV_EPS = 10000f;

    //The size of the space division cell and its reciprocal
    public float CELLSIZE = 0.3f;
    private float INV_CELLSIZE;

    // ---- Standard implementation (mode D, adopted 2026-12-18) ----
    // Broad phase: all-pairs enumeration + AABB test (UseGrid=false).
    // Inside/outside: all-search over the other shape's input facets
    // (UseInsideOutsideGrid=false). Candidate pairs are processed in
    // input-index order (SortCandidatePairs=true). This is the mode
    // that was fastest for all three representative pairs in the
    // grid ablation experiment, with identical output.
    // The grid paths are kept only so the ablation comparison can be
    // reproduced; they are not the standard implementation.
    //
    // ---- Profiling hooks (paper benchmark; off by default) ----
    // When ProfileEnabled is false, CutMeshes() records no counters
    // and no timers (the pair-index strings below are also skipped).
    // When ProfileEnabled is true, CutMeshes() records per-stage times
    // (non-overlapping segments; "other" is the residual) and counts
    // into the static fields below. Timestamps are taken only at stage
    // boundaries, never per pair. UseGrid=false replaces only the
    // broad-phase candidate generation with all-pairs enumeration plus
    // the same AABB test, so the candidate set passed to the narrow
    // phase is the same as with the grid; the inside/outside grid is
    // kept in both modes.
    //
    // SortCandidatePairs (default false) unifies the candidate-pair
    // processing order between the two broad-phase modes: when true,
    // the candidate pairs are sorted by input facet indices
    // (index in _dataA, index in _dataB) after the broad phase and
    // before the narrow phase, in both modes. Nothing else changes
    // (registration, re-subdivision and inside/outside are untouched),
    // so with the flag off the existing order and results are kept.
    // When true, ProfileSortMs records the ordering step alone
    // (index dictionaries + list construction + sort; the index-list
    // strings below are built outside that timer), and
    // ProfileCandidatePairIndices / ProfileCrossedPairIndices record
    // the candidate / crossed pair sets as "indexA:indexB" entries
    // joined by ";" in sorted order, so the sets can be compared
    // directly as strings between modes and runs. These fields are
    // only meaningful when SortCandidatePairs is true.
    public static bool ProfileEnabled = false;
    public static bool UseGrid = false;
    // Grid ablation experiment: when false, the inside/outside
    // classification skips grid registration entirely and tests the
    // ray against every input facet of the other shape
    // (GroupByContainmentAllSearch). The ray test and the crossing
    // aggregation are the same as in the grid path, so the result
    // does not depend on enumeration order or duplicate finds.
    // Default false: all-search is the standard implementation.
    public static bool UseInsideOutsideGrid = false;
    // Default true: candidate order unified by input facet indices.
    public static bool SortCandidatePairs = true;
    public static double ProfileSortMs;
    public static string ProfileCandidatePairIndices;
    public static string ProfileCrossedPairIndices;
    public static double ProfileBroadMs;
    public static double ProfileNarrowMs;
    public static double ProfileTessellationMs;
    public static double ProfileInsideOutsideMs;
    public static double ProfileOtherMs;
    public static double ProfileTotalMs;
    public static long ProfileInputFacetsA;
    public static long ProfileInputFacetsB;
    public static long ProfileAllPairs;
    public static long ProfileAabbChecks;
    public static long ProfileCandidatePairs;
    public static long ProfileCrossedPairs;
    public static long ProfileRetessellatedA;
    public static long ProfileRetessellatedB;
    public static long ProfileInsideOutsideTargets;
    public static long ProfileCellRegistrations;
    public static long ProfileCellRegistrationsInsideOutside;
    public static long ProfileEnumeratedBeforeDedup;
    // Finer stage split for the grid ablation experiment (only
    // meaningful when ProfileEnabled is true). ProfileBroadMs and
    // ProfileInsideOutsideMs keep their existing definitions
    // (registration + extraction / registration + classification);
    // the fields below split each into build and execution parts.
    // In all-pairs / all-search modes the corresponding build time
    // is 0 because no grid is built.
    public static double ProfileBroadGridBuildMs;
    public static double ProfileBroadExtractMs;
    public static double ProfileInsideGridBuildMs;
    public static double ProfileInsideExecMs;
    // Number of ray-facet intersection tests actually executed in
    // the inside/outside classification (grid mode counts repeated
    // tests of the same facet reached through several cells).
    public static long ProfileRayFacetChecks;
    // Quickhull initial-simplex counters (2026-12-18). Reset at
    // the start of every CutMeshes() call, so after an operation
    // they describe that operation (standalone GenerateConvex
    // calls accumulate until the next CutMeshes()).
    // Fallback: the first four points were not a numerically
    // sufficient simplex, so the alternative affinely independent
    // selection was triggered (counted whether or not it then
    // succeeds). Failure: no affinely independent four points
    // exist among the input points within EPS (all points lie in
    // a lower-dimensional affine subspace); no simplex/facet is
    // output for that piece.
    public static long QuickhullInitialSimplexFallbackCount;
    public static long QuickhullInitialSimplexFailureCount;
    // Total GenerateConvex calls, as the denominator for the two
    // counters above. Every re-subdivision goes through
    // GenerateConvex, including the one-side-vertex /
    // three-intersection case, so failures are counted there.
    public static long QuickhullGenerateConvexCount;
    static double TicksToMs(long ticks) =>
        ticks * 1000.0 / System.Diagnostics.Stopwatch.Frequency;

    private HashSet<FacetData4D> _AinB = new();//Facets of A that are inside the mesh of B
    private HashSet<FacetData4D> _AoutB = new();//Facets of A that lie outside the mesh of B
    private HashSet<FacetData4D> _BinA = new();//Facets of B that are inside the mesh of A
    private HashSet<FacetData4D> _BoutA = new();//Facets of B that lie outside the mesh of A

    //Calculate the union
    [ContextMenu("Run UnionBoolean")]
    private void UnionBoolean()
    {
        CutMeshes();
        SaveResultsToJSON(
            BooleanResult.Select4D(_AinB, _AoutB, _BinA, _BoutA, "Union"),
            "Union");
    }

    //Calculate the intersection
    [ContextMenu("Run IntersectionBoolean")]
    private void IntersectionBoolean()
    {
        CutMeshes();
        SaveResultsToJSON(
            BooleanResult.Select4D(
                _AinB, _AoutB, _BinA, _BoutA, "Intersection"),
            "Intersection");
    }

    //Calculate the set difference
    [ContextMenu("Run Difference (B - A)")]
    private void DifferenceBoolean()
    {
        CutMeshes();
        SaveResultsToJSON(
            BooleanResult.Select4D(
                _AinB, _AoutB, _BinA, _BoutA, "Difference"),
            "Difference");
    }

    //Cutting facets with each other's facets
    private void CutMeshes()
    {
        bool prof = ProfileEnabled;
        long tStart = prof ? System.Diagnostics.Stopwatch.GetTimestamp() : 0;
        if (prof)
        {
            ProfileBroadMs = ProfileNarrowMs = ProfileTessellationMs = 0;
            ProfileInsideOutsideMs = ProfileOtherMs = ProfileTotalMs = 0;
            ProfileInputFacetsA = ProfileInputFacetsB = ProfileAllPairs = 0;
            ProfileAabbChecks = ProfileCandidatePairs = ProfileCrossedPairs = 0;
            ProfileRetessellatedA = ProfileRetessellatedB = 0;
            ProfileInsideOutsideTargets = ProfileCellRegistrations = 0;
            ProfileCellRegistrationsInsideOutside = 0;
            ProfileEnumeratedBeforeDedup = 0;
            ProfileBroadGridBuildMs = ProfileBroadExtractMs = 0;
            ProfileInsideGridBuildMs = ProfileInsideExecMs = 0;
            ProfileRayFacetChecks = 0;
            ProfileSortMs = 0;
            ProfileCandidatePairIndices = null;
            ProfileCrossedPairIndices = null;
        }
        INV_CELLSIZE = 1 / CELLSIZE;
        _AinB.Clear();
        _AoutB.Clear();
        _BinA.Clear();
        _BoutA.Clear();
        QuickhullInitialSimplexFallbackCount = 0;
        QuickhullInitialSimplexFailureCount = 0;
        QuickhullGenerateConvexCount = 0;

        // Working copies with unit normals; stored normals are
        // not modified (see WithUnitWorkingNormals).
        _dataA = WithUnitWorkingNormals(MesheA.GetBooleanMeshData(), "Mesh A");
        _dataB = WithUnitWorkingNormals(MesheB.GetBooleanMeshData(), "Mesh B");

        var currentAMax = _dataA[0].FacetVert[0];
        var currentAMin = _dataA[0].FacetVert[0];
        foreach (var data in _dataA)
        {
            MaxMin(data, currentAMax, currentAMin, out Vector4 max, out Vector4 min);
            currentAMax = max;
            currentAMin = min;
        }
        var meshA_AABB = new AABB4D(currentAMax, currentAMin);

        var currentBMax = _dataB[0].FacetVert[0];
        var currentBMin = _dataB[0].FacetVert[0];
        foreach (var data in _dataB)
        {
            MaxMin(data, currentBMax, currentBMin, out Vector4 max, out Vector4 min);
            currentBMax = max;
            currentBMin = min;
        }
        var meshB_AABB = new AABB4D(currentBMax, currentBMin);

        if (prof)
        {
            ProfileInputFacetsA = _dataA.Length;
            ProfileInputFacetsB = _dataB.Length;
            ProfileAllPairs = (long)_dataA.Length * _dataB.Length;
        }
        long tBroadStart = prof ? System.Diagnostics.Stopwatch.GetTimestamp() : 0;
        var filteredPairs = new HashSet<(FacetData4D facetA, FacetData4D facetB)>();//Pairs filtered by AABB (HashSet that prevents duplicates)
        if (UseGrid)
        {
            long tBroadBuildStart = prof ? System.Diagnostics.Stopwatch.GetTimestamp() : 0;
            var facetDictionaryB = RegisterFacetToCell(_dataB, out long cellRegistrations);//Register which cells each facet of one mesh exists in
            if (prof)
            {
                ProfileCellRegistrations = cellRegistrations;
                ProfileBroadGridBuildMs = TicksToMs(System.Diagnostics.Stopwatch.GetTimestamp() - tBroadBuildStart);
            }

            //Filter by AABB
            foreach (var facetA in _dataA)
            {
                AABB4D aabbA = BuildAABB(facetA);
                Vector4Int maxCell = GetCellIndex(aabbA.Max);
                Vector4Int mimCell = GetCellIndex(aabbA.Min);
                for (int x = mimCell.x; x <= maxCell.x; x++)
                for (int y = mimCell.y; y <= maxCell.y; y++)
                for (int z = mimCell.z; z <= maxCell.z; z++)
                for (int w = mimCell.w; w <= maxCell.w; w++)
                {
                    var cellIndex = new Vector4Int(x, y, z, w);
                    if (facetDictionaryB.TryGetValue(cellIndex, out var facetsB))
                    {
                        foreach (var facetB in facetsB)
                        {
                            if (prof) ProfileAabbChecks++;
                            if (AABBCheck(aabbA, facetB.Item2))
                            {
                                if (prof) ProfileEnumeratedBeforeDedup++;
                                filteredPairs.Add((facetA, facetB.Item1));
                            }
                        }
                    }
                }
            }
        }
        else
        {
            // All-pairs broad phase: enumerate every A-B pair and apply
            // the same AABB test, so the candidate set is identical to
            // the grid mode (only the enumeration differs).
            var aabbsB = new AABB4D[_dataB.Length];
            for (int i = 0; i < _dataB.Length; i++) aabbsB[i] = BuildAABB(_dataB[i]);
            foreach (var facetA in _dataA)
            {
                AABB4D aabbA = BuildAABB(facetA);
                for (int i = 0; i < _dataB.Length; i++)
                {
                    if (prof) ProfileAabbChecks++;
                    if (AABBCheck(aabbA, aabbsB[i]))
                    {
                        if (prof) ProfileEnumeratedBeforeDedup++;
                        filteredPairs.Add((facetA, _dataB[i]));
                    }
                }
            }
        }
        if (prof)
        {
            ProfileCandidatePairs = filteredPairs.Count;
            ProfileBroadMs = TicksToMs(System.Diagnostics.Stopwatch.GetTimestamp() - tBroadStart);
            ProfileBroadExtractMs = ProfileBroadMs - ProfileBroadGridBuildMs;
        }

        // Candidate-order unification (standard; see the
        // SortCandidatePairs comment). With the flag off, the narrow
        // phase iterates filteredPairs in its existing HashSet order.
        IEnumerable<(FacetData4D facetA, FacetData4D facetB)> candidatePairs = filteredPairs;
        Dictionary<FacetData4D, int> indexA = null;
        Dictionary<FacetData4D, int> indexB = null;
        List<(int a, int b)> sortedCandidateIndices = null;
        if (SortCandidatePairs)
        {
            long tSortStart = System.Diagnostics.Stopwatch.GetTimestamp();
            indexA = new Dictionary<FacetData4D, int>(_dataA.Length);
            for (int i = 0; i < _dataA.Length; i++) indexA[_dataA[i]] = i;
            indexB = new Dictionary<FacetData4D, int>(_dataB.Length);
            for (int i = 0; i < _dataB.Length; i++) indexB[_dataB[i]] = i;
            var sortedPairs = new List<(FacetData4D facetA, FacetData4D facetB)>(filteredPairs);
            sortedPairs.Sort((p, q) =>
            {
                int c = indexA[p.facetA].CompareTo(indexA[q.facetA]);
                return c != 0 ? c : indexB[p.facetB].CompareTo(indexB[q.facetB]);
            });
            ProfileSortMs = TicksToMs(System.Diagnostics.Stopwatch.GetTimestamp() - tSortStart);
            candidatePairs = sortedPairs;
            if (prof)
            {
                sortedCandidateIndices = new List<(int a, int b)>(sortedPairs.Count);
                foreach (var pair in sortedPairs)
                    sortedCandidateIndices.Add((indexA[pair.facetA], indexB[pair.facetB]));
                ProfileCandidatePairIndices = string.Join(";",
                    sortedCandidateIndices.Select(p => p.a + ":" + p.b));
            }
        }

        var cuttedFacetsA = new HashSet<FacetData4D>(_dataA);//The final chopped facet of Mesh A (Facet A)
        var cuttedFacetsB = new HashSet<FacetData4D>(_dataB);//The final chopped facet of Mesh B (Facet B)
        var cuttedFacetsDictonaryA = new Dictionary<FacetData4D, List<FacetData4D>>();//A dictionary of facet B that slices facet A
        var cuttedFacetsDictonaryB = new Dictionary<FacetData4D, List<FacetData4D>>();//Dictionary of facet A chopping facet B
        var crossedFacetsA = new List<FacetData4D>();//Facet A actually intersects with facet B
        var crossedFacetsB = new List<FacetData4D>();//Facet B actually intersects with facet A

        //Actual intersection or filtering
        long tNarrowStart = prof ? System.Diagnostics.Stopwatch.GetTimestamp() : 0;
        foreach (var pair in candidatePairs)
        {
            FacetData4D facetA = pair.facetA;
            FacetData4D facetB = pair.facetB;

            //Do they actually intersect
            if (IsFacetCrossing(facetA,facetB,out List<Vector4> intersects))
            {
                if (prof) ProfileCrossedPairs++;
                //If facetA is not registered, create a new key
                if (!cuttedFacetsDictonaryA.ContainsKey(facetA))
                {
                    cuttedFacetsDictonaryA[facetA] = new List<FacetData4D>();
                    cuttedFacetsA.Remove(facetA);//It will be chopped up so delete it now (I'll add the chopped up version later)
                    crossedFacetsA.Add(facetA); 
                }

                //If facetB is not registered, create a new key.
                if (!cuttedFacetsDictonaryB.ContainsKey(facetB))
                {
                    cuttedFacetsDictonaryB[facetB] = new List<FacetData4D>();
                    cuttedFacetsB.Remove(facetB);//It will be chopped up so delete it now (I'll add the chopped up version later)
                    crossedFacetsB.Add(facetB);
                }
                cuttedFacetsDictonaryA[facetA].Add(facetB);//Register facetB as the face to cut facetA
                cuttedFacetsDictonaryB[facetB].Add(facetA);//Register facetA as the face to cut facetB
            }
        }

        if (prof) ProfileNarrowMs = TicksToMs(System.Diagnostics.Stopwatch.GetTimestamp() - tNarrowStart);

        if (prof && SortCandidatePairs)
        {
            // Crossed pairs in the same sorted order, reconstructed
            // from the cutting dictionaries after the narrow timer so
            // recording does not enter the narrow-stage time.
            var crossedSet = new HashSet<(int a, int b)>();
            foreach (var entry in cuttedFacetsDictonaryA)
                foreach (var facetB in entry.Value)
                    crossedSet.Add((indexA[entry.Key], indexB[facetB]));
            ProfileCrossedPairIndices = string.Join(";",
                sortedCandidateIndices.Where(p => crossedSet.Contains(p))
                    .Select(p => p.a + ":" + p.b));
        }

        //Slice off facets that are actually found to intersect
        long tTessStart = prof ? System.Diagnostics.Stopwatch.GetTimestamp() : 0;
        foreach (var facetA in crossedFacetsA) ArrengeMesh(facetA,cuttedFacetsDictonaryA,cuttedFacetsA);
        foreach (var facetB in crossedFacetsB) ArrengeMesh(facetB,cuttedFacetsDictonaryB,cuttedFacetsB);
        if (prof)
        {
            ProfileTessellationMs = TicksToMs(System.Diagnostics.Stopwatch.GetTimestamp() - tTessStart);
            ProfileRetessellatedA = cuttedFacetsA.Count;
            ProfileRetessellatedB = cuttedFacetsB.Count;
            ProfileInsideOutsideTargets = (long)cuttedFacetsA.Count + cuttedFacetsB.Count;
        }

        //Registering the input facets to the spatial cells for inside/outside determination
        long tInsideStart = prof ? System.Diagnostics.Stopwatch.GetTimestamp() : 0;
        if (UseInsideOutsideGrid)
        {
            var cuttedFacetDictionaryA = RegisterFacetToCell(_dataA, out long cellRegistrationsA);
            var cuttedFacetDictionaryB = RegisterFacetToCell(_dataB, out long cellRegistrationsB);
            if (prof)
            {
                ProfileCellRegistrationsInsideOutside = cellRegistrationsA + cellRegistrationsB;
                ProfileInsideGridBuildMs = TicksToMs(System.Diagnostics.Stopwatch.GetTimestamp() - tInsideStart);
            }

            //Divide facets into internal and external
            GroupByContainment(cuttedFacetsA,cuttedFacetDictionaryB,meshB_AABB,_AinB,_AoutB);
            GroupByContainment(cuttedFacetsB,cuttedFacetDictionaryA,meshA_AABB,_BinA,_BoutA);
        }
        else
        {
            // All-search inside/outside (grid ablation): no grid is
            // built; every input facet of the other shape is tested.
            GroupByContainmentAllSearch(cuttedFacetsA,_dataB,meshB_AABB,_AinB,_AoutB);
            GroupByContainmentAllSearch(cuttedFacetsB,_dataA,meshA_AABB,_BinA,_BoutA);
        }
        if (prof)
        {
            ProfileInsideOutsideMs = TicksToMs(System.Diagnostics.Stopwatch.GetTimestamp() - tInsideStart);
            ProfileInsideExecMs = ProfileInsideOutsideMs - ProfileInsideGridBuildMs;
            ProfileTotalMs = TicksToMs(System.Diagnostics.Stopwatch.GetTimestamp() - tStart);
            // "other" is the residual; the sort step (0 when the flag
            // is off) is subtracted so it is not mixed into it. The
            // index-list string recording stays in the residual.
            ProfileOtherMs = ProfileTotalMs - ProfileBroadMs - ProfileSortMs
                - ProfileNarrowMs - ProfileTessellationMs - ProfileInsideOutsideMs;
        }
    }
    // ---- Working unit normals (2026-12-18) ----
    // Stored facet normals are never rewritten. At the start of
    // CutMeshes() each input facet is copied with a unit-length
    // working normal, and every distance test in the operation
    // (side classification in ArrengeMesh, the plane tests in
    // IsFacetCrossing / IsRayCrossingFacet, and the Quickhull
    // base normal derived from them) uses that copy, so EPS is a
    // length in all of them and scaling a stored normal by a
    // positive constant does not change the result. Output
    // facets carry the working (unit) normal; the source mesh's
    // stored normal is untouched. A zero or non-finite stored
    // normal is rejected here instead of silently producing a
    // wrong classification.
    //
    // Deliberately not corrected here (specification decisions,
    // not mechanical fixes):
    // - Parallel test in TryCulculateIntercention: with a unit
    //   normal the denominator is |d| cos(theta), so the EPS
    //   gate still mixes the edge/ray length with the angle.
    //   Making it a pure angle gate would change which
    //   near-parallel edges produce an intersection point at all.
    // - Determinant gate in IsRayCrossingFacet: det is the
    //   squared 3-volume of the facet edge vectors, i.e. it
    //   depends on the facet size, not on the normal length.
    //   Normalising it would change acceptance of
    //   near-degenerate facets.
    // - SAT separation (IsSeparatedOnAxes): the axis is not
    //   unit, but only the sign of the overlap is used, so the
    //   result does not depend on any length. Unchanged.
    // - Crossing sign aggregation (GroupByContainment*): only
    //   the sign of FacetNormal.x is used. Unchanged.
    private static double SquaredLength(Vector4 v) =>
        (double)v.x * v.x + (double)v.y * v.y + (double)v.z * v.z + (double)v.w * v.w;

    private static Vector4 UnitNormalOrThrow(Vector4 normal, string context)
    {
        double lenSq = SquaredLength(normal);
        if (!(lenSq > 0.0) || double.IsInfinity(lenSq))
            throw new InvalidOperationException(
                "Facet normal must be finite and non-zero (" + context + "): " + normal);
        double inv = 1.0 / Math.Sqrt(lenSq);
        return new Vector4((float)(normal.x * inv), (float)(normal.y * inv),
                           (float)(normal.z * inv), (float)(normal.w * inv));
    }

    private static FacetData4D[] WithUnitWorkingNormals(FacetData4D[] facets, string context)
    {
        var result = new FacetData4D[facets.Length];
        for (int i = 0; i < facets.Length; i++)
            result[i] = new FacetData4D(facets[i].FacetVert,
                UnitNormalOrThrow(facets[i].FacetNormal, context + " facet " + i));
        return result;
    }

    private List<Vector4> _sideP = new ();//A list of the vertices of the facet that are on one side of the cross section
    private List<Vector4> _sideN = new ();//A list of vertices on the side opposite side P
    private List<Vector4> _onPlane = new ();//Points on the cross section
    private List<FacetData4D> _currentMeshList = new ();//Facets being cut into pieces
    private List<FacetData4D> _nextMeshList = new ();//A list that temporarily stores facets immediately after cutting. Adds them to _currentMeshList each time the loop runs
    private void ArrengeMesh(FacetData4D mesh, Dictionary<FacetData4D, List<FacetData4D>> cuttedMeshesDictonary, HashSet<FacetData4D> cuttedMeshes)//Cutting the mesh
    {
        var cuttingPlanes = cuttedMeshesDictonary[mesh];
        _currentMeshList.Clear();
        _currentMeshList.Add(mesh);

        Vector4 meshNormal = mesh.FacetNormal;
        foreach (var cuttingPlane in cuttingPlanes)
        {
            _nextMeshList.Clear();
            foreach (var currentMesh in _currentMeshList)
            {
                //Since the test is performed on the new cut facet, a test must be performed again.
                if (!IsFacetCrossing(currentMesh, cuttingPlane, out List<Vector4> intersects))
                {
                    //If they do not intersect, just add them
                    _nextMeshList.Add(currentMesh);
                    continue;
                }

                _sideP.Clear();
                _sideN.Clear();
                _onPlane.Clear();
                //Check which side of the cut each vertex of the triangle is on
                foreach (var vertex in currentMesh.FacetVert)
                {
                    float dist = Vector4.Dot(vertex - cuttingPlane.FacetVert[0], cuttingPlane.FacetNormal);

                    if (dist > EPS)
                    {
                        _sideP.Add(vertex);
                    }
                    else if (dist < -EPS)
                    {
                        _sideN.Add(vertex);
                    }
                    else
                    {
                        // If a vertex is very close to the cutting plane, the vertex of that facet is considered to be a vertex on the cross section
                        _onPlane.Add(vertex);
                    }
                }

                //If the cross section touches an edge or vertex, add it to the list without cutting it.
                if (_onPlane.Count >= 3 || _sideP.Count == 0 || _sideN.Count == 0)
                {
                    _nextMeshList.Add(currentMesh);
                    continue;
                }
                //What to do if the cross section passes through more than one vertex and separates the facets
                if (_onPlane.Count >= 1)
                { 
                    var allPoints = new List<Vector4>();
                    allPoints.AddRange(intersects);
                    allPoints.AddRange(_onPlane);

                    // Again, remove duplicates globally
                    var uniqueKeys = new HashSet<Vector4Int>();
                    var finalIntersects = new List<Vector4>();
                    foreach(var p in allPoints)
                    {
                        var key = QuantizeVector4(p);
                        if (uniqueKeys.Add(key))
                        {
                            finalIntersects.Add(p);
                        }
                    }
                    intersects = finalIntersects;
                }

                //Divide tetrahedrons (trapezoids into multiple tetrahedrons)
                TessellateFacet(_sideP, intersects, meshNormal, _nextMeshList);
                TessellateFacet(_sideN, intersects, meshNormal, _nextMeshList);
            }
            var tempList = _currentMeshList;
            _currentMeshList = _nextMeshList;
            _nextMeshList = tempList;//Add the split facet to the next loop
        }

        foreach(var devidedMesh in _currentMeshList) cuttedMeshes.Add(devidedMesh);
    }
    
    //Grouping split facets
    private void GroupByContainment(HashSet<FacetData4D> cuttedMeshes, Dictionary<Vector4Int, List<(FacetData4D, AABB4D)>> meshDictionary,AABB4D aabb, HashSet<FacetData4D> XinY, HashSet<FacetData4D> XoutY)
    {
        //Intersection event, coordinates rounded to a tolerance and defined as an int key
        var crossEvents = new Dictionary<int, List<float>>();

        foreach (var cuttedMesh in cuttedMeshes)
        {
            crossEvents.Clear();
            var center = cuttedMesh.FacetCenter;
            var end = new Vector4(aabb.Max.x + 1.0f, center.y, center.z, center.w); //Increase the length of the lei by 1 for insurance purposes.
            var startCell = GetCellIndex(center);
            var endCell = GetCellIndex(end);

            //Check from the start cell to the end cell
            for (int x = startCell.x; x <= endCell.x; x++)
            {
                var currentCell = new Vector4Int(x, startCell.y, startCell.z, startCell.w);
                //Find the facets belonging to the current cell from the current cell
                if (meshDictionary.TryGetValue(currentCell, out var meshes))
                {
                    foreach (var mesh in meshes)
                    {
                        if (ProfileEnabled) ProfileRayFacetChecks++;
                        //If the ray crosses, register for the crossing event.
                        if (IsRayCrossingFacet(center, end, mesh.Item1, out Vector4 intersection))
                        {
                            var key = Mathf.RoundToInt(intersection.x * INV_EPS);

                            float normalX = mesh.Item1.FacetNormal.x;
                            //Very close intersections are treated as one event
                            if (!crossEvents.ContainsKey(key))
                            {
                                crossEvents[key] = new List<float>();
                            }
                            crossEvents[key].Add(normalX);
                        }
                    }
                }
            }

            //Determine whether it is a penetration case or a contact case based on the distribution of the sign of the inner product
            int finalIntersectionCount = 0;
            foreach (var pair in crossEvents)
            {
                var hits = pair.Value; 

                if (hits.Count == 1)
                {
                    finalIntersectionCount++;
                }
                else
                {
                    bool hasPositive = false;
                    bool hasNegative = false;
                    foreach (var normalX in hits)
                    {
                        if (normalX >= 0) hasPositive = true;
                        if (normalX < 0) hasNegative = true;
                    }

                    if (!(hasPositive && hasNegative))
                    {
                        finalIntersectionCount++;
                    }
                }
            }
            //If the number of crossings is even, it is outside, if it is odd, it is inside
            if (finalIntersectionCount % 2 == 0)
            {
                XoutY.Add(cuttedMesh);
            }
            else
            {
                XinY.Add(cuttedMesh);
            }
        }
    }
    
    
    // Inside/outside classification without the spatial grid (grid
    // ablation experiment): the ray from each cut facet center is
    // tested against every input facet of the other shape. The ray
    // test and the crossing-event aggregation are identical to
    // GroupByContainment; only candidate enumeration differs (all
    // facets, each once, instead of grid cells along the ray).
    private void GroupByContainmentAllSearch(HashSet<FacetData4D> cuttedMeshes, FacetData4D[] otherFacets, AABB4D aabb, HashSet<FacetData4D> XinY, HashSet<FacetData4D> XoutY)
    {
        var crossEvents = new Dictionary<int, List<float>>();

        foreach (var cuttedMesh in cuttedMeshes)
        {
            crossEvents.Clear();
            var center = cuttedMesh.FacetCenter;
            var end = new Vector4(aabb.Max.x + 1.0f, center.y, center.z, center.w);

            foreach (var mesh in otherFacets)
            {
                if (ProfileEnabled) ProfileRayFacetChecks++;
                if (IsRayCrossingFacet(center, end, mesh, out Vector4 intersection))
                {
                    var key = Mathf.RoundToInt(intersection.x * INV_EPS);

                    float normalX = mesh.FacetNormal.x;
                    if (!crossEvents.ContainsKey(key))
                    {
                        crossEvents[key] = new List<float>();
                    }
                    crossEvents[key].Add(normalX);
                }
            }

            int finalIntersectionCount = 0;
            foreach (var pair in crossEvents)
            {
                var hits = pair.Value;

                if (hits.Count == 1)
                {
                    finalIntersectionCount++;
                }
                else
                {
                    bool hasPositive = false;
                    bool hasNegative = false;
                    foreach (var normalX in hits)
                    {
                        if (normalX >= 0) hasPositive = true;
                        if (normalX < 0) hasNegative = true;
                    }

                    if (!(hasPositive && hasNegative))
                    {
                        finalIntersectionCount++;
                    }
                }
            }
            if (finalIntersectionCount % 2 == 0)
            {
                XoutY.Add(cuttedMesh);
            }
            else
            {
                XinY.Add(cuttedMesh);
            }
        }
    }

    private AABB4D BuildAABB(FacetData4D facet)
    {
        MaxMin(facet,facet.FacetVert[0],facet.FacetVert[0], out Vector4 max, out Vector4 min);
        return new AABB4D(max, min);
    }
    private void MaxMin(FacetData4D facet,Vector4 defaultMax,Vector4 defaultMin, out Vector4 max, out Vector4 min)
    {
        Vector4 Max = defaultMax;
        Vector4 Min = defaultMin;
        for (int j = 0; j < facet.FacetVert.Length; j++)
        {
            Max = Vector4.Max(Max, facet.FacetVert[j]);
            Min = Vector4.Min(Min, facet.FacetVert[j]);
        }
        max = Max;
        min = Min;
    }
    private bool AABBCheck(AABB4D a, AABB4D b)
    {
        // Checking for overlaps on each axis
        bool overlapX = a.Min.x <= b.Max.x && a.Max.x >= b.Min.x;
        bool overlapY = a.Min.y <= b.Max.y && a.Max.y >= b.Min.y;
        bool overlapZ = a.Min.z <= b.Max.z && a.Max.z >= b.Min.z;
        bool overlapW = a.Min.w <= b.Max.w && a.Max.w >= b.Min.w;

        // If they do not overlap on all four axes, they do not intersect.
        if (!overlapX || !overlapY || !overlapZ || !overlapW) return false;
        return true;
    }

    //Registering facets to spatial cells
    private Dictionary<Vector4Int,List<(FacetData4D,AABB4D)>> RegisterFacetToCell(FacetData4D[] facets, out long cellRegistrations)
    {
        cellRegistrations = 0;
        // Count the number of facets in each cell
        var cellCounts = new Dictionary<Vector4Int, int>();
        foreach (var facet in facets)
        {
            var aabb = BuildAABB(facet);
            Vector4Int maxCell = GetCellIndex(aabb.Max);
            Vector4Int minCell = GetCellIndex(aabb.Min);
            for (int x = minCell.x; x <= maxCell.x; x++)
            for (int y = minCell.y; y <= maxCell.y; y++)
            for (int z = minCell.z; z <= maxCell.z; z++)
            for (int w = minCell.w; w <= maxCell.w; w++)
            {
                var cellIndex = new Vector4Int(x, y, z, w);
                if (!cellCounts.ContainsKey(cellIndex))
                {
                    cellCounts[cellIndex] = 0;
                }
                cellCounts[cellIndex]++;
            }
        }

        if (ProfileEnabled)
            foreach (var pair in cellCounts) cellRegistrations += pair.Value;

        //Build dictionaries and lists with the correct capacity (to prevent GC)
        var facetDictionary = new Dictionary<Vector4Int, List<(FacetData4D, AABB4D)>>(cellCounts.Count);
        // Create a list with the correct capacity in advance based on the dictionary keys.
        foreach (var pair in cellCounts)
        {
            facetDictionary.Add(pair.Key, new List<(FacetData4D, AABB4D)>(pair.Value));
        }

        //Storing Facets
        foreach (var facet in facets)
        {
            var aabb = BuildAABB(facet);
            Vector4Int maxCell = GetCellIndex(aabb.Max);
            Vector4Int mimCell = GetCellIndex(aabb.Min);
            for (int x = mimCell.x; x <= maxCell.x; x++)
            for (int y = mimCell.y; y <= maxCell.y; y++)
            for (int z = mimCell.z; z <= maxCell.z; z++)
            for (int w = mimCell.w; w <= maxCell.w; w++)
            {
                var cellIndex = new Vector4Int(x, y, z, w);
                facetDictionary[cellIndex].Add((facet, aabb));
            }
        }
        return facetDictionary;
    }

    List<Vector4> _targetIntercects = new ();
    List<Vector4> _cutterIintercects = new ();
    //Determine if facets actually intersect
    private bool IsFacetCrossing(FacetData4D targetMesh,FacetData4D cutterMesh,out List<Vector4> intersects)
    {
        _targetIntercects.Clear();
        _cutterIintercects.Clear();
        CulculateEdgePoint(targetMesh, cutterMesh.FacetNormal, cutterMesh.FacetVert[0], _targetIntercects);
        CulculateEdgePoint(cutterMesh, targetMesh.FacetNormal, targetMesh.FacetVert[0], _cutterIintercects);
        intersects = _targetIntercects; 
        if (_targetIntercects.Count < 3 || _cutterIintercects.Count < 3) return false;
        Vector4 origin = _targetIntercects[0];
        Vector4 u = (_targetIntercects[1] - origin).normalized;
        Vector4 v = Vector4.zero;

        //------------------------------
        //SAT Algorithm
        //------------------------------
        for (int i = 2; i < _targetIntercects.Count; i++)
        {
            Vector4 tempVec = _targetIntercects[i] - origin;
            v = (tempVec - Vector4.Dot(tempVec, u) * u).normalized;
            if (v.sqrMagnitude > EPS) break;
        }
        if (v.sqrMagnitude < EPS) return false;
        List<Vector2> polyA_2D = new List<Vector2>(_targetIntercects.Count);
        foreach (var p4d in _targetIntercects)
        {
            Vector4 rel = p4d - origin;
            polyA_2D.Add(new Vector2(Vector4.Dot(rel, u), Vector4.Dot(rel, v)));
        }
        List<Vector2> polyB_2D = new List<Vector2>(_cutterIintercects.Count);
        foreach (var p4d in _cutterIintercects)
        {
            Vector4 rel = p4d - origin;
            polyB_2D.Add(new Vector2(Vector4.Dot(rel, u), Vector4.Dot(rel, v)));
        }
        if (DoPolygonsIntersect_SAT(polyA_2D, polyB_2D))
        {
            return true;
        }
        return false;
    }
    private bool DoPolygonsIntersect_SAT(List<Vector2> polyA, List<Vector2> polyB)
    {
        if (IsSeparatedOnAxes(polyA, polyB)) return false;
        if (IsSeparatedOnAxes(polyB, polyA)) return false;
        return true;
    }
    private bool IsSeparatedOnAxes(List<Vector2> poly1, List<Vector2> poly2)
    {
        // The intersection points are not in boundary order, so
        // consecutive points do not necessarily form a polygon
        // edge. Take candidate axes from every pair of points
        // instead; this includes the true boundary edges.
        for (int i = 0; i < poly1.Count; i++)
        {
            for (int j = i + 1; j < poly1.Count; j++)
            {
                Vector2 edge = poly1[j] - poly1[i];
                if (edge.sqrMagnitude < EPS) continue;
                Vector2 axis = new Vector2(-edge.y, edge.x);

                ProjectPolygonOntoAxis(axis, poly1, out float min1, out float max1);
                ProjectPolygonOntoAxis(axis, poly2, out float min2, out float max2);
                if (max1 < min2 || max2 < min1)
                {
                    return true;
                }
            }
        }
        return false;
    }
    private void ProjectPolygonOntoAxis(Vector2 axis, List<Vector2> polygon, out float min, out float max)
    {
        if (polygon.Count == 0)
        {
            min = 0;
            max = 0;
            return;
        }
        min = Vector2.Dot(polygon[0], axis);
        max = min;
        for (int i = 1; i < polygon.Count; i++)
        {
            float p = Vector2.Dot(polygon[i], axis);
            if (p < min) min = p;
            else if (p > max) max = p;
        }
    }

    List<Vector4> _intersects = new ();
    HashSet<Vector4Int> _uniqueKeys = new ();
    //Finding the intersection of a facet and an infinite plane
    private void CulculateEdgePoint(FacetData4D mesh,Vector4 planeNormal, Vector4 planePoint, List<Vector4> uniqueIntersects)
    {
        _intersects.Clear();
        Vector4 p0 = mesh.FacetVert[0];
        Vector4 p1 = mesh.FacetVert[1];
        Vector4 p2 = mesh.FacetVert[2];
        Vector4 p3 = mesh.FacetVert[3];
        if (TryCulculateIntercention(p0, p1, planeNormal, planePoint, out Vector4 intersection0)) _intersects.Add(intersection0);
        if (TryCulculateIntercention(p0, p2, planeNormal, planePoint, out Vector4 intersection1)) _intersects.Add(intersection1);
        if (TryCulculateIntercention(p0, p3, planeNormal, planePoint, out Vector4 intersection2)) _intersects.Add(intersection2);
        if (TryCulculateIntercention(p1, p2, planeNormal, planePoint, out Vector4 intersection3)) _intersects.Add(intersection3);
        if (TryCulculateIntercention(p1, p3, planeNormal, planePoint, out Vector4 intersection4)) _intersects.Add(intersection4);
        if (TryCulculateIntercention(p2, p3, planeNormal, planePoint, out Vector4 intersection5)) _intersects.Add(intersection5);
        if (_intersects.Count > 0)
        {
            _uniqueKeys.Clear();
            foreach (var p in _intersects)
            {
                var key = QuantizeVector4(p);
                if (_uniqueKeys.Add(key)) uniqueIntersects.Add(p); // Add original coordinates only if key is unique
            }
        }
    }

    //Finding the intersection of an infinite plane and a line
    private bool TryCulculateIntercention(Vector4 start,Vector4 end, Vector4 planeNormal, Vector4 planePoint,out Vector4 intersection)
    { 
        intersection = Vector4.zero;
        Vector4 d = end - start;
        float denominator = Vector4.Dot(planeNormal, d);

        if (Mathf.Abs(denominator) < EPS) return false;
        float t = Vector4.Dot(planeNormal, planePoint - start) / denominator;

        if (t < 0f || t > 1f) return false; // Exclude outside the line
        intersection = start + t * d;
        return true;
    }

    List<Vector4> _inputVertices = new ();
    //Cut the facet with an infinite plane and divide it into simplex parts.
    //Every case goes through the same local convex-hull subdivision
    //over the intersection points together with the side vertices:
    //no intersection point is dropped, however many there are (five
    //or more can occur when vertices lie within EPS of the cutting
    //plane), and the one-side-vertex / three-intersection case is
    //not output directly, so it gets the same initial-simplex
    //selection (first four points, alternative search only when
    //they are degenerate, no output when none is found) as every
    //other case. The first four input points keep their previous
    //order (three intersections, then the first side vertex), and
    //the remaining points follow as the rest of the intersections
    //then the rest of the side vertices, so inputs with at most
    //four intersections reach GenerateConvex unchanged.
    private void TessellateFacet(List<Vector4> simplexVerts, List<Vector4> intersects, Vector4 meshNormal, List<FacetData4D> nextMeshList)
    {
        _inputVertices.Clear();
        _inputVertices.Add(intersects[0]);
        _inputVertices.Add(intersects[1]);
        _inputVertices.Add(intersects[2]);
        _inputVertices.Add(simplexVerts[0]);
        for (int i = 3; i < intersects.Count; i++) _inputVertices.Add(intersects[i]);
        for (int i = 1; i < simplexVerts.Count; i++) _inputVertices.Add(simplexVerts[i]);

        GenerateConvex(_inputVertices.ToArray(),meshNormal, nextMeshList);
    }

    private bool IsRayCrossingFacet(Vector4 rayStart, Vector4 rayEnd, FacetData4D facet, out Vector4 intersection)
    {
        intersection = Vector4.zero;
        //Find the intersection of a ray with an infinite plane parallel to the facet
        if (!TryCulculateIntercention(rayStart, rayEnd, facet.FacetNormal, facet.FacetVert[0], out Vector4 p)) return false;
        
        //Determine whether an intersection is inside or outside using varicentric coordinates
        Vector4 v0 = facet.FacetVert[1] - facet.FacetVert[0];
        Vector4 v1 = facet.FacetVert[2] - facet.FacetVert[0];
        Vector4 v2 = facet.FacetVert[3] - facet.FacetVert[0];
        Vector4 v3 = p - facet.FacetVert[0];

        float dot00 = Vector4.Dot(v0, v0);
        float dot01 = Vector4.Dot(v0, v1);
        float dot02 = Vector4.Dot(v0, v2);
        float dot11 = Vector4.Dot(v1, v1);
        float dot12 = Vector4.Dot(v1, v2);
        float dot22 = Vector4.Dot(v2, v2);
        
        float dot30 = Vector4.Dot(v3, v0);
        float dot31 = Vector4.Dot(v3, v1);
        float dot32 = Vector4.Dot(v3, v2);
        // Calculate the denominator of a determinant
        float det = dot00 * (dot11 * dot22 - dot12 * dot12) -
                    dot01 * (dot01 * dot22 - dot12 * dot02) +
                    dot02 * (dot01 * dot12 - dot11 * dot02);

        // If det is very small, it is considered as no intersection.
        if (Mathf.Abs(det) < EPS) return false;
        float invDenom = 1.0f / det;
        // caluculate u
        float detU = dot30 * (dot11 * dot22 - dot12 * dot12) -
                     dot31 * (dot01 * dot22 - dot02 * dot12) +
                     dot32 * (dot01 * dot12 - dot02 * dot11);
        float u = detU * invDenom;
        // calculate v
        float detV = dot00 * (dot31 * dot22 - dot32 * dot12) -
                     dot01 * (dot30 * dot22 - dot32 * dot02) +
                     dot02 * (dot30 * dot12 - dot31 * dot02);
        float v = detV * invDenom;
        // caluculate w
        float detW = dot00 * (dot11 * dot32 - dot12 * dot31) -
                     dot01 * (dot01 * dot32 - dot12 * dot30) +
                     dot02 * (dot01 * dot31 - dot11 * dot30);
        float w = detW * invDenom;

        intersection = p;

        return (u >= -1e-4f) && (v >= -1e-4f) && (w >= -1e-4f) && (u + v + w <= 1.0f+1e-4f);
    }

    //Get spatial cell index from coordinates
    private Vector4Int GetCellIndex(Vector4 P)
    {
        int x = (int)Math.Floor(P.x * INV_CELLSIZE);
        int y = (int)Math.Floor(P.y * INV_CELLSIZE);
        int z = (int)Math.Floor(P.z * INV_CELLSIZE);
        int w = (int)Math.Floor(P.w * INV_CELLSIZE);

        return new Vector4Int(x, y, z, w);
    }
    private Vector4Int QuantizeVector4(Vector4 vertex)
    {
        // Scale the coordinates by the inverse error (INV_EPS) and round to integers
        return new Vector4Int(
            Mathf.RoundToInt(vertex.x * INV_EPS),
            Mathf.RoundToInt(vertex.y * INV_EPS),
            Mathf.RoundToInt(vertex.z * INV_EPS),
            Mathf.RoundToInt(vertex.w * INV_EPS)
        );
    }



   　//------------------------------
    // Quickhull-based re-tessellation
    //------------------------------
    private Vector4[] _vertices; // Input vertices
    private Vector4 _baseNormal;//The normal of the facet being split
    private Dictionary<BooleanFacetIdx4D, BooleanFacetInfo4D> _activeFacets = new();//The set of currently surfaced facets that should be processed next
    private HashSet<int> _remainingPointIndices = new();//remaining Points
    private List<BooleanSimplex4D> _simplexList = new();//Stores the simplex generated as it grows
    private Vector4 _initialCentroid;//Center of gravity of the initial simplex
    public void GenerateConvex(Vector4[] inputVertices, Vector4 inputNormal, List<FacetData4D> nextMeshList)
    {
        //Initialization
        _vertices = inputVertices;
        // Working unit normal; the caller's normal is not
        // modified. Output facets carry this unit normal.
        _baseNormal = UnitNormalOrThrow(inputNormal, "GenerateConvex input normal");
        QuickhullGenerateConvexCount++;
        _activeFacets.Clear();
        _remainingPointIndices.Clear();
        _simplexList.Clear();

        if (!TrySelectInitialSimplex(inputVertices, out BooleanSimplex4D initialSimplex))
        {
            // All points lie in a lower-dimensional affine
            // subspace within EPS: the piece has no 3-volume in
            // the facet hyperplane, so no (invalid) simplex is
            // output for it. No per-failure log: this is on the
            // measured path and failures can be numerous. The
            // counter is the record.
            QuickhullInitialSimplexFailureCount++;
            return;
        }
        _simplexList.Add(initialSimplex);
        InitializeActiveFaces(initialSimplex);

        for (int i = 0; i < inputVertices.Length; i++) _remainingPointIndices.Add(i);//Add all indices to the remaining points list
        _remainingPointIndices.Remove(initialSimplex.V0);
        _remainingPointIndices.Remove(initialSimplex.V1);
        _remainingPointIndices.Remove(initialSimplex.V2);
        _remainingPointIndices.Remove(initialSimplex.V3);//Remove points belonging to the first simplex from the remaining points list

        _initialCentroid = (inputVertices[initialSimplex.V0] + inputVertices[initialSimplex.V1]
            + inputVertices[initialSimplex.V2] + inputVertices[initialSimplex.V3]) * 0.25f;

        while (_activeFacets.Count > 0)
        {
            BooleanFacetInfo4D currentFacet = _activeFacets.Values.First();//Extracting a facet from a dictionary
            var validPoint = FindValidPoint(currentFacet);
            if (validPoint != -1) {
                _remainingPointIndices.Remove(validPoint); //The vertex has been confirmed, so remove it from the processing vertex list
                ProcessPoint(validPoint);//Now that we have found the exterior point, we expand the convex hull
            } 
            else 
            {
                _activeFacets.Remove(currentFacet.FacetIdx);//It no longer needs to be processed, so it is removed from the set of facets to be processed next
            }
        }
        foreach (var simplex in _simplexList)
        {
            FacetData4D facetData = new(new Vector4[] { _vertices[simplex.V0], _vertices[simplex.V1], _vertices[simplex.V2], _vertices[simplex.V3] },_baseNormal);
            nextMeshList.Add(facetData);
        }
    }

    // Initial simplex selection (2026-12-18). The first four
    // points are used exactly as before when they are affinely
    // independent with each sequential height above EPS (a
    // length): |p1-p0|, the distance of p2 from the line p0p1,
    // and the distance of p3 from the plane p0p1p2. Only when
    // that fails is an alternative searched: starting from the
    // first point, repeatedly add the point farthest from the
    // affine hull of the points selected so far (ties: lowest
    // index), requiring the same EPS height at each step, until
    // four points are selected. Coordinates stay in 4D
    // throughout; the points lie in the facet hyperplane, so
    // four independent points form a tetrahedron there. Returns
    // false when no such four points exist.
    private static bool TrySelectInitialSimplex(Vector4[] points, out BooleanSimplex4D simplex)
    {
        simplex = default;
        if (points == null || points.Length < 4) return false;
        if (IsSufficientSimplex(points[0], points[1], points[2], points[3]))
        {
            simplex = new BooleanSimplex4D(0, 1, 2, 3);
            return true;
        }

        QuickhullInitialSimplexFallbackCount++;
        var selected = new List<int> { 0 };
        var basis = new List<Vector4>();//Orthonormal directions of the selected points' affine hull
        while (selected.Count < 4)
        {
            int bestIndex = -1;
            double bestDistSq = (double)EPS * EPS;//Require height > EPS
            for (int i = 0; i < points.Length; i++)
            {
                if (selected.Contains(i)) continue;
                double distSq = SquaredDistanceToAffineHull(points[i], points[selected[0]], basis);
                if (distSq > bestDistSq)
                {
                    bestDistSq = distSq;
                    bestIndex = i;
                }
            }
            if (bestIndex < 0) return false;

            Vector4 residual = points[bestIndex] - points[selected[0]];
            foreach (var b in basis) residual -= Vector4.Dot(residual, b) * b;
            double residualLenSq = SquaredLength(residual);
            if (!(residualLenSq > (double)EPS * EPS) || double.IsInfinity(residualLenSq))
                return false;
            basis.Add(residual / (float)Math.Sqrt(residualLenSq));
            selected.Add(bestIndex);
        }
        simplex = new BooleanSimplex4D(selected[0], selected[1], selected[2], selected[3]);
        return true;
    }

    private static double SquaredDistanceToAffineHull(Vector4 point, Vector4 origin, List<Vector4> orthonormalBasis)
    {
        Vector4 rel = point - origin;
        double distSq = SquaredLength(rel);
        foreach (var b in orthonormalBasis)
        {
            double d = Vector4.Dot(rel, b);
            distSq -= d * d;
        }
        return distSq;
    }

    // Affine independence with numerical margin: each sequential
    // height (edge length, triangle height, tetrahedron height)
    // must exceed EPS. Non-finite coordinates fail the test.
    private static bool IsSufficientSimplex(Vector4 p0, Vector4 p1, Vector4 p2, Vector4 p3)
    {
        double epsSq = (double)EPS * EPS;

        Vector4 e1 = p1 - p0;
        double len1Sq = SquaredLength(e1);
        if (!(len1Sq > epsSq)) return false;
        Vector4 u1 = e1 / (float)Math.Sqrt(len1Sq);

        Vector4 rel2 = p2 - p0;
        Vector4 residual2 = rel2 - Vector4.Dot(rel2, u1) * u1;
        double h2Sq = SquaredLength(residual2);
        if (!(h2Sq > epsSq)) return false;
        Vector4 u2 = residual2 / (float)Math.Sqrt(h2Sq);

        Vector4 rel3 = p3 - p0;
        Vector4 residual3 = rel3 - Vector4.Dot(rel3, u1) * u1 - Vector4.Dot(rel3, u2) * u2;
        return SquaredLength(residual3) > epsSq;
    }

    private Dictionary<BooleanFacetIdx4D, BooleanFacetInfo4D> _visibleFaces = new ();//Facets visible from the new vertex
    HashSet<BooleanRidgeIdx4D> _horizonRidges = new ();//Boundary Ridge
    private BooleanRidgeIdx4D[] _facetRidges = new BooleanRidgeIdx4D[3];//Facet Ridges
    private void InitializeActiveFaces(BooleanSimplex4D simplexIndices)
    {
        //Define all facets and their information from the vertex information of a single unit
        int i0 = simplexIndices.V0, i1 = simplexIndices.V1, i2 = simplexIndices.V2, i3 = simplexIndices.V3;
        _activeFacets.Add(new BooleanFacetIdx4D(i1,i2,i3),CulFaceInfo(new BooleanFacetIdx4D(i1,i2,i3), _vertices[i0]));
        _activeFacets.Add(new BooleanFacetIdx4D(i0,i2,i3),CulFaceInfo(new BooleanFacetIdx4D(i0,i2,i3), _vertices[i1]));
        _activeFacets.Add(new BooleanFacetIdx4D(i0,i1,i3),CulFaceInfo(new BooleanFacetIdx4D(i0,i1,i3), _vertices[i2]));
        _activeFacets.Add(new BooleanFacetIdx4D(i0,i1,i2),CulFaceInfo(new BooleanFacetIdx4D(i0,i1,i2), _vertices[i3]));
    }
    private BooleanFacetInfo4D CulFaceInfo(BooleanFacetIdx4D faceVerts, Vector4 baseCenter)
    { 
        //Calculate facet information from facets belonging to a simplex and their backside points
        Vector4 v0 = _vertices[faceVerts.V0];
        Vector4 v1 = _vertices[faceVerts.V1];
        Vector4 v2 = _vertices[faceVerts.V2];
        Vector4 center = (v0 + v1 + v2) * 0.3333333f;
        Vector4 normal = GA4D.Cross4D(v1 - v0, v2 - v0, _baseNormal);
        // The visibility tests (FindValidPoint / FindVisibleFaces)
        // compare Dot(normal, displacement) with EPS, so the face
        // normal must be unit length for EPS to be a distance.
        // The raw cross product has magnitude 2 * (triangle area)
        // with the unit base normal, which made the effective
        // threshold area-dependent. A zero normal means a
        // degenerate (zero-area) face triangle: it is kept zero,
        // so the face is never reported visible, exactly as
        // before. A non-finite normal is an error.
        double lenSq = SquaredLength(normal);
        if (double.IsNaN(lenSq) || double.IsInfinity(lenSq))
            throw new InvalidOperationException("Quickhull face normal is not finite: " + normal);
        if (lenSq > 0.0)
        {
            double inv = 1.0 / Math.Sqrt(lenSq);
            normal = new Vector4((float)(normal.x * inv), (float)(normal.y * inv),
                                 (float)(normal.z * inv), (float)(normal.w * inv));
        }
        if (Vector4.Dot(normal, center - baseCenter) < 0) normal = -normal;
        return new BooleanFacetInfo4D(faceVerts, normal, center);
    }
    private int FindValidPoint(BooleanFacetInfo4D face)
    {
        int validPointIdx = -1;//Set the impossible index first
        foreach (int remainingPoint in _remainingPointIndices)//Run it for the number of vertices
        {
            var dir = _vertices[remainingPoint] - face.FacetCenter;
            if (Vector4.Dot(dir, face.FacetNormal) > EPS) validPointIdx = remainingPoint;
        }
        return validPointIdx;
    }
    private void ProcessPoint(int newPointIndex)
    {
        var visibleFaces = FindVisibleFaces(newPointIndex);//Identify the facets visible from the new vertex
        BuildNewActiveFaces(newPointIndex,visibleFaces);//Create a simplex with the new vertex and visible facets and update activeFacets
    }
    private Dictionary<BooleanFacetIdx4D, BooleanFacetInfo4D> FindVisibleFaces(int newPointIndex)
    {
        _visibleFaces.Clear();
        Vector4 newPoint = _vertices[newPointIndex];

        foreach (var face in _activeFacets.Values)
        {
            Vector4 fromFaceToPoint = face.FacetCenter - newPoint;
            //If the dot product of the vector from the new point to the centroid of a facet and the normal to that facet is negative, then it is visible
            if (Vector4.Dot(face.FacetNormal, fromFaceToPoint) < -EPS)
            {
                _visibleFaces.Add(face.FacetIdx, face);//Add Visible Facets
            }
        }
        return _visibleFaces;
    }
    private void BuildNewActiveFaces(int newPointIndex,Dictionary<BooleanFacetIdx4D, BooleanFacetInfo4D> visibleFacets)
    {
        foreach (var facet in visibleFacets.Values)
        {
            //Create a simplex that connects the visible facets to the new vertices
            BooleanFacetIdx4D BooleanFacetIdx4D = facet.FacetIdx;
            _simplexList.Add(new BooleanSimplex4D(newPointIndex, BooleanFacetIdx4D.V0, BooleanFacetIdx4D.V1, BooleanFacetIdx4D.V2));
        }
        var horizonRidges = FindHorizonRidges(visibleFacets);//Identifying ridges at visible facet boundaries
        foreach (var ridge in horizonRidges)
        {
            BooleanFacetIdx4D BooleanFacetIdx4D = new(ridge.V0, ridge.V1, newPointIndex);
            var facet = CulFaceInfo(BooleanFacetIdx4D, _initialCentroid);//Build the outer facet by connecting the boundary ridge and the new point
            _activeFacets[facet.FacetIdx] = facet;
        }
        foreach (var key in visibleFacets.Keys)
        { 
            _activeFacets.Remove(key);//All visible facets were made into individual units and were no longer visible, so they were deleted
        }
    }
    private HashSet<BooleanRidgeIdx4D> FindHorizonRidges(Dictionary<BooleanFacetIdx4D, BooleanFacetInfo4D> visibleFacets)
    {
        _horizonRidges.Clear();
        foreach (var facet in visibleFacets.Values)//Loop through visible facets
        {
            _facetRidges[0] = new BooleanRidgeIdx4D(facet.FacetIdx.V0, facet.FacetIdx.V1);
            _facetRidges[1] = new BooleanRidgeIdx4D(facet.FacetIdx.V0, facet.FacetIdx.V2);
            _facetRidges[2] = new BooleanRidgeIdx4D(facet.FacetIdx.V1, facet.FacetIdx.V2);

            foreach (var ridge in _facetRidges)//Extract only those that appear only once
            {
                if (!_horizonRidges.Add(ridge))
                {
                    _horizonRidges.Remove(ridge);
                }
            }
        }
        return _horizonRidges;
    }



    // Save the result in the Plex JSON form that
    // Assets/Mesh Data/JSON to ScriptableObject reads. The file name
    // carries the dimension so a 4D result cannot be mistaken for a
    // 3D one (or for a previous run of the other dimension), and an
    // empty result is written as an explicit empty mesh instead of
    // leaving a previous file in place. Numbering is the face-slot
    // numbering of BooleanResult: no approximate vertex merging.
    private void SaveResultsToJSON(List<FacetData4D> mixedMeshes, string operationName)
    {
        string fileName = $"ResultMesh4D_{operationName}.json";
        string path = Path.Combine(Application.dataPath, fileName);
        try
        {
            File.WriteAllText(path, BooleanResult.ToPlexJson4D(mixedMeshes));
            Debug.Log(
                $"Saved {operationName} result ({mixedMeshes.Count} facets) to: {path}");
        }
        catch (System.Exception e)
        {
            Debug.LogError($"Failed to save JSON for {operationName}: {e.Message}");
        }
    }

}