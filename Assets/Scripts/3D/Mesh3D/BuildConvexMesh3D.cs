using Core;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

// Standard Quickhull: each facet keeps its outside points (pruning),
// the furthest outside point expands the hull.
public class BuildConvexMesh3D
{
    private Vector3[] _v;
    private Vector3 _centroid;
    private const float EPS = 1e-4f;

    public FacetInfo3D[] GenerateConvex(Vector3[] input)
    {
        _v = input;
        int[] s = InitialSimplex();
        if (s == null) { Debug.LogError("初期単体の生成に失敗。"); return null; }
        _centroid = s.Aggregate(Vector3.zero, (a, i) => a + _v[i]) * 0.25f;

        var outside = new Dictionary<FacetInfo3D, List<int>>();
        for (int i = 0; i < 4; i++)
            outside[Facet(s.Where((_, j) => j != i).ToArray())] = new List<int>();
        for (int i = 0; i < _v.Length; i++)
            if (!s.Contains(i)) Assign(outside, i);

        while (outside.Values.Any(pts => pts.Count > 0))
        {
            var face = outside.First(kv => kv.Value.Count > 0).Key;
            var pts = outside[face];
            int p = pts.OrderByDescending(i => Dist(face, i)).First();

            var visible = outside.Keys.Where(f => Dist(f, p) > EPS).ToList();
            var pool = visible.SelectMany(f => outside[f]).Where(i => i != p).Distinct().ToList();
            var horizon = new HashSet<FacetInfo2D>();
            foreach (var f in visible)
                foreach (var r in Ridges(f))
                    if (!horizon.Add(r)) horizon.Remove(r);
            foreach (var f in visible) outside.Remove(f);

            var fresh = horizon.Select(r => Facet(new[] { r.V0, r.V1, p })).ToList();
            foreach (var f in fresh) outside[f] = new List<int>();
            foreach (int i in pool) Assign(outside, i, fresh);
        }
        return outside.Keys.ToArray();
    }

    private void Assign(Dictionary<FacetInfo3D, List<int>> outside, int i, List<FacetInfo3D> only = null)
    {
        foreach (var f in only ?? outside.Keys.ToList())
            if (Dist(f, i) > EPS) { outside[f].Add(i); return; }
    }
    private float Dist(FacetInfo3D f, int i) => Vector3.Dot(_v[i] - _v[f.V0], f.Normal);
    private static IEnumerable<FacetInfo2D> Ridges(FacetInfo3D f) => new[]
    {
        new FacetInfo2D(f.V0, f.V1), new FacetInfo2D(f.V0, f.V2), new FacetInfo2D(f.V1, f.V2)
    };
    private FacetInfo3D Facet(int[] i)
    {
        var n = Vector3.Cross(_v[i[1]] - _v[i[0]], _v[i[2]] - _v[i[0]]);
        if (Vector3.Dot(n, _v[i[0]] - _centroid) < 0) n = -n;
        return new FacetInfo3D(i[0], i[1], i[2], n);
    }
    private int[] InitialSimplex()
    {
        if (_v.Length < 4) return null;
        for (int a = 0; a < _v.Length - 3; a++)
        for (int b = a + 1; b < _v.Length - 2; b++)
        for (int c = b + 1; c < _v.Length - 1; c++)
        for (int d = c + 1; d < _v.Length; d++)
            if (Mathf.Abs(Vector3.Dot(Vector3.Cross(_v[a] - _v[b], _v[a] - _v[c]), _v[a] - _v[d])) > EPS)
                return new[] { a, b, c, d };
        return null;
    }
}
