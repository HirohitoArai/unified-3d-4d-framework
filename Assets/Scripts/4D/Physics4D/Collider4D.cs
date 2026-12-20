using GeometricAlgebra4D;
using Core;
using System.Collections.Generic;
using UnityEngine;

public class Collider4D : MonoBehaviour
{
    public Sphere4D BoundingSphere { get; private set; } // Bounding Sphere for collision detection
    public AABB4D BoundingBox { get; private set; } // AABB for hit detection
    public bool IsPhysicsDriven{ get; private set; }
    public bool IsColliderInitialized { get; private set; } = false;
    public PhysicsBody4D PhysicsBody { get; private set; }
    private RenderMesh4D _renderMesh;
    
    private void Awake()
    {
        PhysicsBody = GetComponent<PhysicsBody4D>();
        _renderMesh = GetComponent<RenderMesh4D>();
        IsPhysicsDriven = (PhysicsBody != null);
        if (PhysicsManager4D.Instance != null) PhysicsManager4D.Instance.RegisterCollider(this);
    }
    void Start()
    {
        if (IsPhysicsDriven)PhysicsBody.InitializePhysicsBody();
        UpdateMaxMin();
        this.IsColliderInitialized = true;
    }
    private void FixedUpdate()
    {
        UpdateMaxMin(); 
    }

    //Calculating the center of gravity and the coordinates required for AABB
    private void UpdateMaxMin()
    {
        BoundingBox = Utility4D.BuildAABB(_renderMesh.WorldVertices);
        var center = (BoundingBox.Max + BoundingBox.Min) *0.5f;
        BoundingSphere = new Sphere4D(center, (BoundingBox.Max-center).magnitude);
    }

    //Calculating facet data for objects whose coordinates are updated
    public Tetrahedron[] GetTetrahedronsFromParticles()
    {
        var triList = new List<Tetrahedron>();
        for (int i = 0; i <  _renderMesh.TotalVertexCount; i+=4)
        {
            int p_idx0 = i;
            int p_idx1 = i + 1;
            int p_idx2 = i + 2;
            int p_idx3 = i + 3;

            Vector4 p0 = _renderMesh.WorldVertices[p_idx0];
            Vector4 p1 = _renderMesh.WorldVertices[p_idx1];
            Vector4 p2 = _renderMesh.WorldVertices[p_idx2];
            Vector4 p3 = _renderMesh.WorldVertices[p_idx3];

            // Orient by the sign recorded at initialization against
            // the stored normal, not by the direction from the
            // bounding-sphere center: the latter flips inner walls
            // (e.g. Hollow Cube cavity) to point into the material.
            Vector4 normal = _renderMesh.ComputeDeformedWorldNormal(i / 4, p0, p1, p2, p3);
            triList.Add(new Tetrahedron(p0,p1,p2,p3,normal,p_idx0, p_idx1, p_idx2,p_idx3));
        }
        return triList.ToArray();
    }
    //Sending a RenderMesh instance to the PhysicsManager
    public RenderMesh4D GetRenderMeshInstance(){return _renderMesh;}
    //Register itself with the PhysicsManager
    void OnDisable(){if (PhysicsManager4D.Instance != null) PhysicsManager4D.Instance.UnregisterCollider(this); }
}
