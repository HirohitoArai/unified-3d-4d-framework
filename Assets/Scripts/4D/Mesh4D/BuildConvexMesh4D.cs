using GeometricAlgebra4D;
using Core;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

// Standard Quickhull: each facet keeps its outside points (pruning),
// the furthest outside point expands the hull.
public class BuildConvexMesh4D
{
    private Vector4[] _v;
    private Vector4 _centroid;
    private const float EPS = 1e-4f;

    public FacetInfo4D[] GenerateConvex(Vector4[] input)
    {
        _v = input;
        int[] s = InitialSimplex();
        if (s == null) { Debug.LogError("初期単体の生成に失敗。"); return null; }
        _centroid = s.Aggregate(Vector4.zero, (a, i) => a + _v[i]) * 0.2f;

        var outside = new Dictionary<FacetInfo4D, List<int>>();
        for (int i = 0; i < 5; i++)
        {
            var f = Facet(s.Where((_, j) => j != i).ToArray());
            outside[f] = new List<int>();
        }
        for (int i = 0; i < _v.Length; i++)
            if (!s.Contains(i)) Assign(outside, i);

        while (outside.Values.Any(pts => pts.Count > 0))
        {
            var face = outside.First(kv => kv.Value.Count > 0).Key;
            var pts = outside[face];
            int p = pts.OrderByDescending(i => Dist(face, i)).First();

            var visible = outside.Keys.Where(f => Dist(f, p) > EPS).ToList();
            var pool = visible.SelectMany(f => outside[f]).Where(i => i != p).Distinct().ToList();
            var horizon = new HashSet<FacetInfo3D>();
            foreach (var f in visible)
                foreach (var r in Ridges(f))
                    if (!horizon.Add(r)) horizon.Remove(r);
            foreach (var f in visible) outside.Remove(f);

            var fresh = horizon.Select(r => Facet(new[] { r.V0, r.V1, r.V2, p })).ToList();
            foreach (var f in fresh) outside[f] = new List<int>();
            foreach (int i in pool) Assign(outside, i, fresh);
        }
        return outside.Keys.ToArray();
    }

    private void Assign(Dictionary<FacetInfo4D, List<int>> outside, int i, List<FacetInfo4D> only = null)
    {
        foreach (var f in only ?? outside.Keys.ToList())
            if (Dist(f, i) > EPS) { outside[f].Add(i); return; }
    }
    private float Dist(FacetInfo4D f, int i) => Vector4.Dot(_v[i] - _v[f.V0], f.Normal);
    private static IEnumerable<FacetInfo3D> Ridges(FacetInfo4D f) => new[]
    {
        new FacetInfo3D(f.V0, f.V1, f.V2), new FacetInfo3D(f.V0, f.V1, f.V3),
        new FacetInfo3D(f.V0, f.V2, f.V3), new FacetInfo3D(f.V1, f.V2, f.V3)
    };
    private FacetInfo4D Facet(int[] i)
    {
        var n = GA4D.Cross4D(_v[i[1]] - _v[i[0]], _v[i[2]] - _v[i[0]], _v[i[3]] - _v[i[0]]);
        if (Vector4.Dot(n, _v[i[0]] - _centroid) < 0) n = -n;
        return new FacetInfo4D(i[0], i[1], i[2], i[3], n);
    }
    private int[] InitialSimplex()
    {
        if (_v.Length < 5) return null;
        for (int a = 0; a < _v.Length - 4; a++)
        for (int b = a + 1; b < _v.Length - 3; b++)
        for (int c = b + 1; c < _v.Length - 2; c++)
        for (int d = c + 1; d < _v.Length - 1; d++)
        for (int e = d + 1; e < _v.Length; e++)
            if (Mathf.Abs(GA4D.Volume4D(_v[a] - _v[b], _v[a] - _v[c], _v[a] - _v[d], _v[a] - _v[e])) > EPS)
                return new[] { a, b, c, d, e };
        return null;
    }
}
