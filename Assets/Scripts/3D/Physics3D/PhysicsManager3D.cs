using Core;
using System.Collections.Generic;
using UnityEngine;

[DefaultExecutionOrder(-1000)]//Finish instantiation here first
public class PhysicsManager3D : MonoBehaviour
{
    // シングルトンインスタンス
    public static PhysicsManager3D Instance { get; private set; }
    public List<CollisionConstraint3D> _collisionConstraints { get; private set; }//Collision information

    private bool _isSimulationReady = false;
    private List<PhysicsBody3D> _allBodies;
    private List<Collider3D> _allColliders;
    
    
    void Awake()
    {
        if (Instance != null && Instance != this) Destroy(this.gameObject);
        else Instance = this;
        // List initialization
        _allBodies = new List<PhysicsBody3D>();
        _allColliders = new List<Collider3D>();
        _collisionConstraints = new List<CollisionConstraint3D>();
    }
    
    void FixedUpdate()
    {
        //Is all initialization complete
        if (!_isSimulationReady)
        {
            foreach (var col in _allColliders)
            {
                if (col==null || !col.IsColliderInitialized) return;
            }
            _isSimulationReady =true;
            return;
        }
        
        foreach (var body in _allBodies)
        {
            body.ClearInternalCollisionConstraints();
        }
        //Collision calculation
        DetectCollisions();
        foreach (var constraint in _collisionConstraints)
        {
            constraint.Body.AddCollisionConstraint(constraint);
        }
        //Calculating the motion of an object
        foreach (var body in _allBodies)
        {
            body.SimulateStep();
        }
    }
    private void DetectCollisions()
    {
        _collisionConstraints.Clear();
        
        for (int i = 0; i < _allColliders.Count; i++)
        {
            for (int j = i + 1; j < _allColliders.Count; j++)
            {
                Collider3D colliderA = _allColliders[i];
                Collider3D colliderB = _allColliders[j];
                if(!colliderA.IsPhysicsDriven && !colliderB.IsPhysicsDriven)continue;
                if (!Utility3D.BoundingSphereCheck(colliderA, colliderB)) continue;
                if (Utility3D.AABBCheck(colliderA.BoundingBox, colliderB.BoundingBox))
                {
                    //Strict collision detection only for objects that pass through the sphere and AABB
                    GenerateContacts_VertexFace(colliderA, colliderB);
                    GenerateContacts_VertexFace(colliderB, colliderA);
                }
            } 
        }
    }
    
    private FacetData3D[] faces;
    private Vector3[] verticesA;
    private void GenerateContacts_VertexFace(Collider3D colliderA, Collider3D colliderB)
    {
        
        if (!colliderA.IsPhysicsDriven) return;

        PhysicsBody3D bodyA = colliderA.PhysicsBody;
        Vector3 AtoB = colliderB.BoundingSphere.Center - colliderA.BoundingSphere.Center;
        verticesA = bodyA.PredictedPositions;

        if (colliderB.IsPhysicsDriven)
        {
            faces = colliderB.PhysicsBody.GetFacetsFromParticles();
        }
        else
        {
            faces = colliderB.GetFacetsFromWorldVertices();
        }


        // vertex × facet 判定
        for (int vertexIndex = 0; vertexIndex < verticesA.Length; vertexIndex++)
        {
            Vector3 p = verticesA[vertexIndex];

            for (int faceIndex = 0; faceIndex < faces.Length; faceIndex++)
            {
                FacetData3D facet = faces[faceIndex];

                // 面の裏向きチェック
                if (Vector3.Dot(AtoB, facet.Normal) > Tol.EPS) continue;

                // 平面距離チェック
                float distToPlane = Vector3.Dot(p - facet.V0, facet.Normal);

                if (distToPlane > Tol.EPS) continue;

                float depth = -distToPlane;

                // 貫通しすぎ除外（元の挙動に近づけるなら0.5推奨）
                if (depth > 0.5f) continue;

                // 三角形内判定
                if (!Utility3D.IsPointInSimplex(facet, p)) continue;

                // --- ヒット確定 ---

                if (colliderA.IsPhysicsDriven)
                {
                    _collisionConstraints.Add(new CollisionConstraint3D(bodyA, vertexIndex, facet.Normal, facet.V0));
                }
                // 最初に当たった面だけ使う
                break;
            }
        }
    }


    public void RegisterCollider(Collider3D col) {if (!_allColliders.Contains(col)) _allColliders.Add(col);}
    public void UnregisterCollider(Collider3D col) {_allColliders.Remove(col);}
    public void RegisterBody(PhysicsBody3D body) {if (!_allBodies.Contains(body)) _allBodies.Add(body);}
    public void UnregisterBody(PhysicsBody3D body) {_allBodies.Remove(body);}
}