using GeometricAlgebra4D;
using Core;
using System;
using System.Collections.Generic;
using UnityEngine;
#if UNITY_EDITOR
using static UnityEditor.FilePathAttribute;
#endif

public class RenderMesh4D : MonoBehaviour
{
    [Header("Data Source")]
    [SerializeField] private Material _material;
    [SerializeField] private MeshData4D _meshData;
    public string MeshDataName => _meshData != null ? _meshData.name : "null";
    [SerializeField] private Transform4D _characterTransform;
    [SerializeField] private float _sliceW;
    public Vector4[] WorldVertices;//Vertices in the world coordinate system. Can be rewritten externally.
    public int TotalVertexCount { get; private set; }//Number of vertex arrays with duplicates
    public int[] TotalIndices { get; private set; }//Vertex array index with duplicates
    private Vector4[] _faceNormal;
    private sbyte[] _facetNormalSign;//Per-facet sign s = sign(n0' . n0) recorded at initialization (see ComputeFacetNormalSigns). 0 = undefined.
    private const float NormalDegenerateEps = 1e-6f;//Relative degeneracy threshold: |Cross4D(a,b,c)| <= eps * |a||b||c| counts as degenerate.
    private Vector4[] _orderedVertices;//Array containing extracted vertex information from mesh data
    private Vector4[] _transformedVertices;//Rotated and translated normal vector _orderedVertices
    private Vector4[] _transformedNormal;//Rotated and translated normal vector
    private List<Vector3> _crossPointList = new();//Intersection of an edge and a hyperplane
    private List<int> _crossEdgeList = new();//Facet edge each section point came from, encoded as min*4+max slot; parallel to _crossPointList
    private List<Vector3> _renderVertices = new();//Vertices aligned for drawing

    private List<int> _renderIndices = new();//Drawing Index

    private static GA4D _charRotation_rev = new();
    private float EPS = 1e-6f;

    private static readonly int[][] _edgeIndices = {//The combination of vertices that make up a simple edge
        new[] {0,1}, new[] {0,2}, new[] {0,3},
        new[] {1,2}, new[] {1,3}, new[] {2,3}
    };

    private Mesh _mesh;
    private Transform4D _objectTransform;

    private bool _useInternalTransform = true;

    void Awake()
    {
        _mesh = new Mesh();
        GetComponent<MeshFilter>().mesh = _mesh;
        GetComponent<MeshRenderer>().material = _material;
        _objectTransform = GetComponent<Transform4D>();
        if (_meshData != null) InitializeData();

        var totalIndices = new List<int>();
        for (int i = 0; i < TotalVertexCount; i++) totalIndices.Add(i);
        TotalIndices = totalIndices.ToArray();

        ApplyTransform();
        Calculate4DNormal();
        WorldtoLocal();
        CutMesh();
    }
    public void SetUseInternalTransform (bool value)
    {
        _useInternalTransform  = value;
    }
    private void InitializeData()
    {
        TotalVertexCount = _meshData.SurfaceFaces.Length * 4;
        _faceNormal = new Vector4[_meshData.SurfaceFaces.Length];
        _facetNormalSign = new sbyte[_meshData.SurfaceFaces.Length];
        _orderedVertices = new Vector4[TotalVertexCount];
        WorldVertices = new Vector4[TotalVertexCount];

        _transformedVertices = new Vector4[TotalVertexCount];
        _transformedNormal = new Vector4[_meshData.SurfaceFaces.Length];
        //Expand each facet's vertices into a sequential array
        for (int i = 0; i < _meshData.SurfaceFaces.Length; i++)
        {
            _faceNormal[i] = _meshData.SurfaceFaces[i].Normal;
            _orderedVertices[i * 4] = _meshData.Vertices[_meshData.SurfaceFaces[i].V0];
            _orderedVertices[i * 4 + 1] = _meshData.Vertices[_meshData.SurfaceFaces[i].V1];
            _orderedVertices[i * 4 + 2] = _meshData.Vertices[_meshData.SurfaceFaces[i].V2];
            _orderedVertices[i * 4 + 3] = _meshData.Vertices[_meshData.SurfaceFaces[i].V3];
        }
        ComputeFacetNormalSigns();
    }

    //Calculate rotation, scale, and translation. Control the object's orientation.
    private void ApplyTransform()
    {
        if (_transformedVertices == null) return; // Confirm the vertex list is initialized
        if (!_useInternalTransform) return;
        GA4D rotation = _objectTransform.GeometricRotation;
        Vector4 position = _objectTransform.Position;
        Vector4 scale = _objectTransform.Scale;

        for (int i = 0; i < TotalVertexCount; i++)
        {
            Vector4 v = _orderedVertices[i];
            v.x *= scale.x; v.y *= scale.y; v.z *= scale.z; v.w *= scale.w;
            GA4D.RotateVector(v, rotation, out Vector4 rotated);
            WorldVertices[i] = rotated + position;
        }
    }

    // Facet normals under non-rigid (XPBD) deformation.
    //
    // The facet vertex slots keep the same order from initialization
    // (_orderedVertices, local coordinates) through deformation
    // (WorldVertices, world coordinates; PhysicsBody4D rewrites the
    // coordinates but not the slot order). The cross product of the
    // slot-ordered edges therefore always lies on the facet normal
    // line; only its sign relative to the stored outward normal is
    // unknown. That sign is fixed by the initial shape and is
    // recorded once at initialization, in local coordinates:
    //
    //   n0' = Cross4D(p0-p1, p0-p2, p0-p3),  s = sign(n0' . n0)
    //
    // (n0 is the stored facet normal.) Under deformation the world
    // normal is recomputed from the current world vertices as
    // n_t = s * n_t' / ||n_t'||, with n_t' the same slot-ordered
    // cross product. No previous-frame normal is used, so the result
    // depends only on the current vertices and the recorded sign.
    // Because s comes from the stored normal, inner walls (e.g. the
    // Hollow Cube cavity) keep their inward-pointing orientation,
    // unlike a centroid-direction test.
    //
    // Coordinate systems: s is computed in local coordinates; n_t is
    // a world-coordinate vector because it is computed from world
    // vertices, so the object rotation must not be applied to it
    // again. Drawing applies only the camera reverse rotation on
    // top of the world normal; boolean input uses the world normal
    // as is. Both go through GetWorldFacetNormal, so they agree.
    //
    // Fallbacks (deterministic, no previous frame):
    // - Initial facet degenerate, stored normal zero/non-finite, or
    //   stored normal (nearly) perpendicular to n0' (relative
    //   threshold NormalDegenerateEps): s = 0, undefined.
    // - s = 0, or the deformed facet is degenerate by the same
    //   relative threshold: use the stored normal rotated by the
    //   object rotation, normalized. For a collapsed facet this is
    //   only a deterministic choice of plane normal, not a geometric
    //   normal of the deformed vertices.
    // - That fallback is also zero/non-finite: return Vector4.zero
    //   (boolean input rejects a zero normal, as before).
    //
    // Rigid objects (_useInternalTransform, i.e. no PhysicsBody4D
    // driving WorldVertices) do not use this path: GetWorldFacetNormal
    // keeps the existing rotation-only update, magnitude included.
    private void ComputeFacetNormalSigns()
    {
        for (int i = 0; i < _facetNormalSign.Length; i++)
        {
            int b = i * 4;
            Vector4 stored = _faceNormal[i];
            sbyte sign = 0;
            if (TrySlotCrossNormal(_orderedVertices[b], _orderedVertices[b + 1],
                    _orderedVertices[b + 2], _orderedVertices[b + 3], out Vector4 cross)
                && IsFinite(stored) && stored.magnitude > 0f)
            {
                float dot = Vector4.Dot(cross, stored);
                if (Mathf.Abs(dot) > NormalDegenerateEps * cross.magnitude * stored.magnitude)
                    sign = (sbyte)(dot > 0f ? 1 : -1);
            }
            _facetNormalSign[i] = sign;
        }
    }

    // Slot-ordered cross product; false when the facet is degenerate
    // (relative to its edge lengths) or non-finite.
    private static bool TrySlotCrossNormal(Vector4 p0, Vector4 p1, Vector4 p2, Vector4 p3, out Vector4 cross)
    {
        Vector4 a = p0 - p1;
        Vector4 b = p0 - p2;
        Vector4 c = p0 - p3;
        cross = GA4D.Cross4D(a, b, c);
        float edgeProduct = a.magnitude * b.magnitude * c.magnitude;
        return edgeProduct > 0f && IsFinite(cross)
            && cross.magnitude > NormalDegenerateEps * edgeProduct;
    }

    private static bool IsFinite(Vector4 v)
    {
        return !(float.IsNaN(v.x) || float.IsInfinity(v.x)
            || float.IsNaN(v.y) || float.IsInfinity(v.y)
            || float.IsNaN(v.z) || float.IsInfinity(v.z)
            || float.IsNaN(v.w) || float.IsInfinity(v.w));
    }

    private Vector4 StoredNormal(int facetIndex)
    {
        if (_faceNormal != null && facetIndex >= 0 && facetIndex < _faceNormal.Length)
            return _faceNormal[facetIndex];
        if (_meshData != null && _meshData.SurfaceFaces != null
            && facetIndex >= 0 && facetIndex < _meshData.SurfaceFaces.Length)
            return _meshData.SurfaceFaces[facetIndex].Normal;
        return Vector4.zero;
    }

    // World normal of one facet from externally supplied (deformed)
    // world vertices in slot order, using the recorded initial sign.
    // Used by drawing/boolean input through GetWorldFacetNormal and
    // by collision (Collider4D / PhysicsBody4D), so every consumer
    // orients the facet the same way.
    public Vector4 ComputeDeformedWorldNormal(int facetIndex, Vector4 p0, Vector4 p1, Vector4 p2, Vector4 p3)
    {
        if (_facetNormalSign != null && facetIndex >= 0 && facetIndex < _facetNormalSign.Length
            && _facetNormalSign[facetIndex] != 0
            && TrySlotCrossNormal(p0, p1, p2, p3, out Vector4 cross))
        {
            return _facetNormalSign[facetIndex] * cross.normalized;
        }
        // Fallback: stored normal under the object rotation.
        Vector4 fallback = StoredNormal(facetIndex);
        if (_objectTransform != null)
            GA4D.RotateVector(fallback, _objectTransform.GeometricRotation, out fallback);
        if (!IsFinite(fallback) || !(fallback.magnitude > 0f)) return Vector4.zero;
        return fallback.normalized;
    }

    // World-coordinate facet normal: rigid objects keep the existing
    // rotation-only update; deformed objects (internal transform off,
    // WorldVertices driven by PhysicsBody4D) recompute from the
    // current world vertices.
    private Vector4 GetWorldFacetNormal(int facetIndex)
    {
        if (_useInternalTransform)
        {
            GA4D.RotateVector(StoredNormal(facetIndex), _objectTransform.GeometricRotation,
                out Vector4 rigidNormal);
            return rigidNormal;
        }
        int b = facetIndex * 4;
        return ComputeDeformedWorldNormal(facetIndex,
            WorldVertices[b], WorldVertices[b + 1], WorldVertices[b + 2], WorldVertices[b + 3]);
    }

    private void Calculate4DNormal()
    {
        // Benchmark code adds this component to an active GameObject
        // and only then sets _meshData/_characterTransform by
        // reflection, so Awake can run before either is assigned.
        // Nothing can be drawn yet in that state; skip instead of
        // throwing. Once the fields are set, LateUpdate draws as
        // before.
        if (_characterTransform == null || _faceNormal == null
            || _transformedNormal == null) return;
        _charRotation_rev.Set(_characterTransform.GeometricRotation).Reverse();
        for (int j = 0; j < _faceNormal.Length; j++)
        {
            // World normal first (rigid: object rotation only;
            // deformed: recomputed from world vertices), then into
            // camera coordinates by the reverse character rotation.
            GA4D.RotateVector(GetWorldFacetNormal(j), _charRotation_rev, out Vector4 rotatedNormal);
            _transformedNormal[j] = rotatedNormal;
        }
    }

    //Transform the object's world coordinates into the camera coordinate system
    private void WorldtoLocal()
    {
        if (_characterTransform == null || WorldVertices == null
            || _transformedVertices == null) return;
        var characterPos = _characterTransform.Position;
        
        //Get the camera basis vectors
        Vector4 forward = _characterTransform.Forward;
        Vector4 right = _characterTransform.Right;
        Vector4 up = _characterTransform.Up;
        Vector4 ana = _characterTransform.Ana;
        for (int i = 0; i < WorldVertices.Length; i++)
        { 
            //Calculate the relative vector from the camera to the object
            Vector4 CtoO = WorldVertices[i] - characterPos;

            //Project the relative vector into each basis
            _transformedVertices[i].z = Vector4.Dot(forward, CtoO);
            _transformedVertices[i].x = Vector4.Dot(right, CtoO);
            _transformedVertices[i].y = Vector4.Dot(up, CtoO);
            _transformedVertices[i].w=Vector4.Dot(ana,CtoO);
        }
    }
    private void CutMesh()
    {
        _renderVertices.Clear();
        if (_meshData == null || _transformedVertices == null
            || _transformedNormal == null) return;
        for (int g = 0; g < _meshData.SurfaceFaces.Length; g++)
        {
            // Side classification is by strict sign only, with no EPS
            // band: a vertex is above, below, or exactly on the slice
            // hyperplane. A facet that only touches the hyperplane
            // (one or two vertices on it and the rest on one side, a
            // whole face on it, or the whole facet on it) has no
            // crossing section and is not drawn, as before; drawing a
            // face that lies on the hyperplane would also duplicate
            // the neighbouring facet sharing that face.
            bool above = false;
            bool below = false;
            for (int i = 0; i < 4; i++)
            {
                float w = _transformedVertices[4 * g + i].w;//The w coordinate of the ith vertex of the gth face
                if (w > _sliceW) above = true;
                if (w < _sliceW) below = true;
            }

            //Execute if the vertex of the face is positioned across w
            if (above && below)
            {
                _crossPointList.Clear();
                _crossEdgeList.Clear();
                foreach (var e in _edgeIndices)
                {
                    Vector4 p1 = _transformedVertices[4*g+e[0]];
                    Vector4 p2 = _transformedVertices[4*g+e[1]];

                    float w1_diff = p1.w - _sliceW;
                    float w2_diff = p2.w - _sliceW;

                    // Same strict-sign rule as the facet gate above:
                    // opposite signs give the intersection point, an
                    // endpoint exactly on the hyperplane is itself a
                    // section point, an edge lying on the hyperplane
                    // contributes both endpoints, and a same-sign edge
                    // contributes nothing (no extrapolated point).
                    // EPS is not a side tolerance here; it only merges
                    // section points closer than EPS in AddUniquePoint.
                    int edgeCode = e[0] * 4 + e[1];//e[0] < e[1] in _edgeIndices
                    if (w1_diff == 0f && w2_diff == 0f)
                    {
                        AddSectionPoint(new Vector3(p1.x, p1.y, p1.z), edgeCode);
                        AddSectionPoint(new Vector3(p2.x, p2.y, p2.z), edgeCode);
                    }
                    else if (w1_diff == 0f)
                    {
                        AddSectionPoint(new Vector3(p1.x, p1.y, p1.z), edgeCode);
                    }
                    else if (w2_diff == 0f)
                    {
                        AddSectionPoint(new Vector3(p2.x, p2.y, p2.z), edgeCode);
                    }
                    else if ((w1_diff > 0f) != (w2_diff > 0f))
                    {
                        Vector3 crossPoint = CalculateIntersection(p1, p2);
                        AddSectionPoint(crossPoint, edgeCode); //Add without duplication
                    }
                }
                Vector3 projectedNormal = new Vector3(_transformedNormal[g].x, _transformedNormal[g].y, _transformedNormal[g].z);//Normal information of a single face
                if (_crossPointList.Count == 3)
                {
                    AddFaceWithCorrectWinding(_crossPointList[0], _crossPointList[1], _crossPointList[2], projectedNormal);
                }
                else if (_crossPointList.Count == 4)
                {
                    OrderQuadByEdgeConnectivity(g);
                    AddFaceWithCorrectWinding(_crossPointList[0], _crossPointList[1], _crossPointList[2], projectedNormal);
                    AddFaceWithCorrectWinding(_crossPointList[0], _crossPointList[2], _crossPointList[3], projectedNormal);
                }
                _crossPointList.Clear();
                _crossEdgeList.Clear();
            }
        }

    }
    private void LateUpdate()
    {
        if (_objectTransform == null || _mesh == null) return;
        if (_objectTransform.IsDirty) ApplyTransform();
        Calculate4DNormal();
        WorldtoLocal();
        CutMesh();
        _renderIndices.Clear();
        for (int i = 0; i < _renderVertices.Count; i++) _renderIndices.Add(i);
        _mesh.Clear();
        _mesh.SetVertices(_renderVertices);
        _mesh.SetTriangles(_renderIndices, 0);
        _mesh.RecalculateNormals();
        _mesh.RecalculateBounds();
    }

    //Intersection of hyperplane and edge on slice_w.
    //Called only for endpoints on strictly opposite sides, so the
    //denominator is nonzero and t lies in (0, 1); the clamp only
    //guards against rounding at the ends and keeps the point on the
    //segment (never extrapolated).
    private Vector3 CalculateIntersection(Vector4 p0, Vector4 p1)
    {
        float denominator = p1.w - p0.w;
        float t = Mathf.Clamp01((_sliceW - p0.w) / denominator);
        var intersect = p0 + t * (p1 - p0);
        return new Vector3(intersect.x,intersect.y,intersect.z);
    }

    //Check the order of the vertices by the sign of the dot product of the projection vector of the N-dimensional facet normal onto 3D and the normal created from the facet vertices.
    void AddFaceWithCorrectWinding(Vector3 p0, Vector3 p1, Vector3 p2, Vector3 Normal)
    {
        Vector3 tempNormal = Vector3.Cross(p1 - p0, p2 - p0);
        //If the direction of the projected normal and the normal created from the vertex are the same, the order remains the same.
        if (Vector3.Dot(tempNormal, Normal) > 0)
        {
            _renderVertices.Add(p0);
            _renderVertices.Add(p1);
            _renderVertices.Add(p2);
        }
        else//If the projected normal and the normal created from the vertex have opposite directions, swap their order.
        {
            _renderVertices.Add(p0);
            _renderVertices.Add(p2);
            _renderVertices.Add(p1);
        }
    }

    // Add a section point without duplication, recording which facet
    // edge it came from when it is actually added.
    private void AddSectionPoint(Vector3 point, int edgeCode)
    {
        int before = _crossPointList.Count;
        AddUniquePoint(_crossPointList, point);
        if (_crossPointList.Count > before) _crossEdgeList.Add(edgeCode);
    }

    private void AddUniquePoint(List<Vector3> crossPoints, Vector3 newPoint)
    {
        for (int i = 0; i < crossPoints.Count; i++)
        {
            if ((crossPoints[i] - newPoint).sqrMagnitude < EPS * EPS) return;
        }
        crossPoints.Add(newPoint);
    }

    // Order the 4 section points around the quadrilateral by edge
    // connectivity. Four points remain only when the facet vertices
    // split 2 against 2 across the hyperplane (every other split,
    // including endpoints or an edge exactly on it, leaves at most
    // 3 points and never reaches here). With positive slots a, b and
    // negative slots c, d, the section points lie on edges ac, ad,
    // bd, bc, and that is their order around the section: consecutive
    // points share a facet vertex, so each consecutive pair lies in
    // one triangular face of the facet. This needs no angle, centre
    // or EPS comparison, so a very thin section (width far below its
    // height) is ordered the same way as an ordinary one. The order
    // may run either way around; AddFaceWithCorrectWinding fixes
    // each triangle's winding against the projected normal.
    private void OrderQuadByEdgeConnectivity(int facetIndex)
    {
        int a = -1, b = -1, c = -1, d = -1;
        for (int i = 0; i < 4; i++)
        {
            float w = _transformedVertices[4 * facetIndex + i].w;
            if (w > _sliceW) { if (a < 0) a = i; else b = i; }
            else if (w < _sliceW) { if (c < 0) c = i; else d = i; }
        }
        if (a < 0 || b < 0 || c < 0 || d < 0) return;//Not 2 against 2; leave the order as collected.
        // Each of the four crossing edges contributed exactly one of
        // the four remaining points, so every cycle edge is present.
        // Verify before reordering so a mismatch leaves the list as is.
        for (int k = 0; k < 4; k++)
            if (!_crossEdgeList.Contains(CycleEdgeCode(k, a, b, c, d))) return;
        for (int k = 0; k < 4; k++)
        {
            int idx = _crossEdgeList.IndexOf(CycleEdgeCode(k, a, b, c, d), k);
            if (idx == k) continue;
            (_crossPointList[k], _crossPointList[idx]) = (_crossPointList[idx], _crossPointList[k]);
            (_crossEdgeList[k], _crossEdgeList[idx]) = (_crossEdgeList[idx], _crossEdgeList[k]);
        }
    }

    // k-th edge of the cycle ac -> ad -> bd -> bc, encoded as in
    // _crossEdgeList (min*4+max slot).
    private static int CycleEdgeCode(int k, int a, int b, int c, int d)
    {
        int u = k < 2 ? a : b;
        int v = k == 0 || k == 3 ? c : d;
        return Mathf.Min(u, v) * 4 + Mathf.Max(u, v);
    }

    // Passing data for boolean operations.
    // BooleanManager4D uses Geometry4D.FacetData4D (FacetVert/FacetNormal),
    // while MeshData4D.SurfaceFaces uses Core.FacetInfo4D (V0..V3/Normal).
    public Geometry4D.FacetData4D[] GetBooleanMeshData()
    {
        if (_objectTransform == null) _objectTransform = GetComponent<Transform4D>();
        if (_meshData == null) return System.Array.Empty<Geometry4D.FacetData4D>();
        if (WorldVertices == null || WorldVertices.Length != _meshData.SurfaceFaces.Length * 4)
            InitializeData();
        ApplyTransform();
        var resultData = new Geometry4D.FacetData4D[_meshData.SurfaceFaces.Length];
        for (int i = 0; i < _meshData.SurfaceFaces.Length; i++)
        {
            // Same world normal as drawing (GetWorldFacetNormal):
            // rigid objects rotate the stored normal, deformed
            // objects recompute it from the deformed WorldVertices.
            Vector4 worldCoordinateNormal = GetWorldFacetNormal(i);
            Vector4[] verts = new Vector4[4];
            for (int j = 0; j < verts.Length; j++)
            {
                verts[j] = WorldVertices[(i*4)+j];
            }
            resultData[i] = new Geometry4D.FacetData4D(verts, worldCoordinateNormal);
        }
        return resultData;
    }
}