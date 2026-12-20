using Core;
using System.Collections.Generic;
using UnityEngine;

public class Collider3D : MonoBehaviour
{
    public Sphere3D BoundingSphere { get; private set; } // Bounding Sphere for collision detection
    public AABB3D BoundingBox { get; private set; }// AABB for hit detection
    public bool IsPhysicsDriven{ get; private set; }
    public bool IsColliderInitialized { get; private set; } = false;
    public PhysicsBody3D PhysicsBody { get; private set; }
    private RenderMesh3D _renderMesh;
    
    private void Awake()
    {
        PhysicsBody = GetComponent<PhysicsBody3D>();
        _renderMesh = GetComponent<RenderMesh3D>();
        IsPhysicsDriven = (PhysicsBody != null);
        if (PhysicsManager3D.Instance != null) PhysicsManager3D.Instance.RegisterCollider(this);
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
        BoundingBox = Utility3D.BuildAABB(_renderMesh.WorldVertices);
        var center = (BoundingBox.Max + BoundingBox.Min) *0.5f;
        BoundingSphere = new Sphere3D(center, (BoundingBox.Max-center).magnitude);
    }

    //Calculating facet data for objects whose coordinates are updated
    public FacetData3D[] GetFacetsFromWorldVertices()
    {
        Vector3[] vertices = GetRenderMeshInstance().WorldVertices;

        int faceCount = vertices.Length / 3;
        var facets = new FacetData3D[faceCount];

        for (int faceIndex = 0; faceIndex < faceCount; faceIndex++)
        {
            int baseIndex = faceIndex * 3;

            Vector3 p0 = vertices[baseIndex];
            Vector3 p1 = vertices[baseIndex + 1];
            Vector3 p2 = vertices[baseIndex + 2];

            Vector3 normal = Vector3.Cross(p0 - p1, p0 - p2).normalized;

            if (Vector3.Dot(normal, p0 - BoundingSphere.Center) < 0f)
                normal = -normal;

            facets[faceIndex] = new FacetData3D(p0, p1, p2, normal);
        }

        return facets;
    }
    //Sending a RenderMesh instance to the PhysicsManager
    public RenderMesh3D GetRenderMeshInstance(){return _renderMesh;}
    //Register itself with the PhysicsManager
    void OnDisable(){ if (PhysicsManager3D.Instance != null) PhysicsManager3D.Instance.UnregisterCollider(this); }
}