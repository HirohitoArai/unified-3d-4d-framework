using Core;
using System;
using System.Collections.Generic;
using UnityEngine;



[System.Serializable]
public class MeshData3D : ScriptableObject
{
    public Vector3[] Vertices;
    public FacetInfo3D[] SurfaceFaces;
}
[System.Serializable]
public class MeshData4D : ScriptableObject
{
    public Vector4[] Vertices;
    public FacetInfo4D[] SurfaceFaces;
}
public static class Tol
{
    public const float EPS = 1e-4f;
    public const float INV_EPS = 1f / EPS;
}
namespace Core
{
    public struct FacetInfo2D : IEquatable<FacetInfo2D>
    {
        public int V0;
        public int V1;
        public Vector2 Normal;

        public FacetInfo2D(int v0, int v1)
        {
            Sort2(ref v0, ref v1);
            V0 = v0;
            V1 = v1;
            Normal = default;
        }

        public FacetInfo2D(int v0, int v1, Vector2 normal)
        {
            Sort2(ref v0, ref v1);
            V0 = v0;
            V1 = v1;
            Normal = normal;
        }

        public bool Equals(FacetInfo2D other)
        {
            return V0 == other.V0 && V1 == other.V1;
        }

        public override bool Equals(object obj)
        {
            return obj is FacetInfo2D other && Equals(other);
        }

        public override int GetHashCode()
        {
            unchecked
            {
                return (V0 * 397) ^ V1;
            }
        }

        private static void Sort2(ref int a, ref int b)
        {
            if (a > b) (a, b) = (b, a);
        }
    }

    public readonly struct FacetData2D
    {
        public readonly Vector3 V0;
        public readonly Vector3 V1;

        public FacetData2D(Vector3 v0, Vector3 v1)
        {
            V0 = v0;
            V1 = v1;
        }
    }

    
    
    [System.Serializable]
    public struct FacetInfo3D
    {
        public int V0;
        public int V1;
        public int V2;

        public Vector3 Normal;

        public FacetInfo3D(int v0, int v1, int v2)
        {
            Sort3(ref v0, ref v1, ref v2);

            V0 = v0;
            V1 = v1;
            V2 = v2;
            Normal = default;
        }

        public FacetInfo3D(int v0, int v1, int v2, Vector3 normal)
        {
            Sort3(ref v0, ref v1, ref v2);

            V0 = v0;
            V1 = v1;
            V2 = v2;
            Normal = normal;
        }

        // The constructors above sort the indices: they build a
        // set-comparison key (convex-hull ridge/facet dictionaries),
        // not a stored facet. Stored facets (MeshData assets, Plex
        // conversion, Boolean results) must keep the vertex order
        // they were given, so they are built with Ordered instead.
        public static FacetInfo3D Ordered(int v0, int v1, int v2, Vector3 normal)
        {
            var facet = new FacetInfo3D();
            facet.V0 = v0;
            facet.V1 = v1;
            facet.V2 = v2;
            facet.Normal = normal;
            return facet;
        }

        // Sorted copy for set comparison; the stored order of this
        // facet is not changed.
        public FacetInfo3D SortedKey()
        {
            return new FacetInfo3D(V0, V1, V2, Normal);
        }

        private static void Sort3(ref int a, ref int b, ref int c)
        {
            if (a > b) (a, b) = (b, a);
            if (b > c) (b, c) = (c, b);
            if (a > b) (a, b) = (b, a);
        } 
    }
    public struct FacetData3D
    {
        public Vector3 V0;
        public Vector3 V1;
        public Vector3 V2;

        public Vector3 Normal;
        public FacetData3D(Vector3 v0, Vector3 v1, Vector3 v2)
        {
            V0 = v0;
            V1 = v1;
            V2 = v2;
            Normal = default;
        }
        public FacetData3D(Vector3 v0, Vector3 v1, Vector3 v2, Vector3 facetNormal)
        {
            V0 = v0;
            V1 = v1;
            V2 = v2;
            Normal = facetNormal;
        }
    }


    public struct CutPlaneInfo3D
    {
        public Vector3 Normal;
        public Vector3 Point;
        public List<Vector3> Constraints;

        public CutPlaneInfo3D(Vector3 planeNormal, Vector3 planePoint, List<Vector3> constraints)
        {
            Normal = planeNormal;
            Point = planePoint;
            Constraints = constraints;
        }
    }

    public struct AABB3D
    {
        public Vector3 Max;
        public Vector3 Min;
        public AABB3D(Vector3 max, Vector3 min)
        {
            Max = max;
            Min = min;
        }
    }
    public struct Sphere3D
    {
        public Vector3 Center;
        public float Radius;
        public Sphere3D(Vector3 center, float radius)
        {
            Center = center;
            Radius = radius;
        }
    }
    public readonly struct CollisionConstraint3D
    {
        public readonly PhysicsBody3D Body;
        public readonly int ParticleIndex;
        public readonly Vector3 Normal;
        public readonly Vector3 PlanePoint;

        public CollisionConstraint3D(PhysicsBody3D body, int particleIndex, Vector3 normal, Vector3 planePoint)
        {
            Body = body;
            ParticleIndex = particleIndex;
            Normal = normal;
            PlanePoint = planePoint;
        }
    }
    
    [System.Serializable]
    public struct FacetInfo4D
    {
        public int V0;
        public int V1;
        public int V2;
        public int V3;

        public Vector4 Normal;

        public FacetInfo4D(int v0, int v1, int v2, int v3)
        {
            Sort4(ref v0, ref v1, ref v2, ref v3);
            V0 = v0; V1 = v1; V2 = v2; V3 = v3;
            Normal = default;
        }

        public FacetInfo4D(int v0, int v1, int v2, int v3, Vector4 normal)
        {
            Sort4(ref v0, ref v1, ref v2, ref v3);
            V0 = v0; V1 = v1; V2 = v2; V3 = v3;
            Normal = normal;
        }

        // The constructors above sort the indices: they build a
        // set-comparison key (convex-hull ridge/facet dictionaries),
        // not a stored facet. Stored facets (MeshData assets, Plex
        // conversion, Boolean results) must keep the vertex order
        // they were given, so they are built with Ordered instead.
        public static FacetInfo4D Ordered(int v0, int v1, int v2, int v3, Vector4 normal)
        {
            var facet = new FacetInfo4D();
            facet.V0 = v0;
            facet.V1 = v1;
            facet.V2 = v2;
            facet.V3 = v3;
            facet.Normal = normal;
            return facet;
        }

        // Sorted copy for set comparison; the stored order of this
        // facet is not changed.
        public FacetInfo4D SortedKey()
        {
            return new FacetInfo4D(V0, V1, V2, V3, Normal);
        }

        public bool Equals(FacetInfo4D other)
        {
            return V0 == other.V0 &&
                   V1 == other.V1 &&
                   V2 == other.V2 &&
                   V3 == other.V3;
        }

        public override bool Equals(object obj)
        {
            return obj is FacetInfo4D other && Equals(other);
        }

        public override int GetHashCode()
        {
            unchecked
            {
                int hash = V0;
                hash = (hash * 397) ^ V1;
                hash = (hash * 397) ^ V2;
                hash = (hash * 397) ^ V3;
                return hash;
            }
        }
        private static void Sort4(ref int a,ref int b,ref int c,ref int d)
        {
            if (a > b) (a, b) = (b, a);
            if (c > d) (c, d) = (d, c);
            if (a > c) (a, c) = (c, a);
            if (b > d) (b, d) = (d, b);
            if (b > c) (b, c) = (c, b);
        }
    }
    public struct FacetData4D
    {
        public Vector4 V0;
        public Vector4 V1;
        public Vector4 V2;
        public Vector4 V3;

        public Vector4 Normal;

        public FacetData4D(Vector4 v0, Vector4 v1, Vector4 v2, Vector4 v3, Vector4 facetNormal)
        {
            V0 = v0;
            V1 = v1;
            V2 = v2;
            V3 = v3;
            Normal = facetNormal;
        }
    }
    [Serializable]
    struct Vector4Int : IEquatable<Vector4Int>
    {
        public int x;
        public int y;
        public int z;
        public int w;

        public Vector4Int(int x, int y, int z, int w)
        {
            this.x = x;
            this.y = y;
            this.z = z;
            this.w = w;
        }
        public override int GetHashCode(){return HashCode.Combine(x, y, z, w);}
        public override bool Equals(object obj){return obj is Vector4Int other && Equals(other);}
        public bool Equals(Vector4Int other){return x == other.x && y == other.y && z == other.z && w == other.w;}
        public static bool operator ==(Vector4Int lhs, Vector4Int rhs){return lhs.Equals(rhs);}
        public static bool operator !=(Vector4Int lhs, Vector4Int rhs){return !(lhs == rhs);}
    }
    public struct AABB4D
    {
        public Vector4 Max;
        public Vector4 Min;
        public AABB4D(Vector4 max, Vector4 min)
        { 
            Max = max; 
            Min = min;
        }
    }
    public struct Sphere4D
    {
        public Vector4 Center;
        public float Radius;
        public Sphere4D(Vector4 center, float radius)
        {
            Center = center;
            Radius = radius;
        }
    }
    public struct Tetrahedron
    {
        public Vector4 V0;
        public Vector4 V1;
        public Vector4 V2;
        public Vector4 V3;

        public Vector4 Normal;

        public int Idx0;
        public int Idx1;
        public int Idx2;
        public int Idx3;

        public Tetrahedron(Vector4 v0, Vector4 v1, Vector4 v2, Vector4 v3, Vector4 normal,int idx0, int idx1, int idx2, int idx3)
        {
            V0 = v0; 
            V1 = v1; 
            V2 = v2; 
            V3 = v3;

            Normal = normal;

            Idx0 = idx0; 
            Idx1 = idx1; 
            Idx2 = idx2; 
            Idx3 = idx3;
        }
    }

    public class CollisionConstraint4D
    {
        public PhysicsBody4D Body;      // The body to which this constraint should be applied
        public int ParticleIndex;      // Which particle of that body
        public Vector4 Normal;          // The direction to be extruded
        public float Depth;             // Depth of the indentation
        public Tetrahedron Tetrahedron;
        public CollisionConstraint4D(PhysicsBody4D body, int idx, Vector4 n, float d,Tetrahedron tetrahedron)
        {
            Body = body; 
            ParticleIndex = idx; 
            Normal = n; 
            Depth = d;
            Tetrahedron = tetrahedron;
        }
    }

    
    public struct FacetInfo5D
    {
        public int V0;
        public int V1;
        public int V2;
        public int V3;
        public int V4;

        public FacetInfo5D(int v0, int v1, int v2, int v3, int v4)
        {
            V0 = v0;
            V1 = v1;
            V2 = v2;
            V3 = v3;
            V4 = v4;
        }
    }



    public static class Utility2D
    { 
        public static float Cross2D(Vector2 a, Vector2 b)
        {
            return a.x * b.y - a.y * b.x;
        }
        public static Vector2 CalculateNormal2D(Vector2 v)
        {
            return new Vector2(-v.y, v.x);
        }
    }
    public static class Utility3D
    {
        public static Vector3 Center(FacetData3D facet)
        {
            return (facet.V0 + facet.V1 + facet.V2) * 0.33333333f;
        }
        public static bool BoundingSphereCheck(Collider3D a, Collider3D b)
        {
            float distSq = (a.BoundingSphere.Center - b.BoundingSphere.Center).sqrMagnitude;
            float combinedRadius = a.BoundingSphere.Radius + b.BoundingSphere.Radius;
            return distSq <= combinedRadius * combinedRadius;
        }

        public static AABB3D BuildFacetAABB(FacetData3D facet)
        {
            Vector3 v0 = facet.V0;
            Vector3 v1 = facet.V1;
            Vector3 v2 = facet.V2;
            return new AABB3D(
                Vector3.Max(Vector3.Max(v0, v1), v2),
                Vector3.Min(Vector3.Min(v0, v1), v2)
            );
        }
        public static AABB3D BuildAABB(Vector3[] facet)
        {
            MaxMin(facet, out Vector3 max, out Vector3 min);
            return new AABB3D(max, min);
        }
        public static void MaxMin(Vector3[] verts, out Vector3 max, out Vector3 min)
        {
            Vector3 Max = verts[0];
            Vector3 Min = verts[0];
            foreach (var vert in verts)
            {
                Max = Vector3.Max(Max, vert);
                Min = Vector3.Min(Min, vert);
            }
            max = Max;
            min = Min;
        }
        public static AABB3D BuildAABBFromAABB(List<AABB3D> facetsAABB)
        {
            Vector3 Max = facetsAABB[0].Max;
            Vector3 Min = facetsAABB[0].Min;
            foreach (var facetAABB in facetsAABB)
            {
                Max = Vector3.Max(Max, facetAABB.Max);
                Min = Vector3.Min(Min, facetAABB.Min);
            }
            return new AABB3D(Max, Min);
        }
        public static bool AABBCheck(AABB3D a, AABB3D b)
        {
            // Checking for overlaps on each axis
            bool overlapX = a.Min.x <= b.Max.x && a.Max.x >= b.Min.x;
            bool overlapY = a.Min.y <= b.Max.y && a.Max.y >= b.Min.y;
            bool overlapZ = a.Min.z <= b.Max.z && a.Max.z >= b.Min.z;

            // If they do not overlap on all three axes, they do not intersect.
            if (!overlapX || !overlapY || !overlapZ) return false;
            return true;
        }
        // Face-slot numbering, as in BooleanResult: each facet owns
        // its three vertex slots in its own vertex order. No
        // approximate vertex merging on this conversion path, so a
        // facet can never receive the same index twice and its
        // coordinates are copied unchanged.
        public static MeshData3D ToMeshData(List<FacetData3D> facetsData)
        {
            var vertices = new Vector3[facetsData.Count * 3];
            var facesInfo = new FacetInfo3D[facetsData.Count];

            for (int i = 0; i < facetsData.Count; i++)
            {
                var facet = facetsData[i];
                vertices[i * 3] = facet.V0;
                vertices[i * 3 + 1] = facet.V1;
                vertices[i * 3 + 2] = facet.V2;
                facesInfo[i] = FacetInfo3D.Ordered(
                    i * 3, i * 3 + 1, i * 3 + 2, facet.Normal);
            }

            MeshData3D data = ScriptableObject.CreateInstance<MeshData3D>();

            data.Vertices = vertices;
            data.SurfaceFaces = facesInfo;

            return data;
        }

        public static Vector3Int QuantizeVector3(Vector3 vertex)
        {
            int x = (int)Math.Floor(vertex.x * Tol.INV_EPS);
            int y = (int)Math.Floor(vertex.y * Tol.INV_EPS);
            int z = (int)Math.Floor(vertex.z * Tol.INV_EPS);

            return new Vector3Int(x, y, z);
        }
        public static bool IsMergeCandidate(Vector3 a, Vector3 b)
        {
            float dx = a.x - b.x;
            if (dx > Tol.EPS || dx < -Tol.EPS) return false;

            float dy = a.y - b.y;
            if (dy > Tol.EPS || dy < -Tol.EPS) return false;

            float dz = a.z - b.z;
            if (dz > Tol.EPS || dz < -Tol.EPS) return false;

            return true;
        }
        public static bool IsPointInSimplex(FacetData3D facet, Vector3 p)
        {
            int axis = GetProjectionAxis(facet.Normal);
            Vector2 v0_2d = ProjectTo2D(facet.V0, axis);
            Vector2 v1_2d = ProjectTo2D(facet.V1, axis);
            Vector2 v2_2d = ProjectTo2D(facet.V2, axis);
            Vector2 p_2d = ProjectTo2D(p, axis);

            float c0 = Utility2D.Cross2D(v1_2d - v0_2d, p_2d - v0_2d);
            float c1 = Utility2D.Cross2D(v2_2d - v1_2d, p_2d - v1_2d);
            float c2 = Utility2D.Cross2D(v0_2d - v2_2d, p_2d - v2_2d);

            return (c0 > -Tol.EPS && c1 > -Tol.EPS && c2 > -Tol.EPS) || (c0 < Tol.EPS && c1 < Tol.EPS && c2 < Tol.EPS);
        }
        public static bool IsPointOnEdgeLine2D(Vector3 p0, Vector3 p1, Vector3 c, int axis)
        {
            Vector2 a = ProjectTo2D(p0, axis);
            Vector2 b = ProjectTo2D(p1, axis);
            Vector2 p = ProjectTo2D(c, axis);

            Vector2 edge = b - a;
            Vector2 toP = p - a;


            float len2 = edge.sqrMagnitude;
            if (len2 < Tol.EPS * Tol.EPS)
                return false;

            float cross = edge.x * toP.y - edge.y * toP.x;

            return cross * cross <= Tol.EPS * Tol.EPS * len2;
        }
        public static int GetProjectionAxis(Vector3 normal)
        {
            float ax = Mathf.Abs(normal.x);
            float ay = Mathf.Abs(normal.y);
            float az = Mathf.Abs(normal.z);

            if (ax >= ay && ax >= az) return 0;
            if (ay >= az) return 1;
            return 2;
        }
        public static Vector2 ProjectTo2D(Vector3 v, int axis)
        {
            switch (axis)
            {
                case 0: // YZ
                    return new Vector2(v.y, v.z);

                case 1: // XZ
                    return new Vector2(v.x, v.z);

                default: // XY
                    return new Vector2(v.x, v.y);
            }
        }
        public static Vector2[] ConvertTo2DArray(List<Vector3> vertices, int axis)
        {
            Vector2[] result = new Vector2[vertices.Count];
            for (int i = 0; i < vertices.Count; i++)
            {
                result[i] = ProjectTo2D(vertices[i], axis);
            }
            return result;
        }
    }
    public static class Utility4D
    {
        public static Vector4 Center(FacetData4D facet)
        {
            return (facet.V0 + facet.V1 + facet.V2 + facet.V3) * 0.25f;
        }

        public static bool BoundingSphereCheck(Collider4D a, Collider4D b)
        {
            float distSq = (a.BoundingSphere.Center - b.BoundingSphere.Center).sqrMagnitude;
            float combinedRadius = a.BoundingSphere.Radius + b.BoundingSphere.Radius;
            return distSq <= combinedRadius * combinedRadius;
        }

        public static AABB4D BuildFacetAABB(FacetData4D facet)
        {
            Vector4 v0 = facet.V0;
            Vector4 v1 = facet.V1;
            Vector4 v2 = facet.V2;
            Vector4 v3 = facet.V3;

            return new AABB4D(
                Vector4.Max(Vector4.Max(v0, v1), Vector4.Max(v2, v3)),
                Vector4.Min(Vector4.Min(v0, v1), Vector4.Min(v2, v3))
            );
        }

        public static AABB4D BuildAABB(Vector4[] facet)
        {
            MaxMin(facet, out Vector4 max, out Vector4 min);
            return new AABB4D(max, min);
        }

        public static void MaxMin(Vector4[] verts, out Vector4 max, out Vector4 min)
        {
            Vector4 Max = verts[0];
            Vector4 Min = verts[0];

            foreach (var vert in verts)
            {
                Max = Vector4.Max(Max, vert);
                Min = Vector4.Min(Min, vert);
            }

            max = Max;
            min = Min;
        }

        public static AABB4D BuildAABBFromAABB(List<AABB4D> facetsAABB)
        {
            Vector4 Max = facetsAABB[0].Max;
            Vector4 Min = facetsAABB[0].Min;

            foreach (var facetAABB in facetsAABB)
            {
                Max = Vector4.Max(Max, facetAABB.Max);
                Min = Vector4.Min(Min, facetAABB.Min);
            }

            return new AABB4D(Max, Min);
        }

        public static bool AABBCheck(AABB4D a, AABB4D b)
        {
            bool overlapX = a.Min.x <= b.Max.x && a.Max.x >= b.Min.x;
            bool overlapY = a.Min.y <= b.Max.y && a.Max.y >= b.Min.y;
            bool overlapZ = a.Min.z <= b.Max.z && a.Max.z >= b.Min.z;
            bool overlapW = a.Min.w <= b.Max.w && a.Max.w >= b.Min.w;

            if (!overlapX || !overlapY || !overlapZ || !overlapW)
                return false;

            return true;
        }
    }
    
}

