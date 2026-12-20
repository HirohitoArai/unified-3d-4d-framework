using GeometricAlgebra3D;
using Core;
using System.Collections.Generic;
using UnityEngine;

[ExecuteAlways]
public class RenderMesh3D : MonoBehaviour
{
    [Header("Data Source")]
    [SerializeField] private Material _material;
    [SerializeField] private MeshData3D _meshData;
    public string MeshDataName => _meshData != null ? _meshData.name : "null";
    [SerializeField] private Transform3D _characterTransform;
    public Vector3[] WorldVertices;//Vertices in the world coordinate system. Can be rewritten externally.
    public int TotalVertexCount { get; private set; }//Number of vertices for drawing
    public int[] TotalIndices { get; private set; }//Drawing Index

    private Vector3[] _orderedVertices;//Initial coordinates with the triangles correctly ordered
    private Vector3[] _renderVertices;//Vertices aligned for drawing
    
    private Mesh _mesh;
    private Transform3D _objectTransform;

    private bool _useInternalTransform = true;
    
    void Awake()
    {
        _objectTransform = GetComponent<Transform3D>();
        RebuildMesh();
    }

    private void OnValidate()
    {
        _objectTransform = GetComponent<Transform3D>();
        RebuildMesh();
    }

    private void RebuildMesh()
    {
        var meshFilter = GetComponent<MeshFilter>();
        var meshRenderer = GetComponent<MeshRenderer>();
        if (meshFilter == null || meshRenderer == null)
        {
            return;
        }

        if (_mesh == null)
        {
            _mesh = new Mesh { name = $"{name} - Render Mesh" };
        }
        else
        {
            _mesh.Clear();
        }

        meshFilter.sharedMesh = _mesh;
        meshRenderer.sharedMaterial = _material;

        if (_meshData == null || _meshData.SurfaceFaces == null)
        {
            TotalVertexCount = 0;
            TotalIndices = System.Array.Empty<int>();
            WorldVertices = System.Array.Empty<Vector3>();
            _orderedVertices = System.Array.Empty<Vector3>();
            _renderVertices = System.Array.Empty<Vector3>();
            return;
        }

        InitializeData();
        ApplyTransform();
        if (_characterTransform != null)
        {
            WorldtoLocal();
        }

        var totalIndices = new List<int>(TotalVertexCount);
        for (int i = 0; i < TotalVertexCount; i++)
        {
            totalIndices.Add(i);
        }

        TotalIndices = totalIndices.ToArray();
        _mesh.SetVertices(_characterTransform != null ? _renderVertices : WorldVertices);
        _mesh.SetTriangles(TotalIndices, 0);
        _mesh.RecalculateNormals();
        _mesh.RecalculateBounds();
        _mesh.MarkDynamic();
    }

    public void SetUseInternalTransform (bool value)
    {
        _useInternalTransform  = value;
    }

    private void InitializeData()
    {
        TotalVertexCount = _meshData.SurfaceFaces.Length * 3;
        _orderedVertices = new Vector3[TotalVertexCount];
        _renderVertices = new Vector3[TotalVertexCount];
        WorldVertices = new Vector3[TotalVertexCount];
        AddFaceWithCorrectWinding(_meshData.SurfaceFaces);
    }
    //Calculate rotation, scale, and translation. Control the object's orientation.
    private void ApplyTransform()
    {
        if (WorldVertices == null || _objectTransform == null) return;
        if (!_useInternalTransform) return;
        GA3D rotation = _objectTransform.GeometricRotation;
        Vector3 position = _objectTransform.Position;
        Vector3 scale = _objectTransform.Scale;

        for (int i = 0; i < TotalVertexCount; i++)
        {
            var v = _orderedVertices[i];
            v.x *= scale.x; v.y *= scale.y; v.z *= scale.z;
            GA3D.RotateVector(v, rotation, out Vector3 rotated);
            WorldVertices[i] = rotated + position;
        }
    }

    //Transform the object's world coordinates into the camera coordinate system
    private void WorldtoLocal()
    {
        Vector3 characterPos = _characterTransform.Position;

        //Get the camera basis vectors
        Vector3 forward = _characterTransform.Forward;
        Vector3 right = _characterTransform.Right;
        Vector3 up = _characterTransform.Up;
        for (int i = 0; i < TotalVertexCount; i++)
        {
            //Calculate the relative vector from the camera to the object
            Vector3 CtoO = WorldVertices[i] - characterPos;

            //Project the relative vector into each basis
            _renderVertices[i].z = Vector3.Dot(forward,CtoO);
            _renderVertices[i].x = Vector3.Dot(right,CtoO);
            _renderVertices[i].y = Vector3.Dot(up,CtoO);
        }
    }

    private void LateUpdate()
    {
        if (_mesh == null || WorldVertices == null || _renderVertices == null)
        {
            return;
        }

        if (_objectTransform.IsDirty) ApplyTransform();
        if (_characterTransform != null)
        {
            WorldtoLocal();
            _mesh.SetVertices(_renderVertices);
        }
        else
        {
            _mesh.SetVertices(WorldVertices);
        }
        _mesh.RecalculateBounds();
    }

    //Check the order of the vertices by the sign of the dot product of the facet normal and the normal vector created from the facet vertices
    private void AddFaceWithCorrectWinding(FacetInfo3D[] facets)
    {
        int idx = 0;
        foreach (var facet in facets)
        { 
            Vector3 Normal = facet.Normal;
            Vector3 p0 = _meshData.Vertices[facet.V0];
            Vector3 p1 = _meshData.Vertices[facet.V1];
            Vector3 p2 = _meshData.Vertices[facet.V2];

            Vector3 tempNormal = Vector3.Cross(p0-p1,p0-p2);

            //If the direction of the projected normal and the normal created from the vertex are the same, the order remains the same.
            if (Vector3.Dot(tempNormal, Normal) > 0)
            {
                _orderedVertices[idx++] = p0;
                _orderedVertices[idx++] = p1;
                _orderedVertices[idx++] = p2;
            }
            else//If the projected normal and the normal created from the vertex have opposite directions, swap their order.
            {
                _orderedVertices[idx++] = p0;
                _orderedVertices[idx++] = p2;
                _orderedVertices[idx++] = p1;
            }
        }
    }

    // Passing data for boolean operations.
    // BooleanManager3D uses Geometry3D.FacetData3D (FacetVert/FacetNormal),
    // while MeshData3D.SurfaceFaces uses Core.FacetInfo3D (V0..V2/Normal).
    public Geometry3D.FacetData3D[] GetBooleanMeshData()
    {
        if (_objectTransform == null) _objectTransform = GetComponent<Transform3D>();
        if (_meshData == null) return System.Array.Empty<Geometry3D.FacetData3D>();
        if (WorldVertices == null || WorldVertices.Length != _meshData.SurfaceFaces.Length * 3)
            InitializeData();
        ApplyTransform();
        var resultData = new Geometry3D.FacetData3D[_meshData.SurfaceFaces.Length];
        for (int i = 0; i < _meshData.SurfaceFaces.Length; i++)
        {
            GA3D.RotateVector(_meshData.SurfaceFaces[i].Normal, _objectTransform.GeometricRotation, out Vector3 worldCoordinateNormal);
            var verts = new Vector3[] { WorldVertices[(i*3)+0], WorldVertices[(i*3)+1], WorldVertices[(i*3)+2] };
            resultData[i] = new Geometry3D.FacetData3D(verts, worldCoordinateNormal);
        }
        return resultData;
    }
}