using Geometry3D;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;

//Perform 3D Boolean operations
public class BooleanManager3D : MonoBehaviour
{
    //Variables for retrieving data from the drawing method
    public RenderMesh3D MesheA;
    public RenderMesh3D MesheB;

    //Variables for retrieving data from the drawing method
    private FacetData3D[] _dataA;
    private FacetData3D[] _dataB;

    //Tolerance and its reciprocal
    const float EPS = 1e-6f;
    const float INV_EPS = 10000f;

    //The size of the space division cell and its reciprocal
    public float CELLSIZE = 0.2f;
    private float invCellSize;

    // ---- Grid ablation experiment hooks (3D; defaults = mode D) ----
    // Standard implementation since 2026-12-18 is mode D: broad
    // all-pairs + AABB, inside/outside all-search, candidate order
    // unified. Grid paths are kept for ablation reproduction only.
    // UseGrid=false replaces only broad-phase candidate generation
    // with all-pairs enumeration plus the same AABB test.
    // UseInsideOutsideGrid=false skips inside/outside grid
    // registration and tests the ray against every input facet of
    // the other shape (same ray test and aggregation).
    // SortCandidatePairs=true unifies candidate-pair order by input
    // facet indices in all modes. ProfileEnabled records per-stage
    // times and counts into the static fields below; timestamps are
    // taken only at stage boundaries. Intersection, re-subdivision,
    // ray test, quantization and tolerances are unchanged.
    public static bool ProfileEnabled = false;
    public static bool UseGrid = false;
    public static bool UseInsideOutsideGrid = false;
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
    public static double ProfileBroadGridBuildMs;
    public static double ProfileBroadExtractMs;
    public static double ProfileInsideGridBuildMs;
    public static double ProfileInsideExecMs;
    public static long ProfileRayFacetChecks;
    static double TicksToMs(long ticks) =>
        ticks * 1000.0 / System.Diagnostics.Stopwatch.Frequency;

    private HashSet<FacetData3D> _AinB = new();//Facets of A that are inside the mesh of B
    private HashSet<FacetData3D> _AoutB = new();//Facets of A that lie outside the mesh of B
    private HashSet<FacetData3D> _BinA = new();//Facets of B that are inside the mesh of A
    private HashSet<FacetData3D> _BoutA = new();//Facets of B that lie outside the mesh of A

    //Calculate the union
    [ContextMenu("Run UnionBoolean")]
    private void UnionBoolean()
    {
        CutMeshes();
        SaveResultsToJSON(
            BooleanResult.Select3D(_AinB, _AoutB, _BinA, _BoutA, "Union"),
            "Union");
    }

    //Calculate the intersection
    [ContextMenu("Run IntersectionBoolean")]
    private void IntersectionBoolean()
    {
        CutMeshes();
        SaveResultsToJSON(
            BooleanResult.Select3D(
                _AinB, _AoutB, _BinA, _BoutA, "Intersection"),
            "Intersection");
    }

    //Calculate the set difference
    [ContextMenu("Run Difference (B - A)")]
    private void DifferenceBoolean()
    {
        CutMeshes();
        SaveResultsToJSON(
            BooleanResult.Select3D(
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
        invCellSize = 1 / CELLSIZE;
        _AinB.Clear();
        _AoutB.Clear();
        _BinA.Clear();
        _BoutA.Clear();

        // Working copies with unit facet normals. The stored normals
        // (Plex / MeshData3D, passed through GetBooleanMeshData) are
        // not modified; only these per-operation copies are normalized,
        // so every tolerance below that multiplies a normal (side
        // classification in ArrengeMesh, the denominator gate in
        // TryCulculateIntercention used by both the hyperplane
        // intersection and the ray test) is a true signed distance /
        // direction cosine times the other vector's length, independent
        // of the stored normal length. Sub-facets inherit the unit
        // normal, so output facets also carry unit normals.
        _dataA = WithUnitNormals(MesheA.GetBooleanMeshData(), "A");
        _dataB = WithUnitNormals(MesheB.GetBooleanMeshData(), "B");

        var currentAMax = _dataA[0].FacetVert[0];
        var currentAMin = _dataA[0].FacetVert[0];
        foreach (var data in _dataA)
        {
            MaxMin(data, currentAMax, currentAMin, out Vector3 max, out Vector3 min);
            currentAMax = max;
            currentAMin = min;
        }
        var meshA_AABB = new AABB3D(currentAMax, currentAMin);

        var currentBMax = _dataB[0].FacetVert[0];
        var currentBMin = _dataB[0].FacetVert[0];
        foreach (var data in _dataB)
        {
            MaxMin(data, currentBMax, currentBMin, out Vector3 max, out Vector3 min);
            currentBMax = max;
            currentBMin = min;
        }
        var meshB_AABB = new AABB3D(currentBMax, currentBMin);

        if (prof)
        {
            ProfileInputFacetsA = _dataA.Length;
            ProfileInputFacetsB = _dataB.Length;
            ProfileAllPairs = (long)_dataA.Length * _dataB.Length;
        }
        long tBroadStart = prof ? System.Diagnostics.Stopwatch.GetTimestamp() : 0;
        var filteredPairs = new HashSet<(FacetData3D facetA, FacetData3D facetB)>();//Pairs filtered by AABB (HashSet that prevents duplicates)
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
                AABB3D aabbA = BuildAABB(facetA);
                Vector3Int maxCell = GetCellIndex(aabbA.Max);
                Vector3Int mimCell = GetCellIndex(aabbA.Min);
                for (int x = mimCell.x; x <= maxCell.x; x++)
                for (int y = mimCell.y; y <= maxCell.y; y++)
                for (int z = mimCell.z; z <= maxCell.z; z++)
                {
                    Vector3Int cellIndex = new Vector3Int(x, y, z);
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
            var aabbsB = new AABB3D[_dataB.Length];
            for (int i = 0; i < _dataB.Length; i++) aabbsB[i] = BuildAABB(_dataB[i]);
            foreach (var facetA in _dataA)
            {
                AABB3D aabbA = BuildAABB(facetA);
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

        // Candidate-order unification (ablation experiment). With the
        // flag off, the narrow phase iterates filteredPairs in its
        // existing HashSet order.
        IEnumerable<(FacetData3D facetA, FacetData3D facetB)> candidatePairs = filteredPairs;
        Dictionary<FacetData3D, int> indexA = null;
        Dictionary<FacetData3D, int> indexB = null;
        List<(int a, int b)> sortedCandidateIndices = null;
        if (SortCandidatePairs)
        {
            long tSortStart = System.Diagnostics.Stopwatch.GetTimestamp();
            indexA = new Dictionary<FacetData3D, int>(_dataA.Length);
            for (int i = 0; i < _dataA.Length; i++) indexA[_dataA[i]] = i;
            indexB = new Dictionary<FacetData3D, int>(_dataB.Length);
            for (int i = 0; i < _dataB.Length; i++) indexB[_dataB[i]] = i;
            var sortedPairs = new List<(FacetData3D facetA, FacetData3D facetB)>(filteredPairs);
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

        var cuttedFacetsA = new HashSet<FacetData3D>(_dataA);//The final chopped facet of Mesh A (Facet A)
        var cuttedFacetsB = new HashSet<FacetData3D>(_dataB);//The final chopped facet of Mesh B (Facet B)
        var cuttedFacetsDictonaryA = new Dictionary<FacetData3D, List<FacetData3D>>();//A dictionary of facet B that slices facet A
        var cuttedFacetsDictonaryB = new Dictionary<FacetData3D, List<FacetData3D>>();//Dictionary of facet A chopping facet B
        var crossedFacetsA = new List<FacetData3D>();//Facet A actually intersects with facet B
        var crossedFacetsB = new List<FacetData3D>();//Facet B actually intersects with facet A

        //Actual intersection or filtering
        long tNarrowStart = prof ? System.Diagnostics.Stopwatch.GetTimestamp() : 0;
        foreach (var pair in candidatePairs)
        {
            FacetData3D facetA = pair.facetA;
            FacetData3D facetB = pair.facetB;

            //Do they actually intersect
            if (IsFacetCrossing(facetA,facetB,out List<Vector3> intercects))
            {
                if (prof) ProfileCrossedPairs++;
                //If facetA is not registered, create a new key
                if (!cuttedFacetsDictonaryA.ContainsKey(facetA))
                {
                    cuttedFacetsDictonaryA[facetA] = new List<FacetData3D>();
                    cuttedFacetsA.Remove(facetA);//It will be chopped up so delete it now (I'll add the chopped up version later)
                    crossedFacetsA.Add(facetA); 
                }

                //If facetB is not registered, create a new key
                if (!cuttedFacetsDictonaryB.ContainsKey(facetB))
                {
                    cuttedFacetsDictonaryB[facetB] = new List<FacetData3D>();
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
        foreach (var facetA in crossedFacetsA) ArrengeMesh(facetA, cuttedFacetsDictonaryA, cuttedFacetsA);
        foreach (var facetB in crossedFacetsB) ArrengeMesh(facetB, cuttedFacetsDictonaryB, cuttedFacetsB);
        if (prof)
        {
            ProfileTessellationMs = TicksToMs(System.Diagnostics.Stopwatch.GetTimestamp() - tTessStart);
            ProfileRetessellatedA = cuttedFacetsA.Count;
            ProfileRetessellatedB = cuttedFacetsB.Count;
            ProfileInsideOutsideTargets = (long)cuttedFacetsA.Count + cuttedFacetsB.Count;
        }

        long tInsideStart = prof ? System.Diagnostics.Stopwatch.GetTimestamp() : 0;
        if (UseInsideOutsideGrid)
        {
            //Registering the input facets to the spatial cells for inside/outside determination
            var cuttedFacetDictionaryA = RegisterFacetToCell(_dataA, out long cellRegistrationsA);
            var cuttedFacetDictionaryB = RegisterFacetToCell(_dataB, out long cellRegistrationsB);
            if (prof)
            {
                ProfileCellRegistrationsInsideOutside = cellRegistrationsA + cellRegistrationsB;
                ProfileInsideGridBuildMs = TicksToMs(System.Diagnostics.Stopwatch.GetTimestamp() - tInsideStart);
            }

            //Divide facets into internal and external
            GroupByContainment(cuttedFacetsA, cuttedFacetDictionaryB,meshB_AABB, _AinB, _AoutB);
            GroupByContainment(cuttedFacetsB, cuttedFacetDictionaryA,meshA_AABB, _BinA, _BoutA);
        }
        else
        {
            // All-search inside/outside (grid ablation): no grid is
            // built; every input facet of the other shape is tested.
            GroupByContainmentAllSearch(cuttedFacetsA, _dataB, meshB_AABB, _AinB, _AoutB);
            GroupByContainmentAllSearch(cuttedFacetsB, _dataA, meshA_AABB, _BinA, _BoutA);
        }
        if (prof)
        {
            ProfileInsideOutsideMs = TicksToMs(System.Diagnostics.Stopwatch.GetTimestamp() - tInsideStart);
            ProfileInsideExecMs = ProfileInsideOutsideMs - ProfileInsideGridBuildMs;
            ProfileTotalMs = TicksToMs(System.Diagnostics.Stopwatch.GetTimestamp() - tStart);
            ProfileOtherMs = ProfileTotalMs - ProfileBroadMs - ProfileSortMs
                - ProfileNarrowMs - ProfileTessellationMs - ProfileInsideOutsideMs;
        }
    }

    // Copy of the input facets with each facet normal scaled to unit
    // length. Vertex arrays are shared (never mutated here); the
    // input facets and their stored normals are left unchanged.
    // A zero or non-finite normal has no direction, so it is an
    // explicit failure instead of a silent zero direction.
    private static FacetData3D[] WithUnitNormals(FacetData3D[] data, string label)
    {
        var result = new FacetData3D[data.Length];
        for (int i = 0; i < data.Length; i++)
            result[i] = new FacetData3D(data[i].FacetVert,
                UnitNormal(data[i].FacetNormal, label, i));
        return result;
    }

    private static Vector3 UnitNormal(Vector3 normal, string label, int facetIndex)
    {
        // Scale by the largest component first so that very large or
        // very small (but finite, nonzero) normals neither overflow
        // nor underflow when squared.
        float m = Mathf.Max(Mathf.Abs(normal.x),
                    Mathf.Max(Mathf.Abs(normal.y), Mathf.Abs(normal.z)));
        if (!(m > 0f) || float.IsInfinity(m))
            throw new InvalidOperationException(
                $"BooleanManager3D: facet normal of mesh {label} facet {facetIndex} " +
                $"is zero or non-finite ({normal.x}, {normal.y}, {normal.z}); " +
                "a unit working normal cannot be formed.");
        // Normalize in double so the unit direction does not depend
        // on the stored length beyond the float rounding already in
        // the stored components.
        double sx = normal.x / (double)m;
        double sy = normal.y / (double)m;
        double sz = normal.z / (double)m;
        double invLen = 1.0 / Math.Sqrt(sx * sx + sy * sy + sz * sz);
        return new Vector3((float)(sx * invLen), (float)(sy * invLen),
                           (float)(sz * invLen));
    }

    private List<Vector3> _sideP = new ();//A list of the vertices of the facet that are on one side of the cross section
    private List<Vector3> _sideN = new ();//A list of vertices on the side opposite side P
    private List<Vector3> _onPlane = new ();//Points on the cross section
    private List<FacetData3D> _currentMeshList = new ();//Facets being cut into pieces
    private List<FacetData3D> _nextMeshList = new ();//A list that temporarily stores facets immediately after cutting. Adds them to _currentMeshList each time the loop runs
    private void ArrengeMesh(FacetData3D mesh, Dictionary<FacetData3D, List<FacetData3D>> cuttedMeshesDictonary, HashSet<FacetData3D> cuttedMeshes)//Cutting the mesh
    {
        var cuttingPlanes = cuttedMeshesDictonary[mesh];
        _currentMeshList.Clear();
        _currentMeshList.Add(mesh);

        Vector3 meshNormal = mesh.FacetNormal;
        foreach (var cuttingPlane in cuttingPlanes)
        {
            _nextMeshList.Clear();
            foreach (var currentMesh in _currentMeshList)
            {
                //Since the test is performed on the new cut facet, a test must be performed again
                if (!IsFacetCrossing(currentMesh, cuttingPlane, out List<Vector3> intersects))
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
                    float dist = Vector3.Dot(vertex - cuttingPlane.FacetVert[0], cuttingPlane.FacetNormal);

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
                if (_onPlane.Count >= 2 || _sideP.Count == 0 || _sideN.Count == 0)
                {
                    _nextMeshList.Add(currentMesh);
                    continue;
                }
                //What to do if the cross section passes through a vertex and splits it into two
                if (_onPlane.Count == 1)
                {
                    // The cut endpoints are the edge-plane
                    // intersections as computed; the on-plane vertex
                    // is not substituted for a nearby intersection.
                    // This matches the 4D cut, where the section
                    // points keep the intersection coordinates when
                    // an existing vertex falls under the same
                    // quantized key.
                    _nextMeshList.Add(new FacetData3D(new Vector3[] { intersects[0], intersects[1], _sideP[0] }, currentMesh.FacetNormal));
                    _nextMeshList.Add(new FacetData3D(new Vector3[] { intersects[0], intersects[1], _sideN[0] }, currentMesh.FacetNormal));
                }
                else if (_sideP.Count == 1)//Normal cutting process
                {
                    TessellateFacet(_sideP, _sideN, meshNormal, intersects, _nextMeshList);
                }
                else if (_sideN.Count == 1)
                {
                    TessellateFacet(_sideN, _sideP, meshNormal, intersects, _nextMeshList);
                }
            }
            var tempList = _currentMeshList;
            _currentMeshList = _nextMeshList;
            _nextMeshList = tempList;//Add the split facet to the next loop
        }

        foreach(var devidedMesh in _currentMeshList) cuttedMeshes.Add(devidedMesh);
    }

    //Grouping split facets
    private void GroupByContainment(HashSet<FacetData3D> cuttedMeshes, Dictionary<Vector3Int, List<(FacetData3D, AABB3D)>> meshDictionary, AABB3D aabb, HashSet<FacetData3D> XinY, HashSet<FacetData3D> XoutY)
    {
        //Intersection event, coordinates rounded to a tolerance and defined as an int key
        var crossEvents = new Dictionary<int, List<float>>();

        foreach (var cuttedMesh in cuttedMeshes)
        {
            crossEvents.Clear();
            var center = cuttedMesh.FacetCenter;
            var end = new Vector3(aabb.Max.x + 1.0f, center.y, center.z);//Increase the length of the lei by 1 for insurance purposes.
            var startCell = GetCellIndex(center);
            var endCell = GetCellIndex(end);

            //Check from the start cell to the end cell
            for (int x = startCell.x; x <= endCell.x; x++)
            {
                var currentCell = new Vector3Int(x, startCell.y, startCell.z);
                //Find the facets belonging to the current cell from the current cell
                if (meshDictionary.TryGetValue(currentCell, out var meshes))
                {
                    foreach (var mesh in meshes)
                    {
                        if (ProfileEnabled) ProfileRayFacetChecks++;
                        //If the ray crosses, register for the crossing event
                        if (IsRayCrossingFacet(center, end, mesh.Item1, out Vector3 intersection))
                        {
                            int keyX = Mathf.RoundToInt(intersection.x * INV_EPS);
                            float normalX = mesh.Item1.FacetNormal.x;
                            //Very close intersections are treated as one event
                            if (!crossEvents.ContainsKey(keyX))
                            {
                                crossEvents[keyX] = new List<float>();
                            }
                            crossEvents[keyX].Add((normalX));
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
                    foreach (var nx in hits) 
                    {
                        if (nx>= 0) hasPositive = true;
                        if (nx< 0) hasNegative = true;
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
            } else {
                XinY.Add(cuttedMesh);
            }
        }
    }

    // Inside/outside classification without the spatial grid (grid
    // ablation experiment): the ray from each cut facet center is
    // tested against every input facet of the other shape. The ray
    // test and the crossing-event aggregation are identical to
    // GroupByContainment; only candidate enumeration differs.
    private void GroupByContainmentAllSearch(HashSet<FacetData3D> cuttedMeshes, FacetData3D[] otherFacets, AABB3D aabb, HashSet<FacetData3D> XinY, HashSet<FacetData3D> XoutY)
    {
        var crossEvents = new Dictionary<int, List<float>>();

        foreach (var cuttedMesh in cuttedMeshes)
        {
            crossEvents.Clear();
            var center = cuttedMesh.FacetCenter;
            var end = new Vector3(aabb.Max.x + 1.0f, center.y, center.z);

            foreach (var mesh in otherFacets)
            {
                if (ProfileEnabled) ProfileRayFacetChecks++;
                if (IsRayCrossingFacet(center, end, mesh, out Vector3 intersection))
                {
                    int keyX = Mathf.RoundToInt(intersection.x * INV_EPS);
                    float normalX = mesh.FacetNormal.x;
                    if (!crossEvents.ContainsKey(keyX))
                    {
                        crossEvents[keyX] = new List<float>();
                    }
                    crossEvents[keyX].Add((normalX));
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
                    foreach (var nx in hits)
                    {
                        if (nx>= 0) hasPositive = true;
                        if (nx< 0) hasNegative = true;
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
            } else {
                XinY.Add(cuttedMesh);
            }
        }
    }

    private AABB3D BuildAABB(FacetData3D facet)
    {
        MaxMin(facet,facet.FacetVert[0],facet.FacetVert[0], out Vector3 max, out Vector3 min);
        return new AABB3D(max, min);
    }
    private void MaxMin(FacetData3D facet,Vector3 defaultMax,Vector3 defaultMin, out Vector3 max, out Vector3 min)
    {
        Vector3 Max = defaultMax;
        Vector3 Min = defaultMin;
        for (int j = 0; j < facet.FacetVert.Length; j++)
        {
            Max = Vector3.Max(Max, facet.FacetVert[j]);
            Min = Vector3.Min(Min, facet.FacetVert[j]);
        }
        max = Max;
        min = Min;
    }
    private bool AABBCheck(AABB3D a, AABB3D b)
    {
        // Checking for overlaps on each axis
        bool overlapX = a.Min.x <= b.Max.x && a.Max.x >= b.Min.x;
        bool overlapY = a.Min.y <= b.Max.y && a.Max.y >= b.Min.y;
        bool overlapZ = a.Min.z <= b.Max.z && a.Max.z >= b.Min.z;

        // If they do not overlap on all three axes, they do not intersect.
        if (!overlapX || !overlapY || !overlapZ) return false;
        return true;
    }

    //Registering facets to spatial cells
    private Dictionary<Vector3Int, List<(FacetData3D,AABB3D)>> RegisterFacetToCell(FacetData3D[] facets, out long cellRegistrations)
    { 
        cellRegistrations = 0;
        // Count the number of facets in each cell
        var cellCounts = new Dictionary<Vector3Int, int>();
        foreach (var facet in facets)
        {
            var aabb = BuildAABB(facet);
            Vector3Int maxCell = GetCellIndex(aabb.Max);
            Vector3Int minCell = GetCellIndex(aabb.Min);
            for (int x = minCell.x; x <= maxCell.x; x++)
            for (int y = minCell.y; y <= maxCell.y; y++)
            for (int z = minCell.z; z <= maxCell.z; z++)
            {
                var cellIndex = new Vector3Int(x, y, z);
                if (!cellCounts.ContainsKey(cellIndex))
                {
                    cellCounts[cellIndex] = 0;
                }
                cellCounts[cellIndex]++;
                cellRegistrations++;
            }
        }

        //Build dictionaries and lists with the correct capacity (to prevent GC)
        var facetDictionary = new Dictionary<Vector3Int, List<(FacetData3D, AABB3D)>>(cellCounts.Count);
        // Create a list with the correct capacity in advance based on the dictionary keys
        foreach (var pair in cellCounts)
        {
            facetDictionary.Add(pair.Key, new List<(FacetData3D, AABB3D)>(pair.Value));
        }

        //Storing Facets
        foreach (var facet in facets)
        {
            var aabb = BuildAABB(facet);
            Vector3Int maxCell = GetCellIndex(aabb.Max);
            Vector3Int mimCell = GetCellIndex(aabb.Min);
            for (int x = mimCell.x; x <= maxCell.x; x++)
            for (int y = mimCell.y; y <= maxCell.y; y++)
            for (int z = mimCell.z; z <= maxCell.z; z++)
            {
                var cellIndex = new Vector3Int(x, y, z);
                facetDictionary[cellIndex].Add((facet, aabb));
            }
        }
        return facetDictionary;
    }

    List<Vector3> _targetIntercects = new ();
    List<Vector3> _cutterIintercects = new ();
    //Determine if facets actually intersect
    private bool IsFacetCrossing(FacetData3D targetMesh,FacetData3D cutterMesh,out List<Vector3> intercects)
    {
        _targetIntercects.Clear();
        _cutterIintercects.Clear();
        CulculateEdgePoint(targetMesh, cutterMesh.FacetNormal, cutterMesh.FacetVert[0], _targetIntercects);
        CulculateEdgePoint(cutterMesh, targetMesh.FacetNormal, targetMesh.FacetVert[0], _cutterIintercects);

        intercects = _targetIntercects;
        if (_targetIntercects.Count < 2 || _cutterIintercects.Count < 2) return false;
        Vector3 ab00 = _cutterIintercects[0] - _targetIntercects[0];
        Vector3 ab01 = _cutterIintercects[1] - _targetIntercects[1];
        Vector3 ab10 = _cutterIintercects[0] - _targetIntercects[1];
        Vector3 ab11 = _cutterIintercects[1] - _targetIntercects[0];
        if (Vector3.Dot(ab00, ab01) < -EPS || Vector3.Dot(ab10, ab11) < -EPS)
        { 
            return true;
        } 
        return false;
    }
    //Finding the intersection of a facet and an infinite plane
    private void CulculateEdgePoint(FacetData3D mesh,Vector3 planeNormal, Vector3 planePoint, List<Vector3> intersects)
    {
        intersects.Clear();
        Vector3 p0 = mesh.FacetVert[0];
        Vector3 p1 = mesh.FacetVert[1];
        Vector3 p2 = mesh.FacetVert[2];
        if (TryCulculateIntercention(p0, p1, planeNormal, planePoint, out Vector3 intersection0)) intersects.Add(intersection0);
        if (TryCulculateIntercention(p0, p2, planeNormal, planePoint, out Vector3 intersection1)) intersects.Add(intersection1);
        if (TryCulculateIntercention(p1, p2, planeNormal, planePoint, out Vector3 intersection2)) intersects.Add(intersection2);
    }
    //Finding the intersection of an infinite plane and a line
    private bool TryCulculateIntercention(Vector3 start,Vector3 end, Vector3 planeNormal, Vector3 planePoint,out Vector3 intersection)
    { 
        intersection = Vector3.zero;
        Vector3 d = end - start;
        float denominator = Vector3.Dot(planeNormal, d);

        // planeNormal is a unit working normal (see WithUnitNormals),
        // so this gate is |d| * |cos(angle between d and the plane
        // normal)| < EPS. It still depends on the segment length |d|;
        // it is not an angle-only parallel test, and that meaning is
        // intentionally unchanged here.
        if (Mathf.Abs(denominator) < EPS) return false;
        float t = Vector3.Dot(planeNormal, planePoint - start) / denominator;

        if (t < 0f || t > 1f) return false; // Exclude outside the line
        intersection = start + t * d;
        return true;
    }
    //Cut the facet with an infinite plane and divide it into simplex parts (if it is three-dimensional, divide the facet into a set of triangles)
    private void TessellateFacet(List<Vector3> sideX, List<Vector3> sideY, Vector3 meshNormal, List<Vector3> intercects, List<FacetData3D> nextMeshList)
    {
        var simplex0 = new FacetData3D(new Vector3[] { sideX[0], intercects[0], intercects[1] }, meshNormal);
        nextMeshList.Add(simplex0);
        if (Vector3.Dot(Vector3.Cross(sideX[0] - intercects[0], intercects[0] - sideY[0]), meshNormal) < 0)
        {
            var simplex1 = new FacetData3D(new Vector3[] { sideY[0], intercects[0], intercects[1] }, meshNormal);
            var simplex2 = new FacetData3D(new Vector3[] { intercects[1], sideY[0], sideY[1] }, meshNormal);
            nextMeshList.Add(simplex1);
            nextMeshList.Add(simplex2);
        }
        else
        {
            var simplex1 = new FacetData3D(new Vector3[] { sideY[0], intercects[0], intercects[1] }, meshNormal);
            var simplex2 = new FacetData3D(new Vector3[] { intercects[0], sideY[0], sideY[1] }, meshNormal);
            nextMeshList.Add(simplex1);
            nextMeshList.Add(simplex2);
        }
    }
    private bool IsRayCrossingFacet(Vector3 rayStart,Vector3 rayEnd, FacetData3D facet,out Vector3 intersection)
    {
        intersection = Vector3.zero;
        //Find the intersection of a ray with an infinite plane parallel to the facet
        if (!TryCulculateIntercention(rayStart,rayEnd,facet.FacetNormal,facet.FacetVert[0],out Vector3 p)) return false;

        //Determine whether an intersection is inside or outside using varicentric coordinates
        Vector3 v0 = facet.FacetVert[1] - facet.FacetVert[0];
        Vector3 v1 = facet.FacetVert[2] - facet.FacetVert[0];
        Vector3 v2 = p - facet.FacetVert[0];

        float dot00 = Vector3.Dot(v0, v0);
        float dot01 = Vector3.Dot(v0, v1);
        float dot02 = Vector3.Dot(v0, v2);
        float dot11 = Vector3.Dot(v1, v1);
        float dot12 = Vector3.Dot(v1, v2);

        float invDenom = 1.0f / (dot00 * dot11 - dot01 * dot01);
        float u = (dot11 * dot02 - dot01 * dot12) * invDenom;
        float v = (dot00 * dot12 - dot01 * dot02) * invDenom;
        intersection = p;

        return ((u >= -1e-4f) && (v >= -1e-4f) && (u + v <= 1f + 1e-4f));
    }
    //Get spatial cell index from coordinates
    private Vector3Int GetCellIndex(Vector3 P)
    {
        int x = (int)Math.Floor(P.x * invCellSize);
        int y = (int)Math.Floor(P.y * invCellSize);
        int z = (int)Math.Floor(P.z * invCellSize);

        return new Vector3Int(x, y, z);
    }
    // Save the result in the Plex JSON form that
    // Assets/Mesh Data/JSON to ScriptableObject reads. The file name
    // carries the dimension so a 3D result cannot be mistaken for a
    // 4D one (or for a previous run of the other dimension), and an
    // empty result is written as an explicit empty mesh instead of
    // leaving a previous file in place. Numbering is the face-slot
    // numbering of BooleanResult: no approximate vertex merging.
    private void SaveResultsToJSON(List<FacetData3D> mixedMeshes, string operationName)
    {
        string fileName = $"ResultMesh3D_{operationName}.json";
        string path = Path.Combine(Application.dataPath, fileName);
        try
        {
            File.WriteAllText(path, BooleanResult.ToPlexJson3D(mixedMeshes));
            Debug.Log(
                $"Saved {operationName} result ({mixedMeshes.Count} facets) to: {path}");
        }
        catch (System.Exception e)
        {
            Debug.LogError($"Failed to save JSON for {operationName}: {e.Message}");
        }
    }

}

