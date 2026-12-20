#!/usr/bin/env python3
"""Additional inside/outside validation on the exported PC output meshes.

Reference side: half-space tests for convex inputs (Cube/Pole/Random),
analytic outer-box-minus-hole for Hollow Cube. Output side: ray parity
against the exported facets only. The mesh is never regenerated here.
"""
import struct, sys, json
import numpy as np

BIN = sys.argv[1] if len(sys.argv) > 1 else "paper_mesh_export_20261217_025116.bin"

def read_bin(path):
    d = open(path, "rb").read()
    off = 0
    assert d[:4] == b"PBXM"; off = 4
    ver, = struct.unpack_from("<I", d, off); off += 4
    def s(off):
        n, = struct.unpack_from("<i", d, off); off += 4
        return d[off:off+n].decode(), off + n
    cond, off = s(off)
    nobj, = struct.unpack_from("<i", d, off); off += 4
    objects = {}
    for _ in range(nobj):
        name, off = s(off)
        nv, = struct.unpack_from("<i", d, off); off += 4
        verts = np.frombuffer(d, "<f4", nv*4, off).reshape(nv, 4).astype(np.float64); off += nv*16
        nf, = struct.unpack_from("<i", d, off); off += 4
        idx = np.frombuffer(d, "<i4", nf*4, off).reshape(nf, 4); off += nf*16
        nrm = np.frombuffer(d, "<f4", nf*4, off).reshape(nf, 4).astype(np.float64); off += nf*16
        objects[name] = dict(verts=verts, idx=idx, normals=nrm)
    nops, = struct.unpack_from("<i", d, off); off += 4
    ops = []
    for _ in range(nops):
        a, off = s(off); b, off = s(off); op, off = s(off)
        nf, = struct.unpack_from("<i", d, off); off += 4
        raw = np.frombuffer(d, "<f4", nf*20, off).reshape(nf, 5, 4).astype(np.float64); off += nf*80
        ops.append(dict(a=a, b=b, op=op, facets=raw[:, :4], normals=raw[:, 4]))
    assert off == len(d), (off, len(d))
    return cond, objects, ops

# .NET System.Random(0) legacy subtractive generator (NextDouble)
class DotNetRandom:
    MBIG = 2147483647; MSEED = 161803398
    def __init__(self, seed):
        self.SeedArray = [0]*56
        mj = self.MSEED - abs(seed)
        self.SeedArray[55] = mj
        mk = 1
        for i in range(1, 55):
            ii = (21*i) % 55
            self.SeedArray[ii] = mk
            mk = mj - mk
            if mk < 0: mk += self.MBIG
            mj = self.SeedArray[ii]
        for _ in range(4):
            for i in range(1, 56):
                self.SeedArray[i] -= self.SeedArray[1 + (i+30) % 55]
                if self.SeedArray[i] < 0: self.SeedArray[i] += self.MBIG
        self.inext = 0; self.inextp = 21
    def _sample(self):
        self.inext = self.inext % 55 + 1
        self.inextp = self.inextp % 55 + 1
        ret = self.SeedArray[self.inext] - self.SeedArray[self.inextp]
        if ret == self.MBIG: ret -= 1
        if ret < 0: ret += self.MBIG
        self.SeedArray[self.inext] = ret
        return ret * (1.0/self.MBIG)
    def next_double(self): return self._sample()

def sample3000():
    rng = DotNetRandom(0)
    return np.array([[-2.6+5.2*rng.next_double() for _ in range(4)] for _ in range(3000)])

SHIFT = np.array([0.5]*4)

def ref_inside(name, obj, pts, shift):
    """Reference classification, independent of output raycast.
    Returns (inside bool array, margin array approx signed distance)."""
    p = pts - shift
    if name == "Hollow Cube":
        # outer half 1.0 all axes; through hole: determine hole axes from
        # vertices: hole half 0.7. Analytic: inside outer and not in hole
        # prism. Hole axis = axis where inner vertices span full outer range.
        v = obj["verts"]
        # through axis: vertices take only the outer values +-1 there
        through = [ax for ax in range(4)
                   if np.all(np.abs(np.abs(v[:, ax]) - 1.0) < 1e-6)]
        outer = np.all(np.abs(p) <= 1.0, axis=1)
        hole_axes = [ax for ax in range(4) if ax not in through]
        in_hole = np.all(np.abs(p[:, hole_axes]) <= 0.7, axis=1)
        margin = np.minimum(1.0-np.max(np.abs(p), axis=1),
                            np.max(np.abs(p[:, hole_axes]), axis=1)-0.7)
        return outer & ~in_hole, margin
    # convex: half-space from input facets
    v0 = obj["verts"][obj["idx"][:, 0]]
    n = obj["normals"]
    n = n / np.linalg.norm(n, axis=1, keepdims=True)
    d = (pts - shift) @ n.T - np.sum(v0*n, axis=1)  # >0 outside
    return np.all(d <= 0, axis=1), -np.max(d, axis=1)

D = np.array([1.0, 0.317, 0.731, 0.193]); D = D/np.linalg.norm(D)

def ray_inside(pts, facets):
    """Ray parity along D against output facets (nf,4,4)."""
    f0 = facets[:, 0]
    e = np.stack([facets[:, 1]-f0, facets[:, 2]-f0, facets[:, 3]-f0,
                  np.broadcast_to(-D, f0.shape)], axis=2)  # columns
    det = np.linalg.det(e)
    ok = np.abs(det) > 1e-14
    inv = np.zeros_like(e)
    inv[ok] = np.linalg.inv(e[ok])
    out = np.zeros(len(pts), bool)
    for s in range(0, len(pts), 512):
        rhs = pts[s:s+512, None, :] - f0[None, :, :]      # (np,nf,4)
        sol = np.einsum("fij,p fj->pfi".replace(" ", ""), inv, rhs)
        a, b, c, t = sol[..., 0], sol[..., 1], sol[..., 2], sol[..., 3]
        hit = ok[None, :] & (t > 1e-7) & (a >= -1e-9) & (b >= -1e-9) & (c >= -1e-9) & (a+b+c <= 1+1e-9)
        out[s:s+512] = (np.sum(hit, axis=1) % 2) == 1
    return out

def expected(op, inA, inB):
    return {"Union": inA | inB, "Intersection": inA & inB,
            "Difference": inB & ~inA}[op]

def main():
    cond, objects, ops = read_bin(BIN)
    print(cond)
    for name, o in objects.items():
        print(name, "verts", len(o["verts"]), "facets", len(o["idx"]),
              "min", o["verts"].min(0), "max", o["verts"].max(0))
    pts3000 = sample3000()
    rng = np.random.default_rng(20261217)
    results = []
    for o in ops:
        A, B = objects[o["a"]], objects[o["b"]]
        inA, _ = ref_inside(o["a"], A, pts3000, np.zeros(4))
        inB, _ = ref_inside(o["b"], B, pts3000, SHIFT)
        exp = expected(o["op"], inA, inB)
        got = ray_inside(pts3000, o["facets"])
        r = dict(a=o["a"], b=o["b"], op=o["op"], facets=len(o["facets"]),
                 inside3000=int(exp.sum()), mismatch3000=int((exp != got).sum()))

        # interior sampling: uniform in relevant bbox, keep reference-inside
        loA, hiA = A["verts"].min(0), A["verts"].max(0)
        loB, hiB = B["verts"].min(0)+SHIFT, B["verts"].max(0)+SHIFT
        if o["op"] == "Union":
            lo, hi = np.minimum(loA, loB), np.maximum(hiA, hiB)
        elif o["op"] == "Intersection":
            lo, hi = np.maximum(loA, loB), np.minimum(hiA, hiB)
        else:
            lo, hi = loB, hiB
        kept, tries = [], 0
        while sum(len(k) for k in kept) < 1000 and tries < 40:
            cand = rng.uniform(lo, hi, (20000, 4)); tries += 1
            iA, mA = ref_inside(o["a"], A, cand, np.zeros(4))
            iB, mB = ref_inside(o["b"], B, cand, SHIFT)
            e = expected(o["op"], iA, iB)
            kept.append(cand[e])
        interior = np.concatenate(kept)[:1000] if kept else np.zeros((0, 4))
        r["interior_n"] = len(interior)
        r["interior_mismatch"] = int((~ray_inside(interior, o["facets"])).sum()) if len(interior) else None

        # boundary both sides
        cent = o["facets"].mean(1)
        nrm = o["normals"]; nrm = nrm/np.linalg.norm(nrm, axis=1, keepdims=True)
        idx = rng.choice(len(cent), min(2000, len(cent)), replace=False)
        for delta in (1e-2, 1e-3, 1e-4):
            pp = np.concatenate([cent[idx]-nrm[idx]*delta, cent[idx]+nrm[idx]*delta])
            iA, mA = ref_inside(o["a"], A, pp, np.zeros(4))
            iB, mB = ref_inside(o["b"], B, pp, SHIFT)
            e = expected(o["op"], iA, iB)
            g = ray_inside(pp, o["facets"])
            key = f"boundary_{delta:g}"
            r[key+"_n"] = len(pp)
            r[key+"_mismatch"] = int((e != g).sum())
        results.append(r)
        print(r, flush=True)
    json.dump(results, open("exp2_results.json", "w"), indent=1)

    # cross-section comparison for representative ops
    reps = [("Pole", "Pole", "Intersection"), ("Random", "Random", "Union"),
            ("Random", "Random", "Intersection"), ("Random", "Random", "Difference"),
            ("Cube", "Hollow Cube", "Union")]
    sections = []
    for o in ops:
        if (o["a"], o["b"], o["op"]) not in reps: continue
        A, B = objects[o["a"]], objects[o["b"]]
        lo = np.minimum(A["verts"].min(0), B["verts"].min(0)+SHIFT)
        hi = np.maximum(A["verts"].max(0), B["verts"].max(0)+SHIFT)
        for w in np.linspace(lo[3]+0.1*(hi[3]-lo[3]), hi[3]-0.1*(hi[3]-lo[3]), 5):
            # cell midpoints: grid nodes would sit exactly on axis-aligned
            # facet planes and corrupt ray parity
            g = [lo[i] + (np.arange(40)+0.5)*(hi[i]-lo[i])/40 for i in range(3)]
            X, Y, Z = np.meshgrid(*g, indexing="ij")
            pts = np.stack([X.ravel(), Y.ravel(), Z.ravel(),
                            np.full(X.size, w)], axis=1)
            iA, _ = ref_inside(o["a"], A, pts, np.zeros(4))
            iB, _ = ref_inside(o["b"], B, pts, SHIFT)
            e = expected(o["op"], iA, iB)
            got = ray_inside(pts, o["facets"])
            cell = np.prod([(hi[i]-lo[i])/40 for i in range(3)])
            s = dict(a=o["a"], b=o["b"], op=o["op"], w=float(w),
                     ref_volume=float(e.sum()*cell), out_volume=float(got.sum()*cell),
                     grid_mismatch=int((e != got).sum()), grid_n=len(pts))
            sections.append(s); print(s, flush=True)
    json.dump(sections, open("exp2_sections.json", "w"), indent=1)

if __name__ == "__main__":
    main()
